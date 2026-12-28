using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Usuario sobre el que trabaja la app: el de la sesión de Windows, no la cuenta con la que se eleva.
    ///
    /// El usuario estándar acepta el aviso de UAC con otra cuenta, y las tareas
    /// programadas se ejecutan como SYSTEM. Sin esto, todo lo que es «del usuario» (HKCU, AppData,
    /// Temp, Escritorio, inicio por usuario, ajustes y telemetría por usuario, y los propios datos de la
    /// app) iría al perfil de esa otra cuenta.
    ///
    /// Al arrancar el proceso, antes de usar el registro o AppPaths:
    ///   - HKEY_CURRENT_USER se redirige a HKEY_USERS\&lt;SID del usuario de la sesión&gt; (RegOverridePredefKey):
    ///     vale para Registry.CurrentUser, Registry.GetValue("HKEY_CURRENT_USER\...") y OpenBaseKey.
    ///   - Las variables de perfil (USERPROFILE, APPDATA, LOCALAPPDATA, TEMP, TMP…) pasan a las del usuario,
    ///     también para los programas que lance la app.
    ///   - UserDirs.Get sustituye a Environment.GetFolderPath para las carpetas del usuario.
    /// La primera vez que se usa con un usuario, se traen los datos de la app (ajustes.ini, log…) del perfil
    /// donde estaban.
    /// </summary>
    static class TargetUser
    {
        /// <summary>Se encontró usuario de sesión (y, si no es la cuenta del proceso, se redirigió).</summary>
        public static bool Found { get; private set; }
        /// <summary>El usuario de la sesión no es la cuenta del proceso: HKCU y el perfil están redirigidos.</summary>
        public static bool Redirected { get; private set; }
        public static string Sid { get; private set; }
        public static string Name { get; private set; }      // DOMINIO\usuario
        public static string Profile { get; private set; }
        public static int SessionId { get; private set; }
        /// <summary>Qué pasó al iniciar (para el registro y el diagnóstico).</summary>
        public static string Detail { get; private set; }

        static IntPtr hiveHandle = IntPtr.Zero;
        static readonly object Lk = new object();

        // ---------- Windows ----------

        const int WTSUserName = 5, WTSDomainName = 7;
        const int WTSActive = 0;
        static readonly IntPtr HKEY_USERS = new IntPtr(unchecked((int)0x80000003));
        static readonly IntPtr HKEY_CURRENT_USER = new IntPtr(unchecked((int)0x80000001));

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);
        [DllImport("kernel32.dll")] static extern int WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid, out int session);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegOpenKeyEx(IntPtr key, string sub, int options, int sam, out IntPtr result);
        [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr key, IntPtr newKey);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WTS_SESSION_INFO { public int SessionId; public IntPtr WinStationName; public int State; }

        static string SessionString(int session, int what)
        {
            IntPtr buf; int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, session, what, out buf, out bytes)) return null;
            try { return Marshal.PtrToStringUni(buf); } finally { WTSFreeMemory(buf); }
        }

        /// <summary>Usuario de una sesión («DOMINIO\usuario») o null si no tiene.</summary>
        public static string SessionUser(int session)
        {
            if (session < 0) return null;
            string u = SessionString(session, WTSUserName);
            if (string.IsNullOrEmpty(u)) return null;
            string d = SessionString(session, WTSDomainName);
            return string.IsNullOrEmpty(d) ? u : d + "\\" + u;
        }

        public static int OwnSession()
        {
            int s;
            return ProcessIdToSessionId(System.Diagnostics.Process.GetCurrentProcess().Id, out s) ? s : -1;
        }

        /// <summary>Sesión con usuario sobre la que trabajar: la del propio proceso; si es la 0 (servicio o
        /// tarea sin sesión), la de la consola y, si no tiene usuario, la primera sesión activa (escritorio remoto).</summary>
        public static int UserSession()
        {
            int own = OwnSession();
            if (own > 0) return SessionUser(own) != null ? own : -1;
            int console = WTSGetActiveConsoleSessionId();
            if (console > 0 && console != -1 && SessionUser(console) != null) return console;
            IntPtr info; int count;
            if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out info, out count)) return -1;
            try
            {
                int size = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                for (int i = 0; i < count; i++)
                {
                    var s = (WTS_SESSION_INFO)Marshal.PtrToStructure(new IntPtr(info.ToInt64() + i * size), typeof(WTS_SESSION_INFO));
                    if (s.SessionId > 0 && s.State == WTSActive && SessionUser(s.SessionId) != null) return s.SessionId;
                }
            }
            finally { WTSFreeMemory(info); }
            return -1;
        }

        static string ToSid(string account)
        {
            try { return ((SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier))).Value; }
            catch { return null; }
        }

        /// <summary>SID del usuario de la sesión indicada (null si no tiene).</summary>
        public static string SidOfSession(int session)
        {
            string u = SessionUser(session);
            return u == null ? null : ToSid(u);
        }

        static string ProfileOf(string sid)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + sid))
                {
                    var p = k == null ? null : k.GetValue("ProfileImagePath") as string;
                    return string.IsNullOrEmpty(p) ? null : Environment.ExpandEnvironmentVariables(p).TrimEnd('\\');
                }
            }
            catch { return null; }
        }

        // ---------- Inicio ----------

        /// <summary>
        /// Busca el usuario de la sesión y, si no es la cuenta del proceso, redirige HKCU y el perfil.
        /// Se puede llamar varias veces: cuando ya encontró usuario no hace nada.
        /// No usa Log ni Settings (aún no apuntarían al usuario correcto).
        /// </summary>
        public static bool Init()
        {
            lock (Lk)
            {
                if (Found) return true;
                try
                {
                    string ownSid = WindowsIdentity.GetCurrent().User.Value;
                    int session = UserSession();
                    string account = SessionUser(session);
                    string sid = account == null ? null : ToSid(account);
                    if (sid == null) { Detail = "sin usuario con sesión iniciada"; return false; }

                    SessionId = session; Sid = sid; Name = account;
                    if (string.Equals(sid, ownSid, StringComparison.OrdinalIgnoreCase))
                    {
                        Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                        Found = true;
                        Detail = "la app se ejecuta como el propio usuario de la sesión (" + account + ")";
                        return true;
                    }

                    string profile = ProfileOf(sid);
                    IntPtr h;
                    int rc = RegOpenKeyEx(HKEY_USERS, sid, 0, 0x2001F /* KEY_READ | KEY_WRITE */, out h);
                    if (rc != 0 || profile == null)
                    {
                        Detail = "no se pudo abrir el registro o el perfil de " + account + " (código " + rc + ")";
                        return false;
                    }
                    string sourceDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AfinadorPC");
                    OwnProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
                    rc = RegOverridePredefKey(HKEY_CURRENT_USER, h);
                    if (rc != 0) { Detail = "no se pudo redirigir HKCU (código " + rc + ")"; return false; }
                    hiveHandle = h;
                    Profile = profile;
                    SetEnvironment(account, profile);
                    Redirected = true; Found = true;
                    Detail = "la app se ejecuta como " + WindowsIdentity.GetCurrent().Name + " y trabaja sobre " + account;
                    Migrate(sourceDataDir);
                    return true;
                }
                catch (Exception ex) { Detail = "error al buscar el usuario: " + ex.Message; return false; }
            }
        }

        static void SetEnvironment(string account, string profile)
        {
            int bs = account.IndexOf('\\');
            Environment.SetEnvironmentVariable("USERPROFILE", profile);
            Environment.SetEnvironmentVariable("USERNAME", bs >= 0 ? account.Substring(bs + 1) : account);
            if (bs > 0) Environment.SetEnvironmentVariable("USERDOMAIN", account.Substring(0, bs));
            if (profile.Length > 2 && profile[1] == ':')
            {
                Environment.SetEnvironmentVariable("HOMEDRIVE", profile.Substring(0, 2));
                Environment.SetEnvironmentVariable("HOMEPATH", profile.Substring(2));
            }
            string roaming = ShellFolder("AppData") ?? Path.Combine(profile, @"AppData\Roaming");
            string local = ShellFolder("Local AppData") ?? Path.Combine(profile, @"AppData\Local");
            Environment.SetEnvironmentVariable("APPDATA", roaming);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", local);
            string temp = Path.Combine(local, "Temp");
            Environment.SetEnvironmentVariable("TEMP", temp);
            Environment.SetEnvironmentVariable("TMP", temp);
            // Variables propias del usuario (OneDrive, TEMP personalizado…); PATH no, que se combina con el del sistema
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey("Environment"))
                    if (k != null)
                        foreach (var n in k.GetValueNames())
                        {
                            if (n.Length == 0 || n.Equals("Path", StringComparison.OrdinalIgnoreCase)) continue;
                            var v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                            if (v != null) Environment.SetEnvironmentVariable(n, Environment.ExpandEnvironmentVariables(v));
                        }
            }
            catch { }
        }

        /// <summary>Carpeta del usuario según «User Shell Folders» de su registro (ya redirigido), expandida con sus variables.</summary>
        internal static string ShellFolder(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    var v = k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if (string.IsNullOrEmpty(v)) return null;
                    return Environment.ExpandEnvironmentVariables(v).TrimEnd('\\');
                }
            }
            catch { return null; }
        }

        // ---------- Datos de la app ----------

        static readonly string[] DataFiles = { "ajustes.ini", "afinador.log", "vigilante.txt", "cookies-permitidas-AVG.txt" };

        /// <summary>
        /// Primera vez con este usuario: si su carpeta de datos no tiene ajustes.ini, se copian los datos de la app
        /// del perfil donde estaban (el de la cuenta que se elevaba). Se copia, no se mueve: el original queda de respaldo.
        /// </summary>
        static void Migrate(string ownDataDir)
        {
            using (var m = new Mutex(false, @"Global\AfinadorPC.Migracion"))
            {
                bool got = false;
                try { try { got = m.WaitOne(30000); } catch (AbandonedMutexException) { got = true; } } catch { }
                try
                {
                    string target = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), "AfinadorPC");
                    if (File.Exists(Path.Combine(target, "ajustes.ini"))) return;
                    string source = FindSourceDataDir(ownDataDir, target);
                    if (source == null) return;
                    Directory.CreateDirectory(target);
                    foreach (var f in DataFiles)
                    {
                        string s = Path.Combine(source, f);
                        if (File.Exists(s)) File.Copy(s, Path.Combine(target, f), false);
                    }
                    CopyDir(Path.Combine(source, "CopiasRegistro"), Path.Combine(target, "CopiasRegistro"));
                    PendingMigration = source;
                }
                catch (Exception ex) { MigrationError = ex.Message; }
                finally { if (got) try { m.ReleaseMutex(); } catch { } }
            }
        }

        /// <summary>Carpeta de la que se trajeron los datos en este arranque (para anotarlo cuando ya haya Log).</summary>
        public static string PendingMigration { get; private set; }
        public static string MigrationError { get; private set; }

        static void CopyDir(string from, string to)
        {
            if (!Directory.Exists(from)) return;
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from))
            {
                string d = Path.Combine(to, Path.GetFileName(f));
                if (!File.Exists(d)) File.Copy(f, d);
            }
        }

        /// <summary>De dónde traer los datos: la carpeta de la cuenta del proceso si tiene ajustes.ini; si no (SYSTEM),
        /// el perfil local con el ajustes.ini más reciente.</summary>
        static string FindSourceDataDir(string ownDataDir, string target)
        {
            if (!string.Equals(ownDataDir, target, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(ownDataDir, "ajustes.ini")))
                return ownDataDir;
            string best = null; DateTime bestTime = DateTime.MinValue;
            try
            {
                using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    foreach (var sid in pl.GetSubKeyNames())
                    {
                        string p = ProfileOf(sid);
                        if (p == null) continue;
                        string d = Path.Combine(p, @"AppData\Local\AfinadorPC");
                        string ini = Path.Combine(d, "ajustes.ini");
                        if (string.Equals(d, target, StringComparison.OrdinalIgnoreCase) || !File.Exists(ini)) continue;
                        var t = File.GetLastWriteTime(ini);
                        if (t > bestTime) { bestTime = t; best = d; }
                    }
            }
            catch { }
            return best;
        }

        /// <summary>Tras la copia, con Log y Settings ya en la carpeta nueva: lo que se adoptó automáticamente del
        /// registro de la otra cuenta en «Optimizaciones» se olvida, y el vigilante adoptará el estado real de este usuario.</summary>
        public static void AfterMigration()
        {
            if (MigrationError != null) Log.Write("Usuario: no se pudieron traer los datos de la app: " + MigrationError);
            if (PendingMigration == null) return;
            Log.Write("Usuario: la app ahora trabaja sobre " + Name + ". Datos traídos de " + PendingMigration + " (el original se conserva).");
            try
            {
                int n = Optim.ForgetAdoptedUserOptions();
                if (n > 0) Log.Write("Usuario: " + n + " opciones por usuario de Optimizaciones que solo se habían adoptado de la otra cuenta dejan de mantenerse; se adoptará el estado de " + Name + ".");
            }
            catch (Exception ex) { Log.Write("Usuario (optimizaciones): " + ex.Message); }
            PendingMigration = null;
        }

        /// <summary>Perfil de la cuenta con la que se ejecuta el proceso (otra cuenta, SYSTEM…), si se redirigió.</summary>
        public static string OwnProfile { get; private set; }

        /// <summary>
        /// Windows resuelve algunas rutas con la cuenta del proceso y no con las variables: p. ej. el destino de un
        /// acceso directo (WScript.Shell / IShellLink) a «%LOCALAPPDATA%\Programs\…» sale en el perfil de la cuenta elevada o de
        /// SYSTEM. Esto lo devuelve al perfil del usuario de la sesión. Sin esto, la limpieza de accesos directos
        /// borraba los del usuario por «destino inexistente».
        /// </summary>
        public static string MapToUserProfile(string path)
        {
            if (!Redirected || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(OwnProfile)) return path;
            if (path.StartsWith(OwnProfile + "\\", StringComparison.OrdinalIgnoreCase))
                return Profile + path.Substring(OwnProfile.Length);
            return path;
        }

        /// <summary>Texto para la ficha de Inicio.</summary>
        public static string DisplayName
        {
            get
            {
                if (Name == null) return Environment.UserName;
                int bs = Name.IndexOf('\\');
                return bs >= 0 ? Name.Substring(bs + 1) : Name;
            }
        }
    }

    /// <summary>
    /// Desde SYSTEM en la sesión 0: lanza un proceso, también como SYSTEM, dentro de la sesión del usuario
    /// (copia del token propio con otro número de sesión; necesita SeTcbPrivilege, que SYSTEM tiene).
    /// </summary>
    static class SessionLauncher
    {
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool DuplicateTokenEx(IntPtr token, int access, IntPtr attrs, int level, int type, out IntPtr newToken);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool SetTokenInformation(IntPtr token, int infoClass, ref int info, int length);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, int len, IntPtr prev, IntPtr retLen);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessAsUser(IntPtr token, string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, int flags,
                                               IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct TOKEN_PRIVILEGES { public int Count; public long Luid; public int Attributes; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        const int TOKEN_ALL_ACCESS = 0xF01FF, MAXIMUM_ALLOWED = 0x02000000, TokenSessionId = 12;
        const int CREATE_NO_WINDOW = 0x08000000, CREATE_UNICODE_ENVIRONMENT = 0x400;

        static void Enable(IntPtr token, string privilege)
        {
            long luid;
            if (!LookupPrivilegeValue(null, privilege, out luid)) return;
            var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attributes = 2 /* SE_PRIVILEGE_ENABLED */ };
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Devuelve null si arrancó; si no, el motivo.</summary>
        public static string StartInSession(string exe, string args, int session)
        {
            IntPtr own = IntPtr.Zero, dup = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ALL_ACCESS, out own)) return "OpenProcessToken " + Marshal.GetLastWin32Error();
                Enable(own, "SeTcbPrivilege"); Enable(own, "SeAssignPrimaryTokenPrivilege"); Enable(own, "SeIncreaseQuotaPrivilege");
                if (!DuplicateTokenEx(own, MAXIMUM_ALLOWED, IntPtr.Zero, 2 /* Impersonation */, 1 /* Primary */, out dup)) return "DuplicateTokenEx " + Marshal.GetLastWin32Error();
                int s = session;
                if (!SetTokenInformation(dup, TokenSessionId, ref s, 4)) return "SetTokenInformation " + Marshal.GetLastWin32Error();
                var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), lpDesktop = @"winsta0\default" };
                PROCESS_INFORMATION pi;
                if (!CreateProcessAsUser(dup, exe, "\"" + exe + "\" " + args, IntPtr.Zero, IntPtr.Zero, false, CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT,
                                         IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi))
                    return "CreateProcessAsUser " + Marshal.GetLastWin32Error();
                CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
            finally { if (dup != IntPtr.Zero) CloseHandle(dup); if (own != IntPtr.Zero) CloseHandle(own); }
        }
    }

    /// <summary>Carpetas del usuario de la sesión (ver TargetUser). Las comunes se piden a Windows como siempre.</summary>
    static class UserDirs
    {
        public static string Get(Environment.SpecialFolder f)
        {
            if (!TargetUser.Redirected) return Environment.GetFolderPath(f);
            string shell = null;
            switch (f)
            {
                case Environment.SpecialFolder.UserProfile: return TargetUser.Profile;
                case Environment.SpecialFolder.ApplicationData: return Environment.GetEnvironmentVariable("APPDATA");
                case Environment.SpecialFolder.LocalApplicationData: return Environment.GetEnvironmentVariable("LOCALAPPDATA");
                case Environment.SpecialFolder.DesktopDirectory: shell = "Desktop"; break;
                case Environment.SpecialFolder.Desktop: shell = "Desktop"; break;
                case Environment.SpecialFolder.Startup: shell = "Startup"; break;
                case Environment.SpecialFolder.StartMenu: shell = "Start Menu"; break;
                case Environment.SpecialFolder.Programs: shell = "Programs"; break;
                case Environment.SpecialFolder.MyDocuments: shell = "Personal"; break;
                case Environment.SpecialFolder.Favorites: shell = "Favorites"; break;
                case Environment.SpecialFolder.Recent: shell = "Recent"; break;
                case Environment.SpecialFolder.SendTo: shell = "SendTo"; break;
                case Environment.SpecialFolder.MyPictures: shell = "My Pictures"; break;
                case Environment.SpecialFolder.MyMusic: shell = "My Music"; break;
                case Environment.SpecialFolder.MyVideos: shell = "My Video"; break;
                case Environment.SpecialFolder.InternetCache: shell = "Cache"; break;
                case Environment.SpecialFolder.Cookies: shell = "Cookies"; break;
                case Environment.SpecialFolder.History: shell = "History"; break;
                default: return Environment.GetFolderPath(f);
            }
            return TargetUser.ShellFolder(shell) ?? Environment.GetFolderPath(f);
        }
    }
}
