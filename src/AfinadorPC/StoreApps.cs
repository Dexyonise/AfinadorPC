using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Apps de la Microsoft Store (paquetes MSIX/AppX) del usuario: nombre legible, carpeta e
    /// icono, a partir del repositorio de paquetes del registro. No usa PowerShell ni WinRT.
    /// </summary>
    static class StoreApps
    {
        const string Repo = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

        public class Info
        {
            public string FamilyName, FullName, DisplayName, Root;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHLoadIndirectString(string source, StringBuilder outBuf, int cch, IntPtr reserved);

        static string Load(string source)
        {
            var sb = new StringBuilder(512);
            try { return SHLoadIndirectString(source, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 ? sb.ToString() : null; }
            catch { return null; }
        }

        /// <summary>Resuelve el nombre del paquete, que suele venir como recurso («ms-resource:AppName»).</summary>
        static string Resolve(string s, string fullName)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.StartsWith("@")) return Load(s);
            if (!s.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return s;
            string pkg = fullName.Split('_')[0];
            string rest = s.Substring("ms-resource:".Length);
            var tries = new List<string>();
            if (rest.StartsWith("//")) tries.Add("@{" + fullName + "?" + s + "}");
            else
            {
                rest = rest.TrimStart('/');
                tries.Add("@{" + fullName + "?ms-resource://" + pkg + "/Resources/" + rest + "}");
                tries.Add("@{" + fullName + "?ms-resource://" + pkg + "/" + rest + "}");
                tries.Add("@{" + fullName + "?ms-resource:///Resources/" + rest + "}");
            }
            foreach (var t in tries) { var r = Load(t); if (!string.IsNullOrWhiteSpace(r)) return r; }
            return null;
        }

        /// <summary>Nombre de respaldo a partir de la familia: «10186emoacht.Monitorian_xxx» -> «Monitorian».</summary>
        public static string FallbackName(string family)
        {
            string n = family.Split('_')[0];
            int dot = n.LastIndexOf('.');
            return dot >= 0 && dot < n.Length - 1 ? n.Substring(dot + 1) : n;
        }

        /// <summary>"Nombre_1.2.3.0_x64__idEditor" -> "Nombre_idEditor" (familia del paquete).</summary>
        public static string FamilyOf(string fullName)
        {
            var p = fullName.Split('_');
            return p.Length >= 5 ? p[0] + "_" + p[p.Length - 1] : null;
        }

        /// <summary>Paquetes del usuario por familia (solo el principal, no los de recursos).</summary>
        public static Dictionary<string, Info> Load()
        {
            var d = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Repo))
                {
                    if (k == null) return d;
                    foreach (var full in k.GetSubKeyNames())
                    {
                        var parts = full.Split('_');
                        if (parts.Length < 5 || parts[3].Length > 0) continue; // paquetes de recursos (idioma, escala)
                        string fam = FamilyOf(full);
                        using (var pk = k.OpenSubKey(full))
                        {
                            if (pk == null) continue;
                            string name = null;
                            try { name = Resolve(Convert.ToString(pk.GetValue("DisplayName")), full); } catch { }
                            if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:")) name = FallbackName(fam);
                            string root = Convert.ToString(pk.GetValue("PackageRootFolder"));
                            Info prev;
                            // Si hay varias versiones, se queda la más reciente (la última por orden)
                            if (d.TryGetValue(fam, out prev) && string.CompareOrdinal(prev.FullName, full) > 0) continue;
                            d[fam] = new Info { FamilyName = fam, FullName = full, DisplayName = name.Trim(), Root = root };
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("Apps de la Store: " + ex.Message); }
            return d;
        }

        /// <summary>Logo PNG del paquete (Square44x44 o StoreLogo), si se puede leer.</summary>
        public static string FindLogo(Info i)
        {
            if (i == null || string.IsNullOrEmpty(i.Root)) return null;
            try
            {
                foreach (var pat in new[] { "*Square44x44Logo.targetsize-32*.png", "*Square44x44Logo*.png", "*StoreLogo*.png", "*Logo*.png" })
                {
                    var f = Directory.EnumerateFiles(i.Root, pat, SearchOption.AllDirectories)
                        .Where(x => x.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0 && x.IndexOf("lightunplated", StringComparison.OrdinalIgnoreCase) < 0)
                        .FirstOrDefault();
                    if (f != null) return f;
                }
            }
            catch { }
            return null;
        }
    }
}
