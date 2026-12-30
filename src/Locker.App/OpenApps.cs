using System.Diagnostics;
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
    public static void AskToClose(IEnumerable<Target> targets)
    {
        var names = targets.Where(t => t.Kind == TargetKind.App && t.Enabled).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
            using (p)
                if (p.SessionId == session && names.Contains(p.ProcessName) && !Names.IsProtectedApp(p.ProcessName))
                    try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
    }
}
