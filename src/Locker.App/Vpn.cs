using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Locker.Core;
using Microsoft.Win32;

namespace Locker.App;

/// <summary>Looks for the usual ways around the hosts file. A VPN extension inside a browser cannot be seen from here.</summary>
static class Vpn
{
    static readonly string[] Adapters = ["wireguard", "wintun", "tap-windows", "tap adapter", "openvpn", "vpn", "tunnelbear", "warp"];

    public static bool Found() => Proxy() || Adapter() || Program();

    static bool Proxy()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        return key?.GetValue("ProxyEnable") is 1 || key?.GetValue("AutoConfigURL") is string { Length: > 0 };
    }

    static bool Adapter()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up
                && (n.NetworkInterfaceType == NetworkInterfaceType.Ppp || Adapters.Any(a => n.Description.Contains(a, StringComparison.OrdinalIgnoreCase) || n.Name.Contains(a, StringComparison.OrdinalIgnoreCase))));
        }
        catch (NetworkInformationException) { return false; }
    }

    static bool Program()
    {
        var known = Catalog.VpnApps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var session = Process.GetCurrentProcess().SessionId;
        var found = false;
        foreach (var p in Process.GetProcesses()) using (p) found |= p.SessionId == session && known.Contains(p.ProcessName);
        return found;
    }
}

/// <summary>Closes Chrome and Edge the way Windows does before a restart, so every tab comes back, then opens them again.</summary>
static class Browsers
{
    /// <summary>The number reopened, or -1 when one refused to close.</summary>
    /// <remarks>Only the process that owns the windows is asked: its helpers have none, and Windows refuses the whole request because of them.</remarks>
    public static int Reopen()
    {
        var (opened, refused) = (0, false);
        foreach (var name in (string[])["chrome", "msedge"])
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                    try
                    {
                        if (p.MainWindowHandle == 0 || p.MainModule?.FileName is not { } path) continue;
                        if (!Close(p)) { refused = true; continue; }
                        Process.Start(new ProcessStartInfo(path, "--restore-last-session --no-first-run") { UseShellExecute = false })?.Dispose();
                        opened++;
                    }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } // another person's, or just closed
        return refused ? -1 : opened;
    }

    static bool Close(Process p)
    {
        if (RmStartSession(out var session, 0, Guid.NewGuid().ToString("N")) != 0) return false;
        try
        {
            var started = p.StartTime.ToFileTimeUtc();
            Unique[] one = [new() { Id = (uint)p.Id, Low = (uint)started, High = (uint)(started >> 32) }];
            return RmRegisterResources(session, 0, null, 1, one, 0, null) == 0 && RmShutdown(session, 0, 0) == 0 && p.WaitForExit(5000);
        }
        finally { _ = RmEndSession(session); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Unique { public uint Id, Low, High; }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, string key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint session, uint files, string[]? names, uint apps, Unique[] ids, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll")] static extern int RmShutdown(uint session, uint flags, nint progress);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);
}
