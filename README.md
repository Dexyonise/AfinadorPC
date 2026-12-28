# Afinador

Afinador ayuda a mantener tu PC con Windows limpio, rápido y optimizado. También tiene una versión para Android.

![Pantalla de inicio de Afinador PC, con datos de ejemplo](docs/inicio.png)

## ¿Por qué Afinador?

No es otra aplicación de optimización más. Reúne las funciones más útiles de varias herramientas especializadas en una sola aplicación, para que no necesites instalar distintos programas para limpiar, optimizar y mantener tu dispositivo. Todo desarrollado en un mismo lugar.

Además, cuenta con un **vigilante inteligente** que comprueba que Windows y otros programas no vuelvan a activar opciones que deshabilitaste ni abrir aplicaciones que apagaste. Si detecta algún cambio, intenta restaurar lo que configuraste. Es opcional.

## ¿Qué hace?

- **Limpiar:** elimina archivos basura y restos innecesarios.
- **Controlar programas:** administra el inicio, las actualizaciones y la desinstalación.
- **Optimizar Windows:** ajusta más de 200 opciones de privacidad, energía, juegos, sonido y notificaciones.
- **Proteger tu privacidad:** reduce la telemetría de Windows y otros programas.
- **Revisar discos:** comprueba su estado, errores y optimización.
- **Automatizar tareas:** programa limpiezas y deja que el vigilante mantenga tus ajustes.

## Android

Limpia archivos basura, encuentra duplicados y fotos parecidas, administra aplicaciones y reduce la telemetría. No necesita acceso a internet.

## Características

- **Windows 10 y 11:** un solo archivo `.exe`, sin instalación, anuncios ni cuentas.
- **Android 10 o superior.**
- Opciones explicadas en español sencillo.
- Vigilante automático opcional.

## Antes de usarlo

Algunas acciones borran archivos sin posibilidad de recuperarlos. Otras pueden desactivar funciones o reducir la seguridad. Revisa cada opción antes de aplicarla. Los cambios de Windows se pueden deshacer, salvo los marcados como permanentes.

## Compilar

**Afinador PC.** Usa el compilador de .NET Framework 4.8, que ya viene con Windows 10 y 11:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
```

El resultado queda en `dist\AfinadorPC.exe`.

**Afinador Móvil.** Necesita estas carpetas en la raíz del proyecto:

| Carpeta | Contenido |
|---|---|
| `tools\jdk-17` | JDK 17 |
| `tools\android-sdk` | Android SDK con `build-tools\34.0.0` y `platforms\android-34` |
| `scrcpy-win64-v4.1` | `adb.exe`; solo para instalar en el teléfono o usar `fabrica-movil.ps1` |

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-android.ps1
```

El resultado queda en `dist\AfinadorMovil.apk`. La primera vez se crea una clave de firma en `config\`. Guárdala: sin ella no podrás actualizar la app ya instalada.

**Apps de fábrica por USB.** `scripts\fabrica-movil.ps1` aplica la lista que prepares en el teléfono, después de enseñártela y pedir confirmación.

## Licencia

[MIT](LICENSE). El material de terceros está en [CREDITOS.md](CREDITOS.md).
