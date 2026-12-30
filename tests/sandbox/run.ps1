# Tests the built installer inside Windows Sandbox: a throwaway Windows without network.
# The host shares the installer read-only and receives a log. Nothing is installed on the host.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe")) { throw 'Windows Sandbox is not turned on.' }
if (-not (Test-Path "$root\out\*-setup.exe")) { throw 'Run installer\build.ps1 first.' }
$share = "$root\out\sandbox"; $results = "$share\results"
if (Test-Path $share) { Remove-Item $share -Recurse -Force }
New-Item "$share\build", $results -ItemType Directory | Out-Null
Copy-Item "$root\out\*-setup.exe", "$PSScriptRoot\inside.ps1" "$share\build"
@"
<Configuration>
  <Networking>Disable</Networking><VGpu>Disable</VGpu><ClipboardRedirection>Disable</ClipboardRedirection>
  <AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput><PrinterRedirection>Disable</PrinterRedirection>
  <MappedFolders>
    <MappedFolder><HostFolder>$share\build</HostFolder><SandboxFolder>C:\build</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$results</HostFolder><SandboxFolder>C:\results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\build\inside.ps1</Command></LogonCommand>
</Configuration>
"@ | Set-Content "$share\test.wsb" -Encoding utf8
Start-Process "$env:SystemRoot\System32\WindowsSandbox.exe" "`"$share\test.wsb`""
$end = (Get-Date).AddMinutes(8)
while (-not (Test-Path "$results\done.txt") -and (Get-Date) -lt $end) { Start-Sleep 2 }
if (Test-Path "$results\log.txt") { Get-Content "$results\log.txt" -Encoding utf8 }
if (-not (Test-Path "$results\done.txt")) { throw 'The sandbox did not finish in time.' }
Get-Content "$results\done.txt"
if ((Get-Content "$results\done.txt") -ne '0 failed') { exit 1 }
