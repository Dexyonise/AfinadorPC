using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>Un ajuste de Windows con interruptor. «Activado» = el ajuste está aplicado.</summary>
    public class TweakItem : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }

        bool _on;
        public bool IsOn
        {
            get { return _on; }
            set { if (Set(ref _on, value)) { Raise("BadgeText"); Raise("BadgeBrush"); Raise("StateText"); Raise("StateVis"); } }
        }

        /// <summary>Si se pudo leer el estado real (si no, la etiqueta dice «Desconocido»).</summary>
        public bool Known { get; set; }
        public string OnText { get; set; }    // qué hace Windows con el ajuste aplicado
        public string OffText { get; set; }   // qué hace Windows sin aplicar
        public string OnBadge { get; set; }   // texto de la etiqueta: «Aplicado» (o «Quitado» en acciones)
        public string OffBadge { get; set; }  // «Sin aplicar» (o «Instalado»)
        public string BadgeText { get { return !Known ? "Desconocido" : _on ? (OnBadge ?? "Aplicado") : (OffBadge ?? "Sin aplicar"); } }
        public System.Windows.Media.Brush BadgeBrush { get { return Known && _on ? Theme.Green : Known && AlertWhenOff ? Theme.Danger : Theme.Muted; } }
        /// <summary>Sin aplicar se muestra en rosa (telemetría activa).</summary>
        public bool AlertWhenOff { get; set; }
        public string StateText { get { return !Known ? (IsAction ? "" : "Ahora: no se pudo leer el estado.") : "Ahora: " + (_on ? OnText : OffText) + "."; } }
        public Visibility StateVis { get { return string.IsNullOrEmpty(StateText) ? Visibility.Collapsed : Visibility.Visible; } }

        /// <summary>Acción sin vuelta atrás (botón en lugar de interruptor).</summary>
        public bool IsAction { get; set; }
        public string ActionLabel { get; set; }
        public Visibility SwitchVis { get { return IsAction ? Visibility.Collapsed : Visibility.Visible; } }
        public Visibility ActionVis { get { return IsAction ? Visibility.Visible : Visibility.Collapsed; } }
        /// <summary>La etiqueta se oculta en acciones que no tienen un estado que leer (limpiezas).</summary>
        public Visibility BadgeVis { get { return IsAction && !Known ? Visibility.Collapsed : Visibility.Visible; } }

        string _origin = "";
        public string Origin { get { return _origin; } set { Set(ref _origin, value); } }
        bool _originWarn;
        /// <summary>El estado no coincide con lo último que hizo la app (algo lo cambió después).</summary>
        public bool OriginWarn { get { return _originWarn; } set { if (Set(ref _originWarn, value)) Raise("OriginBrush"); } }
        public System.Windows.Media.Brush OriginBrush { get { return _originWarn ? Theme.Danger : Theme.Muted; } }

        bool _can = true;
        public bool CanToggle { get { return _can; } set { Set(ref _can, value); } }

        string _note = "";
        public string Note { get { return _note; } set { if (Set(ref _note, value)) Raise("NoteVis"); } }
        public Visibility NoteVis { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public class TweakGroup
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<TweakItem> Items { get; set; }
    }

    /// <summary>
    /// «Ajustes de Windows»: ajustes de privacidad, espacio, comodidad y rendimiento. Los interruptores son reversibles; las acciones permanentes (grupo «actions») no.
    /// Antes de aplicar uno se guarda en ajustes.ini el valor original de cada clave que toca
    /// (ajustes.orig.&lt;clave&gt;) y al desactivarlo se restaura exactamente.
    /// </summary>
    static partial class WinTweaks
    {
        // ---- Definiciones ----

        class RegOp
        {
            public RegistryKey Root; public string Path; public string Name;
            public RegistryValueKind Kind; public object On; public object Off; // Off null = borrar el valor
        }

        class Def
        {
            public string Key, Group, Name, Desc, Note;
            public List<RegOp> Ops = new List<RegOp>();
            public string[] StopServices = new string[0];
            public bool Explorer;                 // necesita reiniciar el Explorador para verse
            public bool AdminCustom;              // la acción personalizada necesita admin
            public Func<bool?> Detect;            // si es null: todas las Ops con su valor «On»
            public Action<bool> Custom;           // si no es null: se usa en lugar de las Ops
            public Action After;                  // tras aplicar (p. ej. avisar a Windows del cambio)
            public Action<bool> Extra;            // además de las Ops (p. ej. permisos de una carpeta)
            public Func<string> Run;              // acción sin vuelta atrás: devuelve el resultado
            public string ActionLabel, OnBadge, OffBadge;
            public string UnknownNote;            // nota cuando no se puede leer el estado
        }

        const string HKLM = "HKLM", HKCU = "HKCU";
        static RegistryKey Root(string r) { return r == HKLM ? Registry.LocalMachine : r == HKCU ? Registry.CurrentUser : Registry.Users; }

        static RegOp D(string root, string path, string name, int on, int? off)
        {
            return new RegOp { Root = Root(root), Path = path, Name = name, Kind = RegistryValueKind.DWord, On = on, Off = off.HasValue ? (object)off.Value : null };
        }

        static RegOp B(string root, string path, string name, byte[] on, byte[] off)
        {
            return new RegOp { Root = Root(root), Path = path, Name = name, Kind = RegistryValueKind.Binary, On = on, Off = off };
        }

        static RegOp Q(string root, string path, string name, long on, long? off)
        {
            return new RegOp { Root = Root(root), Path = path, Name = name, Kind = RegistryValueKind.QWord, On = on, Off = off.HasValue ? (object)off.Value : null };
        }

        static RegOp S(string root, string path, string name, string on, string off)
        {
            return new RegOp { Root = Root(root), Path = path, Name = name, Kind = RegistryValueKind.String, On = on, Off = off };
        }

        const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        const string UltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

        public static readonly string[] Groups = { "privacy", "apps", "space", "perf", "prefs", "system", "actions" };
        static readonly Dictionary<string, string[]> GroupText = new Dictionary<string, string[]>
        {
            { "privacy", new[] { "Privacidad y telemetría", "Limita los datos que Windows envía a Microsoft y la publicidad del sistema." } },
            { "space", new[] { "Espacio en disco del sistema", "Recupera gigas que Windows reserva para sí mismo." } },
            { "prefs", new[] { "Preferencias de Windows", "Comodidades del Explorador, la barra de tareas, el menú Inicio, el teclado y el ratón." } },
            { "system", new[] { "Windows Update, energía y sistema", "Actualizaciones, plan de energía, suspensión, reloj y bloqueos de instaladores automáticos." } },
            { "apps", new[] { "Apps de Microsoft y navegadores", "Apaga Widgets, Copilot, OneDrive y extras de Edge y Brave sin desinstalar nada (se puede revertir)." } },
            { "perf", new[] { "Rendimiento", "Efectos visuales, apps en segundo plano, indexación, servicios y procesos del sistema." } },
            { "actions", new[] { "Acciones permanentes (sin vuelta atrás)", "Desinstalan o borran de verdad. Piden confirmación. Si solo quieres apagar algo, usa los interruptores de arriba." } }
        };

        /// <summary>Qué hace Windows ahora, en positivo: [aplicado, sin aplicar].</summary>
        static readonly Dictionary<string, string[]> StateTexts = new Dictionary<string, string[]>
        {
            { "telemetry", new[] { "la telemetría está al mínimo y DiagTrack apagado", "Windows envía datos de diagnóstico (DiagTrack en marcha)" } },
            { "advertising", new[] { "las apps no pueden usar tu identificador de publicidad", "las apps pueden usar tu identificador de publicidad" } },
            { "activity", new[] { "Windows no guarda tu historial de actividad", "Windows guarda tu historial de actividad" } },
            { "consumer", new[] { "Windows no instala apps promocionadas ni muestra sugerencias", "Windows puede instalar apps promocionadas y mostrar sugerencias" } },
            { "location", new[] { "la ubicación está bloqueada para todas las apps", "las apps pueden pedir tu ubicación" } },
            { "deliveryopt", new[] { "tu conexión no comparte actualizaciones con otros equipos", "tu conexión puede compartir actualizaciones con otros equipos" } },
            { "inking", new[] { "Windows no recopila lo que escribes", "Windows recopila lo que escribes para personalizar el teclado" } },
            { "trackprogs", new[] { "Inicio no registra las apps que usas", "Inicio registra las apps que más usas" } },
            { "hibernate", new[] { "la hibernación está apagada (no hay hiberfil.sys)", "la hibernación está encendida (hiberfil.sys ocupa espacio en C:)" } },
            { "reserved", new[] { "no hay espacio reservado para actualizaciones", "Windows reserva unos 7 GB para actualizaciones" } },
            { "fileext", new[] { "las extensiones de archivo se muestran", "las extensiones de archivo están ocultas" } },
            { "hidden", new[] { "los archivos ocultos se muestran", "los archivos ocultos no se muestran" } },
            { "endtask", new[] { "«Finalizar tarea» aparece en la barra de tareas", "«Finalizar tarea» no aparece en la barra de tareas" } },
            { "classicmenu", new[] { "el clic derecho abre el menú clásico completo", "el clic derecho abre el menú nuevo de Windows 11" } },
            { "bing", new[] { "la búsqueda de Inicio solo busca en el equipo", "la búsqueda de Inicio incluye resultados de Bing" } },
            { "recommended", new[] { "«Recomendado» está oculto en el menú Inicio", "«Recomendado» se muestra en el menú Inicio" } },
            { "longpaths", new[] { "se permiten rutas de más de 260 caracteres", "las rutas están limitadas a 260 caracteres" } },
            { "numlock", new[] { "Bloq Num se activa al encender", "Bloq Num empieza apagado al encender" } },
            { "mouseaccel", new[] { "la aceleración del ratón está desactivada", "la aceleración del ratón está activada («Mejorar la precisión del puntero»)" } },
            { "stickykeys", new[] { "pulsar Mayús cinco veces no hace nada", "pulsar Mayús cinco veces abre el aviso de Teclas especiales" } },
            { "wuupdates", new[] { "las actualizaciones se aplazan y los drivers no llegan por Windows Update", "Windows Update instala todo en cuanto sale, drivers incluidos" } },
            { "ultimate", new[] { "el plan «Máximo rendimiento» está activo", "se usa tu plan de energía habitual" } }
        };

        // ---- Origen: qué hizo la app la última vez (ajustes.hecho.<clave> = aplicado|revertido + fecha) ----

        static string DoneKey(string key) { return "ajustes.hecho." + key; }

        static void Record(string key, bool on)
        {
            Settings.Put(DoneKey(key), (on ? "aplicado" : "revertido") + "|" + DateTime.Now.ToString("d/M/yyyy HH:mm"));
        }

        /// <summary>Primera vez: recupera del log lo que el usuario cambió antes de que existiera este registro.</summary>
        static void ImportFromLog()
        {
            if (Settings.Has("ajustes.hecho.importado")) return;
            try
            {
                string log = Path.Combine(AppPaths.Local, @"AfinadorPC\afinador.log");
                if (File.Exists(log))
                {
                    var rx = new Regex(@"^(\d{4})-(\d{2})-(\d{2}) (\d{2}:\d{2}):\d{2}\s+Ajustes: «(.+)» (aplicado|revertido) \(estado");
                    foreach (var line in File.ReadAllLines(log))
                    {
                        var m = rx.Match(line);
                        if (!m.Success) continue;
                        var d = Defs().FirstOrDefault(x => x.Name == m.Groups[5].Value);
                        if (d == null) continue;
                        Settings.Put(DoneKey(d.Key), m.Groups[6].Value + "|" + int.Parse(m.Groups[3].Value) + "/" + int.Parse(m.Groups[2].Value) + "/" + m.Groups[1].Value + " " + m.Groups[4].Value);
                    }
                }
            }
            catch (Exception ex) { Log.Write("Ajustes: no se pudo leer el historial: " + ex.Message); }
            Settings.Put("ajustes.hecho.importado", "1");
        }

        /// <summary>Texto de origen y si es incoherente (la app hizo una cosa y ahora está al revés).</summary>
        public static void FillOrigin(TweakItem it)
        {
            it.OriginWarn = false;
            if (!it.Known) { it.Origin = ""; return; }
            var parts = Settings.Get(DoneKey(it.Key), "").Split('|');
            string what = parts[0], when = parts.Length > 1 ? parts[1] : "";
            if (what == "aplicado")
            {
                if (it.IsOn) it.Origin = "Lo aplicó Afinador PC el " + when + ".";
                else { it.Origin = "Afinador PC lo aplicó el " + when + ", pero algo lo ha deshecho después (Windows, una actualización u otro programa)."; it.OriginWarn = true; }
            }
            else if (what == "revertido")
            {
                if (!it.IsOn) it.Origin = "Lo revirtió Afinador PC el " + when + ".";
                else { it.Origin = "Afinador PC lo revirtió el " + when + ", pero algo lo ha vuelto a aplicar después."; it.OriginWarn = true; }
            }
            else if (it.Key.StartsWith("tele."))
                it.Origin = it.IsOn ? "Ya estaba bloqueada (por el propio programa, otra herramienta o un ajuste anterior de Afinador PC)."
                                    : "Como viene de fábrica: no se ha tocado.";
            else it.Origin = it.IsOn ? "Ya estaba así antes de usar este ajuste (lo hizo Windows u otro programa)."
                                     : "Así viene Windows: no se ha tocado.";
        }

        static List<Def> defs;

        static List<Def> Defs()
        {
            if (defs != null) return defs;
            var l = new List<Def>();

            // ---------- Privacidad ----------
            l.Add(new Def
            {
                Key = "telemetry", Group = "privacy", Name = "Desactivar la telemetría",
                Desc = "Reduce al mínimo los datos de diagnóstico, apaga el servicio «Experiencias del usuario y telemetría asociadas» (DiagTrack), las encuestas de opinión y las experiencias personalizadas con esos datos.",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null),
                    D(HKLM, @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", 4, 2),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1),
                    D(HKCU, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, null)
                },
                StopServices = new[] { "DiagTrack" }
            });
            l.Add(new Def
            {
                Key = "advertising", Group = "privacy", Name = "Desactivar el identificador de publicidad",
                Desc = "Las apps dejan de usar tu identificador para mostrarte anuncios personalizados.",
                Ops = { D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1) }
            });
            l.Add(new Def
            {
                Key = "activity", Group = "privacy", Name = "Desactivar el historial de actividad",
                Desc = "Windows deja de registrar y subir las apps y archivos que usas (escala de tiempo).",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null)
                }
            });
            l.Add(new Def
            {
                Key = "consumer", Group = "privacy", Name = "Bloquear apps promocionadas y sugerencias",
                Desc = "Evita que Windows instale por su cuenta apps y juegos patrocinados y quita las sugerencias en Inicio y Configuración.",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1, null),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, 1),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, 1)
                }
            });
            l.Add(new Def
            {
                Key = "location", Group = "privacy", Name = "Desactivar la ubicación",
                Desc = "Ninguna app podrá usar la ubicación del equipo. Afecta a Mapas, el Tiempo y «Buscar mi dispositivo».",
                Ops = { S(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny", "Allow") }
            });
            l.Add(new Def
            {
                Key = "deliveryopt", Group = "privacy", Name = "No compartir actualizaciones con otros equipos",
                Desc = "Desactiva la Optimización de distribución: tu conexión deja de usarse para enviar actualizaciones de Windows a otros equipos.",
                Ops = { D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0, null) }
            });
            l.Add(new Def
            {
                Key = "inking", Group = "privacy", Name = "No recopilar lo que escribes",
                Desc = "Windows deja de recopilar tu escritura y tus contactos para personalizar el teclado y el reconocimiento de escritura a mano.",
                Ops =
                {
                    D(HKCU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
                    D(HKCU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
                    D(HKCU, @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
                    D(HKCU, @"Software\Microsoft\Input\TIPC", "Enabled", 0, 1)
                }
            });
            l.Add(new Def
            {
                Key = "trackprogs", Group = "privacy", Name = "No registrar las apps que más usas",
                Desc = "El menú Inicio y la búsqueda dejan de llevar la cuenta de las apps que abres.",
                Ops = { D(HKCU, Adv, "Start_TrackProgs", 0, 1) }
            });

            // ---------- Espacio ----------
            l.Add(new Def
            {
                Key = "hibernate", Group = "space", Name = "Desactivar la hibernación",
                Desc = "Borra hiberfil.sys" + HiberSize() + ". También desactiva el «Inicio rápido» de Windows; la suspensión normal sigue funcionando.",
                AdminCustom = true,
                Detect = () => { object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", null); return v is int ? (bool?)((int)v == 0) : null; },
                Custom = on => Cmd("powercfg.exe", "/hibernate " + (on ? "off" : "on"))
            });
            l.Add(new Def
            {
                Key = "reserved", Group = "space", Name = "Desactivar el almacenamiento reservado",
                Desc = "Windows reserva unos 7 GB del disco para que las actualizaciones siempre tengan sitio. Si lo desactivas, recuperas ese espacio, pero tendrás que dejar hueco libre antes de actualizar. El cambio se nota tras la siguiente actualización.",
                AdminCustom = true,
                Detect = () =>
                {
                    if (!Proc.IsAdmin) return null;
                    string o;
                    Proc.Run(Sys("dism.exe"), "/Online /Get-ReservedStorageState /English", out o, 60000);
                    if (o.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (o.IndexOf("Enabled", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                    return null;
                },
                Custom = on => Cmd("dism.exe", "/Online /Set-ReservedStorageState /State:" + (on ? "Disabled" : "Enabled"), 120000)
            });

            // ---------- Preferencias ----------
            l.Add(new Def
            {
                Key = "fileext", Group = "prefs", Name = "Mostrar las extensiones de los archivos",
                Desc = "El Explorador muestra «.pdf», «.exe», etc. Ayuda a no abrir un «documento.pdf.exe» por error.",
                Explorer = true, Ops = { D(HKCU, Adv, "HideFileExt", 0, 1) }
            });
            l.Add(new Def
            {
                Key = "hidden", Group = "prefs", Name = "Mostrar los archivos ocultos",
                Desc = "El Explorador muestra los archivos y carpetas ocultos (por ejemplo, AppData).",
                Explorer = true, Ops = { D(HKCU, Adv, "Hidden", 1, 2) }
            });
            l.Add(new Def
            {
                Key = "endtask", Group = "prefs", Name = "«Finalizar tarea» con clic derecho en la barra de tareas",
                Desc = "Añade «Finalizar tarea» al menú de cada programa de la barra de tareas para cerrar uno que no responde.",
                Ops = { D(HKCU, Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, null) }
            });
            l.Add(new Def
            {
                Key = "classicmenu", Group = "prefs", Name = "Menú contextual clásico (clic derecho)",
                Desc = "Vuelve el menú completo de Windows 10 al hacer clic derecho, sin pasar por «Mostrar más opciones».",
                Explorer = true,
                Detect = () => { using (var k = Registry.CurrentUser.OpenSubKey(ClassicMenu + @"\InprocServer32")) return k != null; },
                Custom = on =>
                {
                    if (on) using (var k = Registry.CurrentUser.CreateSubKey(ClassicMenu + @"\InprocServer32")) k.SetValue("", "");
                    else Registry.CurrentUser.DeleteSubKeyTree(ClassicMenu, false);
                }
            });
            l.Add(new Def
            {
                Key = "bing", Group = "prefs", Name = "Quitar los resultados de Bing del menú Inicio",
                Desc = "La búsqueda del menú Inicio solo busca en tu equipo, sin sugerencias ni resultados de internet.",
                Explorer = true,
                Ops =
                {
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null),
                    D(HKCU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)
                }
            });
            l.Add(new Def
            {
                Key = "recommended", Group = "prefs", Name = "Ocultar «Recomendado» en el menú Inicio",
                Desc = "Quita la sección de archivos y apps recomendados del menú Inicio. Windows solo lo admite como directiva; puede no funcionar en todas las versiones.",
                Explorer = true,
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedSection", 1, null),
                    D(HKLM, @"SOFTWARE\Microsoft\PolicyManager\current\device\Start", "HideRecommendedSection", 1, null),
                    D(HKLM, @"SOFTWARE\Microsoft\PolicyManager\current\device\Education", "IsEducationEnvironment", 1, null)
                }
            });
            l.Add(new Def
            {
                Key = "longpaths", Group = "prefs", Name = "Permitir rutas de más de 260 caracteres",
                Desc = "Evita errores de «ruta demasiado larga» al copiar carpetas muy anidadas (proyectos de programación, copias de seguridad).",
                Ops = { D(HKLM, @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0) }
            });
            l.Add(new Def
            {
                Key = "numlock", Group = "prefs", Name = "Bloq Num activado al encender",
                Desc = "El teclado numérico funciona desde la pantalla de inicio de sesión, sin pulsar Bloq Num.",
                Ops =
                {
                    S(HKCU, @"Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "0"),
                    S("HKU", @".DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "0")
                }
            });
            l.Add(new Def
            {
                Key = "mouseaccel", Group = "prefs", Name = "Desactivar la aceleración del ratón",
                Desc = "Quita «Mejorar la precisión del puntero»: el puntero recorre siempre la misma distancia por movimiento. Lo prefieren en juegos y diseño.",
                Ops =
                {
                    S(HKCU, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                    S(HKCU, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                    S(HKCU, @"Control Panel\Mouse", "MouseThreshold2", "0", "10")
                },
                After = ApplyMouse
            });
            l.Add(new Def
            {
                Key = "stickykeys", Group = "prefs", Name = "Desactivar el atajo de «Teclas especiales»",
                Desc = "Pulsar Mayús cinco veces ya no abre el aviso de Teclas especiales (útil en juegos).",
                Ops = { S(HKCU, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510") }
            });

            // ---------- Windows Update y energía ----------
            const string WU = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
            l.Add(new Def
            {
                Key = "wuupdates", Group = "system", Name = "Windows Update en modo «recomendado»",
                Desc = "Las versiones nuevas de Windows se aplazan 365 días y las actualizaciones mensuales 4 días (da tiempo a que se descubran fallos). Los drivers dejan de instalarse por Windows Update: los actualizas tú. Las de seguridad siguen llegando.",
                Ops =
                {
                    D(HKLM, WU, "DeferFeatureUpdates", 1, null),
                    D(HKLM, WU, "DeferFeatureUpdatesPeriodInDays", 365, null),
                    D(HKLM, WU, "DeferQualityUpdates", 1, null),
                    D(HKLM, WU, "DeferQualityUpdatesPeriodInDays", 4, null),
                    D(HKLM, WU, "ExcludeWUDriversInQualityUpdate", 1, null)
                }
            });
            l.Add(new Def
            {
                Key = "ultimate", Group = "system", Name = "Plan de energía «Máximo rendimiento»",
                Desc = "Activa el plan de Windows que elimina los ahorros de energía de microsegundos del procesador y los discos. Pensado para equipos de sobremesa; en portátiles gasta batería. Al desactivarlo vuelve el plan que tenías.",
                Detect = () => { string g = Settings.Get("ajustes.maxrend.guid", ""); return g.Length > 0 && ActiveScheme() == g; },
                Custom = on =>
                {
                    if (on)
                    {
                        string prev = ActiveScheme();
                        string o;
                        Proc.Run(Sys("powercfg.exe"), "-duplicatescheme " + UltimateTemplate, out o);
                        var m = Regex.Match(o ?? "", @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                        if (!m.Success) throw new Exception("Windows no creó el plan: " + o);
                        Cmd("powercfg.exe", "-setactive " + m.Value);
                        Settings.Put("ajustes.maxrend.guid", m.Value);
                        Settings.Put("ajustes.maxrend.anterior", string.IsNullOrEmpty(prev) ? Balanced : prev);
                    }
                    else
                    {
                        string g = Settings.Get("ajustes.maxrend.guid", "");
                        Cmd("powercfg.exe", "-setactive " + Settings.Get("ajustes.maxrend.anterior", Balanced));
                        if (g.Length > 0) { string o; Proc.Run(Sys("powercfg.exe"), "-delete " + g, out o); }
                        Settings.Put("ajustes.maxrend.guid", "");
                    }
                }
            });
            AddMore(l);
            AddExtra(l);
            defs = l;
            return l;
        }

        // ---- Utilidades ----

        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        static void Cmd(string exe, string args, int timeout = 60000)
        {
            string o;
            int code = Proc.Run(Sys(exe), args, out o, timeout);
            Log.Write("Ajustes: " + exe + " " + args + " → código " + code);
            if (code != 0) throw new Exception(exe + " devolvió el código " + code + ". " + (o ?? "").Trim());
        }

        static string ActiveScheme()
        {
            string o;
            Proc.Run(Sys("powercfg.exe"), "/getactivescheme", out o);
            var m = Regex.Match(o ?? "", @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value.ToLowerInvariant() : "";
        }

        static string HiberSize()
        {
            try
            {
                var f = new FileInfo(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "hiberfil.sys"));
                if (f.Exists && f.Length > 0) return " (ahora ocupa " + Fmt.Size(f.Length) + ")";
            }
            catch { }
            return "";
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SystemParametersInfo(uint action, uint param, int[] vparam, uint winIni);

        /// <summary>Aplica en el momento los valores del ratón que hay en el registro.</summary>
        static void ApplyMouse()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
                {
                    Func<string, int> g = n => { int v; return int.TryParse(Convert.ToString(k.GetValue(n, "0")), out v) ? v : 0; };
                    SystemParametersInfo(0x0004 /* SPI_SETMOUSE */, 0, new[] { g("MouseThreshold1"), g("MouseThreshold2"), g("MouseSpeed") }, 0x02 /* SPIF_SENDCHANGE */);
                }
            }
            catch { }
        }

        static bool NeedsAdmin(Def d) { return d.AdminCustom || d.Ops.Any(o => o.Root != Registry.CurrentUser); }

        static object Read(RegOp op)
        {
            using (var k = op.Root.OpenSubKey(op.Path)) return k == null ? null : k.GetValue(op.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        static bool Same(object cur, object want)
        {
            if (cur == null || want == null) return cur == null && want == null;
            var cb = cur as byte[]; var wb = want as byte[];
            if (cb != null || wb != null) return cb != null && wb != null && cb.SequenceEqual(wb);
            return Convert.ToString(cur) == Convert.ToString(want);
        }

        static void Write(RegOp op, object value, RegistryValueKind kind)
        {
            if (value == null)
            {
                using (var k = op.Root.OpenSubKey(op.Path, true)) if (k != null) k.DeleteValue(op.Name, false);
                return;
            }
            using (var k = op.Root.CreateSubKey(op.Path)) k.SetValue(op.Name, value, kind);
        }

        // ---- Copia de los valores originales en ajustes.ini ----

        static string OrigKey(Def d) { return "ajustes.orig." + d.Key; }

        static void SaveOriginals(Def d)
        {
            if (Settings.Has(OrigKey(d))) return; // se guarda solo la primera vez: el estado previo a la app
            var parts = new List<string>();
            foreach (var op in d.Ops)
            {
                object v = null; RegistryValueKind kind = op.Kind;
                using (var k = op.Root.OpenSubKey(op.Path))
                    if (k != null && (v = k.GetValue(op.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)) != null) kind = k.GetValueKind(op.Name);
                byte[] raw = v as byte[] ?? (v == null ? null : Encoding.UTF8.GetBytes(Convert.ToString(v)));
                parts.Add(v == null ? "-" : (int)kind + ":" + Convert.ToBase64String(raw));
            }
            Settings.PutList(OrigKey(d), parts);
        }

        static bool RestoreOriginals(Def d)
        {
            if (!Settings.Has(OrigKey(d))) return false;
            var parts = Settings.GetList(OrigKey(d));
            // «edgedebloat» tenía 16 valores; los 3 de telemetría (posiciones 0, 3 y 11) pasaron a la fila
            // tele.edge de Telemetría. Las copias guardadas antes se adaptan quitando esas posiciones.
            if (d.Key == "edgedebloat" && parts.Count == 16 && d.Ops.Count == 13)
                parts = parts.Where((p, i) => i != 0 && i != 3 && i != 11).ToList();
            if (parts.Count != d.Ops.Count) return false;
            for (int i = 0; i < parts.Count; i++)
            {
                var op = d.Ops[i];
                if (parts[i] == "-") { Write(op, null, op.Kind); continue; }
                int c = parts[i].IndexOf(':');
                var kind = (RegistryValueKind)int.Parse(parts[i].Substring(0, c));
                byte[] raw = Convert.FromBase64String(parts[i].Substring(c + 1));
                if (kind == RegistryValueKind.Binary) { Write(op, raw, kind); continue; }
                string s = Encoding.UTF8.GetString(raw);
                object val = kind == RegistryValueKind.DWord ? (object)int.Parse(s)        // GetValue devuelve los DWORD como int con signo
                           : kind == RegistryValueKind.QWord ? (object)long.Parse(s) : s;
                Write(op, val, kind);
            }
            Settings.Put(OrigKey(d), null);
            return true;
        }

        // ---- API para la interfaz ----

        static bool? DetectState(Def d)
        {
            try
            {
                if (d.Detect != null) return d.Detect();
                if (d.Ops.Count == 0) return null;   // acciones sin estado que leer (limpiezas)
                return d.Ops.All(op => Same(Read(op), op.On));
            }
            catch { return null; }
        }

        public static List<TweakGroup> Scan()
        {
            bool admin = Proc.IsAdmin;
            ImportFromLog();
            var res = new List<TweakGroup>();
            int total = Defs().Count, done = 0;
            foreach (var g in Groups)
            {
                var items = new List<TweakItem>();
                foreach (var d in Defs().Where(x => x.Group == g))
                {
                    var st = DetectState(d);
                    Work.Step(++done, total);
                    string[] tx;
                    if (!StateTexts.TryGetValue(d.Key, out tx)) tx = new[] { "el ajuste está aplicado", "el ajuste no está aplicado" };
                    var it = new TweakItem
                    {
                        Key = d.Key, Name = d.Name, Description = d.Desc, Known = st.HasValue, OnText = tx[0], OffText = tx[1],
                        IsAction = d.Run != null, ActionLabel = d.ActionLabel ?? "Quitar para siempre", OnBadge = d.OnBadge, OffBadge = d.OffBadge
                    };
                    it.IsOn = st == true;
                    if (it.IsAction) it.Origin = ""; else FillOrigin(it);
                    if (it.IsAction && st == true) it.CanToggle = false;   // ya está quitado: nada que hacer
                    if (NeedsAdmin(d) && !admin) { it.CanToggle = false; it.Note = "Requiere abrir la app como administrador."; }
                    else if (st == null && d.Run == null) { it.Note = d.UnknownNote ?? "No se pudo leer el estado actual."; it.CanToggle = false; }
                    else if (!string.IsNullOrEmpty(d.Note)) it.Note = d.Note;
                    else if (d.Explorer) it.Note = "";
                    items.Add(it);
                }
                res.Add(new TweakGroup { Name = GroupText[g][0], Description = GroupText[g][1], Items = items });
            }
            return res;
        }

        public static bool NeedsExplorerRestart(string key) { var d = FindDef(key); return d != null && d.Explorer; }

        /// <summary>Aplica (on) o revierte (off) un ajuste. Devuelve el estado real tras el cambio.</summary>
        public static bool Apply(string key, bool on)
        {
            var d = FindDef(key);
            if (d.Custom != null) d.Custom(on);
            else if (on)
            {
                SaveOriginals(d);
                foreach (var op in d.Ops) Write(op, op.On, op.Kind);
            }
            else
            {
                // Vuelve al valor que había antes de la app; si ya estaba aplicado de antes, a los valores de Windows
                if (!RestoreOriginals(d) || DetectState(d) == true)
                    foreach (var op in d.Ops) Write(op, op.Off, op.Kind);
            }
            if (d.Extra != null) d.Extra(on);
            foreach (var s in d.StopServices)
            {
                if (!on) continue;
                try { using (var sc = new ServiceController(s)) if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } }
                catch (Exception ex) { Log.Write("Ajustes: no se pudo detener " + s + ": " + ex.Message); }
            }
            if (!on) foreach (var s in d.StopServices) { try { using (var sc = new ServiceController(s)) if (sc.Status == ServiceControllerStatus.Stopped) sc.Start(); } catch { } }
            if (d.After != null) d.After();
            bool now = DetectState(d) == true;
            if (!guarding && d.Ops.Count > 0) try { Optim.ReleaseOverlaps(d.Ops.Select(OpValue)); } catch (Exception ex) { Log.Write("Ajustes: no se pudo soltar Optimizaciones: " + ex.Message); }
            if (now == on) { Record(key, on); MarkKept(key, on); }   // el vigilante lo mantiene (telemetría y ajustes)
            Log.Write("Ajustes: «" + d.Name + "» " + (on ? "aplicado" : "revertido") + " (estado: " + (now ? "activado" : "desactivado") + ")");
            return now;
        }

        /// <summary>Ejecuta una acción permanente. Devuelve el resultado para mostrarlo.</summary>
        public static string RunAction(string key, out bool done)
        {
            var d = Defs().First(x => x.Key == key);
            Log.Write("Ajustes: acción permanente «" + d.Name + "» iniciada");
            string r = d.Run();
            var st = DetectState(d);
            done = st != false;
            Log.Write("Ajustes: acción permanente «" + d.Name + "»: " + r);
            if (st == true) Record(key, true);
            return r;
        }

        public static string ConfirmText(string key) { var d = Defs().First(x => x.Key == key); return d.Name + "\n\n" + d.Desc; }

        // ---- Punto de restauración y Explorador ----

        /// <summary>Crea un punto de restauración (Windows ignora la petición si ya se creó uno en las últimas 24 h).</summary>
        public static string CreateRestorePoint()
        {
            try
            {
                using (var cls = new ManagementClass(@"\\.\root\default", "SystemRestore", null))
                {
                    var inp = cls.GetMethodParameters("CreateRestorePoint");
                    inp["Description"] = "Afinador PC - antes de cambiar ajustes de Windows";
                    inp["RestorePointType"] = 12;  // MODIFY_SETTINGS
                    inp["EventType"] = 100;        // BEGIN_SYSTEM_CHANGE
                    var outp = cls.InvokeMethod("CreateRestorePoint", inp, null);
                    uint r = Convert.ToUInt32(outp["ReturnValue"]);
                    Log.Write("Ajustes: punto de restauración, código " + r);
                    return r == 0 ? null : "No se pudo crear el punto de restauración (código " + r + "; ¿está desactivada la Protección del sistema?).";
                }
            }
            catch (Exception ex) { return "No se pudo crear el punto de restauración: " + ex.Message; }
        }

        /// <summary>Reinicia el Explorador. Windows lo vuelve a abrir solo, con los permisos del usuario.</summary>
        public static void RestartExplorer()
        {
            foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); p.WaitForExit(5000); } catch { } finally { p.Dispose(); } }
            for (int i = 0; i < 20 && !Proc.IsRunning("explorer"); i++) System.Threading.Thread.Sleep(250);
            if (!Proc.IsRunning("explorer")) Process.Start(Path.Combine(UserDirs.Get(Environment.SpecialFolder.Windows), "explorer.exe"));
        }
    }
}
