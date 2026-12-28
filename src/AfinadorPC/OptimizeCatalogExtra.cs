using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace AfinadorPC
{
    // Opciones de «Optimizaciones» añadidas después de las de OptimizeCatalog.cs. Todas llevan destinos K='R', así que
    // el vigilante (KeepKey «optim.mantener», Guard()) las mantiene igual que las demás. Ids con prefijo «extra-».
    static partial class Optim
    {
        const string SvcKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\";
        const string AdvKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        /// <summary>Destino «Start» de uno o varios servicios (varias rutas = se escriben todas).</summary>
        static OT SvcT(string key, params string[] services)
        {
            return new OT { Key = key, K = 'R', Paths = services.Select(s => SvcKey + s).ToArray(), Name = "Start", Type = RegistryValueKind.DWord };
        }

        static OT RegT(string key, string path, string name)
        {
            return new OT { Key = key, K = 'R', Paths = new[] { path }, Name = name, Type = RegistryValueKind.DWord };
        }

        /// <summary>Servicio cuyo valor de Windows es Manual (3). rec4 = recomendado Deshabilitado (si no, el de Windows).</summary>
        static OSet SvcManual(string id, string name, string desc, string risk, bool rec4, params string[] services)
        {
            return new OSet
            {
                Id = id, Cat = "gaming", Name = name, Desc = desc, Group = "Servicios del sistema",
                T = new[] { SvcT("Start", services) },
                S = new[] {
                    new OS { Label = "Deshabilitado", Roles = rec4 ? "R" : null, Set = Map("Start", Of(4)), Risk = risk },
                    new OS { Label = "Manual", Roles = rec4 ? "D" : "R D", Set = Map("Start", OfA(3)) },
                    new OS { Label = "Automático", Set = Map("Start", Of(2)) } }
            };
        }

        /// <summary>Servicio cuyo valor de Windows es Automático (2).</summary>
        static OSet SvcAuto(string id, string name, string desc, string risk, bool rec4, params string[] services)
        {
            return new OSet
            {
                Id = id, Cat = "gaming", Name = name, Desc = desc, Group = "Servicios del sistema",
                T = new[] { SvcT("Start", services) },
                S = new[] {
                    new OS { Label = "Deshabilitado", Roles = rec4 ? "R" : null, Set = Map("Start", Of(4)), Risk = risk },
                    new OS { Label = "Manual", Set = Map("Start", Of(3)) },
                    new OS { Label = "Automático", Roles = rec4 ? "D" : "R D", Set = Map("Start", OfA(2)) } }
            };
        }

        /// <summary>Servicio que Windows ya trae deshabilitado (4): se recomienda dejarlo así.</summary>
        /// <summary>Marca la opción como «se aplica por completo al reiniciar» (servicios por usuario: las instancias ya creadas no cambian hasta el próximo inicio).</summary>
        static OSet NeedsReboot(OSet s) { s.Reboot = true; return s; }

        static OSet SvcOffByDefault(string id, string name, string desc, string risk, params string[] services)
        {
            return new OSet
            {
                Id = id, Cat = "gaming", Name = name, Desc = desc, Group = "Servicios del sistema",
                T = new[] { SvcT("Start", services) },
                S = new[] {
                    new OS { Label = "Deshabilitado", Roles = "R D", Set = Map("Start", OfA(4)), Risk = risk },
                    new OS { Label = "Manual", Set = Map("Start", Of(3)) },
                    new OS { Label = "Automático", Set = Map("Start", Of(2)) } }
            };
        }

        /// <summary>Ajuste de registro de dos estados: Habilitado (Windows, valor 1) / Deshabilitado (recomendado o no, valor 0).</summary>
        static OSet RegSwitch(string id, string cat, string group, string name, string desc, string path, string value, bool recommendOff, string restart)
        {
            return new OSet
            {
                Id = id, Cat = cat, Name = name, Desc = desc, Group = group,
                T = new[] { RegT(value, path, value) },
                S = new[] {
                    new OS { Label = "Habilitado", Roles = recommendOff ? "D" : "R D", Set = Map(value, OfA(1)) },
                    new OS { Label = "Deshabilitado", Roles = recommendOff ? "R" : null, Set = Map(value, Of(0)), Fallback = true } },
                Restart = restart
            };
        }

        static List<OSet> CatalogExtra()
        {
            var l = new List<OSet>();

            // ---------- Grupo A: servicios que se recomienda deshabilitar ----------
            l.Add(SvcManual("extra-wap-push-service", "Enrutamiento de mensajes WAP push (dmwappushservice)",
                "Recibe mensajes de configuración push (WAP) y los usa la telemetría de Windows. En un PC doméstico no hace falta. Deshabilitarlo reduce la actividad en segundo plano.",
                "Deja de funcionar la recepción de configuración remota en los equipos gestionados por una empresa (MDM).", true, "dmwappushservice"));

            l.Add(new OSet
            {
                Id = "extra-windows-diagnostics", Cat = "gaming", Group = "Servicios del sistema",
                Name = "Diagnóstico de Windows (DPS y relacionados)",
                Desc = "Conjunto de servicios (DPS, WdiServiceHost, WdiSystemHost y diagsvc) que ejecutan los solucionadores de problemas y el diagnóstico automático de Windows. Deshabilitarlos libera recursos y reduce la recogida de datos de diagnóstico.",
                T = new[] { SvcT("DPS", "DPS"), SvcT("WdiServiceHost", "WdiServiceHost"), SvcT("WdiSystemHost", "WdiSystemHost"), SvcT("diagsvc", "diagsvc") },
                S = new[] {
                    new OS { Label = "Deshabilitado", Roles = "R", Risk = "Dejan de funcionar los solucionadores de problemas y el diagnóstico de Windows.",
                        Set = Map("DPS", Of(4), "WdiServiceHost", Of(4), "WdiSystemHost", Of(4), "diagsvc", Of(4)) },
                    new OS { Label = "Predeterminado de Windows", Roles = "D",
                        Set = Map("DPS", OfA(2), "WdiServiceHost", OfA(3), "WdiSystemHost", OfA(3), "diagsvc", OfA(3)) } }
            });

            l.Add(SvcManual("extra-rpc-locator-service", "Localizador de llamadas a procedimiento remoto (RpcLocator)",
                "Solo sirve para programas de Windows 2003 y anteriores. Ninguna aplicación actual lo necesita.",
                "Dejan de funcionar los programas muy antiguos que busquen servidores RPC.", true, "RpcLocator"));

            l.Add(SvcOffByDefault("extra-remote-access-service", "Enrutamiento y acceso remoto (RemoteAccess)",
                "Convierte el PC en un servidor de enrutamiento, NAT o VPN entrante. Windows ya lo trae deshabilitado. No es la conexión VPN cliente: las VPN que usas para conectarte a otros sitios no dependen de él.",
                "Deja de funcionar el PC como servidor de enrutamiento o VPN entrante (las VPN cliente no se ven afectadas).", "RemoteAccess"));

            l.Add(SvcOffByDefault("extra-remote-registry-service", "Registro remoto (RemoteRegistry)",
                "Permite que otro equipo de la red modifique el registro de este PC. Windows ya lo trae deshabilitado; conviene mantenerlo así por seguridad.",
                "Dejan de funcionar las herramientas de administración que editan el registro por red.", "RemoteRegistry"));

            l.Add(SvcManual("extra-winrm-service", "Administración remota de Windows (WinRM)",
                "Permite administrar el PC desde otro equipo con PowerShell remoto. En un PC doméstico no se usa y deshabilitarlo reduce la superficie de ataque.",
                "Deja de funcionar la administración remota y PowerShell remoto (técnicos y empresas).", true, "WinRM"));

            l.Add(SvcOffByDefault("extra-ssh-agent-service", "Agente de autenticación OpenSSH (ssh-agent)",
                "Guarda las claves privadas SSH en memoria para no tener que escribir la contraseña cada vez. Windows ya lo trae deshabilitado.",
                "Deja de funcionar guardar las claves SSH en el agente: tendrás que introducirlas cada vez.", "ssh-agent"));

            // Mismo criterio que svc-tarjeta-inteligente: R = Manual (el de Windows).
            l.Add(SvcManual("extra-cert-propagation-service", "Propagación de certificados (CertPropSvc)",
                "Copia los certificados de las tarjetas inteligentes al almacén del usuario cuando se inserta una. Solo hace falta si usas tarjetas inteligentes o el DNI electrónico.",
                "Dejan de funcionar las tarjetas inteligentes y el DNI electrónico.", false, "CertPropSvc"));

            l.Add(SvcOffByDefault("extra-dialog-blocking-service", "Servicio de bloqueo de diálogos (DialogBlockingService)",
                "Servicio de Windows 11 que bloquea los cuadros de diálogo durante ciertas tareas del sistema. Windows ya lo trae deshabilitado.",
                "Ninguno apreciable: es el estado normal de Windows.", "DialogBlockingService"));

            l.Add(SvcManual("extra-xbox-accessory-service", "Administración de accesorios Xbox (XboxGipSvc)",
                "Gestiona los mandos y accesorios Xbox conectados. Se deja como en Windows (igual que la autenticación de Xbox Live); deshabilítalo solo si no usas mandos Xbox.",
                "Dejan de funcionar los mandos y accesorios Xbox.", false, "XboxGipSvc"));

            l.Add(NeedsReboot(SvcManual("extra-game-bar-broadcast-service", "Grabación y transmisión de Game Bar (BcastDVRUserService)",
                "Servicio por usuario que graba y transmite partidas desde la Game Bar de Xbox. Deshabilitarlo evita que se ejecute en segundo plano.",
                "Deja de funcionar la grabación de la Game Bar.", true, "BcastDVRUserService")));

            l.Add(SvcAuto("extra-maps-service", "Mapas descargados (MapsBroker)",
                "Gestiona los mapas sin conexión descargados en el PC. Si no usas la aplicación Mapas, deshabilitarlo evita que se inicie con Windows.",
                "Dejan de funcionar los mapas sin conexión.", true, "MapsBroker"));

            l.Add(new OSet
            {
                Id = "extra-hyperv-integration-services", Cat = "gaming", Group = "Servicios del sistema",
                Name = "Servicios de Hyper-V (HvHost y vmic*)",
                Desc = "Servicios de integración con máquinas virtuales (HvHost y vmic*). No se recomienda tocarlos: se dejan como en Windows.",
                T = new[] { SvcT("Start", "HvHost", "vmicguestinterface", "vmicheartbeat", "vmickvpexchange", "vmicrdv", "vmicshutdown", "vmictimesync", "vmicvmsession", "vmicvss") },
                S = new[] {
                    new OS { Label = "Deshabilitado", Set = Map("Start", Of(4)), Risk = "Dejan de funcionar las máquinas virtuales, WSL2, Docker y Windows Sandbox." },
                    new OS { Label = "Manual", Roles = "R D", Set = Map("Start", OfA(3)) } }
            });

            // ---------- Grupo B: con riesgo (lo recomendado es el valor de Windows) ----------
            l.Add(NeedsReboot(SvcManual("extra-print-workflow-services", "Notificaciones y flujo de impresión (PrintNotify, PrintWorkflowUserSvc)",
                "Muestran avisos de impresora y gestionan los flujos de impresión modernos. Se dejan como en Windows.",
                "Dejan de funcionar los avisos de impresora y las apps de impresión.", false, "PrintNotify", "PrintWorkflowUserSvc")));

            l.Add(NeedsReboot(SvcManual("extra-bluetooth-services", "Bluetooth (bthserv, BTAGService, BluetoothUserService)",
                "Servicios que hacen funcionar el Bluetooth. Se dejan como en Windows; deshabilítalos solo si no usas nada por Bluetooth.",
                "Dejan de funcionar el ratón, el teclado y los auriculares Bluetooth.", false, "bthserv", "BTAGService", "BluetoothUserService")));

            l.Add(SvcAuto("extra-wlan-service", "Configuración automática de WLAN (WlanSvc)",
                "Gestiona las conexiones Wi-Fi. Se deja como en Windows; deshabilítalo solo en un sobremesa conectado por cable.",
                "Deja de funcionar el Wi-Fi. Solo para un sobremesa que va siempre por cable.", false, "WlanSvc"));

            l.Add(SvcManual("extra-radio-management-service", "Administración de radio (RmSvc)",
                "Controla el modo avión y las radios del equipo (Wi-Fi, Bluetooth). Se deja como en Windows.",
                "Dejan de funcionar el modo avión y el control de radios.", false, "RmSvc"));

            l.Add(SvcAuto("extra-lanman-server-service", "Servidor (LanmanServer)",
                "Permite compartir archivos, carpetas e impresoras del PC con otros equipos de la red. Se deja como en Windows.",
                "Deja de funcionar compartir archivos e impresoras con otros equipos.", false, "LanmanServer"));

            l.Add(SvcManual("extra-camera-frame-server", "Servidor de fotogramas de cámara (FrameServer, FrameServerMonitor)",
                "Permite que varias apps usen la cámara a la vez. Se deja como en Windows.",
                "Deja de funcionar la cámara en algunas apps.", false, "FrameServer", "FrameServerMonitor"));

            l.Add(NeedsReboot(SvcAuto("extra-onesync-service", "Sincronización de Correo, Calendario y Contactos (OneSyncSvc)",
                "Servicio por usuario que sincroniza las apps Correo, Calendario y Contactos. Se deja como en Windows; deshabilítalo si no las usas.",
                "Dejan de funcionar la sincronización de las apps Correo y Calendario.", false, "OneSyncSvc")));

            l.Add(SvcAuto("extra-ip-helper-service", "Aplicación auxiliar IP (iphlpsvc)",
                "Da soporte a IPv6 y a los túneles (6to4, Teredo, ISATAP). Se deja como en Windows.",
                "Dejan de funcionar la conectividad IPv6 y los túneles.", false, "iphlpsvc"));

            l.Add(SvcManual("extra-network-connection-broker", "Agente de conexión de red (NcbService)",
                "Avisa a Windows y a las apps del estado de la conexión a internet. Se deja como en Windows.",
                "Dejan de funcionar los avisos de conectividad y algunas apps de la Microsoft Store.", false, "NcbService"));

            // ---------- Ajustes de registro ----------
            l.Add(RegSwitch("extra-transparency-effects", "gaming", "Efectos visuales", "Efectos de transparencia",
                "Aplica transparencia y desenfoque a la barra de tareas, el menú Inicio y las ventanas. Deshabilitarlos libera un poco de GPU.",
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", true, null));

            l.Add(RegSwitch("extra-dynamic-lighting", "gaming", "Efectos visuales", "Iluminación dinámica",
                "Permite que Windows controle las luces RGB de teclados, ratones y otros dispositivos compatibles. Deshabilitarla evita que Windows tome el control de esas luces y ahorra algo de actividad en segundo plano.",
                @"HKEY_CURRENT_USER\Software\Microsoft\Lighting", "AmbientLightingEnabled", true, null));

            l.Add(RegSwitch("extra-start-recommendations", "privacy", "Anuncios y apps sugeridas", "Consejos, accesos directos y apps nuevas en Inicio",
                "Muestra en el menú Inicio sugerencias de consejos, accesos directos y apps nuevas. Deshabilitarlo deja Inicio más limpio.",
                AdvKey, "Start_IrisRecommendations", true, null));

            l.Add(RegSwitch("extra-start-recent-files", "privacy", "Anuncios y apps sugeridas", "Archivos recomendados y recientes en Inicio",
                "Muestra en Inicio los archivos recientes y recomendados. Se deja como en Windows porque al deshabilitarlo también desaparecen los recientes de la lista de saltos.",
                AdvKey, "Start_TrackDocs", false, null));

            l.Add(RegSwitch("extra-start-account-notifications", "privacy", "Anuncios y apps sugeridas", "Notificaciones de la cuenta en Inicio",
                "Muestra avisos de la cuenta de Microsoft en el menú Inicio (por ejemplo, ofertas de copia de seguridad o suscripciones).",
                AdvKey, "Start_AccountNotifications", true, null));

            l.Add(RegSwitch("extra-explorer-sync-notifications", "privacy", "Anuncios y apps sugeridas", "Avisos de proveedores de sincronización en el Explorador",
                "Muestra anuncios y avisos de OneDrive y otros servicios dentro del Explorador de archivos.",
                AdvKey, "ShowSyncProviderNotifications", true, "Process:Explorer"));

            l.Add(new OSet
            {
                Id = "extra-gamedvr-fullscreen-extra", Cat = "gaming", Group = "Gráfica y pantalla",
                Name = "Game DVR en pantalla completa: valores adicionales",
                Desc = "Completa la desactivación de las optimizaciones de pantalla completa con los valores adicionales de Game DVR (modo de comportamiento, indicadores y compatibilidad DXGI). Solo se aplica con las optimizaciones de pantalla completa deshabilitadas.",
                T = new[] {
                    RegT("GameDVR_DSEBehavior", @"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_DSEBehavior"),
                    RegT("GameDVR_EFSEFeatureFlags", @"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_EFSEFeatureFlags"),
                    RegT("GameDVR_DXGIHonorFSEWindowsCompatible", @"HKEY_CURRENT_USER\System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible") },
                S = new[] {
                    new OS { Label = "Aplicados", Roles = "R", Fallback = false,
                        Set = Map("GameDVR_DSEBehavior", Of(2), "GameDVR_EFSEFeatureFlags", Of(0), "GameDVR_DXGIHonorFSEWindowsCompatible", Of(1)) },
                    new OS { Label = "Predeterminado de Windows", Roles = "D", Fallback = true,
                        Set = Map("GameDVR_DSEBehavior", Abs(), "GameDVR_EFSEFeatureFlags", Abs(), "GameDVR_DXGIHonorFSEWindowsCompatible", Abs()) } },
                WhenId = "pantalla-completa-optimizada",
                WhenLabels = new[] { "Deshabilitado" }
            });

            return l;
        }
    }
}
