# Time one launch of the load-time build: from start to the attract screen with every bundle loaded.
#   pwsh tools\loadtime\run.ps1 <label> [-Stop] [-Serial <adb serial>]
# Saves markers to work\loadtime\<label>.log and the full log to <label>-full.txt. -Stop closes the game afterwards.
param([Parameter(Mandatory)][ValidatePattern('^\w+$')][string]$Label, [switch]$Stop, [string]$Serial)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$adb = "$root\work\android-sdk\platform-tools\adb.exe"
$device = @(if ($Serial) { '-s', $Serial })
$pkg = 'com.maimaiport.sdez'
function sh($cmd) { $o = & $adb @device shell $cmd; if ($LASTEXITCODE) { throw "adb failed: $cmd" }; $o }

New-Item -ItemType Directory -Force "$root\work\loadtime" | Out-Null
$log = "$root\work\loadtime\$Label.log"
if (Test-Path $log) { throw "log exists: $log" }
# The game cannot start behind the lock screen.
$screen = (sh 'dumpsys window | grep isKeyguardShowing; dumpsys power | grep mWakefulness=') -join ' '
if ($screen -match 'isKeyguardShowing=true' -or $screen -notmatch 'mWakefulness=Awake') { throw 'unlock the device and keep its screen on' }

sh "am force-stop $pkg"
$start = sh 'date +%s.%3N'
sh "am start -W -n $pkg/dxroid.GameActivity" | Out-Null
$id = sh "pidof $pkg"
"run=$Label start=$start $((sh 'dumpsys battery | grep temperature:').Trim())" | Set-Content $log
# Ends at DXREADY, a crash, or after 8 minutes (LOGCAT_EXIT=124). The [Y] keeps logcat from matching its own command line.
& $adb @device shell "timeout 480 logcat -T $start --pid=$id -v epoch -m 1 --print -e 'DXREAD[Y]|Fatal signa[l]|FATAL EXCEPTIO[N]' Unity:I libc:F AndroidRuntime:E '*:S' 2>&1; echo LOGCAT_EXIT=`$?" |
    Where-Object { $_ -match 'DX[A-Z]+ |Exception|Fatal signal|LOGCAT_EXIT|PortCache' } | Add-Content $log
sh "logcat -d --pid=$id -v epoch" | Set-Content "$root\work\loadtime\$Label-full.txt"
if ($Stop) { sh "am force-stop $pkg" }
Get-Content $log | ForEach-Object {
    if ($_ -match '^\s*(\d+\.\d+)\s+\d+\s+\d+ \w \w+\s*: (.*)$') { '{0,7:F2}s  {1}' -f ([double]$Matches[1] - [double]$start), $Matches[2] } else { $_ }
}
