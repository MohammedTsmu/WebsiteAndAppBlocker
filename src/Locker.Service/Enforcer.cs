using Locker.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Locker.Service;

/// <summary>Once a second: advance the rules, then make Windows match them.</summary>
sealed class Enforcer(Engine engine, IAppHost apps, TimeProvider time, ILogger<Enforcer> log) : BackgroundService
{
    readonly HostsFile hosts = new(Product.HostsPath, Path.Combine(Product.DataFolder, "hosts.original"));
    readonly AppGuard guard = new(apps, time, Environment.GetFolderPath(Environment.SpecialFolder.Windows));

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        string? last = null, lastSites = null;
        var sinceCheck = 0;
        do
        {
            try { Step(); }
            // Whatever goes wrong, a blocker that stops would open everything.
            catch (Exception e) { log.LogError(e, "One round failed"); }
        }
        while (await Wait(timer, stop));
        engine.Flush();

        void Step()
        {
            var wanted = engine.Wanted();
            try
            {
                var domains = wanted.Domains;
                var sites = string.Join('|', wanted.BrowserSites);
                if (sites != lastSites || sinceCheck == 0) { ApplyPolicy(wanted.BrowserSites); lastSites = sites; }
                var key = string.Join('|', domains);
                if (key != last || ++sinceCheck >= 5) // re-check now and then, in case the file was edited
                {
                    TimeZoneInfo.ClearCachedData(); // otherwise a new time zone is never seen
                    hosts.Hold();
                    if (hosts.Apply(domains)) Native.DnsFlushResolverCache();
                    (last, sinceCheck, engine.Problem) = (key, 0, null);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Usually antivirus holding the hosts file. Tell the person instead of failing silently.
                if (engine.Problem is null) log.LogWarning(e, "Could not update the hosts file");
                (engine.Problem, last) = ("hosts", null);
            }
            var (attempts, running) = guard.Sweep(wanted.Apps, wanted.Watched, wanted.VpnApps);
            engine.Tick(attempts, running, guard.Pause(wanted.Paused));
        }
    }

    void ApplyPolicy(IReadOnlyList<string> sites)
    {
        try { BrowserPolicy.Apply(sites); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { log.LogWarning(e, "Could not update the browser policy"); }
    }

    static async Task<bool> Wait(PeriodicTimer timer, CancellationToken stop)
    {
        try { return await timer.WaitForNextTickAsync(stop); }
        catch (OperationCanceledException) { return false; }
    }
}
