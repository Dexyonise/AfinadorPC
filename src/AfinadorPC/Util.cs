using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AfinadorPC
{
    static class Fmt
    {
        public static readonly CultureInfo Es = new CultureInfo("es-ES");

        public static string Size(long b)
        {
            if (b < 1024) return b + " B";
            string[] u = { "KB", "MB", "GB", "TB" };
            double v = b / 1024.0;
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString("0.0", Es) + " " + u[i];
        }

        public static string Num(long n) { return n.ToString("N0", Es); }
    }

    static class AppPaths
    {
        public static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // Las del usuario se calculan en cada uso: son las del usuario de la sesión (TargetUser), no las de la cuenta elevada
        public static string Local { get { return UserDirs.Get(Environment.SpecialFolder.LocalApplicationData); } }
        public static string Roaming { get { return UserDirs.Get(Environment.SpecialFolder.ApplicationData); } }
        public static readonly string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        public static string LocalLow { get { return Path.Combine(UserDirs.Get(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"); } }
        public static string Temp { get { return Path.GetTempPath().TrimEnd('\\'); } }
        public static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        public static readonly string ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        public static string DataDir
        {
            get { string d = Path.Combine(Local, "AfinadorPC"); Directory.CreateDirectory(d); return d; }
        }

        public static string BackupDir
        {
            get { string d = Path.Combine(DataDir, "CopiasRegistro"); Directory.CreateDirectory(d); return d; }
        }
    }

    static class Log
    {
        static readonly object Lk = new object();

        public static void Write(string msg)
        {
            try
            {
                lock (Lk)
                {
                    string f = Path.Combine(AppPaths.DataDir, "afinador.log");
                    var fi = new FileInfo(f);
                    if (fi.Exists && fi.Length > 1024 * 1024) fi.Delete();
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    /// <summary>Ajustes persistentes en %LOCALAPPDATA%\AfinadorPC\ajustes.ini (clave=valor).</summary>
    static class Settings
    {
        static Dictionary<string, string> map;
        static readonly object Lk = new object();

        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "ajustes.ini"); } }

        static void Load()
        {
            if (map != null) return;
            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) map[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch (Exception ex) { Log.Write("Error leyendo ajustes: " + ex.Message); }
        }

        public static string Get(string key, string def)
        {
            lock (Lk) { Load(); string v; return map.TryGetValue(key, out v) ? v : def; }
        }

        public static bool Has(string key) { lock (Lk) { Load(); return map.ContainsKey(key); } }

        /// <summary>Descarta la copia en memoria: la siguiente lectura vuelve a leer el archivo (procesos de larga duración).</summary>
        public static void Reload() { lock (Lk) map = null; }

        public static void Put(string key, string value)
        {
            lock (Lk)
            {
                // Se relee antes de escribir: el vigilante (otro proceso) también guarda ajustes y no deben pisarse
                map = null;
                Load();
                if (value == null) map.Remove(key); else map[key] = value.Replace("\r", "").Replace("\n", "");
                try { File.WriteAllLines(FilePath, map.Select(kv => kv.Key + "=" + kv.Value).ToArray(), Encoding.UTF8); }
                catch (Exception ex) { Log.Write("Error guardando ajustes: " + ex.Message); }
            }
        }

        public static List<string> GetList(string key)
        {
            string v = Get(key, "");
            return v.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        public static void PutList(string key, IEnumerable<string> items) { Put(key, string.Join("|", items)); }
    }

    static class PathUtil
    {
        static readonly string[] Exts = { ".exe", ".dll", ".com", ".bat", ".cmd", ".lnk", ".msc", ".cpl", ".scr", ".vbs", ".ps1", ".ico", ".jar" };

        /// <summary>Extrae la ruta del archivo de una línea de comandos (con o sin comillas).</summary>
        public static string ExtractPath(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            string s = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (s.StartsWith(@"\??\")) s = s.Substring(4);
            if (s.StartsWith("\""))
            {
                int e = s.IndexOf('"', 1);
                return e > 1 ? s.Substring(1, e - 1).Trim() : null;
            }
            string lower = s.ToLowerInvariant();
            int best = -1;
            foreach (var ext in Exts)
            {
                int idx = lower.IndexOf(ext, StringComparison.Ordinal);
                while (idx >= 0)
                {
                    int end = idx + ext.Length;
                    if (end == s.Length || s[end] == ' ' || s[end] == ',' || s[end] == '"' || s[end] == '/')
                    {
                        if (best < 0 || end < best) best = end;
                        break;
                    }
                    idx = lower.IndexOf(ext, idx + 1, StringComparison.Ordinal);
                }
            }
            if (best > 0) return s.Substring(0, best).Trim();
            return s.IndexOf(' ') < 0 ? s : null;
        }

        static readonly Dictionary<char, KeyValuePair<DateTime, bool>> driveCache = new Dictionary<char, KeyValuePair<DateTime, bool>>();

        static bool FixedDriveReady(char letter)
        {
            letter = char.ToUpperInvariant(letter);
            lock (driveCache)
            {
                KeyValuePair<DateTime, bool> c;
                if (driveCache.TryGetValue(letter, out c) && (DateTime.Now - c.Key).TotalSeconds < 60) return c.Value;
                bool ok;
                try { var d = new DriveInfo(letter.ToString()); ok = d.IsReady && d.DriveType == DriveType.Fixed; }
                catch { ok = false; }
                driveCache[letter] = new KeyValuePair<DateTime, bool>(DateTime.Now, ok);
                return ok;
            }
        }

        /// <summary>Solo se puede afirmar que una ruta "no existe" si es absoluta y está en un disco fijo disponible.</summary>
        public static bool IsVerifiable(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length < 3) return false;
            if (!(char.IsLetter(p[0]) && p[1] == ':' && p[2] == '\\')) return false;
            if (p.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || p.IndexOf('*') >= 0 || p.IndexOf('?') >= 0) return false;
            return FixedDriveReady(p[0]);
        }

        public static bool Exists(string p)
        {
            try { return File.Exists(p) || Directory.Exists(p); } catch { return true; }
        }

        /// <summary>
        /// true solo si Windows confirma que la ruta no existe (no por falta de permisos).
        /// Las rutas de System32 se comprueban también en SysWOW64 (programas de 32 bits).
        /// </summary>
        public static bool Missing(string p)
        {
            if (!IsVerifiable(p)) return false;
            if (IsUnder(p, Path.Combine(AppPaths.ProgramFiles, "WindowsApps"))) return false;
            if (!ConfirmedMissing(p)) return false;
            string sys32 = Path.Combine(AppPaths.Windows, "System32");
            if (IsUnder(p, sys32))
                return ConfirmedMissing(Path.Combine(AppPaths.Windows, "SysWOW64") + p.Substring(sys32.Length));
            return true;
        }

        static bool ConfirmedMissing(string p)
        {
            uint a = Native.GetFileAttributesW(p.Length >= 260 ? @"\\?\" + p : p);
            if (a != 0xFFFFFFFF) return false;
            int err = Marshal.GetLastWin32Error();
            return err == 2 || err == 3; // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
        }

        public static bool IsSystemPath(string p)
        {
            try
            {
                if (string.IsNullOrEmpty(p) || !Path.IsPathRooted(p)) return true;
                return p.StartsWith(AppPaths.Windows + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        public static bool IsUnder(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            return path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }

    static class FileScan
    {
        /// <summary>Lista archivos sin seguir enlaces/junctions y sin fallar ante carpetas sin permiso.</summary>
        public static List<FileInfo> List(string root, bool recursive, int maxDepth = 64,
            Func<DirectoryInfo, bool> skipDir = null, string pattern = "*")
        {
            var res = new List<FileInfo>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return res;
            var stack = new Stack<KeyValuePair<DirectoryInfo, int>>();
            stack.Push(new KeyValuePair<DirectoryInfo, int>(new DirectoryInfo(root), 0));
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                try { res.AddRange(cur.Key.GetFiles(pattern)); } catch { }
                if (!recursive || cur.Value >= maxDepth) continue;
                try
                {
                    foreach (var d in cur.Key.GetDirectories())
                    {
                        if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (skipDir != null && skipDir(d)) continue;
                        stack.Push(new KeyValuePair<DirectoryInfo, int>(d, cur.Value + 1));
                    }
                }
                catch { }
            }
            return res;
        }

        public static List<DirectoryInfo> Dirs(string path)
        {
            try
            {
                if (!Directory.Exists(path)) return new List<DirectoryInfo>();
                return new DirectoryInfo(path).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).ToList();
            }
            catch { return new List<DirectoryInfo>(); }
        }

        /// <summary>Borra subcarpetas vacías (conserva la raíz).</summary>
        public static void DeleteEmptyDirs(string root)
        {
            if (Directory.Exists(root)) DeleteEmptyInner(new DirectoryInfo(root), true);
        }

        static bool DeleteEmptyInner(DirectoryInfo d, bool isRoot)
        {
            bool empty = true;
            try
            {
                foreach (var sub in d.GetDirectories())
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) { empty = false; continue; }
                    if (!DeleteEmptyInner(sub, false)) empty = false;
                }
                if (d.GetFiles().Length > 0) empty = false;
            }
            catch { return false; }
            if (empty && !isRoot)
            {
                try { d.Delete(); } catch { return false; }
            }
            return empty;
        }

        public static bool TryDelete(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return true;
                if ((fi.Attributes & FileAttributes.ReadOnly) != 0) fi.Attributes = FileAttributes.Normal;
                fi.Delete();
                return true;
            }
            catch { return false; }
        }

        /// <summary>Copia un archivo aunque otro proceso lo tenga abierto (para leer bases de datos de navegadores).</summary>
        public static void CopyShared(string src, string dst)
        {
            using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var o = new FileStream(dst, FileMode.Create, FileAccess.Write))
                i.CopyTo(o);
        }

        /// <summary>Envía un archivo a la papelera de reciclaje (reversible).</summary>
        public static bool Recycle(string path)
        {
            var op = new Native.SHFILEOPSTRUCT
            {
                wFunc = Native.FO_DELETE,
                pFrom = path + "\0",
                fFlags = Native.FOF_ALLOWUNDO | Native.FOF_NOCONFIRMATION | Native.FOF_SILENT | Native.FOF_NOERRORUI
            };
            int rc = Native.SHFileOperation(ref op);
            return rc == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
        }
    }

    static class Native
    {
        public const uint FO_DELETE = 3;
        public const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        [StructLayout(LayoutKind.Sequential)]
        public struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern uint GetFileAttributesW(string path);

        public static string ProcessPath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        public static long[] QueryRecycleBin()
        {
            var info = new SHQUERYRBINFO();
            info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
            if (SHQueryRecycleBin(null, ref info) != 0) return new long[] { 0, 0 };
            return new long[] { info.i64Size, info.i64NumItems };
        }
    }

    static class Proc
    {
        public static int Run(string exe, string args, out string output, int timeoutMs = 120000)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "Tiempo de espera agotado"; return -1; }
                output = (o + " " + err.Result).Trim();
                return p.ExitCode;
            }
        }

        /// <summary>Memoria (working set) total por ruta de ejecutable de los procesos en marcha.</summary>
        public static Dictionary<string, long> MemoryByExe()
        {
            var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = Native.ProcessPath(p.Id);
                    if (path == null) continue;
                    long ws = p.WorkingSet64;
                    long cur;
                    d[path] = d.TryGetValue(path, out cur) ? cur + ws : ws;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return d;
        }

        public static bool IsRunning(string name)
        {
            var ps = Process.GetProcessesByName(name);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }

        public static bool IsAdmin
        {
            get
            {
                try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
                catch { return false; }
            }
        }
    }

    static class StaTask
    {
        /// <summary>Ejecuta trabajo COM (Programador de tareas, WScript.Shell) en un hilo STA propio.</summary>
        public static Task<T> Run<T>(Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            var t = new Thread(() =>
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            return tcs.Task;
        }
    }

    static class IconUtil
    {
        public static ImageSource FromFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (!File.Exists(path)) return null;
                if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    // Logos de apps de la Store
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 48;
                    bi.UriSource = new Uri(path);
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
                using (var ic = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch { return null; }
        }
    }

    sealed class ShortcutResolver : IDisposable
    {
        readonly object shell;

        public ShortcutResolver()
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        }

        public string Target(string lnk)
        {
            try
            {
                dynamic sh = shell;
                dynamic sc = sh.CreateShortcut(lnk);
                string t = sc.TargetPath;
                Marshal.FinalReleaseComObject(sc);
                return TargetUser.MapToUserProfile(t);
            }
            catch { return null; }
        }

        public void Dispose()
        {
            try { Marshal.FinalReleaseComObject(shell); } catch { }
        }
    }
}
