# ILPatcher

Small Mono.Cecil patcher for the maimai DX (SDEZ 1.65) managed DLLs, used by the
Android re-host. It reads the game's `Managed` directory **read-only**, rewrites
copies into an output directory, and verifies the result.

## Patches

| Method | Target assembly | What it does | Why |
|---|---|---|---|
| `a. StreamingAssetsPath` | `Assembly-CSharp.dll`, `Assembly-CSharp-firstpass.dll` | Rewrites every `call string UnityEngine.Application::get_streamingAssetsPath()` to `call string PortRuntime.PortPaths::get_StreamingAssetsPath()` | On Android the real getter returns a `jar:file://...` URL inside the APK, which `System.IO`/CRI cannot open. The game's data lives in an external folder instead. |
| `b. DataPath` | `Assembly-CSharp.dll` | Rewrites every `call string UnityEngine.Application::get_dataPath()` to `call string PortRuntime.PortPaths::get_DataPath()` | Same reason: `dataPath` points inside the APK on Android. |
| `d. Config init` | `Assembly-CSharp.dll` | Calls `PortPaths.Init()` at the start of `MAI2System.Config::initialize` and `PortPaths.AfterConfig(this)` before each `ret`; replaces its single `IniFile.clear()` call with `pop` | Init sets the working directory to the game root. The game parses `mai2.ini` and then wipes it with `clear()`, which leaves `Target=1` (`Y:/SDEZ/...` paths). maimai-linux RETs `clear()` at runtime; we drop the one call instead. |
| `e. Logging` | `Assembly-CSharp.dll` | `GameMainObject::Awake` `set_logEnabled(false)` → `true` (skipped with `--no-force-log`) | Bring-up diagnostics; pass `--no-force-log` for release builds. |
| `f. Opening hours` | `Assembly-CSharp.dll` | Default closing time becomes `dontClose=true`; `MaintenanceTimer::Execute` returns at once; ctor `int.MaxValue` sentinels → 1e9 | No 04:00–07:00 maintenance window or closing time on a phone. Without Execute the `int.MaxValue` sentinel overflows `RemainingMinutes` and the game reports "closed". |
| `g. Input` | `Assembly-CSharp.dll` | Calls `PortInput.Update()` before `InputManager.UpdateTouchPanel()` in `Main.GameMain::Update`; replaces `DebugInput::GetKey` body with `PortInput.GetKey`; routes the on/off/on filters in `GameInputLog::KillOnOffOn` and `JvsSwitch::Execute` through `PortInput.Chatter` | Feeds Android touches (and optional external sub-frame input) into the dummy touch panel and maps ring/Select keys via `PortRuntime`. |
| `h. Entry timer` | `Assembly-CSharp.dll` | `ConfirmEntry`'s unused-button lambdas `<StateUpdate>b__7_1`/`<StateUpdate>b__7_2` return `false` | The entry screen treats every ring button except its two on-screen choices (guest = Button04/A4, access-code = Button07/A7) as an operator hurry-up: tap = −30 s, 200 ms hold = 50× timer speed. With touch→button mirroring, any exploratory rim touch craters the 90 s timer. A phone has no operator hurry-up. |
| `i. XmlSerializer cache` | `Assembly-CSharp.dll` | The one `new XmlSerializer(Type)` in `Manager.DataManager::Deserialize<T>` becomes `PortXml.Serializer(Type)` (cached per type, per thread) | Boot deserializes ~17.8k data files. IL2CPP's unityaot `System.Xml` has no mapping cache, so each file paid a full reflection import; caching cut the Tab S7 data load from ~180 s to ~134 s. Harmless on Mono, which already caches. |
| `j. Network` | `Assembly-CSharp.dll` | `OperationManager::CheckAuth_Proc` drops its `"https://" +` prefix; `NetHttpClient::Create` treats `isTrueDll` as true and leaves `ServerCertificateValidationCallback` null | ALL.Net servers return a full `http://` title-server URI. `Create` blanked the URL unless `Plugins/Cake.dll` hashed to the shipped value (ours is `libCake.so`) and pinned the official certificate. Same as AquaMai's `FixCheckAuth` / Cake hash bypass / `restoreCertificateValidation`. |
| `c. NormalizePe` | `Assembly-CSharp.dll` | Emits AnyCPU IL-only: `Architecture = I386`, `Attributes = ILOnly`, clears `Required32Bit`/`Preferred32Bit` | The shipped `Assembly-CSharp.dll` is an x64 PE32+ image with COR20 flags `0x0` (machine `0x8664`). Cecil can read it, but the Android Mono player needs a normal AnyCPU IL-only image (machine `0x14c`, COR flags `0x1`). |

At startup, `AssetManager.Initialize` calls `PortBoot.LoadBundles`, which loads the image bundles in the background instead of holding the boot screen. `AssetBundleManager.LoadAsset` looks bundles up through `PortBoot.HasBundle`, which immediately loads any bundle the game needs early, along with its dependencies. Unity's loading priority is raised until the warning screen. `PortBoot.WarningDone` ends that screen after one second, and the four fixed two-second startup waits are set to zero. `DataManager.AddLoadTask` creates its 16 threads through `PortLoad.CreateWorker` so at most four loaders compete for storage at once. The game still starts and tracks each thread. `DataManager.Deserialize` loads each XML file through `PortXml.Load`. When the data folder is outside the app's own storage, `PortCache` serves the first data load of each launch from `Android/data/<package>/cache/xml`: copies of the XML files plus the recorded `Directory.Exists`/`GetFiles` results, saved when the last worker exits. Each file system call on an SD card costs milliseconds in Android's FUSE daemon, so a valid cache skips nearly all card access. The cache is rebuilt when the build, data folder, or any entry in the top two levels of `StreamingAssets` (for example `A000/music`) changes size or timestamp. Edits deeper down, such as replacing a single `Music.xml`, need **Clear cache** in Android's app settings. Unreadable copies and cache errors fall back to the card. The movie, sound and image bundle listings in `OptionDataManager` use the same recorded results. `DLMusicScoreManager.ExistsMusicScore` checks chart files through `PortFs.ChartExists`, which saves each result (found or missing) in the same cache folder. Verification checks these replacements.

While those workers are loading data, the overlay limits rendering to 30 FPS (or a lower user cap). It applies the latest menu choice again when the last worker exits. The saved graphics settings stay unchanged.

`PortRuntime.dll` (built from `src/PortRuntime`) is copied next to the patched
assemblies. On Android it returns `<root>/StreamingAssets` / `<root>` where root
is the first existing of `MAIMAI_PORT_ROOT`, `/sdcard/Android/data/<Application.identifier>/files/game`,
or `persistentDataPath + "/game"`. On any other platform it returns the original
Unity values, so the same patched DLLs still run on PC.

The PortRuntime reference is added with `module.ImportReference` (proper
`AssemblyRef` entry); the assembly name/version of the patched DLLs is preserved.
There is no strong-name signing in this install.

### Call-site counts

Counts are IL call instructions, not metadata rows. The game has exactly one
`MemberRef` per `Application` getter, but many call instructions:

| Sites | Assembly | Getter |
|---|---|---|
| 10 | `Assembly-CSharp.dll` | `get_streamingAssetsPath` |
| 18 | `Assembly-CSharp.dll` | `get_dataPath` |
| 1 | `Assembly-CSharp-firstpass.dll` | `get_streamingAssetsPath` |

In firstpass, CRI code calls its own `CriWare::get_streamingAssetsPath()` wrapper;
only that wrapper calls `Application` directly, so the single replacement there
redirects all CRI users. Replacing only one call in `Assembly-CSharp` would leave
nine `jar:` call sites behind, which is why all of them are patched. Each patch
still asserts its exact count and exits non-zero on drift.

## Build

```powershell
# PortRuntime references the game's UnityEngine.CoreModule.dll (Private=false, never copied)
dotnet build "D:\Games\maimai165\android-port\src\PortRuntime\PortRuntime.csproj" -c Release

dotnet build "D:\Games\maimai165\android-port\tools\ILPatcher\ILPatcher.csproj" -c Release
```

`PortRuntime.csproj` defaults `GameManagedDir` to this install; override with
`-p:GameManagedDir=<path>` for another one.

## Run

```powershell
# Add --no-force-log before the paths to leave Unity logging at the game's default.
dotnet "D:\Games\maimai165\android-port\tools\ILPatcher\bin\Release\net10.0\ILPatcher.dll" `
  "D:\Games\maimai165\maimai DX CiRCLE PLUS (SDEZ 1.65)\Package\Sinmai_Data\Managed" `
  "D:\Games\maimai165\android-port\work\patched-managed" `
  "D:\Games\maimai165\android-port\src\PortRuntime\bin\Release\net472\PortRuntime.dll"
```

Output:

```
Assembly-CSharp.dll: streamingAssetsPath=10, dataPath=18
Assembly-CSharp.dll: written as AnyCPU IL-only
Assembly-CSharp-firstpass.dll: streamingAssetsPath=1
copied PortRuntime.dll -> D:\Games\maimai165\android-port\work\patched-managed
```

## Verify

```powershell
dotnet "D:\Games\maimai165\android-port\tools\ILPatcher\bin\Release\net10.0\ILPatcher.dll" `
  --verify "D:\Games\maimai165\android-port\work\patched-managed"
```

Output:

```
Assembly-CSharp-firstpass.dll: methods=1807, unity.streaming=0, unity.data=0, port.streaming=1, port.data=0
Assembly-CSharp.dll: methods=22961, unity.streaming=0, unity.data=0, port.streaming=10, port.data=18
PortRuntime.dll: methods=4, unity.streaming=1, unity.data=1, port.streaming=0, port.data=0
PE Assembly-CSharp.dll: machine=0x14c, corflags=0x1 (ILONLY, AnyCPU)
OK: 3 assemblies loaded, 23572 method bodies read; patches verified. ILVerify not installed, skipped.
```

`--verify` checks: every DLL in the output dir loads with Cecil and every method
body is readable; zero remaining `Application.get_streamingAssetsPath` /
`get_dataPath` calls in the patched assemblies; the exact PortPaths call counts;
`Config::initialize` (`PortPaths.Init`, removed `IniFile.clear()`, `PortPaths.AfterConfig`);
`MaintenanceTimer::Execute` early `ret`; `PortInput.Update` / `PortInput.GetKey`
hooks; the patched `ConfirmEntry` skip-lambda bodies; Unity logging patch state;
and the PE machine/COR20 flags of `Assembly-CSharp.dll`
read from the raw PE header (not just Cecil's view). `ILVerify` is not installed, so that
optional check is skipped.

## Output files

Only changed assemblies plus runtime support are written:

```
work/patched-managed/
  Assembly-CSharp.dll
  Assembly-CSharp-firstpass.dll
  PortRuntime.dll
```

## Future patches

Add each one as a separate method in `Program.cs` (with its own expected count
and verify assertion) and call it from `Patch`:

- Cake / RemoveEncryption
- hardware method stubs
- screen resolution
