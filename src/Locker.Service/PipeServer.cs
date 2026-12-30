using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Locker.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Locker.Service;

/// <summary>One line of JSON in, one line out, for people signed in to this computer only.</summary>
sealed class PipeServer(Engine engine, ILogger<PipeServer> log) : BackgroundService
{
    const int Instances = 8, MaxRequest = 64 * 1024;

    protected override Task ExecuteAsync(CancellationToken stop) =>
        Task.WhenAll(Enumerable.Range(0, Instances).Select(_ => Task.Run(() => Serve(stop), stop)));

    async Task Serve(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NamedPipeServerStreamAcl.Create(Product.PipeName, PipeDirection.InOut, Instances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Rules());
                await pipe.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                if (await ReadLine(pipe, limit.Token) is not { } line) continue;
                var answer = JsonSerializer.SerializeToUtf8Bytes(Answer(line), Json.Options);
                await pipe.WriteAsync(answer, limit.Token);
                await pipe.WriteAsync("\n"u8.ToArray(), limit.Token);
                _ = await pipe.ReadAsync(new byte[1], limit.Token); // wait for the window to finish reading, never for long
            }
            catch (OperationCanceledException) { }
            catch (IOException) { } // the window closed in the middle
            catch (UnauthorizedAccessException e) { log.LogError(e, "Pipe name is taken"); await Task.Delay(5000, stop).ContinueWith(_ => { }, CancellationToken.None); }
        }
    }

    Response Answer(string line)
    {
        try { return JsonSerializer.Deserialize<Request>(line, Json.Options) is { Command: not null } r ? engine.Handle(r) : new(false, "invalid"); }
        catch (JsonException) { return new(false, "invalid"); }
    }

    static async Task<string?> ReadLine(Stream pipe, CancellationToken stop)
    {
        var buffer = new byte[MaxRequest];
        var used = 0;
        while (used < buffer.Length)
        {
            var got = await pipe.ReadAsync(buffer.AsMemory(used), stop);
            if (got == 0) return null;
            var end = Array.IndexOf(buffer, (byte)'\n', used, got);
            if (end >= 0) return Encoding.UTF8.GetString(buffer, 0, end);
            used += got;
        }
        return null;
    }

    static PipeSecurity Rules()
    {
        var rules = new PipeSecurity();
        rules.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        rules.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        rules.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return rules;
    }
}
