using System.Globalization;
using System.Text.RegularExpressions;

namespace Locker.Core;

/// <summary>Turns what people type into a safe site or app name.</summary>
public static partial class Names
{
    static readonly IdnMapping Idn = new() { UseStd3AsciiRules = true };

    // Blocking these would break Windows itself or its updates.
    static readonly string[] ProtectedDomains = ["localhost", "microsoft.com", "windowsupdate.com", "windows.com"];

    static readonly HashSet<string> ProtectedApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression", "secure system", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "lsaiso", "svchost", "fontdrvhost", "dwm", "explorer", "sihost", "taskhostw", "taskmgr",
        "runtimebroker", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchindexer", "textinputhost",
        "applicationframehost", "ctfmon", "conhost", "dllhost", "spoolsv", "audiodg", "logonui", "lockapp", "userinit",
        "wudfhost", "wmiprvse", "msiexec", "trustedinstaller", "tiworker", "msmpeng", "nissrv", "securityhealthservice",
        "securityhealthsystray", "smartscreen", "consent", "rundll32", "regsvr32", "cmd", "powershell", "pwsh",
        "locker.service", "locker.app"
    };

    public static bool IsProtectedApp(string name) => ProtectedApps.Contains(name);

    /// <summary>Returns null and an error code when the text cannot be blocked safely.</summary>
    public static Target? Parse(string? text, out string? error)
    {
        error = null;
        var raw = (text ?? "").Trim().Trim('"').Trim();
        if (raw.Length is 0 or > 260) { error = "empty"; return null; }

        var isUrl = raw.Contains("://");
        var isPath = !isUrl && (raw.Contains('\\') || raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (isPath || (!isUrl && !raw.Contains('.') && !raw.Contains('/'))) return ParseApp(raw, out error);
        return ParseSite(raw, out error);
    }

    static Target? ParseApp(string raw, out string? error)
    {
        error = null;
        var name = raw[(raw.LastIndexOfAny(['\\', '/']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(char.IsControl)) { error = "invalid"; return null; }
        if (IsProtectedApp(name)) { error = "protected"; return null; }
        return new Target(name, TargetKind.App);
    }

    static Target? ParseSite(string raw, out string? error)
    {
        error = null;
        var host = raw;
        var scheme = host.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) host = host[(scheme + 3)..];
        host = host.Split('/', '?', '#')[0];
        host = host[(host.LastIndexOf('@') + 1)..].Split(':')[0].Trim().TrimEnd('.').ToLowerInvariant();
        try { host = Idn.GetAscii(host); }
        catch (ArgumentException) { error = "invalid"; return null; }
        if (host.StartsWith("www.") && host.Count(c => c == '.') > 1) host = host[4..];
        if (host.Length > 253 || !DomainPattern().IsMatch(host)) { error = "invalid"; return null; }
        if (ProtectedDomains.Any(p => host == p || host.EndsWith("." + p))) { error = "protected"; return null; }
        return new Target(host, TargetKind.Site);
    }

    // The last label needs a letter, so IP addresses are refused.
    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?=[a-z0-9-]*[a-z])[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")]
    private static partial Regex DomainPattern();
}

/// <summary>The hosts file has no wildcards, so well-known sites carry their other addresses.</summary>
public static class Catalog
{
    static readonly Dictionary<string, string[]> Related = new()
    {
        ["facebook.com"] = ["fb.com", "web.facebook.com", "touch.facebook.com", "mbasic.facebook.com", "fb.watch"],
        ["youtube.com"] = ["youtu.be", "music.youtube.com", "youtube-nocookie.com"],
        ["instagram.com"] = ["instagr.am"],
        ["tiktok.com"] = ["vm.tiktok.com", "vt.tiktok.com"],
        ["x.com"] = ["twitter.com", "www.twitter.com", "mobile.twitter.com", "mobile.x.com", "t.co"],
        ["twitter.com"] = ["x.com", "www.x.com", "mobile.twitter.com", "mobile.x.com", "t.co"],
        ["reddit.com"] = ["old.reddit.com", "new.reddit.com", "np.reddit.com", "redd.it"],
        ["discord.com"] = ["discord.gg", "discordapp.com", "ptb.discord.com", "canary.discord.com"],
        ["telegram.org"] = ["web.telegram.org", "t.me"],
        ["whatsapp.com"] = ["web.whatsapp.com"],
        ["snapchat.com"] = ["web.snapchat.com"],
        ["twitch.tv"] = ["clips.twitch.tv"],
        ["netflix.com"] = ["help.netflix.com"],
        ["steampowered.com"] = ["store.steampowered.com", "steamcommunity.com", "www.steamcommunity.com"],
        ["roblox.com"] = ["web.roblox.com"],
    };

    /// <summary>Ready-made groups. Names only; the window translates the titles.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Packs = new Dictionary<string, string[]>
    {
        ["social"] = ["facebook.com", "instagram.com", "x.com", "tiktok.com", "snapchat.com", "reddit.com", "threads.net"],
        ["video"] = ["youtube.com", "netflix.com", "twitch.tv", "dailymotion.com", "shahid.mbc.net"],
        ["games"] = ["steampowered.com", "epicgames.com", "roblox.com", "steam.exe", "EpicGamesLauncher.exe", "RobloxPlayerBeta.exe"],
        ["chat"] = ["discord.com", "telegram.org", "whatsapp.com", "Discord.exe", "Telegram.exe", "WhatsApp.exe"],
    };

    /// <summary>Programs that carry traffic around the hosts file or the network.</summary>
    public static readonly string[] VpnApps =
    [
        "psiphon3", "psiphon-tunnel-core", "tor", "lantern", "ultrasurf", "freegate", "openvpn-gui", "openvpn", "wireguard", "hiddify", "v2rayn", "nekoray", "nekobox",
        "clash-verge", "clash for windows", "shadowsocks", "protonvpn", "protonvpn.client", "nordvpn", "expressvpn", "expressvpn.browserhelper", "surfshark", "windscribe", "tunnelbear",
        "cyberghost", "vyprvpn", "hsscp", "cloudflare warp", "pia-client", "mullvad vpn", "hide.me", "urban-vpn", "browsec", "betternet",
    ];

    /// <summary>For browser policies, where a name also covers everything under it.</summary>
    public static IReadOnlyList<string> Shortest(IEnumerable<string> sites)
    {
        var all = sites.SelectMany(s => Related.TryGetValue(s, out var more) ? [s, .. more] : new[] { s }).ToHashSet();
        return [.. all.Where(d => !all.Any(o => d.EndsWith("." + o))).Order(StringComparer.Ordinal)];
    }

    public static IEnumerable<string> Expand(string domain)
    {
        yield return domain;
        yield return "www." + domain;
        yield return "m." + domain;
        if (Related.TryGetValue(domain, out var more)) foreach (var d in more) yield return d;
    }
}
