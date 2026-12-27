# DXRoid

> [!WARNING]
> **Heads up: this project uses AI tools during development.** If that bothers you, this isn't the repo for you.

> [!CAUTION]
> **Disclaimer.** Unofficial, non-commercial interoperability project. Not affiliated with, endorsed by, or sponsored by the game's developer or publisher. All trademarks and game content belong to their respective owners. There are **no** game files, binaries, keys or assets here, and nobody's going to hand them to you either. You need your own legally obtained copy, and it's on you to follow whatever laws and licence terms apply. Software is provided "as is", no warranty (see `LICENSE`). If you're a rights holder with concerns, open an issue and we'll review and take things down if needed.

This gets the original managed DLLs of a Unity arcade game running against **your own** game data on a stock Unity 2018.4.7f1 Android player. Nothing game-related ships with it, and nothing gets decompiled or recompiled. Licence is GPL-3.0; `THIRD_PARTY_NOTICES.md` lists code borrowed from upstream projects (LGPL-2.1 and GPL-3).

## Screenshots

Captured on a Galaxy Tab S7. The game displays and private details are masked. Select an image for a larger view.

| Launcher | Portrait |
|:---:|:---:|
| [![Storage, online play and game data settings](docs/screenshots/launcher.png)](docs/screenshots/launcher.png) | [![Portrait cabinet with the card reader between the two Select buttons](docs/screenshots/portrait.png)](docs/screenshots/portrait.png) |

| Landscape | Floating menu, performance graph and touch sensors |
|:---:|:---:|
| [![Centered playfield with the reader on the left](docs/screenshots/landscape.png)](docs/screenshots/landscape.png) | [![Cabinet controls, overlays, touch and graphics settings](docs/screenshots/overlays.png)](docs/screenshots/overlays.png) |

## Playability tracker

✅ works · 🟡 partial · ❔ untested · ❌ not working · ⏳ not started. See [Android architecture](docs/android-architecture.md) and [performance and profiling](docs/performance.md).

| Area | x86 (MuMu, Mono) | ARMv7 (Tab S7, Mono) | ARM64 (Tab S7, IL2CPP) | Notes |
|---|---|---|---|---|
| Boot to attract screen | ✅ | ✅ | ✅ | |
| Touch panel | ✅ | ✅ | ✅ | every Android touch sample is hit-tested with a finger radius (event touch); finger size is adjustable in the floating menu |
| Ring buttons | ✅ | ✅ | ✅ | rim touches drive buttons 1–8; top of screen = Select |
| Guest login → mode select | ✅ | ✅ | ✅ | |
| Music select → play a song → results | ✅ | ✅ | ✅ | |
| Audio (BGM / SE) | ✅ | ✅ | ✅ | Audio works. |
| Video (movies / backgrounds) | ✅ | ✅ | ✅ | original USM files, VP9 decoded by Android MediaCodec |
| Load time | Great | Untested | Great | Mono version untested on newer versions, only tested on initial v0.1 which was slow |
| Performance (in-game) | Great | Slow | Great | use ARM64 IL2CPP. |
| Mods (MelonLoader + AquaMai) | ✅ | ❔ | ❌ | Mono only; the mod stack is not deployed on the Tab S7 yet |
| Network (AquaDX / WorldLink) | ✅ | ✅ | ✅ | ALL.Net login, title server and card login work against AquaDX/AquaNet (see "Online play"); WorldLink not started |
| Saved records (backup) | ⏳ | ⏳ | ⏳ | |

IL2CPP ARM64 is an ARM64-only build, so it does not run on the x86 emulator; mods do not run in it.

## Build kit (releases)

Releases are **build kits**, not APKs. An APK holds the game's code and assets, so you build your own from your own copy, and nothing of the game is ever uploaded. Each release names the base game it targets (currently **1.65 JAP**); the patches only fit that build, and `ILPatcher --verify` stops the build if yours differs.

**Easiest: DXRoid Setup (GUI).** Put `dxroid-setup.exe` from the release inside the unzipped source folder and run it. Point it at your game's `Package` folder, tick the builds you want, pick where the data folder goes (e.g. your microSD card) and press **Go**. It downloads any missing tools into `work\` (portable, nothing is installed system-wide; several GB), builds the APKs and makes the data folder. Build it yourself with `cargo build --release` in `tools\dxroid-setup` (needs Rust and the MSVC build tools).

**ASTC textures (experimental).** Setup enables **Use ASTC 4×4 textures** by default and remembers your choice. Turn it off if any selected device lacks ASTC LDR support. Command-line builds use ASTC when you pass `-Astc` to `build_all.ps1`. Conversion can reduce GPU memory use on compatible devices. It affects only the APKs, adds build time and may introduce compression artifacts.

By hand:

1. Download the release's source zip (or clone at its tag).
2. Set up the toolchain: `powershell -ExecutionPolicy Bypass -File tools\fetch_toolchain.ps1 [-Il2cpp]` downloads everything in step 2 below into `work\` (`-Check` just lists what is missing).
3. Build every APK in one go:
   ```powershell
   pwsh -File tools\build_all.ps1 -Package "<path to your game>\Package"            # or -Targets arm64
   ```
4. Install the APK for your device, then add the game data (step 6).

| APK | For |
|---|---|
| `dxroid-arm64.apk` (IL2CPP) | almost every phone or tablet from ~2017 on; fastest, no mods |
| `dxroid-armv7.apk` (Mono) | older 32-bit devices; supports mods |
| `dxroid-x86.apk` (Mono) | the MuMu emulator |

## Install with an agent

The build is a long chain of Windows tools, so the easiest route is to let an AI coding agent (Claude Code, OpenCode, Codex, Cursor and so on) work through the manual steps below for you. Clone the repo, open the agent in the repo folder, and paste this prompt with your paths filled in:

```text
Set up and build this repo by following the "Manual setup" section of README.md, step by step.
- My game's Package folder is: <path to Package>. Treat it as READ-ONLY: never write to it, never run
  anything inside it, and never copy the whole StreamingAssets folder (it is tens of GB).
- Put every download, tool and build output under work/ or upstream/ in this repo (both are gitignored).
- Target ABI: <armeabi-v7a for a real device | x86 for the MuMu emulator>. adb serial: <serial>.
- Check free disk space before big downloads or copies. Ask me before installing anything system-wide.
- Never commit game files, game DLLs, keys or APKs.
- Stop and tell me exactly what failed if a step errors. Don't work around a verify step.
- For the game data, use tools/make_data_folder.ps1 to build a DXRoid folder at <card or folder path>.
- When the APK is built and the data folder is ready, tell me how to install and launch it.
```

Have it stop before installing on a device if you want to look over the build first.

## Manual setup

Every command runs from the repo root in PowerShell 7 (`pwsh`). The game folder is only ever read. All outputs go under `work\`.

### 1. What you need

| Item | Notes |
|---|---|
| Windows 10/11 PC | the tooling is PowerShell + Windows binaries |
| Your own game install | the `Package` folder (with `<Game>_Data`, `MonoBleedingEdge`, the ini file) |
| Free disk space | ~10 GB for `work\` (tools, converted data, APKs); more if you push songs/movies |
| [.NET SDK 10](https://dotnet.microsoft.com/download) | builds PortRuntime, the AMDaemon fake and ILPatcher |
| [uv](https://docs.astral.sh/uv/) | runs the Python tools; no system Python needed |
| [CMake](https://cmake.org/download/) 3.18+ and [7-Zip](https://www.7-zip.org/) (`7z` on `PATH`) | native build and APK packing |
| A JDK 17+ | used by `sdkmanager`, `d8` and `apksigner` |
| Android device | Android 8.0+ (API 26), OpenGL ES 3.0, USB debugging on. Or the MuMu emulator (x86) |

### 2. Fetch the toolchain into `work\`

1. **Unity 2018.4.7f1 Android player.** Download the Android support installer (`https://download.unity3d.com/download_unity/b9a993fd1334/TargetSupportInstaller/UnitySetup-Android-Support-for-Editor-2018.4.7f1.exe`, ~450 MB) and unpack it without installing:
   ```powershell
   7z x UnitySetup-Android-Support-for-Editor-2018.4.7f1.exe -owork\unity-android
   ```
   You should end up with `work\unity-android\$INSTDIR$_59_\Variations\mono\Release`.
2. **Android SDK** in `work\android-sdk`. Unzip the [command-line tools](https://developer.android.com/studio#command-line-tools-only) to `work\android-sdk\cmdline-tools\latest`, then:
   ```powershell
   work\android-sdk\cmdline-tools\latest\bin\sdkmanager.bat --sdk_root=work\android-sdk "platform-tools" "build-tools;34.0.0" "platforms;android-30" "cmake;3.22.1"
   ```
3. **Android NDK r27c.** Unzip [`android-ndk-r27c-windows.zip`](https://developer.android.com/ndk/downloads) so that `work\android-ndk-r27c\build\cmake\android.toolchain.cmake` exists.
4. **The upstream Linux re-host** (native CRI audio/HCA and QR shims). Nothing to fetch: the files are included in `src/native/third_party/maimai-linux` (see `THIRD_PARTY_NOTICES.md`).
5. **Shader tools.** `pwsh -File tools\build_shader_tools.ps1` builds `dxbc2spv.exe`, `spirv-cross.exe` and `glslangValidator.exe` into `work\tools` from pinned, hash-checked sources (vkd3d 1.12, SPIRV-Cross and glslang at Vulkan SDK 1.4.363.0 / 16.6.0) with a portable llvm-mingw compiler. Needs step 2's CMake and `uv`; downloads about 200 MB and takes a few minutes.

### 3. Convert the game data

```powershell
$pkg = (Resolve-Path "<path to your game>\Package").Path
$data = (Get-ChildItem $pkg -Directory -Filter *_Data).FullName      # the game's <Game>_Data folder
uv run -q --with UnityPy python tools\retarget_data.py $pkg work\apk-data\Data
uv run -q --with UnityPy --with lz4 python tools\inject_gles3_shaders.py work\apk-data\Data
uv run -q --with lz4 python tools\retarget_bundles.py "$data\StreamingAssets\A000\AssetBundleImages" work\bundles\A000\AssetBundleImages
```

- `retarget_data.py` copies the main data files and switches them from Windows to Android.
- `inject_gles3_shaders.py` adds OpenGL ES 3 versions of the shaders. It edits `work\apk-data\Data` in place and refuses to run twice; re-run `retarget_data.py` first if you need to redo it.
- `retarget_bundles.py` makes Android copies of the ~13,000 asset bundles (Unity refuses Windows bundles on Android). It skips bundles that are already up to date.

### 4. Build the managed side

```powershell
$managed = "$data\Managed"
dotnet build src\SDStub\System.Drawing.csproj -c Release
dotnet build src\AMDaemonFake\AMDaemonFake.csproj -c Release
dotnet build src\PortRuntime\PortRuntime.csproj -c Release "-p:GameManagedDir=$managed"
dotnet build tools\ILPatcher -c Release
Remove-Item work\patched-managed -Recurse -Force -ErrorAction SilentlyContinue
tools\ILPatcher\bin\Release\net10.0\ILPatcher.exe $managed work\patched-managed src\PortRuntime\bin\Release\net472\PortRuntime.dll
tools\ILPatcher\bin\Release\net10.0\ILPatcher.exe --verify work\patched-managed
```

`--verify` must end with `OK: ... patches verified`. If it doesn't, your game build differs from the one these patches target; stop there and open an issue with the output.

### 5. Build the native shims and the APK

```powershell
pwsh -File tools\build_native.ps1                                     # work\out\<abi>\lib*.so for all ABIs
pwsh -File tools\assemble_apk.ps1 -Package $pkg -Abi armeabi-v7a -Out work\apk\dxroid-armv7.apk
```

Use `-Abi x86` for the MuMu emulator. The first run creates a debug signing key in `work\apk\`. The APK contains your own game files: keep it to your own devices and don't share it.

#### IL2CPP ARM64 (optional, faster, no mods)

The Mono build is still the default. IL2CPP compiles the game to native ARM64 instead of running it on 32-bit Mono; a full play-through (boot → song → results) has been tested on the Tab S7. **MelonLoader and AquaMai are Mono-only and do not run in it.** The port's own touch input, audio and video are unaffected.

IL2CPP needs two extra tools under `work\`: the matching Unity editor (for the converter and AOT base library) and NDK r16b (Unity 2018.4's toolchain; the newer NDK used above will not work).

```powershell
New-Item -ItemType Directory -Force work\dl | Out-Null
curl.exe -L -o work\dl\UnitySetup64-2018.4.7f1.exe https://download.unity3d.com/download_unity/b9a993fd1334/Windows64EditorInstaller/UnitySetup64-2018.4.7f1.exe
curl.exe -L -o work\dl\android-ndk-r16b.zip https://dl.google.com/android/repository/android-ndk-r16b-windows-x86_64.zip
7z x work\dl\UnitySetup64-2018.4.7f1.exe -owork\unity-editor -y
tar -xf work\dl\android-ndk-r16b.zip -C work
pwsh -File tools\build_il2cpp.ps1 -Abi arm64-v8a
pwsh -File tools\assemble_apk.ps1 -Backend il2cpp -Abi arm64-v8a -Out work\apk\dxroid-arm64-il2cpp.apk
```

Check free space first: the two downloads are about 1.3 GB and the editor unpacked is about 2.2 GB. A full conversion and compile takes several minutes. In the game data folder, set `LoadMods=0` in `port.ini`.

### 6. Install the APK and add the game data

Install the APK by copying it to the device and opening it, or over USB:

```powershell
$adb = "work\android-sdk\platform-tools\adb.exe"
& $adb devices                                                        # note your serial
& $adb -s <serial> install -r work\apk\dxroid-armv7.apk
```

**Game data (easiest: microSD card or any folder you can copy to).** Build a ready-made data folder straight onto the card:

```powershell
pwsh -File tools\make_data_folder.ps1 -Package $pkg -Out G:\DXRoid             # G: = the card in your PC
```

This copies the game's ini file and `StreamingAssets` unchanged, except for the asset bundles, which it swaps for the converted Android copies from step 3. Unity won't load the original Windows bundles. With movies it's ~66 GB; add `-NoMovies` for ~11 GB (song backgrounds stay black). Re-running only copies what changed.

Then put the card in the device, open DXRoid, tap **Grant "All files access"** and allow it, go back, and tap the folder listed as `[found]`. The choice is remembered. A `DXRoid` folder at the root of the internal storage works the same way.

> [!WARNING]
> Don't put the data in `Android/data/<app id>`. Android empties that folder on every storage volume, the microSD card included, when the app is uninstalled, and also on the first install on a device. Data copied there before the app was installed gets wiped.

**Developer alternative (adb push, internal storage):** `pwsh -File tools\push_boot_data.ps1 -Package $pkg -Serial <serial>` pushes the ini file, the tables, the converted bundles and the sound banks to `Android/data/<app id>/files/game`, where `<app id>` is the `-AppId` default in `tools/assemble_apk.ps1`. By default it skips movies and all songs but one; `-Full` pushes everything.

The data folder (whichever you use) is where the ini file, `options/`, `<Game>_Data/StreamingAssets` and `Errorlog/` (crash reports) live.
### 7. Launch

On the start screen, tap **Settings** under a data folder or **Settings for this path** for a custom folder. **Save** updates only that folder's `mai2.ini` for the next launch. **Cancel** leaves it unchanged. Tap the folder to play.

- **Tracks in normal mode:** `0` uses the game default. Choose `1` to `6` to override it (`MaxTrack`). Other modes use their own rules.
- **Open all charts**, **AutoPlay (test mode)** and **Debug display** control `AllOpen`, `AutoPlay` and `DebugDisp` in `[Debug]`. Free Play is always on.

To open the launcher via ADB:

```powershell
& $adb -s <serial> shell am start -n <app id>/dxroid.LauncherActivity        # data-folder picker, then the game
& $adb -s <serial> logcat -v time -s Unity CriAudio CriVideo CriWare    # watch the boot
```

The first boot takes a couple of minutes on the emulator. Tap the rim zones for ring buttons 1-8.

**Screen layout.** Enable Android auto-rotate and turn the device after launching the game. Portrait keeps the upper display and its 1P Select shortcut. Landscape centers the playfield and puts profile, party, song and result information on either side. The blue triangle sends 1P Select and the pink triangle sends 2P Select in either orientation. Only the 1P playfield is displayed. Startup, test and error screens keep the full monitor. The launcher stays in portrait.

Contributors: see the [landscape sub-screen guide](docs/landscape-subscreen.md) for panel logic, aspect ratios, touch mapping and testing.

**Floating menu.** A round button stays above the game. Drag it anywhere (it snaps to the nearest side); tap it to open the menu:

- **Cabinet buttons:** TEST, SERVICE and SELECT, held while your finger is down. TEST opens the operator test menu.
- **Overlays:** a performance graph (frame times with 60/30 fps lines, FPS, RAM and CPU of the app), a live map of the 34 touch sensors the game sees, and a log viewer (this app's logcat, with an errors-only filter).
- **Touch:** switch between event touch (every touch sample, with a finger size) and the old once-per-frame reading, and a finger size slider, both live. They start from `TouchEvents` / `TouchRadius` in `port.ini` each launch. With the touch map on, each finger is drawn as a circle the size the game uses.
- **Performance graph extras:** device temperature (and Android's throttling level, when it reports one) and touch samples per game frame.
- **Graphics:** tap to cycle the frame rate cap (60 default, 120, 30, or the display's vsync rate), MSAA (4x as the game ships, 2x, off) and render resolution (100/75/50 %). These apply live and are remembered. The render thread (default / multi / single) applies after Restart.
- **App:** restart the game (long press), keep the screen on (default on), save the full log to `<data folder>/logs/`, and quit (long press).

### Optional: online play (ALL.Net private server)

Fill in **Server address**, **Access code** and (optionally) **Keychip** on the start screen (above the folder list). For a public server such as AquaNet, use the DNS and keychip `id=` from its setup page. They're saved to `network.ini` in the data folder; leave the server empty to play offline. You can also edit the file by hand:

```ini
Server=192.168.1.90          ; ALL.Net host (host, host:port or URL); no file = offline, as before
AccessCode=01234567890123456789 ; 20-digit card number the Aime reader logs in with
;Keychip=A69E-01A88888888    ; optional, defaults to this
```

At boot the port does the ALL.Net PowerOn login and passes the title-server URL to the game, so the network checks go GOOD and game data, events and saves go through the server. Tested against a self-hosted [AquaDX](https://github.com/MewoLab/AquaDX). On the entry screen, tap the **Aime reader** between the two Select buttons in portrait or on the left panel in landscape. The server looks up your card in AimeDB and registers it on first use.

### Optional: tweaks and mods

- **`port.ini`** in the game root tunes the port: `InputTrace=1` (input logging), `MirrorRingButtons` (default `1`), `SelectViewportY` (default `0.77`), `StopgapLayout` (default `1`), `LoadMods` (default `1`), `TouchEvents` (default `1`: every Android touch sample is checked, not just one per frame; `0` goes back to the old per-frame reading), `TouchRadius` (default `0.02`: finger size as a fraction of the touch panel's width; `0` = a single point).
- **Mods (MelonLoader + AquaMai)**: if your PC install has them, `pwsh -File tools\deploy_mod_stack.ps1 -PackageDir $pkg -Serial <serial>` stages, patches and pushes them with the Android-safe `tools\AquaMai.device.toml`. `-Mode Clean` removes them again.

## Layout

| Path | What |
|---|---|
| `src/AMDaemonFake` | managed replacement for `AMDaemon.NET.dll` (generated stubs + hand-written partials) |
| `src/PortRuntime` | path redirect, config and input hooks called by the IL patches |
| `src/native` | cake / user32 / PreLoad shims, the overlay bridge `libdxroid.so`, and Oniimai's `input_state.h` (with tests) |
| `src/launcher` | data-folder picker and the game activity with the floating menu (`dxroid.*` Java) |
| `tools/ILPatcher` | static Mono.Cecil patches (see its README) |
| `tools/ApiSkeletonGen` | AMDaemon stub generator and API verifier |
| `tools/*.py` | data, bundle and shader retargeting |
| `docs/` | P/Invoke diff and shader spike notes |
| `tests/` | PortRuntime host tests (input latch, tracker, config) |

Don't commit anything from `work/` (it holds derived game data), game DLLs, keychips, or APKs.

### Architecture in one page

The game's own code is never decompiled or recompiled. Instead, a stock Unity Android player runs the original managed DLLs after a **static IL rewrite**, and everything Windows- or cabinet-specific is answered by shims.

```mermaid
flowchart TB
    subgraph build["Build time (PC, repo tools)"]
        dump["Your game dump (read-only)"]
        dump -->|"retarget_data + inject_gles3_shaders<br/>+ retarget_bundles"| data["Android game data<br/>→ device storage / microSD"]
        dump -->|"ILPatcher (Mono.Cecil)<br/>verify before use"| dlls["Patched game DLLs<br/>with hooks into PortRuntime"]
    end

    subgraph run["Inside the APK, at runtime"]
        unity["Stock Unity 2018.4.7f1 player<br/>Mono x86/ARMv7 · IL2CPP ARM64"]
        game["Original game DLLs (patched in place)"]
        fake["AMDaemonFake<br/>cabinet-daemon stubs"]
        portrt["PortRuntime (C#)<br/>config · layout · touch mapping · graphics"]
        shims["Upstream CRI shims<br/>audio → AAudio · video → MediaCodec"]
        bridge["libdxroid.so<br/>button / touch / graphics state (C11 atomics)"]
        java["Java launcher dxroid.*<br/>data picker · overlay menu · touch feed"]
    end

    dlls --> unity
    unity --> game
    game <-->|"thinks a cabinet daemon answers"| fake
    game -->|"injected hooks:<br/>PortInput.Update · GetKey"| portrt
    portrt <-->|"P/Invoke"| bridge
    java <-->|"JNI dxroid.Bridge"| bridge
    unity <-->|"CRI dlopen → port_dlsym redirect"| shims
    java -->|"render-thread cmdline flag"| unity
    ini["port.ini (data folder)"] --> portrt
    prefs["SharedPreferences → packed int<br/>fps · MSAA · resolution"] -->|"via the bridge"| portrt
    data -->|"game root"| ini
```

**Touch, end to end** — the path every finger takes:

```mermaid
flowchart LR
    ev["Android MotionEvent<br/>every sample, batched history included"] -->|"JNI dxroid.Bridge"| hit["libdxroid hit test<br/>point-in-polygon + finger radius<br/>over 34 sensor polygons"]
    hit --> bits["atomic sensor bits<br/>+ every sensor crossed since last frame"]
    bits -->|"P/Invoke TakeTouch"| pi["PortInput → TpNow sensors<br/>rim zones mirror ring buttons 1–8<br/>top of screen = Select"]
    pi --> game["InputManager.UpdateTouchPanel"]
    menu["Finger size slider<br/>(floating menu, live)"] -.-> hit
```

Layer by layer:

1. **Stock player + your data.** The APK wraps an unmodified Unity 2018.4.7f1 Android player. The game data is your own dump, converted for Android once by `tools/retarget_data.py` (player settings), `tools/inject_gles3_shaders.py` (DXBC → GLSL ES) and `tools/retarget_bundles.py` (~13k asset bundles).
2. **IL rewrite.** `tools/ILPatcher` patches the game DLLs with Mono.Cecil: paths point at the device data folder instead of Windows paths, the cabinet's maintenance/opening-hours timers are neutralised, the entry-screen hurry-up bug is fixed, and calls into the port are injected: `PortInput.Update()` before the game's touch read and `PortInput.GetKey()` replacing the stub button reader. `--verify` re-reads every patched body.
3. **PortRuntime (C#).** `src/PortRuntime` is called by those injected hooks: config (`port.ini`), sensor layout (camera/`MeshButton` re-bake), touch → 34-sensor / ring-button mapping, the optional mod boot, and `PortOverlay` (P/Invoke into the native bridge) for the performance HUD and graphics settings.
4. **Native (C).** The upstream Linux re-host's CRI shims decode audio and video unchanged: their `dlopen("libpulse")`/`dlopen("libvpx")` are redirected by `src/native/shims/port_redirect.c` to an AAudio sink and a MediaCodec VP9 decoder. `libdxroid.so` (`dxroid_bridge.c`) is the port's own bridge: button/touch/graphics state in C11 atomics, shared by JNI from Java and P/Invoke from C#.
5. **Java launcher.** `src/launcher` (`dxroid.*`) picks and remembers the data folder, feeds every `MotionEvent` into the native bridge, adds the render-thread command-line flag, and draws the floating overlay menu (cabinet buttons, HUDs, touch map, log viewer, graphics settings) over the Unity view.

Settings flow: `port.ini` configures the game-side runtime; the launcher's SharedPreferences configure the overlay, and graphics settings cross into the game as one packed int through the bridge. `src/AMDaemonFake` (generated stubs + hand-written partials) makes the game believe a cabinet daemon is answering, so coin/Network/auth calls return a playable state.

How to contribute (build checks, PR flow, legal rules): `CONTRIBUTING.md`.
