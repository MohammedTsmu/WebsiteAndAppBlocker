using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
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

sealed class Row(AppModel model, Target target, int number) : Observable
{
    Target target = target;
    int number = number;
    public string Name => target.Name;
    public bool Enabled => target.Enabled;
    public string Number => number.ToString("00");
    public string Kind => Texts.Get(target.Kind == TargetKind.Site ? "site" : "application");
    public string Status => Texts.Get(target.Enabled ? "on_block" : "st_free");
    public bool Shut => model.Blocking && target.Enabled;
    public string DoorStatus => Texts.Get(Shut ? "st_shut" : target.Enabled ? "st_wait" : "st_free");
    public string Spoken => $"{Name}, {DoorStatus}";
    public ICommand Toggle => field ??= new Command(async _ => { await model.Run(new("enable", Name, Flag: !Enabled)); ChangedAll(); });
    public ICommand Remove => field ??= new Command(_ => model.Run(new("remove", Name)));
    public void Set(Target t, int n) { (target, number) = (t, n); ChangedAll(); }
}

sealed record LogRow(string Day, string Time, double Share, string Tries);

/// <summary>What the window shows. It holds no rules: every decision comes back from the service.</summary>
sealed class AppModel(IBackend backend) : Observable
{
    static readonly StateView Empty = new([], [], new(), false, false, false, 0, 0, null, false, null, false, [], null);
    string screen = "now", message = "", listMessage = "";
    int minutes = 50;
    string? password;
    DateTime passwordUntil;

    public StateView State { get; private set; } = Empty;
    public ObservableCollection<Row> Rows { get; } = [];
    public bool Online { get; private set; } = true;
    public bool Offline => !Online;
    public bool IsDemo => backend.IsDemo;

    /// <summary>Asks the person for the password. Set by the window.</summary>
    public Func<string?, Task<string?>>? AskPassword { get; set; }
    public event Action<StateView, StateView>? Moved;

    public string Screen { get => screen; set { screen = value; Message = ""; ListMessage = ""; Changed(); foreach (var n in ScreenNames) Changed(n); } }
    static readonly string[] ScreenNames = [nameof(IsNow), nameof(IsList), nameof(IsWeek), nameof(IsLog), nameof(IsGuard), nameof(IsUnlock)];
    public bool IsNow { get => screen is "now"; set { if (value) Screen = "now"; } }
    public bool IsList { get => screen is "list"; set { if (value) Screen = "list"; } }
    public bool IsWeek { get => screen is "week"; set { if (value) Screen = "week"; } }
    public bool IsLog { get => screen is "log"; set { if (value) Screen = "log"; } }
    public bool IsGuard { get => screen is "guard"; set { if (value) Screen = "guard"; } }
    public bool IsUnlock => screen is "unlock";

    public string Message { get => message; set { message = value; Changed(); } }
    public string ListMessage { get => listMessage; set { listMessage = value; Changed(); } }

    // ---- Now ----
    public bool Locked => State.Locked;
    public bool Idle => !State.Locked;
    public bool Blocking => State.Locked && !State.OnBreak;
    public bool HasRows => Rows.Count > 0;
    public bool NoRows => Rows.Count == 0;
    public string Heading => Texts.Get(State.OnBreak ? "now_break" : State.Locked ? "now_locked" : "now_idle");
    public string Clock => Texts.Clock(State.OnBreak ? State.BreakSeconds : State.Locked ? State.RemainingSeconds : minutes * 60);
    public string Left => Texts.Clock(State.RemainingSeconds);
    public string LockLabel => Texts.LockCount(State.Targets.Count(t => t.Enabled));
    public string Next => State.NextStart is { } t ? Texts.Get("next", Texts.When(t)) : Texts.Get("no_next");
    public int Minutes { get => minutes; set { minutes = Math.Clamp(value, 5, 720); Changed(); Changed(nameof(Clock)); Changed(nameof(Is25)); Changed(nameof(Is50)); Changed(nameof(Is90)); } }
    public bool Is25 { get => minutes == 25; set { if (value) Minutes = 25; } }
    public bool Is50 { get => minutes == 50; set { if (value) Minutes = 50; } }
    public bool Is90 { get => minutes == 90; set { if (value) Minutes = 90; } }
    public string Text25 => Texts.Get("minutes_short", 25);
    public string Text50 => Texts.Get("minutes_short", 50);
    public string Text90 => Texts.Get("minutes_short", 90);

    // ---- Early unlock ----
    public bool UnlockIdle => State.UnlockSeconds is null;
    public bool UnlockWaiting => State.UnlockSeconds is not null && !State.UnlockReady;
    public bool UnlockReady => State.UnlockReady;
    public string WaitClock => Texts.Clock(State.UnlockSeconds ?? 0);
    public string UnlockBody => Texts.Get(State.Options.Wait ? "un_body" : "un_body_now", Left);
    public bool BreakAvailable => State.BreakAvailable;
    public string BreakLabel => Texts.Get(State.BreakAvailable ? "br_do" : "br_used");

    // ---- Schedule, history, protection ----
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
    public bool Strict => State.Options.Strict;
    public bool Wait => State.Options.Wait;
    public bool Notify => State.Options.Notify;
    public bool HasPassword => State.HasPassword;
    public string PasswordStatus => Texts.Get(State.HasPassword ? "pw_set" : "pw_none");
    public string PasswordLabel => Texts.Get(State.HasPassword ? "pw_change" : "pw_make");
    public string About => Texts.Get("about", typeof(AppModel).Assembly.GetName().Version!.ToString(3));
    public bool HostsProblem => State.Problem == "hosts";

    // ---- Commands ----
    public ICommand Go => field ??= new Command(p => { Screen = (string)p!; return Task.CompletedTask; });
    public ICommand More => field ??= new Command(_ => { Minutes += 5; return Task.CompletedTask; });
    public ICommand Less => field ??= new Command(_ => { Minutes -= 5; return Task.CompletedTask; });
    public ICommand Key => field ??= new Command(_ => { if (Locked) { Screen = "unlock"; return Task.CompletedTask; } return Run(new("start", Minutes: minutes)); });
    public ICommand Ask => field ??= new Command(_ => Run(new("unlock-ask")));
    public ICommand KeepGoing => field ??= new Command(async _ => { await Run(new("unlock-cancel")); Screen = "now"; });
    public ICommand Break => field ??= new Command(async _ => { if ((await Run(new("break"))).Ok) Screen = "now"; });
    public ICommand Pack => field ??= new Command(async p => { if ((await Run(new("add", Items: Catalog.Packs[(string)p!]))).Ok) ListMessage = Texts.Get("added"); else ListMessage = Message; });
    public ICommand SetOption => field ??= new Command(async p =>
    {
        var o = State.Options;
        await Run(new("options", Options: (string)p! switch { "strict" => o with { Strict = !o.Strict }, "wait" => o with { Wait = !o.Wait }, _ => o with { Notify = !o.Notify } }));
        ChangedAll();
    });

    public async Task<bool> Add(string text)
    {
        var r = await Run(new("add", text));
        ListMessage = r.Ok ? Texts.Get("added") : Message;
        return r.Ok;
    }

    public Task Refresh() => Run(new("state"), quiet: true);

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
        if (!quiet) Message = r.Ok ? "" : r.Error is "password-needed" ? "" : Texts.Error(r.Error);
        Take(r.State);
        return r;
    }

    public void Forget() => password = null;

    void Take(StateView? next)
    {
        Online = next is not null;
        if (next is not null)
        {
            var before = State;
            State = next;
            Sync();
            if (screen == "unlock" && !next.Locked) Screen = "now";
            if (!ReferenceEquals(before, Empty)) Moved?.Invoke(before, next);
        }
        ChangedAll();
    }

    void Sync()
    {
        var targets = State.Targets;
        for (var i = 0; i < targets.Count; i++)
        {
            var at = -1;
            for (var j = i; j < Rows.Count; j++) if (Rows[j].Name == targets[i].Name) { at = j; break; }
            if (at < 0) Rows.Insert(i, new(this, targets[i], i + 1));
            else { if (at != i) Rows.Move(at, i); Rows[i].Set(targets[i], i + 1); }
        }
        while (Rows.Count > targets.Count) Rows.RemoveAt(Rows.Count - 1);
    }
}
