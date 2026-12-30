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
