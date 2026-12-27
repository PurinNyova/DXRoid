# Landscape sub-screen contributor guide

DXRoid renders one live 1P playfield. In landscape the game camera frames the lower square of the original monitor. A separate Unity canvas draws a bezel and two side panels from live game data. Portrait keeps the original monitor, including its upper display. Both layouts share the same input and artwork pipeline.

**Start here:** for new panel content, edit `Cabinet.Draw`, `Play` or `Results`. For a different aspect ratio, start in `CabinetLayout` and test the camera, artwork **and** touch regions together. A new pixel resolution at an existing ratio should require no layout edits.

- [Runtime and file map](#runtime-and-file-map)
- [Coordinates and aspect ratios](#coordinates-and-aspect-ratios)
- [Changing the layout](#changing-the-layout)
- [Choosing panel content](#choosing-panel-content)
- [Adding a panel and updating live values](#adding-a-panel-and-updating-live-values)
- [Artwork and atlas](#artwork-and-atlas)
- [Touch, rotation and the Android menu](#touch-rotation-and-the-android-menu)
- [Build and verification](#build-and-verification)
- [Troubleshooting](#troubleshooting)

## Runtime and file map

| Owner | Responsibility |
| --- | --- |
| [ILPatcher](../tools/ILPatcher/Program.cs) | Observe process start/release; verify the injected calls. |
| [Cabinet.cs](../src/PortRuntime/Cabinet.cs) | Process selection, atlas loading, overlay canvas, pooled graphics, data and refresh policy. |
| [PortInputState.cs](../src/PortRuntime/PortInputState.cs) | `CabinetLayout`: orientation, uniform scale, normalized viewport dimensions, Select and scanner hit tests. Pure C#, testable without Unity. |
| [PortInput.cs](../src/PortRuntime/PortInput.cs) | `Sample`, `EnsureLayout`, `EnsureSensors`: camera, per-frame input, polygon calibration and button pulses. |
| [PortOverlay.cs](../src/PortRuntime/PortOverlay.cs) and [native bridge](../src/native/shims/dxroid_bridge.c) | Touch samples, sensor masks, card latch, graphics and performance data. |
| [GameActivity.java](../src/launcher/dxroid/GameActivity.java) and [Overlay.java](../src/launcher/dxroid/Overlay.java) | Android surface scaling, pointer coordinates, menu and debug overlays. |
| [cabinet.py](../tools/cabinet.py) and [assemble_apk.ps1](../tools/assemble_apk.ps1) | Generate the atlas locally, package it and declare activity rotation behavior. |
| [PortInputTests.cs](../tests/PortRuntime/PortInputTests.cs) | `TestCabinet`: geometry, orientation, touch separation and scale checks. |

1. The patcher inserts `dup` and the cabinet callback immediately before the original `ProcessBase.OnStart` call in `ProcessManager.Update` and `OnRelease` in `LateUpdate`. The game still receives its original calls. A queued process may never become visible, so use the observed lifecycle. State can still be incomplete inside the callback.
2. `Cabinet.OnStart` tracks eligible instances in order. `OnRelease` removes the specific instance. `Changed` chooses the last remaining type name, clears cached song artwork and the refresh callback, and marks the view dirty. An older process can resume after a newer one releases.
3. `PortInput.Update` samples input, then calls `Cabinet.Frame` when `StopgapLayout=1` (default). `Sample` can also run earlier through `GetKey`; the frame number guards against double sampling. `EnsureLayout` uses `Cabinet.Visible` to select camera framing. Allow a frame for a newly loaded atlas to affect camera state.
4. `Frame` loads `cabinet/frame.png` asynchronously from `Application.streamingAssetsPath`. It creates a `ScreenSpaceOverlay` canvas at sorting order 32000 with a centered `Frame` child. The child carries the uniform scale. The canvas sits above the Unity scene; the native Android menu sits above the player view.
5. No active process, a pending atlas, `PowerOnProcess`, `StartupProcess`, `WarningProcess`, `TestModeProcess` and `ErrorProcess` use full-monitor framing. A rendering exception logs `[Cabinet] Restoring full monitor:`, disables the canvas and stops further attempts for that session. Restart after fixing the cause. `StopgapLayout=0` bypasses the custom layout entirely, including its reader and triangles.

## Coordinates and aspect ratios

### Landscape design grid

All positions below are **centers** unless given as edges. `Cabinet.Part` takes horizontal offsets from the center and vertical distances down from the top of the 1600-unit grid. It assigns `anchoredPosition = (x, 800 - y)`. A reference screenshot instead uses top-left coordinates, so add 1280 to the drawing X value.

```text
reference X   0         480                 2080        2560
              |  left    |  1600 square       |  right   |
              | profile  |                    | context  |
              | or song  |   1P playfield     | or score |
              | track    |                    |          |
              | 1P  v    |                    | 2P  v    |
draw X       -1280     -800         0         800       1280
```

| Element | Draw center `(x, y)` | Size in grid units |
| --- | --- | --- |
| Camera square / transparent circular opening | `(0, 800)` | 1600 × 1600 bounding box |
| Standard left / right card | `(±1040, 810)` | 446 × 800 |
| Card header | `(±1040, 435)` | 404 × 82 |
| Track strip under profile or song | `(-1040, 1256)` | 404 × 82 |
| Left Aime reader before login | `(-1040, 800)` | 440 × 420 |
| Select 1P / 2P | `(±1040, 1396)` | 220 × 176 artwork, 236 × 200 rectangular hit box |

Negative X is 1P/left. The standard card ends at Y=1210. The track strip spans 1215–1297; the Select hit area starts at 1296. Keep the strip informational. If it ever becomes tappable, separate the hit regions first. The party list has its own geometry: header at 306, five rows centered at `451 + 182*i` for `i=0..4`. Do not assume the same free space under the right panel.

### From design units to pixels

Let `W,H` be **Unity render pixels** (`Screen.width`, `Screen.height`). With framing enabled, `W > H` selects landscape; a square uses portrait. For landscape:

```text
s = min(W / 2560, H / 1600)                 floating-point division
field = 1600 * s
left margin = right margin = (W - field) / 2
top margin  = bottom margin = (H - field) / 2
camera.rect = ((1-field/W)/2, (1-field/H)/2, field/W, field/H)

pixelX        = W/2 + x*s
pixelYTop     = H/2 + (y-800)*s             Android screenshot or local view
pixelYBottom  = H/2 + (800-y)*s             Unity touch
x             = (pixelX-W/2)/s
y             = 800 + (H/2-pixelYBottom)/s
```

`CabinetLayout.Width` and `Height` are viewport fractions. `Scale` is render pixels per grid unit. `EnsureLayout` centers the camera at world X/Y `(-540,-420)`, preserves Z, sets orthographic size 540 and aspect 1. This selects 1080 × 1080 world units. `/RightMonitor` moves to X=2700 to clear overlapping masks and transitions. Changing camera world size changes what the player sees and where the sensor meshes project.

| Render pixels | Scale | Square edge | Margin per side X / Y | Left reader center, top-left pixels |
| --- | ---: | ---: | ---: | ---: |
| 2560 × 1600 (16:10) | 1 | 1600 | 480 / 0 | 240, 800 |
| 1920 × 1200 (75% of above) | 0.75 | 1200 | 360 / 0 | 180, 600 |
| 1920 × 1080 (16:9) | 0.675 | 1080 | 420 / 0 | 258, 540 |
| 2400 × 1080 (20:9) | 0.675 | 1080 | 660 / 0 | 498, 540 |
| 1600 × 1200 (4:3) | 0.625 | 1000 | 300 / 100 | 150, 600 |

At 16:9, the 420-pixel left margin includes 96 pixels of extra background and 324 pixels of designed panel space. The artwork stays next to the circle. At 4:3 the full grid fits horizontally and leaves extra space above and below. `Frame` extends the bezel with solid strips at the outer edges. The current policy does not stretch the circle or rearrange the panel contents. Near-square screens can therefore have substantial empty space and small text.

### Portrait shares the canvas

Portrait uses `s = min(W/1440, H/2560)` and a 1440 × 2560 viewport, with camera center `(-540,0)`, orthographic size 960 and aspect 1080/1920. The decorative image is 1600 × 2560; the outer 80 units on each side can crop. Its top-left reference position `(u,v)` becomes `Part(u-800, v-480, ...)` because `Part` always uses 800 as its vertical midpoint. Thus the reader at `(800,864)` draws at `(0,384)` with size 352 × 336. Select centers are `(280,864)` and `(1320,864)`. The upper display and lower circle are transparent openings in the portrait artwork.

## Changing the layout

1. **Choose the constraint.** For a larger window with the same ratio, keep the grid and let `Scale` change. For a wider phone, decide whether to retain outer margins or move the side panels. For a narrow tablet, decide whether the full grid still yields legible text and usable tap targets. Measure at the smallest supported window and at 50% render resolution.
2. **Calculate once.** Put any new fitting rule or panel anchor in `CabinetLayout` so pure host tests can exercise it. Keep the square centered. For example, the available width beside the square is `(W-field)/2`; centering a panel in all of that space gives a horizontal distance `(W+field)/(4*s)` from screen center in design units. That is an alternative for wide devices, **not the current fixed 1040**. Clamp for the widest graphic and any insets.
3. **Move all owners together.** Update `Left`/`Right`, `Part` callers, `Scanner`, `Select`, the opening and the baked triangle positions in `cabinet.py`. The triangles currently live in the frame texture; for variable anchors, remove the baked copies and draw them as separate `Art` sprites. Moving a hit box alone leaves an invisible button. Changing `Scale` alone also changes the camera rectangle.
4. **Handle insets explicitly if needed.** The current layout centers in the full player surface. It has no cutout, hinge or asymmetric safe-area policy. Convert any window insets to render pixels before fitting. If the center changes, propagate that offset to the camera rectangle, canvas root, hit tests and any debug drawing. Include new layout inputs in the invalidation checks even when `W,H` stay constant.
5. **Test both axes.** Include `W=H`, just above/below that boundary, 4:3, 16:10, 16:9 and a tall phone rotated sideways. Test odd dimensions for rounding. For example, `1600×1200` landscape must yield `Scale=0.625`, a 1000-pixel square and `Scanner(150,600)==true`. Test outside edges as well as centers.

## Choosing panel content

`Cabinet.Draw` reads player index 0. It uses the current process's `container` via reflection for the asset manager. Avoid duplicating the center screen. Preserve the profile or song on the left and give the right side information relevant to the current phase.

| State | Left | Right |
| --- | --- | --- |
| No entered user, advertise or demo | Aime reader | Decoration, or an entry notice for closed, offline or disabled login |
| Default entered process | Profile, plate, icon and optional rating | Decoration |
| Music select, simple settings, map and reward processes | Profile | Up to five partners and levels |
| Track start / movie track start | Profile | Personal best for selected song and difficulty, or first play |
| `GameProcess` with enabled score | Jacket, title, chart type and difficulty | Achievement, theoretical maximum and mode-specific life, time, rival rank or sync |
| `ResultProcess` | FAST, LATE, MISS and maximum combo | Five note types × five judgments and DX score |
| Rival result view with visible rivals | Player achievement | Up to five visible non-dummy rivals |
| Course result, game over, save, continue | Profile | Up to five recent tracks |
| Retry, Festa, collection | Profile | Retry stats, Festa progress or title and play count |

`Track()` adds the strip under the profile or song when the track number is positive, or shows FREEDOM. Results use their own two cards. The actual switch in `Draw` lists every grouped process. Transient fades, common windows, switches and wait processes are filtered in `OnStart` so they do not replace the underlying content. Recheck process names, private fields `container` and `_resultScoreViewType`, and patch sites when porting to a different game revision.

## Adding a panel and updating live values

For a new entered screen that keeps the profile, add a `case` in `Draw` after the profile has been drawn. Example using the existing helpers (replace the placeholder with the observed process name):

```csharp
case "ExampleProcess":
    Panel(Right, "SESSION");
    Pair(713, "PLAY COUNT", detail.PlayCount.ToString());
    Pair(951, "TRACK", GameManager.MusicTrackNumber.ToString());
    break;
```

For a replacement of both sides, branch before the generic profile block and return after drawing, as `Results` does. Guard uninitialized sessions, invalid difficulty indices, missing textures and unavailable scores. Use `Picture` for game textures and `Art` for atlas regions. `Label` uses centered, best-fit text with rich text off. Check long titles, Japanese glyphs, guest names and zero values. `Percent` truncates to four decimal places; stored personal bests and rival scores need conversion from their integer units first.

### Refresh contract

- `Frame` rebuilds on process changes, canvas creation or render-size changes. Portrait is otherwise static. Landscape checks at intervals of at least 66 ms in gameplay and 330 ms elsewhere, subject to frame timing.
- A screen may set `refresh` during construction. On a scheduled check, returning `true` keeps the current graphics. Returning `false` rebuilds in that frame. A null callback takes the normal redraw path. `Changed` and rebuilds clear the previous callback. Never keep references to pooled labels past that boundary.
- `Play` creates the song widgets once, retains the live `Text` references and updates percentages only when their decimal values change. The extra mode row has its own update function. A missing jacket, replacement score or changed song requests a rebuild. If a new mode can change within one process, include it in the invalidation conditions.
- Music select snapshots the slot IDs only once the portrait textures and occupied character icons are ready. It rechecks slots, track and profile display settings. Slot IDs alone cannot detect a level change on the same character. Map and reward views retain periodic redraws. If levels can change within a cached process, add a level or revision check before reusing it.
- Default profile views compare player entry, icon, plate, rating, display option and track. Other views such as results can change subviews without a process transition. Avoid an unconditional static callback unless every visible state change invalidates it.

`Part<T>` reuses the next `Graphic` by draw order. Changing a slot between `RawImage` and `Text` destroys and replaces that object. Unused trailing objects are disabled. Keep the order stable; avoid toggling optional widgets every tick. Configure typography and bounds when building. Cache live labels and change only the fields that need it. Avoid per-frame texture searches, reflection, string formatting or allocations in `Sample`.

## Artwork and atlas

`tools/cabinet.py` reads the builder's own `Sinmai_Data/resources.assets` with UnityPy and generates a 2048 × 2048 RGBA PNG. The APK member is `assets/cabinet/frame.png`. `Art(x,y,w,h,u,v,sw,sh)` separates display dimensions from the source rectangle. Source `(u,v)` is **top-left atlas pixels**. `Art` flips the vertical UV and insets edges by half a texel to prevent neighboring regions bleeding in. Update its 2048 divisor if the atlas size changes.

| Region | `(u,v,sw,sh)` in atlas pixels |
| --- | --- |
| Landscape / portrait bezel | `(0,0,1280,800)` / `(1280,0,768,1229)` |
| Standard card | `(0,808,446,800)` |
| Blue / pink header | `(454,808,404,82)` / `(454,898,404,82)` |
| Decorative insert | `(454,990,444,298)` |
| Leader / member row | `(454,1380,410,174)` / `(454,1562,410,174)` |
| Reader | `(0,1616,440,420)` |
| Judgments | `(904,1240,454,486)` |
| Rating plates | `(1368 + 328*(i%2), 1240 + 72*(i/2), 320,63)` for zero-based integer `i` |

Keep transparent openings intact. The atlas generator asserts the center openings and triangle colors. Add checks for new regions. Inspect the result locally at actual render resolution. Never commit the generated PNG, extracted assets, screenshots with game content, APKs, player data or logs.

## Touch, rotation and the Android menu

- The launcher stays portrait. `GameActivity` uses `fullUser`. `Overlay.onSizeChanged` and `pushGfx` call `sizePlayer` with the current window and 100%, 75% or 50%. Android lays out a smaller Unity view and scales it back from the top-left. Integer division can round each axis independently. Avoid using a cached physical display size or calling `Screen.SetResolution` on rotation.
- Android dispatch maps touches to the scaled view. Activity fallback events use the inverse view matrix. `feedTouch` normalizes local X and top-origin Y, including historical samples. The debug finger overlay multiplies local coordinates back into window pixels. Do not apply the resolution percentage a second time.
- `EnsureLayout` responds to camera, width, height or framing changes. It resets touch state and reruns `MeshButton.Awake` to project the sensor polygons. `EnsureSensors` sends updated polygons and a radius based on panel width to the native bridge when the panel, dimensions, bake generation or radius changes. This also matters after returning from test mode at unchanged resolution.
- The 34 playfield sensors can use native event sampling or Unity frame sampling. Select and card taps still use Unity touches. Triangles map to separate 1P/2P pulses (`SelectHoldFrames`, default 4). The original upper-screen shortcut is portrait-only (`SelectViewportY`, default 0.77). Canvas graphics have `raycastTarget=false`; adding a sprite alone does not handle taps.
- The reader checks `ScannerVisible`, `CabinetLayout.Scanner` and `TouchPhase.Began`. `PortOverlay.TapCard` sets the native latch, consumed by [Aime.cs](../src/AMDaemonFake/Aime.cs) during scanning. The reader represents the configured card. It does not read Android NFC. Portrait shows the reader even outside a scan; starting a scan discards stale taps. In landscape the left panel returns to contextual content after entry.
- Keep the floating menu in Android's view hierarchy above Unity. Raising the Unity canvas sorting order cannot fix an Android surface placed on top. Verify that menu taps do not leak into playfield or scanner input.

## Build and verification

Run commands from the repository root. See [CONTRIBUTING](../CONTRIBUTING.md) for prerequisites, patch verification and native tests, and [README](../README.md) for initial setup. Keep the game package read-only.

```powershell
# Geometry tests need no game installation.
dotnet run --project tests\PortRuntime -c Release

# Optional private atlas preview. Set $pkg to your own Package directory.
uv run --script tools\cabinet.py "$pkg\Sinmai_Data\resources.assets" work\cabinet-preview
```

| Edit | Rebuild before installing |
| --- | --- |
| `cabinet.py`, Java or manifest | Assemble again; the script regenerates the atlas and compiles Java. |
| Runtime C# or lifecycle injection | Build affected projects, repatch and run `ILPatcher --verify`, rebuild IL2CPP, then assemble. |
| Native bridge | Run `tools\build_native.ps1`, rerun the bridge test, then assemble. Also rebuild managed code for changed imports. |

For an already prepared ARM64 build with the patch checks complete:

```powershell
pwsh -File tools\build_il2cpp.ps1 -Package $pkg -Abi arm64-v8a
pwsh -File tools\assemble_apk.ps1 -Package $pkg -Backend il2cpp -Abi arm64-v8a -Astc -Out work\apk\cabinet-local.apk
```

Use `-Astc` only on a compatible device with the matching prepared data. Install privately on the intended test device. Launch through the data-folder picker on first use.

### Device acceptance checklist

- [ ] Record window and render dimensions, orientation, FPS cap, MSAA, resolution setting, device and build. Confirm startup/test/error views retain the full monitor.
- [ ] Rotate portrait → landscape → portrait in entry, character select and music select, including both landscape directions. Repeat at 100%, 75% and 50%, resize with the menu open, and resume after screen off. Restore the prior rotation setting.
- [ ] Compare circle diameter and center with the formulas. Check for clipped text, panel overlap, stretched artwork, gaps, visible second-monitor fragments and stray controls in padding.
- [ ] Test each triangle, the portrait shortcut, scanner center and nearby misses. Use a test account for card registration. Confirm the menu stays accessible and the scanner disappears from the landscape profile.
- [ ] Verify all eight rim buttons, the center, multi-touch slides and the touch map with both input modes. Compare visual finger positions and actual sensor activation after each rotation.
- [ ] Check party swaps, late textures, next track, live percentages, mode-specific row, result/rival changes, retry and return to entry. Compare with the same player's game state.
- [ ] For CPU claims, compare the same chart or menu phase, duration, build settings, thermal state and overlay visibility. Report sample count, CPU convention, frame-time distribution and limitations. Android process CPU can exceed 100% across cores. A single mixed-session average cannot establish a change.

## Troubleshooting

| Symptom | First checks |
| --- | --- |
| Full monitor persists | Check `StopgapLayout`, process name, packaged atlas path, `[Cabinet] Restoring full monitor:` and patch verification. |
| Layout is sideways or flips at reduced resolution | Compare Android window size with `SurfaceView` dimensions and Unity `Screen.width/height`. Check `sizePlayer` after rotation. |
| Correct visuals, offset taps | Check top/bottom Y conversion, view inverse transform, `Camera.rect`, polygon bake generation and `InputTrace=1` sensor logs. |
| Panel content sticks | Inspect process filtering, `Changed`, the callback's return value, and missing invalidation for changes inside a process. |
| Artwork disappears or shows another sprite | Check atlas overlap, alpha, UV origin, half-texel inset, late texture availability and previous pooled graphic type. |
| Reader does nothing | Confirm entry is scanning, the reader is visible, the hit point is in render pixels and `dxroid_tap_card` is exported. Check online configuration privately. |
| Menu hidden | Check Unity `SurfaceView` Z order, Android overlay elevation and saved floating-button position. |

Keep diagnostics local. Redact account details, server addresses, access codes and keychips before sharing any findings.
