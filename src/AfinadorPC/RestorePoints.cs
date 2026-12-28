using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace AfinadorPC
{
    /// <summary>
    /// Puntos de restauración del sistema. Se listan con WMI (root\default:SystemRestore) y se
    /// borran con la API oficial SRRemoveRestorePoint, conservando siempre el más reciente.
    /// Requiere permisos de administrador.
    /// </summary>
    static class RestorePoints
    {
        [DllImport("srclient.dll")]
        static extern int SRRemoveRestorePoint(int sequenceNumber);

        class Point { public int Seq; public string Desc; public DateTime When; }

        static List<Point> List()
        {
            var res = new List<Point>();
            using (var s = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber, Description, CreationTime FROM SystemRestore"))
                foreach (ManagementObject o in s.Get())
                {
                    using (o)
                    {
                        DateTime when = DateTime.MinValue;
                        try { when = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["CreationTime"])); } catch { }
                        res.Add(new Point { Seq = Convert.ToInt32(o["SequenceNumber"]), Desc = Convert.ToString(o["Description"]), When = when });
                    }
                }
            return res.OrderBy(p => p.Seq).ToList();
        }

        /// <summary>Espacio que ocupan las instantáneas (shadow copies) en la unidad del sistema.</summary>
        static long UsedSpace()
        {
            try
            {
                string sys = System.IO.Path.GetPathRoot(AppPaths.Windows); // "C:\"
                string devId = null;
                using (var v = new ManagementObjectSearcher("SELECT DeviceID, Name FROM Win32_Volume"))
                    foreach (ManagementObject o in v.Get())
                        using (o) if (string.Equals(Convert.ToString(o["Name"]), sys, StringComparison.OrdinalIgnoreCase)) devId = Convert.ToString(o["DeviceID"]);
                if (devId == null) return 0;
                using (var s = new ManagementObjectSearcher("SELECT UsedSpace, Volume FROM Win32_ShadowStorage"))
                    foreach (ManagementObject o in s.Get())
                        using (o) if (Convert.ToString(o["Volume"]).IndexOf(devId.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) >= 0) return Convert.ToInt64(o["UsedSpace"]);
            }
            catch (Exception ex) { Log.Write("Puntos de restauración (espacio): " + ex.Message); }
            return 0;
        }

        public static ScanResult Scan()
        {
            var r = new ScanResult { Payload = new List<FileEntry>() };
            if (!Proc.IsAdmin) { r.Note = "Hace falta abrir la app como administrador para ver los puntos de restauración."; return r; }
            try
            {
                var pts = List();
                if (pts.Count <= 1)
                {
                    r.Note = pts.Count == 0 ? "No hay puntos de restauración." : "Solo hay un punto de restauración: se conserva.";
                    return r;
                }
                var old = pts.Take(pts.Count - 1).ToList();
                long used = UsedSpace();
                r.Count = old.Count;
                r.Size = used * old.Count / pts.Count; // estimación: Windows no da el tamaño de cada punto
                r.Note = "Se conservará el más reciente: «" + pts.Last().Desc + "» (" + pts.Last().When.ToString("d 'de' MMMM yyyy, HH:mm", Fmt.Es) + "). El tamaño es aproximado.";
                r.Details = old.OrderByDescending(p => p.Seq).Select(p => new DetailLine
                {
                    Text = p.Desc,
                    Right = p.When == DateTime.MinValue ? "" : p.When.ToString("dd/MM/yyyy HH:mm", Fmt.Es)
                }).ToList();
            }
            catch (Exception ex)
            {
                Log.Write("Puntos de restauración: " + ex.Message);
                r.Note = "No se pudieron leer los puntos de restauración: " + ex.Message;
            }
            return r;
        }

        public static CleanTotals Clean()
        {
            var t = new CleanTotals();
            if (!Proc.IsAdmin) return t;
            var pts = List();
            if (pts.Count <= 1) return t;
            long before = UsedSpace();
            foreach (var p in pts.Take(pts.Count - 1))
            {
                int rc = SRRemoveRestorePoint(p.Seq);
                if (rc == 0) t.Ok++; else { t.Failed++; Log.Write("No se pudo borrar el punto de restauración " + p.Seq + " (código " + rc + ")"); }
            }
            t.Freed = Math.Max(0, before - UsedSpace());
            Log.Write("Puntos de restauración: " + t.Ok + " borrados, " + t.Failed + " fallos, liberados " + Fmt.Size(t.Freed));
            return t;
        }
    }
}
