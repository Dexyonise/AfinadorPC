# Compila Afinador Móvil (Android) sin Gradle: aapt2 -> javac -> d8 -> zipalign -> apksigner.
# Usa solo las herramientas de tools\ (JDK 17 y Android SDK con build-tools 34 y platform 34).
# Resultado: dist\AfinadorMovil.apk
param([string]$OutDir, [switch]$Install)   # -Install: lo instala en el teléfono conectado por adb
$ErrorActionPreference = 'Stop'
$root  = Split-Path -Parent $PSScriptRoot
$src   = Join-Path $root 'src\AfinadorMovil'
$out   = if ($OutDir) { $OutDir } else { Join-Path $root 'dist' }
$jdk   = Join-Path $root 'tools\jdk-17'
$sdk   = Join-Path $root 'tools\android-sdk'
$bt    = Join-Path $sdk 'build-tools\34.0.0'
$jar   = Join-Path $sdk 'platforms\android-34\android.jar'
$ks    = Join-Path $root 'config\afinador-movil.jks'
$kpass = Join-Path $root 'config\firma.txt'   # contraseña de la clave; las dos cosas quedan fuera de git
$adb   = Join-Path $root 'scrcpy-win64-v4.1\adb.exe'
$ver   = '1.8.2'; $code = 14

$env:JAVA_HOME = $jdk
$env:PATH = "$jdk\bin;$env:PATH"

# Carpeta de trabajo temporal (se borra al terminar)
$tmp = Join-Path $env:TEMP ("AfinadorMovil-build-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $tmp, "$tmp\gen", "$tmp\classes", "$tmp\dex", $out | Out-Null

function Run($exe, [string[]]$argv) {
  $ErrorActionPreference = 'Continue'   # los avisos por stderr no son errores; manda el código de salida
  & $exe @argv 2>&1 | ForEach-Object { "$_" }
  if ($LASTEXITCODE -ne 0) { throw "Falló: $exe (código $LASTEXITCODE)" }
}

try {
  # 1) Recursos
  Run "$bt\aapt2.exe" @('compile', '--dir', "$src\res", '-o', "$tmp\res.zip")
  Run "$bt\aapt2.exe" @('link', '-I', $jar, '--manifest', "$src\AndroidManifest.xml",
    '--min-sdk-version', '29', '--target-sdk-version', '34', '--version-code', "$code", '--version-name', $ver,
    '--java', "$tmp\gen", '-o', "$tmp\base.apk", "$tmp\res.zip")

  # 2) Java -> .class
  $javaFiles = @(Get-ChildItem -Recurse "$src\java", "$tmp\gen" -Filter *.java | ForEach-Object { $_.FullName })
  Run "$jdk\bin\javac.exe" (@('-encoding', 'UTF-8', '-source', '8', '-target', '8', '-Xlint:-options', '-nowarn',
    '-bootclasspath', $jar, '-classpath', "$bt\core-lambda-stubs.jar", '-d', "$tmp\classes") + $javaFiles)

  # 3) .class -> classes.dex
  $classFiles = @(Get-ChildItem -Recurse "$tmp\classes" -Filter *.class | ForEach-Object { $_.FullName })
  Run "$bt\d8.bat" (@('--release', '--min-api', '29', '--lib', $jar, '--output', "$tmp\dex") + $classFiles)

  # 4) Meter el dex en el APK, alinear y firmar
  Push-Location "$tmp\dex"
  try { Run "$jdk\bin\jar.exe" @('-u', '-f', "$tmp\base.apk", '-M', '-0', 'classes.dex') } finally { Pop-Location }
  Run "$bt\zipalign.exe" @('-p', '-f', '4', "$tmp\base.apk", "$tmp\aligned.apk")

  if (-not (Test-Path $ks)) {
    New-Item -ItemType Directory -Force (Split-Path $ks) | Out-Null
    if (-not (Test-Path $kpass)) { [IO.File]::WriteAllText($kpass, [guid]::NewGuid().ToString('N')) }
    $pw = [IO.File]::ReadAllText($kpass).Trim()
    Run "$jdk\bin\keytool.exe" @('-genkeypair', '-keystore', $ks, '-alias', 'afinador', '-keyalg', 'RSA', '-keysize', '2048',
      '-validity', '36500', '-storepass', $pw, '-keypass', $pw, '-dname', 'CN=Afinador Movil')
    Write-Host "Creada la clave de firma: $ks (consérvala junto con firma.txt: sin ellas no se puede actualizar la app instalada)"
  }
  if (-not (Test-Path $kpass)) { throw "Falta $kpass con la contraseña de la clave de firma." }
  Run "$bt\apksigner.bat" @('sign', '--ks', $ks, '--ks-key-alias', 'afinador', '--ks-pass', "file:$kpass", '--out', "$out\AfinadorMovil.apk", "$tmp\aligned.apk")
  Remove-Item "$out\AfinadorMovil.apk.idsig" -ErrorAction SilentlyContinue
  Write-Host "OK -> $out\AfinadorMovil.apk"

  if ($Install) {
    Run $adb @('install', '-r', "$out\AfinadorMovil.apk")
  }
} finally {
  Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
