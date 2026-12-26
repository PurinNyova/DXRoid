# DXRoid performance implementation handoff

Task 2 is implemented in [PR #20](https://github.com/PurinNyova/DXRoid/pull/20) and the SD card data cache below. The other tasks are proposals from the [original review](https://github.com/PurinNyova/DXRoid/tree/2caa188). Their potential benefits still need device measurements.

The [playability tracker](README.md#playability-tracker) records great in-game performance on x86 Mono and ARM64 IL2CPP, and slow performance on ARMv7 Mono. Both ARM builds play audio with noticeable latency. These are gameplay observations; the startup tests below did not measure audio latency or gameplay frame times.

## Priority overview

| Priority | Implementation task | Expected benefit |
| --- | --- | --- |
| High | [1. Avoid converting superseded VP9 outputs](#1-avoid-converting-superseded-vp9-outputs) | Less CPU work and memory traffic when frames queue up |
| Implemented | [2. Startup results](#2-startup-results) | Tab S7 launch to data ready: 3:40 median originally, 1:26 median with a warm SD card data cache, about 1:12 (one launch) with cached file lookups, 0:27 (one launch) with background bundle loading |
| High | [3. Reduce work per retained video frame](#3-reduce-work-per-retained-video-frame) | Lower playback CPU usage if conversion remains costly |
| Medium | [4. Avoid duplicate touch hit tests without changing Select](#4-avoid-duplicate-touch-hit-tests-without-changing-select) | Less CPU work during multi-finger input |
| Medium | [5. Make diagnostics optional in release builds](#5-make-diagnostics-optional-in-release-builds) | Fewer locks and lookups in release builds |
| Medium | [6. Measure decoder waits before changing scheduling](#6-measure-decoder-waits-before-changing-scheduling) | Smoother frame pacing if decoding blocks presentation |
| Low | [7. Reuse Unity lookups within the frame](#7-reuse-unity-lookups-within-the-frame) | Small reduction in per-frame engine calls |

## Start here

1. Reproduce the decoder test in task 1 and record how often real playback drains multiple frames. This is the strongest confirmed example of wasted work.
2. For further startup work, start with data loading (about 18 s), now the largest phase.
3. Measure load times with the [load-time tools](tools/loadtime/README.md). Keep each change independently testable. Run the relevant checks below and report before/after results, device, build, workload and any untested paths. Priority reflects investigation order, not measured speedup.

## 1. Avoid converting superseded VP9 outputs

**High priority** · [vpx_mediacodec.c, lines 53–110](src/native/shims/vpx_mediacodec.c#L53-L110) · [decode and frame retrieval](src/native/shims/vpx_mediacodec.c#L145-L172)

`drain()` calls `store()` for every nonempty output. Each conversion overwrites the same I420 image. Only the most recent successful conversion survives.

A temporary host harness mocked MediaCodec and exercised the original `get_frame()`, `drain()` and `store()` with three differently filled, tightly packed 1080×1080 NV12 outputs. The harness was not committed. Recreate it as a regression test.

| Three valid outputs ready together | Observed | Target |
| --- | ---: | ---: |
| Conversions | 3 | 1 |
| I420 payload bytes written | 5,248,800 | 1,749,600 |
| Output buffers released | 3 | 3 |
| Returned frame | 3 | 3 |

These are payload counts for a synthetic backlog. A drain with one frame saves no conversions.

- Separate buffer validation from conversion. Keep at most one pending valid candidate between dequeues. Release it when a newer valid candidate replaces it. Convert before releasing the final candidate.
- Preserve the last usable frame if a later buffer is empty, inaccessible or too small. Handle format changes before using new dimensions or strides. Never read released memory or hold a codec buffer across calls.
- Preserve the initial dequeue timeout, subsequent nonblocking polls and one-shot `fresh` behavior. Verify holding a candidate does not prevent decoder progress on devices with small buffer pools.
- Test zero, one and multiple outputs, invalid trailing output, format changes, and exactly one release per dequeued buffer. Compare all three planes against the original implementation.

## 2. Startup results

**Implemented in PR #20.** On a Galaxy Tab S7 running Android 13 with ARM64 IL2CPP and microSD data, median time from launching `GameActivity` to `DataManager.IsLoaded()` fell by **44.05 seconds (20.0%)**. The timer stops before the title screen becomes interactive.

| Build | Launch-to-data-ready times | Median | Median data loading |
|---|---|---:|---:|
| Original | 219.93 s, 226.64 s, 220.34 s | 220.34 s | 141.93 s |
| PR #20, instrumented | 183.16 s, 176.29 s, 170.69 s | 176.29 s | 107.39 s |

Each run used the same data, mods off, 120 FPS, 2× MSAA and 75% resolution. The app was force-stopped between launches. Filesystem caches were left intact. All three optimized runs completed without a data manager error and matched baseline counts and ordered path hashes across 63 searches (17,624 paths). Median peak RSS rose from about 1,108 to 1,124 MiB. Results cover one tablet and one storage setup.

- [PortFs](src/PortRuntime/PortFs.cs) streams candidates and prefilters XML searches before applying the existing case-insensitive matcher. The filter showed no clear speedup on its own. Each of the 48 recursive roots was scanned once, so we skipped a directory index.
- [PortLoad](src/PortRuntime/PortLoad.cs) limits active loaders to four while the game retains its 16 threads. The [overlay](src/PortRuntime/PortOverlay.cs) caps rendering at 30 FPS during data loading. All three runs returned to 120 FPS afterward.
- [PortBoot](src/PortRuntime/PortBoot.cs) temporarily raises Unity's background loading priority. Bundle loading took 42.86 and 43.27 seconds in the two runs with timing markers, versus a 52.07-second baseline median. Both restored the previous priority. The loading animation was less smooth. The original 16 bundle slots and three two-second startup waits remain unchanged.

### SD card data cache

Every file system call the app makes on the SD card goes through Android's MediaProvider FUSE daemon. In-app probes on the Tab S7 measured a full `readdir` walk of `StreamingAssets` at 99.5 s and a `stat` of its 17,849 XML files at 104.1 s, against 0.5 s for `find` from `adb shell`. During data loading the daemon used about 250% CPU while the game used about 50%, and directory searches covered 72–93 s of the 94–122 s data phase. Copying only the XML files to app storage was not enough: two warm runs still took 94.33 and 104.92 s.

[PortCache](src/PortRuntime/PortCache.cs) therefore records the first data load's `Directory.Exists`/`GetFiles` results along with the XML copies in `Android/data/<package>/cache/xml`. Later launches replay both without touching the card. The cache rebuilds automatically when the APK, data folder, or any entry in the top two levels of `StreamingAssets` changes size or timestamp. Edits deeper down, such as replacing one `Music.xml` in an existing folder, need **Clear cache** in Android's app settings. Data reloads after the first load still read the card.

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

The music select and login times come from a first version that remembered only charts that exist. Remembering missing charts as well should remove most of the remaining music select time, but that has **not been measured** in a play session. The first login after an install or data change still pays for the lookups once. Invalidation matches the data cache: deeper edits, such as adding an image to `AssetBundleImages/jacket`, need **Clear cache**.

### Background bundle loading

The boot screen used to wait for all 13,281 image bundles. [PortBoot](src/PortRuntime/PortBoot.cs) now loads them while startup continues, map images first because the attract screen needs them. [BundleLoader](src/PortRuntime/BundleLoader.cs) immediately loads any bundle requested before its turn, plus its dependencies (279 bundles have some). The four fixed two-second waits are gone and the warning screen lasts one second instead of about ten.

Same tablet and setup, instrumented build, one warm launch per column, Unity's clock:

| Point | v0.4.2 | Background loading |
|---|---:|---:|
| Data ready | 70.4 s | 26.0 s |
| Attract screen added | 82.9 s | 27.6 s |
| Attract screen started | not logged | 30.3 s |
| All bundles loaded | 46.4 s | 75.4 s |

Data loading took the same 17.9 s, but its p95 frame time rose from 51 to 70 ms. After an install, the cache rebuild launch reached the attract screen at 171.8 s instead of about 199 s. A manual end-to-end test on the tablet passed; its in-session load times were not recorded.

Character select still takes about 13 s, 12 s of it in 1,172 synchronous asset loads.

## 3. Reduce work per retained video frame

**High priority if conversion remains expensive** · [store()](src/native/shims/vpx_mediacodec.c#L55-L94)

The shim copies luma row by row and splits interleaved UV for semiplanar output. At 1080×1080 and 30 frames/s this processes 8,748,000 chroma pairs/s. This count alone does not establish a bottleneck.

- Measure conversion time after task 1. Inspect optimized ARM64 output for automatic vectorization.
- Try contiguous plane copies when crop, stride and slice layout permit. Benchmark the existing UV loop against an optimized implementation such as libyuv before adding a dependency.
- Require byte-for-byte agreement for planar I420 and NV12, padded strides, cropped inputs and odd crop dimensions handled by the current rounding rules. Preserve bounds checks and buffer lifetime.

## 4. Avoid duplicate touch hit tests without changing Select

**Medium priority** · [PortInput.Sample](src/PortRuntime/PortInput.cs#L133-L186) · [native hit testing](src/native/shims/dxroid_bridge.c#L53-L111) · [tracker tests](tests/PortRuntime/PortInputTests.cs#L186-L293)

When event touch is enabled and ready, the native mask replaces Unity's sensor mask. Unity's `panel.IsInside()` also prevents a panel hit from triggering Select. Removing that check unconditionally would change behavior.

- In event mode, test the viewport threshold first and run the Unity panel check only for possible Select hits. Preserve per-finger state when switching modes, including a finger released on the transition frame.
- Keep Unity fallback when native sensors are unavailable. Continue draining native events while disabled so old touches cannot replay.
- Replay taps, holds, slides, cancellations, simultaneous Select and panel touches, mode changes and mirrored ring buttons. Compare frame-by-frame touch, button and Select outputs. Count Unity polygon checks before and after.

## 5. Make diagnostics optional in release builds

**Medium priority** · [Trace.cs](src/AMDaemonFake/Trace.cs#L15-L23) · [Defaults.cs](src/AMDaemonFake/Defaults.cs#L13-L40) · [Harmony probe](src/PortRuntime/PortMods.cs#L160-L177)

The reviewed generated files contain 775 `Trace.Call` sites. This is a static count. Every invocation takes a lock and checks a set even after the first log.

- Consider `[System.Diagnostics.Conditional("AMDAEMON_TRACE")]` on the void `Trace.Call` method. Enable the symbol in diagnostic builds at the call sites. Keep explicit error logging available. Avoid editing generated files.
- Profile `Defaults.Of<T>()` separately. If frequently called, cache the result per closed generic type. Preserve nulls, value defaults, shared reference identity and existing IL2CPP generic instantiations.
- With MelonLoader deployed, compare startup and input polling with `HarmonyProbe=0` before changing defaults. The probe patches `GetKey()` with an empty postfix. Verify mod initialization and real Harmony patches still work.
- Test release and diagnostic builds on Mono and IL2CPP where available. Confirm first-call logs still occur once when enabled.

## 6. Measure decoder waits before changing scheduling

**Medium priority** · [dec_decode()](src/native/shims/vpx_mediacodec.c#L145-L161)

The input loop requests up to 20 waits of 2 ms each. The output drain requests up to 4 ms on its first poll. These are requested timeouts, not observed stalls or guaranteed total time bounds.

Identify the calling thread and measure actual wait durations, queue depth and late frames. If waits affect presentation, test nonblocking polling before introducing a worker thread. Check audio/video drift, dropped frames, pause/resume, seeking and decoder teardown. Keep scheduling changes separate from task 1.

## 7. Reuse Unity lookups within the frame

**Low priority** · [Sample()](src/PortRuntime/PortInput.cs#L133-L142) · [EnsureSensors and EnsureLayout](src/PortRuntime/PortInput.cs#L218-L303)

With stopgap layout enabled, both `Sample()` and `EnsureLayout()` read `Camera.main`. Layout and sensor setup also read screen dimensions separately. Read these once per sample and pass them into the helpers. Recheck scene changes, camera replacement, rotation and resolution changes. Avoid retaining a stale camera across frames.

## Verification commands

Run from the repository root on a Linux host with C11 and C++17 compilers.

```sh
cc -std=c11 -O2 src/native/tests/dxroid_bridge_test.c -o /tmp/dxbridge && /tmp/dxbridge
g++ -std=c++17 -O2 src/native/tests/input_state_test.cpp -o /tmp/dxinput && /tmp/dxinput
```

Baseline results were 38 bridge checks and 208 input-state checks passing. Neither suite exercises MediaCodec. The managed suite requires the .NET 10 SDK and was not run during this review.

```sh
dotnet run --project tests/PortRuntime/PortRuntimeTests.csproj
```

For Android comparisons, use the same device, game data, song, graphics settings, runtime, mod configuration and similar starting temperature. Disable optional overlays unless testing them. Repeat each workload and report median and p95 frame time, cold-start duration, and task-specific counters. State which results are synthetic and which were measured on device.
