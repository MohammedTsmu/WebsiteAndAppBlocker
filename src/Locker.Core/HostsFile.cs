using System.Text;

namespace Locker.Core;

/// <summary>
/// Owns one marked block inside the hosts file and never touches any other line.
/// Latin-1 maps every byte to one character and back, so foreign text survives whatever its encoding.
/// </summary>
public sealed class HostsFile(string path, string? backupPath = null) : IDisposable
{
    const string Begin = "# >>> Website and App Blocker - managed block, do not edit";
    const string End = "# <<< Website and App Blocker";
    const string LegacyMark = "# Blocked by WebsiteAndAppBlocker"; // version 1.x left these behind

    static readonly Encoding Bytes = Encoding.Latin1;
    FileStream? hold;
    public void Dispose() => hold?.Dispose();

    /// <summary>
    /// Keeps the file open for reading. Everyone can still read and administrators can still edit it,
    /// but Windows then refuses anyone who wants it for themselves alone, which would keep us from writing.
    /// </summary>
    public void Hold()
    {
        try
        {
            var next = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            hold?.Dispose(); // only now, so there is no moment without one. The file may have been replaced.
            hold = next;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Makes the file match the wanted domains. Returns true when something was written.</summary>
    public bool Apply(IEnumerable<string> domains)
    {
        var exists = File.Exists(path);
        var current = exists ? Bytes.GetString(File.ReadAllBytes(path)) : "";
        var wanted = Render(current, domains);
        if (wanted == current) return false;

        if (backupPath is not null && exists && !File.Exists(backupPath)) File.Copy(path, backupPath);
        Write(wanted);
        return true;
    }

    public bool Clear() => Apply([]);

    public static string Render(string current, IEnumerable<string> domains)
    {
        var newline = current.Contains("\r\n") || !current.Contains('\n') ? "\r\n" : "\n";
        var clean = Strip(current);
        var list = domains.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        if (list.Count == 0) return clean;

        var text = new StringBuilder(clean);
        if (clean.Length > 0 && !clean.EndsWith('\n')) text.Append(newline);
        text.Append(Begin).Append(newline);
        foreach (var d in list)
            text.Append("0.0.0.0 ").Append(d).Append(newline).Append(":: ").Append(d).Append(newline);
        return text.Append(End).Append(newline).ToString();
    }

    static string Strip(string text)
    {
        var kept = new StringBuilder(text.Length);
        var inside = false;
        for (var i = 0; i < text.Length;)
        {
            var stop = text.IndexOf('\n', i);
            var next = stop < 0 ? text.Length : stop + 1;
            var line = text.AsSpan(i, next - i);
            var trimmed = line.Trim();
            if (trimmed.SequenceEqual(Begin)) inside = HasEnd(text, next);
            else if (trimmed.SequenceEqual(End)) inside = false;
            else if (!inside && !line.Contains(LegacyMark, StringComparison.Ordinal)) kept.Append(line);
            i = next;
        }
        return kept.ToString();
    }

    // Without its end mark a damaged block must not swallow the lines after it.
    static bool HasEnd(string text, int from)
    {
        var end = text.IndexOf(End, from, StringComparison.Ordinal);
        if (end < 0) return false;
        var again = text.IndexOf(Begin, from, StringComparison.Ordinal);
        return again < 0 || again > end;
    }

    void Write(string text)
    {
        var info = new FileInfo(path);
        var readOnly = info.Exists && info.IsReadOnly;
        if (readOnly) info.IsReadOnly = false;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try { File.WriteAllBytes(path, Bytes.GetBytes(text)); return; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(100 * attempt); }
            }
        }
        finally { if (readOnly) new FileInfo(path).IsReadOnly = true; }
    }
}
