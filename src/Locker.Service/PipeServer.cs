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
    static readonly string OurWindow = Path.Combine(AppContext.BaseDirectory, "Locker.App.exe");
    const int Instances = 8, PerProgram = 2, MaxRequest = 64 * 1024;
    readonly uint[] busy = new uint[Instances]; // the program each connection belongs to

    protected override Task ExecuteAsync(CancellationToken stop) =>
        Task.WhenAll(Enumerable.Range(0, Instances).Select(i => Task.Run(() => Serve(i, stop), stop)));

    async Task Serve(int at, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NamedPipeServerStreamAcl.Create(Product.PipeName, PipeDirection.InOut, Instances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Rules());
                await pipe.WaitForConnectionAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                // One program may not take every connection and leave the window without an answer.
                if (Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) && !Room(at, id)) continue;
                limit.CancelAfter(TimeSpan.FromSeconds(2));
                if (await ReadLine(pipe, limit.Token) is not { } line) continue;
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                var answer = JsonSerializer.SerializeToUtf8Bytes(Answer(line, Who(pipe)), Json.Options);
                await pipe.WriteAsync(answer, limit.Token);
                await pipe.WriteAsync("\n"u8.ToArray(), limit.Token);
                _ = await pipe.ReadAsync(new byte[1], limit.Token); // wait for the window to finish reading, never for long
            }
            catch (OperationCanceledException) { }
            catch (IOException) { } // the window closed in the middle
            catch (UnauthorizedAccessException e) { log.LogError(e, "Pipe name is taken"); await Task.Delay(5000, stop).ContinueWith(_ => { }, CancellationToken.None); }
            finally { lock (busy) busy[at] = 0; }
        }
    }

    bool Room(int at, uint id)
    {
        lock (busy)
        {
            if (busy.Count(b => b == id) >= PerProgram) return false;
            busy[at] = id;
            return true;
        }
    }

    static Caller Who(NamedPipeServerStream pipe)
    {
        var window = Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id)
            && string.Equals(Native.PathOf((int)id), OurWindow, StringComparison.OrdinalIgnoreCase);
        var admin = false;
        try
        {
            Apart(() => pipe.RunAsClient(() =>
            {
                using var person = WindowsIdentity.GetCurrent();
                // Also true for an administrator whose program runs without those rights, as programs usually do.
                admin = person.Claims.Any(c => c.Value == "S-1-5-32-544");
            }));
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return new(window, admin);
    }

    /// <summary>Runs on a thread of its own. Otherwise the identity of the caller stays with the code after the next await,
    /// and the service can neither save nor open its pipe again.</summary>
    static void Apart(Action act)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { act(); } catch (Exception e) { failure = e; } }) { IsBackground = true };
        thread.UnsafeStart(); // without the execution context
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    Response Answer(string line, Caller who)
    {
        try { return JsonSerializer.Deserialize<Request>(line, Json.Options) is { Command: not null } r ? engine.Handle(r, who) : new(false, "invalid"); }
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
