using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace AfinadorPC
{
    /// <summary>
    /// Resto de los ajustes: apps de Microsoft, rendimiento, más preferencias,
    /// sistema y las acciones permanentes. Fuera a propósito: red (DNS, IPv6, Teredo; el usuario lo descartó),
    /// avisos de RDP sin firmar (quita una protección), bloqueo de Adobe por «hosts» (descarga una lista de un
    /// tercero), O&amp;O ShutUp10 (descarga un ejecutable) y «menú Inicio anterior» (no funciona en Windows actual).
    /// </summary>
    static partial class WinTweaks
    {
        static void T(string key, string on, string off) { StateTexts[key] = new[] { on, off }; }

        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows";
        const string Svc = @"SYSTEM\CurrentControlSet\Services\";

        static void AddMore(List<Def> l)
        {
            // ---------- Privacidad (añadidos) ----------
            l.Add(new Def
            {
                Key = "devicemeta", Group = "privacy", Name = "No descargar apps de acompañamiento de dispositivos",
                Desc = "Al conectar un dispositivo (impresora, ratón, auriculares…), Windows no descarga de internet su información ni sus apps del fabricante.",
                Ops = { D(HKLM, Pol + @"\Device Metadata", "PreventDeviceMetadataFromNetwork", 1, null) }
            });
            T("devicemeta", "Windows no descarga apps de los fabricantes al conectar dispositivos", "Windows puede descargar apps del fabricante al conectar un dispositivo");

            // ---------- Apps de Microsoft y navegadores ----------
            l.Add(new Def
            {
                Key = "widgets", Group = "apps", Name = "Desactivar los Widgets",
                Desc = "Quita el panel de Widgets (noticias, tiempo, bolsa) y su botón de la barra de tareas. La app sigue instalada; para borrarla, abajo hay una acción permanente.",
                Explorer = true,
                Ops = { D(HKLM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null) },
                Note = "Windows 11 protege esta clave con su controlador UCPD: no se deja cambiar ni como administrador ni como SYSTEM (probado). Para quitarlos usa «Desinstalar los Widgets» en Acciones permanentes."
            });
            T("widgets", "los Widgets están desactivados", "los Widgets están disponibles");
            l.Add(new Def
            {
                Key = "copilot", Group = "apps", Name = "Desactivar Copilot y la IA de Windows",
                Desc = "Apaga Copilot, Recall (capturas de lo que haces) y las funciones de IA del Bloc de notas, y quita el botón de Copilot. No desinstala nada; abajo hay una acción permanente.",
                Explorer = true,
                Ops =
                {
                    D(HKCU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                    D(HKLM, Pol + @"\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                    D(HKLM, Pol + @"\WindowsAI", "DisableAIDataAnalysis", 1, null),
                    D(HKLM, Pol + @"\WindowsAI", "AllowRecallEnablement", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures", 1, null),
                    D(HKCU, Adv, "ShowCopilotButton", 0, null)
                }
            });
            T("copilot", "Copilot, Recall y la IA del Bloc de notas están desactivados", "Copilot y las funciones de IA de Windows están disponibles");
            l.Add(new Def
            {
                Key = "onedrive", Group = "apps", Name = "Desactivar OneDrive",
                Desc = "Impide que OneDrive se use y sincronice (directiva de Windows). Tus archivos de la carpeta OneDrive se quedan en el equipo, pero dejan de sincronizarse. Abajo hay una acción para desinstalarlo.",
                Ops = { D(HKLM, Pol + @"\OneDrive", "DisableFileSyncNGSC", 1, null) },
                Note = "Si usas OneDrive para sincronizar, no lo apliques."
            });
            T("onedrive", "OneDrive está bloqueado y no sincroniza", "OneDrive puede usarse y sincronizar");
            l.Add(new Def
            {
                Key = "edgebg", Group = "apps", Name = "Edge sin arranque anticipado ni segundo plano",
                Desc = "Edge deja de precargarse al iniciar Windows y de seguir abierto en segundo plano al cerrarlo. Ahorra memoria aunque no lo uses.",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0, null)
                }
            });
            T("edgebg", "Edge no se precarga ni se queda en segundo plano", "Edge puede precargarse al iniciar y quedarse en segundo plano");
            const string Edge = @"SOFTWARE\Policies\Microsoft\Edge";
            l.Add(new Def
            {
                Key = "edgedebloat", Group = "apps", Name = "Edge sin extras",
                Desc = "Quita de Edge la bienvenida, las recomendaciones, Colecciones, el asistente de compras, Rewards, la cartera, los widgets y el acceso directo que crea al actualizarse. La telemetría de Edge no está aquí: la tienes en la página Telemetría.",
                Ops =
                {
                    D(HKLM, Edge, "ShowRecommendationsEnabled", 0, null),
                    D(HKLM, Edge, "HideFirstRunExperience", 1, null),
                    D(HKLM, Edge, "ConfigureDoNotTrack", 1, null), D(HKLM, Edge, "AlternateErrorPagesEnabled", 0, null),
                    D(HKLM, Edge, "EdgeCollectionsEnabled", 0, null), D(HKLM, Edge, "EdgeShoppingAssistantEnabled", 0, null),
                    D(HKLM, Edge, "MicrosoftEdgeInsiderPromotionEnabled", 0, null), D(HKLM, Edge, "ShowMicrosoftRewards", 0, null),
                    D(HKLM, Edge, "WebWidgetAllowed", 0, null),
                    D(HKLM, Edge, "EdgeAssetDeliveryServiceEnabled", 0, null), D(HKLM, Edge, "CryptoWalletEnabled", 0, null),
                    D(HKLM, Edge, "WalletDonationEnabled", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\EdgeUpdate", "CreateDesktopShortcutDefault", 0, null)
                },
                Note = "Edge mostrará «Administrado por tu organización»: es normal con directivas."
            });
            T("edgedebloat", "Edge funciona sin extras", "Edge muestra sus extras");
            const string Brave = @"SOFTWARE\Policies\BraveSoftware\Brave";
            l.Add(new Def
            {
                Key = "brave", Group = "apps", Name = "Brave sin extras",
                Desc = "Quita de Brave Rewards, Wallet, VPN, Leo (IA), Noticias, Talk, las ventanas Tor. Las métricas y estadísticas de uso de Brave no están aquí: las tienes en la página Telemetría.",
                Ops =
                {
                    D(HKLM, Brave, "BraveRewardsDisabled", 1, null), D(HKLM, Brave, "BraveWalletDisabled", 1, null),
                    D(HKLM, Brave, "BraveVPNDisabled", 1, null), D(HKLM, Brave, "BraveAIChatEnabled", 0, null),
                    D(HKLM, Brave, "BraveNewsDisabled", 1, null),
                    D(HKLM, Brave, "BraveTalkDisabled", 1, null), D(HKLM, Brave, "TorDisabled", 1, null),
                    D(HKLM, Brave, "SafeBrowsingExtendedReportingEnabled", 0, null)
                },
                Note = "Se nota al reiniciar Brave. Brave mostrará «Administrado por tu organización»."
            });
            T("brave", "Brave funciona sin Rewards, Wallet, VPN ni Leo", "Brave muestra Rewards, Wallet, VPN y Leo");
            l.Add(new Def
            {
                Key = "storesearch", Group = "apps", Name = "Sin resultados de Microsoft Store en la búsqueda",
                Desc = "La búsqueda del menú Inicio deja de sugerir apps de la Microsoft Store (bloquea el archivo de sugerencias de Microsoft Store).",
                Detect = () => { string f = StoreDb(); return File.Exists(f) ? (bool?)HasDeny(f, false) : null; },
                UnknownNote = "La Microsoft Store todavía no ha creado su archivo de búsqueda: ábrela una vez y pulsa «Volver a analizar».",
                Custom = on => { string f = StoreDb(); if (!File.Exists(f)) throw new Exception("Microsoft Store aún no ha creado su archivo de búsqueda (store.db)."); SetDeny(f, false, on); }
            });
            T("storesearch", "la búsqueda no sugiere apps de Microsoft Store", "la búsqueda puede sugerir apps de Microsoft Store");
            const string Outlook = @"Software\Microsoft\Office\16.0\Outlook";
            l.Add(new Def
            {
                Key = "newoutlook", Group = "apps", Name = "Usar el nuevo Outlook",
                Desc = "Abre el nuevo Outlook en lugar del clásico y quita la migración automática forzada. Apágalo para volver al Outlook clásico.",
                Ops =
                {
                    D(HKCU, Outlook + @"\Preferences", "UseNewOutlook", 1, 0),
                    D(HKCU, Outlook + @"\Options\General", "HideNewOutlookToggle", 0, null),
                    D(HKCU, @"Software\Policies\Microsoft\Office\16.0\Outlook\Options\General", "DoNewOutlookAutoMigration", 0, null),
                    D(HKCU, Outlook + @"\Preferences", "NewOutlookMigrationUserSetting", 0, null)
                }
            });
            T("newoutlook", "Outlook abre la versión nueva", "Outlook abre la versión clásica");

            // ---------- Espacio (añadido) ----------
            l.Add(new Def
            {
                Key = "storagesense", Group = "space", Name = "Desactivar el Sensor de almacenamiento",
                Desc = "Windows deja de borrar por su cuenta temporales, la papelera y archivos de Descargas. Útil si prefieres que limpie solo Afinador PC.",
                Ops = { D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 0, 1) }
            });
            T("storagesense", "Windows no borra archivos por su cuenta", "el Sensor de almacenamiento puede borrar archivos automáticamente");

            // ---------- Rendimiento ----------
            l.Add(new Def
            {
                Key = "visualfx", Group = "perf", Name = "Efectos visuales en modo rendimiento",
                Desc = "Quita animaciones, sombras, transparencias de selección y la vista previa del escritorio, y acorta el retardo de los menús. Más fluido en equipos lentos.",
                Ops =
                {
                    S(HKCU, @"Control Panel\Desktop", "DragFullWindows", "0", "1"),
                    S(HKCU, @"Control Panel\Desktop", "MenuShowDelay", "200", "400"),
                    B(HKCU, @"Control Panel\Desktop", "UserPreferencesMask", new byte[] { 144, 18, 3, 128, 16, 0, 0, 0 }, new byte[] { 158, 30, 7, 128, 18, 0, 0, 0 }),
                    S(HKCU, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"),
                    S(HKCU, @"Control Panel\Keyboard", "KeyboardDelay", "0", "1"),
                    D(HKCU, Adv, "ListviewAlphaSelect", 0, 1),
                    D(HKCU, Adv, "ListviewShadow", 0, 1),
                    D(HKCU, Adv, "TaskbarAnimations", 0, 1),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3, 0),
                    D(HKCU, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, 1)
                },
                Note = "Se ve por completo al cerrar sesión y volver a entrar."
            });
            T("visualfx", "los efectos visuales están reducidos al mínimo", "Windows muestra animaciones y efectos visuales");
            l.Add(new Def
            {
                Key = "bgapps", Group = "perf", Name = "Bloquear todas las apps en segundo plano",
                Desc = "Ninguna app de Microsoft Store puede ejecutarse en segundo plano (notificaciones en vivo, sincronización). En «Procesos de inicio» puedes hacerlo app por app.",
                Ops = { D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0) }
            });
            T("bgapps", "ninguna app de Microsoft Store funciona en segundo plano", "las apps de Microsoft Store pueden funcionar en segundo plano");
            l.Add(new Def
            {
                Key = "searchidx", Group = "perf", Name = "Desactivar la indexación de búsqueda",
                Desc = "Apaga el servicio que indexa tus archivos. Ahorra disco y CPU, pero las búsquedas en el menú Inicio y el Explorador serán mucho más lentas.",
                Ops = { D(HKLM, Svc + "WSearch", "Start", 4, 2) },
                StopServices = new[] { "WSearch" }
            });
            T("searchidx", "Windows no indexa tus archivos (búsquedas lentas)", "Windows indexa tus archivos para buscar rápido");
            l.Add(new Def
            {
                Key = "svcmanual", Group = "perf", Name = "Desactivar servicios poco usados (archivos sin conexión y conexión compartida)",
                Desc = "Deshabilita «Archivos sin conexión» (CscService) y «Conexión compartida a internet» (SharedAccess), y pone «Servicio de almacenamiento» (StorSvc) en inicio manual: solo arranca cuando Windows lo necesita. Aviso: la zona con cobertura móvil (hotspot) usa SharedAccess.",
                Ops =
                {
                    D(HKLM, Svc + "CscService", "Start", 4, 3),
                    D(HKLM, Svc + "SharedAccess", "Start", 4, 3),
                    D(HKLM, Svc + "StorSvc", "Start", 3, 2)
                },
                Note = "Se nota tras reiniciar."
            });
            T("svcmanual", "esos tres servicios no arrancan con Windows (dos deshabilitados y uno en manual)", "esos servicios arrancan según el valor de Windows");
            l.Add(new Def
            {
                Key = "svchost", Group = "perf", Name = "Agrupar los servicios en menos procesos",
                Desc = "Windows separa cada servicio en su propio proceso «svchost.exe» si hay más de 3,5 GB de RAM. Agruparlos reduce mucho el número de procesos. Compensa con 12 GB de RAM o menos; puede dar problemas con Xbox.",
                Ops = { D(HKLM, @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", RamKB(), 3670016) },
                Note = "Se nota tras reiniciar. Tu equipo tiene " + Fmt.Size((long)RamKB() * 1024) + " de RAM."
            });
            T("svchost", "los servicios se agrupan en menos procesos svchost", "cada servicio va en su propio proceso svchost");
            l.Add(new Def
            {
                Key = "mpo", Group = "perf", Name = "Desactivar la superposición multiplano (MPO)",
                Desc = "Soluciona parpadeos, pantallazos negros y tirones en algunos equipos (sobre todo con NVIDIA y varios monitores). Si no tienes esos problemas, no hace falta.",
                Ops = { D(HKLM, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5, null) },
                Note = "Se nota tras reiniciar."
            });
            T("mpo", "la superposición multiplano está desactivada", "la superposición multiplano está activa (valor de Windows)");

            // ---------- Preferencias (añadidas) ----------
            l.Add(new Def
            {
                Key = "darktheme", Group = "prefs", Name = "Tema oscuro de Windows",
                Desc = "Windows y las apps usan el modo oscuro.",
                Ops =
                {
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0, 1),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0, 1)
                }
            });
            T("darktheme", "Windows usa el tema oscuro", "Windows usa el tema claro");
            l.Add(new Def
            {
                Key = "taskleft", Group = "prefs", Name = "Barra de tareas alineada a la izquierda",
                Desc = "Los iconos de la barra de tareas y el botón Inicio van a la izquierda, como en Windows 10.",
                Explorer = true, Ops = { D(HKCU, Adv, "TaskbarAl", 0, null) }
            });
            T("taskleft", "los iconos de la barra de tareas están a la izquierda", "los iconos de la barra de tareas están centrados");
            l.Add(new Def
            {
                Key = "hidesearch", Group = "prefs", Name = "Ocultar la búsqueda de la barra de tareas",
                Desc = "Quita el cuadro o botón de búsqueda de la barra de tareas. Puedes seguir buscando al abrir el menú Inicio y escribir.",
                Explorer = true, Ops = { D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0, 1) }
            });
            T("hidesearch", "la barra de tareas no muestra la búsqueda", "la barra de tareas muestra la búsqueda");
            l.Add(new Def
            {
                Key = "hidetaskview", Group = "prefs", Name = "Ocultar el botón «Vista de tareas»",
                Desc = "Quita el botón de escritorios virtuales de la barra de tareas (sigue disponible con Win+Tab).",
                Explorer = true, Ops = { D(HKCU, Adv, "ShowTaskViewButton", 0, 1) }
            });
            T("hidetaskview", "el botón «Vista de tareas» está oculto", "el botón «Vista de tareas» se muestra");
            l.Add(new Def
            {
                Key = "notifications", Group = "prefs", Name = "Desactivar notificaciones y calendario de la bandeja",
                Desc = "Quita el centro de notificaciones y los avisos emergentes. También desaparece el calendario al hacer clic en la hora.",
                Explorer = true,
                Ops =
                {
                    D(HKCU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", 1, null),
                    D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0, 1)
                }
            });
            T("notifications", "no hay notificaciones ni calendario en la bandeja", "Windows muestra notificaciones y el calendario");
            l.Add(new Def
            {
                Key = "scrollbars", Group = "prefs", Name = "Barras de desplazamiento siempre visibles",
                Desc = "Las barras de desplazamiento no se esconden cuando no mueves el ratón.",
                Ops = { D(HKCU, @"Control Panel\Accessibility", "DynamicScrollbars", 0, 1) }
            });
            T("scrollbars", "las barras de desplazamiento siempre se ven", "las barras de desplazamiento se ocultan solas");
            l.Add(new Def
            {
                Key = "nosnap", Group = "prefs", Name = "Desactivar el ajuste de ventanas (Snap)",
                Desc = "Las ventanas dejan de acoplarse a los bordes y esquinas al arrastrarlas.",
                Ops = { S(HKCU, @"Control Panel\Desktop", "WindowArrangementActive", "0", "1") },
                Note = "Se nota al cerrar sesión."
            });
            T("nosnap", "las ventanas no se acoplan a los bordes", "las ventanas se acoplan a los bordes (Snap)");
            l.Add(new Def
            {
                Key = "nogamemode", Group = "prefs", Name = "Desactivar el Modo de juego",
                Desc = "Windows deja de dar prioridad a los juegos cuando detecta uno. Algunos juegos van mejor sin él; en la mayoría conviene dejarlo.",
                Ops =
                {
                    D(HKCU, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 0, null),
                    D(HKCU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 0, null)
                }
            });
            T("nogamemode", "el Modo de juego está desactivado", "el Modo de juego está activo (valor de Windows)");
            l.Add(new Def
            {
                Key = "nolockscreen", Group = "prefs", Name = "Quitar la pantalla de bloqueo",
                Desc = "Al encender o bloquear, va directo a la pantalla de contraseña sin la imagen previa.",
                Ops = { D(HKLM, Pol + @"\Personalization", "NoLockScreen", 1, null) }
            });
            T("nolockscreen", "no hay pantalla de bloqueo previa", "Windows muestra la pantalla de bloqueo con imagen");
            l.Add(new Def
            {
                Key = "noblur", Group = "prefs", Name = "Sin desenfoque en el inicio de sesión",
                Desc = "La imagen de la pantalla de inicio de sesión se ve nítida, sin el efecto acrílico.",
                Ops = { D(HKLM, Pol + @"\System", "DisableAcrylicBackgroundOnLogon", 1, null) }
            });
            T("noblur", "el inicio de sesión se ve sin desenfoque", "el inicio de sesión se ve con desenfoque");
            l.Add(new Def
            {
                Key = "settingshome", Group = "prefs", Name = "Ocultar «Inicio» en Configuración",
                Desc = "Configuración abre directamente en «Sistema», sin la página de inicio con recomendaciones y anuncios de Microsoft 365.",
                Ops = { S(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "SettingsPageVisibility", "hide:home", null) }
            });
            T("settingshome", "Configuración abre sin la página de inicio", "Configuración abre en su página de inicio");
            l.Add(new Def
            {
                Key = "homegallery", Group = "prefs", Name = "Quitar «Inicio» y «Galería» del Explorador",
                Desc = "El Explorador abre en «Este equipo» y su panel lateral deja de mostrar «Inicio» y «Galería».",
                Explorer = true,
                Ops =
                {
                    D(HKCU, @"Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", "System.IsPinnedToNameSpaceTree", 0, null),
                    D(HKCU, @"Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", 0, null),
                    D(HKCU, Adv, "LaunchTo", 1, null)
                }
            });
            T("homegallery", "el Explorador abre en «Este equipo», sin Inicio ni Galería", "el Explorador abre en «Inicio» y muestra la Galería");
            l.Add(new Def
            {
                Key = "folderdiscovery", Group = "prefs", Name = "Desactivar la detección automática del tipo de carpeta",
                Desc = "El Explorador deja de cambiar la vista de las carpetas (fotos, música…) y de agrupar por fecha. Se borran las vistas guardadas por carpeta.",
                Explorer = true,
                Detect = () => Same(Registry.GetValue(@"HKEY_CURRENT_USER\" + Bags + @"\AllFolders\Shell", "FolderType", null), "NotSpecified"),
                Custom = on =>
                {
                    if (on)
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(Bags, false);
                        Registry.CurrentUser.DeleteSubKeyTree(BagMRU, false);
                        using (var k = Registry.CurrentUser.CreateSubKey(Bags + @"\AllFolders\Shell")) k.SetValue("FolderType", "NotSpecified");
                    }
                    else Registry.CurrentUser.DeleteSubKeyTree(Bags, false);  // Windows vuelve a su detección
                }
            });
            T("folderdiscovery", "las carpetas mantienen una vista genérica", "el Explorador elige la vista según el contenido");
            l.Add(new Def
            {
                Key = "bsodverbose", Group = "prefs", Name = "Pantalla azul con detalles técnicos",
                Desc = "Si Windows se bloquea, la pantalla azul muestra el código y los parámetros del error en lugar de la carita triste. Útil para diagnosticar.",
                Ops =
                {
                    D(HKLM, @"SYSTEM\CurrentControlSet\Control\CrashControl", "DisplayParameters", 1, null),
                    D(HKLM, @"SYSTEM\CurrentControlSet\Control\CrashControl", "DisableEmoticon", 1, null)
                }
            });
            T("bsodverbose", "la pantalla azul muestra los detalles técnicos", "la pantalla azul muestra solo la carita triste");
            l.Add(new Def
            {
                Key = "verboselogon", Group = "prefs", Name = "Mensajes detallados al iniciar y apagar",
                Desc = "Al encender, iniciar sesión y apagar, Windows dice qué está haciendo («Aplicando directivas…») en lugar de «Espere».",
                Ops = { D(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", 1, null) }
            });
            T("verboselogon", "Windows muestra mensajes detallados al iniciar y apagar", "Windows muestra solo «Espere»");
            l.Add(new Def
            {
                Key = "battery", Group = "prefs", Name = "Porcentaje de batería en la barra de tareas",
                Desc = "Muestra el porcentaje junto al icono de la batería. Solo tiene efecto en portátiles.",
                Explorer = true, Ops = { D(HKCU, Adv, "IsBatteryPercentageEnabled", 1, null) }
            });
            T("battery", "se muestra el porcentaje de batería", "solo se muestra el icono de la batería");

            // ---------- Sistema (añadidos) ----------
            l.Add(new Def
            {
                Key = "utc", Group = "system", Name = "Reloj en hora UTC (arranque dual con Linux)",
                Desc = "Windows guarda la hora del reloj interno en UTC, como Linux. Evita que la hora se desajuste al cambiar entre los dos. Útil si tienes Linux en el mismo equipo (arranque dual).",
                Ops = { Q(HKLM, @"SYSTEM\CurrentControlSet\Control\TimeZoneInformation", "RealTimeIsUniversal", 1, null) },
                Note = "Se nota tras reiniciar."
            });
            T("utc", "el reloj interno va en UTC (compatible con Linux)", "el reloj interno va en hora local");
            l.Add(new Def
            {
                Key = "s0network", Group = "system", Name = "Sin red durante la suspensión moderna",
                Desc = "En equipos con «Modern Standby», la red se desconecta al suspender: gasta menos y no se despierta para descargar. Sin efecto en equipos con suspensión clásica.",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "ACSettingIndex", 0, null),
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9", "DCSettingIndex", 0, null)
                }
            });
            T("s0network", "la red se desconecta en la suspensión moderna", "la red puede seguir activa en la suspensión moderna");
            l.Add(new Def
            {
                Key = "s3sleep", Group = "system", Name = "Usar la suspensión clásica (S3)",
                Desc = "En equipos con «Modern Standby», fuerza la suspensión de siempre (S3), que gasta menos. Solo funciona si la placa base admite S3.",
                Ops = { D(HKLM, @"SYSTEM\CurrentControlSet\Control\Power", "PlatformAoAcOverride", 0, null) },
                Note = "Se nota tras reiniciar."
            });
            T("s3sleep", "se fuerza la suspensión clásica S3", "Windows elige el tipo de suspensión");
            l.Add(new Def
            {
                Key = "wpbt", Group = "system", Name = "Bloquear programas instalados por la placa base (WPBT)",
                Desc = "Algunas placas (ASUS, Lenovo…) hacen que Windows instale al arrancar programas del fabricante guardados en la BIOS. Esto lo impide.",
                Ops = { D(HKLM, @"SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 1, null) }
            });
            T("wpbt", "Windows no ejecuta programas guardados en la BIOS", "la placa base puede instalar programas al arrancar");
            l.Add(new Def
            {
                Key = "logiblock", Group = "system", Name = "Bloquear la instalación automática de software de Logitech",
                Desc = "Impide que el «Logitech Download Assistant» se descargue e instale solo al conectar un periférico Logitech. Al activarlo se borran los archivos que haya en la carpeta LogiDownloadAssistant de Archivos de programa y se bloquea la escritura en ella.",
                AdminCustom = true,
                Detect = () => Directory.Exists(LogiDir) && HasDeny(LogiDir, true),
                Custom = on =>
                {
                    if (on)
                    {
                        Directory.CreateDirectory(LogiDir);
                        foreach (var f in Directory.GetFiles(LogiDir)) FileScan.TryDelete(f);
                        SetDeny(LogiDir, true, true);
                    }
                    else if (Directory.Exists(LogiDir)) SetDeny(LogiDir, true, false);
                }
            });
            T("logiblock", "el asistente de descarga de Logitech no puede instalarse", "Logitech puede instalar su asistente al conectar un periférico");
            l.Add(new Def
            {
                Key = "razerblock", Group = "system", Name = "Bloquear la instalación automática de software de Razer",
                Desc = "Impide que Razer Synapse se instale solo al conectar un periférico Razer. Aviso: también deja de descargar automáticamente los drivers de cualquier dispositivo nuevo desde Windows Update. Al activarlo se borran los archivos que haya en la carpeta Installer\\Razer de Windows y se bloquea la escritura en ella.",
                Ops =
                {
                    D(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0, 1),
                    D(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Device Installer", "DisableCoInstallers", 1, 0)
                },
                Extra = on =>
                {
                    if (on) { Directory.CreateDirectory(RazerDir); foreach (var f in Directory.GetFiles(RazerDir)) FileScan.TryDelete(f); SetDeny(RazerDir, true, true); }
                    else if (Directory.Exists(RazerDir)) SetDeny(RazerDir, true, false);
                }
            });
            T("razerblock", "Razer no puede instalarse solo y los drivers no se descargan automáticamente", "Windows descarga drivers y software del fabricante al conectar dispositivos");
            l.Add(new Def
            {
                Key = "bitlocker", Group = "actions", Name = "Descifrar C: (quitar BitLocker)",
                Desc = "Descifra la unidad del sistema. Gana algo de rendimiento en discos lentos, pero si te roban el equipo se pueden leer tus archivos. El descifrado tarda y sigue en segundo plano. Para volver a cifrar usa Configuración > Privacidad y seguridad > Cifrado del dispositivo (o «Administrar BitLocker» en el Panel de control): así guardas la clave de recuperación.",
                AdminCustom = true, ActionLabel = "Descifrar", OnBadge = "Sin cifrar", OffBadge = "Cifrada",
                Detect = BitLockerOff,
                Run = () =>
                {
                    var v = SystemVolume();
                    if (v == null) throw new Exception("BitLocker no está disponible en este equipo.");
                    var r = v.InvokeMethod("Decrypt", null, null);
                    uint code = Convert.ToUInt32(r["ReturnValue"]);
                    if (code != 0) throw new Exception("Windows no pudo empezar a descifrar (código " + code + ").");
                    return "Descifrado iniciado: sigue en segundo plano y puede tardar un buen rato.";
                }
            });
            T("bitlocker", "C: no está cifrada con BitLocker (o se está descifrando)", "C: está cifrada con BitLocker");

            // ---------- Acciones permanentes ----------
            l.Add(new Def
            {
                Key = "rm-widgets", Group = "actions", Name = "Desinstalar los Widgets",
                Desc = "Borra la app de Widgets (Web Experience Pack) y la de noticias que la alimenta («Experiencias de inicio», MicrosoftStartFeedProvider.exe) para todos los usuarios. Para recuperarlas habría que reinstalarlas desde la Microsoft Store.",
                AdminCustom = true, OnBadge = "Quitado", OffBadge = "Instalado",
                Detect = () => !Appx("MicrosoftWindows.Client.WebExperience") && !Appx("Microsoft.StartExperiencesApp"),
                Run = () => Ps("Get-AppxPackage -AllUsers *WebExperience*, *WidgetsPlatformRuntime*, *StartExperiencesApp* | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; " +
                               "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -like '*WebExperience*' -or $_.DisplayName -like '*StartExperiencesApp*' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null")
            });
            T("rm-widgets", "ni los Widgets ni su app de noticias están instalados", "los Widgets o su app de noticias siguen instalados");
            l.Add(new Def
            {
                Key = "rm-copilot", Group = "actions", Name = "Desinstalar Copilot y Recall",
                Desc = "Borra las apps Copilot y «Microsoft 365 Copilot» (antes «Office») para todos los usuarios y desactiva la característica Recall de Windows. Tus programas de Office de escritorio no se tocan.",
                AdminCustom = true, OnBadge = "Quitado", OffBadge = "Instalado",
                Detect = () => !Appx("Microsoft.Copilot") && !Appx("Microsoft.MicrosoftOfficeHub"),
                Run = () => Ps("Get-AppxPackage -AllUsers *Microsoft.Copilot*, *MicrosoftOfficeHub* | Remove-AppxPackage -AllUsers -ErrorAction SilentlyContinue; " +
                               "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -like '*Copilot*' -or $_.DisplayName -like '*OfficeHub*' } | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null; " +
                               "if (Get-WindowsOptionalFeature -Online -FeatureName Recall -ErrorAction SilentlyContinue) { Disable-WindowsOptionalFeature -Online -FeatureName Recall -NoRestart -ErrorAction SilentlyContinue | Out-Null }")
            });
            T("rm-copilot", "Copilot no está instalado", "Copilot o Microsoft 365 Copilot están instalados");
            l.Add(new Def
            {
                Key = "rm-edge", Group = "actions", Name = "Desinstalar Microsoft Edge",
                Desc = "Desinstala Edge con su propio instalador. Tu perfil (favoritos, contraseñas) se conserva por si lo reinstalas con «winget install Microsoft.Edge». WebView2, que usan otras apps, no se toca. Windows Update podría reinstalarlo. Si Edge está abierto, se cierra antes de desinstalarlo (guarda lo que tengas abierto).",
                AdminCustom = true, OnBadge = "Quitado", OffBadge = "Instalado",
                Detect = () => !File.Exists(EdgeExe),
                Run = RemoveEdge
            });
            T("rm-edge", "Edge no está instalado", "Edge está instalado");
            l.Add(new Def
            {
                Key = "rm-onedrive", Group = "actions", Name = "Desinstalar OneDrive",
                Desc = "Cierra y desinstala OneDrive. Los archivos de tu carpeta OneDrive se quedan en el equipo (los que solo estaban en la nube no se descargan). Se puede reinstalar con «winget install Microsoft.OneDrive».",
                AdminCustom = true, OnBadge = "Quitado", OffBadge = "Instalado",
                Detect = () => !OneDriveInstalled(),
                Run = RemoveOneDrive
            });
            T("rm-onedrive", "OneDrive no está instalado", "OneDrive está instalado");
            l.Add(new Def
            {
                Key = "rm-resetbase", Group = "actions", Name = "Limpiar componentes de Windows (DISM /ResetBase)",
                Desc = "Borra las versiones antiguas de los componentes de Windows (WinSxS). Libera espacio, pero ya no podrás desinstalar las actualizaciones instaladas hasta hoy. Tarda varios minutos.",
                AdminCustom = true, ActionLabel = "Limpiar",
                Run = () =>
                {
                    string o;
                    int code = Work.RunWithPercent(Sys("dism.exe"), "/Online /Cleanup-Image /StartComponentCleanup /ResetBase", out o, 3 * 3600 * 1000);
                    if (code != 0) throw new Exception("DISM devolvió el código " + code + ".");
                    return "Componentes antiguos de Windows eliminados.";
                }
            });
            l.Add(new Def
            {
                Key = "rm-temp", Group = "actions", Name = "Borrar todos los temporales ahora",
                Desc = "Vacía las carpetas temporales del usuario y de Windows, sin filtro de antigüedad (la «Limpieza del disco» solo borra los de más de 24 h). Los que estén en uso se saltan.",
                AdminCustom = true, ActionLabel = "Borrar",
                Run = () =>
                {
                    long freed = 0; int n = 0;
                    var dirs = new[] { AppPaths.Temp, Path.Combine(AppPaths.Windows, "Temp") };
                    var files = dirs.SelectMany(dir => FileScan.List(dir, true)).ToList();
                    int i = 0;
                    foreach (var f in files)
                    {
                        long len = 0; try { len = f.Length; } catch { }
                        if (FileScan.TryDelete(f.FullName)) { freed += len; n++; }
                        Work.Step(++i, files.Count);
                    }
                    foreach (var dir in dirs) FileScan.DeleteEmptyDirs(dir);
                    // Comprobación: se vuelve a mirar qué queda
                    int left = dirs.Sum(dir => FileScan.List(dir, true).Count);
                    return "Se borraron " + Fmt.Num(n) + " archivos temporales (" + Fmt.Size(freed) + "). Comprobado: " +
                           (left == 0 ? "no queda ninguno." : "quedan " + Fmt.Num(left) + " en uso por programas abiertos (se borrarán cuando se cierren).");
                }
            });
        }

        // ---- Utilidades ----

        const string Bags = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags";
        const string BagMRU = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU";
        static string LogiDir { get { return Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? AppPaths.ProgramFiles, "LogiDownloadAssistant"); } }
        static string RazerDir { get { return Path.Combine(AppPaths.Windows, @"Installer\Razer"); } }
        static string EdgeExe { get { return Path.Combine(AppPaths.ProgramFilesX86, @"Microsoft\Edge\Application\msedge.exe"); } }
        static string StoreDb() { return Path.Combine(AppPaths.Local, @"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalState\store.db"); }

        [DllImport("kernel32.dll")]
        static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);

        static int RamKB()
        {
            ulong kb;
            try { if (GetPhysicallyInstalledSystemMemory(out kb) && kb > 0) return (int)Math.Min(kb, int.MaxValue); } catch { }
            return 8 * 1024 * 1024;
        }

        static readonly SecurityIdentifier Everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);

        /// <summary>¿Hay una regla que deniega escritura (carpetas) o todo (archivo) a «Todos»?</summary>
        static bool HasDeny(string path, bool dir)
        {
            FileSystemSecurity sec = dir ? (FileSystemSecurity)Directory.GetAccessControl(path) : File.GetAccessControl(path);
            var want = dir ? FileSystemRights.Write : FileSystemRights.FullControl;
            return sec.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                      .Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference == Everyone && (r.FileSystemRights & want) == want);
        }

        static void SetDeny(string path, bool dir, bool deny)
        {
            var rights = dir ? FileSystemRights.Write : FileSystemRights.FullControl;
            var rule = dir ? new FileSystemAccessRule(Everyone, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny)
                           : new FileSystemAccessRule(Everyone, rights, AccessControlType.Deny);
            if (dir)
            {
                var sec = Directory.GetAccessControl(path);
                if (deny) sec.AddAccessRule(rule); else sec.RemoveAccessRuleAll(new FileSystemAccessRule(Everyone, rights, AccessControlType.Deny));
                Directory.SetAccessControl(path, sec);
            }
            else
            {
                var sec = File.GetAccessControl(path);
                if (deny) sec.AddAccessRule(rule); else sec.RemoveAccessRuleAll(rule);
                File.SetAccessControl(path, sec);
            }
        }

        // Paquetes AppX instalados (una sola consulta a PowerShell, válida unos segundos)
        static HashSet<string> appx;
        static DateTime appxAt;

        static bool Appx(string name)
        {
            if (appx == null || (DateTime.Now - appxAt).TotalSeconds > 10)
            {
                string o;
                Proc.Run(PowerShell, "-NoProfile -NonInteractive -Command \"Get-AppxPackage" + (Proc.IsAdmin ? " -AllUsers" : "") + " | ForEach-Object Name\"", out o, 60000);
                appx = new HashSet<string>((o ?? "").Split(new[] { '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
                appxAt = DateTime.Now;
            }
            return appx.Contains(name);
        }

        static string PowerShell { get { return Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"); } }

        /// <summary>Ejecuta un script de PowerShell (codificado, sin problemas de comillas).</summary>
        static string Ps(string script)
        {
            string o;
            string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; " + script));
            int code = Proc.Run(PowerShell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, out o, 15 * 60 * 1000);
            appx = null;
            Log.Write("Ajustes: PowerShell código " + code + (string.IsNullOrWhiteSpace(o) ? "" : ": " + o.Trim()));
            if (code != 0) throw new Exception("PowerShell devolvió el código " + code + ". " + (o ?? "").Trim());
            return "Hecho.";
        }

        static ManagementObject SystemVolume()
        {
            try
            {
                var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption"),
                    new ObjectQuery("SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter = '" + Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\') + "'"));
                foreach (ManagementObject o in s.Get()) return o;
            }
            catch { }
            return null;
        }

        /// <summary>true = C: descifrada del todo o descifrándose ya (BitLocker desactivado).</summary>
        static bool? BitLockerOff()
        {
            if (!Proc.IsAdmin) return null;
            var v = SystemVolume();
            if (v == null) return true; // sin BitLocker en este equipo
            var r = v.InvokeMethod("GetConversionStatus", null, null);
            uint st = Convert.ToUInt32(r["ConversionStatus"]);
            return st == 0 || st == 3;   // 0 = descifrada, 3 = descifrado en curso
        }

        static bool OneDriveInstalled()
        {
            return File.Exists(Path.Combine(AppPaths.Local, @"Microsoft\OneDrive\OneDrive.exe"))
                || File.Exists(Path.Combine(AppPaths.ProgramFiles, @"Microsoft OneDrive\OneDrive.exe"))
                || File.Exists(Path.Combine(AppPaths.ProgramFilesX86, @"Microsoft OneDrive\OneDrive.exe"));
        }

        static void Kill(string name)
        {
            foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(); p.WaitForExit(5000); } catch { } finally { p.Dispose(); } }
        }

        static string RemoveOneDrive()
        {
            Kill("OneDrive");
            var setups = new[]
            {
                Path.Combine(AppPaths.Windows, @"System32\OneDriveSetup.exe"),
                Path.Combine(AppPaths.Windows, @"SysWOW64\OneDriveSetup.exe"),
                Path.Combine(AppPaths.Local, @"Microsoft\OneDrive\Update\OneDriveSetup.exe")
            }.Where(File.Exists).ToList();
            // Instalaciones por usuario: el desinstalador está junto a la versión
            string local = Path.Combine(AppPaths.Local, @"Microsoft\OneDrive");
            if (Directory.Exists(local)) setups.AddRange(Directory.GetFiles(local, "OneDriveSetup.exe", SearchOption.AllDirectories));
            if (setups.Count == 0) throw new Exception("No se encontró el desinstalador de OneDrive.");
            foreach (var s in setups.Distinct())
            {
                string o;
                Proc.Run(s, "/uninstall", out o, 10 * 60 * 1000);
                if (!OneDriveInstalled()) break;
            }
            if (OneDriveInstalled()) throw new Exception("OneDrive sigue instalado. Prueba desde Configuración > Aplicaciones.");
            return "OneDrive desinstalado. Tu carpeta OneDrive sigue en " + UserDirs.Get(Environment.SpecialFolder.UserProfile) + ".";
        }

        /// <summary>Crea el archivo que Edge comprueba para permitir su desinstalación y ejecuta su setup.</summary>
        static string RemoveEdge()
        {
            string app = Path.Combine(AppPaths.ProgramFilesX86, @"Microsoft\Edge\Application");
            var setup = Directory.Exists(app) ? Directory.GetFiles(app, "setup.exe", SearchOption.AllDirectories).FirstOrDefault(f => f.IndexOf(@"\Installer\", StringComparison.OrdinalIgnoreCase) >= 0) : null;
            if (setup == null) throw new Exception("No se encontró el desinstalador de Edge.");
            Kill("msedge");
            string fakeDir = Path.Combine(AppPaths.Windows, @"SystemApps\Microsoft.MicrosoftEdge_8wekyb3d8bbwe");
            string fake = Path.Combine(fakeDir, "MicrosoftEdge.exe");
            bool created = false;
            try
            {
                if (!File.Exists(fake)) { Directory.CreateDirectory(fakeDir); File.WriteAllBytes(fake, new byte[0]); created = true; }
                string o;
                Proc.Run(setup, "--uninstall --system-level --verbose-logging --force-uninstall", out o, 10 * 60 * 1000);
            }
            finally { if (created) FileScan.TryDelete(fake); }
            if (File.Exists(EdgeExe)) throw new Exception("Edge sigue instalado: Microsoft ha bloqueado su desinstalación en esta versión.");
            return "Edge desinstalado.";
        }
    }
}
