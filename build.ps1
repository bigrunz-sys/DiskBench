# Builds DiskBench.exe (GUI) and DiskBench-cli.exe (command line)
# with the C# compiler that ships with Windows (.NET Framework 4.x): no SDK needed.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path $fw)) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
$out = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$ico = Join-Path $root 'assets\DiskBench.ico'
if (-not (Test-Path $ico)) { & (Join-Path $root 'assets\make-icon.ps1') }
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$xaml = Join-Path $root 'src\MainWindow.xaml'
$common = @('/nologo', '/platform:anycpu', '/optimize+', '/unsafe', '/codepage:65001', "/lib:$fw\WPF",
    '/r:System.Management.dll', '/r:System.Core.dll', '/r:System.Xaml.dll', '/r:System.Drawing.dll',
    '/r:PresentationFramework.dll', '/r:PresentationCore.dll', '/r:WindowsBase.dll',
    "/resource:$xaml,DiskBench.MainWindow.xaml", "/resource:$root\src\translations.txt,DiskBench.translations.txt", "/win32icon:$ico")

& $csc @common /target:winexe "/out:$out\DiskBench.exe" $src
if ($LASTEXITCODE -ne 0) { throw "GUI build failed" }
& $csc @common /target:exe "/out:$out\DiskBench-cli.exe" $src
if ($LASTEXITCODE -ne 0) { throw "CLI build failed" }
Write-Host "OK: $out\DiskBench.exe, $out\DiskBench-cli.exe"
