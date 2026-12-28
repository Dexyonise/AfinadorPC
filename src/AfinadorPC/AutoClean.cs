using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace AfinadorPC
{
    /// <summary>
    /// Limpieza automática. La programación la ejecuta el Programador de tareas de Windows
    /// (tarea \AfinadorPC\Limpieza automatica), que lanza "AfinadorPC.exe /auto": limpia sin
    /// ventana y se cierra. Afinador PC no queda residente.
    /// </summary>
    static class AutoClean
    {
        public const string TaskFolder = "AfinadorPC";
        public const string TaskName = "Limpieza automatica";

        public static readonly string[] Freqs = { "daily", "weekly", "biweekly", "monthly" };
        public static readonly string[] FreqNames = { "Todos los días", "Todas las semanas", "Cada dos semanas", "Todos los meses" };
        public static readonly string[] DayNames = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };
        /// <summary>Qué se borra: todo, o todo salvo lo de la última semana (días que se conservan).</summary>
        public static readonly int[] Delays = { 0, 7 };
        public static readonly string[] DelayNames = { "Limpiar todo", "Limpiar todo, pero conservar lo de la última semana" };

        public static string[] Hours()
        {
            var l = new List<string>();
            for (int h = 0; h < 24; h++) { l.Add(h.ToString("00") + ":00"); l.Add(h.ToString("00") + ":30"); }
            return l.ToArray();
        }

        // ---- Ajustes ----

        public static string Freq { get { return Settings.Get("auto.frecuencia", "weekly"); } }
        public static int Day { get { int d; return int.TryParse(Settings.Get("auto.dia", "0"), out d) && d >= 0 && d < 7 ? d : 0; } }
        public static string Hour { get { return Settings.Get("auto.hora", "12:00"); } }
        /// <summary>0 = limpiar todo; 7 = conservar lo de la última semana (los valores antiguos de 14 y 30 días pasan a 7).</summary>
        public static int Delay { get { int d; return int.TryParse(Settings.Get("auto.demora", "0"), out d) && d > 0 ? 7 : 0; } }
        public static bool Notify { get { return Settings.Get("auto.notificar", "1") == "1"; } }

        public static string Describe() { return Describe(Freq, Day, Hour); }

        public static string Describe(string freq, int day, string hour)
        {
            int i = Array.IndexOf(Freqs, freq);
            string f = FreqNames[i < 0 ? 1 : i];
            if (day < 0 || day > 6) day = 0;
            switch (freq)
            {
                case "daily": return f + " a las " + hour;
                case "monthly": return "Todos los meses, el primer " + DayNames[day] + " a las " + hour;
                default: return f + ", el " + DayNames[day] + " a las " + hour;
            }
        }

        public static List<AutoGroup> BuildGroups()
        {
            BrowserCleaner.MigrateSettings();
            HashSet<string> sel = Settings.Has("auto.elementos") ? new HashSet<string>(Settings.GetList("auto.elementos")) : null;
            Func<string, bool, bool> on = (key, def) => sel == null ? def : sel.Contains(key);

            var disk = new AutoGroup { Key = "disk", Name = "Limpieza del disco", Description = "Temporales, cachés, registros de actividad, informes de errores y papelera." };
            foreach (var c in DiskCleaner.Categories()) disk.Add("disk:" + c.Key, c.Name, on("disk:" + c.Key, c.DefaultSimple));

            var br = new AutoGroup { Key = "browser", Name = "Limpieza del navegador", Description = "Se aplica a todos los navegadores compatibles. Los que estén abiertos a esa hora se omiten." };
            br.Add("browser:cache", "Caché", on("browser:cache", true));
            br.Add("browser:history", "Historial de navegación", on("browser:history", false));
            br.Add("browser:downloads", "Historial de descargas", on("browser:downloads", false));
            br.Add("browser:trackcookies", "Cookies de seguimiento (publicidad y analítica)", on("browser:trackcookies", true));
            br.Add("browser:cookies", "Otras cookies (se conservan las de «Cookies permitidas»)", on("browser:cookies", false));
            br.Add("browser:formdata", "Datos de formularios (autocompletar)", on("browser:formdata", false));

            var reg = new AutoGroup { Key = "registry", Name = "Claves de registro rotas", Description = "Entradas que apuntan a programas o archivos que ya no existen (modo conservador)." };
            foreach (var c in RegistryCleaner.Categories()) reg.Add("registry:" + c.Key, c.Name, on("registry:" + c.Key, true));

            var sc = new AutoGroup { Key = "shortcuts", Name = "Accesos directos rotos", Description = "Accesos que apuntan a programas o archivos que ya no existen." };
            foreach (var c in ShortcutCleaner.Categories()) sc.Add("shortcuts:" + c.Key, c.Name, on("shortcuts:" + c.Key, c.DefaultSimple));

            var pv = new AutoGroup { Key = "privacy", Name = "Rastros de privacidad", Description = "Listas de recientes de Windows y Office, búsquedas y portapapeles. Tus archivos no se tocan." };
            foreach (var c in PrivacyCleaner.Categories()) pv.Add("privacy:" + c.Key, c.Name, on("privacy:" + c.Key, false));

            var groups = new List<AutoGroup> { disk, br, reg, sc, pv };
            foreach (var g in groups) g.RefreshCheck();
            return groups;
        }

        public static void SaveItems(IEnumerable<AutoGroup> groups)
        {
            Settings.PutList("auto.elementos", groups.SelectMany(g => g.Items).Where(i => i.Checked).Select(i => i.Key));
        }

        // ---- Programador de tareas ----

        static dynamic Service()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc;
        }

        public static void Register()
        {
            dynamic svc = Service();
            dynamic folder;
            try { folder = svc.GetFolder("\\" + TaskFolder); }
            catch { folder = svc.GetFolder("\\").CreateFolder(TaskFolder); }

            dynamic def = svc.NewTask(0);
            def.RegistrationInfo.Description = "Limpieza automática de Afinador PC. Se configura o elimina desde la propia app.";
            def.RegistrationInfo.Author = "Afinador PC";
            // Como SYSTEM: no depende de que la cuenta elevada inicie sesión. /auto se relanza en la sesión del
            // usuario y limpia lo de ese usuario (TargetUser); si no hay nadie con sesión a esa hora, no hace nada.
            def.Principal.UserId = "S-1-5-18";
            def.Principal.LogonType = 5;
            def.Principal.RunLevel = 1;
            def.Settings.StartWhenAvailable = true;  // si el equipo estaba apagado, se ejecuta al encenderlo
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            def.Settings.ExecutionTimeLimit = "PT4H";  // margen para las actualizaciones automáticas
            def.Settings.MultipleInstances = 2;      // no lanzar otra si ya hay una en curso

            var parts = Hour.Split(':');
            int h = int.Parse(parts[0]), m = parts.Length > 1 ? int.Parse(parts[1]) : 0;
            string start = DateTime.Today.AddHours(h).AddMinutes(m).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            short mask = (short)(1 << Day);
            switch (Freq)
            {
                case "daily":
                    {
                        dynamic t = def.Triggers.Create(2);
                        t.StartBoundary = start;
                        t.DaysInterval = (short)1;
                    }
                    break;
                case "monthly":
                    {
                        dynamic t = def.Triggers.Create(5);
                        t.StartBoundary = start;
                        t.DaysOfWeek = mask;
                        t.WeeksOfMonth = (short)1;
                        t.MonthsOfYear = (short)0xFFF;
                    }
                    break;
                default:
                    {
                        dynamic t = def.Triggers.Create(3);
                        t.StartBoundary = start;
                        t.DaysOfWeek = mask;
                        t.WeeksInterval = (short)(Freq == "biweekly" ? 2 : 1);
                    }
                    break;
            }

            string exe = Assembly.GetExecutingAssembly().Location;
            dynamic a = def.Actions.Create(0);
            a.Path = exe;
            a.Arguments = "/auto";
            a.WorkingDirectory = Path.GetDirectoryName(exe);

            folder.RegisterTaskDefinition(TaskName, def, 6, "SYSTEM", null, 5, null);
            Log.Write("Limpieza automática programada: " + Describe() + " (" + exe + ")");
        }

        public static void Unregister()
        {
            try
            {
                dynamic svc = Service();
                dynamic folder = svc.GetFolder("\\" + TaskFolder);
                try { folder.DeleteTask(TaskName, 0); } catch { }
                svc.GetFolder("\\").DeleteFolder(TaskFolder, 0);
                Log.Write("Limpieza automática desactivada (tarea eliminada).");
            }
            catch { } // no existía
        }

        public static bool IsRegistered()
        {
            try { dynamic svc = Service(); svc.GetFolder("\\" + TaskFolder).GetTask(TaskName); return true; }
            catch { return false; }
        }

        public static string Status()
        {
            // Una línea por dato: programación, próxima, última y resultado
            string last = Settings.Get("auto.ultimo", "");
            int cut = last.IndexOf(" · ", StringComparison.Ordinal);
            if (cut > 0) last = last.Substring(0, cut) + "\n" + char.ToUpper(last[cut + 3]) + last.Substring(cut + 4);
            try
            {
                dynamic svc = Service();
                dynamic t = svc.GetFolder("\\" + TaskFolder).GetTask(TaskName);
                DateTime next = t.NextRunTime;
                string s = "Activada · " + Describe() + ".";
                if (next.Year > 2000) s += "\nPróxima: " + next.ToString("dddd d 'de' MMMM, HH:mm", Fmt.Es) + ".";
                return s + (last.Length > 0 ? "\nÚltima: " + last : "");
            }
            catch
            {
                return "Desactivada." + (last.Length > 0 ? "\nÚltima: " + last : "");
            }
        }

        // ---- Ejecución ----

        /// <param name="updates">También actualiza los programas marcados con «Auto» (solo desde la tarea programada).</param>
        public static string Run(bool notify, bool updates = false)
        {
            BrowserCleaner.MigrateSettings();
            var sel = new HashSet<string>(Settings.GetList("auto.elementos"));
            int delay = Delay;
            DateTime limit = DateTime.Now.AddDays(-delay);
            long freed = 0;
            int items = 0, failed = 0;
            var notes = new List<string>();

            Work.Report(0.02, "disco");
            foreach (var c in DiskCleaner.Categories().Where(c => sel.Contains("disk:" + c.Key)))
            {
                try
                {
                    var r = DiskCleaner.Scan(c.Key);
                    var files = (r.Payload as List<FileEntry>) ?? new List<FileEntry>();
                    if (delay > 0) files = files.Where(f => f.Modified < limit).ToList();
                    if (r.Count == 0) continue; // nada que limpiar (papelera vacía, sin puntos de restauración antiguos…)
                    var t = DiskCleaner.Clean(c.Key, files);
                    freed += t.Freed; items += t.Ok; failed += t.Failed;
                }
                catch (Exception ex) { Log.Write("Auto/disco " + c.Key + ": " + ex.Message); }
            }

            Work.Report(0.45, "navegadores");
            var kinds = new[] { "cache", "history", "downloads", "trackcookies", "cookies", "formdata" }.Where(k => sel.Contains("browser:" + k)).ToList();
            if (kinds.Count > 0)
            {
                try
                {
                    var wl = BrowserCleaner.Whitelist();
                    foreach (var b in BrowserCleaner.Scan(wl, delay > 0 ? -delay * 24 : 0))
                    {
                        if (Proc.IsRunning(b.ProcessName)) { notes.Add(b.Name + " estaba abierto y se omitió"); continue; }
                        foreach (var i in b.Items) i.Checked = i.Enabled && kinds.Contains(i.Kind);
                        var t = BrowserCleaner.Clean(b, wl);
                        freed += t.Freed; items += t.Ok; failed += t.Failed;
                    }
                }
                catch (Exception ex) { Log.Write("Auto/navegador: " + ex.Message); }
            }

            Work.Report(0.65, "registro");
            var regKeys = RegistryCleaner.Categories().Select(c => c.Key).Where(k => sel.Contains("registry:" + k)).ToList();
            if (regKeys.Count > 0)
            {
                try
                {
                    var rr = RegistryCleaner.Scan();
                    var issues = regKeys.SelectMany(k => rr[k]).ToList();
                    if (issues.Count > 0)
                    {
                        int ok, fail;
                        RegistryCleaner.Clean(issues, out ok, out fail);
                        items += ok; failed += fail;
                    }
                }
                catch (Exception ex) { Log.Write("Auto/registro: " + ex.Message); notes.Add("registro: " + ex.Message); }
            }

            Work.Report(0.8, "accesos directos");
            var scKeys = ShortcutCleaner.Categories().Select(c => c.Key).Where(k => sel.Contains("shortcuts:" + k)).ToList();
            if (scKeys.Count > 0)
            {
                try
                {
                    var sr = ShortcutCleaner.Scan(scKeys);
                    var links = sr.Values.SelectMany(r => (r.Payload as List<FileEntry>) ?? new List<FileEntry>()).ToList();
                    if (links.Count > 0)
                    {
                        var t = ShortcutCleaner.Clean(links);
                        items += t.Ok; failed += t.Failed;
                    }
                }
                catch (Exception ex) { Log.Write("Auto/accesos: " + ex.Message); }
            }

            Work.Report(0.9, "rastros de privacidad");
            foreach (var c in PrivacyCleaner.Categories().Where(c => sel.Contains("privacy:" + c.Key)))
            {
                try { var t = PrivacyCleaner.Clean(c.Key, delay > 0 ? (DateTime?)limit : null); items += t.Ok; failed += t.Failed; }
                catch (Exception ex) { Log.Write("Auto/privacidad " + c.Key + ": " + ex.Message); }
            }

            string upd = null;
            if (updates)
            {
                try { upd = SoftwareUpdater.RunAuto(); }
                catch (Exception ex) { Log.Write("Auto/actualizaciones: " + ex); }
            }

            string summary = DateTime.Now.ToString("d 'de' MMMM, HH:mm", Fmt.Es) + (delay > 0 ? " · conservando la última semana" : "") + " · liberados " + Fmt.Size(freed) + ", " + Fmt.Num(items) + " elementos" +
                             (failed > 0 ? " (" + Fmt.Num(failed) + " en uso, omitidos)" : "") +
                             (upd != null ? " · " + upd : "") +
                             (notes.Count > 0 ? " · " + string.Join("; ", notes) : "");
            Settings.Put("auto.ultimo", summary);
            Log.Write("Limpieza automática: " + summary);
            if (notify) ShowNotification("Limpieza automática completada", "Se liberaron " + Fmt.Size(freed) + " (" + Fmt.Num(items) + " elementos)." + (upd != null ? "\n" + upd + "." : ""));
            return summary;
        }

        static void ShowNotification(string title, string text)
        {
            try
            {
                using (var ni = new System.Windows.Forms.NotifyIcon())
                {
                    ni.Icon = System.Drawing.SystemIcons.Information;
                    ni.Text = "Afinador PC";
                    ni.Visible = true;
                    ni.ShowBalloonTip(8000, title, text, System.Windows.Forms.ToolTipIcon.Info);
                    var until = DateTime.Now.AddSeconds(8);
                    while (DateTime.Now < until)
                    {
                        System.Windows.Forms.Application.DoEvents();
                        Thread.Sleep(100);
                    }
                    ni.Visible = false;
                }
            }
            catch (Exception ex) { Log.Write("Notificación: " + ex.Message); }
        }
    }
}
