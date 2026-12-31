# Runs INSIDE Windows Sandbox only. The first questions, the pause before opening, the plan, "starts tomorrow" and the weekly review, with the real window.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
$app = "$env:ProgramFiles\Website and App Blocker"
function State { (Send @{command = 'state'}).state }
function Unlock { [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}) }
function Game { @(Get-Process testgame -ErrorAction SilentlyContinue).Count }
function Launch { Start-Process C:\testgame.exe }
function Row { (State).targets | Where-Object name -EQ 'testgame' }
function Tomorrow { Edit-State { param($s) foreach ($c in $s.later) { $c.day = (Get-Date).AddDays(-1).ToString('yyyy-MM-dd') } } }
function Tick-Box($name) { (Find-Part $name).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle() }

try {
    Clear-Program
    Get-Process testgame -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker", C:\testgame.exe -Recurse -Force -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n")
    Add-Type -OutputAssembly C:\testgame.exe -OutputType WindowsApplication -TypeDefinition 'class P { static void Main() { System.Threading.Thread.Sleep(900000); } }'
    $p = Start-Process (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check "installs (exit $($p.ExitCode))" { $p.ExitCode -eq 0 -and (Get-Service WebsiteAndAppBlocker).Status -eq 'Running' } 15

    Say '== the first three questions'
    Start-Process "$app\Locker.App.exe"
    Check 'the window begins with them' { Find-Part 'Three questions to begin' } 30
    Tick-Box 'Video'; Pick 'Evenings 4–10'; Press 'I walk for five minutes'; Start-Sleep 1; Shot 'start'
    Press 'Begin'
    Check 'the answers become a list, a schedule and a plan' { $s = State; $s.targets.name -contains 'youtube.com' -and $s.week.Count -eq 30 -and $s.plan.then -eq 'I walk for five minutes' } 8
    Check 'nothing locks in the middle of the hour' { -not (State).locked }
    Check 'and the window goes on' { -not (Find-Part 'Three questions to begin') } 5
    [void](Send @{command = 'week'; hours = @()})

    Say '== the pause'
    [void](Send @{command = 'add'; text = 'testgame.exe'})
    Check 'a pause is set' { (Send @{command = 'pause'; text = 'testgame'; flag = $true}).ok -and (Row).pause }
    Start-Sleep 2; Launch
    Check 'the app closes and the window asks' { (Game) -eq 0 -and (Find-Part 'Why open testgame now?') } 10
    Check 'it cannot be opened yet' { -not (Find-Part 'Open for 10 minutes').Current.IsEnabled }
    Shot 'ask'
    Check 'the plan is shown' { Find-Part 'Your plan: I walk for five minutes' }
    Check 'after ten seconds a reason is still needed' { (State).ask.seconds -eq 0 -and -not (Find-Part 'Open for 10 minutes').Current.IsEnabled } 14
    Check 'the service itself wants a reason' { (Send @{command = 'pause-open'; text = 'testgame'}).error -eq 'reason' }
    (Find-Part 'Tired').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1
    Check 'then it can be opened' { (Find-Part 'Open for 10 minutes').Current.IsEnabled } 5
    Shot 'ready'; Press 'Open for 10 minutes'
    Check 'the window opens the app again' { (Game) -eq 1 -and (State).passes.testgame -gt 550 } 8
    Start-Sleep 4
    Check 'and it stays open' { (Game) -eq 1 }
    Edit-State { param($s) $s.passes.testgame = 4 }
    Check 'after ten minutes the window asks again' { Find-Part 'Ten minutes are over. Why stay in testgame?' } 15
    Check 'the app has time to save' { (Game) -eq 1 }
    Press 'Close it'
    Check 'then it closes' { (Game) -eq 0 } 45
    Start-Sleep 5; Launch
    Check 'opening it again asks again' { (Game) -eq 0 -and (State).ask.name -eq 'testgame' } 10
    Start-Sleep 2; Press 'Close it'
    Check 'closing it is praised, not judged' { Find-Part 'You closed it yourself' } 4
    Shot 'closed'
    Check 'both answers are counted' { $r = (State).review; $r.asked -eq 2 -and $r.closed -eq 1 -and $r.reason -eq 'tired' }

    Say '== a lock outranks the pause'
    Start-Sleep 4; [void](Send @{command = 'start'; minutes = 25}); Start-Sleep 3; Launch # an app opened in the same second counts as open before, and gets time to save
    Check 'in a lock the app closes without a question' { (Game) -eq 0 -and -not (State).ask } 8
    Shot 'locked'
    Get-Process testgame -ErrorAction SilentlyContinue | Stop-Process -Force
    Unlock
    if ((State).locked) { [void](Send @{command = 'unlock-cancel'}); Edit-State { param($s) $s.sessionSeconds = 0 } }
    Check 'the lock is over' { -not (State).locked } 5

    Say '== without the window'
    Get-Process Locker.App | Stop-Process -Force; Start-Sleep 7; Launch; Start-Sleep 5
    Check 'nobody could ask, so the app opens' { (Game) -eq 1 }
    Start-Process "$app\Locker.App.exe"
    Check 'the window opens' { Find-Part 'My plan' } 25
    Start-Sleep 4
    Check 'an app that was open before the pause is left alone' { (Game) -eq 1 }
    Get-Process testgame | Stop-Process -Force

    Say '== starts tomorrow'
    [void](Send @{command = 'week'; hours = @(30, 31)})
    Restart-Service WebsiteAndAppBlocker; Start-Sleep 2 # forgets the ten minutes in which a slip can be undone
    Check 'loosening waits' { (Send @{command = 'pause'; text = 'testgame'; flag = $false}).text -eq 'later' -and (Send @{command = 'enable'; text = 'testgame'; flag = $false}).text -eq 'later' -and (Send @{command = 'week'; hours = @(31, 40)}).text -eq 'later' -and (Send @{command = 'options'; options = @{tomorrow = $false; waitMinutes = 0}}).text -eq 'later' }
    Check 'today stays as it was' { $s = State; (Row).pause -and (Row).enabled -and $s.options.tomorrow -and $s.options.waitMinutes -eq 10 -and @($s.later).Count -eq 4 }
    Check 'and an added hour counts at once' { ((State).week -join ',') -eq '30,31,40' }
    Pick 'List'; Start-Sleep 1; Shot 'list'; Pick 'Schedule'; Start-Sleep 1; Shot 'week'; Pick 'Settings'; Start-Sleep 1; Shot 'settings'
    Tomorrow
    Check 'tomorrow it is done' { $s = State; -not (Row).pause -and -not (Row).enabled -and ($s.week -join ',') -eq '31,40' -and -not $s.options.tomorrow -and $s.options.waitMinutes -eq 0 -and @($s.later).Count -eq 0 }

    Say '== the review'
    Edit-State { param($s) $d = (Get-Date).ToString('yyyy-MM-dd'); $h = @(0) * 24; $h[21] = 6; $h[22] = 5; $s.days = [pscustomobject]@{$d = [pscustomobject]@{focusSeconds = 600; attempts = 11; hours = $h; early = 0; asked = 0; closed = 0}} }
    Pick 'Review'
    Check 'it suggests the busiest hours' { Find-Part 'Lock from 9 pm to 11 pm' } 8
    Shot 'review'; Press 'Lock from 9 pm to 11 pm'
    Check 'one click adds them to every day' { $w = (State).week; $w.Count -eq 16 -and $w -contains 21 -and $w -contains 166 } 5
    Check 'and it asks no more this week' { $null -eq (State).review.suggestHour }

    Edit-State { param($s) $s.week = @(); $s.sessionSeconds = 0 }
    Uninstall
    Check 'uninstall frees everything' { -not (Installed) -and (Text) -notmatch 'managed block' } 20
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
finally { Get-Process testgame -ErrorAction SilentlyContinue | Stop-Process -Force }
"$script:failed failed" | Set-Content "$out\done.txt"
