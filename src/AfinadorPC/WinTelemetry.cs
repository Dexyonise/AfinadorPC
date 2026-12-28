using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>Una fuente de telemetría detectada en el equipo. «IsOn» = bloqueada.</summary>
    public class TeleItem : TweakItem
    {
        public string Program { get; set; }
        /// <summary>Solo informativa: se reconoce, pero apagarla rompería algo (o el programa no lo permite).</summary>
        public bool InfoOnly { get; set; }
        public Visibility ToggleVis { get { return InfoOnly || !HasToggle ? Visibility.Collapsed : Visibility.Visible; } }
        public bool HasToggle { get; set; }
        public Visibility BadgeShow { get { return HasToggle || InfoOnly ? Visibility.Visible : Visibility.Collapsed; } }

        string _del = "";
        /// <summary>Texto del botón «Eliminar» (quita de verdad el componente: tareas de terceros). Vacío = sin botón.</summary>
        public string DeleteLabel { get { return _del; } set { if (Set(ref _del, value)) Raise("DeleteVis"); } }
        public Visibility DeleteVis { get { return string.IsNullOrEmpty(_del) ? Visibility.Collapsed : Visibility.Visible; } }

        string _data = "";
        /// <summary>Texto del botón «Borrar datos» (datos de telemetría ya recopilados). Vacío = sin botón.</summary>
        public string DataLabel { get { return _data; } set { if (Set(ref _data, value)) Raise("DataVis"); } }
        public Visibility DataVis { get { return string.IsNullOrEmpty(_data) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public class TeleGroup
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<TeleItem> Items { get; set; }
    }

    /// <summary>
    /// «Telemetría»: reconoce lo que envía datos de uso desde este equipo (Windows y programas instalados)
    /// y permite bloquearlo sin romper nada. Solo se ofrece lo que se puede apagar sin que deje de funcionar
    /// el programa o Windows; lo demás se muestra como informativo con el motivo.
    /// Reutiliza el motor de «Ajustes de Windows»: valor original en ajustes.orig.&lt;clave&gt;, origen
    /// en ajustes.hecho.&lt;clave&gt; y comprobación del estado real después de cada cambio.
    /// </summary>
    static partial class WinTweaks
    {
        /// <summary>Datos extra de una fila de telemetría.</summary>
        class Tele
        {
            public Def Def;
            public string Program;
            public Func<bool> Present = () => true;
            public bool Info;                         // solo informativa
            public string InfoBadge;                  // texto de la etiqueta si no está bloqueada (p. ej. «Necesaria»)
            public Func<List<string>> DataFiles;      // datos ya recopilados que se pueden borrar
            public Func<List<string>> RemovableTasks; // tareas de terceros que se pueden eliminar
        }

        static List<Tele> tele = new List<Tele>();

        /// <summary>Último aviso de la última operación de telemetría (tareas que Windows no dejó cambiar, etc.).</summary>
        public static string TeleWarning;

        const string Autologgers = @"SYSTEM\CurrentControlSet\Control\WMI\Autologger\";

        static readonly string[] ProgramOrder =
        {
            "Windows", "NVIDIA", "Microsoft Office", "Visual Studio Code", "Visual Studio", ".NET y PowerShell", "Navegadores", "Antivirus y juegos", "Otros programas"
        };

        static readonly Dictionary<string, string> ProgramText = new Dictionary<string, string>
        {
            { "Windows", "Lo que Windows envía a Microsoft. Solo se ofrece lo que no hace falta para que Windows funcione: Windows Update, Microsoft Store, la cuenta Microsoft y las notificaciones siguen igual." },
            { "NVIDIA", "Estadísticas de uso de la tarjeta gráfica y de los juegos. El controlador, la NVIDIA App y la superposición siguen funcionando." },
            { "Microsoft Office", "Telemetría de Word, Excel, Outlook y demás. Office se sigue actualizando y funcionando igual." },
            { "Visual Studio Code", "Datos de uso del editor y de sus extensiones (incluidas las de Microsoft y GitHub Copilot, que siguen este ajuste). El editor recarga el cambio solo." },
            { "Visual Studio", "Programa de mejora de la experiencia (SQM) de Visual Studio y sus herramientas de compilación." },
            { ".NET y PowerShell", "Datos de uso que envían las herramientas de línea de órdenes. Se apagan con su variable de entorno oficial; afecta a las consolas que abras después." },
            { "Navegadores", "Métricas de uso de los navegadores, por directiva. Los navegadores mostrarán «Administrado por tu organización»: es normal con directivas." },
            { "Antivirus y juegos", "Se reconocen, pero no se pueden apagar desde fuera sin romper algo. Cada fila explica por qué y qué alternativa hay." },
            { "Otros programas", "Tareas, servicios y registros de actividad de otros programas que solo envían estadísticas o informes de errores. Apagarlos no afecta al programa." }
        };

        // ---------------- Tareas programadas ----------------

        // Para «Optimizaciones» (Optimize.cs), que comparte estas utilidades
        internal static dynamic TaskServicePublic() { return TaskService(); }
        internal static dynamic GetTaskPublic(dynamic svc, string path) { return GetTask(svc, path); }
        internal static Dictionary<string, bool> TaskStatesPublic(IEnumerable<string> paths) { return TaskStates(paths); }

        static dynamic TaskService()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc;
        }

        static dynamic GetTask(dynamic svc, string path)
        {
            try
            {
                int i = path.LastIndexOf('\\');
                dynamic folder = svc.GetFolder(i <= 0 ? "\\" : path.Substring(0, i));
                return folder.GetTask(path.Substring(i + 1));
            }
            catch { return null; }
        }

        /// <summary>Tareas que existen en este equipo de la lista dada, con su estado (true = habilitada).</summary>
        static Dictionary<string, bool> TaskStates(IEnumerable<string> paths)
        {
            var res = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                dynamic svc = TaskService();
                foreach (var p in paths)
                {
                    dynamic t = GetTask(svc, p);
                    if (t == null) continue;
                    try { res[p] = (bool)t.Enabled; } catch { }
                }
            }
            catch { }
            return res;
        }

        class TaskInfo { public string Path, Name, Folder, Exe, Args; public bool Enabled; }

        /// <summary>Todas las tareas programadas (incluidas las ocultas).</summary>
        static List<TaskInfo> AllTasks()
        {
            var res = new List<TaskInfo>();
            try
            {
                dynamic svc = TaskService();
                var stack = new Stack<dynamic>();
                stack.Push(svc.GetFolder("\\"));
                while (stack.Count > 0)
                {
                    dynamic f = stack.Pop();
                    try
                    {
                        foreach (dynamic t in f.GetTasks(1))
                        {
                            try
                            {
                                var ti = new TaskInfo { Path = t.Path, Name = t.Name, Folder = f.Path, Enabled = t.Enabled };
                                foreach (dynamic a in t.Definition.Actions)
                                {
                                    try { if ((int)a.Type == 0) { ti.Exe = a.Path; ti.Args = a.Arguments; break; } } catch { }
                                }
                                res.Add(ti);
                            }
                            catch { }
                        }
                    }
                    catch { }
                    try { foreach (dynamic sub in f.GetFolders(0)) stack.Push(sub); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("Telemetría: no se pudieron leer las tareas: " + ex.Message); }
            return res;
        }

        /// <summary>Habilita o deshabilita tareas. Al bloquear guarda cuáles estaban habilitadas para devolverlas igual.</summary>
        static void SetTasks(string key, List<string> paths, bool block)
        {
            string ok = "ajustes.orig.tareas." + key;
            var states = TaskStates(paths);
            List<string> targets;
            if (block)
            {
                if (!Settings.Has(ok)) Settings.PutList(ok, states.Where(s => s.Value).Select(s => s.Key));
                targets = states.Where(s => s.Value).Select(s => s.Key).ToList();
            }
            else
            {
                targets = Settings.Has(ok) ? Settings.GetList(ok).Where(p => p.Length > 0).ToList() : states.Keys.ToList();
                Settings.Put(ok, null);
            }
            var failed = new List<string>();
            dynamic svc = TaskService();
            foreach (var p in targets)
            {
                try
                {
                    dynamic t = GetTask(svc, p);
                    if (t == null) continue;
                    t.Enabled = !block;
                    Log.Write("Telemetría: tarea " + p + (block ? " deshabilitada" : " habilitada"));
                }
                catch (Exception ex)
                {
                    failed.Add(p.Substring(p.LastIndexOf('\\') + 1));
                    Log.Write("Telemetría: no se pudo cambiar la tarea " + p + ": " + ex.Message);
                }
            }
            if (failed.Count > 0) TeleWarning = "Windows no dejó cambiar " + (failed.Count == 1 ? "la tarea «" : "las tareas «") + string.Join("», «", failed) + (failed.Count == 1 ? "» (está protegida por el sistema)." : "» (están protegidas por el sistema).");
        }

        static string DeleteTasks(List<string> paths)
        {
            int ok = 0; var failed = new List<string>();
            dynamic svc = TaskService();
            foreach (var p in paths)
            {
                try
                {
                    int i = p.LastIndexOf('\\');
                    dynamic folder = svc.GetFolder(i <= 0 ? "\\" : p.Substring(0, i));
                    folder.DeleteTask(p.Substring(i + 1), 0);
                    ok++;
                    Log.Write("Telemetría: tarea eliminada " + p);
                }
                catch (Exception ex) { failed.Add(p); Log.Write("Telemetría: no se pudo eliminar " + p + ": " + ex.Message); }
            }
            return ok + (ok == 1 ? " tarea eliminada" : " tareas eliminadas") + (failed.Count > 0 ? "; no se pudieron eliminar " + failed.Count : "") + ".";
        }

        // ---------------- Helpers de filas ----------------

        static bool OpsOn(Def d) { return d.Ops.All(op => Same(Read(op), op.On)); }

        /// <summary>Aplica o revierte las operaciones de registro de una fila (con copia del valor original).</summary>
        static void ApplyOps(Def d, bool on)
        {
            if (on)
            {
                SaveOriginals(d);
                foreach (var op in d.Ops) Write(op, op.On, op.Kind);
            }
            // Al permitir se vuelve exactamente a lo que había antes de bloquear (aunque algún valor ya estuviera
            // puesto de antes: la fila podía estar activa solo por sus tareas). Sin copia guardada (la bloqueó
            // otro programa o una versión anterior), se ponen los valores de fábrica.
            else if (!RestoreOriginals(d))
                foreach (var op in d.Ops) Write(op, op.Off, op.Kind);
        }

        /// <summary>Fila de registro y/o tareas: bloqueada = todas las Ops con su valor y todas las tareas presentes deshabilitadas.</summary>
        static Tele Row(string program, string key, string name, string desc, Func<List<string>> tasks, params RegOp[] ops)
        {
            var d = new Def { Key = key, Group = "tele", Name = name, Desc = desc, AdminCustom = tasks != null };   // las tareas necesitan admin
            d.Ops.AddRange(ops);
            Func<List<string>> tl = tasks ?? (() => new List<string>());
            d.Detect = () =>
            {
                var st = TaskStates(tl());
                if (st.Count == 0 && d.Ops.Count == 0) return null;
                return st.Values.All(e => !e) && OpsOn(d);
            };
            d.Custom = on =>
            {
                ApplyOps(d, on);
                var l = tl();
                if (l.Count > 0) SetTasks(key, l, on);
            };
            return new Tele { Def = d, Program = program };
        }

        static Func<List<string>> Tasks(params string[] paths) { return () => paths.ToList(); }

        static bool HasKey(RegistryKey root, string path) { try { using (var k = root.OpenSubKey(path)) return k != null; } catch { return false; } }

        static bool AnyTask(params string[] paths) { return TaskStates(paths).Count > 0; }

        static string Pf(string rel) { return Path.Combine(AppPaths.ProgramFiles, rel); }
        static string Pf86(string rel) { return Path.Combine(AppPaths.ProgramFilesX86, rel); }

        // ---------------- Variables de entorno ----------------

        static bool EnvOn(string name)
        {
            foreach (var t in new[] { EnvironmentVariableTarget.Machine, EnvironmentVariableTarget.User })
            {
                string v = Environment.GetEnvironmentVariable(name, t);
                if (v != null && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        static Tele EnvRow(string program, string key, string name, string desc, string variable, Func<bool> present)
        {
            var d = new Def { Key = key, Group = "tele", Name = name, Desc = desc, AdminCustom = true };
            d.Detect = () => EnvOn(variable);
            d.Custom = on =>
            {
                string ok = "ajustes.orig." + key;
                if (on)
                {
                    if (!Settings.Has(ok)) Settings.Put(ok, Environment.GetEnvironmentVariable(variable, EnvironmentVariableTarget.Machine) ?? "-");
                    Environment.SetEnvironmentVariable(variable, "1", EnvironmentVariableTarget.Machine);
                }
                else
                {
                    string orig = Settings.Get(ok, "-");
                    Environment.SetEnvironmentVariable(variable, orig == "-" || orig == "1" ? null : orig, EnvironmentVariableTarget.Machine);
                    if (EnvOn(variable)) Environment.SetEnvironmentVariable(variable, null, EnvironmentVariableTarget.User);
                    Settings.Put(ok, null);
                }
            };
            return new Tele { Def = d, Program = program, Present = present };
        }

        // ---------------- settings.json de VS Code ----------------

        static readonly string[] CodeDirs = { "Code", "Code - Insiders" };

        static List<string> CodeSettingsFiles()
        {
            return CodeDirs.Select(c => Path.Combine(AppPaths.Roaming, c, @"User\settings.json"))
                           .Where(f => Directory.Exists(Path.GetDirectoryName(f))).ToList();
        }

        const string JsonValue = @"(""(?:[^""\\]|\\.)*""|true|false|null|-?\d+(?:\.\d+)?)";

        static Regex JsonKey(string key) { return new Regex(@"""" + Regex.Escape(key) + @"""\s*:\s*" + JsonValue); }

        /// <summary>Valor en bruto de una clave de nivel superior (texto JSON) o null si no está.</summary>
        static string JsonGet(string file, string key)
        {
            if (!File.Exists(file)) return null;
            var m = JsonKey(key).Match(File.ReadAllText(file));
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Pone (o quita, con raw null) una clave en un settings.json conservando el resto del archivo y sus comentarios.</summary>
        static void JsonSet(string file, string key, string raw)
        {
            string text = File.Exists(file) ? File.ReadAllText(file) : "{\n}\n";
            var rx = JsonKey(key);
            var m = rx.Match(text);
            if (raw == null)
            {
                if (!m.Success) return;
                // Quita la línea completa con su coma
                var line = new Regex(@"[ \t]*""" + Regex.Escape(key) + @"""\s*:\s*" + JsonValue + @"[ \t]*,?[ \t]*(\r?\n)?");
                text = line.Replace(text, "", 1);
                text = Regex.Replace(text, @",(\s*})\s*$", "$1"); // si era la última, sin coma colgando
            }
            else if (m.Success) text = text.Substring(0, m.Groups[1].Index) + raw + text.Substring(m.Groups[1].Index + m.Groups[1].Length);
            else
            {
                int i = text.IndexOf('{');
                if (i < 0) text = "{\n}\n";
                i = text.IndexOf('{');
                bool empty = Regex.IsMatch(text.Substring(i + 1), @"^\s*}");
                string nl = text.Contains("\r\n") ? "\r\n" : "\n";
                text = text.Substring(0, i + 1) + nl + "    \"" + key + "\": " + raw + (empty ? "" : ",") + text.Substring(i + 1);
            }
            File.WriteAllText(file, text, new UTF8Encoding(false));
        }

        /// <summary>Fila de una clave de settings.json en todas las ediciones de VS Code instaladas.</summary>
        static Tele CodeRow(string key, string name, string desc, string setting, string blocked, Func<bool> present)
        {
            var d = new Def { Key = key, Group = "tele", Name = name, Desc = desc };
            d.Detect = () =>
            {
                var files = CodeSettingsFiles();
                if (files.Count == 0) return null;
                return files.All(f => JsonGet(f, setting) == blocked);
            };
            d.Custom = on =>
            {
                foreach (var f in CodeSettingsFiles())
                {
                    string ok = "ajustes.orig." + key + "." + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f))).Replace(" ", "");
                    if (on)
                    {
                        if (!Settings.Has(ok)) Settings.Put(ok, JsonGet(f, setting) ?? "-");
                        JsonSet(f, setting, blocked);
                    }
                    else
                    {
                        string orig = Settings.Get(ok, "-");
                        JsonSet(f, setting, orig == "-" || orig == blocked ? null : orig);
                        Settings.Put(ok, null);
                    }
                    Log.Write("Telemetría: " + f + " → " + setting + (on ? " = " + blocked : " restaurado"));
                }
            };
            return new Tele { Def = d, Program = "Visual Studio Code", Present = present };
        }

        // ---------------- Servicios y registros ETW ----------------

        static int? ServiceStart(string svc)
        {
            object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + svc, "Start", null);
            return v is int ? (int?)v : null;
        }

        static Tele ServiceRow(string program, string svc, string display)
        {
            var d = new Def
            {
                Key = "tele.svc." + Safe(svc), Group = "tele", Name = "Servicio «" + display + "»",
                Desc = "Solo envía estadísticas o informes de errores. Se deshabilita y se detiene; el programa sigue funcionando.",
                Ops = { D(HKLM, @"SYSTEM\CurrentControlSet\Services\" + svc, "Start", 4, 3) }
            };
            d.Detect = () => { var s = ServiceStart(svc); return s.HasValue ? (bool?)(s.Value == 4) : null; };
            d.Custom = on =>
            {
                ApplyOps(d, on);
                if (on)
                    try { using (var sc = new ServiceController(svc)) if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } }
                    catch (Exception ex) { Log.Write("Telemetría: no se pudo detener " + svc + ": " + ex.Message); }
            };
            return new Tele { Def = d, Program = program };
        }

        static Tele AutologgerRow(string program, string name, string desc)
        {
            var d = new Def
            {
                Key = "tele.etw." + Safe(name), Group = "tele", Name = "Registro de actividad «" + name + "»",
                Desc = desc + " Deja de arrancar con Windows y se detiene ahora.",
                Ops = { D(HKLM, Autologgers + name, "Start", 0, 1) }
            };
            d.Custom = on =>
            {
                ApplyOps(d, on);
                if (on) { string o; Proc.Run(Sys("logman.exe"), "stop \"" + name + "\" -ets", out o, 15000); }
            };
            return new Tele { Def = d, Program = program };
        }

        /// <summary>En el «Local State» de un navegador Chromium: ¿el objeto <c>obj</c> tiene <c>key</c> = false en su primer nivel?</summary>
        static bool LocalStateOff(string file, string obj, string key)
        {
            try
            {
                if (!File.Exists(file)) return false;
                string s;
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, Encoding.UTF8)) s = r.ReadToEnd();
                int i = s.IndexOf("\"" + obj + "\":{", StringComparison.Ordinal);
                if (i < 0) return false;
                string want = "\"" + key + "\":false";
                int depth = 0;
                for (int j = s.IndexOf('{', i); j < s.Length; j++)
                {
                    char c = s[j];
                    if (c == '"')
                    {
                        if (depth == 1 && string.CompareOrdinal(s, j, want, 0, want.Length) == 0) return true;
                        int e = j + 1;
                        while (e < s.Length && s[e] != '"') e += s[e] == '\\' ? 2 : 1;
                        j = e;
                        continue;
                    }
                    if (c == '{') depth++;
                    else if (c == '}' && --depth == 0) return false;
                }
            }
            catch { }
            return false;
        }

        static string Safe(string s) { return Regex.Replace(s ?? "", @"[^A-Za-z0-9]+", "_").Trim('_'); }

        // ---------------- Datos ya recopilados ----------------

        static Func<List<string>> DataIn(params string[] dirs)
        {
            return () => dirs.SelectMany(d => FileScan.List(d, true).Select(f => f.FullName)).ToList();
        }

        static long SizeOf(List<string> files)
        {
            long s = 0;
            foreach (var f in files) { try { s += new FileInfo(f).Length; } catch { } }
            return s;
        }

        // ---------------- Catálogo ----------------

        static readonly Regex TeleTaskRx = new Regex(@"telemetr|\bceip\b|\bsqm\b|usage ?data|metrics|crash ?report|\breporting\b|census|^NvTm", RegexOptions.IgnoreCase);
        static readonly Regex TeleSvcRx = new Regex(@"telemetr|crash ?report|\bCER\b", RegexOptions.IgnoreCase);
        static readonly Regex TeleEtwRx = new Regex(@"telemetr|diagtrack|\bsqm|nocat", RegexOptions.IgnoreCase);

        static List<Tele> BuildTelemetry()
        {
            var l = new List<Tele>();
            Func<string, Tele> Ref = key => new Tele { Def = Defs().First(x => x.Key == key), Program = "Windows" };

            // ---------- Windows ----------
            l.Add(Ref("telemetry"));
            l.Add(Row("Windows", "tele.win.census", "Censo del dispositivo",
                "Tareas «Device» y «Device User» (devicecensus.exe): inventario del equipo y de su uso que se envía a Microsoft. Windows Update no lo necesita.",
                Tasks(@"\Microsoft\Windows\Device Information\Device", @"\Microsoft\Windows\Device Information\Device User")));
            l.Add(Row("Windows", "tele.win.flighting", "Datos de uso de funciones",
                "Tareas de «Flighting» que informan a Microsoft de qué funciones de Windows usas. Las que activan funciones nuevas no se tocan.",
                Tasks(@"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReporting", @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReceiver",
                      @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataFlushing", @"\Microsoft\Windows\Flighting\FeatureConfig\BootstrapUsageDataReporting")));
            l.Add(Row("Windows", "tele.win.sustain", "Telemetría de consumo y sostenibilidad",
                "Tarea «SustainabilityTelemetry»: envía datos de consumo eléctrico del equipo.",
                Tasks(@"\Microsoft\Windows\Sustainability\SustainabilityTelemetry")));
            l.Add(Row("Windows", "tele.win.ceip", "Programa de mejora de la experiencia (CEIP)",
                "Directiva CEIP y tareas «Consolidator», «UsbCeip» y «Autochk\\Proxy», que recogen y suben estadísticas de uso.",
                Tasks(@"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator", @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                      @"\Microsoft\Windows\Autochk\Proxy"),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0, null)));
            l.Add(Row("Windows", "tele.win.appraiser", "Inventario de programas (Compatibility Appraiser)",
                "Tareas que hacen inventario de tus programas y lo envían a Microsoft. Los programas y Windows Update siguen funcionando.",
                Tasks(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
                      @"\Microsoft\Windows\Application Experience\ProgramDataUpdater", @"\Microsoft\Windows\Application Experience\MareBackup")));
            l.Add(Row("Windows", "tele.win.wer", "Informe de errores de Windows",
                "Cuando un programa se cierra por un fallo, el informe ya no se envía a Microsoft. Los programas funcionan igual.",
                Tasks(@"\Microsoft\Windows\Windows Error Reporting\QueueReporting"),
                D(HKLM, @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, null),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, null)));
            l.Add(Row("Windows", "tele.win.feedback", "Encuestas de opinión",
                "Tareas de «Feedback\\Siuf» y avisos que piden tu opinión sobre Windows.",
                Tasks(@"\Microsoft\Windows\Feedback\Siuf\DmClient", @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload"),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1, null)));
            l.Add(Ref("activity"));
            l.Add(Ref("inking"));
            l.Add(Ref("advertising"));
            {
                var t = new Tele
                {
                    Def = new Def { Key = "tele.win.data", Group = "tele", Name = "Datos de diagnóstico guardados", Desc = "Lo que Windows ya recopiló para enviar en C:\\ProgramData\\Microsoft\\Diagnosis: registros de eventos (EventStore.db, ETLLogs), resúmenes de uso preparados y la configuración de telemetría descargada. Con la telemetría bloqueada no se usa; si se vuelve a activar, Windows lo crea de nuevo." },
                    Program = "Windows",
                    DataFiles = DataIn(Path.Combine(AppPaths.ProgramData, @"Microsoft\Diagnosis"))
                };
                t.Present = () => t.DataFiles().Count > 0;
                l.Add(t);
            }
            l.Add(new Tele
            {
                Def = new Def
                {
                    Key = "tele.win.needed", Group = "tele", Name = "Servicios de Windows que se comunican con Microsoft",
                    Desc = "Cuenta Microsoft (wlidsvc, TokenBroker), notificaciones (WpnService), dispositivos conectados y móvil enlazado (CDPSvc) (el asistente de compatibilidad, PcaSvc, se gestiona aparte, en «Optimizaciones»). Aquí no se tocan: apagarlos rompe el inicio de sesión en Microsoft Store y en Office, las notificaciones o el móvil enlazado.",
                    Detect = () => false
                },
                Program = "Windows", Info = true, InfoBadge = "Necesaria"
            });

            l.Add(new Tele
            {
                Def = new Def
                {
                    Key = "tele.win.startfeed", Group = "tele", Name = "Noticias de los Widgets (Microsoft Start)",
                    Desc = "«Aplicación Experiencias de inicio» (MicrosoftStartFeedProvider.exe): descarga las noticias de MSN del panel de Widgets y envía a Microsoft qué lees. No arranca con Windows: lo abre el panel de Widgets cuando lo necesita. No se puede bloquear sin quitarla, porque Windows 11 protege la directiva que apaga los Widgets (UCPD). Para quitarla usa «Desinstalar los Widgets» en Ajustes de Windows > Acciones permanentes.",
                    Detect = () => false
                },
                Program = "Windows", Info = true, InfoBadge = "Instalada",
                Present = () => Appx("Microsoft.StartExperiencesApp")
            });

            // ---------- NVIDIA ----------
            Func<bool> nvidia = () => Directory.Exists(Pf("NVIDIA Corporation"));
            const string Fts = @"SOFTWARE\NVIDIA Corporation\Global\FTS";
            var nv = Row("NVIDIA", "tele.nv.optout", "Telemetría del controlador y de la NVIDIA App",
                "Directivas de exclusión de NVIDIA (OptInOrOutPreference, EnableRID44231/64640/66610 y SendTelemetryData).", null,
                D(HKLM, @"SOFTWARE\NVIDIA Corporation\NvControlPanel2\Client", "OptInOrOutPreference", 0, null),
                D(HKLM, Fts, "EnableRID44231", 0, null), D(HKLM, Fts, "EnableRID64640", 0, null), D(HKLM, Fts, "EnableRID66610", 0, null),
                D(HKLM, @"SYSTEM\CurrentControlSet\Services\nvlddmkm\Global\Startup", "SendTelemetryData", 0, null));
            nv.Def.AdminCustom = true;
            nv.Present = nvidia;
            l.Add(nv);
            {
                var t = new Tele
                {
                    Def = new Def { Key = "tele.nv.data", Group = "tele", Name = "Registros de sesiones de juego y telemetría", Desc = "Lo que NVIDIA ya guardó para enviar (GameSessionTelemetry y NvTelemetry en ProgramData)." },
                    Program = "NVIDIA",
                    DataFiles = DataIn(Path.Combine(AppPaths.ProgramData, @"NVIDIA Corporation\GameSessionTelemetry"), Path.Combine(AppPaths.ProgramData, @"NVIDIA Corporation\NvTelemetry"))
                };
                t.Present = () => t.DataFiles().Count > 0;
                l.Add(t);
            }

            // ---------- Office ----------
            const string OffPol = @"Software\Policies\Microsoft\office\";
            var office = Row("Microsoft Office", "tele.office", "Telemetría de Office",
                "Directivas de Office (DisableTelemetry, SendTelemetry y subida de OSM) y tareas «OfficeTelemetryAgent», «ClickToRun Service Monitor» y «Serviceability Manager».",
                Tasks(@"\Microsoft\Office\OfficeTelemetryAgentLogOn2016", @"\Microsoft\Office\OfficeTelemetryAgentFallBack2016",
                      @"\Microsoft\Office\Office ClickToRun Service Monitor", @"\Microsoft\Office\Office Serviceability Manager"),
                D(HKCU, OffPol + @"common\clienttelemetry", "DisableTelemetry", 1, null),
                D(HKCU, OffPol + @"common\clienttelemetry", "SendTelemetry", 3, null),
                D(HKCU, OffPol + @"16.0\osm", "EnableUpload", 0, null),
                D(HKCU, OffPol + @"16.0\osm", "EnableLogging", 0, null));
            office.Def.AdminCustom = true;
            office.Present = () => HasKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Office\ClickToRun") || Directory.Exists(Pf(@"Microsoft Office\root"));
            l.Add(office);

            // ---------- VS Code ----------
            Func<bool> code = () => CodeSettingsFiles().Count > 0;
            Func<string, bool> ext = prefix =>
            {
                string dir = Path.Combine(UserDirs.Get(Environment.SpecialFolder.UserProfile), @".vscode\extensions");
                try { return Directory.Exists(dir) && Directory.GetDirectories(dir, prefix + "*").Length > 0; } catch { return false; }
            };
            l.Add(CodeRow("tele.vscode", "Telemetría de VS Code", "Ajuste «telemetry.telemetryLevel» = \"off\" en settings.json.", "telemetry.telemetryLevel", "\"off\"", code));
            l.Add(CodeRow("tele.vscode.redhat", "Telemetría de las extensiones de Red Hat", "Ajuste «redhat.telemetry.enabled» = false (YAML, XML, Java…).", "redhat.telemetry.enabled", "false",
                () => code() && (ext("redhat.") || CodeSettingsFiles().Any(f => JsonGet(f, "redhat.telemetry.enabled") != null))));
            // Otras claves de telemetría que haya en settings.json (extensiones)
            foreach (var key in CodeSettingsFiles().SelectMany(f =>
                         Regex.Matches(File.Exists(f) ? File.ReadAllText(f) : "", @"""([\w.\-]*(?:[Tt]elemetry)[\w.\-]*)""\s*:\s*true").Cast<Match>().Select(m => m.Groups[1].Value))
                     .Distinct().Where(k => k != "redhat.telemetry.enabled" && !k.StartsWith("telemetry.")))
                l.Add(CodeRow("tele.vscode.k." + Safe(key), "Telemetría de una extensión («" + key + "»)", "Ajuste «" + key + "» = false en settings.json.", key, "false", code));

            // ---------- Visual Studio ----------
            var vsOps = new List<RegOp> { D(HKLM, @"SOFTWARE\Policies\Microsoft\VisualStudio\SQM", "OptIn", 0, null) };
            const string VsCommon = @"SOFTWARE\WOW6432Node\Microsoft\VSCommon";
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(VsCommon))
                    if (k != null)
                        foreach (var v in k.GetSubKeyNames().Where(v => Regex.IsMatch(v, @"^\d+\.\d+$")).OrderBy(v => v))
                            if (HasKey(Registry.LocalMachine, VsCommon + "\\" + v + @"\SQM")) vsOps.Add(D(HKLM, VsCommon + "\\" + v + @"\SQM", "OptIn", 0, 1));
            }
            catch { }
            var vs = Row("Visual Studio", "tele.vs", "Programa de mejora de Visual Studio (SQM)",
                "Directiva oficial OptIn = 0 y el mismo valor en cada versión instalada (" + (vsOps.Count - 1) + ").", null, vsOps.ToArray());
            vs.Def.AdminCustom = true;
            vs.Present = () => vsOps.Count > 1;
            l.Add(vs);

            // ---------- .NET y PowerShell ----------
            l.Add(EnvRow(".NET y PowerShell", "tele.dotnet", "Telemetría del CLI de .NET", "Variable DOTNET_CLI_TELEMETRY_OPTOUT = 1 (para todo el equipo).", "DOTNET_CLI_TELEMETRY_OPTOUT",
                () => File.Exists(Pf(@"dotnet\dotnet.exe")) || EnvOn("DOTNET_CLI_TELEMETRY_OPTOUT")));
            l.Add(EnvRow(".NET y PowerShell", "tele.pwsh", "Telemetría de PowerShell 7", "Variable POWERSHELL_TELEMETRY_OPTOUT = 1 (para todo el equipo).", "POWERSHELL_TELEMETRY_OPTOUT",
                () => Directory.Exists(Pf("PowerShell")) || EnvOn("POWERSHELL_TELEMETRY_OPTOUT")));

            // ---------- Navegadores ----------
            const string Chrome = @"SOFTWARE\Policies\Google\Chrome";
            var ch = Row("Navegadores", "tele.chrome", "Métricas de Google Chrome",
                "Directivas MetricsReportingEnabled, UrlKeyedAnonymizedDataCollectionEnabled y FeedbackSurveysEnabled a 0. Chrome sigue sincronizando y funcionando igual. Si lo apagaste en el propio navegador, sigue contando como bloqueado: vuelve a activarlo allí.", null,
                D(HKLM, Chrome, "MetricsReportingEnabled", 0, null), D(HKLM, Chrome, "UrlKeyedAnonymizedDataCollectionEnabled", 0, null), D(HKLM, Chrome, "FeedbackSurveysEnabled", 0, null));
            var chDetect = ch.Def.Detect;
            ch.Def.Detect = () => chDetect() == true || LocalStateOff(Path.Combine(AppPaths.Local, @"Google\Chrome\User Data\Local State"), "user_experience_metrics", "reporting_enabled");
            ch.Present = () => File.Exists(Pf(@"Google\Chrome\Application\chrome.exe")) || File.Exists(Pf86(@"Google\Chrome\Application\chrome.exe")) || File.Exists(Path.Combine(AppPaths.Local, @"Google\Chrome\Application\chrome.exe"));
            l.Add(ch);
            const string EdgePol = @"SOFTWARE\Policies\Microsoft\Edge";
            var edge = Row("Navegadores", "tele.edge", "Datos de diagnóstico de Microsoft Edge",
                "Directivas DiagnosticData, PersonalizationReportingEnabled y UserFeedbackAllowed a 0. El resto de extras de Edge está en «Ajustes de Windows».", null,
                D(HKLM, EdgePol, "DiagnosticData", 0, null), D(HKLM, EdgePol, "PersonalizationReportingEnabled", 0, null), D(HKLM, EdgePol, "UserFeedbackAllowed", 0, null));
            edge.Present = () => File.Exists(Pf86(@"Microsoft\Edge\Application\msedge.exe")) || File.Exists(Pf(@"Microsoft\Edge\Application\msedge.exe"));
            l.Add(edge);
            const string BravePol = @"SOFTWARE\Policies\BraveSoftware\Brave";
            var brave = Row("Navegadores", "tele.brave", "Métricas de Brave",
                "Directivas MetricsReportingEnabled, BraveP3AEnabled, BraveStatsPingEnabled y UrlKeyedAnonymizedDataCollectionEnabled a 0. Si lo apagaste en el propio navegador, sigue contando como bloqueado: vuelve a activarlo allí.", null,
                D(HKLM, BravePol, "MetricsReportingEnabled", 0, null), D(HKLM, BravePol, "BraveP3AEnabled", 0, null),
                D(HKLM, BravePol, "BraveStatsPingEnabled", 0, null), D(HKLM, BravePol, "UrlKeyedAnonymizedDataCollectionEnabled", 0, null));
            var bDetect = brave.Def.Detect;
            string braveState = Path.Combine(AppPaths.Local, @"BraveSoftware\Brave-Browser\User Data\Local State");
            brave.Def.Detect = () => bDetect() == true || (LocalStateOff(braveState, "user_experience_metrics", "reporting_enabled")
                                                            && LocalStateOff(braveState, "p3a", "enabled") && LocalStateOff(braveState, "stats", "reporting_enabled"));
            brave.Present = () => File.Exists(Pf(@"BraveSoftware\Brave-Browser\Application\brave.exe")) || File.Exists(Path.Combine(AppPaths.Local, @"BraveSoftware\Brave-Browser\Application\brave.exe"));
            l.Add(brave);
            const string Fx = @"SOFTWARE\Policies\Mozilla\Firefox";
            var fx = Row("Navegadores", "tele.firefox", "Telemetría de Firefox",
                "Directivas DisableTelemetry y DisableDefaultBrowserAgent, y la tarea «Firefox Default Browser Agent».",
                () => AllTasksCached().Where(t => t.Folder.Equals(@"\Mozilla", StringComparison.OrdinalIgnoreCase) && t.Name.StartsWith("Firefox Default Browser Agent", StringComparison.OrdinalIgnoreCase)).Select(t => t.Path).ToList(),
                D(HKLM, Fx, "DisableTelemetry", 1, null), D(HKLM, Fx, "DisableDefaultBrowserAgent", 1, null));
            fx.Present = () => File.Exists(Pf(@"Mozilla Firefox\firefox.exe")) || File.Exists(Pf86(@"Mozilla Firefox\firefox.exe"));
            l.Add(fx);

            // ---------- Antivirus y juegos (informativas) ----------
            Func<int?> ksn = () =>
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\KasperskyLab"))
                        if (k != null)
                            foreach (var p in k.GetSubKeyNames().Where(s => s.StartsWith("AVP", StringComparison.OrdinalIgnoreCase)))
                            {
                                object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\KasperskyLab\" + p + @"\Data", "UseKSN", null);
                                if (v is int) return (int)v;
                            }
                }
                catch { }
                return null;
            };
            l.Add(new Tele
            {
                Def = new Def
                {
                    Key = "tele.kaspersky", Group = "tele", Name = "Kaspersky Security Network (KSN)",
                    Desc = "Kaspersky protege sus propios ajustes y no deja cambiarlos desde fuera. Para apagarlo: abre Kaspersky > Configuración, busca «Kaspersky Security Network» y desactiva la declaración. Se pierde parte de la protección en la nube.",
                    Detect = () => { var v = ksn(); return v.HasValue ? (bool?)(v.Value == 0) : null; }
                },
                Program = "Antivirus y juegos", Info = true, Present = () => ksn().HasValue
            });
            l.Add(new Tele
            {
                Def = new Def
                {
                    Key = "tele.vanguard", Group = "tele", Name = "Riot Vanguard",
                    Desc = "Antitrampas de Riot (Valorant, League of Legends) con controlador siempre cargado. No se toca: sin él esos juegos no arrancan. Si ya no juegas, desinstala «Riot Vanguard» desde Configuración > Aplicaciones.",
                    Detect = () => false
                },
                Program = "Antivirus y juegos", Info = true, InfoBadge = "Necesaria", Present = () => ServiceStart("vgc").HasValue || ServiceStart("vgk").HasValue
            });
            l.Add(new Tele
            {
                Def = new Def
                {
                    Key = "tele.steam", Group = "tele", Name = "Steam",
                    Desc = "Steam no tiene ninguna opción para apagar sus estadísticas y su servicio hace falta para jugar. No se toca.",
                    Detect = () => false
                },
                Program = "Antivirus y juegos", Info = true, InfoBadge = "Necesaria", Present = () => ServiceStart("Steam Client Service").HasValue
            });

            // ---------- Detectados: tareas, servicios y registros ETW de telemetría ----------
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in KnownTaskPaths) known.Add(p);
            var byProgram = new Dictionary<string, List<TaskInfo>>();
            foreach (var t in AllTasksCached())
            {
                if (known.Contains(t.Path)) continue;
                if (t.Folder.StartsWith(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase) || t.Folder.StartsWith(@"\Microsoft\Office", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.Folder.StartsWith(@"\" + AutoClean.TaskFolder, StringComparison.OrdinalIgnoreCase)) continue;
                if (t.Folder.Equals(@"\Mozilla", StringComparison.OrdinalIgnoreCase) && t.Name.StartsWith("Firefox Default Browser Agent", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TeleTaskRx.IsMatch(t.Name + " " + (t.Args ?? ""))) continue;
                string prog = TaskProgram(t);
                List<TaskInfo> lst;
                if (!byProgram.TryGetValue(prog, out lst)) byProgram[prog] = lst = new List<TaskInfo>();
                lst.Add(t);
            }
            foreach (var kv in byProgram)
            {
                var paths = kv.Value.Select(t => t.Path).ToList();
                string names = string.Join(", ", kv.Value.Select(t => "«" + CleanTaskName(t.Name) + "»"));
                bool nvTask = kv.Key == "NVIDIA";
                var r = Row(nvTask ? "NVIDIA" : "Otros programas", "tele.task." + Safe(kv.Key), (nvTask ? "Tareas de telemetría" : kv.Key + ": tareas de estadísticas o informes"),
                    (paths.Count == 1 ? "Tarea " : "Tareas ") + names + ". Solo envían datos de uso o informes; el programa no las necesita para funcionar.", () => paths);
                r.RemovableTasks = () => paths;
                l.Add(r);
            }
            try
            {
                using (var svcs = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (var s in svcs.GetSubKeyNames())
                    {
                        string disp = "", img = "";
                        using (var k = svcs.OpenSubKey(s))
                        {
                            if (k == null) continue;
                            object type = k.GetValue("Type");
                            if (!(type is int) || ((int)type & 0x30) == 0) continue; // solo servicios Win32
                            disp = Convert.ToString(k.GetValue("DisplayName", ""));
                            img = Convert.ToString(k.GetValue("ImagePath", ""));
                        }
                        if (disp.StartsWith("@")) continue;  // servicios de Windows (nombre traducido desde un recurso)
                        if (img.IndexOf(@"\Windows\", StringComparison.OrdinalIgnoreCase) >= 0 && img.IndexOf("DriverStore", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (s.Equals("DiagTrack", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!TeleSvcRx.IsMatch(s + " " + disp)) continue;
                        l.Add(ServiceRow(img.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ? "NVIDIA" : "Otros programas", s, disp.Length > 0 ? disp : s));
                    }
            }
            catch { }
            try
            {
                using (var al = Registry.LocalMachine.OpenSubKey(Autologgers))
                    if (al != null)
                        foreach (var n in al.GetSubKeyNames().Where(n => TeleEtwRx.IsMatch(n)))
                        {
                            bool nvl = n.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase);
                            bool win = !nvl && (n.IndexOf("Diagtrack", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("SQM", StringComparison.OrdinalIgnoreCase) >= 0 || n.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase));
                            l.Add(AutologgerRow(nvl ? "NVIDIA" : win ? "Windows" : "Otros programas", n,
                                win ? "Registro de eventos que Windows recoge para la telemetría." : nvl ? "Registro de eventos que NVIDIA recoge para su telemetría." : "Registro de eventos de telemetría."));
                        }
            }
            catch { } // sin administrador no se puede leer

            return l;
        }

        static readonly string[] KnownTaskPaths =
        {
            @"\Microsoft\Office\OfficeTelemetryAgentLogOn2016", @"\Microsoft\Office\OfficeTelemetryAgentFallBack2016",
            @"\Microsoft\Office\Office ClickToRun Service Monitor", @"\Microsoft\Office\Office Serviceability Manager"
        };

        static List<TaskInfo> taskCache;
        static List<TaskInfo> AllTasksCached() { return taskCache ?? (taskCache = AllTasks()); }

        static string CleanTaskName(string n) { return Regex.Replace(n ?? "", @"[-_ ]?S-1-5-[\d-]+$|[_ ]?\{[0-9A-Fa-f-]{36}\}$", ""); }

        /// <summary>Nombre del programa al que pertenece una tarea: el producto de su ejecutable o su carpeta.</summary>
        static string TaskProgram(TaskInfo t)
        {
            if (t.Name.StartsWith("NvTm", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
            try
            {
                string exe = Environment.ExpandEnvironmentVariables((t.Exe ?? "").Trim('"'));
                if (exe.Length > 0 && File.Exists(exe))
                {
                    var vi = FileVersionInfo.GetVersionInfo(exe);
                    string p = (vi.CompanyName ?? "").Trim();
                    if (p.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
                    if (!string.IsNullOrEmpty(vi.ProductName)) return vi.ProductName.Trim();
                    if (p.Length > 0) return p;
                }
            }
            catch { }
            string f = t.Folder.Trim('\\');
            return f.Length > 0 ? f : CleanTaskName(t.Name);
        }

        static Def FindDef(string key)
        {
            return Defs().FirstOrDefault(x => x.Key == key) ?? tele.Select(t => t.Def).FirstOrDefault(x => x.Key == key);
        }

        // ---------------- API para la interfaz ----------------

        public static List<TeleGroup> ScanTelemetry()
        {
            bool admin = Proc.IsAdmin;
            ImportFromLog();
            taskCache = null;
            tele = BuildTelemetry();
            SeedKept();
            var items = new List<TeleItem>();
            int done = 0;
            foreach (var t in tele)
            {
                Work.Step(++done, tele.Count);
                bool present;
                try { present = t.Present(); } catch { present = false; }
                if (!present) continue;
                var d = t.Def;
                var st = DetectState(d);
                bool hasToggle = !t.Info && (d.Custom != null || d.Ops.Count > 0);
                var it = new TeleItem
                {
                    Key = d.Key, Name = d.Name, Description = d.Desc, Program = t.Program, InfoOnly = t.Info, HasToggle = hasToggle,
                    Known = st.HasValue, OnText = "", OffText = "", OnBadge = "Bloqueada", OffBadge = t.InfoBadge ?? "Activa", AlertWhenOff = t.InfoBadge == null
                };
                it.IsOn = st == true;
                if (hasToggle) FillOrigin(it); else it.Origin = "";
                if (hasToggle && !it.Known && t.DataFiles == null) { it.CanToggle = false; it.Note = "No se pudo leer el estado actual."; }
                if (hasToggle && NeedsAdmin(d) && !admin) { it.CanToggle = false; it.Note = "Requiere abrir la app como administrador."; }
                if (t.DataFiles != null)
                {
                    var files = t.DataFiles();
                    if (files.Count > 0) it.DataLabel = "Borrar datos · " + Fmt.Num(files.Count) + (files.Count == 1 ? " archivo, " : " archivos, ") + Fmt.Size(SizeOf(files));
                    if (files.Count == 0 && !hasToggle) continue;
                }
                if (t.RemovableTasks != null && t.RemovableTasks().Count > 0) it.DeleteLabel = "Eliminar";
                if (!hasToggle && !t.Info && t.DataFiles == null) continue;
                items.Add(it);
            }
            var res = new List<TeleGroup>();
            foreach (var p in ProgramOrder.Concat(items.Select(i => i.Program).Distinct().Where(p => !ProgramOrder.Contains(p))))
            {
                var gi = items.Where(i => i.Program == p).ToList();
                if (gi.Count == 0) continue;
                string desc;
                ProgramText.TryGetValue(p, out desc);
                res.Add(new TeleGroup { Name = p, Description = desc ?? "", Items = gi });
            }
            return res;
        }

        // ---------------- Mantener bloqueado (lo comprueba el vigilante) ----------------

        /// <summary>Telemetría bloqueada y ajustes de Windows aplicados desde la app: el vigilante los vuelve a poner si algo los deshace.</summary>
        public const string KeepKey = "telemetria.mantener";

        /// <summary>Ajustes de «Ajustes de Windows» que también son filas de «Telemetría».</summary>
        static readonly string[] TeleRefKeys = { "telemetry", "activity", "inking", "advertising" };

        static bool IsTeleKey(string key) { return key.StartsWith("tele.") || TeleRefKeys.Contains(key); }

        /// <summary>Ajustes de Windows que el vigilante no vuelve a aplicar solo: DISM lento (reserved), cambian
        /// el plan de energía (ultimate).</summary>
        static readonly string[] NotGuarded = { "reserved", "ultimate" };

        /// <summary>Lo que el vigilante mantiene: telemetría y los interruptores de «Ajustes de Windows» (no las acciones permanentes).</summary>
        static bool Guardable(string key)
        {
            if (IsTeleKey(key)) return true;
            if (NotGuarded.Contains(key)) return false;
            var d = Defs().FirstOrDefault(x => x.Key == key);
            return d != null && d.Run == null;
        }

        static void MarkKept(string key, bool on)
        {
            if (!Guardable(key)) return;
            var l = Settings.GetList(KeepKey);
            if (on == l.Contains(key)) return;
            l.Remove(key);
            if (on) l.Add(key);
            Settings.PutList(KeepKey, l);
        }

        /// <summary>Primera vez: lo que Afinador PC ya había bloqueado antes de existir esta lista (p. ej. DiagTrack) también se mantiene.</summary>
        static void SeedKept()
        {
            if (Settings.Has("migr.teleMantener")) return;
            foreach (var key in TeleRefKeys.Concat(tele.Select(t => t.Def.Key)).Distinct())
                if (Settings.Get(DoneKey(key), "").StartsWith("aplicado")) MarkKept(key, true);
            Settings.Put("migr.teleMantener", "1");
        }

        /// <summary>Primera vez: los ajustes de Windows que Afinador PC ya había aplicado también se mantienen.</summary>
        static void SeedKeptTweaks()
        {
            if (Settings.Has("migr.ajustesMantener")) return;
            foreach (var d in Defs())
                if (Settings.Get(DoneKey(d.Key), "").StartsWith("aplicado")) MarkKept(d.Key, true);
            Settings.Put("migr.ajustesMantener", "1");
        }

        /// <summary>Si el servicio estaba bloqueado y mantenido desde Telemetría y el usuario lo enciende (o lo pone en manual/automático)
        /// desde «Procesos de inicio», se quita del mantenimiento para que el vigilante no lo vuelva a deshabilitar.</summary>
        internal static void ReleaseTeleService(string svc)
        {
            try
            {
                string key = "tele.svc." + Safe(svc);
                var l = Settings.GetList(KeepKey);
                if (!l.Contains(key)) return;
                l.Remove(key);
                Settings.PutList(KeepKey, l);
                Record(key, false);
                Log.Write("Telemetría: el servicio " + svc + " se activó desde Procesos de inicio; deja de mantenerse bloqueado.");
            }
            catch (Exception ex) { Log.Write("Telemetría: no se pudo soltar el servicio " + svc + ": " + ex.Message); }
        }

        public static int KeptCount() { return Settings.GetList(KeepKey).Count; }

        /// <summary>Claves del registro de lo que el vigilante mantiene, para que Windows le avise al cambiarlas
        /// («HKEY_…\ruta»). Las tareas y los servicios se avisan por otra vía.</summary>
        public static List<string> GuardedRegistryKeys()
        {
            var res = new List<string>();
            if (tele == null || tele.Count == 0) tele = BuildTelemetry();
            foreach (var key in Settings.GetList(KeepKey))
            {
                var d = FindDef(key);
                if (d == null) continue;
                foreach (var op in d.Ops) res.Add(op.Root.Name + "\\" + op.Path);
            }
            return res;
        }

        static readonly Dictionary<string, int> guardHits = new Dictionary<string, int>();

        /// <summary>true mientras el vigilante repone: no son decisiones del usuario y no sueltan nada de Optimizaciones.</summary>
        [ThreadStatic] static bool guarding;

        static bool PathOverlap(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
                || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static string OpValue(RegOp op) { return op.Root.Name + "\\" + op.Path + (string.IsNullOrEmpty(op.Name) ? "" : "\\" + op.Name); }

        /// <summary>Otra parte de la app cambió estos valores de registro («RUTA\Nombre»): lo mantenido aquí que los usa se suelta.</summary>
        internal static void ReleaseOverlaps(IEnumerable<string> regValues)
        {
            try
            {
                var vals = regValues.ToList();
                var list = Settings.GetList(KeepKey);
                var n = new List<string>();
                foreach (var key in list)
                {
                    var d = FindDef(key);
                    if (d != null && d.Ops.Any(op => vals.Any(v => PathOverlap(OpValue(op), v))))
                    { Log.Write("Vigilante: «" + d.Name + "» deja de mantenerse porque se cambió desde otra parte de la app."); continue; }
                    n.Add(key);
                }
                if (n.Count != list.Count) Settings.PutList(KeepKey, n);
            }
            catch (Exception ex) { Log.Write("Ajustes: no se pudo soltar lo solapado: " + ex.Message); }
        }

        /// <summary>
        /// Pasada del vigilante: vuelve a bloquear lo de «telemetria.mantener» que algo haya reactivado
        /// (una actualización, el propio programa…). Devuelve lo que se volvió a bloquear. Si una misma
        /// fuente se reactiva más de 3 veces en la sesión, se deja (algo la necesita) y se anota.
        /// </summary>
        public static List<string> TeleGuard()
        {
            var res = new List<string>();
            taskCache = null;
            tele = BuildTelemetry();
            SeedKept();
            SeedKeptTweaks();
            foreach (var key in Settings.GetList(KeepKey))
            {
                var d = FindDef(key);
                if (d == null) continue;
                var t = tele.FirstOrDefault(x => x.Def.Key == key);
                try { if (t != null && !t.Present()) continue; } catch { continue; }
                if (DetectState(d) != false) continue;   // sigue bloqueada (o no se puede leer)
                int hits;
                guardHits.TryGetValue(key, out hits);
                // La telemetría se vuelve a bloquear siempre; el límite de
                // 3 veces por sesión solo queda para los demás ajustes de Windows
                if (IsTeleKey(key))
                {
                    if (hits == 3) Log.Write("Vigilante: «" + d.Name + "» se sigue reactivando; se seguirá bloqueando cada vez.");
                }
                else if (hits >= 3)
                {
                    if (hits == 3) Log.Write("Vigilante: «" + d.Name + "» se ha reactivado varias veces en esta sesión; se deja hasta el próximo inicio de sesión.");
                    guardHits[key] = hits + 1;
                    continue;
                }
                guardHits[key] = hits + 1;
                try
                {
                    TeleWarning = null;
                    guarding = true;
                    bool now;
                    try { now = Apply(key, true); } finally { guarding = false; }
                    res.Add(d.Name + (now ? "" : " (no se pudo)"));
                }
                catch (Exception ex) { Log.Write("Vigilante: no se pudo volver a bloquear «" + d.Name + "»: " + ex.Message); }
            }
            AdoptCurrent();
            taskCache = null;
            return res;
        }

        /// <summary>Apunta lo que ya está aplicado/bloqueado y aún no se vigilaba. No cambia nada en el sistema. Lo «apagado» no se adopta.</summary>
        static int AdoptCurrent()
        {
            var list = Settings.GetList(KeepKey);
            var known = new HashSet<string>(list);
            int added = 0;
            var defs = Defs().Concat(tele.Select(t => t.Def)).Where(d => d != null).ToList();
            foreach (var d in defs)
            {
                string key = d.Key;
                if (known.Contains(key)) continue;
                try
                {
                    if (!Guardable(key)) continue;
                    var t = tele.FirstOrDefault(x => x.Def.Key == key);
                    if (t != null && !t.Present()) continue;
                    if (DetectState(d) != true) continue;
                    list.Add(key);
                    known.Add(key);
                    added++;
                }
                catch { }
            }
            if (added > 0)
            {
                Settings.PutList(KeepKey, list);
                Log.Write("Vigilante: se mantiene lo que ya estaba aplicado en Ajustes y Telemetría (" + added + ") y aún no se vigilaba.");
            }
            return added;
        }

        /// <summary>Bloquea (on) o vuelve a permitir (off) una fuente de telemetría. Devuelve el estado real tras el cambio.</summary>
        public static bool ApplyTelemetry(string key, bool on)
        {
            TeleWarning = null;
            return Apply(key, on);
        }

        public static string TeleRemoveText(string key)
        {
            var t = tele.FirstOrDefault(x => x.Def.Key == key);
            if (t == null || t.RemovableTasks == null) return null;
            return "Se eliminarán del Programador de tareas:\n\n• " + string.Join("\n• ", t.RemovableTasks()) + "\n\nEl programa sigue funcionando sin ellas. Si lo reinstalas o se actualiza, puede volver a crearlas.";
        }

        public static string TeleRemove(string key)
        {
            var t = tele.First(x => x.Def.Key == key);
            return DeleteTasks(t.RemovableTasks());
        }

        public static string TeleDataText(string key)
        {
            var t = tele.FirstOrDefault(x => x.Def.Key == key);
            if (t == null || t.DataFiles == null) return null;
            var f = t.DataFiles();
            return "«" + t.Def.Name + "»: se borrarán " + Fmt.Num(f.Count) + " archivos (" + Fmt.Size(SizeOf(f)) + ") de datos de telemetría ya recopilados. No se usan para nada más.";
        }

        public static string TeleDeleteData(string key)
        {
            var t = tele.First(x => x.Def.Key == key);
            int ok = 0, fail = 0; long freed = 0;
            foreach (var f in t.DataFiles())
            {
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                if (FileScan.TryDelete(f)) { ok++; freed += len; } else fail++;
            }
            Log.Write("Telemetría: datos de «" + t.Def.Name + "» borrados: " + ok + " archivos, " + fail + " en uso");
            return Fmt.Num(ok) + " archivos borrados (" + Fmt.Size(freed) + ")" + (fail > 0 ? "; " + Fmt.Num(fail) + " estaban en uso y se borrarán más adelante" : "") + ".";
        }
    }
}
