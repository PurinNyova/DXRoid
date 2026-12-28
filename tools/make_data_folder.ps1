# Build a ready-to-copy game data folder (e.g. straight onto a microSD card as G:\DXRoid).
# Copies the ini file and StreamingAssets from the game (read-only), swapping in the Android-converted asset bundles.
#   pwsh tools\make_data_folder.ps1 -Package <game Package dir> -Out G:\DXRoid [-NoMovies] [-NoWindowsFiles]
# Re-running only copies what changed. On the device, open DXRoid, grant "All files access" and pick the folder.
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Out,
    [switch]$NoMovies,  # skip MovieData (~55 GB); song backgrounds fall back to black
    [switch]$NoWindowsFiles  # skip windows\: the original files Android doesn't use, for windows\restore.bat (~1.5 GB)
)
$ErrorActionPreference = 'Stop'
$Package = (Resolve-Path $Package).Path
$Out = [IO.Path]::GetFullPath($Out)
if ($Out.StartsWith($Package, 'OrdinalIgnoreCase')) { throw 'output must be outside the game folder' }
if ($Out -match '[\\/]Android[\\/]data[\\/]') { throw 'Android/data is wiped when the app is installed or uninstalled; use a plain folder like G:\DXRoid' }
$dataDir = (Get-ChildItem $Package -Directory -Filter *_Data | Select-Object -First 1).Name
$sa = "$Package\$dataDir\StreamingAssets"
$bundles = "$PSScriptRoot\..\work\bundles\A000\AssetBundleImages"
foreach ($p in "$Package\mai2.ini", $sa, $bundles) { if (-not (Test-Path $p)) { throw "missing: $p (bundles come from tools/retarget_bundles.py)" } }

$exclude = @("$sa\A000\AssetBundleImages")  # Windows bundles; Unity refuses them on Android
if ($NoMovies) { $exclude += "$sa\A000\MovieData" }
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item "$Package\mai2.ini" $Out -Force
function Mirror($from, $to, $xd, $xf) {
    $a = @($from, $to, '/E', '/MT:8', '/R:1', '/W:1', '/NP', '/NFL', '/NDL', '/NJH')
    if ($xd) { $a += '/XD'; $a += $xd }
    if ($xf) { $a += '/XF'; $a += $xf }
    robocopy @a
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE): $from" }  # 0-7 = success
}
Mirror $sa "$Out\$dataDir\StreamingAssets" $exclude
Mirror (Resolve-Path $bundles).Path "$Out\$dataDir\StreamingAssets\A000\AssetBundleImages" $null
if ($NoMovies) {
    New-Item -ItemType Directory -Force "$Out\$dataDir\StreamingAssets\A000\MovieData" | Out-Null
    Copy-Item "$sa\A000\MovieData\dummy.dat" "$Out\$dataDir\StreamingAssets\A000\MovieData\" -Force  # the game's own missing-movie fallback
}
if (-not $NoWindowsFiles) {
    # Kept apart from the Android files: the bundles have the same names, and Mono builds would load the PC mods.
    Mirror $Package "$Out\windows" @($sa, "$Package\Errorlog", "$Package\MelonLoader\Logs") @('*.log', '*.dmp')
    Mirror "$sa\A000\AssetBundleImages" "$Out\windows\$dataDir\StreamingAssets\A000\AssetBundleImages" $null
    Get-Content "$PSScriptRoot\restore.bat" | Set-Content "$Out\windows\restore.bat" -Encoding ascii  # CRLF, whatever the checkout has
}
"Data folder ready: $Out. Put it at the root of the device's storage or SD card, then pick it in the DXRoid launcher."
