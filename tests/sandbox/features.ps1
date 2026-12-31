# Runs INSIDE Windows Sandbox only. Rounds, daily limits, blocking inside the browser, VPN notice, and motion, with the real program.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
$ProgressPreference = 'SilentlyContinue'
$app = "$env:ProgramFiles\Website and App Blocker"
$edgeList = 'HKLM:\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist'
$chromeKey = 'HKLM:\SOFTWARE\Policies\Google\Chrome'
$inet = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
function State { (Send @{command = 'state'}).state }
function Unlock { [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}) }
function Listed { if (Test-Path $edgeList) { $k = Get-Item $edgeList; @($k.GetValueNames() | ForEach-Object { "$_=$($k.GetValue($_))" }) } else { @() } }

try {
    Clear-Program
    Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker" -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Edge', $chromeKey -Recurse -Force -ErrorAction SilentlyContinue
    Set-ItemProperty $inet ProxyEnable 0
    [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n")
    New-Item $edgeList -Force | Out-Null; New-ItemProperty $edgeList -Name 1 -Value 'school-rule.test' | Out-Null
    $p = Start-Process (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check "installs (exit $($p.ExitCode))" { $p.ExitCode -eq 0 -and (Get-Service WebsiteAndAppBlocker).Status -eq 'Running' } 15
    [void](Send @{command = 'add'; text = 'site.test'})
    [void](Send @{command = 'add'; text = 'testgame.exe'})
    $set = @{strict = $true; waitMinutes = 0; focus = 10; rest = 3; rounds = 2}
    Check 'settings are accepted' { (Send @{command = 'options'; options = $set}).ok }

    Say '== rounds'
    Check 'rounds start' { (Send @{command = 'start'; flag = $true}).state.round -eq 1 -and (Text) -match 'site\.test' } 5
    Edit-State { param($s) $s.sessionSeconds = 4 }
    Check 'the rest opens the sites by itself' { (State).resting -and (Text) -notmatch 'site\.test' } 15
    Check 'the rest can end early' { (Send @{command = 'resume'}).state.round -eq 2 }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Check 'and the sites are blocked again' { (Text) -match 'site\.test' } 10
    Say "  after $($clock.ElapsedMilliseconds) ms"
    Edit-State { param($s) $s.sessionSeconds = 4 }
    Check 'the last round ends the lock' { -not (State).locked -and (Text) -notmatch 'site\.test' } 15

    Say '== daily limit'
    Copy-Item "$env:SystemRoot\System32\PING.EXE" C:\testgame.exe
    Check 'a limit is set' { (Send @{command = 'limit'; text = 'testgame'; minutes = 15}).ok }
    $game = Start-Process C:\testgame.exe '-t 127.0.0.1' -PassThru -WindowStyle Hidden
    Start-Sleep 4
    Check 'use is counted' { (State).used.testgame -ge 2 }
    Edit-State { param($s) $s.used.testgame = 897 }
    Check 'the limit runs out without any lock' { (State).used.testgame -ge 900 -and -not (State).locked } 12
    Check 'the open app gets time to save' { -not $game.HasExited }
    Check 'then it closes' { $game.HasExited } 40
    $again = Start-Process C:\testgame.exe '-t 127.0.0.1' -PassThru -WindowStyle Hidden
    Check 'and stays closed' { $again.HasExited } 5
    Check 'strict mode holds the limit' { (Send @{command = 'limit'; text = 'testgame'; minutes = 60}).error -eq 'limit-spent' -and (Send @{command = 'remove'; text = 'testgame'}).error -eq 'limit-spent' }

    Edit-State { param($s) $s.used.testgame = 60 }
    Check 'a higher limit waits until tomorrow' { $r = Send @{command = 'limit'; text = 'testgame'; minutes = 60}; $r.text -eq 'later' -and @($r.state.later).Count -eq 1 -and ($r.state.targets | Where-Object name -EQ 'testgame').limit -eq 15 }
    Edit-State { param($s) $s.later[0].day = (Get-Date).AddDays(-1).ToString('yyyy-MM-dd') }
    Check 'and starts when tomorrow comes' { $s = State; ($s.targets | Where-Object name -EQ 'testgame').limit -eq 60 -and @($s.later).Count -eq 0 }

    Edit-State { param($s) $s.options.tomorrow = $false } # so that settings can go back and forth below
    $set.tomorrow = $false
    Say '== inside the browser'
    [Tunnel]::Start(8899)
    $edge = @{name = 'Edge'; exe = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"}
    [void](Send @{command = 'start'; minutes = 25})
    Check 'off by default: browser rules are untouched' { ((Listed) -join ",") -eq '1=school-rule.test' -and -not (Test-Path $chromeKey) }
    Open $edge '--proxy-server=127.0.0.1:8899'
    Say "  before: $(Visit $edge 'http://site.test/') through a tunnel"
    Close $edge
    $set.browser = $true; [void](Send @{command = 'options'; options = $set})
    Check 'rules are written next to the existing one' { (Listed) -contains '90001=site.test' -and (Listed) -contains '1=school-rule.test' -and (Test-Path "$chromeKey\URLBlocklist") } 5
    Open $edge '--proxy-server=127.0.0.1:8899'
    Check 'Edge blocks the site through a tunnel' { (Visit $edge 'http://site.test/') -ne 'REACHED' }; Say "  $script:last"
    Check 'Edge still opens other sites' { (Visit $edge 'http://other.test/') -eq 'REACHED' }; Say "  $script:last"
    Close $edge
    Unlock
    Check 'the rules go away with the lock, and the existing one stays' { ((Listed) -join ",") -eq '1=school-rule.test' -and -not (Test-Path $chromeKey) } 5
    Open $edge '--proxy-server=127.0.0.1:8899'
    Check 'Edge opens the site again' { (Visit $edge 'http://site.test/') -eq 'REACHED' }; Say "  $script:last"
    Close $edge
    $set.browser = $false; [void](Send @{command = 'options'; options = $set})

    Say '== the window'
    Start-Process "$app\Locker.App.exe"
    Check 'window opens' { (Get-Process Locker.App).MainWindowHandle -ne 0 -and (Find-Part 'Once') } 25
    Shot 'open'
    Copy-Item "$env:SystemRoot\System32\PING.EXE" C:\Psiphon3.exe
    Pick 'Once'; Press 'Turn the key'
    1..4 | ForEach-Object { Start-Sleep -Milliseconds 60; Shot "locking$_" }
    Check 'the key starts a lock' { (State).locked } 5
    Check 'no VPN notice without a VPN' { Start-Sleep 7; -not (Find-Part 'Reopen browser') }
    Set-ItemProperty $inet ProxyServer '127.0.0.1:8899'; Set-ItemProperty $inet ProxyEnable 1
    Check 'a proxy is noticed' { Find-Part 'Reopen browser' } 12
    Shot 'notice'
    $before = Start-Process $edge.exe '--no-first-run http://other.test/' -PassThru
    Check 'Edge is open' { Get-Process msedge -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -NE 0 } 60
    Start-Sleep 3
    Start-Process $edge.exe '--no-first-run --new-window http://second.test/'; Start-Sleep 8
    $old = @((Get-Process msedge).Id)
    Press 'Reopen browser'
    Check 'the button turns on blocking inside the browser' { (State).options.browser -and (Listed) -contains '90001=site.test' } 6
    Check 'Edge was closed and opened again' { $now = Get-Process msedge | Where-Object MainWindowHandle -NE 0; $now -and -not ($now | Where-Object { $_.Id -in $old }) } 45
    Check 'both of its windows came back' { @([Windows.Automation.AutomationElement]::RootElement.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match 'REACHED.*Edge' }).Count -ge 2 } 20
    [Tunnel]::Seen = ''; Start-Process $edge.exe 'http://site.test/'; Start-Sleep 4
    Check 'the reopened Edge blocks the site through the proxy' { [Tunnel]::Seen -notmatch 'site\.test' }
    Shot 'reopened'
    Check 'the notice is gone for this lock' { -not (Find-Part 'Reopen browser') }
    $vpn = Start-Process C:\Psiphon3.exe '-t 127.0.0.1' -PassThru -WindowStyle Hidden
    [void](Send @{command = 'vpn-off'})
    Check 'a VPN program closes when asked' { $vpn.HasExited } 40
    Pick 'Settings'; Start-Sleep 1; Shot 'settings'
    Check 'loosening is refused in a lock' { $weak = $set.Clone(); $weak.strict = $false; (Send @{command = 'options'; options = $weak}).error -in 'strict', 'limit-spent' }
    Pick 'List'; Start-Sleep 1; Shot 'list'

    Uninstall
    Check 'a strict lock is not uninstalled' { (Installed) -and (Text) -match 'site\.test' }
    Unlock; Uninstall
    Check 'uninstall after unlocking clears hosts and browsers' { -not (Installed) -and (Text) -notmatch 'site\.test' -and ((Listed) -join ",") -eq '1=school-rule.test' -and -not (Test-Path $chromeKey) } 20
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
finally {
    Set-ItemProperty $inet ProxyEnable 0
    Get-Process msedge, Psiphon3 -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -Recurse -Force -ErrorAction SilentlyContinue
}
"$script:failed failed" | Set-Content "$out\done.txt"
