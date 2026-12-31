namespace Locker.Core;

public sealed record RunningApp(int Id, long Started, string Name, string? Path, string? OriginalName, int SessionId);

public interface IAppHost
{
    /// <summary>Only processes whose name could matter need full details.</summary>
    IEnumerable<RunningApp> List();
    bool Close(RunningApp app);
    /// <summary>True when Windows itself put the file there. A copy made by a person is not.</summary>
    bool BelongsToWindows(string path);
}

/// <summary>Decides which running programs to close. Never touches Windows or background services.</summary>
public sealed class AppGuard(IAppHost host, TimeProvider time, string windowsFolder)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    readonly HashSet<(int, long)> graced = [];
    readonly Dictionary<string, long> lastAttempt = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, long> since = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Closes blocked and quiet apps. Returns new attempts to open a blocked one, and the watched apps that are open.</summary>
    public (int Attempts, IReadOnlyCollection<(string Name, int Id)> Running) Sweep(IReadOnlyCollection<string> blocked, IReadOnlyCollection<string>? watched = null, IReadOnlyCollection<string>? quiet = null)
    {
        var names = blocked.Concat(quiet ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var watch = (watched ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) { since.Clear(); graced.Clear(); if (watch.Count == 0) return (0, []); }

        var counted = blocked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var running = new List<(string, int)>();
        foreach (var gone in since.Keys.Where(k => !names.Contains(k)).ToList()) since.Remove(gone);
        var added = names.Where(n => since.TryAdd(n, time.GetTimestamp())).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attempts = 0;

        foreach (var app in host.List())
        {
            if (Match(app, watch) is { } seen) running.Add((seen, app.Id));
            if (Match(app, names) is not { } name) continue;
            var key = (app.Id, app.Started);
            if (added.Contains(name)) graced.Add(key); // was open before: leave time to save work
            if (graced.Contains(key) && time.GetElapsedTime(since[name]) < Grace) continue;
            if (!host.Close(app) || graced.Contains(key) || !counted.Contains(name)) continue;

            // One launch often starts several processes; count it once.
            var now = time.GetTimestamp();
            if (!lastAttempt.TryGetValue(app.Name, out var before) || time.GetElapsedTime(before, now) > TimeSpan.FromSeconds(5)) attempts++;
            lastAttempt[app.Name] = now;
        }
        return (attempts, running);
    }

    string? Match(RunningApp app, HashSet<string> names)
    {
        if (app.SessionId == 0 || app.Path is null) return null;
        var name = names.Contains(app.Name) ? app.Name : app.OriginalName is not null && names.Contains(app.OriginalName) ? app.OriginalName : null;
        if (name is null) return null;
        // Where a program lives says whether it is part of Windows. Its name does not: anyone can rename a game to explorer.
        var inside = app.Path.StartsWith(windowsFolder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        return inside && host.BelongsToWindows(app.Path) ? null : name;
    }
}
