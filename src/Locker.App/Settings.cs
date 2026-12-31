using System.Globalization;
using System.IO;
using System.Text.Json;
using Locker.Core;

namespace Locker.App;

/// <summary>Per-person window settings. Nothing here affects blocking.</summary>
sealed record Settings(string? Language = null, bool Imported = false, bool TrayExplained = false, bool Motion = true, bool Sounds = true, bool Rounds = true, bool Welcomed = false)
{
    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WebsiteAndAppBlocker", "window.json");
    public string LanguageOrDefault => Language ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en");

    public static Settings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json.Options) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static void Save(Func<Settings, Settings> change)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(change(Load()), Json.Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The lists version 1 kept for this person. Apps get ".exe" so names with dots are not read as sites, and sites without a dot are skipped so they are not read as apps.</summary>
    public static string[] OldLists()
    {
        var folder = Path.GetDirectoryName(FilePath)!;
        string[] Read(string file) { try { var p = Path.Combine(folder, file); return File.Exists(p) ? [.. File.ReadAllLines(p).Where(l => l.Trim().Length > 0)] : []; } catch (IOException) { return []; } }
        return [.. Read("blocked_websites.txt").Where(s => s.Contains('.')), .. Read("blocked_apps.txt").Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a : a + ".exe")];
    }
}
