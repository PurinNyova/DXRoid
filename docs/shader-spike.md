# Shader conversion spike — Unity 2018.4 D3D11 → OpenGL ES 3.0

Date: 2026-11-30
Scope: can the 133 `Shader` objects shipped with *maimai DX CiRCLE PLUS* (SDEZ 1.65,
Unity 2018.4.7f1, Windows/D3D11) be turned into OpenGL ES 3.0 shaders for an Android
player?

Everything below is read-only with respect to the game install. The extraction script
only calls `UnityPy.load()`; it never calls `env.save()` and never writes into `Package`.
All artefacts live under `work/shaders/`.

- Extractor/pipeline: `tools/shader_spike.py` (`uv run --with UnityPy --with lz4 python`)
- Extracted blobs: `work/shaders/dxbc/*.dxbc` (2,251 files, 3.48 MB total)
- SPIR-V: `work/shaders/spv/*.spv`
- GLSL ES: `work/shaders/glsl/*.glsl`
- Raw per-subprogram results: `work/shaders/results.json`

## 1. Tools used

| Tool | Version | How obtained |
|---|---|---|
| UnityPy | 1.25.4 | PyPI via `uv run --with UnityPy` |
| lz4 (python) | current | PyPI via `uv run --with lz4` |
| `dxbc2spv.exe` | built from vkd3d **1.12** | source tarball <https://dl.winehq.org/vkd3d/source/vkd3d-1.12.tar.xz>, compiled locally (see below). Uses maimai-linux's `src/tools/dxbc2spv.c`, vendored at `src/native/third_party/maimai-linux/tools/dxbc2spv.c` (`VKD3D_SHADER_SOURCE_DXBC_TPF` → `VKD3D_SHADER_TARGET_SPIRV_BINARY`). |
| `spirv-cross.exe` | 1.4.363.0 (git `952c355`, 2026-10-02) | MSYS2 `mingw-w64-x86_64-spirv-cross-1~1.4.363.0-1` from <https://repo.msys2.org/mingw/mingw64/> |
| `glslangValidator.exe` | glslang 16.6.0 / ESSL 3.20 front-end | MSYS2 `mingw-w64-x86_64-glslang-16.6.0-1` (+ `spirv-tools` 1.4.363.0 for the DLL) |
| MinGW-w64 GCC | 16.2.0 (x86_64-w64-mingw32) | MSYS2 packages `gcc`, `binutils`, `crt-git`, `headers-git`, `gmp`, `mpfr`, `mpc`, `isl`, `libiconv`, `gettext-runtime`, `winpthreads-git`, `zlib-ng-compat`, `vulkan-headers`, `spirv-headers` |
| win_flex / win_bison | flex 2.6.4 / bison 3.8.2 | <https://github.com/lexxmark/winflexbison/releases/tag/v2.5.26> |

These are the tools the spike used. To get the same tools today, run `tools/build_shader_tools.ps1`: it builds all
three from pinned source with llvm-mingw. Its output matches these tools on all 2,251 blobs. Only `dxbc2spv` differs in
bytes, and only in 202 blobs: two branch-label IDs are swapped, because GCC and Clang evaluate function arguments in
opposite orders. The GLSL generated from every blob is identical.

No prebuilt vkd3d Windows binary exists in MSYS2 any more (`mingw-w64-x86_64-vkd3d`
is not in the repo), so vkd3d 1.12 was built here. The build used the MSYS2 GCC
toolchain extracted to `work/tools/stage` (no system install) plus the generated
`hlsl.tab.c`/`preproc.tab.c`/`*.yy.c` from win_flex/win_bison. `dxbc2spv.exe` links
`libvkd3d-shader` statically and depends only on `KERNEL32.dll`/`msvcrt.dll`.

Build command (run inside the extracted vkd3d-1.12 tree):

```
gcc -O2 -DLIBVKD3D_SHADER_SOURCE -I<stage>/include -Iinclude -Iinclude/private \
    -Ilibs/vkd3d-shader <vkd3d-common + vkd3d-shader sources> dxbc2spv.c \
    -o ../../dxbc2spv.exe -lm
```

`config.h` and `vkd3d_version.h` (normally autotools output) were written by hand with
the values a MinGW/autotools build would produce (`HAVE_SYNC_*`, `HAVE_ATOMIC_EXCHANGE_N`,
`HAVE_BUILTIN_ADD_OVERFLOW`, `PACKAGE_VERSION "1.12"`).

## 2. Extraction

Source files scanned (all present):

`Sinmai_Data/globalgamemanagers.assets`, `resources.assets`, `sharedassets0.assets`,
`level0`, `globalgamemanagers`, `Resources/unity_builtin_extra`,
`Resources/unity default resources`.

For every `Shader` object the D3D11 platform entry (`platforms` contains `4`) is
decompressed with `lz4.block.decompress(blob[offset:offset+compressedLength],
uncompressed_size=decompressedLength)`, exactly as maimai-linux `tools/patch_game.py`
does. The decompressed buffer is a subprogram table `(count, [(offset,length)...])`;
each entry contains a `DXBC` container at some offset whose total size is the DWORD at
`+24`. The stage of a blob index is taken from which serialized pass program
(`progVertex`/`progFragment`/…) references it.

Result:

| | |
|---|---|
| Shader objects with D3D11 data | **133** (132 distinct names; `Custom/CustomWave` exists in two files) |
| Extracted DXBC subprograms | **2,251** (3.48 MB) |
| — vertex | 1,185 |
| — fragment | 1,056 |
| — listed under both vert and frag (same blob index reused by different passes) | 10 |
| — geometry/hull/domain/compute | 0 |

The 10 ambiguous blobs were resolved by validating the generated GLSL as both stages:
4 are vertex shaders, 2 are fragment shaders, and the remaining 4 are the `Hidden/*`
blobs that fail at DXBC→SPIR-V (below) and are vertex shaders with layered-rendering
outputs.

## 3. Pipeline

Per subprogram:

```
dxbc2spv.exe <in.dxbc> <out.spv>
spirv-cross.exe <out.spv> --es --version 300 --output <out.glsl>
glslangValidator.exe -S vert|frag <out.glsl>
```

`spirv-cross --es --version 300` emits `#version 300 es`, adds `precision` statements
and keeps constant buffers as `layout(std140)` UBOs. `glslangValidator` validates the
result as ESSL 3.00 (no `#extension` relaxation needed). For the 10 blobs whose index
is referenced by both a vertex and a fragment list, both stages were tried; 6 blobs
produced valid GLSL (4 vertex, 2 fragment) and these are recorded as `n/a` in
`results.json` with the stage validation applied separately.

### Totals

| Stage | Subprograms | DXBC→SPIR-V ok | SPIR-V→GLSL ES 3.00 ok | GLSL ES validated |
|---|---:|---:|---:|---:|
| vertex | 1,185 | 1,185 | 1,177 | 1,177 |
| fragment | 1,056 | 1,056 | 1,055 | 1,055 |
| ambiguous (validated as 4 vert + 2 frag) | 10 | 6 | 6 | 6 |
| **total** | **2,251** | **2,247 (99.82 %)** | **2,238 (99.42 %)** | **2,238 (100 % of generated)** |

Failures: 4 at DXBC→SPIR-V, 9 at SPIR-V→GLSL, 0 at GLSL validation (never reached for
those 13). 6 of the 2,251 blobs are the same DXBC indexed under two stages; they
convert and validate fine.

## 4. Failures, grouped by error

### A. vkd3d: target environment does not support decoration `Layer` — 4 subprograms

```
Hidden/InternalErrorShader   blob 2
Hidden/InternalClear         blob 2
Hidden/Internal-Colored      blob 2
GUI/Text Shader              blob 2
vkd3d:...:fixme:spirv_compiler_decorate_builtin The target environment does not support decoration Layer.
```

These are Unity-internal draw helpers (error/clear/colored/text). The blob is a vertex
shader that writes `SV_RenderTargetArrayIndex`, which vkd3d maps to SPIR-V `Layer`.
With a diagnostic build of the same `dxbc2spv.c` that sets
`VKD3D_SHADER_SPIRV_ENVIRONMENT_VULKAN_1_0` and the
`VKD3D_SHADER_SPIRV_EXTENSION_EXT_VIEWPORT_INDEX_LAYER` extension in
`vkd3d_shader_spirv_target_info`, **all 4 convert to SPIR-V**. They then hit the same
`BaseInstance` limitation as group B, i.e. the DXBC→SPIR-V part is fixable by one
configuration struct, not a fundamental converter gap.

### B. SPIRV-Cross: `BaseInstance not supported in ES profile` — 8 subprograms (12 with A)

```
Particles/Standard Unlit  blobs 4,5,6,7,18,19,22,23 (vertex)
SPIRV-Cross threw an exception: BaseInstance not supported in ES profile.
```

The shaders use instancing; vkd3d emits `gl_InstanceIndex` with the
`BaseInstance` built-in, and SPIRV-Cross refuses to lower that in the ES profile
(tried `--version 310` and `320` too; the restriction is the profile, not the version).
This is the classic Unity instancing conversion (`UNITY_INSTANCING_BUFFER`,
`unity_BaseInstanceID`). In desktop GLSL SPIRV-Cross emits

```glsl
#define SPIRV_Cross_BaseInstance gl_BaseInstanceARB
uniform int SPIRV_Cross_BaseInstance;
v4.x = intBitsToFloat((gl_InstanceID + SPIRV_Cross_BaseInstance) - SPIRV_Cross_BaseInstance);
```

i.e. the term cancels. Rewriting that to `gl_InstanceID` (or supplying a plain
`uniform int` base-instance value where non-zero base instances are actually used) is a
mechanical post-process. GLES 3.0 has `gl_InstanceID`; it has no base-instance
built-in, so this is required anyway.

### C. SPIRV-Cross: `textureSamples and imageSamples not supported in ES profile` — 1 subprogram

```
Hidden/BlitToDepth_MSAA  blob 1 (fragment)
SPIRV-Cross threw an exception: textureSamples and imageSamples not supported in ES profile.
```

`textureSamples()` is core in GLSL ES 3.10, not 3.00. Either raise that shader to
`#version 310 es` (GLES 3.1 device requirement) or replace the sample-count query with
a constant/uniform. It is one MSAA depth-blit utility shader.

No shader fails `glslangValidator` once GLSL is produced. There are no HLSL syntax
errors, no missing-feature cascades, and no geometry/tessellation/compute shaders in
the data.

## 5. Conclusion

**Yes, GLES 3.0 conversion is viable.** 2,238 of 2,251 D3D11 subprograms (99.4 %)
convert to `#version 300 es` and pass `glslangValidator` unmodified; all the remaining
13 are accounted for by two known, small problems:

1. `BaseInstance` lowering in 12 vertex blobs (1 gameplay-ish shader,
   `Particles/Standard Unlit`, plus 4 Unity-internal helpers). Fix by emitting
   `gl_InstanceID` / a uniform instead of the cancelling `BaseInstance` expression.
2. `textureSamples()` in 1 MSAA blit shader. Fix with GLES 3.1 or a shader edit.

The pipeline is the same one maimai-linux uses (UnityPy lz4 blob walk → vkd3d
DXBC_TPF → SPIR-V → SPIRV-Cross); only the final target changed (GLSL 150 + plain
uniforms for desktop GLCore vs. ESSL 3.00 here). Two caveats before calling this a
working Android player:

- This proves *translatability*, not runtime correctness. The Linux project still
  needed a large post-processing pass in `patch_game.py` (sampler renaming,
  constant-buffer flattening to plain uniforms, `_MainTex` mapping, SDF sampling,
  y-flip fixes) and a re-packed Shader asset (platform 15, `#ifdef VERTEX/FRAGMENT`).
  The same work applies, plus GLES-specific choices (UBOs vs. flattened uniforms,
  precision, texture-unit limits).
- Some of that post-processing is platform-policy, not language: Unity's GLCore upload
  path expects plain uniforms, while these ES outputs use std140 UBOs. Either keep the
  UBOs in a custom player or reuse `patch_game.py`'s flattening.

No DXBC blob was found that is fundamentally unconvertible; every failure above is a
missing feature in the *ES profile* of the final cross-compile step or a vkd3d target
environment flag, not corrupt or unsupported input.
