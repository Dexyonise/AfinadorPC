using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// «Mantener desactivado». Algunos programas (Office, actualizadores…) se vuelven a activar
    /// solos. Lo que el usuario apaga en la app se recuerda en «inicio.mantener» y una tarea del
    /// Programador de tareas (\AfinadorPC\Mantener inicio) ejecuta «AfinadorPC.exe /enforce»:
    ///   - al iniciar sesión, y
    ///   - en cuanto Windows registra (evento 7040) que uno de esos servicios cambió de tipo de inicio.
    /// /enforce vuelve a apagar lo que se haya reactivado y se cierra. No hay proceso residente.
    /// Formato de cada elemento (separado por «¦»):
    ///   ap¦hive¦rutaStartupApproved¦valor¦nombre    (Run y carpeta de Inicio)
    ///   task¦ruta¦nombre                            (tarea programada)
    ///   svc¦servicio¦modo(3|4)¦nombreVisible        (servicio)
    ///   st¦familia¦tarea¦nombre                     (tarea de inicio de app de la Store)
    ///   bg¦familia¦nombre                           (segundo plano de app de la Store)
    /// </summary>
    static class StartupKeeper
    {
        public const string Key = "inicio.mantener";
        const string Sep = "¦";
        public const string TaskName = "Mantener inicio";

        static string KeyOf(StartupEntry e)
        {
            switch (e.Kind)
            {
                case StartupKind.RunKey:
                case StartupKind.StartupFolder: return string.Join(Sep, "ap", ((int)e.Hive).ToString(), e.ApprovedPath, e.ValueName, e.Name);
                case StartupKind.Task: return string.Join(Sep, "task", e.TaskPath, e.Name);
                case StartupKind.Service: return string.Join(Sep, "svc", e.ServiceName, e.StartMode == 4 ? "4" : "3", e.Name);
                case StartupKind.StoreTask: return string.Join(Sep, "st", e.PackageFamily, e.StoreTaskId, e.Name);
                default: return string.Join(Sep, "bg", e.PackageFamily, e.Name);
            }
        }

        /// <summary>Identidad sin el modo ni el nombre, para reemplazar entradas anteriores.</summary>
        static string Ident(string key)
        {
            var p = key.Split(new[] { Sep }, StringSplitOptions.None);
            switch (p[0])
            {
                case "ap": return string.Join(Sep, p.Take(4));
                case "task": return string.Join(Sep, p.Take(2));
                case "svc": return string.Join(Sep, p.Take(2));
                case "st": return string.Join(Sep, p.Take(3));
                default: return string.Join(Sep, p.Take(2));
            }
        }

        static List<string> Load() { return Settings.Get(Key, "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList(); }
        static void Save(List<string> l) { Settings.Put(Key, string.Join("|", l)); }

        /// <summary>Llamado al cambiar algo desde la app: apagado = se mantiene; encendido = se olvida.</summary>
        public static void Remember(StartupEntry e, bool keepOff)
        {
            try
            {
                string k = KeyOf(e), id = Ident(k);
                var l = Load().Where(x => !string.Equals(Ident(x), id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (keepOff) l.Add(k);
                Save(l);
                EnsureTask(l);
            }
            catch (Exception ex) { Log.Write("Mantener inicio: " + ex.Message); }
        }

        /// <summary>
        /// Primera vez: lo que ya estaba apagado (por el usuario, con la app o con AVG) se mantiene así.
        /// Los servicios solo si los apagó la app (constan en servicios.desactivados).
        /// </summary>
        public static void SeedIfNeeded(IEnumerable<StartupEntry> all)
        {
            if (Settings.Has(Key)) return;
            var mine = StartupManager.DisabledServices();
            var l = new List<string>();
            foreach (var e in all)
            {
                if (e.Kind == StartupKind.Service)
                {
                    if (!mine.ContainsKey(e.ServiceName)) continue;
                    var c = new StartupEntry { Kind = e.Kind, ServiceName = e.ServiceName, Name = e.Name, StartMode = e.StartMode == 4 ? 4 : 3 };
                    l.Add(KeyOf(c));
                }
                else if (!e.Enabled) l.Add(KeyOf(e));
            }
            Save(l);
            Log.Write("Mantener inicio: se recuerdan " + l.Count + " elementos desactivados.");
            try { EnsureTask(l); } catch (Exception ex) { Log.Write("Mantener inicio (tarea): " + ex.Message); }
        }

        /// <summary>
        /// Una vez por usuario de sesión: lo que ese usuario ya tiene apagado en su propio inicio (Run y carpeta
        /// de Inicio de HKCU, apps de la Store y su segundo plano) pasa a mantenerse apagado. Hace falta porque antes
        /// la app trabajaba sobre el perfil de la cuenta elevada y no veía el inicio de este usuario.
        /// </summary>
        public static void SeedUserIfNeeded(IEnumerable<StartupEntry> all = null)
        {
            if (TargetUser.Sid == null || !Settings.Has(Key)) return; // sin lista aún: la primera siembra (SeedIfNeeded) ya lo incluye
            string flag = "inicio.semillaUsuario." + TargetUser.Sid;
            if (Settings.Has(flag)) return;
            try
            {
                if (all == null) all = StartupManager.Scan().SelectMany(g => g.Items).ToList();
                var l = Load();
                var ids = new HashSet<string>(l.Select(Ident), StringComparer.OrdinalIgnoreCase);
                var added = new List<string>();
                foreach (var e in all)
                {
                    bool userScope = ((e.Kind == StartupKind.RunKey || e.Kind == StartupKind.StartupFolder) && e.Hive == RegistryHive.CurrentUser)
                                     || e.Kind == StartupKind.StoreTask || e.Kind == StartupKind.StoreBackground;
                    if (!userScope || e.Enabled) continue;
                    string k = KeyOf(e);
                    if (ids.Add(Ident(k))) { l.Add(k); added.Add(e.Name); }
                }
                if (added.Count > 0) { Save(l); EnsureTask(l); }
                Settings.Put(flag, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                Log.Write("Mantener inicio: " + (added.Count == 0 ? "nada nuevo que recordar" : "se recuerdan apagados " + added.Count + " elementos del inicio de " + TargetUser.DisplayName + ": " + string.Join(", ", added.Distinct())) + ".");
            }
            catch (Exception ex) { Log.Write("Mantener inicio (inicio del usuario): " + ex.Message); }
        }

        public static int Count { get { return Load().Count; } }

        // ---------- Volver a apagar lo reactivado ----------

        static int ToInt(object o) { try { return o == null ? 0 : Convert.ToInt32(o); } catch { return 0; } }

        /// <summary>Devuelve los nombres de lo que se había reactivado y se ha vuelto a apagar.</summary>
        public static List<string> Enforce(bool apply = true)
        {
            var fixedNames = new List<string>();
            foreach (var k in Load())
            {
                var p = k.Split(new[] { Sep }, StringSplitOptions.None);
                try
                {
                    switch (p[0])
                    {
                        case "ap":
                            {
                                var hive = (RegistryHive)int.Parse(p[1]);
                                using (var bk = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                                using (var ak = apply ? bk.CreateSubKey(p[2]) : bk.OpenSubKey(p[2]))
                                {
                                    var b = ak == null ? null : ak.GetValue(p[3]) as byte[];
                                    bool on = b == null || b.Length == 0 || (b[0] & 1) == 0;
                                    if (!on) break;
                                    if (!apply) { fixedNames.Add(p[4]); break; }
                                    var nb = new byte[12];
                                    nb[0] = 3;
                                    Array.Copy(BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc()), 0, nb, 4, 8);
                                    ak.SetValue(p[3], nb, RegistryValueKind.Binary);
                                    fixedNames.Add(p[4]);
                                }
                            }
                            break;
                        case "task":
                            {
                                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                                svc.Connect();
                                dynamic t;
                                try { t = svc.GetFolder("\\").GetTask(p[1]); } catch { break; } // ya no existe
                                if (t.Enabled) { if (apply) t.Enabled = false; fixedNames.Add(p[2]); }
                            }
                            break;
                        case "svc":
                            {
                                int cur;
                                using (var bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                                using (var sk = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + p[1]))
                                {
                                    if (sk == null) break;
                                    cur = ToInt(sk.GetValue("Start"));
                                }
                                int want = p[2] == "4" ? 4 : 3;
                                if (cur == want || (want == 3 && cur == 4)) break;
                                if (!apply) { fixedNames.Add(p[3] + " (ahora " + (cur == 2 ? "automático" : cur.ToString()) + ")"); break; }
                                string o;
                                int rc = Proc.Run("sc.exe", "config \"" + p[1] + "\" start= " + (want == 4 ? "disabled" : "demand"), out o);
                                if (rc == 0) fixedNames.Add(p[3]);
                                else Log.Write("Mantener inicio: no se pudo volver a apagar " + p[3] + ": " + o);
                            }
                            break;
                        case "st":
                            using (var tk = Registry.CurrentUser.OpenSubKey(StartupManager.StoreTasksKey + "\\" + p[1] + "\\" + p[2], apply))
                            {
                                if (tk == null) break;
                                int s = ToInt(tk.GetValue("State"));
                                if (s == 2 || s == 4) { if (apply) tk.SetValue("State", 1, RegistryValueKind.DWord); fixedNames.Add(p[3]); }
                            }
                            break;
                        case "bg":
                            using (var fk = Registry.CurrentUser.OpenSubKey(StartupManager.BackgroundKey + "\\" + p[1], apply))
                            {
                                if (fk == null) break;
                                bool blocked = ToInt(fk.GetValue("Disabled")) == 1 || ToInt(fk.GetValue("DisabledByUser")) == 1;
                                if (!blocked && !apply) fixedNames.Add(p[2]);
                                else if (!blocked)
                                {
                                    fk.SetValue("Disabled", 1, RegistryValueKind.DWord);
                                    fk.SetValue("DisabledByUser", 1, RegistryValueKind.DWord);
                                    fixedNames.Add(p[2]);
                                }
                            }
                            break;
                    }
                }
                catch (Exception ex) { Log.Write("Mantener inicio (" + k + "): " + ex.Message); }
            }
            if (fixedNames.Count > 0 && apply)
            {
                Log.Write("Mantener inicio: se habían reactivado solos y se volvieron a apagar: " + string.Join(", ", fixedNames.Distinct()));
                Settings.Put("inicio.revertidos", DateTime.Now.ToString("d 'de' MMMM, HH:mm", Fmt.Es) + " · " + string.Join(", ", fixedNames.Distinct()));
            }
            return fixedNames.Distinct().ToList();
        }

        // ---------- Tarea programada ----------

        static dynamic Service()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc;
        }

        static string Xml(string s) { return SecurityElement.Escape(s); }

        /// <summary>Crea/actualiza la tarea si hay algo que mantener; la borra si no.</summary>
        public static void EnsureTask(List<string> items)
        {
            if (!Proc.IsAdmin) return;
            dynamic svc = Service();
            dynamic folder;
            try { folder = svc.GetFolder("\\" + AutoClean.TaskFolder); }
            catch { folder = svc.GetFolder("\\").CreateFolder(AutoClean.TaskFolder); }

            if (items.Count == 0)
            {
                try { folder.DeleteTask(TaskName, 0); } catch { }
                return;
            }

            dynamic def = svc.NewTask(0);
            def.RegistrationInfo.Description = "Afinador PC: vuelve a desactivar lo que apagaste en «Procesos de inicio» si un programa lo reactiva. Se quita desde la propia app volviendo a activar esos elementos.";
            def.RegistrationInfo.Author = "Afinador PC";
            // Como SYSTEM: no depende de que la cuenta elevada inicie sesión ni de su contraseña.
            // /enforce trabaja sobre el usuario que tenga la sesión iniciada (TargetUser).
            def.Principal.UserId = "S-1-5-18";
            def.Principal.LogonType = 5;  // cuenta de servicio
            def.Principal.RunLevel = 1;
            def.Settings.StartWhenAvailable = true;
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            def.Settings.ExecutionTimeLimit = "PT5M";
            def.Settings.MultipleInstances = 2; // si ya está en curso, no lanzar otra
            def.Settings.Hidden = true;

            dynamic logon = def.Triggers.Create(9); // al iniciar sesión cualquier usuario
            logon.Delay = "PT20S";

            // En cuanto un servicio vigilado cambie de tipo de inicio (evento 7040 del Administrador de control de servicios)
            var names = items.Select(k => k.Split(new[] { Sep }, StringSplitOptions.None)).Where(p => p[0] == "svc" && p.Length > 3).Select(p => p[3]).Distinct().ToList();
            if (names.Count > 0)
            {
                string cond = string.Join(" or ", names.Select(n => "Data='" + Xml(n).Replace("'", "&apos;") + "'"));
                dynamic ev = def.Triggers.Create(0);
                ev.Subscription = "<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[Provider[@Name='Service Control Manager'] and (EventID=7040)]] and *[EventData[" + cond + "]]</Select></Query></QueryList>";
            }

            string exe = Assembly.GetExecutingAssembly().Location;
            dynamic a = def.Actions.Create(0);
            a.Path = exe;
            a.Arguments = "/enforce";
            a.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);

            folder.RegisterTaskDefinition(TaskName, def, 6, "SYSTEM", null, 5, null);
        }

        public static bool TaskExists()
        {
            try { Service().GetFolder("\\" + AutoClean.TaskFolder).GetTask(TaskName); return true; }
            catch { return false; }
        }
    }
}
