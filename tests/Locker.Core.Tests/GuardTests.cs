using System.Text;
using Locker.Core;

namespace Locker.Core.Tests;

public class NamesTests
{
    [Theory]
    [InlineData("https://www.Reddit.com/r/all?x=1", "reddit.com", TargetKind.Site)]
    [InlineData("facebook.com/", "facebook.com", TargetKind.Site)]
    [InlineData("http://user@example.com:8080/a", "example.com", TargetKind.Site)]
    [InlineData("موقع.com", "xn--4gbrim.com", TargetKind.Site)]
    [InlineData("chrome.exe", "chrome", TargetKind.App)]
    [InlineData("\"C:\\Games\\My Game.exe\"", "My Game", TargetKind.App)]
    [InlineData("Discord", "Discord", TargetKind.App)]
    public void Understands_what_people_type(string text, string name, TargetKind kind)
        => Assert.Equal(new Target(name, kind), Names.Parse(text, out _));

    [Theory]
    [InlineData("", "empty")]
    [InlineData("127.0.0.1", "invalid")]
    [InlineData("a b.com", "invalid")]
    [InlineData("x.com\n1.2.3.4 bank.com", "invalid")]
    [InlineData("localhost", null)]
    [InlineData("update.microsoft.com", "protected")]
    [InlineData("csrss.exe", "protected")]
    [InlineData(@"C:\Windows\explorer.exe", "protected")]
    [InlineData("svchost", "protected")]
    public void Refuses_what_would_break_windows(string text, string? error)
    {
        var target = Names.Parse(text, out var got);
        if (error is null) { Assert.Equal(TargetKind.App, target!.Kind); return; } // an app name, never a hosts line
        Assert.Null(target);
        Assert.Equal(error, got);
    }

    [Fact]
    public void Every_ready_made_entry_is_valid()
        => Assert.All(Catalog.Packs.Values.SelectMany(v => v), i => Assert.NotNull(Names.Parse(i, out _)));
}

public class HostsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("locker-test").FullName;
    string File1 => Path.Combine(dir, "hosts");
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void Clearing_gives_back_the_original_bytes()
    {
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("# ملاحظة\r\n10.0.0.5 printer\r\n"), 0xE9, (byte)'\r', (byte)'\n'];
        File.WriteAllBytes(File1, original);
        var hosts = new HostsFile(File1, Path.Combine(dir, "backup"));
        Assert.True(hosts.Apply(["x.com", "a.com"]));
        Assert.False(hosts.Apply(["a.com", "x.com"]));
        var text = File.ReadAllText(File1);
        Assert.Contains("0.0.0.0 x.com\r\n:: x.com\r\n", text);
        Assert.Contains("10.0.0.5 printer", text);
        Assert.True(hosts.Clear());
        Assert.Equal(original, File.ReadAllBytes(File1));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(dir, "backup")));
    }

    [Fact]
    public void Removes_what_version_1_left_behind()
        => Assert.Equal("10.0.0.5 nas\r\n", HostsFile.Render(
            "10.0.0.5 nas\r\n127.0.0.1 x.com # Blocked by WebsiteAndAppBlocker\r\n127.0.0.1 www.x.com # Blocked by WebsiteAndAppBlocker\r\n", []));

    [Fact]
    public void A_damaged_block_never_swallows_other_lines()
        => Assert.Contains("10.0.0.5 nas", HostsFile.Render(
            "# >>> Website and App Blocker - managed block, do not edit\r\n0.0.0.0 x.com\r\n10.0.0.5 nas\r\n", []));

    [Fact]
    public void Handles_a_missing_and_a_read_only_file()
    {
        var hosts = new HostsFile(File1);
        Assert.False(hosts.Clear());
        Assert.True(hosts.Apply(["x.com"]));
        new FileInfo(File1).IsReadOnly = true;
        Assert.True(hosts.Clear());
        Assert.True(new FileInfo(File1).IsReadOnly);
        new FileInfo(File1).IsReadOnly = false;
    }

    [Fact]
    public void Nobody_can_take_the_file_for_themselves_once_it_is_held()
    {
        var hosts = new HostsFile(File1); hosts.Apply(["x.com"]); hosts.Hold();
        Assert.Throws<IOException>(() => File.Open(File1, FileMode.Open, FileAccess.Read, FileShare.None));
        Assert.True(hosts.Apply(["y.com"])); // we still write
        hosts.Hold(); Assert.Contains("y.com", File.ReadAllText(File1));
        File.Move(File1, File1 + ".old"); Assert.True(hosts.Apply(["y.com"])); hosts.Hold(); // and it may be replaced
        hosts.Dispose();
    }

    [Fact]
    public void State_falls_back_to_the_previous_copy()
    {
        var store = new FileStore(dir);
        store.Save(new() { SessionSeconds = 1 });
        store.Save(new() { SessionSeconds = 2 });
        File.WriteAllText(Path.Combine(dir, "state.json"), "{ broken");
        Assert.Equal(1, store.Load().SessionSeconds);
    }
}

public class AppGuardTests
{
    readonly FakeClock clock = new();
    readonly FakeApps apps = new();
    readonly AppGuard guard;
    public AppGuardTests() => guard = new(apps, clock, @"C:\Windows");

    [Fact]
    public void Open_apps_get_time_to_save_but_new_ones_close_at_once()
    {
        apps.Open("steam");
        Assert.Equal(0, guard.Sweep(["Steam"]).Attempts);
        apps.Open("steam");
        Assert.Equal(1, guard.Sweep(["Steam"]).Attempts);
        Assert.Single(apps.Running);
        clock.Go(AppGuard.Grace);
        Assert.Equal(0, guard.Sweep(["Steam"]).Attempts);
        Assert.Empty(apps.Running);
    }

    [Fact]
    public void An_app_added_during_a_session_also_gets_time()
    {
        guard.Sweep(["Steam"]);
        clock.Go(TimeSpan.FromMinutes(5));
        apps.Open("discord");
        guard.Sweep(["Steam", "Discord"]);
        Assert.Single(apps.Running);
    }

    [Fact]
    public void Renamed_apps_are_still_recognised()
    {
        guard.Sweep(["Steam"]);
        apps.Open("homework", original: "steam");
        Assert.Equal(1, guard.Sweep(["Steam"]).Attempts);
    }

    [Fact]
    public void Windows_and_services_are_never_closed()
    {
        string[] names = ["csrss", "explorer", "notepad", "agent", "ghost"];
        guard.Sweep(names);
        apps.Open("explorer", @"C:\Windows\explorer.exe");
        apps.Open("notepad", @"C:\Windows\System32\notepad.exe");
        apps.Open("agent", session: 0);
        apps.Running.Add(new(999, 1, "ghost", null, null, 1));
        guard.Sweep(names);
        Assert.Empty(apps.Closed);
    }

    [Fact]
    public void A_name_or_folder_of_windows_hides_nothing()
    {
        guard.Sweep(["game", "notes"]);
        apps.Open("explorer", @"C:\Users\kid\explorer.exe", original: "game");
        apps.Open("notes", @"C:\Windows\Temp\notes.exe"); apps.Copied.Add(@"C:\Windows\Temp\notes.exe");
        guard.Sweep(["game", "notes"]);
        Assert.Equal(["explorer", "notes"], apps.Closed);
    }

    [Fact]
    public void One_launch_counts_once()
    {
        guard.Sweep(["chrome"]);
        apps.Open("chrome"); apps.Open("chrome"); apps.Open("chrome");
        Assert.Equal(1, guard.Sweep(["chrome"]).Attempts);
        Assert.Equal(3, apps.Closed.Count);
    }

    [Fact]
    public void Watched_apps_are_reported_and_vpn_programs_close_without_counting_as_tries()
    {
        var clock = new FakeClock(); var apps = new FakeApps();
        var guard = new AppGuard(apps, clock, @"C:\Windows");
        apps.Open("Steam"); apps.Open("Psiphon3");
        var (tries, running) = guard.Sweep([], ["steam"], ["psiphon3"]);
        Assert.Equal((0, "steam"), (tries, running.Single().Name.ToLowerInvariant()));
        clock.Go(TimeSpan.FromSeconds(31)); guard.Sweep([], ["steam"], ["psiphon3"]);
        apps.Open("Psiphon3");
        Assert.Equal(0, guard.Sweep([], ["steam"], ["psiphon3"]).Attempts);
        Assert.Equal(["Psiphon3", "Psiphon3"], apps.Closed);
    }

    [Fact]
    public void A_paused_app_closes_when_opened_and_is_asked_about_once()
    {
        Assert.Empty(guard.Pause([new("Discord")]));
        apps.Open("Discord"); apps.Open("Discord");
        var asked = Assert.Single(guard.Pause([new("Discord")]));
        Assert.Equal(new("Discord", @"C:\Apps\Discord.exe", false), asked); Assert.Empty(apps.Running);
        Assert.Empty(guard.Pause([])); apps.Open("Discord"); // the ten minutes
        guard.Pause([]); Assert.Single(apps.Running);
    }

    [Fact]
    public void An_app_open_before_the_pause_is_left_alone_with_all_it_starts()
    {
        apps.Open("chrome"); Assert.Empty(guard.Pause([new("chrome")]));
        apps.Open("chrome"); clock.Go(TimeSpan.FromMinutes(5));
        Assert.Empty(guard.Pause([new("chrome")])); Assert.Equal(2, apps.Running.Count);
        apps.Running.Clear(); guard.Pause([new("chrome")]); apps.Open("chrome");
        Assert.Single(guard.Pause([new("chrome")])); Assert.Empty(apps.Running);
    }

    [Fact]
    public void When_the_ten_minutes_end_it_is_asked_about_and_gets_time_to_save()
    {
        apps.Open("Discord");
        Assert.True(Assert.Single(guard.Pause([new("Discord", Expired: true)])).Open);
        clock.Go(TimeSpan.FromSeconds(29)); Assert.Empty(guard.Pause([new("Discord", true)])); Assert.Single(apps.Running);
        clock.Go(TimeSpan.FromSeconds(1)); guard.Pause([new("Discord", true)]); Assert.Empty(apps.Running);
    }

    [Fact]
    public void Browser_list_leaves_other_peoples_entries_alone()
    {
        var now = new Dictionary<string, string> { ["1"] = "school-rule.com", ["90001"] = "x.com", ["90002"] = "old.com" };
        var (delete, write) = PolicyList.Plan(now, ["x.com"]);
        Assert.Equal(["90002"], delete); Assert.Empty(write);
        (delete, write) = PolicyList.Plan(now, []);
        Assert.Equal(["90001", "90002"], delete.Order());
        Assert.Equal("new.com", PolicyList.Plan(now, ["new.com"]).Write["90001"]);
    }
}
