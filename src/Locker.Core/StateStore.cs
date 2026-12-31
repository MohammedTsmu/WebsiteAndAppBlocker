using System.Text.Json;

namespace Locker.Core;

public interface IStateStore
{
    LockerState Load();
    void Save(LockerState state);
}

public sealed class MemoryStore : IStateStore
{
    string? json;
    public LockerState Load() => json is null ? new() : JsonSerializer.Deserialize<LockerState>(json, Json.Options)!;
    public void Save(LockerState state) => json = JsonSerializer.Serialize(state, Json.Options);
}

/// <summary>Writes to a temporary file first and keeps the previous copy, so a power cut never loses the settings.</summary>
public sealed class FileStore(string folder) : IStateStore
{
    string Main => Path.Combine(folder, "state.json");
    string Backup => Path.Combine(folder, "state.bak.json");

    public LockerState Load() => Read(Main) ?? Read(Backup) ?? new();

    public void Save(LockerState state)
    {
        Directory.CreateDirectory(folder);
        var temp = Main + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(file, state, Json.Options);
            file.Flush(flushToDisk: true);
        }
        if (File.Exists(Main)) File.Replace(temp, Main, Backup, ignoreMetadataErrors: true);
        else File.Move(temp, Main);
    }

    static LockerState? Read(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.Exists(path) ? JsonSerializer.Deserialize<LockerState>(File.ReadAllBytes(path), Json.Options) : null; }
            catch (JsonException) { return null; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(200); }
            catch (IOException) { return null; } // the other copy is better than no protection
        }
    }
}
