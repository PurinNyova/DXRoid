# Compile maimai-linux stubs unmodified with the Android NDK, to measure the porting gap.
# Output goes to work\ndk-try\<abi>\; a log per lib lists the first compile errors.
param([string]$Ndk = "$PSScriptRoot\..\work\android-ndk-r27c")
$ErrorActionPreference = 'Continue'
$root = Resolve-Path "$PSScriptRoot\.."
$clang = "$Ndk\toolchains\llvm\prebuilt\windows-x86_64\bin\clang.exe"
$s = "$root\src\native\third_party\maimai-linux\stubs"
$abis = @(@{a = 'armeabi-v7a'; t = 'armv7a-linux-androideabi24' }, @{a = 'arm64-v8a'; t = 'aarch64-linux-android24' })
$libs = [ordered]@{
    cri_ware_unity = @("$s\cri_ware_unity.c", "$s\cri_audio.c", "$s\cri_video.c", "$s\clHCA.c")
    cri_mana_vpx   = @("$s\cri_mana_vpx.c")
    QR_Image       = @("$s\QR_Image.c")
    amdaemon_api   = @("$s\amdaemon_api.c")
    PreLoad        = @("$s\preload_stub.c")
}
foreach ($abi in $abis) {
    $dir = "$root\work\ndk-try\$($abi.a)"; New-Item -ItemType Directory -Force $dir | Out-Null
    foreach ($n in $libs.Keys) {
        $out = "$dir\lib$n.so"; Remove-Item $out -ErrorAction SilentlyContinue
        $log = & $clang --target=$($abi.t) -shared -fPIC -O2 "-I$s" @($libs[$n]) -o $out -lm -ldl -llog 2>&1
        $log | Set-Content "$dir\$n.log"
        $errs = @($log | Select-String ': error:')
        "{0,-12} {1,-15} ok={2,-5} errors={3}" -f $abi.a, $n, (Test-Path $out), $errs.Count
        $errs | Select-Object -First 3 | ForEach-Object { '    ' + ($_.Line -replace '^.*stubs[\\/]', '') }
    }
}

