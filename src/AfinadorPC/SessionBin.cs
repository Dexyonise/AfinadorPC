using System;
using System.Collections.Generic;
using System.IO;

namespace AfinadorPC
{
    /// <summary>
    /// Papelera del usuario de la sesión cuando la app se eleva con otra cuenta: SHQueryRecycleBin y
    /// SHEmptyRecycleBin actúan siempre sobre la de la cuenta del proceso. Cada usuario tiene la suya en
    /// «X:\$Recycle.Bin\SID», con dos entradas por elemento: $R… (contenido) y $I… (ruta y fecha originales).
    /// </summary>
    static class SessionBin
    {
        static bool IsLink(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        public static List<string> Folders(string sid)
        {
            var l = new List<string>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if ((d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || !d.IsReady) continue;
                    var root = new DirectoryInfo(Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin"));
                    var dir = new DirectoryInfo(Path.Combine(root.FullName, sid));
                    if (root.Exists && !IsLink(root) && dir.Exists && !IsLink(dir)) l.Add(dir.FullName);
                }
                catch (Exception ex) { Log.Write("Papelera de " + d.Name + ": " + ex.Message); }
            }
            return l;
        }

        static FileSystemInfo[] Items(string folder)
        {
            try { return new DirectoryInfo(folder).GetFileSystemInfos("$R*"); }
            catch (Exception ex) { Log.Write("Papelera (" + folder + "): " + ex.Message); return new FileSystemInfo[0]; }
        }

        static long SizeOf(FileSystemInfo f)
        {
            if (IsLink(f)) return 0;
            var file = f as FileInfo;
            if (file != null) return file.Length;
            long n = 0;
            foreach (var x in FileScan.List(f.FullName, true, int.MaxValue)) try { n += x.Length; } catch { }
            return n;
        }

        /// <summary>{ bytes, elementos }, como Native.QueryRecycleBin.</summary>
        public static long[] Query(IEnumerable<string> folders)
        {
            long size = 0, count = 0;
            foreach (var folder in folders)
                foreach (var i in Items(folder)) { try { size += SizeOf(i); } catch { } count++; }
            return new[] { size, count };
        }

        public static CleanTotals Empty(IEnumerable<string> folders)
        {
            var t = new CleanTotals();
            foreach (var folder in folders)
                foreach (var i in Items(folder))
                {
                    long before = 0;
                    try { before = SizeOf(i); } catch { }
                    try
                    {
                        Delete(i);
                        // La ficha $I solo se borra si el contenido ya no está: así lo que falle sigue visible en la papelera
                        FileScan.TryDelete(Path.Combine(folder, "$I" + i.Name.Substring(2)));
                        t.Freed += before; t.Ok++;
                    }
                    catch (Exception ex)
                    {
                        t.Failed++;
                        try { i.Refresh(); t.Freed += Math.Max(0, before - SizeOf(i)); } catch { }
                        Log.Write("Papelera: no se pudo borrar " + i.FullName + ": " + ex.Message);
                    }
                }
            return t;
        }

        /// <summary>Borra sin seguir enlaces: de un enlace o unión se quita solo el enlace, nunca su destino.</summary>
        static void Delete(FileSystemInfo f)
        {
            var dir = f as DirectoryInfo;
            if (dir != null && !IsLink(dir))
                foreach (var c in dir.GetFileSystemInfos()) Delete(c);
            if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes &= ~FileAttributes.ReadOnly;
            if (dir != null) Directory.Delete(dir.FullName, false); else f.Delete();
        }
    }
}
