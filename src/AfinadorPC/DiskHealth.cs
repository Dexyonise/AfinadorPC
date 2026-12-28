using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace AfinadorPC
{
    /// <summary>Una unidad (letra) de un disco físico, con sus acciones de mantenimiento.</summary>
    public class VolumeModel : Obs
    {
        public string Letter { get; set; }          // "C"
        public string Label { get; set; }
        public string FileSystem { get; set; }
        public long Size { get; set; }
        public long Free { get; set; }
        public bool IsSsd { get; set; }
        public string Title { get { return Letter + ":" + (string.IsNullOrEmpty(Label) ? "" : "  " + Label); } }
        public string SpaceText { get { return Fmt.Size(Free) + " libres de " + Fmt.Size(Size) + (string.IsNullOrEmpty(FileSystem) ? "" : " · " + FileSystem); } }
        public double UsedPercent { get { return Size > 0 ? 100.0 * (Size - Free) / Size : 0; } }
        public string OptimizeText { get { return IsSsd ? "Optimizar (TRIM)" : "Desfragmentar"; } }

        string _result = "";
        public string Result { get { return _result; } set { if (Set(ref _result, value)) Raise("ResultVis"); } }
        public Visibility ResultVis { get { return string.IsNullOrEmpty(_result) ? Visibility.Collapsed : Visibility.Visible; } }

        bool _failed;
        /// <summary>El último resultado es un error: se muestra en rojo.</summary>
        public bool Failed { get { return _failed; } set { if (Set(ref _failed, value)) Raise("ResultBrush"); } }
        public Brush ResultBrush { get { return _failed ? Theme.Danger : Theme.Green; } }

        bool _needsFix;
        /// <summary>La última comprobación encontró errores que hay que reparar: se muestra el botón REPARAR.</summary>
        public bool NeedsFix { get { return _needsFix; } set { if (Set(ref _needsFix, value)) Raise("FixVis"); } }
        public Visibility FixVis { get { return _needsFix ? Visibility.Visible : Visibility.Collapsed; } }
    }

    /// <summary>Disco físico: salud según Windows (SMART) y contadores de fiabilidad.</summary>
    public class DiskModel : Obs
    {
        public string Name { get; set; }
        public string TypeText { get; set; }        // "SSD NVMe · 1 TB"
        public string HealthText { get; set; }
        public Brush HealthBrush { get; set; }
        public string Details { get; set; }         // temperatura, desgaste, horas…
        public Visibility DetailsVis { get { return string.IsNullOrEmpty(Details) ? Visibility.Collapsed : Visibility.Visible; } }
        public List<VolumeModel> Volumes { get; set; }
    }

    /// <summary>
    /// Estado de los discos y de la batería: salud, comprobación y
    /// optimización. Todo con herramientas de Windows: WMI de
    /// almacenamiento, defrag.exe (TRIM o desfragmentación según el tipo) y chkdsk /scan en línea.
    /// No se miden temperaturas de CPU/GPU: requerirían un controlador de terceros.
    /// </summary>
    static class DiskHealth
    {
        const string StorageNs = @"\\.\root\Microsoft\Windows\Storage";

        static ManagementObjectCollection Query(string ns, string wql)
        {
            return new ManagementObjectSearcher(new ManagementScope(ns), new ObjectQuery(wql)).Get();
        }

        static T Prop<T>(ManagementBaseObject o, string name, T def)
        {
            try { var v = o[name]; return v == null ? def : (T)Convert.ChangeType(v, typeof(T)); }
            catch { return def; }
        }

        public static List<DiskModel> Scan()
        {
            var disks = new List<DiskModel>();
            // Letras por número de disco
            var letters = new Dictionary<string, List<char>>();
            foreach (ManagementObject p in Query(StorageNs, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
            {
                char c = Prop<char>(p, "DriveLetter", '\0');
                if (c == '\0' || c == ' ') continue;
                string dn = Prop<uint>(p, "DiskNumber", 0).ToString();
                if (!letters.ContainsKey(dn)) letters[dn] = new List<char>();
                letters[dn].Add(c);
            }

            foreach (ManagementObject pd in Query(StorageNs, "SELECT * FROM MSFT_PhysicalDisk"))
            {
                string id = Prop<string>(pd, "DeviceId", "");
                ushort media = Prop<ushort>(pd, "MediaType", 0);    // 3 HDD, 4 SSD
                ushort bus = Prop<ushort>(pd, "BusType", 0);        // 17 NVMe, 7 USB
                ushort health = Prop<ushort>(pd, "HealthStatus", 5); // 0 correcto, 1 aviso, 2 mal
                ulong size = Prop<ulong>(pd, "Size", 0);
                bool ssd = media == 4 || bus == 17;

                var d = new DiskModel
                {
                    Name = Prop<string>(pd, "FriendlyName", "Disco " + id).Trim(),
                    TypeText = (ssd ? "SSD" : media == 3 ? "Disco duro (HDD)" : "Disco") + (bus == 17 ? " NVMe" : bus == 7 ? " USB" : bus == 11 ? " SATA" : "") + " · " + Fmt.Size((long)size)
                };
                switch (health)
                {
                    case 0: d.HealthText = "Salud: correcta"; d.HealthBrush = Theme.Green; break;
                    case 1: d.HealthText = "Salud: aviso · haz copia de tus datos"; d.HealthBrush = Theme.Warn; break;
                    case 2: d.HealthText = "Salud: mala · copia tus datos cuanto antes"; d.HealthBrush = Theme.Danger; break;
                    default: d.HealthText = "Salud: desconocida"; d.HealthBrush = Theme.Muted; break;
                }
                d.Details = Reliability(pd);

                var vols = new List<VolumeModel>();
                List<char> ls;
                if (letters.TryGetValue(id, out ls))
                    foreach (char c in ls.OrderBy(x => x))
                    {
                        try
                        {
                            var di = new DriveInfo(c.ToString());
                            if (!di.IsReady) continue;
                            vols.Add(new VolumeModel { Letter = c.ToString(), Label = di.VolumeLabel, FileSystem = di.DriveFormat, Size = di.TotalSize, Free = di.TotalFreeSpace, IsSsd = ssd });
                        }
                        catch { }
                    }
                d.Volumes = vols;
                if (vols.Count == 0) d.Details = (string.IsNullOrEmpty(d.Details) ? "" : d.Details + "\n") + "Sin unidades con letra: no hay nada que optimizar ni comprobar desde aquí.";
                disks.Add(d);
            }
            return disks.OrderBy(x => x.Volumes.Count == 0 ? "~" : x.Volumes[0].Letter).ToList();
        }

        /// <summary>Contadores SMART que Windows expone (necesitan administrador; si no, se omiten).</summary>
        static string Reliability(ManagementObject pd)
        {
            try
            {
                foreach (ManagementObject rc in pd.GetRelated("MSFT_StorageReliabilityCounter"))
                {
                    var parts = new List<string>();
                    uint temp = Prop<uint>(rc, "Temperature", 0);
                    if (temp > 0) parts.Add("Temperatura " + temp + " °C");
                    uint wear = Prop<uint>(rc, "Wear", 0);
                    if (wear > 0 || Prop<object>(rc, "Wear", null) != null) parts.Add("Desgaste " + wear + " %");
                    uint hours = Prop<uint>(rc, "PowerOnHours", 0);
                    if (hours > 0) parts.Add(Fmt.Num(hours) + " h encendido");
                    ulong rerr = Prop<ulong>(rc, "ReadErrorsUncorrected", 0), werr = Prop<ulong>(rc, "WriteErrorsUncorrected", 0);
                    if (rerr + werr > 0) parts.Add("Errores sin corregir: " + Fmt.Num((long)(rerr + werr)));
                    return string.Join(" · ", parts);
                }
            }
            catch { }
            return Proc.IsAdmin ? "" : "Abre la app como administrador para ver temperatura, desgaste y horas de uso.";
        }

        /// <summary>Salud de la batería: capacidad actual frente a la de fábrica. Null si no hay batería.</summary>
        public static string Battery()
        {
            try
            {
                long design = 0, full = 0, cycles = -1;
                foreach (ManagementObject o in Query(@"\\.\root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData")) design += Prop<long>(o, "DesignedCapacity", 0);
                foreach (ManagementObject o in Query(@"\\.\root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")) full += Prop<long>(o, "FullChargedCapacity", 0);
                try { foreach (ManagementObject o in Query(@"\\.\root\wmi", "SELECT CycleCount FROM BatteryCycleCount")) cycles = Prop<long>(o, "CycleCount", -1); } catch { }
                if (design <= 0 || full <= 0) return null;
                double pct = Math.Min(100, 100.0 * full / design);
                return "Batería: conserva el " + pct.ToString("0") + " % de su capacidad original (" + Fmt.Num(full) + " de " + Fmt.Num(design) + " mWh)" +
                       (cycles > 0 ? " · " + Fmt.Num(cycles) + " ciclos de carga" : "") +
                       (pct < 60 ? ". Conviene cambiarla." : pct < 80 ? ". Desgaste notable." : ".");
            }
            catch { return null; }
        }

        // ---- Acciones (necesitan administrador) ----

        static int RunOem(string exe, string args, out string output, int timeoutMs)
        {
            var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = oem, StandardErrorEncoding = oem
            };
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "Tiempo de espera agotado"; return -1; }
                output = (o + "\n" + err.Result).Trim();
                return p.ExitCode;
            }
        }

        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        /// <summary>defrag /O: TRIM en SSD, desfragmentación en HDD (lo que haría el optimizador de Windows).</summary>
        static string Fail(VolumeModel v, string msg) { v.Failed = true; return msg; }

        public static string Optimize(VolumeModel v)
        {
            v.Failed = false;
            string o;
            var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            int code = Work.RunWithPercent(Sys("defrag.exe"), v.Letter + ": /O /H /U", out o, 4 * 3600 * 1000, oem);
            Log.Write("Optimizar " + v.Letter + ": código " + code + "\n" + o);
            if (code == 0) return (v.IsSsd ? "TRIM completado" : "Desfragmentación completada") + " · " + DateTime.Now.ToString("HH:mm");
            return Fail(v, "No se pudo optimizar (código " + code + "). " + LastLine(o));
        }

        /// <summary>
        /// Comprobación en línea (equivale a chkdsk /scan, sin desmontar la unidad ni reiniciar) mediante
        /// MSFT_Volume.Repair(Scan), la misma API que Repair-Volume. No se lanza chkdsk.exe: en algunos equipos
        /// su ejecución está bloqueada («Acceso denegado» incluso desde cmd o PowerShell).
        /// </summary>
        /// <summary>Llama a MSFT_Volume.Repair con la opción indicada (Scan, SpotFix u OfflineScanAndFix).</summary>
        static uint Repair(VolumeModel v, string option, out uint ret)
        {
            ManagementObject vol = null;
            foreach (ManagementObject o in Query(StorageNs, "SELECT * FROM MSFT_Volume WHERE DriveLetter = '" + v.Letter + "'")) { vol = o; break; }
            if (vol == null) throw new InvalidOperationException("No se encontró la unidad " + v.Letter + ":.");
            var inp = vol.GetMethodParameters("Repair");
            inp[option] = true;
            var outp = vol.InvokeMethod("Repair", inp, null);
            ret = Prop<uint>(outp, "ReturnValue", 1);
            uint res = Prop<uint>(outp, "Output", 3);
            Log.Write(option + " " + v.Letter + ": ReturnValue " + ret + ", resultado " + res);
            return res;
        }

        /// <summary>La unidad de Windows no se puede desmontar en caliente: se repara al arrancar.</summary>
        public static bool IsSystem(VolumeModel v)
        {
            return string.Equals(Path.GetPathRoot(Environment.SystemDirectory).Substring(0, 1), v.Letter, StringComparison.OrdinalIgnoreCase);
        }

        public static string Check(VolumeModel v)
        {
            v.Failed = false;
            v.NeedsFix = false;
            string now = " · " + DateTime.Now.ToString("HH:mm");
            uint ret, res = Repair(v, "Scan", out ret);
            if (ret == 40001) return Fail(v, "Acceso denegado: abre la app como administrador.");
            if (ret != 0) return Fail(v, "No se pudo comprobar (código " + ret + ").");
            switch (res)
            {
                case 0: case 4: return "Sin errores en el sistema de archivos" + now;
                case 1: case 5: case 16: return "Se encontraron errores y se corrigieron sin reiniciar" + now;
                case 2: return "Se hizo una limpieza menor, sin errores" + now;
                case 3: return Fail(v, Proc.IsAdmin ? "Windows no pudo completar la comprobación (resultado «Failed»). El detalle está en el Visor de eventos, registro Aplicación, origen Chkdsk" + now
                                            : "No se pudo comprobar: abre la app como administrador.");
                case 6: case 7: case 13:
                    // Windows NO los repara solo: hay que pedirlo (botón REPARAR)
                    v.NeedsFix = true;
                    return Fail(v, (IsSystem(v)
                        ? "Hay errores. Al ser la unidad de Windows se reparan al reiniciar: pulsa «Reparar» para programarlo y luego reinicia"
                        : "Hay errores que no se corrigen solos: pulsa «Reparar» (la unidad se desmonta unos segundos; cierra antes lo que tengas abierto en " + v.Letter + ":)") + now);
                case 15: return "Se encontró espacio perdido en el disco (sin pérdida de datos)" + now;
                case 8: case 9: case 10: case 12: return Fail(v, "Windows no pudo terminar la comprobación ahora mismo; vuelve a intentarlo (código " + res + ")" + now);
                default: return Fail(v, "La comprobación terminó con el código " + res + now);
            }
        }

        /// <summary>
        /// Repara los errores encontrados. Unidad de datos: SpotFix en el momento (desmonta unos segundos).
        /// Unidad de Windows: se marca como «sucia» (fsutil dirty set) para que autochk la repare al arrancar.
        /// </summary>
        public static string Fix(VolumeModel v)
        {
            v.Failed = false;
            string now = " · " + DateTime.Now.ToString("HH:mm");
            if (IsSystem(v))
            {
                string o;
                int code = RunOem(Sys("fsutil.exe"), "dirty set " + v.Letter + ":", out o, 60000);
                Log.Write("Reparar " + v.Letter + " (al arrancar): código " + code + " " + o);
                if (code != 0) return Fail(v, "No se pudo programar la reparación (código " + code + "). " + LastLine(o));
                v.NeedsFix = false;
                return "Reparación programada: Windows la hará al reiniciar, antes de cargar el escritorio (puede tardar unos minutos)" + now;
            }
            uint ret, res = Repair(v, "SpotFix", out ret);
            if (ret != 0) return Fail(v, "No se pudo reparar (código " + ret + ").");
            switch (res)
            {
                case 0: case 1: case 2:
                    v.NeedsFix = false;
                    return "Reparado. Pulsa «Comprobar» para confirmarlo" + now;
                case 13: return Fail(v, "La reparación rápida no bastó: hace falta una reparación completa sin conexión (código 13). Haz copia de los datos de " + v.Letter + ":" + now);
                default: return Fail(v, "No se pudo reparar: Windows devolvió el código " + res + ". Si hay programas usando " + v.Letter + ":, ciérralos y repítelo" + now);
            }
        }

        static string LastLine(string o)
        {
            var l = (o ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).LastOrDefault();
            return l ?? "";
        }
    }
}
