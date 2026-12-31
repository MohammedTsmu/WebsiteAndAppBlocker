using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Locker.App.Views;
using Locker.Core;

namespace Locker.App;

partial class MainWindow : Window
{
    readonly AppModel model;
    string shown = "now";
    double turned;

    public MainWindow(AppModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        model.AskPassword = why => Task.FromResult(PasswordDialog.Ask(this, model, why));
        model.PropertyChanged += (_, _) => Follow();
        model.Refused += () => { foreach (var m in (FrameworkElement[])[AskMessage, PlanMessage, StartMessage, LogMessage, NowMessage, ListNote, WeekMessage, SettingsMessage, PhraseMessage]) Motion.Shake(m); };
        Nav.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, e) => { if (FindIcon((DependencyObject)e.OriginalSource) is { } icon) Motion.Hop(icon); }));
        Week.Edited += async hours => { await model.Run(new("week", Hours: hours)); Week.Show(model.Week, force: true); };
        Wall.SizeChanged += (_, _) => SizeDoors();
        SizeDoors();
        ApplyLanguage();
        // Fits small or enlarged screens: never larger than the desktop, and drawn smaller when room is short.
        var room = SystemParameters.WorkArea;
        (Width, Height) = (Math.Min(Width, room.Width), Math.Min(Height, room.Height));
        SizeChanged += (_, _) => Fit(ActualWidth - 16, ActualHeight - 40);
    }

    void Follow()
    {
        Week.Show(model.Week);
        SizeDoors();
        ClockText.FontSize = model.Clock.Length > 7 ? 46 : model.Clock.Length > 5 ? 52 : 60;
        if (shown != model.Screen)
        {
            shown = model.Screen;
            Dispatcher.InvokeAsync(() => { foreach (FrameworkElement s in Screens.Children) if (s.IsVisible) Motion.Appear(s); }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        var turn = model.Blocking ? 90 : model.Resting ? 45 : 0;
        if (turned == turn) return;
        turned = turn;
        Motion.Go(KeyIcon, RotateTransform.AngleProperty, turn, 300, ease: new BackEase { Amplitude = 0.5 }, target: KeyTurn);
    }

    static FrameworkElement? FindIcon(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            if (VisualTreeHelper.GetChild(o, i) is { } c && (c as System.Windows.Shapes.Path ?? FindIcon(c)) is { } found) return found;
        return null;
    }

    internal void Fit(double width, double height)
    {
        var scale = Math.Min(1, Math.Min(width / 1000, height / 660));
        Root.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
    }

    // Up to eight lockers fill the wall in two rows. More than that scroll.
    void SizeDoors() => Wall.Tag = model.Rows.Count <= 8 ? Math.Max(200, Math.Floor(Wall.ActualHeight / 2) - 7) : 220.0;

    void ApplyLanguage()
    {
        FlowDirection = Texts.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Texts.Arabic ? "ar-IQ" : "en-US");
        LangAr.IsChecked = Texts.Arabic;
        LangEn.IsChecked = !Texts.Arabic;
        Week.Build();
        Groups.Items.Refresh();
        foreach (var r in model.Rows) r.ChangedAll();
        foreach (var c in (Choice[])[.. model.Moods, .. model.Thens, .. model.StartWhat, .. model.StartWhen]) c.ChangedAll();
        model.ChangedAll();
    }

    void SwitchLanguage(string language)
    {
        Texts.Use(language);
        if (!model.IsDemo) Settings.Save(s => s with { Language = language });
        ApplyLanguage();
        LanguageChanged?.Invoke();
    }
    public event Action? LanguageChanged;

    void UseArabic(object s, RoutedEventArgs e) => SwitchLanguage("ar");
    void UseEnglish(object s, RoutedEventArgs e) => SwitchLanguage("en");

    async void AddTyped(object s, RoutedEventArgs e) { if (await model.Add(AddBox.Text)) AddBox.Clear(); AddBox.Focus(); }
    void AddKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) AddTyped(s, e); }

    void PickApp(object s, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = PickButton, FontFamily = FontFamily, FontSize = 14, FlowDirection = FlowDirection };
        foreach (var (name, title) in OpenApps.List())
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{name}  ·  {(title.Length > 40 ? title[..40] + "…" : title)}" } };
            item.Click += async (_, _) => await model.Add(name + ".exe");
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Texts.Get("no_apps"), IsEnabled = false });
        menu.IsOpen = true;
    }

    async void Evenings(object s, RoutedEventArgs e)
    {
        var hours = model.Week.Concat(from d in Enumerable.Range(0, 5) from h in Enumerable.Range(16, 6) select d * 24 + h);
        await model.Run(new("week", Hours: [.. hours.Distinct()]));
    }
    async void ClearWeek(object s, RoutedEventArgs e) => await model.Run(new("week", Hours: []));

    async void FinishUnlock(object s, RoutedEventArgs e) { if ((await model.Run(new("unlock-finish", PhraseBox.Text))).Ok) PhraseBox.Clear(); }
    void PhraseKey(object s, KeyEventArgs e) { if (e.Key == Key.Enter) FinishUnlock(s, e); }

    void PasswordMenu(object s, RoutedEventArgs e)
    {
        if (!model.HasPassword) { ChangePassword(s, e); return; }
        var menu = new ContextMenu { PlacementTarget = (UIElement)s, FontFamily = FontFamily, FontSize = 14, FlowDirection = FlowDirection };
        var change = new MenuItem { Header = Texts.Get("pw_change") };
        var drop = new MenuItem { Header = Texts.Get("pw_drop") };
        change.Click += ChangePassword;
        drop.Click += DropPassword;
        menu.Items.Add(change);
        menu.Items.Add(drop);
        menu.IsOpen = true;
    }

    async void ChangePassword(object s, RoutedEventArgs e)
    {
        if (PasswordDialog.AskNew(this) is not { } typed) return;
        var r = await model.Run(new("password", typed));
        if (r.Error == "admin-needed") // Windows asks an administrator, and the question is repeated in their name
        {
            if (await Elevated(Environment.ProcessPath!, "--password", ProcessWindowStyle.Normal)) model.Message = "";
            await model.Refresh();
            return;
        }
        if (r is { Ok: true, Text: { } code }) PasswordDialog.ShowCode(this, code);
    }
    async void DropPassword(object s, RoutedEventArgs e) => await model.Run(new("password-remove"));

    async void Repair(object s, RoutedEventArgs e)
    {
        // During a lock the service puts its blocks back within seconds, freshly written.
        if (model.IsDemo || await Elevated(Path.Combine(AppContext.BaseDirectory, "Locker.Service.exe"), "--cleanup")) model.Message = Texts.Get(model.Blocking ? "fix_again" : "fix_done");
    }
    async void StartService(object s, RoutedEventArgs e)
    {
        await Elevated(Path.Combine(Environment.SystemDirectory, "sc.exe"), $"start {Product.ServiceName}");
        await model.Refresh();
    }

    static async Task<bool> Elevated(string file, string arguments, ProcessWindowStyle look = ProcessWindowStyle.Hidden)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = look });
            if (p is null) return false;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch (Win32Exception) { return false; } // the person said no to Windows
    }

    void OpenProject(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("https://github.com/MohammedTsmu/WebsiteAndAppBlocker") { UseShellExecute = true });

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Title bar in the ink color. Windows 10 ignores this.
        int ink = 0x2F2514, white = 0xFFFFFF;
        var handle = new WindowInteropHelper(this).Handle;
        _ = DwmSetWindowAttribute(handle, 35, ref ink, 4);
        _ = DwmSetWindowAttribute(handle, 36, ref white, 4);
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    /// <summary>Closing hides to the tray. The service does the blocking either way.</summary>
    protected override void OnClosing(CancelEventArgs e) { e.Cancel = true; model.Forget(); model.HideAsk(); Hide(); base.OnClosing(e); }
}
