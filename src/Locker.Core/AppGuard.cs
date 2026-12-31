namespace Locker.Core;

public sealed record RunningApp(int Id, long Started, string Name, string? Path, string? OriginalName, int SessionId);

/// <summary>Expired: its ten minutes just ended, so an open one has to close or be asked about again.</summary>
public sealed record PausedApp(string Name, bool Expired = false);

public sealed record AskedApp(string Name, string? Path, bool Open);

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
    readonly Dictionary<string, (bool Expired, long At)> pausedSince = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(int, long), string> wasOpen = [];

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

    /// <summary>
    /// Outside a lock: closes a paused app when it is opened, so the window can ask why. One that was open before the pause
    /// began is left alone, with everything it starts. One whose ten minutes are over gets time to save.
    /// </summary>
    public IReadOnlyList<AskedApp> Pause(IReadOnlyCollection<PausedApp> paused)
    {
        var names = paused.ToDictionary(p => p.Name, p => p.Expired, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in pausedSince.Keys.Where(k => !names.ContainsKey(k)).ToList()) pausedSince.Remove(gone);
        if (names.Count == 0) { wasOpen.Clear(); return []; }

        var match = names.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = names.Keys.Where(n => pausedSince.TryAdd(n, (names[n], time.GetTimestamp()))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var running = host.List().Select(a => (App: a, Name: Match(a, match), Key: (a.Id, a.Started))).Where(r => r.Name is not null).ToList();
        foreach (var gone in wasOpen.Where(w => !match.Contains(w.Value) || !running.Exists(r => r.Key == w.Key)).ToList()) wasOpen.Remove(gone.Key);

        var asked = new Dictionary<string, AskedApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, name, key) in running)
        {
            var (expired, at) = pausedSince[name!];
            if (added.Contains(name!) || wasOpen.ContainsValue(name!)) wasOpen[key] = name!;
            if (!wasOpen.ContainsKey(key)) { if (host.Close(app)) asked.TryAdd(name!, new(name!, app.Path, false)); }
            else if (expired && added.Contains(name!)) asked.TryAdd(name!, new(name!, app.Path, true));
            else if (expired && time.GetElapsedTime(at) >= Grace) host.Close(app);
        }
        return [.. asked.Values];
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
