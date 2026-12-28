# Afinador

Limpia, optimiza y mantiene a punto Windows. Incluye también una versión para Android.

![Pantalla de Optimizaciones de Afinador PC](docs/captura.png)

## Por qué existe

No es otro optimizador más. Para poner a punto un PC suelen hacer falta varios programas: uno limpia, otro desinstala, otro quita la telemetría y otro ajusta Windows. Afinador parte de lo que de verdad sirve en ese tipo de herramientas y lo reúne en una sola app, con código propio.

Además, **vigila**. Windows y muchos programas vuelven a activar cosas que ya habías apagado, sobre todo al actualizarse. El vigilante de Afinador lo detecta y las deja otra vez como tú elegiste. Es opcional.

## Qué hace en Windows 10 y 11

- **Limpia** archivos temporales, navegadores, registro, accesos directos rotos y rastros de uso.
- **Controla tus programas:** qué arranca con Windows, actualizaciones y desinstalación sin dejar restos.
- **Optimiza** privacidad, energía, juegos, notificaciones y sonido, con más de 200 opciones explicadas en español claro.
- **Corta la telemetría** de Windows y de otros programas.
- **Revisa los discos:** salud, optimización y errores.
- **Trabaja sola**, si quieres, con limpieza programada y el vigilante.

Es un solo `.exe`, sin instalación, anuncios ni cuentas. Pide permisos de administrador.

## Qué hace en Android 10 o posterior

Limpia basura, duplicados y fotos parecidas; controla las apps, incluidas las de fábrica; y reduce la telemetría. No tiene permiso de internet. Algunas acciones necesitan el servicio de accesibilidad o un cable USB al PC.

## Antes de usarlo

- **Lo que se limpia no se puede recuperar.** Se borra sin pasar por la papelera y sin copia de seguridad. Revisa la lista antes de aceptar.
- Los ajustes de Windows sí se pueden deshacer, salvo las acciones marcadas como permanentes.
- Algunas opciones reducen la seguridad o apagan funciones. La app lo indica en cada una.
- Se ofrece sin garantía, como explica la licencia.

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
