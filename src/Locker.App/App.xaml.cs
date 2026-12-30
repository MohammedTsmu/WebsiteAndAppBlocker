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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var demo = e.Args.Contains("--demo");
        signal = new(false, EventResetMode.AutoReset, ShowSignal + (demo ? ".Demo" : ""), out var first);
        if (!first) { signal.Set(); Shutdown(); return; } // already open: bring that one forward
        _ = Task.Run(() => { while (signal.WaitOne()) Dispatcher.Invoke(Open); });

        Texts.Use(Settings.Load().LanguageOrDefault);
        model = new(demo ? new DemoBackend() : new ServiceBackend());
        window = new(model);
        window.LanguageChanged += BuildTray;
        window.IsVisibleChanged += (_, _) => { if (!window.IsVisible) ExplainTray(demo); };
        BuildTray();
        model.Moved += Announce;
        if (!e.Args.Contains("--tray")) Open();

        await model.Refresh();
        if (!demo) await ImportOldLists();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var busy = false;
        timer.Tick += async (_, _) => { if (busy) return; busy = true; try { await model.Refresh(); } finally { busy = false; } };
        timer.Start();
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

    void Say(string key, params object[] args) => tray?.ShowBalloonTip(5000, Texts.Get("app"), Texts.Get(key, args), Forms.ToolTipIcon.None);

    void Announce(StateView before, StateView now)
    {
        if (!before.Locked && now.Locked)
        {
            if (now.Targets.Any(t => t.Enabled && t.Kind == TargetKind.App)) Say("say_start");
            if (!model.IsDemo) OpenApps.AskToClose(now.Targets);
        }
        else if (before.Locked && !now.Locked) Say("say_end");
        else if (now.Locked && Tries(now) > Tries(before)) Say("say_try", Texts.Clock(now.RemainingSeconds));

        if (now is { Locked: false, NextStart: { } next, Options.Notify: true } && next - DateTime.Now <= TimeSpan.FromMinutes(5) && reminded != next) { reminded = next; Say("say_soon"); }

        static int Tries(StateView s) => s.Days.Sum(d => d.Attempts);
    }

    protected override void OnExit(ExitEventArgs e) { tray?.Dispose(); base.OnExit(e); }
}
