using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Procesos de inicio: entradas Run del registro, carpetas de Inicio, tareas programadas
    /// de terceros, todos los servicios de terceros (automáticos, manuales y deshabilitados) y
    /// las apps de la Microsoft Store (su tarea de inicio y su permiso de segundo plano).
    /// Todo es reversible: Run/Carpeta usan StartupApproved (igual que el Administrador de
    /// tareas), las tareas se deshabilitan, los servicios cambian de tipo de inicio y las apps
    /// de la Store usan los mismos ajustes que Configuración de Windows.
    /// </summary>
    static class StartupManager
    {
        const string RunPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string Run32Path = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        internal const string ApprovedBase = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        internal const string ServicesKey = "servicios.desactivados";

        public static List<StartupGroup> Scan()
        {
            var entries = new List<StartupEntry>();
            ScanRun(entries, RegistryHive.CurrentUser, RunPath, "Run", "registro del usuario");
            ScanRun(entries, RegistryHive.LocalMachine, RunPath, "Run", "registro de todos los usuarios");
            ScanRun(entries, RegistryHive.LocalMachine, Run32Path, "Run32", "registro de todos los usuarios (32 bits)");
            using (var res = new ShortcutResolver())
            {
                ScanFolder(entries, res, UserDirs.Get(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "carpeta Inicio del usuario");
                ScanFolder(entries, res, UserDirs.Get(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "carpeta Inicio común");
            }
            try { ScanTasks(entries); } catch (Exception ex) { Log.Write("Tareas: " + ex.Message); }
            try { ScanServices(entries); } catch (Exception ex) { Log.Write("Servicios: " + ex.Message); }
            try { ScanStore(entries); } catch (Exception ex) { Log.Write("Apps de la Store: " + ex.Message); }
            return Group(entries);
        }

        static RegistryKey Base(RegistryHive h) { return RegistryKey.OpenBaseKey(h, RegistryView.Registry64); }

        static bool IsApproved(RegistryKey ak, string name)
        {
            if (ak == null) return true;
            var b = ak.GetValue(name) as byte[];
            if (b == null || b.Length == 0) return true;
            return (b[0] & 1) == 0; // 02 = activado, 03 = desactivado
        }

        static void ScanRun(List<StartupEntry> list, RegistryHive hive, string path, string approvedName, string label)
        {
            using (var bk = Base(hive))
            using (var k = bk.OpenSubKey(path))
            {
                if (k == null) return;
                using (var ak = bk.OpenSubKey(ApprovedBase + approvedName))
                {
                    foreach (var vn in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(vn)) continue;
                        string cmd = Convert.ToString(k.GetValue(vn));
                        list.Add(new StartupEntry
                        {
                            Kind = StartupKind.RunKey,
                            Name = vn,
                            Command = cmd,
                            ExePath = PathUtil.ExtractPath(cmd),
                            Hive = hive,
                            ValueName = vn,
                            ApprovedPath = ApprovedBase + approvedName,
                            Location = label,
                            Enabled = IsApproved(ak, vn)
                        });
                    }
                }
            }
        }

        static void ScanFolder(List<StartupEntry> list, ShortcutResolver res, string folder, RegistryHive hive, string label)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            using (var bk = Base(hive))
            using (var ak = bk.OpenSubKey(ApprovedBase + "StartupFolder"))
            {
                foreach (var f in new DirectoryInfo(folder).GetFiles())
                {
                    if (f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    string exe = f.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ? res.Target(f.FullName) : f.FullName;
                    list.Add(new StartupEntry
                    {
                        Kind = StartupKind.StartupFolder,
                        Name = Path.GetFileNameWithoutExtension(f.Name),
                        Command = f.FullName,
                        ExePath = string.IsNullOrEmpty(exe) ? f.FullName : exe,
                        Hive = hive,
                        ValueName = f.Name,
                        ApprovedPath = ApprovedBase + "StartupFolder",
                        Location = label,
                        Enabled = IsApproved(ak, f.Name)
                    });
                }
            }
        }

        static void ScanTasks(List<StartupEntry> list)
        {
            Type t = Type.GetTypeFromProgID("Schedule.Service");
            if (t == null) return;
            dynamic svc = Activator.CreateInstance(t);
            svc.Connect();
            var stack = new Stack<object>();
            stack.Push(svc.GetFolder("\\"));
            while (stack.Count > 0)
            {
                dynamic folder = stack.Pop();
                string fpath = folder.Path;
                // \Microsoft\Windows es del sistema operativo. El resto de \Microsoft\ (Office,
                // OneDrive, Edge…) son programas que el usuario puede querer apagar.
                if (fpath.Equals("\\Microsoft\\Windows", StringComparison.OrdinalIgnoreCase) ||
                    fpath.StartsWith("\\Microsoft\\Windows\\", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (dynamic sub in folder.GetFolders(0)) stack.Push(sub);
                foreach (dynamic task in folder.GetTasks(1))
                {
                    try
                    {
                        string exe = null, args = null;
                        foreach (dynamic a in task.Definition.Actions)
                        {
                            if ((int)a.Type == 0) { exe = a.Path; args = a.Arguments; break; }
                        }
                        if (exe == null) continue;
                        exe = Environment.ExpandEnvironmentVariables(exe); // p. ej. «%CommonProgramFiles%\...» de Office
                        string ep = PathUtil.ExtractPath(exe.Contains(" ") && !exe.StartsWith("\"") ? "\"" + exe + "\"" : exe);
                        if (PathUtil.IsSystemPath(ep) || IsProtected(task.Name, ep)) continue;
                        list.Add(new StartupEntry
                        {
                            Kind = StartupKind.Task,
                            Name = task.Name,
                            Command = exe + " " + args,
                            ExePath = ep,
                            TaskPath = task.Path,
                            Location = task.Path,
                            Enabled = task.Enabled
                        });
                    }
                    catch (Exception ex) { Log.Write("Tarea omitida: " + ex.Message); }
                }
            }
        }

        internal static Dictionary<string, bool> DisabledServices()
        {
            var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in Settings.GetList(ServicesKey))
            {
                int i = s.LastIndexOf(':');
                if (i > 0) d[s.Substring(0, i)] = s.Substring(i + 1) == "1";
            }
            return d;
        }

        static int ToInt(object o, int def = 0)
        {
            try { return o == null ? def : Convert.ToInt32(o); } catch { return def; }
        }

        static void ScanServices(List<StartupEntry> list)
        {
            var ours = DisabledServices();
            using (var bk = Base(RegistryHive.LocalMachine))
            using (var sk = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
            {
                foreach (var name in sk.GetSubKeyNames())
                {
                    using (var k = sk.OpenSubKey(name))
                    {
                        if (k == null) continue;
                        if ((ToInt(k.GetValue("Type")) & 0x30) == 0) continue; // solo servicios Win32, nunca controladores
                        int start = ToInt(k.GetValue("Start"), 4);
                        if (start < 2 || start > 4) continue; // 0/1 = arranque del sistema
                        bool mine = ours.ContainsKey(name);
                        string img = Convert.ToString(k.GetValue("ImagePath"));
                        string exe = PathUtil.ExtractPath(img);
                        if (PathUtil.IsSystemPath(exe)) continue;
                        if (IsProtected(name, exe)) continue;
                        string dn = Convert.ToString(k.GetValue("DisplayName"));
                        if (string.IsNullOrEmpty(dn) || dn.StartsWith("@")) dn = name;
                        list.Add(new StartupEntry
                        {
                            Kind = StartupKind.Service,
                            Name = dn,
                            ServiceName = name,
                            ExePath = exe,
                            Command = img,
                            Location = "servicio " + name,
                            DelayedAuto = mine ? ours[name] : ToInt(k.GetValue("DelayedAutostart")) == 1,
                            StartMode = start,
                            Enabled = start == 2
                        });
                    }
                }
            }
        }

        /// <summary>Microsoft Defender: Windows impide cambiarlo y no debe tocarse.</summary>
        static bool IsProtected(string name, string exe)
        {
            var names = new[] { "WinDefend", "WdNisSvc", "Sense", "MDCoreSvc", "SecurityHealthService", "WdBoot", "WdFilter" };
            if (names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))) return true;
            return exe != null && (exe.IndexOf(@"\Windows Defender", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   exe.IndexOf("Windows Defender Advanced Threat Protection", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ---------- Apps de la Microsoft Store ----------

        internal const string StoreTasksKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        internal const string BackgroundKey = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";

        static void ScanStore(List<StartupEntry> list)
        {
            var pk = StoreApps.Load();
            var logos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Func<string, StoreApps.Info> info = fam => { StoreApps.Info i; return pk.TryGetValue(fam, out i) ? i : null; };
            Func<string, string> nameOf = fam => { var i = info(fam); return i != null ? i.DisplayName : StoreApps.FallbackName(fam); };
            Func<string, string> logoOf = fam =>
            {
                string l;
                if (!logos.TryGetValue(fam, out l)) { l = StoreApps.FindLogo(info(fam)); logos[fam] = l; }
                return l;
            };
            Func<string, string> rootOf = fam => { var i = info(fam); return i != null && !string.IsNullOrEmpty(i.Root) ? Path.Combine(i.Root, "app") : null; };

            // 1) Tareas de inicio (StartupTask): State 0/1/3 = desactivada, 2/4 = activada
            using (var k = Registry.CurrentUser.OpenSubKey(StoreTasksKey))
            {
                if (k != null)
                    foreach (var fam in k.GetSubKeyNames())
                        using (var fk = k.OpenSubKey(fam))
                        {
                            if (fk == null) continue;
                            foreach (var task in fk.GetSubKeyNames())
                                using (var tk = fk.OpenSubKey(task))
                                {
                                    object st = tk == null ? null : tk.GetValue("State");
                                    if (st == null) continue;
                                    int s = ToInt(st);
                                    list.Add(new StartupEntry
                                    {
                                        Kind = StartupKind.StoreTask, Name = nameOf(fam), PackageFamily = fam, StoreTaskId = task,
                                        Command = fam + " · " + task, ExePath = rootOf(fam), IconHint = logoOf(fam),
                                        Location = "tarea " + task, Enabled = s == 2 || s == 4
                                    });
                                }
                        }
            }

            // 2) Permiso de segundo plano (Configuración > Aplicaciones > Segundo plano)
            using (var k = Registry.CurrentUser.OpenSubKey(BackgroundKey))
            {
                if (k == null) return;
                foreach (var fam in k.GetSubKeyNames())
                    using (var fk = k.OpenSubKey(fam))
                    {
                        if (fk == null) continue;
                        bool blocked = ToInt(fk.GetValue("Disabled")) == 1 || ToInt(fk.GetValue("DisabledByUser")) == 1;
                        list.Add(new StartupEntry
                        {
                            Kind = StartupKind.StoreBackground, Name = nameOf(fam), PackageFamily = fam,
                            Command = fam, ExePath = rootOf(fam), IconHint = logoOf(fam),
                            Location = "permiso de segundo plano", Enabled = !blocked
                        });
                    }
            }
        }

        // ---------- Agrupar por programa ----------

        static List<StartupGroup> Group(List<StartupEntry> entries)
        {
            var apps = InstalledApps.Load();
            var mem = Proc.MemoryByExe();
            var groups = new Dictionary<string, StartupGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                string name = ResolveName(e, apps);
                StartupGroup g;
                if (!groups.TryGetValue(name, out g)) { g = new StartupGroup { Name = name }; groups[name] = g; }
                g.Items.Add(e);
                e.Group = g;
            }
            foreach (var g in groups.Values)
            {
                var dirs = g.Items.Select(i => SafeDir(i.ExePath)).Where(d => d != null && !PathUtil.IsSystemPath(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                long m = 0;
                foreach (var kv in mem)
                    if (dirs.Any(d => kv.Key.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))) m += kv.Value;
                g.Memory = m;
                // Solo pesa lo que arranca de verdad: servicios automáticos y elementos activados
                int services = g.Items.Count(i => i.Kind == StartupKind.Service && i.StartMode == 2);
                int others = g.Items.Count(i => i.Kind != StartupKind.Service && i.Kind != StartupKind.StoreBackground && i.Enabled);
                g.Score = m / (1024.0 * 1024.0) + 35 * services + 10 * others;
                if (g.Score >= 250) { g.ImpactText = "Alto"; g.ImpactBrush = Theme.Danger; }
                else if (g.Score >= 80) { g.ImpactText = "Medio"; g.ImpactBrush = Theme.Warn; }
                else { g.ImpactText = "Bajo"; g.ImpactBrush = Theme.Green; }
                g.ImpactWidth = 110 * Math.Min(1.0, Math.Max(0.08, g.Score / 400.0));
                var hint = g.Items.Select(i => i.IconHint).FirstOrDefault(p => !string.IsNullOrEmpty(p));
                var ico = g.Items.Select(i => i.ExePath).FirstOrDefault(p => !string.IsNullOrEmpty(p) && !PathUtil.IsSystemPath(p) && File.Exists(p));
                g.IconPath = ico ?? hint ?? g.Items.Select(i => i.ExePath).FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            }
            return groups.Values.OrderByDescending(g => g.Score).ThenBy(g => g.Name).ToList();
        }

        static SolidColorBrush Brush(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        static string SafeDir(string p)
        {
            try { return string.IsNullOrEmpty(p) ? null : Path.GetDirectoryName(p); } catch { return null; }
        }

        static string ResolveName(StartupEntry e, List<KeyValuePair<string, string>> apps)
        {
            if (e.Kind == StartupKind.StoreTask || e.Kind == StartupKind.StoreBackground) return e.Name;
            string exe = e.ExePath;
            if (string.IsNullOrEmpty(exe) || PathUtil.IsSystemPath(exe)) return e.Name;
            string n = InstalledApps.Match(apps, exe);
            if (n != null) return n;
            try
            {
                if (File.Exists(exe))
                {
                    var vi = FileVersionInfo.GetVersionInfo(exe);
                    if (!string.IsNullOrWhiteSpace(vi.ProductName)) return vi.ProductName.Trim();
                    if (!string.IsNullOrWhiteSpace(vi.FileDescription)) return vi.FileDescription.Trim();
                }
            }
            catch { }
            return e.Kind == StartupKind.Task || e.Kind == StartupKind.Service ? Path.GetFileNameWithoutExtension(exe) : e.Name;
        }

        // ---------- Aplicar cambios ----------

        public static void SetEnabled(StartupEntry e, bool enabled)
        {
            switch (e.Kind)
            {
                case StartupKind.RunKey:
                case StartupKind.StartupFolder:
                    using (var bk = Base(e.Hive))
                    using (var ak = bk.CreateSubKey(e.ApprovedPath))
                    {
                        var b = new byte[12];
                        b[0] = enabled ? (byte)2 : (byte)3;
                        if (!enabled) Array.Copy(BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc()), 0, b, 4, 8);
                        ak.SetValue(e.ValueName, b, RegistryValueKind.Binary);
                    }
                    break;
                case StartupKind.Task:
                    {
                        dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                        svc.Connect();
                        dynamic task = svc.GetFolder("\\").GetTask(e.TaskPath);
                        task.Enabled = enabled;
                    }
                    break;
                case StartupKind.Service:
                    // El interruptor del grupo: activar = automático; desactivar = manual (si ya está
                    // deshabilitado, se respeta). Para elegir exactamente, se usa SetServiceMode.
                    if (enabled) SetServiceMode(e, 2);
                    else if (e.StartMode == 2) SetServiceMode(e, 3);
                    return;
                case StartupKind.StoreTask:
                    using (var k = Registry.CurrentUser.CreateSubKey(StoreTasksKey + "\\" + e.PackageFamily + "\\" + e.StoreTaskId))
                        k.SetValue("State", enabled ? 2 : 1, RegistryValueKind.DWord); // 1 = desactivada por el usuario
                    break;
                case StartupKind.StoreBackground:
                    using (var k = Registry.CurrentUser.CreateSubKey(BackgroundKey + "\\" + e.PackageFamily))
                    {
                        if (enabled) { k.DeleteValue("Disabled", false); k.DeleteValue("DisabledByUser", false); }
                        else { k.SetValue("Disabled", 1, RegistryValueKind.DWord); k.SetValue("DisabledByUser", 1, RegistryValueKind.DWord); }
                    }
                    break;
            }
            Log.Write((enabled ? "Activado " : "Desactivado ") + e.KindText + ": " + e.Name + " (" + e.Location + ")");
            StartupKeeper.Remember(e, !enabled);
        }

        /// <summary>Tipo de inicio de un servicio: 2 automático, 3 manual, 4 deshabilitado.</summary>
        public static void SetServiceMode(StartupEntry e, int mode)
        {
            // Si estaba en automático, se recuerda si era «retrasado» para poder volver igual
            var saved = DisabledServices();
            bool delayed = e.StartMode == 2 ? e.DelayedAuto : (saved.ContainsKey(e.ServiceName) ? saved[e.ServiceName] : e.DelayedAuto);
            string arg = mode == 2 ? (delayed ? "delayed-auto" : "auto") : mode == 4 ? "disabled" : "demand";
            string output;
            int rc = Proc.Run("sc.exe", "config \"" + e.ServiceName + "\" start= " + arg, out output);
            if (rc != 0) throw new Exception(output.Length > 0 ? output : "sc.exe devolvió " + rc);
            var list = Settings.GetList(ServicesKey).Where(s => !s.StartsWith(e.ServiceName + ":", StringComparison.OrdinalIgnoreCase)).ToList();
            if (mode != 2) list.Add(e.ServiceName + ":" + (delayed ? "1" : "0"));
            Settings.PutList(ServicesKey, list);
            try { Optim.ReleaseOverlaps(new[] { @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + e.ServiceName + @"\Start" }); }
            catch (Exception ex) { Log.Write("Servicios: no se pudo soltar Optimizaciones: " + ex.Message); }
            if (mode != 4) WinTweaks.ReleaseTeleService(e.ServiceName);   // la decisión más reciente manda: Telemetría ya no lo vuelve a deshabilitar
            e.DelayedAuto = delayed;
            e.StartMode = mode;
            Log.Write("Servicio " + e.Name + " (" + e.ServiceName + "): " + StartupEntry.ModeNamesList[mode == 2 ? 0 : mode == 4 ? 2 : 1]);
            StartupKeeper.Remember(e, mode != 2);
        }
    }

    /// <summary>Programas instalados (para poner nombres legibles a los procesos de inicio).</summary>
    static class InstalledApps
    {
        public static List<KeyValuePair<string, string>> Load()
        {
            var list = new List<KeyValuePair<string, string>>();
            var sources = new[]
            {
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };
            foreach (var s in sources)
            {
                try
                {
                    using (var bk = RegistryKey.OpenBaseKey(s.Key, RegistryView.Registry64))
                    using (var u = bk.OpenSubKey(s.Value))
                    {
                        if (u == null) continue;
                        foreach (var sub in u.GetSubKeyNames())
                        {
                            using (var k = u.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string name = Convert.ToString(k.GetValue("DisplayName"));
                                if (string.IsNullOrWhiteSpace(name)) continue;
                                string loc = Convert.ToString(k.GetValue("InstallLocation")).Trim().Trim('"');
                                if (string.IsNullOrEmpty(loc))
                                {
                                    string icon = PathUtil.ExtractPath(Convert.ToString(k.GetValue("DisplayIcon")));
                                    try { loc = string.IsNullOrEmpty(icon) ? null : Path.GetDirectoryName(icon); } catch { loc = null; }
                                }
                                if (string.IsNullOrEmpty(loc) || PathUtil.IsSystemPath(loc)) continue;
                                loc = loc.TrimEnd('\\');
                                if (loc.Count(c => c == '\\') < 2) continue; // demasiado genérica (p. ej. C:\Program Files)
                                if (loc.IndexOf("Package Cache", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                list.Add(new KeyValuePair<string, string>(loc + "\\", name.Trim()));
                            }
                        }
                    }
                }
                catch { }
            }
            return list;
        }

        public static string Match(List<KeyValuePair<string, string>> apps, string exe)
        {
            string best = null;
            int bestLen = 0;
            foreach (var a in apps)
                if (a.Key.Length > bestLen && exe.StartsWith(a.Key, StringComparison.OrdinalIgnoreCase))
                {
                    best = a.Value;
                    bestLen = a.Key.Length;
                }
            return best;
        }
    }
}
