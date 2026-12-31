using Locker.Core;

namespace Locker.Core.Tests;

/// <summary>A clock the tests move by hand. Starts on Sunday 2027-01-03 at 09:30 UTC.</summary>
sealed class FakeClock : TimeProvider, IUptime
{
    public DateTimeOffset Wall = new(2027, 1, 3, 9, 30, 0, TimeSpan.Zero);
    long mono;
    public override DateTimeOffset GetUtcNow() => Wall;
    public TimeZoneInfo Zone = TimeZoneInfo.Utc;
    public override TimeZoneInfo LocalTimeZone => Zone;
    public string Boot { get; set; } = "first";
    public double Seconds => TimeSpan.FromTicks(mono).TotalSeconds;
    public override long GetTimestamp() => mono;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public void Go(TimeSpan by) { Wall += by; mono += by.Ticks; }
}

/// <summary>Pretend processes. Nothing real is ever listed or closed by the tests.</summary>
sealed class FakeApps : IAppHost
{
    public readonly List<RunningApp> Running = [];
    public readonly List<string> Closed = [];
    public readonly HashSet<string> Copied = [];
    public bool BelongsToWindows(string path) => !Copied.Contains(path);
    public IEnumerable<RunningApp> List() => Running.ToList();
    public bool Close(RunningApp app) { Running.Remove(app); Closed.Add(app.Name); return true; }
    public void Open(string name, string? path = null, string? original = null, int session = 1) =>
        Running.Add(new(Running.Count + Closed.Count + 100, 1, name, path ?? $@"C:\Apps\{name}.exe", original, session));
}
