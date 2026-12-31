using System.Windows;
using System.Windows.Threading;
using Locker.Core;
using Forms = System.Windows.Forms;

namespace Locker.App;

partial class App : Application
{
    const string ShowSignal = @"Local\WebsiteAndAppBlocker.Show";
    EventWaitHandle? signal;
    Forms.NotifyIcon? tray;
    MainWindow? window;
    AppModel model = null!;
    DateTime? reminded;
    readonly HashSet<string> near = [];
    bool vpnTold;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--password")) { await FirstPassword(); return; }
        var demo = e.Args.Contains("--demo");
        signal = new(false, EventResetMode.AutoReset, ShowSignal + (demo ? ".Demo" : ""), out var first);
        if (!first) { signal.Set(); Shutdown(); return; } // already open: bring that one forward
        _ = Task.Run(() => { while (signal.WaitOne()) Dispatcher.Invoke(Open); });

        Texts.Use(Settings.Load().LanguageOrDefault);
        Views.Motion.Wanted = demo || Settings.Load().Motion;
        Sounds.Wanted = demo || Settings.Load().Sounds;
        model = new(demo ? new DemoBackend() : new ServiceBackend());
        window = new(model);
        window.LanguageChanged += BuildTray;
        window.IsVisibleChanged += (_, _) => { if (!window.IsVisible) ExplainTray(demo); };
        BuildTray();
        model.Moved += Announce;
        model.Asking += Question;
        if (!e.Args.Contains("--tray")) Open();

        await model.Refresh();
        if (!demo) await ImportOldLists();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var (busy, beats) = (false, 0);
        timer.Tick += async (_, _) => { if (busy) return; busy = true; try { await model.Refresh(); if (!demo && ++beats % 5 == 0) await LookForVpn(); } finally { busy = false; } };
        timer.Start();
    }

    /// <summary>Started once with administrator rights, only to set the first password.</summary>
    async Task FirstPassword()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Texts.Use(Settings.Load().LanguageOrDefault);
        var r = PasswordDialog.AskNew(null) is { } typed ? await new ServiceBackend().Send(new("password", typed)) : null;
        if (r is { Ok: true, Text: { } code }) PasswordDialog.ShowCode(null, code);
        else if (r is not null) MessageBox.Show(Texts.Error(r.Error), Texts.Get("app"));
        Shutdown(r?.Ok == true ? 0 : 1);
    }

    WindowState? behind;
    bool hidden;

    /// <summary>The window comes forward with the question, and afterwards goes back to where it was.</summary>
    void Question(bool asked)
    {
        if (!asked)
        {
            if (hidden) window!.Hide(); else if (behind is { } state) window!.WindowState = state;
            (hidden, behind) = (false, null);
            return;
        }
        (hidden, behind) = (!window!.IsVisible, window.WindowState == WindowState.Minimized ? WindowState.Minimized : null);
        Open();
        window.Topmost = true; // Windows may not let it take the focus, but it has to be seen
        window.Topmost = false;
        Sounds.Play("ask");
    }

    void Open()
    {
        window!.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    async Task ImportOldLists()
    {
        if (Settings.Load().Imported || !model.Online) return;
        if (Settings.OldLists() is { Length: > 0 } old) { await model.Run(new("add", Items: old), quiet: true); }
        if (model.Online) Settings.Save(s => s with { Imported = true });
    }

    void BuildTray()
    {
        tray ??= new() { Icon = new(GetResourceStream(new Uri("pack://application:,,,/Locker.App;component/Assets/app.ico")).Stream), Visible = true };
        tray.Text = Texts.Get("app");
        var menu = new Forms.ContextMenuStrip { RightToLeft = Texts.Arabic ? Forms.RightToLeft.Yes : Forms.RightToLeft.No };
        menu.Items.Add(Texts.Get("tray_open"), null, (_, _) => Open());
        menu.Items.Add(Texts.Get("tray_exit"), null, (_, _) => { tray.Visible = false; Shutdown(); });
        tray.ContextMenuStrip?.Dispose();
        tray.ContextMenuStrip = menu;
        tray.DoubleClick -= OnTray;
        tray.DoubleClick += OnTray;
    }
    void OnTray(object? s, EventArgs e) => Open();

    void ExplainTray(bool demo)
    {
        if (demo || Settings.Load().TrayExplained) return;
        Say("tray_note");
        Settings.Save(s => s with { TrayExplained = true });
    }

    void Say(string key, params object[] args) => Tell(Texts.Get(key, args));

    /// <summary>The same, followed by the person's own plan.</summary>
    void SayPlan(string key, params object[] args) => Tell($"{Texts.Get(key, args)}\n{model.MyPlan}".TrimEnd());

    void Tell(string text)
    {
        if (tray is not null && !QuietNotice.Show(tray, Texts.Get("app"), text)) tray.ShowBalloonTip(5000, Texts.Get("app"), text, Forms.ToolTipIcon.None);
    }

    async Task LookForVpn()
    {
        if (!model.State.Locked) { vpnTold = false; model.VpnFound = false; return; }
        if (!model.State.Options.WarnVpn) return;
        model.VpnFound = await Task.Run(Vpn.Found);
        if (!model.VpnNotice || vpnTold) return;
        vpnTold = true;
        if (!window!.IsActive) Say("say_vpn");
    }

    void Announce(StateView before, StateView now)
    {
        bool Shut(StateView s) => s.Locked && !s.OnBreak && !s.Resting;
        string? sound = null;
        if (!Shut(before) && Shut(now))
        {
            sound = "lock";
            var apps = now.Targets.Where(t => t.Enabled && t.Kind == TargetKind.App).Select(t => t.Name).ToList();
            if (apps.Count > 0) Say("say_start");
            if (!model.IsDemo) OpenApps.AskToClose(now.Options.CloseVpn ? [.. apps, .. Catalog.VpnApps] : apps);
        }
        else if (before.Locked && !now.Locked) { sound = "end"; Say("say_end"); }
        else if (!before.Resting && now.Resting) { sound = "rest"; Say("say_rest", Texts.Minutes((now.RemainingSeconds + 30) / 60)); }
        else if (Shut(now) && Tries(now) > Tries(before)) SayPlan("say_try", Texts.Clock(now.RemainingSeconds));
        else if (!now.Locked && now.Ask is null && before.Ask is null && Tries(now) > Tries(before)) SayPlan("say_try_spent");

        foreach (var t in now.Targets.Where(t => t.Limit > 0))
        {
            int left = t.Limit * 60 - (now.Used?.GetValueOrDefault(t.Name) ?? 0), was = t.Limit * 60 - (before.Used?.GetValueOrDefault(t.Name) ?? 0);
            if (left > 5 * 60) near.Remove(t.Name); // a new day, or a higher limit
            else if (left > 0 && was > left && t.Limit > 5 && now.Options.NearLimit && near.Add(t.Name)) { sound ??= "near"; Say("say_near", t.Name, Texts.Minutes((left + 59) / 60)); }
            else if (left <= 0 && was > 0)
            {
                SayPlan("say_spent", t.Name);
                if (!model.IsDemo) OpenApps.AskToClose([t.Name]);
            }
        }

        var soon = now.Options.SoonMinutes;
        if (now is { Locked: false, NextStart: { } next } && soon > 0 && next - DateTime.Now <= TimeSpan.FromMinutes(soon) && reminded != next)
        {
            reminded = next;
            sound ??= "near";
            Say("say_soon", Texts.Minutes(Math.Max(1, (int)Math.Ceiling((next - DateTime.Now).TotalMinutes))));
        }

        if (sound is not null) Sounds.Play(sound); // never two at once

        static int Tries(StateView s) => s.Days.Sum(d => d.Attempts);
    }

    protected override void OnExit(ExitEventArgs e) { tray?.Dispose(); base.OnExit(e); }
}
