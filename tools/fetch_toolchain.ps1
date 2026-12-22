# Download everything README step 2 needs into work\ and upstream\ (portable, nothing installed system-wide).
#   powershell -ExecutionPolicy Bypass -File tools\fetch_toolchain.ps1 [-Il2cpp] [-Check]
# -Il2cpp also fetches the Unity editor and NDK r16b (ARM64 build). -Check prints a JSON status list and changes nothing.
# Runs on Windows PowerShell 5.1 too, so it can fetch PowerShell 7 itself. Skips anything already present.
param(
    [switch]$Il2cpp,
    [switch]$Check,
    [string]$ShaderToolsUrl = 'https://github.com/PurinNyova/DXRoid/releases/download/toolchain/shadertools.zip'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$w = "$root\work"
$dl = "$w\dl"
. "$PSScriptRoot\local_tools.ps1"

function Has($cmd) { [bool](Get-Command $cmd -ErrorAction SilentlyContinue) }
function JdkOk {
    if (-not (Has javac)) { return $false }
    try { $v = (& javac -version) | Out-String } catch { return $false }  # JDK 8 prints to stderr: too old anyway
    ($v -match 'javac (\d+)') -and [int]$Matches[1] -ge 17
}
function DotnetOk { (Has dotnet) -and ((& dotnet --list-sdks) -match '^10\.') }
function Fetch($url, $name) {
    New-Item -ItemType Directory -Force $dl | Out-Null
    $f = "$dl\$name"
    if (Test-Path $f) { return $f }  # finished earlier; .part files are never trusted
    Write-Host "Downloading $url"
    curl.exe -L --fail --retry 3 --progress-bar -o "$f.part" $url
    if ($LASTEXITCODE) { throw "download failed: $url" }
    Move-Item "$f.part" $f
    $f
}
# Unpack a zip into $dest; a single top-level folder is flattened. Merges into an existing $dest.
function Expand($zip, $dest) {
    $tmp = "$dest.tmp"
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $tmp | Out-Null
    Write-Host "Unpacking $(Split-Path $zip -Leaf)"
    & "$env:SystemRoot\System32\tar.exe" -xf $zip -C $tmp  # bsdtar, not Git's GNU tar (no zip support)
    if ($LASTEXITCODE) { throw "unpack failed: $zip" }
    $src = $tmp
    $kids = @(Get-ChildItem $tmp)
    if ($kids.Count -eq 1 -and $kids[0].PSIsContainer) { $src = $kids[0].FullName }
    New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
    if (Test-Path $dest) { Copy-Item "$src\*" $dest -Recurse -Force } else { Move-Item $src $dest }
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $zip
}
function Un7z($exe, $dest) {
    Write-Host "Unpacking $(Split-Path $exe -Leaf)"
    7z x $exe "-o$dest" -y -bso0 -bsp0
    if ($LASTEXITCODE) { throw "unpack failed: $exe" }
    Remove-Item $exe
}

$unityUrl = 'https://download.unity3d.com/download_unity/b9a993fd1334'
$sdk = "$w\android-sdk"
$items = @(
    @{ Name = 'PowerShell 7'; Ok = { Has pwsh }; Get = {
        Expand (Fetch 'https://github.com/PowerShell/PowerShell/releases/download/v7.4.6/PowerShell-7.4.6-win-x64.zip' 'pwsh.zip') "$w\pwsh" } }
    @{ Name = '7-Zip'; Ok = { Has 7z }; Get = {
        $r = Fetch 'https://www.7-zip.org/a/7zr.exe' '7zr.exe'
        $i = Fetch 'https://www.7-zip.org/a/7z2409-x64.exe' '7z-x64.exe'
        & $r x $i "-o$w\7zip" -y -bso0 -bsp0; if ($LASTEXITCODE) { throw '7-Zip unpack failed' }
        Remove-Item $r, $i } }
    @{ Name = 'JDK 17+'; Ok = { JdkOk }; Get = {
        Expand (Fetch 'https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jdk/hotspot/normal/eclipse?project=jdk' 'jdk17.zip') "$w\jdk" } }
    @{ Name = '.NET SDK 10'; Ok = { DotnetOk }; Get = {
        $s = Fetch 'https://dot.net/v1/dotnet-install.ps1' 'dotnet-install.ps1'
        & $s -Channel 10.0 -InstallDir "$w\dotnet" -NoPath
        Remove-Item $s } }
    @{ Name = 'uv'; Ok = { Has uv }; Get = {
        Expand (Fetch 'https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip' 'uv.zip') "$w\uv" } }
    @{ Name = 'Unity 2018.4.7f1 Android player (~450 MB)'; Ok = { Test-Path -LiteralPath "$w\unity-android\`$INSTDIR`$_59_\Variations\mono\Release" }; Get = {
        Un7z (Fetch "$unityUrl/TargetSupportInstaller/UnitySetup-Android-Support-for-Editor-2018.4.7f1.exe" 'unity-android.exe') "$w\unity-android" } }
    @{ Name = 'Android SDK'; Ok = { (Test-Path "$sdk\build-tools\34.0.0\apksigner.bat") -and (Test-Path "$sdk\platforms\android-30\android.jar") -and (Test-Path "$sdk\cmake\3.22.1\bin\ninja.exe") }; Get = {
        $sm = "$sdk\cmdline-tools\latest\bin\sdkmanager.bat"
        if (-not (Test-Path $sm)) { Expand (Fetch 'https://dl.google.com/android/repository/commandlinetools-win-11076708_latest.zip' 'cmdline-tools.zip') "$sdk\cmdline-tools\latest" }
        @('y') * 30 | & $sm "--sdk_root=$sdk" --licenses | Out-Null
        & $sm "--sdk_root=$sdk" 'platform-tools' 'build-tools;34.0.0' 'platforms;android-30' 'cmake;3.22.1'
        if ($LASTEXITCODE) { throw 'sdkmanager failed' } } }
    @{ Name = 'Android NDK r27c (~1 GB)'; Ok = { Test-Path "$w\android-ndk-r27c\build\cmake\android.toolchain.cmake" }; Get = {
        Expand (Fetch 'https://dl.google.com/android/repository/android-ndk-r27c-windows.zip' 'ndk-r27c.zip') "$w\android-ndk-r27c" } }
    @{ Name = 'maimai-linux (upstream shims)'; Ok = { Test-Path "$root\upstream\maimai-linux\src\stubs" }; Get = {
        Expand (Fetch 'https://codeload.github.com/mimiaomc/maimai-linux/zip/9cd61c76803c9b4c2978564552f5fba195cbe679' 'maimai-linux.zip') "$root\upstream\maimai-linux" } }
    @{ Name = 'Shader tools'; Ok = { -not (@('dxbc2spv.exe', 'spirv-cross.exe', 'glslangValidator.exe') | Where-Object { -not (Test-Path "$w\tools\$_") }) }; Get = {
        Expand (Fetch $ShaderToolsUrl 'shadertools.zip') "$w\tools" } }
)
if ($Il2cpp) {
    $items += @(
        @{ Name = 'Unity 2018.4.7f1 editor (IL2CPP, ~1 GB)'; Ok = { Test-Path "$w\unity-editor\Editor\Data\il2cpp\build\il2cpp.exe" }; Get = {
            Un7z (Fetch "$unityUrl/Windows64EditorInstaller/UnitySetup64-2018.4.7f1.exe" 'unity-editor.exe') "$w\unity-editor" } }
        @{ Name = 'Android NDK r16b (IL2CPP)'; Ok = { Test-Path "$w\android-ndk-r16b\build\cmake\android.toolchain.cmake" }; Get = {
            Expand (Fetch 'https://dl.google.com/android/repository/android-ndk-r16b-windows-x86_64.zip' 'ndk-r16b.zip') "$w\android-ndk-r16b" } }
    )
}

if ($Check) {
    ConvertTo-Json -Compress -InputObject @($items | ForEach-Object { [pscustomobject]@{ name = $_.Name; ok = [bool](& $_.Ok) } })
    return
}
$free = (Get-PSDrive ($w.Substring(0, 1))).Free / 1GB
Write-Host ("Free space on {0}: {1:N0} GB (a full setup needs ~10 GB, ~14 GB with IL2CPP)" -f $w.Substring(0, 2), $free)
foreach ($it in $items) {
    if (& $it.Ok) { Write-Host "[ok] $($it.Name)"; continue }
    Write-Host "== $($it.Name)"
    & $it.Get
    . "$PSScriptRoot\local_tools.ps1"  # pick up tools unpacked just now
    if (-not (& $it.Ok)) { throw "$($it.Name): still missing after download" }
    Write-Host "[ok] $($it.Name)"
}
Write-Host 'Toolchain ready.'
