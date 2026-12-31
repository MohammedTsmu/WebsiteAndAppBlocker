using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Locker.App.Views;
using Locker.Core;

namespace Locker.App;

abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    /// <summary>An empty name refreshes every binding.</summary>
    public void ChangedAll() => PropertyChanged?.Invoke(this, new(""));
}

sealed class Command(Func<object?, Task> run) : ICommand
{
    bool busy;
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? _) => true;
    public async void Execute(object? parameter)
    {
        if (busy) return; // a double click sends one command
        busy = true;
        try { await run(parameter); } finally { busy = false; }
    }
}

sealed class Row(AppModel model, Target target, int number, bool fresh) : Observable
{
    static readonly int[] Steps = [0, 15, 30, 45, 60, 90, 120, 180];
    Target target = target;
    int number = number;
    public string Name => target.Name;
    public bool Enabled => target.Enabled;
    public int Order => number - 1;
    public bool Fresh => fresh;
    public string Number => number.ToString("00");
    public bool IsApp => target.Kind == TargetKind.App;
    public bool IsSite => !IsApp;
    public string Kind => Texts.Get(IsSite ? "site" : "application");

    // ---- Daily limit ----
    int Used => model.State.Used?.GetValueOrDefault(Name) ?? 0;
    public bool Limited => target.Limit > 0;
    bool Spent => Limited && Used >= target.Limit * 60;
    static string Short(int minutes) => Texts.Get("minutes_short", minutes);
    public string Limit => Limited ? Short(target.Limit) : Texts.Get("no_limit");
    public double UsedShare => Limited ? (double)Used / (target.Limit * 60) : 0;
    public string UsedText => Spent ? Texts.Get("st_spent") : Texts.Get("used_of", Short(Used / 60), Short(target.Limit));
    public bool CanLess => Limited;
    public bool CanMore => Next < Steps[^1];
    // What it becomes tomorrow, while that is waiting.
    IEnumerable<Change> Later => (model.State.Later ?? []).Where(c => c.Name is not null && c.Name.Equals(Name, StringComparison.OrdinalIgnoreCase));
    bool Waiting(string kind) => Later.Any(c => c.Kind == kind);
    int Next => Later.FirstOrDefault(c => c.Kind == "limit") is { } c ? c.Limit == 0 ? Steps[^1] : c.Limit : target.Limit;
    public bool Waits => Later.Any();
    public string LaterText => !Waits ? "" : Texts.Get("later_cancel", string.Join(Texts.Get("comma"), Later.Select(c => c.Kind != "limit" ? Texts.Get("later_" + c.Kind) : c.Limit == 0 ? Texts.Get("no_limit") : Short(c.Limit))));
    public ICommand KeepNow => field ??= new Command(_ => model.Run(new("later-cancel", Name)));
    public string LessName => Texts.Get("limit_less", Name);
    public string MoreName => Texts.Get("limit_more", Name);
    public string LockName => Texts.Get("lock_of", Name);
    public string RemoveName => Texts.Get("remove_of", Name);
    public ICommand Less => field ??= new Command(_ => model.Run(new("limit", Name, Minutes: Steps.LastOrDefault(s => s < Next))));
    public ICommand More => field ??= new Command(_ => model.Run(new("limit", Name, Minutes: Steps.FirstOrDefault(s => s > Next, Steps[^1]))));

    // ---- Door ----
    bool Held => model.Blocking && target.Enabled;
    public bool Shut => Spent || Held;
    public string ShutWhy => Texts.Get(Held ? "st_shut" : "st_spent");
    int Passed => model.State.Passes?.GetValueOrDefault(Name.ToLowerInvariant()) ?? 0;
    public string DoorStatus => Shut ? ShutWhy
        : Passed > 0 ? Texts.Get("st_pass", Short((Passed + 59) / 60))
        : Limited ? Texts.Get("st_left", Short((target.Limit * 60 - Used + 59) / 60))
        : target.Pause && !model.Resting ? Texts.Get("st_pause")
        : Texts.Get(!target.Enabled ? "st_free" : model.Resting ? "st_rest" : "st_wait");
    public string Spoken => $"{Name}, {DoorStatus}";

    public ICommand Toggle => field ??= new Command(async _ => { await model.Run(new("enable", Name, Flag: !Enabled || Waiting("enable"))); ChangedAll(); });
    public bool Pause => target.Pause;
    public string PauseName => Texts.Get("pause_of", Name);
    public ICommand TogglePause => field ??= new Command(async _ => { await model.Run(new("pause", Name, Flag: !Pause || Waiting("pause"))); ChangedAll(); });
    public ICommand Remove => field ??= new Command(_ => model.Run(new("remove", Name)));
    public void Set(Target t, int n) { (target, number) = (t, n); ChangedAll(); }
}

/// <summary>One line in the settings: a number with bounds, or a switch.</summary>
sealed class SettingRow : Observable
{
    readonly string name;
    readonly Func<string> value;
    readonly (int Least, int Most, int Step) range;
    readonly Func<int> number;
    readonly Func<bool> on;
    readonly Func<string?>? later;

    public bool IsNumber { get; }
    public bool IsSwitch => !IsNumber;
    public string Name => Texts.Get("set_" + name);
    public string Why => later?.Invoke() ?? Texts.Get($"set_{name}_why", range.Least, range.Most);
    public string Value => value();
    public bool On => on();
    public bool CanLess => IsNumber && number() > range.Least;
    public bool CanMore => IsNumber && number() < range.Most;
    public string LessName => Texts.Get("set_less", Name);
    public string MoreName => Texts.Get("set_more", Name);
    public ICommand? Less { get; }
    public ICommand? More { get; }
    public ICommand? Flip { get; }

    public SettingRow(string name, Func<int> get, Func<int, Task> set, bool minutes = true, Func<string?>? later = null)
    {
        this.later = later;
        (this.name, IsNumber, number, on, range) = (name, true, get, () => false, Options.Ranges[name]);
        value = () => minutes ? Texts.Get("minutes_short", get()) : get().ToString();
        Less = new Command(_ => set(Math.Max(range.Least, get() - range.Step)));
        More = new Command(_ => set(Math.Min(range.Most, get() + range.Step)));
    }

    public SettingRow(string name, Func<bool> get, Func<bool, Task> set, Func<string?>? later = null)
    {
        this.later = later;
        (this.name, number, on, value) = (name, () => 0, get, () => "");
        Flip = new Command(async _ => { await set(!get()); ChangedAll(); });
    }
}

sealed record SettingGroup(string Key, SettingRow[] Rows) { public string Title => Texts.Get(Key); }

/// <summary>Something to pick with a click.</summary>
sealed class Choice(string key, Action? turned = null) : Observable
{
    bool on;
    public string Key => key;
    public string Name => Texts.Get(key);
    public bool On { get => on; set { on = value; Changed(); turned?.Invoke(); } }
}

sealed record HourBar(double Share, bool Top, string Spoken);

sealed record LogRow(string Day, string Time, double Share, string Tries);

/// <summary>What the window shows. It holds no rules: every decision comes back from the service.</summary>
sealed class AppModel(IBackend backend) : Observable
{
    static readonly StateView Empty = new([], [], new(), false, false, false, 0, 0, null, false, null, false, [], null);
    string screen = "now", message = "", listMessage = "", adding = "";
    int misses;
    bool rounds = backend.IsDemo || Settings.Load().Rounds, vpnFound, vpnHandled;
    Options? replaced;
    string? password;
    DateTime passwordUntil;

    public StateView State { get; private set; } = Empty;
    public ObservableCollection<Row> Rows { get; } = [];
    public bool Online { get; private set; } = true;
    public bool Offline => !Online && !Loading;
    /// <summary>True until the service answers, or has had a fair chance to.</summary>
    public bool Loading { get; private set; } = true;
    public bool Ready => !Loading;
    public bool IsDemo => backend.IsDemo;

    /// <summary>Asks the person for the password. Set by the window.</summary>
    public Func<string?, Task<string?>>? AskPassword { get; set; }
    public event Action<StateView, StateView>? Moved;
    /// <summary>The service said no. The window shakes the reason.</summary>
    public event Action? Refused;

    public string Screen { get => screen; set { if (screen == "ask" && value != "ask") DropAsk(); screen = value; Message = ""; ListMessage = ""; Changed(); foreach (var n in ScreenNames) Changed(n); } }
    static readonly string[] ScreenNames = [nameof(IsNow), nameof(IsList), nameof(IsWeek), nameof(IsLog), nameof(IsSettings), nameof(IsUnlock), nameof(IsPlan), nameof(IsAsk), nameof(IsStart)];
    public bool IsNow { get => screen is "now"; set { if (value) Screen = "now"; } }
    public bool IsList { get => screen is "list"; set { if (value) Screen = "list"; } }
    public bool IsWeek { get => screen is "week"; set { if (value) Screen = "week"; } }
    public bool IsLog { get => screen is "log"; set { if (value) Screen = "log"; } }
    public bool IsSettings { get => screen is "settings"; set { if (value) Screen = "settings"; } }
    public bool IsUnlock => screen is "unlock";
    public bool IsPlan { get => screen is "plan"; set { if (value) Screen = "plan"; } }
    public bool IsAsk => screen is "ask";
    public bool IsStart => screen is "start";

    public string Message { get => message; set { message = value; Changed(); } }
    public string ListMessage { get => listMessage; set { listMessage = value; Changed(); } }

    // ---- Now ----
    public bool Locked => State.Locked;
    public bool Idle => !State.Locked;
    public bool Resting => State.Resting || State.OnBreak;
    public bool Blocking => State.Locked && !Resting;
    public bool HasRows => Ready && Rows.Count > 0;
    public bool NoRows => Ready && Rows.Count == 0;
    public string Heading => Texts.Get(Resting ? "now_break" : State.Locked ? "now_locked" : "now_idle");
    int Seconds => State.OnBreak ? State.BreakSeconds : State.Locked ? State.RemainingSeconds : State.Options.Focus * 60;
    public string Clock => Texts.Clock(Seconds);
    public double Ring => !State.Locked ? 1 : (double)Seconds / Math.Max(1, State.OnBreak ? State.Options.BreakMinutes * 60 : State.LengthSeconds);
    public string LockLabel => Texts.LockCount(State.Targets.Count(t => t.Enabled));
    public string Next => State.NextStart is { } t ? Texts.Get("next", Texts.When(t)) : Texts.Get("no_next");

    public bool Rounds { get => rounds; set { rounds = value; if (!IsDemo) Settings.Save(s => s with { Rounds = value }); foreach (var n in (string[])[nameof(Rounds), nameof(Once), nameof(Plan), nameof(PlanText)]) Changed(n); } }
    public bool Once { get => !rounds; set { if (value) Rounds = false; } }

    public Plan Plan => MakePlan();
    Plan MakePlan()
    {
        var o = State.Options;
        if (!State.Locked) return new(o.Focus, o.Rest, rounds ? o.Rounds : 1, 0, false, 0);
        var done = 1 - (double)State.RemainingSeconds / Math.Max(1, State.LengthSeconds);
        return State.Rounds > 0 ? new(State.RoundFocus, State.RoundRest, State.Rounds, State.Round, State.Resting, done) : new(1, 0, 1, 1, false, done);
    }
    public string PlanText
    {
        get
        {
            var o = State.Options;
            return State.Locked ? State.Rounds > 0 ? Texts.Get("round_of", State.Round, State.Rounds) : Texts.Get("round_one")
                : rounds ? Texts.Get("plan_rounds", o.Focus, o.Rest, Texts.Times(o.Rounds)) : Texts.Get("plan_once", o.Focus);
        }
    }

    // ---- VPN notice ----
    public bool VpnFound { get => vpnFound; set { if (vpnFound == value) return; vpnFound = value; Changed(nameof(VpnNotice)); } }
    public bool VpnNotice => vpnFound && !vpnHandled && State.Locked && State.Options.WarnVpn;
    public ICommand SkipVpn => field ??= new Command(_ => { HandledVpn(); return Task.CompletedTask; });
    public ICommand CloseVpn => field ??= new Command(async _ =>
    {
        if (!(await Run(new("vpn-off"))).Ok) return;
        HandledVpn();
        if (!IsDemo) OpenApps.AskToClose(Catalog.VpnApps);
        Message = Texts.Get("vpn_closed");
    });
    public ICommand ReopenBrowser => field ??= new Command(async _ =>
    {
        if (!State.Options.Browser && !(await Run(new("options", Options: Settled with { Browser = true }))).Ok) return;
        HandledVpn();
        if (IsDemo) { Message = Texts.Get("vpn_reopened"); return; }
        await Task.Delay(2500); // the service writes the browser rules within a second or two
        var opened = await Task.Run(Browsers.Reopen);
        Message = Texts.Get(opened < 0 ? "vpn_stuck" : opened == 0 ? "vpn_none" : "vpn_reopened");
    });
    void HandledVpn() { vpnHandled = true; Changed(nameof(VpnNotice)); }

    // ---- Early unlock ----
    public bool UnlockIdle => State.UnlockSeconds is null;
    public bool UnlockWaiting => State.UnlockSeconds is not null && !State.UnlockReady;
    public bool UnlockReady => State.UnlockReady;
    public string WaitClock => Texts.Clock(State.UnlockSeconds ?? 0);
    public string UnlockBody => Texts.Get(State.Options.WaitMinutes > 0 ? "un_body" : "un_body_soon", Texts.Clock(State.TotalSeconds), Texts.Minutes(State.Options.WaitMinutes));
    public bool BreakAvailable => State.BreakAvailable;
    public string BreakLabel => Texts.Get("br_take", Texts.Minutes(State.Options.BreakMinutes));
    public string BreakBody => State.BreakAvailable ? Texts.Get("br_body", Texts.Minutes(State.Options.BreakMinutes)) : Texts.Get(State.Rounds > 0 ? "br_rounds" : "br_gone");

    // ---- Pause before opening ----
    /// <summary>A question appeared, or was answered. The window comes forward and goes back.</summary>
    public event Action<bool>? Asking;
    string askName = "", answering = "", answered = "", back = "now";
    string mood => Moods.FirstOrDefault(m => m.On)?.Key[4..] ?? "";
    bool asking, stays;
    public bool AskOpen => answered == "";
    public bool AskLabel => AskCount == "";
    public string AskTitle => answered == "" ? Texts.Get(stays ? "ask_stay" : "ask_why", askName) : Texts.Get(answered == "open" ? "ask_opened" : "ask_closed", askName);
    public string AskBody => Texts.Get(answered == "open" ? "ask_opened_body" : answered == "" ? "ask_hint" : "ask_closed_body");
    public string AskName => askName;
    int AskSeconds => State.Ask?.Seconds ?? 0;
    public string AskCount => AskOpen && AskSeconds > 0 ? AskSeconds.ToString() : "";
    public double AskShare => answered == "open" ? 0.14 : answered != "" ? 1 : 0.14 + 0.86 * AskSeconds / Engine.PauseSeconds;
    // Chosen by mouse, arrow keys, or a screen reader: all of them only turn the choice on.
    public Choice[] Moods => field ??= [.. Engine.Reasons.Select(r => new Choice("why_" + r, () => Changed(nameof(CanOpen))))];
    public bool CanOpen => AskOpen && AskSeconds == 0 && mood != "";
    public string OpenLabel => Texts.Get(stays ? "ask_more" : "ask_open");
    public ICommand CloseIt => field ??= new Command(async _ =>
    {
        if (stays && !IsDemo) OpenApps.AskToClose([askName]);
        await Answer("closed", new("pause-close"));
    });
    public ICommand OpenIt => field ??= new Command(async _ =>
    {
        var (path, open) = (State.Ask?.Path, stays);
        if (!await Answer("open", new("pause-open", askName, Items: [mood])) || open || IsDemo) return;
        await Task.Delay(400); // the service reads the new rule first
        if (!await Task.Run(() => OpenApps.Reopen(path))) Message = Texts.Get("ask_self");
    });

    async Task<bool> Answer(string answer, Request request)
    {
        answering = answer;
        var r = await Run(request);
        answering = "";
        if (r.Ok && answered != "") _ = Leave();
        return r.Ok;

        async Task Leave() { await Task.Delay(3500); if (answered != "" && screen == "ask") Screen = back; }
    }

    /// <summary>Walking away from the question leaves the app closed.</summary>
    void DropAsk()
    {
        if (State.Ask is not null && answered == "") _ = Run(new("pause-close"), quiet: true);
        answered = "";
        Asking?.Invoke(false);
    }
    public void HideAsk() { if (IsAsk) Screen = back; }

    void FollowAsk()
    {
        if (State.Ask is { } a)
        {
            if (!asking || askName != a.Name || answered != "") foreach (var m in Moods) m.On = false;
            (askName, stays, answered) = (a.Name, a.Open, "");
            if (!asking && screen != "ask") { back = screen is "unlock" ? "now" : screen; Screen = "ask"; }
            if (!asking) Asking?.Invoke(true);
        }
        else if (screen == "ask" && answered == "") { if (answering != "") answered = answering; else Screen = back; }
        asking = State.Ask is not null;
    }

    // ---- My plan ----
    string? planIf, planThen;
    public string PlanIf { get => planIf ?? State.Plan?.If ?? ""; set { planIf = value; Changed(nameof(PlanShown)); } }
    public string PlanThen { get => planThen ?? State.Plan?.Then ?? ""; set { planThen = value; Changed(); Changed(nameof(PlanShown)); } }
    public string PlanShown => PlanThen.Trim() is { Length: > 0 } t ? Texts.Get("plan_mine", t) : Texts.Get("plan_none");
    public bool HasPlan => State.Plan is not null;
    public string MyPlan => State.Plan is { } p ? Texts.Get("plan_mine", p.Then) : "";
    public bool PlanNow => HasPlan && Blocking;
    public Choice[] Thens => field ??= [new("then_walk"), new("then_water"), new("then_write")];
    public ICommand PickThen => field ??= new Command(p => { PlanThen = ((Choice)p!).Name; return Task.CompletedTask; });
    public ICommand SavePlan => field ??= new Command(_ => KeepPlan(PlanIf, PlanThen, "plan_saved"));
    public ICommand DropPlan => field ??= new Command(_ => KeepPlan("", "", "plan_gone"));
    async Task KeepPlan(string when, string then, string done)
    {
        if (!(await Run(new("plan", Items: [when, then]))).Ok) return;
        planIf = planThen = null;
        Message = Texts.Get(done);
        ChangedAll();
    }

    // ---- First start ----
    bool finishing;
    public Choice[] StartWhat => field ??= [new("pack_social"), new("pack_video"), new("pack_games"), new("pack_chat")];
    public Choice[] StartWhen => field ??= [new("when_self") { On = true }, new("when_work"), new("when_evening"), new("when_night")];
    static IEnumerable<int> HoursOf(string when) => when switch
    {
        "when_work" => Slots(5, 8, 6),
        "when_evening" => Slots(5, 16, 6),
        "when_night" => Slots(7, 21, 3),
        _ => [],
    };
    static IEnumerable<int> Slots(int days, int first, int count) => from d in Enumerable.Range(0, days) from h in Enumerable.Range(first, count) select d * 24 + h;
    public ICommand StartSkip => field ??= new Command(_ => { Welcomed(); return Task.CompletedTask; });
    public ICommand StartGo => field ??= new Command(async _ =>
    {
        finishing = true;
        try
        {
            string[] names = [.. StartWhat.Where(c => c.On).SelectMany(c => Catalog.Packs[c.Key[5..]])];
            if (names.Length > 0 && await Run(new("add", Items: names)) is { Ok: false, Error: not "exists" }) return;
            int[] hours = [.. HoursOf(StartWhen.First(c => c.On).Key)];
            // Not in the middle of the hour it was chosen in.
            if (hours.Length > 0 && !(await Run(new("week", Hours: hours, Flag: true))).Ok) return;
            if (PlanThen.Trim() != "")
            {
                if (!(await Run(new("plan", Items: [Texts.Get("start_if"), PlanThen]))).Ok) return;
                planThen = null;
            }
            Welcomed();
            if (names.Length > 0) Message = Texts.Get("start_done");
        }
        finally { finishing = false; }
    });
    void Welcomed() { if (!IsDemo) Settings.Save(s => s with { Welcomed = true }); Screen = "now"; }

    // ---- Week in review ----
    ReviewView Review => State.Review ?? new([], new int[24], 0, 0, null, null);
    public bool[] Kept => Review.Kept;
    public string KeptText
    {
        get
        {
            var kept = Kept.Count(k => k);
            return Kept.Length == 0 ? Texts.Get("rev_new") : kept == 0 ? Texts.Get("rev_zero") : Texts.Get("rev_kept", Texts.Days(kept), Kept.Length);
        }
    }
    public HourBar[] Hours
    {
        get
        {
            var (h, top) = (Review.Hours, TopHour);
            return [.. h.Select((n, i) => new HourBar((double)n / Math.Max(1, h.Max()), top is { } t && (i == t || i == t + 1), $"{i}:00 · {n}"))];
        }
    }
    int? TopHour
    {
        get
        {
            var h = Review.Hours;
            return h.Sum() == 0 ? null : Review.SuggestHour ?? Enumerable.Range(0, 23).MaxBy(i => h[i] + h[i + 1]);
        }
    }
    public string HoursText => TopHour is not { } t ? Texts.Get("rev_quiet")
        : Review.Reason is { } r ? Texts.Get("rev_top_why", Texts.Between(t, t + 2), Texts.Get("because_" + r)) : Texts.Get("rev_top", Texts.Between(t, t + 2));
    public string PauseText => Review.Asked == 0 ? "" : Texts.Get("rev_pauses", Texts.Times(Review.Closed), Review.Asked);
    public bool HasPauses => Review.Asked > 0;
    public bool Suggests => Review.SuggestHour is not null;
    public string SuggestText => Review.SuggestHour is { } h ? Texts.Get("rev_lock", Texts.Between(h, h + 2)) : "";
    public ICommand TakeSuggestion => field ??= new Command(async _ => { if ((await Run(new("suggest", Flag: true))).Ok) Message = Texts.Get("rev_added"); });
    public ICommand SkipSuggestion => field ??= new Command(async _ => { if ((await Run(new("suggest", Flag: false))).Ok) Message = Texts.Get("rev_next"); });

    // ---- Schedule, history ----
    Change? WeekLater => State.Later?.FirstOrDefault(c => c.Kind == "week");
    /// <summary>The schedule as it will be. Hours taken away still hold today.</summary>
    public int[] Week => WeekLater?.Hours ?? State.Week;
    public bool WeekWaits => WeekLater is not null;
    public bool WeekSettled => !WeekWaits;
    public ICommand KeepWeek => field ??= new Command(_ => Run(new("later-cancel", "week")));
    public string WeekTotal => Texts.Get("week_total", Texts.Hours(Week.Length));
    public IReadOnlyList<LogRow> Log
    {
        get
        {
            var days = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).ToList();
            var by = State.Days.ToDictionary(d => d.Date);
            var top = Math.Max(1, days.Max(d => by.GetValueOrDefault(d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))?.FocusMinutes ?? 0));
            return [.. days.Select(d =>
            {
                var v = by.GetValueOrDefault(d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                var m = v?.FocusMinutes ?? 0;
                return new LogRow(Texts.Day(d.DayOfWeek), m == 0 ? Texts.Get("log_none") : Texts.Get("log_dur", m / 60, (m % 60).ToString("00")), (double)m / top, (v?.Attempts ?? 0).ToString());
            })];
        }
    }

    // ---- Settings ----
    public bool HasPassword => State.HasPassword;
    public string PasswordStatus => Texts.Get(State.HasPassword ? "pw_set" : "pw_none");
    public string ResetLabel => Texts.Get(replaced is null ? "set_reset" : "set_undo");
    public SettingGroup[] SettingGroups => field ??=
    [
        new("set_time", [N("focus", o => o.Focus, (o, v) => o with { Focus = v }), N("rest", o => o.Rest, (o, v) => o with { Rest = v }), N("rounds", o => o.Rounds, (o, v) => o with { Rounds = v }, minutes: false)]),
        new("set_power", [B("strict", o => o.Strict, (o, v) => o with { Strict = v }), B("tomorrow", o => o.Tomorrow, (o, v) => o with { Tomorrow = v }), N("wait", o => o.WaitMinutes, (o, v) => o with { WaitMinutes = v }), N("break", o => o.BreakMinutes, (o, v) => o with { BreakMinutes = v })]),
        new("set_vpn", [B("browser", o => o.Browser, (o, v) => o with { Browser = v }), B("kill", o => o.CloseVpn, (o, v) => o with { CloseVpn = v }), B("warn", o => o.WarnVpn, (o, v) => o with { WarnVpn = v })]),
        new("set_notes", [N("soon", o => o.SoonMinutes, (o, v) => o with { SoonMinutes = v }), B("near", o => o.NearLimit, (o, v) => o with { NearLimit = v }), ..Sounds.Included ? new SettingRow[] { new("sounds", () => Sounds.Wanted, v => { UseSounds(v); if (v) Sounds.Play("near"); return Task.CompletedTask; }) } : [], new("motion", () => Views.Motion.Wanted, v => { UseMotion(v); return Task.CompletedTask; })]),
    ];
    SettingRow N(string name, Func<Options, int> get, Func<Options, int, Options> set, bool minutes = true) => new(name, () => get(Settled), v => Change(set(Settled, v)), minutes, () => get(Settled) == get(State.Options) ? null : Texts.Get("set_later_now", Texts.Get("minutes_short", get(State.Options))));
    SettingRow B(string name, Func<Options, bool> get, Func<Options, bool, Options> set) => new(name, () => get(Settled), v => Change(set(Settled, v)), () => get(Settled) == get(State.Options) ? null : Texts.Get("set_later_off"));

    /// <summary>The settings as they will be once tomorrow's part has come.</summary>
    Options Settled => State.Later?.FirstOrDefault(c => c.Kind == "options")?.Options ?? State.Options;

    async Task Change(Options next)
    {
        if (next == Settled) return;
        var r = await Run(new("options", Options: next));
        if (r.Ok) replaced = null;
        else if (r.Error == "strict") Message = Texts.Get("set_only");
        ChangedAll();
    }

    void UseMotion(bool on)
    {
        Views.Motion.Wanted = on;
        if (!IsDemo) Settings.Save(s => s with { Motion = on });
    }

    void UseSounds(bool on)
    {
        Sounds.Wanted = on;
        if (!IsDemo) Settings.Save(s => s with { Sounds = on });
    }

    public ICommand Reset => field ??= new Command(async _ =>
    {
        if (State.Locked && State.Options.Strict) { Message = Texts.Get("set_no_reset"); Refused?.Invoke(); return; }
        var (next, before) = (replaced ?? new Options(), Settled);
        var r = await Run(new("options", Options: next));
        if (!r.Ok) return;
        var undone = replaced is not null;
        if (!undone) { UseMotion(true); UseSounds(true); }
        replaced = undone ? null : before;
        if (r.Text != "later") Message = Texts.Get(undone ? "set_was_undone" : "set_was_reset");
        ChangedAll();
    });

    public string About => Texts.Get("about", typeof(AppModel).Assembly.GetName().Version!.ToString(3));
    public bool HasProblem => State.Problem is not null;
    public string ProblemText => State.Problem is null ? "" : Texts.Get("warn_" + State.Problem);

    // ---- Commands ----
    public ICommand Go => field ??= new Command(p => { Screen = (string)p!; return Task.CompletedTask; });
    public ICommand Key => field ??= new Command(_ => { if (Locked) { Screen = "unlock"; return Task.CompletedTask; } return Run(rounds ? new("start", Flag: true) : new("start", Minutes: State.Options.Focus)); });
    public ICommand Resume => field ??= new Command(_ => Run(new("resume")));
    public ICommand Ask => field ??= new Command(_ => Run(new("unlock-ask")));
    public ICommand KeepGoing => field ??= new Command(async _ => { await Run(new("unlock-cancel")); Screen = "now"; });
    public ICommand Break => field ??= new Command(async _ => { if ((await Run(new("break"))).Ok) Screen = "now"; });
    public ICommand Pack => field ??= new Command(async p => { if ((await Run(new("add", Items: Catalog.Packs[(string)p!]))).Ok) ListMessage = Texts.Get("added"); else ListMessage = Message; });

    public bool AddStill => adding == "";
    public bool AddBusy => adding == "busy";
    public bool AddDone => adding == "done";
    void Adding(string now) { adding = now; Changed(nameof(AddStill)); Changed(nameof(AddBusy)); Changed(nameof(AddDone)); }

    public async Task<bool> Add(string text)
    {
        if (AddBusy) return false;
        Adding("busy");
        var r = await Run(new("add", text));
        ListMessage = r.Ok ? Texts.Get("added") : Message;
        Adding(r.Ok ? "done" : "");
        if (r.Ok) _ = Later();
        return r.Ok;

        async Task Later() { await Task.Delay(1100); if (AddDone) Adding(""); }
    }

    public Task Refresh() => Run(new("state", Front: IsDemo ? null : OpenApps.Front()), quiet: true);

    /// <summary>Sends a command, asking for the password only when the service wants it.</summary>
    public async Task<Response> Run(Request request, bool quiet = false)
    {
        if (password is not null && DateTime.UtcNow > passwordUntil) password = null;
        var r = await backend.Send(request with { Password = request.Password ?? password });
        while (r.Error is "password-needed" or "password-wrong" or "throttled" && AskPassword is not null && !quiet)
        {
            password = null;
            if (await AskPassword(r.Error == "password-needed" ? null : Texts.Error(r.Error)) is not { } typed) break;
            r = await backend.Send(request with { Password = typed });
            if (r.Error is not ("password-needed" or "password-wrong" or "throttled")) (password, passwordUntil) = (typed, DateTime.UtcNow.AddMinutes(5));
        }
        if (request.Command.StartsWith("password")) password = null;
        if (!quiet) Message = r.Ok ? r.Text == "later" ? Texts.Get("later_set") : "" : r.Error is "password-needed" ? "" : Texts.Error(r.Error);
        Take(r.State);
        if (!quiet && !r.Ok && Message != "") Refused?.Invoke();
        return r;
    }

    public void Forget() => password = null;

    void Take(StateView? next)
    {
        Online = next is not null;
        if (Online || ++misses >= 4) Loading = false;
        if (next is not null)
        {
            var before = State;
            State = next;
            Sync(first: ReferenceEquals(before, Empty));
            if (!next.Locked) vpnHandled = false;
            if (screen == "unlock" && !next.Locked) Screen = "now";
            if (ReferenceEquals(before, Empty) && next is { Targets.Count: 0, Plan: null, Locked: false } && screen == "now" && (IsDemo || !Settings.Load().Welcomed)) Screen = "start";
            else if (screen == "start" && next.Targets.Count > 0 && !finishing) Screen = "now"; // lists from version 1 arrived
            FollowAsk();
            if (!ReferenceEquals(before, Empty)) Moved?.Invoke(before, next);
        }
        ChangedAll();
        foreach (var g in SettingGroups) foreach (var x in g.Rows) x.ChangedAll();
    }

    void Sync(bool first)
    {
        var targets = State.Targets;
        for (var i = 0; i < targets.Count; i++)
        {
            var at = -1;
            for (var j = i; j < Rows.Count; j++) if (Rows[j].Name == targets[i].Name) { at = j; break; }
            if (at < 0) Rows.Insert(i, new(this, targets[i], i + 1, !first));
            else { if (at != i) Rows.Move(at, i); Rows[i].Set(targets[i], i + 1); }
        }
        while (Rows.Count > targets.Count) Rows.RemoveAt(Rows.Count - 1);
    }
}
