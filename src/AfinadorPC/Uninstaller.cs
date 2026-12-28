using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AfinadorPC
{
    // «Desinstalar programas», en un clic:
    //   1. cierre del programa si está abierto;
    //   2. su desinstalador, sin ventanas cuando se sabe cómo (MSI, Inno Setup, NSIS, Chromium, QuietUninstallString);
    //      si no, el normal, esperando a que terminen todos sus procesos;
    //   3. restos: su carpeta, carpetas con su nombre en Archivos de programa,
    //      ProgramData y AppData, sus claves en Software, accesos directos, arranque, App Paths, tareas y servicios
    //      que apunten a su carpeta. Nunca lo que use otro programa que siga instalado.
    //      Se borra directamente, sin papelera ni copia del registro.
    //   4. apps de Windows/Store (AppX): para todos los usuarios, también la copia aprovisionada y sus datos.

    public class UninstEntry : Obs
    {
        public string Kind;                 // prog | appx
        public string Name { get; set; }
        public string Publisher, Version, Location, UninstallCmd, QuietCmd, KeyPath, KeyName, IconPath;
        public bool Msi, Inno, LocationDeclared;
        /// <summary>Acceso web instalado desde un navegador (Brave, Chrome, Edge): lo quita el navegador; sin restos que buscar.</summary>
        public bool WebApp { get { return UninstallCmd != null && UninstallCmd.IndexOf("--uninstall-app-id", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public long SizeKB;
        public DateTime? Installed;
        // AppX
        public string PkgName, Family;
        public List<string> FullNames = new List<string>();
        public bool Provisioned;

        public string SubText { get; set; }
        public string Note { get; set; }
        public Visibility NoteVis { get { return string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible; } }
        ImageSource _icon;
        public ImageSource Icon { get { return _icon; } set { Set(ref _icon, value); } }
        public string Letter { get { return string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpper(); } }
        public Visibility LetterVis { get { return _icon == null ? Visibility.Visible : Visibility.Collapsed; } }
        public void IconReady() { Raise("LetterVis"); }
        public string Search { get { return (Name + " " + Publisher).ToLowerInvariant(); } }
    }

    public class UninstResult
    {
        public bool Done, Cancelled;
        public string Message;
        public List<string> Removed = new List<string>();
        public List<string> Skipped = new List<string>();
        internal List<string> Touched = new List<string>();    // lo borrado, para limpiar después las carpetas que queden vacías     // carpetas grandes que no se borraron solas
    }

    static class Uninstaller
    {
        static string PowerShell { get { return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"); } }

        // ---------------- Lista de programas ----------------

        static readonly string[] HiddenNames = { "Microsoft Edge", "Microsoft Edge WebView2 Runtime", "Microsoft Edge Update" };

        static readonly string[] UninstallRoots =
        {
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        public static List<UninstEntry> ScanPrograms()
        {
            var list = new List<UninstEntry>();
            foreach (var root in UninstallRoots)
            {
                string sub; var hive = Hive(root, out sub);
                try
                {
                    using (hive)
                    using (var u = hive.OpenSubKey(sub))
                    {
                        if (u == null) continue;
                        foreach (var kn in u.GetSubKeyNames())
                        {
                            try
                            {
                                using (var k = u.OpenSubKey(kn))
                                {
                                    if (k == null) continue;
                                    string name = Str(k, "DisplayName"), cmd = Str(k, "UninstallString");
                                    if (name == null || cmd == null) continue;
                                    if (Convert.ToInt32(k.GetValue("SystemComponent", 0)) == 1) continue;
                                    if (Str(k, "ParentKeyName") != null) continue;
                                    string rt = Str(k, "ReleaseType") ?? "";
                                    if (Regex.IsMatch(rt, "Update|Hotfix", RegexOptions.IgnoreCase)) continue;
                                    if (HiddenNames.Any(h => name.Equals(h, StringComparison.OrdinalIgnoreCase))) continue;
                                    var e = new UninstEntry
                                    {
                                        Kind = "prog", Name = name.Trim(), Publisher = Str(k, "Publisher"), Version = Str(k, "DisplayVersion"),
                                        UninstallCmd = cmd, QuietCmd = Str(k, "QuietUninstallString"), KeyPath = root + "\\" + kn, KeyName = kn,
                                        Msi = Convert.ToInt32(k.GetValue("WindowsInstaller", 0)) == 1 || cmd.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0,
                                        Inno = kn.EndsWith("_is1", StringComparison.OrdinalIgnoreCase)
                                    };
                                    try { e.SizeKB = Convert.ToInt64(k.GetValue("EstimatedSize", 0)); } catch { }
                                    string d = Str(k, "InstallDate");
                                    DateTime dt;
                                    if (d != null && DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out dt)) e.Installed = dt;
                                    string loc = Str(k, "InstallLocation");
                                    if (loc != null) { loc = loc.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\'); e.LocationDeclared = true; }
                                    string icon = PathUtil.ExtractPath(Str(k, "DisplayIcon"));
                                    if (string.IsNullOrEmpty(loc))
                                    {
                                        // Sin carpeta declarada: la del desinstalador o la del icono (se comprueba el nombre antes de borrarla)
                                        string ux = e.Msi ? null : PathUtil.ExtractPath(cmd);
                                        foreach (var c in new[] { ux, icon })
                                            if (!string.IsNullOrEmpty(c) && Path.IsPathRooted(c))
                                            {
                                                try { loc = Path.GetDirectoryName(c); break; } catch { }
                                            }
                                    }
                                    e.Location = string.IsNullOrEmpty(loc) ? null : loc;
                                    e.IconPath = icon != null && File.Exists(icon) ? icon : null;
                                    list.Add(e);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Desinstalar: " + root + ": " + ex.Message); }
            }
            // Duplicados (mismo nombre y versión en 32 y 64 bits)
            list = list.GroupBy(e => e.Name + "|" + e.Version, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            foreach (var e in list)
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(e.Publisher)) parts.Add(e.Publisher.Trim());
                if (!string.IsNullOrEmpty(e.Version)) parts.Add("versión " + e.Version.Trim());
                if (e.SizeKB > 0) parts.Add(Fmt.Size(e.SizeKB * 1024));
                if (e.Installed.HasValue) parts.Add("instalado el " + e.Installed.Value.ToString("d/M/yyyy"));
                e.SubText = string.Join("  ·  ", parts);
                if (Regex.IsMatch(e.Name, @"Visual C\+\+|\.NET|Runtime|Redistributable|\bDriver(\s+[\d.]+)?$|Controlador|\bSDK\b", RegexOptions.IgnoreCase))
                    e.Note = "Componente que puede necesitar otros programas o el hardware: quítalo solo si sabes que no se usa.";
                if (!e.Msi && !e.Inno && e.QuietCmd == null && !IsChromium(e.UninstallCmd))
                    e.Note = (e.Note == null ? "" : e.Note + " ") + "Abre su propio desinstalador: sigue sus pasos y la app limpia los restos al terminar.";
                if (e.IconPath != null) e.Icon = IconUtil.FromFile(e.IconPath);
            }
            return list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static bool IsChromium(string cmd)
        {
            return cmd != null && cmd.IndexOf("setup.exe", StringComparison.OrdinalIgnoreCase) >= 0 && cmd.IndexOf("--uninstall", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---------------- Lista de apps de Windows y de la Store ----------------

        /// <summary>Paquetes que no se ofrecen: los necesita Windows o la propia app (winget), son idioma o códecs,
        /// o ya tienen su acción en «Ajustes de Windows» (Widgets y Copilot).</summary>
        static readonly string[] ProtectedPkgs =
        {
            "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI",
            "Microsoft.VCLibs*", "Microsoft.UI.Xaml*", "Microsoft.NET.*", "Microsoft.WindowsAppRuntime*", "Microsoft.Services.Store.Engagement",
            "Microsoft.LanguageExperiencePack*", "Microsoft.*Extension", "Microsoft.*Extensions", "Microsoft.ApplicationCompatibilityEnhancements",
            "Microsoft.WidgetsPlatformRuntime", "MicrosoftWindows.Client.WebExperience", "Microsoft.StartExperiencesApp",
            "Microsoft.Copilot", "Microsoft.MicrosoftOfficeHub", "Microsoft.Winget.Source", "MicrosoftCorporationII.WinAppRuntime*",
            "Microsoft.WindowsTerminal",
            // Partes de Windows o de programas normales (se quitan con su programa, desde «Programas»)
            "Microsoft.MicrosoftEdge.Stable", "Microsoft.Edge.*", "Microsoft.Ink.Handwriting*", "Microsoft.Winget.*", "MicrosoftCorporationII.WinML.*",
            "Microsoft.VisualStudioCode", "Microsoft.Office.*", "Microsoft.OfficePushNotificationUtility", "Microsoft.M365Companions", "aimgr",
            "Microsoft.OneDriveSync", "WinRAR.ShellExtension", "Kaspersky.*", "NVIDIACorp.NVIDIAControlPanel"
        };

        static readonly Dictionary<string, string> PkgNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Microsoft.XboxIdentityProvider", "Lo usan los juegos que inician sesión con Xbox." },
            { "Microsoft.GamingApp", "Necesaria para Game Pass y los juegos de la app Xbox." },
            { "Microsoft.XboxGamingOverlay", "Es la Game Bar (Win+G): capturas y grabación de juegos." },
            { "Microsoft.ScreenSketch", "Es la Herramienta Recortes (Win+Mayús+S)." },
            { "Microsoft.WindowsNotepad", "Es el Bloc de notas." },
            { "Microsoft.Paint", "Es Paint." },
            { "Microsoft.Windows.Photos", "Es la app Fotos: el visor de imágenes por defecto." },
            { "Microsoft.WindowsCalculator", "Es la Calculadora." }
        };

        static bool Like(string name, string pat)
        {
            return Regex.IsMatch(name, "^" + Regex.Escape(pat).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
        }

        public static List<UninstEntry> ScanApps()
        {
            var res = new List<UninstEntry>();
            string o;
            string ps = "$ErrorActionPreference='SilentlyContinue'; " +
                        "$prov = @(Get-AppxProvisionedPackage -Online | ForEach-Object DisplayName); " +
                        "Get-AppxPackage -AllUsers | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | " +
                        "ForEach-Object { ($_.Name, $_.PackageFullName, $_.PackageFamilyName, $_.Version, $_.SignatureKind, $_.InstallLocation, [int]($prov -contains $_.Name)) -join \"`t\" }";
            Proc.Run(PowerShell, "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps)), out o, 120000);
            var store = StoreApps.Load();
            foreach (var line in (o ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var f = line.Split('\t');
                if (f.Length < 7) continue;
                string name = f[0];
                if (ProtectedPkgs.Any(p => Like(name, p))) continue;
                var e = res.FirstOrDefault(x => x.PkgName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (e == null)
                {
                    StoreApps.Info si;
                    store.TryGetValue(f[2], out si);
                    e = new UninstEntry
                    {
                        Kind = "appx", PkgName = name, Family = f[2], Version = f[3], Provisioned = f[6] == "1",
                        Name = si != null ? si.DisplayName : StoreApps.FallbackName(f[2]), Publisher = f[4] == "Store" ? "Microsoft Store" : f[4]
                    };
                    e.SubText = (e.Provisioned ? "Viene con Windows" : "Instalada desde la Store u otra fuente") + "  ·  " + name + "  ·  versión " + e.Version;
                    string note;
                    if (PkgNotes.TryGetValue(name, out note)) e.Note = note;
                    if (si != null) { var logo = StoreApps.FindLogo(si); if (logo != null) e.Icon = IconUtil.FromFile(logo); }
                    res.Add(e);
                }
                if (!e.FullNames.Contains(f[1])) e.FullNames.Add(f[1]);
                if (f[6] == "1") e.Provisioned = true;
            }
            return res.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // ---------------- Confirmación ----------------

        public static string ConfirmText(UninstEntry e)
        {
            var sb = new StringBuilder();
            if (e.Kind == "appx")
            {
                sb.Append("Se quitará «" + e.Name + "» para todos los usuarios del equipo");
                sb.Append(e.Provisioned ? ", también la copia que Windows guarda para instalarla en cuentas nuevas," : "");
                sb.Append(" y se borrarán sus datos.\n\nSe puede volver a instalar desde Microsoft Store.");
            }
            else
            {
                sb.Append("Se desinstalará «" + e.Name + "» y se borrarán sus restos: su carpeta, sus datos y ajustes, accesos directos, arranque, tareas y servicios.\n\n");
                sb.Append("Si está abierto, se cerrará. Lo que se borra no pasa por la papelera ni se guarda copia: no se puede deshacer.");
            }
            if (!string.IsNullOrEmpty(e.Note)) sb.Append("\n\nAviso: " + e.Note);
            sb.Append("\n\n¿Continuar?");
            return sb.ToString();
        }

        // ---------------- Desinstalar ----------------

        /// <summary>
        /// Desinstala y limpia los restos. askFinished se llama (en el hilo de la interfaz) si el desinstalador
        /// terminó pero el programa sigue registrado: true = el usuario dice que ya acabó, false = lo canceló.
        /// askForce: el desinstalador no existe o no quitó el programa; true = borrarlo igualmente («forzado»).
        /// </summary>
        public static UninstResult Uninstall(UninstEntry e, Action<string> status, Func<bool> askFinished, Func<string, bool> askForce)
        {
            var r = new UninstResult();
            try
            {
                if (e.Kind == "appx") UninstallAppx(e, r, status);
                else UninstallProgram(e, r, status, askFinished, askForce);
            }
            catch (Exception ex)
            {
                Log.Write("Desinstalar «" + e.Name + "»: " + ex);
                r.Message = "No se pudo completar: " + ex.Message;
            }
            Log.Write("Desinstalar «" + e.Name + "»: " + (r.Message ?? "") + " Restos quitados: " + r.Removed.Count + ".");
            return r;
        }

        static void UninstallProgram(UninstEntry e, UninstResult r, Action<string> status, Func<bool> askFinished, Func<string, bool> askForce)
        {
            // Lo que usan los demás programas (para no tocarlo nunca)
            var others = ScanPrograms().Where(x => !x.KeyPath.Equals(e.KeyPath, StringComparison.OrdinalIgnoreCase)).ToList();

            status("Cerrando «" + e.Name + "» si está abierto…");
            if (!e.WebApp && SafeFolder(e, others) != null) KillUnder(e.Location);

            string exe, args;
            bool silent = SilentCommand(e, out exe, out args);
            bool exists = exe != null && (!Path.IsPathRooted(exe) || File.Exists(exe));
            bool forced = false;
            string safe = SafeFolder(e, others);
            string forceInfo = safe != null ? "Se borrará su carpeta «" + safe + "» (" + Fmt.Size(DirSize(safe)) + ") con todo lo que tenga." : "Su carpeta no se borrará entera (la comparte o no se sabe cuál es).";
            if (!exists)
            {
                if (!askForce(forceInfo)) { r.Cancelled = true; r.Message = "Cancelado: su desinstalador ya no existe."; return; }
                forced = true;
            }
            else
            {
                status(silent ? "Desinstalando «" + e.Name + "»…" : "Sigue los pasos del desinstalador de «" + e.Name + "»…");
                int code = RunTree(exe, args);
                Log.Write("Desinstalar «" + e.Name + "»: " + exe + " " + args + " → código " + code);
                // Algunos quitan su registro un poco después
                for (int i = 0; i < 20 && KeyExists(e.KeyPath); i++) Thread.Sleep(1000);
                if (KeyExists(e.KeyPath))
                {
                    if (!silent && !askFinished()) { r.Cancelled = true; r.Message = "Cancelado en su desinstalador: no se ha borrado nada."; return; }
                    for (int i = 0; i < 5 && KeyExists(e.KeyPath); i++) Thread.Sleep(1000);
                }
                if (KeyExists(e.KeyPath))
                {
                    if (!askForce(forceInfo)) { r.Cancelled = true; r.Message = "El desinstalador no lo quitó; no se ha borrado nada."; return; }
                    forced = true;
                }
            }
            if (e.WebApp) { r.Done = true; r.Message = "Quitada del navegador."; return; }
            status("Buscando y borrando los restos de «" + e.Name + "»…");
            CleanLeftovers(e, others, r, forced);
            r.Done = true;
            int n = r.Removed.Count - r.Skipped.Count;
            r.Message = (forced ? "Eliminado a la fuerza" : "Desinstalado") + (n > 0 ? "; restos quitados: " + n + "." : "; no quedaron restos.") +
                        (r.Skipped.Count > 0 ? " No se borró por su tamaño (revísala tú): " + string.Join(", ", r.Skipped) + "." : "");
        }

        /// <summary>Orden sin ventanas si se conoce el tipo de instalador. Si no, la normal.</summary>
        static bool SilentCommand(UninstEntry e, out string exe, out string args)
        {
            if (e.Msi)
            {
                var m = Regex.Match(e.KeyName + " " + e.UninstallCmd, @"\{[0-9A-Fa-f\-]{36}\}");
                if (m.Success) { exe = Path.Combine(Environment.SystemDirectory, "msiexec.exe"); args = "/x " + m.Value + " /qn /norestart"; return true; }
            }
            if (e.QuietCmd != null) { Split(e.QuietCmd, out exe, out args); return true; }
            Split(e.UninstallCmd, out exe, out args);
            if (e.Inno) { args += " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART"; return true; }
            if (IsChromium(e.UninstallCmd)) { args += " --force-uninstall"; return true; }
            if (exe != null && IsNsis(exe)) { args += " /S"; return true; }
            return false;
        }

        static void Split(string cmd, out string exe, out string args)
        {
            exe = PathUtil.ExtractPath(cmd);
            string s = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (exe == null) { args = ""; return; }
            int i = s.IndexOf(exe, StringComparison.OrdinalIgnoreCase);
            args = i >= 0 ? s.Substring(i + exe.Length).TrimStart('"').Trim() : "";
        }

        static bool IsNsis(string exe)
        {
            try
            {
                if (!File.Exists(exe) || new FileInfo(exe).Length > 20 * 1024 * 1024) return false;
                var b = File.ReadAllBytes(exe);
                return Encoding.ASCII.GetString(b).IndexOf("Nullsoft", StringComparison.Ordinal) >= 0;
            }
            catch { return false; }
        }

        /// <summary>Ejecuta y espera a que terminen el proceso y todos los que lance (muchos desinstaladores
        /// se copian a %TEMP% y siguen desde ahí). Máximo 30 minutos.</summary>
        static int RunTree(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false };
            try { if (Path.IsPathRooted(exe)) psi.WorkingDirectory = Path.GetDirectoryName(exe); } catch { }
            using (var p = Process.Start(psi))
            {
                var tree = new HashSet<int> { p.Id };
                var start = DateTime.Now;
                int code = -1;
                while ((DateTime.Now - start).TotalMinutes < 30)
                {
                    Thread.Sleep(700);
                    bool alive = false;
                    try
                    {
                        using (var s = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process"))
                            foreach (ManagementObject mo in s.Get())
                                using (mo)
                                {
                                    int pid = Convert.ToInt32(mo["ProcessId"]), ppid = Convert.ToInt32(mo["ParentProcessId"]);
                                    if (tree.Contains(ppid) && pid != ppid) tree.Add(pid);
                                    if (tree.Contains(pid)) alive = true;
                                }
                    }
                    catch { alive = !p.HasExited; }
                    if (!alive) break;
                }
                try { if (p.HasExited) code = p.ExitCode; } catch { }
                return code;
            }
        }

        static void KillUnder(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me) continue;
                    string path = Native.ProcessPath(p.Id);
                    if (path != null && PathUtil.IsUnder(path, dir)) { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        // ---------------- Restos ----------------

        /// <summary>Nombres demasiado genéricos para borrar una carpeta o clave solo por llamarse así.</summary>
        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "microsoft", "windows", "common files", "microsoft shared", "intel", "amd", "nvidia", "nvidia corporation", "google", "apple", "mozilla",
            "packages", "temp", "tmp", "programs", "installer", "uninstall", "setup", "update", "updater", "app", "apps", "application", "data",
            "users", "public", "default", "steam", "steamapps", "common", "program files", "programdata", "local", "roaming", "locallow", "classes",
            "policies", "wow6432node", "software", "system", "system32", "drivers", "x64", "x86", "bin", "launcher", "games", "game", "tools",
            "oem", "realtek", "logitech", "autodesk", "adobe", "client", "service", "services", "runtime", "documents", "downloads", "desktop",
            "start menu", "startup", "cache", "config", "settings", "logs", "crashpad", "electron", "java", "python", "node", "plugins", "driver",
            "microsoft corporation", "the", "free", "pro", "player", "studio", "manager", "helper", "agent", "support", "help", "online",
            "epic games", "riot games", "ubisoft", "ea games", "electronic arts", "origin games", "gog galaxy", "battle.net", "blizzard entertainment",
            "steamlibrary", "xboxgames", "windowsapps", "package cache", "installshield installation information"
        };

        /// <summary>Nombre sin versión ni arquitectura: «WinRAR 7.23 (64-bit)» → «WinRAR».</summary>
        static string CleanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = Regex.Replace(s, @"\((x64|x86|64-bit|32-bit|64 bits|32 bits|amd64|arm64)\)", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+v?\d+(\.\d+)+.*$", "");
            s = Regex.Replace(s, @"[™®©]", "");
            return s.Trim(' ', '-', '_', '.');
        }

        static string CleanPublisher(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = Regex.Replace(s, @"[,\.]?\s+(Inc|Ltd|LLC|GmbH|Corporation|Corp|Co|S\.?A|AG|Limited|Software|Technologies)\.?$", "", RegexOptions.IgnoreCase);
            return s.Trim(' ', ',', '.');
        }

        static bool Usable(string n) { return !string.IsNullOrEmpty(n) && n.Length >= 3 && !Generic.Contains(n) && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !Regex.IsMatch(n, @"^\{?[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}\}?$"); }

        static string Squash(string s) { return Regex.Replace(s ?? "", @"[^\p{L}\p{N}]", "").ToLowerInvariant(); }

        /// <summary>¿El nombre de la carpeta se parece al del programa? (para carpetas que no declaró el instalador)</summary>
        static bool NameMatches(string folder, IEnumerable<string> names)
        {
            string f = Squash(folder);
            if (f.Length < 3) return false;
            foreach (var n in names)
            {
                string q = Squash(n);
                if (q.Length < 3) continue;
                if (f == q || (f.Length >= 4 && q.Contains(f)) || (q.Length >= 4 && f.Contains(q))) return true;
            }
            return false;
        }

        /// <summary>Carpetas que nunca se borran enteras.</summary>
        static List<string> ProtectedDirs()
        {
            var l = new List<string>
            {
                AppPaths.Windows, AppPaths.ProgramFiles, AppPaths.ProgramFilesX86, AppPaths.ProgramData, AppPaths.Roaming, AppPaths.Local, AppPaths.LocalLow,
                Path.Combine(AppPaths.Local, "Programs"), Path.Combine(AppPaths.Local, "Temp"), AppPaths.Temp,
                Path.Combine(AppPaths.ProgramFiles, "Common Files"), Path.Combine(AppPaths.ProgramFilesX86, "Common Files"),
                UserDirs.Get(Environment.SpecialFolder.UserProfile), Path.GetDirectoryName(UserDirs.Get(Environment.SpecialFolder.UserProfile)),
                UserDirs.Get(Environment.SpecialFolder.MyDocuments), UserDirs.Get(Environment.SpecialFolder.DesktopDirectory),
                UserDirs.Get(Environment.SpecialFolder.CommonDesktopDirectory), UserDirs.Get(Environment.SpecialFolder.StartMenu),
                UserDirs.Get(Environment.SpecialFolder.CommonStartMenu), UserDirs.Get(Environment.SpecialFolder.Programs),
                UserDirs.Get(Environment.SpecialFolder.CommonPrograms), Path.Combine(UserDirs.Get(Environment.SpecialFolder.UserProfile), "Downloads"),
                AppPaths.DataDir, Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location)
            };
            return l.Where(x => !string.IsNullOrEmpty(x)).Select(x => x.TrimEnd('\\')).ToList();
        }

        /// <summary>Rutas de los demás programas instalados (carpeta, icono y desinstalador).</summary>
        static readonly string[] NameRoots =
        {
            AppPaths.ProgramFiles, AppPaths.ProgramFilesX86, AppPaths.ProgramData, AppPaths.Roaming, AppPaths.Local, AppPaths.LocalLow, Path.Combine(AppPaths.Local, "Programs")
        };

        static List<string> OtherPaths(List<UninstEntry> others)
        {
            var l = new List<string>();
            foreach (var o in others)
            {
                // Sus carpetas de datos (las que se borrarían si se desinstalara ese)
                if (!o.WebApp)
                {
                    string op = CleanPublisher(o.Publisher);
                    foreach (var root in NameRoots)
                        foreach (var n in Names(o))
                        {
                            string a = Path.Combine(root, n);
                            if (Directory.Exists(a)) l.Add(a + "\\");
                            if (Usable(op)) { string b = Path.Combine(root, op, n); if (Directory.Exists(b)) l.Add(b + "\\"); }
                        }
                }
                if (!string.IsNullOrEmpty(o.Location)) l.Add(o.Location.TrimEnd('\\') + "\\");
                if (o.IconPath != null) l.Add(o.IconPath);
                string x = PathUtil.ExtractPath(o.UninstallCmd);
                if (!string.IsNullOrEmpty(x) && Path.IsPathRooted(x)) l.Add(x);
            }
            return l;
        }

        /// <summary>¿Se puede borrar esta carpeta entera? No si es del sistema, protegida, contiene alguna
        /// protegida o algo de otro programa instalado.</summary>
        static bool DirDeletable(string dir, List<string> prot, List<string> otherPaths)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) return false;
                dir = Path.GetFullPath(dir).TrimEnd('\\');
                if (dir.Length <= 3) return false;                                      // raíz de una unidad
                if (PathUtil.IsSystemPath(dir) || dir.Equals(AppPaths.Windows, StringComparison.OrdinalIgnoreCase)) return false;
                foreach (var p in prot)
                    if (dir.Equals(p, StringComparison.OrdinalIgnoreCase) || PathUtil.IsUnder(p, dir)) return false;
                foreach (var o in otherPaths)
                    if (o.TrimEnd('\\').Equals(dir, StringComparison.OrdinalIgnoreCase) || PathUtil.IsUnder(o, dir)) return false;
                return Directory.Exists(dir);
            }
            catch { return false; }
        }

        /// <summary>La carpeta del programa, si se puede borrar entera (null si no).</summary>
        static string SafeFolder(UninstEntry e, List<UninstEntry> others)
        {
            if (string.IsNullOrEmpty(e.Location) || !Usable(Path.GetFileName(e.Location))) return null;
            if (!e.LocationDeclared && !NameMatches(Path.GetFileName(e.Location), Names(e))) return null;
            return DirDeletable(e.Location, ProtectedDirs(), OtherPaths(others)) ? e.Location : null;
        }

        static List<string> Names(UninstEntry e)
        {
            var n = new List<string> { CleanName(e.Name) };
            if (!string.IsNullOrEmpty(e.KeyName) && !e.KeyName.StartsWith("{"))
                n.Add(CleanName(Regex.Replace(e.KeyName, "_is1$", "", RegexOptions.IgnoreCase)));
            if (e.LocationDeclared && !string.IsNullOrEmpty(e.Location)) n.Add(Path.GetFileName(e.Location));
            return n.Where(Usable).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Simulación: no borra nada, solo anota lo que borraría (para comprobar las reglas).</summary>
        [ThreadStatic] static bool dry;

        /// <summary>Lo que se borraría como restos si se desinstalara ahora (sin tocar nada).</summary>
        public static List<string> Preview(UninstEntry e)
        {
            var r = new UninstResult();
            if (e.Kind != "prog" || e.WebApp) return r.Removed;
            var others = ScanPrograms().Where(x => !x.KeyPath.Equals(e.KeyPath, StringComparison.OrdinalIgnoreCase)).ToList();
            dry = true;
            try { CleanLeftovers(e, others, r, false); }
            finally { dry = false; }
            return r.Removed;
        }

        static void CleanLeftovers(UninstEntry e, List<UninstEntry> others, UninstResult r, bool forced)
        {
            var prot = ProtectedDirs();
            var otherPaths = OtherPaths(others);
            // Nombres que comparte con otro programa instalado: no se usan para buscar restos
            var taken = new HashSet<string>(others.SelectMany(o => Names(o)).Select(Squash));
            var names = Names(e).Where(n => !taken.Contains(Squash(n))).ToList();
            string pub = CleanPublisher(e.Publisher);
            bool pubOk = Usable(pub);
            string loc = SafeFolder(e, others);
            var dirs = new List<string>();      // carpetas del programa (para accesos, tareas, servicios…)
            if (!string.IsNullOrEmpty(e.Location) && Usable(Path.GetFileName(e.Location)) && (loc != null || !Directory.Exists(e.Location)) &&
                (e.LocationDeclared || NameMatches(Path.GetFileName(e.Location), names)) && e.Location.Length > 3)
                dirs.Add(e.Location);

            // 1. Servicios y tareas que apuntan a su carpeta (antes de borrar los archivos)
            foreach (var d in dirs.ToList()) { RemoveServices(d, r); RemoveTasks(d, r); }
            if (loc != null && !dry) KillUnder(loc);

            // 2. Carpetas
            var cand = new List<string>();
            if (loc != null) cand.Add(loc);
            var roots = NameRoots;
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var n in names)
                {
                    cand.Add(Path.Combine(root, n));
                    if (pubOk) cand.Add(Path.Combine(root, pub, n));
                }
            foreach (var c in cand.Distinct(StringComparer.OrdinalIgnoreCase))
                if (DirDeletable(c, prot, otherPaths))
                {
                    if (!dirs.Contains(c, StringComparer.OrdinalIgnoreCase)) dirs.Add(c);
                    // Una carpeta grande que sigue ahí tras desinstalar puede tener algo tuyo (partidas, proyectos, otros juegos): no se borra sola
                    bool own = forced && c.Equals(loc, StringComparison.OrdinalIgnoreCase);
                    if (!own && Bigger(c, BigLimit)) { r.Skipped.Add(c); r.Removed.Add("NO borrada por tamaño (más de 1 GB; revísala tú): " + c); continue; }
                    RecycleDir(c, r);
                }
            // 3. Accesos directos (menú Inicio y escritorio)
            RemoveShortcuts(dirs, names, r);

            // Carpetas que quedaron vacías (la del fabricante, la del menú Inicio...), también las que borró su propio desinstalador
            if (loc != null) r.Touched.Add(loc);
            if (!string.IsNullOrEmpty(e.Location)) r.Touched.Add(e.Location);
            r.Touched.AddRange(cand);
            PruneEmpty(r, prot, otherPaths);

            // 4. Registro
            var keys = new List<string>();
            if (KeyExists(e.KeyPath)) keys.Add(e.KeyPath);
            foreach (var hive in new[] { @"HKEY_CURRENT_USER\Software", @"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node" })
                foreach (var n in names)
                {
                    keys.Add(hive + "\\" + n);
                    if (pubOk) keys.Add(hive + "\\" + pub + "\\" + n);
                }
            foreach (var k in keys.Distinct(StringComparer.OrdinalIgnoreCase))
                if (KeyExists(k) && !ProtectedKey(k) && !KeyUsedByOthers(k, otherPaths)) DeleteKey(k, r);
            if (pubOk)
                foreach (var hive in new[] { @"HKEY_CURRENT_USER\Software", @"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node" })
                {
                    string pk = hive + "\\" + pub;
                    if (!ProtectedKey(pk) && KeyEmpty(pk)) DeleteKey(pk, r);
                }
            // Arranque y App Paths que apuntan a su carpeta
            foreach (var d in dirs) RemoveRunAndAppPaths(d, r);
        }

        const long BigLimit = 1L << 30;

        /// <summary>¿Ocupa más de «limit»? Para en cuanto lo supera.</summary>
        static bool Bigger(string dir, long limit)
        {
            long total = 0;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    total += f.Length;
                    if (total > limit) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>Tamaño de una carpeta (para avisar antes de una eliminación forzada).</summary>
        static long DirSize(string dir)
        {
            long total = 0;
            try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) total += f.Length; } catch { }
            return total;
        }

        /// <summary>Sube desde cada cosa borrada y quita las carpetas que ya no tienen ningún archivo
        /// (aunque tengan subcarpetas vacías). Para en las carpetas protegidas, la raíz del disco
        /// y las que usa otro programa instalado.</summary>
        static void PruneEmpty(UninstResult r, List<string> prot, List<string> otherPaths)
        {
            if (dry) return;
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in r.Touched.ToList())
            {
                string d = t.TrimEnd('\\');
                if (!Directory.Exists(d)) d = Path.GetDirectoryName(d);
                while (!string.IsNullOrEmpty(d) && done.Add(d))
                {
                    try
                    {
                        if (Path.GetPathRoot(d).TrimEnd('\\').Equals(d.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) break;
                        if (prot.Any(x => x.Equals(d, StringComparison.OrdinalIgnoreCase)) || PathUtil.IsSystemPath(d)) break;
                        if (!Directory.Exists(d)) { d = Path.GetDirectoryName(d); continue; }
                        if (Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any() || !DirDeletable(d, prot, otherPaths)) break;
                        Directory.Delete(d, true);
                        r.Removed.Add("Carpeta vacía: " + d);
                    }
                    catch { break; }
                    d = Path.GetDirectoryName(d);
                }
            }
        }

        static void RecycleDir(string dir, UninstResult r)
        {
            if (dry) { r.Removed.Add("Carpeta: " + dir); return; }
            try
            {
                var op = new Native.SHFILEOPSTRUCT
                {
                    wFunc = Native.FO_DELETE, pFrom = dir + "\0",
                    fFlags = Native.FOF_NOCONFIRMATION | Native.FOF_SILENT | Native.FOF_NOERRORUI
                };
                Native.SHFileOperation(ref op);
                r.Touched.Add(dir);
                if (!Directory.Exists(dir)) r.Removed.Add("Carpeta borrada: " + dir);
                else r.Removed.Add("Carpeta NO borrada del todo (algo la usa): " + dir);
            }
            catch (Exception ex) { Log.Write("Desinstalar: carpeta " + dir + ": " + ex.Message); }
        }

        static void RecycleFile(string f, UninstResult r, string what)
        {
            if (dry) { r.Removed.Add(what + ": " + f); return; }
            try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); if (!File.Exists(f)) { r.Touched.Add(f); r.Removed.Add(what + " borrado: " + f); } }
            catch { }
        }

        static void RemoveShortcuts(List<string> dirs, List<string> names, UninstResult r)
        {
            var folders = new[]
            {
                UserDirs.Get(Environment.SpecialFolder.Programs), UserDirs.Get(Environment.SpecialFolder.CommonPrograms),
                UserDirs.Get(Environment.SpecialFolder.DesktopDirectory), UserDirs.Get(Environment.SpecialFolder.CommonDesktopDirectory),
                Path.Combine(AppPaths.Roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar")
            };
            using (var sr = new ShortcutResolver())
                foreach (var f in folders.Where(Directory.Exists))
                {
                    bool deep = !f.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase);
                    IEnumerable<string> lnks;
                    try { lnks = Directory.EnumerateFiles(f, "*.lnk", deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList(); } catch { continue; }
                    foreach (var l in lnks)
                    {
                        string t = sr.Target(l);
                        bool mine = !string.IsNullOrEmpty(t) && dirs.Any(d => PathUtil.IsUnder(t, d));
                        // Acceso cuyo destino ya no existe y que se llama como el programa
                        if (!mine && !string.IsNullOrEmpty(t) && Path.IsPathRooted(t) && !File.Exists(t) && !Directory.Exists(t) &&
                            NameMatches(Path.GetFileNameWithoutExtension(l), names)) mine = true;
                        if (mine) RecycleFile(l, r, "Acceso directo");
                    }
                }
            // Carpetas del menú Inicio que quedaron vacías o se llaman como el programa y no tienen nada ajeno
            foreach (var sm in new[] { UserDirs.Get(Environment.SpecialFolder.Programs), UserDirs.Get(Environment.SpecialFolder.CommonPrograms) })
                foreach (var n in names)
                {
                    string d = Path.Combine(sm, n);
                    try
                    {
                        if (!dry && Directory.Exists(d) && !Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any())
                        { Directory.Delete(d, true); r.Removed.Add("Carpeta del menú Inicio: " + d); }
                    }
                    catch { }
                }
        }

        static void RemoveServices(string dir, UninstResult r)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (var name in k.GetSubKeyNames())
                    {
                        string img; int type = 0;
                        using (var s = k.OpenSubKey(name))
                        {
                            img = s == null ? null : Convert.ToString(s.GetValue("ImagePath"));
                            try { if (s != null) type = Convert.ToInt32(s.GetValue("Type", 0)); } catch { }
                        }
                        string p = PathUtil.ExtractPath(img);
                        if (string.IsNullOrEmpty(p) || !PathUtil.IsUnder(p, dir)) continue;
                        // Controladores del núcleo (antitrampas, etc.): borrarlos a mano puede dejar Windows sin arrancar; eso lo hace solo su desinstalador
                        if ((type & 3) != 0) { Log.Write("Desinstalar: controlador no tocado: " + name + " → " + p); continue; }
                        if (dry) { r.Removed.Add("Servicio: " + name + " → " + p); continue; }
                        string o;
                        Proc.Run("sc.exe", "stop \"" + name + "\"", out o, 30000);
                        int c = Proc.Run("sc.exe", "delete \"" + name + "\"", out o, 30000);
                        r.Removed.Add("Servicio" + (c == 0 ? "" : " (no se pudo: " + o + ")") + ": " + name + " → " + p);
                    }
            }
            catch (Exception ex) { Log.Write("Desinstalar: servicios: " + ex.Message); }
        }

        static void RemoveTasks(string dir, UninstResult r)
        {
            try
            {
                dynamic svc = WinTweaks.TaskServicePublic();
                var stack = new Stack<dynamic>();
                stack.Push(svc.GetFolder("\\"));
                while (stack.Count > 0)
                {
                    dynamic f = stack.Pop();
                    foreach (dynamic sub in f.GetFolders(0)) stack.Push(sub);
                    var del = new List<string>();
                    foreach (dynamic t in f.GetTasks(1))
                    {
                        try
                        {
                            foreach (dynamic a in t.Definition.Actions)
                                if ((int)a.Type == 0)
                                {
                                    string p = PathUtil.ExtractPath(Environment.ExpandEnvironmentVariables((string)a.Path ?? ""));
                                    if (!string.IsNullOrEmpty(p) && PathUtil.IsUnder(p, dir)) { del.Add((string)t.Name); break; }
                                }
                        }
                        catch { }
                    }
                    foreach (var n in del)
                    {
                        if (dry) { r.Removed.Add("Tarea programada: " + (string)f.Path + "\\" + n); continue; }
                        try { f.DeleteTask(n, 0); r.Removed.Add("Tarea programada: " + (string)f.Path + (((string)f.Path).EndsWith("\\") ? "" : "\\") + n); }
                        catch (Exception ex) { Log.Write("Desinstalar: tarea " + n + ": " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { Log.Write("Desinstalar: tareas: " + ex.Message); }
        }

        static void RemoveRunAndAppPaths(string dir, UninstResult r)
        {
            var runKeys = new[]
            {
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
            };
            foreach (var rk in runKeys.Take(3))
            {
                string sub; var hive = Hive(rk, out sub);
                try
                {
                    using (hive)
                    using (var k = hive.OpenSubKey(sub, true))
                    {
                        if (k == null) continue;
                        foreach (var v in k.GetValueNames())
                        {
                            string p = PathUtil.ExtractPath(Convert.ToString(k.GetValue(v)));
                            if (string.IsNullOrEmpty(p) || !PathUtil.IsUnder(p, dir)) continue;
                            if (dry) { r.Removed.Add("Arranque: " + rk + " → " + v); continue; }
                            k.DeleteValue(v, false);
                            r.Removed.Add("Arranque: " + rk + " → " + v);
                        }
                    }
                }
                catch { }
            }
            foreach (var ap in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\App Paths" })
            {
                string sub; var hive = Hive(ap, out sub);
                var del = new List<string>();
                try
                {
                    using (hive)
                    using (var k = hive.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        foreach (var n in k.GetSubKeyNames())
                            using (var s = k.OpenSubKey(n))
                            {
                                string p = s == null ? null : PathUtil.ExtractPath(Convert.ToString(s.GetValue("")));
                                if (!string.IsNullOrEmpty(p) && PathUtil.IsUnder(p, dir)) del.Add(ap + "\\" + n);
                            }
                    }
                }
                catch { }
                foreach (var d in del) DeleteKey(d, r);
            }
        }

        // ---------------- Registro ----------------

        static readonly string[] ProtectedKeyNames = { "microsoft", "classes", "policies", "wow6432node", "clients", "registeredapplications", "intel", "google", "nvidia corporation", "mozilla", "wow6432node" };

        static bool ProtectedKey(string k)
        {
            string leaf = k.Substring(k.LastIndexOf('\\') + 1);
            if (ProtectedKeyNames.Contains(leaf.ToLowerInvariant()) || Generic.Contains(leaf)) return !k.Contains(@"\Uninstall\");
            return false;
        }

        /// <summary>¿Alguna ruta de la clave apunta a otro programa instalado? (no se toca)</summary>
        static bool KeyUsedByOthers(string key, List<string> otherPaths)
        {
            if (key.Contains(@"\Uninstall\")) return false;
            string sub; var hive = Hive(key, out sub);
            try
            {
                using (hive)
                using (var k = hive.OpenSubKey(sub))
                {
                    if (k == null) return false;
                    int n = 0;
                    var stack = new Stack<RegistryKey>(); stack.Push(k);
                    while (stack.Count > 0 && n < 2000)
                    {
                        var c = stack.Pop(); n++;
                        try
                        {
                            foreach (var v in c.GetValueNames())
                            {
                                string p = PathUtil.ExtractPath(Convert.ToString(c.GetValue(v)));
                                if (!string.IsNullOrEmpty(p) && Path.IsPathRooted(p) && otherPaths.Any(o => o.EndsWith("\\") ? PathUtil.IsUnder(p, o) : p.Equals(o, StringComparison.OrdinalIgnoreCase)))
                                    return true;
                            }
                            foreach (var s in c.GetSubKeyNames()) { var sk = c.OpenSubKey(s); if (sk != null) stack.Push(sk); }
                        }
                        catch { }
                        finally { if (c != k) c.Dispose(); }
                    }
                }
            }
            catch { }
            return false;
        }

        static void DeleteKey(string key, UninstResult r)
        {
            if (dry) { r.Removed.Add("Clave del registro: " + key); return; }
            string sub; var hive = Hive(key, out sub);
            try
            {
                using (hive) hive.DeleteSubKeyTree(sub, false);
                r.Removed.Add("Clave del registro: " + key);
            }
            catch (Exception ex) { Log.Write("Desinstalar: clave " + key + ": " + ex.Message); }
        }

        static bool KeyExists(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string sub; var hive = Hive(key, out sub);
            try { using (hive) using (var k = hive.OpenSubKey(sub)) return k != null; } catch { return false; }
        }

        static bool KeyEmpty(string key)
        {
            string sub; var hive = Hive(key, out sub);
            try { using (hive) using (var k = hive.OpenSubKey(sub)) return k != null && k.SubKeyCount == 0 && k.ValueCount == 0; } catch { return false; }
        }

        static RegistryKey Hive(string path, out string sub)
        {
            int i = path.IndexOf('\\');
            string h = path.Substring(0, i).ToUpperInvariant();
            sub = path.Substring(i + 1);
            return RegistryKey.OpenBaseKey(h == "HKEY_CURRENT_USER" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
        }

        static string Str(RegistryKey k, string name)
        {
            var v = k.GetValue(name) as string;
            return string.IsNullOrWhiteSpace(v) ? null : v;
        }

        static string Safe(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }

        // ---------------- Apps de Windows ----------------

        static void UninstallAppx(UninstEntry e, UninstResult r, Action<string> status)
        {
            status("Quitando «" + e.Name + "» para todos los usuarios…");
            string n = e.PkgName.Replace("'", "''");
            string ps = "$ErrorActionPreference='Continue'; " +
                        "Get-AppxPackage -AllUsers -Name '" + n + "' | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -AllUsers }; " +
                        "Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq '" + n + "' | ForEach-Object { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName | Out-Null }; " +
                        "'QUEDAN=' + @(Get-AppxPackage -AllUsers -Name '" + n + "').Count; " +
                        "'APROV=' + @(Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq '" + n + "').Count";
            string o;
            Proc.Run(PowerShell, "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps)), out o, 600000);
            o = o ?? "";
            var left = Regex.Match(o, @"QUEDAN=(\d+)"); var prov = Regex.Match(o, @"APROV=(\d+)");
            bool gone = left.Success && left.Groups[1].Value == "0";
            bool provGone = !prov.Success || prov.Groups[1].Value == "0";
            if (gone) r.Removed.Add("App de Windows quitada para todos los usuarios: " + e.PkgName);
            if (e.Provisioned && provGone) r.Removed.Add("Copia para cuentas nuevas (aprovisionada) quitada: " + e.PkgName);
            // Datos que puedan quedar
            foreach (var d in new[] { Path.Combine(AppPaths.Local, "Packages", e.Family), Path.Combine(AppPaths.ProgramData, "Packages", e.Family) })
                if (Directory.Exists(d)) RecycleDir(d, r);
            r.Done = gone;
            if (gone) r.Message = "Quitada para todos los usuarios" + (e.Provisioned ? (provGone ? ", también para cuentas nuevas" : ", pero Windows mantiene la copia para cuentas nuevas") : "") + ".";
            else
            {
                string err = Regex.Replace(o, @"(QUEDAN|APROV)=\d+", "").Trim();
                r.Message = "Windows no dejó quitarla" + (err.Length > 0 ? ": " + (err.Length > 300 ? err.Substring(0, 300) + "…" : err) : ".");
            }
        }
    }
}
