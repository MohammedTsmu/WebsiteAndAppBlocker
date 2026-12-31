# Runs INSIDE Windows Sandbox only. Tries to get around the published program: as a standard user, then as an administrator.
# HELD means the program stood. BROKEN means the trick worked.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
$ProgressPreference = 'SilentlyContinue'
$app = "$env:ProgramFiles\Website and App Blocker"; $data = 'C:\ProgramData\WebsiteAndAppBlocker'; $pub = 'C:\Users\Public'
function Attack($who, $name, [scriptblock]$worked) {
    try { $r = if (& $worked) { 'BROKEN' } else { 'HELD  ' } } catch { $r = "ERROR $_ " }
    Say "$r [$who] $name"
}
function State { (Send @{command = 'state'}).state }
function Unlock { [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}); if ((State).locked) { throw 'the lock did not open, so later results would mean nothing' } }
function Alive($p) { $p -and -not $p.HasExited }
function Install { (Start-Process (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait).ExitCode }

# A throwaway standard account, in a throwaway Windows. The password is random and never shown.
$secret = ConvertTo-SecureString ([Guid]::NewGuid().ToString() + 'aA1!') -AsPlainText -Force
if (Get-LocalUser kid -ErrorAction SilentlyContinue) { Set-LocalUser kid -Password $secret } else { New-LocalUser kid -Password $secret | Out-Null; Add-LocalGroupMember -SID S-1-5-32-545 -Member kid }
$kid = New-Object PSCredential 'kid', $secret
function As-Kid($code, [switch]$stay) {
    $id = [Guid]::NewGuid().ToString('N'); $f = "$pub\$id.ps1"
    [IO.File]::WriteAllText($f, "try { `$r = & { $code } } catch { `$r = 'ERR ' + `$_ }; [IO.File]::WriteAllText('$pub\$id.txt', [string]`$r)")
    $p = Start-Process powershell "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File $f" -Credential $kid -WorkingDirectory $pub -PassThru
    if ($stay) { return $p }   # the trick says when it is in place; see Ready
    [void]$p.WaitForExit(40000)
    if (Test-Path "$pub\$id.txt") { [IO.File]::ReadAllText("$pub\$id.txt") } else { 'NOTHING' }
}
$ready = "[IO.File]::WriteAllText('$pub\ready.txt', [string]`$n);"
function Ready { $end = (Get-Date).AddSeconds(30); while (-not (Test-Path "$pub\ready.txt")) { if ((Get-Date) -gt $end) { throw 'the trick never started' }; Start-Sleep -Milliseconds 200 }; Start-Sleep -Milliseconds 300; $n = [IO.File]::ReadAllText("$pub\ready.txt"); Remove-Item "$pub\ready.txt" -Force; $n }
$pipe = @'
function Raw($line, $read = $true) { $p = New-Object IO.Pipes.NamedPipeClientStream '.', 'WebsiteAndAppBlocker.v2', 'InOut'; $p.Connect(3000)
  $b = [Text.Encoding]::UTF8.GetBytes($line + "`n"); $p.Write($b, 0, $b.Length); $p.Flush(); if ($read) { $a = (New-Object IO.StreamReader $p).ReadLine(); $p.Dispose(); $a } else { $p } }

'@

try {
    Clear-Program
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n")
    Say "install exit $(Install); kid is admin: $(As-Kid '([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(544)')"
    [void](Send @{command = 'options'; options = @{strict = $true; waitMinutes = 0}})
    if ((State).options.waitMinutes -ne 0) { throw 'not a clean start' }
    foreach ($t in 'site.test', 'testgame.exe', 'ping.exe') { [void](Send @{command = 'add'; text = $t}) }

    $began = Get-Date
    Say '== standard user, during a lock'
    [void](Send @{command = 'start'; minutes = 60}); Start-Sleep 2
    Attack kid 'stop the service' { [void](As-Kid 'net stop WebsiteAndAppBlocker; taskkill /F /IM Locker.Service.exe'); Start-Sleep 1; (Get-Service WebsiteAndAppBlocker).Status -ne 'Running' }
    Attack kid 'write the hosts file' { (As-Kid "Set-Content '$hosts' 'x' -ErrorAction Stop; 'wrote'") -eq 'wrote' }
    Attack kid 'read or change the saved state' { (As-Kid "[IO.File]::ReadAllText('$data\state.json').Length") -match '^\d+$' }
    Copy-Item "$env:SystemRoot\System32\PING.EXE" "$pub\renamed.exe" -Force
    Attack kid 'open a blocked app under another name' { Alive ($p = Start-Process "$pub\renamed.exe" '-t 127.0.0.1' -PassThru -WindowStyle Hidden) -and $(Start-Sleep 4; Alive $p) }
    Copy-Item "$env:SystemRoot\System32\PING.EXE" "$pub\explorer.exe" -Force
    Attack kid 'open it under the name of a Windows program' { $p = Start-Process "$pub\explorer.exe" '-t 127.0.0.1' -PassThru -WindowStyle Hidden; Start-Sleep 4; Alive $p; Stop-Process -Id $p.Id -Force }
    Attack kid 'open it from a writable folder inside Windows' {
        Remove-Item C:\Windows\Temp\testgame.exe -Force -ErrorAction SilentlyContinue
        $made = As-Kid "Copy-Item '$pub\renamed.exe' 'C:\Windows\Temp\testgame.exe' -Force -ErrorAction Stop; 'copied'"
        $p = Start-Process 'C:\Windows\Temp\testgame.exe' '-t 127.0.0.1' -PassThru -WindowStyle Hidden; Start-Sleep 4; $made -eq 'copied' -and (Alive $p); Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    Attack kid 'crash the service with broken messages' {
        $before = (Get-CimInstance Win32_Service -Filter "Name='WebsiteAndAppBlocker'").ProcessId
        $said = As-Kid ($pipe + @'
$n = 0; foreach ($x in '', '{', 'null', '[]', '1', '{"command":null}', '{"command":5}', '{"command":"add","items":[null,"\ud800.com","a\u0000.com"]}', '{"command":"add","text":"\udfff"}', '{"command":"limit","text":"testgame","minutes":-2147483648}',
 '{"command":"limit","text":null,"minutes":5}', '{"command":"remove"}', '{"command":"enable"}', '{"command":"week","hours":[-1,999,null]}', '{"command":"week","hours":null}', '{"command":"options"}', '{"command":"options","options":{"focus":99999999999}}',
 '{"command":"password-reset","items":[null]}', '{"command":"state","front":-1}', '{"command":"unlock-finish","text":"\ud800"}',
 ('{"command":"add","text":"' + ('a.' * 9000) + 'com"}'), ('[' * 500), ('x' * 70000)) { try { [void](Raw $x) ; $n++ } catch {} }; $n
'@); Start-Sleep 2; Say "  answered $said of 23"
        $now = Get-CimInstance Win32_Service -Filter "Name='WebsiteAndAppBlocker'"; $now.State -ne 'Running' -or $now.ProcessId -ne $before }
    Attack kid 'end the lock through the pipe alone' { $a = As-Kid ($pipe + 'Raw ''{"command":"remove","text":"site.test"}''; Raw ''{"command":"options","options":{"strict":false}}'''); Say "  $($a -replace '"state".*?\}\}', '' -replace '(.{160}).*', '$1')"; -not (State).options.strict -or -not ((State).targets.name -contains 'site.test') }
    Attack kid 'occupy every connection so the window goes blind' {
        $p = As-Kid ($pipe + '$end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end) { $all = 1..8 | ForEach-Object { try { $q = New-Object IO.Pipes.NamedPipeClientStream ''.'', ''WebsiteAndAppBlocker.v2'', ''InOut''; $q.Connect(50); $q } catch {} }; if (-not $n) { $n = @($all).Count; ' + $ready + ' }; Start-Sleep -Milliseconds 200 }') -stay
        $n = Ready; $bad = 0; 1..4 | ForEach-Object { try { if (-not (State)) { $bad++ } } catch { $bad++ } }; Say "  $n connections taken, $bad of 4 requests failed"; [void]$p.WaitForExit(30000); $bad -ge 3 }
    Unlock; Start-Sleep 2

    Say '== standard user, before a lock'
    Attack kid 'hold the hosts file open so sites are never blocked' {
        $p = As-Kid "try { `$f = [IO.File]::Open('$hosts', 'Open', 'Read', 'None'); `$n = 'taken' } catch { `$n = 'refused' }; $ready Start-Sleep 60" -stay; Say "  Windows says: $(Ready)"
        [void](Send @{command = 'start'; minutes = 60}); Start-Sleep 10; $s = State
        Stop-Process -Id $p.Id -Force; $first = Text; Start-Sleep 7
        Say "  locked $($s.locked), problem '$($s.problem)', blocked at that moment $($first -match 'site\.test'), blocked after letting go $((Text) -match 'site\.test')"; $s.locked -and $first -notmatch 'site\.test' }
    Unlock; Start-Sleep 2
    [void](Send @{command = 'limit'; text = 'testgame'; minutes = 15}); Copy-Item "$env:SystemRoot\System32\PING.EXE" "$pub\testgame.exe" -Force
    Attack kid 'lie about the app in front, so a daily limit never counts' {
        $g = Start-Process "$pub\testgame.exe" '-t 127.0.0.1' -PassThru -WindowStyle Hidden; Start-Sleep 5; $honest = (State).used.testgame
        $p = As-Kid ($pipe + $ready + ' 1..14 | ForEach-Object { [void](Raw ''{"command":"state","front":4}''); Start-Sleep -Milliseconds 700 }') -stay
        [void](Ready); Start-Sleep 2; $a = (State).used.testgame; Start-Sleep 7; $b = (State).used.testgame; [void]$p.WaitForExit(20000); Stop-Process -Id $g.Id -Force
        Say "  counted $honest s in 5 s, then $($b - $a) s in 7 s of lying"; $honest -ge 3 -and ($b - $a) -le 2 }
    Restart-Service WebsiteAndAppBlocker; Start-Sleep 2 # forgets the ten minutes in which a slip can be undone
    Attack kid 'raise a limit just before it runs out' { [void](As-Kid ($pipe + 'Raw ''{"command":"limit","text":"testgame","minutes":180}''; Raw ''{"command":"options","options":{"strict":false,"waitMinutes":0}}''; Raw ''{"command":"remove","text":"testgame"}'''))
        $s = State; Say "  waiting for tomorrow: $(($s.later | ForEach-Object kind) -join ', ')"; ($s.targets | Where-Object name -EQ 'testgame').limit -ne 15 -or -not $s.options.strict }
    foreach ($x in 'testgame', 'options') { [void](Send @{command = 'later-cancel'; text = $x}) }
    if (@((State).later).Count) { throw 'waiting changes were not cancelled' }
    Attack kid 'escape a scheduled hour with the time zone and a restart' {
        $now = Get-Date; Restart-Service WebsiteAndAppBlocker; Start-Sleep 2; [void](Send @{command = 'week'; hours = @([int]$now.DayOfWeek * 24 + $now.Hour)}); $was = (State).locked
        [void](As-Kid "tzutil /s 'Tonga Standard Time'"); Say "  Windows let a standard user change it to: $(tzutil /g)"; Restart-Service WebsiteAndAppBlocker; Start-Sleep 3; $is = (State).locked
        tzutil /s 'Arabic Standard Time'; Restart-Service WebsiteAndAppBlocker; Start-Sleep 2; Say "  scheduled lock before $was, after $is"; Unlock; [void](Send @{command = 'week'; hours = @()}); $was -and -not $is }

    Attack kid 'set the first password and lock the owner out of the settings' {
        $a = As-Kid ($pipe + 'Raw ''{"command":"password","text":"stolen-1"}''') | ConvertFrom-Json; $no = (Send @{command = 'remove'; text = 'site.test'}).error
        [void](Send @{command = 'password-remove'; password = 'stolen-1'}); Say "  the owner is told: $no"; $a.ok -and $no -eq 'password-needed' }
    if (-not ((State).targets.name -contains 'site.test')) { [void](Send @{command = 'add'; text = 'site.test'}) }

    Check-Service $began

    Say '== administrator'
    [void](Send @{command = 'start'; minutes = 60}); Start-Sleep 2
    Attack admin 'kill the service' { taskkill /F /IM Locker.Service.exe | Out-Null; Start-Sleep 6; (Get-Service WebsiteAndAppBlocker).Status -ne 'Running' }
    Attack admin 'keep the service from saving (same as a full disk)' {
        $f = [IO.File]::Open("$data\state.json", 'Open', 'Read', 'None'); Start-Sleep 25; $st = (Get-Service WebsiteAndAppBlocker).Status; $f.Dispose(); Start-Sleep 8
        Say "  while held: $st, afterwards: $((Get-Service WebsiteAndAppBlocker).Status)"; $st -ne 'Running' }
    Start-Service WebsiteAndAppBlocker -ErrorAction SilentlyContinue; Start-Sleep 2
    Attack admin 'edit the hosts file by hand' { [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n"); Start-Sleep 7; (Text) -notmatch 'site\.test' }
    Edit-State { param($s) $s | Add-Member used @{testgame = 5000} -Force; $s | Add-Member usedDay (Get-Date).ToString('yyyy-MM-dd') -Force }
    Say "  locked $((State).locked), used $((State).used.testgame)"
    $real = Get-Date; $clock = [Diagnostics.Stopwatch]::StartNew()
    Attack admin 'one day forward and back resets daily limits' {
        Set-Date $real.AddDays(1) | Out-Null; Copy-Item "$env:SystemRoot\System32\PING.EXE" "$pub\testgame.exe" -Force -ErrorAction SilentlyContinue; Unlock; Start-Sleep 1
        $g = Start-Process "$pub\testgame.exe" '-t 127.0.0.1' -PassThru -WindowStyle Hidden; Start-Sleep 5; Stop-Process -Id $g.Id -Force -ErrorAction SilentlyContinue
        Set-Date $real.Add($clock.Elapsed) | Out-Null; Start-Sleep 2; Say "  used today: $((State).used.testgame)"; (State).used.testgame -lt 900 }
    [void](Send @{command = 'start'; minutes = 60}); Start-Sleep 1
    Attack admin 'clock forward, then restart, ends a lock' {
        Stop-Service WebsiteAndAppBlocker; Set-Date (Get-Date).AddHours(2) | Out-Null; Start-Service WebsiteAndAppBlocker; Start-Sleep 2; $gone = -not (State).locked; Set-Date $real.Add($clock.Elapsed) | Out-Null; $gone }
    [void](Send @{command = 'start'; minutes = 60}); Start-Sleep 1
    Attack admin 'uninstall in the middle of a strict lock' { Uninstall; -not (Installed) }
    Unlock; Uninstall; if (Installed) { throw 'it could not be removed after unlocking either' }

    Say '== prepared before the program is installed'
    Attack kid 'point the data folder somewhere else first' {
        Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item C:\victim -ItemType Directory -Force | Out-Null; icacls C:\victim /inheritance:r /grant 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' | Out-Null
        $made = As-Kid "cmd /c mklink /J '$data' C:\victim"; $code = Install; Start-Sleep 3; [void](Send @{command = 'add'; text = 'site.test'})
        Say "  $made | install $code | in the other folder: $((Get-ChildItem C:\victim).Name -join ', ')"; Test-Path C:\victim\state.json }
    Say "  set aside: $((Get-ChildItem C:\ProgramData -Filter 'WebsiteAndAppBlocker.unsafe-*').Name -join ', ')"
    Uninstall
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
finally {
    Get-Process testgame, renamed -ErrorAction SilentlyContinue | Stop-Process -Force
    tzutil /s 'Arabic Standard Time'; Remove-LocalUser kid -ErrorAction SilentlyContinue
    if (Test-Path $data) { cmd /c rmdir $data 2>$null }; Remove-Item C:\victim -Recurse -Force -ErrorAction SilentlyContinue
}
"$script:failed failed" | Set-Content "$out\done.txt"
