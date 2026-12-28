using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace AfinadorPC
{
    /// <summary>
    /// Vigilante («volver a apagar al cerrar», como el Modo de suspensión de TuneUp).
    ///
    /// Para los programas que el usuario apagó del todo en «Procesos de inicio»: si los abre,
    /// funcionan con normalidad; cuando cierra su última ventana, se espera un poco y se apaga lo
    /// que dejaron en marcha por detrás (procesos de su carpeta y sus servicios).
    ///
    /// Gasto mínimo:
    ///   - Es «AfinadorPC.exe /vigilante» sin ventana: no carga WPF.
    ///   - Funciona por avisos, sin sondeos. Windows avisa de cada programa que arranca (WMI
    ///     Win32_ProcessStartTrace) y del cierre de los vigilados (espera sobre su identificador).
    ///     Mientras tanto el proceso está dormido: 0 % de CPU.
    ///   - Prioridad baja y memoria recortada tras arrancar.
    /// Lo lanza la tarea \AfinadorPC\Vigilante al iniciar sesión, o la app al activarlo.
    /// La lista de programas la escribe la app en %LOCALAPPDATA%\AfinadorPC\vigilante.txt.
    /// </summary>
    static class Vigilante
    {
        public const string TaskName = "Vigilante";
        public const string SettingKey = "vigilante.activo";
        // Globales: el vigilante (SYSTEM) y la app (cuenta elevada) pueden estar en sesiones distintas
        const string StopEventName = @"Global\AfinadorPC.Vigilante.Parar";
        const string MutexName = @"Global\AfinadorPC.Vigilante";

        static System.Security.Principal.SecurityIdentifier[] Owners()
        {
            return new[] { new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null),
                           new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null) };
        }

        static Mutex CreateMutex()
        {
            var sec = new System.Security.AccessControl.MutexSecurity();
            foreach (var s in Owners())
                sec.AddAccessRule(new System.Security.AccessControl.MutexAccessRule(s, System.Security.AccessControl.MutexRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            bool created;
            return new Mutex(false, MutexName, out created, sec);
        }

        static EventWaitHandle CreateStopEvent()
        {
            var sec = new System.Security.AccessControl.EventWaitHandleSecurity();
            foreach (var s in Owners())
                sec.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(s, System.Security.AccessControl.EventWaitHandleRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            bool created;
            return new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName, out created, sec);
        }
        static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);

        public static string ListFile { get { return Path.Combine(AppPaths.DataDir, "vigilante.txt"); } }

        class Watch
        {
            public string Name;
            public List<string> Dirs = new List<string>();      // con «\» final
            public List<string> Services = new List<string>();
            public Timer Pending;
            /// <summary>El usuario abrió una ventana del programa desde la última vez que se apagó.</summary>
            public bool HadWindow;
        }

        /// <summary>Servicios detenidos por el vigilante (hora) y los que Windows volvió a arrancar: esos se dejan en paz.</summary>
        static readonly Dictionary<string, DateTime> stoppedAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> neededByWindows = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Antitrampas y lanzadores de juegos: detenerlos con una partida abierta expulsaría del juego.
        /// Nunca se vigilan.
        /// </summary>
        static readonly string[] Unsafe =
        {
            "vanguard", "riot", "anticheat", "anti-cheat", "easyanticheat", "battleye", "punkbuster", "faceit", "vgc",
            "epic", "eos", "steam", "hoyoplay", "hoyoverse", "battle.net", "blizzard", "ubisoft", "ea app", "electronic arts",
            "gog galaxy", "xbox", "gameinput", "rockstar", "nexon", "garena", "tencent"
        };

        static bool IsUnsafe(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.ToLowerInvariant();
            return Unsafe.Any(u => t.Contains(u));
        }

        static List<Watch> watches = new List<Watch>();
        static readonly object Lk = new object();
        static readonly HashSet<int> tracked = new HashSet<int>();

        // ---------- Lado de la app: qué vigilar ----------

        /// <summary>
        /// Escribe la lista de programas vigilados: grupos con todo su inicio apagado y con carpetas
        /// propias (no de Windows ni de la Store). Formato: «nombre\tcarpeta;carpeta\tservicio;servicio».
        /// </summary>
        public static void WriteList(IEnumerable<StartupGroup> groups)
        {
            var lines = new List<string>();
            string self = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) + "\\";
            foreach (var g in groups)
            {
                if (!g.HasStartup || g.Enabled) continue; // solo lo apagado del todo
                if (IsUnsafe(g.Name)) continue;
                var items = g.StartupItems;
                if (items.Any(i => i.Kind == StartupKind.StoreTask)) continue; // la Store ya suspende sus apps
                var dirs = new List<string>();
                foreach (var i in items)
                {
                    string d = SafeDir(i.ExePath);
                    if (d == null || !IsSpecific(d) || d.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (d.IndexOf("Kaspersky", StringComparison.OrdinalIgnoreCase) >= 0) continue; // se protege a sí mismo
                    if (IsUnsafe(d)) continue;
                    if (self.StartsWith(d, StringComparison.OrdinalIgnoreCase) || d.StartsWith(self, StringComparison.OrdinalIgnoreCase)) continue;
                    dirs.Add(d);
                }
                // Quitar subcarpetas de carpetas ya incluidas
                dirs = dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                dirs = dirs.Where(d => !dirs.Any(o => o.Length < d.Length && d.StartsWith(o, StringComparison.OrdinalIgnoreCase))).ToList();
                var svcs = items.Where(i => i.Kind == StartupKind.Service && !IsUnsafe(i.ServiceName) && !IsUnsafe(i.Name)).Select(i => i.ServiceName).Distinct().ToList();
                if (dirs.Count == 0 && svcs.Count == 0) continue;
                lines.Add(g.Name.Replace("\t", " ") + "\t" + string.Join(";", dirs) + "\t" + string.Join(";", svcs));
            }
            try
            {
                string text = string.Join(Environment.NewLine, lines);
                if (!File.Exists(ListFile) || File.ReadAllText(ListFile, Encoding.UTF8) != text)
                    File.WriteAllText(ListFile, text, Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("Vigilante (lista): " + ex.Message); }
        }

        static string SafeDir(string p)
        {
            try { return string.IsNullOrEmpty(p) || !File.Exists(p) ? null : Path.GetDirectoryName(p).TrimEnd('\\') + "\\"; } catch { return null; }
        }

        /// <summary>Carpeta propia de un programa (no «C:\Program Files\» ni «...\Common Files\» a secas).</summary>
        static bool IsSpecific(string d)
        {
            if (PathUtil.IsSystemPath(d)) return false;
            string t = d.TrimEnd('\\');
            if (t.Count(c => c == '\\') < 2) return false;
            foreach (var root in new[] { AppPaths.ProgramFiles, AppPaths.ProgramFilesX86, AppPaths.Local, AppPaths.Roaming, AppPaths.ProgramData,
                                         Path.Combine(AppPaths.ProgramFiles, "Common Files"), Path.Combine(AppPaths.ProgramFilesX86, "Common Files"),
                                         Path.Combine(AppPaths.ProgramFiles, @"Common Files\Microsoft Shared"), Path.Combine(AppPaths.Local, "Programs") })
                if (string.Equals(t, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        // ---------- Lado de la app: encender / apagar ----------

        public static bool Enabled { get { return Settings.Get(SettingKey, "0") == "1"; } }

        /// <summary>Enciende o apaga el vigilante y lo comprueba: ajuste, tarea y proceso. Devuelve si todo quedó como se pidió.</summary>
        public static bool SetEnabled(bool on, out string detail)
        {
            Settings.Put(SettingKey, on ? "1" : "0");
            RegisterTask(on);
            if (on) ReplaceOtherCopy();
            if (on) StartNow(); else StopNow();
            bool running = WaitRunning(on, 20000); // la tarea lo lanza en la sesión y sustituye al anterior
            if (!on && running)
            {
                // No respondió a la señal: se cierra el proceso (solo el que se lanzó con /vigilante)
                KillProcesses();
                running = WaitRunning(false, 4000);
            }
            bool task = TaskExists();
            bool setting = Enabled;
            bool ok = on ? running && task && setting : !running && !task && !setting;
            detail = (on ? "proceso " + (running ? "en marcha" : "NO arrancó") + ", tarea de inicio de sesión " + (task ? "registrada" : "NO registrada")
                         : "proceso " + (running ? "SIGUE en marcha" : "detenido") + ", tarea de inicio de sesión " + (task ? "SIGUE registrada" : "borrada"));
            Log.Write("Vigilante " + (on ? "activado" : "desactivado") + " (" + (ok ? "comprobado: " : "COMPROBACIÓN FALLIDA: ") + detail + ").");
            return ok;
        }

        static string MyExe { get { return Assembly.GetExecutingAssembly().Location; } }

        static bool SamePath(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>Rutas de los .exe de los vigilantes en marcha (por si la app se movió de carpeta).</summary>
        static List<string> RunningExes()
        {
            var l = new List<string>();
            try
            {
                // Por nombre de ejecutable (el de esta copia y el habitual) y lanzado con /vigilante como argumento
                var names = new[] { Path.GetFileName(MyExe), "AfinadorPC.exe" }.Distinct(StringComparer.OrdinalIgnoreCase);
                string where = string.Join(" OR ", names.Select(n => "Name = '" + n.Replace("'", "''") + "'"));
                using (var s = new ManagementObjectSearcher("SELECT ExecutablePath, CommandLine FROM Win32_Process WHERE " + where))
                    foreach (ManagementObject mo in s.Get())
                        using (mo)
                        {
                            string exe = Convert.ToString(mo["ExecutablePath"]), cmd = Convert.ToString(mo["CommandLine"]);
                            if (string.IsNullOrEmpty(exe) || !cmd.TrimEnd().EndsWith("/vigilante", StringComparison.OrdinalIgnoreCase)) continue;
                            l.Add(exe);
                        }
            }
            catch (Exception ex) { Log.Write("Vigilante (buscar procesos): " + ex.Message); }
            return l;
        }

        /// <summary>Si el vigilante en marcha es de otra carpeta (la app se movió), lo cierra para que arranque el de esta.</summary>
        static void ReplaceOtherCopy()
        {
            if (!IsRunning()) return;
            var exes = RunningExes();
            if (exes.Count == 0 || exes.All(x => SamePath(x, MyExe))) return;
            Log.Write("Vigilante: el que estaba en marcha es de otra carpeta (" + string.Join(", ", exes.Where(x => !SamePath(x, MyExe))) + "); se reemplaza por " + MyExe + ".");
            StopNow();
            if (WaitRunning(false, 8000)) return;
            KillProcesses();
            WaitRunning(false, 4000);
        }

        /// <summary>Ruta del .exe que arranca la tarea de inicio de sesión (null si no hay tarea).</summary>
        static string TaskExe()
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                dynamic t = svc.GetFolder("\\" + AutoClean.TaskFolder).GetTask(TaskName);
                foreach (dynamic a in t.Definition.Actions) return Convert.ToString(a.Path);
            }
            catch { }
            return null;
        }

        /// <summary>Al abrir la app (como administrador): si el vigilante está encendido pero su tarea apunta a un
        /// .exe que ya no existe (se movió la app), lo pasa a esta carpeta. Devuelve un texto si cambió algo.</summary>
        public static string FixLocation()
        {
            if (!Enabled) return null;
            string task = TaskExe();
            // Solo si de verdad se movió: el .exe de la tarea ya no existe (o no hay tarea). Una copia abierta
            // desde otra carpeta no se lleva el vigilante; para eso está apagarlo y encenderlo a mano.
            if (task != null && (SamePath(task, MyExe) || File.Exists(task))) return null;
            string detail;
            bool ok = SetEnabled(true, out detail);
            return ok ? "El vigilante se pasó a la carpeta actual de la app (" + Path.GetDirectoryName(MyExe) + ")." : null;
        }

        static bool WaitRunning(bool want, int ms)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (IsRunning() != want && DateTime.Now < until) Thread.Sleep(200);
            return IsRunning();
        }

        /// <summary>Cierra los procesos «/vigilante» salvo este. Devuelve cuántos cerró.</summary>
        static int KillProcesses()
        {
            int n = 0, me = Process.GetCurrentProcess().Id;
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'AfinadorPC.exe'"))
                    foreach (ManagementObject mo in s.Get())
                        using (mo)
                        {
                            string cmd = Convert.ToString(mo["CommandLine"]);
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            if (pid == me || cmd.IndexOf("/vigilante", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            try { using (var p = Process.GetProcessById(pid)) { p.Kill(); p.WaitForExit(3000); n++; } } catch { }
                        }
            }
            catch (Exception ex) { if (TargetUser.Found) Log.Write("Vigilante (cerrar): " + ex.Message); }
            return n;
        }

        public static bool TaskExists()
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                svc.GetFolder("\\" + AutoClean.TaskFolder).GetTask(TaskName);
                return true;
            }
            catch { return false; }
        }

        public static bool IsRunning()
        {
            try { using (Mutex.OpenExisting(MutexName)) return true; } catch { return false; }
        }

        /// <summary>Lo arranca la tarea (como SYSTEM, que lo pasa a la sesión del usuario); si no hay tarea, esta copia.</summary>
        static void StartNow()
        {
            if (IsRunning()) return;
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                svc.GetFolder("\\" + AutoClean.TaskFolder).GetTask(TaskName).Run(null);
                return;
            }
            catch (Exception ex) { Log.Write("Vigilante: no se pudo arrancar con la tarea (" + ex.Message + "); se arranca directamente."); }
            string exe = Assembly.GetExecutingAssembly().Location;
            Process.Start(new ProcessStartInfo(exe, "/vigilante") { UseShellExecute = false, CreateNoWindow = true });
        }

        static void StopNow()
        {
            try { using (var ev = EventWaitHandle.OpenExisting(StopEventName)) ev.Set(); } catch { }
        }

        static void RegisterTask(bool on)
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            dynamic folder;
            try { folder = svc.GetFolder("\\" + AutoClean.TaskFolder); }
            catch { folder = svc.GetFolder("\\").CreateFolder(AutoClean.TaskFolder); }
            if (!on) { try { folder.DeleteTask(TaskName, 0); } catch { } return; }

            dynamic def = svc.NewTask(0);
            def.RegistrationInfo.Description = "Afinador PC: cuando cierras un programa que apagaste en «Procesos de inicio», apaga lo que dejó en marcha por detrás, y mantiene lo que elegiste en Ajustes, Telemetría y Optimizaciones. Se ejecuta como SYSTEM y trabaja dentro de la sesión del usuario. Se desactiva desde la propia app.";
            def.RegistrationInfo.Author = "Afinador PC";
            // SYSTEM: no depende de que la cuenta elevada inicie sesión ni de su contraseña. El proceso de la tarea
            // (sesión 0) solo lanza el vigilante dentro de la sesión del usuario, para que vea sus ventanas.
            def.Principal.UserId = "S-1-5-18";
            def.Principal.LogonType = 5;
            def.Principal.RunLevel = 1;
            def.Settings.StartWhenAvailable = true;
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            def.Settings.ExecutionTimeLimit = "PT0S"; // sin límite
            def.Settings.MultipleInstances = 0;     // en paralelo: el nuevo sustituye al anterior (ver Run)
            def.Settings.Priority = 7;              // prioridad baja
            def.Settings.Hidden = true;
            dynamic logon = def.Triggers.Create(9); // al iniciar sesión cualquier usuario
            logon.Delay = "PT30S"; // que arranque después del resto del inicio de sesión
            dynamic boot = def.Triggers.Create(8);  // al arrancar (si ya hay sesión, p. ej. inicio automático)
            boot.Delay = "PT1M";
            string exe = Assembly.GetExecutingAssembly().Location;
            dynamic a = def.Actions.Create(0);
            a.Path = exe;
            a.Arguments = "/vigilante";
            a.WorkingDirectory = Path.GetDirectoryName(exe);
            folder.RegisterTaskDefinition(TaskName, def, 6, "SYSTEM", null, 5, null);
        }

        // ---------- Modo /vigilante ----------

        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

        public static int Run()
        {
            // 1) Tarea como SYSTEM (sesión 0): desde ahí no se ven las ventanas del usuario. Se lanza esta misma
            //    copia dentro de la sesión del usuario y se termina. Sin nadie con sesión no hay nada que hacer:
            //    la tarea vuelve a ejecutarse al iniciar sesión.
            if (TargetUser.OwnSession() == 0)
            {
                int session = TargetUser.UserSession();
                if (session <= 0) return 0;
                string err = SessionLauncher.StartInSession(Assembly.GetExecutingAssembly().Location, "/vigilante", session);
                if (err == null) return 0;
                // No se pudo: se queda en la sesión 0 (mantiene lo vigilado, pero no ve ventanas)
                if (TargetUser.Found) Log.Write("Vigilante: no se pudo pasar a la sesión del usuario (" + err + "); se queda en segundo plano sin ver ventanas.");
            }
            if (!TargetUser.Found) return 0; // sesión sin usuario

            // 2) Uno solo en todo el equipo: si ya hay otro, se le pide que pare y, si no lo hace, se cierra.
            using (var mutex = CreateMutex())
            {
                bool owned = false;
                try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                if (!owned)
                {
                    try { using (var other = EventWaitHandle.OpenExisting(StopEventName)) other.Set(); } catch { }
                    try { owned = mutex.WaitOne(15000); } catch (AbandonedMutexException) { owned = true; }
                    if (!owned)
                    {
                        KillProcesses();
                        try { owned = mutex.WaitOne(5000); } catch (AbandonedMutexException) { owned = true; }
                    }
                    if (!owned) { Log.Write("Vigilante: el anterior no se cerró; esta copia termina."); return 1; }
                    Log.Write("Vigilante: se sustituyó al que estaba en marcha.");
                }
                // Versiones anteriores (señales locales de su sesión) no ven la señal global: se cierran
                int old = KillProcesses();
                if (old > 0) Log.Write("Vigilante: se cerraron " + old + " copias anteriores.");
                try { return RunOwned(); }
                finally { try { mutex.ReleaseMutex(); } catch { } }
            }
        }

        static int RunOwned()
        {
            {
                using (var stop = CreateStopEvent())
                {
                    stop.Reset(); // por si quedaba señalado de la parada del anterior
                    // Si cambia el usuario de la sesión (cierre de sesión, cambio rápido de usuario), este termina:
                    // el siguiente inicio de sesión lanza otro para el usuario nuevo
                    var sessionCheck = new Timer(_ =>
                    {
                        try
                        {
                            string now = TargetUser.SidOfSession(TargetUser.SessionId);
                            if (!string.Equals(now, TargetUser.Sid, StringComparison.OrdinalIgnoreCase))
                            { Log.Write("Vigilante: " + TargetUser.Name + " ya no tiene la sesión; se detiene."); stop.Set(); }
                        }
                        catch { }
                    }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
                    try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle; } catch { }
                    Load();
                    Log.Write("Vigilante en marcha para " + TargetUser.Name + " (sesión " + TargetUser.OwnSession() + ", " + System.Security.Principal.WindowsIdentity.GetCurrent().Name + "): " + watches.Count + " programas vigilados.");

                    // Programas ya abiertos al arrancar
                    foreach (var p in Process.GetProcesses()) { try { Track(p.Id, null); } catch { } finally { p.Dispose(); } }

                    // Aviso de Windows por cada programa que arranca
                    var q = new WqlEventQuery("Win32_ProcessStartTrace");
                    using (var w = new ManagementEventWatcher(q))
                    {
                        w.EventArrived += (s, e) =>
                        {
                            try { Track(Convert.ToInt32(e.NewEvent["ProcessID"]), null); } catch { }
                        };
                        try { w.Start(); }
                        catch (Exception ex) { Log.Write("Vigilante: no se pudo activar el aviso de programas (¿sin permisos de administrador?): " + ex.Message); return 1; }

                        // Recargar la lista cuando la app la cambie
                        using (var fw = new FileSystemWatcher(AppPaths.DataDir, "vigilante.txt"))
                        {
                            fw.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                            fw.Changed += delegate { Thread.Sleep(300); Load(); };
                            fw.Created += delegate { Thread.Sleep(300); Load(); };
                            fw.EnableRaisingEvents = true;

                            // Telemetría bloqueada desde la app: se comprueba a los 2 min, cada 10 min y cuando
                            // Windows anota que un servicio cambió de tipo de inicio (evento 7040)
                            guardTimer = new Timer(_ => TeleGuard(), null, TimeSpan.FromMinutes(2), GuardPeriod);
                            // Windows avisa al cambiar una clave vigilada del registro o una tarea programada
                            var regThread = new Thread(() => RegWatchLoop(stop)) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                            regThread.Start();
                            FileSystemWatcher taskWatch = null;
                            try
                            {
                                taskWatch = new FileSystemWatcher(Path.Combine(Environment.SystemDirectory, "Tasks")) { IncludeSubdirectories = true,
                                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                                FileSystemEventHandler onTask = delegate { Poke(); };
                                taskWatch.Changed += onTask; taskWatch.Created += onTask; taskWatch.Deleted += onTask;
                                taskWatch.Renamed += delegate { Poke(); };
                                taskWatch.EnableRaisingEvents = true;
                            }
                            catch (Exception ex) { Log.Write("Vigilante: no se pudo activar el aviso de tareas: " + ex.Message); }
                            System.Diagnostics.Eventing.Reader.EventLogWatcher svcWatch = null;
                            try
                            {
                                svcWatch = new System.Diagnostics.Eventing.Reader.EventLogWatcher(new System.Diagnostics.Eventing.Reader.EventLogQuery("System",
                                    System.Diagnostics.Eventing.Reader.PathType.LogName, "*[System[Provider[@Name='Service Control Manager'] and (EventID=7040)]]"));
                                svcWatch.EventRecordWritten += (s, e) =>
                                {
                                    if (e.EventRecord != null) e.EventRecord.Dispose();
                                    Poke(); // agrupa varios cambios seguidos
                                };
                                svcWatch.Enabled = true;
                            }
                            catch (Exception ex) { Log.Write("Vigilante: no se pudo activar el aviso de servicios: " + ex.Message); }

                            GC.Collect();
                            try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); } catch { }
                            stop.WaitOne(); // dormido hasta que lo paren (la app o el cierre de sesión)
                            if (svcWatch != null) { try { svcWatch.Enabled = false; svcWatch.Dispose(); } catch { } }
                            if (taskWatch != null) { try { taskWatch.EnableRaisingEvents = false; taskWatch.Dispose(); } catch { } }
                            guardTimer.Dispose();
                        }
                        w.Stop();
                    }
                    sessionCheck.Dispose();
                    Log.Write("Vigilante detenido.");
                }
            }
            return 0;
        }

        static Timer guardTimer;
        static int guarding;
        /// <summary>Revisión de respaldo de lo mantenido (los avisos de Windows suelen adelantarse).</summary>
        static readonly TimeSpan GuardPeriod = TimeSpan.FromMinutes(10);
        static DateTime lastGuard = DateTime.MinValue;

        /// <summary>Algo vigilado cambió: revisar en 15 s (agrupa cambios seguidos), y como mucho una vez por minuto.</summary>
        static void Poke()
        {
            var wait = TimeSpan.FromSeconds(15);
            var gap = lastGuard.AddMinutes(1) - DateTime.Now;
            if (gap > wait) wait = gap;
            try { if (guardTimer != null) guardTimer.Change(wait, GuardPeriod); } catch { }
        }

        // ---------- Avisos del registro ----------

        [DllImport("advapi32.dll")]
        static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool subtree, int filter, Microsoft.Win32.SafeHandles.SafeWaitHandle ev, bool async);
        const int RegNotifyName = 1, RegNotifyLastSet = 4;

        /// <summary>Claves fijas: variables de entorno (telemetría de .NET y PowerShell).</summary>
        static readonly string[] FixedKeys = { @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", @"HKEY_CURRENT_USER\Environment" };
        static List<string> regKeys = new List<string>();
        static readonly AutoResetEvent regRebuild = new AutoResetEvent(false);

        /// <summary>Tras cada revisión: si cambió lo que se mantiene, se vuelven a armar los avisos.</summary>
        static void UpdateRegKeys()
        {
            var keys = new List<string>(FixedKeys);
            try { keys.AddRange(WinTweaks.GuardedRegistryKeys()); } catch (Exception ex) { Log.Write("Vigilante: claves de telemetría: " + ex.Message); }
            try { keys.AddRange(Optim.GuardedRegistryKeys()); } catch (Exception ex) { Log.Write("Vigilante: claves de optimizaciones: " + ex.Message); }
            keys = keys.Select(k => k.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            lock (regRebuild)
            {
                if (keys.Count == regKeys.Count && !keys.Except(regKeys, StringComparer.OrdinalIgnoreCase).Any()) return;
                regKeys = keys;
            }
            regRebuild.Set();
        }

        /// <summary>Abre la clave (o, si no existe, la más cercana por encima vigilando sus subclaves).</summary>
        static Microsoft.Win32.RegistryKey OpenForNotify(string spec, out bool subtree)
        {
            subtree = spec.StartsWith("*");
            string path = subtree ? spec.Substring(1) : spec;
            int i = path.IndexOf('\\');
            if (i < 0) return null;
            string hive = path.Substring(0, i).ToUpperInvariant(), sub = path.Substring(i + 1);
            var h = hive == "HKEY_LOCAL_MACHINE" || hive == "HKLM" ? Microsoft.Win32.RegistryHive.LocalMachine
                  : hive == "HKEY_CURRENT_USER" || hive == "HKCU" ? Microsoft.Win32.RegistryHive.CurrentUser
                  : hive == "HKEY_CLASSES_ROOT" || hive == "HKCR" ? Microsoft.Win32.RegistryHive.ClassesRoot
                  : hive == "HKEY_USERS" || hive == "HKU" ? Microsoft.Win32.RegistryHive.Users : (Microsoft.Win32.RegistryHive)0;
            if (h == 0) return null;
            using (var root = Microsoft.Win32.RegistryKey.OpenBaseKey(h, Microsoft.Win32.RegistryView.Registry64))
                while (sub.Length > 0)
                {
                    try
                    {
                        var k = root.OpenSubKey(sub, Microsoft.Win32.RegistryKeyPermissionCheck.ReadSubTree, System.Security.AccessControl.RegistryRights.ReadKey);
                        if (k != null) return k;
                    }
                    catch { }
                    int j = sub.LastIndexOf('\\');
                    if (j <= 0) return null;   // nunca la raíz de una colmena entera
                    sub = sub.Substring(0, j);
                    subtree = true;
                }
            return null;
        }

        /// <summary>Hilo propio: los avisos asíncronos del registro se cancelan si termina el hilo que los pidió.</summary>
        static void RegWatchLoop(WaitHandle stop)
        {
            while (true)
            {
                List<string> keys;
                lock (regRebuild) keys = regKeys.ToList();
                var opened = new List<Microsoft.Win32.RegistryKey>();
                var events = new List<WaitHandle> { stop, regRebuild };
                try
                {
                    foreach (var spec in keys)
                    {
                        if (events.Count >= 64) break;   // límite de WaitAny
                        bool subtree;
                        var k = OpenForNotify(spec, out subtree);
                        if (k == null) continue;
                        var ev = new AutoResetEvent(false);
                        if (RegNotifyChangeKeyValue(k.Handle, subtree, RegNotifyName | RegNotifyLastSet, ev.SafeWaitHandle, true) == 0) { opened.Add(k); events.Add(ev); }
                        else { k.Dispose(); ev.Dispose(); }
                    }
                    int hit = WaitHandle.WaitAny(events.ToArray());
                    if (hit == 0) return;
                    if (hit >= 2) Poke();
                }
                catch (Exception ex) { Log.Write("Vigilante: aviso del registro: " + ex.Message); if (stop.WaitOne(TimeSpan.FromMinutes(5))) return; }
                finally
                {
                    foreach (var k in opened) k.Dispose();          // cerrar la clave cancela su aviso
                    foreach (var ev in events.Skip(2)) ev.Dispose();
                }
            }
        }

        /// <summary>Vuelve a bloquear la telemetría que el usuario bloqueó en la app y algo reactivó.</summary>
        static void TeleGuard()
        {
            if (Interlocked.Exchange(ref guarding, 1) == 1) return;
            try
            {
                Settings.Reload(); // la app puede haber cambiado la lista
                var again = WinTweaks.TeleGuard();
                if (again.Count > 0) Log.Write("Vigilante: se había deshecho y se volvió a poner (telemetría o ajustes de Windows): " + string.Join(", ", again) + ".");
            }
            catch (Exception ex) { Log.Write("Vigilante (telemetría): " + ex.Message); }
            try
            {
                var opt = Optim.Guard();
                if (opt.Count > 0) Log.Write("Vigilante: se había deshecho y se volvió a poner (Optimizaciones): " + string.Join(", ", opt) + ".");
            }
            catch (Exception ex) { Log.Write("Vigilante (optimizaciones): " + ex.Message); }
            try { UpdateRegKeys(); } catch (Exception ex) { Log.Write("Vigilante (avisos): " + ex.Message); }
            finally
            {
                lastGuard = DateTime.Now;
                Interlocked.Exchange(ref guarding, 0);
                GC.Collect();
                try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); } catch { }
            }
        }

        static void Load()
        {
            var list = new List<Watch>();
            try
            {
                if (File.Exists(ListFile))
                    foreach (var line in File.ReadAllLines(ListFile, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length < 3) continue;
                        var w = new Watch { Name = p[0] };
                        w.Dirs.AddRange(p[1].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                        w.Services.AddRange(p[2].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                        list.Add(w);
                    }
            }
            catch (Exception ex) { Log.Write("Vigilante (cargar): " + ex.Message); }
            lock (Lk) watches = list;
        }

        static Watch Owner(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (Lk) return watches.FirstOrDefault(w => w.Dirs.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>Si el proceso es de un programa vigilado, se espera (sin coste) a que termine.</summary>
        static void Track(int pid, string path)
        {
            if (pid <= 4) return;
            path = path ?? Native.ProcessPath(pid);
            var w = Owner(path);
            if (w == null) return;
            lock (Lk) { if (!tracked.Add(pid)) return; }
            Process p;
            try { p = Process.GetProcessById(pid); p.EnableRaisingEvents = true; }
            catch { lock (Lk) tracked.Remove(pid); return; }
            // Dos vistazos (a los 5 y 30 s) para saber si el usuario abrió una ventana de este programa
            foreach (int ms in new[] { 5000, 30000 })
            {
                Timer peek = null;
                peek = new Timer(_ =>
                {
                    try { using (var q = Process.GetProcessById(pid)) if (q.MainWindowHandle != IntPtr.Zero) w.HadWindow = true; } catch { }
                    try { peek.Dispose(); } catch { }
                }, null, ms, Timeout.Infinite);
            }
            p.Exited += delegate
            {
                lock (Lk) tracked.Remove(pid);
                p.Dispose();
                Schedule(w);
            };
            // Puede haber terminado antes de enganchar el aviso
            try { if (p.HasExited) { lock (Lk) tracked.Remove(pid); Schedule(w); } } catch { }
        }

        /// <summary>Tras cerrarse algo del programa, se comprueba pasado un margen (por si reabre o cambia de ventana).</summary>
        static void Schedule(Watch w)
        {
            lock (Lk)
            {
                if (w.Pending != null) w.Pending.Dispose();
                w.Pending = new Timer(_ => Check(w), null, Grace, Timeout.InfiniteTimeSpan);
            }
        }

        static readonly string[] KeepNames = { "setup", "install", "update", "upgrade", "msiexec", "uninst", "patch" };

        static void Check(Watch w)
        {
            try
            {
                // ¿Sigue abierto con alguna ventana? Entonces el usuario lo está usando: no se toca.
                var procs = new List<Process>();
                foreach (var p in Process.GetProcesses())
                {
                    string path = null;
                    try { path = Native.ProcessPath(p.Id); } catch { }
                    if (path != null && w.Dirs.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase))) procs.Add(p);
                    else p.Dispose();
                }
                bool inUse = procs.Any(p => { try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; } });
                if (inUse) { w.HadWindow = true; foreach (var p in procs) p.Dispose(); return; }
                // Solo si el usuario abrió y cerró el programa; la actividad de fondo no se toca
                if (!w.HadWindow) { foreach (var p in procs) p.Dispose(); return; }
                w.HadWindow = false;

                var stopped = new List<string>();
                // 1) Servicios: se detienen por la vía normal (sin matar su proceso)
                foreach (var s in w.Services)
                {
                    try
                    {
                        lock (Lk) if (neededByWindows.Contains(s)) continue;
                        using (var sc = new ServiceController(s))
                        {
                            if (sc.Status != ServiceControllerStatus.Running || !sc.CanStop) continue;
                            DateTime last;
                            bool recent;
                            lock (Lk) recent = stoppedAt.TryGetValue(s, out last) && DateTime.Now - last < TimeSpan.FromMinutes(15);
                            if (recent)
                            {
                                // Lo detuvimos hace poco y Windows lo volvió a arrancar: lo necesita. No se pelea.
                                lock (Lk) neededByWindows.Add(s);
                                Log.Write("Vigilante: Windows volvió a arrancar el servicio " + s + " (lo necesita); se deja en marcha hasta el próximo reinicio.");
                                continue;
                            }
                            sc.Stop();
                            try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } catch { }
                            lock (Lk) stoppedAt[s] = DateTime.Now;
                            stopped.Add("servicio " + s);
                        }
                    }
                    catch { }
                }
                // 2) Procesos que sigan en marcha por detrás (sin ventana)
                foreach (var p in procs)
                {
                    try
                    {
                        string n = p.ProcessName.ToLowerInvariant();
                        if (KeepNames.Any(k => n.Contains(k))) continue; // nunca cortar una instalación o actualización
                        if (p.HasExited) continue; // era el de un servicio ya detenido
                        p.Kill();
                        stopped.Add(p.ProcessName);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                if (stopped.Count > 0) Log.Write("Vigilante: " + w.Name + " se cerró; se apagó lo que quedaba por detrás: " + string.Join(", ", stopped.Distinct()));
            }
            catch (Exception ex) { Log.Write("Vigilante (" + w.Name + "): " + ex.Message); }
            finally
            {
                try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); } catch { }
            }
        }
    }
}
