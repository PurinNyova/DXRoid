# Record a whole play session on the device itself, so Wi-Fi drops lose nothing.
#   pwsh tools\loadtime\session.ps1 start          start recording, then play normally from the launcher
#   pwsh tools\loadtime\session.ps1 pull <label>   stop recording and save work\loadtime\<label>.log
# Pull before closing the game. Restarting the device stops the recording.
param([Parameter(Mandatory)][ValidateSet('start', 'pull')][string]$Action, [ValidatePattern('^\w+$')][string]$Label, [string]$Serial)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$adb = "$root\work\android-sdk\platform-tools\adb.exe"
$device = @(if ($Serial) { '-s', $Serial })
$file = '/data/local/tmp/dxload.log'
function sh($cmd) { $o = & $adb @device shell $cmd; if ($LASTEXITCODE) { throw "adb failed: $cmd" }; $o }

$kill = "pkill -f '^logcat.*dxload[.]log' || true"
if ($Action -eq 'start') {
    sh $kill
    sh "rm -f $file; now=`$(date +%s.%3N); setsid nohup logcat -b main,system,crash -T `$now -v epoch -f $file -e 'DX[A-Z]+[ |]|Exception|Fatal signal|backtrace|#[0-9]+ pc|ActivityTaskManager: (START|Displayed).*com[.]purindev[.]dxroid' >/dev/null 2>&1 </dev/null & sleep 1; pgrep -fl '^logcat.*dxload[.]log'"
} else {
    if (!$Label) { throw 'label required' }
    New-Item -ItemType Directory -Force "$root\work\loadtime" | Out-Null
    $log = "$root\work\loadtime\$Label.log"
    if (Test-Path $log) { throw "log exists: $log" }
    # logcat -f writes 4 KB blocks: pad past one so the session's last lines reach the file.
    sh "for i in `$(seq 1 80); do log -t Unity 'DXPAD |xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx'; done; sleep 2"
    sh $kill
    & $adb @device pull $file $log
    if ($LASTEXITCODE) { throw 'pull failed' }
    '{0} lines' -f (Get-Content $log).Count
}
