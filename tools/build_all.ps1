# One-command build kit: README "Manual setup" steps 3-5 for your own game copy (1.65 JAP base game).
#   pwsh tools\build_all.ps1 -Package <game Package dir> [-Targets x86,armv7,arm64] [-Astc]
# Needs the toolchain from README step 2 under work\ (plus work\unity-editor and NDK r16b for arm64).
# Output: work\apk\dxroid-<target>.apk. They contain your game files: keep them to your own devices.
param(
    [Parameter(Mandatory)][string]$Package,
    [string[]]$Targets = @('x86', 'armv7', 'arm64'),
    [switch]$Astc
)
$ErrorActionPreference = 'Stop'
$Targets = $Targets -split ','  # pwsh -File passes "x86,arm64" as one string
foreach ($t in $Targets) { if ($t -notin 'x86', 'armv7', 'arm64') { throw "unknown target '$t' (x86, armv7, arm64)" } }
. "$PSScriptRoot\local_tools.ps1"
$root = (Resolve-Path "$PSScriptRoot\..").Path
$Package = (Resolve-Path -LiteralPath $Package).Path
$data = (Get-ChildItem -LiteralPath $Package -Directory -Filter *_Data | Select-Object -First 1).FullName
if (-not $data) { throw "no <Game>_Data folder in $Package" }
Push-Location $root
function Run([string]$what, [scriptblock]$cmd) {
    Write-Host "== $what" -ForegroundColor Magenta
    & $cmd
    if ($LASTEXITCODE) { throw "$what failed (exit $LASTEXITCODE)" }
}
try {
    # Step 3: data. retarget_data first, since inject_gles3_shaders refuses an already-injected folder.
    Run 'retarget data' { uv run -q --with UnityPy python tools\retarget_data.py $Package work\apk-data\Data }
    Run 'inject GLES3 shaders' { uv run -q --with UnityPy --with lz4 python tools\inject_gles3_shaders.py work\apk-data\Data }
    Run 'retarget bundles' { uv run -q --with lz4 python tools\retarget_bundles.py "$data\StreamingAssets\A000\AssetBundleImages" work\bundles\A000\AssetBundleImages }

    # Step 4: managed side, then the patch check that proves this is the game build the patches target.
    $managed = "$data\Managed"
    Run 'System.Drawing stub' { dotnet build src\SDStub\System.Drawing.csproj -c Release -v q }
    Run 'AMDaemon fake' { dotnet build src\AMDaemonFake\AMDaemonFake.csproj -c Release -v q }
    Run 'PortRuntime' { dotnet build src\PortRuntime\PortRuntime.csproj -c Release -v q "-p:GameManagedDir=$managed" }
    Run 'ILPatcher' { dotnet build tools\ILPatcher -c Release -v q }
    Remove-Item work\patched-managed -Recurse -Force -ErrorAction SilentlyContinue
    $patcher = 'tools\ILPatcher\bin\Release\net10.0\ILPatcher.exe'
    Run 'patch game DLLs' { & $patcher $managed work\patched-managed src\PortRuntime\bin\Release\net472\PortRuntime.dll }
    Run 'verify patches' { & $patcher --verify work\patched-managed }

    # Step 5: native shims (all ABIs) and one APK per target.
    Run 'native shims' { pwsh -File tools\build_native.ps1 }
    $textureArgs = @()
    if ($Astc) { $textureArgs += '-Astc' }
    foreach ($t in $Targets) {
        $out = "work\apk\dxroid-$t.apk"
        switch ($t) {
            'x86'   { Run "APK $t" { pwsh -File tools\assemble_apk.ps1 -Package $Package -Backend mono -Abi x86 -Out $out @textureArgs } }
            'armv7' { Run "APK $t" { pwsh -File tools\assemble_apk.ps1 -Package $Package -Backend mono -Abi armeabi-v7a -Out $out @textureArgs } }
            'arm64' {
                Run 'IL2CPP arm64' { pwsh -File tools\build_il2cpp.ps1 -Package $Package -Abi arm64-v8a }
                Run "APK $t" { pwsh -File tools\assemble_apk.ps1 -Package $Package -Backend il2cpp -Abi arm64-v8a -Out $out @textureArgs }
            }
        }
    }
    Write-Host "Done. APKs in work\apk\ (dxroid-<target>.apk). Keep them to your own devices." -ForegroundColor Green
} finally {
    Pop-Location
}
