using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Información del equipo para la página de Inicio: especificaciones (se leen una vez con WMI)
    /// y tiempo encendido.
    /// </summary>
    static class SystemInfo
    {
        // ---------- Tiempo encendido ----------

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        public static TimeSpan Uptime() { return TimeSpan.FromMilliseconds(GetTickCount64()); }

        public static string UptimeText()
        {
            var u = Uptime();
            if (u.TotalDays >= 1) return (int)u.TotalDays + (u.Days == 1 ? " día " : " días ") + u.Hours + " h";
            if (u.TotalHours >= 1) return u.Hours + " h " + u.Minutes + " min";
            return u.Minutes + " min";
        }

        // ---------- Especificaciones ----------

        public class Spec
        {
            public string Label { get; set; }
            public string Value { get; set; }
            public string Sub { get; set; }
            public System.Windows.Visibility SubVis { get { return string.IsNullOrEmpty(Sub) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible; } }
        }

        static IEnumerable<ManagementObject> Query(string wql, string scope = null)
        {
            var list = new List<ManagementObject>();
            try
            {
                using (var s = scope == null ? new ManagementObjectSearcher(wql) : new ManagementObjectSearcher(scope, wql))
                    foreach (ManagementObject o in s.Get()) list.Add(o);
            }
            catch (Exception ex) { Log.Write("Información del equipo (" + wql + "): " + ex.Message); }
            return list;
        }

        static string S(ManagementObject o, string prop)
        {
            try { var v = o[prop]; return v == null ? "" : Convert.ToString(v).Trim(); } catch { return ""; }
        }

        static long L(ManagementObject o, string prop)
        {
            try { var v = o[prop]; return v == null ? 0 : Convert.ToInt64(v); } catch { return 0; }
        }

        /// <summary>Nombre y versión de Windows tal como los muestra Configuración (p. ej. «Windows 11 Pro · 25H2 · compilación 26300»).</summary>
        public static string WindowsText()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = Convert.ToString(k.GetValue("ProductName"));
                    string disp = Convert.ToString(k.GetValue("DisplayVersion"));
                    string build = Convert.ToString(k.GetValue("CurrentBuildNumber"));
                    int b; int.TryParse(build, out b);
                    if (b >= 22000) name = name.Replace("Windows 10", "Windows 11"); // el registro sigue diciendo «Windows 10»
                    return name + (disp != "" ? " · " + disp : "") + " · compilación " + build + (k.GetValue("UBR") != null ? "." + k.GetValue("UBR") : "");
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }

        public static List<Spec> Specs()
        {
            var r = new List<Spec>();

            foreach (var o in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
                using (o) r.Add(new Spec
                {
                    Label = "Procesador",
                    Value = S(o, "Name"),
                    Sub = L(o, "NumberOfCores") + " núcleos · " + L(o, "NumberOfLogicalProcessors") + " hilos · " + (L(o, "MaxClockSpeed") / 1000.0).ToString("0.0#", Fmt.Es) + " GHz base"
                });

            var gpus = new List<string>();
            foreach (var o in Query("SELECT Name, AdapterRAM, DriverVersion, PNPDeviceID FROM Win32_VideoController"))
                using (o)
                {
                    string pnp = S(o, "PNPDeviceID");
                    if (pnp.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) || pnp.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase)) continue; // adaptadores virtuales
                    gpus.Add(S(o, "Name"));
                    r.Add(new Spec { Label = "Gráfica", Value = S(o, "Name"), Sub = VideoMemory(o) + "Controlador " + S(o, "DriverVersion") });
                }

            long total = 0; var mods = new List<string>(); int speed = 0; string kind = "";
            foreach (var o in Query("SELECT Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, Manufacturer FROM Win32_PhysicalMemory"))
                using (o)
                {
                    long c = L(o, "Capacity"); total += c;
                    mods.Add((c / (1024L * 1024 * 1024)) + " GB");
                    int sp = (int)Math.Max(L(o, "ConfiguredClockSpeed"), 0);
                    if (sp == 0) sp = (int)L(o, "Speed");
                    speed = Math.Max(speed, sp);
                    long t = L(o, "SMBIOSMemoryType");
                    kind = t == 34 ? "DDR5" : t == 26 ? "DDR4" : t == 24 ? "DDR3" : kind;
                }
            if (total > 0)
                r.Add(new Spec
                {
                    Label = "Memoria",
                    Value = (total / (1024L * 1024 * 1024)) + " GB" + (kind != "" ? " " + kind : "") + (speed > 0 ? " a " + speed + " MT/s" : ""),
                    Sub = mods.Count + (mods.Count == 1 ? " módulo: " : " módulos: ") + string.Join(" + ", mods)
                });

            foreach (var o in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                using (o) r.Add(new Spec { Label = "Placa base", Value = (S(o, "Manufacturer") + " " + S(o, "Product")).Trim() });

            foreach (var o in Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
                using (o)
                {
                    string date = "";
                    try { date = ManagementDateTimeConverter.ToDateTime(S(o, "ReleaseDate")).ToString("d 'de' MMMM 'de' yyyy", Fmt.Es); } catch { }
                    r.Add(new Spec { Label = "BIOS", Value = "Versión " + S(o, "SMBIOSBIOSVersion"), Sub = date == "" ? null : "Publicada el " + date });
                }

            foreach (var o in Query("SELECT FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
                using (o)
                {
                    long mt = L(o, "MediaType"), bt = L(o, "BusType");
                    string type = mt == 4 ? (bt == 17 ? "SSD NVMe" : "SSD") : mt == 3 ? "Disco duro" : bt == 7 ? "USB" : "Disco";
                    r.Add(new Spec { Label = "Disco", Value = S(o, "FriendlyName"), Sub = type + " · " + Fmt.Size(L(o, "Size")) });
                }

            foreach (var s in System.Windows.Forms.Screen.AllScreens)
                r.Add(new Spec { Label = "Pantalla", Value = s.Bounds.Width + " × " + s.Bounds.Height + (s.Primary ? " (principal)" : ""), Sub = s.DeviceName.Replace(@"\\.\", "") });

            return r;
        }

        static string VideoMemory(ManagementObject o)
        {
            // AdapterRAM es de 32 bits (máximo 4 GB): para la VRAM real se usa el registro del controlador
            long ram = 0;
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                    foreach (var n in cls.GetSubKeyNames())
                    {
                        if (n.Length != 4) continue;
                        using (var k = cls.OpenSubKey(n))
                        {
                            if (k == null || !string.Equals(Convert.ToString(k.GetValue("DriverDesc")), S(o, "Name"), StringComparison.OrdinalIgnoreCase)) continue;
                            var q = k.GetValue("HardwareInformation.qwMemorySize");
                            if (q is long) ram = (long)q;
                            else if (q is byte[] && ((byte[])q).Length >= 8) ram = BitConverter.ToInt64((byte[])q, 0);
                        }
                    }
            }
            catch { }
            if (ram <= 0) ram = L(o, "AdapterRAM");
            return ram > 0 ? Fmt.Size(ram) + " de memoria · " : "";
        }
    }
}
