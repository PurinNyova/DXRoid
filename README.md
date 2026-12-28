# DXRoid

> [!WARNING]
> **Heads up: this project uses AI tools during development.** If that bothers you, this isn't the repo for you.

> [!CAUTION]
> **Disclaimer.** Unofficial, non-commercial interoperability project. Not affiliated with, endorsed by, or sponsored by the game's developer or publisher. All trademarks and game content belong to their respective owners. There are **no** game files, binaries, keys or assets here, and nobody's going to hand them to you either. You need your own legally obtained copy, and it's on you to follow whatever laws and licence terms apply. Software is provided "as is", no warranty (see `LICENSE`). If you're a rights holder with concerns, open an issue and we'll review and take things down if needed.

DXRoid builds a private Android app from **your own copy** of a Unity arcade game. It uses the Unity 2018.4.7f1 Android player. [Start with the build kit](#build-kit-releases) to create the APK and its separate data folder on Windows. See [third-party notices](THIRD_PARTY_NOTICES.md) for upstream licenses.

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

You need a Windows 10/11 PC, your own **1.65 JAP** `Package` folder and an Android 8.0+ device with OpenGL ES 3.0. Keep the game folder read-only. You'll build two things: an **APK** to install and a **DXRoid data folder** to copy to Android. Keep both private.

Allow about **14 GB on the PC** for ARM64 or **10 GB** for Mono, plus **66 GB** for game data (**11 GB** without movies). If you write directly to a microSD card, the extra space for game data is needed on that card. The optional Windows restore files add about 1.5 GB, or 4.5 GB on a microSD card with 128 KB clusters.

| Target | Device | APK in `work\apk\` |
|---|---|---|
| `arm64` (IL2CPP) | Most modern 64-bit phones and tablets. Recommended for performance. No Mono mods. | `dxroid-arm64.apk` |
| `armv7` (Mono) | Devices that support 32-bit ARM apps. Experimental mod support. | `dxroid-armv7.apk` |
| `x86` (Mono) | Emulators that support 32-bit x86 apps. | `dxroid-x86.apk` |

**Upgrading?** Before building in a fresh kit, copy your previous `work\apk\debug.keystore` to the same location in the new kit. Android requires the same signing key for an in-place update. Keep the key private.

### Option A: DXRoid Setup (recommended)

1. Download **`dxroid-setup.exe`** from [Releases](https://github.com/PurinNyova/DXRoid/releases/latest). You can run it directly from Downloads. Standalone Setup includes the build scripts and source and uses `%LOCALAPPDATA%\DXRoid` as its workspace. It requires Microsoft Edge WebView2. Older releases through v0.5.1 still require their matching source ZIP.
2. Run Setup. Select the game's **`Package` folder** containing `mai2.ini` and the `*_Data` directory. Choose your target from the table above.
3. **Use ASTC 4×4 textures** is on by default. Turn it off if any target lacks ASTC LDR support or you're unsure. ASTC can reduce GPU memory use but adds build time and may introduce compression artifacts.
4. For a first install, leave **Create a data folder** checked. Choose a destination such as `G:\DXRoid` on a microSD card or `C:\AndroidData\DXRoid` on the PC. **Skip movies** saves space but leaves song backgrounds black. **Include Windows restore files** is on by default; see [Restore the Windows game](#restore-the-windows-game). If you already have compatible Android data, uncheck **Create a data folder**. Regenerating it overwrites `mai2.ini`; back up your settings first.
5. Press **Go**. Setup downloads missing tools into `%LOCALAPPDATA%\DXRoid\work` and reuses them on later runs. Click **Open APK folder** to find the APKs and `debug.keystore`. If upgrading from a ZIP or clone, copy your old key here **before pressing Go**. Skip to [Install and launch](#install-and-launch).

### Option B: PowerShell

Extract the release source ZIP and open PowerShell in the folder containing `tools\`. This example builds **ARM64 only**. Replace the example paths and run each block in the same window. Stop if a command reports an error.

```powershell
$pkg = (Resolve-Path -LiteralPath 'C:\Games\MyGame\Package').Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\fetch_toolchain.ps1 -Il2cpp
```

`-Il2cpp` downloads the Unity editor and NDK r16b required for ARM64. Omit it only for Mono-only builds. Add `-Check` to list missing tools without downloading them.

```powershell
$pwsh = if (Test-Path .\work\pwsh\pwsh.exe) { '.\work\pwsh\pwsh.exe' } else { 'pwsh.exe' }
& $pwsh -NoProfile -ExecutionPolicy Bypass -File .\tools\build_all.ps1 -Package $pkg -Targets arm64
```

Change `arm64` to the desired target or quote a list such as `'arm64,armv7'`. Omitting `-Targets` builds all three. Add `-Astc` for compatible devices. The build must report `patches verified` before packaging.

For a first install, change the output path below to a writable folder outside `Package`. Add `-NoMovies` to skip movies or `-NoWindowsFiles` to leave out the [Windows restore files](#restore-the-windows-game). Skip this command if you already have compatible data. **Rebuilding the folder overwrites its `mai2.ini`.**

```powershell
& $pwsh -NoProfile -ExecutionPolicy Bypass -File .\tools\make_data_folder.ps1 -Package $pkg -Out 'G:\DXRoid'
```

## Install and launch

1. **Install the matching APK** from `work\apk\` by copying it to Android and opening it. Android may ask you to allow installs from your file manager.
2. **Put `DXRoid` at the root of internal storage or the microSD card.** If Setup wrote directly to the card, insert it into the device. Otherwise copy the entire generated folder. Check that `DXRoid/mai2.ini` and `DXRoid/*_Data` are present without an extra nested `DXRoid` folder.
3. **Open DXRoid.** If prompted, tap **Grant All files access**, enable the permission in Android settings and return to the launcher.
4. Find the row marked **Game data found!**. If needed, enter the folder path under **Or type a path**. Open **Settings** to change track count or other options before playing. For card login, configure [online play](#optional-online-play-allnet-private-server) first.
5. Tap **PLAY** or **Let's play!**. The first launch can take several minutes while the cache is created. The app remembers the folder. Enable Android auto-rotate to switch layouts once the game starts. See [Game settings and controls](#game-settings-and-controls).

> [!WARNING]
> Keep persistent data outside `Android/data/`. Android may clear app-specific folders when installing or uninstalling the app. Back up private data before uninstalling.

## Restore the Windows game

By default the data folder includes `windows\`: exact copies of the original files that Android converts or doesn't use, without logs and crash dumps. DXRoid ignores this folder.

To rebuild the PC game, connect the card or copy the whole `DXRoid` folder to a PC, run `windows\restore.bat` and enter a **new** folder on the PC with enough free space. It only reads the `DXRoid` folder. Folders made with **Skip movies** restore without song videos. Drivers and anything else outside the original `Package` folder are not included.

> [!WARNING]
> `windows\` contains your game's programs and PC configs, including any keychip or server settings. Android apps with storage access can read them. Don't share the folder. Untick the option if you don't want them on the device.

## Install with an agent

If you prefer a coding agent, open it in the extracted source folder and fill in the paths and target below:

```text
Follow README.md, Option B: PowerShell. Build the selected APK and data folder.
- My game's Package folder is: <path to Package>. Treat it as READ-ONLY: never write to it, never run
  anything inside it, and never copy the whole StreamingAssets folder (it is tens of GB).
- Put every download, tool and build output under work/ or upstream/ in this repo (both are gitignored).
- Target: <arm64, armv7 or x86>. Include -Il2cpp when fetching tools for arm64.
- Check free disk space before big downloads or copies. Ask me before installing anything system-wide.
- Never commit game files, game DLLs, keys or APKs.
- Stop and tell me exactly what failed if a step errors. Don't work around a verify step.
- For the game data, use tools/make_data_folder.ps1 to build a DXRoid folder at <card or folder path>.
- Stop before installing. Tell me where the APK and data folder are and how to install them.
```

## Manual setup

These are the individual build stages for contributors. If you already built the APK, go to [Install and launch](#install-and-launch). Run the following commands from the repository root in the same PowerShell 7 session. If you fetched the portable tools, run `. .\tools\local_tools.ps1` first and skip step 2. To build the GUI itself, run `cargo build --release --locked` in `tools\dxroid-setup` from a Git checkout with Git, Rust and the MSVC build tools installed. Only tracked build inputs are bundled.

### 1. What you need

| Item | Notes |
|---|---|
| Windows 10/11 PC | the tooling is PowerShell + Windows binaries |
| Your own game install | the `Package` folder (with `<Game>_Data`, `MonoBleedingEdge`, the ini file) |
| Free disk space | About 10 GB for Mono or 14 GB with ARM64, plus the data folder |
| [.NET SDK 10](https://dotnet.microsoft.com/download) | builds PortRuntime, the AMDaemon fake and ILPatcher |
| [uv](https://docs.astral.sh/uv/) | runs the Python tools; no system Python needed |
| [CMake](https://cmake.org/download/) 3.18+ and [7-Zip](https://www.7-zip.org/) (`7z` on `PATH`) | native build and APK packing |
| A JDK 17+ | used by `sdkmanager`, `d8` and `apksigner` |
| Android device | Android 8.0+ (API 26), OpenGL ES 3.0. Enable debugging only if using ADB. |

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

`--verify` must end with `OK: ... patches verified`. If verification fails, stop and confirm the game revision. Remove any private details before including error messages in an issue.

### 5. Build the native shims and the APK

```powershell
pwsh -File tools\build_native.ps1
```

This builds the shims for all three targets. Choose **one** packaging path below. The first build creates a private signing key in `work\apk\`. Back it up for future upgrades.

#### Mono (ARMv7 or x86)

```powershell
$abi = 'armeabi-v7a'  # Change to 'x86' for a 32-bit x86 emulator.
$target = if ($abi -eq 'x86') { 'x86' } else { 'armv7' }
pwsh -File tools\assemble_apk.ps1 -Package $pkg -Backend mono -Abi $abi -Out "work\apk\dxroid-$target.apk"
```

#### IL2CPP (ARM64)

IL2CPP compiles the patched assemblies to native ARM64 code. **MelonLoader and AquaMai require Mono.** DXRoid's built-in touch, audio and video support works on both runtimes.

If you already ran `fetch_toolchain.ps1 -Il2cpp`, skip the download block. Otherwise download the matching Unity editor and NDK r16b below. Keep NDK r27c for the native shims.

```powershell
New-Item -ItemType Directory -Force work\dl | Out-Null
curl.exe -L -o work\dl\UnitySetup64-2018.4.7f1.exe https://download.unity3d.com/download_unity/b9a993fd1334/Windows64EditorInstaller/UnitySetup64-2018.4.7f1.exe
curl.exe -L -o work\dl\android-ndk-r16b.zip https://dl.google.com/android/repository/android-ndk-r16b-windows-x86_64.zip
7z x work\dl\UnitySetup64-2018.4.7f1.exe -owork\unity-editor -y
tar -xf work\dl\android-ndk-r16b.zip -C work
```

Build and package ARM64:

```powershell
pwsh -File tools\build_il2cpp.ps1 -Package $pkg -Abi arm64-v8a
pwsh -File tools\assemble_apk.ps1 -Package $pkg -Backend il2cpp -Abi arm64-v8a -Out work\apk\dxroid-arm64.apk
```

The first compile can take several minutes. If your data folder contains mods, set `LoadMods=0` in `port.ini` for ARM64.

### 6. Prepare the device

For a first install, choose a destination outside the game folder and create the Android data folder. This uses the converted bundles from step 3. Skip this step if you're reusing a compatible folder.

```powershell
pwsh -File tools\make_data_folder.ps1 -Package $pkg -Out 'G:\DXRoid'
```

Follow [Install and launch](#install-and-launch). To install via ADB instead of opening the APK on Android, enable debugging, authorize the PC and run:

```powershell
$adb = '.\work\android-sdk\platform-tools\adb.exe'
& $adb devices
$serial = 'your-device-serial'  # Replace with the serial listed above.
$target = 'arm64'              # Use the target you built: arm64, armv7 or x86.
& $adb -s $serial install -r "work\apk\dxroid-$target.apk"
& $adb -s $serial shell am start -n com.purindev.dxroid/dxroid.LauncherActivity
& $adb -s $serial logcat -v time -s Unity CriAudio CriVideo CriWare
```

The final command streams logs until you press Ctrl+C. For a temporary boot test after installation, `pwsh -File tools\push_boot_data.ps1 -Package $pkg -Serial $serial` stages a reduced data set under the app's private external folder. Uninstalling the app removes it. Use the shared folder for normal play.

## Game settings and controls

On the start screen, tap **Settings** under a data folder or **Settings for this path** for a custom folder. **Save** updates only that folder's `mai2.ini` for the next launch. **Cancel** leaves it unchanged. Tap the folder to play.

- **Tracks in normal mode:** `0` uses the game default. Choose `1` to `6` to override it (`MaxTrack`). Other modes use their own rules.
- **Open all charts**, **AutoPlay (test mode)** and **Debug display** control `AllOpen`, `AutoPlay` and `DebugDisp` in `[Debug]`. Free Play is always on.

Tap the eight rim zones for ring buttons 1–8.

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

For a new offline data folder, leave **Online play** blank. To use a trusted server, enter its host or URL in **Server**, your 20-digit **Access code**, and a **Keychip** if required by the server. Use the values from your server's setup page. The launcher saves these fields in the selected folder's `network.ini` when you tap **PLAY**. Keep that file private.

On the first launch after a fresh install, leaving all three fields blank preserves any existing `network.ini`. On later launches, check the fields before switching data folders: the form initially shows the last folder's settings. Clear **Server** to return to offline play.

Example `network.ini` with placeholder values:

```ini
Server=192.168.1.90
AccessCode=01234567890123456789
```

At the entry screen, tap the **Aime reader** between the two Select buttons in portrait or on the left panel in landscape. The server looks up your card and may register it on first use. This flow has been tested with a self-hosted [AquaDX](https://github.com/MewoLab/AquaDX) server.

### Optional: tweaks and mods

- **`port.ini`** in the game root tunes the port: `InputTrace=1` (input logging), `MirrorRingButtons` (default `1`), `SelectViewportY` (default `0.77`), `StopgapLayout` (default `1`), `LoadMods` (default `1`), `TouchEvents` (default `1`: every Android touch sample is checked, not just one per frame; `0` goes back to the old per-frame reading), `TouchRadius` (default `0.02`: finger size as a fraction of the touch panel's width; `0` = a single point).
- **Mods (Mono only):** see [experimental Mono mods](docs/android-architecture.md#experimental-mono-mods) for deployment options. Specify the actual Android data folder with `-DeviceRoot` and back up existing mods before making changes.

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
| `docs/` | Android architecture, cabinet layout, performance measurements, native API and shader notes |
| `tests/` | PortRuntime host tests (input latch, tracker, config) |

Don't commit anything from `work/` (it holds derived game data), game DLLs, keychips, or APKs.

### Architecture in one page

The build patches staged copies of the managed assemblies. Mono runs those assemblies directly. IL2CPP compiles them to native ARM64 code. Android shims provide the Windows and cabinet services the game expects.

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
