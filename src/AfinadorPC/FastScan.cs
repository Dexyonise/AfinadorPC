using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace AfinadorPC
{
    /// <summary>Archivo encontrado al analizar el disco, con los datos que Windows da al listar la carpeta.</summary>
    class FoundFile
    {
        public string DirectoryName, Name;
        public long Length;
        public DateTime LastWriteTime;
        public string FullName { get { return Path.Combine(DirectoryName, Name); } }
        public string Extension { get { return Path.GetExtension(Name); } }
    }

    /// <summary>
    /// Recorrido rápido de carpetas con FindFirstFileEx. DirectoryInfo es muy lento cuando hay decenas de miles
    /// de carpetas en un mismo nivel (SoftwareDistribution\Download): unas 200-500 carpetas por segundo frente a unas 3.000.
    /// No sigue enlaces ni uniones y se salta lo que no se puede leer, igual que FileScan.List.
    /// </summary>
    static class FastScan
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct FindData
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string path, int infoLevel, out FindData data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FindNextFileW(IntPtr handle, out FindData data);
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FindClose(IntPtr handle);

        static readonly IntPtr Invalid = new IntPtr(-1);
        const int InfoBasic = 1, LargeFetch = 2;
        const int MaxFile = 260, MaxDir = 248;   // más largas no se pueden borrar con File.Delete: no se cuentan

        /// <param name="skipDir">Nombres de carpeta en los que no se entra.</param>
        public static List<FoundFile> List(string root, int maxDepth = 64, HashSet<string> skipDir = null)
        {
            var res = new List<FoundFile>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return res;
            var progress = ScanProgress.Current;
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root.TrimEnd('\\'), 0));
            if (progress != null) progress.Found(1);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                int files = res.Count, dirs = stack.Count;
                FindData d;
                IntPtr h = FindFirstFileExW(cur.Key + "\\*", InfoBasic, out d, 0, IntPtr.Zero, LargeFetch);
                if (h != Invalid)
                {
                    try
                    {
                        do
                        {
                            int len = cur.Key.Length + 1 + d.Name.Length;
                            if ((d.Attributes & (uint)FileAttributes.Directory) == 0)
                            {
                                if (len >= MaxFile) continue;
                                res.Add(new FoundFile
                                {
                                    DirectoryName = cur.Key, Name = d.Name,
                                    Length = ((long)d.SizeHigh << 32) | d.SizeLow,
                                    LastWriteTime = ToTime(d.Written)
                                });
                            }
                            else
                            {
                                if (d.Name == "." || d.Name == ".." || len >= MaxDir || cur.Value >= maxDepth) continue;
                                if ((d.Attributes & (uint)FileAttributes.ReparsePoint) != 0) continue;
                                if (skipDir != null && skipDir.Contains(d.Name)) continue;
                                stack.Push(new KeyValuePair<string, int>(cur.Key + "\\" + d.Name, cur.Value + 1));
                            }
                        }
                        while (FindNextFileW(h, out d));
                    }
                    finally { FindClose(h); }
                }
                if (progress != null) progress.Visited(cur.Key, stack.Count - dirs, res.Count - files);
            }
            return res;
        }

        static DateTime ToTime(long fileTime)
        {
            // Fecha ilegible: se toma como recién modificado, así no entra en «más de X horas»
            try { return DateTime.FromFileTime(fileTime); } catch (ArgumentOutOfRangeException) { return DateTime.Now; }
        }
    }

    /// <summary>
    /// Avance real del análisis del disco: carpetas revisadas frente a carpetas encontradas (o las del análisis
    /// anterior, si eran más). Nunca retrocede. Lo comparten las categorías que se analizan a la vez.
    /// </summary>
    class ScanProgress
    {
        /// <summary>El del hilo que analiza; null si nadie mira el avance (limpieza automática).</summary>
        [ThreadStatic] public static ScanProgress Current;

        readonly object lk = new object();
        readonly DateTime start = DateTime.Now;
        readonly int previous;
        int found, visited;
        long files;
        double shown;
        DateTime last;

        /// <param name="previousFolders">Carpetas del análisis anterior; 0 si no hay.</param>
        public ScanProgress(int previousFolders) { previous = previousFolders; }

        public int Folders { get { lock (lk) return visited; } }

        public void Found(int n) { lock (lk) found += n; }

        public void Visited(string folder, int newFolders, int newFiles)
        {
            lock (lk)
            {
                found += newFolders; visited++; files += newFiles;
                var now = DateTime.Now;
                if ((now - last).TotalMilliseconds < 100) return;
                last = now;
                double f = (double)visited / Math.Max(1, Math.Max(found, previous));
                // Al principio aún no se sabe cuántas carpetas hay: no se adelanta la barra
                if (previous == 0 && (now - start).TotalSeconds < 3) f = Math.Min(f, 0.03);
                shown = Math.Max(shown, Math.Min(0.99, f));
                Work.Report(shown, Fmt.Num(files) + " archivos revisados\n" + Short(folder));
            }
        }

        static string Short(string p)
        {
            const int max = 46;
            return p.Length <= max ? p : p.Substring(0, 3) + "…" + p.Substring(p.Length - (max - 4));
        }
    }
}
