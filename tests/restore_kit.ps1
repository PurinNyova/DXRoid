# Round trip on a fake game folder: make_data_folder.ps1, then windows\restore.bat, must give the original files back.
#   pwsh tests\restore_kit.ps1
$ErrorActionPreference = 'Stop'
$t = Join-Path ([IO.Path]::GetTempPath()) "dxroid restore test $PID"
function Put($path, $text) { New-Item -ItemType Directory -Force (Split-Path "$t\$path") | Out-Null; Set-Content -LiteralPath "$t\$path" $text }
function Hashes($dir) { Get-ChildItem -LiteralPath $dir -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($dir.Length + 1) + '|' + (Get-FileHash -LiteralPath $_.FullName).Hash } | Sort-Object }
function Same($a, $b, $what) { if (Compare-Object @($a) @($b)) { Compare-Object @($a) @($b) | Out-Host; throw "FAIL: $what" }; "ok: $what" }
try {
    $sa = 'Game_Data\StreamingAssets'
    foreach ($f in 'mai2.ini', 'Game.exe', 'segatools.ini', 'Mods\a.dll', 'Game_Data\level0', 'Game_Data\Managed\x.dll', "$sa\Table\t.bin",
        "$sa\A000\MovieData\1.dat", "$sa\A000\MovieData\dummy.dat", "$sa\A000\AssetBundleImages\1.ab", "$sa\A000\AssetBundleImages\1.manifest") { Put "Package\$f" "windows $f" }
    New-Item -ItemType Directory "$t\Package\options" | Out-Null
    $want = Hashes "$t\Package"
    foreach ($f in 'x.log', 'Errorlog\e.txt', 'MelonLoader\Logs\l.txt') { Put "Package\$f" 'log' }
    $source = Hashes "$t\Package"
    Put 'work\bundles\A000\AssetBundleImages\1.ab' 'android 1.ab'
    New-Item -ItemType Directory "$t\tools" | Out-Null
    Copy-Item "$PSScriptRoot\..\tools\make_data_folder.ps1", "$PSScriptRoot\..\tools\restore.bat" "$t\tools"

    pwsh -NoProfile -File "$t\tools\make_data_folder.ps1" -Package "$t\Package" -Out "$t\DXRoid" | Out-Null
    if ($LASTEXITCODE) { throw 'make_data_folder failed' }
    if ((Get-Content "$t\DXRoid\$sa\A000\AssetBundleImages\1.ab") -ne 'android 1.ab') { throw 'FAIL: Android bundle replaced' }
    Set-Content "$t\DXRoid\mai2.ini" 'edited by the launcher'
    $card = Hashes "$t\DXRoid"

    & "$t\DXRoid\windows\restore.bat" "$t\Back" | Out-Null
    if ($LASTEXITCODE) { throw "restore.bat exit $LASTEXITCODE" }
    Same $want (Hashes "$t\Back") 'restored folder matches the original'
    if (-not (Test-Path "$t\Back\options")) { throw 'FAIL: empty folder lost' }
    & "$t\DXRoid\windows\restore.bat" "$t\DXRoid" | Out-Null
    if ($LASTEXITCODE -ne 1) { throw 'FAIL: restore.bat accepted an existing folder' }
    Same $card (Hashes "$t\DXRoid") 'data folder untouched by restore.bat'
    Same $source (Hashes "$t\Package") 'game folder untouched'

    pwsh -NoProfile -File "$t\tools\make_data_folder.ps1" -Package "$t\Package" -Out "$t\Plain" -NoWindowsFiles | Out-Null
    if (Test-Path "$t\Plain\windows") { throw 'FAIL: -NoWindowsFiles ignored' }
    'restore kit: all checks passed'
} finally { Remove-Item -LiteralPath $t -Recurse -Force -ErrorAction SilentlyContinue }
