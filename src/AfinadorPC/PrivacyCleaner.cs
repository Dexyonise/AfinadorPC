using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AfinadorPC
{
    /// <summary>
    /// Rastros de privacidad de Windows,
    /// sin la parte de navegadores, que ya tiene su propia sección). Solo se borran listas de
    /// «usados recientemente»: ningún documento ni ajuste de programa.
    /// </summary>
    static class PrivacyCleaner
    {
        const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";

        public static List<CleanCategory> Categories()
        {
            return new List<CleanCategory>
            {
                C("run", "Historial de «Ejecutar» (Win+R)", "Comandos escritos en el cuadro Ejecutar.", true, true),
                C("explorer", "Búsquedas y rutas del Explorador", "Lo escrito en la barra de direcciones y en el cuadro de búsqueda del Explorador de archivos.", true, true),
                C("recentdocs", "Documentos recientes de Windows", "Lista de archivos abiertos recientemente (Inicio y Explorador) y últimas carpetas de los cuadros «Abrir» y «Guardar como». Los archivos no se tocan.", true, true),
                C("office", "Archivos recientes de Office", "Listas de archivos y carpetas recientes de Word, Excel, PowerPoint y demás. Los archivos anclados también salen de la lista.", false, true),
                C("jumplists", "Listas de accesos directos (jump lists)", "Recientes que aparecen al hacer clic derecho en un programa de la barra de tareas. También se pierden los elementos anclados en esas listas.", false, true),
                C("clipboard", "Portapapeles", "Vacía lo que haya copiado ahora mismo.", false, true)
            };
        }

        static CleanCategory C(string key, string name, string desc, bool simple, bool full)
        {
            return new CleanCategory { Key = key, Name = name, Description = desc, DefaultSimple = simple, DefaultFull = full, ShowSize = false };
        }

        // ---- Origen de cada categoría ----

        /// <summary>Claves del registro (HKCU) de las que se borran los valores (y subclaves si <c>subkeys</c>).</summary>
        class RegTarget { public string Path; public bool Subkeys; public Func<string, bool> Value; }

        static IEnumerable<RegTarget> RegTargets(string key)
        {
            switch (key)
            {
                case "run":
                    yield return new RegTarget { Path = Explorer + @"\RunMRU" };
                    break;
                case "explorer":
                    yield return new RegTarget { Path = Explorer + @"\TypedPaths" };
                    yield return new RegTarget { Path = Explorer + @"\WordWheelQuery", Subkeys = true };
                    break;
                case "recentdocs":
                    yield return new RegTarget { Path = Explorer + @"\RecentDocs", Subkeys = true };
                    yield return new RegTarget { Path = Explorer + @"\ComDlg32\OpenSavePidlMRU", Subkeys = true };
                    yield return new RegTarget { Path = Explorer + @"\ComDlg32\LastVisitedPidlMRU" };
                    break;
                case "office":
                    foreach (var p in OfficeMruKeys())
                        yield return new RegTarget { Path = p, Value = v => v.StartsWith("Item ", StringComparison.OrdinalIgnoreCase) };
                    break;
            }
        }

        /// <summary>HKCU\Software\Microsoft\Office\&lt;versión&gt;\&lt;app&gt;\(User MRU\&lt;id&gt;\)File MRU / Place MRU.</summary>
        static IEnumerable<string> OfficeMruKeys()
        {
            var res = new List<string>();
            const string root = @"Software\Microsoft\Office";
            using (var office = Registry.CurrentUser.OpenSubKey(root))
            {
                if (office == null) return res;
                foreach (var ver in office.GetSubKeyNames().Where(v => v.Contains(".")))
                    using (var vk = office.OpenSubKey(ver))
                    {
                        if (vk == null) continue;
                        foreach (var app in vk.GetSubKeyNames())
                        {
                            string ap = root + "\\" + ver + "\\" + app;
                            foreach (var mru in new[] { "File MRU", "Place MRU" }) res.Add(ap + "\\" + mru);
                            using (var um = Registry.CurrentUser.OpenSubKey(ap + @"\User MRU"))
                            {
                                if (um == null) continue;
                                foreach (var id in um.GetSubKeyNames())
                                    foreach (var mru in new[] { "File MRU", "Place MRU" }) res.Add(ap + @"\User MRU\" + id + "\\" + mru);
                            }
                        }
                    }
            }
            return res;
        }

        static IEnumerable<FileInfo> Files(string key)
        {
            string recent = Path.Combine(AppPaths.Roaming, @"Microsoft\Windows\Recent");
            switch (key)
            {
                case "recentdocs":
                    return FileScan.List(recent, false, 0, null, "*.lnk");
                case "jumplists":
                    // f01b4d95cf55d32a = carpetas ancladas en «Acceso rápido» del Explorador: borrarlo las desancla
                    return FileScan.List(Path.Combine(recent, "AutomaticDestinations"), false, 0, null, "*.automaticDestinations-ms")
                        .Where(f => !f.Name.StartsWith("f01b4d95cf55d32a", StringComparison.OrdinalIgnoreCase))
                        .Concat(FileScan.List(Path.Combine(recent, "CustomDestinations"), false, 0, null, "*.customDestinations-ms"));
            }
            return new FileInfo[0];
        }

        // ---- Análisis ----

        static int CountValues(RegistryKey k, RegTarget t)
        {
            int n = k.GetValueNames().Count(v => v.Length > 0 && !v.Equals("MRUList", StringComparison.OrdinalIgnoreCase) && !v.Equals("MRUListEx", StringComparison.OrdinalIgnoreCase) && (t.Value == null || t.Value(v)));
            if (t.Subkeys)
                foreach (var s in k.GetSubKeyNames())
                    using (var sk = k.OpenSubKey(s))
                        if (sk != null) n += CountValues(sk, new RegTarget { Path = t.Path + "\\" + s, Subkeys = true, Value = t.Value });
            return n;
        }

        public static ScanResult Scan(string key)
        {
            var r = new ScanResult();
            var details = new List<DetailLine>();
            foreach (var t in RegTargets(key))
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(t.Path))
                    {
                        if (k == null) continue;
                        int n = CountValues(k, t);
                        if (n == 0) continue;
                        r.Count += n;
                        details.Add(new DetailLine { Text = @"HKCU\" + t.Path, Right = Fmt.Num(n) + " entradas" });
                    }
                }
                catch { }
            }
            foreach (var f in Files(key))
            {
                r.Count++;
                try { r.Size += f.Length; } catch { }
                if (details.Count < 300) details.Add(new DetailLine { Text = f.Name, Sub = f.DirectoryName });
            }
            if (key == "clipboard" && ClipboardHasData())
            {
                r.Count = 1;
                details.Add(new DetailLine { Text = "Hay contenido en el portapapeles." });
            }
            r.Details = details;
            return r;
        }

        // ---- Limpieza ----

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegQueryInfoKey(SafeRegistryHandle key, IntPtr cls, IntPtr clsLen, IntPtr reserved, IntPtr subKeys, IntPtr maxSubKeyLen,
            IntPtr maxClassLen, IntPtr values, IntPtr maxValueNameLen, IntPtr maxValueLen, IntPtr secDesc, out long lastWrite);

        /// <summary>Última modificación de una clave (si no se puede leer, «ahora»: se conserva).</summary>
        static DateTime KeyTime(RegistryKey k)
        {
            try { long ft; return RegQueryInfoKey(k.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out ft) == 0 ? DateTime.FromFileTime(ft) : DateTime.MaxValue; }
            catch { return DateTime.MaxValue; }
        }

        /// <param name="keep">Si tiene valor, se conserva lo modificado desde esa fecha. Las listas del registro no guardan
        /// la fecha de cada entrada: se usa la de su clave, así que una lista con algo reciente se conserva entera.</param>
        static int ClearKey(RegistryKey k, RegTarget t, DateTime? keep = null)
        {
            int n = 0;
            if (keep.HasValue)
            {
                if (t.Subkeys)
                    foreach (var s in k.GetSubKeyNames())
                    {
                        try
                        {
                            bool emptyNow;
                            using (var sk = k.OpenSubKey(s, true))
                            {
                                if (sk == null) continue;
                                n += ClearKey(sk, new RegTarget { Path = t.Path + "\\" + s, Subkeys = true, Value = t.Value }, keep);
                                emptyNow = sk.ValueCount == 0 && sk.SubKeyCount == 0;
                            }
                            if (emptyNow) k.DeleteSubKeyTree(s, false);
                        }
                        catch { }
                    }
                if (KeyTime(k) >= keep.Value) return n;   // la lista tiene algo de los últimos días
                foreach (var v in k.GetValueNames())
                {
                    if (t.Value != null && !t.Value(v)) continue;
                    try { k.DeleteValue(v, false); if (v.Length > 0 && !v.StartsWith("MRUList", StringComparison.OrdinalIgnoreCase)) n++; } catch { }
                }
                return n;
            }
            foreach (var v in k.GetValueNames())
            {
                if (t.Value != null && !t.Value(v)) continue;
                try { k.DeleteValue(v, false); if (v.Length > 0 && !v.StartsWith("MRUList", StringComparison.OrdinalIgnoreCase)) n++; } catch { }
            }
            if (t.Subkeys)
                foreach (var s in k.GetSubKeyNames())
                {
                    try
                    {
                        using (var sk = k.OpenSubKey(s, true))
                            if (sk != null) n += CountValues(sk, new RegTarget { Path = t.Path + "\\" + s, Subkeys = true, Value = t.Value });
                        k.DeleteSubKeyTree(s, false);
                    }
                    catch { }
                }
            return n;
        }

        /// <param name="keep">Limpieza automática con «conservar la última semana»: no se toca lo modificado desde esa fecha
        /// (y el portapapeles no se vacía).</param>
        public static CleanTotals Clean(string key, DateTime? keep = null)
        {
            var tot = new CleanTotals();
            foreach (var t in RegTargets(key))
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(t.Path, true))
                        if (k != null) tot.Ok += ClearKey(k, t, keep);
                }
                catch { tot.Failed++; }
            }
            foreach (var f in Files(key))
            {
                try { if (keep.HasValue && f.LastWriteTime >= keep.Value) continue; } catch { continue; }
                long len = 0;
                try { len = f.Length; } catch { }
                if (FileScan.TryDelete(f.FullName)) { tot.Ok++; tot.Freed += len; } else tot.Failed++;
            }
            if (key == "clipboard" && !keep.HasValue && ClipboardHasData())
            {
                if (OnSta(() => { System.Windows.Forms.Clipboard.Clear(); return true; })) tot.Ok++; else tot.Failed++;
            }
            Log.Write("Privacidad/" + key + ": " + tot.Ok + " elementos borrados, " + tot.Failed + " fallos");
            return tot;
        }

        static bool ClipboardHasData()
        {
            return OnSta(() => { var d = System.Windows.Forms.Clipboard.GetDataObject(); return d != null && d.GetFormats().Length > 0; });
        }

        /// <summary>El portapapeles exige un hilo STA; la limpieza corre en hilos del grupo.</summary>
        static bool OnSta(Func<bool> f)
        {
            bool res = false;
            var th = new Thread(() => { try { res = f(); } catch { res = false; } });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            th.Join(5000);
            return res;
        }
    }
}
