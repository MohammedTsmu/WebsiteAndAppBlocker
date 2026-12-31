# Tests the built installer inside Windows Sandbox: a throwaway Windows.
# The host shares the installer read-only and receives a log. Nothing is installed on the host.
# Uses a sandbox that is already open and leaves it open. Otherwise starts one without network and closes it.
# -Test upgrade -Extra <folder with the version 1 msi> tests the move from version 1.
# -Test update -Extra <folder with the previous version 2 setup> tests an update in the middle of a lock.
# -Test habits tests the first questions, the pause, the plan, "starts tomorrow" and the review.
# -Test sounds listens to what the program plays, and to what it must not.
# -Test features tests rounds, daily limits, and blocking inside the browser.
param([string]$Test = 'inside', [string]$Extra)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
if (-not (Get-Command wsb -ErrorAction SilentlyContinue)) { throw 'Turn on Windows Sandbox and open it once, so that it updates.' }
if (-not (Test-Path "$root\out\*-setup.exe")) { throw 'Run installer\build.ps1 first.' }

$inside = "C:\test$(Get-Date -Format HHmmss)"
$run = "$PSScriptRoot\runs\$(Get-Date -Format HHmmss)"; $build = "$run\build"; $results = "$run\results"
New-Item $build, $results -ItemType Directory | Out-Null
Copy-Item "$root\out\*-setup.exe", "$PSScriptRoot\common.ps1", "$PSScriptRoot\$Test.ps1" $build
if ($Extra) {
    Get-ChildItem "$Extra\*.msi" | ForEach-Object { Copy-Item $_.FullName "$build\v1.msi" }
    Get-ChildItem "$Extra\*.exe" | ForEach-Object { Copy-Item $_.FullName "$build\previous.exe" }
}

$id = (wsb list --raw | Out-String | ConvertFrom-Json).WindowsSandboxEnvironments | Select-Object -First 1 -ExpandProperty Id
$mine = -not $id
if ($mine) {
    $id = (wsb start --raw --config '<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection></Configuration>' | Out-String | ConvertFrom-Json).Id
    Start-Process wsb "connect --id $id" -WindowStyle Hidden # signs in, which running a command needs. Waiting for it would wait until the window closes.
    Start-Sleep 5
}
try {
    # A new sandbox may still be starting, and then a share is lost without a word. So look for it from the inside.
    $ready = $false
    for ($i = 0; $i -lt 20 -and -not $ready; $i++) {
        wsb share --id $id --host-path $build --sandbox-path $inside | Out-Null
        wsb share --id $id --host-path $results --sandbox-path "$inside-results" --allow-write | Out-Null
        $ready = "$(wsb exec --id $id --run-as ExistingLogin --command "cmd /c if exist $inside\common.ps1 (if exist $inside-results\ (exit 5))")" -match 'code: 5'
        if (-not $ready) { Start-Sleep 5 }
    }
    if (-not $ready) { throw 'The sandbox did not receive the test files.' }
    Start-Process wsb "exec --id $id --run-as ExistingLogin --command `"powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File $inside\$Test.ps1`"" -WindowStyle Hidden
    $end = (Get-Date).AddMinutes(20)
    while (-not (Test-Path "$results\done.txt") -and (Get-Date) -lt $end) { Start-Sleep 2 }
    if (Test-Path "$results\log.txt") { Get-Content "$results\log.txt" -Encoding utf8 }
    if (-not (Test-Path "$results\done.txt")) { throw 'The sandbox did not finish in time.' }
    Get-Content "$results\done.txt"
    if ((Get-Content "$results\done.txt") -ne '0 failed') { exit 1 }
}
finally { if ($mine) { wsb stop --id $id | Out-Null } }
