# Push a minimal boot subset of the game's StreamingAssets (read-only source) to a device/emulator.
# Skips MovieData (55 GB) and per-song audio except one pair; pass -Full to push everything.
#   pwsh tools\push_boot_data.ps1 [-Serial 127.0.0.1:16384] [-Full]
param(
    [string]$Package = "$PSScriptRoot\..\..\maimai DX CiRCLE PLUS (SDEZ 1.65)\Package",
    [string]$Serial = '127.0.0.1:16384',
    [string]$AppId = 'com.purindev.dxroid',
    [switch]$Full
)
$ErrorActionPreference = 'Stop'
$adb = "$PSScriptRoot\..\work\android-sdk\platform-tools\adb.exe"
$sa = (Resolve-Path "$Package\Sinmai_Data\StreamingAssets").Path
$dst = "/sdcard/Android/data/$AppId/files/game/Sinmai_Data/StreamingAssets"
function Push($src, $to) { & $adb -s $Serial push $src $to | Select-Object -Last 1; if ($LASTEXITCODE) { throw "adb push failed: $src" } }

& $adb -s $Serial shell "mkdir -p $dst/A000/SoundData $dst/A000/MovieData"
Push "$sa\Table" "$dst/"
Get-ChildItem $sa -File | ForEach-Object { Push $_.FullName "$dst/" }
Get-ChildItem "$sa\A000" -File | ForEach-Object { Push $_.FullName "$dst/A000/" }
foreach ($d in Get-ChildItem "$sa\A000" -Directory) {
    if ($d.Name -eq 'AssetBundleImages') { continue }  # Windows bundles; the retargeted copy is pushed below
    if (-not $Full -and $d.Name -in 'SoundData', 'MovieData') { continue }
    Push $d.FullName "$dst/A000/"
}
$bundles = "$PSScriptRoot\..\work\bundles\A000\AssetBundleImages"
if (-not (Test-Path $bundles)) { throw "retargeted bundles missing: $bundles (run tools/retarget_bundles.py first)" }
Push $bundles "$dst/A000/"
Push "$Package\mai2.ini" "/sdcard/Android/data/$AppId/files/game/"
if (-not $Full) {
    Get-ChildItem "$sa\A000\SoundData" -File | Where-Object { $_.Name -notmatch '^music\d' -or $_.Name -match '^music000008\.' } |
        ForEach-Object { Push $_.FullName "$dst/A000/SoundData/" }
    Push "$sa\A000\MovieData\dummy.dat" "$dst/A000/MovieData/"
}
