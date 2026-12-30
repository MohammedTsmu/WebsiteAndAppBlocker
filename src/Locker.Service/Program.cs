using Locker.Core;
using Locker.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;

// Used by the uninstaller and the repair button in the window.
if (args is ["--cleanup"])
{
    try { BrowserPolicy.Apply([]); new HostsFile(Product.HostsPath).Clear(); Native.DnsFlushResolverCache(); return 0; }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return 1; }
}

// Started by hand it does nothing: only Windows may run the blocker.
if (!WindowsServiceHelpers.IsWindowsService()) return 2;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = Product.ServiceName);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IStateStore>(_ => new FileStore(DataFolder.Prepare()));
builder.Services.AddSingleton<Engine>();
builder.Services.AddSingleton<IAppHost, WindowsApps>();
builder.Services.AddHostedService<Enforcer>();
builder.Services.AddHostedService<PipeServer>();
builder.Build().Run();
return 0;
