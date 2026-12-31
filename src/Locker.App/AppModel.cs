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
    Change? Later => model.State.Later?.FirstOrDefault(c => c.Name is not null && c.Name.Equals(Name, StringComparison.OrdinalIgnoreCase));
    int Next => Later is { Kind: "limit" } c ? c.Limit == 0 ? Steps[^1] : c.Limit : target.Limit;
    public bool Waits => Later is not null;
    public string LaterText => Later is not { } c ? "" : Texts.Get("later_cancel", c.Kind == "remove" ? Texts.Get("later_removed") : c.Limit == 0 ? Texts.Get("no_limit") : Short(c.Limit));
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
    public string DoorStatus => Shut ? ShutWhy
        : Limited ? Texts.Get("st_left", Short((target.Limit * 60 - Used + 59) / 60))
        : Texts.Get(!target.Enabled ? "st_free" : model.Resting ? "st_rest" : "st_wait");
    public string Spoken => $"{Name}, {DoorStatus}";

    public ICommand Toggle => field ??= new Command(async _ => { await model.Run(new("enable", Name, Flag: !Enabled)); ChangedAll(); });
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
    readonly Func<bool>? later;

    public bool IsNumber { get; }
    public bool IsSwitch => !IsNumber;
    public string Name => Texts.Get("set_" + name);
    public string Why => later?.Invoke() == true ? Texts.Get($"set_{name}_later") : Texts.Get($"set_{name}_why", range.Least, range.Most);
    public string Value => value();
    public bool On => on();
    public bool CanLess => IsNumber && number() > range.Least;
    public bool CanMore => IsNumber && number() < range.Most;
    public string LessName => Texts.Get("set_less", Name);
    public string MoreName => Texts.Get("set_more", Name);
    public ICommand? Less { get; }
    public ICommand? More { get; }
    public ICommand? Flip { get; }

    public SettingRow(string name, Func<int> get, Func<int, Task> set, bool minutes = true)
    {
        (this.name, IsNumber, number, on, range) = (name, true, get, () => false, Options.Ranges[name]);
        value = () => minutes ? Texts.Get("minutes_short", get()) : get().ToString();
        Less = new Command(_ => set(Math.Max(range.Least, get() - range.Step)));
        More = new Command(_ => set(Math.Min(range.Most, get() + range.Step)));
    }

    public SettingRow(string name, Func<bool> get, Func<bool, Task> set, Func<bool>? later = null)
    {
        this.later = later;
        (this.name, number, on, value) = (name, () => 0, get, () => "");
        Flip = new Command(async _ => { await set(!get()); ChangedAll(); });
    }
}

sealed record SettingGroup(string Key, SettingRow[] Rows) { public string Title => Texts.Get(Key); }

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

    public string Screen { get => screen; set { screen = value; Message = ""; ListMessage = ""; Changed(); foreach (var n in ScreenNames) Changed(n); } }
    static readonly string[] ScreenNames = [nameof(IsNow), nameof(IsList), nameof(IsWeek), nameof(IsLog), nameof(IsSettings), nameof(IsUnlock)];
    public bool IsNow { get => screen is "now"; set { if (value) Screen = "now"; } }
    public bool IsList { get => screen is "list"; set { if (value) Screen = "list"; } }
    public bool IsWeek { get => screen is "week"; set { if (value) Screen = "week"; } }
    public bool IsLog { get => screen is "log"; set { if (value) Screen = "log"; } }
    public bool IsSettings { get => screen is "settings"; set { if (value) Screen = "settings"; } }
    public bool IsUnlock => screen is "unlock";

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
        if (!State.Options.Browser && !(await Run(new("options", Options: State.Options with { Browser = true }))).Ok) return;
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

    // ---- Schedule, history ----
    public string WeekTotal => Texts.Get("week_total", Texts.Hours(State.Week.Length));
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
        new("set_power", [new("strict", () => State.Options.Strict, v => StrictLater ? Run(new("later-cancel", "options")) : Change(State.Options with { Strict = v }), () => StrictLater), N("wait", o => o.WaitMinutes, (o, v) => o with { WaitMinutes = v }), N("break", o => o.BreakMinutes, (o, v) => o with { BreakMinutes = v })]),
        new("set_vpn", [B("browser", o => o.Browser, (o, v) => o with { Browser = v }), B("kill", o => o.CloseVpn, (o, v) => o with { CloseVpn = v }), B("warn", o => o.WarnVpn, (o, v) => o with { WarnVpn = v })]),
        new("set_notes", [N("soon", o => o.SoonMinutes, (o, v) => o with { SoonMinutes = v }), B("near", o => o.NearLimit, (o, v) => o with { NearLimit = v }), new("motion", () => Views.Motion.Wanted, v => { UseMotion(v); return Task.CompletedTask; })]),
    ];
    SettingRow N(string name, Func<Options, int> get, Func<Options, int, Options> set, bool minutes = true) => new(name, () => get(State.Options), v => Change(set(State.Options, v)), minutes);
    SettingRow B(string name, Func<Options, bool> get, Func<Options, bool, Options> set) => new(name, () => get(State.Options), v => Change(set(State.Options, v)));

    bool StrictLater => State.Later?.Any(c => c.Kind == "options") == true;

    async Task Change(Options next)
    {
        if (next == State.Options) return;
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

    public ICommand Reset => field ??= new Command(async _ =>
    {
        if (State.Locked && State.Options.Strict) { Message = Texts.Get("set_no_reset"); Refused?.Invoke(); return; }
        var (next, before) = (replaced ?? new Options(), State.Options);
        if (!(await Run(new("options", Options: next))).Ok) return;
        var undone = replaced is not null;
        if (!undone) UseMotion(true);
        replaced = undone ? null : before;
        Message = Texts.Get(undone ? "set_was_undone" : "set_was_reset");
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
