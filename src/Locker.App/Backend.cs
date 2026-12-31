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
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using var pipe = new NamedPipeClientStream(".", Product.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(1500, limit.Token);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json.Options) + "\n"), limit.Token);
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            var line = await reader.ReadLineAsync(limit.Token);
            return line is null ? new(false, "offline") : JsonSerializer.Deserialize<Response>(line, Json.Options) ?? new(false, "offline");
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
            state.Targets.AddRange([new("Discord", TargetKind.App, Limit: 45), new("Steam", TargetKind.App, Limit: 60), new("Telegram", TargetKind.App, false)]);
            int[] minutes = [180, 235, 150, 260, 205, 90, 40], tries = [14, 9, 17, 6, 8, 3, 1];
            for (var i = 0; i < 7; i++) state.Days[clock.GetLocalNow().AddDays(i - 6).ToString("yyyy-MM-dd")] = new() { FocusSeconds = minutes[i] * 60, Attempts = tries[i] };
            (state.UsedDay, state.Used) = (clock.GetLocalNow().ToString("yyyy-MM-dd"), new() { ["discord"] = 18 * 60, ["steam"] = 60 * 60 });
            store.Save(state);
        }
        engine = new(store, clock);
    }

    public Task<Response> Send(Request request) { engine.Tick(); return Task.FromResult(engine.Handle(request)); }
}
