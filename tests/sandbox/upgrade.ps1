# Runs INSIDE Windows Sandbox only. Installs the published version 1, uses it, then installs version 2 over it.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
function Installed1 { Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object DisplayName -EQ 'Website And App Blocker' }

try {
    # Start clean, even in a sandbox that was used before.
    Clear-Program
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker" -Recurse -Force -ErrorAction SilentlyContinue
    [IO.File]::WriteAllText($hosts, "10.1.2.3 my-own-server`r`n")

    # The lists exactly as version 1 writes them, with entries real people type.
    $lists = New-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker" -ItemType Directory
    [IO.File]::WriteAllLines("$lists\blocked_websites.txt", [string[]]('example.com', 'https://www.reddit.com/', 'YouTube.com', 'not a site'))
    [IO.File]::WriteAllLines("$lists\blocked_apps.txt", [string[]]('testgame', 'chrome.exe', 'explorer', 'My.Game'))

    $p = Start-Process msiexec "/i `"$PSScriptRoot\v1.msi`" /qn /norestart /l*v `"$out\v1.log`"" -PassThru -Wait
    Check "version 1 installs (exit $($p.ExitCode))" { $p.ExitCode -eq 0 -and (Installed1) }
    $exe = Get-ChildItem "$env:ProgramFiles", "${env:ProgramFiles(x86)}" -Recurse -Filter WebsiteAndAppBlocker.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    Say "version 1 is in $($exe.FullName)"
    Start-Process $exe.FullName
    Check 'version 1 runs' { Get-Process WebsiteAndAppBlocker } 10
    # Version 1 starts working after its sign-in window. No password is set, so Login is enough.
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    Check 'version 1 asks to sign in' { (Get-Process WebsiteAndAppBlocker).MainWindowHandle -ne 0 } 40
    Start-Sleep 2
    $window = [Windows.Automation.AutomationElement]::FromHandle((Get-Process WebsiteAndAppBlocker).MainWindowHandle)
    $login = $window.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), 'Login'))
    $login.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Check 'version 1 blocks through the hosts file' { (Text) -match '127\.0\.0\.1 example\.com # Blocked by' } 15
    Start-Sleep 2; Shot 'v1'

    $setup = (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName
    $p = Start-Process $setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=$out\setup.log" -PassThru -Wait
    Check "version 2 installs (exit $($p.ExitCode))" { $p.ExitCode -eq 0 }
    Check 'version 1 is closed' { -not (Get-Process WebsiteAndAppBlocker -ErrorAction SilentlyContinue) }
    Check 'version 1 is uninstalled' { -not (Installed1) }
    Check 'version 1 files are gone' { -not (Test-Path $exe.FullName) }
    Check 'old blocks are cleared' { (Text) -notmatch 'Blocked by|example\.com' } 10
    Check 'own hosts lines stay' { (Text) -match '10\.1\.2\.3 my-own-server' }
    Check 'the old lists were not deleted' { Test-Path "$lists\blocked_websites.txt" }

    Start-Process "$env:ProgramFiles\Website and App Blocker\Locker.App.exe"
    Check 'lists move to version 2' { (Send @{command = 'state'}).state.targets.Count -gt 0 } 60
    $names = @((Send @{command = 'state'}).state.targets | ForEach-Object { "$($_.kind):$($_.name)" })
    Say "moved: $($names -join ', ')"
    foreach ($n in 'Site:example.com', 'Site:reddit.com', 'Site:youtube.com', 'App:testgame', 'App:chrome', 'App:My.Game') { Check "moved $n" { $names -contains $n } }
    Check 'Windows itself and nonsense are left out' { -not ($names -match 'explorer|not a') }
    Check 'nothing is locked until the person asks' { -not (Send @{command = 'state'}).state.locked }
    Start-Sleep 2; Shot 'v2'
    [void](Send @{command = 'options'; options = @{waitMinutes = 0}})
    Check 'a moved site is blocked in a lock' { [void](Send @{command = 'start'; minutes = 25}); (Text) -match '0\.0\.0\.0 reddit\.com' } 5

    [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'})
    Uninstall
    Check 'uninstall frees everything' { (Text) -notmatch 'reddit|managed block' } 20
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
"$script:failed failed" | Set-Content "$out\done.txt"
