# Build an ARM64 IL2CPP APK with load-time markers (Probe.cs). See README.md in this folder.
#   pwsh tools\loadtime\build.ps1 [-Package <game Package dir>] [-Astc] [-Out work\apk\dxroid-loadtime.apk]
# Needs one finished tools\build_all.ps1 run with the arm64 target.
param(
    [string]$Package = "$PSScriptRoot\..\..\..\maimai DX CiRCLE PLUS (SDEZ 1.65)\Package",
    [string]$Out = "$PSScriptRoot\..\..\work\apk\dxroid-loadtime.apk",
    [switch]$Astc
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot\..\local_tools.ps1"
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$Package = (Resolve-Path -LiteralPath $Package).Path
$managed = "$Package\Sinmai_Data\Managed"
$patched = "$root\work\patched-managed"

# 1. PortRuntime plus Probe.cs, built from a copy so src\ stays clean.
$project = "$root\work\loadtime\PortRuntime"
Remove-Item $project -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $project | Out-Null
Copy-Item "$root\src\PortRuntime\*.cs", "$root\src\PortRuntime\*.csproj", "$PSScriptRoot\Probe.cs" $project
dotnet build $project -c Release -v q "-p:GameManagedDir=$managed"
dotnet build "$root\tools\ILPatcher" -c Release -v q
$patcher = "$root\tools\ILPatcher\bin\Release\net10.0"
& "$patcher\ILPatcher.exe" $managed $patched "$project\bin\Release\net472\PortRuntime.dll"

# 2. Hook the patched game DLL.
Add-Type -Path "$patcher\Mono.Cecil.dll", "$patcher\Mono.Cecil.Rocks.dll"
$ops = [Mono.Cecil.Cil.OpCodes]
$reader = [Mono.Cecil.ReaderParameters]::new()
$reader.InMemory = $true
$reader.AssemblyResolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
$reader.AssemblyResolver.AddSearchDirectory($managed)
$reader.AssemblyResolver.AddSearchDirectory($patched)
$game = [Mono.Cecil.ModuleDefinition]::ReadModule("$patched\Assembly-CSharp.dll", $reader)
$port = [Mono.Cecil.ModuleDefinition]::ReadModule("$patched\PortRuntime.dll", $reader)
$probe = $port.GetType('PortRuntime.Probe')
function Hook($name) { $game.ImportReference($probe.Methods.Where({ $_.Name -eq $name })[0]) }
function Method($type, $name) { $game.GetType($type).Methods.Where({ $_.Name -eq $name })[0] }
function Prepend($method, $name, [switch]$FirstArgument) {
    $il = $method.Body.GetILProcessor()
    $first = $method.Body.Instructions[0]
    if ($FirstArgument) { $il.InsertBefore($first, $il.Create($ops::Ldarg_1)) }
    $il.InsertBefore($first, $il.Create($ops::Call, (Hook $name)))
}
function Expect($actual, $expected, $what) { if ($actual -ne $expected) { throw "${what}: expected $expected, found $actual" } }

Prepend (Method 'Main.GameMain' 'Update') 'Frame'
Prepend (Method 'Manager.DataManager' 'Load') 'DataBegin'
Prepend (Method 'Manager.ProcessManager' 'AddProcess') 'Added' -FirstArgument
Prepend (Method 'Manager.ProcessManager' 'ReleaseProcess') 'Released' -FirstArgument

$count = @{ PowerOn = 0; Startup = 0; life = 0; res = 0; gc = 0 }
foreach ($screen in 'PowerOn', 'Startup') {
    foreach ($method in $game.GetType("Process.${screen}Process").Methods) {
        $stores = @($method.Body.Instructions.Where({ $_.OpCode.Code -eq 'Stfld' -and $_.Operand.Name -eq '_state' }))
        if (!$stores) { continue }
        # The extra instructions can push short branches out of range.
        [Mono.Cecil.Rocks.MethodBodyRocks]::SimplifyMacros($method.Body)
        $il = $method.Body.GetILProcessor()
        foreach ($store in $stores) {
            $il.InsertBefore($store, $il.Create($ops::Dup))
            $il.InsertBefore($store, $il.Create($ops::Call, (Hook $screen)))
            $count[$screen]++
        }
        [Mono.Cecil.Rocks.MethodBodyRocks]::OptimizeMacros($method.Body)
    }
}

$asset = Method 'AssetBundleManager' 'LoadAsset'
$il = $asset.Body.GetILProcessor()
foreach ($ret in @($asset.Body.Instructions.Where({ $_.OpCode.Code -eq 'Ret' }))) {
    # Turn the old ret into the call, so branches to it still pass through.
    $ret.OpCode = $ops::Call
    $ret.Operand = Hook 'AssetOut'
    $il.InsertAfter($ret, $il.Create($ops::Ret))
}
Prepend $asset 'AssetIn'

$res = Hook 'Res'
$collect = Hook 'Collect'
$life = @{}
foreach ($name in 'OnStart', 'OnRelease', 'OnUpdate', 'OnLateUpdate') { $life[$name] = Hook $name }
foreach ($type in $game.GetTypes()) {
    foreach ($method in $type.Methods) {
        if (!$method.HasBody) { continue }
        foreach ($i in $method.Body.Instructions) {
            $target = $i.Operand
            if ($target -isnot [Mono.Cecil.MethodReference]) { continue }
            if ($type.Name -eq 'ProcessManager' -and $i.OpCode.Code -eq 'Callvirt' -and $target.DeclaringType.FullName -eq 'Process.ProcessBase' -and $life[$target.Name]) {
                $i.OpCode = $ops::Call
                $i.Operand = $life[$target.Name]
                $count.life++
            } elseif ($target.DeclaringType.FullName -eq 'UnityEngine.Resources' -and $target.Name -eq 'Load' -and $target -is [Mono.Cecil.GenericInstanceMethod]) {
                $generic = [Mono.Cecil.GenericInstanceMethod]::new($res)
                $generic.GenericArguments.Add($target.GenericArguments[0])
                $i.Operand = $generic
                $count.res++
            } elseif ($target.FullName -eq 'System.Void System.GC::Collect()') {
                $i.Operand = $collect
                $count.gc++
            }
        }
    }
}
Expect $count.PowerOn 10 'PowerOnProcess state changes'
Expect $count.Startup 19 'StartupProcess state changes'
Expect $count.life 6 'ProcessManager screen calls'
Expect $count.res 347 'Resources.Load<T> calls'
Expect $count.gc 8 'GC.Collect calls'
$game.Write("$patched\Assembly-CSharp.dll")
$game.Dispose()
$port.Dispose()
& "$patcher\ILPatcher.exe" --verify $patched | Select-Object -Last 1

# 3. IL2CPP and APK.
$textureArgs = @(if ($Astc) { '-Astc' })
pwsh -NoProfile -File "$root\tools\build_il2cpp.ps1" -Package $Package
pwsh -NoProfile -File "$root\tools\assemble_apk.ps1" -Package $Package -Backend il2cpp -Abi arm64-v8a -Out $Out @textureArgs
Write-Host 'work\patched-managed and work\il2cpp-out now contain timing hooks. Run tools\build_all.ps1 before making a normal APK.' -ForegroundColor Yellow
