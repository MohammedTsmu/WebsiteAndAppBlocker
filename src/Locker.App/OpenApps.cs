using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Locker.Core;

namespace Locker.App;

static class OpenApps
{
    /// <summary>Programs with a window, except Windows itself.</summary>
    public static IEnumerable<(string Name, string Title)> List()
    {
        var found = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                if (p.MainWindowTitle is { Length: > 0 } title && !Names.IsProtectedApp(p.ProcessName)) found.TryAdd(p.ProcessName, title);
        return found.Select(f => (f.Key, f.Value));
    }

    /// <summary>Asks blocked programs to close by themselves, so they can offer to save. The service closes what is left.</summary>
    public static void AskToClose(IEnumerable<string> apps)
    {
        var names = apps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
            using (p)
                if (p.SessionId == session && names.Contains(p.ProcessName) && !Names.IsProtectedApp(p.ProcessName))
                    try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
    }

    /// <summary>Opens the program again after its pause. Only one that this person, Windows or an administrator put there: another user must not choose what runs here.</summary>
    public static bool Reopen(string? path)
    {
        try
        {
            if (path is null || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path)) return false;
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
            var owner = new System.IO.FileInfo(path).GetAccessControl().GetOwner(typeof(System.Security.Principal.SecurityIdentifier))?.Value;
            if (owner is null || (owner != me.User?.Value && owner is not ("S-1-5-18" or "S-1-5-32-544") && !owner.StartsWith("S-1-5-80-956008885-", StringComparison.Ordinal))) return false;
            using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(path) });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>The program in front, for daily limits. 0 when the screen is locked or nothing is open.</summary>
    public static int Front()
    {
        var window = GetForegroundWindow();
        if (window == 0) return 0;
        // Store apps sit inside a frame that belongs to Windows.
        var inner = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
        _ = GetWindowThreadProcessId(inner == 0 ? window : inner, out var id);
        return id;
    }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string kind, string? title);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint window, out int id);
}
