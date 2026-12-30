# Runs INSIDE Windows Sandbox only. Installs, blocks, unlocks, and uninstalls the real program there.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'This script changes the system. It runs only inside Windows Sandbox.' }
$out = "$PSScriptRoot-results"
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$script:failed = 0
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  public struct Box { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Box box);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
}
'@
[void][Win]::SetProcessDPIAware() # real pixels in pictures and measurements
function Say($text) { "$(Get-Date -Format HH:mm:ss) $text" | Add-Content "$out\log.txt" -Encoding utf8 }
function Check($name, [scriptblock]$test, $seconds = 0) {
    $end = (Get-Date).AddSeconds($seconds)
    do { try { $ok = [bool](& $test) } catch { $ok = $false; $why = $_ }; if ($ok) { break }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $end)
    if ($ok) { Say "PASS $name" } else { $script:failed++; Say "FAIL $name $why" }
}
function Send($request) {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream '.', 'WebsiteAndAppBlocker.v2', 'InOut'
    try {
        $pipe.Connect(5000)
        $bytes = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress -Depth 5) + "`n")
        $pipe.Write($bytes, 0, $bytes.Length); $pipe.Flush()
        (New-Object IO.StreamReader $pipe, ([Text.Encoding]::UTF8)).ReadLine() | ConvertFrom-Json
    } finally { $pipe.Dispose() }
}
function Shot($name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($image).CopyFromScreen(0, 0, 0, 0, $image.Size)
    $image.Save("$out\$name.png")
}
function Address($name) { try { [Net.Dns]::GetHostAddresses($name).IPAddressToString | Where-Object { $_ -notin '0.0.0.0', '::' } | Select-Object -First 1 } catch {} }
function Text { [IO.File]::ReadAllText($hosts) }

try {
    # A person's own line and a line version 1 left behind.
    [IO.File]::AppendAllText($hosts, "`r`n10.1.2.3 my-own-server`r`n127.0.0.1 old-v1-site.com # Blocked by WebsiteAndAppBlocker`r`n")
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

    # The schedule locks by itself. With waiting turned off, the sentence opens it at once.
    Check 'online the site resolves before the lock (skipped offline)' { (Address example.com) -or -not (Address github.com) }
    $slot = [int](Get-Date).DayOfWeek * 24 + (Get-Date).Hour
    [void](Send @{command = 'options'; options = @{strict = $true; wait = $false; notify = $true}})
    [void](Send @{command = 'week'; hours = @($slot)})
    Check 'schedule locks by itself' { (Send @{command = 'state'}).state.locked -and (Text) -match '0\.0\.0\.0 example\.com' } 5
    [void](Send @{command = 'unlock-ask'})
    Check 'wrong sentence is refused' { (Send @{command = 'unlock-finish'; text = 'open'}).error -eq 'phrase' }
    Check 'right sentence unlocks and frees the site' { [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}); -not (Send @{command = 'state'}).state.locked -and (Text) -notmatch 'example\.com' } 5
    [void](Send @{command = 'week'; hours = @()})
    [void](Send @{command = 'options'; options = @{strict = $true; wait = $true; notify = $true}})

    Check 'lock starts' { (Send @{command = 'start'; minutes = 25}).state.locked }
    Check 'site is in the hosts file' { (Text) -match '0\.0\.0\.0 example\.com' -and (Text) -match '0\.0\.0\.0 www\.example\.com' } 5
    # Windows answers "no address" or 0.0.0.0 for a blocked name. Either way nothing can connect to it.
    Check 'Windows finds no address for the site' { -not (Address example.com) } 5
    Check 'other names still resolve' { (Address my-own-server) -eq '10.1.2.3' }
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

    # Installing again over a running lock must keep everything.
    $p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check 'update keeps the list and the lock' { $s = (Send @{command = 'state'}).state; $s.locked -and $s.targets.Count -eq 2 } 15

    $p = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check 'uninstall removes every block, even during a lock' { (Text) -notmatch 'example\.com|managed block' } 20
    Check 'uninstall keeps own hosts lines' { (Text) -match '10\.1\.2\.3 my-own-server' }
    Check 'uninstall removes the service' { -not (Get-Service WebsiteAndAppBlocker -ErrorAction SilentlyContinue) } 10
    Check 'uninstall removes files and data' { -not (Test-Path $app) -and -not (Test-Path C:\ProgramData\WebsiteAndAppBlocker) } 15
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 1, 2, 3} -MaxEvents 15 -ErrorAction SilentlyContinue | Where-Object Message -Match 'Locker|Blocker' | ForEach-Object { Say "EVENT $($_.Message)" }
"$script:failed failed" | Set-Content "$out\done.txt"
