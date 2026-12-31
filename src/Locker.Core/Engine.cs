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
    const int MovedSeconds = 120, FreshMinutes = 10;
    const int MaxFailures = 5, HoursInWeek = 168, MaxTargets = 500;

    readonly Lock gate = new();
    readonly IStateStore store;
    readonly TimeProvider time;
    readonly LockerState s;
    long lastTick, lastSave;
    int failures;
    long failedAt;
    (int Id, long At)? front;
    readonly IUptime? uptime;
    double lastUp;
    DateTime lastWall;
    TimeZoneInfo zone = TimeZoneInfo.Utc, zoneSeen = TimeZoneInfo.Utc;
    bool saveFailed, hostsFailed, postponed;
    (long At, List<Target> Targets, Options Options)? before;

    public string? Problem { get; set; }

    public Engine(IStateStore store, TimeProvider time, IUptime? uptime = null)
    {
        this.store = store;
        this.time = time;
        this.uptime = uptime;
        s = store.Load();
        s.Options = s.Options.Clean();
        lastTick = lastSave = time.GetTimestamp();
        (lastUp, lastWall) = (Up, Wall);
        zoneSeen = time.LocalTimeZone;
        zone = ReadZone(s.Zone) ?? zoneSeen;
        s.Zone ??= zone.ToSerializedString();
        if (zoneSeen.ToSerializedString() != s.Zone) s.ZoneDay ??= DayKey; // changed while the service was not running

        // Time passes while the computer is off. A clock set backwards never adds time.
        var away = s.SavedUtc == default ? 0 : Math.Max(0, Away());
        Pass(away);
        if (s.UnlockSeconds is { } u) s.UnlockSeconds = u - away;
        Settle();
    }

    // ---- A clock that cannot be moved to get out ----

    DateTime Wall => time.GetUtcNow().UtcDateTime;
    double Up => uptime?.Seconds ?? time.GetElapsedTime(0).TotalSeconds;
    DateTime Utc => Wall.AddSeconds(-s.Jump);
    DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(Utc, zone);

    /// <summary>Something that a moved clock would end early.</summary>
    bool AtStake => Locked || s.Later.Count > 0 || s.Targets.Any(t => t.Limit > 0 && UsedSeconds(t.Name) > 0);

    double Away()
    {
        if (uptime is not null && s.Boot == uptime.Boot && Up >= s.SavedUp)
        {
            // Only the service was restarted: Windows itself knows how long that took.
            var passed = Up - s.SavedUp;
            var moved = (Wall - s.SavedUtc).TotalSeconds - passed;
            s.Jump = Math.Abs(moved) > MovedSeconds ? moved : 0;
            return passed;
        }
        // After a real restart there is only the clock, moved as before or put right meanwhile.
        // The shorter story is the safe one. If it went back even further, time stands where it was.
        double same = (Utc - s.SavedUtc).TotalSeconds, right = (Wall - s.SavedUtc).TotalSeconds;
        if (same < 0 && right < 0) { s.Jump = right; return 0; }
        if (same >= 0 && (right < 0 || same <= right)) return same;
        s.Jump = 0;
        return right;
    }

    /// <summary>Notices a moved clock or a changed time zone. Called before every answer.</summary>
    void Watch()
    {
        var (up, wall) = (Up, Wall);
        var moved = (wall - lastWall).TotalSeconds - (up - lastUp);
        (lastUp, lastWall) = (up, wall);
        if (Math.Abs(moved) > MovedSeconds) s.Jump += moved;
        if (s.Jump != 0 && (Math.Abs(s.Jump) <= MovedSeconds || !AtStake)) s.Jump = 0;

        if (!ReferenceEquals(time.LocalTimeZone, zoneSeen)) zoneSeen = time.LocalTimeZone;
        else if (s.ZoneDay is null) return;
        var name = zoneSeen.ToSerializedString();
        if (name == s.Zone) { s.ZoneDay = null; return; }
        s.ZoneDay ??= DayKey;
        // A traveller's new zone counts from the next day, so it is no way out of today's hours.
        if (Locked || (s.ZoneDay == DayKey && (s.Week.Count > 0 || AtStake))) return;
        (zone, s.Zone, s.ZoneDay) = (zoneSeen, name, null);
    }

    static TimeZoneInfo? ReadZone(string? text)
    {
        try { return text is null ? null : TimeZoneInfo.FromSerializedString(text); }
        catch (Exception e) when (e is System.Runtime.Serialization.SerializationException or ArgumentException) { return null; }
    }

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
            Watch();
            if (Locked && Problem == "hosts") hostsFailed = true; // for the rest of this lock
            var sites = s.Targets.Where(t => t.Enabled && t.Kind == TargetKind.Site).Select(t => t.Name).ToList();
            var apps = s.Targets.Where(t => t.Kind == TargetKind.App).ToLookup(t => Spent(t) || (Blocking && t.Enabled));
            return new(
                Blocking ? [.. sites.SelectMany(Catalog.Expand).Distinct()] : [],
                [.. apps[true].Select(t => t.Name)],
                [.. apps[false].Where(t => t.Limit > 0).Select(t => t.Name)],
                Blocking && (s.Options.CloseVpn || s.VpnOff) ? Catalog.VpnApps : [],
                // An open browser notices a change only when it is opened again, so this stays the same for the whole lock.
                Locked && (s.Options.Browser || hostsFailed) ? Catalog.Shortest(sites) : []);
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
            Watch();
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

    public StateView View() { lock (gate) { Watch(); return Snapshot(); } }

    /// <param name="who">Null inside tests and the demo, where everything is trusted.</param>
    public Response Handle(Request r, Caller? who = null)
    {
        lock (gate)
        {
            Watch();
            postponed = false;
            // Only our own window is believed about the program in front. Others could hide a game from its limit.
            if (r.Front is { } id && who is null or { Window: true }) front = (id, time.GetTimestamp());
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
                "later-cancel" => CancelLater(r),
                // Otherwise anyone at this computer could lock its owner out of the settings.
                "password" when s.PasswordHash is null && who is { Admin: false } => "admin-needed",
                "password" => SetPassword(r, out text),
                "password-remove" => RemovePassword(r),
                "password-reset" => ResetPassword(r, out text),
                _ => "unknown"
            };
            if (error is null && r.Command != "state") Save();
            return new Response(error is null, error, error is null && postponed ? "later" : text, Snapshot());
        }
    }

    // ---- Commands. Each returns null, or an error code the window translates. ----

    string? Add(Request r)
    {
        Remember();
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
        var t = s.Targets[at];
        if (t.Limit > 0 && s.Options.Strict && Was(t) is { Limit: > 0 }) return Postpone(new("remove", DayKey, t.Name));
        s.Targets.RemoveAt(at);
        Forget(t.Name);
        return null;
    }

    string? SetLimit(Request r)
    {
        if (FindByText(r) is not (>= 0 and var at)) return "missing";
        var t = s.Targets[at];
        if (t.Kind != TargetKind.App || r.Minutes is not (>= 0 and <= MaxLimit and var minutes)) return "invalid";
        var weaker = t.Limit > 0 && (minutes == 0 || minutes > t.Limit);
        if (weaker && Weaken(r, t) is { } no) return no;
        if (weaker && s.Options.Strict && Was(t) is { Limit: > 0 and var was } && (minutes == 0 || minutes > was)) return Postpone(new("limit", DayKey, t.Name, minutes));
        Remember();
        s.Targets[at] = t with { Limit = minutes };
        Forget(t.Name);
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
        // Other settings may still change while strict mode waits to end.
        if (s.Later.Exists(c => c.Kind == "options") && o.Strict) { s.Options = o; Postpone(new("options", s.Later.Find(c => c.Kind == "options")!.Day, Options: o with { Strict = false })); postponed = false; return null; }
        // Without this, turning strict mode off would be the way around a limit that starts tomorrow.
        if (s.Options.Strict && !o.Strict && s.Targets.Any(t => t.Limit > 0) && (Fresh?.Options ?? s.Options).Strict)
        {
            s.Options = o with { Strict = true };
            return Postpone(new("options", DayKey, Options: o));
        }
        Remember();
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

    // ---- Weaker from tomorrow ----

    /// <summary>What it was like before the latest changes, for ten minutes: a slip can be undone at once.</summary>
    (long At, List<Target> Targets, Options Options)? Fresh => before is { } b && time.GetElapsedTime(b.At) < TimeSpan.FromMinutes(FreshMinutes) ? b : null;

    void Remember() { if (Fresh is null) before = (time.GetTimestamp(), [.. s.Targets], s.Options); }

    /// <summary>The rule a change is measured against. Null when it is too new to count.</summary>
    Target? Was(Target t) => Fresh is { } b ? b.Targets.Find(x => x.Kind == t.Kind && x.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase)) : t;

    void Forget(string? name) => s.Later.RemoveAll(c => c.Name is not null && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    string? Postpone(Change c)
    {
        s.Later.RemoveAll(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase));
        s.Later.Add(c);
        postponed = true;
        return null;
    }

    string? CancelLater(Request r) =>
        s.Later.RemoveAll(c => string.Equals(c.Name ?? c.Kind, r.Text, StringComparison.OrdinalIgnoreCase)) > 0 ? null : "missing";

    void ApplyLater()
    {
        if (s.Later.Count == 0 || (Locked && s.Options.Strict)) return;
        foreach (var c in s.Later.Where(c => string.CompareOrdinal(c.Day, DayKey) < 0).ToList())
        {
            s.Later.Remove(c);
            var at = s.Targets.FindIndex(t => t.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase));
            if (c.Kind == "options" && c.Options is not null) s.Options = c.Options.Clean();
            else if (at < 0) continue;
            else if (c.Kind == "remove") s.Targets.RemoveAt(at);
            else if (c.Kind == "limit") s.Targets[at] = s.Targets[at] with { Limit = c.Limit };
        }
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
        ApplyLater();
        if (Locked) return;
        hostsFailed = false;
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
        (s.SavedUtc, s.SavedUp, s.Boot) = (Utc, Up, uptime?.Boot);
        lastSave = time.GetTimestamp();
        // A full disk must not end the protection. The next try is seconds away.
        try { store.Save(s); saveFailed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { saveFailed = true; }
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
            [.. s.Days.Select(d => new DayView(d.Key, (int)(d.Value.FocusSeconds / 60), d.Value.Attempts))], Problem ?? (saveFailed ? "save" : null),
            rounds ? s.Round : 0, rounds ? s.Rounds : 0, Resting, s.RoundFocus, s.RoundRest, (int)Math.Ceiling(length), (int)Math.Ceiling(total), s.VpnOff,
            s.Targets.Where(t => t.Limit > 0).DistinctBy(t => t.Name.ToLowerInvariant()).ToDictionary(t => t.Name, t => (int)UsedSeconds(t.Name)), [.. s.Later]);
    }
}
