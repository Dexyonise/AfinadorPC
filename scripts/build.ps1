# Compila Afinador PC con el compilador de C# incluido en Windows (.NET Framework 4.8).
# No requiere instalar nada. Resultado: dist\AfinadorPC.exe
param([string]$OutDir)   # opcional: compilar en otra carpeta (p. ej. si dist\AfinadorPC.exe está abierto)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src  = Join-Path $root 'src\AfinadorPC'
$out  = if ($OutDir) { $OutDir } else { Join-Path $root 'dist' }
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf  = Join-Path $fw 'WPF'

New-Item -ItemType Directory -Force $out | Out-Null

$refs = @(
  "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll",
  "$fw\System.Xaml.dll", "$fw\System.Drawing.dll", "$fw\Microsoft.CSharp.dll", "$fw\System.Core.dll",
  "$fw\System.Windows.Forms.dll", "$fw\System.Management.dll", "$fw\System.ServiceProcess.dll"
) |ForEach-Object { "/reference:$_" }

$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @(
  '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warn:3',
  "/out:$out\AfinadorPC.exe",
  "/win32manifest:$src\app.manifest",
  "/resource:$src\MainWindow.xaml,AfinadorPC.MainWindow.xaml"
) + $refs + $files
# Letra Noto Sans (licencia OFL, src\AfinadorPC\Fonts\OFL.txt): se incrusta y la app la extrae al arrancar
$cscArgs += Get-ChildItem (Join-Path $src 'Fonts') -Filter *.ttf | ForEach-Object { "/resource:$($_.FullName),AfinadorPC.Fonts.$($_.Name)" }

& "$fw\csc.exe" @cscArgs
if ($LASTEXITCODE -ne 0) { throw "La compilación falló (código $LASTEXITCODE)." }
Write-Host "OK -> $out\AfinadorPC.exe"
