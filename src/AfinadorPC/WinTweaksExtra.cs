using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Ajustes de Windows que no son un simple valor de registro: bcdedit, adaptadores de red, grupos del
    /// firewall, tareas programadas de Adobe y componentes opcionales de Windows (acciones sin vuelta atrás).
    /// Los Detect son rápidos (el vigilante los llama cada ~10 min) y devuelven null si no se puede saber.
    /// </summary>
    static partial class WinTweaks
    {
        const string NicClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        const string FwDiscovery = "@FirewallAPI.dll,-32752", FwFileShare = "@FirewallAPI.dll,-28502";

        static void AddExtra(List<Def> l)
        {
            // ---------- Rendimiento ----------
            l.Add(new Def
            {
                Key = "dynamictick", Group = "perf", Name = "Desactivar el temporizador dinámico",
                Desc = "Windows deja de «dormir» el reloj del sistema entre tics (bcdedit disabledynamictick). Menos latencia y tirones en juegos y audio, a cambio de algo más de consumo, sobre todo en portátiles.",
                Note = "Hay que reiniciar para que se note el cambio.",
                UnknownNote = "Windows no dejó leer la configuración de arranque (bcdedit): puede que este equipo no use un arranque estándar.",
                AdminCustom = true,
                Detect = DetectDynamicTick,
                Custom = on => Cmd("bcdedit.exe", on ? "/set disabledynamictick yes" : "/deletevalue disabledynamictick")
            });
            T("dynamictick", "el temporizador dinámico está desactivado (tras reiniciar)", "el temporizador dinámico de Windows está activo");
            l.Add(new Def
            {
                Key = "nicpower", Group = "perf", Name = "No apagar los adaptadores de red para ahorrar energía",
                Desc = "Desmarca «Permitir que el equipo apague este dispositivo para ahorrar energía» en las tarjetas de red físicas (cable y Wi-Fi). Evita cortes y latencia al despertar la conexión; gasta algo más de batería en portátiles.",
                Note = "Se nota al reiniciar el equipo o al desactivar y activar el adaptador de red.",
                UnknownNote = "No se encontró ninguna tarjeta de red física (cable o Wi-Fi) en este equipo.",
                AdminCustom = true,
                Detect = DetectNicPower,
                Custom = SetNicPower
            });
            T("nicpower", "las tarjetas de red físicas no se apagan para ahorrar energía", "Windows puede apagar las tarjetas de red para ahorrar energía");

            // ---------- Privacidad (riesgo alto) ----------
            l.Add(new Def
            {
                Key = "netdiscovery", Group = "privacy", Name = "Bloquear la detección de redes y compartir archivos e impresoras",
                Desc = "Aviso (riesgo alto): desactiva en el firewall las reglas de «Detección de redes» y «Compartir archivos e impresoras». Dejarás de ver otros equipos, impresoras de red, NAS y carpetas compartidas, y algunos envíos a TV o Chromecast pueden fallar. Tampoco otros equipos verán el tuyo. Úsalo solo si no compartes nada en tu red local. Al revertir se reactivan en las redes privadas y de dominio, que es como viene Windows.",
                UnknownNote = "No hay reglas de firewall de detección de redes ni de compartir archivos en este equipo.",
                AdminCustom = true,
                Detect = DetectNetDiscovery,
                Custom = SetNetDiscovery
            });
            T("netdiscovery", "el firewall bloquea la detección de redes y compartir archivos", "la detección de redes y compartir archivos están permitidos en el firewall");

            // ---------- Sistema ----------
            l.Add(new Def
            {
                Key = "adobeupdate", Group = "system", Name = "Desactivar las tareas de actualización de Adobe",
                Desc = "Deshabilita las tareas programadas de Adobe que buscan actualizaciones (por ejemplo «Adobe Acrobat Update Task»). Acrobat no se actualizará solo: actualízalo a mano de vez en cuando (Ayuda > Buscar actualizaciones).",
                UnknownNote = "No aplica: no hay tareas de actualización de Adobe en este equipo.",
                AdminCustom = true,
                Detect = DetectAdobeTasks,
                Custom = on => SetAdobeTasks(!on)
            });
            T("adobeupdate", "las tareas de actualización de Adobe están deshabilitadas", "las tareas de actualización de Adobe están activas");

            // ---------- Componentes opcionales (acciones permanentes) ----------
            // El estado se lee comprobando un archivo o clave que desaparece al quitarlo (DISM es lento para un Detect). Sin indicador fiable, sin Detect.
            const string OptPath = "Configuración > Sistema > Características opcionales";
            AddCapAction(l, "rm-stepsrec", "Quitar la Grabación de acciones del usuario",
                "Quita el componente «Grabación de acciones del usuario» (psr.exe), que hace capturas paso a paso de lo que haces. Se puede volver a instalar desde " + OptPath + ".",
                "App.StepsRecorder*", false, () => !File.Exists(Path.Combine(AppPaths.Windows, @"System32\psr.exe")));
            AddCapAction(l, "rm-mathpanel", "Quitar el Panel de entrada matemática",
                "Quita el componente «Reconocimiento matemático» (Panel de entrada matemática). Se puede volver a instalar desde " + OptPath + ".",
                "MathRecognizer*", false, () => !File.Exists(Path.Combine(Environment.GetEnvironmentVariable("CommonProgramFiles") ?? "", @"microsoft shared\ink\mip.exe")));
            AddCapAction(l, "rm-printpdf", "Quitar Microsoft Print to PDF",
                "Quita la característica «Microsoft Print to PDF». Aviso: ya no podrás «imprimir» a PDF desde ningún programa con esa impresora virtual (otros programas con su propio «Guardar como PDF» siguen funcionando). Se vuelve a activar desde «Activar o desactivar las características de Windows».",
                "Printing-PrintToPDFServices-Features", true, () => { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers\Microsoft Print to PDF")) return k == null; });
            AddCapAction(l, "rm-hello-face", "Quitar el reconocimiento facial de Windows Hello",
                "Quita los componentes de reconocimiento facial de Windows Hello. Aviso: dejará de funcionar el desbloqueo con la cara; el PIN y la huella no se tocan. Se puede volver a instalar desde " + OptPath + ".",
                "Hello.Face*", false, null);
            AddCapAction(l, "rm-ie", "Quitar Internet Explorer",
                "Quita el componente opcional de Internet Explorer (iexplore.exe y el modo IE heredado fuera de Edge). Solo se quita si está instalado. Se puede volver a instalar desde " + OptPath + ".",
                "Browser.InternetExplorer*", false, null);
        }

        // ---------- Temporizador dinámico ----------

        static bool? DetectDynamicTick()
        {
            string o;
            int code = Proc.Run(Sys("bcdedit.exe"), "/enum {current}", out o, 5000);
            o = o ?? "";
            // Sin admin bcdedit no puede leer el almacén; «osdevice» sale siempre en una entrada de arranque (el nombre de la clave no se traduce)
            if (code != 0 || o.IndexOf("osdevice", StringComparison.OrdinalIgnoreCase) < 0) return null;
            var m = Regex.Match(o, @"^\s*disabledynamictick\s+(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            if (!m.Success) return false;
            string v = m.Groups[1].Value.ToLowerInvariant();
            return v == "yes" || v == "sí" || v == "si" || v == "true" || v == "1" || v == "on";
        }

        // ---------- Adaptadores de red ----------

        /// <summary>Tarjetas físicas: la instancia del dispositivo viene del bus PCI o USB (las virtuales, WAN, VPN y Hyper-V son ROOT\ o SWD\).</summary>
        static List<string> PhysicalNics(RegistryKey cls)
        {
            var res = new List<string>();
            foreach (var n in cls.GetSubKeyNames())
            {
                if (!Regex.IsMatch(n, @"^\d{4}$")) continue;
                try
                {
                    using (var k = cls.OpenSubKey(n))
                    {
                        string inst = Convert.ToString(k.GetValue("DeviceInstanceID", "")), desc = Convert.ToString(k.GetValue("DriverDesc", ""));
                        bool bus = inst.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) || inst.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase);
                        if (bus && !Regex.IsMatch(desc, "Bluetooth|WAN Miniport|Hyper-V|Virtual|VPN|TAP-|Wintun|Tunnel", RegexOptions.IgnoreCase)) res.Add(n);
                    }
                }
                catch { }
            }
            return res;
        }

        static bool? DetectNicPower()
        {
            using (var cls = Registry.LocalMachine.OpenSubKey(NicClass))
            {
                if (cls == null) return null;
                var nics = PhysicalNics(cls);
                if (nics.Count == 0) return null;
                foreach (var n in nics)
                    using (var k = cls.OpenSubKey(n))
                    {
                        object v = k.GetValue("PnPCapabilities", null);
                        if (!(v is int) || (int)v != 24) return false;
                    }
                return true;
            }
        }

        /// <summary>Identificador estable del adaptador (NetCfgInstanceId; si falta, el nombre de la subclave).</summary>
        static string NicId(RegistryKey k, string sub) { return Convert.ToString(k.GetValue("NetCfgInstanceId", sub)); }

        const string NicOrigKey = "ajustes.orig.nicpower";

        static void SetNicPower(bool on)
        {
            int fail = 0;
            using (var cls = Registry.LocalMachine.OpenSubKey(NicClass))
            {
                if (cls == null) throw new Exception("No se encontró la clase de adaptadores de red.");
                var nics = PhysicalNics(cls);
                // Original de cada adaptador: «id=-» (no tenía el valor) o «id=número». Se guarda solo la primera vez.
                var saved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool hasSaved = Settings.Has(NicOrigKey);
                if (hasSaved)
                    foreach (var e in Settings.GetList(NicOrigKey)) { int i = e.LastIndexOf('='); if (i > 0) saved[e.Substring(0, i)] = e.Substring(i + 1); }
                else if (on)
                {
                    var l = new List<string>();
                    foreach (var n in nics)
                        using (var k = cls.OpenSubKey(n))
                        {
                            object v = k.GetValue("PnPCapabilities", null);
                            l.Add(NicId(k, n) + "=" + (v is int ? ((int)v).ToString() : "-"));
                        }
                    Settings.PutList(NicOrigKey, l);
                }
                foreach (var n in nics)
                {
                    try
                    {
                        using (var k = cls.OpenSubKey(n, true))
                        {
                            if (on) k.SetValue("PnPCapabilities", 24, RegistryValueKind.DWord);
                            else
                            {
                                string orig; int num;
                                if (saved.TryGetValue(NicId(k, n), out orig) && int.TryParse(orig, out num)) k.SetValue("PnPCapabilities", num, RegistryValueKind.DWord);
                                else k.DeleteValue("PnPCapabilities", false);   // no existía (o no hay copia): como viene Windows
                            }
                        }
                    }
                    catch (Exception ex) { fail++; Log.Write("Ajustes: adaptador " + n + ": " + ex.Message); }
                }
            }
            if (!on && fail == 0) Settings.Put(NicOrigKey, null);
            if (fail > 0) throw new Exception("No se pudo cambiar " + fail + " adaptador(es) de red.");
        }

        // ---------- Firewall: detección de redes y compartir archivos ----------

        static dynamic FwPolicy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")); }

        static bool? DetectNetDiscovery()
        {
            dynamic fw = FwPolicy();
            int total = 0;
            foreach (dynamic r in fw.Rules)
            {
                string g = r.Grouping;
                if (g != FwDiscovery && g != FwFileShare) continue;
                total++;
                if ((bool)r.Enabled) return false;
            }
            return total == 0 ? (bool?)null : true;
        }

        const string FwOrigKey = "ajustes.orig.netdiscovery";

        /// <summary>Reglas de los dos grupos con una clave estable: el nombre se repite entre reglas, así que cuenta el resto de sus datos.</summary>
        static List<KeyValuePair<string, dynamic>> FwRules()
        {
            var res = new List<KeyValuePair<string, dynamic>>();
            var seen = new Dictionary<string, int>();
            foreach (dynamic r in FwPolicy().Rules)
            {
                string g = r.Grouping;
                if (g != FwDiscovery && g != FwFileShare) continue;
                string id = string.Join("/", new object[] { g, r.Name, r.Profiles, r.Protocol, r.Direction, r.LocalPorts, r.RemotePorts, r.RemoteAddresses, r.ApplicationName, r.ServiceName });
                int n;
                seen.TryGetValue(id, out n);
                seen[id] = n + 1;
                res.Add(new KeyValuePair<string, dynamic>(Convert.ToBase64String(Encoding.UTF8.GetBytes(id + "#" + n)), r));
            }
            return res;
        }

        /// <summary>Apaga o enciende las reglas una a una. EnableRuleGroup no sirve: al encender solo unos perfiles, divide
        /// las reglas que comparten varios y deja reglas nuevas. Al bloquear se guarda cuáles estaban activas y al revertir
        /// se activan solo esas.</summary>
        static void SetNetDiscovery(bool on)
        {
            var rules = FwRules();
            List<KeyValuePair<string, dynamic>> targets;
            if (on)
            {
                targets = rules.Where(r => (bool)r.Value.Enabled).ToList();
                if (!Settings.Has(FwOrigKey) && targets.Count > 0) Settings.PutList(FwOrigKey, targets.Select(r => r.Key));
            }
            else
            {
                var was = new HashSet<string>(Settings.GetList(FwOrigKey));
                targets = rules.Where(r => was.Contains(r.Key)).ToList();
                if (was.Count > targets.Count) Log.Write("Ajustes: " + (was.Count - targets.Count) + " reglas del firewall que estaban activas ya no existen.");
                // Sin copia (lo bloqueó otro programa o una versión anterior): como viene Windows, detección solo en redes privadas
                if (targets.Count == 0) targets = rules.Where(r => (string)r.Value.Grouping == FwDiscovery && (int)r.Value.Profiles == 2).ToList();
            }
            int fail = 0;
            foreach (var r in targets)
            {
                try { if ((bool)r.Value.Enabled == on) r.Value.Enabled = !on; }
                catch (Exception ex) { fail++; Log.Write("Ajustes: regla del firewall: " + ex.Message); }
            }
            Log.Write("Ajustes: " + (targets.Count - fail) + " reglas del firewall " + (on ? "desactivadas" : "activadas"));
            if (fail > 0) throw new Exception("Windows no dejó cambiar " + fail + " reglas del firewall.");
            if (!on) Settings.Put(FwOrigKey, null);
        }

        // ---------- Tareas de actualización de Adobe ----------

        static dynamic ConnectTaskService()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            svc.Connect();
            return svc;
        }

        /// <summary>Tareas cuya ruta empieza por «\Adobe» y cuyo nombre contiene «Update» (raíz y carpetas «Adobe*»).</summary>
        static List<dynamic> AdobeTasks()
        {
            var res = new List<dynamic>();
            dynamic root = ConnectTaskService().GetFolder("\\");
            Action<dynamic> scan = null;
            scan = f =>
            {
                foreach (dynamic t in f.GetTasks(1))
                {
                    string path = t.Path;
                    if (path.StartsWith("\\Adobe", StringComparison.OrdinalIgnoreCase) && ((string)t.Name).IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0) res.Add(t);
                }
                foreach (dynamic sf in f.GetFolders(0))
                    if (((string)sf.Path).StartsWith("\\Adobe", StringComparison.OrdinalIgnoreCase)) scan(sf);
            };
            scan(root);
            return res;
        }

        static bool? DetectAdobeTasks()
        {
            var ts = AdobeTasks();
            if (ts.Count == 0) return null;
            foreach (dynamic t in ts) if ((bool)t.Enabled) return false;
            return true;
        }

        const string AdobeOrigKey = "ajustes.orig.tareas.adobeupdate";

        /// <summary>Al deshabilitar guarda qué tareas estaban habilitadas; al revertir habilita solo esas (las que ya estaban deshabilitadas siguen así).</summary>
        static void SetAdobeTasks(bool enabled)
        {
            var tasks = AdobeTasks();
            if (!enabled && !Settings.Has(AdobeOrigKey))
                Settings.PutList(AdobeOrigKey, tasks.Where(t => (bool)t.Enabled).Select(t => (string)t.Path));
            HashSet<string> was = null;
            if (enabled && Settings.Has(AdobeOrigKey)) was = new HashSet<string>(Settings.GetList(AdobeOrigKey), StringComparer.OrdinalIgnoreCase);
            foreach (dynamic t in tasks)
            {
                if (!enabled || was == null || was.Contains((string)t.Path)) t.Enabled = enabled;
            }
            if (enabled) Settings.Put(AdobeOrigKey, null);
        }

        // ---------- Componentes opcionales de Windows ----------

        /// <summary>Acción «quitar»: comprueba primero si el componente está instalado y, si no, lo dice sin hacer nada.
        /// «removed» (true = ya quitado) es opcional: sin un indicador fiable, la fila no muestra estado.</summary>
        static void AddCapAction(List<Def> l, string key, string name, string desc, string pattern, bool feature, Func<bool?> removed)
        {
            var d = new Def
            {
                Key = key, Group = "actions", Name = name, Desc = desc,
                AdminCustom = true,
                Run = () => RemoveOptional(pattern, feature)
            };
            if (removed != null)
            {
                d.Detect = removed;
                d.OnBadge = "Quitado"; d.OffBadge = "Instalado";
                T(key, "el componente no está instalado", "el componente está instalado");
            }
            l.Add(d);
        }

        static string RemoveOptional(string pattern, bool feature)
        {
            string script = feature
                ? "$f = Get-WindowsOptionalFeature -Online -FeatureName '" + pattern + "' -ErrorAction SilentlyContinue; " +
                  "if (-not $f -or $f.State -ne 'Enabled') { 'NOINST' } else { Disable-WindowsOptionalFeature -Online -FeatureName '" + pattern + "' -NoRestart -ErrorAction Stop | Out-Null; 'OK' }"
                : "$c = @(Get-WindowsCapability -Online | Where-Object { $_.Name -like '" + pattern + "' -and $_.State -eq 'Installed' }); " +
                  "if ($c.Count -eq 0) { 'NOINST' } else { $c | ForEach-Object { Remove-WindowsCapability -Online -Name $_.Name -ErrorAction Stop | Out-Null }; 'OK' }";
            string o;
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; " + script));
            int code = Proc.Run(PowerShell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, out o, 15 * 60 * 1000);
            Log.Write("Ajustes: componente opcional «" + pattern + "» código " + code + (string.IsNullOrWhiteSpace(o) ? "" : ": " + o.Trim()));
            if (code != 0) throw new Exception("PowerShell devolvió el código " + code + ". " + (o ?? "").Trim());
            if ((o ?? "").Contains("NOINST")) return "No estaba instalado: no había nada que quitar.";
            return "Hecho. Puede que algún cambio se complete al reiniciar el equipo.";
        }
    }
}
