# Dot-source to put the portable tools from tools\fetch_toolchain.ps1 (work\...) first on PATH.
$w = (Resolve-Path "$PSScriptRoot\..").Path + '\work'
foreach ($d in "$w\android-sdk\cmake\3.22.1\bin", "$w\uv", "$w\dotnet", "$w\jdk\bin", "$w\7zip", "$w\pwsh") {
    if (Test-Path $d) { $env:PATH = "$d;$env:PATH" }
}
if (Test-Path "$w\jdk") { $env:JAVA_HOME = "$w\jdk" }
if (Test-Path "$w\dotnet") { $env:DOTNET_ROOT = "$w\dotnet" }
