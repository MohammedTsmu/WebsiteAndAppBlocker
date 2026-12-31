// Draws every screen to PNG without opening a window, using the in-memory demo rules. Touches nothing on the computer.
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Locker.App;
using Locker.Core;

var folder = args.Length > 0 ? args[0] : "shots";
Directory.CreateDirectory(folder);
var failed = 0;
var thread = new Thread(() =>
{
    PresentationTraceSources.Refresh();
    PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
    PresentationTraceSources.DataBindingSource.Listeners.Add(new Complain(() => failed++));
    // A plain Application, never App: starting App would run the real program.
    var app = new Application();
    foreach (var part in new[] { "Text/en", "Theme" })
        app.Resources.MergedDictionaries.Add(new() { Source = new Uri($"/Locker.App;component/{part}.xaml", UriKind.Relative) });
    foreach (var language in args.Length > 1 ? [args[1]] : new[] { "ar", "en" })
    {
        Texts.Use(language);
        Sounds.Wanted = true;
        Shoot(language, "now", new());
        Shoot(language, "running", new(), "start");
        Shoot(language, "list", new());
        Shoot(language, "tomorrow", new(), "TOMORROW");
        Shoot(language, "week", new());
        Shoot(language, "weeklater", new(), "WEEKLATER");
        Shoot(language, "setlater", new(), "SETLATER");
        Shoot(language, "plan", new());
        Shoot(language, "start", new(), "EMPTY");
        Shoot(language, "ask", new(), "ASK");
        Shoot(language, "askready", new(), "ASK", "s", "MOOD");
        Shoot(language, "stay", new(), "STAY");
        Shoot(language, "closed", new(), "ASK", "CLOSE");
        Shoot(language, "opened", new(), "ASK", "s", "MOOD", "OPEN");
        Shoot(language, "log", new());
        Shoot(language, "settings", new());
        Shoot(language, "loading", new(), "LOADING");
        Shoot(language, "rest", new(), "start", "+", "+", "+", "+", "+");
        Shoot(language, "vpn", new(), "start", "VPN");
        Shoot(language, "refused", new(), "start", "REFUSED");
        Shoot(language, "unlock", new(), "start");
        Shoot(language, "waiting", new(), "start", "unlock-ask");
        var clock = new Skip();
        Shoot(language, "ready", clock, "start", "unlock-ask", "+");
        Shoot(language, "empty", new(), "EMPTY");
        Shoot(language, "small", new(), "SMALL");
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
Console.WriteLine(failed == 0 ? "ok" : $"{failed} binding problems");
return failed == 0 ? 0 : 1;

void Shoot(string language, string name, Skip clock, params string[] steps)
{
    if (args.Length > 2 && !args[2..].Contains(name)) return;
    var backend = new DemoBackend(clock, steps.Contains("EMPTY"));
    var model = new AppModel(backend);
    var window = new MainWindow(model);
    if (!steps.Contains("LOADING")) model.Refresh().Wait();
    foreach (var s in steps)
        if (s == "+") { clock.By += TimeSpan.FromMinutes(11); model.Refresh().Wait(); }
        else if (s == "TOMORROW") { model.Run(new("limit", "Discord", Minutes: 90)).Wait(); model.Run(new("remove", "Discord")).Wait(); model.Run(new("limit", "Discord", Minutes: 60)).Wait(); }
        else if (s == "s") { clock.By += TimeSpan.FromSeconds(10); model.Refresh().Wait(); }
        else if (s == "WEEKLATER") model.Run(new("week", Hours: [32, 33])).Wait();
        else if (s == "SETLATER") model.Run(new("options", Options: new(Strict: false, WaitMinutes: 3))).Wait();
        else if (s is "ASK" or "STAY") { backend.Ask("Discord", s == "STAY"); model.Refresh().Wait(); }
        else if (s == "MOOD") { model.Moods[2].On = true; }
        else if (s == "CLOSE") model.CloseIt.Execute(null);
        else if (s == "OPEN") model.OpenIt.Execute(null);
        else if (s == "VPN") model.VpnFound = true;
        else if (s is not ("EMPTY" or "SMALL" or "LOADING" or "REFUSED")) model.Run(s == "start" ? new(s, Flag: true) : new(s)).Wait();
    if (name is not ("ask" or "askready" or "stay" or "closed" or "opened")) model.Screen = name switch { "weeklater" => "week", "setlater" => "settings", "running" or "empty" or "small" or "loading" or "rest" or "vpn" => "now", "refused" => "settings", "tomorrow" => "list", "waiting" or "ready" => "unlock", _ => name };

    if (name == "refused") model.SettingGroups[1].Rows[0].Flip!.Execute(null);

    var root = (FrameworkElement)window.Content;
    window.Content = null;
    var (width, height) = steps.Contains("SMALL") ? (780, 480) : (1180, 760);
    window.Fit(width, height);
    var host = new Border { Background = window.Background, Child = root, Width = width, Height = height, DataContext = model, FlowDirection = window.FlowDirection };
    NameScope.SetNameScope(host, NameScope.GetNameScope(window));
    System.Windows.Documents.TextElement.SetFontFamily(host, window.FontFamily);
    System.Windows.Documents.TextElement.SetFontSize(host, 15);
    System.Windows.Documents.TextElement.SetForeground(host, window.Foreground);
    for (var i = 0; i < 3; i++)
    {
        host.Measure(new(width, height)); host.Arrange(new(0, 0, width, height)); host.UpdateLayout();
        host.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    Clipped(root, $"{language}-{name}");
    var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
    picture.Render(host);
    var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
    using var file = File.Create(Path.Combine(folder, $"{language}-{name}.png"));
    png.Save(file);
}

// Reports text that did not get the room it asked for.
void Clipped(DependencyObject o, string where)
{
    if (o is UIElement { Visibility: not Visibility.Visible }) return;
    if (o is TextBlock t && t.Text.Length > 0 && t.TextTrimming == TextTrimming.None && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(t) is not null)
        Console.WriteLine($"clipped in {where}: {t.Text}");
    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Clipped(VisualTreeHelper.GetChild(o, i), where);
}

sealed class Skip : TimeProvider
{
    public TimeSpan By;
    // Today at 13:20, outside the demo schedule.
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(DateTime.Today.AddHours(13).AddMinutes(20)).ToUniversalTime() + By;
    public override long GetTimestamp() => By.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
}

sealed class Complain(Action count) : TraceListener
{
    public override void Write(string? message) { }
    public override void WriteLine(string? message) { Console.WriteLine("binding: " + message); count(); }
}
