# Contributing

Thanks for the interest. This is a small, legality-sensitive project, so read the ground rules before anything else — a PR that breaks them can't be merged no matter how good the code is.

## Ground rules

- **No game content, ever.** Don't commit game files, game DLLs, dumps, keys, keychips, APKs or anything derived from them. `work/`, `upstream/`, `*.apk` are gitignored for a reason; keep it that way. Everyone builds against their own legally obtained copy.
- **GPL-3.0-only.** By contributing you agree your work is licensed under it. If you adapt code from elsewhere, add it to `THIRD_PARTY_NOTICES.md` (source, commit, license, what changed). GPL-compatible licenses only.
- **The game's folder is read-only.** Nothing in the build may write to your game install, and no script or tool should run anything from it.
- **`README.md` stays game-name-free** and keeps its two banners (AI-use notice and disclaimer). Other docs may name the game.

## Getting a build

Follow "Manual setup" (or "Install with an agent") in `README.md` first. You need Windows 10/11, .NET SDK 10, uv, CMake, a JDK 17+, 7-Zip and your own game install. Everything downloads and builds into `work\` (gitignored, ~10 GB).

Heads up on what's buildable without a game dump:
- **Needs your own game DLLs:** the PortRuntime build, `ILPatcher` patch + verify, and the AMDaemon fake checks (they reference the real managed assemblies).
- **Doesn't need them:** the Java launcher, the native shims (`tools\build_native.ps1`), the Python retargeting tools, and the PortRuntime host tests.

If you don't own the game, you can still work in those areas; a maintainer will run the DLL-dependent checks against the real assemblies before merging.

For changes to the cabinet, read the [landscape sub-screen contributor guide](docs/landscape-subscreen.md). It covers panel data, refresh behavior, aspect ratios, artwork, touch calibration and device testing.

## The checks your PR must pass

Run these from the repo root and make sure they pass before you push:

```powershell
# Managed side (needs your game DLLs)
dotnet build src\PortRuntime\PortRuntime.csproj -c Release "-p:GameManagedDir=<your Package>\<Game>_Data\Managed"
tools\ILPatcher\bin\Release\net10.0\ILPatcher.exe <managed> work\patched-managed src\PortRuntime\bin\Release\net472\PortRuntime.dll
tools\ILPatcher\bin\Release\net10.0\ILPatcher.exe --verify work\patched-managed   # must print "OK: ... patches verified"

# Host tests (no game needed)
dotnet run --project tests\PortRuntime -c Release
javac --release 8 -d work\launcher-tests src\launcher\dxroid\Mai2Ini.java tests\launcher\Mai2IniTest.java
java -ea -cp work\launcher-tests dxroid.Mai2IniTest

# Native bridge self-check
cmd /c "\"C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat\" >nul && cl /nologo /W3 /std:c11 /experimental:c11atomics src\native\tests\dxroid_bridge_test.c /Fe:work\dxroid_bridge_test.exe /Fo:work\ && work\dxroid_bridge_test.exe"
```

Also, if you touched the AMDaemon fake: `ApiSkeletonGen --verify` must report zero differences (see `src/AMDaemonFake/README.md`). If you touched anything the game runs, boot it on an emulator (MuMu, x86) or a device and check `logcat -s Unity CriAudio CriVideo` comes up clean.

**APKs must have version numbers.** Every APK you build needs a `versionName` matching the DXRoid version it was built from (e.g. `0.4.2`) and a `versionCode` that goes up with each release. `tools\assemble_apk.ps1` sets both from its `$version`, so bump that before each release. Check with `aapt2 dump badging <apk>`; if either one is empty, it fails.

If a verify step fails, stop and say so — don't work around it.

## How to send it

- **Draft PRs first**, marked ready once the checks pass. One area per PR (a CRI shim change and a menu change don't belong together).
- Master only changes through PRs, and merges use **merge commits** so authorship is kept.
- Outside PRs get a code review before merge: no network, process-spawn or file-deletion code the user didn't ask for; a maintainer builds against the real DLLs and runs an emulator test.
- Human hardware testing (Tab S7) is manual. Don't be surprised if the maintainer asks you to describe what you tested and where.

## Other game versions

The build kit targets **1.65 JAP (SDEZ)** only. The maintainer doesn't own any other version, so support for another one has to come from someone who does. **Never send game files, DLLs, decompiled code or IL listings**, not even privately. Tool output (version numbers, counts, member names, error messages, logs) is fine.

There are two ways to help.

### A. Port it yourself (best)

Make a branch that builds and boots on your version, following the checks above, and open a draft PR. The places tied to 1.65 are:

| Where | What is version-specific |
|---|---|
| `tools/ILPatcher/Program.cs` | every patch finds its spot in the game code and checks an exact count (`Expect(...)`); a different count stops the build |
| `src/AMDaemonFake/AllnetClient.cs` | `GameId = "SDEZ"`, `GameVersion = "1.65"` (what the login server sees) |
| `src/AMDaemonFake/AppImage.cs`, `Version.cs` | the version the game is told it runs (1.65.0); a mismatch makes the game reject profiles |
| `src/AMDaemonFake/overrides.txt` + `Generated/` | the fake hardware interface, generated from the game's `AMDaemon.NET.dll` |
| `src/PortRuntime` | 10 internal fields and methods looked up by name (touch sensors, `MeshButton`, `AssetBundleManager`) |
| `src/native` | the native functions the game imports |

Keep 1.65 working. If the versions need different values, pick them from the detected version instead of replacing the 1.65 ones.

### B. Send a compatibility report

If you can't do the port, open an issue titled `Version report: <version> <region>` with the output of these steps. Run them from the repo root after the toolchain setup (README steps 1-2), with `$pkg` set to your `Package` folder. Each step runs only on your own copy and writes only to `work\`.

1. **Version and engine.**
   ```powershell
   Get-Content "$pkg\*_Data\StreamingAssets\A000\DataConfig.xml"                   # game version
   (Get-Item "$pkg\UnityPlayer.dll").VersionInfo.FileVersion                        # Unity version (1.65: 2018.4.7.x)
   Select-String -Path "$pkg\segatools.ini" -Pattern '^gameId'                      # SDEZ = JAP, SDGA = international, ...
   ```
2. **The whole build.** Run it and attach the full log. It stops at the first step that doesn't fit; that's the useful part.
   ```powershell
   pwsh -File tools\build_all.ps1 -Package $pkg -Targets x86 *> work\build-report.log
   ```
   - `retarget data` fails with `unsupported SerializedFile version`: your version uses a newer Unity. This is a bigger job.
   - `verify patches` or `patch game DLLs` fails with `...: expected N, found M`: the game code changed at that patch. Fixing it needs the game code, so it needs path A or a contributor who has the version.
3. **Hardware interface differences.** Needs the AMDaemon fake built (`dotnet build src\AMDaemonFake\AMDaemonFake.csproj -c Release`).
   ```powershell
   $m = (Get-ChildItem $pkg -Directory -Filter *_Data).FullName + "\Managed"
   dotnet run -c Release --project tools\ApiSkeletonGen -- --verify "$m\AMDaemon.NET.dll" src\AMDaemonFake\bin\Release\net472\AMDaemon.NET.dll "$m\Assembly-CSharp.dll"
   ```
4. **Native imports**:
   ```powershell
   uv run -q --with dnfile python tools\pinvoke_diff.py $pkg
   ```
5. **If it builds:** whether it boots on MuMu or a device, and a `logcat -s Unity CriAudio CriVideo` excerpt from the first error.

A report shows how far your version is from 1.65 and whether it's worth porting. The actual patch work still needs someone with that version (path A), because fixing a patch means reading the game code.

## Reporting issues

Open an issue with: what you did, what you expected, what happened, your device or emulator, the ABI/backend (Mono x86/ARMv7, IL2CPP ARM64), and the relevant `logcat` excerpt (tags `Unity`, `CriAudio`, `CriVideo`, `CriWare`). Crash reports also land in `Errorlog/` inside your data folder. Never attach game files to an issue.
