# Runs INSIDE Windows Sandbox only. Updates the previous version 2 in the middle of a lock.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
try {
    Clear-Program
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker" -Recurse -Force -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n")
    $p = Start-Process "$PSScriptRoot\previous.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    $app = "$env:ProgramFiles\Website and App Blocker"
    Check "previous version installs: $((Get-Item "$app\Locker.App.exe").VersionInfo.FileVersion)" { $p.ExitCode -eq 0 }
    [void](Send @{command = 'add'; text = 'example.com'}); [void](Send @{command = 'add'; text = 'testgame.exe'})
    [void](Send @{command = 'options'; options = @{strict = $true; wait = $false; notify = $false}})
    [void](Send @{command = 'start'; minutes = 90})
    Check 'previous version locks' { (Text) -match '0\.0\.0\.0 example\.com' } 5

    $setup = (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName
    $p = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check "update installs: $((Get-Item "$app\Locker.App.exe").VersionInfo.FileVersion)" { $p.ExitCode -eq 0 }
    $s = (Send @{command = 'state'}).state
    Say "after: locked=$($s.locked) left=$($s.remainingSeconds) options=$($s.options | ConvertTo-Json -Compress)"
    Check 'the lock goes on' { $s.locked -and $s.remainingSeconds -gt 5000 -and (Text) -match '0\.0\.0\.0 example\.com' }
    Check 'the list is kept' { $s.targets.Count -eq 2 }
    Check 'old settings are carried over' { $s.options.strict -and $s.options.waitMinutes -eq 0 -and $s.options.soonMinutes -eq 0 }
    Check 'new settings start at their defaults' { $s.options.focus -eq 50 -and $s.options.rounds -eq 3 -and -not $s.options.browser }
    Start-Process "$app\Locker.App.exe"
    Check 'window opens' { (Get-Process Locker.App).MainWindowHandle -ne 0 } 25
    Start-Sleep 3; Shot 'updated'
    [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'})
    Uninstall
    Check 'uninstall frees everything' { (Text) -notmatch 'example|managed block' } 20
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
"$script:failed failed" | Set-Content "$out\done.txt"
