# Third-party notices

This project is GPL-3.0-only (see `LICENSE`). It contains no SEGA, Unity, CRI or other proprietary game files; users supply their own dump.

## Copied / adapted code

| Our file | Upstream | Commit | License | Changes |
|---|---|---|---|---|
| `src/native/input_state.h` | [kyarameru0/KanadeDX-Oniimai](https://github.com/kyarameru0/KanadeDX-Oniimai) `app/src/main/cpp/input_state.h` | `888e370fd990bdf1a1fc5ed7895bcec98bcd293b` | GPL-3.0-only | none |
| `src/native/tests/input_state_test.cpp` | same repo, `tests/native_state_test.cpp` (InputState cases, lines 331–374 and 511–540) | same | GPL-3.0-only | extracted into a standalone `main()`, CHECK prints the failing line |
| `src/PortRuntime/PortInputState.cs` | same repo, `app/src/main/cpp/input_state.h` | same | GPL-3.0-only | managed C# port (`PortInputState`) plus original `TouchFrameTracker` and `SelectPulse` helpers |
| `tests/PortRuntime/PortInputTests.cs` | same repo, `tests/native_state_test.cpp` (InputState cases) | same | GPL-3.0-only | managed C# port of the `InputState` checks plus tests for `TouchFrameTracker`, `SelectPulse`, and `PortConfig` |
| `src/native/third_party/maimai-linux/` (`stubs/*`, `tools/dxbc2spv.c`, `LICENSE`) | [mimiaomc/maimai-linux](https://github.com/mimiaomc/maimai-linux) `src/stubs/`, `src/tools/dxbc2spv.c`, `LICENSE` | `9cd61c76803c9b4c2978564552f5fba195cbe679` | LGPL-2.1 (used here under GPL-3.0 via LGPL §3) | none; byte-identical copies. Native shims (CRI audio/video, HCA, QR, amdaemon) and the `dxbc2spv` shader converter source |

## Reference upstreams (cloned into `upstream/`, not committed)

| Repo | Commit | License | Planned use |
|---|---|---|---|
| [kyarameru0/KanadeDX-Oniimai](https://github.com/kyarameru0/KanadeDX-Oniimai) | `888e370fd990bdf1a1fc5ed7895bcec98bcd293b` | GPL-3.0-only | input latch, Aime flow, display geometry, Oniimai USB controller support |
| [MewoLab/AquaDX](https://github.com/MewoLab/AquaDX) | `5bfc8bb` | CC BY-NC-SA 4.0 | protocol reference only: ALL.Net PowerOn (`sega/allnet/AllNet.kt`) and AimeDB packets (`sega/aimedb/`) that `src/AMDaemonFake/AllnetClient.cs` speaks; no code copied. Also the local test server. |
| [MuNET-OSS/AquaMai](https://github.com/MuNET-OSS/AquaMai) | `681f681` | Apache-2.0 | behaviour reference for ILPatcher patch `j` (`FixCheckAuth`, Cake hash / pinning bypass); no code copied |

## Runtime-deployed third-party binaries (copied from the user's own install by `tools/deploy_mod_stack.ps1`; never committed)

| Component | Upstream | License | Local modification |
|---|---|---|---|
| `MelonLoader.dll` + net35 stack (`0Harmony`, `MonoMod.RuntimeDetour`, `MonoMod.Utils`, `Tomlet`, `ValueTupleBridge`, `Mono.Cecil*`, `AssetsTools.NET`, `AssetRipper.VersionUtilities`, `bHapticsLib`, `IndexRange`, `WebSocketDotNet`, `Newtonsoft.Json`) | [LavaGang/MelonLoader](https://github.com/LavaGang/MelonLoader) v0.6.4 | Apache-2.0 (HarmonyX: MIT; MonoMod: MIT; Tomlet: MIT) | the staged `MelonLoader.dll` is patched for Android Mono by `tools/patch_melonloader.cs` (stubs Rust-host internal calls without importing `System.Private.CoreLib`, silences `MelonConsole`, removes `Process.GetCurrentProcess().MainModule`/`ProcessName` from `IsGameIl2Cpp`/`GameExecutablePath`/`FindIncompatiblitiesFromContext`, disables `Preferences.IO.Watcher` `FileSystemWatcher`, neuters `Pastel.ConsoleExtensions` regex/ANSI code, and stubs Windows console/OS helpers); `src/PortRuntime/PortMods.cs` invokes its managed members directly. |
| `AquaMai.dll` | [MuNET-OSS/AquaMai](https://github.com/MuNET-OSS/AquaMai) (Apache-2.0) | Apache-2.0 | the staged copy gets `AquaMai.AquaMai::SetConsoleOutputCP` (a `kernel32.dll` P/Invoke that is the first statement of `OnInitializeMelon`) replaced with `return false`, by `tools/patch_aquamai.cs`, because the call throws `DllNotFoundException` on Android. |

`clHCA` (`src/native/third_party/maimai-linux/stubs/clHCA.c`) credits nyaga, kode54, bnnm and Youjose. Keep those credits.
