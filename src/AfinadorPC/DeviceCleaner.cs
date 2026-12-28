using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace AfinadorPC
{
    /// <summary>
    /// Datos de dispositivos desconectados.
    /// Windows guarda una entrada por cada dispositivo que se ha conectado alguna vez (ratones, pendrives,
    /// monitores, teléfonos, instantáneas de volumen…). Al desconectarlo, la entrada queda «no presente».
    ///
    /// Se recorren todos los nodos con SetupDiGetClassDevs(DIGCF_ALLCLASSES,
    /// sin DIGCF_PRESENT) y se consideran no presentes los que CM_Get_DevNode_Status no encuentra
    /// (CR_NO_SUCH_DEVNODE). Se eliminan con DiUninstallDevice, como «Desinstalar dispositivo» del
    /// Administrador de dispositivos. El paquete del controlador se queda en el almacén de Windows:
    /// si vuelves a conectar el dispositivo, Windows lo reinstala solo.
    /// </summary>
    static class DeviceCleaner
    {
        // ---------- SetupAPI / CfgMgr32 ----------

        const int DIGCF_ALLCLASSES = 0x4;
        const int SPDRP_DEVICEDESC = 0x0, SPDRP_CLASS = 0x7, SPDRP_CLASSGUID = 0x8, SPDRP_FRIENDLYNAME = 0xC;
        const int CR_NO_SUCH_DEVNODE = 0xD;   // el nodo existe en el registro pero el dispositivo no está conectado
        const int ERROR_NO_SUCH_DEVINST = unchecked((int)0xE000020B);
        const uint DEVPROP_TYPE_FILETIME = 0x10;
        static readonly IntPtr INVALID = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct DEVPROPKEY { public Guid fmtid; public uint pid; public DEVPROPKEY(Guid g, uint p) { fmtid = g; pid = p; } }

        // DEVPKEY_Device_LastArrivalDate / LastRemovalDate (Windows 8+)
        static readonly Guid DevDates = new Guid("83da6326-97a6-4088-9453-a1923f573b29");

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr hwnd, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int required);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int regType, byte[] buffer, int size, out int required);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetClassDescriptionW(ref Guid classGuid, StringBuilder desc, int size, out int required);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buffer, int size, out int required, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiRemoveDevice(IntPtr set, ref SP_DEVINFO_DATA data);

        [DllImport("newdev.dll", SetLastError = true)]
        static extern bool DiUninstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, int flags, out bool needReboot);

        [DllImport("cfgmgr32.dll")]
        static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);

        // ---------- Análisis ----------

        /// <summary>Clases que no se marcan solas: al quitarlas puede que haya que volver a emparejar o configurar.</summary>
        static readonly string[] Careful = { "Bluetooth", "Net", "Ports", "Printer", "PrintQueue", "Image", "Camera" };

        /// <summary>Lo visto en los últimos días no se marca solo: probablemente lo vuelvas a conectar pronto.</summary>
        public const int RecentDays = 30;

        public static List<DeviceGroup> Scan()
        {
            var items = new List<DeviceItem>();
            var classNames = new Dictionary<Guid, string>();
            IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES);
            if (set == INVALID) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var d = NewData();
                for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++, d = NewData())
                {
                    int st, pr;
                    if (CM_Get_DevNode_Status(out st, out pr, d.DevInst, 0) != CR_NO_SUCH_DEVNODE) continue; // presente
                    string id = InstanceId(set, ref d);
                    if (string.IsNullOrEmpty(id)) continue;
                    string cls = RegString(set, ref d, SPDRP_CLASS) ?? "";
                    string name = RegString(set, ref d, SPDRP_FRIENDLYNAME);
                    if (string.IsNullOrWhiteSpace(name)) name = RegString(set, ref d, SPDRP_DEVICEDESC);
                    if (string.IsNullOrWhiteSpace(name)) name = id;
                    string clsDesc;
                    if (!classNames.TryGetValue(d.ClassGuid, out clsDesc))
                    {
                        clsDesc = ClassDescription(d.ClassGuid);
                        classNames[d.ClassGuid] = clsDesc;
                    }
                    var it = new DeviceItem
                    {
                        InstanceId = id,
                        Name = name.Trim(),
                        ClassKey = cls,
                        ClassName = string.IsNullOrWhiteSpace(clsDesc) ? (cls == "" ? "Sin clase" : cls) : clsDesc,
                        LastArrival = Date(set, ref d, 102),
                        LastRemoval = Date(set, ref d, 103)
                    };
                    items.Add(it);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            var groups = new List<DeviceGroup>();
            foreach (var g in items.GroupBy(x => x.ClassName, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                bool careful = g.Any(x => IsCareful(x));
                var grp = new DeviceGroup
                {
                    Name = g.Key,
                    Warning = careful ? "Puede que tengas que volver a emparejarlo o configurarlo si lo vuelves a conectar: no se marca solo." : null
                };
                foreach (var it in g.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    it.Text = Describe(it);
                    it.Preselect = !IsCareful(it) && !it.SeenRecently;
                    grp.Add(it);
                    it.Checked = it.Preselect;
                }
                grp.RefreshCheck();   // estado de la casilla del grupo y resumen, con todos los elementos ya añadidos
                groups.Add(grp);
            }
            return groups;
        }

        static bool IsCareful(DeviceItem it)
        {
            string id = it.InstanceId.ToUpperInvariant();
            return Careful.Any(c => string.Equals(c, it.ClassKey, StringComparison.OrdinalIgnoreCase))
                || id.StartsWith("BTH") || id.StartsWith("BLUETOOTH");
        }

        static string Describe(DeviceItem it)
        {
            DateTime? last = it.LastSeen;
            string when = last.HasValue ? "Última vez conectado: " + last.Value.ToString("d 'de' MMMM 'de' yyyy", Fmt.Es) : "Fecha de la última conexión desconocida";
            return when + (it.SeenRecently ? " (reciente: no se marca solo)" : "");
        }

        static SP_DEVINFO_DATA NewData() { return new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) }; }

        static string InstanceId(IntPtr set, ref SP_DEVINFO_DATA d)
        {
            var sb = new StringBuilder(512);
            int req;
            return SetupDiGetDeviceInstanceIdW(set, ref d, sb, sb.Capacity, out req) ? sb.ToString() : null;
        }

        static string RegString(IntPtr set, ref SP_DEVINFO_DATA d, int prop)
        {
            int type, req;
            var buf = new byte[1024];
            if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out type, buf, buf.Length, out req))
            {
                if (req <= buf.Length) return null;
                buf = new byte[req];
                if (!SetupDiGetDeviceRegistryPropertyW(set, ref d, prop, out type, buf, buf.Length, out req)) return null;
            }
            string s = Encoding.Unicode.GetString(buf, 0, Math.Min(req, buf.Length));
            int z = s.IndexOf('\0');
            return z >= 0 ? s.Substring(0, z) : s;
        }

        static string ClassDescription(Guid g)
        {
            if (g == Guid.Empty) return null;
            var sb = new StringBuilder(256);
            int req;
            return SetupDiGetClassDescriptionW(ref g, sb, sb.Capacity, out req) ? sb.ToString() : null;
        }

        static DateTime? Date(IntPtr set, ref SP_DEVINFO_DATA d, uint pid)
        {
            var key = new DEVPROPKEY(DevDates, pid);
            var buf = new byte[8];
            uint type; int req;
            if (!SetupDiGetDevicePropertyW(set, ref d, ref key, out type, buf, buf.Length, out req, 0) || type != DEVPROP_TYPE_FILETIME) return null;
            long ft = BitConverter.ToInt64(buf, 0);
            if (ft <= 0) return null;
            try { return DateTime.FromFileTime(ft); } catch { return null; }
        }

        // ---------- Limpieza ----------

        /// <summary>Elimina los dispositivos indicados (por ID de instancia), si siguen sin estar presentes.</summary>
        public static CleanTotals Clean(List<string> ids, out bool needReboot, List<string> errors)
        {
            var t = new CleanTotals();
            needReboot = false;
            var pending = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
            IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES);
            if (set == INVALID) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                int done = 0;
                var d = NewData();
                for (int i = 0; pending.Count > 0 && SetupDiEnumDeviceInfo(set, i, ref d); i++, d = NewData())
                {
                    string id = InstanceId(set, ref d);
                    if (id == null || !pending.Contains(id)) continue;
                    pending.Remove(id);
                    int st, pr;
                    // Si lo has vuelto a conectar mientras tanto, no se toca
                    if (CM_Get_DevNode_Status(out st, out pr, d.DevInst, 0) != CR_NO_SUCH_DEVNODE) { t.Failed++; errors.Add(id + ": está conectado"); continue; }
                    bool reboot = false;
                    bool ok = DiUninstallDevice(IntPtr.Zero, set, ref d, 0, out reboot);
                    int err = ok ? 0 : Marshal.GetLastWin32Error();
                    // ERROR_NO_SUCH_DEVINST: Windows ya lo quitó al quitar su dispositivo padre
                    // (p. ej. la unidad portátil «H:\» desaparece con el volumen del pendrive).
                    if (!ok && err == ERROR_NO_SUCH_DEVINST) { ok = true; err = 0; }
                    if (!ok) ok = SetupDiRemoveDevice(set, ref d);
                    if (ok)
                    {
                        t.Ok++;
                        if (reboot) needReboot = true;
                        Log.Write("Dispositivo desconectado eliminado: " + id);
                    }
                    else
                    {
                        t.Failed++;
                        string msg = new System.ComponentModel.Win32Exception(err != 0 ? err : Marshal.GetLastWin32Error()).Message;
                        errors.Add(id + ": " + msg);
                        Log.Write("No se pudo eliminar el dispositivo " + id + ": " + msg);
                    }
                    Work.Step(++done, ids.Count);
                }
                foreach (var id in pending) { t.Failed++; errors.Add(id + ": ya no existe"); }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return t;
        }
    }

    // ---------- Modelos de la vista ----------

    public class DeviceItem : Obs
    {
        public string InstanceId { get; set; }
        public string Name { get; set; }
        public string ClassKey { get; set; }
        public string ClassName { get; set; }
        public DateTime? LastArrival { get; set; }
        public DateTime? LastRemoval { get; set; }
        public string Text { get; set; }
        public bool Preselect { get; set; }
        public DeviceGroup Owner { get; set; }

        public DateTime? LastSeen
        {
            get
            {
                if (LastRemoval.HasValue && LastArrival.HasValue) return LastRemoval > LastArrival ? LastRemoval : LastArrival;
                return LastRemoval ?? LastArrival;
            }
        }

        public bool SeenRecently { get { return LastSeen.HasValue && (DateTime.Now - LastSeen.Value).TotalDays < DeviceCleaner.RecentDays; } }

        bool _c;
        public bool Checked
        {
            get { return _c; }
            set { if (Set(ref _c, value) && Owner != null) Owner.RefreshCheck(); }
        }
    }

    public class DeviceGroup : Obs
    {
        public string Name { get; set; }
        public string Warning { get; set; }
        public Visibility WarningVis { get { return string.IsNullOrEmpty(Warning) ? Visibility.Collapsed : Visibility.Visible; } }
        public ObservableCollection<DeviceItem> Items { get; private set; }

        public DeviceGroup() { Items = new ObservableCollection<DeviceItem>(); }

        bool _exp;
        public bool IsExpanded { get { return _exp; } set { Set(ref _exp, value); } }

        string _summary;
        public string Summary { get { return _summary; } set { Set(ref _summary, value); } }

        bool suppress;
        bool? _all = false;

        public bool? AllChecked
        {
            get { return _all; }
            set
            {
                bool t = value == true;
                suppress = true;
                foreach (var i in Items) i.Checked = t;
                suppress = false;
                RefreshCheck();
            }
        }

        public void RefreshCheck()
        {
            if (suppress) return;
            int c = Items.Count(i => i.Checked);
            _all = c == 0 ? (bool?)false : (c == Items.Count ? (bool?)true : null);
            Raise("AllChecked");
            UpdateSummary();
        }

        public void UpdateSummary()
        {
            int n = Items.Count, c = Items.Count(i => i.Checked);
            Summary = n + (n == 1 ? " dispositivo desconectado" : " dispositivos desconectados") + " · " + c + (c == 1 ? " marcado" : " marcados");
        }

        public void Add(DeviceItem i) { i.Owner = this; Items.Add(i); }
    }
}
