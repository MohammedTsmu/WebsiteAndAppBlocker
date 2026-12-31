using System.Text.Json;
using System.Text.Json.Serialization;

namespace Locker.Core;

public enum TargetKind { Site, App }

/// <summary>Limit: minutes a day for an app, 0 for none. It holds with or without a lock.</summary>
public sealed record Target(string Name, TargetKind Kind, bool Enabled = true, int Limit = 0);

/// <summary>Every setting that affects blocking. Wait and Notify are how 2.0 stored two of them; <see cref="Clean"/> converts them.</summary>
public sealed record Options(
    bool Strict = true, bool? Wait = null, bool? Notify = null,
    int Focus = 50, int Rest = 10, int Rounds = 3,
    int WaitMinutes = 10, int BreakMinutes = 5,
    bool Browser = false, bool CloseVpn = false, bool WarnVpn = true,
    int SoonMinutes = 5, bool NearLimit = true)
{
    /// <summary>The allowed range of each number. The window reads the same table.</summary>
    public static readonly IReadOnlyDictionary<string, (int Least, int Most, int Step)> Ranges = new Dictionary<string, (int, int, int)>
    {
        ["focus"] = (10, 120, 5), ["rest"] = (3, 30, 1), ["rounds"] = (2, 8, 1),
        ["wait"] = (0, 30, 5), ["break"] = (0, 10, 1), ["soon"] = (0, 15, 5),
    };

    public Options Clean() => this with
    {
        Wait = null, Notify = null,
        Focus = Fit("focus", Focus), Rest = Fit("rest", Rest), Rounds = Fit("rounds", Rounds),
        WaitMinutes = Fit("wait", Wait == false ? 0 : WaitMinutes), BreakMinutes = Fit("break", BreakMinutes),
        SoonMinutes = Fit("soon", Notify == false ? 0 : SoonMinutes),
    };

    static int Fit(string name, int value) => Math.Clamp(value, Ranges[name].Least, Ranges[name].Most);

    /// <summary>True when going to the other settings would make a lock easier to escape.</summary>
    public bool Loosens(Options next) => (Strict && !next.Strict) || next.WaitMinutes < WaitMinutes || next.BreakMinutes > BreakMinutes
        || (Browser && !next.Browser) || (CloseVpn && !next.CloseVpn);
}

public sealed class DayStats
{
    public double FocusSeconds { get; set; }
    public int Attempts { get; set; }
}

/// <summary>Everything that must survive a restart. Lives in ProgramData, writable by the service only.</summary>
public sealed class LockerState
{
    public int Version { get; set; } = 2;
    public List<Target> Targets { get; set; } = [];
    /// <summary>Scheduled hours: day * 24 + hour, Sunday = 0.</summary>
    public SortedSet<int> Week { get; set; } = [];
    public Options Options { get; set; } = new();
    /// <summary>What is left of the part that runs now: a single lock, one round, or the rest after it.</summary>
    public double SessionSeconds { get; set; }
    /// <summary>The full length of that part.</summary>
    public double SessionLength { get; set; }
    /// <summary>0: a single lock. Otherwise the round that runs, or that the rest follows.</summary>
    public int Round { get; set; }
    public bool Resting { get; set; }
    /// <summary>Fixed when the lock starts, so changing the settings never changes a running lock.</summary>
    public int Rounds { get; set; }
    public int RoundFocus { get; set; }
    public int RoundRest { get; set; }
    /// <summary>The person asked to close VPN programs until this lock ends.</summary>
    public bool VpnOff { get; set; }
    /// <summary>Seconds each app was used on <see cref="UsedDay"/>.</summary>
    public Dictionary<string, double> Used { get; set; } = [];
    public string? UsedDay { get; set; }
    public double BreakSeconds { get; set; }
    /// <summary>The lock for which the single break was already used.</summary>
    public bool BreakUsed { get; set; }
    /// <summary>Null: not requested. Above zero: waiting. Zero or below: ready, until the window closes.</summary>
    public double? UnlockSeconds { get; set; }
    /// <summary>Local time until which the schedule is skipped after an early unlock.</summary>
    public DateTime? SkipScheduleUntil { get; set; }
    public SortedDictionary<string, DayStats> Days { get; set; } = [];
    public string? PasswordHash { get; set; }
    public string? RecoveryHash { get; set; }
    /// <summary>When this was saved, by the trusted clock: the computer's clock minus <see cref="Jump"/>.</summary>
    public DateTime SavedUtc { get; set; }
    /// <summary>Which start of Windows it was saved in, and how long Windows had been running. Within one start this cannot be faked by moving the clock.</summary>
    public string? Boot { get; set; }
    public double SavedUp { get; set; }
    /// <summary>Seconds the computer's clock was moved while something depended on it.</summary>
    public double Jump { get; set; }
    /// <summary>The time zone the schedule follows, and the day on which Windows was seen using another one.</summary>
    public string? Zone { get; set; }
    public string? ZoneDay { get; set; }
    /// <summary>What was asked to become weaker. It starts on the first day after <see cref="Change.Day"/>.</summary>
    public List<Change> Later { get; set; } = [];
}

/// <summary>Kind is the command: "limit", "remove" or "options".</summary>
public sealed record Change(string Kind, string Day, string? Name = null, int Limit = 0, Options? Options = null);

/// <summary>Who sent a command: our own window, and somebody with an administrator account.</summary>
public sealed record Caller(bool Window, bool Admin);

/// <summary>How long Windows has been running, sleep included, whatever happens to the clock.</summary>
public interface IUptime
{
    /// <summary>Different after every start of Windows.</summary>
    string Boot { get; }
    double Seconds { get; }
}

/// <summary>One command from the window to the service.</summary>
public sealed record Request(
    string Command,
    string? Text = null,
    bool? Flag = null,
    int? Minutes = null,
    int[]? Hours = null,
    string[]? Items = null,
    Options? Options = null,
    string? Password = null,
    int? Front = null); // the process whose window is in front, sent along with "state"

public sealed record DayView(string Date, int FocusMinutes, int Attempts);

/// <summary>What the window may see. Never contains hashes.</summary>
public sealed record StateView(
    IReadOnlyList<Target> Targets,
    int[] Week,
    Options Options,
    bool Locked,
    bool OnBreak,
    bool BreakAvailable,
    int RemainingSeconds,
    int BreakSeconds,
    int? UnlockSeconds,
    bool UnlockReady,
    DateTime? NextStart,
    bool HasPassword,
    IReadOnlyList<DayView> Days,
    string? Problem,
    int Round = 0,
    int Rounds = 0,
    bool Resting = false,
    int RoundFocus = 0,
    int RoundRest = 0,
    int LengthSeconds = 0,
    int TotalSeconds = 0,
    bool VpnOff = false,
    IReadOnlyDictionary<string, int>? Used = null,
    IReadOnlyList<Change>? Later = null);

/// <summary>Text: a new recovery code, or "later" when the change starts tomorrow.</summary>
public sealed record Response(bool Ok, string? Error = null, string? Text = null, StateView? State = null);

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };
}

public static class Product
{
    public const string PipeName = "WebsiteAndAppBlocker.v2";
    public const string ServiceName = "WebsiteAndAppBlocker";
    public static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WebsiteAndAppBlocker");
    public static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
}
