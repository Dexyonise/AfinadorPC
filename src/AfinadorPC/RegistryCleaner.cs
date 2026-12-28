using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace AfinadorPC
{
    class RegIssue
    {
        public RegistryHive Hive;
        public string KeyPath;
        public string ValueName;     // null => se borra la clave entera
        public string Title;
        public string MissingPath;
        public string ApprovedPath;  // entradas de inicio: también su valor en StartupApproved
        public string ApprovedName;

        public bool DeleteKey { get { return ValueName == null; } }
        public string HiveName { get { return Hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER"; } }
        public string FullKey { get { return HiveName + "\\" + KeyPath; } }
    }

    /// <summary>
    /// Claves de registro rotas, en modo conservador: solo se marca una entrada si apunta a una
    /// ruta absoluta, en un disco fijo conectado, que ya no existe. Antes de borrar se exporta
    /// una copia .reg para poder restaurarla.
    /// </summary>
    static class RegistryCleaner
    {
        const string CV = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
        const string CVW = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion";
        const string ApprovedBase = CV + @"\Explorer\StartupApproved\";

        public static List<CleanCategory> Categories()
        {
            return new List<CleanCategory>
            {
                C("uninstall", "Restos en la lista de programas", "Aparecen en «Aplicaciones instaladas», pero ya no queda ni su desinstalador, ni su carpeta, ni su icono."),
                C("startup", "Arranques sin programa", "Órdenes para abrir con Windows un archivo que ya no está."),
                C("apppaths", "Atajos para abrir por nombre", "Entradas «App Paths» de ejecutables que ya no existen."),
                C("applications", "Programas de «Abrir con» que faltan", "Siguen en ese menú aunque se hayan quitado del equipo."),
                C("shareddlls", "Contadores de DLL perdidas", "Cuentan cuántos programas usan una biblioteca que ya no está."),
                C("installerfolders", "Carpetas de Windows Installer que faltan", "Rutas anotadas por instaladores MSI que ya no existen."),
                C("muicache", "Nombres de ejecutables borrados", "Los guarda Windows (MuiCache) para mostrarlos sin abrir el archivo."),
                C("appcompat", "Ajustes de compatibilidad sin uso", "Los que Windows guardó para programas que ya no están."),
                C("fonts", "Letras que faltan", "Fuentes anotadas en Windows cuyo archivo ya no está."),
                C("helpfiles", "Ayudas que faltan", "Archivos de ayuda de programas antiguos que ya no existen."),
                C("openwith", "Extensiones sin su programa", "Tipos de archivo que proponen un programa que ya no está registrado (OpenWithProgids)."),
                C("recentfiles", "Recientes que ya no existen", "Listas de Office, las consolas de Windows y otros programas con archivos borrados o movidos.")
            };
        }

        static CleanCategory C(string key, string name, string desc)
        {
            return new CleanCategory { Key = key, Name = name, Description = desc, DefaultSimple = true, DefaultFull = true, ShowSize = false };
        }

        static RegistryKey Open(RegistryHive h, string path)
        {
            using (var bk = RegistryKey.OpenBaseKey(h, RegistryView.Registry64)) return bk.OpenSubKey(path);
        }

        public static Dictionary<string, List<RegIssue>> Scan()
        {
            var d = new Dictionary<string, List<RegIssue>>();
            d["uninstall"] = Safe(ScanUninstall);
            d["startup"] = Safe(ScanStartup);
            d["apppaths"] = Safe(ScanAppPaths);
            d["applications"] = Safe(ScanApplications);
            d["shareddlls"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                ScanValueNames(l, RegistryHive.LocalMachine, CV + @"\SharedDLLs", n => n);
                ScanValueNames(l, RegistryHive.LocalMachine, CVW + @"\SharedDLLs", n => n);
                return l;
            });
            d["installerfolders"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                ScanValueNames(l, RegistryHive.LocalMachine, CV + @"\Installer\Folders", n => n.TrimEnd('\\'));
                return l;
            });
            d["muicache"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                ScanValueNames(l, RegistryHive.CurrentUser, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", n =>
                {
                    foreach (var suf in new[] { ".FriendlyAppName", ".ApplicationCompany" })
                        if (n.EndsWith(suf, StringComparison.OrdinalIgnoreCase)) return n.Substring(0, n.Length - suf.Length);
                    return null;
                });
                return l;
            });
            d["appcompat"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                ScanValueNames(l, RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", n => n);
                ScanValueNames(l, RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", n => n);
                ScanValueNames(l, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", n => n);
                return l;
            });
            d["fonts"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                string fontsDir = Path.Combine(AppPaths.Windows, "Fonts");
                Func<string, string, string> resolve = (name, data) =>
                {
                    if (string.IsNullOrWhiteSpace(data)) return null;
                    try { return Path.IsPathRooted(data) ? data : Path.Combine(fontsDir, data); } catch { return null; }
                };
                ScanValueData(l, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", resolve);
                ScanValueData(l, RegistryHive.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\Fonts", resolve);
                return l;
            });
            d["helpfiles"] = Safe(() =>
            {
                var l = new List<RegIssue>();
                Func<string, string, string> resolve = (name, data) =>
                {
                    if (string.IsNullOrWhiteSpace(data)) return null;
                    try { return Path.Combine(Environment.ExpandEnvironmentVariables(data.Trim()), name); } catch { return null; }
                };
                ScanValueData(l, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\Help", resolve);
                ScanValueData(l, RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\Help", resolve);
                return l;
            });
            d["openwith"] = Safe(ScanOpenWith);
            d["recentfiles"] = Safe(ScanRecentFiles);
            return d;
        }

        // ---- «Abrir con» por tipo de archivo ----

        static bool ProgIdExists(string progId)
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                foreach (var hive in new[] { RegistryHive.ClassesRoot, RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                {
                    try
                    {
                        string path = hive == RegistryHive.ClassesRoot ? progId : @"Software\Classes\" + progId;
                        using (var bk = RegistryKey.OpenBaseKey(hive, view))
                        using (var k = bk.OpenSubKey(path))
                            if (k != null) return true;
                    }
                    catch { return true; } // ante la duda, no se marca
                }
            return false;
        }

        static List<RegIssue> ScanOpenWith()
        {
            var list = new List<RegIssue>();
            var roots = new[]
            {
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, @"Software\Classes"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, @"SOFTWARE\Classes"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, CV + @"\Explorer\FileExts")
            };
            var cache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in roots)
            {
                using (var root = Open(r.Key, r.Value))
                {
                    if (root == null) continue;
                    bool fileExts = r.Value.EndsWith("FileExts");
                    foreach (var ext in root.GetSubKeyNames())
                    {
                        if (!fileExts && !ext.StartsWith(".")) continue;
                        string sub = ext + @"\OpenWithProgids";
                        using (var k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            foreach (var vn in k.GetValueNames())
                            {
                                if (string.IsNullOrWhiteSpace(vn)) continue;
                                bool ok;
                                if (!cache.TryGetValue(vn, out ok)) { ok = ProgIdExists(vn); cache[vn] = ok; }
                                if (!ok)
                                    list.Add(new RegIssue { Hive = r.Key, KeyPath = r.Value + "\\" + sub, ValueName = vn, Title = ext + "  →  " + vn, MissingPath = "tipo «" + vn + "» no registrado" });
                            }
                        }
                    }
                }
            }
            return list;
        }

        // ---- Listas de archivos recientes de programas ----

        static readonly HashSet<string> MruKeyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Recent File List", "Recent Files", "RecentFiles", "File MRU", "Place MRU", "Recent Folder List" };
        static readonly HashSet<string> MruSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Classes", "Policies", "Wow6432Node" };

        static List<RegIssue> ScanRecentFiles()
        {
            var list = new List<RegIssue>();
            using (var sw = Open(RegistryHive.CurrentUser, "Software"))
                if (sw != null) FindMru(sw, "Software", 0, list);
            return list;
        }

        static void FindMru(RegistryKey k, string path, int depth, List<RegIssue> list)
        {
            if (depth > 6) return;
            string[] subs;
            try { subs = k.GetSubKeyNames(); } catch { return; }
            foreach (var s in subs)
            {
                if (depth == 0 && MruSkip.Contains(s)) continue;
                try
                {
                    using (var c = k.OpenSubKey(s))
                    {
                        if (c == null) continue;
                        string p = path + "\\" + s;
                        if (MruKeyNames.Contains(s)) ScanMruValues(c, p, list);
                        else FindMru(c, p, depth + 1, list);
                    }
                }
                catch { }
            }
        }

        static void ScanMruValues(RegistryKey k, string path, List<RegIssue> list)
        {
            foreach (var vn in k.GetValueNames())
            {
                if (string.IsNullOrEmpty(vn) || vn.StartsWith("FOLDERID_", StringComparison.OrdinalIgnoreCase) || vn.StartsWith("Max", StringComparison.OrdinalIgnoreCase)) continue;
                if (k.GetValueKind(vn) != RegistryValueKind.String && k.GetValueKind(vn) != RegistryValueKind.ExpandString) continue;
                string data = Convert.ToString(k.GetValue(vn)).Trim();
                int star = data.LastIndexOf('*');       // formato de Office: "[F…][T…][O…]*C:\ruta"
                if (star >= 0) data = data.Substring(star + 1);
                data = data.Trim().Trim('"');
                if (data.Length < 4 || data[1] != ':' || data[2] != Path.DirectorySeparatorChar) continue; // solo rutas locales absolutas
                if (PathUtil.Missing(data))
                    list.Add(new RegIssue { Hive = RegistryHive.CurrentUser, KeyPath = path, ValueName = vn, Title = SafeName(data), MissingPath = data });
            }
        }

        /// <summary>Como ScanValueNames, pero la ruta se calcula a partir del nombre y del dato del valor.</summary>
        static void ScanValueData(List<RegIssue> list, RegistryHive h, string path, Func<string, string, string> toPath)
        {
            using (var k = Open(h, path))
            {
                if (k == null) return;
                foreach (var vn in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(vn)) continue;
                    string p = toPath(vn, Convert.ToString(k.GetValue(vn)));
                    if (p != null && PathUtil.Missing(p))
                        list.Add(new RegIssue { Hive = h, KeyPath = path, ValueName = vn, Title = vn, MissingPath = p });
                }
            }
        }

        static List<RegIssue> Safe(Func<List<RegIssue>> f)
        {
            try { return f(); }
            catch (Exception ex) { Log.Write("Registro: " + ex.Message); return new List<RegIssue>(); }
        }

        static void ScanValueNames(List<RegIssue> list, RegistryHive h, string path, Func<string, string> nameToPath)
        {
            using (var k = Open(h, path))
            {
                if (k == null) return;
                foreach (var vn in k.GetValueNames())
                {
                    string p = nameToPath(vn);
                    if (p != null && PathUtil.Missing(p))
                        list.Add(new RegIssue { Hive = h, KeyPath = path, ValueName = vn, Title = SafeName(p), MissingPath = p });
                }
            }
        }

        static string SafeName(string p)
        {
            try { string n = Path.GetFileName(p.TrimEnd('\\')); return string.IsNullOrEmpty(n) ? p : n; } catch { return p; }
        }

        static List<RegIssue> ScanUninstall()
        {
            var list = new List<RegIssue>();
            var sources = new[]
            {
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, CV + @"\Uninstall"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, CVW + @"\Uninstall"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, CV + @"\Uninstall")
            };
            foreach (var s in sources)
            {
                using (var u = Open(s.Key, s.Value))
                {
                    if (u == null) continue;
                    foreach (var sub in u.GetSubKeyNames())
                    {
                        using (var k = u.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string us = Convert.ToString(k.GetValue("UninstallString"));
                            if (string.IsNullOrWhiteSpace(us)) continue;
                            if (us.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (us.IndexOf("Package Cache", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            string exe = PathUtil.ExtractPath(us);
                            if (!PathUtil.Missing(exe)) continue;
                            string loc = Convert.ToString(k.GetValue("InstallLocation")).Trim().Trim('"');
                            if (!string.IsNullOrEmpty(loc) && !PathUtil.Missing(loc)) continue;
                            string icon = PathUtil.ExtractPath(Convert.ToString(k.GetValue("DisplayIcon")));
                            if (icon != null && !PathUtil.Missing(icon)) continue;
                            string name = Convert.ToString(k.GetValue("DisplayName"));
                            list.Add(new RegIssue
                            {
                                Hive = s.Key, KeyPath = s.Value + "\\" + sub,
                                Title = string.IsNullOrWhiteSpace(name) ? sub : name, MissingPath = exe
                            });
                        }
                    }
                }
            }
            return list;
        }

        static List<RegIssue> ScanStartup()
        {
            var list = new List<RegIssue>();
            var sources = new[]
            {
                new object[] { RegistryHive.CurrentUser, CV + @"\Run", "Run" },
                new object[] { RegistryHive.LocalMachine, CV + @"\Run", "Run" },
                new object[] { RegistryHive.LocalMachine, CVW + @"\Run", "Run32" }
            };
            foreach (var s in sources)
            {
                var h = (RegistryHive)s[0];
                string path = (string)s[1];
                using (var k = Open(h, path))
                {
                    if (k == null) continue;
                    foreach (var vn in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(vn)) continue;
                        string p = PathUtil.ExtractPath(Convert.ToString(k.GetValue(vn)));
                        if (!PathUtil.Missing(p)) continue;
                        list.Add(new RegIssue
                        {
                            Hive = h, KeyPath = path, ValueName = vn, Title = vn, MissingPath = p,
                            ApprovedPath = ApprovedBase + (string)s[2], ApprovedName = vn
                        });
                    }
                }
            }
            return list;
        }

        static List<RegIssue> ScanAppPaths()
        {
            var list = new List<RegIssue>();
            var sources = new[]
            {
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, CV + @"\App Paths"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.LocalMachine, CVW + @"\App Paths"),
                new KeyValuePair<RegistryHive, string>(RegistryHive.CurrentUser, CV + @"\App Paths")
            };
            foreach (var s in sources)
            {
                using (var ap = Open(s.Key, s.Value))
                {
                    if (ap == null) continue;
                    foreach (var sub in ap.GetSubKeyNames())
                    {
                        using (var k = ap.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            string p = PathUtil.ExtractPath(Convert.ToString(k.GetValue("")));
                            if (PathUtil.Missing(p))
                                list.Add(new RegIssue { Hive = s.Key, KeyPath = s.Value + "\\" + sub, Title = sub, MissingPath = p });
                        }
                    }
                }
            }
            return list;
        }

        static List<RegIssue> ScanApplications()
        {
            var list = new List<RegIssue>();
            const string path = @"Software\Classes\Applications";
            using (var apps = Open(RegistryHive.CurrentUser, path))
            {
                if (apps == null) return list;
                foreach (var sub in apps.GetSubKeyNames())
                {
                    using (var shell = apps.OpenSubKey(sub + @"\shell"))
                    {
                        if (shell == null) continue;
                        bool anyOk = false;
                        string missing = null;
                        foreach (var verb in shell.GetSubKeyNames())
                        {
                            using (var c = shell.OpenSubKey(verb + @"\command"))
                            {
                                if (c == null) continue;
                                string p = PathUtil.ExtractPath(Convert.ToString(c.GetValue("")));
                                if (PathUtil.Missing(p)) missing = p; else anyOk = true;
                            }
                        }
                        if (!anyOk && missing != null)
                            list.Add(new RegIssue { Hive = RegistryHive.CurrentUser, KeyPath = path + "\\" + sub, Title = sub, MissingPath = missing });
                    }
                }
            }
            return list;
        }

        public static ScanResult ToResult(List<RegIssue> issues)
        {
            var r = new ScanResult { Payload = issues, Count = issues.Count };
            r.Details = issues.Take(300).Select(i => new DetailLine
            {
                Text = i.Title,
                Sub = "Falta: " + i.MissingPath + "   ·   " + i.FullKey + (i.DeleteKey ? "" : "  →  " + i.ValueName)
            }).ToList();
            return r;
        }

        // ---- Borrado (sin copia de seguridad, a petición del usuario) y restauración de copias antiguas ----

        public static void Clean(List<RegIssue> issues, out int ok, out int fail)
        {
            ok = 0;
            fail = 0;
            int done = 0;
            foreach (var i in issues)
            {
                Work.Step(++done, issues.Count);
                try
                {
                    Delete(i);
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    Log.Write("No se pudo borrar " + i.FullKey + " " + i.ValueName + ": " + ex.Message);
                }
            }
            Log.Write("Registro: " + ok + " entradas eliminadas, " + fail + " fallos.");
        }

        static void Delete(RegIssue i)
        {
            using (var bk = RegistryKey.OpenBaseKey(i.Hive, RegistryView.Registry64))
            {
                if (i.DeleteKey)
                {
                    int idx = i.KeyPath.LastIndexOf('\\');
                    using (var parent = bk.OpenSubKey(i.KeyPath.Substring(0, idx), true))
                        if (parent != null) parent.DeleteSubKeyTree(i.KeyPath.Substring(idx + 1), false);
                }
                else
                {
                    using (var k = bk.OpenSubKey(i.KeyPath, true))
                        if (k != null) k.DeleteValue(i.ValueName, false);
                }
                if (i.ApprovedPath != null)
                    using (var a = bk.OpenSubKey(i.ApprovedPath, true))
                        if (a != null) a.DeleteValue(i.ApprovedName, false);
            }
        }

        /// <summary>Cambia HKEY_CURRENT_USER por HKEY_USERS\SID en las claves de un .reg (no en los valores).</summary>
        static string ForUser(string reg, string sid)
        {
            return System.Text.RegularExpressions.Regex.Replace(reg, @"^(\[-?)HKEY_CURRENT_USER(?=[\\\]])", m => m.Groups[1].Value + @"HKEY_USERS\" + sid,
                System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        public static bool Restore(string file, out string output)
        {
            string import = file, temp = null;
            int rc;
            try
            {
                if (TargetUser.Redirected)
                {
                    // reg.exe no hereda la redirección de HKCU: se importa una copia que apunta al usuario de la sesión.
                    // Va en el Temp de la cuenta del proceso, donde el usuario estándar no puede cambiarla.
                    string dir = Path.Combine(TargetUser.OwnProfile, @"AppData\Local\Temp");
                    Directory.CreateDirectory(dir);
                    temp = Path.Combine(dir, "AfinadorPC-" + Guid.NewGuid().ToString("N") + ".reg");
                    string reg = File.ReadAllText(file, Encoding.Default); // con BOM se detecta UTF-16; el formato antiguo es ANSI
                    File.WriteAllText(temp, ForUser(reg, TargetUser.Sid), reg.StartsWith("REGEDIT4") ? Encoding.Default : Encoding.Unicode);
                    import = temp;
                }
                rc = Proc.Run("reg.exe", "import \"" + import + "\" /reg:64", out output);
            }
            catch (Exception ex) { rc = -1; output = ex.Message; }
            finally { if (temp != null) FileScan.TryDelete(temp); }
            Log.Write("Restaurada copia de registro " + file + " (código " + rc + ")");
            return rc == 0;
        }
    }
}
