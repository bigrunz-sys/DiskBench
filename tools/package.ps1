# Builds the release files and the package manifests:
#   dist\DiskBench-Setup.exe, dist\DiskBench-Portable.zip
#   packaging\winget\<version>\*.yaml   (copy to manifests\b\bigrunz-sys\DiskBench\<version> in microsoft/winget-pkgs)
#   packaging\scoop\diskbench.json
# -NoBuild packages the exe already in bin\ (use it to write manifests for files that are already released).
param([switch]$NoBuild, [string]$ReleaseDate = (Get-Date -Format 'yyyy-MM-dd'))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$version = [regex]::Match([IO.File]::ReadAllText("$root\src\Program.cs"), 'Version\s*=\s*"([^"]+)"').Groups[1].Value
$repo = 'bigrunz-sys/DiskBench'
$enc = New-Object Text.UTF8Encoding $false

if (-not $NoBuild) { & "$root\build.ps1" }
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
if (-not $NoBuild -or -not (Test-Path "$dist\DiskBench-Setup.exe")) {
    $stage = Join-Path $env:TEMP 'diskbench-stage'
    if (Test-Path $stage) { [IO.Directory]::Delete($stage, $true) }
    New-Item -ItemType Directory -Force "$stage\DiskBench Portable" | Out-Null
    Copy-Item "$root\bin\DiskBench.exe", "$root\assets\README.txt", "$root\LICENSE" "$stage\DiskBench Portable"
    $zip = "$dist\DiskBench-Portable.zip"
    if (Test-Path $zip) { [IO.File]::Delete($zip) }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
    Copy-Item "$root\bin\DiskBench.exe" "$dist\DiskBench-Setup.exe" -Force
    [IO.Directory]::Delete($stage, $true)
}
$setupHash = (Get-FileHash "$dist\DiskBench-Setup.exe" -Algorithm SHA256).Hash
$zipHash = (Get-FileHash "$dist\DiskBench-Portable.zip" -Algorithm SHA256).Hash
$base = "https://github.com/$repo/releases/download/v$version"

# ---- winget
$w = Join-Path $root "packaging\winget\$version"
New-Item -ItemType Directory -Force $w | Out-Null
$id = 'bigrunz-sys.DiskBench'
[IO.File]::WriteAllText("$w\$id.yaml", @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.28.0.schema.json
PackageIdentifier: $id
PackageVersion: $version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.28.0
"@, $enc)
[IO.File]::WriteAllText("$w\$id.installer.yaml", @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.28.0.schema.json
PackageIdentifier: $id
PackageVersion: $version
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
InstallerSwitches:
  Silent: --install --quiet
  SilentWithProgress: --install --quiet
  Interactive: --install
UpgradeBehavior: install
ProductCode: DiskBench
ReleaseDate: $ReleaseDate
AppsAndFeaturesEntries:
- DisplayName: DiskBench
  Publisher: DiskBench
  ProductCode: DiskBench
Installers:
- Architecture: neutral
  InstallerUrl: $base/DiskBench-Setup.exe
  InstallerSha256: $setupHash
ManifestType: installer
ManifestVersion: 1.28.0
"@, $enc)
[IO.File]::WriteAllText("$w\$id.locale.en-US.yaml", @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.28.0.schema.json
PackageIdentifier: $id
PackageVersion: $version
PackageLocale: en-US
Publisher: bigrunz-sys
PublisherUrl: https://github.com/bigrunz-sys
PublisherSupportUrl: https://github.com/$repo/issues
PackageName: DiskBench
PackageUrl: https://github.com/$repo
License: MIT
LicenseUrl: https://github.com/$repo/blob/main/LICENSE
ShortDescription: Disk health, speed test and safe maintenance for SSDs and hard drives.
Description: |-
  DiskBench reads SMART data from NVMe, SATA and USB drives and gives a plain-language health verdict.
  Its benchmark compares the results live with the drive's rated speed, and the Repair tab offers
  read-only checks, TRIM and a read-only surface scan. It never modifies your files and works offline.
Moniker: diskbench
Tags:
- benchmark
- disk
- hdd
- nvme
- smart
- ssd
ReleaseNotesUrl: https://github.com/$repo/releases/tag/v$version
ManifestType: defaultLocale
ManifestVersion: 1.28.0
"@, $enc)

# ---- Scoop
$s = Join-Path $root 'packaging\scoop'
New-Item -ItemType Directory -Force $s | Out-Null
[IO.File]::WriteAllText("$s\diskbench.json", @"
{
    "version": "$version",
    "description": "Disk health, speed test and safe maintenance for SSDs and hard drives.",
    "homepage": "https://github.com/$repo",
    "license": "MIT",
    "url": "$base/DiskBench-Portable.zip",
    "hash": "$($zipHash.ToLower())",
    "extract_dir": "DiskBench Portable",
    "bin": "DiskBench.exe",
    "shortcuts": [["DiskBench.exe", "DiskBench"]],
    "persist": "Reports",
    "checkver": "github",
    "autoupdate": {
        "url": "https://github.com/$repo/releases/download/v`$version/DiskBench-Portable.zip",
        "extract_dir": "DiskBench Portable"
    }
}
"@, $enc)

"version $version"
"Setup    $setupHash"
"Portable $zipHash"
