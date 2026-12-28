# Assemble a sideloadable APK from the stock Unity 2018.4.7f1 Android player + our converted data, without
# the Unity editor or Gradle. Mono ARMv7 variant (the bring-up target in the plan).
#   pwsh tools\assemble_apk.ps1 [-Package <game Package dir>] [-Out work\apk\maimai-port.apk]
# Inputs (all produced by other tools, never read from the game folder directly except Managed BCL DLLs):
#   work\apk-data\Data        tools/retarget_data.py
#   work\patched-managed      tools/ILPatcher
#   src\AMDaemonFake build    dotnet build -c Release
#   work\out\armeabi-v7a      tools/build_native.ps1
# The APK contains user-supplied game files: it is for the owner's device only, never distribute it.
param(
    [string]$Package = "$PSScriptRoot\..\..\maimai DX CiRCLE PLUS (SDEZ 1.65)\Package",
    [string]$Out = "$PSScriptRoot\..\work\apk\maimai-port.apk",
    [string]$AppId = 'com.purindev.dxroid',
    [string]$Abi = 'armeabi-v7a',
    [switch]$Astc, # experimental: requires GL_KHR_texture_compression_astc_ldr
    [ValidateSet('mono', 'il2cpp')][string]$Backend = 'mono'  # il2cpp needs tools/build_il2cpp.ps1 first; no mods
)
$ErrorActionPreference = 'Stop'
$version = [version]'0.5.1.2'  # Revision identifies a build of the same game runtime.
$root = (Resolve-Path "$PSScriptRoot\..").Path
$unity = (Resolve-Path -LiteralPath "$root\work\unity-android\`$INSTDIR`$_59_").Path
$var = "$unity\Variations\$Backend\Release"
$bt = "$root\work\android-sdk\build-tools\34.0.0"
$jar = "$root\work\android-sdk\platforms\android-30\android.jar"   # API 30: All files access settings page
$stage = "$root\work\apk\stage"
$Package = (Resolve-Path $Package).Path
if ($stage.StartsWith($Package, 'OrdinalIgnoreCase')) { throw 'staging must be outside the game folder' }

$inputs = @("$root\work\apk-data\Data\level0", "$root\work\out\$Abi\libcri_ware_unity.so")
if ($Backend -eq 'mono') {
    $inputs += "$root\work\patched-managed\Assembly-CSharp.dll", "$root\src\AMDaemonFake\bin\Release\net472\AMDaemon.NET.dll"
} else {
    $inputs += "$root\work\il2cpp-out\$Abi\libil2cpp.so", "$root\work\il2cpp-out\$Abi\data\Metadata\global-metadata.dat"
}
foreach ($p in $inputs) {
    if (-not (Test-Path -LiteralPath $p)) { throw "missing input: $p" }
}

Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
$data = "$stage\assets\bin\Data"
New-Item -ItemType Directory -Force "$data\Managed", "$stage\lib\$Abi", "$stage\res" | Out-Null

# 1. Data: retargeted serialized files + Android engine resources.
Copy-Item "$root\work\apk-data\Data\*" $data -Recurse
uv run --script "$root\tools\cabinet.py" "$Package\Sinmai_Data\resources.assets" "$stage\assets\cabinet"
if ($LASTEXITCODE) { throw 'Cabinet artwork generation failed' }
if ($Astc) {
    uv run --script "$root\tools\stage_astc.py"
    if ($LASTEXITCODE) { throw 'ASTC texture conversion failed' }
}
Copy-Item -LiteralPath "$unity\Data\unity default resources" "$data\unity default resources"

if ($Backend -eq 'mono') {
    # 2. Managed: game BCL/Unity DLLs (copied from the game, read-only), Unity's Android engine modules
    #    overriding the Windows ones, then our patched/fake assemblies on top.
    Copy-Item "$Package\Sinmai_Data\Managed\*.dll" "$data\Managed"
    Copy-Item "$unity\Variations\mono\Managed\*.dll" "$data\Managed" -Force
    Copy-Item "$root\work\patched-managed\*.dll" "$data\Managed" -Force
    Copy-Item "$root\src\AMDaemonFake\bin\Release\net472\AMDaemon.NET.dll" "$data\Managed" -Force
    # System.Drawing: replace the stock GDI+ assembly with our managed stub. The stock one
    # needs libgdiplus.so, which Android does not have, and Color statics die at first use
    # (MelonLoader's logger). The game itself never uses System.Drawing.
    $sdStub = "$root\src\SDStub\bin\Release\net472\System.Drawing.dll"
    if (!(Test-Path $sdStub)) { throw "System.Drawing stub not built: $sdStub (dotnet build src\SDStub\System.Drawing.csproj -c Release)" }
    Copy-Item $sdStub "$data\Managed\System.Drawing.dll" -Force
    # Mono runtime config (machine.config etc.), taken from the game's own MonoBleedingEdge.
    Copy-Item "$Package\MonoBleedingEdge\etc" "$data\Managed\etc" -Recurse
} else {
    # 2. IL2CPP: no managed DLLs. The converter's data folder is the Managed folder
    #    (Metadata/global-metadata.dat, BCL resources, mono etc config).
    Copy-Item "$root\work\il2cpp-out\$Abi\data\*" "$data\Managed" -Recurse
}

# 3. Native libs: Unity player (+ Mono for the mono backend), then our shims.
Copy-Item "$var\Libs\$Abi\*.so" "$stage\lib\$Abi"
if ($Backend -eq 'mono') {
    Copy-Item "$var\MonoLibs\$Abi\*.so" "$stage\lib\$Abi"
} else {
    Copy-Item "$root\work\il2cpp-out\$Abi\libil2cpp.so" "$stage\lib\$Abi"
}
Copy-Item "$root\work\out\$Abi\*.so" "$stage\lib\$Abi"

# 4. Java: Unity classes.jar (already contains UnityPlayerActivity) + our data-folder launcher -> classes.dex
$jcls = "$root\work\apk\launcher-classes"; Remove-Item -Recurse -Force $jcls -ErrorAction SilentlyContinue
# -parameters: without names, JDK 24 javac writes nameless MethodParameters for inner-class ctors and d8 8.2.2 crashes (NPE)
javac --release 8 -nowarn -parameters -cp "$jar;$var\Classes\classes.jar" -d $jcls (Get-ChildItem "$root\src\launcher" -Recurse -Filter *.java).FullName
if ($LASTEXITCODE) { throw 'javac failed' }
& "$bt\d8.bat" --release --min-api 26 --lib $jar --output $stage "$var\Classes\classes.jar" (Get-ChildItem $jcls -Recurse -Filter *.class).FullName
if ($LASTEXITCODE) { throw 'd8 failed' }

# 5. Manifest + resources
$res = "$root\work\apk\res"; Remove-Item -Recurse -Force $res -ErrorAction SilentlyContinue
Copy-Item -LiteralPath "$unity\Apk\res" $res -Recurse
Copy-Item "$root\src\launcher\res\*" $res -Recurse -Force  # our app icon over Unity's
(Get-Content "$res\values\strings.xml" -Raw).Replace('Unity Player', 'DXRoid') | Set-Content "$res\values\strings.xml"
$manifest = "$root\work\apk\AndroidManifest.xml"
@"
<?xml version="1.0" encoding="utf-8"?>
<manifest xmlns:android="http://schemas.android.com/apk/res/android" package="$AppId" android:installLocation="auto">
  <uses-sdk android:minSdkVersion="26" android:targetSdkVersion="30" />
  <uses-feature android:glEsVersion="0x00030000" />
  <uses-permission android:name="android.permission.INTERNET" />
  <uses-permission android:name="android.permission.READ_EXTERNAL_STORAGE" />
  <uses-permission android:name="android.permission.WRITE_EXTERNAL_STORAGE" />
  <uses-permission android:name="android.permission.MANAGE_EXTERNAL_STORAGE" />
  <application android:theme="@style/UnityThemeSelector" android:icon="@mipmap/app_icon" android:label="@string/app_name"
      android:extractNativeLibs="true" android:isGame="true" android:requestLegacyExternalStorage="true">
    <activity android:name="dxroid.LauncherActivity" android:exported="true" android:screenOrientation="portrait">
      <intent-filter>
        <action android:name="android.intent.action.MAIN" />
        <category android:name="android.intent.category.LAUNCHER" />
      </intent-filter>
    </activity>
    <activity android:name="dxroid.GameActivity" android:screenOrientation="fullUser"
        android:configChanges="mcc|mnc|locale|touchscreen|keyboard|keyboardHidden|navigation|orientation|screenLayout|uiMode|screenSize|smallestScreenSize|fontScale|layoutDirection|density"
        android:launchMode="singleTask" android:exported="true">
      <meta-data android:name="unityplayer.UnityActivity" android:value="true" />
    </activity>
    <activity android:name="dxroid.RestartActivity" android:process=":restart" android:exported="false"
        android:theme="@android:style/Theme.Translucent.NoTitleBar" android:noHistory="true" android:excludeFromRecents="true" />
  </application>
</manifest>
"@ | Set-Content $manifest -Encoding utf8
$flat = "$root\work\apk\res.zip"
& "$bt\aapt2.exe" compile --dir $res -o $flat; if ($LASTEXITCODE) { throw 'aapt2 compile failed' }
$base = "$root\work\apk\base.apk"
$versionName = $version.ToString(3)
if ($version.Revision -gt 0) { $versionName += " Build $($version.Revision)" }
& "$bt\aapt2.exe" link -o $base -I $jar --manifest $manifest $flat --auto-add-overlay --version-name $versionName --version-code ($version.Major * 10000 + $version.Minor * 100 + $version.Build); if ($LASTEXITCODE) { throw 'aapt2 link failed' }

# 6. Add dex/assets/lib (assets stored uncompressed so Unity can mmap them), align, sign.
$unsigned = "$root\work\apk\unsigned.apk"
Copy-Item $base $unsigned -Force
Push-Location $stage
try {
    7z a -tzip -mx=0 $unsigned assets | Out-Null
    7z a -tzip -mx=5 $unsigned classes.dex lib | Out-Null
} finally { Pop-Location }
$aligned = "$root\work\apk\aligned.apk"
& "$bt\zipalign.exe" -f -p 16 $unsigned $aligned; if ($LASTEXITCODE) { throw 'zipalign failed' }
$ks = "$root\work\apk\debug.keystore"
if (-not (Test-Path $ks)) {
    $keytool = (Get-ChildItem "$env:ProgramFiles\Java\*\bin\keytool.exe", "$unity\Tools\OpenJDK\Windows\bin\keytool.exe" -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
    & $keytool -genkeypair -keystore $ks -storepass android -keypass android -alias port -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=maimai-port' 2>&1 | Out-Null
}
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
& "$bt\apksigner.bat" sign --ks $ks --ks-pass pass:android --key-pass pass:android --out $Out $aligned; if ($LASTEXITCODE) { throw 'apksigner failed' }
& "$bt\apksigner.bat" verify $Out; if ($LASTEXITCODE) { throw 'apksigner verify failed' }
"APK: $Out ($([math]::Round((Get-Item $Out).Length / 1MB)) MB)"
