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
        Do("add", "x.com"); Do("options", options: new(WaitMinutes: 0));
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
        Assert.Equal("strict", Do("options", options: new(WaitMinutes: 0)).Error);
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

    // ---- 2.1 ----

    void Rounds(int focus = 25, int rest = 5, int rounds = 3) => Do("options", options: new(Focus: focus, Rest: rest, Rounds: rounds));
    bool Shut => e.Wanted().Domains.Count > 0;
    void Use(string app, TimeSpan by, int id = 7) { for (var left = by; left > TimeSpan.Zero; left -= TimeSpan.FromSeconds(1)) { clock.Go(TimeSpan.FromSeconds(1)); e.Tick(0, [(app, id)]); } }

    [Fact]
    public void Rounds_lock_rest_and_end_after_the_last_focus()
    {
        Do("add", "x.com"); Rounds();
        Assert.True(Do("start", flag: true).Ok);
        Assert.Equal((1, 3, 85 * 60), (e.View().Round, e.View().Rounds, e.View().TotalSeconds));
        Run(TimeSpan.FromMinutes(25));
        Assert.True(e.View() is { Locked: true, Resting: true, RemainingSeconds: 300, TotalSeconds: 3600 });
        Assert.False(Shut);
        Run(TimeSpan.FromMinutes(5));
        Assert.True(Shut); Assert.Equal(2, e.View().Round);
        Run(TimeSpan.FromMinutes(54));
        Assert.True(Shut); Assert.Equal(3, e.View().Round);
        Run(TimeSpan.FromMinutes(1));
        Assert.False(e.View().Locked);
        Assert.Equal(75, e.View().Days.Single().FocusMinutes);
    }

    [Fact]
    public void Rounds_survive_a_restart_in_the_right_part()
    {
        Do("add", "x.com"); Rounds(); Do("start", flag: true); e.Flush();
        clock.Wall += TimeSpan.FromMinutes(27); Restart();
        Assert.True(e.View() is { Resting: true, RemainingSeconds: 180 });
        e.Flush(); clock.Wall += TimeSpan.FromMinutes(4); Restart();
        Assert.True(Shut); Assert.Equal(24 * 60, e.View().RemainingSeconds);
        e.Flush(); clock.Wall += TimeSpan.FromHours(3); Restart();
        Assert.False(e.View().Locked);
    }

    [Fact]
    public void A_scheduled_hour_outranks_the_rest()
    {
        Do("add", "x.com"); Do("week", hours: [10]); Rounds(); Do("start", flag: true); // 09:30, rest would be 09:55 to 10:00, then 10:25 to 10:30
        Run(TimeSpan.FromMinutes(26)); Assert.False(Shut);
        Run(TimeSpan.FromMinutes(30)); // 10:26, resting but scheduled
        Assert.True(Shut); Assert.False(e.View().Resting);
        Assert.Equal(34 * 60, e.View().RemainingSeconds);
        Run(TimeSpan.FromMinutes(33)); Assert.True(Shut);
    }

    [Fact]
    public void Single_break_is_only_for_single_locks_and_holds_the_time()
    {
        Do("add", "x.com"); Rounds(); Do("start", flag: true);
        Assert.False(e.View().BreakAvailable);
        Assert.Equal("break-rounds", Do("break").Error);
        Assert.Equal("locked", Do("start", minutes: 90).Error);
        Do("unlock-ask"); Run(TimeSpan.FromMinutes(10)); Do("unlock-finish", Yes);
        Do("start", minutes: 50); Run(TimeSpan.FromMinutes(10)); Do("break"); Run(TimeSpan.FromMinutes(5));
        Assert.True(Shut); Assert.Equal(40 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void Break_can_be_turned_off_or_ended_early()
    {
        Do("add", "x.com"); Do("options", options: new(BreakMinutes: 0, Tomorrow: false)); Do("start", minutes: 50);
        Assert.Equal("break-off", Do("break").Error);
        Do("unlock-ask"); Run(TimeSpan.FromMinutes(10)); Do("unlock-finish", Yes);
        Do("options", options: new(BreakMinutes: 10)); Do("start", minutes: 50); Do("break");
        Assert.False(Shut); Assert.True(Do("resume").Ok); Assert.True(Shut);
    }

    [Fact]
    public void Resume_ends_the_rest_early()
    {
        Do("add", "x.com"); Rounds(); Do("start", flag: true);
        Assert.False(Do("resume").Ok);
        Run(TimeSpan.FromMinutes(26)); Do("resume");
        Assert.True(Shut); Assert.Equal((2, 25 * 60), (e.View().Round, e.View().RemainingSeconds));
    }

    [Fact]
    public void Changing_the_rounds_does_not_touch_a_running_lock()
    {
        Do("add", "x.com"); Rounds(); Do("start", flag: true); Rounds(60, 30, 8);
        Run(TimeSpan.FromMinutes(25));
        Assert.Equal((300, 3), (e.View().RemainingSeconds, e.View().Rounds));
    }

    [Fact]
    public void After_the_last_round_a_scheduled_lock_offers_its_break()
    {
        Do("add", "x.com"); Do("week", hours: [9, 10, 11]); Rounds(10, 3, 2); Do("start", flag: true);
        Run(TimeSpan.FromMinutes(24));
        Assert.True(e.View() is { Locked: true, Rounds: 0, BreakAvailable: true });
    }

    [Fact]
    public void Daily_limit_closes_the_app_until_midnight_even_without_a_lock()
    {
        Do("add", "Steam.exe"); Do("enable", "Steam", false);
        Assert.True(Do("limit", "Steam", minutes: 15).Ok);
        Assert.Equal(["Steam"], e.Wanted().Watched);
        Use("steam", TimeSpan.FromMinutes(14)); Assert.Empty(e.Wanted().Apps);
        Use("steam", TimeSpan.FromMinutes(1));
        Assert.Equal(["Steam"], e.Wanted().Apps); Assert.Empty(e.Wanted().Watched);
        Assert.Equal(900, e.View().Used!["Steam"]);
        e.Flush(); Restart(); Assert.Equal(["Steam"], e.Wanted().Apps);
        clock.Go(TimeSpan.FromHours(15)); e.Tick();
        Assert.Empty(e.Wanted().Apps);
    }

    [Fact]
    public void A_used_up_limit_holds_in_rests_and_cannot_be_dodged_in_strict_mode()
    {
        Do("add", "x.com"); Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 15); Use("Steam", TimeSpan.FromMinutes(15));
        Assert.Equal("limit-spent", Do("limit", "Steam", minutes: 60).Error);
        Assert.Equal("limit-spent", Do("remove", "Steam").Error);
        Assert.Equal("later", Do("options", options: new(Strict: false)).Text); Assert.True(e.View().Options.Strict);
        Rounds(); Do("start", flag: true); Run(TimeSpan.FromMinutes(26));
        Assert.True(e.View().Resting); Assert.Equal(["Steam"], e.Wanted().Apps);
    }

    [Fact]
    public void Limit_counts_only_the_app_in_front_while_the_window_reports_it()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 60);
        for (var i = 0; i < 60; i++) { e.Handle(new("state", Front: 99)); Use("Steam", TimeSpan.FromSeconds(1)); }
        Assert.Equal(0, e.View().Used!["Steam"]);
        for (var i = 0; i < 60; i++) { e.Handle(new("state", Front: 7)); Use("Steam", TimeSpan.FromSeconds(1)); }
        Assert.Equal(60, e.View().Used!["Steam"]);
        Use("Steam", TimeSpan.FromSeconds(60)); // the window was closed: open time counts
        Assert.InRange(e.View().Used!["Steam"], 110, 120);
    }

    [Fact]
    public void Limits_can_be_tightened_but_not_loosened_in_a_strict_lock()
    {
        Do("add", "x.com"); Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 60); Do("start", minutes: 50);
        Assert.True(Do("limit", "Steam", minutes: 30).Ok);
        Assert.Equal("strict", Do("limit", "Steam", minutes: 45).Error);
        Assert.Equal("strict", Do("limit", "Steam", minutes: 0).Error);
        Assert.Equal("invalid", Do("limit", "x.com", minutes: 30).Error);
    }

    [Fact]
    public void Strict_lock_lets_settings_be_tightened_only()
    {
        Do("add", "x.com"); Do("options", options: new(Browser: true, CloseVpn: true)); Do("start", minutes: 50);
        var now = e.View().Options;
        foreach (var weaker in new[] { now with { Strict = false }, now with { WaitMinutes = 5 }, now with { BreakMinutes = 10 }, now with { Browser = false }, now with { CloseVpn = false } })
            Assert.Equal("strict", Do("options", options: weaker).Error);
        Assert.True(Do("options", options: now with { WaitMinutes = 30, BreakMinutes = 1, SoonMinutes = 0, WarnVpn = false }).Ok);
    }

    [Fact]
    public void Settings_are_kept_inside_their_limits()
    {
        Do("options", options: new(Focus: 9999, Rest: -5, Rounds: 100, WaitMinutes: 400, BreakMinutes: 99, SoonMinutes: 60));
        Assert.True(e.View().Options is { Focus: 120, Rest: 3, Rounds: 8, WaitMinutes: 30, BreakMinutes: 10, SoonMinutes: 15 });
    }

    [Fact]
    public void Browser_rules_last_the_whole_lock_and_vpn_programs_close_only_while_shut()
    {
        Do("add", "facebook.com"); Do("add", "Steam.exe"); Rounds();
        Do("options", options: e.View().Options with { Browser = true, CloseVpn = true });
        Assert.Empty(e.Wanted().BrowserSites); Assert.Empty(e.Wanted().VpnApps);
        Do("start", flag: true);
        Assert.Contains("facebook.com", e.Wanted().BrowserSites); Assert.DoesNotContain("web.facebook.com", e.Wanted().BrowserSites);
        Assert.NotEmpty(e.Wanted().VpnApps);
        Run(TimeSpan.FromMinutes(26));
        Assert.NotEmpty(e.Wanted().BrowserSites); Assert.Empty(e.Wanted().VpnApps);
    }

    [Fact]
    public void Closing_vpn_programs_by_hand_lasts_one_lock()
    {
        Do("add", "x.com"); Assert.False(Do("vpn-off").Ok);
        Do("start", minutes: 10); Do("vpn-off"); Assert.NotEmpty(e.Wanted().VpnApps);
        Run(TimeSpan.FromMinutes(10)); Do("start", minutes: 10);
        Assert.Empty(e.Wanted().VpnApps);
    }

    [Fact]
    public void State_saved_by_2_0_still_loads()
    {
        var old = """{"version":2,"targets":[{"name":"x.com","kind":"Site","enabled":true}],"week":[9],"options":{"strict":true,"wait":false,"notify":false},"sessionSeconds":600}""";
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "state.json"), old);
        e = new(new FileStore(folder), clock);
        Assert.True(e.View() is { Locked: true, Options: { Strict: true, WaitMinutes: 0, SoonMinutes: 0, Wait: null, Focus: 50 } });
        Directory.Delete(folder, true);
    }

    [Fact] public void Unknown_commands_are_refused() => Assert.Equal("unknown", Do("format-disk").Error);

    // ---- 2.1.1 ----

    void Serve() => e = new(store, clock, clock); // the way the service runs: it knows how long Windows has been running
    int Limit(string app = "Steam") => e.View().Targets.Single(t => t.Name == app).Limit;
    void NextDay() { clock.Go(TimeSpan.FromHours(24)); e.Tick(); }

    [Fact]
    public void Raising_or_removing_a_limit_starts_tomorrow()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 30); clock.Go(TimeSpan.FromMinutes(11)); e.Tick();
        Assert.Equal("later", Do("limit", "Steam", minutes: 60).Text);
        Assert.Equal(30, Limit());
        NextDay();
        Assert.Equal(60, Limit()); Assert.Empty(e.View().Later!);
        Assert.Equal("later", Do("remove", "Steam").Text); Assert.Single(e.View().Targets);
        NextDay(); Assert.Empty(e.View().Targets);
    }

    [Fact]
    public void A_change_for_tomorrow_can_be_cancelled_or_replaced_by_a_tighter_one()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 30); clock.Go(TimeSpan.FromMinutes(11));
        Do("limit", "Steam", minutes: 60); Assert.True(Do("later-cancel", "steam").Ok); Assert.Empty(e.View().Later!);
        Do("remove", "Steam"); Do("limit", "Steam", minutes: 60); Assert.Equal("limit", Assert.Single(e.View().Later!).Kind); // the last word counts
        Assert.Null(Do("limit", "Steam", minutes: 15).Text);
        NextDay(); Assert.Equal(15, Limit());
        Assert.Equal("missing", Do("later-cancel", "Steam").Error);
    }

    [Fact]
    public void A_slip_can_be_undone_at_once_but_not_beyond_what_it_was()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 60);
        Assert.Null(Do("limit", "Steam", minutes: 90).Text); // just set up
        clock.Go(TimeSpan.FromMinutes(11));
        Do("limit", "Steam", minutes: 45);
        Assert.Equal("later", Do("limit", "Steam", minutes: 120).Text);
        Assert.Null(Do("limit", "Steam", minutes: 90).Text); Assert.Equal(90, Limit()); Assert.Empty(e.View().Later!);
    }

    [Fact]
    public void Strict_mode_cannot_be_turned_off_to_raise_a_limit_today()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 30); clock.Go(TimeSpan.FromMinutes(11));
        Assert.Equal("later", Do("options", options: new(Strict: false, Focus: 40)).Text);
        Assert.True(e.View().Options is { Strict: true, Focus: 40 });
        Do("options", options: e.View().Later!.Single().Options! with { Focus = 60 });
        Assert.Equal("later", Do("limit", "Steam", minutes: 60).Text);
        NextDay();
        Assert.True(e.View().Options is { Strict: false, Focus: 60 }); Assert.Equal(60, Limit());
    }

    [Fact]
    public void Moving_the_date_neither_empties_the_counter_nor_brings_tomorrow()
    {
        Serve(); Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 15); Use("Steam", TimeSpan.FromMinutes(15));
        clock.Wall += TimeSpan.FromDays(1); Use("Steam", TimeSpan.FromSeconds(5));
        Assert.Equal(["Steam"], e.Wanted().Apps);
        clock.Wall -= TimeSpan.FromDays(1); Use("Steam", TimeSpan.FromSeconds(5));
        Assert.InRange(e.View().Used!["Steam"], 900, 920);
        clock.Wall += TimeSpan.FromDays(1); e.Tick(); e.Flush(); Serve();
        Assert.Equal(["Steam"], e.Wanted().Apps);
        NextDay(); Assert.Empty(e.Wanted().Apps); // the real tomorrow does come
    }

    [Fact]
    public void Restarting_the_service_after_moving_the_clock_does_not_end_a_lock()
    {
        Serve(); Do("add", "x.com"); Do("start", minutes: 50); e.Flush();
        clock.Go(TimeSpan.FromMinutes(1)); clock.Wall += TimeSpan.FromHours(5); Serve();
        Assert.Equal(49 * 60, e.View().RemainingSeconds);
    }

    [Theory]
    [InlineData(5, 0)] // moved forward and left there
    [InlineData(5, -5)] // moved forward, put right while off
    [InlineData(-5, 0)]
    [InlineData(-5, 5)] // moved back, put right while off
    public void After_a_real_restart_only_the_time_that_passed_counts(int moved, int back)
    {
        Serve(); Do("add", "x.com"); Do("start", minutes: 50);
        clock.Wall += TimeSpan.FromHours(moved); e.Tick(); e.Flush();
        clock.Go(TimeSpan.FromMinutes(20)); clock.Wall += TimeSpan.FromHours(back); clock.Boot = "second"; Serve();
        Assert.Equal(30 * 60, e.View().RemainingSeconds);
    }

    [Fact]
    public void A_right_clock_is_accepted_when_nothing_depends_on_it()
    {
        Serve(); Do("add", "x.com"); clock.Wall = new(2027, 1, 9, 23, 30, 0, TimeSpan.Zero);
        Do("week", hours: [6 * 24 + 23]);
        Assert.True(e.View().Locked);
    }

    [Fact]
    public void A_new_time_zone_counts_from_the_next_day()
    {
        Serve(); Do("add", "x.com"); Do("week", hours: [9, 24 + 9]); Assert.True(e.View().Locked);
        clock.Zone = TimeZoneInfo.CreateCustomTimeZone("far", TimeSpan.FromHours(13), "far", "far");
        e.Tick(); Assert.True(e.View().Locked);
        Serve(); Assert.True(e.View().Locked); // nor does a restart help
        clock.Go(TimeSpan.FromHours(2)); e.Tick(); Assert.False(e.View().Locked); // 11:30 by the old zone
        clock.Go(TimeSpan.FromHours(9)); e.Tick(); // 20:30 by the old one, Monday 09:30 by the new one
        Assert.False(e.View().Locked);
        clock.Go(TimeSpan.FromHours(4)); e.Tick(); // the old day ended
        Assert.Equal(new DateTime(2027, 1, 10, 9, 0, 0), e.View().NextStart);
    }

    [Fact]
    public void Only_our_window_is_believed_about_the_app_in_front()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 60);
        for (var i = 0; i < 20; i++) { e.Handle(new("state", Front: 99), new(Window: false, Admin: true)); Use("Steam", TimeSpan.FromSeconds(1)); }
        Assert.Equal(20, e.View().Used!["Steam"]);
    }

    [Fact]
    public void The_first_password_needs_an_administrator()
    {
        Assert.Equal("admin-needed", e.Handle(new("password", "stolen-1"), new(true, false)).Error);
        Assert.True(e.Handle(new("password", "mine-1"), new(true, true)).Ok);
        Assert.Equal("password-needed", e.Handle(new("password", "stolen-1"), new(true, false)).Error);
    }

    [Fact]
    public void A_full_disk_does_not_end_a_lock()
    {
        var full = new FullDisk(); e = new(full, clock); Do("add", "x.com");
        full.Full = true; Assert.True(Do("start", minutes: 50).Ok);
        Run(TimeSpan.FromSeconds(20)); Assert.True(Shut); Assert.Equal("save", e.View().Problem);
        full.Full = false; Run(TimeSpan.FromSeconds(16)); Assert.Null(e.View().Problem);
    }
    sealed class FullDisk : IStateStore
    {
        public bool Full;
        public LockerState Load() => new();
        public void Save(LockerState s) { if (Full) throw new IOException(); }
    }

    [Fact]
    public void Sites_are_blocked_in_the_browser_when_the_hosts_file_cannot_be_written()
    {
        Do("add", "x.com"); e.Problem = "hosts"; Assert.Empty(e.Wanted().BrowserSites);
        Do("start", minutes: 10); Assert.NotEmpty(e.Wanted().BrowserSites);
        e.Problem = null; Assert.NotEmpty(e.Wanted().BrowserSites); // until this lock ends
        Run(TimeSpan.FromMinutes(10)); Do("start", minutes: 10); Assert.Empty(e.Wanted().BrowserSites);
    }

    // ---- 2.2 ----

    void Later() { clock.Go(TimeSpan.FromMinutes(11)); e.Tick(); } // the ten minutes for undoing a slip are over
    void Seen() => e.Handle(new("state"), new(Window: true, Admin: false));
    string[] Paused => [.. e.Wanted().Paused.Select(p => p.Name)];
    void Ask(string app = "Discord", bool open = false) { Seen(); e.Tick(0, null, [new(app, $@"C:\Apps\{app}.exe", open)]); }
    Response Open(string reason = "bored") => Do("pause-open", "Discord", items: [reason]);

    [Fact]
    public void A_pause_asks_counts_to_ten_and_opens_for_ten_minutes()
    {
        Do("add", "Discord.exe"); Assert.True(Do("pause", "Discord", true).Ok); Seen();
        Assert.Equal(["Discord"], Paused);
        Ask(); Assert.Equal(("Discord", 10), (e.View().Ask!.Name, e.View().Ask!.Seconds));
        Assert.Equal("waiting", Open().Error);
        Run(TimeSpan.FromSeconds(5)); Ask(); // opening it again does not start over
        Run(TimeSpan.FromSeconds(5)); Seen();
        Assert.Equal("reason", Open("").Error); Assert.Equal("reason", Open("other").Error);
        Assert.True(Open().Ok); Assert.Null(e.View().Ask); Assert.Empty(Paused);
        Assert.Equal(600, e.View().Passes!["discord"]);
        Run(TimeSpan.FromMinutes(5)); e.Flush(); Restart(); Seen(); Assert.Empty(Paused); // survives a restart
        Run(TimeSpan.FromMinutes(5)); Seen();
        Assert.True(e.Wanted().Paused.Single().Expired);
        Assert.True(e.View().Review is { Asked: 1, Closed: 0, Reason: "bored" });
        Assert.Equal(1, e.View().Days.Single().Attempts);
    }

    [Fact]
    public void Closing_it_is_counted_and_an_unanswered_question_goes_away()
    {
        Do("add", "Discord.exe"); Do("pause", "Discord", true);
        Ask(); Assert.True(Do("pause-close").Ok); Assert.Null(e.View().Ask);
        Ask(); Run(TimeSpan.FromMinutes(2)); Assert.Null(e.View().Ask); Assert.Equal("invalid", Open().Error);
        Assert.True(e.View().Review is { Asked: 2, Closed: 1 });
    }

    [Fact]
    public void A_lock_and_a_used_up_limit_outrank_the_pause()
    {
        Do("add", "Discord.exe"); Do("pause", "Discord", true); Do("limit", "Discord", minutes: 15); Ask();
        Do("start", minutes: 10); Seen();
        Assert.Empty(Paused); Assert.Null(e.View().Ask); Assert.Equal(["Discord"], e.Wanted().Apps);
        Assert.Equal("invalid", Open().Error);
        Run(TimeSpan.FromMinutes(10)); Seen(); Assert.Equal(["Discord"], Paused);
        Use("Discord", TimeSpan.FromMinutes(15)); Seen();
        Assert.Empty(Paused); Assert.Equal(["Discord"], e.Wanted().Apps);
    }

    [Fact]
    public void Time_after_a_pause_counts_toward_the_limit()
    {
        Do("add", "Discord.exe"); Do("pause", "Discord", true); Do("limit", "Discord", minutes: 15);
        Ask(); Run(TimeSpan.FromSeconds(10)); Open(); Use("Discord", TimeSpan.FromMinutes(3));
        Assert.Equal(180, e.View().Used!["Discord"]);
    }

    [Fact]
    public void Without_the_window_nothing_is_paused()
    {
        Do("add", "Discord.exe"); Do("pause", "Discord", true); Seen(); Assert.NotEmpty(Paused);
        clock.Go(TimeSpan.FromSeconds(6)); Assert.Empty(Paused);
        e.Handle(new("state"), new(Window: false, Admin: true)); Assert.Empty(Paused);
        Assert.Equal("invalid", Do("pause", "x.com", true).Error is "missing" ? "invalid" : "");
        Do("add", "x.com"); Assert.Equal("invalid", Do("pause", "x.com", true).Error);
    }

    [Fact]
    public void A_plan_is_kept_shown_and_can_be_cleared()
    {
        Assert.Equal("plan", Do("plan", items: ["I open YouTube", " "]).Error);
        Assert.Equal("invalid", Do("plan").Error);
        Assert.True(Do("plan", items: ["I open\n YouTube", "I walk"]).Ok);
        e.Flush(); Restart(); Assert.Equal(new IfThen("I open YouTube", "I walk"), e.View().Plan);
        Do("plan", items: [new string('a', 500), "b"]); Assert.Equal(80, e.View().Plan!.If.Length);
        Do("plan", items: ["", ""]); Assert.Null(e.View().Plan);
    }

    [Fact]
    public void Everything_that_loosens_starts_tomorrow_and_tightening_now()
    {
        Do("add", "x.com"); Do("add", "Discord.exe"); Do("pause", "Discord", true); Do("week", hours: [40, 41]); Later();
        Assert.Equal("later", Do("enable", "x.com", false).Text);
        Assert.Equal("later", Do("pause", "Discord", false).Text);
        Assert.Equal("later", Do("week", hours: [41, 50]).Text);
        Assert.Equal("later", Do("options", options: new(WaitMinutes: 0, BreakMinutes: 0)).Text);
        var v = e.View();
        Assert.True(v.Targets.All(t => t.Enabled) && v.Targets.Single(t => t.Name == "Discord").Pause);
        Assert.Equal([40, 41, 50], v.Week); // added now, taken away tomorrow
        Assert.Equal((10, 0), (v.Options.WaitMinutes, v.Options.BreakMinutes));
        NextDay(); v = e.View();
        Assert.False(v.Targets.Single(t => t.Name == "x.com").Enabled); Assert.False(v.Targets.Single(t => t.Name == "Discord").Pause);
        Assert.Equal([41, 50], v.Week); Assert.Equal(0, v.Options.WaitMinutes); Assert.Empty(v.Later!);
    }

    [Fact]
    public void The_rule_itself_can_only_be_turned_off_from_tomorrow()
    {
        Do("add", "x.com"); Later();
        Assert.Equal("later", Do("options", options: new(Tomorrow: false)).Text);
        Assert.Equal("later", Do("remove", "x.com").Text);
        NextDay(); Assert.False(e.View().Options.Tomorrow); Assert.Empty(e.View().Targets);
        Do("add", "y.com"); Later(); Assert.Null(Do("remove", "y.com").Text); Assert.Empty(e.View().Targets);
    }

    [Fact]
    public void Setting_up_is_free_and_so_is_what_protects_nothing()
    {
        Assert.Null(Do("options", options: new(WaitMinutes: 0)).Text);
        Do("add", items: ["x.com", "y.com"]); Assert.Null(Do("remove", "y.com").Text); Assert.Single(e.View().Targets);
        Do("enable", "x.com", false); Later();
        Assert.Null(Do("remove", "x.com").Text); Assert.Empty(e.View().Targets);
    }

    [Fact]
    public void Several_changes_can_wait_and_removing_replaces_them()
    {
        Do("add", "Discord.exe"); Do("limit", "Discord", minutes: 30); Later();
        Do("limit", "Discord", minutes: 60); Do("enable", "Discord", false); Assert.Equal(2, e.View().Later!.Count);
        Assert.Null(Do("enable", "Discord", true).Text); Assert.Equal("limit", e.View().Later!.Single().Kind);
        Do("remove", "Discord"); Assert.Equal("remove", e.View().Later!.Single().Kind);
        Do("later-cancel", "Discord"); NextDay(); Assert.Equal(30, Limit("Discord"));
        Do("week", hours: [40]); Later(); Do("week", hours: []); Do("later-cancel", "week"); NextDay(); Assert.Equal([40], e.View().Week);
    }

    [Fact]
    public void Without_the_rule_the_running_block_is_still_held()
    {
        Do("add", "x.com"); Do("options", options: new(Tomorrow: false)); Do("week", hours: [9, 10, 60]);
        Assert.Equal("strict", Do("week", hours: [60]).Error); Assert.True(Do("week", hours: [9, 10]).Ok);
    }

    [Fact]
    public void A_scheduled_block_added_by_mistake_is_held_until_it_ends()
    {
        Do("add", "x.com"); Later(); Do("week", hours: [9, 10]); Assert.True(e.View().Locked);
        Do("week", hours: []); Assert.True(e.View().Locked); Assert.Equal([9, 10], e.View().Week);
    }

    [Fact]
    public void The_review_counts_days_and_never_starts_over()
    {
        Do("add", "x.com"); Do("options", options: new(WaitMinutes: 0));
        for (var d = 0; d < 33; d++)
        {
            Do("start", minutes: 10); Run(TimeSpan.FromMinutes(2));
            if (d is 10 or 32) { Do("unlock-ask"); Assert.True(Do("unlock-finish", Yes).Ok); }
            Run(TimeSpan.FromMinutes(8)); if (d < 32) NextDay();
        }
        var kept = e.View().Review!.Kept;
        Assert.Equal((30, 28, false), (kept.Length, kept.Count(k => k), kept[^1]));
    }

    [Fact]
    public void One_suggestion_a_week_for_the_two_busiest_hours()
    {
        Do("add", "Steam.exe"); Do("limit", "Steam", minutes: 1); Use("Steam", TimeSpan.FromMinutes(1));
        clock.Go(TimeSpan.FromHours(11.75)); // 21:16
        for (var i = 0; i < 4; i++) e.Tick(1); Assert.Null(e.View().Review!.SuggestHour);
        clock.Go(TimeSpan.FromHours(1)); e.Tick(1);
        Assert.Equal(21, e.View().Review!.SuggestHour);
        Assert.True(Do("suggest", flag: true).Ok);
        Assert.Equal(14, e.View().Week.Length); Assert.Contains(21, e.View().Week); Assert.Contains(6 * 24 + 22, e.View().Week);
        Assert.False(e.View().Locked); // not in the middle of the evening it was accepted in
        Assert.Null(e.View().Review!.SuggestHour); Assert.Equal("invalid", Do("suggest", flag: true).Error);
        NextDay(); Assert.True(e.View().Locked);
    }

    [Fact]
    public void Keeping_things_as_they_are_is_asked_again_after_a_week()
    {
        Do("add", "x.com"); e.Tick(9); Do("suggest", flag: false); Assert.Empty(e.View().Week);
        for (var d = 0; d < 6; d++) { NextDay(); e.Tick(9); Assert.Null(e.View().Review!.SuggestHour); }
        NextDay(); Assert.NotNull(e.View().Review!.SuggestHour);
    }

    [Fact]
    public void State_saved_by_2_1_keeps_its_lists_and_gets_the_new_rule()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "state.json"), """{"version":2,"targets":[{"name":"Steam","kind":"App","enabled":true,"limit":30}],"week":[40],"options":{"strict":true,"focus":60},"days":{"2027-01-02":{"focusSeconds":600,"attempts":3}}}""");
        e = new(new FileStore(folder), clock);
        Assert.True(e.View() is { Options: { Tomorrow: true, Focus: 60 }, Review.Kept: [true], Plan: null }); Assert.Equal(30, Limit());
        Directory.Delete(folder, true);
    }
}
