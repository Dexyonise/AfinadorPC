using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace AfinadorPC
{
    // ================= Modelo del catálogo (OptimizeCatalog.cs) =================

    /// <summary>Valor de un estado: qué se acepta al leer y qué se escribe al aplicar.</summary>
    public class OV
    {
        public object[] Acc = new object[0];
        public bool AbsentOk;     // que el valor no exista también cuenta como este estado
        public bool AnyPresent;   // cualquier valor presente cuenta (no se escribe)
        public bool Delete;       // al aplicar se borra el valor
        public object W;          // lo que se escribe
    }

    /// <summary>Destino de un ajuste: valor del registro (R), opción de energía (P), tarea (T) o DNS (D).</summary>
    public class OT
    {
        public string Key;
        public char K;
        public string[] Paths = new string[0];     // varias rutas = copias: se escriben todas, se lee la primera que exista
        public string Name;                         // nombre del valor (null = la existencia de la clave)
        public RegistryValueKind Type;
        public bool ApplyOnly, ByteOnly, ReadOnly, PerSub, Msg;
        public int ByteIndex = -1, BitMask, FlagMask, FlagBase;
        public string Composite, ListItem, ListPrefix = "", Builds;
        public string Sub, Guid, Units;             // powercfg
        public string Task;                         // ruta de la tarea programada
    }

    /// <summary>Un estado posible de un ajuste (Habilitado, Deshabilitado, Manual…).</summary>
    public class OS
    {
        public string Label, Roles, Risk, Spi;
        public string NeedsId;    // opción que debe estar habilitada antes de aplicar este estado
        public OV[] Values = new OV[0];   // en el orden de los destinos; el catálogo los pasa a Set
        public Dictionary<string, OV> Set = new Dictionary<string, OV>();
        public bool Fallback, DetectOnly;
        public string[] Scripts;
    }

    public class OSet
    {
        public string Id, Cat, Name, Desc, Group, Builds, Restart, WhenId, Special, NUnits;
        public string[] WhenLabels;
        public OT[] T = new OT[0];
        public OS[] S = new OS[0];
        public bool Hidden, Power, Validates, Advanced, NeedBattery, NeedHybrid, Reboot, Notify, Confirm;
        public int NMin, NMax;
        public int? NRA, NRC, NDA, NDC;
        public bool IsNumeric { get { return NUnits != null; } }
    }

    // ================= Modelo de la interfaz =================

    public class OptItem : Obs
    {
        public OSet Def;
        public string Id { get { return Def.Id; } }
        public string Name { get { return Def.Name; } }
        public string Description { get { return Def.Desc; } }
        public string Kind;   // switch | combo | power | num

        public List<string> Options { get; set; }
        int _sel = -1, _ac = -1, _dc = -1;
        public int SelectedIndex { get { return _sel; } set { Set(ref _sel, value); } }
        public int SelectedAC { get { return _ac; } set { Set(ref _ac, value); } }
        public int SelectedDC { get { return _dc; } set { Set(ref _dc, value); } }
        bool _on;
        public bool IsOn { get { return _on; } set { if (Set(ref _on, value)) Raise("StateText"); } }
        /// <summary>Etiquetas de los dos estados del interruptor (p. ej. Habilitado / Deshabilitado).</summary>
        public string OnLabel = "Habilitado", OffLabel = "Deshabilitado";
        bool _unrec;
        /// <summary>Estado no reconocido (PERSONALIZADO): el interruptor no es ni sí ni no.</summary>
        public bool Unrecognized { get { return _unrec; } set { if (Set(ref _unrec, value)) Raise("StateText"); } }
        /// <summary>Estado actual en texto, al lado del interruptor.</summary>
        public string StateText { get { return _unrec ? "Personalizado" : (_on ? OnLabel : OffLabel); } }
        string _numAc = "", _numDc = "";
        public string NumAC { get { return _numAc; } set { Set(ref _numAc, value); } }
        public string NumDC { get { return _numDc; } set { Set(ref _numDc, value); } }
        public string NumUnits { get; set; }
        public bool HasDC { get; set; }

        public Visibility SwitchVis { get { return Kind == "switch" ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility ComboVis { get { return Kind == "combo" ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility PowerVis { get { return Kind == "power" ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility NumVis { get { return Kind == "num" ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility DCVis { get { return HasDC ? Visibility.Visible : Visibility.Collapsed; } }

        bool _can = true;
        public bool CanChange { get { return _can; } set { Set(ref _can, value); } }

        string _badge = "", _info = "", _note = "", _origin = "";
        System.Windows.Media.Brush _badgeBrush;
        public string BadgeText { get { return _badge; } set { if (Set(ref _badge, value)) Raise("BadgeVis"); } }
        public System.Windows.Media.Brush BadgeBrush { get { return _badgeBrush ?? Theme.Muted; } set { _badgeBrush = value; Raise("BadgeBrush"); } }
        public Visibility BadgeVis { get { return string.IsNullOrEmpty(_badge) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Info { get { return _info; } set { if (Set(ref _info, value)) Raise("InfoVis"); } }
        public Visibility InfoVis { get { return string.IsNullOrEmpty(_info) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Note { get { return _note; } set { if (Set(ref _note, value)) Raise("NoteVis"); } }
        public Visibility NoteVis { get { return string.IsNullOrEmpty(_note) ? Visibility.Collapsed : Visibility.Visible; } }
        public string Origin { get { return _origin; } set { if (Set(ref _origin, value)) Raise("OriginVis"); } }
        public Visibility OriginVis { get { return string.IsNullOrEmpty(_origin) ? Visibility.Collapsed : Visibility.Visible; } }
        bool _hasOrig;
        public bool HasOriginal { get { return _hasOrig; } set { if (Set(ref _hasOrig, value)) Raise("OrigVis"); } }
        public Visibility OrigVis { get { return _hasOrig ? Visibility.Visible : Visibility.Collapsed; } }

        /// <summary>Coincide con lo recomendado (para el resumen y el filtro).</summary>
        public bool IsRecommended { get; set; }
        public bool HasRecommendation { get; set; }

        /// <summary>Copia el estado leído de nuevo tras un cambio (la fila sigue enlazada a la interfaz).</summary>
        public void CopyFrom(OptItem o)
        {
            Options = o.Options; Raise("Options");
            SelectedIndex = o.SelectedIndex; SelectedAC = o.SelectedAC; SelectedDC = o.SelectedDC;
            OnLabel = o.OnLabel; OffLabel = o.OffLabel;
            Unrecognized = o.Unrecognized; IsOn = o.IsOn; NumAC = o.NumAC; NumDC = o.NumDC;
            Raise("StateText");
            CanChange = o.CanChange; BadgeText = o.BadgeText; BadgeBrush = o.BadgeBrush;
            Info = o.Info; Note = o.Note; Origin = o.Origin; HasOriginal = o.HasOriginal;
            IsRecommended = o.IsRecommended; HasRecommendation = o.HasRecommendation;
        }

        /// <summary>Vuelve a mostrar el estado actual sin cambios (tras cancelar o fallar).</summary>
        public void Resync()
        {
            Raise("SelectedIndex"); Raise("SelectedAC"); Raise("SelectedDC"); Raise("IsOn"); Raise("StateText"); Raise("NumAC"); Raise("NumDC");
        }
    }

    public class OptGroup
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<OptItem> Items { get; set; }
    }

    // ================= Motor =================

    /// <summary>
    /// «Optimizaciones»: los ajustes que no estaban ya en «Ajustes de Windows» ni en «Telemetría».
    /// Lee el estado real de cada uno, aplica el estado elegido y guarda antes el valor original
    /// (optim.orig.&lt;id&gt; en ajustes.ini) para poder volver a él.
    /// </summary>
    static partial class Optim
    {
        public static readonly string[] Cats = { "privacy", "power", "gaming", "update", "notif", "sound" };
        public static readonly Dictionary<string, string> CatNames = new Dictionary<string, string>
        {
            { "privacy", "Privacidad y seguridad" }, { "power", "Energía" }, { "gaming", "Juegos y rendimiento" },
            { "update", "Actualización" }, { "notif", "Notificaciones" }, { "sound", "Sonido" }
        };

        // ---- Ayudas para el catálogo ----
        static OV Of(object v) { return new OV { Acc = new[] { v }, W = v }; }
        static OV OfA(object v) { return new OV { Acc = new[] { v }, W = v, AbsentOk = true }; }
        static OV OneOf(params object[] v) { return new OV { Acc = v, W = v.First(x => x != null) }; }
        static OV OneOfA(params object[] v) { var o = OneOf(v); o.AbsentOk = true; return o; }
        static OV Abs() { return new OV { AbsentOk = true, Delete = true }; }
        /// <summary>Valor que Windows usa cuando no hay nada escrito: se reconoce de las dos formas y al aplicarlo se borra.</summary>
        static OV Base(object v) { return new OV { Acc = new[] { v }, AbsentOk = true, Delete = true }; }
        static OV Any() { return new OV { AnyPresent = true }; }
        static Dictionary<string, OV> Map(params object[] kv)
        {
            var d = new Dictionary<string, OV>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = (OV)kv[i + 1];
            return d;
        }

        static List<OSet> defs;
        public static List<OSet> Defs() { if (defs == null) { defs = Catalog().Concat(CatalogExtra()).ToList(); Migrate(); } return defs; }

        /// <summary>Pasa los ajustes guardados por versiones anteriores a los identificadores actuales.
        /// Está en OptimizeMigration.cs; sin ese archivo no hace nada.</summary>
        static partial void Migrate();
        public static OSet Find(string id) { return Defs().FirstOrDefault(d => d.Id == id); }

        // ---- Versión de Windows ----

        static int build = -1, ubr;
        static void LoadBuild()
        {
            if (build >= 0) return;
            build = 0;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber", "0")), out build);
                    object u = k.GetValue("UBR"); if (u is int) ubr = (int)u;
                }
            }
            catch { }
        }

        /// <summary>«b.r-b.r b.r-b.r»: la versión actual cae en alguno de los rangos (vacío = todas).</summary>
        static bool InBuilds(string ranges)
        {
            if (string.IsNullOrEmpty(ranges)) return true;
            LoadBuild();
            foreach (var r in ranges.Split(' '))
            {
                var m = Regex.Match(r, @"^(\d+)\.(\d+)-(\d+)\.(\d+)$");
                if (!m.Success) continue;
                long cur = (long)build * 100000000L + ubr;
                long lo = long.Parse(m.Groups[1].Value) * 100000000L + Math.Min(long.Parse(m.Groups[2].Value), 99999999L);
                long hi = long.Parse(m.Groups[3].Value) * 100000000L + Math.Min(long.Parse(m.Groups[4].Value), 99999999L);
                if (cur >= lo && cur <= hi) return true;
            }
            return false;
        }

        static bool Active(OT t) { return InBuilds(t.Builds); }

        // Roles: «R» recomendado, «D» de Windows; «A»/«C» = con corriente / con batería; «@rangos» = solo en esas versiones.
        static bool HasRole(OS s, char kind, char ctx)
        {
            if (string.IsNullOrEmpty(s.Roles)) return false;
            foreach (var r in s.Roles.Split(' '))
            {
                if (r.Length == 0 || r[0] != kind) continue;
                string rest = r.Substring(1), ranges = null;
                int at = rest.IndexOf('@');
                if (at >= 0) { ranges = rest.Substring(at + 1).Replace(',', ' '); rest = rest.Substring(0, at); }
                char c = rest.Length > 0 ? rest[0] : ' ';
                if (c != ' ' && c != ctx) continue;
                if (ranges != null && !InBuilds(ranges)) continue;
                return true;
            }
            return false;
        }

        // ---- Registro ----

        static RegistryKey Hive(string full, out string sub)
        {
            int i = full.IndexOf('\\');
            string h = i < 0 ? full : full.Substring(0, i);
            sub = i < 0 ? "" : full.Substring(i + 1);
            switch (h.ToUpperInvariant())
            {
                case "HKEY_LOCAL_MACHINE": case "HKLM": return Registry.LocalMachine;
                case "HKEY_CURRENT_USER": case "HKCU": return Registry.CurrentUser;
                case "HKEY_USERS": case "HKU": return Registry.Users;
                case "HKEY_CLASSES_ROOT": case "HKCR": return Registry.ClassesRoot;
            }
            throw new ArgumentException("Rama del registro desconocida: " + full);
        }

        static bool IsMachine(string full) { return !full.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase); }

        static object RegGet(string full, string name)
        {
            string sub;
            var root = Hive(full, out sub);
            using (var k = root.OpenSubKey(sub)) return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        static bool KeyExists(string full)
        {
            string sub;
            var root = Hive(full, out sub);
            using (var k = root.OpenSubKey(sub)) return k != null;
        }

        static void RegSet(string full, string name, object value, RegistryValueKind kind)
        {
            string sub;
            var root = Hive(full, out sub);
            using (var k = root.CreateSubKey(sub)) k.SetValue(name, Coerce(value, kind), kind);
        }

        /// <summary>Tipo de inicio de un servicio. Windows protege la clave de algunos (DPS, WdiServiceHost…) incluso para
        /// administradores, pero les deja cambiarlo con el administrador de servicios.</summary>
        static void SvcStartSet(string path, int start)
        {
            try { RegSet(path, "Start", start, RegistryValueKind.DWord); return; }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            string mode = start == 2 ? "auto" : start == 3 ? "demand" : start == 4 ? "disabled" : null, o = "";
            int code = mode == null ? -1 : Proc.Run(Sys("sc.exe"), "config \"" + path.Substring(SvcPrefix.Length) + "\" start= " + mode, out o);
            if (code != 0) throw new UnauthorizedAccessException("Servicio " + path.Substring(SvcPrefix.Length) + ": código " + code + ". " + (o ?? "").Trim());
        }

        static void RegDel(string full, string name)
        {
            string sub;
            var root = Hive(full, out sub);
            using (var k = root.OpenSubKey(sub, true)) if (k != null) k.DeleteValue(name, false);
        }

        static string[] SubKeys(string full)
        {
            string sub;
            var root = Hive(full, out sub);
            using (var k = root.OpenSubKey(sub)) return k == null ? new string[0] : k.GetSubKeyNames();
        }

        /// <summary>Convierte el valor del catálogo al tipo del registro (los DWORD van como int con signo).</summary>
        static object Coerce(object v, RegistryValueKind kind)
        {
            if (v is bool) v = (bool)v ? 1 : 0;
            switch (kind)
            {
                case RegistryValueKind.DWord: return unchecked((int)(Convert.ToInt64(v) & 0xFFFFFFFFL));
                case RegistryValueKind.QWord: return Convert.ToInt64(v);
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString: return Convert.ToString(v);
                default: return v;
            }
        }

        /// <summary>Compara números por valor (DWORD sin signo), y si no, texto sin distinguir mayúsculas.</summary>
        static bool Eq(object cur, object want)
        {
            if (cur == null || want == null) return cur == null && want == null;
            var cb = cur as byte[]; var wb = want as byte[];
            if (cb != null || wb != null) return cb != null && wb != null && cb.SequenceEqual(wb);
            if (cur is bool || want is bool)
            {
                Func<object, bool?> b = o => o is bool ? (bool?)(bool)o : null;
                long n;
                bool? x = b(cur) ?? (long.TryParse(Convert.ToString(cur), out n) ? (bool?)(n != 0) : null);
                bool? y = b(want) ?? (long.TryParse(Convert.ToString(want), out n) ? (bool?)(n != 0) : null);
                return x.HasValue && x == y;
            }
            long a, c;
            if (long.TryParse(Convert.ToString(cur), out a) && long.TryParse(Convert.ToString(want), out c))
                return (a & 0xFFFFFFFFL) == (c & 0xFFFFFFFFL) || a == c;
            return string.Equals(Convert.ToString(cur), Convert.ToString(want), StringComparison.OrdinalIgnoreCase);
        }

        // ---- Lecturas (una pasada por análisis) ----

        class Reading { public object V; public bool Present; public bool Mixed; public bool Unknown; }

        static Dictionary<string, int[]> powerCache;        // guid -> [CA, CC]
        static Dictionary<string, bool> taskCache;
        static bool? battery, hybrid;

        static void ResetCaches() { powerCache = null; taskCache = null; }

        static Reading ReadReg(OT t)
        {
            if (t.PerSub)
            {
                var vals = new List<object>();
                int missing = 0;
                string parent = t.Paths[0];
                foreach (var s in SubKeys(parent))
                {
                    object v = RegGet(parent + "\\" + s, t.Name);
                    if (v == null) missing++; else vals.Add(v);
                }
                // Solo cuenta como presente si todas las interfaces tienen el mismo valor
                if (vals.Count == 0 || missing > 0 || vals.Any(v => !Eq(v, vals[0]))) return new Reading();
                return new Reading { V = vals[0], Present = true };
            }
            var paths = t.Paths.OrderByDescending(p => IsMachine(p)).ToList();
            if (t.Name == null)
                return paths.Any(KeyExists) ? new Reading { Present = true } : new Reading();
            object raw = null;
            foreach (var p in paths) { raw = RegGet(p, t.Name); if (raw != null) break; }
            if (raw == null) return new Reading();
            if (t.Composite != null)
            {
                foreach (var e in Convert.ToString(raw).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = e.IndexOf('=');
                    if (eq > 0 && string.Equals(e.Substring(0, eq), t.Composite, StringComparison.OrdinalIgnoreCase))
                        return new Reading { V = e.Substring(eq + 1), Present = true };
                }
                return new Reading();
            }
            if (t.ListItem != null)
            {
                var items = ListItems(Convert.ToString(raw), t.ListPrefix);
                if (items != null) return new Reading { V = items.Contains(t.ListItem, StringComparer.OrdinalIgnoreCase), Present = true };
                var only = ListItems(Convert.ToString(raw), "showonly:");
                if (only != null) return new Reading { V = !only.Contains(t.ListItem, StringComparer.OrdinalIgnoreCase), Present = true };
                return new Reading { V = false, Present = true };
            }
            if (t.FlagMask != 0)
            {
                long f;
                if (!long.TryParse(Convert.ToString(raw), out f)) return new Reading();
                return new Reading { V = (f & t.FlagMask) == t.FlagMask, Present = true };
            }
            var blob = raw as byte[];
            if (t.BitMask != 0 && t.ByteIndex >= 0)
                return blob != null && blob.Length > t.ByteIndex ? new Reading { V = (blob[t.ByteIndex] & t.BitMask) == t.BitMask, Present = true } : new Reading();
            if (t.ByteOnly && t.ByteIndex >= 0)
                return blob != null && blob.Length > t.ByteIndex ? new Reading { V = (int)blob[t.ByteIndex], Present = true } : new Reading();
            return new Reading { V = raw, Present = true };
        }

        static List<string> ListItems(string value, string prefix)
        {
            if (value == null || !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            return value.Substring(prefix.Length).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        static Reading ReadTask(OT t)
        {
            if (taskCache == null) taskCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            bool en;
            if (!taskCache.TryGetValue(t.Task, out en))
            {
                var st = WinTweaks.TaskStatesPublic(new[] { t.Task });
                if (!st.TryGetValue(t.Task, out en)) return new Reading();
                taskCache[t.Task] = en;
            }
            return new Reading { V = en, Present = true };
        }

        static Reading Read(OT t)
        {
            try
            {
                switch (t.K)
                {
                    case 'R': return ReadReg(t);
                    case 'T': return ReadTask(t);
                }
            }
            catch { return new Reading { Unknown = true }; }   // error de lectura: estado desconocido (no «no presente»)
            return new Reading();
        }

        /// <summary>Índice del estado actual: el primero cuyo valor encaja en todos sus destinos; si no, el de reserva.</summary>
        static int Match(OSet s, Func<OT, Reading> read)
        {
            int fallback = -1;
            var cache = new Dictionary<string, Reading>();
            for (int i = 0; i < s.S.Length; i++)
            {
                var st = s.S[i];
                if (st.Fallback) fallback = i;
                bool any = false, all = true;
                foreach (var kv in st.Set)
                {
                    var t = s.T.FirstOrDefault(x => x.Key == kv.Key);
                    if (t == null || !Active(t) || t.ApplyOnly) continue;
                    any = true;
                    Reading r;
                    if (!cache.TryGetValue(t.Key, out r)) cache[t.Key] = r = read(t);
                    if (r.Unknown) return -1;
                    if (!Accepts(kv.Value, r)) { all = false; break; }
                }
                if (any && all) return i;
            }
            return fallback;
        }

        static bool Accepts(OV v, Reading r)
        {
            if (r.Mixed || r.Unknown) return false;
            if (!r.Present) return v.AbsentOk;
            if (v.AnyPresent) return true;
            return v.Acc.Any(a => Eq(r.V, a));
        }

        // ---- Energía (powercfg) ----

        static string Sys(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        /// <summary>Lee de una vez todas las opciones del plan activo (incluidas las ocultas) con «powercfg /qh».</summary>
        static void LoadPower()
        {
            if (powerCache != null) return;
            powerCache = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string o;
                Proc.Run(Sys("powercfg.exe"), "/qh SCHEME_CURRENT", out o, 30000);
                string cur = null;
                var hex = new List<int>();
                Action flush = () =>
                {
                    if (cur != null && hex.Count >= 2) powerCache[cur] = new[] { hex[hex.Count - 2], hex[hex.Count - 1] };
                };
                foreach (var raw in (o ?? "").Split('\n'))
                {
                    string line = raw.Trim();
                    var g = Regex.Match(line, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                    // Cada opción empieza con su GUID; dentro, las dos últimas cifras «0x…» son el valor con corriente y con batería
                    if (g.Success && !line.Contains("0x"))
                    {
                        flush();
                        cur = g.Groups[1].Value.ToLowerInvariant();
                        hex.Clear();
                        continue;
                    }
                    var h = Regex.Match(line, @":\s*0x([0-9a-fA-F]+)\s*$");
                    if (h.Success && cur != null) hex.Add(unchecked((int)Convert.ToUInt32(h.Groups[1].Value, 16)));
                }
                flush();
            }
            catch (Exception ex) { Log.Write("Optimizaciones: no se pudo leer powercfg: " + ex.Message); }
        }

        static int? PowerValue(OT t, bool ac)
        {
            LoadPower();
            int[] v;
            return powerCache.TryGetValue(t.Guid.ToLowerInvariant(), out v) ? (int?)v[ac ? 0 : 1] : null;
        }

        static bool PowerExists(OT t) { LoadPower(); return powerCache.ContainsKey(t.Guid.ToLowerInvariant()); }

        static void PowerWrite(OT t, bool ac, int value)
        {
            Cmd("powercfg.exe", (ac ? "/setacvalueindex" : "/setdcvalueindex") + " SCHEME_CURRENT " + t.Sub + " " + t.Guid + " " + value);
        }

        static int UnitFactor(string u)
        {
            switch ((u ?? "").ToLowerInvariant()) { case "minutes": return 60; case "hours": return 3600; default: return 1; }
        }

        /// <summary>Máximo que se puede escribir: el del catálogo, sin desbordar al pasar a la unidad de Windows (minutos → segundos).</summary>
        public static int NumMax(OSet d)
        {
            var pt = d.T.First(t => t.K == 'P');
            return (int)Math.Min(d.NMax, (long)int.MaxValue * UnitFactor(pt.Units) / UnitFactor(d.NUnits));
        }

        static string UnitText(string u)
        {
            switch ((u ?? "").ToLowerInvariant())
            {
                case "minutes": return "min";
                case "hours": return "h";
                case "seconds": return "s";
                case "milliseconds": return "ms";
                default: return u ?? "";
            }
        }

        public static bool HasBattery()
        {
            if (!battery.HasValue)
            {
                try { battery = (System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0; }
                catch { battery = false; }
            }
            return battery.Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_CAPABILITIES
        {
            [MarshalAs(UnmanagedType.U1)] public bool PowerButtonPresent, SleepButtonPresent, LidPresent, SystemS1, SystemS2, SystemS3, SystemS4, SystemS5, HiberFilePresent, FullWake, VideoDimPresent, ApmPresent, UpsPresent, ThermalControl, ProcessorThrottle;
            public byte ProcessorMinThrottle, ProcessorMaxThrottle;
            [MarshalAs(UnmanagedType.U1)] public bool FastSystemS4;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public byte[] spare2;
            [MarshalAs(UnmanagedType.U1)] public bool DiskSpinDown;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] spare3;
            [MarshalAs(UnmanagedType.U1)] public bool SystemBatteriesPresent, BatteriesAreShortTerm;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 36)] public byte[] BatteryScale;
            public int AcOnLineWake, SoftLidWake, RtcWake, MinDeviceWakeState, DefaultLowLatencyWake;
        }

        [DllImport("powrprof.dll")]
        static extern bool GetPwrCapabilities(out SYSTEM_POWER_CAPABILITIES caps);

        /// <summary>La suspensión híbrida necesita suspensión (S1–S3) e hibernación (S4).</summary>
        static bool HybridCapable()
        {
            if (!hybrid.HasValue)
            {
                try { SYSTEM_POWER_CAPABILITIES c; hybrid = GetPwrCapabilities(out c) && (c.SystemS1 || c.SystemS2 || c.SystemS3) && c.SystemS4 && c.HiberFilePresent; }
                catch { hybrid = false; }
            }
            return hybrid.Value;
        }

        // ---- Planes de energía ----

        public class Plan { public string Guid, Name; }

        public static List<Plan> Plans()
        {
            var l = new List<Plan>();
            string o;
            Proc.Run(Sys("powercfg.exe"), "/list", out o);
            foreach (Match m in Regex.Matches(o ?? "", @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\(([^)]*)\)"))
                l.Add(new Plan { Guid = m.Groups[1].Value.ToLowerInvariant(), Name = m.Groups[2].Value.Trim() });
            return l;
        }

        static string ActivePlan()
        {
            string o;
            Proc.Run(Sys("powercfg.exe"), "/getactivescheme", out o);
            var m = Regex.Match(o ?? "", @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value.ToLowerInvariant() : "";
        }

        // ---- DNS ----

        /// <summary>Adaptadores con salida a internet (Ethernet y Wi‑Fi con puerta de enlace) a los que se aplica el DNS.
        /// Los adaptadores virtuales sin puerta de enlace (VirtualBox, Hyper‑V) no cuentan.</summary>
        static List<NetworkInterface> DnsAdapters()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                             n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet || n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT) &&
                            n.Supports(NetworkInterfaceComponent.IPv4) &&
                            n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
                .ToList();
        }

        const string TcpIf = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";

        static string[] StaticDns(NetworkInterface n)
        {
            string v = Convert.ToString(RegGet(TcpIf + n.Id, "NameServer") ?? "");
            return v.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static int MatchDns(OSet s)
        {
            var ads = DnsAdapters();
            if (ads.Count == 0) return -1;
            var cur = ads.Select(StaticDns).ToList();
            for (int i = 0; i < s.S.Length; i++)
            {
                OV p, q;
                s.S[i].Set.TryGetValue("primary", out p);
                s.S[i].Set.TryGetValue("secondary", out q);
                bool auto = p == null || p.Delete;
                if (auto ? cur.All(c => c.Length == 0)
                         : cur.All(c => c.Length >= 1 && Eq(c[0], p.W) && (q == null || q.Delete || (c.Length >= 2 && Eq(c[1], q.W)))))
                    return i;
            }
            return -1;
        }

        static void ApplyDns(OS st)
        {
            OV p, q;
            st.Set.TryGetValue("primary", out p);
            st.Set.TryGetValue("secondary", out q);
            foreach (var n in DnsAdapters())
            {
                int idx = n.GetIPProperties().GetIPv4Properties().Index;
                if (p == null || p.Delete) Cmd("netsh.exe", "interface ipv4 set dnsservers name=" + idx + " source=dhcp");
                else
                {
                    Cmd("netsh.exe", "interface ipv4 set dnsservers name=" + idx + " source=static address=" + p.W + " register=primary validate=no");
                    if (q != null && !q.Delete) Cmd("netsh.exe", "interface ipv4 add dnsservers name=" + idx + " address=" + q.W + " index=2 validate=no");
                }
            }
            string o; Proc.Run(Sys("ipconfig.exe"), "/flushdns", out o);
        }

        // ---- Ejecutar ----

        static void Cmd(string exe, string args, int timeout = 60000)
        {
            string o;
            int code = Proc.Run(Sys(exe), args, out o, timeout);
            Log.Write("Optimizaciones: " + exe + " " + args + " → código " + code);
            if (code != 0) throw new Exception(exe + " devolvió el código " + code + ". " + (o ?? "").Trim());
        }

        static void RunPs(string script)
        {
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ErrorActionPreference='Stop'; " + script));
            string o;
            int code = Proc.Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, out o, 120000);
            Log.Write("Optimizaciones: PowerShell «" + (script.Length > 80 ? script.Substring(0, 80) + "…" : script) + "» → código " + code);
            if (code != 0) throw new Exception("PowerShell devolvió el código " + code + ". " + (o ?? "").Trim());
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SystemParametersInfo(uint action, uint uiParam, IntPtr pvParam, uint winIni);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        static void Broadcast()
        {
            IntPtr r;
            SendMessageTimeout((IntPtr)0xffff, 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, null, 0x0002, 3000, out r);
            SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Policy", 0x0002, 3000, out r);
        }

        /// <summary>«acción:0|1 …»: aplica al momento efectos que Windows lee por SystemParametersInfo.</summary>
        static void ApplySpi(string spi, bool save = true)
        {
            if (string.IsNullOrEmpty(spi)) return;
            foreach (var part in spi.Split(' '))
            {
                var p = part.Split(':');
                uint action = uint.Parse(p[0]);
                bool on = p[1] == "1";
                uint flags = save ? 0x01u | 0x02u : 0x02u;   // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
                if (action == 0x0049) continue;    // la animación de minimizar usa una estructura: queda para el próximo inicio de sesión
                if (action == 0x0025 || action == 0x004B) SystemParametersInfo(action, on ? 1u : 0u, IntPtr.Zero, flags);
                else SystemParametersInfo(action, 0, (IntPtr)(on ? 1 : 0), flags);
            }
        }

        /// <summary>Tras «Deshacer»: aplica al momento lo que ya está en el registro, sin volver a escribirlo.</summary>
        static void ApplyLive(OSet d)
        {
            if (d.S.Any(x => x.Spi != null))
            {
                int i = Match(d, Read);
                if (i >= 0) ApplySpi(d.S[i].Spi, false);
            }
            foreach (var t in d.T.Where(x => x.Msg))
            {
                object v = RegGet(t.Paths[0], t.Name);
                SystemParametersInfo(0x2017 /* SPI_SETMESSAGEDURATION */, 0, (IntPtr)(v is int ? (int)v : 5), 0x02);   // 5 s = valor de Windows
            }
        }

        // ---- Escrituras ----

        const string SvcPrefix = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\";
        static readonly HashSet<string> svcSkipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Destino «Start» bajo ...\Services\X (no vale cualquier valor de esa rama).</summary>
        static bool IsSvcStart(string path, string name)
        {
            return string.Equals(name, "Start", StringComparison.OrdinalIgnoreCase)
                && path.StartsWith(SvcPrefix, StringComparison.OrdinalIgnoreCase) && path.IndexOf("\\", SvcPrefix.Length, StringComparison.Ordinal) < 0;
        }

        /// <summary>Servicio que no existe en este equipo: escribir su «Start» crearía una clave de servicio basura.</summary>
        static bool MissingSvc(string path, string name)
        {
            return IsSvcStart(path, name) && !KeyExists(path);
        }

        static void WriteReg(OT t, OV v)
        {
            object payload = v.Delete ? null : v.W;
            if (t.PerSub)
            {
                foreach (var s in SubKeys(t.Paths[0]))
                {
                    string p = t.Paths[0] + "\\" + s;
                    if (payload == null) RegDel(p, t.Name); else RegSet(p, t.Name, payload, t.Type);
                }
                return;
            }
            foreach (var path in t.Paths)
            {
                if (MissingSvc(path, t.Name))
                {
                    if (svcSkipped.Add(path)) Log.Write("Optimizaciones: el servicio no existe en este equipo, se omite: " + path);
                    continue;
                }
                if (t.Name == null)
                {
                    string sub; var root = Hive(path, out sub);
                    if (payload == null) root.DeleteSubKeyTree(sub, false); else using (root.CreateSubKey(sub)) { }
                    continue;
                }
                object cur = RegGet(path, t.Name);
                if (t.Composite != null)
                {
                    var entries = Convert.ToString(cur ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(e => !e.StartsWith(t.Composite + "=", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (payload != null) entries.Add(t.Composite + "=" + payload);
                    if (entries.Count == 0) RegDel(path, t.Name);
                    else RegSet(path, t.Name, string.Join(";", entries) + ";", RegistryValueKind.String);
                }
                else if (t.ListItem != null)
                {
                    bool present = payload is bool && (bool)payload;
                    string s = cur as string;
                    var only = s != null && !s.StartsWith(t.ListPrefix, StringComparison.OrdinalIgnoreCase) ? ListItems(s, "showonly:") : null;
                    if (only != null)
                    {
                        only.RemoveAll(i => string.Equals(i, t.ListItem, StringComparison.OrdinalIgnoreCase));
                        if (!present) only.Add(t.ListItem);
                        if (only.Count > 0) RegSet(path, t.Name, "showonly:" + string.Join(";", only), t.Type);
                        continue;
                    }
                    var items = s == null ? new List<string>() : (ListItems(s, t.ListPrefix) ?? new List<string>());
                    items.RemoveAll(i => string.Equals(i, t.ListItem, StringComparison.OrdinalIgnoreCase));
                    if (present) items.Add(t.ListItem);
                    if (items.Count == 0) { if (s != null) RegDel(path, t.Name); }
                    else RegSet(path, t.Name, t.ListPrefix + string.Join(";", items), t.Type);
                }
                else if (t.FlagMask != 0)
                {
                    long f;
                    if (!long.TryParse(Convert.ToString(cur), out f)) f = t.FlagBase;
                    bool set = payload is bool && (bool)payload;
                    f = set ? f | (uint)t.FlagMask : f & ~(long)t.FlagMask;
                    RegSet(path, t.Name, f.ToString(), t.Type);
                }
                else if (t.ByteIndex >= 0)
                {
                    var blob = cur as byte[];
                    if (blob == null || blob.Length <= t.ByteIndex) throw new Exception("El valor «" + t.Name + "» no tiene el formato esperado.");
                    blob = (byte[])blob.Clone();
                    if (t.BitMask != 0)
                    {
                        bool set = payload is bool && (bool)payload;
                        blob[t.ByteIndex] = (byte)(set ? blob[t.ByteIndex] | t.BitMask : blob[t.ByteIndex] & ~t.BitMask);
                    }
                    else blob[t.ByteIndex] = Convert.ToByte(payload);
                    RegSet(path, t.Name, blob, RegistryValueKind.Binary);
                }
                else if (payload == null) RegDel(path, t.Name);
                else if (IsSvcStart(path, t.Name)) SvcStartSet(path, Convert.ToInt32(payload));
                else RegSet(path, t.Name, payload, t.Type);
            }
            if (t.Msg && payload != null)
                SystemParametersInfo(0x2017 /* SPI_SETMESSAGEDURATION */, 0, (IntPtr)Convert.ToInt32(payload), 0x03);
            SyncService(t);
        }

        /// <summary>Si el valor es el tipo de inicio de un servicio, también se cambia en el administrador de servicios (efecto inmediato).</summary>
        static void SyncService(OT t)
        {
            if (t.Name != "Start") return;
            foreach (var path in t.Paths)
            {
                var m = Regex.Match(path, @"\\Services\\([^\\]+)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                object v = RegGet(path, "Start");
                if (!(v is int)) continue;
                int start = (int)v;
                string mode = start == 2 ? "auto" : start == 3 ? "demand" : start == 4 ? "disabled" : null;
                if (mode == null) continue;
                string o;
                int code = Proc.Run(Sys("sc.exe"), "config \"" + m.Groups[1].Value + "\" start= " + mode, out o);
                Log.Write("Optimizaciones: sc config " + m.Groups[1].Value + " start= " + mode + " → código " + code);
            }
        }

        static void WriteTask(OT t, OV v)
        {
            bool enable = v.W is bool && (bool)v.W;
            dynamic svc = WinTweaks.TaskServicePublic();
            dynamic task = WinTweaks.GetTaskPublic(svc, t.Task);
            if (task == null) return;
            task.Enabled = enable;
            Log.Write("Optimizaciones: tarea " + t.Task + (enable ? " habilitada" : " deshabilitada"));
        }

        // ---- Copia del valor original (ajustes.ini: optim.orig.<id>) ----

        static string OrigKey(string id) { return "optim.orig." + id; }
        static string DoneKey(string id) { return "optim.hecho." + id; }

        static string B64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")); }
        static string UnB64(string s) { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }

        static string Snap(string path, string name)
        {
            string sub; var root = Hive(path, out sub);
            using (var k = root.OpenSubKey(sub))
            {
                object v = k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return "R\t" + path + "\t" + name + "\t-";
                var kind = k.GetValueKind(name);
                byte[] raw = v as byte[] ?? Encoding.UTF8.GetBytes(v is string[] ? string.Join("\0", (string[])v) : Convert.ToString(v));
                return "R\t" + path + "\t" + name + "\t" + (int)kind + "\t" + Convert.ToBase64String(raw);
            }
        }

        /// <summary>Guarda el estado previo a la app de todo lo que toca el ajuste (solo la primera vez).</summary>
        static void SaveOriginal(OSet s)
        {
            if (Settings.Has(OrigKey(s.Id))) return;
            var parts = new List<string>();
            if (s.Special == "plan") parts.Add("PL\t" + ActivePlan());
            else if (s.Special == "restore") parts.Add("RS\t" + (RestoreEnabled() ? "1" : "0"));
            else if (s.Special == "dns")
                foreach (var n in DnsAdapters()) parts.Add("DN\t" + n.GetIPProperties().GetIPv4Properties().Index + "\t" + string.Join(",", StaticDns(n)));
            foreach (var t in s.T.Where(Active))
            {
                if (t.K == 'R')
                {
                    if (t.PerSub) foreach (var sk in SubKeys(t.Paths[0])) parts.Add(Snap(t.Paths[0] + "\\" + sk, t.Name));
                    else if (t.Name == null) foreach (var p in t.Paths) parts.Add("K\t" + p + "\t" + (KeyExists(p) ? "1" : "0"));
                    else foreach (var p in t.Paths) parts.Add(Snap(p, t.Name));
                }
                else if (t.K == 'P')
                {
                    int? a = PowerValue(t, true), c = PowerValue(t, false);
                    if (a.HasValue && c.HasValue) parts.Add("P\t" + t.Sub + "\t" + t.Guid + "\t" + a + "\t" + c);
                }
                else if (t.K == 'T')
                {
                    var r = ReadTask(t);
                    if (r.Present) parts.Add("T\t" + t.Task + "\t" + ((bool)r.V ? "1" : "0"));
                }
            }
            Settings.PutList(OrigKey(s.Id), parts.Select(B64));
        }

        public static bool HasOriginal(string id) { return Settings.Has(OrigKey(id)); }

        /// <summary>Vuelve exactamente a lo que había antes de que la app tocara el ajuste.</summary>
        public static void RestoreOriginal(string id)
        {
            var s = Find(id);
            var parts = Settings.GetList(OrigKey(id)).Select(UnB64).ToList();
            bool power = false;
            foreach (var e in parts)
            {
                var f = e.Split('\t');
                switch (f[0])
                {
                    case "R":
                        if (f[3] == "-") RegDel(f[1], f[2]);
                        else
                        {
                            var kind = (RegistryValueKind)int.Parse(f[3]);
                            byte[] raw = Convert.FromBase64String(f[4]);
                            string txt = Encoding.UTF8.GetString(raw);
                            object val = kind == RegistryValueKind.Binary || kind == RegistryValueKind.None ? (object)raw
                                       : kind == RegistryValueKind.DWord ? (object)int.Parse(txt)
                                       : kind == RegistryValueKind.QWord ? (object)long.Parse(txt)
                                       : kind == RegistryValueKind.MultiString ? (object)txt.Split('\0') : txt;
                            if (val is int && IsSvcStart(f[1], f[2])) SvcStartSet(f[1], (int)val);
                            else
                            {
                                string sub; var root = Hive(f[1], out sub);
                                using (var k = root.CreateSubKey(sub)) k.SetValue(f[2], val, kind);
                            }
                        }
                        if (f[2] == "Start") SyncService(new OT { Name = "Start", Paths = new[] { f[1] } });
                        break;
                    case "K":
                        { string sub; var root = Hive(f[1], out sub); if (f[2] == "1") using (root.CreateSubKey(sub)) { } else root.DeleteSubKeyTree(sub, false); }
                        break;
                    case "P":
                        Cmd("powercfg.exe", "/setacvalueindex SCHEME_CURRENT " + f[1] + " " + f[2] + " " + f[3]);
                        Cmd("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT " + f[1] + " " + f[2] + " " + f[4]);
                        power = true;
                        break;
                    case "T":
                        WriteTask(new OT { Task = f[1] }, new OV { W = f[2] == "1" });
                        break;
                    case "PL":
                        if (f[1].Length > 0) Cmd("powercfg.exe", "/setactive " + f[1]);
                        break;
                    case "RS":
                        RunPs((f[1] == "1" ? "Enable" : "Disable") + "-ComputerRestore -Drive \"$env:SystemDrive\\\"");
                        break;
                    case "DN":
                        if (f[2].Length == 0) Cmd("netsh.exe", "interface ipv4 set dnsservers name=" + f[1] + " source=dhcp");
                        else
                        {
                            var ips = f[2].Split(',');
                            Cmd("netsh.exe", "interface ipv4 set dnsservers name=" + f[1] + " source=static address=" + ips[0] + " register=primary validate=no");
                            for (int i = 1; i < ips.Length; i++) Cmd("netsh.exe", "interface ipv4 add dnsservers name=" + f[1] + " address=" + ips[i] + " index=" + (i + 1) + " validate=no");
                        }
                        break;
                }
            }
            if (power) Cmd("powercfg.exe", "/setactive SCHEME_CURRENT");
            if (s != null) ApplyLive(s);
            if (s != null && s.Notify) Broadcast();
            Settings.Put(OrigKey(id), null);
            Unkeep(id);
            if (s != null) try { ReleaseOverlaps(RegValuesOf(s), id); WinTweaks.ReleaseOverlaps(RegValuesOf(s)); } catch (Exception ex) { Log.Write("Optimizaciones: no se pudo soltar Ajustes: " + ex.Message); }
            Settings.Put(DoneKey(id), "original|" + DateTime.Now.ToString("d/M/yyyy HH:mm"));
            Log.Write("Optimizaciones: «" + (s != null ? s.Name : id) + "» vuelto al valor original");
            ResetCaches();
        }

        // ---- Mantener (lo comprueba el vigilante) ----

        /// <summary>Opciones cambiadas desde la app que el vigilante vuelve a poner si algo las deshace: «id=etiqueta».</summary>
        public const string KeepKey = "optim.mantener";

        /// <summary>Solo registro, servicios y tareas. Fuera: energía y plan (cambian a propósito), DNS (depende de la red)
        /// y Protección del sistema.</summary>
        static bool Guardable(OSet d)
        {
            return d != null && d.Special == null && !d.Power && !d.IsNumeric && !d.Hidden && d.T.Any(t => t.K == 'R' || t.K == 'T')
                && !Settings.GetList(NoGuardKey).Contains(d.Id);
        }

        /// <summary>Opciones que algo del equipo (directivas de la empresa…) impone y deshace una y otra vez: no se
        /// vigilan para no pelear con ello. Lista de ids en ajustes.ini.</summary>
        public const string NoGuardKey = "optim.noVigilar";

        static void Keep(OSet d, string label)
        {
            if (!Guardable(d)) return;
            var l = Settings.GetList(KeepKey).Where(x => !x.StartsWith(d.Id + "=")).ToList();
            l.Add(d.Id + "=" + label);
            Settings.PutList(KeepKey, l);
        }

        static void Unkeep(string id)
        {
            var l = Settings.GetList(KeepKey);
            var n = l.Where(x => !x.StartsWith(id + "=")).ToList();
            if (n.Count != l.Count) Settings.PutList(KeepKey, n);
        }

        static string KeptLabel(string id)
        {
            var e = Settings.GetList(KeepKey).FirstOrDefault(x => x.StartsWith(id + "="));
            return e == null ? null : e.Substring(id.Length + 1);
        }

        public static int KeptCount() { return Settings.GetList(KeepKey).Count; }

        /// <summary>Al pasar los datos a otro usuario: olvida las opciones solo del usuario (todo en HKCU) que se adoptaron
        /// sin que el usuario las cambiara (sin optim.hecho). Las cambiadas desde la app se mantienen.</summary>
        public static int ForgetAdoptedUserOptions()
        {
            var l = Settings.GetList(KeepKey);
            var n = new List<string>();
            foreach (var e in l)
            {
                int eq = e.IndexOf('=');
                var d = eq > 0 ? Find(e.Substring(0, eq)) : null;
                bool userOnly = d != null && d.T.Count() > 0 && d.T.All(t => t.K == 'R' && t.Paths.All(p => !IsMachine(p)));
                if (userOnly && !Settings.Has(DoneKey(d.Id))) continue;
                n.Add(e);
            }
            if (n.Count != l.Count) Settings.PutList(KeepKey, n);
            return l.Count - n.Count;
        }

        /// <summary>Claves del registro de las opciones mantenidas. «*» delante = vigilar también las subclaves.</summary>
        public static List<string> GuardedRegistryKeys()
        {
            var res = new List<string>();
            foreach (var e in Settings.GetList(KeepKey))
            {
                int eq = e.IndexOf('=');
                var d = eq > 0 ? Find(e.Substring(0, eq)) : null;
                if (d == null) continue;
                foreach (var t in d.T.Where(x => x.K == 'R'))
                    foreach (var path in t.Paths) res.Add((t.PerSub || t.Name == null ? "*" : "") + path);
            }
            return res;
        }

        static readonly Dictionary<string, int> guardHits = new Dictionary<string, int>();

        /// <summary>true mientras el vigilante repone: esos cambios no son decisiones del usuario y no sueltan nada de otras listas.</summary>
        [ThreadStatic] static bool guarding;

        static bool PathOverlap(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
                || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Valores de registro («RUTA\Nombre»; solo la ruta si es toda la clave) que escriben los destinos de una opción.</summary>
        static List<string> RegValuesOf(OSet d)
        {
            var res = new List<string>();
            foreach (var t in d.T.Where(x => x.K == 'R'))
                foreach (var p in t.Paths) res.Add(t.Name == null || t.PerSub ? p : p + "\\" + t.Name);
            return res;
        }

        /// <summary>Otra parte de la app cambió estos valores: las opciones de Optimizaciones que los usan dejan de mantenerse
        /// (la decisión más reciente manda; el vigilante adopta el estado nuevo en su siguiente pasada).</summary>
        internal static void ReleaseOverlaps(IEnumerable<string> regValues, string exceptId = null)
        {
            try
            {
                var vals = regValues.ToList();
                var list = Settings.GetList(KeepKey);
                var n = new List<string>();
                foreach (var e in list)
                {
                    int eq = e.IndexOf('=');
                    var d = eq > 0 ? Find(e.Substring(0, eq)) : null;
                    if (d != null && d.Id != exceptId && RegValuesOf(d).Any(m => vals.Any(v => PathOverlap(m, v))))
                    { Log.Write("Optimizaciones: «" + d.Name + "» deja de mantenerse porque se cambió desde otra parte de la app."); continue; }
                    n.Add(e);
                }
                if (n.Count != list.Count) Settings.PutList(KeepKey, n);
            }
            catch (Exception ex) { Log.Write("Optimizaciones: no se pudo soltar lo solapado: " + ex.Message); }
        }

        /// <summary>
        /// Pasada del vigilante: vuelve a poner las opciones de «optim.mantener» que algo haya cambiado
        /// (una actualización, Windows…). Si una se deshace más de 3 veces en la sesión, se deja y se anota.
        /// </summary>
        public static List<string> Guard()
        {
            var res = new List<string>();
            Defs(); Migrate();
            var keep = Settings.GetList(KeepKey);
            ResetCaches();
            foreach (var e in keep)
            {
                int eq = e.IndexOf('=');
                if (eq <= 0) continue;
                string id = e.Substring(0, eq), label = e.Substring(eq + 1);
                var d = Find(id);
                if (!Guardable(d) || !InBuilds(d.Builds)) continue;
                int want = Array.FindIndex(d.S, x => x.Label == label);
                if (want < 0) continue;
                try
                {
                    // Si depende de otra opción que no está en el estado necesario, no tiene efecto: no se toca
                    if (d.WhenId != null) { string pl = CurrentLabel(d.WhenId); if (pl == null || !d.WhenLabels.Contains(pl)) continue; }
                    if (Match(d, Read) == want) continue;
                }
                catch { continue; }   // no se puede leer: no se toca
                int hits;
                guardHits.TryGetValue(id, out hits);
                guardHits[id] = hits + 1;
                if (hits >= 3)
                {
                    if (hits == 3) Log.Write("Vigilante: «" + d.Name + "» se ha deshecho varias veces en esta sesión; se deja hasta el próximo inicio de sesión.");
                    continue;
                }
                try
                {
                    guarding = true;
                    try { Apply(id, want); } finally { guarding = false; }
                    ResetCaches();
                    res.Add(d.Name + " → " + label + (Match(d, Read) == want ? "" : " (no se pudo)"));
                }
                catch (Exception ex) { Log.Write("Vigilante: no se pudo volver a poner «" + d.Name + "»: " + ex.Message); }
            }
            ResetCaches();
            AdoptCurrent();
            return res;
        }

        /// <summary>Apunta el estado actual (conocido) de las opciones que aún no se vigilaban. No aplica nada. Devuelve cuántas añadió.</summary>
        static int AdoptCurrent()
        {
            var list = Settings.GetList(KeepKey);
            var known = new HashSet<string>(list.Select(x => { int q = x.IndexOf('='); return q > 0 ? x.Substring(0, q) : x; }));
            int added = 0;
            foreach (var d in Defs())
            {
                if (known.Contains(d.Id)) continue;
                try
                {
                    if (!Guardable(d) || !InBuilds(d.Builds) || !ExistsHere(d)) continue;
                    if (d.WhenId != null) { string pl = CurrentLabel(d.WhenId); if (pl == null || !d.WhenLabels.Contains(pl)) continue; }
                    int idx = Match(d, Read);
                    if (idx < 0) continue;
                    list.Add(d.Id + "=" + d.S[idx].Label);
                    known.Add(d.Id);
                    added++;
                }
                catch { }
            }
            if (added > 0)
            {
                Settings.PutList(KeepKey, list);
                Log.Write("Vigilante: se mantiene el estado actual de " + added + " opciones de Optimizaciones que aún no se vigilaban.");
            }
            return added;
        }

        // ---- Especiales ----

        static bool RestoreEnabled()
        {
            object v = RegGet(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "RPSessionInterval");
            return v is int && (int)v == 1;
        }

        static bool NeedsAdmin(OSet s)
        {
            if (s.Special != null) return true;
            if (s.S.Any(x => x.Scripts != null && x.Scripts.Length > 0)) return true;
            return s.T.Any(t => t.K != 'R' || t.Paths.Any(IsMachine));
        }

        // ---- API para la interfaz ----

        static List<OptPlan> planCache;
        class OptPlan { public string Guid, Name; }

        /// <summary>Estado de cada ajuste del catálogo, agrupado por categoría y grupo.</summary>
        public static Dictionary<string, List<OptGroup>> Scan()
        {
            ResetCaches();
            LoadPower();
            bool admin = Proc.IsAdmin;
            var items = new List<OptItem>();
            var all = Defs();
            int done = 0;
            var states = new Dictionary<string, string>();   // id -> etiqueta actual (para «Depende de»)
            foreach (var d in all)
            {
                Work.Step(++done, all.Count);
                var it = Build(d, admin);
                if (it != null && it.Kind != "num" && it.Kind != "power" && it.SelectedIndex >= 0 && d.Special != "plan") states[d.Id] = d.S[it.SelectedIndex].Label;
                else if (d.Hidden)
                {
                    int i = Match(d, Read);
                    if (i >= 0) states[d.Id] = d.S[i].Label;
                }
                if (it != null && !d.Hidden) items.Add(it);
            }
            // Ajustes que dependen de otro (p. ej. el sonido de las notificaciones depende de «Mostrar notificaciones»)
            foreach (var it in items.Where(x => x.Def.WhenId != null))
            {
                string cur;
                Gate(it, states.TryGetValue(it.Def.WhenId, out cur) ? cur : null);
            }
            var res = new Dictionary<string, List<OptGroup>>();
            foreach (var c in Cats)
            {
                res[c] = items.Where(i => i.Def.Cat == c)
                    .GroupBy(i => i.Def.Group ?? "General")
                    .Select(g => new OptGroup { Name = g.Key, Items = g.ToList() })
                    .ToList();
            }
            return res;
        }

        /// <summary>Bloquea una opción cuyo ajuste del que depende no está en el estado necesario.</summary>
        static void Gate(OptItem it, string parentLabel)
        {
            if (it.Def.WhenId == null || (parentLabel != null && it.Def.WhenLabels.Contains(parentLabel))) return;
            var parent = Find(it.Def.WhenId);
            it.CanChange = false;
            string where = parent == null ? "" : parent.Hidden ? " (se cambia en «Ajustes de Windows»)" : "";
            it.Note = "Solo tiene efecto si «" + (parent != null ? parent.Name : it.Def.WhenId) + "» está en «" + string.Join("» o «", it.Def.WhenLabels) + "»" + where + ".";
        }

        static string CurrentLabel(string id)
        {
            var d = Find(id);
            if (d == null) return null;
            int i = Match(d, Read);
            return i >= 0 ? d.S[i].Label : null;
        }

        /// <summary>false si el destino del ajuste no existe en este equipo (sin batería, servicio ausente, tarea inexistente...).</summary>
        static bool ExistsHere(OSet d)
        {
            if (d.NeedBattery && !HasBattery()) return false;
            if (d.NeedHybrid && !HybridCapable()) return false;
            var pt = d.T.FirstOrDefault(t => t.K == 'P');
            if (pt != null && !PowerExists(pt)) return false;
            var rt = d.T.Where(t => t.K == 'R' && !t.ApplyOnly).ToList();
            if (rt.Count > 0 && rt.All(t => !t.PerSub && t.Paths.Length > 0 && t.Paths.All(p => IsSvcStart(p, t.Name))) && rt.All(t => t.Paths.All(p => !KeyExists(p)))) return false;
            if (d.Validates && d.T.Any(t => t.K == 'T') && !d.T.Where(t => t.K == 'T').Any(t => Read(t).Present)) return false;
            return true;
        }

        /// <summary>Crea la fila de un ajuste con su estado real. null si no existe en este equipo.</summary>
        static OptItem Build(OSet d, bool admin)
        {
            if (!InBuilds(d.Builds)) return null;
            if (!ExistsHere(d)) return null;
            var pt = d.T.FirstOrDefault(t => t.K == 'P');
            var it = new OptItem { Def = d };
            bool? recOk = null;
            string recTxt = null, defTxt = null;

            if (d.Special == "plan")
            {
                var plans = Plans();
                string act = ActivePlan();
                planCache = plans.Select(p => new OptPlan { Guid = p.Guid, Name = p.Name }).ToList();
                it.Kind = "combo";
                it.Options = plans.Select(p => p.Name).ToList();
                it.SelectedIndex = plans.FindIndex(p => p.Guid == act);
            }
            else if (d.IsNumeric)
            {
                it.Kind = "num";
                it.NumUnits = UnitText(d.NUnits);
                it.HasDC = HasBattery();
                int fT = UnitFactor(pt.Units), fN = UnitFactor(d.NUnits);
                int? a = PowerValue(pt, true), c = PowerValue(pt, false);
                if (a.HasValue) it.NumAC = (a.Value * (long)fT / fN).ToString();
                if (c.HasValue) it.NumDC = (c.Value * (long)fT / fN).ToString();
                Func<int?, int?, bool> same = (cur, want) => !want.HasValue || (cur.HasValue && cur.Value * (long)fT / fN == want.Value);
                if (d.NRA.HasValue || d.NRC.HasValue) recOk = same(a, d.NRA) && (!it.HasDC || same(c, d.NRC));
                if (d.NRA.HasValue) recTxt = Fmt2(d.NRA, d.NRC, it.HasDC, it.NumUnits);
                if (d.NDA.HasValue) defTxt = Fmt2(d.NDA, d.NDC, it.HasDC, it.NumUnits);
            }
            else if (d.Power)
            {
                it.Kind = "power";
                it.HasDC = HasBattery();
                it.Options = d.S.Select(s => s.Label).ToList();
                int? a = PowerValue(pt, true), c = PowerValue(pt, false);
                it.SelectedAC = a.HasValue ? Array.FindIndex(d.S, s => s.Set["Power"].Acc.Any(x => Eq(a.Value, x))) : -1;
                it.SelectedDC = c.HasValue ? Array.FindIndex(d.S, s => s.Set["Power"].Acc.Any(x => Eq(c.Value, x))) : -1;
                int ra = Array.FindIndex(d.S, s => HasRole(s, 'R', 'A')), rc = Array.FindIndex(d.S, s => HasRole(s, 'R', 'C'));
                int da = Array.FindIndex(d.S, s => HasRole(s, 'D', 'A')), dc = Array.FindIndex(d.S, s => HasRole(s, 'D', 'C'));
                if (ra >= 0) { recOk = it.SelectedAC == ra && (!it.HasDC || it.SelectedDC == rc); recTxt = Fmt2s(d, ra, rc, it.HasDC); }
                if (da >= 0) defTxt = Fmt2s(d, da, dc, it.HasDC);
            }
            else
            {
                int idx = d.Special == "dns" ? MatchDns(d) : d.Special == "restore" ? (RestoreEnabled() ? 0 : 1) : Match(d, Read);
                var choose = d.S.Where(s => !s.DetectOnly).ToList();
                bool twoState = choose.Count == 2 && choose.Any(s => IsOnLabel(s.Label)) && choose.Any(s => IsOffLabel(s.Label));
                it.Kind = twoState ? "switch" : "combo";
                it.Options = d.S.Select(s => s.Label + (HasRole(s, 'R', ' ') ? " (recomendado)" : "")).ToList();
                it.SelectedIndex = idx;
                if (twoState)
                {
                    it.OnLabel = choose.First(x => IsOnLabel(x.Label)).Label;
                    it.OffLabel = choose.First(x => IsOffLabel(x.Label)).Label;
                    it.IsOn = idx >= 0 && IsOnLabel(d.S[idx].Label);
                    it.Unrecognized = idx < 0;
                }
                int r = Array.FindIndex(d.S, s => HasRole(s, 'R', ' ')), w = Array.FindIndex(d.S, s => HasRole(s, 'D', ' '));
                if (r >= 0) { recOk = idx == r; recTxt = d.S[r].Label; }
                if (w >= 0) defTxt = d.S[w].Label;
                if (idx < 0) { it.BadgeText = "Personalizado"; it.BadgeBrush = Theme.Warn; }
                var risk = d.S.Where(s => s.Risk != null).Select(s => s.Risk).FirstOrDefault();
                if (risk != null) it.Note = risk;
            }

            if (it.BadgeText == "")
            {
                if (recOk == true) { it.BadgeText = "Recomendado"; it.BadgeBrush = Theme.Green; }
                else if (recOk == false) { it.BadgeText = "No recomendado"; it.BadgeBrush = Theme.Warn; }
            }
            it.HasRecommendation = recOk.HasValue;
            it.IsRecommended = recOk == true;
            var info = new List<string>();
            if (recTxt != null) info.Add("Recomendado: " + recTxt);
            if (defTxt != null) info.Add("Windows trae: " + defTxt);
            it.Info = string.Join("  ·  ", info);

            var notes = new List<string>();
            if (!string.IsNullOrEmpty(it.Note)) notes.Add(it.Note);
            if (d.Advanced) notes.Add("Ajuste avanzado del procesador: cámbialo solo si sabes lo que haces.");
            if (d.Reboot) notes.Add("Se nota tras reiniciar.");
            if (d.Restart != null && d.Restart.EndsWith("Explorer")) notes.Add("Se nota al reiniciar el Explorador.");
            if (d.Special == "dns") notes.Add("Se aplica al IPv4 de los adaptadores conectados (Ethernet y Wi‑Fi). Para un DNS propio o cifrado usa la Configuración de Windows.");
            if (d.Id == "svc-teclado-tactil") notes.Add("⚠ Deshabilitado, Windows 11 no arranca ctfmon.exe al iniciar: deja de funcionar escribir en el buscador del menú Inicio (y en otras cajas de texto modernas). Recomendado: Manual.");
            if (d.Id == "svc-teclado-tactil") notes.Add("Al deshabilitarlo no se renombra TextInputHost.exe (archivo del sistema): solo se cambia el servicio.");
            if (NeedsAdmin(d) && !admin) { it.CanChange = false; notes.Insert(0, "Requiere abrir la app como administrador."); }
            if (it.Kind != "num" && it.Kind != "power" && d.Special != "plan" && it.SelectedIndex < 0 && it.Kind == "switch")
                notes.Add("El valor actual no coincide con ninguna opción (lo cambió otro programa o una directiva). Elegir una opción lo sobrescribe.");
            it.Note = string.Join(" ", notes);
            it.HasOriginal = HasOriginal(d.Id);
            FillOrigin(it);
            return it;
        }

        static string Fmt2(int? a, int? c, bool dc, string u)
        {
            string ua = a.HasValue ? a + (u.Length > 0 ? " " + u : "") : "—";
            if (!dc) return ua;
            string uc = c.HasValue ? c + (u.Length > 0 ? " " + u : "") : "—";
            return "con corriente " + ua + ", con batería " + uc;
        }

        static string Fmt2s(OSet d, int a, int c, bool dc)
        {
            string la = a >= 0 ? d.S[a].Label : "—";
            if (!dc) return la;
            return "con corriente " + la + ", con batería " + (c >= 0 ? d.S[c].Label : "—");
        }

        static bool IsOnLabel(string l) { return l == "Habilitado" || l == "Activado"; }
        static bool IsOffLabel(string l) { return l == "Deshabilitado" || l == "Desactivado"; }

        public static void FillOrigin(OptItem it)
        {
            var p = Settings.Get(DoneKey(it.Id), "").Split('|');
            if (p.Length < 2) { it.Origin = it.HasOriginal ? "" : ""; return; }
            it.Origin = p[0] == "original" ? "Afinador PC lo devolvió a su valor original el " + p[1] + "."
                      : "Lo cambió Afinador PC a «" + p[0] + "» el " + p[1] + "." + (it.HasOriginal ? " Puedes volver al valor que había con «Deshacer»." : "") +
                        (KeptLabel(it.Id) == null ? "" : Vigilante.Enabled ? " El vigilante lo mantiene así." : " Enciende el vigilante (en «Procesos de inicio») para que no se deshaga solo.");
        }

        public static int IndexOfLabel(OSet d, bool on)
        {
            return Array.FindIndex(d.S, s => on ? IsOnLabel(s.Label) : IsOffLabel(s.Label));
        }

        /// <summary>Texto de confirmación si el estado lo necesita (riesgo o borrado); null si no hace falta.</summary>
        public static string ConfirmText(OSet d, int idx)
        {
            if (d.Special == "restore" && idx >= 0 && IsOffLabel(d.S[idx].Label))
                return "Desactivar la Protección del sistema en C: borra TODOS los puntos de restauración y Windows dejará de crearlos.\n\n¿Continuar?";
            if (idx >= 0 && d.S[idx].Risk != null) return d.S[idx].Risk + "\n\n¿Continuar?";
            if (d.Confirm) return "«" + d.Name + "»: " + d.Desc + "\n\n¿Continuar?";
            return null;
        }

        /// <summary>Aplica un estado. ac: null = ajuste normal; true/false = valor con corriente / con batería.
        /// Devuelve true si hay que reiniciar el Explorador para verlo.</summary>
        public static bool Apply(string id, int idx, bool? ac = null, int? number = null)
        {
            var d = Find(id);
            SaveOriginal(d);
            string label;
            if (d.Special == "plan")
            {
                var plan = planCache[idx];
                Cmd("powercfg.exe", "/setactive " + plan.Guid);
                label = plan.Name;
            }
            else if (d.IsNumeric)
            {
                var pt = d.T.First(t => t.K == 'P');
                if (number.Value < d.NMin || number.Value > NumMax(d)) throw new Exception("El valor debe estar entre " + d.NMin + " y " + NumMax(d) + ".");
                int sys = (int)((long)number.Value * UnitFactor(d.NUnits) / UnitFactor(pt.Units));
                PowerWrite(pt, ac != false, sys);
                Cmd("powercfg.exe", "/setactive SCHEME_CURRENT");
                label = number + " " + UnitText(d.NUnits) + (ac == false ? " (con batería)" : HasBattery() ? " (con corriente)" : "");
            }
            else if (d.Power)
            {
                var pt = d.T.First(t => t.K == 'P');
                PowerWrite(pt, ac != false, Convert.ToInt32(d.S[idx].Set["Power"].W));
                Cmd("powercfg.exe", "/setactive SCHEME_CURRENT");
                label = d.S[idx].Label + (ac == false ? " (con batería)" : HasBattery() ? " (con corriente)" : "");
            }
            else
            {
                var st = d.S[idx];
                // Requisitos: otro ajuste visible que debe estar en un estado concreto (p. ej. la pantalla de bloqueo)
                if (st.NeedsId != null)
                {
                    var other = Find(st.NeedsId);
                    int need = IndexOfLabel(other, true);
                    if (need >= 0 && Match(other, Read) != need) { Log.Write("Optimizaciones: «" + d.Name + "» necesita «" + other.Name + "» en «" + other.S[need].Label + "»"); Apply(other.Id, need); }
                }
                if (d.Special == "dns") ApplyDns(st);
                else
                    foreach (var t in d.T.Where(Active))
                    {
                        OV v;
                        if (!st.Set.TryGetValue(t.Key, out v) || v.AnyPresent || t.ReadOnly) continue;
                        if (t.K == 'R') WriteReg(t, v);
                        else if (t.K == 'T') WriteTask(t, v);
                    }
                if (st.Scripts != null) foreach (var sc in st.Scripts) RunPs(sc);
                ApplySpi(st.Spi);
                label = st.Label;
                Keep(d, label);
                // Otras opciones de Optimizaciones que comparten valores con esta dejan de mantenerse (la siguiente pasada adopta el estado nuevo)
                if (!guarding) try { ReleaseOverlaps(RegValuesOf(d), d.Id); WinTweaks.ReleaseOverlaps(RegValuesOf(d)); } catch (Exception ex) { Log.Write("Optimizaciones: no se pudo soltar Ajustes: " + ex.Message); }
            }
            if (d.Notify) Broadcast();
            Settings.Put(DoneKey(id), label + "|" + DateTime.Now.ToString("d/M/yyyy HH:mm"));
            Log.Write("Optimizaciones: «" + d.Name + "» → «" + label + "»");
            ResetCaches();
            return d.Restart != null && d.Restart.EndsWith("Explorer");
        }

        /// <summary>El estado «idx» se cumple ahora mismo (todos sus valores leídos encajan). Sirve cuando dos
        /// estados tienen los mismos valores y Match devuelve el primero.</summary>
        public static bool StateHolds(string id, int idx)
        {
            var d = Find(id);
            if (d == null || idx < 0 || idx >= d.S.Length) return false;
            bool any = false;
            foreach (var kv in d.S[idx].Set)
            {
                var t = d.T.FirstOrDefault(x => x.Key == kv.Key);
                if (t == null || !Active(t) || t.ApplyOnly || t.K == 'P') continue;
                any = true;
                if (!Accepts(kv.Value, Read(t))) return false;
            }
            return any;
        }

        /// <summary>Vuelve a leer una fila después de un cambio.</summary>
        public static OptItem Reread(string id)
        {
            ResetCaches();
            return Fresh(id);
        }

        static OptItem Fresh(string id)
        {
            var it = Build(Find(id), Proc.IsAdmin);
            if (it != null && it.Def.WhenId != null) Gate(it, CurrentLabel(it.Def.WhenId));
            return it;
        }

        /// <summary>Vuelve a leer las opciones que dependen de otra (tras cualquier cambio).</summary>
        public static Dictionary<string, OptItem> RereadDependents(IEnumerable<string> ids)
        {
            ResetCaches();
            var res = new Dictionary<string, OptItem>();
            foreach (var id in ids) { var it = Fresh(id); if (it != null) res[id] = it; }
            return res;
        }
    }
}
