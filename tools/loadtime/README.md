# Load-time tools

Builds an ARM64 IL2CPP APK that logs where loading time goes, and records the results. Normal builds contain none of this. Logs and APKs stay in `work\`; don't commit them.

1. Finish one normal arm64 build with `tools\build_all.ps1`.
2. `pwsh tools\loadtime\build.ps1 -Package <Package> -Astc`, then install `work\apk\dxroid-loadtime.apk`.
3. `pwsh tools\loadtime\run.ps1 cold -Stop` rebuilds the data cache. This launch is slow.
4. `pwsh tools\loadtime\run.ps1 warm1 -Stop` is the one to measure. Repeat with new labels for more samples.
5. For login, music select and songs: `session.ps1 start`, play from the launcher, then `session.ps1 pull <label>`.
6. Run `tools\build_all.ps1` again before making a normal APK.

Both scripts use the only connected device, or `-Serial`. Keep it unlocked with the screen on.

## Markers

`t=` is seconds since Unity started. `asset=` and `res=` are milliseconds/count of synchronous loads, `forcedgc=` is milliseconds.

| Marker | Meaning |
|---|---|
| `DXSTATE` | boot step in `PowerOnProcess` or `StartupProcess` |
| `DXPROC` | screen added or released |
| `DXSTEP` | time inside a screen's start, release (5 ms or more), update or late update (30 ms or more) |
| `DXHITCH` | frame of 100 ms or more, with its costs |
| `DXASSET` | background bundle loading started or finished |
| `DXBEGIN`, `DXDONE` | data loading, with frame times and peak memory |
| `DXRES` | `Resources.Load` of 20 ms or more |
| `DXREADY` | attract screen running and every bundle loaded |

The hooks are in `Probe.cs` and `build.ps1`. The build stops if the number of hooked calls changes.
