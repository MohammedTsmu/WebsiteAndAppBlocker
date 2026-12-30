# Runs INSIDE Windows Sandbox. Shows what a VPN-like proxy gets past, and whether browser policies stop it.
# A browser reads its policy when it starts: neither RefreshPolicyEx nor gpupdate changed one that was already open.
# Chrome is taken from C:\chromeapp when that folder is shared; Edge comes with Windows.
. "$PSScriptRoot\common.ps1"
$ProgressPreference = 'SilentlyContinue'
function Policy($key, $value) { New-Item $key -Force | Out-Null; New-ItemProperty $key -Name 1 -Value $value -Force | Out-Null }

try {
    Say "domain joined: $((Get-CimInstance Win32_ComputerSystem).PartOfDomain)"
    [Tunnel]::Start(8899)
    [IO.File]::WriteAllText($hosts, "0.0.0.0 site.test`r`n:: site.test`r`n"); ipconfig /flushdns | Out-Null
    $inet = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
    $browsers = @(@{name = 'Edge'; exe = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"; root = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' })
    if (Test-Path C:\chromeapp) {
        if (-not (Test-Path C:\chromelocal)) { Copy-Item C:\chromeapp C:\chromelocal -Recurse }
        $browsers += @{name = 'Chrome'; exe = 'C:\chromelocal\chrome.exe'; root = 'HKLM:\SOFTWARE\Policies\Google\Chrome' }
    }
    foreach ($b in $browsers) {
        Say "== $($b.name) $((Get-Item $b.exe).VersionInfo.ProductVersion)"
        $block = "$($b.root)\URLBlocklist"; $allow = "$($b.root)\URLAllowlist"
        Remove-Item $block, $allow -Recurse -Force -ErrorAction SilentlyContinue
        Open $b
        Check "$($b.name): hosts blocks without a tunnel" { (Visit $b 'http://site.test/') -ne 'REACHED' }; Say "  $script:last"
        Close $b
        Set-ItemProperty $inet ProxyServer '127.0.0.1:8899'; Set-ItemProperty $inet ProxyEnable 1
        Open $b; Say "RESULT $($b.name): hosts with a Windows proxy: $(Visit $b 'http://site.test/')"; Say "  $script:last"; Close $b
        Set-ItemProperty $inet ProxyEnable 0
        Open $b '--proxy-server=127.0.0.1:8899'
        Say "RESULT $($b.name): hosts with a proxy in the browser: $(Visit $b 'http://site.test/')"; Say "  $script:last"
        Close $b
        Policy $block 'site.test'; Open $b '--proxy-server=127.0.0.1:8899'
        Check "$($b.name): policy blocks when set before opening" { (Visit $b 'http://site.test/') -ne 'REACHED' }; Say "  $script:last"
        Check "$($b.name): policy blocks a subdomain" { (Visit $b 'http://m.site.test/') -ne 'REACHED' }; Say "  $script:last"
        Check "$($b.name): policy leaves other sites" { (Visit $b 'http://other.test/') -eq 'REACHED' }; Say "  $script:last"
        Close $b
        Policy $block '*'; Policy $allow 'school.test'; Open $b '--proxy-server=127.0.0.1:8899'
        Check "$($b.name): allow-only blocks the rest" { (Visit $b 'http://other.test/') -ne 'REACHED' }; Say "  $script:last"
        Check "$($b.name): allow-only opens the allowed site" { (Visit $b 'http://school.test/') -eq 'REACHED' }; Say "  $script:last"
        Close $b; Remove-Item $block, $allow -Recurse -Force
    }
} catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
"$script:failed failed" | Set-Content "$out\done.txt"
