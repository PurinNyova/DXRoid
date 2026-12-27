# DXRoid Android architecture

DXRoid runs the SDEZ 1.65 JAP managed game code on Unity 2018.4.7f1 for Android. A Windows build prepares the player's data, patches the managed assemblies and packages Android replacements for cabinet services. The launcher points the player at a separate data folder on the device.

For installation and build commands, see the [build kit instructions](../README.md#build-kit-releases). For patch validation and contribution rules, see [CONTRIBUTING](../CONTRIBUTING.md). Keep the source game folder read-only. Build from your own copy and keep game files, APKs, credentials and device logs private.

## Build pipeline

[build_all.ps1](../tools/build_all.ps1) coordinates the following stages:

1. **Prepare Unity data.** [retarget_data.py](../tools/retarget_data.py) stages the main data for Android. [inject_gles3_shaders.py](../tools/inject_gles3_shaders.py) converts DXBC through SPIR-V to GLSL ES 300. It edits staged data in place, so rerun the retargeting step before repeating shader injection. [retarget_bundles.py](../tools/retarget_bundles.py) processes image bundles separately.
2. **Build the compatibility libraries.** `PortRuntime` provides paths, input, UI and loading hooks. `AMDaemonFake` provides the managed cabinet API. [SDStub](../src/SDStub/) supplies the `System.Drawing.Color` functionality used by the mod logger without requiring GDI+ on Android.
3. **Patch and verify.** [ILPatcher](../tools/ILPatcher/README.md) writes modified assemblies to `work/patched-managed`. It redirects paths, preserves `mai2.ini` across initialization, installs runtime hooks and disables cabinet opening-hour and maintenance timers. `--verify` checks the expected patch sites before packaging. Stop on a mismatch: these patches depend on the target game's assembly layout.
4. **Build native libraries and package.** [build_native.ps1](../tools/build_native.ps1) builds the Android shims. [assemble_apk.ps1](../tools/assemble_apk.ps1) combines them with the selected Unity player, managed or compiled game code, Java launcher and locally generated cabinet artwork. The resulting APK contains game content and stays private.

### Runtime targets

| Target | Execution model | Compatibility |
| --- | --- | --- |
| ARM64 (`arm64-v8a`) | IL2CPP, ahead-of-time compilation | Preferred on the Galaxy Tab S7. Dynamic Mono mods are unavailable. |
| ARMv7 (`armeabi-v7a`) | Mono | Supports the experimental managed mod loader. Gameplay was slower on the Tab S7. |
| x86 | Mono | Used for emulator testing. Driver and codec behavior can differ from physical devices. |

[build_il2cpp.ps1](../tools/build_il2cpp.ps1) needs the matching Unity editor for the converter and `unityaot` base class libraries. Android player support alone supplies only part of the toolchain. The script stages the patched assemblies with the IL2CPP engine modules and uses NDK r16b for this Unity version. The standalone shims use a separate, newer NDK.

- `--dotnetprofile=net45` avoids a `DelegateMethodsWriter` failure in the default 3.5 profile. `--libil2cpp-static` links the runtime and generated code together so the linker can resolve the IL2CPP section boundaries. Let the script manage object files; mixing cached generations can break the link.
- [patch_serialport.cs](../tools/patch_serialport.cs) adapts the staged AOT `System.dll` to report no serial hardware. Otherwise `IO.NewTouchPanel.Start()` encounters `NotSupportedException`. Mono uses its own serial implementation.
- [Defaults.cs](../src/AMDaemonFake/Defaults.cs) explicitly references the `EmptyLazy<T>` specializations the fake constructs through reflection. New `LazyCollection<T>` return types need matching AOT hints.
- The original Unity native libraries use 4 KiB page alignment. Verify compatibility separately on devices requiring larger pages.

## Launch, storage and loading

[LauncherActivity](../src/launcher/dxroid/LauncherActivity.java) requests storage access, lists candidate data folders and saves the chosen path in the app's private `files/data_root.txt`. [PortPaths](../src/PortRuntime/PortPaths.cs) consults that file first. A shared `DXRoid` directory survives an uninstall; Android can remove app-specific directories. On a fresh install, leaving all network fields blank preserves an existing folder's `network.ini`.

The data folder holds `mai2.ini`, optional `port.ini` and `network.ini`, and `Sinmai_Data/StreamingAssets`. `Target=0` selects local operation and `DummyTouchPanel=1` enables the input path used by the port. Free Play stays enabled.

Android paths are case-sensitive. [PortFs](../src/PortRuntime/PortFs.cs) handles case-insensitive searches for game data, including `partner.xml` versus `Partner.xml` and `Challenge` versus `challenge`. A failed lookup can surface much later as missing partner data at results. [PortCache](../src/PortRuntime/PortCache.cs) caches directory searches, XML and chart lookups. Clear the app's **cache** after changing files deep within an existing data folder.

## Cabinet services and online play

[AMDaemonFake](../src/AMDaemonFake/README.md) combines generated defaults with hand-written partial classes. `NetworkTestInfo.IsCompleted` permits startup to proceed and `LanInstall.IsServer` avoids a delivery-server search. `Backup.GetRecordStatus` reports broken data so the game initializes default operator records at boot. These local records are separate from server-side profile saves.

When adding behavior, implement a partial class, list the member in `overrides.txt`, regenerate and rebuild the assembly, then run the API verification documented in the linked guide. Check that every game reference resolves and that verification reports zero differences.

### Card login sequence

1. The launcher manages the server, access code and optional keychip in `network.ini`. An empty server selects offline play. Keep those values out of logs and reports shared with others.
2. [AllnetAuth](../src/AMDaemonFake/AllnetAuth.cs) starts a PowerOn request on a worker thread. The first status read waits up to three seconds because the boot screen samples `IsGood` once. Later attempts retry at 30-second intervals. The response supplies the title-server URI and location information.
3. The network patches use the server-provided URI directly. The compatibility client does not enforce the original certificate pinning or application-layer encryption. Use only a trusted server and network. [Version.cs](../src/AMDaemonFake/Version.cs) reports the game version used for profile compatibility checks; this is independent of the APK version.
4. [Aime.cs](../src/AMDaemonFake/Aime.cs) exposes a single virtual reader when authentication succeeds. Tapping the on-screen reader during a scan latches one request through `dxroid_tap_card`. A background lookup resolves the configured card through AimeDB and may register it on first use. No NFC hardware is required.

## Input and display

The patcher calls [PortInput.Update](../src/PortRuntime/PortInput.cs) before `InputManager.UpdateTouchPanel` and routes `DebugInput.GetKey` to the substitute-button map. `Sample` runs at most once per Unity frame, even when a key query arrives first.

- **Sensors:** [GameActivity](../src/launcher/dxroid/GameActivity.java) forwards Android pointer samples and their history to the [native bridge](../src/native/shims/dxroid_bridge.c). Event touch tests them against the projected sensor polygons. Unity's per-frame `MouseTouchPanel.IsInside` path remains available as a fallback.
- **Fast re-taps:** the game judges off→on edges once per frame. The bridge turns a release and new contact within one frame into an off frame followed by an on frame. `PortInput.Chatter` bypasses the game's one-frame-gap filters in event mode; the bridge still filters gaps that have no new contact.
- **Short taps:** [PortInputState](../src/PortRuntime/PortInputState.cs) contains the finger tracker, button latch and Select pulse logic. `SubmitExternal` accepts external input. `MirrorRingButtons=1` maps A1–A8 to ring buttons 1–8. `SelectHoldFrames=4` gives quick Select taps a minimum duration.
- **Entry controls:** A4 confirms or chooses guest play, A5 cancels, A2 selects Freedom and A7 maps to access-code entry when available. The original entry timer accelerated on unrelated ring presses. The patcher disables those two timer shortcuts so mirrored touches cannot exhaust the countdown.
- **Layout:** Portrait preserves the upper display and its Select shortcut (`SelectViewportY=0.77`). Landscape centers the lower square and draws live side panels. Both layouts provide separate 1P and 2P Select buttons. Camera or viewport changes require recalculating sensor polygons. See the [cabinet layout guide](landscape-subscreen.md) for coordinates and rotation tests.

Settings are read by [PortConfig](../src/PortRuntime/PortConfig.cs). Use `InputTrace=1` temporarily to inspect sensor masks, camera layout and entry state. Return it to `0` before collecting performance measurements.

## Audio and video

The audio mixer decodes HCA/ADX data from ACB/AWB assets. [pulse_aaudio.c](../src/native/shims/pulse_aaudio.c) implements the mixer's `pa_simple_*` interface with AAudio at 48 kHz, signed 16-bit stereo. A callback consumes a two-block ring and fills short reads with silence. The mixer handles waits and stream reconnection. Routes that reject low-latency callbacks or need more than 512 frames per callback use the blocking sink. Check the `CriAudio` log for the selected path. Both ARM builds have exhibited audible latency.

The video player reads the original USM files. [port_redirect.c](../src/native/shims/port_redirect.c) routes VP9 decoding to [vpx_mediacodec.c](../src/native/shims/vpx_mediacodec.c), which converts Android MediaCodec output to I420. The shim retries without optional low-latency settings on decoders that reject them. Check color format, crop, stride and audio/video synchronization on the target hardware.

## Experimental Mono mods

[PortMods](../src/PortRuntime/PortMods.cs) initializes the managed MelonLoader environment on the first frame, sets up logging, scans `Mods/` and raises the initialization events. It skips the desktop native bootstrap. Missing loader files leave the normal game path available. Use `LoadMods=0` for IL2CPP.

To isolate registration failures on Mono, use [deploy_mod_stack.ps1](../tools/deploy_mod_stack.ps1) with explicit `-PackageDir`, `-Serial` and `-DeviceRoot` values. Start with `-Mode TestMod` to check the loader independently of AquaMai. Look for `[PortTestMod] OnInitializeMelon ok` and `[PortMods] mod boot finished`. Then try `-Mode AquaMai` with the [minimal configuration](../tools/AquaMai.device.toml). `-Breadcrumbs` adds registration markers to `MelonLoader/Latest.log`. The deployment script changes files on the selected device; back up existing mods first.

The staged loader patches address desktop-only console writes, process inspection and filesystem watchers. A logged assembly hash only confirms that the loader reached the assembly; check the initialization markers before concluding that a mod registered. AquaMai's optional `TouchToButtonInput` adds menu button hits and a long center touch for Select. DXRoid's own rim mirroring also operates during gameplay. Test these paths separately when diagnosing duplicate input.

## Diagnostics

Run the [contributor checks](../CONTRIBUTING.md#the-checks-your-pr-must-pass) after changing the runtime. Capture logcat from the start of a session because the buffer can roll over during loading:

```powershell
$serial = 'your-device-serial'
& .\work\android-sdk\platform-tools\adb.exe -s $serial logcat -v threadtime -s Unity CriAudio CriVideo CriWare
```

If the game exits, locate the first exception. A null reference in `OnApplicationQuit` can be a secondary failure. For slow boots, use the [load-time probes](../tools/loadtime/README.md) to distinguish data loading, bundle loading and screen transitions.
