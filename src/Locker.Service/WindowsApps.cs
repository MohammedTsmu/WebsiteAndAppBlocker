using System.Collections.Concurrent;
using System.Diagnostics;
using Locker.Core;

namespace Locker.Service;

sealed class WindowsApps : IAppHost
{
    readonly ConcurrentDictionary<string, string?> originals = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<RunningApp> List()
    {
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.SessionId == 0) continue;
                var handle = Native.OpenProcess(Native.QueryLimited, false, p.Id);
                if (handle == 0) continue;
                RunningApp? app = null;
                try
                {
                    if (Native.GetProcessTimes(handle, out var created, out _, out _, out _) && Native.PathOf(handle) is { } path)
                        app = new(p.Id, created, Path.GetFileNameWithoutExtension(path), path, Original(path), p.SessionId);
                }
                finally { Native.CloseHandle(handle); }
                if (app is not null) yield return app;
            }
        }
    }

    public bool Close(RunningApp app)
    {
        var handle = Native.OpenProcess(Native.QueryLimited | Native.Terminate, false, app.Id);
        if (handle == 0) return false;
        try
        {
            // The number may have been reused by another program, and Windows stops if a critical one ends.
            return Native.GetProcessTimes(handle, out var created, out _, out _, out _) && created == app.Started
                && Native.IsProcessCritical(handle, out var critical) && !critical
                && Native.TerminateProcess(handle, 1);
        }
        finally { Native.CloseHandle(handle); }
    }

    string? Original(string path)
    {
        if (originals.Count > 5000) originals.Clear();
        return originals.GetOrAdd(path, static p =>
        {
            try { return Path.GetFileNameWithoutExtension(FileVersionInfo.GetVersionInfo(p).OriginalFilename); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        });
    }
}
