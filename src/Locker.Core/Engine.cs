namespace Locker.Core;

/// <summary>All the rules in one place: sessions, schedule, early unlock, breaks, passwords and history.</summary>
public sealed class Engine
{
    public const int WaitSeconds = 10 * 60, ReadySeconds = 10 * 60, BreakLength = 5 * 60;
    const int MaxFailures = 5, HoursInWeek = 168, MaxTargets = 500;

    readonly Lock gate = new();
    readonly IStateStore store;
    readonly TimeProvider time;
    readonly LockerState s;
    long lastTick, lastSave;
    int failures;
    long failedAt;

    public string? Problem { get; set; }

    public Engine(IStateStore store, TimeProvider time)
    {
        this.store = store;
        this.time = time;
        s = store.Load();
        lastTick = lastSave = time.GetTimestamp();

        // Time passes while the computer is off. A clock set backwards never adds time.
        var away = s.SavedUtc == default ? 0 : Math.Max(0, (time.GetUtcNow().UtcDateTime - s.SavedUtc).TotalSeconds);
        s.SessionSeconds = Math.Max(0, s.SessionSeconds - away);
        s.BreakSeconds = Math.Max(0, s.BreakSeconds - away);
        if (s.UnlockSeconds is { } u) s.UnlockSeconds = u - away;
        Settle();
    }

    DateTime Now => time.GetLocalNow().DateTime;
    static int Slot(DateTime t) => (int)t.DayOfWeek * 24 + t.Hour;
    bool Scheduled => s.Week.Contains(Slot(Now)) && !(s.SkipScheduleUntil > Now);
    bool Locked => s.SessionSeconds > 0 || Scheduled;
    bool Blocking => Locked && s.BreakSeconds <= 0;

    public (IReadOnlyList<string> Domains, IReadOnlyList<string> Apps) Wanted()
    {
        lock (gate)
        {
            if (!Blocking) return ([], []);
            var on = s.Targets.Where(t => t.Enabled).ToList();
            return (on.Where(t => t.Kind == TargetKind.Site).SelectMany(t => Catalog.Expand(t.Name)).Distinct().ToList(),
                    on.Where(t => t.Kind == TargetKind.App).Select(t => t.Name).ToList());
        }
    }

    public void Tick(int attempts = 0)
    {
        lock (gate)
        {
            var now = time.GetTimestamp();
            var passed = Math.Max(0, time.GetElapsedTime(lastTick, now).TotalSeconds);
            lastTick = now;
            var before = (Locked, s.BreakSeconds > 0, s.UnlockSeconds is null);

            if (Blocking || attempts > 0)
            {
                var day = Today();
                if (Blocking) day.FocusSeconds += Math.Min(passed, 5); // sleep is not focus
                day.Attempts += attempts;
            }
            s.SessionSeconds = Math.Max(0, s.SessionSeconds - passed);
            s.BreakSeconds = Math.Max(0, s.BreakSeconds - passed);
            if (s.UnlockSeconds is { } u) s.UnlockSeconds = u - passed;
            Settle();

            if (before != (Locked, s.BreakSeconds > 0, s.UnlockSeconds is null) || time.GetElapsedTime(lastSave, now).TotalSeconds >= 15) Save();
        }
    }

    public void Flush() { lock (gate) Save(); }

    public StateView View() { lock (gate) return Snapshot(); }

    public Response Handle(Request r)
    {
        lock (gate)
        {
            string? text = null;
            var error = r.Command switch
            {
                "state" => null,
                "add" => Add(r),
                "enable" => Enable(r),
                "remove" => Remove(r),
                "week" => SetWeek(r),
                "options" => SetOptions(r),
                "start" => Start(r),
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
        if (Weaken(r) is { } no) return no;
        s.Targets.RemoveAt(at);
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
        if (r.Options is not { } o) return "invalid";
        if (((s.Options.Strict && !o.Strict) || (s.Options.Wait && !o.Wait)) && Weaken(r) is { } no) return no;
        s.Options = o;
        return null;
    }

    string? Start(Request r)
    {
        if (r.Minutes is not (>= 1 and <= 12 * 60 and var minutes)) return "invalid";
        if (!s.Targets.Any(t => t.Enabled)) return "nothing";
        if (!Locked) s.BreakUsed = false;
        s.SessionSeconds = Math.Max(s.SessionSeconds, minutes * 60); // starting again never shortens
        return null;
    }

    string? AskUnlock()
    {
        if (!Locked) return "unlocked";
        s.UnlockSeconds ??= s.Options.Wait ? WaitSeconds : 0;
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
        s.SessionSeconds = 0;
        Settle();
        return null;
    }

    string? TakeBreak()
    {
        if (!Locked) return "unlocked";
        if (s.BreakUsed) return "break-used";
        s.BreakUsed = true;
        s.BreakSeconds = BreakLength;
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
    string? Weaken(Request r) => Locked && s.Options.Strict ? "strict" : CheckPassword(r);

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
        s.BreakUsed = false;
    }

    DayStats Today()
    {
        var key = Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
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
        var left = s.SessionSeconds;
        if (Scheduled) left = Math.Max(left, (BlockEnd() - Now).TotalSeconds);
        return new StateView([.. s.Targets], [.. s.Week], s.Options, Locked, s.BreakSeconds > 0, Locked && !s.BreakUsed,
            (int)Math.Ceiling(left), (int)Math.Ceiling(s.BreakSeconds),
            s.UnlockSeconds is { } u ? (int)Math.Ceiling(Math.Max(0, u)) : null, s.UnlockSeconds <= 0,
            NextStart(), s.PasswordHash is not null,
            [.. s.Days.Select(d => new DayView(d.Key, (int)(d.Value.FocusSeconds / 60), d.Value.Attempts))], Problem);
    }
}
