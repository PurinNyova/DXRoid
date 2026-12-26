# Stages and pushes the MelonLoader mod stack to the device game root.
# Binaries are NEVER committed to the repo; they are copied from the local PC install,
# which ships MelonLoader v0.6.4 net35 and AquaMai (Apache-2.0, MuNET-OSS/AquaMai).
#
# Modes:
#   -Mode AquaMai (default): stages & pushes MelonLoader + patched AquaMai.dll + AquaMai.toml
#   -Mode TestMod:           builds & pushes MelonLoader + TestMod.dll only (isolates MelonLoader from AquaMai)
#   -Mode Both:              pushes MelonLoader + patched AquaMai.dll + TestMod.dll + AquaMai.toml
#   -Mode Clean:             removes Mods/*.dll and MelonLoader/ from the device game root
# Pass -Breadcrumbs to inject Latest.log trace breadcrumbs into MelonAssembly.LoadMelons / MelonBase.Register.
param(
    [string]$PackageDir = "D:\Games\maimai165\maimai DX CiRCLE PLUS (SDEZ 1.65)\Package",
    [string]$Serial = "127.0.0.1:16384",
    [string]$DeviceRoot = "/sdcard/Android/data/com.purindev.dxroid/files/game",
    [ValidateSet("AquaMai", "TestMod", "Both", "Clean")]
    [string]$Mode = "AquaMai",
    [switch]$Breadcrumbs
)
$ErrorActionPreference = "Stop"
$adb = "$PSScriptRoot\..\work\android-sdk\platform-tools\adb.exe"
if (!(Test-Path $adb)) { throw "adb not found: $adb (run push_boot_data.ps1 once first)" }

if ($Mode -eq "Clean") {
    & $adb -s $Serial shell "rm -rf '$DeviceRoot/Mods' '$DeviceRoot/MelonLoader'"
    if ($LASTEXITCODE -ne 0) { throw "adb clean failed" }
    Write-Host "mod stack removed from $DeviceRoot"
    return
}

$stage = "$PSScriptRoot\..\work\mod-stage"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$stage\Mods" | Out-Null
New-Item -ItemType Directory -Force "$stage\MelonLoader" | Out-Null

# MelonLoader managed stack. MelonStartScreen is GUI-only and never loaded by the port.
$net35 = Join-Path $PackageDir "MelonLoader\net35"
if (!(Test-Path (Join-Path $net35 "MelonLoader.dll"))) { throw "MelonLoader net35 not found in $net35" }
Get-ChildItem $net35 -Filter *.dll |
    Where-Object { $_.Name -ne "MelonStartScreen.dll" } |
    Copy-Item -Destination "$stage\MelonLoader"

# Patch staged MelonLoader.dll for Android Mono (icalls, MelonConsole, Process.MainModule/ProcessName,
# Preferences Watcher, Pastel regexes, Windows console/OS helpers, optional --breadcrumbs).
$mlPatchArgs = @()
if ($Breadcrumbs) { $mlPatchArgs += "--breadcrumbs" }
$mlPatchArgs += "$stage\MelonLoader\MelonLoader.dll"
dotnet run "$PSScriptRoot\patch_melonloader.cs" -- @mlPatchArgs
if ($LASTEXITCODE -ne 0) { throw "patch_melonloader failed" }

# Safety net for strict-name binding: the managed System.Drawing stub also goes next to
# MelonLoader.dll, where PortMods' AssemblyResolve hook can serve it.
$sdStub = "$PSScriptRoot\..\src\SDStub\bin\Release\net472\System.Drawing.dll"
if (Test-Path $sdStub) { Copy-Item $sdStub "$stage\MelonLoader\System.Drawing.dll" }

$pushAquaMai = ($Mode -eq "AquaMai" -or $Mode -eq "Both")
$pushTestMod = ($Mode -eq "TestMod" -or $Mode -eq "Both")

if ($pushAquaMai) {
    if (!(Test-Path (Join-Path $PackageDir "Mods\AquaMai.dll"))) { throw "AquaMai.dll not found in $PackageDir\Mods" }
    Copy-Item (Join-Path $PackageDir "Mods\AquaMai.dll") "$stage\Mods\AquaMai.dll"
    dotnet run "$PSScriptRoot\patch_aquamai.cs" -- "$stage\Mods\AquaMai.dll"
    if ($LASTEXITCODE -ne 0) { throw "patch_aquamai failed" }
    Copy-Item "$PSScriptRoot\AquaMai.device.toml" "$stage\AquaMai.toml"
}

if ($pushTestMod) {
    $testModProj = "$PSScriptRoot\testmod\TestMod.csproj"
    dotnet build $testModProj -c Release "-p:PACKAGE_DIR=$PackageDir"
    if ($LASTEXITCODE -ne 0) { throw "TestMod build failed" }
    Copy-Item "$PSScriptRoot\testmod\bin\Release\net472\TestMod.dll" "$stage\Mods\TestMod.dll"
}

# Wipe old Mods/*.dll on device so isolation tests (TestMod vs AquaMai) never mix stale DLLs.
& $adb -s $Serial shell "mkdir -p '$DeviceRoot/Mods' '$DeviceRoot/MelonLoader' '$DeviceRoot/UserData' '$DeviceRoot/UserLibs' && rm -f '$DeviceRoot/Mods/'*.dll"
if ($LASTEXITCODE -ne 0) { throw "adb prep failed" }

& $adb -s $Serial push "$stage\MelonLoader\." "$DeviceRoot/MelonLoader/"
if ($LASTEXITCODE -ne 0) { throw "adb push MelonLoader failed" }

if ($pushAquaMai) {
    & $adb -s $Serial push "$stage\Mods\AquaMai.dll" "$DeviceRoot/Mods/AquaMai.dll"
    if ($LASTEXITCODE -ne 0) { throw "adb push AquaMai.dll failed" }
    & $adb -s $Serial push "$stage\AquaMai.toml" "$DeviceRoot/AquaMai.toml"
    if ($LASTEXITCODE -ne 0) { throw "adb push AquaMai.toml failed" }
}

if ($pushTestMod) {
    & $adb -s $Serial push "$stage\Mods\TestMod.dll" "$DeviceRoot/Mods/TestMod.dll"
    if ($LASTEXITCODE -ne 0) { throw "adb push TestMod.dll failed" }
}

Write-Host "mod stack pushed (mode=$Mode, breadcrumbs=$Breadcrumbs) -> $DeviceRoot"
