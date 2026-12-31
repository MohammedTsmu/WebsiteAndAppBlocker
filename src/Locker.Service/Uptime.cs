using Locker.Core;
using Microsoft.Win32;

namespace Locker.Service;

sealed class Uptime : IUptime
{
    public string Boot { get; } = ReadBoot();
    public double Seconds => Environment.TickCount64 / 1000.0;

    // Windows forgets a volatile key when it stops, so the number in it belongs to one start only.
    static string ReadBoot()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.CreateSubKey(@"SOFTWARE\WebsiteAndAppBlocker.Boot", writable: true, RegistryOptions.Volatile);
        if (key.GetValue("Id") is string id) return id;
        key.SetValue("Id", id = Guid.NewGuid().ToString("N"));
        return id;
    }
}
