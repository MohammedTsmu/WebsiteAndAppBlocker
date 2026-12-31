# Runs INSIDE Windows Sandbox only. Installs, blocks, unlocks, and uninstalls the real program there.
$ErrorActionPreference = 'Continue'
try { . "$PSScriptRoot\common.ps1" } catch { throw }

function Own { ('my-own-server', 'my-own-local' | ForEach-Object { $n = $_; try { "$([Net.Dns]::GetHostAddresses($n))" } catch { "$($_.Exception.InnerException.Message)" } }) -join ' | ' }
try {
    # Start clean, even in a sandbox that was used before.
    Clear-Program
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker" -Recurse -Force -ErrorAction SilentlyContinue
    # A person's own line and a line version 1 left behind.
    [IO.File]::AppendAllText($hosts, "`r`n10.1.2.3 my-own-server`r`n127.0.0.5 my-own-local`r`n127.0.0.1 old-v1-site.com # Blocked by WebsiteAndAppBlocker`r`n")
    Start-Sleep 2; $ownBefore = Own; Say "  own names before the program: $ownBefore"
    $setup = (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName
    $p = Start-Process $setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=$out\setup.log" -PassThru -Wait
    Check "installer finishes (exit $($p.ExitCode))" { $p.ExitCode -eq 0 }
    $app = "$env:ProgramFiles\Website and App Blocker"
    Check 'service runs' { (Get-Service WebsiteAndAppBlocker).Status -eq 'Running' } 15
    Check 'service starts with Windows' { (Get-Service WebsiteAndAppBlocker).StartType -eq 'Automatic' }
    Check 'version 1 leftovers are removed' { (Text) -notmatch 'old-v1-site' } 10
    Check 'own hosts lines stay' { (Text) -match '10\.1\.2\.3 my-own-server' }

    Start-Process "$app\Locker.App.exe"
    Check 'window opens' { (Get-Process Locker.App).MainWindowHandle -ne 0 } 25
    Start-Sleep 2
    $box = New-Object Win+Box; [void][Win]::GetWindowRect((Get-Process Locker.App).MainWindowHandle, [ref]$box)
    $wide = [Win]::GetSystemMetrics(0); $high = [Win]::GetSystemMetrics(1)
    Check "window fits the screen ($($box.Left),$($box.Top) to $($box.Right),$($box.Bottom) on ${wide}x$high)" { $box.Left -ge -1 -and $box.Top -ge -1 -and $box.Right -le $wide + 1 -and $box.Bottom -le $high + 1 }

    # A stand-in for a game: a harmless copy of ping under another name.
    Copy-Item "$env:SystemRoot\System32\PING.EXE" C:\testgame.exe
    Check 'add a site from a full address' { (Send @{command = 'add'; text = 'https://www.example.com/page?x=1'}).ok }
    Check 'add an app' { (Send @{command = 'add'; text = 'testgame.exe'}).ok }
    Check 'refuse to block Windows itself' { (Send @{command = 'add'; text = 'explorer.exe'}).error -eq 'protected' }
    $game = Start-Process C:\testgame.exe '-t 127.0.0.1' -PassThru -WindowStyle Hidden
    Check 'nothing is blocked before the lock' { (Text) -notmatch 'example\.com' }

    $began = Get-Date
    # The schedule locks by itself. With waiting turned off, the sentence opens it at once.
    Check 'online the site resolves before the lock (skipped offline)' { (Address example.com) -or -not (Address github.com) }
    $slot = [int](Get-Date).DayOfWeek * 24 + (Get-Date).Hour
    [void](Send @{command = 'options'; options = @{strict = $true; waitMinutes = 0}})
    [void](Send @{command = 'week'; hours = @($slot)})
    Check 'schedule locks by itself' { (Send @{command = 'state'}).state.locked -and (Text) -match '0\.0\.0\.0 example\.com' } 5
    [void](Send @{command = 'unlock-ask'})
    Check 'wrong sentence is refused' { (Send @{command = 'unlock-finish'; text = 'open'}).error -eq 'phrase' }
    Check 'right sentence unlocks and frees the site' { [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}); -not (Send @{command = 'state'}).state.locked -and (Text) -notmatch 'example\.com' } 5
    [void](Send @{command = 'week'; hours = @()})
    [void](Send @{command = 'options'; options = @{strict = $true; waitMinutes = 10}})

    Check 'lock starts' { (Send @{command = 'start'; minutes = 25}).state.locked }
    Check 'site is in the hosts file' { (Text) -match '0\.0\.0\.0 example\.com' -and (Text) -match '0\.0\.0\.0 www\.example\.com' } 5
    # Windows answers "no address" or 0.0.0.0 for a blocked name. Either way nothing can connect to it.
    Check 'Windows finds no address for the site' { -not (Address example.com) } 5
    # Without a network Windows may not answer for a name from the hosts file at all, so compare with the answer before the program came.
    Check "other names resolve as before ('$ownBefore')" { $script:own = Own; $script:own -eq $ownBefore } 5
    Check 'an own local name resolves' { $script:own -match '127\.0\.0\.5' }
    Say "  now '$script:own', line in the file: $((Text) -match 'my-own-server')"
    Check 'open app gets time to save' { -not $game.HasExited }
    Check 'strict mode refuses removal' { (Send @{command = 'remove'; text = 'example.com'}).error -eq 'strict' }
    Check 'hosts file repairs itself after tampering' { if (-not $script:cut) { $script:cut = $true; [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n") }; (Text) -match '0\.0\.0\.0 example\.com' } 12
    Start-Sleep 2; Shot 'locked'
    Check 'open app closes after the grace time' { $game.HasExited } 40
    $again = Start-Process C:\testgame.exe '-t 127.0.0.1' -PassThru -WindowStyle Hidden
    Check 'reopened app closes at once' { $again.HasExited } 5
    Check 'tries are counted' { ((Send @{command = 'state'}).state.days | Measure-Object attempts -Sum).Sum -ge 1 }

    Check 'break opens the site' { (Send @{command = 'break'}).state.onBreak -and $(Start-Sleep 2; (Text) -notmatch 'example\.com') }
    Restart-Service WebsiteAndAppBlocker
    Check 'lock survives a service restart' { (Send @{command = 'state'}).state.locked } 10
    Check 'early unlock makes you wait' { (Send @{command = 'unlock-ask'}).ok -and (Send @{command = 'unlock-finish'; text = 'I choose to stop now'}).error -eq 'waiting' }

    # A person without administrator rights must not get around the lock.
    $word = ConvertTo-SecureString ([guid]::NewGuid().ToString() + 'aA1!') -AsPlainText -Force
    Remove-LocalUser plain -ErrorAction SilentlyContinue
    New-LocalUser plain -Password $word | Out-Null; Add-LocalGroupMember Users plain
    $script = 'sc.exe stop WebsiteAndAppBlocker; try { [IO.File]::AppendAllText("$env:SystemRoot\System32\drivers\etc\hosts","x"); exit 7 } catch {}; try { Get-ChildItem C:\ProgramData\WebsiteAndAppBlocker -ErrorAction Stop; exit 8 } catch {}; exit 3'
    $code = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    $plain = Start-Process powershell "-NoProfile -EncodedCommand $code" -Credential (New-Object Management.Automation.PSCredential 'plain', $word) -WorkingDirectory C:\ -PassThru -WindowStyle Hidden
    $null = $plain.Handle; [void]$plain.WaitForExit(30000)
    Check "ordinary user cannot stop, edit, or read it (exit $($plain.ExitCode))" { $plain.ExitCode -eq 3 -and (Get-Service WebsiteAndAppBlocker).Status -eq 'Running' }

    Check-Service $began

    # Installing again over a running lock must keep everything.
    $p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check 'update keeps the list and the lock' { $s = (Send @{command = 'state'}).state; $s.locked -and $s.targets.Count -eq 2 } 15

    [void](Send @{command = 'resume'}) # the break from before would leave the sites open
    Uninstall
    Check 'a strict lock is not uninstalled' { (Installed) -and (Send @{command = 'state'}).state.locked }
    Check 'and the sites stay blocked' { (Text) -match 'example\.com' } 5
    Check 'without the service the program can always be removed' { if (-not (Installed)) { throw 'it was gone already' }; Stop-Service WebsiteAndAppBlocker; Uninstall; -not (Installed) }
    Check 'uninstall removes every block' { (Text) -notmatch 'example\.com|managed block' } 20
    Check 'uninstall keeps own hosts lines' { (Text) -match '10\.1\.2\.3 my-own-server' }
    Check 'uninstall removes the service' { -not (Get-Service WebsiteAndAppBlocker -ErrorAction SilentlyContinue) } 10
    Check 'uninstall removes files and data' { -not (Test-Path $app) -and -not (Test-Path C:\ProgramData\WebsiteAndAppBlocker) } 15
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 1, 2, 3} -MaxEvents 15 -ErrorAction SilentlyContinue | Where-Object Message -Match 'Locker|Blocker' | ForEach-Object { Say "EVENT $($_.Message)" }
"$script:failed failed" | Set-Content "$out\done.txt"
