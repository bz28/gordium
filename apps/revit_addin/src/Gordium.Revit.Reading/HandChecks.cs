using System.Security.Cryptography;
using System.Text;

namespace Gordium.Revit.Reading;

// "Done, I checked it" on the Check-by-hand rows (Ben, 2026-12-14: PR 2 of "Gordium results pane: one tree by code book").
// The architect ticks a result they checked by hand; the tick is kept on Project Information (Marks.HandChecks), so it
// survives closing the file and travels with it. It keeps no name and no time: only a fingerprint of the result ticked.
// Its safety rules, each pinned by a test (HandChecksTests):
//   1. a tick never makes a result pass: the row stays "Check by hand", the Pass count never moves;
//   2. the verdict says Complies only when nothing fails, nothing waits on you, nothing else is open and every rule to
//      check by hand is ticked, and then says the hand checks are the architect's own (CalmPane.Verdict);
//   3. the counts stay one set: the pane's "left" plus "done" is the by-hand count the badge, the Summary and Excel say
//      (which never read the ticks);
//   4. a tick on one result never ticks another: its fingerprint is the rule, where it applies (the worker's result id:
//      rule, the part it sits in and the part) and its words; when any of them changes the tick drops, never carried over.

/// <summary>The results ticked "Done, I checked it", by fingerprint (<see cref="KeyOf"/>).</summary>
public sealed class HandChecks
{
    private readonly HashSet<string> _keys;

    private HandChecks(IEnumerable<string> keys) => _keys = new HashSet<string>(keys, StringComparer.Ordinal);

    /// <summary>Nothing ticked.</summary>
    public static HandChecks None { get; } = new([]);

    /// <summary>The words the tick says beside a Check-by-hand row.</summary>
    public const string TickWords = "Done, I checked it";

    /// <summary>The fingerprints kept, each once.</summary>
    public IReadOnlyCollection<string> Keys => _keys;

    /// <summary>How long a fingerprint is: 16 hex digits (64 bits of SHA-256), so 300 ticks are about 5 KB of text.</summary>
    public const int KeyLength = 16;

    /// <summary>A result's fingerprint: SHA-256 of its rule, its id (the worker's: the rule, the part it sits in and the
    /// part, "general.r319_2_3@br2/w5", the same at every check of the same parts) and its words (name, section, verdict,
    /// reason, figures and the law's quotes). Any of them changed, it is another fingerprint: the tick drops.</summary>
    public static string KeyOf(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var said = new StringBuilder();
        void Add(string? s) => said.Append(s ?? "␀").Append('\u001f');
        Add("gordium.hand_check/1");
        Add(row.RuleKey);
        Add(row.Id);
        Add(row.Name);
        Add(row.Section);
        Add(row.VerdictWords);
        Add(row.Reason);
        Add(row.Figures);
        foreach (var q in row.Quotes)
        {
            Add(q.Text);
            Add(q.Where);
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(said.ToString()));
        return Convert.ToHexString(hash, 0, KeyLength / 2).ToLowerInvariant();
    }

    /// <summary>The ticks Project Information keeps: fingerprints apart by spaces (anything else in the words is left out,
    /// so a hand-edited value can tick nothing it doesn't name exactly).</summary>
    public static HandChecks Read(string? words)
    {
        if (string.IsNullOrWhiteSpace(words))
            return None;
        return new HandChecks(words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(IsKey));
    }

    private static bool IsKey(string s) => s.Length == KeyLength && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>The words kept on Project Information: the fingerprints in order, apart by spaces ("" for none).</summary>
    public string Words() => string.Join(" ", _keys.OrderBy(k => k, StringComparer.Ordinal));

    /// <summary>Whether <paramref name="row"/> is ticked.</summary>
    public bool Has(ResultRow row) => _keys.Contains(KeyOf(row));

    /// <summary>These ticks with <paramref name="row"/> ticked or not: only its own fingerprint changes.</summary>
    public HandChecks With(ResultRow row, bool done)
    {
        ArgumentNullException.ThrowIfNull(row);
        var keys = new HashSet<string>(_keys, StringComparer.Ordinal);
        if (done)
            keys.Add(KeyOf(row));
        else
            keys.Remove(KeyOf(row));
        return new HandChecks(keys);
    }

    /// <summary>Whether a result offers the tick: it is to check by hand in the tree (<paramref name="mark"/>) and its rule
    /// is one the verdict counts to check by hand (a rule that also waits on you elsewhere is not done by a tick).</summary>
    public static bool Offered(ResultRow row, TreeMark? mark, RuleWork work)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(work);
        return mark is { Status: RowStatus.ByHand } && work.ByHand.Contains(row.RuleKey)
               && work.ByHandPlaces.TryGetValue(row.RuleKey, out var places) && places.Any(p => p.Id == row.Id);
    }

    /// <summary>The rules to check by hand that are done: every place of each still open (<see cref="RuleWork.ByHandPlaces"/>,
    /// from every result of the answer) is ticked. A rule with a place no tick names is never done.</summary>
    public static IReadOnlySet<string> DoneRules(RuleWork work, HandChecks? checks)
    {
        ArgumentNullException.ThrowIfNull(work);
        var done = new HashSet<string>(StringComparer.Ordinal);
        if (checks is null || checks._keys.Count == 0)
            return done;
        foreach (var rule in work.ByHand)
            if (work.ByHandPlaces.TryGetValue(rule, out var places) && places.Count > 0 && places.All(checks.Has))
                done.Add(rule);
        return done;
    }
}
