namespace Locker.Core;

public sealed record RunningApp(int Id, long Started, string Name, string? Path, string? OriginalName, int SessionId);

public interface IAppHost
{
    /// <summary>Only processes whose name could matter need full details.</summary>
    IEnumerable<RunningApp> List();
    bool Close(RunningApp app);
}

/// <summary>Decides which running programs to close. Never touches Windows or background services.</summary>
public sealed class AppGuard(IAppHost host, TimeProvider time, string windowsFolder)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    readonly HashSet<(int, long)> graced = [];
    readonly Dictionary<string, long> lastAttempt = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> since = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the number of new attempts to open a blocked app.</summary>
    public int Sweep(IReadOnlyCollection<string> blocked)
    {
        if (blocked.Count == 0) { since.Clear(); graced.Clear(); return 0; }

        var names = blocked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in since.Keys.Where(k => !names.Contains(k)).ToList()) since.Remove(gone);
        var added = names.Where(n => since.TryAdd(n, time.GetTimestamp())).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attempts = 0;

        foreach (var app in host.List())
        {
            if (Match(app, names) is not { } name) continue;
            var key = (app.Id, app.Started);
            if (added.Contains(name)) graced.Add(key); // was open before: leave time to save work
            if (graced.Contains(key) && time.GetElapsedTime(since[name]) < Grace) continue;
            if (!host.Close(app) || graced.Contains(key)) continue;

            // One launch often starts several processes; count it once.
            var now = time.GetTimestamp();
            if (!lastAttempt.TryGetValue(app.Name, out var before) || time.GetElapsedTime(before, now) > TimeSpan.FromSeconds(5)) attempts++;
            lastAttempt[app.Name] = now;
        }
        return attempts;
    }

    string? Match(RunningApp app, HashSet<string> names)
    {
        if (app.SessionId == 0 || app.Path is null || Names.IsProtectedApp(app.Name)) return null;
        if (app.Path.StartsWith(windowsFolder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        return names.Contains(app.Name) ? app.Name
            : app.OriginalName is not null && names.Contains(app.OriginalName) ? app.OriginalName : null;
    }
}
