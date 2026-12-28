using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AfinadorPC
{
    class CleanTotals
    {
        public long Freed;
        public int Ok;
        public int Failed;
    }

    /// <summary>
    /// Limpieza del disco por categorías. Solo se tocan carpetas conocidas de temporales,
    /// cachés regenerables y registros antiguos; nunca documentos ni datos de programas.
    /// </summary>
    static class DiskCleaner
    {
        public static List<CleanCategory> Categories()
        {
            return new List<CleanCategory>
            {
                C("winsetup", "Descargas de Windows Update", "Actualizaciones que ya se han bajado. Si Windows necesita alguna, la descarga otra vez.", false, true),
                C("winlogs", "Registros de Windows", "Notas de actividad del sistema (logs) con más de 3 días.", true, true),
                C("progcache", "Caché de tus programas", "Datos que Discord, VS Code, Spotify, Obsidian y apps parecidas vuelven a crear solas.", true, true),
                C("gpucache", "Caché de la tarjeta gráfica", "Datos preparados por NVIDIA, AMD, Intel y DirectX. Se rehacen solos, pero los juegos pueden dar tirones las primeras veces.", false, true),
                C("proglogs", "Registros de tus programas", "Logs con más de 7 días. Las bases de datos no se tocan.", true, true),
                C("progdownloads", "Instaladores ya usados", "Instaladores de controladores y archivos que Windows guarda para compartir actualizaciones con otros equipos.", true, true),
                C("temp", "Temporales", "Lo que queda en las carpetas temporales, tuyas y de Windows, después de 24 horas.", true, true),
                C("wincache", "Miniaturas y caché de Windows", "Vistas previas de archivos, caché de internet de Windows y de DirectX.", true, true),
                C("wer", "Informes de fallos", "Los que Windows prepara cuando un programa se cierra solo, enviados o no.", true, true),
                C("winhistory", "Listas de lo que has abierto", "Documentos y carpetas recientes de Windows y de los programas, también en la barra de tareas. Lo anclado en Acceso rápido se queda.", false, true),
                C("backups", "Versión anterior de Windows", "La carpeta Windows.old y restos de actualizaciones. Si la borras, ya no podrás volver a esa versión.", false, true),
                C("restorepoints", "Puntos de restauración, menos el último", "Conserva solo el más reciente. Los demás dejan de estar disponibles.", false, false),
                C("devcache", "Caché de desarrollo y de Steam", "Paquetes de npm, pip, Yarn y NuGet, y las páginas guardadas por Steam. Se descargan otra vez si hacen falta.", false, true),
                C("dumps", "Volcados de fallos graves", "Copias de la memoria tras un pantallazo azul o un cierre inesperado. Solo sirven para investigar la causa.", false, true),
                C("recycle", "Papelera", "Borra todo lo que hay en la papelera.", false, true)
            };
        }

        static CleanCategory C(string key, string name, string desc, bool simple, bool full)
        {
            return new CleanCategory { Key = key, Name = name, Description = desc, DefaultSimple = simple, DefaultFull = full, ShowSize = true };
        }

        const int Parallelism = 3;   // categorías a la vez

        // Las que más tardan empiezan primero
        static readonly string[] HeavyFirst = { "winsetup", "proglogs", "backups", "temp", "recycle", "progcache", "devcache", "restorepoints" };

        /// <summary>Analiza varias categorías a la vez con el avance real en la barra. Resultados en el orden de «keys».</summary>
        public static List<ScanResult> ScanAll(IList<string> keys)
        {
            int n = keys.Count, next = -1, previous;
            var res = new ScanResult[n];
            var secs = new double[n];
            var order = Enumerable.Range(0, n).OrderBy(i => { int x = Array.IndexOf(HeavyFirst, keys[i]); return x < 0 ? int.MaxValue : x; }).ToList();
            int.TryParse(Settings.Get("disk.carpetas", "0"), out previous);
            var progress = new ScanProgress(previous);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Action work = () =>
            {
                ScanProgress.Current = progress;
                try
                {
                    int k;
                    while ((k = System.Threading.Interlocked.Increment(ref next)) < n)
                    {
                        int i = order[k];
                        double start = clock.Elapsed.TotalSeconds;
                        res[i] = Scan(keys[i]);
                        secs[i] = clock.Elapsed.TotalSeconds - start;
                    }
                }
                finally { ScanProgress.Current = null; }
            };
            try { System.Threading.Tasks.Task.WaitAll(Enumerable.Range(0, Parallelism).Select(x => System.Threading.Tasks.Task.Run(work)).ToArray()); }
            catch (AggregateException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.Flatten().InnerExceptions[0]).Throw(); }
            Work.Report(1);
            Settings.Put("disk.carpetas", progress.Folders.ToString());
            Log.Write("Disco: análisis en " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s, " + Fmt.Num(progress.Folders) + " carpetas (lo más lento: " +
                string.Join(", ", Enumerable.Range(0, n).OrderByDescending(i => secs[i]).Take(3).Select(i => keys[i] + " " + secs[i].ToString("0.0") + " s")) + ")");
            return res.ToList();
        }

        /// <summary>FileScan.List para carpetas sueltas con patrón de nombre.</summary>
        static IEnumerable<FoundFile> Match(string root, string pattern, bool recursive = false)
        {
            foreach (var f in FileScan.List(root, recursive, 64, null, pattern))
            {
                FoundFile x;
                try { x = new FoundFile { DirectoryName = f.DirectoryName, Name = f.Name, Length = f.Length, LastWriteTime = f.LastWriteTime }; } catch { continue; }
                yield return x;
            }
        }

        public static ScanResult Scan(string key)
        {
            var r = new ScanResult();
            if (key == "recycle")
            {
                var q = TargetUser.Redirected ? SessionBin.Query(SessionBin.Folders(TargetUser.Sid)) : Native.QueryRecycleBin();
                r.Size = q[0];
                r.Count = (int)q[1];
                r.Payload = new List<FileEntry>();
                r.Note = r.Count == 0 ? "La papelera está vacía." : "La papelera se vaciará por completo.";
                return r;
            }
            if (key == "restorepoints") return RestorePoints.Scan();
            var entries = new List<FileEntry>();
            foreach (var f in Collect(key))
            {
                try { entries.Add(new FileEntry(f.FullName, f.Length, f.LastWriteTime)); } catch { }
            }
            r.Payload = entries;
            r.Size = entries.Sum(e => e.Size);
            r.Count = entries.Count;
            r.Details = entries.OrderByDescending(e => e.Size).Take(300)
                .Select(e => new DetailLine { Text = e.Path, Right = Fmt.Size(e.Size) }).ToList();
            return r;
        }

        public static CleanTotals Clean(string key, List<FileEntry> files)
        {
            var t = new CleanTotals();
            if (key == "recycle")
            {
                if (TargetUser.Redirected)
                {
                    t = SessionBin.Empty(SessionBin.Folders(TargetUser.Sid));
                    Log.Write("Disco/recycle: papelera de " + TargetUser.Name + ": liberados " + Fmt.Size(t.Freed) + ", " + t.Ok + " elementos, " + t.Failed + " sin borrar");
                    return t;
                }
                var before = Native.QueryRecycleBin();
                Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); // sin confirmación, sin progreso, sin sonido
                var after = Native.QueryRecycleBin();
                t.Freed = Math.Max(0, before[0] - after[0]);
                t.Ok = (int)Math.Max(0, before[1] - after[1]);
                return t;
            }
            if (key == "restorepoints") return RestorePoints.Clean();
            if (key == "backups") return CleanBackups(files);
            if (key == "progdownloads")
            {
                try
                {
                    string o;
                    Proc.Run("powershell.exe", "-NoProfile -NonInteractive -Command \"Delete-DeliveryOptimizationCache -Force\"", out o, 180000);
                }
                catch (Exception ex) { Log.Write("Optimización de distribución: " + ex.Message); }
            }
            foreach (var f in files ?? new List<FileEntry>())
            {
                FileScan.TryDelete(f.Path);
                if (!File.Exists(f.Path)) { t.Freed += f.Size; t.Ok++; } else t.Failed++;
            }
            foreach (var root in EmptyDirRoots(key)) FileScan.DeleteEmptyDirs(root);
            Log.Write("Disco/" + key + ": liberados " + Fmt.Size(t.Freed) + ", " + t.Ok + " archivos, " + t.Failed + " en uso");
            return t;
        }

        static IEnumerable<string> EmptyDirRoots(string key)
        {
            string win = AppPaths.Windows;
            switch (key)
            {
                case "winsetup": return new[] { Path.Combine(win, @"SoftwareDistribution\Download") };
                case "temp": return new[] { AppPaths.Temp, Path.Combine(win, "Temp") };
                case "wer":
                    return new[]
                    {
                        Path.Combine(AppPaths.Local, @"Microsoft\Windows\WER"),
                        Path.Combine(AppPaths.ProgramData, @"Microsoft\Windows\WER\ReportArchive"),
                        Path.Combine(AppPaths.ProgramData, @"Microsoft\Windows\WER\ReportQueue")
                    };
                case "progdownloads": return new[] { Path.Combine(AppPaths.ProgramData, @"NVIDIA Corporation\Downloader") };
                case "devcache": return DevCacheDirs();
                default: return new string[0];
            }
        }

        static readonly HashSet<string> LogExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".log", ".etl", ".cab", ".txt", ".old", ".bak", ".lo_" };

        static List<FoundFile> Collect(string key)
        {
            var acc = new List<FoundFile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;
            Action<IEnumerable<FoundFile>, Func<FoundFile, bool>> add = (files, keep) =>
            {
                foreach (var f in files)
                {
                    try
                    {
                        if (keep != null && !keep(f)) continue;
                        if (seen.Add(f.FullName)) acc.Add(f);
                    }
                    catch { }
                }
            };
            Func<double, Func<FoundFile, bool>> olderThan = hours => f => (now - f.LastWriteTime).TotalHours > hours;

            string win = AppPaths.Windows, local = AppPaths.Local, pd = AppPaths.ProgramData;
            switch (key)
            {
                case "winsetup":
                    add(FastScan.List(Path.Combine(win, @"SoftwareDistribution\Download")), null);
                    break;
                case "winlogs":
                    add(FastScan.List(Path.Combine(win, "Logs")), f => LogExts.Contains(f.Extension) && olderThan(72)(f));
                    add(Match(win, "*.log"), olderThan(72));
                    break;
                case "wer":
                    add(FastScan.List(Path.Combine(local, @"Microsoft\Windows\WER")), null);
                    add(FastScan.List(Path.Combine(pd, @"Microsoft\Windows\WER\ReportArchive")), null);
                    add(FastScan.List(Path.Combine(pd, @"Microsoft\Windows\WER\ReportQueue")), null);
                    add(FastScan.List(Path.Combine(pd, @"Microsoft\Windows\WER\Temp")), null);
                    break;
                case "progcache":
                    add(ProgramCaches(), null);
                    break;
                case "proglogs":
                    add(ProgramLogs(), olderThan(24 * 7));
                    break;
                case "progdownloads":
                    add(FastScan.List(Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")), null);
                    string nv = Path.Combine(pd, @"NVIDIA Corporation\Downloader");
                    add(FastScan.List(nv), f => !string.Equals(f.DirectoryName, nv, StringComparison.OrdinalIgnoreCase));
                    break;
                case "temp":
                    add(FastScan.List(AppPaths.Temp), olderThan(24));
                    add(FastScan.List(Path.Combine(win, "Temp")), olderThan(24));
                    break;
                case "wincache":
                    add(Match(Path.Combine(local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db"), null);
                    add(FastScan.List(Path.Combine(local, @"Microsoft\Windows\INetCache")),
                        f => !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase));
                    break;
                case "gpucache":
                    add(GpuCaches(), null);
                    break;
                case "winhistory":
                    {
                        string rec = Path.Combine(AppPaths.Roaming, @"Microsoft\Windows\Recent");
                        add(Match(rec, "*.lnk"), null);
                        // f01b4d95cf55d32a = carpetas ancladas en «Acceso rápido» del Explorador: no se toca
                        add(Match(Path.Combine(rec, "AutomaticDestinations"), "*"), f => !f.Name.StartsWith(QuickAccessId, StringComparison.OrdinalIgnoreCase));
                        add(Match(Path.Combine(rec, "CustomDestinations"), "*"), null);
                    }
                    break;
                case "devcache":
                    foreach (var dir in DevCacheDirs()) add(FastScan.List(dir), null);
                    break;
                case "backups":
                    foreach (var dir in BackupDirs()) add(FastScan.List(dir), null);
                    break;
                case "dumps":
                    add(Match(win, "MEMORY.DMP"), null);
                    add(FastScan.List(Path.Combine(win, "Minidump")), null);
                    add(FastScan.List(Path.Combine(local, "CrashDumps")), null);
                    add(Match(Path.Combine(win, "LiveKernelReports"), "*.dmp", true), null);
                    break;
            }
            return acc;
        }

        const string QuickAccessId = "f01b4d95cf55d32a";

        // ---- Cachés de desarrollo y juegos ----

        /// <summary>
        /// Cachés de descarga que sus herramientas regeneran solas. No se incluyen a propósito
        /// los paquetes instalados (node_modules, ~/.nuget/packages), «ProgramData\Package Cache»
        /// (instaladores que Windows necesita para reparar/desinstalar) ni «~/.cache» (puede
        /// contener runtimes o modelos que usan las apps).
        /// </summary>
        static IEnumerable<string> DevCacheDirs()
        {
            string l = AppPaths.Local, r = AppPaths.Roaming;
            var dirs = new List<string>
            {
                Path.Combine(l, "npm-cache"), Path.Combine(r, "npm-cache"),
                Path.Combine(l, @"pip\Cache"),
                Path.Combine(l, @"Yarn\Cache"),
                Path.Combine(l, @"NuGet\v3-cache"), Path.Combine(l, @"NuGet\plugins-cache"),
                Path.Combine(l, @"Steam\htmlcache")
            };
            // Caché HTTP de Steam en su carpeta de instalación
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    string sp = k == null ? null : Convert.ToString(k.GetValue("SteamPath"));
                    if (!string.IsNullOrEmpty(sp)) dirs.Add(Path.Combine(sp.Replace('/', '\\'), @"appcache\httpcache"));
                }
            }
            catch { }
            return dirs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        // ---- Copias de seguridad de Windows ----

        static IEnumerable<string> BackupDirs()
        {
            string sys = Path.GetPathRoot(AppPaths.Windows);
            return new[] { "Windows.old", "$Windows.~BT", "$Windows.~WS", "$GetCurrent", "Windows10Upgrade", @"ESD\Windows" }
                .Select(d => Path.Combine(sys, d)).Where(Directory.Exists);
        }

        /// <summary>
        /// Windows.old y los restos de actualización pertenecen a TrustedInstaller: se borran con el
        /// Liberador de espacio de Windows (cleanmgr), activando solo sus módulos de copias de Windows.
        /// </summary>
        static CleanTotals CleanBackups(List<FileEntry> files)
        {
            var t = new CleanTotals();
            const string vc = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\";
            const string flag = "StateFlags0177";
            var handlers = new[] { "Previous Installations", "Temporary Setup Files", "Windows ESD installation files", "Upgrade Discarded Files" };
            var set = new List<string>();
            try
            {
                using (var bk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                    foreach (var h in handlers)
                        using (var k = bk.OpenSubKey(vc + h, true))
                            if (k != null) { k.SetValue(flag, 2, Microsoft.Win32.RegistryValueKind.DWord); set.Add(h); }
                string o;
                Proc.Run(Path.Combine(AppPaths.Windows, @"System32\cleanmgr.exe"), "/sagerun:177", out o, 60 * 60 * 1000);
            }
            catch (Exception ex) { Log.Write("Copias de Windows (cleanmgr): " + ex.Message); }
            finally
            {
                // Se deja el registro como estaba
                try
                {
                    using (var bk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                        foreach (var h in set)
                            using (var k = bk.OpenSubKey(vc + h, true))
                                if (k != null) k.DeleteValue(flag, false);
                }
                catch { }
            }
            // Lo que cleanmgr no cubre ($GetCurrent, Windows10Upgrade) se borra directamente
            foreach (var f in files ?? new List<FileEntry>()) if (File.Exists(f.Path)) FileScan.TryDelete(f.Path);
            foreach (var f in files ?? new List<FileEntry>())
                if (!File.Exists(f.Path)) { t.Freed += f.Size; t.Ok++; } else t.Failed++;
            foreach (var d in BackupDirs()) FileScan.DeleteEmptyDirs(d);
            Log.Write("Disco/backups: liberados " + Fmt.Size(t.Freed) + ", " + t.Ok + " archivos, " + t.Failed + " sin borrar");
            return t;
        }

        // ---- Cachés de programas (estilo Chromium/Electron y sombreadores de GPU) ----

        static readonly HashSet<string> CacheNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GraphiteDawnCache", "GrShaderCache", "ShaderCache" };

        // Navegadores (tienen su propia sección) y carpetas del sistema
        static readonly HashSet<string> SkipTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Google", "Microsoft", "BraveSoftware", "Vivaldi", "Mozilla", "Opera Software", "Chromium", "Yandex", "Packages", "Temp", "AfinadorPC" };

        static bool LooksLikeChromiumCache(DirectoryInfo d)
        {
            try
            {
                string p = d.FullName;
                if (d.Name.Equals("Code Cache", StringComparison.OrdinalIgnoreCase))
                    return Directory.Exists(Path.Combine(p, "js")) || Directory.Exists(Path.Combine(p, "wasm"));
                return File.Exists(Path.Combine(p, "index")) || Directory.Exists(Path.Combine(p, "Cache_Data")) || File.Exists(Path.Combine(p, "data_0"));
            }
            catch { return false; }
        }

        static List<FoundFile> ProgramCaches()
        {
            var res = new List<FoundFile>();
            foreach (var root in new[] { AppPaths.Roaming, AppPaths.Local })
            {
                foreach (var top in FileScan.Dirs(root))
                {
                    if (SkipTop.Contains(top.Name)) continue;
                    var cands = new List<DirectoryInfo> { top };
                    cands.AddRange(FileScan.Dirs(top.FullName).Where(d => !d.Name.Equals("User Data", StringComparison.OrdinalIgnoreCase)));
                    foreach (var cand in cands)
                        foreach (var child in FileScan.Dirs(cand.FullName))
                            if (CacheNames.Contains(child.Name) && LooksLikeChromiumCache(child))
                                res.AddRange(FastScan.List(child.FullName));
                }
            }
            return res;
        }

        static List<FoundFile> GpuCaches()
        {
            var res = new List<FoundFile>();
            string l = AppPaths.Local, ll = AppPaths.LocalLow;
            foreach (var p in new[]
            {
                Path.Combine(l, "D3DSCache"),
                Path.Combine(l, @"NVIDIA\DXCache"), Path.Combine(l, @"NVIDIA\GLCache"), Path.Combine(l, @"NVIDIA\OptixCache"),
                Path.Combine(ll, @"NVIDIA\PerDriverVersion\DXCache"), Path.Combine(ll, @"NVIDIA\PerDriverVersion\GLCache"),
                Path.Combine(l, @"AMD\DxCache"), Path.Combine(l, @"AMD\DxcCache"), Path.Combine(l, @"AMD\GLCache"), Path.Combine(l, @"AMD\VkCache"),
                Path.Combine(ll, @"Intel\ShaderCache")
            })
                res.AddRange(FastScan.List(p));
            return res;
        }

        // ---- Logs de programas, protegiendo bases de datos (LevelDB, ESE…) ----

        static readonly Regex LogName = new Regex(@"\.log(\.\d+|\.old|\.bak)?$", RegexOptions.IgnoreCase);
        static readonly Regex NumericLog = new Regex(@"^\d+\.log$");
        static readonly HashSet<string> SkipDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "User Data", "IndexedDB", "Local Storage", "Session Storage", "databases", "leveldb", "WebCache",
            "Packages", ".git", "node_modules", "Mozilla", "Google", "BraveSoftware", "Vivaldi", "Opera Software"
        };

        static bool IsDatabaseDir(string dir)
        {
            try
            {
                if (File.Exists(Path.Combine(dir, "CURRENT")) || File.Exists(Path.Combine(dir, "LOCK"))) return true;
                foreach (var pat in new[] { "*.chk", "*.jrs", "*.edb", "MANIFEST-*", "*.ldb", "*.sqlite", "*.db-wal" })
                    if (Directory.EnumerateFiles(dir, pat).Any()) return true;
                return false;
            }
            catch { return true; }
        }

        static List<FoundFile> ProgramLogs()
        {
            var res = new List<FoundFile>();
            var dirOk = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in new[] { AppPaths.Local, AppPaths.Roaming, AppPaths.LocalLow })
            {
                foreach (var f in FastScan.List(root, 6, SkipDirNames))
                {
                    if (!LogName.IsMatch(f.Name) || NumericLog.IsMatch(f.Name)) continue;
                    string dir = f.DirectoryName;
                    bool ok;
                    if (!dirOk.TryGetValue(dir, out ok)) { ok = !IsDatabaseDir(dir); dirOk[dir] = ok; }
                    if (ok) res.Add(f);
                }
            }
            return res;
        }
    }
}
