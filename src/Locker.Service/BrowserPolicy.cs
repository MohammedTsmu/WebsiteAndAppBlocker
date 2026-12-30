using Locker.Core;
using Microsoft.Win32;

namespace Locker.Service;

/// <summary>Blocks sites inside Chrome and Edge by address, so a proxy or VPN extension does not get around the hosts file.</summary>
static class BrowserPolicy
{
    static readonly string[] Browsers = [@"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge"];

    public static void Apply(IReadOnlyCollection<string> sites)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        foreach (var browser in Browsers)
        {
            var path = browser + @"\URLBlocklist";
            using (var list = sites.Count > 0 ? root.CreateSubKey(path) : root.OpenSubKey(path, writable: true))
            {
                if (list is null) continue;
                var now = list.GetValueNames().ToDictionary(n => n, n => list.GetValue(n)?.ToString() ?? "");
                var (delete, write) = PolicyList.Plan(now, sites);
                foreach (var n in delete) list.DeleteValue(n, throwOnMissingValue: false);
                foreach (var (n, site) in write) list.SetValue(n, site, RegistryValueKind.String);
                if (sites.Count > 0 || delete.Count == 0) continue; // only tidy up after ourselves
            }
            // Empty keys would leave "managed by your organization" behind.
            DropIfEmpty(root, path);
            DropIfEmpty(root, browser);
        }
    }

    static void DropIfEmpty(RegistryKey root, string path)
    {
        using (var key = root.OpenSubKey(path)) if (key is null || key.ValueCount + key.SubKeyCount > 0) return;
        root.DeleteSubKey(path, throwOnMissingSubKey: false);
    }
}
