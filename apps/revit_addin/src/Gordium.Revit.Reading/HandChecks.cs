using System.Security.Cryptography;
using System.Text;

namespace Gordium.Revit.Reading;

// "Reviewed" on the Architect review rows (Ben, 2026-12-14: PR 2 of "Gordium results pane: one tree by code book").
// The architect ticks a result they checked by hand; the tick is kept on Project Information (Marks.HandChecks), so it
// survives closing the file and travels with it. It keeps no name and no time: only a fingerprint of the result ticked.
// Its safety rules, each pinned by a test (HandChecksTests):
//   1. a tick never makes a result pass: the row stays under Architect review, the Pass count never moves;
//   2. a tick never changes the verdict: its word and status are the ones the badge, the Summary and Excel say (Ben,
//      2026-12-14: never Complies while anything is open; one verdict everywhere); the line under it says how many are
//      done (CalmPane.Verdict, CountLine);
//   3. the counts stay one set: the pane's "left" plus "done" is the by-hand count the badge, the Summary and Excel say
//      (which never read the ticks); since GOD-20 the pane says them in the line ("2 rules reviewed by you"), and
//      Architect review's count leaves them out (a section's rules to check by hand counted as one, done once all are);
//   4. a tick on one result never ticks another: its fingerprint is the rule, where it applies (the worker's result id:
//      rule, the part it sits in and the part), its words and, where it asks more than a confirm, its asks; when any of
//      them changes the tick drops, never carried over.

/// <summary>The results ticked "Reviewed", by fingerprint (<see cref="KeyOf"/>).</summary>
public sealed class HandChecks
{
    private readonly HashSet<string> _keys;

    private HandChecks(IEnumerable<string> keys) => _keys = new HashSet<string>(keys, StringComparer.Ordinal);

    /// <summary>Nothing ticked.</summary>
    public static HandChecks None { get; } = new([]);

    /// <summary>The words the tick says beside a row for architect review (GOD-30: "Reviewed"; was "Done, I checked it").</summary>
    public const string TickWords = "Reviewed";

    /// <summary>The tick's hover: it is the architect's own review, and never a pass (the row's and the result page's).</summary>
    public const string TickTip = "Your own review, kept in this Revit project. Reviewed never makes a rule pass.";

    /// <summary>The tick's hover while the results are out of date (it can't be ticked then).</summary>
    public const string TickStaleTip = CheckWords.RunAgainStart + " before ticking: the model changed since this check";   // never the button's name (round 5)

    /// <summary>The fingerprints kept, each once.</summary>
    public IReadOnlyCollection<string> Keys => _keys;

    /// <summary>How long a fingerprint is: 16 hex digits (64 bits of SHA-256), so 300 ticks are about 5 KB of text.</summary>
    public const int KeyLength = 16;

    /// <summary>A result's fingerprint: SHA-256 of its rule, its id (the worker's: the rule, the part it sits in and the
    /// part, "general.r319_2_3@br2/w5", the same at every check of the same parts) and its words (name, section, verdict,
    /// reason, figures and the law's quotes) and the Revit elements it is about (sorted UniqueIds: review round 3, a zoning
    /// row's id has no part, so an element added to it, a porch, with its words the same, kept a tick never given to it),
    /// and, where it asks more than a plain confirm, its asks by kind and key (review round 5 of GOD-20: a call that comes
    /// up since, its words the same, kept a tick that hid it). Any of them changed, it is another fingerprint: the tick
    /// drops. So a change to the checker's own words (GOD-34: "check by hand" said as "review") drops the ticks on the
    /// rows it rewords once, at the upgrade: they show open again, to tick again (the safe side, never a pass).</summary>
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
        // what the result asks, where it asks more than a plain confirm (review round 5 of GOD-20): a call to make that
        // comes up since the tick (a review_when that now holds, on a project fact changed, its words and the row's the
        // same) is another fingerprint, so the rule is never counted done with that call hidden. A result in review that
        // asks nothing is one the pane shows for a person to decide (ResultViews' FixGroups), so it is a call too. Only
        // confirms (the code's words to check) and places not checked yet: nothing added, so their ticks still match
        // (HandChecksTests pins two fingerprints as origin/main made them). A call ticked before this (main counted
        // "N calls you checked") drops once at upgrade and is shown open again, to tick again: the safe side.
        if (Calls(row))
        {
            Add("asks");
            foreach (var a in row.Asks.OrderBy(a => a.Kind, StringComparer.Ordinal).ThenBy(a => a.Key, StringComparer.Ordinal))
            {
                Add(a.Kind);
                Add(a.Key);
            }
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(said.ToString()));
        return Convert.ToHexString(hash, 0, KeyLength / 2).ToLowerInvariant();
    }

    /// <summary>Whether a result asks more than the code's words checked: an ask of any kind but "confirm", or, in review,
    /// no ask at all (shown for a person to decide).</summary>
    private static bool Calls(ResultRow row) =>
        row.Asks.Any(a => a.Kind != "confirm") || (row.Asks.Count == 0 && row.Verdict == Gordium.Worker.Verdict.NeedsReview);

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

    /// <summary>These ticks with every one of <paramref name="rows"/> ticked or not (a section's "I checked the by-hand rules here"
    /// under Architect review: GOD-20, as plan A5's section line did): only their own fingerprints change.</summary>
    public HandChecks WithAll(IEnumerable<ResultRow> rows, bool done)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var keys = new HashSet<string>(_keys, StringComparer.Ordinal);
        foreach (var row in rows)
            if (done)
                keys.Add(KeyOf(row));
            else
                keys.Remove(KeyOf(row));
        return new HandChecks(keys);
    }

    /// <summary>A section's tick (or untick) the project didn't keep (plan A5, review round 1): with what Project
    /// Information keeps known (<paramref name="kept"/>, the section's fingerprints it keeps), each place set to that;
    /// else (Revit never ran the save) only the places that click changed (<paramref name="before"/>: the ticks before it)
    /// put back as they were. A place is never set to what the project doesn't keep, and a row ticked on its own before
    /// the click keeps its tick (as <see cref="Refused"/> does for one row).</summary>
    public HandChecks RefusedAll(IReadOnlyList<ResultRow> rows, bool done, IReadOnlySet<string>? kept, HandChecks before)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(before);
        var now = this;
        foreach (var row in rows)
        {
            var key = KeyOf(row);
            if (kept is not null)
                now = now.WithKey(key, kept.Contains(key));
            else if (before.Has(row) != done && now.Has(row) == done)
                now = now.WithKey(key, !done);          // this click's change alone, taken back
        }
        return now;
    }

    /// <summary>These ticks with each fingerprint of <paramref name="keys"/> ticked or not (one that isn't a key changes
    /// nothing): a change the pane saves, applied to what the project keeps (HandChecksMark).</summary>
    public HandChecks WithKeys(IEnumerable<string> keys, bool done)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var now = this;
        foreach (var k in keys)
            now = now.WithKey(k, done);
        return now;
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
        // a place of it not checked yet is ticked too: else the rule could never be done (review round 1); the row stays
        // "not checked", the verdict as it is
        return mark is { Status: RowStatus.ByHand or RowStatus.NotChecked, Why: null } && work.ByHand.Contains(row.RuleKey)
               && work.ByHandPlaces.TryGetValue(row.RuleKey, out var places) && places.Any(p => p.Id == row.Id);
    }

    /// <summary>Result <paramref name="id"/>'s tick for its result page (GOD-12 item 2a): whether it is ticked, where the
    /// tree offers it (<see cref="Offered"/>, with the row's tree status as the tree works it out); null where it isn't
    /// offered (a fail, a pass, a question, a rule that also waits on you elsewhere).</summary>
    public static bool? DoneOf(string id, ResultViewsModel views, HandChecks? checks)
    {
        ArgumentNullException.ThrowIfNull(views);
        var row = views.Work.ByHandPlaces.Values.SelectMany(p => p).FirstOrDefault(r => r.Id == id);
        if (row is null)
            return null;
        var mark = PaneTree.MarkOf(row, views.Work, PaneTree.AskKinds(views), 0);
        return Offered(row, mark, views.Work) ? checks?.Has(row) == true : null;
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
