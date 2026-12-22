# Build the shader tools tools\inject_gles3_shaders.py needs (dxbc2spv.exe, spirv-cross.exe, glslangValidator.exe)
# from pinned public sources with a portable compiler. No prebuilt shader binaries; every download is SHA-256 checked.
#   pwsh -File tools\build_shader_tools.ps1 [-Out work\tools]
# Needs CMake + Ninja (README step 2 puts them in work\android-sdk\cmake\3.22.1) and uv (glslang runs a Python step).
param(
    [string]$Out = "$PSScriptRoot\..\work\tools",
    [string]$CMakeBin = "$PSScriptRoot\..\work\android-sdk\cmake\3.22.1\bin"
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot\..").Path
$b = "$root\work\shader-tools-build"
$tar = "$env:SystemRoot\System32\tar.exe"  # bsdtar: zip, gz and xz

$sources = [ordered]@{
    'llvm-mingw'    = 'https://github.com/mstorsjo/llvm-mingw/releases/download/20261215/llvm-mingw-20261215-ucrt-x86_64.zip',
        '3a8a99a53ba23f48e8f9c41214e3170a97aeb1b0b7d9dd2eb4e2c514669a2797'
    'winflexbison'  = 'https://github.com/lexxmark/winflexbison/releases/download/v2.5.26/win_flex_bison-2.5.26.zip',
        'd6b348e63ef2a1101298ace92f70db4ce917af9ac85afd4e822bea9aa7f9e18a'
    'vkd3d'         = 'https://dl.winehq.org/vkd3d/source/vkd3d-1.12.tar.xz',
        '1ad1fa0e2c6c7b160fcd11856e263476960e0ab762e13102d5e73a177d791d8b'
    'spirv-headers' = 'https://github.com/KhronosGroup/SPIRV-Headers/archive/refs/tags/vulkan-sdk-1.4.363.0.tar.gz',
        '5b3a0d099f5c7649e29c0938476c462e71d66ad89a0bde42fa1ba3eb476956c9'
    'vulkan-headers' = 'https://github.com/KhronosGroup/Vulkan-Headers/archive/refs/tags/vulkan-sdk-1.4.363.0.tar.gz',
        '4a078be12bef21cfebc09d878b77a63cff9d68f899254a0b00d0e37ef73e7f7e'
    'spirv-cross'   = 'https://github.com/KhronosGroup/SPIRV-Cross/archive/refs/tags/vulkan-sdk-1.4.363.0.tar.gz',
        'f708982e88b763ef5b0394ed468fc2c3628f68cdab89f2e7a946cd628c04e721'
    'glslang'       = 'https://github.com/KhronosGroup/glslang/archive/refs/tags/16.6.0.tar.gz',
        '9c09b901149c729df745057dafa815278aaa101b84d2b6e14f16a42de52f97f2'
}

New-Item -ItemType Directory -Force "$b\dl", $Out | Out-Null
$dir = @{}
foreach ($name in $sources.Keys) {
    $url, $sha = $sources[$name]
    $f = "$b\dl\$name" + [IO.Path]::GetExtension($url)
    if (-not (Test-Path $f)) {
        Write-Host "Downloading $url"
        curl.exe -L --fail --retry 3 --progress-bar -o "$f.part" $url
        Move-Item "$f.part" $f
    }
    $got = (Get-FileHash $f -Algorithm SHA256).Hash.ToLower()
    if ($got -ne $sha) { Remove-Item $f; throw "SHA-256 mismatch for ${name}: got $got" }
    $d = "$b\$name"
    if (-not (Test-Path $d)) {
        New-Item -ItemType Directory "$d.tmp" -Force | Out-Null
        & $tar -xf $f -C "$d.tmp"
        Move-Item "$d.tmp" $d
    }
    $kids = @(Get-ChildItem $d)  # archives with one top-level folder
    $dir[$name] = if ($kids.Count -eq 1 -and $kids[0].PSIsContainer) { $kids[0].FullName } else { $d }
}

$env:PATH = "$($dir['llvm-mingw'])\bin;$CMakeBin;$env:PATH"
$cc, $cxx = 'x86_64-w64-mingw32-clang', 'x86_64-w64-mingw32-clang++'
$env:SOURCE_DATE_EPOCH = '0'  # fixed build timestamp, so rebuilds are byte-identical

# dxbc2spv: vkd3d-shader linked statically with the vendored maimai-linux front end.
$v = $dir['vkd3d']
$vs = "$v\libs\vkd3d-shader"
foreach ($p in 'hlsl', 'preproc') {
    & "$($dir['winflexbison'])\win_bison.exe" -d -o "$vs\$p.tab.c" "$vs\$p.y"
    & "$($dir['winflexbison'])\win_flex.exe" -o "$vs\$p.yy.c" "$vs\$p.l"
}
# Stand-ins for the autotools-generated headers, with the values a MinGW configure produces.
Set-Content "$v\include\private\config.h" @'
#define HAVE_ATOMIC_EXCHANGE_N 1
#define HAVE_BUILTIN_ADD_OVERFLOW 1
#define HAVE_SYNC_ADD_AND_FETCH 1
#define HAVE_SYNC_BOOL_COMPARE_AND_SWAP 1
#define HAVE_SPIRV_UNIFIED1_SPIRV_H 1
#define HAVE_SPIRV_UNIFIED1_GLSL_STD_450_H 1
'@
Set-Content "$v\include\private\vkd3d_version.h" @'
#define PACKAGE_VERSION "1.12"
#define PACKAGE_STRING "vkd3d 1.12"
#define VKD3D_VCS_ID ""
#define VKD3D_VERSION 0x0001000c
'@
$c = @(Get-ChildItem "$v\libs\vkd3d-common\*.c", "$vs\*.c").FullName + "$root\src\native\third_party\maimai-linux\tools\dxbc2spv.c"
& $cc -O2 -static '-Wl,--no-insert-timestamp' -DLIBVKD3D_SHADER_SOURCE "-I$v\include" "-I$v\include\private" "-I$vs" "-I$($dir['spirv-headers'])\include" "-I$($dir['vulkan-headers'])\include" @c -o "$Out\dxbc2spv.exe"

$common = @('-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release', "-DCMAKE_C_COMPILER=$cc", "-DCMAKE_CXX_COMPILER=$cxx", '-DCMAKE_EXE_LINKER_FLAGS=-static -Wl,--no-insert-timestamp',
    '-DCMAKE_DISABLE_FIND_PACKAGE_Git=TRUE')  # else SPIRV-Cross stamps this repo's git describe as its revision
cmake -S $dir['spirv-cross'] -B "$b\spirv-cross-out" @common -DSPIRV_CROSS_SHARED=OFF -DSPIRV_CROSS_CLI=ON -DSPIRV_CROSS_ENABLE_TESTS=OFF
cmake --build "$b\spirv-cross-out" --target spirv-cross
Copy-Item "$b\spirv-cross-out\spirv-cross.exe" $Out -Force

$py = (uv run --no-project python -c 'import sys; print(sys.executable)').Trim()  # downloads a Python if none
cmake -S $dir['glslang'] -B "$b\glslang-out" @common -DENABLE_OPT=OFF -DGLSLANG_TESTS=OFF -DBUILD_SHARED_LIBS=OFF "-DPython3_EXECUTABLE=$py"
cmake --build "$b\glslang-out" --target glslang-standalone
Copy-Item "$b\glslang-out\StandAlone\glslang.exe" "$Out\glslangValidator.exe" -Force

& "$Out\glslangValidator.exe" --version | Select-Object -First 1
& "$Out\spirv-cross.exe" --revision
"Shader tools built into $((Resolve-Path $Out).Path)"
