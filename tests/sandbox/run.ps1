# Tests the built installer inside Windows Sandbox: a throwaway Windows.
# The host shares the installer read-only and receives a log. Nothing is installed on the host.
# Uses a sandbox that is already open and leaves it open. Otherwise starts one without network and closes it.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
if (-not (Get-Command wsb -ErrorAction SilentlyContinue)) { throw 'Turn on Windows Sandbox and open it once, so that it updates.' }
if (-not (Test-Path "$root\out\*-setup.exe")) { throw 'Run installer\build.ps1 first.' }

$inside = "C:\test$(Get-Date -Format HHmmss)"
$run = "$PSScriptRoot\runs\$(Get-Date -Format HHmmss)"; $build = "$run\build"; $results = "$run\results"
New-Item $build, $results -ItemType Directory | Out-Null
Copy-Item "$root\out\*-setup.exe", "$PSScriptRoot\inside.ps1" $build

$id = (wsb list --raw | Out-String | ConvertFrom-Json).WindowsSandboxEnvironments | Select-Object -First 1 -ExpandProperty Id
$mine = -not $id
if ($mine) {
    $id = (wsb start --raw --config '<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection></Configuration>' | Out-String | ConvertFrom-Json).Id
    wsb connect --id $id | Out-Null # signs in, which running a command needs
    Start-Sleep 5
}
try {
    wsb share --id $id --host-path $build --sandbox-path $inside
    wsb share --id $id --host-path $results --sandbox-path "$inside-results" --allow-write
    Start-Process wsb "exec --id $id --run-as ExistingLogin --command `"powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File $inside\inside.ps1`"" -WindowStyle Hidden
    $end = (Get-Date).AddMinutes(8)
    while (-not (Test-Path "$results\done.txt") -and (Get-Date) -lt $end) { Start-Sleep 2 }
    if (Test-Path "$results\log.txt") { Get-Content "$results\log.txt" -Encoding utf8 }
    if (-not (Test-Path "$results\done.txt")) { throw 'The sandbox did not finish in time.' }
    Get-Content "$results\done.txt"
    if ((Get-Content "$results\done.txt") -ne '0 failed') { exit 1 }
}
finally { if ($mine) { wsb stop --id $id | Out-Null } }
