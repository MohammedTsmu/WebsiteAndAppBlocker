using Locker.Core;

namespace Locker.Core.Tests;

public class EngineTests
{
    const string Yes = "I choose to stop now";
    readonly FakeClock clock = new();
    readonly MemoryStore store = new();
    Engine e;

    public EngineTests() => e = new(store, clock);

    Response Do(string c, string? text = null, bool? flag = null, int? minutes = null, int[]? hours = null, string[]? items = null, Options? options = null, string? password = null)
        => e.Handle(new(c, text, flag, minutes, hours, items, options, password));

    void Run(TimeSpan by) { for (var left = by; left > TimeSpan.Zero; left -= TimeSpan.FromSeconds(1)) { clock.Go(TimeSpan.FromSeconds(1)); e.Tick(); } }
    void Restart() => e = new(store, clock);

    [Fact]
    public void Session_blocks_then_ends_by_itself()
    {
        Do("add", "https://www.facebook.com/home");
        Do("add", "chrome.exe");
        Assert.Empty(e.Wanted().Domains);
        Assert.True(Do("start", minutes: 25).Ok);
        Assert.Contains("facebook.com", e.Wanted().Domains);
        Assert.Contains("www.facebook.com", e.Wanted().Domains);
        Assert.Equal(["chrome"], e.Wanted().Apps);
        Run(TimeSpan.FromMinutes(25));
        Assert.False(e.View().Locked);
        Assert.Empty(e.Wanted().Domains);
        Assert.Equal(25, e.View().Days.Single().FocusMinutes);
    }

    [Fact] public void Session_needs_something_to_block() => Assert.Equal("nothing", Do("start", minutes: 25).Error);

    [Fact]
    public void Starting_again_never_shortens()
    {
        Do("add", "x.com"); Do("start", minutes: 90); Do("start", minutes: 1);
        Assert.Equal(90 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void Schedule_starts_and_stops_on_the_hour()
    {
        Do("add", "x.com");
        Do("week", hours: [10, 11]); // Sunday 10:00 to 12:00
        Assert.False(e.View().Locked);
        Assert.Equal(new DateTime(2027, 1, 3, 10, 0, 0), e.View().NextStart);
        clock.Go(TimeSpan.FromMinutes(30)); e.Tick();
        Assert.True(e.View().Locked);
        Assert.Equal(2 * 3600, e.View().RemainingSeconds);
        clock.Go(TimeSpan.FromHours(2)); e.Tick();
        Assert.False(e.View().Locked);
        Assert.Equal(new DateTime(2027, 1, 10, 10, 0, 0), e.View().NextStart);
    }

    [Fact]
    public void Schedule_crosses_midnight_and_the_week_end()
    {
        Do("add", "x.com");
        Do("week", hours: [6 * 24 + 23, 0]); // Saturday 23:00 into Sunday 01:00
        clock.Wall = new(2027, 1, 9, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal(90 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void Early_unlock_waits_then_needs_the_phrase()
    {
        Do("add", "x.com"); Do("start", minutes: 50);
        Assert.Equal("waiting", Do("unlock-finish", Yes).Error);
        Do("unlock-ask");
        Run(TimeSpan.FromMinutes(9));
        Assert.Equal("waiting", Do("unlock-finish", Yes).Error);
        Assert.NotEmpty(e.Wanted().Domains);
        Run(TimeSpan.FromMinutes(1));
        Assert.True(e.View().UnlockReady);
        Assert.Equal("phrase", Do("unlock-finish", "stop").Error);
        Assert.True(Do("unlock-finish", "اختار ان اتوقف الان").Ok);
        Assert.False(e.View().Locked);
    }

    [Fact]
    public void Wait_survives_a_restart_and_is_not_reset_by_asking_again()
    {
        Do("add", "x.com"); Do("start", minutes: 50); Do("unlock-ask");
        Run(TimeSpan.FromMinutes(4));
        Restart(); Do("unlock-ask");
        Assert.InRange(e.View().UnlockSeconds!.Value, 6 * 60 - 1, 6 * 60);
    }

    [Fact]
    public void Unused_unlock_expires()
    {
        Do("add", "x.com"); Do("start", minutes: 90); Do("unlock-ask");
        Run(TimeSpan.FromMinutes(21));
        Assert.Null(e.View().UnlockSeconds);
        Assert.Equal("waiting", Do("unlock-finish", Yes).Error);
    }

    [Fact]
    public void Early_unlock_of_a_schedule_skips_only_that_block()
    {
        Do("add", "x.com"); Do("options", options: new(Wait: false));
        Do("week", hours: [9, 10, 14]);
        Do("unlock-ask");
        Assert.True(Do("unlock-finish", Yes).Ok);
        clock.Go(TimeSpan.FromHours(1)); e.Tick();
        Assert.False(e.View().Locked);
        Assert.Equal(14, e.View().NextStart!.Value.Hour);
        clock.Go(TimeSpan.FromHours(4)); e.Tick();
        Assert.True(e.View().Locked);
    }

    [Fact]
    public void Break_is_once_per_lock_and_blocking_returns()
    {
        Do("add", "x.com"); Do("start", minutes: 50);
        Assert.True(Do("break").Ok);
        Assert.Empty(e.Wanted().Domains);
        Run(TimeSpan.FromMinutes(5));
        Assert.NotEmpty(e.Wanted().Domains);
        Assert.Equal("break-used", Do("break").Error);
        Do("start", minutes: 90); // extending must not hand out another break
        Assert.Equal("break-used", Do("break").Error);
    }

    [Fact]
    public void Strict_mode_allows_adding_but_not_weakening()
    {
        Do("add", "x.com"); Do("start", minutes: 50);
        Assert.True(Do("add", "reddit.com").Ok);
        Assert.Equal("strict", Do("remove", "x.com").Error);
        Assert.Equal("strict", Do("enable", "x.com", false).Error);
        Assert.Equal("strict", Do("options", options: new(Strict: false)).Error);
        Assert.Equal("strict", Do("options", options: new(Wait: false)).Error);
        Assert.Equal(2, e.View().Targets.Count(t => t.Enabled));
    }

    [Fact]
    public void Strict_mode_holds_the_running_block_but_not_other_days()
    {
        Do("add", "x.com"); Do("week", hours: [9, 10, 60]);
        Assert.Equal("strict", Do("week", hours: [60]).Error);
        Assert.Equal("strict", Do("week", hours: [9, 60]).Error);
        Assert.True(Do("week", hours: [9, 10]).Ok);
    }

    [Fact]
    public void Computer_off_counts_but_a_clock_set_back_does_not()
    {
        Do("add", "x.com"); Do("start", minutes: 50);
        clock.Wall += TimeSpan.FromMinutes(20); Restart();
        Assert.Equal(30 * 60, e.View().RemainingSeconds);
        e.Flush(); clock.Wall -= TimeSpan.FromHours(5); Restart();
        Assert.Equal(30 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void Moving_the_clock_forward_does_not_end_a_session()
    {
        Do("add", "x.com"); Do("start", minutes: 50);
        clock.Wall += TimeSpan.FromHours(3); e.Tick();
        Assert.Equal(50 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void Password_guards_weakening_and_recovery_replaces_it()
    {
        Do("add", "x.com");
        var code = Do("password", "secret1").Text!;
        Assert.Equal("password-needed", Do("remove", "x.com").Error);
        Assert.Equal("password-wrong", Do("remove", "x.com", password: "nope").Error);
        Assert.Equal("password-needed", Do("password", "other1").Error);
        Assert.True(Do("add", "reddit.com").Ok);
        Assert.Equal("recovery", Do("password-reset", "newpass", items: ["AAAA"]).Error);
        Assert.True(Do("password-reset", "newpass", items: [code.ToLowerInvariant()]).Ok);
        Assert.Equal("password-wrong", Do("remove", "x.com", password: "secret1").Error);
        Assert.True(Do("remove", "x.com", password: "newpass").Ok);
        Assert.DoesNotContain("Hash", System.Text.Json.JsonSerializer.Serialize(e.View()));
    }

    [Fact]
    public void Wrong_passwords_are_slowed_down()
    {
        Do("add", "x.com"); Do("password", "secret1");
        for (var i = 0; i < 5; i++) Assert.Equal("password-wrong", Do("remove", "x.com", password: "bad").Error);
        Assert.Equal("throttled", Do("remove", "x.com", password: "secret1").Error);
        clock.Go(TimeSpan.FromMinutes(1));
        Assert.True(Do("remove", "x.com", password: "secret1").Ok);
    }

    [Fact] public void Unknown_commands_are_refused() => Assert.Equal("unknown", Do("format-disk").Error);
}
