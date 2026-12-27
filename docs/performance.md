# Android performance and profiling

The largest measured startup gains on the Galaxy Tab S7 came from caching microSD directory searches and loading image bundles in the background. Both have costs: the cache needs storage and a slower first launch, and background loading can increase frame times during startup.

These measurements describe successive builds on one device. The early tests report medians across repeated launches; the later comparisons use one instrumented run per build. Use each table's own baseline. The [playability tracker](../README.md#playability-tracker) covers gameplay observations separately.

## Measuring startup

Use the [load-time tools](../tools/loadtime/README.md) after a normal ARM64 build. Record a cache rebuild and several warm launches separately. Force-stopping the app leaves its disk cache intact. Rebuild normally after profiling to remove the instrumentation.

- **Data ready** means `DataManager.IsLoaded()` has completed. The title screen may still be loading.
- **Attract screen added** and **started** are distinct lifecycle events. Neither measures the first successful user input.
- **All bundles loaded** measures background work that can continue after the attract screen appears.
- **Frame-time p95** is the 95th percentile for the stated phase. A shorter phase can still have more visible stalls.

## Startup results

### Loader concurrency and rendering

On a Galaxy Tab S7 running Android 13 with ARM64 IL2CPP and microSD data, [PR #20](https://github.com/PurinNyova/DXRoid/pull/20) reduced median time from launching `GameActivity` to data ready by **44.05 seconds (20.0%)**.

| Build | Launch-to-data-ready times | Median | Median data loading |
|---|---|---:|---:|
| Original | 219.93 s, 226.64 s, 220.34 s | 220.34 s | 141.93 s |
| PR #20, instrumented | 183.16 s, 176.29 s, 170.69 s | 176.29 s | 107.39 s |

Each run used the same data, mods off, 120 FPS, 2× MSAA and 75% resolution. The app was force-stopped between launches. Filesystem caches were left intact. All three optimized runs completed without a data manager error and matched baseline counts and ordered path hashes across 63 searches (17,624 paths). Median peak RSS rose from about 1,108 to 1,124 MiB. Results cover one tablet and one storage setup.

- [PortFs](../src/PortRuntime/PortFs.cs) filters XML candidates before case-insensitive matching. The filter showed no clear speedup on its own. Each of the 48 recursive roots was scanned once per load.
- [PortLoad](../src/PortRuntime/PortLoad.cs) limits active loaders to four while the game retains its 16 threads. The [overlay](../src/PortRuntime/PortOverlay.cs) caps rendering at 30 FPS during data loading. All three runs returned to 120 FPS afterward.
- In this build, [PortBoot](../src/PortRuntime/PortBoot.cs) temporarily raised Unity's background loading priority. Bundle loading took 42.86 and 43.27 seconds in the two runs with timing markers, versus a 52.07-second baseline median. Both restored the previous priority. The loading animation was less smooth. Later builds changed bundle scheduling again.

### SD card data cache

Every file system call the app makes on the SD card goes through Android's MediaProvider FUSE daemon. In-app probes on the Tab S7 measured a full `readdir` walk of `StreamingAssets` at 99.5 s and a `stat` of its 17,849 XML files at 104.1 s, against 0.5 s for `find` from `adb shell`. During data loading the daemon used about 250% CPU while the game used about 50%, and directory searches covered 72–93 s of the 94–122 s data phase. Copying only the XML files to app storage was not enough: two warm runs still took 94.33 and 104.92 s.

[PortCache](../src/PortRuntime/PortCache.cs) records the first data load's `Directory.Exists`/`GetFiles` results along with the XML copies in `Android/data/<package>/cache/xml`. Later launches replay both without touching the card. The cache rebuilds automatically when the APK, data folder, or any entry in the top two levels of `StreamingAssets` changes size or timestamp. Edits deeper down, such as replacing one `Music.xml` in an existing folder, need **Clear cache** in Android's app settings. Data reloads after the first load still read the card.

| PR #20 build plus cache | Launch-to-data-ready times | Median | Median data loading |
|---|---|---:|---:|
| Cache rebuild (first launch, or after a data change) | 211.09 s, 189.08 s | 200.09 s | 134.61 s |
| Warm cache | 87.05 s, 86.25 s, 82.30 s | 86.25 s | 16.13 s |

Compared with PR #20 (176.29 s), warm launches are **90.04 s (51.1%) faster**. A rebuild launch took 13–35 s longer than PR #20. The second rebuild followed `touch A000/music` and confirmed automatic invalidation. All five runs matched baseline result counts and ordered path hashes across 63 searches. Warm launches peaked at 1,243–1,258 MiB RSS versus 1,119–1,135 MiB for PR #20, and the cache uses 195 MB of app storage. Frame-time p95 during the shorter data phase rose to 53–56 ms.

### SD card file lookups

PortCache originally covered only `DataManager`. Two other parts of the game also made thousands of calls through the FUSE daemon:

- `OptionDataManager.CheckStreamingAssets` listed every movie, sound and image bundle at startup, which took 17.3 s. Its `Directory.Exists`/`GetFiles` calls now go through `PortFs` and replay from PortCache.
- `DLMusicScoreManager.ExistsMusicScore` called `File.Exists` for every difficulty of every song whenever the song list was built: after login and at each music select. About 6,280 charts exist and about 3,290 lookups are for difficulties a song does not have. Results are now kept in memory and in `cache/xml/charts.txt`.

Tab S7, ARM64 IL2CPP, ASTC, microSD, instrumented build, one run per column. Startup times use Unity's clock.

| Point | Before | After |
|---|---:|---:|
| First boot screen | 18.9 s | 2.3 s |
| Data ready | 85.9 s | 70.4 s |
| Music select | 23.1 s | 9.5 s |
| Freeze after login | 20.8 s | 14.2 s |

The measured build cached only charts that existed. The current cache also records missing charts; its additional effect on login and music selection has not been measured. The first login after an install or data change still performs those lookups. Deep edits, such as adding an image to `AssetBundleImages/jacket`, require **Clear cache**.

### Background bundle loading

The boot screen used to wait for all 13,281 image bundles. [PortBoot](../src/PortRuntime/PortBoot.cs) loads them while startup continues, prioritizing map images for the attract screen. [BundleLoader](../src/PortRuntime/BundleLoader.cs) immediately loads any bundle requested before its turn, including its dependencies. In the measured data set, 279 bundles had dependencies. The change also removed four fixed two-second waits and shortened the warning screen from about ten seconds to one.

Same tablet and setup, instrumented build, one warm launch per column, Unity's clock:

| Point | v0.4.2 | Background loading |
|---|---:|---:|
| Data ready | 70.4 s | 26.0 s |
| Attract screen added | 82.9 s | 27.6 s |
| Attract screen started | not logged | 30.3 s |
| All bundles loaded | 46.4 s | 75.4 s |

Data loading took the same 17.9 s, but its p95 frame time rose from 51 to 70 ms. After an install, the cache rebuild launch reached the attract screen at 171.8 s instead of about 199 s. A manual end-to-end test on the tablet passed; its in-session load times were not recorded.

The recorded character selection took about 13 s, including 12 s in 1,172 synchronous asset loads. This observation needs repeated session measurements before it can serve as a baseline.

## Video decoding and conversion

### Queued VP9 outputs

In the [MediaCodec shim](../src/native/shims/vpx_mediacodec.c), `drain()` calls `store()` for each accessible nonempty output. Each successful conversion overwrites the same I420 image. Only the latest successful conversion survives.

A temporary host harness supplied three distinct, tightly packed 1080×1080 NV12 frames in a single drain. The harness was not retained. The right column is a theoretical minimum for this synthetic case.

| Three valid outputs ready together | Observed | Convert only the last valid frame |
| --- | ---: | ---: |
| Conversions | 3 | 1 |
| I420 payload bytes written | 5,248,800 | 1,749,600 |
| Output buffers released | 3 | 3 |
| Returned frame | 3 | 3 |

An experimental change to skip superseded conversions regressed playback and was dropped. With only one frame ready there is no saving. Measure real queue depth and decoder progress before revisiting this approach. Holding a buffer can stall a decoder with a small pool.

Regression tests should cover zero, one and multiple outputs, inaccessible or undersized trailing buffers, format changes and exactly one release per dequeued buffer. Preserve the last usable frame, one-shot `fresh` behavior and all three output planes. Never read released memory or retain a codec buffer across calls.

### Per-frame conversion

The shim copies luma row by row and splits interleaved UV for semiplanar output. At 1080×1080 and 30 frames/s this processes 8,748,000 chroma pairs/s. This count alone does not establish a bottleneck.

- Measure conversion time and inspect optimized ARM64 output for automatic vectorization.
- Try contiguous plane copies when crop, stride and slice layout permit. Benchmark the existing UV loop against an optimized implementation such as libyuv before adding a dependency.
- Require byte-for-byte agreement for planar I420 and NV12, padded strides, cropped inputs and odd crop dimensions handled by the current rounding rules. Preserve bounds checks and buffer lifetime.

### Decoder waits

`dec_decode()` requests up to 20 input waits of 2 ms each. The output drain requests up to 4 ms on its first poll. These timeouts do not establish how long the calling thread actually blocks. Record wait durations, queue depth and late frames together. Any scheduling experiment should check audio/video drift, dropped frames, pause/resume, seeking and teardown independently of conversion changes.

## Input and frame processing

### Sensor hit tests

When event touch is ready, [PortInput.Sample](../src/PortRuntime/PortInput.cs) uses the [native sensor mask](../src/native/shims/dxroid_bridge.c). Unity's `panel.IsInside()` also prevents a panel hit from triggering Select. An optimization that removes the check must preserve that distinction. The following are test criteria for a proposed change:

- Account for both Select triangles, the portrait upper-screen shortcut and the card reader. Preserve per-finger state when switching modes, including a finger released on the transition frame.
- Keep Unity fallback when native sensors are unavailable. Continue draining native events while disabled so old touches cannot replay.
- Replay taps, holds, slides, cancellations, simultaneous Select and panel touches, mode changes and mirrored ring buttons. Compare frame-by-frame touch, button and Select outputs. Count Unity polygon checks before and after.

### Camera lookups

Both `Sample()` and `EnsureLayout()` read `Camera.main` with the cabinet layout enabled. Sensor setup also reads screen dimensions. If profiling shows a measurable cost, share the values within a single sample. Test camera replacement, scene changes, rotation and resolution changes before retaining any state across frames. See the [layout guide](landscape-subscreen.md) and [input tests](../tests/PortRuntime/PortInputTests.cs).

## Diagnostic overhead

The [original review](https://github.com/PurinNyova/DXRoid/tree/2caa188) counted 775 generated `Trace.Call` sites. That count says nothing about invocation frequency. [Trace.cs](../src/AMDaemonFake/Trace.cs) takes a lock and checks a set even after the first log. The following experiments need device measurements:

- Consider `[System.Diagnostics.Conditional("AMDAEMON_TRACE")]` on the void `Trace.Call` method. Enable the symbol in diagnostic builds at the call sites. Keep explicit error logging available. Avoid editing generated files.
- Profile [Defaults.Of<T>()](../src/AMDaemonFake/Defaults.cs) separately. A cache per closed generic type must preserve nulls, value defaults, shared reference identity and existing IL2CPP generic instantiations.
- With MelonLoader deployed, compare startup and input polling with `HarmonyProbe=0` before changing defaults. The [probe](../src/PortRuntime/PortMods.cs) patches `GetKey()` with an empty postfix. Verify mod initialization and real Harmony patches still work.
- Test release and diagnostic builds on Mono and IL2CPP where available. Confirm first-call logs still occur once when enabled.

## Verification commands

Run from the repository root on a Linux host with C11 and C++17 compilers.

```sh
cc -std=c11 -O2 src/native/tests/dxroid_bridge_test.c -o /tmp/dxbridge && /tmp/dxbridge
g++ -std=c++17 -O2 src/native/tests/input_state_test.cpp -o /tmp/dxinput && /tmp/dxinput
```

The original baseline passed 38 bridge checks and 208 input-state checks. Neither suite exercises MediaCodec. Run the managed suite with the .NET 10 SDK:

```sh
dotnet run --project tests/PortRuntime/PortRuntimeTests.csproj
```

For Android comparisons, use the same device, game data, song, graphics settings, runtime, mod configuration and similar starting temperature. Disable optional overlays unless testing them. Repeat each workload and report median and p95 frame time, cold-start duration, and task-specific counters. State which results are synthetic and which were measured on device.
