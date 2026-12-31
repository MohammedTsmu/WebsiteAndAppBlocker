# Tests, publishes, and packs the installer into out\. Installs nothing.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'out'
$version = ([xml](Get-Content "$root\Directory.Build.props")).SelectSingleNode('//Version').InnerText
if (-not (Test-Path "$root\src\Locker.App\Assets\lock.wav")) { Write-Warning 'No sound files in src\Locker.App\Assets: this program will be silent. See THIRD-PARTY.txt.' }
function Invoke-Step { & $args[0] $args[1..($args.Count - 1)]; if ($LASTEXITCODE) { throw "$($args[0]) failed" } }

"$out\app", "$out\*.exe" | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force
Invoke-Step dotnet test "$root\tests\Locker.Core.Tests" -c Release -v q
# The window goes last: its runtime files are the fuller set.
foreach ($p in 'Service', 'App') {
    Invoke-Step dotnet publish "$root\src\Locker.$p" -c Release -r win-x64 --self-contained -o "$out\app" -v q -p:DebugType=none -p:SatelliteResourceLanguages=en
}
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Install Inno Setup 6 first: https://jrsoftware.org/isinfo.php' }
Invoke-Step $iscc /Qp "/DAppVersion=$version" "$PSScriptRoot\setup.iss"
Get-ChildItem "$out\*.exe" | ForEach-Object { "$($_.Name)  $([math]::Round($_.Length / 1MB, 1)) MB  SHA256 $((Get-FileHash $_).Hash)" }
