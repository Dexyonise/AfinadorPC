using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace AfinadorPC
{
    public enum UpdState { None, Queued, Updating, Done, DoneRestart, Failed }

    /// <summary>Un programa instalado tal como lo ve winget.</summary>
    public class AppUpdate : Obs
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }
        public string Available { get; set; }
        public string Source { get; set; }
        public bool Pinned { get; set; }

        /// <summary>Tiene una versión nueva que winget puede instalar.</summary>
        public bool HasUpdate { get { return !string.IsNullOrEmpty(Available) && !Pinned && State != UpdState.Done && State != UpdState.DoneRestart; } }
        /// <summary>Winget lo gestiona (viene de un origen como "winget" o "msstore").</summary>
        public bool Managed { get { return !string.IsNullOrEmpty(Source); } }
        /// <summary>La versión instalada no se conoce con exactitud ("Unknown", "&lt; 1.2"…).</summary>
        public bool Uncertain { get { return Version == null || Version.StartsWith("<") || Version.Equals("Unknown", StringComparison.OrdinalIgnoreCase); } }

        bool isChecked, auto, omitted;
        public bool Checked { get { return isChecked; } set { Set(ref isChecked, value); } }
        public bool Auto { get { return auto; } set { Set(ref auto, value); } }
        public bool Omitted { get { return omitted; } set { if (Set(ref omitted, value)) Raise("OmitText"); } }
        public string OmitText { get { return omitted ? "Restaurar" : "Omitir"; } }

        UpdState state;
        string message;
        public UpdState State { get { return state; } }
        public string Message { get { return message; } }

        public void SetState(UpdState s, string msg = null)
        {
            state = s; message = msg;
            if (s == UpdState.Updating) Progress = 0;
            foreach (var p in new[] { "State", "Message", "StateText", "StateBrush", "ShowLink", "LinkText", "ShowState", "ShowBar", "ShowStateText", "HasUpdate", "CanCheck", "AvailableText", "Tip" }) Raise(p);
        }

        /// <summary>Ancho de la barra de progreso de la columna Estado (en píxeles).</summary>
        public const double BarWidth = 118;
        double progress;
        /// <summary>Avance de la actualización en curso, de 0 a 1.</summary>
        public double Progress
        {
            get { return progress; }
            set { if (Set(ref progress, Math.Max(0, Math.Min(1, value)))) { Raise("ProgressWidth"); Raise("ProgressPct"); } }
        }
        public double ProgressWidth { get { return progress * BarWidth; } }
        public string ProgressPct { get { return Math.Round(progress * 100) + " %"; } }
        public bool ShowBar { get { return State == UpdState.Updating; } }
        public bool ShowStateText { get { return ShowState && !ShowBar; } }

        public string VersionText { get { return string.IsNullOrEmpty(Version) ? "—" : Version; } }
        public string AvailableText
        {
            get
            {
                if (State == UpdState.Done || State == UpdState.DoneRestart) return Available;
                if (!string.IsNullOrEmpty(Available)) return Available;
                return "—";
            }
        }
        public string SubText { get { return Managed ? Id : Id + "  ·  no lo gestiona winget"; } }
        public bool CanCheck { get { return HasUpdate && State != UpdState.Updating; } }
        public bool ShowLink { get { return HasUpdate && (State == UpdState.None || State == UpdState.Failed); } }
        public string LinkText { get { return State == UpdState.Failed ? "Reintentar" : "Actualizar"; } }
        public bool ShowState { get { return !string.IsNullOrEmpty(StateText); } }

        /// <summary>Web del programa (registro de desinstalación) o su página en la Microsoft Store.</summary>
        public string WebUrl { get; set; }
        public bool IsStoreApp { get { return Id != null && Id.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase); } }
        /// <summary>No tiene web registrada: el enlace es una búsqueda (como «Buscar en línea» de TuneUp).</summary>
        public bool WebIsSearch { get; set; }
        public string WebText { get { return IsStoreApp ? "Ver en la Store" : WebIsSearch ? "Buscar en la web" : "Sitio web"; } }
        public bool ShowWeb { get { return !Managed && !string.IsNullOrEmpty(WebUrl); } }

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case UpdState.Queued: return "En espera…";
                    case UpdState.Updating: return "Actualizando…";
                    case UpdState.Done: return "Actualizado";
                    case UpdState.DoneRestart: return "Actualizado · reinicia";
                    case UpdState.Failed: return "Error";
                }
                if (Pinned) return "Anclado en winget";
                if (!Managed) return "";
                return string.IsNullOrEmpty(Available) ? "Al día" : "";
            }
        }

        public Brush StateBrush
        {
            get
            {
                switch (State)
                {
                    case UpdState.Queued:
                    case UpdState.Updating: return Theme.Warn;
                    case UpdState.Done:
                    case UpdState.DoneRestart: return Theme.Green;
                    case UpdState.Failed: return Theme.Danger;
                }
                return Theme.Muted;
            }
        }

        public string Tip
        {
            get
            {
                if (!string.IsNullOrEmpty(Message)) return Message;
                if (Pinned) return "Está anclado con «winget pin»: winget no lo actualizará hasta que quites el anclaje.";
                if (Uncertain && HasUpdate) return "Winget no conoce la versión exacta instalada; puede que ya estés al día.";
                return null;
            }
        }
    }

    /// <summary>
    /// Actualizador de programas. AVG TuneUp usa su propia base de datos en la nube; aquí se usa
    /// winget (Administrador de paquetes de Windows), que viene con Windows 10/11 y descarga
    /// cada instalador desde su origen oficial, comprobando su hash.
    /// </summary>
    static class SoftwareUpdater
    {
        const string Common = " --accept-source-agreements --disable-interactivity";

        public static string WingetPath()
        {
            string alias = Path.Combine(AppPaths.Local, @"Microsoft\WindowsApps\winget.exe");
            if (File.Exists(alias)) return alias;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim(), "winget.exe");
                    if (dir.Trim().Length > 0 && File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        public static bool Available { get { return WingetPath() != null; } }

        /// <param name="onLine">Si se indica, recibe cada línea de la salida según llega (también las
        /// que winget reescribe con '\r' para animar su barra de progreso).</param>
        static int Winget(string args, out string output, int timeoutMs, Action<string> onLine = null)
        {
            string exe = WingetPath();
            if (exe == null) throw new InvalidOperationException("No se encontró winget. Instala «Instalador de aplicación» desde Microsoft Store.");
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var outp = onLine == null ? p.StandardOutput.ReadToEndAsync() : System.Threading.Tasks.Task.Run(() =>
                {
                    var all = new StringBuilder(); var line = new StringBuilder();
                    var buf = new char[512]; int n;
                    while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0)
                    {
                        all.Append(buf, 0, n);
                        for (int i = 0; i < n; i++)
                        {
                            char c = buf[i];
                            if (c == '\r' || c == '\n') { if (line.Length > 0) { try { onLine(line.ToString()); } catch { } line.Clear(); } }
                            else line.Append(c);
                        }
                    }
                    if (line.Length > 0) try { onLine(line.ToString()); } catch { }
                    return all.ToString();
                });
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    output = "Tiempo de espera agotado.";
                    return -1;
                }
                p.WaitForExit();
                output = outp.Result + "\n" + err.Result;
                return p.ExitCode;
            }
        }

        /// <summary>Líneas limpias: winget escribe animaciones con '\r'; nos quedamos con lo último de cada línea.</summary>
        static List<string> Lines(string text)
        {
            return text.Replace("\r\n", "\n").Split('\n')
                       .Select(l => { int i = l.LastIndexOf('\r'); return (i >= 0 ? l.Substring(i + 1) : l).TrimEnd(); })
                       .ToList();
        }

        /// <summary>
        /// Lee la tabla de texto de winget. Las columnas se sitúan por la posición de los títulos,
        /// justo encima de la línea de guiones; así no depende del idioma de Windows.
        /// </summary>
        public static List<string[]> ParseTable(string text)
        {
            var rows = new List<string[]>();
            var lines = Lines(text);
            int dash = lines.FindIndex(l => l.Length > 10 && l.Trim().All(c => c == '-'));
            if (dash < 1) return rows;
            string head = lines[dash - 1];
            var starts = new List<int>();
            for (int i = 0; i < head.Length; i++)
                if (head[i] != ' ' && (i == 0 || head[i - 1] == ' ')) starts.Add(i);
            if (starts.Count < 3) return rows;

            for (int r = dash + 1; r < lines.Count; r++)
            {
                string l = lines[r];
                if (l.Trim().Length == 0 || l.Length <= starts[2]) break; // fin de la tabla (líneas de resumen más cortas)
                var cells = new string[starts.Count];
                for (int c = 0; c < starts.Count; c++)
                {
                    int a = starts[c];
                    int b = c + 1 < starts.Count ? starts[c + 1] : l.Length;
                    cells[c] = a >= l.Length ? "" : l.Substring(a, Math.Min(b, l.Length) - a).Trim();
                }
                if (cells[1].Length == 0) break; // los Id de ARP pueden llevar espacios ("… - es-es")
                rows.Add(cells);
            }
            return rows;
        }

        /// <summary>Todos los programas instalados, con la versión nueva si la hay.</summary>
        public static List<AppUpdate> Scan()
        {
            string o;
            int code = Winget("list" + Common, out o, 300000);
            var rows = ParseTable(o);
            if (rows.Count == 0)
                throw new Exception(code == -1 ? o : "winget no devolvió la lista de programas (código 0x" + code.ToString("X8") + ").");

            var pinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string po;
                Winget("pin list" + Common, out po, 60000);
                foreach (var r in ParseTable(po)) pinned.Add(r[1]);
            }
            catch { }

            // Columnas: Nombre, Id, Versión, [Disponible], Origen
            bool hasAvail = rows[0].Length >= 5;
            var uncertainDone = UncertainDone();
            var list = new List<AppUpdate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                var a = new AppUpdate
                {
                    Name = r[0],
                    Id = r[1],
                    Version = r[2],
                    Available = hasAvail ? r[3] : "",
                    Source = r[r.Length - 1],
                };
                if (!hasAvail && r.Length == 4) a.Source = r[3];
                a.Pinned = pinned.Contains(a.Id);
                if (SameVersion(a.Version, a.Available)) a.Available = ""; // p. ej. "< 3.15.2" -> "3.15.2": no hay nada nuevo
                // Versión "Unknown": winget la verá siempre como actualizable. Si ya instalamos esa versión, está al día.
                string done;
                if (a.Uncertain && !string.IsNullOrEmpty(a.Available) && uncertainDone.TryGetValue(a.Id, out done) && SameVersion(done, a.Available))
                { a.Available = ""; a.Version = done; }
                if (!seen.Add(a.Id + "|" + a.Version)) continue;
                list.Add(a);
            }
            foreach (var a in list.Where(x => !x.Managed))
            {
                try { a.WebUrl = FindWebUrl(a.Id); } catch { }
                if (a.WebUrl == null && !a.IsStoreApp)
                {
                    a.WebIsSearch = true;
                    a.WebUrl = "https://www.google.com/search?q=" + Uri.EscapeDataString(a.Name + " descargar última versión");
                }
            }
            return list.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>
        /// Para los programas que winget no gestiona. «ARP\Machine|User\X64|X86\clave» apunta a su
        /// entrada de desinstalación (URLUpdateInfo, URLInfoAbout o HelpLink). «MSIX\Nombre_ver_arq__editor»
        /// es una app de la Store: se abre su página con el nombre de familia del paquete.
        /// </summary>
        static string FindWebUrl(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
            {
                string fam = StoreApps.FamilyOf(id.Substring(5));
                return fam == null ? null : "ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(fam);
            }
            if (!id.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase)) return null;
            var p = id.Split(new[] { '\\' }, 4);
            if (p.Length < 4) return null;
            var hive = p[1].Equals("User", StringComparison.OrdinalIgnoreCase) ? Microsoft.Win32.RegistryHive.CurrentUser : Microsoft.Win32.RegistryHive.LocalMachine;
            var view = p[2].Equals("X86", StringComparison.OrdinalIgnoreCase) ? Microsoft.Win32.RegistryView.Registry32 : Microsoft.Win32.RegistryView.Registry64;
            using (var bk = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view))
            using (var k = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + p[3]))
            {
                if (k == null) return null;
                foreach (var v in new[] { "URLUpdateInfo", "URLInfoAbout", "HelpLink" })
                {
                    string u = Convert.ToString(k.GetValue(v)).Trim();
                    if (u.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
                    if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return u;
                }
            }
            return null;
        }

        /// <summary>Abre la web o la página de la Store, solo con esquemas seguros.</summary>
        public static void OpenWeb(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                  url.StartsWith("ms-windows-store://", StringComparison.OrdinalIgnoreCase))) return;
            // A través del Explorador: así el navegador/la Store se abren con el usuario normal,
            // no con los permisos de administrador de esta app.
            Process.Start("explorer.exe", "\"" + url.Replace("\"", "%22") + "\"");
        }

        /// <summary>
        /// Winget marca como actualizables programas cuya versión instalada solo conoce como rango
        /// ("&lt; 3.15.2") aunque la disponible sea esa misma. Compara sin "&lt;"/"&gt;" ni ceros finales.
        /// </summary>
        public static bool SameVersion(string installed, string available)
        {
            if (string.IsNullOrWhiteSpace(installed) || string.IsNullOrWhiteSpace(available)) return false;
            Func<string, string> norm = v =>
            {
                v = v.Trim().TrimStart('<', '>', '=', ' ').Trim();
                var parts = v.Split('.').ToList();
                while (parts.Count > 1 && parts[parts.Count - 1].Trim() == "0") parts.RemoveAt(parts.Count - 1);
                return string.Join(".", parts.Select(p => { int n; return int.TryParse(p, out n) ? n.ToString() : p.Trim().ToLowerInvariant(); }));
            };
            return norm(installed) == norm(available);
        }

        /// <summary>Actualiza un programa en silencio. Devuelve el estado final y un mensaje legible.</summary>
        public static UpdState Update(AppUpdate a, out string message)
        {
            string o;
            string args = "upgrade --id \"" + a.Id + "\" --exact --silent --include-unknown --accept-package-agreements" + Common;
            if (!string.IsNullOrEmpty(a.Source)) args += " --source " + a.Source;
            // Progreso: la descarga (que winget anuncia como "12 MB / 45 MB" o "45%") ocupa hasta el 60 %;
            // la instalación no informa de su avance, así que la barra se acerca poco a poco al 95 %.
            double dl = 0; bool installing = false; var sw = Stopwatch.StartNew(); double instStart = 0;
            var rxBytes = new System.Text.RegularExpressions.Regex(@"([\d.,]+)\s*([KMG]?B)\s*/\s*([\d.,]+)\s*([KMG]?B)");
            var rxPct = new System.Text.RegularExpressions.Regex(@"(\d{1,3})\s*%");
            Action<string> onLine = line =>
            {
                var m = rxBytes.Match(line);
                if (m.Success)
                {
                    double a1 = Bytes(m.Groups[1].Value, m.Groups[2].Value), b1 = Bytes(m.Groups[3].Value, m.Groups[4].Value);
                    if (b1 > 0) dl = Math.Max(dl, Math.Min(1, a1 / b1));
                    return;
                }
                var pm = rxPct.Match(line);
                if (pm.Success && !installing) { dl = Math.Max(dl, Math.Min(100, int.Parse(pm.Groups[1].Value)) / 100.0); return; }
                if (!installing && line.Trim().Length > 0 && (dl >= 0.99 || line.IndexOf("instal", StringComparison.OrdinalIgnoreCase) >= 0) &&
                    line.IndexOf("hash", StringComparison.OrdinalIgnoreCase) < 0 && !line.Contains("█"))
                { installing = line.IndexOf("instal", StringComparison.OrdinalIgnoreCase) >= 0; if (installing) instStart = sw.Elapsed.TotalSeconds; }
            };
            bool running = true;
            var ticker = System.Threading.Tasks.Task.Run(() =>
            {
                while (running)
                {
                    double t = sw.Elapsed.TotalSeconds, target;
                    if (installing) target = 0.6 + 0.35 * (1 - Math.Exp(-(t - instStart) / 25.0));
                    else if (dl > 0) target = 0.03 + 0.57 * dl;
                    else target = 0.15 * (1 - Math.Exp(-t / 20.0)); // aún sin datos: preparación
                    if (target > a.Progress) a.Progress = target;
                    System.Threading.Thread.Sleep(200);
                }
            });
            int code;
            try { code = Winget(args, out o, 45 * 60 * 1000, onLine); }
            finally { running = false; ticker.Wait(1000); }
            a.Progress = 1;
            Log.Write("Actualizar " + a.Name + " (" + a.Id + ") " + a.Version + " -> " + a.Available + ": código 0x" + code.ToString("X8"));
            uint u = unchecked((uint)code);
            switch (u)
            {
                case 0: RememberUncertain(a); message = "Actualizado a la versión " + a.Available + "."; return UpdState.Done;
                case 0x8A150109: RememberUncertain(a); message = "Actualizado. Reinicia el equipo para completar la actualización."; return UpdState.DoneRestart;
                case 0x8A15002B: message = "Winget no encontró una actualización aplicable: puede que ya esté al día."; return UpdState.Failed;
                case 0x8A150101:
                case 0x8A150103:
                case 0x8A150111: message = "El programa está abierto. Ciérralo y vuelve a intentarlo."; return UpdState.Failed;
                case 0x8A15010A: message = "Hay que reiniciar el equipo antes de instalar esta actualización."; return UpdState.Failed;
                case 0x8A150105: message = "No hay espacio suficiente en el disco."; return UpdState.Failed;
                case 0x8A150107: message = "Sin conexión a Internet."; return UpdState.Failed;
                case 0x8A15010C: message = "La instalación se canceló."; return UpdState.Failed;
            }
            if (code == -1) { message = "La actualización tardó demasiado y se detuvo."; return UpdState.Failed; }
            message = "No se pudo actualizar (" + LastMessage(o) + "). Prueba desde el propio programa o su web.";
            return UpdState.Failed;
        }

        static double Bytes(string num, string unit)
        {
            double v;
            if (!double.TryParse(num.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return 0;
            switch (unit.ToUpperInvariant()) { case "KB": return v * 1e3; case "MB": return v * 1e6; case "GB": return v * 1e9; }
            return v;
        }

        /// <summary>Última línea con texto útil de la salida de winget (su mensaje de error).</summary>
        static string LastMessage(string o)
        {
            var l = Lines(o).Select(x => x.Trim())
                            .Where(x => x.Length > 3 && x.Any(char.IsLetter) && !x.Contains("█") && !x.Contains("▒"))
                            .LastOrDefault();
            return string.IsNullOrEmpty(l) ? "sin detalles" : l.TrimEnd('.');
        }

        // ---- Ajustes ----

        /// <summary>Programas de versión desconocida ya actualizados por nosotros: "Id=versión" separados por '|'.</summary>
        const string UncertainKey = "actualizar.desconocidos";
        static Dictionary<string, string> UncertainDone()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Settings.GetList(UncertainKey))
            {
                int i = e.LastIndexOf('=');
                if (i > 0) d[e.Substring(0, i)] = e.Substring(i + 1);
            }
            return d;
        }
        static void RememberUncertain(AppUpdate a)
        {
            if (!a.Uncertain || string.IsNullOrEmpty(a.Available)) return;
            var d = UncertainDone();
            d[a.Id] = a.Available;
            Settings.PutList(UncertainKey, d.Select(kv => kv.Key + "=" + kv.Value));
        }

        public static HashSet<string> OmittedIds() { return new HashSet<string>(Settings.GetList("actualizar.omitidos"), StringComparer.OrdinalIgnoreCase); }
        public static HashSet<string> AutoIds() { return new HashSet<string>(Settings.GetList("actualizar.auto"), StringComparer.OrdinalIgnoreCase); }

        /// <summary>Modo /auto: actualiza los programas marcados con «Auto» que tengan versión nueva.</summary>
        public static string RunAuto()
        {
            var ids = AutoIds();
            if (ids.Count == 0 || !Available) return null;
            var omitted = OmittedIds();
            List<AppUpdate> apps;
            try { apps = Scan(); }
            catch (Exception ex) { Log.Write("Auto/actualizaciones: " + ex.Message); return "actualizaciones: " + ex.Message; }
            var todo = apps.Where(a => ids.Contains(a.Id) && !omitted.Contains(a.Id) && a.HasUpdate).ToList();
            if (todo.Count == 0) return null;
            int ok = 0;
            var fails = new List<string>();
            foreach (var a in todo)
            {
                string msg;
                var s = Update(a, out msg);
                if (s == UpdState.Done || s == UpdState.DoneRestart) ok++;
                else fails.Add(a.Name);
            }
            return ok + (ok == 1 ? " programa actualizado" : " programas actualizados") +
                   (fails.Count > 0 ? " (fallaron: " + string.Join(", ", fails) + ")" : "");
        }
    }
}
