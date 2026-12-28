using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AfinadorPC
{
    public abstract class Obs : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise([CallerMemberName] string name = null)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    public class DetailLine
    {
        public string Text { get; set; }
        public string Sub { get; set; }
        public string Right { get; set; }
        public Visibility SubVis { get { return string.IsNullOrEmpty(Sub) ? Visibility.Collapsed : Visibility.Visible; } }
    }

    public class FileEntry
    {
        public string Path;
        public long Size;
        public DateTime Modified;
        public FileEntry(string p, long s) { Path = p; Size = s; Modified = DateTime.MinValue; }
        public FileEntry(string p, long s, DateTime m) { Path = p; Size = s; Modified = m; }
    }

    // ---------- Limpieza automática ----------

    public class AutoItem : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public AutoGroup Owner { get; set; }

        bool _c;
        public bool Checked
        {
            get { return _c; }
            set { if (Set(ref _c, value) && Owner != null) Owner.RefreshCheck(); }
        }
    }

    public class AutoGroup : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public ObservableCollection<AutoItem> Items { get; private set; }

        public AutoGroup() { Items = new ObservableCollection<AutoItem>(); }

        bool _exp;
        public bool IsExpanded { get { return _exp; } set { Set(ref _exp, value); } }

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
        }

        public void Add(string key, string name, bool isChecked)
        {
            var i = new AutoItem { Key = key, Name = name, Owner = this };
            i.Checked = isChecked;
            Items.Add(i);
        }
    }

    public class ScanResult
    {
        public long Size;
        public int Count;
        public object Payload;
        public string Note;
        public List<DetailLine> Details = new List<DetailLine>();
    }

    /// <summary>Categoría con casilla (disco, registro, accesos directos).</summary>
    public class CleanCategory : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public bool DefaultSimple { get; set; }
        public bool DefaultFull { get; set; }
        public bool ShowSize { get; set; }
        public object Payload { get; set; }

        bool _checked;
        public bool Checked { get { return _checked; } set { Set(ref _checked, value); } }

        bool _exp;
        public bool IsExpanded { get { return _exp; } set { Set(ref _exp, value); } }

        long _size;
        public long Size { get { return _size; } set { if (Set(ref _size, value)) Raise("SizeText"); } }

        int _count;
        public int Count { get { return _count; } set { if (Set(ref _count, value)) Raise("CountText"); } }

        public string SizeText { get { return ShowSize ? Fmt.Size(_size) : ""; } }
        public string CountText { get { return Fmt.Num(_count); } }

        IList<DetailLine> _details = new List<DetailLine>();
        public IList<DetailLine> Details { get { return _details; } set { _details = value; Raise(); } }

        string _note = "Pendiente de análisis.";
        public string DetailNote { get { return _note; } set { Set(ref _note, value); } }

        public void Apply(ScanResult r)
        {
            Size = r.Size;
            Count = r.Count;
            Payload = r.Payload;
            Details = r.Details;
            if (r.Note != null) DetailNote = r.Note;
            else if (r.Count == 0) DetailNote = "No se encontraron elementos.";
            else if (r.Details.Count < r.Count) DetailNote = "Mostrando " + Fmt.Num(r.Details.Count) + " de " + Fmt.Num(r.Count) + " (los más grandes primero).";
            else DetailNote = "";
        }
    }

    // ---------- Navegadores ----------

    public class BrowserItem : Obs
    {
        public string Kind { get; set; }
        public string Name { get; set; }
        public BrowserModel Owner { get; set; }
        public bool Enabled { get; set; }
        public long Size { get; set; }
        public int Count { get; set; }
        public List<FileEntry> Files { get; set; }
        public bool Unknown { get; set; }   // no se pudo contar (navegador abierto)
        public bool HasWork { get { return Count > 0 || Unknown; } }
        /// <summary>Lo que no tiene nada que limpiar no se muestra.</summary>
        public Visibility RowVis { get { return HasWork ? Visibility.Visible : Visibility.Collapsed; } }

        string _text;
        public string Text { get { return _text; } set { Set(ref _text, value); } }

        bool _c;
        public bool Checked
        {
            get { return _c; }
            set { if (Set(ref _c, value) && Owner != null) Owner.RefreshCheck(); }
        }
    }

    public class BrowserModel : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string ProcessName { get; set; }
        public string IconPath { get; set; }
        public bool IsFirefox { get; set; }
        public string DataPath { get; set; }
        public List<string> Profiles { get; set; }
        public ObservableCollection<BrowserItem> Items { get; private set; }
        /// <summary>Intervalo de tiempo con el que se analizó (0 = todo); la limpieza usa el mismo.</summary>
        public int RangeHours { get; set; }

        public BrowserModel() { Items = new ObservableCollection<BrowserItem>(); }

        ImageSource _icon;
        public ImageSource Icon { get { return _icon; } set { Set(ref _icon, value); } }

        bool _exp;
        public bool IsExpanded { get { return _exp; } set { Set(ref _exp, value); } }

        bool _running;
        public bool Running { get { return _running; } set { Set(ref _running, value); } }

        public string RunningText { get { return "Está abierto: se te pedirá cerrarlo antes de limpiar."; } }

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
                foreach (var i in Items) if (i.Enabled && i.HasWork) i.Checked = t;
                suppress = false;
                RefreshCheck();
            }
        }

        public void RefreshCheck()
        {
            if (suppress) return;
            var en = Items.Where(i => i.Enabled && i.HasWork).ToList(); // solo las filas visibles
            int c = en.Count(i => i.Checked);
            _all = c == 0 ? (bool?)false : (c == en.Count ? (bool?)true : null);
            Raise("AllChecked");
        }

        public void Add(BrowserItem i) { i.Owner = this; Items.Add(i); }

        public long TotalSize { get { return Items.Sum(i => i.Size); } }
        public long TotalCount { get { return Items.Sum(i => (long)i.Count); } }
    }

    // ---------- Inicio automático ----------

    public enum StartupKind { RunKey, StartupFolder, Task, Service, StoreTask, StoreBackground }

    public class StartupEntry : Obs
    {
        public StartupKind Kind { get; set; }
        public string Name { get; set; }
        public string Command { get; set; }
        public string ExePath { get; set; }
        public string Location { get; set; }
        public StartupGroup Group { get; set; }

        // Datos para aplicar cambios
        public RegistryHive Hive;
        public string ValueName;
        public string ApprovedPath;
        public string TaskPath;
        public string ServiceName;
        public bool DelayedAuto;
        /// <summary>Servicios: tipo de inicio actual (2 automático, 3 manual, 4 deshabilitado).</summary>
        public int StartMode;
        public string PackageFamily;   // apps de la Store
        public string StoreTaskId;     // id de su StartupTask
        public string IconHint;        // icono preferido (logo PNG de la app de la Store)

        public bool IsService { get { return Kind == StartupKind.Service; } }
        public bool IsToggle { get { return Kind != StartupKind.Service; } }
        public static readonly string[] ModeNamesList = { "Automático", "Manual", "Deshabilitado" };
        public string[] ModeNames { get { return ModeNamesList; } }
        public int ModeIndex { get { return StartMode == 2 ? 0 : StartMode == 4 ? 2 : 1; } }

        bool _en;
        public bool Enabled { get { return _en; } set { _en = value; Notify(); } }

        public void Notify() { Raise("Enabled"); Raise("StatusText"); Raise("ModeIndex"); }

        public string StatusText
        {
            get
            {
                if (Kind == StartupKind.StoreBackground) return _en ? "Permitido" : "Bloqueado";
                return _en ? "Activado" : "Desactivado";
            }
        }

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case StartupKind.RunKey: return "Inicio (registro)";
                    case StartupKind.StartupFolder: return "Carpeta de inicio";
                    case StartupKind.Task: return "Tarea programada";
                    case StartupKind.StoreTask: return "App de la Store: inicio con Windows";
                    case StartupKind.StoreBackground: return "App de la Store: segundo plano";
                    default: return "Servicio";
                }
            }
        }

        public string Detail { get { return KindText + " · " + Location; } }
    }

    public class StartupGroup : Obs
    {
        public string Name { get; set; }
        public string IconPath { get; set; }
        public ObservableCollection<StartupEntry> Items { get; private set; }
        public double Score { get; set; }
        public long Memory { get; set; }

        public StartupGroup() { Items = new ObservableCollection<StartupEntry>(); }

        ImageSource _icon;
        public ImageSource Icon { get { return _icon; } set { Set(ref _icon, value); } }

        bool _exp;
        public bool IsExpanded { get { return _exp; } set { Set(ref _exp, value); } }

        bool _omitted;
        public bool Omitted { get { return _omitted; } set { if (Set(ref _omitted, value)) Raise("OmitText"); } }
        public string OmitText { get { return _omitted ? "Restaurar" : "Omitir"; } }

        /// <summary>Elementos que arrancan con Windows (todo menos el permiso de segundo plano de la Store).</summary>
        public List<StartupEntry> StartupItems { get { return Items.Where(i => i.Kind != StartupKind.StoreBackground).ToList(); } }
        /// <summary>Tiene algo que arranca con Windows; si no, solo es una app de la Store con segundo plano.</summary>
        public bool HasStartup { get { return Items.Any(i => i.Kind != StartupKind.StoreBackground); } }

        public bool Enabled { get { return (HasStartup ? StartupItems : Items.ToList()).Any(i => i.Enabled); } }

        /// <summary>Fracción de elementos de inicio activados (para ordenar); -1 si solo es segundo plano.</summary>
        public double StartupRatio
        {
            get
            {
                if (!HasStartup) return -1;
                var s = StartupItems;
                return s.Count(i => i.Enabled) / (double)s.Count;
            }
        }

        public string StatusText
        {
            get
            {
                if (!HasStartup) return Items.Any(i => i.Enabled) ? "Segundo plano: permitido" : "Segundo plano: bloqueado";
                var s = StartupItems;
                int on = s.Count(i => i.Enabled);
                if (on == 0) return "Desactivado";
                if (on == s.Count) return "Activado";
                return "Parcial (" + on + " de " + s.Count + ")";
            }
        }

        public string CountText
        {
            get
            {
                int n = Items.Count;
                if (n == 1) return Items[0].KindText;
                if (Items.All(i => i.Kind == StartupKind.StoreTask || i.Kind == StartupKind.StoreBackground)) return "App de la Store · " + n + " elementos";
                return n + " elementos de inicio";
            }
        }

        public string ImpactText { get; set; }
        public double ImpactWidth { get; set; }
        public Brush ImpactBrush { get; set; }
        public string MemoryText { get { return "Memoria usada ahora por sus procesos: " + Fmt.Size(Memory); } }

        public void Refresh() { Raise("Enabled"); Raise("StatusText"); }
    }
}
