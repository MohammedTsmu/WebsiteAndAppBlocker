namespace Locker.Core;

/// <summary>
/// Shares a browser's numbered policy list with whoever else uses it, such as a school or company.
/// Only numbers from <see cref="First"/> up are ours.
/// </summary>
public static class PolicyList
{
    public const int First = 90001, Most = 900; // browsers read at most 1000

    public static bool Ours(string name) => int.TryParse(name, out var n) && n is >= First and < First + Most;

    /// <summary>What to delete and what to write so that our part holds exactly the wanted sites.</summary>
    public static (IReadOnlyList<string> Delete, IReadOnlyDictionary<string, string> Write) Plan(IReadOnlyDictionary<string, string> now, IEnumerable<string> wanted)
    {
        var goal = wanted.Take(Most).Select((site, i) => (Name: (First + i).ToString(), site)).ToDictionary(x => x.Name, x => x.site);
        return ([.. now.Keys.Where(n => Ours(n) && !goal.ContainsKey(n))],
                goal.Where(g => !now.TryGetValue(g.Key, out var v) || v != g.Value).ToDictionary());
    }
}
