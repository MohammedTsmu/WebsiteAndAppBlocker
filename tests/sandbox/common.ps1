# Shared by the tests that run INSIDE Windows Sandbox.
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
    # Ready before connecting: the service hangs up on a program that says nothing for two seconds.
    $bytes = [Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress -Depth 5) + "`n")
    $pipe = New-Object IO.Pipes.NamedPipeClientStream '.', 'WebsiteAndAppBlocker.v2', 'InOut'
    try {
        $pipe.Connect(5000)
        $pipe.Write($bytes, 0, $bytes.Length); $pipe.Flush()
        (New-Object IO.StreamReader $pipe, ([Text.Encoding]::UTF8)).ReadLine() | ConvertFrom-Json
    } finally { $pipe.Dispose() }
}
# The service must keep its own identity after answering people: it saves, and it logs no trouble with its pipe.
function Check-Service($since) {
    Check 'the service saves its state' { (Get-Item 'C:\ProgramData\WebsiteAndAppBlocker\state.json').LastWriteTime -gt $since -and (Send @{command = 'state'}).state.problem -ne 'save' } 15
    $errors = @(Get-WinEvent -FilterHashtable @{LogName = 'Application'; Level = 1, 2} -ErrorAction SilentlyContinue | Where-Object { $_.TimeCreated -gt $since -and "$($_.ProviderName) $($_.Message)" -match 'Locker' })
    $errors | Select-Object -First 3 | ForEach-Object { Say "  $($_.Message -replace '\s+', ' ' -replace '^(.{300}).*', '$1')" }
    Check "the service logs no errors ($($errors.Count))" { $errors.Count -eq 0 }
}
# A strict lock rightly refuses to be uninstalled, so tests open it first.
function Uninstall { Start-Process "$env:ProgramFiles\Website and App Blocker\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait; Start-Sleep 2 }
function Installed { [bool](Get-Service WebsiteAndAppBlocker -ErrorAction SilentlyContinue) }
# Moves time along without waiting for it: only possible with the service stopped, as an administrator.
function Edit-State([scriptblock]$change) {
    $file = 'C:\ProgramData\WebsiteAndAppBlocker\state.json'
    Stop-Service WebsiteAndAppBlocker
    $s = Get-Content $file -Raw -Encoding utf8 | ConvertFrom-Json
    & $change $s
    [IO.File]::WriteAllText($file, ($s | ConvertTo-Json -Depth 6 -Compress))
    Start-Service WebsiteAndAppBlocker; Start-Sleep 1
}
# Tests start clean, also after one that stopped half way through a lock.
function Clear-Program {
    Get-Process Locker.App -ErrorAction SilentlyContinue | Stop-Process -Force
    # Without the service it can always be removed, whatever an earlier test left in the saved state.
    if (Installed) { Stop-Service WebsiteAndAppBlocker -Force -ErrorAction SilentlyContinue; Uninstall }
    if (Installed) { throw 'an earlier copy could not be removed' }
}
function Shot($name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($image).CopyFromScreen(0, 0, 0, 0, $image.Size)
    $image.Save("$out\$name.png")
}
function Address($name) { try { [Net.Dns]::GetHostAddresses($name).IPAddressToString | Where-Object { $_ -notin '0.0.0.0', '::' } | Select-Object -First 1 } catch {} }
function Text { for ($i = 0; ; $i++) { try { return [IO.File]::ReadAllText($hosts) } catch { if ($i -eq 10) { throw }; Start-Sleep -Milliseconds 100 } } } # the service may be writing it

# ---- Browsers and a stand-in for a VPN ----
Add-Type @'
using System; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading;
public static class Tunnel { // stands in for a VPN exit: answers every name itself and never asks Windows
  public static string Seen = ""; // what really arrived
  public static void Start(int port) { var l = new TcpListener(IPAddress.Loopback, port); l.Start();
    var t = new Thread(() => { while (true) { var c = l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => { try { using (c) { var s = c.GetStream(); var b = new byte[8192]; int n = s.Read(b, 0, b.Length); var q = Encoding.ASCII.GetString(b, 0, n); lock (typeof(Tunnel)) Seen += q.Split((char)13)[0] + "; ";
      var body = "<title>REACHED</title>hello"; var a = q.StartsWith("CONNECT") ? "HTTP/1.1 502 No\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" : "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nCache-Control: no-store\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n" + body;
      var o = Encoding.ASCII.GetBytes(a); s.Write(o, 0, o.Length); } } catch {} }); } }); t.IsBackground = true; t.Start(); }
}
'@
function Visit($b, $url) { # REACHED, or the title of the error page
    $at = "http://127.0.0.1:$($b.port)/json"
    $tab = Invoke-RestMethod -Method Put "$at/new?$url"; $title = ''
    for ($i = 0; $i -lt 10; $i++) { Start-Sleep -Milliseconds 400; $title = ((Invoke-RestMethod "$at/list") | Where-Object id -EQ $tab.id).title; if ($title -eq 'REACHED') { break } }
    [void](Invoke-RestMethod "$at/close/$($tab.id)")
    $script:last = "$url -> $title | tunnel saw: $(([Tunnel]::Seen -split '; ' | Where-Object { $_ -match ([Uri]$url).Host }) -join ', ')"; [Tunnel]::Seen = ''
    $title
}
function Open($b, $more) {
    $b.port = Get-Random -Minimum 20000 -Maximum 40000
    $b.process = Start-Process $b.exe "--headless=new --no-first-run --user-data-dir=C:\profile$($b.port) --remote-debugging-port=$($b.port) $more about:blank" -PassThru
    for ($i = 0; $i -lt 40; $i++) { try { [void](Invoke-RestMethod "http://127.0.0.1:$($b.port)/json/version"); return } catch { Start-Sleep -Milliseconds 500 } }
    throw "$($b.name) did not open"
}
function Close($b) { Stop-Process -Id $b.process.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }

# ---- The window ----
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Find-Part($name) {
    $window = [Windows.Automation.AutomationElement]::FromHandle((Get-Process Locker.App).MainWindowHandle)
    $window.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $name)) | Where-Object { -not $_.Current.IsOffscreen } | Select-Object -First 1
}
function Press($name) { (Find-Part $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
# Finds a part, and says what was there instead when it takes a while.
function Wait-Part($name) {
    $from = Get-Date
    while ($true) {
        $part = try { Find-Part $name } catch { $null }
        $ms = [int]((Get-Date) - $from).TotalMilliseconds
        if ($part) { if ($missed) { Say "  '$name' came after $ms ms" }; return $part }
        if (-not $missed) {
            $missed = $true; Shot "missing-$name"
            $p = Get-Process Locker.App -ErrorAction SilentlyContinue
            Say "  '$name' is missing: running $(@($p).Count), window $($p.MainWindowHandle) '$($p.MainWindowTitle)', answers $($p.Responding)"
            try {
                $all = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle).FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)
                Say "  parts: $((@($all) | Select-Object -First 25 | ForEach-Object { "$($_.Current.Name)$(if ($_.Current.IsOffscreen) { ' (hidden)' })" }) -join ' | ')"
            } catch { Say "  parts: $_" }
        }
        if ($ms -gt 10000) { throw "'$name' never came" }
        Start-Sleep -Milliseconds 200
    }
}
function Pick($name) { (Wait-Part $name).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
