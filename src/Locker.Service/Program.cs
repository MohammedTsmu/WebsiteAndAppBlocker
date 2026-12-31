using System.IO.Pipes;
using System.Text.Json;
using Locker.Core;
using Locker.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;

// Used by the uninstaller and the repair button in the window.
if (args is ["--cleanup"])
{
    try { BrowserPolicy.Apply([]); using var hosts = new HostsFile(Product.HostsPath); hosts.Clear(); Native.DnsFlushResolverCache(); return 0; }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return 1; }
}

// The uninstaller asks whether a strict lock is running. Without the service there is nothing to ask, and nothing to hold.
if (args is ["--held"])
{
    try
    {
        using var pipe = new NamedPipeClientStream(".", Product.PipeName, PipeDirection.InOut);
        pipe.Connect(3000);
        pipe.Write("{\"command\":\"state\"}\n"u8);
        using var reader = new StreamReader(pipe);
        return JsonSerializer.Deserialize<Response>(reader.ReadLine() ?? "{}", Json.Options)?.State is { Locked: true, Options.Strict: true } ? 1 : 0;
    }
    catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or JsonException) { return 0; }
}

// Started by hand it does nothing: only Windows may run the blocker.
if (!WindowsServiceHelpers.IsWindowsService()) return 2;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = Product.ServiceName);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IStateStore>(_ => new FileStore(DataFolder.Prepare()));
builder.Services.AddSingleton<IUptime, Uptime>();
builder.Services.AddSingleton<Engine>();
builder.Services.AddSingleton<IAppHost, WindowsApps>();
builder.Services.AddHostedService<Enforcer>();
builder.Services.AddHostedService<PipeServer>();
builder.Build().Run();
return 0;
