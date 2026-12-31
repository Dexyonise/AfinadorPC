# Afinador Móvil · apps de fábrica desde el PC (por cable, con adb).
# Lee la lista que preparaste en el teléfono (Sistema → De fábrica → «Desinstalar (PC)» / «Reinstalar (PC)»),
# te la enseña, pide confirmación y la aplica:
#   quitar     -> pm uninstall -k --user 0 <paquete>        (solo para tu usuario; conserva los datos)
#   reinstalar -> cmd package install-existing --user 0 <paquete>   (sin descargar nada)
#   inhabilitar -> pm disable-user --user 0 <paquete>       (las que Sony deja en gris en Ajustes)
#   habilitar   -> pm enable --user 0 <paquete>
# Con la Protección Avanzada de Android (sin servicio de accesibilidad), también:
#   detener     -> am force-stop --user 0 <paquete>
#   restringir / optimizar -> appops set <paquete> RUN_ANY_IN_BACKGROUND ignore / default
#   apagar = restringir + detener        encender = optimizar
# Deja el resultado en el teléfono (la app lo muestra) y un registro en logs\fabrica-movil.log.
#   -Si      no pregunta (aplica la lista tal cual)
#   -Listar  solo muestra las apps de fábrica quitadas para tu usuario
param([switch]$Si, [switch]$Listar)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$adb  = Join-Path $root 'scrcpy-win64-v4.1\adb.exe'
$dir  = '/sdcard/Android/data/com.afinador.movil/files'
$log  = Join-Path $root 'logs\fabrica-movil.log'

# Nunca se tocan (igual que en la app): sin ellas el teléfono puede no arrancar o quedarse sin llamadas
$protegidas = @('android', 'com.android.systemui', 'com.android.settings', 'com.android.phone', 'com.android.vending',
  'com.google.android.gms', 'com.google.android.gsf', 'com.android.shell', 'com.android.bluetooth', 'com.android.nfc',
  'com.android.permissioncontroller', 'com.google.android.permissioncontroller', 'com.android.packageinstaller',
  'com.google.android.packageinstaller', 'com.google.android.inputmethod.latin', 'com.android.server.telecom',
  'com.google.android.webview', 'com.android.webview', 'com.google.android.trichromelibrary', 'com.android.externalstorage',
  'com.android.mtp', 'com.android.location.fused', 'com.google.android.ext.services', 'com.android.keychain',
  'com.android.certinstaller', 'com.sonymobile.xperiasystemserver', 'com.google.android.apps.turbo',
  'com.google.android.dialer', 'com.google.android.contacts', 'com.google.android.apps.messaging',
  'com.sonyericsson.android.camera', 'com.google.android.deskclock', 'com.afinador.movil',
  'com.google.android.apps.wellbeing')   # maneja el modo Hora de dormir: restringida, no lo apaga a su hora
$prefijos = @('com.android.providers.', 'com.android.networkstack', 'com.google.android.networkstack', 'com.android.ims',
  'com.qualcomm.qti.ims', 'com.android.cellbroadcast', 'com.google.android.cellbroadcast', 'com.android.wifi', 'com.android.launcher')
function Es-Protegida($p) { if ($protegidas -contains $p) { return $true }; foreach ($x in $prefijos) { if ($p.StartsWith($x)) { return $true } }; return $false }

$encPrev = [Console]::OutputEncoding
[Console]::OutputEncoding = [Text.Encoding]::UTF8   # adb devuelve UTF-8 (nombres con tildes)
function Adb([string[]]$argv) {
  $ErrorActionPreference = 'Continue'
  $o = & $adb @argv 2>&1 | ForEach-Object { "$_" }
  return ($o -join "`n").Trim()
}

try {
  if (-not (Test-Path $adb)) { throw "No encuentro adb en $adb" }
  if ((Adb @('get-state')) -ne 'device') { throw 'No hay ningún teléfono conectado (o falta aceptar la depuración USB en el teléfono).' }

  if ($Listar) {
    $todas = (Adb @('shell', 'pm list packages -u')) -split "`n" | ForEach-Object { $_ -replace '^package:', '' }
    $inst  = (Adb @('shell', 'pm list packages')) -split "`n" | ForEach-Object { $_ -replace '^package:', '' }
    $quitadas = $todas | Where-Object { $inst -notcontains $_ } | Sort-Object
    if (-not $quitadas) { Write-Host 'No hay apps de fábrica quitadas.' } else { Write-Host 'Quitadas para tu usuario (se reinstalan con «Reinstalar (PC)»):'; $quitadas | ForEach-Object { "  $_" } }
    return
  }

  $txt = Adb @('shell', "cat $dir/fabrica.txt 2>/dev/null")
  $pedidos = @()
  foreach ($l in ($txt -split "`n")) {
    $p = $l.Trim() -split '\|', 3
    if ($p.Count -eq 3 -and ($p[0] -in @('quitar', 'reinstalar', 'inhabilitar', 'habilitar', 'detener', 'restringir', 'optimizar', 'apagar', 'encender')) -and $p[1] -match '^[A-Za-z0-9_.]+$') {
      $pedidos += [pscustomobject]@{ Accion = $p[0]; Paquete = $p[1]; Nombre = $p[2] }
    }
  }
  if (-not $pedidos) { Write-Host 'No hay nada pendiente. Marca apps en el teléfono: Sistema → De fábrica → «Desinstalar (PC)».'; return }

  Write-Host ''
  Write-Host 'Lista preparada en el teléfono:'
  foreach ($x in $pedidos) {
    $marca = if (Es-Protegida $x.Paquete) { '  (PROTEGIDA: se omite)' } else { '' }
    Write-Host ("  {0,-11} {1}  [{2}]{3}" -f $x.Accion, $x.Nombre, $x.Paquete, $marca)
  }
  Write-Host ''
  if (-not $Si) {
    $r = Read-Host 'Escribe SI para aplicarla'
    if ($r -ne 'SI') { Write-Host 'Cancelado: no se tocó nada.'; return }
  }

  New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
  $res = @()
  foreach ($x in $pedidos) {
    $ts = [DateTimeOffset]::Now.ToUnixTimeMilliseconds()
    if (Es-Protegida $x.Paquete) { $ok = $false; $msg = 'protegida: no se toca' }
    elseif ($x.Accion -eq 'quitar') {
      $o = Adb @('shell', "pm uninstall -k --user 0 $($x.Paquete)")
      $ok = $o -match 'Success'; $msg = if ($ok) { 'quitada' } else { $o -replace '\s+', ' ' }
    } elseif ($x.Accion -eq 'inhabilitar') {
      $o = Adb @('shell', "pm disable-user --user 0 $($x.Paquete)")
      $ok = $o -match 'disabled-user'; $msg = if ($ok) { 'inhabilitada' } else { $o -replace '\s+', ' ' }
    } elseif ($x.Accion -eq 'habilitar') {
      $o = Adb @('shell', "pm enable --user 0 $($x.Paquete)")
      $ok = $o -match 'new state: enabled'; $msg = if ($ok) { 'habilitada' } else { $o -replace '\s+', ' ' }
    } elseif ($x.Accion -in @('detener', 'restringir', 'optimizar', 'apagar', 'encender')) {
      $ok = $true; $msg = @()
      if ($x.Accion -ne 'detener') {
        $modo = if ($x.Accion -in @('restringir', 'apagar')) { 'ignore' } else { 'default' }
        Adb @('shell', "cmd appops set --user 0 $($x.Paquete) RUN_ANY_IN_BACKGROUND $modo") | Out-Null
        $o = Adb @('shell', "cmd appops get --user 0 $($x.Paquete) RUN_ANY_IN_BACKGROUND")
        # «default» puede salir como «No operations»: lo que importa es que ya no esté restringida
        $bien = if ($modo -eq 'ignore') { $o -match 'RUN_ANY_IN_BACKGROUND: ignore' } else { $o -match 'RUN_ANY_IN_BACKGROUND: (default|allow)|No operations' }
        if ($bien) { $msg += $(if ($modo -eq 'ignore') { 'sin segundo plano' } else { 'batería optimizada' }) } else { $ok = $false; $msg += "batería: $($o -replace '\s+', ' ')" }
      }
      if ($x.Accion -in @('detener', 'apagar')) {
        Adb @('shell', "am force-stop --user 0 $($x.Paquete)") | Out-Null
        $o = Adb @('shell', "dumpsys package $($x.Paquete) | grep 'User 0:'")
        if ($o -match 'stopped=true') { $msg += 'detenida' } else { $ok = $false; $msg += 'Android no la marcó como detenida' }
      }
      $msg = $msg -join ', '
    } else {
      $o = Adb @('shell', "cmd package install-existing --user 0 $($x.Paquete)")
      $ok = $o -match 'installed for user'; $msg = if ($ok) { 'reinstalada' } else { $o -replace '\s+', ' ' }
    }
    $estado = if ($ok) { 'ok' } else { 'error' }
    Write-Host ("  {0} {1} {2}: {3}" -f $(if ($ok) { 'OK ' } else { 'NO ' }), $x.Accion, $x.Paquete, $msg)
    $res += "$ts|$($x.Accion)|$($x.Paquete)|$estado|$($msg -replace '\|', ' ')"
    Add-Content -Encoding UTF8 $log ("{0:yyyy-MM-dd HH:mm:ss}  {1,-10} {2,-45} {3}  {4}" -f (Get-Date), $x.Accion, $x.Paquete, $estado, $msg)
  }

  # Resultado para la app (se suma a uno anterior que la app aún no haya leído) y lista vaciada
  $prev = Adb @('shell', "cat $dir/fabrica-resultado.txt 2>/dev/null")
  $tmp = Join-Path $env:TEMP ('fabrica-resultado-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.txt')
  try {
    $lineas = @(); if ($prev -and $prev -notmatch 'No such file') { $lineas += $prev -split "`n" }; $lineas += $res
    [IO.File]::WriteAllText($tmp, (($lineas | Where-Object { $_ }) -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    Adb @('push', $tmp, "$dir/fabrica-resultado.txt") | Out-Null
    Adb @('shell', "rm -f $dir/fabrica.txt") | Out-Null
  } finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
  Write-Host ''
  Write-Host "Hecho. Abre Afinador Móvil → Sistema → De fábrica para ver el resultado. Registro: $log"
  Write-Host 'Para deshacer: usa en la app la acción contraria (Reinstalar, Habilitar, Optimizar o Encender) y vuelve a ejecutar este script.'
} finally {
  [Console]::OutputEncoding = $encPrev
}
