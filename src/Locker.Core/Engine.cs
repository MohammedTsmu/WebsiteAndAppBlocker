namespace Locker.Core;

/// <summary>What Windows should look like now. Watched apps have a daily limit that is not used up.</summary>
public sealed record Wanted(IReadOnlyList<string> Domains, IReadOnlyList<string> Apps, IReadOnlyList<string> Watched, IReadOnlyList<string> VpnApps, IReadOnlyList<string> BrowserSites);

/// <summary>
/// All the rules in one place. When two of them meet, the stricter one wins:
/// a scheduled hour outranks the rest between rounds, and a used-up daily limit outranks both.
/// </summary>
public sealed class Engine
{
    public const int ReadySeconds = 10 * 60, MaxLimit = 24 * 60;
    const int MaxFailures = 5, HoursInWeek = 168, MaxTargets = 500;

    readonly Lock gate = new();
    readonly IStateStore store;
    readonly TimeProvider time;
    readonly LockerState s;
    long lastTick, lastSave;
    int failures;
    long failedAt;
    (int Id, long At)? front;

    public string? Problem { get; set; }

    public Engine(IStateStore store, TimeProvider time)
    {
        this.store = store;
        this.time = time;
        s = store.Load();
        s.Options = s.Options.Clean();
        lastTick = lastSave = time.GetTimestamp();

        // Time passes while the computer is off. A clock set backwards never adds time.
        var away = s.SavedUtc == default ? 0 : Math.Max(0, (time.GetUtcNow().UtcDateTime - s.SavedUtc).TotalSeconds);
        Pass(away);
        if (s.UnlockSeconds is { } u) s.UnlockSeconds = u - away;
        Settle();
    }

    DateTime Now => time.GetLocalNow().DateTime;
    static int Slot(DateTime t) => (int)t.DayOfWeek * 24 + t.Hour;
    bool Scheduled => s.Week.Contains(Slot(Now)) && !(s.SkipScheduleUntil > Now);
    bool Locked => s.SessionSeconds > 0 || Scheduled;
    bool Resting => s.Resting && s.SessionSeconds > 0 && !Scheduled;
    bool Blocking => Locked && !Resting && s.BreakSeconds <= 0;
    string DayKey => Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    double UsedSeconds(string app) => s.UsedDay == DayKey ? s.Used.GetValueOrDefault(app.ToLowerInvariant()) : 0;
    bool Spent(Target t) => t.Limit > 0 && UsedSeconds(t.Name) >= t.Limit * 60;

    public Wanted Wanted()
    {
        lock (gate)
        {
            var sites = s.Targets.Where(t => t.Enabled && t.Kind == TargetKind.Site).Select(t => t.Name).ToList();
            var apps = s.Targets.Where(t => t.Kind == TargetKind.App).ToLookup(t => Spent(t) || (Blocking && t.Enabled));
            return new(
                Blocking ? [.. sites.SelectMany(Catalog.Expand).Distinct()] : [],
                [.. apps[true].Select(t => t.Name)],
                [.. apps[false].Where(t => t.Limit > 0).Select(t => t.Name)],
                Blocking && (s.Options.CloseVpn || s.VpnOff) ? Catalog.VpnApps : [],
                // An open browser notices a change only when it is opened again, so this stays the same for the whole lock.
                Locked && s.Options.Browser ? Catalog.Shortest(sites) : []);
        }
    }

    /// <param name="attempts">New attempts to open a blocked app.</param>
    /// <param name="running">Watched apps that are open.</param>
    public void Tick(int attempts = 0, IReadOnlyCollection<(string Name, int Id)>? running = null)
    {
        lock (gate)
        {
            var now = time.GetTimestamp();
            var passed = Math.Max(0, time.GetElapsedTime(lastTick, now).TotalSeconds);
            lastTick = now;
            var before = (Locked, Blocking, s.UnlockSeconds is null);

            if (Blocking || attempts > 0)
            {
                var day = Today();
                if (Blocking) day.FocusSeconds += Math.Min(passed, 5); // sleep is not focus
                day.Attempts += attempts;
            }
            if (running is { Count: > 0 }) Count(running, Math.Min(passed, 5));
            Pass(passed);
            if (s.UnlockSeconds is { } u) s.UnlockSeconds = u - passed;
            Settle();

            if (before != (Locked, Blocking, s.UnlockSeconds is null) || time.GetElapsedTime(lastSave, now).TotalSeconds >= 15) Save();
        }
    }

    // The window says which program is in front. Without it every open minute counts, so closing the window gains nothing.
    void Count(IReadOnlyCollection<(string Name, int Id)> running, double seconds)
    {
        if (s.UsedDay != DayKey) (s.UsedDay, s.Used) = (DayKey, []);
        var known = front is { } f && time.GetElapsedTime(f.At).TotalSeconds <= 5;
        foreach (var name in running.Where(r => !known || r.Id == front!.Value.Id).Select(r => r.Name.ToLowerInvariant()).Distinct())
            s.Used[name] = s.Used.GetValueOrDefault(name) + seconds;
    }

    // Walks through breaks, rounds and rests, however much time has passed. A break holds the lock's own time.
    void Pass(double seconds)
    {
        var free = Math.Min(seconds, s.BreakSeconds);
        s.BreakSeconds -= free;
        seconds -= free;
        while (seconds > 0 && s.SessionSeconds > 0)
        {
            var step = Math.Min(seconds, s.SessionSeconds);
            s.SessionSeconds -= step;
            seconds -= step;
            if (s.SessionSeconds < 0.001) NextPart();
        }
    }

    void NextPart()
    {
        s.SessionSeconds = 0;
        if (!s.Resting && s.Round >= s.Rounds) s.Round = 0;
        if (s.Round == 0) return;
        if (s.Resting) s.Round++;
        s.Resting = !s.Resting;
        s.SessionSeconds = s.SessionLength = (s.Resting ? s.RoundRest : s.RoundFocus) * 60;
    }

    public void Flush() { lock (gate) Save(); }

    public StateView View() { lock (gate) return Snapshot(); }

    public Response Handle(Request r)
    {
        lock (gate)
        {
            if (r.Front is { } id) front = (id, time.GetTimestamp());
            string? text = null;
            var error = r.Command switch
            {
                "state" => null,
                "add" => Add(r),
                "enable" => Enable(r),
                "remove" => Remove(r),
                "limit" => SetLimit(r),
                "week" => SetWeek(r),
                "options" => SetOptions(r),
                "start" => Start(r),
                "resume" => Resume(),
                "vpn-off" => VpnOff(),
                "unlock-ask" => AskUnlock(),
                "unlock-cancel" => CancelUnlock(),
                "unlock-finish" => FinishUnlock(r),
                "break" => TakeBreak(),
                "password" => SetPassword(r, out text),
                "password-remove" => RemovePassword(r),
                "password-reset" => ResetPassword(r, out text),
                _ => "unknown"
            };
            if (error is null && r.Command != "state") Save();
            return new Response(error is null, error, text, Snapshot());
        }
    }

    // ---- Commands. Each returns null, or an error code the window translates. ----

    string? Add(Request r)
    {
        var added = 0;
        string? last = null;
        foreach (var raw in r.Items ?? [r.Text ?? ""])
        {
            if (Names.Parse(raw, out var error) is not { } target) { last = error; continue; }
            var at = Find(target);
            if (at >= 0 && s.Targets[at].Enabled) { last = "exists"; continue; }
            if (at >= 0) s.Targets[at] = s.Targets[at] with { Enabled = true };
            else if (s.Targets.Count >= MaxTargets) return "full";
            else s.Targets.Insert(0, target);
            added++;
        }
        return added > 0 ? null : last ?? "empty";
    }

    string? Enable(Request r)
    {
        if (FindByText(r) is not (>= 0 and var at)) return "missing";
        if (r.Flag != true && Weaken(r) is { } no) return no;
        s.Targets[at] = s.Targets[at] with { Enabled = r.Flag == true };
        return null;
    }

    string? Remove(Request r)
    {
        if (FindByText(r) is not (>= 0 and var at)) return "missing";
        if (Weaken(r, s.Targets[at]) is { } no) return no;
        s.Targets.RemoveAt(at);
        return null;
    }

    string? SetLimit(Request r)
    {
        if (FindByText(r) is not (>= 0 and var at)) return "missing";
        var t = s.Targets[at];
        if (t.Kind != TargetKind.App || r.Minutes is not (>= 0 and <= MaxLimit and var minutes)) return "invalid";
        var weaker = t.Limit > 0 && (minutes == 0 || minutes > t.Limit);
        if (weaker && Weaken(r, t) is { } no) return no;
        s.Targets[at] = t with { Limit = minutes };
        return null;
    }

    string? SetWeek(Request r)
    {
        var next = new SortedSet<int>((r.Hours ?? []).Where(h => h is >= 0 and < HoursInWeek));
        if (!next.IsSupersetOf(s.Week))
        {
            if (CheckPassword(r) is { } no) return no;
            // Future days stay editable; only the block running now is held.
            if (Scheduled && s.Options.Strict && !next.IsSupersetOf(CurrentBlock())) return "strict";
        }
        s.Week = next;
        return null;
    }

    string? SetOptions(Request r)
    {
        if (r.Options?.Clean() is not { } o) return "invalid";
        // Strict mode also protects a daily limit that is used up.
        if (s.Options.Strict && !o.Strict && s.Targets.Any(Spent)) return "limit-spent";
        if (s.Options.Loosens(o) && Weaken(r) is { } no) return no;
        s.Options = o;
        return null;
    }

    string? Start(Request r)
    {
        var rounds = r.Flag == true;
        var minutes = rounds ? s.Options.Focus : r.Minutes ?? 0;
        if (minutes is < 1 or > 12 * 60) return "invalid";
        if (!s.Targets.Any(t => t.Enabled)) return "nothing";
        if (!Locked) s.BreakUsed = false;
        if (s.SessionSeconds > 0 && (rounds || s.Round > 0)) return "locked";
        if (rounds) (s.Round, s.Rounds, s.RoundFocus, s.RoundRest, s.Resting) = (1, s.Options.Rounds, s.Options.Focus, s.Options.Rest, false);
        if (minutes * 60 > s.SessionSeconds) s.SessionSeconds = s.SessionLength = minutes * 60; // starting again never shortens
        return null;
    }

    /// <summary>Ends the rest or the break early and locks again.</summary>
    string? Resume()
    {
        if (s.BreakSeconds > 0) { s.BreakSeconds = 0; return null; }
        if (!Resting) return "invalid";
        NextPart();
        return null;
    }

    string? VpnOff()
    {
        if (!Locked) return "unlocked";
        s.VpnOff = true;
        return null;
    }

    string? AskUnlock()
    {
        if (!Locked) return "unlocked";
        s.UnlockSeconds ??= s.Options.WaitMinutes * 60;
        return null;
    }

    string? CancelUnlock() { s.UnlockSeconds = null; return null; }

    string? FinishUnlock(Request r)
    {
        if (!Locked) return "unlocked";
        if (s.UnlockSeconds is not <= 0) return "waiting";
        if (!Phrase.Matches(r.Text)) return "phrase";
        if (CheckPassword(r) is { } no) return no;
        if (Scheduled) s.SkipScheduleUntil = BlockEnd();
        (s.SessionSeconds, s.Round, s.Resting) = (0, 0, false);
        Settle();
        return null;
    }

    string? TakeBreak()
    {
        if (!Locked) return "unlocked";
        if (s.Round > 0) return "break-rounds"; // rounds have their own rests
        if (s.Options.BreakMinutes == 0) return "break-off";
        if (s.BreakUsed) return "break-used";
        s.BreakUsed = true;
        s.BreakSeconds = s.Options.BreakMinutes * 60;
        return null;
    }

    string? SetPassword(Request r, out string? code)
    {
        code = null;
        if (CheckPassword(r) is { } no) return no;
        return NewPassword(r.Text, out code);
    }

    string? RemovePassword(Request r)
    {
        if (Weaken(r) is { } no) return no;
        s.PasswordHash = s.RecoveryHash = null;
        return null;
    }

    string? ResetPassword(Request r, out string? code)
    {
        code = null;
        if (s.RecoveryHash is null) return "no-password";
        if (Throttled) return "throttled";
        if (!Secrets.Verify(Secrets.CleanRecovery(r.Items?.FirstOrDefault()), s.RecoveryHash)) { Failed(); return "recovery"; }
        failures = 0;
        return NewPassword(r.Text, out code);
    }

    string? NewPassword(string? password, out string? code)
    {
        code = null;
        if (password is not { Length: >= 4 and <= 128 }) return "short";
        code = Secrets.NewRecoveryCode();
        s.PasswordHash = Secrets.Hash(password);
        s.RecoveryHash = Secrets.Hash(Secrets.CleanRecovery(code));
        return null;
    }

    // ---- Rules ----

    /// <summary>Anything that makes blocking weaker passes through here.</summary>
    string? Weaken(Request r, Target? about = null) =>
        s.Options.Strict && about is not null && Spent(about) ? "limit-spent"
        : s.Options.Strict && Locked ? "strict" : CheckPassword(r);

    string? CheckPassword(Request r)
    {
        if (s.PasswordHash is null) return null;
        if (string.IsNullOrEmpty(r.Password)) return "password-needed";
        if (Throttled) return "throttled";
        if (Secrets.Verify(r.Password, s.PasswordHash)) { failures = 0; return null; }
        Failed();
        return "password-wrong";
    }

    bool Throttled => failures >= MaxFailures && time.GetElapsedTime(failedAt) < TimeSpan.FromMinutes(1);

    void Failed()
    {
        if (failures >= MaxFailures) failures = 0; // the minute has passed
        failures++;
        failedAt = time.GetTimestamp();
    }

    int Find(Target t) => s.Targets.FindIndex(x => x.Kind == t.Kind && x.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase));
    int FindByText(Request r) => s.Targets.FindIndex(x => x.Name.Equals(r.Text, StringComparison.OrdinalIgnoreCase));

    DateTime HourStart() { var n = Now; return n.Date.AddHours(n.Hour); }

    DateTime BlockEnd()
    {
        var end = HourStart();
        for (var i = 0; i < HoursInWeek && s.Week.Contains(Slot(end)); i++) end = end.AddHours(1);
        return end;
    }

    DateTime BlockBegin()
    {
        var begin = HourStart();
        for (var i = 0; i < HoursInWeek && s.Week.Contains(Slot(begin.AddHours(-1))); i++) begin = begin.AddHours(-1);
        return begin;
    }

    IEnumerable<int> CurrentBlock()
    {
        for (var t = HourStart(); t < BlockEnd(); t = t.AddHours(1)) yield return Slot(t);
    }

    DateTime? NextStart()
    {
        if (s.Week.Count == 0) return null;
        var t = HourStart();
        for (var i = 0; i <= HoursInWeek; i++, t = t.AddHours(1))
            if (t > Now && s.Week.Contains(Slot(t)) && !(s.SkipScheduleUntil > t) && !(i > 0 && Scheduled && t < BlockEnd())) return t;
        return null;
    }

    void Settle()
    {
        if (s.SkipScheduleUntil <= Now) s.SkipScheduleUntil = null;
        if (s.UnlockSeconds <= -ReadySeconds) s.UnlockSeconds = null;
        if (Locked) return;
        s.UnlockSeconds = null;
        s.BreakSeconds = 0;
        s.BreakUsed = s.VpnOff = s.Resting = false;
        s.Round = 0;
    }

    DayStats Today()
    {
        var key = DayKey;
        if (!s.Days.TryGetValue(key, out var day)) s.Days[key] = day = new();
        while (s.Days.Count > 90) s.Days.Remove(s.Days.Keys.First());
        return day;
    }

    void Save()
    {
        s.SavedUtc = time.GetUtcNow().UtcDateTime;
        lastSave = time.GetTimestamp();
        store.Save(s);
    }

    StateView Snapshot()
    {
        // While the schedule holds the lockers, a rest is not shown: nothing opens.
        var (left, length) = Scheduled && s.Resting ? (0, 0) : (s.SessionSeconds, s.SessionLength);
        if (Scheduled && (BlockEnd() - Now).TotalSeconds is var hours && hours > left) (left, length) = (hours, (BlockEnd() - BlockBegin()).TotalSeconds);
        var rounds = s.Round > 0 && s.SessionSeconds > 0;
        var ahead = !rounds ? 0 : (s.Rounds - s.Round) * (s.RoundFocus + s.RoundRest) * 60 - (s.Resting ? s.RoundRest * 60 : 0);
        var total = Math.Max(left, s.SessionSeconds + ahead);
        return new StateView([.. s.Targets], [.. s.Week], s.Options, Locked, s.BreakSeconds > 0, Locked && !s.BreakUsed && s.Round == 0 && s.Options.BreakMinutes > 0,
            (int)Math.Ceiling(left), (int)Math.Ceiling(s.BreakSeconds),
            s.UnlockSeconds is { } u ? (int)Math.Ceiling(Math.Max(0, u)) : null, s.UnlockSeconds <= 0,
            NextStart(), s.PasswordHash is not null,
            [.. s.Days.Select(d => new DayView(d.Key, (int)(d.Value.FocusSeconds / 60), d.Value.Attempts))], Problem,
            rounds ? s.Round : 0, rounds ? s.Rounds : 0, Resting, s.RoundFocus, s.RoundRest, (int)Math.Ceiling(length), (int)Math.Ceiling(total), s.VpnOff,
            s.Targets.Where(t => t.Limit > 0).DistinctBy(t => t.Name.ToLowerInvariant()).ToDictionary(t => t.Name, t => (int)UsedSeconds(t.Name)));
    }
}
