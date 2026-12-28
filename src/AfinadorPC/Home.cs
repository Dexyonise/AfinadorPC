using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AfinadorPC
{
    /// <summary>Mosaico de la página de Inicio (una sección de limpieza o un acceso a otra página).</summary>
    public class HomeTile : Obs
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Glyph { get; set; }
        public bool IsCleaner { get; set; }

        bool _inc = true;
        public bool Included { get { return _inc; } set { Set(ref _inc, value); } }

        string _value = "—";
        public string Value { get { return _value; } set { Set(ref _value, value); } }

        string _detail;
        public string Detail { get { return _detail; } set { Set(ref _detail, value); } }

        bool _working;
        public bool Working { get { return _working; } set { if (Set(ref _working, value)) Raise("WorkingVis"); } }
        public Visibility WorkingVis { get { return _working ? Visibility.Visible : Visibility.Collapsed; } }

        double _progress;
        public double Progress { get { return _progress; } set { Set(ref _progress, value); } }

        bool _ind = true;
        public bool Indeterminate { get { return _ind; } set { Set(ref _ind, value); } }

        public void SetProgress(double v) { Indeterminate = false; Progress = v; }

        // Lo seleccionado en la sección tras el último análisis
        public long Size, Count;
        public bool Scanned;
    }

    partial class MainController
    {
        RadioButton navHome;
        FrameworkElement pageHome;
        ItemsControl homeCleanList, homeToolList, homeSpecList;
        List<HomeTile> homeTiles, toolTiles;
        HomeTile homeTile;                     // mosaico en proceso (recibe el avance real)
        bool homeScanned, specsLoaded;
        System.Windows.Controls.Primitives.Popup homePopup;

        void InitHome()
        {
            navHome = F<RadioButton>("NavHome"); pageHome = F<FrameworkElement>("PageHome");
            homeCleanList = F<ItemsControl>("HomeCleanList"); homeToolList = F<ItemsControl>("HomeToolList"); homeSpecList = F<ItemsControl>("HomeSpecList");
            homePopup = F<System.Windows.Controls.Primitives.Popup>("HomePopup");
            navHome.Checked += delegate { ShowPage("home"); };

            var excluded = Settings.GetList("inicio.excluidos");
            homeTiles = new List<HomeTile>
            {
                new HomeTile { Key = "disk", Name = "Limpieza del disco", Glyph = "" },
                new HomeTile { Key = "browser", Name = "Limpieza del navegador", Glyph = "" },
                new HomeTile { Key = "registry", Name = "Claves de registro rotas", Glyph = "" },
                new HomeTile { Key = "shortcuts", Name = "Accesos directos rotos", Glyph = "" },
                new HomeTile { Key = "privacy", Name = "Rastros de privacidad", Glyph = "" },
                new HomeTile { Key = "devices", Name = "Dispositivos desconectados", Glyph = "" },
            };
            foreach (var t in homeTiles)
            {
                t.IsCleaner = true;
                t.Included = !excluded.Contains(t.Key);
                t.Detail = "Sin analizar";
            }
            toolTiles = new List<HomeTile>
            {
                new HomeTile { Key = "startup", Name = "Procesos de inicio", Glyph = "", Detail = "Lo que arranca con Windows" },
                new HomeTile { Key = "updates", Name = "Actualizar programas", Glyph = "", Detail = "Versiones nuevas con winget" },
                new HomeTile { Key = "disks", Name = "Estado de los discos", Glyph = "", Detail = "Salud, optimizar y comprobar" },
                new HomeTile { Key = "tweaks", Name = "Ajustes de Windows", Glyph = "", Detail = "Privacidad y rendimiento" },
                new HomeTile { Key = "tele", Name = "Telemetría", Glyph = "\uEA18", Detail = "Qué envía datos y bloquearlo" },
                new HomeTile { Key = "auto", Name = "Limpieza automática", Glyph = "", Detail = "Programar la limpieza" },
            };
            homeCleanList.ItemsSource = homeTiles;
            homeToolList.ItemsSource = toolTiles;
        }

        /// <summary>Al entrar en Inicio: cabecera con el equipo y especificaciones (se leen una vez).</summary>
        void EnterHome()
        {
            pageTitle.Text = Environment.MachineName.ToUpper(Fmt.Es);
            pageDesc.Text = SystemInfo.WindowsText() + "\nEncendido desde hace " + SystemInfo.UptimeText() + " · usuario " + TargetUser.DisplayName;
            RefreshHome();
            if (!specsLoaded)
            {
                specsLoaded = true;
                LoadSpecs();
            }
        }

        async void LoadSpecs()
        {
            try { homeSpecList.ItemsSource = await Task.Run(() => SystemInfo.Specs()); }
            catch (Exception ex) { Log.Write("Información del equipo: " + ex); }
        }

        // ---------------- Resumen de cada sección ----------------

        void ReadSection(HomeTile t)
        {
            long size = 0, count = 0, found = 0;
            string extra = null;
            switch (t.Key)
            {
                case "disk":
                case "registry":
                case "shortcuts":
                case "privacy":
                    {
                        var cats = CatsOf(t.Key);
                        var sel = cats.Where(c => c.Checked && c.Count > 0).ToList();
                        size = t.Key == "disk" ? sel.Sum(c => c.Size) : 0;
                        count = sel.Sum(c => (long)c.Count);
                        found = cats.Sum(c => (long)c.Count);
                    }
                    break;
                case "browser":
                    {
                        // Desde Inicio los navegadores abiertos se omiten: no cuentan en lo que se va a limpiar
                        var openB = browsers.Where(b => b.Items.Any(i => i.Enabled && i.Checked && i.HasWork) && Proc.IsRunning(b.ProcessName)).ToList();
                        var items = browsers.Except(openB).SelectMany(b => b.Items).Where(i => i.Enabled && i.Checked && i.HasWork).ToList();
                        size = items.Sum(i => i.Size);
                        count = items.Sum(i => (long)i.Count);
                        found = browsers.SelectMany(b => b.Items).Where(i => i.HasWork).Sum(i => (long)i.Count);
                        var open = openB.Select(b => b.Name).Distinct().ToList();
                        if (open.Count > 0) extra = "Abierto: " + string.Join(", ", open) + " (se omite; ciérralo para incluirlo)";
                    }
                    break;
                case "devices":
                    {
                        var all = devGroups.SelectMany(g => g.Items).ToList();
                        count = all.Count(i => i.Checked);
                        found = all.Count;
                        if (found > 0 && !Proc.IsAdmin) extra = "Necesita abrir la app como administrador";
                    }
                    break;
            }
            t.Size = size; t.Count = count; t.Scanned = true;
            string unit = t.Key == "registry" ? " entradas" : t.Key == "privacy" ? " rastros" : t.Key == "devices" ? " dispositivos" : " elementos";
            if (found == 0) { t.Value = "Limpio"; t.Detail = "No hay nada que limpiar."; return; }
            t.Value = size > 0 ? Fmt.Size(size) : Fmt.Num(count) + unit;
            string what = size > 0 ? Fmt.Num(count) + unit + " marcados" : "Marcados";
            t.Detail = (count == 0 ? Fmt.Num(found) + unit + " encontrados, ninguno marcado. Abre la sección para elegir." :
                        found > count ? what + " de " + Fmt.Num(found) + " encontrados." :
                        size > 0 ? what + "." : "Todo lo encontrado está marcado.") +
                       (extra != null ? "\n" + extra : "");
        }

        void RefreshHome()
        {
            UpdateSummary();
        }

        // ---------------- Recuadro «Opciones» de cada mosaico ----------------

        /// <summary>
        /// Muestra, junto al mosaico, lo que encontró el análisis de esa sección con una casilla por opción.
        /// Desmarcar se guarda como el modo «Personalizado» de la sección (disco, navegador, accesos y privacidad),
        /// así que se respeta en los análisis siguientes y en la propia sección.
        /// </summary>
        void ShowOptions(HomeTile t, FrameworkElement anchor)
        {
            var list = new StackPanel();
            if (!t.Scanned)
                list.Children.Add(Note("Pulsa «Analizar todo» para ver qué hay que limpiar y elegir."));
            else switch (t.Key)
            {
                case "disk":
                case "registry":
                case "shortcuts":
                case "privacy":
                    foreach (var c in CatsOf(t.Key).Where(c => c.Count > 0))
                        list.Children.Add(OptionRow(t, c, "Checked", c.Name, c.Description,
                            t.Key == "disk" ? Fmt.Size(c.Size) : Fmt.Num(c.Count)));
                    break;
                case "browser":
                    foreach (var b in browsers.Where(b => b.Items.Any(i => i.Enabled && i.HasWork)))
                    {
                        bool open = Proc.IsRunning(b.ProcessName);
                        list.Children.Add(Heading(b.Name + (open ? " · abierto: se omite desde Inicio" : "")));
                        foreach (var i in b.Items.Where(i => i.Enabled && i.HasWork))
                            list.Children.Add(OptionRow(t, i, "Checked", i.Name, i.Text, i.Unknown ? "" : i.Size > 0 ? Fmt.Size(i.Size) : Fmt.Num(i.Count)));   // abierto: no se puede contar
                    }
                    break;
                case "devices":
                    foreach (var g in devGroups)
                        list.Children.Add(OptionRow(t, g, "AllChecked", g.Name,
                            string.Join(" · ", g.Items.Select(i => i.Name).Distinct().Take(4)) + (g.Items.Select(i => i.Name).Distinct().Count() > 4 ? " y otros" : ""), Fmt.Num(g.Items.Count)));
                    break;
            }
            if (t.Scanned && list.Children.Count == 0) list.Children.Add(Note("No hay nada que limpiar en esta sección."));

            var title = new TextBlock { Text = t.Name, Style = (Style)w.FindResource("CardTitle"), TextWrapping = TextWrapping.Wrap };
            var hint = new TextBlock { Text = "Desmarca lo que no quieras limpiar. Se recuerda para la próxima vez.", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 10) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "Sub");

            var go = new Button { Content = "Abrir la sección completa", Style = (Style)w.FindResource("Link"), VerticalAlignment = VerticalAlignment.Center };
            go.Click += delegate { homePopup.IsOpen = false; GoTo(t.Key); };
            var done = new Button { Content = "Listo", Style = (Style)w.FindResource("Ghost") };
            done.Click += delegate { homePopup.IsOpen = false; };
            var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            DockPanel.SetDock(done, Dock.Right);
            foot.Children.Add(done);
            foot.Children.Add(go);

            var body = new StackPanel();
            body.Children.Add(title);
            body.Children.Add(hint);
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "HeadLine");
            body.Children.Add(line);
            body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 6, 0, 0) });
            body.Children.Add(foot);

            var card = new Border { Width = 460, Padding = new Thickness(16, 14, 16, 12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 14, 14), Child = body };
            card.SetResourceReference(Border.BackgroundProperty, "Card");
            card.SetResourceReference(TextElement.ForegroundProperty, "Text");
            TextElement.SetFontFamily(card, w.FontFamily);
            TextElement.SetFontSize(card, 14.5);
            card.SetResourceReference(Border.BorderBrushProperty, "GhostBorder");
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.25, Color = Colors.Black };
            homePopup.Child = card;
            homePopup.PlacementTarget = anchor;
            homePopup.IsOpen = true;
        }

        UIElement OptionRow(HomeTile t, object model, string path, string name, string sub, string right)
        {
            var cb = new CheckBox { Style = (Style)w.FindResource("Check"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 12, 0) };
            cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding(path) { Source = model, Mode = System.Windows.Data.BindingMode.TwoWay });
            RoutedEventHandler changed = delegate
            {
                SaveCustom(t.Key);
                ReadSection(t);
                RefreshHome();
            };
            cb.Checked += changed;     // después del enlace: el valor inicial no cuenta como cambio
            cb.Unchecked += changed;
            var r = new TextBlock { Text = right, FontWeight = FontWeights.Bold, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            r.SetResourceReference(TextBlock.ForegroundProperty, "AccentText");
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(sub))
            {
                var s = new TextBlock { Text = sub, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
                s.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
                texts.Children.Add(s);
            }
            var row = new DockPanel { Margin = new Thickness(0, 7, 0, 7) };
            DockPanel.SetDock(cb, Dock.Left);
            DockPanel.SetDock(r, Dock.Right);
            row.Children.Add(cb);
            row.Children.Add(r);
            row.Children.Add(texts);
            return row;
        }

        TextBlock Heading(string text)
        {
            var h = new TextBlock { Text = text, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2), TextWrapping = TextWrapping.Wrap };
            h.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            return h;
        }

        TextBlock Note(string text)
        {
            var n = new TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
            n.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            return n;
        }

        void HomeSummary()
        {
            var inc = homeTiles.Where(t => t.Included).ToList();
            cleanBtn.Content = homeScanned ? "Limpiar todo" : "Analizar todo";
            rescanBtn.Visibility = homeScanned ? Visibility.Visible : Visibility.Collapsed;
            if (!homeScanned)
            {
                summaryTitle.Text = inc.Count + (inc.Count == 1 ? " sección incluida" : " secciones incluidas");
                summarySub.Text = "El análisis no borra nada: verás lo encontrado antes de limpiar.";
                cleanBtn.IsEnabled = inc.Count > 0;
                return;
            }
            long size = inc.Sum(t => t.Size), count = inc.Sum(t => t.Count);
            summaryTitle.Text = "Limpiarás " + Fmt.Size(size) + " · " + Fmt.Num(count) + " elementos";
            summarySub.Text = inc.Count(t => t.Count > 0) + " de " + homeTiles.Count + " secciones, con lo que marca cada una. Sin copias de seguridad.";
            cleanBtn.IsEnabled = count > 0;
        }

        // ---------------- Analizar y limpiar todo ----------------

        void BeginHome()
        {
            isBusy = true;
            navPanel.IsEnabled = false;
            rescanBtn.IsEnabled = false;
            cleanBtn.IsEnabled = false;
            homeCleanList.IsEnabled = false;
        }

        void EndHome()
        {
            homeTile = null;
            isBusy = false;
            navPanel.IsEnabled = true;
            rescanBtn.IsEnabled = true;
            homeCleanList.IsEnabled = true;
            RefreshHome();
        }

        async Task AnalyzeAll()
        {
            var tiles = homeTiles.Where(t => t.Included).ToList();
            if (tiles.Count == 0) { Status("Marca al menos una sección para analizar.", true); return; }
            BeginHome();
            statusText.Text = "";
            foreach (var t in homeTiles.Where(x => !x.Included)) { t.Value = "—"; t.Detail = "No incluida"; t.Scanned = false; t.Size = t.Count = 0; }
            foreach (var t in tiles)
            {
                homeTile = t;
                t.Indeterminate = true; t.Progress = 0; t.Working = true;
                t.Value = "…"; t.Detail = "Analizando…";
                Work.Reset();
                try
                {
                    await ScanSection(t.Key);
                    lastScan[t.Key] = DateTime.Now;
                    ReadSection(t);
                }
                catch (Exception ex)
                {
                    Log.Write("Inicio: error analizando " + t.Key + ": " + ex);
                    t.Value = "Error"; t.Detail = ex.Message; t.Scanned = false;
                }
                t.Working = false;
            }
            homeScanned = true;
            EndHome();
            lastScan["home"] = DateTime.Now;
            UpdateLastScan();
            Status("Análisis completo. Revisa lo marcado y pulsa «Limpiar todo».");
        }

        async void CleanAll()
        {
            if (!homeScanned) { await AnalyzeAll(); return; }
            var work = homeTiles.Where(t => t.Included && t.Count > 0).ToList();
            if (work.Count == 0) { Status("No hay nada marcado para limpiar.", true); return; }

            var lines = work.Select(t => "•  " + t.Name + ": " + (t.Size > 0 ? Fmt.Size(t.Size) + " (" + Fmt.Num(t.Count) + " elementos)" : Fmt.Num(t.Count) + " elementos")).ToList();
            var notes = new List<string>();
            if (work.Any(t => t.Key == "browser") && browsers.Any(b => b.Items.Any(i => i.Kind == "cookies" && i.Enabled && i.Checked && i.HasWork)))
                notes.Add("Se borrarán cookies: se cerrará tu sesión en las webs que no estén en «Cookies permitidas».");
            if (work.Any(t => t.Key == "browser")) notes.Add("Los navegadores abiertos no se cierran: se omiten.");
            if (work.Any(t => t.Key == "devices")) notes.Add(Proc.IsAdmin ? "Los dispositivos quitados se reinstalan solos si los vuelves a conectar." : "Los dispositivos se omiten: hace falta abrir la app como administrador.");
            notes.Add("No se hace copia de seguridad de nada.");
            var r = Dialog.Show(w, "Se limpiará:\n\n" + string.Join("\n", lines) + "\n\n" + string.Join("\n", notes) + "\n\n¿Continuar?",
                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;

            BeginHome();
            long freedTotal = 0, itemsTotal = 0;
            var problems = new List<string>();
            foreach (var t in work)
            {
                homeTile = t;
                long sizeBefore = t.Size, countBefore = t.Count;
                t.Indeterminate = true; t.Progress = 0; t.Working = true;
                t.Detail = "Limpiando…";
                Work.Reset();
                string msg = null; bool warn = false;
                try
                {
                    statusText.Text = "";
                    bool did = await CleanSection(t.Key, true);
                    msg = statusText.Text;
                    warn = statusText.Foreground != Theme.Green;
                    t.Detail = "Comprobando…";
                    t.Indeterminate = true;
                    await ScanSection(t.Key);
                    lastScan[t.Key] = DateTime.Now;
                    ReadSection(t);
                    if (!did) { if (!string.IsNullOrEmpty(msg)) t.Detail = msg; }   // si no, queda lo que dice el análisis (p. ej. navegador abierto)
                    else
                    {
                        long freed = Math.Max(0, sizeBefore - t.Size), gone = Math.Max(0, countBefore - t.Count);
                        freedTotal += freed; itemsTotal += gone;
                        string res = "Hecho: " + (freed > 0 ? Fmt.Size(freed) + " liberados · " : "") + Fmt.Num(gone) + " elementos menos.";
                        t.Detail = res + (t.Count > 0 ? " Quedan " + Fmt.Num(t.Count) + " (en uso o recreados)." : " Comprobado.");
                    }
                    if (warn && !string.IsNullOrEmpty(msg)) problems.Add(t.Name + ": " + msg);
                }
                catch (Exception ex)
                {
                    Log.Write("Inicio: error limpiando " + t.Key + ": " + ex);
                    t.Detail = "Error: " + ex.Message;
                    problems.Add(t.Name + ": " + ex.Message);
                }
                t.Working = false;
            }
            EndHome();
            string sum = "Limpieza completa: " + Fmt.Size(freedTotal) + " liberados y " + Fmt.Num(itemsTotal) + " elementos menos, comprobado con un nuevo análisis.";
            if (problems.Count > 0) Status(sum + " Avisos: " + string.Join(" · ", problems), true); else Status(sum);
        }

        void GoTo(string key)
        {
            var map = new Dictionary<string, RadioButton>
            {
                { "disk", navDisk }, { "browser", navBrowser }, { "registry", navRegistry }, { "shortcuts", navShortcuts },
                { "privacy", navPrivacy }, { "devices", navDevices }, { "startup", navStartup }, { "updates", navUpdates }, { "uninstall", navUninst },
                { "disks", navDisks }, { "tweaks", navTweaks }, { "optim", navOptim }, { "tele", navTele }, { "auto", navAuto }
            };
            RadioButton rb;
            if (map.TryGetValue(key, out rb)) rb.IsChecked = true;
        }

        void SaveHomeIncluded()
        {
            Settings.PutList("inicio.excluidos", homeTiles.Where(t => !t.Included).Select(t => t.Key));
            RefreshHome();
        }

        /// <summary>Copias .reg de versiones anteriores (antes de quitar las copias de seguridad).</summary>
        static bool OldRegistryCopies()
        {
            try
            {
                string d = System.IO.Path.Combine(AppPaths.DataDir, "CopiasRegistro");
                return Directory.Exists(d) && Directory.EnumerateFiles(d, "*.reg").Any();
            }
            catch { return false; }
        }
    }
}
