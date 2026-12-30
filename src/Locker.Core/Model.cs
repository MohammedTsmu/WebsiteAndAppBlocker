using System.Text.Json;
using System.Text.Json.Serialization;

namespace Locker.Core;

public enum TargetKind { Site, App }

public sealed record Target(string Name, TargetKind Kind, bool Enabled = true);

public sealed record Options(bool Strict = true, bool Wait = true, bool Notify = true);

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
    public double SessionSeconds { get; set; }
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
    public DateTime SavedUtc { get; set; }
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
    string? Password = null);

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
    string? Problem);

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
