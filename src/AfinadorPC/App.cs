using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: AssemblyTitle("Afinador PC")]
[assembly: AssemblyProduct("Afinador PC")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace AfinadorPC
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Antes de tocar el registro o AppPaths: trabajar sobre el usuario de la sesión, no sobre la cuenta elevada
            TargetUser.Init();
            if (TargetUser.Found) TargetUser.AfterMigration(); // anota la copia de datos y suelta lo adoptado de la otra cuenta
            if (args.Any(a => a.Equals("/diagusuario", StringComparison.OrdinalIgnoreCase)))
                return DiagUser(args);
            if (args.Any(a => a.Equals("/vigilante", StringComparison.OrdinalIgnoreCase)))
            {
                // Vigilante sin ventana: no carga la interfaz. Él mismo espera a que haya usuario.
                try { return Vigilante.Run(); }
                catch (Exception ex) { if (TargetUser.Found) Log.Write("Error en el vigilante: " + ex); return 1; }
            }
            if (!TargetUser.Found && TargetUser.OwnSession() == 0) return 0; // tarea sin nadie con sesión: no hay usuario sobre el que trabajar
            if (args.Any(a => a.Equals("/enforce", StringComparison.OrdinalIgnoreCase)))
            {
                // Tarea «Mantener inicio»: vuelve a apagar lo que se haya reactivado solo y termina
                try { StartupKeeper.SeedUserIfNeeded(); StartupKeeper.Enforce(); return 0; }
                catch (Exception ex) { Log.Write("Error en Mantener inicio: " + ex); return 1; }
            }
            if (args.Any(a => a.Equals("/auto", StringComparison.OrdinalIgnoreCase)))
            {
                // Tarea como SYSTEM (sesión 0): se relanza dentro de la sesión del usuario para que su aviso se vea
                if (TargetUser.OwnSession() == 0)
                {
                    string err = SessionLauncher.StartInSession(System.Reflection.Assembly.GetExecutingAssembly().Location, "/auto", TargetUser.SessionId);
                    if (err == null) return 0;
                    Log.Write("Limpieza automática: no se pudo pasar a la sesión del usuario (" + err + "); se hace sin aviso visible.");
                }
                try { AutoClean.Run(AutoClean.Notify, true); return 0; }
                catch (Exception ex) { Log.Write("Error en la limpieza automática: " + ex); return 1; }
            }
            // Una sola ventana: si ya está abierta, se trae al frente y esta copia se cierra.
            bool first;
            var mutex = new System.Threading.Mutex(true, @"Local\AfinadorPC.Ventana", out first);
            if (!first) { BringExistingToFront(); return 0; }
            try { return RunUi(); }
            finally { mutex.ReleaseMutex(); mutex.Dispose(); }
        }

        /// <summary>«/diagusuario archivo»: escribe sobre qué usuario trabajaría la app (para comprobarlo sin abrir la ventana).</summary>
        static int DiagUser(string[] args)
        {
            int i = Array.FindIndex(args, a => a.Equals("/diagusuario", StringComparison.OrdinalIgnoreCase));
            string file = i + 1 < args.Length ? args[i + 1] : null;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Proceso: " + System.Security.Principal.WindowsIdentity.GetCurrent().Name + ", sesión " + TargetUser.OwnSession());
            sb.AppendLine("Usuario: " + (TargetUser.Name ?? "-") + " (" + (TargetUser.Sid ?? "-") + "), sesión " + TargetUser.SessionId);
            sb.AppendLine("Encontrado: " + TargetUser.Found + ", redirigido: " + TargetUser.Redirected + " · " + TargetUser.Detail);
            sb.AppendLine("Datos: " + AppPaths.DataDir + " (ajustes.ini " + (File.Exists(Path.Combine(AppPaths.DataDir, "ajustes.ini")) ? "sí" : "no") + ")");
            sb.AppendLine("Migración: " + (TargetUser.PendingMigration ?? "-") + (TargetUser.MigrationError != null ? " ERROR " + TargetUser.MigrationError : ""));
            sb.AppendLine("Local: " + AppPaths.Local + " | Roaming: " + AppPaths.Roaming + " | Temp: " + AppPaths.Temp);
            sb.AppendLine("Escritorio: " + UserDirs.Get(Environment.SpecialFolder.DesktopDirectory) + " | Inicio: " + UserDirs.Get(Environment.SpecialFolder.Startup));
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Volatile Environment"))
                sb.AppendLine("HKCU\\Volatile Environment\\USERPROFILE: " + (k == null ? "-" : k.GetValue("USERPROFILE")));
            sb.AppendLine("HKCU por ruta: " + Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Volatile Environment", "USERNAME", "-"));
            using (var b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Registry64))
            using (var k = b.OpenSubKey("Volatile Environment"))
                sb.AppendLine("HKCU OpenBaseKey: " + (k == null ? "-" : k.GetValue("USERNAME")));
            sb.AppendLine("Vigilante en marcha: " + Vigilante.IsRunning());
            // Solo análisis (no borra): accesos directos que la limpieza daría por rotos
            foreach (var r in ShortcutCleaner.Scan(new[] { "startmenu", "desktop", "quicklaunch" }))
            {
                sb.AppendLine("Accesos rotos (" + r.Key + "): " + r.Value.Count);
                foreach (var d in r.Value.Details) sb.AppendLine("   " + d.Text + " → " + d.Sub);
            }
            if (file != null) File.WriteAllText(file, sb.ToString(), System.Text.Encoding.UTF8);
            return 0;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        static void BringExistingToFront()
        {
            var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
            {
                if (p.Id == me.Id) continue;
                var h = p.MainWindowHandle;
                if (h == IntPtr.Zero) continue;
                if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
                SetForegroundWindow(h);
                return;
            }
        }

        static int RunUi()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Write("Error no controlado: " + e.Exception);
                Dialog.Show("Ocurrió un error inesperado:\n\n" + e.Exception.Message, "Afinador PC", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            Window w;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AfinadorPC.MainWindow.xaml"))
                w = (Window)XamlReader.Load(s);
            w.FontFamily = Theme.Font;
            new MainController(w);
            app.Run(w);
            return 0;
        }
    }

    partial class MainController
    {
        readonly Window w;
        readonly RadioButton navStartup, navDisk, navBrowser, navRegistry, navShortcuts, modeSimple, modeFull, modeCustom;
        readonly FrameworkElement pageStartup, pageDisk, pageBrowser, pageRegistry, pageShortcuts, modeBar, busy, emptyState, navPanel;
        readonly TextBlock pageTitle, pageDesc, lastScanText, statusText, summaryTitle, summarySub, busyText, emptyTitle, emptySub;
        readonly Button rescanBtn, cleanBtn, extraBtn;
        readonly ItemsControl startupList, diskList, browserList, registryList, shortcutList;
        readonly CheckBox diskAll, regAll, shortAll;
        readonly RadioButton navAuto;
        readonly FrameworkElement pageAuto;
        readonly ItemsControl omittedList, autoList;
        readonly Button sortName, sortImpact, sortStatus, omittedBtn;
        readonly CheckBox autoEnabled, autoNotify;
        readonly TextBlock autoState, autoCookies;
        readonly ComboBox autoFreq, autoDay, autoHour, autoDelay;
        List<AutoGroup> autoGroups = new List<AutoGroup>();
        string savedAuto;           // instantánea de la configuración guardada
        DateTime? autoSavedAt;      // momento del último guardado en esta sesión
        bool loadingAuto;
        string sortCol = Settings.Get("inicio.orden", "impact");
        bool sortDesc = Settings.Get("inicio.descendente", "1") == "1";
        bool showOmitted = Settings.Get("inicio.verOmitidos", "1") == "1";

        readonly ComboBox browserRange;
        readonly FrameworkElement rangeBar;
        readonly RadioButton navUpdates, updViewUpdates, updViewAll;
        readonly FrameworkElement pageUpdates, updViewBar;
        readonly ItemsControl updList, updOmittedList;
        readonly Button updOmittedBtn;
        readonly CheckBox updAll;
        List<AppUpdate> apps = new List<AppUpdate>();
        string updView = Settings.Get("actualizar.vista", "updates");
        bool showUpdOmitted = Settings.Get("actualizar.verOmitidos", "0") == "1";
        bool updating;

        string page = "startup";
        bool isBusy;
        readonly Dictionary<string, DateTime> lastScan = new Dictionary<string, DateTime>();
        List<StartupGroup> groups = new List<StartupGroup>();
        List<BrowserModel> browsers = new List<BrowserModel>();
        readonly List<CleanCategory> diskCats = DiskCleaner.Categories();
        readonly List<CleanCategory> regCats = RegistryCleaner.Categories();
        readonly List<CleanCategory> shortCats = ShortcutCleaner.Categories();
        readonly List<CleanCategory> privCats = PrivacyCleaner.Categories();
        readonly RadioButton navPrivacy, navDisks;
        readonly FrameworkElement pagePrivacy, pageDisks, batteryCard;
        readonly ItemsControl privacyList, disksList;
        readonly CheckBox privAll;
        readonly TextBlock batteryText;
        List<DiskModel> disks = new List<DiskModel>();
        ProgressBar busyIndeterminate, busyProgress;
        System.Windows.Threading.DispatcherTimer pseudoTimer;
        DateTime busySince;
        double busyEstimate = 15;
        RadioButton navTweaks;
        FrameworkElement pageTweaks;
        ItemsControl tweaksList;
        List<TweakGroup> tweakGroups = new List<TweakGroup>();
        bool restorePointDone, explorerPending;
        string restoreNotice;   // aviso de punto de restauración fallido: se muestra una vez en la barra de estado
        RadioButton navUninst, uninstProgs, uninstApps;
        FrameworkElement pageUninst, uninstBar;
        ItemsControl uninstList;
        ScrollViewer uninstScroll;
        TextBox uninstSearch;
        List<UninstEntry> uninstProgList = new List<UninstEntry>(), uninstAppList = new List<UninstEntry>();
        bool uninstShowApps;
        RadioButton navOptim;
        FrameworkElement pageOptim, optCatBar;
        ItemsControl optimList;
        ScrollViewer optimScroll;
        CheckBox optOnlyDiff;
        Dictionary<string, List<OptGroup>> optData = new Dictionary<string, List<OptGroup>>();
        string optCat = "privacy";
        RadioButton navTele;
        FrameworkElement pageTele;
        ItemsControl teleList;
        List<TeleGroup> teleGroups = new List<TeleGroup>();
        TextBlock busyPercent;
        bool diskWorking;
        RadioButton navDevices;
        FrameworkElement pageDevices;
        ItemsControl devicesList;
        CheckBox devAll;
        List<DeviceGroup> devGroups = new List<DeviceGroup>();
        List<string> devCleaned = new List<string>();

        T F<T>(string name) where T : class
        {
            var o = w.FindName(name) as T;
            if (o == null) throw new Exception("Falta el elemento " + name + " en la interfaz.");
            return o;
        }

        readonly Panel themeBar;
        readonly TextBlock themeName;

        /// <summary>Una muestra por paleta: menú, fondo y acento.</summary>
        void BuildThemeBar()
        {
            foreach (var palette in Theme.Palettes)
            {
                var p = palette;
                var colors = new UniformGrid { Rows = 1 };
                foreach (var key in new[] { "SideBg", "Bg", "Accent" })
                    colors.Children.Add(new Border { Background = Theme.Brush(p, key) });
                var rb = new RadioButton { Style = (Style)w.FindResource("Swatch"), Content = colors, ToolTip = p.Name, IsChecked = p == Theme.Current };
                System.Windows.Automation.AutomationProperties.SetName(rb, "Colores: " + p.Name);
                rb.Checked += delegate
                {
                    Theme.Apply(w, p);
                    Settings.Put(Theme.SettingKey, p.Id);
                    themeName.Text = p.Name;
                };
                themeBar.Children.Add(rb);
            }
            themeName.Text = Theme.Current.Name;
        }

        public MainController(Window window)
        {
            w = window;
            Theme.Init(w); // antes que nada: inicializa los pinceles en el hilo de la interfaz
            themeBar = F<Panel>("ThemeBar");
            themeName = F<TextBlock>("ThemeName");
            BuildThemeBar();
            navStartup =F<RadioButton>("NavStartup"); navDisk = F<RadioButton>("NavDisk"); navBrowser = F<RadioButton>("NavBrowser");
            navRegistry = F<RadioButton>("NavRegistry"); navShortcuts = F<RadioButton>("NavShortcuts");
            modeSimple = F<RadioButton>("ModeSimple"); modeFull = F<RadioButton>("ModeFull"); modeCustom = F<RadioButton>("ModeCustom");
            pageStartup = F<FrameworkElement>("PageStartup"); pageDisk = F<FrameworkElement>("PageDisk"); pageBrowser = F<FrameworkElement>("PageBrowser");
            pageRegistry = F<FrameworkElement>("PageRegistry"); pageShortcuts = F<FrameworkElement>("PageShortcuts");
            modeBar = F<FrameworkElement>("ModeBar"); busy = F<FrameworkElement>("Busy"); emptyState = F<FrameworkElement>("EmptyState"); navPanel = F<FrameworkElement>("NavPanel");
            pageTitle = F<TextBlock>("PageTitle"); pageDesc = F<TextBlock>("PageDesc"); lastScanText = F<TextBlock>("LastScanText");
            statusText = F<TextBlock>("StatusText"); summaryTitle = F<TextBlock>("SummaryTitle"); summarySub = F<TextBlock>("SummarySub");
            busyText = F<TextBlock>("BusyText"); emptyTitle = F<TextBlock>("EmptyTitle"); emptySub = F<TextBlock>("EmptySub");
            rescanBtn = F<Button>("RescanBtn"); cleanBtn = F<Button>("CleanBtn"); extraBtn = F<Button>("ExtraBtn");
            startupList = F<ItemsControl>("StartupList"); diskList = F<ItemsControl>("DiskList"); browserList = F<ItemsControl>("BrowserList");
            registryList = F<ItemsControl>("RegistryList"); shortcutList = F<ItemsControl>("ShortcutList");
            diskAll = F<CheckBox>("DiskAll"); regAll = F<CheckBox>("RegAll"); shortAll = F<CheckBox>("ShortAll");
            navAuto = F<RadioButton>("NavAuto"); pageAuto = F<FrameworkElement>("PageAuto");
            omittedList = F<ItemsControl>("OmittedList"); autoList = F<ItemsControl>("AutoList");
            sortName = F<Button>("SortName"); sortImpact = F<Button>("SortImpact"); sortStatus = F<Button>("SortStatus"); omittedBtn = F<Button>("OmittedBtn");
            autoEnabled = F<CheckBox>("AutoEnabled"); autoNotify = F<CheckBox>("AutoNotify"); autoState = F<TextBlock>("AutoState"); autoCookies = F<TextBlock>("AutoCookies");
            autoFreq = F<ComboBox>("AutoFreq"); autoDay = F<ComboBox>("AutoDay"); autoHour = F<ComboBox>("AutoHour"); autoDelay = F<ComboBox>("AutoDelay");
            navUpdates = F<RadioButton>("NavUpdates"); pageUpdates = F<FrameworkElement>("PageUpdates"); updViewBar = F<FrameworkElement>("UpdViewBar");
            updViewUpdates = F<RadioButton>("UpdViewUpdates"); updViewAll = F<RadioButton>("UpdViewAll");
            updList = F<ItemsControl>("UpdList"); updOmittedList = F<ItemsControl>("UpdOmittedList");
            updOmittedBtn = F<Button>("UpdOmittedBtn"); updAll = F<CheckBox>("UpdAll");
            navUpdates.Checked += delegate { ShowPage("updates"); };
            navPrivacy = F<RadioButton>("NavPrivacy"); navDisks = F<RadioButton>("NavDisks");
            pagePrivacy = F<FrameworkElement>("PagePrivacy"); pageDisks = F<FrameworkElement>("PageDisks"); batteryCard = F<FrameworkElement>("BatteryCard");
            privacyList = F<ItemsControl>("PrivacyList"); disksList = F<ItemsControl>("DisksList");
            privAll = F<CheckBox>("PrivAll"); batteryText = F<TextBlock>("BatteryText");
            navTweaks = F<RadioButton>("NavTweaks"); pageTweaks = F<FrameworkElement>("PageTweaks"); tweaksList = F<ItemsControl>("TweaksList");
            navTweaks.Checked += delegate { ShowPage("tweaks"); };
            navUninst = F<RadioButton>("NavUninst"); pageUninst = F<FrameworkElement>("PageUninst"); uninstBar = F<FrameworkElement>("UninstBar");
            uninstList = F<ItemsControl>("UninstList"); uninstScroll = F<ScrollViewer>("UninstScroll"); uninstSearch = F<TextBox>("UninstSearch");
            uninstProgs = F<RadioButton>("UninstProgs"); uninstApps = F<RadioButton>("UninstApps");
            uninstProgs.IsChecked = true;
            navUninst.Checked += delegate { ShowPage("uninstall"); };
            uninstProgs.Checked += delegate { uninstShowApps = false; RefreshUninst(true); };
            uninstApps.Checked += delegate { uninstShowApps = true; RefreshUninst(true); };
            uninstSearch.TextChanged += delegate { RefreshUninst(true); };
            navOptim = F<RadioButton>("NavOptim"); pageOptim = F<FrameworkElement>("PageOptim"); optimList = F<ItemsControl>("OptimList");
            optCatBar = F<FrameworkElement>("OptCatBar"); optimScroll = F<ScrollViewer>("OptimScroll"); optOnlyDiff = F<CheckBox>("OptOnlyDiff");
            optCat = Settings.Get("optim.categoria", "privacy");
            if (!Optim.Cats.Contains(optCat)) optCat = "privacy";
            optOnlyDiff.IsChecked = Settings.Get("optim.soloDistintos", "0") == "1";
            navOptim.Checked += delegate { ShowPage("optim"); };
            optCatBar.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((o, e) =>
            {
                var rb = e.OriginalSource as RadioButton;
                var t = rb == null ? null : rb.Tag as string;
                if (t != null && t.StartsWith("optcat-") && t.Substring(7) != optCat) ShowOptCat(t.Substring(7));
            }));
            navTele = F<RadioButton>("NavTele"); pageTele = F<FrameworkElement>("PageTele"); teleList = F<ItemsControl>("TeleList");
            navTele.Checked += delegate { ShowPage("tele"); };
            navDevices = F<RadioButton>("NavDevices"); pageDevices = F<FrameworkElement>("PageDevices");
            devicesList = F<ItemsControl>("DevicesList"); devAll = F<CheckBox>("DevAll");
            navDevices.Checked += delegate { ShowPage("devices"); };
            InitHome();
            Work.Attach(w.Dispatcher, (v, d) => { if (!isBusy) return; if (homeTile == null) { SetProgress(v, d); return; }
                homeTile.SetProgress(v);
                // En el mosaico del disco se ve también cuántos archivos lleva
                if (d != null && homeTile.Key == "disk" && (homeTile.Detail ?? "").StartsWith("Analizando")) homeTile.Detail = "Analizando… " + d.Split('\n')[0];
            });
            pseudoTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            pseudoTimer.Tick += delegate
            {
                // Sin avance real: estimación por tiempo que se acerca al 95 % sin llegar (nunca marca 100 % antes de acabar)
                if (Work.Real || !isBusy) return;
                double t = (DateTime.Now - busySince).TotalSeconds;
                SetProgress(95 * (1 - Math.Exp(-t / busyEstimate)), null);
            };
            busyIndeterminate = F<ProgressBar>("BusyIndeterminate"); busyProgress = F<ProgressBar>("BusyProgress"); busyPercent = F<TextBlock>("BusyPercent");
            navPrivacy.Checked += delegate { ShowPage("privacy"); };
            navDisks.Checked += delegate { ShowPage("disks"); };
            BrowserCleaner.MigrateSettings();
            rangeBar = F<FrameworkElement>("RangeBar"); browserRange = F<ComboBox>("BrowserRange");
            browserRange.ItemsSource = BrowserCleaner.RangeNames;
            browserRange.SelectedIndex = Array.IndexOf(BrowserCleaner.Ranges, BrowserCleaner.Range);
            browserRange.SelectionChanged += delegate
            {
                int h = BrowserCleaner.Ranges[Math.Max(0, browserRange.SelectedIndex)];
                if (h == BrowserCleaner.Range) return;
                Settings.Put("browser.intervalo", h.ToString());
                if (page == "browser") Rescan();
            };
            updViewUpdates.Checked += delegate { SetUpdView("updates"); };
            updViewAll.Checked += delegate { SetUpdView("all"); };
            autoFreq.ItemsSource = AutoClean.FreqNames;
            autoDay.ItemsSource = AutoClean.DayNames;
            autoHour.ItemsSource = AutoClean.Hours();
            autoDelay.ItemsSource = AutoClean.DelayNames;
            autoFreq.SelectionChanged += delegate { autoDay.IsEnabled = autoFreq.SelectedIndex != 0; UpdateAutoState(); };
            autoDay.SelectionChanged += delegate { UpdateAutoState(); };
            autoHour.SelectionChanged += delegate { UpdateAutoState(); };
            autoDelay.SelectionChanged += delegate { UpdateAutoState(); };

            // Las listas se rellenan tras analizar, solo con lo que tiene algo que limpiar.

            navStartup.Checked += delegate { ShowPage("startup"); };
            navDisk.Checked += delegate { ShowPage("disk"); };
            navBrowser.Checked += delegate { ShowPage("browser"); };
            navRegistry.Checked += delegate { ShowPage("registry"); };
            navShortcuts.Checked += delegate { ShowPage("shortcuts"); };
            navAuto.Checked += delegate { ShowPage("auto"); };
            rescanBtn.Click += delegate { Rescan(); };
            cleanBtn.Click += delegate { Clean(); };
            extraBtn.Click += delegate { Extra(); };
            modeSimple.Click += delegate { ApplyMode("simple"); };
            modeFull.Click += delegate { ApplyMode("full"); };
            modeCustom.Click += delegate { ApplyMode("custom"); };
            w.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnAnyClick));
            w.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnAnySelection));

            F<TextBlock>("AdminText").Text = Proc.IsAdmin
                ? "Ejecutando como administrador.\nRegistro de actividad y copias en %LOCALAPPDATA%\\AfinadorPC."
                : "Sin permisos de administrador: algunas funciones no podrán aplicarse.";
            w.Loaded += async delegate
            {
                ShowPage("home");
                // Si la app se movió de carpeta, el vigilante se pasa a la nueva
                if (Proc.IsAdmin)
                {
                    string moved = null;
                    try { moved = await Task.Run(() => Vigilante.FixLocation()); } catch (Exception ex) { Log.Write("Vigilante (mover): " + ex.Message); }
                    if (moved != null) Status(moved);
                }
            };
        }

        // ---------------- Navegación ----------------

        void ShowPage(string p)
        {
            if (homePopup != null) homePopup.IsOpen = false;
            page = p;
            pageHome.Visibility = p == "home" ? Visibility.Visible : Visibility.Collapsed;
            pageStartup.Visibility = p == "startup" ? Visibility.Visible : Visibility.Collapsed;
            pageDisk.Visibility = p == "disk" ? Visibility.Visible : Visibility.Collapsed;
            pageBrowser.Visibility = p == "browser" ? Visibility.Visible : Visibility.Collapsed;
            pageRegistry.Visibility = p == "registry" ? Visibility.Visible : Visibility.Collapsed;
            pageShortcuts.Visibility = p == "shortcuts" ? Visibility.Visible : Visibility.Collapsed;
            pageAuto.Visibility = p == "auto" ? Visibility.Visible : Visibility.Collapsed;
            pageUpdates.Visibility = p == "updates" ? Visibility.Visible : Visibility.Collapsed;
            pagePrivacy.Visibility = p == "privacy" ? Visibility.Visible : Visibility.Collapsed;
            pageDisks.Visibility = p == "disks" ? Visibility.Visible : Visibility.Collapsed;
            pageTweaks.Visibility = p == "tweaks" ? Visibility.Visible : Visibility.Collapsed;
            pageTele.Visibility = p == "tele" ? Visibility.Visible : Visibility.Collapsed;
            pageOptim.Visibility = p == "optim" ? Visibility.Visible : Visibility.Collapsed;
            pageUninst.Visibility = p == "uninstall" ? Visibility.Visible : Visibility.Collapsed;
            uninstBar.Visibility = pageUninst.Visibility;
            optCatBar.Visibility = pageOptim.Visibility;
            pageDevices.Visibility = p == "devices" ? Visibility.Visible : Visibility.Collapsed;
            updViewBar.Visibility = pageUpdates.Visibility;

            switch (p)
            {
                case "updates":
                    pageTitle.Text = "Actualizar programas";
                    pageDesc.Text = "Busca versiones nuevas de tus programas y las instala en silencio con winget, el administrador de paquetes de Windows. Cada instalador se descarga de su origen oficial y se comprueba su hash.";
                    break;
                case "startup":
                    pageTitle.Text = "Procesos de inicio";
                    pageDesc.Text = "Desactiva los programas que arrancan con Windows o se quedan en segundo plano para ahorrar recursos. Lo que apagues se mantiene apagado: si un programa se vuelve a activar solo, se revierte al iniciar sesión. Todo se puede volver a activar aquí mismo.";
                    break;
                case "disk":
                    pageTitle.Text = "Limpieza del disco";
                    pageDesc.Text = "Elimina archivos temporales, cachés y registros que ya no hacen falta. No se tocan documentos ni datos de programas.";
                    break;
                case "browser":
                    pageTitle.Text = "Limpieza del navegador";
                    pageDesc.Text = "Libera espacio de la caché de tus navegadores y, si quieres, borra historial y cookies. Contraseñas, marcadores y extensiones no se tocan.";
                    break;
                case "registry":
                    pageTitle.Text = "Claves de registro rotas";
                    pageDesc.Text = "Elimina entradas que apuntan a programas o archivos que ya no existen.";
                    break;
                case "auto":
                    pageTitle.Text = "Limpieza automática";
                    pageDesc.Text = "Programa una limpieza periódica. La ejecuta el Programador de tareas de Windows: Afinador PC no se queda abierto ni en segundo plano.";
                    break;
                case "shortcuts":
                    pageTitle.Text = "Accesos directos rotos";
                    pageDesc.Text = "Elimina accesos directos cuyo programa o archivo ya no existe.";
                    break;
                case "devices":
                    pageTitle.Text = "Dispositivos desconectados";
                    pageDesc.Text = "Windows guarda una entrada por cada ratón, teclado, pendrive, monitor o teléfono que has conectado alguna vez. Aquí se eliminan las de los que ya no están conectados. El controlador no se borra: si vuelves a conectar el dispositivo, Windows lo reinstala solo. Lo conectado en los últimos " + DeviceCleaner.RecentDays + " días no se marca solo.";
                    break;
                case "privacy":
                    pageTitle.Text = "Rastros de privacidad";
                    pageDesc.Text = "Borra las listas de lo que has usado recientemente en Windows y Office: comandos, búsquedas, documentos recientes y portapapeles. Tus archivos no se tocan; los navegadores tienen su propia sección.";
                    break;
                case "tweaks":
                    pageTitle.Text = "Ajustes de Windows";
                    pageDesc.Text = "Ajustes de privacidad, espacio, comodidad y rendimiento. Cada interruptor muestra el estado actual; al apagarlo se restaura el valor que había antes. Antes del primer cambio se crea un punto de restauración.";
                    break;
                case "uninstall":
                    pageTitle.Text = "Desinstalar programas";
                    pageDesc.Text = "Un botón por programa: lo desinstala (sin ventanas cuando se puede) y borra sus restos: carpeta, datos, ajustes del registro, accesos directos, arranque, tareas y servicios. Nunca toca lo que use otro programa instalado. Se borra directamente, sin papelera ni copias.";
                    break;
                case "optim":
                    pageTitle.Text = "Optimizaciones";
                    pageDesc.Text = "Opciones de privacidad, energía, rendimiento, actualizaciones, notificaciones y sonido con su valor recomendado. Lo que ya está en «Ajustes de Windows» o en «Telemetría» no se repite aquí. Cada cambio guarda el valor que había, para volver a él con «Deshacer»; antes del primer cambio se crea un punto de restauración. Con el vigilante encendido, se mantiene el estado actual de todo (salvo energía, DNS y Protección del sistema): haz los cambios desde aquí, porque si los haces desde Windows el vigilante los revierte.";
                    break;
                case "tele":
                    pageTitle.Text = "Telemetría";
                    pageDesc.Text = "Todo lo que envía datos de uso desde este equipo: Windows y los programas instalados. Solo se ofrece apagar lo que no hace falta para que funcionen; lo que no se puede tocar aparece como informativo con el motivo. Al apagar un interruptor vuelve exactamente lo que había. Antes del primer cambio se crea un punto de restauración.";
                    break;
                case "disks":
                    pageTitle.Text = "Estado de los discos";
                    pageDesc.Text = "Salud de cada disco según Windows (SMART) y de la batería. Desde aquí puedes optimizar una unidad (TRIM en SSD, desfragmentar en discos duros) o comprobar su sistema de archivos sin reiniciar.";
                    break;
            }
            bool modes = p == "disk" || p == "browser" || p == "shortcuts" || p == "privacy";
            modeBar.Visibility = modes ? Visibility.Visible : Visibility.Collapsed;
            if (modes) SetModeChips(Settings.Get(p + ".modo", "simple"));
            rangeBar.Visibility = p == "browser" ? Visibility.Visible : Visibility.Collapsed;
            if (p == "browser") { extraBtn.Content = "Cookies permitidas"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "registry" && OldRegistryCopies()) { extraBtn.Content = "Restaurar copia antigua"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "auto") { extraBtn.Content = "Limpiar ahora"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "updates") { extraBtn.Content = "Actualizar apps de la Store"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "startup") { UpdateVigilanteBtn(); extraBtn.Visibility = Visibility.Visible; }
            else if (p == "disks") { extraBtn.Content = "Comprobar todas"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "tweaks" || p == "optim") { extraBtn.Content = "Reiniciar Explorador"; extraBtn.Visibility = Visibility.Visible; }
            else if (p == "tele") { extraBtn.Content = "Bloquear toda"; extraBtn.Visibility = Visibility.Visible; }
            else extraBtn.Visibility = Visibility.Collapsed;
            cleanBtn.Visibility = p == "startup" || p == "disks" || p == "tweaks" || p == "optim" || p == "uninstall" || p == "tele" ? Visibility.Collapsed : Visibility.Visible;
            cleanBtn.Content = p == "auto" ? "Guardar" : p == "updates" ? "Actualizar" : "Limpiar";
            rescanBtn.Visibility = p == "auto" ? Visibility.Collapsed : Visibility.Visible;
            cleanBtn.IsEnabled = true;
            rescanBtn.Content = "Volver a analizar";
            statusText.Text = "";

            if (p == "home")
            {
                emptyState.Visibility = Visibility.Collapsed;
                cleanBtn.Visibility = Visibility.Visible;
                UpdateLastScan();
                EnterHome();
                return;
            }

            if (p == "auto")
            {
                lastScanText.Text = "";
                emptyState.Visibility = Visibility.Collapsed;
                LoadAuto();
                return;
            }

            UpdateLastScan();
            if (!lastScan.ContainsKey(p)) Rescan();
            else { UpdateSummary(); UpdateEmpty(); }
        }

        /// <param name="estimate">Segundos aproximados, solo para la barra cuando la tarea no informa de su avance.</param>
        void SetBusy(bool on, string text = null, double estimate = 15)
        {
            isBusy = on;
            busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            busyText.Text = text ?? "";
            if (on)
            {
                Work.Reset();
                busySince = DateTime.Now;
                busyEstimate = estimate;
                SetProgress(0, null);
                pseudoTimer.Start();
            }
            else { pseudoTimer.Stop(); SetProgress(null, null); }
            navPanel.IsEnabled = !on;
            rescanBtn.IsEnabled = !on;
        }

        void UpdateLastScan()
        {
            DateTime t;
            lastScanText.Text = lastScan.TryGetValue(page, out t) ? "Último análisis: " + t.ToString("HH:mm") : "";
        }

        // ---------------- Análisis ----------------

        void Rescan() { var t = RescanAsync(); }

        async Task RescanAsync()
        {
            if (isBusy) return;
            string p = page;
            if (p == "home") { await AnalyzeAll(); return; }
            SetBusy(true, "Analizando…");
            try
            {
                await ScanSection(p);
                lastScan[p] = DateTime.Now;
            }
            catch (Exception ex)
            {
                Log.Write("Error analizando " + p + ": " + ex);
                Error("Error durante el análisis: " + ex.Message);
            }
            finally { SetBusy(false); }
            if (page == p) { UpdateLastScan(); UpdateSummary(); UpdateEmpty(); }
        }

        /// <summary>Analiza una sección y rellena su lista (también desde Inicio, con otra página visible).</summary>
        async Task ScanSection(string p)
        {
            switch (p)
            {
                case "updates":
                    busyText.Text = "Buscando actualizaciones con winget… (puede tardar un poco)";
                    var found = await Task.Run(() => SoftwareUpdater.Scan());
                    var omit = SoftwareUpdater.OmittedIds();
                    var autoIds = SoftwareUpdater.AutoIds();
                    foreach (var a in found)
                    {
                        a.Omitted = omit.Contains(a.Id);
                        a.Auto = autoIds.Contains(a.Id);
                        a.Checked = a.HasUpdate && !a.Uncertain && !a.Omitted;
                    }
                    apps = found;
                    RefreshUpdLists();
                    break;
                case "startup":
                    List<string> reverted = null;
                    var gs = await StaTask.Run(() =>
                    {
                        // Antes de mostrar: lo que el usuario apagó y algún programa reactivó, se vuelve a apagar
                        bool first = !Settings.Has(StartupKeeper.Key);
                        reverted = first ? new List<string>() : StartupKeeper.Enforce();
                        var r = StartupManager.Scan();
                        if (first)
                        {
                            StartupKeeper.SeedIfNeeded(r.SelectMany(x => x.Items));
                            var again = StartupKeeper.Enforce();
                            if (again.Count > 0) { reverted.AddRange(again); r = StartupManager.Scan(); }
                        }
                        else if (reverted.Count > 0) r = StartupManager.Scan();
                        StartupKeeper.SeedUserIfNeeded(r.SelectMany(x => x.Items));
                        return r;
                    });
                    if (reverted != null && reverted.Count > 0)
                        Status("Se habían vuelto a activar solos y se apagaron de nuevo: " + string.Join(", ", reverted.Distinct()) + ".", true);
                    foreach (var g in gs) g.Icon = IconUtil.FromFile(g.IconPath);
                    groups = gs;
                    RefreshStartupLists();
                    break;
                case "disk":
                    var keys = diskCats.Select(c => c.Key).ToList();
                    var dr = await Task.Run(() => DiskCleaner.ScanAll(keys));
                    for (int i = 0; i < diskCats.Count; i++) diskCats[i].Apply(dr[i]);
                    diskList.ItemsSource = WithItems(diskCats);
                    ApplyMode(Settings.Get("disk.modo", "simple"), false, p);
                    break;
                case "browser":
                    var wl = BrowserCleaner.Whitelist();
                    int range = BrowserCleaner.Range;
                    var bs = await Task.Run(() => BrowserCleaner.Scan(wl, range));
                    foreach (var b in bs) b.Icon = IconUtil.FromFile(b.IconPath);
                    browsers = bs;
                    browserList.ItemsSource = browsers.Where(b => b.Items.Any(i => i.HasWork)).ToList();
                    ApplyMode(Settings.Get("browser.modo", "simple"), false, p);
                    break;
                case "registry":
                    var rr = await Task.Run(() => RegistryCleaner.Scan());
                    foreach (var c in regCats)
                    {
                        c.Apply(RegistryCleaner.ToResult(rr[c.Key]));
                        c.Checked = c.Count > 0;
                    }
                    registryList.ItemsSource = WithItems(regCats);
                    break;
                case "shortcuts":
                    var sk = shortCats.Select(c => c.Key).ToList();
                    var sr = await StaTask.Run(() => ShortcutCleaner.Scan(sk));
                    foreach (var c in shortCats) c.Apply(sr[c.Key]);
                    shortcutList.ItemsSource = WithItems(shortCats);
                    ApplyMode(Settings.Get("shortcuts.modo", "simple"), false, p);
                    break;
                case "devices":
                    busyText.Text = "Buscando dispositivos desconectados…";
                    devGroups = await Task.Run(() => DeviceCleaner.Scan());
                    devicesList.ItemsSource = devGroups;
                    break;
                case "privacy":
                    var pk = privCats.Select(c => c.Key).ToList();
                    var pr = await Task.Run(() => pk.Select((k, i) => { var r = PrivacyCleaner.Scan(k); Work.Step(i + 1, pk.Count); return r; }).ToList());
                    for (int i = 0; i < privCats.Count; i++) privCats[i].Apply(pr[i]);
                    privacyList.ItemsSource = WithItems(privCats);
                    ApplyMode(Settings.Get("privacy.modo", "simple"), false, p);
                    break;
                case "tweaks":
                    busyText.Text = "Leyendo los ajustes de Windows…";
                    tweakGroups = await Task.Run(() => WinTweaks.Scan());
                    tweaksList.ItemsSource = tweakGroups;
                    break;
                case "uninstall":
                    busyText.Text = "Leyendo los programas y las apps instalados…";
                    {
                        var tp = Task.Run(() => Uninstaller.ScanPrograms());
                        var ta = Task.Run(() => Uninstaller.ScanApps());
                        uninstProgList = await tp;
                        uninstAppList = await ta;
                    }
                    RefreshUninst(true);
                    break;
                case "optim":
                    busyText.Text = "Leyendo las optimizaciones…";
                    optData = await Task.Run(() => Optim.Scan());
                    ShowOptCat(optCat);
                    break;
                case "tele":
                    busyText.Text = "Buscando la telemetría del equipo…";
                    teleGroups = await Task.Run(() => WinTweaks.ScanTelemetry());
                    teleList.ItemsSource = teleGroups;
                    break;
                case "disks":
                    busyText.Text = "Leyendo el estado de los discos…";
                    string bat = null;
                    var dk = await Task.Run(() => { bat = DiskHealth.Battery(); return DiskHealth.Scan(); });
                    disks = dk;
                    disksList.ItemsSource = disks;
                    batteryText.Text = bat ?? "";
                    batteryCard.Visibility = bat == null ? Visibility.Collapsed : Visibility.Visible;
                    break;
            }
        }

        // ---------------- Modos y selección ----------------

        void SetModeChips(string mode)
        {
            modeSimple.IsChecked = mode == "simple";
            modeFull.IsChecked = mode == "full";
            modeCustom.IsChecked = mode == "custom";
        }

        List<CleanCategory> CatsOf(string p)
        {
            return p == "disk" ? diskCats : p == "registry" ? regCats : p == "shortcuts" ? shortCats : p == "privacy" ? privCats : null;
        }

        void ApplyMode(string mode, bool save = true, string forPage = null)
        {
            string p = forPage ?? page;
            if (save) Settings.Put(p + ".modo", mode);
            if (p == page) SetModeChips(mode);
            var cats = CatsOf(p);
            if (cats != null)
            {
                if (mode == "simple") foreach (var c in cats) c.Checked = c.DefaultSimple;
                else if (mode == "full") foreach (var c in cats) c.Checked = c.DefaultFull;
                else if (Settings.Has(p + ".personalizado"))
                {
                    var saved = Settings.GetList(p + ".personalizado");
                    foreach (var c in cats) c.Checked = saved.Contains(c.Key);
                }
            }
            else if (p == "browser")
            {
                var saved = Settings.GetList("browser.personalizado");
                bool hasSaved = Settings.Has("browser.personalizado");
                foreach (var b in browsers)
                    foreach (var i in b.Items.Where(x => x.Enabled))
                    {
                        if (mode == "simple") i.Checked = i.Kind == "cache" || i.Kind == "trackcookies"; // no cierra sesiones
                        else if (mode == "full") i.Checked = true;
                        else if (hasSaved) i.Checked = saved.Contains(b.Key + ":" + i.Kind);
                    }
            }
            UpdateSummary();
        }

        void MarkCustom()
        {
            if (SaveCustom(page)) SetModeChips("custom");
            UpdateSummary();
        }

        /// <summary>Guarda la selección actual de una sección como su modo «Personalizado» (también desde Inicio).</summary>
        bool SaveCustom(string p)
        {
            if (p == "disk" || p == "shortcuts" || p == "privacy")
                Settings.PutList(p + ".personalizado", CatsOf(p).Where(c => c.Checked).Select(c => c.Key));
            else if (p == "browser")
                Settings.PutList("browser.personalizado", browsers.SelectMany(b => b.Items.Where(i => i.Enabled && i.Checked).Select(i => b.Key + ":" + i.Kind)));
            else return false;
            Settings.Put(p + ".modo", "custom");
            return true;
        }

        void OnAnyClick(object sender, RoutedEventArgs e)
        {
            var fe = e.OriginalSource as FrameworkElement;
            if (fe == null) return;
            string tag = fe.Tag as string;
            if (tag == null) return;
            var cb = fe as CheckBox;
            switch (tag)
            {
                case "grp":
                    var g = (StartupGroup)fe.DataContext;
                    ToggleStartup(g.Items.ToList(), cb.IsChecked == true, g);
                    break;
                case "item":
                    var it = (StartupEntry)fe.DataContext;
                    ToggleStartup(new List<StartupEntry> { it }, cb.IsChecked == true, it.Group);
                    break;
                case "open":
                    OpenLocation(((StartupEntry)fe.DataContext).ExePath);
                    break;
                case "omit":
                    ToggleOmit((StartupGroup)fe.DataContext);
                    break;
                case "toggle-omitted":
                    showOmitted = !showOmitted;
                    Settings.Put("inicio.verOmitidos", showOmitted ? "1" : "0");
                    RefreshStartupLists();
                    break;
                case "sort-name":
                case "sort-impact":
                case "sort-status":
                    string col = tag.Substring(5);
                    if (sortCol == col) sortDesc = !sortDesc;
                    else { sortCol = col; sortDesc = col != "name"; }
                    Settings.Put("inicio.orden", sortCol);
                    Settings.Put("inicio.descendente", sortDesc ? "1" : "0");
                    RefreshStartupLists();
                    break;
                case "upd":
                    UpdateSummary();
                    break;
                case "tweak":
                    ToggleTweak((TweakItem)fe.DataContext, cb.IsChecked == true);
                    break;
                case "tweak-action":
                    RunTweakAction((TweakItem)fe.DataContext);
                    break;
                case "opt-switch":
                    {
                        var oi = (OptItem)fe.DataContext;
                        bool on = cb.IsChecked == true;
                        int idx = Optim.IndexOfLabel(oi.Def, on);
                        if (idx < 0) { oi.IsOn = !on; break; }
                        ChangeOpt(oi, idx, null, null, () => oi.IsOn = !on);
                    }
                    break;
                case "uninst-one":
                    UninstallOne((UninstEntry)fe.DataContext);
                    break;
                case "opt-num":
                    ApplyOptNumber((OptItem)fe.DataContext);
                    break;
                case "opt-orig":
                    RestoreOpt((OptItem)fe.DataContext);
                    break;
                case "opt-filter":
                    Settings.Put("optim.soloDistintos", cb.IsChecked == true ? "1" : "0");
                    ShowOptCat(optCat);
                    break;
                case "tele":
                    ToggleTele((TeleItem)fe.DataContext, cb.IsChecked == true);
                    break;
                case "tele-del":
                    RemoveTele((TeleItem)fe.DataContext);
                    break;
                case "tele-data":
                    DeleteTeleData((TeleItem)fe.DataContext);
                    break;
                case "vol-opt":
                case "vol-chk":
                case "vol-fix":
                    VolumeAction((VolumeModel)fe.DataContext, tag.Substring(4));
                    break;
                case "upd-all":
                    {
                        bool val = cb.IsChecked == true;
                        foreach (var a in VisibleApps().Where(a => !a.Omitted && a.CanCheck)) a.Checked = val;
                        UpdateSummary();
                    }
                    break;
                case "upd-auto":
                    SaveAutoUpdates((AppUpdate)fe.DataContext);
                    break;
                case "upd-one":
                    UpdateApps(new List<AppUpdate> { (AppUpdate)fe.DataContext });
                    break;
                case "upd-web":
                    {
                        var a = (AppUpdate)fe.DataContext;
                        try { SoftwareUpdater.OpenWeb(a.WebUrl); }
                        catch (Exception ex) { Error("No se pudo abrir: " + ex.Message); }
                    }
                    break;
                case "upd-omit":
                    ToggleUpdOmit((AppUpdate)fe.DataContext);
                    break;
                case "toggle-upd-omitted":
                    showUpdOmitted = !showUpdOmitted;
                    Settings.Put("actualizar.verOmitidos", showUpdOmitted ? "1" : "0");
                    RefreshUpdLists();
                    break;
                case "auto-enable":
                    SaveAuto();
                    break;
                case "auto-cookies":
                    EditWhitelist();
                    break;
                case "agrp":
                case "aitem":
                case "auto-field":
                    UpdateAutoState();
                    break;
                case "all":
                    var cats = CatsOf(page);
                    bool v = cb.IsChecked == true;
                    foreach (var c in cats.Where(c => c.Count > 0)) c.Checked = v;
                    MarkCustom();
                    break;
                case "cat":
                case "bitem":
                case "brw":
                    MarkCustom();
                    break;
                case "dev-all":
                    {
                        bool val = cb.IsChecked == true;
                        foreach (var dg in devGroups) dg.AllChecked = val;
                        UpdateSummary();
                    }
                    break;
                case "dev":
                case "dev-item":
                    UpdateSummary();
                    break;
                case "home-inc":
                    SaveHomeIncluded();
                    break;
                case "home-opts":
                    ShowOptions((HomeTile)fe.DataContext, fe);
                    break;
                case "home-nav":
                    GoTo(((HomeTile)fe.DataContext).Key);
                    break;
            }
        }

        /// <summary>Solo las categorías con algo que limpiar: las que están a 0 no se muestran.</summary>
        static List<CleanCategory> WithItems(List<CleanCategory> cats) { return cats.Where(c => c.Count > 0).ToList(); }

        static bool? Tri(IEnumerable<bool> values)
        {
            var l = values.ToList();
            int n = l.Count(x => x);
            return n == 0 ? (bool?)false : n == l.Count ? (bool?)true : null;
        }

        void UpdateSummary()
        {
            diskAll.IsChecked = Tri(diskCats.Where(c => c.Count > 0).Select(c => c.Checked));
            regAll.IsChecked = Tri(regCats.Where(c => c.Count > 0).Select(c => c.Checked));
            shortAll.IsChecked = Tri(shortCats.Where(c => c.Count > 0).Select(c => c.Checked));
            privAll.IsChecked = Tri(privCats.Where(c => c.Count > 0).Select(c => c.Checked));
            devAll.IsChecked = Tri(devGroups.SelectMany(g => g.Items).Select(i => i.Checked));
            switch (page)
            {
                case "home":
                    HomeSummary();
                    break;
                case "updates":
                    {
                        var avail = apps.Where(a => a.HasUpdate && !a.Omitted).ToList();
                        var sel = avail.Where(a => a.Checked).ToList();
                        int om = apps.Count(a => a.Omitted);
                        summaryTitle.Text = sel.Count + (sel.Count == 1 ? " programa seleccionado" : " programas seleccionados");
                        summarySub.Text = avail.Count + (avail.Count == 1 ? " actualización disponible" : " actualizaciones disponibles") + (om > 0 ? " (" + om + (om == 1 ? " programa omitido)" : " programas omitidos)") : "");
                        cleanBtn.IsEnabled = sel.Count > 0 && !updating;
                        var vis = VisibleApps().Where(a => !a.Omitted && a.CanCheck).ToList();
                        updAll.IsChecked = vis.Count == 0 ? false : Tri(vis.Select(a => a.Checked));
                        updAll.IsEnabled = vis.Count > 0 && !updating;
                    }
                    break;
                case "startup":
                    {
                        var visible = groups.Where(g => !g.Omitted).ToList();
                        var start = visible.Where(g => g.HasStartup).ToList();
                        int on = start.Count(g => g.Enabled);
                        int om = groups.Count - visible.Count;
                        int bg = visible.Count(g => g.Items.Any(i => i.Kind == StartupKind.StoreBackground && i.Enabled));
                        summaryTitle.Text = on + " de " + start.Count + " programas con inicio automático" + (om > 0 ? " (" + om + " omitidos)" : "");
                        summarySub.Text = bg + " apps de la Store con segundo plano permitido · Los cambios se notan en el próximo inicio de sesión.";
                    }
                    break;
                case "auto":
                    {
                        int n = autoGroups.SelectMany(g => g.Items).Count(i => i.Checked);
                        summaryTitle.Text = n + (n == 1 ? " elemento seleccionado" : " elementos seleccionados");
                        summarySub.Text = AutoDirty() ? "Hay cambios sin guardar." : (autoEnabled.IsChecked == true ? "Configuración guardada." : "La limpieza automática está desactivada.");
                    }
                    break;
                case "disk":
                    {
                        var sel = diskCats.Where(c => c.Checked && c.Count > 0).ToList();
                        summaryTitle.Text = sel.Count + (sel.Count == 1 ? " categoría seleccionada" : " categorías seleccionadas");
                        summarySub.Text = "Limpiarás " + Fmt.Size(sel.Sum(c => c.Size)) + " (" + Fmt.Num(sel.Sum(c => (long)c.Count)) + " elementos)";
                        cleanBtn.IsEnabled = sel.Any(c => c.Count > 0);
                    }
                    break;
                case "browser":
                    {
                        var items = browsers.SelectMany(b => b.Items).Where(i => i.Enabled && i.Checked && i.HasWork).ToList();
                        int nb = browsers.Count(b => b.Items.Any(i => i.Enabled && i.Checked && i.HasWork));
                        summaryTitle.Text = nb + (nb == 1 ? " navegador seleccionado" : " navegadores seleccionados");
                        summarySub.Text = "Limpiarás " + Fmt.Size(items.Sum(i => i.Size)) + " y " + Fmt.Num(items.Sum(i => (long)i.Count)) + " elementos";
                        cleanBtn.IsEnabled = items.Any(i => i.HasWork);
                    }
                    break;
                case "registry":
                    {
                        var sel = regCats.Where(c => c.Checked && c.Count > 0).ToList();
                        summaryTitle.Text = sel.Count + (sel.Count == 1 ? " categoría seleccionada" : " categorías seleccionadas");
                        summarySub.Text = "Se eliminarán " + Fmt.Num(sel.Sum(c => (long)c.Count)) + " entradas";
                        cleanBtn.IsEnabled = sel.Any(c => c.Count > 0);
                    }
                    break;
                case "shortcuts":
                    {
                        var sel = shortCats.Where(c => c.Checked && c.Count > 0).ToList();
                        summaryTitle.Text = sel.Count + (sel.Count == 1 ? " categoría seleccionada" : " categorías seleccionadas");
                        summarySub.Text = "Limpiarás " + Fmt.Num(sel.Sum(c => (long)c.Count)) + " elementos";
                        cleanBtn.IsEnabled = sel.Any(c => c.Count > 0);
                    }
                    break;
                case "devices":
                    {
                        var all = devGroups.SelectMany(g => g.Items).ToList();
                        int n = all.Count(i => i.Checked);
                        summaryTitle.Text = n + (n == 1 ? " dispositivo seleccionado" : " dispositivos seleccionados") + " de " + all.Count;
                        summarySub.Text = Proc.IsAdmin ? "Si vuelves a conectar alguno, Windows lo reinstala solo." : "Para eliminarlos hay que abrir la app como administrador.";
                        cleanBtn.IsEnabled = n > 0;
                    }
                    break;
                case "privacy":
                    {
                        var sel = privCats.Where(c => c.Checked && c.Count > 0).ToList();
                        summaryTitle.Text = sel.Count + (sel.Count == 1 ? " categoría seleccionada" : " categorías seleccionadas");
                        summarySub.Text = "Se borrarán " + Fmt.Num(sel.Sum(c => (long)c.Count)) + " rastros";
                        cleanBtn.IsEnabled = sel.Any(c => c.Count > 0);
                    }
                    break;
                case "tweaks":
                    {
                        var all = tweakGroups.SelectMany(g => g.Items).ToList();
                        summaryTitle.Text = all.Count(t => t.IsOn) + " de " + all.Count + " ajustes aplicados";
                        summarySub.Text = explorerPending ? "Hay cambios que se verán al pulsar «Reiniciar Explorador»."
                                        : Proc.IsAdmin ? "Los cambios se aplican al momento; algunos al reiniciar el Explorador o la sesión."
                                        : "Abre la app como administrador para cambiar los ajustes que lo indican.";
                    }
                    break;
                case "uninstall":
                    summaryTitle.Text = uninstProgList.Count + " programas y " + uninstAppList.Count + " apps de Windows y de la Store";
                    summarySub.Text = "Pulsa «Desinstalar» en el que quieras quitar: se desinstala y se borran sus restos en un solo paso.";
                    break;
                case "optim":
                    {
                        var all = optData.Values.SelectMany(l => l).SelectMany(g => g.Items).Where(i => i.HasRecommendation).ToList();
                        List<OptGroup> cur;
                        var here = optData.TryGetValue(optCat, out cur) ? cur.SelectMany(g => g.Items).Where(i => i.HasRecommendation).ToList() : new List<OptItem>();
                        summaryTitle.Text = all.Count(i => i.IsRecommended) + " de " + all.Count + " como se recomienda";
                        summarySub.Text = explorerPending ? "Hay cambios que se verán al pulsar «Reiniciar Explorador»."
                                        : "En «" + Optim.CatNames[optCat] + "»: " + here.Count(i => i.IsRecommended) + " de " + here.Count + "." +
                                          (Proc.IsAdmin ? "" : " Abre la app como administrador para cambiar las que lo indican.");
                    }
                    break;
                case "tele":
                    {
                        var all = teleGroups.SelectMany(g => g.Items).ToList();
                        int active = all.Count(t => t.Known && !t.IsOn && t.AlertWhenOff && (t.HasToggle || t.InfoOnly));
                        int blocked = all.Count(t => t.Known && t.IsOn);
                        summaryTitle.Text = active == 0 ? "Sin telemetría activa que se pueda bloquear" : active + (active == 1 ? " fuente de telemetría activa" : " fuentes de telemetría activas");
                        summarySub.Text = blocked + " bloqueadas de " + all.Count(t => t.HasToggle || t.InfoOnly) + " detectadas en este equipo" + (Proc.IsAdmin ? "." : ". Abre la app como administrador para cambiarlas.") +
                                          (Vigilante.Enabled ? " El vigilante mantiene el estado actual; los cambios, hazlos desde aquí (si los haces desde Windows, los revierte)." : " Enciende el vigilante (en «Procesos de inicio») para que lo bloqueado no se vuelva a activar.");
                    }
                    break;
                case "disks":
                    {
                        int bad = disks.Count(d => d.HealthBrush != Theme.Green);
                        summaryTitle.Text = disks.Count + (disks.Count == 1 ? " disco" : " discos") + (bad == 0 ? " en buen estado" : " · " + bad + " con aviso o sin datos");
                        summarySub.Text = Proc.IsAdmin ? "Optimizar y comprobar pueden tardar unos minutos." : "Optimizar y comprobar necesitan abrir la app como administrador.";
                    }
                    break;
            }
        }

        FrameworkElement PageCard(string p)
        {
            switch (p)
            {
                case "startup": return pageStartup;
                case "updates": return pageUpdates;
                case "disk": return pageDisk;
                case "browser": return pageBrowser;
                case "registry": return pageRegistry;
                case "shortcuts": return pageShortcuts;
                case "privacy": return pagePrivacy;
                case "devices": return pageDevices;
                case "uninstall": return pageUninst;
            }
            return null;
        }

        void UpdateEmpty()
        {
            bool scanned = lastScan.ContainsKey(page);
            bool empty = false;
            string title = "¡Aquí no hay elementos que limpiar!";
            string sub = "Todo está en orden: no encontramos nada nuevo en esta sección.";
            if (page == "auto" || page == "home") { emptyState.Visibility = Visibility.Collapsed; return; }
            switch (page)
            {
                case "startup": empty = groups.Count == 0; title = "No hay programas de terceros en el inicio"; sub = "Windows arranca sin programas adicionales."; break;
                case "updates":
                    empty = updView == "updates" && !apps.Any(a => a.HasUpdate || a.State != UpdState.None);
                    title = "Tus programas están al día";
                    sub = "Winget no encontró versiones nuevas. Puedes ver la lista completa en «Todos los programas».";
                    break;
                case "disk": empty = diskCats.All(c => c.Count == 0); break;
                case "browser":
                    empty = browsers.All(b => !b.Items.Any(i => i.HasWork));
                    if (browsers.Count == 0) { title = "No se encontraron navegadores compatibles"; sub = "Compatibles: Chrome, Edge, Brave, Vivaldi, Opera, Opera GX y Firefox."; }
                    break;
                case "registry": empty = regCats.All(c => c.Count == 0); break;
                case "shortcuts": empty = shortCats.All(c => c.Count == 0); break;
                case "privacy": empty = privCats.All(c => c.Count == 0); break;
                case "devices":
                    empty = devGroups.Count == 0;
                    title = "No hay dispositivos desconectados";
                    sub = "Windows no guarda datos de ningún dispositivo que ya no esté conectado.";
                    break;
                case "tweaks": empty = false; break;
                case "optim": empty = false; break;
                case "uninstall": empty = false; break;
                case "tele": empty = teleGroups.Count == 0; title = "No se encontró telemetría"; sub = "Ni Windows ni los programas instalados tienen nada activo que se pueda bloquear."; break;
                case "disks": empty = disks.Count == 0; title = "No se pudo leer ningún disco"; sub = "Windows no devolvió información de almacenamiento."; break;
            }
            emptyTitle.Text = title;
            emptySub.Text = sub;
            bool show = scanned && empty;
            emptyState.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            // El estado vacío tapa la página: se oculta la de debajo
            foreach (var pc in new[] { pageStartup, pageUpdates, pageDisk, pageBrowser, pageRegistry, pageShortcuts, pagePrivacy, pageDevices })
                pc.Opacity = show && pc == PageCard(page) ? 0 : 1;
        }

        // ---------------- Inicio automático ----------------

        bool applyingMode;

        /// <summary>Selector de tipo de inicio de un servicio (Automático / Manual / Deshabilitado).</summary>
        void OnAnySelection(object sender, SelectionChangedEventArgs e)
        {
            var cb = e.OriginalSource as ComboBox;
            if (cb != null && !applyingMode && e.RemovedItems.Count > 0 && cb.SelectedIndex >= 0 && cb.Tag is string && ((string)cb.Tag).StartsWith("opt-"))
            {
                var oi = cb.DataContext as OptItem;
                if (oi == null) return;
                string t = (string)cb.Tag;
                int idx = cb.SelectedIndex;
                if (t == "opt-combo" && idx != oi.SelectedIndex) ChangeOpt(oi, idx, null, null, null);
                else if (t == "opt-ac" && idx != oi.SelectedAC) ChangeOpt(oi, idx, true, null, null);
                else if (t == "opt-dc" && idx != oi.SelectedDC) ChangeOpt(oi, idx, false, null, null);
                return;
            }
            if (cb == null || !"svc-mode".Equals(cb.Tag) || applyingMode) return;
            if (e.RemovedItems.Count == 0) return; // carga inicial del enlace, no un cambio del usuario
            var it = cb.DataContext as StartupEntry;
            if (it == null || cb.SelectedIndex < 0) return;
            int mode = cb.SelectedIndex == 0 ? 2 : cb.SelectedIndex == 2 ? 4 : 3;
            if (mode == it.StartMode) return;
            ChangeServiceMode(it, mode);
        }

        async void ChangeServiceMode(StartupEntry it, int mode)
        {
            Action resync = () => { applyingMode = true; it.Notify(); if (it.Group != null) it.Group.Refresh(); applyingMode = false; };
            if (isBusy) { resync(); return; }
            if (mode == 4)
            {
                var r = Dialog.Show(w, "«" + it.Name + "» quedará deshabilitado: no arrancará nunca, aunque un programa lo necesite " +
                    "(por ejemplo, para actualizarse o funcionar). Podrás volver a cambiarlo aquí.\n\n¿Continuar?",
                    "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) { resync(); return; }
            }
            SetBusy(true, "Cambiando el servicio…");
            string err = null;
            try { await Task.Run(() => StartupManager.SetServiceMode(it, mode)); }
            catch (Exception ex) { err = ex.Message; }
            SetBusy(false);
            applyingMode = true;
            it.Enabled = it.StartMode == 2;
            applyingMode = false;
            resync();
            if (err != null) Error("No se pudo cambiar «" + it.Name + "»: " + err.Trim());
            else Status("«" + it.Name + "» ahora es: " + StartupEntry.ModeNamesList[it.ModeIndex] + ".");
            UpdateSummary();
            Vigilante.WriteList(groups);
        }

        async void ToggleStartup(List<StartupEntry> items, bool target, StartupGroup g)
        {
            Action resync = () => { foreach (var i in items) i.Notify(); g.Refresh(); };
            if (isBusy) { resync(); return; }
            if (!target && items.Any(i => i.Kind == StartupKind.Service && i.Enabled))
            {
                var r = Dialog.Show(w,
                    "«" + g.Name + "» incluye servicios de Windows. Se cambiarán a inicio manual (seguirán funcionando cuando un programa los necesite) y podrás reactivarlos aquí.\n\n¿Continuar?",
                    "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) { resync(); return; }
            }
            SetBusy(true, target ? "Activando…" : "Desactivando…");
            var pending = items.Where(i => i.Enabled != target).ToList();
            var results = await StaTask.Run(() =>
            {
                var res = new List<KeyValuePair<StartupEntry, string>>();
                foreach (var i in pending)
                {
                    try { StartupManager.SetEnabled(i, target); res.Add(new KeyValuePair<StartupEntry, string>(i, null)); }
                    catch (Exception ex) { res.Add(new KeyValuePair<StartupEntry, string>(i, ex.Message)); }
                }
                return res;
            });
            foreach (var r in results) if (r.Value == null) r.Key.Enabled = target;
            resync();
            SetBusy(false);
            var errs = results.Where(r => r.Value != null).ToList();
            if (errs.Count > 0)
            {
                statusText.Foreground = Theme.Warn;
                statusText.Text = "No se pudo cambiar: " + string.Join("; ", errs.Select(r => r.Key.Name + " (" + r.Value + ")"));
            }
            else
            {
                statusText.Foreground = Theme.Green;
                statusText.Text = (target ? "Inicio automático activado: " : "Inicio automático desactivado: ") + g.Name + ".";
            }
            UpdateSummary();
            Vigilante.WriteList(groups);
        }

        static void OpenLocation(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else if (!string.IsNullOrEmpty(path) && Directory.Exists(Path.GetDirectoryName(path))) Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(path) + "\"");
                else Dialog.Show("El archivo no existe:\n" + path, "Afinador PC");
            }
            catch { }
        }

        // ---------------- Limpieza ----------------

        void Status(string text, bool warn = false)
        {
            statusText.Foreground = warn ? Theme.Warn : Theme.Green;
            statusText.Text = text + TakeRestoreNotice();
        }

        /// <summary>Mensajes de error: en rojo (los avisos que no son errores siguen en ámbar).</summary>
        void Error(string text)
        {
            statusText.Foreground = Theme.Danger;
            statusText.Text = text + TakeRestoreNotice();
        }

        /// <summary>Aviso pendiente de «No se pudo crear el punto de restauración» (una sola vez).</summary>
        string TakeRestoreNotice()
        {
            string n = restoreNotice;
            restoreNotice = null;
            return n == null ? "" : "  ·  " + n;
        }

        void NoteRestoreFailure(string rp)
        {
            restoreNotice = "No se pudo crear el punto de restauración: " + rp + " (Windows solo permite uno cada 24 h por defecto.)";
        }

        void BusyText(string t) { if (!isBusy) SetBusy(true, t); else busyText.Text = t; }

        /// <summary>
        /// Limpia lo marcado en una sección. Devuelve true si llegó a limpiar algo. El resultado queda en la línea de estado.
        /// batch = desde Inicio: no pregunta sección por sección (ya se confirmó todo junto) y los navegadores abiertos se omiten.
        /// No se hace copia de seguridad de nada.
        /// </summary>
        async Task<bool> CleanSection(string p, bool batch)
        {
            switch (p)
            {
                case "disk":
                    {
                        var sel = diskCats.Where(c => c.Checked && c.Count > 0).Select(c => new KeyValuePair<string, List<FileEntry>>(c.Key, c.Payload as List<FileEntry>)).ToList();
                        if (sel.Count == 0) return false;
                        BusyText("Limpiando el disco…");
                        var t = await Task.Run(() =>
                        {
                            var tot = new CleanTotals();
                            int done = 0;
                            foreach (var s in sel)
                            {
                                var r = DiskCleaner.Clean(s.Key, s.Value);
                                Work.Step(++done, sel.Count, "categoría " + done + " de " + sel.Count);
                                tot.Freed += r.Freed; tot.Ok += r.Ok; tot.Failed += r.Failed;
                            }
                            return tot;
                        });
                        Status("Listo: se liberaron " + Fmt.Size(t.Freed) + " (" + Fmt.Num(t.Ok) + " elementos)." +
                               (t.Failed > 0 ? " " + Fmt.Num(t.Failed) + " archivos estaban en uso y se omitieron." : ""));
                    }
                    break;

                case "browser":
                    {
                        var sel = browsers.Where(b => b.Items.Any(i => i.Enabled && i.Checked && i.HasWork)).ToList();
                        if (sel.Count == 0) return false;
                        var wl = BrowserCleaner.Whitelist();
                        if (!batch && sel.Any(b => b.Items.Any(i => i.Kind == "cookies" && i.Checked && i.HasWork)))
                        {
                            var r = Dialog.Show(w, "Vas a borrar cookies: se cerrará tu sesión en las webs que no estén en «Cookies permitidas» (" +
                                (wl.Count == 0 ? "la lista está vacía" : wl.Count + " dominios") + ").\n\n¿Continuar?",
                                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                            if (r != MessageBoxResult.Yes) return false;
                        }
                        var running = sel.Where(b => Proc.IsRunning(b.ProcessName)).ToList();
                        if (running.Count > 0 && batch) sel = sel.Except(running).ToList(); // desde Inicio no se cierra nada: se omiten
                        else if (running.Count > 0)
                        {
                            var names = string.Join(", ", running.Select(b => b.Name).Distinct());
                            var r = Dialog.Show(w, "Para limpiar hay que cerrar: " + names + ".\nGuarda lo que tengas abierto en el navegador.\n\n¿Cerrarlo ahora?\n(Si eliges «No», esos navegadores se omitirán.)",
                                "Afinador PC", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                            if (r == MessageBoxResult.Cancel) return false;
                            if (r == MessageBoxResult.No) sel = sel.Except(running).ToList();
                        }
                        if (sel.Count == 0) return false;
                        BusyText("Limpiando navegadores…");
                        var t = await Task.Run(() =>
                        {
                            var tot = new CleanTotals();
                            int done = 0;
                            foreach (var b in sel)
                            {
                                Work.Step(done++, sel.Count, b.Name);
                                if (Proc.IsRunning(b.ProcessName) && !BrowserCleaner.Close(b.ProcessName)) { tot.Failed++; continue; }
                                var r = BrowserCleaner.Clean(b, wl);
                                tot.Freed += r.Freed; tot.Ok += r.Ok; tot.Failed += r.Failed;
                            }
                            return tot;
                        });
                        Status("Listo: se liberaron " + Fmt.Size(t.Freed) + " (" + Fmt.Num(t.Ok) + " elementos)." +
                               (t.Failed > 0 ? " Algunos elementos no se pudieron limpiar (en uso)." : ""), t.Failed > 0);
                    }
                    break;

                case "registry":
                    {
                        var issues = regCats.Where(c => c.Checked).SelectMany(c => (c.Payload as List<RegIssue>) ?? new List<RegIssue>()).ToList();
                        if (issues.Count == 0) return false;
                        if (!batch)
                        {
                            var r = Dialog.Show(w, "Se eliminarán " + issues.Count + " entradas del registro (sin copia de seguridad).\n\n¿Continuar?",
                                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (r != MessageBoxResult.Yes) return false;
                        }
                        BusyText("Limpiando el registro…");
                        int ok = 0, fail = 0;
                        await Task.Run(() => RegistryCleaner.Clean(issues, out ok, out fail));
                        Status("Listo: se eliminaron " + ok + " entradas." + (fail > 0 ? " " + fail + " no se pudieron eliminar." : ""), fail > 0);
                    }
                    break;

                case "shortcuts":
                    {
                        var links = shortCats.Where(c => c.Checked).SelectMany(c => (c.Payload as List<FileEntry>) ?? new List<FileEntry>()).ToList();
                        if (links.Count == 0) return false;
                        BusyText("Borrando accesos directos rotos…");
                        var t = await Task.Run(() => ShortcutCleaner.Clean(links));
                        Status("Listo: se borraron " + t.Ok + " accesos directos." + (t.Failed > 0 ? " " + t.Failed + " no se pudieron borrar." : ""), t.Failed > 0);
                    }
                    break;

                case "devices":
                    {
                        var ids = devGroups.SelectMany(g => g.Items).Where(i => i.Checked).Select(i => i.InstanceId).ToList();
                        if (ids.Count == 0) return false;
                        if (!Proc.IsAdmin) { Error("Para eliminar dispositivos hay que abrir Afinador PC como administrador."); return false; }
                        if (!batch)
                        {
                            var r = Dialog.Show(w, "Se eliminarán los datos de " + ids.Count + (ids.Count == 1 ? " dispositivo desconectado" : " dispositivos desconectados") +
                                ".\nSi vuelves a conectar alguno, Windows lo reinstalará solo; puede que pierda su configuración (por ejemplo, el número de puerto COM o un emparejamiento Bluetooth).\n\n¿Continuar?",
                                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (r != MessageBoxResult.Yes) return false;
                        }
                        BusyText("Eliminando dispositivos desconectados…");
                        bool reboot = false;
                        var errs = new List<string>();
                        var t = await Task.Run(() => DeviceCleaner.Clean(ids, out reboot, errs));
                        devCleaned = ids;
                        string msg = "Listo: se eliminaron " + t.Ok + (t.Ok == 1 ? " dispositivo." : " dispositivos.") +
                            (t.Failed > 0 ? " " + t.Failed + " no se pudieron eliminar (" + string.Join("; ", errs.Take(3)) + ")." : "") +
                            (reboot ? " Windows pide reiniciar para terminar." : "");
                        Status(msg, t.Failed > 0);
                    }
                    break;

                case "privacy":
                    {
                        var keys = privCats.Where(c => c.Checked && c.Count > 0).Select(c => c.Key).ToList();
                        if (keys.Count == 0) return false;
                        BusyText("Borrando rastros…");
                        var t = await Task.Run(() =>
                        {
                            var tot = new CleanTotals();
                            int done = 0;
                            foreach (var k in keys) { var r = PrivacyCleaner.Clean(k); tot.Ok += r.Ok; tot.Failed += r.Failed; Work.Step(++done, keys.Count); }
                            return tot;
                        });
                        Status("Listo: se borraron " + Fmt.Num(t.Ok) + " rastros." + (t.Failed > 0 ? " " + t.Failed + " estaban en uso y se omitieron." : ""), t.Failed > 0);
                    }
                    break;
            }
            return true;
        }

        async void Clean()
        {
            if (isBusy) return;
            string p = page;
            if (p == "home") { CleanAll(); return; }
            // Lo seleccionado antes de limpiar, para comprobar después si de verdad desapareció
            var cleanCats = CatsOf(p);
            var selKeys = cleanCats == null ? new List<string>() : cleanCats.Where(c => c.Checked && c.Count > 0).Select(c => c.Key).ToList();
            var selBrowser = p == "browser" ? browsers.SelectMany(b => b.Items.Where(i => i.Enabled && i.Checked && i.HasWork).Select(i => b.Key + ":" + i.Kind)).ToList() : new List<string>();
            if (p == "auto") { SaveAuto(); return; }
            if (p == "updates") { UpdateApps(apps.Where(a => a.Checked && a.HasUpdate && !a.Omitted).ToList()); return; }
            bool cleaned = false;
            try { cleaned = await CleanSection(p, false); }
            catch (Exception ex)
            {
                Log.Write("Error limpiando " + p + ": " + ex);
                Error("Error: " + ex.Message);
            }
            finally { SetBusy(false); }
            string keep = statusText.Text;
            var brush = statusText.Foreground;
            await RescanAsync();
            statusText.Text = keep;
            statusText.Foreground = brush;
            if (!cleaned) return;
            // Verificación: se vuelve a analizar y se mira si queda algo de lo que se pidió limpiar
            long left = 0;
            if (cleanCats != null) left = cleanCats.Where(c => selKeys.Contains(c.Key)).Sum(c => (long)c.Count);
            else if (p == "devices")
            {
                var still = new HashSet<string>(devGroups.SelectMany(g => g.Items).Select(i => i.InstanceId), StringComparer.OrdinalIgnoreCase);
                left = devCleaned.Count(still.Contains);
            }
            else if (p == "browser") left = browsers.SelectMany(b => b.Items.Where(i => i.HasWork && selBrowser.Contains(b.Key + ":" + i.Kind)).Select(i => (long)i.Count)).Sum();
            if (brush == Theme.Danger) Error(keep + (left == 0 ? " Comprobado: ya no queda nada de lo seleccionado." : " Comprobado: quedan " + Fmt.Num(left) + " elementos."));
            else if (left == 0) Status(keep + " Comprobado: ya no queda nada de lo seleccionado.", brush == Theme.Warn);
            else Status(keep + " Comprobado: quedan " + Fmt.Num(left) + " elementos que no se pudieron borrar (en uso o recreados al momento por Windows o el programa).", true);
        }

        // ---------------- Estado de los discos ----------------

        /// <summary>Barra de progreso del panel de trabajo: null vuelve a la animación indeterminada.</summary>
        void SetProgress(double? pct, string detail)
        {
            bool on = pct.HasValue;
            busyProgress.Visibility = Visibility.Visible;      // siempre barra de progreso (nunca la animación sin fin)
            busyIndeterminate.Visibility = Visibility.Collapsed;
            busyPercent.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) busyProgress.Value = 0;
            if (on)
            {
                busyProgress.Value = Math.Max(0, Math.Min(100, pct.Value));
                busyPercent.Text = pct.Value.ToString("0") + " %" + (string.IsNullOrEmpty(detail) ? "" : " · " + detail);
            }
        }

        /// <summary>Velocidad medida de la comprobación (bytes ocupados por segundo), para estimar el progreso.</summary>
        static double CheckRate
        {
            get { double r; return double.TryParse(Settings.Get("discos.velocidad", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r) && r > 1e8 ? r : 7e9; }
            set { Settings.Put("discos.velocidad", value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)); }
        }

        /// <summary>
        /// Ejecuta una acción sobre una unidad. Al comprobar, muestra una barra de progreso estimada
        /// (Windows no informa del avance del escaneo): espacio ocupado / velocidad medida, tope 95 % hasta terminar.
        /// </summary>
        async Task RunVolume(VolumeModel v, string action, int index, int total)
        {
            busyText.Text = action == "opt" ? (v.IsSsd ? "Optimizando " + v.Letter + ": (TRIM)…" : "Desfragmentando " + v.Letter + ": (puede tardar bastante)…")
                          : action == "fix" ? "Reparando " + v.Letter + ":…"
                          : "Comprobando " + v.Letter + ": sin desmontar la unidad…";
            System.Windows.Threading.DispatcherTimer timer = null;
            var sw = Stopwatch.StartNew();
            long used = Math.Max(0, v.Size - v.Free);
            if (action == "chk")
            {
                Work.Real = true;
                double est = Math.Max(5, used / CheckRate);
                string unit = total > 1 ? "unidad " + (index + 1) + " de " + total : "estimado";
                Action tick = () =>
                {
                    double within = Math.Min(0.95, sw.Elapsed.TotalSeconds / est);
                    SetProgress((index + within) * 100.0 / total, unit);
                };
                tick();
                timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += delegate { tick(); };
                timer.Start();
            }
            try
            {
                v.Result = await Task.Run(() => action == "opt" ? DiskHealth.Optimize(v) : action == "fix" ? DiskHealth.Fix(v) : DiskHealth.Check(v));
                if (action == "chk" && !v.Failed && used > 0 && sw.Elapsed.TotalSeconds > 2)
                    CheckRate = CheckRate * 0.5 + (used / sw.Elapsed.TotalSeconds) * 0.5;   // aprende la velocidad real
            }
            finally
            {
                if (timer != null) timer.Stop();
                if (action == "chk") SetProgress((index + 1) * 100.0 / total, total > 1 ? "unidad " + (index + 1) + " de " + total : null);
            }
        }

        /// <param name="action">opt (optimizar), chk (comprobar) o fix (reparar lo encontrado).</param>
        async void VolumeAction(VolumeModel v, string action)
        {
            if (diskWorking || isBusy) return;
            if (!Proc.IsAdmin) { Error("Para optimizar, comprobar o reparar una unidad, abre Afinador PC como administrador."); return; }
            if (action == "fix")
            {
                string q = DiskHealth.IsSystem(v)
                    ? "La unidad " + v.Letter + ": es la de Windows: no se puede reparar en marcha.\n\nSe programará la reparación y Windows la hará en el próximo reinicio, antes de mostrar el escritorio (puede tardar unos minutos).\n\n¿Programarla?"
                    : "Para reparar " + v.Letter + ": Windows la desmontará unos segundos: los programas que tengan archivos abiertos en ella los perderán (sin guardar).\n\nCierra antes lo que estés usando de " + v.Letter + ":.\n\n¿Reparar ahora?";
                if (Dialog.Show(w, q, "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            diskWorking = true;
            SetBusy(true);
            try
            {
                await RunVolume(v, action, 0, 1);
                if (v.Failed) Error(v.Letter + ": " + v.Result); else Status(v.Letter + ": " + v.Result);
            }
            catch (Exception ex) { Log.Write("Disco " + v.Letter + ": " + ex); Error("Error: " + ex.Message); }
            finally { SetBusy(false); diskWorking = false; }
        }

        /// <summary>Comprueba todas las unidades con letra, una tras otra.</summary>
        async void CheckAllVolumes()
        {
            if (diskWorking || isBusy) return;
            if (!Proc.IsAdmin) { Error("Para comprobar las unidades, abre Afinador PC como administrador."); return; }
            var vols = disks.SelectMany(d => d.Volumes).OrderBy(v => v.Letter).ToList();
            if (vols.Count == 0) return;
            diskWorking = true;
            SetBusy(true);
            var bad = new List<string>();
            try
            {
                for (int i = 0; i < vols.Count; i++)
                {
                    try { await RunVolume(vols[i], "chk", i, vols.Count); }
                    catch (Exception ex) { Log.Write("Disco " + vols[i].Letter + ": " + ex); vols[i].Failed = true; vols[i].Result = "Error: " + ex.Message; }
                    if (vols[i].Failed) bad.Add(vols[i].Letter + ":");
                }
                if (bad.Count == 0) Status("Comprobadas " + vols.Count + " unidades: ninguna tiene errores.");
                else Error("Comprobadas " + vols.Count + " unidades. Con errores: " + string.Join(", ", bad) + ". Mira el detalle en cada una y pulsa «Reparar» donde aparezca.");
            }
            finally { SetBusy(false); diskWorking = false; }
        }

        // ---------------- Ajustes de Windows ----------------

        async void ToggleTweak(TweakItem t, bool on)
        {
            if (isBusy) { t.IsOn = !on; return; }
            SetBusy(true, (on ? "Aplicando" : "Revirtiendo") + " «" + t.Name + "»…");
            string rpError = null;
            try
            {
                if (!restorePointDone && Proc.IsAdmin)
                {
                    busyText.Text = "Creando un punto de restauración antes del primer cambio…";
                    rpError = await Task.Run(() => WinTweaks.CreateRestorePoint());
                    restorePointDone = true;
                    busyText.Text = (on ? "Aplicando" : "Revirtiendo") + " «" + t.Name + "»…";
                }
                bool now = await Task.Run(() => WinTweaks.Apply(t.Key, on));
                t.Known = true;
                t.IsOn = now;
                WinTweaks.FillOrigin(t);
                if (now != on) Error("«" + t.Name + "» no cambió: Windows mantiene el valor anterior (puede estar fijado por una directiva).");
                else
                {
                    bool exp = WinTweaks.NeedsExplorerRestart(t.Key);
                    if (exp) explorerPending = true;
                    string msg = "«" + t.Name + "» " + (on ? "aplicado." : "revertido.") + (exp ? " Pulsa «Reiniciar Explorador» para verlo." : "");
                    if (rpError != null) Error(msg + " Aviso: " + rpError); else Status(msg);
                }
            }
            catch (Exception ex)
            {
                Log.Write("Ajuste " + t.Key + ": " + ex);
                t.IsOn = !on;
                if (ex is UnauthorizedAccessException)
                    Error("Windows no deja cambiar «" + t.Name + "»: la clave del registro está protegida, incluso para administradores. No se ha cambiado nada.");
                else Error("No se pudo cambiar «" + t.Name + "»: " + ex.Message);
            }
            finally { SetBusy(false); }
            UpdateSummary();
        }

        /// <summary>Acción permanente de «Ajustes de Windows»: confirmación, punto de restauración y ejecución.</summary>
        async void RunTweakAction(TweakItem t)
        {
            if (isBusy) return;
            var r = Dialog.Show(w, WinTweaks.ConfirmText(t.Key) + "\n\nEsta acción NO se puede deshacer desde Afinador PC. ¿Continuar?",
                "Afinador PC · acción permanente", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
            SetBusy(true, "«" + t.Name + "»… (puede tardar unos minutos)");
            try
            {
                if (!restorePointDone && Proc.IsAdmin)
                {
                    busyText.Text = "Creando un punto de restauración antes de la acción…";
                    string rp = await Task.Run(() => WinTweaks.CreateRestorePoint());
                    restorePointDone = true;
                    if (rp != null) { Log.Write("Ajustes: " + rp); NoteRestoreFailure(rp); }
                    busyText.Text = "«" + t.Name + "»… (puede tardar unos minutos)";
                }
                bool done = false;
                string res = await Task.Run(() => WinTweaks.RunAction(t.Key, out done));
                if (done) Status("«" + t.Name + "»: " + res); else Error("«" + t.Name + "»: " + res + " Pero Windows sigue mostrándolo como instalado.");
            }
            catch (Exception ex)
            {
                Log.Write("Acción " + t.Key + ": " + ex);
                Error("«" + t.Name + "» no se completó: " + ex.Message);
            }
            finally { SetBusy(false); }
            string keep = statusText.Text; var brush = statusText.Foreground;
            Rescan();
            statusText.Text = keep; statusText.Foreground = brush;
        }

        // ---------------- Desinstalar programas ----------------

        void RefreshUninst(bool top)
        {
            if (uninstProgs == null) return;
            uninstProgs.Content = "Programas (" + uninstProgList.Count + ")";
            uninstApps.Content = "Apps de Windows y de la Store (" + uninstAppList.Count + ")";
            string q = (uninstSearch.Text ?? "").Trim().ToLowerInvariant();
            var src = uninstShowApps ? uninstAppList : uninstProgList;
            // Siempre una lista nueva: con la misma, WPF no redibuja y la fila desinstalada seguía ahí
            uninstList.ItemsSource = src.Where(x => q.Length == 0 || x.Search.Contains(q)).ToList();
            if (top) uninstScroll.ScrollToTop();
            if (page == "uninstall") UpdateSummary();
        }

        async void UninstallOne(UninstEntry e)
        {
            if (isBusy) return;
            var r0 = Dialog.Show(w, Uninstaller.ConfirmText(e), "Afinador PC · desinstalar", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r0 != MessageBoxResult.Yes) return;
            SetBusy(true, "Preparando la desinstalación de «" + e.Name + "»…");
            UninstResult res = null;
            try
            {
                Action<string> status = s => w.Dispatcher.BeginInvoke(new Action(() => busyText.Text = s));
                Func<bool> askFinished = () => (bool)w.Dispatcher.Invoke(new Func<bool>(() =>
                    Dialog.Show(w, "El desinstalador de «" + e.Name + "» ya se cerró, pero el programa sigue instalado.\n\n" +
                        "Si aún tienes su ventana abierta (o la de su lanzador, como Steam), termina allí y pulsa «Sí».\n" +
                        "Si cancelaste la desinstalación, pulsa «No»: no se borrará nada.",
                        "Afinador PC · desinstalar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes));
                Func<string, bool> askForce = info => (bool)w.Dispatcher.Invoke(new Func<bool>(() =>
                    Dialog.Show(w, "El desinstalador de «" + e.Name + "» no existe o no lo quitó.\n\n" +
                        "¿Eliminarlo a la fuerza? Se borrarán su entrada de la lista de programas y sus restos. " + info + "\n\n" +
                        "No se puede deshacer.",
                        "Afinador PC · desinstalar", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes));
                res = await StaTask.Run(() => Uninstaller.Uninstall(e, status, askFinished, askForce));
            }
            catch (Exception ex)
            {
                Log.Write("Desinstalar «" + e.Name + "»: " + ex);
                Error("No se pudo desinstalar «" + e.Name + "»: " + ex.Message);
            }
            finally { SetBusy(false); }
            if (res == null) return;
            if (res.Done)
            {
                uninstProgList.Remove(e); uninstAppList.Remove(e);
                RefreshUninst(false);
                Status("«" + e.Name + "»: " + res.Message);
            }
            else if (res.Cancelled) Status("«" + e.Name + "»: " + res.Message);
            else Error("«" + e.Name + "»: " + res.Message);
            UpdateSummary();
        }

        // ---------------- Optimizaciones ----------------

        void ShowOptCat(string cat)
        {
            optCat = cat;
            Settings.Put("optim.categoria", cat);
            foreach (var rb in FindChips(optCatBar)) rb.IsChecked = "optcat-" + cat == (string)rb.Tag;
            List<OptGroup> groups;
            if (!optData.TryGetValue(cat, out groups)) groups = new List<OptGroup>();
            if (optOnlyDiff.IsChecked == true)
                groups = groups.Select(g => new OptGroup { Name = g.Name, Description = g.Description, Items = g.Items.Where(i => i.HasRecommendation && !i.IsRecommended).ToList() })
                               .Where(g => g.Items.Count > 0).ToList();
            optimList.ItemsSource = groups;
            optimScroll.ScrollToTop();
            if (page == "optim") UpdateSummary();
        }

        static IEnumerable<RadioButton> FindChips(FrameworkElement bar)
        {
            var sp = bar as Panel;
            return sp == null ? Enumerable.Empty<RadioButton>() : sp.Children.OfType<RadioButton>();
        }

        /// <summary>Aplica un estado (idx) de una opción; ac = null normal, true/false corriente/batería; number para valores numéricos.</summary>
        async void ChangeOpt(OptItem it, int idx, bool? ac, int? number, Action undo)
        {
            Action resync = () => { applyingMode = true; if (undo != null) undo(); it.Resync(); applyingMode = false; };
            if (isBusy) { resync(); return; }
            string confirm = number == null ? Optim.ConfirmText(it.Def, idx) : null;
            if (confirm != null)
            {
                var r = Dialog.Show(w, confirm, "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (r != MessageBoxResult.Yes) { resync(); return; }
            }
            bool rereadAfterError = false;
            SetBusy(true, "Cambiando «" + it.Name + "»…");
            try
            {
                await EnsureRestorePoint();
                busyText.Text = "Cambiando «" + it.Name + "»…";
                bool exp = await Task.Run(() => Optim.Apply(it.Id, idx, ac, number));
                var fresh = await Task.Run(() => Optim.Reread(it.Id));
                applyingMode = true; if (fresh != null) it.CopyFrom(fresh); applyingMode = false;
                await RefreshOptDependents();
                if (exp) explorerPending = true;
                int got = fresh == null ? idx : ac == true ? fresh.SelectedAC : ac == false ? fresh.SelectedDC : fresh.SelectedIndex;
                if (number == null && got != idx && (ac != null || !Optim.StateHolds(it.Id, idx)))
                {
                    string now = fresh.Options != null && got >= 0 && got < fresh.Options.Count ? fresh.Options[got] : "un estado no reconocido";
                    Error("Windows no aceptó el cambio de «" + it.Name + "»: sigue en «" + now + "» (puede estar fijado por una directiva o por otro programa).");
                }
                else Status("«" + it.Name + "» cambiado." + (exp ? " Pulsa «Reiniciar Explorador» para verlo." : it.Def.Reboot ? " Se aplicará por completo al reiniciar el equipo." : ""));
            }
            catch (Exception ex)
            {
                Log.Write("Optimización " + it.Id + ": " + ex);
                rereadAfterError = true;
                if (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                    Error("Windows no deja cambiar «" + it.Name + "»: " + (Proc.IsAdmin ? "la clave está protegida." : "abre la app como administrador."));
                else Error("No se pudo cambiar «" + it.Name + "»: " + ex.Message);
            }
            finally { SetBusy(false); }
            if (rereadAfterError) await RereadOptItem(it);
            UpdateSummary();
        }

        /// <summary>Tras un fallo, muestra el estado real de la opción (no el anterior al intento).</summary>
        async Task RereadOptItem(OptItem it)
        {
            try
            {
                var fresh = await Task.Run(() => Optim.Reread(it.Id));
                applyingMode = true;
                if (fresh != null) it.CopyFrom(fresh); else it.Resync();
                applyingMode = false;
            }
            catch (Exception ex) { Log.Write("Optimización " + it.Id + " (relectura): " + ex.Message); applyingMode = false; it.Resync(); }
        }

        void ApplyOptNumber(OptItem it)
        {
            if (isBusy) return;
            int ac, dc = 0, max = Optim.NumMax(it.Def);
            if (!int.TryParse((it.NumAC ?? "").Trim(), out ac) || ac < it.Def.NMin || ac > max ||
                (it.HasDC && (!int.TryParse((it.NumDC ?? "").Trim(), out dc) || dc < it.Def.NMin || dc > max)))
            {
                Error("«" + it.Name + "»: escribe un número entre " + it.Def.NMin + " y " + max + " (" + it.NumUnits + ").");
                return;
            }
            ApplyOptNumbers(it, ac, it.HasDC ? (int?)dc : null);
        }

        async void ApplyOptNumbers(OptItem it, int ac, int? dc)
        {
            SetBusy(true, "Cambiando «" + it.Name + "»…");
            try
            {
                await EnsureRestorePoint();
                await Task.Run(() => { Optim.Apply(it.Id, -1, true, ac); if (dc != null) Optim.Apply(it.Id, -1, false, dc); });
                var fresh = await Task.Run(() => Optim.Reread(it.Id));
                if (fresh != null) it.CopyFrom(fresh);
                Status("«" + it.Name + "» cambiado.");
            }
            catch (Exception ex)
            {
                Log.Write("Optimización " + it.Id + ": " + ex);
                Error("No se pudo cambiar «" + it.Name + "»: " + ex.Message);
            }
            finally { SetBusy(false); }
            UpdateSummary();
        }

        async void RestoreOpt(OptItem it)
        {
            if (isBusy) return;
            var r = Dialog.Show(w, "«" + it.Name + "» volverá al valor que tenía antes de que Afinador PC lo cambiara por primera vez (se deshacen sus cambios).\n\n¿Continuar?",
                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            bool rereadAfterError = false;
            SetBusy(true, "Restaurando «" + it.Name + "»…");
            try
            {
                await Task.Run(() => Optim.RestoreOriginal(it.Id));
                var fresh = await Task.Run(() => Optim.Reread(it.Id));
                applyingMode = true; if (fresh != null) it.CopyFrom(fresh); applyingMode = false;
                await RefreshOptDependents();
                Status("«" + it.Name + "» ha vuelto a su valor original.");
            }
            catch (Exception ex)
            {
                Log.Write("Optimización " + it.Id + " (original): " + ex);
                Error("No se pudo restaurar «" + it.Name + "»: " + ex.Message);
                rereadAfterError = true;
            }
            finally { SetBusy(false); }
            if (rereadAfterError) await RereadOptItem(it);
            UpdateSummary();
        }

        /// <summary>Tras un cambio, vuelve a leer las opciones que dependen de otra (avisos «Solo tiene efecto si…»).</summary>
        async Task RefreshOptDependents()
        {
            var deps = optData.Values.SelectMany(l => l).SelectMany(g => g.Items).Where(i => i.Def.WhenId != null).ToList();
            if (deps.Count == 0) return;
            var fresh = await Task.Run(() => Optim.RereadDependents(deps.Select(i => i.Id).ToList()));
            applyingMode = true;
            foreach (var oi in deps) { OptItem f; if (fresh.TryGetValue(oi.Id, out f)) oi.CopyFrom(f); }
            applyingMode = false;
        }

        // ---------------- Telemetría ----------------

        async Task EnsureRestorePoint()
        {
            if (restorePointDone || !Proc.IsAdmin) return;
            busyText.Text = "Creando un punto de restauración antes del primer cambio…";
            string rp = await Task.Run(() => WinTweaks.CreateRestorePoint());
            restorePointDone = true;
            if (rp != null) { Log.Write("Telemetría: " + rp); NoteRestoreFailure(rp); }
        }

        async void ToggleTele(TeleItem t, bool on)
        {
            if (isBusy) { t.IsOn = !on; return; }
            SetBusy(true, (on ? "Bloqueando" : "Volviendo a permitir") + " «" + t.Name + "»…");
            try
            {
                await EnsureRestorePoint();
                busyText.Text = (on ? "Bloqueando" : "Volviendo a permitir") + " «" + t.Name + "»…";
                bool now = await Task.Run(() => WinTweaks.ApplyTelemetry(t.Key, on));
                t.Known = true;
                t.IsOn = now;
                WinTweaks.FillOrigin(t);
                string warn = WinTweaks.TeleWarning;
                if (now != on) Error("«" + t.Name + "» no cambió" + (warn != null ? ": " + warn : ": Windows o el programa mantienen el valor anterior."));
                else if (warn != null) Status("«" + t.Name + "» " + (on ? "bloqueada" : "permitida") + " en parte. " + warn, true);
                else Status("«" + t.Name + "» " + (on ? "bloqueada." : "vuelve a estar como antes."));
            }
            catch (Exception ex)
            {
                Log.Write("Telemetría " + t.Key + ": " + ex);
                t.IsOn = !on;
                Error(ex is UnauthorizedAccessException ? "Windows no deja cambiar «" + t.Name + "»: está protegida, incluso para administradores. No se ha cambiado nada."
                                                        : "No se pudo cambiar «" + t.Name + "»: " + ex.Message);
            }
            finally { SetBusy(false); }
            UpdateSummary();
        }

        async void BlockAllTele()
        {
            if (isBusy) return;
            var todo = teleGroups.SelectMany(g => g.Items).Where(t => t.HasToggle && !t.InfoOnly && t.CanToggle && !t.IsOn).ToList();
            if (todo.Count == 0) { Status("No queda nada que bloquear."); return; }
            var r = Dialog.Show(w, "Se bloquearán " + todo.Count + " fuentes de telemetría:\n\n• " + string.Join("\n• ", todo.Select(t => t.Name)) +
                "\n\nNinguna hace falta para que Windows o los programas funcionen. Cada una se puede volver a permitir con su interruptor. ¿Continuar?",
                "Afinador PC · bloquear la telemetría", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (r != MessageBoxResult.Yes) return;
            SetBusy(true, "Bloqueando la telemetría…");
            var failed = new List<string>(); var partial = new List<string>();
            try
            {
                await EnsureRestorePoint();
                int i = 0;
                foreach (var t in todo)
                {
                    busyText.Text = "Bloqueando «" + t.Name + "»…";
                    Work.Step(i++, todo.Count);
                    try
                    {
                        string warn = null;
                        bool now = await Task.Run(() => { bool x = WinTweaks.ApplyTelemetry(t.Key, true); warn = WinTweaks.TeleWarning; return x; });
                        t.Known = true; t.IsOn = now; WinTweaks.FillOrigin(t);
                        if (!now) failed.Add(t.Name); else if (warn != null) partial.Add(t.Name);
                    }
                    catch (Exception ex) { Log.Write("Telemetría " + t.Key + ": " + ex); failed.Add(t.Name); }
                }
            }
            finally { SetBusy(false); }
            UpdateSummary();
            int ok = todo.Count - failed.Count;
            string msg = ok + (ok == 1 ? " fuente bloqueada" : " fuentes bloqueadas") + ", comprobado leyendo de nuevo su estado.";
            if (failed.Count > 0) Error(msg + " No se pudieron bloquear: " + string.Join(", ", failed) + ".");
            else if (partial.Count > 0) Status(msg + " En parte (alguna tarea protegida por Windows): " + string.Join(", ", partial) + ".", true);
            else Status(msg);
        }

        async void RemoveTele(TeleItem t)
        {
            if (isBusy) return;
            string text = WinTweaks.TeleRemoveText(t.Key);
            if (text == null) return;
            if (Dialog.Show(w, text + "\n\nEsto no se puede deshacer desde Afinador PC. ¿Continuar?", "Afinador PC · eliminar tareas",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            SetBusy(true, "Eliminando «" + t.Name + "»…");
            string res;
            try { res = await Task.Run(() => WinTweaks.TeleRemove(t.Key)); }
            catch (Exception ex) { res = null; Error("No se pudo eliminar: " + ex.Message); }
            finally { SetBusy(false); }
            if (res == null) return;
            Rescan();
            Status("«" + t.Name + "»: " + res);
        }

        async void DeleteTeleData(TeleItem t)
        {
            if (isBusy) return;
            string text = WinTweaks.TeleDataText(t.Key);
            if (text == null) return;
            if (Dialog.Show(w, text + "\n\n¿Borrarlos?", "Afinador PC · borrar datos de telemetría",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
            SetBusy(true, "Borrando los datos de «" + t.Name + "»…");
            string res;
            try { res = await Task.Run(() => WinTweaks.TeleDeleteData(t.Key)); }
            catch (Exception ex) { res = null; Error("No se pudieron borrar: " + ex.Message); }
            finally { SetBusy(false); }
            if (res == null) return;
            Rescan();
            Status("«" + t.Name + "»: " + res);
        }

        async void RestartExplorer()
        {
            if (isBusy) return;
            SetBusy(true, "Reiniciando el Explorador…");
            try { await Task.Run(() => WinTweaks.RestartExplorer()); explorerPending = false; Status("Explorador reiniciado."); }
            catch (Exception ex) { Error("No se pudo reiniciar el Explorador: " + ex.Message); }
            finally { SetBusy(false); }
        }

        // ---------------- Botón extra ----------------

        void Extra()
        {
            if (page == "startup") { ToggleVigilante(); return; }
            if (page == "disks") { CheckAllVolumes(); return; }
            if (page == "tweaks" || page == "optim") { RestartExplorer(); return; }
            if (page == "tele") { BlockAllTele(); return; }
            if (page == "browser") EditWhitelist();
            else if (page == "registry") RestoreRegistry();
            else if (page == "auto") RunAutoNow();
            else if (page == "updates")
            {
                // Las apps de la Store las actualiza la propia Microsoft Store
                try { SoftwareUpdater.OpenWeb("ms-windows-store://downloadsandupdates"); Status("Se abrió Microsoft Store en «Descargas y actualizaciones»: pulsa «Obtener actualizaciones»."); }
                catch (Exception ex) { Error("No se pudo abrir Microsoft Store: " + ex.Message); }
            }
        }

        // ---------------- Procesos de inicio: orden y omitidos ----------------

        void UpdateVigilanteBtn()
        {
            extraBtn.Content = Vigilante.Enabled ? "Vigilante: encendido" : "Vigilante: apagado";
            extraBtn.ToolTip = "Cuando cierras un programa que apagaste aquí, el vigilante apaga lo que dejó en marcha por detrás " +
                               "y mantiene el estado actual de la telemetría, los ajustes de Windows y las optimizaciones: si algo los cambia fuera de la app, los revierte (los cambios, hazlos desde la app). " +
                               "Funciona por avisos de Windows y una comprobación cada 10 minutos: no gasta CPU mientras espera.";
        }

        async void ToggleVigilante()
        {
            if (!Proc.IsAdmin) { Error("Para el vigilante hace falta abrir la app como administrador."); return; }
            bool on = !Vigilante.Enabled;
            SetBusy(true, on ? "Encendiendo el vigilante…" : "Apagando el vigilante…");
            string err = null, detail = null;
            bool ok = false;
            var gs = groups;
            try { ok = await StaTask.Run(() => { Vigilante.WriteList(gs); return Vigilante.SetEnabled(on, out detail); }); }
            catch (Exception ex) { err = ex.Message; }
            SetBusy(false);
            UpdateVigilanteBtn();
            if (err != null) Error("No se pudo cambiar el vigilante: " + err);
            else if (!ok) Error("El vigilante no quedó " + (on ? "encendido" : "apagado") + " del todo: " + detail + ".");
            else Status(on ? "Vigilante encendido (comprobado: " + detail + "). Cuando cierres un programa apagado, se apagará lo que deje por detrás, y mantiene el estado actual de telemetría, ajustes y optimizaciones (los cambios, hazlos desde la app). Arranca solo al iniciar sesión."
                           : "Vigilante apagado (comprobado: " + detail + "). No volverá a arrancar al iniciar sesión.");
        }

        void RefreshStartupLists()
        {
            if (groups.Count > 0) Vigilante.WriteList(groups);
            var omitted = new HashSet<string>(Settings.GetList("inicio.omitidos"), StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups) g.Omitted = omitted.Contains(g.Name);

            Func<StartupGroup, double> key;
            if (sortCol == "status") key = g => g.StartupRatio;
            else key = g => g.Score;
            IEnumerable<StartupGroup> ordered;
            if (sortCol == "name")
                ordered = sortDesc ? groups.OrderByDescending(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                                   : groups.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);
            else
                ordered = (sortDesc ? groups.OrderByDescending(key) : groups.OrderBy(key))
                    .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);
            var list = ordered.ToList();

            startupList.ItemsSource = list.Where(g => !g.Omitted).ToList();
            var om = list.Where(g => g.Omitted).ToList();
            omittedList.ItemsSource = om;
            omittedList.Visibility = showOmitted ? Visibility.Visible : Visibility.Collapsed;
            omittedBtn.Visibility = om.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            omittedBtn.Content = (showOmitted ? "▾  " : "▸  ") + "Programas omitidos (" + om.Count + ")  ·  " + (showOmitted ? "ocultar" : "mostrar");

            string arrow = sortDesc ? "  ▼" : "  ▲";
            sortName.Content = "Programa" + (sortCol == "name" ? arrow : "");
            sortImpact.Content = "Impacto (memoria en uso)" + (sortCol == "impact" ? arrow : "");
            sortStatus.Content = "Inicio automático" + (sortCol == "status" ? arrow : "");
            if (page == "startup") UpdateSummary();
        }

        void ToggleOmit(StartupGroup g)
        {
            var list = Settings.GetList("inicio.omitidos");
            bool omit = !g.Omitted;
            list.RemoveAll(x => x.Equals(g.Name, StringComparison.OrdinalIgnoreCase));
            if (omit) list.Add(g.Name);
            Settings.PutList("inicio.omitidos", list);
            RefreshStartupLists();
            Status(omit ? "«" + g.Name + "» se movió a la lista de omitidos. Su estado de inicio no cambia."
                        : "«" + g.Name + "» volvió a la lista principal.");
        }

        // ---------------- Actualizar programas ----------------

        /// <summary>Programas de la vista actual: con actualización (o recién actualizados) o todos.</summary>
        IEnumerable<AppUpdate> VisibleApps()
        {
            return updView == "all" ? apps : apps.Where(a => a.HasUpdate || a.State != UpdState.None);
        }

        void RefreshUpdLists()
        {
            var vis = VisibleApps().ToList();
            updList.ItemsSource = vis.Where(a => !a.Omitted).ToList();
            // Los omitidos se ven siempre (aunque no tengan actualización o estén anclados): si no, no habría dónde quitarlos
            var om = apps.Where(a => a.Omitted).ToList();
            updOmittedList.ItemsSource = om;
            updOmittedList.Visibility = showUpdOmitted ? Visibility.Visible : Visibility.Collapsed;
            updOmittedBtn.Visibility = om.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            updOmittedBtn.Content = (showUpdOmitted ? "▾  " : "▸  ") + "Programas omitidos (" + om.Count + ")  ·  " + (showUpdOmitted ? "ocultar" : "mostrar");
            int n = apps.Count(a => a.HasUpdate && !a.Omitted);
            updViewUpdates.Content = "Con actualización (" + n + ")";
            updViewAll.Content = "Todos los programas (" + apps.Count + ")";
            updViewUpdates.IsChecked = updView != "all";
            updViewAll.IsChecked = updView == "all";
            if (page == "updates") UpdateSummary();
        }

        void SetUpdView(string v)
        {
            if (updView == v) return;
            updView = v;
            Settings.Put("actualizar.vista", v);
            RefreshUpdLists();
            UpdateEmpty();
        }

        void ToggleUpdOmit(AppUpdate a)
        {
            var list = Settings.GetList("actualizar.omitidos");
            bool omit = !a.Omitted;
            list.RemoveAll(x => x.Equals(a.Id, StringComparison.OrdinalIgnoreCase));
            if (omit) list.Add(a.Id);
            Settings.PutList("actualizar.omitidos", list);
            a.Omitted = omit;
            if (omit) a.Checked = false;
            RefreshUpdLists();
            UpdateEmpty();
            Status(omit ? "«" + a.Name + "» se movió a omitidos: no se actualizará ni contará como pendiente."
                        : "«" + a.Name + "» volvió a la lista principal.");
        }

        void SaveAutoUpdates(AppUpdate changed)
        {
            // Conserva los de otras búsquedas (programas que ahora no aparecen) y aplica los de esta.
            var ids = SoftwareUpdater.AutoIds();
            foreach (var a in apps) { if (a.Auto) ids.Add(a.Id); else ids.Remove(a.Id); }
            Settings.PutList("actualizar.auto", ids.OrderBy(x => x));
            if (!changed.Auto) { Status("«" + changed.Name + "» ya no se actualizará automáticamente."); return; }
            if (AutoClean.IsRegistered())
                Status("«" + changed.Name + "» se actualizará solo durante la limpieza automática (" + AutoClean.Describe() + ").");
            else
                Status("«" + changed.Name + "» se actualizará durante la limpieza automática, pero ahora está desactivada: actívala en «Limpieza automática».", true);
        }

        async void UpdateApps(List<AppUpdate> list)
        {
            if (list.Count == 0) return;
            if (updating || isBusy) { Status("Espera a que termine la operación en curso.", true); return; }
            string names = string.Join("\n", list.Take(12).Select(a => "  • " + a.Name + "  (" + a.VersionText + " → " + a.Available + ")")) +
                           (list.Count > 12 ? "\n  … y " + (list.Count - 12) + " más" : "");
            var r = Dialog.Show(w, "Se " + (list.Count == 1 ? "actualizará" : "actualizarán") + " en silencio:\n\n" + names +
                "\n\nCierra esos programas antes: si alguno está abierto, la actualización puede fallar o cerrarlo.\n\n¿Continuar?",
                "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;

            updating = true; isBusy = true;
            navPanel.IsEnabled = false; rescanBtn.IsEnabled = false;
            foreach (var a in list) a.SetState(UpdState.Queued);
            UpdateSummary();
            int ok = 0, restart = 0;
            var failed = new List<AppUpdate>();
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                a.SetState(UpdState.Updating);
                Status("Actualizando " + (i + 1) + " de " + list.Count + ": " + a.Name + "…", true);
                string msg = null;
                UpdState st;
                try { st = await Task.Run(() => SoftwareUpdater.Update(a, out msg)); }
                catch (Exception ex) { st = UpdState.Failed; msg = ex.Message; Log.Write("Actualizar " + a.Id + ": " + ex); }
                a.SetState(st, msg);
                if (st == UpdState.Done || st == UpdState.DoneRestart) { ok++; a.Checked = false; if (st == UpdState.DoneRestart) restart++; }
                else failed.Add(a);
            }
            updating = false; isBusy = false;
            navPanel.IsEnabled = true; rescanBtn.IsEnabled = true;
            RefreshUpdLists();
            string text = "Listo: " + ok + (ok == 1 ? " programa actualizado." : " programas actualizados.");
            if (restart > 0) text += " Reinicia el equipo para completar " + (restart == 1 ? "una de ellas." : restart + " de ellas.");
            if (failed.Count > 0) text += " No se pudo con: " + string.Join(", ", failed.Select(a => a.Name)) + " (pasa el ratón sobre «Error» para ver el motivo).";
            Status(text, failed.Count > 0 || restart > 0);
        }

        // ---------------- Limpieza automática ----------------

        void LoadAuto()
        {
            loadingAuto = true;
            savedAuto = null;
            autoGroups = AutoClean.BuildGroups();
            autoList.ItemsSource = autoGroups;
            int fi = Array.IndexOf(AutoClean.Freqs, AutoClean.Freq);
            autoFreq.SelectedIndex = fi < 0 ? 1 : fi;
            autoDay.SelectedIndex = AutoClean.Day;
            int hi = Array.IndexOf(AutoClean.Hours(), AutoClean.Hour);
            autoHour.SelectedIndex = hi < 0 ? 24 : hi;
            int di = Array.IndexOf(AutoClean.Delays, AutoClean.Delay);
            autoDelay.SelectedIndex = di < 0 ? 0 : di;
            autoNotify.IsChecked = AutoClean.Notify;
            autoDay.IsEnabled = autoFreq.SelectedIndex != 0;
            autoEnabled.IsChecked = AutoClean.IsRegistered();
            loadingAuto = false;
            savedAuto = AutoSnapshot();
            UpdateCookieText();
            UpdateAutoState();
        }

        string AutoSnapshot()
        {
            return string.Join("|", new[]
            {
                autoFreq.SelectedIndex.ToString(), autoDay.SelectedIndex.ToString(), (string)autoHour.SelectedItem ?? "",
                autoDelay.SelectedIndex.ToString(), (autoNotify.IsChecked == true).ToString(), (autoEnabled.IsChecked == true).ToString(),
                string.Join(",", autoGroups.SelectMany(g => g.Items).Where(i => i.Checked).Select(i => i.Key).OrderBy(k => k))
            });
        }

        bool AutoDirty() { return savedAuto != null && !loadingAuto && AutoSnapshot() != savedAuto; }

        /// <summary>La línea de estado refleja solo lo guardado; si hay cambios pendientes, lo avisa.</summary>
        void UpdateAutoState()
        {
            if (loadingAuto || page != "auto") return;
            bool dirty = AutoDirty();
            if (dirty)
            {
                string f = AutoClean.Freqs[Math.Max(0, autoFreq.SelectedIndex)];
                string now = AutoClean.Describe(f, autoDay.SelectedIndex, (string)autoHour.SelectedItem ?? "12:00");
                autoState.Foreground = Theme.Warn;
                autoState.Text = "Cambios sin guardar" + (autoEnabled.IsChecked == true ? " · quedará: " + now : "") +
                                 ". Pulsa «Guardar» para aplicarlos; hasta entonces sigue valiendo la configuración anterior.";
            }
            else
            {
                bool on = AutoClean.IsRegistered();
                autoState.Foreground = on ? Theme.Green : Theme.Muted;
                autoState.Text = (autoSavedAt.HasValue ? "✓ Configuración guardada a las " + autoSavedAt.Value.ToString("HH:mm:ss") + ".\n" : "") + AutoClean.Status();
            }
            cleanBtn.IsEnabled = dirty;
            UpdateSummary();
        }

        void UpdateCookieText()
        {
            var wl = BrowserCleaner.Whitelist();
            autoCookies.Text = wl.Count == 0
                ? "La lista está vacía: si incluyes las cookies en la limpieza, se borrarán todas."
                : "No se borran las cookies de estas webs (" + wl.Count + "): " + string.Join(", ", wl) + ".";
        }

        void StoreAutoFields()
        {
            Settings.Put("auto.frecuencia", AutoClean.Freqs[Math.Max(0, autoFreq.SelectedIndex)]);
            Settings.Put("auto.dia", Math.Max(0, autoDay.SelectedIndex).ToString());
            Settings.Put("auto.hora", (string)autoHour.SelectedItem ?? "12:00");
            Settings.Put("auto.demora", AutoClean.Delays[Math.Max(0, autoDelay.SelectedIndex)].ToString());
            Settings.Put("auto.notificar", autoNotify.IsChecked == true ? "1" : "0");
            AutoClean.SaveItems(autoGroups);
        }

        void SaveAuto()
        {
            try
            {
                StoreAutoFields();
                bool enable = autoEnabled.IsChecked == true;
                if (enable && !autoGroups.SelectMany(g => g.Items).Any(i => i.Checked))
                {
                    Status("Selecciona al menos un elemento para la limpieza automática.", true);
                    autoEnabled.IsChecked = AutoClean.IsRegistered();
                    return;
                }
                if (enable) AutoClean.Register(); else AutoClean.Unregister();
                autoEnabled.IsChecked = AutoClean.IsRegistered();
                autoSavedAt = DateTime.Now;
                savedAuto = AutoSnapshot();
                Status(enable ? "✓ Configuración guardada. Limpieza automática: " + AutoClean.Describe() + "." : "✓ Configuración guardada. La limpieza automática está desactivada.");
            }
            catch (Exception ex)
            {
                Log.Write("Error guardando la limpieza automática: " + ex);
                Error("No se pudo programar la limpieza: " + ex.Message);
                autoEnabled.IsChecked = AutoClean.IsRegistered();
            }
            UpdateAutoState();
        }

        async void RunAutoNow()
        {
            if (isBusy) return;
            if (AutoDirty())
            {
                if (Dialog.Show(w, "Hay cambios sin guardar en la limpieza automática. Se guardarán antes de limpiar.\n\n¿Continuar?",
                        "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                SaveAuto();
                if (AutoDirty()) return; // no se pudo guardar
            }
            if (!autoGroups.SelectMany(g => g.Items).Any(i => i.Checked)) { Status("No hay elementos seleccionados.", true); return; }
            if (Dialog.Show(w, "Se limpiará ahora todo lo seleccionado, igual que lo haría la limpieza automática (los navegadores abiertos se omiten).\n\n¿Continuar?",
                    "Afinador PC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            SetBusy(true, "Limpiando…");
            try
            {
                string r = await StaTask.Run(() => AutoClean.Run(false));
                Status("Listo: " + r);
            }
            catch (Exception ex) { Error("Error: " + ex.Message); }
            finally { SetBusy(false); }
            foreach (var k in new[] { "disk", "browser", "registry", "shortcuts", "privacy" }) lastScan.Remove(k);
            UpdateAutoState();
        }

        void RestoreRegistry()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                InitialDirectory = AppPaths.BackupDir,
                Filter = "Copias de registro (*.reg)|*.reg",
                Title = "Elige la copia de seguridad a restaurar"
            };
            if (dlg.ShowDialog(w) != true) return;
            if (Dialog.Show(w, "Se volverán a importar al registro las entradas de:\n" + dlg.FileName + "\n\n¿Continuar?", "Afinador PC",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string output;
            bool ok = RegistryCleaner.Restore(dlg.FileName, out output);
            Dialog.Show(w, ok ? "Copia restaurada correctamente." : "No se pudo restaurar:\n" + output, "Afinador PC",
                MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Error);
            lastScan.Remove("registry");
            Rescan();
        }

        void EditWhitelist()
        {
            var items = BrowserCleaner.Whitelist();
            var fg = Theme.Text;
            var d = new Window
            {
                Title = "Cookies permitidas", Width = 600, Height = 560, Owner = w,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                Background = Theme.Background, Foreground = Theme.Text, FontFamily = Theme.Font, FontWeight = FontWeights.Medium, FontSize = 15.5
            };
            // Mismos recursos (colores del tema actual) para que los estilos de botones resuelvan sus pinceles
            foreach (var key in w.Resources.Keys) d.Resources[key] = w.Resources[key];
            var root = new DockPanel { Margin = new Thickness(18) };
            var info = new TextBlock
            {
                Text = "Las cookies de estas webs no se borran (ni en la limpieza manual ni en la automática), así no se cierra tu sesión en ellas.\n\n" +
                       "• «google.com»: ese dominio y sus subdominios.\n• «amazon»: cualquier web con ese nombre (amazon.com, amazon.es…), como en AVG.",
                TextWrapping = TextWrapping.Wrap, Foreground = fg, Margin = new Thickness(0, 0, 0, 12)
            };
            DockPanel.SetDock(info, Dock.Top);
            var addRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(addRow, Dock.Top);
            var add = new Button { Content = "Agregar", Margin = new Thickness(8, 0, 0, 0), Style = (Style)w.FindResource("Ghost") };
            DockPanel.SetDock(add, Dock.Right);
            var tb = new TextBox { Padding = new Thickness(6, 5, 6, 5), BorderBrush = Theme.Border, Background = Theme.Card, Foreground = Theme.Text, CaretBrush = Theme.Text, VerticalContentAlignment = VerticalAlignment.Center };
            addRow.Children.Add(add);
            addRow.Children.Add(tb);
            var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            var import = new Button { Content = "Importar de AVG", Margin = new Thickness(0, 0, 8, 0), Style = (Style)w.FindResource("Ghost") };
            var remove = new Button { Content = "Quitar seleccionado", Margin = new Thickness(0, 0, 8, 0), Style = (Style)w.FindResource("Ghost") };
            var close = new Button { Content = "Guardar y cerrar", IsDefault = false, Style = (Style)w.FindResource("Primary"), Padding = new Thickness(18, 8, 18, 8) };
            bottom.Children.Add(import);
            bottom.Children.Add(remove);
            bottom.Children.Add(close);
            var lb = new ListBox { BorderBrush = Theme.Border, Background = Theme.Card, Foreground = Theme.Text, FontWeight = FontWeights.SemiBold, Padding = new Thickness(4) };
            foreach (var i in items) lb.Items.Add(i);
            root.Children.Add(info);
            root.Children.Add(addRow);
            root.Children.Add(bottom);
            root.Children.Add(lb);
            d.Content = root;

            Action doAdd = () =>
            {
                string dom = BrowserCleaner.NormalizeDomain(tb.Text);
                if (dom == null) { Dialog.Show(d, "Escribe un dominio válido, por ejemplo: google.com", "Cookies permitidas"); return; }
                if (!lb.Items.Contains(dom)) lb.Items.Add(dom);
                tb.Text = "";
                tb.Focus();
            };
            add.Click += delegate { doAdd(); };
            tb.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) doAdd(); };
            remove.Click += delegate { if (lb.SelectedItem != null) lb.Items.Remove(lb.SelectedItem); };
            import.Click += delegate
            {
                var avg = BrowserCleaner.ReadAvgWhitelist();
                int added = 0;
                foreach (var x in avg) if (!lb.Items.Contains(x)) { lb.Items.Add(x); added++; }
                Dialog.Show(d, avg.Count == 0 ? "No se encontró una lista de AVG TuneUp en este equipo."
                                                  : "Se agregaron " + added + " de " + avg.Count + " webs de la lista de AVG TuneUp.", "Cookies permitidas");
            };
            close.Click += delegate { d.Close(); };
            d.ShowDialog();

            var newList = lb.Items.Cast<string>().ToList();
            if (!newList.SequenceEqual(items))
            {
                Settings.PutList(BrowserCleaner.WhitelistKey, newList);
                lastScan.Remove("browser");
                if (page == "browser") Rescan();
                if (page == "auto") UpdateCookieText();
                Status("Lista de cookies permitidas guardada (" + newList.Count + " webs).");
            }
        }
    }
}
