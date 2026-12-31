using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Locker.Core;

namespace Locker.App;

interface IBackend
{
    bool IsDemo { get; }
    Task<Response> Send(Request request);
}

/// <summary>Talks to the Windows service. A fresh connection per command keeps recovery simple.</summary>
sealed class ServiceBackend : IBackend
{
    public bool IsDemo => false;

    public async Task<Response> Send(Request request)
    {
        try
        {
            // Ready before connecting: the service hangs up on a program that says nothing for two seconds.
            var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json.Options) + "\n");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using var pipe = new NamedPipeClientStream(".", Product.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(1500, limit.Token);
            await pipe.WriteAsync(line, limit.Token);
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var answer = await reader.ReadLineAsync(limit.Token);
            return answer is null ? new(false, "offline") : JsonSerializer.Deserialize<Response>(answer, Json.Options) ?? new(false, "offline");
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException)
        {
            return new(false, "offline");
        }
    }
}

/// <summary>"--demo": the real rules in memory. Blocks nothing and saves nothing.</summary>
sealed class DemoBackend : IBackend
{
    readonly Engine engine;
    public bool IsDemo => true;

    public DemoBackend(TimeProvider? clock = null, bool empty = false)
    {
        clock ??= TimeProvider.System;
        var store = new MemoryStore();
        if (!empty)
        {
            var state = new LockerState { Week = [.. from d in Enumerable.Range(0, 5) from h in (int[])[8, 9, 10, 16, 17, 18, 20] select d * 24 + h] };
            foreach (var n in (string[])["facebook.com", "youtube.com", "instagram.com", "tiktok.com", "x.com"]) state.Targets.Add(new(n, TargetKind.Site));
            state.Targets.AddRange([new("Discord", TargetKind.App, Limit: 45, Pause: true), new("Steam", TargetKind.App, Limit: 60), new("Telegram", TargetKind.App, false)]);
            int[] minutes = [180, 235, 150, 260, 205, 90, 40], tries = [14, 9, 17, 6, 8, 3, 1];
            int[] hours = [0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 1, 1, 2, 1, 3, 2, 2, 3, 2, 3, 4, 14, 13, 3];
            for (var i = 0; i < 23; i++) state.Days[clock.GetLocalNow().AddDays(i - 29).ToString("yyyy-MM-dd")] = new() { FocusSeconds = 7200, Early = i is 6 or 13 ? 1 : 0 };
            for (var i = 0; i < 7; i++) state.Days[clock.GetLocalNow().AddDays(i - 6).ToString("yyyy-MM-dd")] = new() { FocusSeconds = minutes[i] * 60, Attempts = tries[i], Early = i == 1 ? 1 : 0 };
            var last = state.Days[clock.GetLocalNow().ToString("yyyy-MM-dd")];
            (last.Hours, last.Asked, last.Closed, last.Reasons) = (hours, 9, 5, new() { ["tired"] = 3, ["need"] = 1 });
            state.Plan = Texts.Arabic ? new("فتحت YouTube وأنا أدرس", "أمشي خمس دقائق") : new("I open YouTube while studying", "I walk for five minutes");
            (state.UsedDay, state.Used) = (clock.GetLocalNow().ToString("yyyy-MM-dd"), new() { ["discord"] = 18 * 60, ["steam"] = 60 * 60 });
            store.Save(state);
        }
        engine = new(store, clock);
    }

    /// <summary>As if a paused app had just been opened.</summary>
    public void Ask(string app, bool open = false) => engine.Tick(0, null, [new(app, null, open)]);

    public Task<Response> Send(Request request) { engine.Tick(); return Task.FromResult(engine.Handle(request)); }
}
