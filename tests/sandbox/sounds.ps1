# Runs INSIDE Windows Sandbox only. Listens to what the program really plays: the right moments sound, a try does not, and Windows adds nothing of its own.
try { . "$PSScriptRoot\common.ps1" } catch { throw }
$app = "$env:ProgramFiles\Website and App Blocker"
Add-Type @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Threading;
public static class Ear {
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices { }
  [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(1)] interface IDevices { int Enum(int f, int m, out IntPtr d); [PreserveSig] int Default(int f, int r, out IDevice d); }
  [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(1)] interface IDevice { int Activate(ref Guid id, int c, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
  [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(1)] interface IManager { int A(IntPtr g, int f, out IntPtr c); int B(IntPtr g, int f, out IntPtr v); int Sessions(out ISessions s); }
  [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(1)] interface ISessions { int Count(out int n); int Get(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
  [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(1)] interface ISession { int State(out int s); int N1(out IntPtr p); int N2(IntPtr p, IntPtr g); int N3(out IntPtr p); int N4(IntPtr p, IntPtr g); int N5(out Guid g); int N6(IntPtr g, IntPtr c); int N7(IntPtr n); int N8(IntPtr n); int N9(out IntPtr p); int N10(out IntPtr p); [PreserveSig] int Pid(out int id); [PreserveSig] int IsSystem(); }
  [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(1)] interface IMeter { int Peak(out float p); }
  static IDevice Device() { IDevice d; return ((IDevices)new Devices()).Default(0, 1, out d) == 0 ? d : null; }
  public static bool HasSpeakers() { return Device() != null; }
  static volatile bool on; static Thread t; static Dictionary<string, float> top; static string failure;
  public static void Start() { on = true; failure = null; top = new Dictionary<string, float>(); t = new Thread(Run); t.IsBackground = true; t.Start(); }
  public static string Failure { get { return failure; } }
  public static Dictionary<string, float> Stop() { on = false; t.Join(); return top; }
  static void Run() { try { var d = Device(); while (on) { var id = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"); object o; d.Activate(ref id, 23, IntPtr.Zero, out o); ISessions l; ((IManager)o).Sessions(out l); int n; l.Count(out n);
    for (int i = 0; i < n; i++) { object s; l.Get(i, out s); int pid; ((ISession)s).Pid(out pid); float p; ((IMeter)s).Peak(out p); if (p < 0.0005f) continue;
      string who = "Windows"; if (((ISession)s).IsSystem() != 0) try { who = Process.GetProcessById(pid).ProcessName; } catch { who = "gone"; }
      float was; top.TryGetValue(who, out was); if (p > was) top[who] = p; } Thread.Sleep(15); } } catch (Exception e) { failure = e.Message; } }
}
'@
function Tick-Box($name) { (Find-Part $name).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle() }
function State { (Send @{command = 'state'}).state }
# What was heard while the script ran, as "program: loudness".
function Listen([scriptblock]$act, $seconds = 5) {
    [Ear]::Start(); & $act; Start-Sleep $seconds; $script:heard = [Ear]::Stop()
    if ([Ear]::Failure) { throw [Ear]::Failure }
    Say "  heard: $(($heard.GetEnumerator() | ForEach-Object { '{0} {1:0.000}' -f $_.Key, $_.Value }) -join ', ')"
}
function Ours { $heard.ContainsKey('Locker.App') }
function Others { @($heard.Keys | Where-Object { $_ -ne 'Locker.App' }).Count }
function Unlock { [void](Send @{command = 'unlock-ask'}); [void](Send @{command = 'unlock-finish'; text = 'I choose to stop now'}) }

try {
    Clear-Program
    Remove-Item "$env:LOCALAPPDATA\WebsiteAndAppBlocker", C:\testgame.exe -Recurse -Force -ErrorAction SilentlyContinue
    Add-Type -OutputAssembly C:\testgame.exe -OutputType WindowsApplication -TypeDefinition 'class P { static void Main() { System.Threading.Thread.Sleep(900000); } }'
    $began = Get-Date
    $p = Start-Process (Get-ChildItem $PSScriptRoot\*-setup.exe | Select-Object -First 1).FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
    Check "installs (exit $($p.ExitCode))" { $p.ExitCode -eq 0 -and (Get-Service WebsiteAndAppBlocker).Status -eq 'Running' } 15
    [void](Send @{command = 'add'; text = 'testgame.exe'})
    $o = (State).options; $o.waitMinutes = 0; $o.tomorrow = $false; $o.soonMinutes = 0
    Check 'settings are accepted' { (Send @{command = 'options'; options = $o}).ok }
    Edit-State { param($s) $s.options.tomorrow = $false; $s.options.waitMinutes = 0; if ($s.later) { $s.later = @() } }
    Start-Process "$app\Locker.App.exe"
    Check 'the window opens' { Find-Part 'Settings' } 30
    Start-Sleep 6
    $speakers = [Ear]::HasSpeakers()
    Check 'the sandbox has speakers to listen to' { $speakers }
    if ($speakers) {
        Listen { (New-Object Media.SoundPlayer "$env:SystemRoot\Media\ding.wav").PlaySync() } 1
        Check 'the listener hears a Windows sound' { $heard.Count -gt 0 }

        Listen { [void](Send @{command = 'start'; minutes = 25}) }
        Check 'a lock sounds' { Ours }; Check 'and Windows stays quiet' { (Others) -eq 0 }
        Listen { Start-Process C:\testgame.exe }
        Check 'a try is counted without any sound' { ((State).days | Measure-Object attempts -Sum).Sum -ge 1 -and $heard.Count -eq 0 }
        Listen { Unlock }
        Check 'the end of a lock sounds' { -not (State).locked -and (Ours) -and (Others) -eq 0 }

        [void](Send @{command = 'start'; flag = $true}); Start-Sleep 3
        Edit-State { param($s) $s.sessionSeconds = 4 }
        Listen {} 8
        Check 'a rest sounds' { (State).resting -and (Ours) -and (Others) -eq 0 }
        Unlock; Start-Sleep 4

        [void](Send @{command = 'pause'; text = 'testgame'; flag = $true}); Start-Sleep 2
        Listen { Start-Process C:\testgame.exe }
        Check 'the pause sounds' { (State).ask.name -eq 'testgame' -and (Ours) -and (Others) -eq 0 }
        Press 'Close it'; Start-Sleep 4

        [void](Send @{command = 'pause'; text = 'testgame'; flag = $false}); [void](Send @{command = 'limit'; text = 'testgame'; minutes = 15})
        $today = Get-Date -Format yyyy-MM-dd
        Edit-State { param($s) $s | Add-Member usedDay $today -Force; $s | Add-Member used @{testgame = 590} -Force }; Start-Sleep 4
        Listen { Edit-State { param($s) $s | Add-Member used @{testgame = 605} -Force } } 6
        Check 'a limit coming near sounds' { (Ours) -and (Others) -eq 0 }
        Get-Process testgame -ErrorAction SilentlyContinue | Stop-Process -Force

        Pick 'Settings'; Start-Sleep 1; Shot 'settings'
        Tick-Box 'Sounds'; Start-Sleep 1
        Check 'the choice is kept' { (Get-Content "$env:LOCALAPPDATA\WebsiteAndAppBlocker\window.json" -Raw | ConvertFrom-Json).sounds -eq $false }
        Listen { [void](Send @{command = 'start'; minutes = 25}) }
        Check 'turned off, a lock is silent' { (State).locked -and $heard.Count -eq 0 }
        Unlock; Start-Sleep 3
        Tick-Box 'Sounds'; Start-Sleep 3
        Listen { [void](Send @{command = 'start'; minutes = 25}) }
        Check 'turned on again, a lock sounds' { (State).locked -and (Ours) }
        Unlock; Start-Sleep 3
    }
    # What a screen reader does with the other switches must count too.
    Pick 'Settings'; Start-Sleep 1
    $was = (State).options.nearLimit; Tick-Box 'Notice near a daily limit'
    Check 'a switch set by a screen reader is saved' { (State).options.nearLimit -ne $was } 5
    Pick 'Schedule'; Start-Sleep 1; $was = @((State).week).Count
    $cell = Find-Part 'Monday at 3:00'
    $cell.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
    Check "an hour set by a screen reader is saved ($($cell.Current.Name))" { @((State).week).Count -eq $was + 1 } 5
    $cell.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1
    Pick 'Settings'; Start-Sleep 1; Pick 'العربية'
    Check 'the language set by a screen reader changes' { Find-Part 'الإعدادات' } 5
    Check 'the window is still running' { Get-Process Locker.App }
    Check-Service $began
}
catch { $script:failed++; Say "STOPPED $_ $($_.ScriptStackTrace)" }
finally { Get-Process testgame -ErrorAction SilentlyContinue | Stop-Process -Force }
"$script:failed failed" | Set-Content "$out\done.txt"
