using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AfinadorPC
{
    /// <summary>
    /// Accesos directos rotos: .lnk cuyo destino (en un disco fijo conectado) ya no existe.
    /// Se borran directamente, sin pasar por la papelera (el usuario no quiere copias al limpiar).
    /// </summary>
    static class ShortcutCleaner
    {
        public static List<CleanCategory> Categories()
        {
            return new List<CleanCategory>
            {
                C("startmenu", "Menú Inicio", "Accesos, tuyos y de todos los usuarios, a programas que ya no están.", true, true),
                C("recent", "Carpeta «Recientes»", "Enlaces a archivos borrados o movidos.", true, true),
                C("desktop", "Escritorio", "Accesos, tuyos y de todos los usuarios, que ya no abren nada.", false, true),
                C("quicklaunch", "Barra de tareas", "Accesos anclados que ya no abren nada.", false, true)
            };
        }

        static CleanCategory C(string key, string name, string desc, bool simple, bool full)
        {
            return new CleanCategory { Key = key, Name = name, Description = desc, DefaultSimple = simple, DefaultFull = full, ShowSize = false };
        }

        static IEnumerable<FileInfo> Links(string key)
        {
            string r = AppPaths.Roaming, pd = AppPaths.ProgramData;
            switch (key)
            {
                case "startmenu":
                    return FileScan.List(Path.Combine(r, @"Microsoft\Windows\Start Menu"), true, 64, null, "*.lnk")
                        .Concat(FileScan.List(Path.Combine(pd, @"Microsoft\Windows\Start Menu"), true, 64, null, "*.lnk"));
                case "recent":
                    return FileScan.List(Path.Combine(r, @"Microsoft\Windows\Recent"), false, 0, null, "*.lnk");
                case "desktop":
                    return FileScan.List(UserDirs.Get(Environment.SpecialFolder.DesktopDirectory), false, 0, null, "*.lnk")
                        .Concat(FileScan.List(UserDirs.Get(Environment.SpecialFolder.CommonDesktopDirectory), false, 0, null, "*.lnk"));
                case "quicklaunch":
                    return FileScan.List(Path.Combine(r, @"Microsoft\Internet Explorer\Quick Launch"), true, 64, null, "*.lnk");
            }
            return new FileInfo[0];
        }

        public static Dictionary<string, ScanResult> Scan(IEnumerable<string> keys)
        {
            var res = new Dictionary<string, ScanResult>();
            string installer = Path.Combine(AppPaths.Windows, "Installer");
            using (var resolver = new ShortcutResolver())
            {
                foreach (var key in keys)
                {
                    var broken = new List<FileEntry>();
                    var details = new List<DetailLine>();
                    foreach (var lnk in Links(key))
                    {
                        string target = resolver.Target(lnk.FullName);
                        if (string.IsNullOrWhiteSpace(target)) continue;          // accesos especiales (Este equipo, apps de la Tienda…)
                        if (PathUtil.IsUnder(target, installer)) continue;      // accesos "anunciados" de MSI
                        if (!PathUtil.Missing(target)) continue;
                        long len = 0;
                        try { len = lnk.Length; } catch { }
                        broken.Add(new FileEntry(lnk.FullName, len));
                        details.Add(new DetailLine { Text = lnk.FullName, Sub = "Destino inexistente: " + target });
                    }
                    res[key] = new ScanResult { Payload = broken, Count = broken.Count, Size = broken.Sum(b => b.Size), Details = details.Take(300).ToList() };
                }
            }
            return res;
        }

        public static CleanTotals Clean(List<FileEntry> links)
        {
            var t = new CleanTotals();
            int done = 0;
            foreach (var l in links)
            {
                Work.Step(++done, links.Count);
                if (FileScan.TryDelete(l.Path)) t.Ok++; else t.Failed++;
            }
            Log.Write("Accesos directos: " + t.Ok + " borrados, " + t.Failed + " fallos");
            return t;
        }
    }
}
