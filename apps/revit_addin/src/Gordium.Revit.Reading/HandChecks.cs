using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gordium.Worker;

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
    /// reason, figures and the law's quotes) and the Revit elements it is about (sorted UniqueIds: review round 3, a zoning
    /// row's id has no part, so an element added to it, a porch, with its words the same, kept a tick never given to it).
    /// Any of them changed, it is another fingerprint: the tick drops.</summary>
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
        Add("elements");
        foreach (var e in row.Elements.OrderBy(e => e, StringComparer.Ordinal))
            Add(e);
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

    /// <summary>These ticks with the fingerprint <paramref name="key"/> ticked or not (a key that isn't one changes
    /// nothing): the change the pane saves, applied to what the project keeps when it is saved (HandChecksMark).</summary>
    public HandChecks WithKey(string key, bool done)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!IsKey(key))
            return this;
        var keys = new HashSet<string>(_keys, StringComparer.Ordinal);
        if (done)
            keys.Add(key);
        else
            keys.Remove(key);
        return new HandChecks(keys);
    }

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

    /// <summary>A tick (or untick) of <paramref name="row"/> the project didn't keep, taken back: that one result put back as
    /// it was, every other tick left as it is now (review round 4: two saves refused in a row, the first one's restore was
    /// skipped and the second put back a copy that still held the first tick). Unchanged when the row is no longer as
    /// that click left it (clicked again since).</summary>
    public HandChecks Undone(ResultRow row, bool done)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Has(row) == done ? With(row, !done) : this;
    }

    /// <summary>A save of <paramref name="row"/>'s tick the project didn't keep: the row set to what Project Information
    /// keeps (<paramref name="kept"/>, read on Revit's thread when the write was refused), else, when Revit never ran the
    /// save (busy: refused at the click), that click taken back (<see cref="Undone"/>). Review round 4: ticked then
    /// unticked, both saves refused, each flip taken back ticked it again, a tick the project never kept.</summary>
    public HandChecks Refused(ResultRow row, bool done, bool? kept)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (kept is not { } k)
            return Undone(row, done);
        return Has(row) == k ? this : With(row, k);
    }

    /// <summary>Whether a result offers the tick: it is to check by hand in the tree (<paramref name="mark"/>) and its rule
    /// is one the verdict counts to check by hand (a rule that also waits on you elsewhere is not done by a tick).</summary>
    public static bool Offered(ResultRow row, TreeMark? mark, RuleWork work)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(work);
        // a place of it not checked yet is ticked too: else the rule could never be done (review round 1); the verdict's
        // Settles still never takes a tick on one as settling the checker's "needs review"
        return mark is { Status: RowStatus.ByHand or RowStatus.NotChecked, Why: null } && work.ByHand.Contains(row.RuleKey)
               && work.ByHandPlaces.TryGetValue(row.RuleKey, out var places) && places.Any(p => p.Id == row.Id);
    }

    /// <summary>Whether the ticks settle the checker's own "needs review" (CalmPane.Verdict). The checker says a law
    /// complies when every row it counts complies and it counts at least one (design_checker present.state), and the
    /// design when every law does; the ticks settle its "needs review" only when that holds with the ticked places
    /// counted as complying: every row of the answer read, by the test the add-in puts a check said to comply through
    /// (Gordium.Worker's CheckComplies): no use detail waits for an answer; no status word the add-in doesn't know; every
    /// row counted (any but a rule not in Gordium yet, one that doesn't apply or is met as you stated) complies or is a
    /// ticked place of a rule done by hand; each law (its rows by law_key) counts at least one row; each law the answer
    /// lists (view.sections) says complies or needs review and has rows. Anything else, or an answer the pane can't read
    /// row by row, is not settled (review round 1: a law of only "doesn't apply" rows holds the checker at needs review,
    /// and a tick elsewhere never settles it).</summary>
    internal static bool Settles(ResultViewsModel views, HandChecks? checks)
    {
        ArgumentNullException.ThrowIfNull(views);
        if (checks is null || views.Source is not { } source)
            return false;
        var done = DoneRules(views.Work, checks);
        if (done.Count == 0 || done.Count != views.Work.ByHand.Count)
            return false;
        var ticked = done.SelectMany(r => views.Work.ByHandPlaces[r]).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var counted = new Dictionary<string, int>(StringComparer.Ordinal);       // law -> rows it counts
        // each row's law as the checker sorts them into view.sections (egress.add_to_view, contents._book_for): a law's
        // row by its law_key, every other row zoning's (review round 2: zoning's rows carry no law_key)
        static string LawOf(CheckItem item) =>
            item.Group != "law" ? "zoning"
            : item.Raw.ValueKind == JsonValueKind.Object && item.Raw.TryGetProperty("law_key", out var k) && k.ValueKind == JsonValueKind.String
                ? k.GetString()! : "";
        foreach (var item in source.Items)
        {
            var law = LawOf(item);
            counted.TryAdd(law, 0);
            if (item.Raw.ValueKind == JsonValueKind.Object && item.Raw.TryGetProperty("use_detail", out var d)
                && d.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))
                return false;
            if (!Gordium.Worker.Verdicts.IsKnown(item.StatusWord))
                return false;            // read as needs review, offered the tick: never settled by one
            if (item.Group == "not_covered" || item.Status is Gordium.Worker.Verdict.NotApplicable or Gordium.Worker.Verdict.MetAsStated)
                continue;
            if (item.Status != Gordium.Worker.Verdict.Complies && !(item.Status == Gordium.Worker.Verdict.NeedsReview && ticked.Contains(item.Id)))
                return false;
            counted[law]++;
        }
        if (counted.Count == 0 || counted.Values.Any(n => n == 0))
            return false;
        // each law the answer lists: complies or needs review, with rows of its own counted (or no sections listed)
        if (source.Raw.ValueKind == JsonValueKind.Object && source.Raw.TryGetProperty("view", out var view)
            && view.ValueKind == JsonValueKind.Object && view.TryGetProperty("sections", out var sections) && sections.ValueKind != JsonValueKind.Null)
        {
            if (sections.ValueKind != JsonValueKind.Array)
                return false;
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sec in sections.EnumerateArray())
            {
                var key = sec.ValueKind == JsonValueKind.Object && sec.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                var state = sec.ValueKind == JsonValueKind.Object && sec.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
                if (key is null || state is not ("complies" or "needs_review") || !counted.TryGetValue(key, out var n) || n == 0)
                    return false;
                listed.Add(key);
            }
            // a row of a law the answer doesn't list: its law's state unknown, never settled (review round 2)
            if (counted.Keys.Any(k => !listed.Contains(k)))
                return false;
        }
        return true;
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
