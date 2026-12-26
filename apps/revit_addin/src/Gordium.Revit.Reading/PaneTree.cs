using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The results pane as one tree by code book (Ben approved the design on 2026-12-14: "Gordium results pane: one tree by
// code book"): under the verdict, the filter buttons (Fail, Needs input, Architect review, Pass, All: GOD-20), then one tree,
// code book → chapter → section → rule rows, in the code's own order. Each book, chapter and section line counts the
// rules under it by status; each rule row says its status in colour and icon, and in words its job where it asks one
// (plan A4: "Your fix", "Architect review"), else its status. Revit-free and tested (PaneTreeTests); the pane only draws these
// entries. Its safety rules, each pinned by a test:
//   1. one set of rule counts (GOD-121, Ben 2026-12-21: one count per filter, the same everywhere): every button
//      counts its filter's rules (FilterRules: Fail, Needs input, Architect review, Pass), and every book's, chapter's
//      and section's counts are rules too, adding up to the buttons exactly (each rule counted once, at the first place
//      it has its worst verdict); a filter lists exactly its rules (and every fail), its lines counting them alone; the
//      verdict line, the Summary and Excel say the same numbers (plan A4's job counts retired: they couldn't add up);
//   2. no filter hides a fail while anything fails;
//   3. never a false pass: a row is Pass (green) only where the checker measured it and it complies, never once stale;
//   4. one question, one answer: a question asked by many rules is answered once, for every row that asks it.

/// <summary>A rule row's status in the tree: each with its colour, icon and word (<see cref="PaneTree.Word"/>).</summary>
public enum RowStatus { Fail, NeedsYou, ByHand, Pass, NotChecked }

/// <summary>What the filter buttons show: everything, one status, or one kind of job (GOD-20, Ben approved 2026-12-18:
/// Needs input, something to add, mark or measure in the model; Architect review, where the code leaves the decision to
/// the architect; fails always kept: safety rule 2). The NeedsYou and ByHand statuses get no button (Filters and Keyed leave them out; the rows and
/// counts keep them; GOD-12 item 7 retired Needs you's view, which no control opened): a result's "Answer N questions" opens
/// the Needs input filter's tree at the result (<see cref="CalmPane.AnswerWay"/>).</summary>
public enum PaneFilter { All, Fail, NeedsYou, ByHand, Pass, NeedsInput, Review }

/// <summary>What a "Needs you" row needs: the three kinds of ask the pane has (an answer, a fix in the model, a measure).</summary>
public enum NeedsTag { Answer, FixModel, Measure }

/// <summary>How many rules are of each status the filter buttons count (not checked is not a button).</summary>
public sealed record StatusCounts(int Fail, int NeedsYou, int ByHand, int Pass)
{
    public static StatusCounts Zero { get; } = new(0, 0, 0, 0);

    /// <summary>The count of one status (0 for not checked).</summary>
    public int Of(RowStatus s) => s switch
    {
        RowStatus.Fail => Fail,
        RowStatus.NeedsYou => NeedsYou,
        RowStatus.ByHand => ByHand,
        RowStatus.Pass => Pass,
        _ => 0,
    };

    /// <summary>How many of the <see cref="ByHand"/> rules are done: every place of each ticked "Reviewed"
    /// (<see cref="HandChecks"/>). Still counted in <see cref="ByHand"/> (as the badge, the Summary and Excel count them):
    /// <see cref="ByHandLeft"/> is the rest, never shown as a count (GOD-30). Never a pass.</summary>
    public int Done { get; init; }

    /// <summary>The rules still to check by hand: <see cref="ByHand"/> less those done.</summary>
    public int ByHandLeft => ByHand - Done;

    public StatusCounts Plus(StatusCounts o) => new(Fail + o.Fail, NeedsYou + o.NeedsYou, ByHand + o.ByHand, Pass + o.Pass) { Done = Done + o.Done };

    /// <summary>The count said for a status: its own count, those reviewed included (GOD-30: a Reviewed tick never
    /// changes a count; the rule stays open).</summary>
    public int Shown(RowStatus s) => Of(s);

    /// <summary>This count with one more rule of <paramref name="s"/> (none for not checked).</summary>
    public StatusCounts With(RowStatus s) => s switch
    {
        RowStatus.Fail => this with { Fail = Fail + 1 },
        RowStatus.NeedsYou => this with { NeedsYou = NeedsYou + 1 },
        RowStatus.ByHand => this with { ByHand = ByHand + 1 },
        RowStatus.Pass => this with { Pass = Pass + 1 },
        _ => this,
    };

    public bool IsZero => Fail == 0 && NeedsYou == 0 && ByHand == 0 && Pass == 0;

    /// <summary>"✕ 1 · ? 12 · ✎ 88 · ✓ 140": the counts above zero, worst first, each with its icon.</summary>
    public string Short => string.Join(" · ", PaneTree.Counted.Where(s => Of(s) > 0).Select(s => $"{PaneTree.Icon(s)} {PaneTree.CountShort(s, this)}"));

    /// <summary>"1 fail, 12 need you, 88 to check by hand, 140 pass": as a screen reader says them.</summary>
    public string Spoken => string.Join(", ", PaneTree.Counted.Where(s => Of(s) > 0).Select(s => s == RowStatus.ByHand && Done > 0
        ? PaneTree.ByHandWords(ByHand, Done) : PaneTree.CountWords(s, Of(s))));
}

/// <summary>How a row is shown in the tree: its status, what it needs (a "Needs you" row), how deep it sits, and why it
/// isn't checked (a "Not checked" row the row's own words don't explain).</summary>
public sealed record TreeMark(RowStatus Status, NeedsTag? Tag, int Depth, string? Why = null)
{
    /// <summary>An Architect review row's tick (<see cref="HandChecks"/>): true ticked, false not; null where the row offers
    /// none. Never changes <see cref="Status"/>: a ticked row is still under "Architect review", never a pass.</summary>
    public bool? Done { get; init; }

    /// <summary>The job the row asks (plan A4: <see cref="PaneJobs"/>), said as its word in place of the status's, so a row
    /// says what it asks ("Your fix", "Architect review"); null where it asks none (its status's word). Never changes
    /// <see cref="Status"/>, its colour or its counts (the live eval's U9: a call's row said "Check by hand", a question's
    /// "Needs you", a button gone since A4).</summary>
    public Job? Ask { get; init; }

    /// <summary>A result listed under its issue group (<see cref="IssueGroups"/>, GOD-17): drawn by its place, the rule,
    /// the cause and the code's words said once on the group's line above it. Never changes its status or counts.</summary>
    public bool InGroup { get; init; }

    /// <summary>Every fix the result asks is a limit of Gordium's own (GOD-18): its word "Gordium can't measure this yet",
    /// never "Your fix" (<see cref="JobTally.GordiumFix"/>). Never changes its status, job or counts.</summary>
    public bool Limit { get; init; }
}

/// <summary>The filter buttons under the verdict: each filter's rules (<see cref="PaneTree.FilterCount"/>) and the one chosen.</summary>
public sealed record FilterBarEntry(StatusCounts Counts, PaneFilter Filter, bool Stale = false) : ListEntry;

public static class PaneTree
{
    /// <summary>The statuses the buttons and lines count, worst first.</summary>
    public static IReadOnlyList<RowStatus> Counted { get; } = [RowStatus.Fail, RowStatus.NeedsYou, RowStatus.ByHand, RowStatus.Pass];

    /// <summary>The filters in the buttons' order (All last, at the right): Fail, Needs input, Architect review, Pass (GOD-20,
    /// Ben approved 2026-12-18; Luke's Linear issue). One row of buttons, each filtering the same tree. "Needs input" was
    /// "Fixes" (which read like failures) with the checklist and the questions about the project; "Architect review" was
    /// "Your call", and now holds the open questions about the law and every rule to check by hand, which "For you to
    /// check against the code's words" listed at the list's foot until GOD-20 removed it.</summary>
    public static IReadOnlyList<PaneFilter> Filters { get; } =
    [
        PaneFilter.Fail, PaneFilter.NeedsInput, PaneFilter.Review, PaneFilter.Pass, PaneFilter.All,
    ];

    /// <summary>Every filter a key can name: the buttons' (GOD-12 item 7 retired Needs you's view: no control opened it,
    /// and the Needs input filter is where "Answer N questions" goes).</summary>
    public static IReadOnlyList<PaneFilter> Keyed { get; } = Filters;

    /// <summary>The jobs a filter shows (null for a status's filter, and All): Needs input the checklist, the questions
    /// about the project and the fixes (<see cref="PaneJobs.NeedsInput"/>); Architect review its own.</summary>
    public static IReadOnlyList<Job>? JobsOf(PaneFilter f) => f switch
    {
        PaneFilter.NeedsInput => PaneJobs.NeedsInput,
        PaneFilter.Review => ReviewJobs,
        _ => null,
    };

    private static readonly IReadOnlyList<Job> ReviewJobs = [Job.Review];

    /// <summary>The filter that lists a job's results: Needs input, or Architect review.</summary>
    public static PaneFilter FilterOf(Job j) => j == Job.Review ? PaneFilter.Review : PaneFilter.NeedsInput;

    /// <summary>"Needs input".</summary>
    public const string NeedsInputWord = "Needs input";

    /// <summary>"Architect review".</summary>
    public const string ReviewWord = "Architect review";

    /// <summary>A job filter's button word: "Needs input", "Architect review" (null for any other filter).</summary>
    public static string? FilterWord(PaneFilter f) => f switch
    {
        PaneFilter.NeedsInput => NeedsInputWord,
        PaneFilter.Review => ReviewWord,
        _ => null,
    };

    /// <summary>What a job filter's button says on hover (GOD-20's definitions), or null for any other filter.</summary>
    public static string? FilterTip(PaneFilter f) => f switch
    {
        PaneFilter.NeedsInput => "The rules waiting on something to add, mark or measure in the model before Gordium can check them. Not a failure. (Every fail stays shown.)",
        PaneFilter.Review => "The other rules that need review: where the code leaves the decision to you, where the law reads more than one way, and rules Gordium leaves to you to check against the code's words, by section, each with its own tick. A tick never makes a rule pass. (Every fail stays shown.)",
        _ => null,
    };

    /// <summary>A filter's count, in rules (GOD-121, Ben 2026-12-21: one unit, the same on the button, the tree's lines,
    /// the rules it lists, the verdict line, the Summary and Excel): its rules of <see cref="FilterRules"/>, each once; 0
    /// for All.</summary>
    public static int FilterCount(PaneFilter f, StatusCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return StatusOfRules(f) is { } s ? counts.Of(s) : 0;
    }

    /// <summary>The status a filter's rules are counted under in the tree (each rule once, at its worst: <see cref="RuleStatus"/>):
    /// Needs input's the "?" count, Architect review's the "✎"; null for All.</summary>
    public static RowStatus? StatusOfRules(PaneFilter f) => f switch
    {
        PaneFilter.NeedsInput => RowStatus.NeedsYou,
        PaneFilter.Review => RowStatus.ByHand,
        _ => StatusOf(f),
    };

    /// <summary>The rules a filter holds (GOD-121): the one split every count of the pane, the Summary and Excel reads.
    /// Fail the rules failing somewhere; Needs input the rules in review any of whose places in review asks something to
    /// put in the model (<see cref="RuleWork.FromYou"/>, <see cref="ResultViews.NeedsInput(FixKind)"/>); Architect review
    /// every other rule in review (<see cref="RuleWork.ByHand"/>: a call, an open question about the law, the code's words
    /// to check); Pass the rules that comply everywhere (<see cref="RuleWork.Passes"/>). Each rule in at most one; null
    /// for All.</summary>
    public static IReadOnlySet<string>? FilterRules(PaneFilter f, RuleWork work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return StatusOfRules(f) switch
        {
            RowStatus.Fail => work.Fails,
            RowStatus.NeedsYou => work.NeedsInput,
            RowStatus.ByHand => work.ForReview,
            RowStatus.Pass => work.Passes,
            _ => null,
        };
    }

    /// <summary>A tree line's counts under a filter: that filter's alone, and the fails (every fail stays shown: safety
    /// rule 2), so a line under a filter counts what the filter lists below it, adding up to its button (GOD-121); All's
    /// every count.</summary>
    public static StatusCounts Shown(StatusCounts counts, PaneFilter f)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (StatusOfRules(f) is not { } s)
            return counts;
        return new StatusCounts(counts.Fail, s == RowStatus.NeedsYou ? counts.NeedsYou : 0, s == RowStatus.ByHand ? counts.ByHand : 0,
                                s == RowStatus.Pass ? counts.Pass : 0) { Done = s == RowStatus.ByHand ? counts.Done : 0 };
    }

    /// <summary>The colour a filter's button is drawn in: its status's; Needs input the Needs you amber, Architect review
    /// the by-hand blue its rows wear (the redesign's one palette: a filter and its rows share one colour); null for All.</summary>
    public static RowStatus? ColourOf(PaneFilter f) => StatusOf(f)
        ?? (f == PaneFilter.Review ? RowStatus.ByHand : JobsOf(f) is not null ? RowStatus.NeedsYou : null);

    // ---- words, icons, colours ------------------------------------------------------------------------------------

    /// <summary>A row's word: its job's (<see cref="TreeMark.Ask"/>: "Checklist", "Question", "Your fix" or "Gordium can't
    /// measure this yet", "Architect review"), else "To do" for a row waiting on the architect (no Needs you button since
    /// A4), else what it is where it isn't checked ("Doesn't apply", "Met as you stated": GOD-121, never "Not checked"),
    /// else its status's.</summary>
    public static string RowWord(TreeMark mark) => (mark ?? throw new ArgumentNullException(nameof(mark))).Ask switch
    {
        Job.Checklist => "Checklist",
        Job.Question => "Question",
        // whose fix (GOD-18): the architect's, or a limit of Gordium's own (never "Fix" for that)
        Job.Fix => mark.Limit ? Blockers.GordiumLimit : Blockers.YourFix,
        // only a row itself waiting on the architect says it: a place of a rule to check by hand that isn't checked yet
        // is listed under the filter (nothing hidden) but keeps its own word, "Not checked" (review round 1 of GOD-20)
        Job.Review when mark.Status is RowStatus.NeedsYou or RowStatus.ByHand => ReviewWord,
        _ => mark.Status == RowStatus.NeedsYou ? ToDoWord : WhyWord(mark) ?? Word(mark.Status),
    };

    /// <summary>The chip of a book a filter shows nothing of (GOD-121: never "–", which means only not checked).</summary>
    public const string HiddenWord = "Hidden by this filter";

    /// <summary>"Doesn't apply".</summary>
    public const string NotApplicableWord = "Doesn't apply";

    /// <summary>"Met as you stated".</summary>
    public const string MetAsStatedWord = "Met as you stated";

    /// <summary>The word of a grey row the checker did decide (GOD-121: a place the rule doesn't apply to, or met as the
    /// architect stated, was headed "Not checked"): "Doesn't apply", "Met as you stated"; null for any other row, whose
    /// grey "–" and "Not checked" mean only that Gordium didn't check it.</summary>
    public static string? WhyWord(TreeMark mark) => (mark ?? throw new ArgumentNullException(nameof(mark))).Why switch
    {
        NotApplicableWhy => NotApplicableWord,
        MetAsStatedWhy => MetAsStatedWord,
        _ => null,
    };

    /// <summary>A row's icon: its status's, but "○" for a place that doesn't apply and "=" for one met as stated, so "–"
    /// means one thing, not checked (GOD-121).</summary>
    public static string IconOf(TreeMark mark) => (mark ?? throw new ArgumentNullException(nameof(mark))).Why switch
    {
        NotApplicableWhy => "○",
        MetAsStatedWhy => "=",
        _ => Icon(mark.Status),
    };

    /// <summary>The why said under a grey row, or null where its word already says it (a place that doesn't apply: its
    /// word, "Doesn't apply", says it all; GOD-121, three lines said one thing).</summary>
    public static string? WhyWords(TreeMark mark) =>
        (mark ?? throw new ArgumentNullException(nameof(mark))).Why == NotApplicableWhy ? null : mark.Why;

    /// <summary>Whether a row's card quotes the code's own words: a fail's (what the code requires), and a row for
    /// architect review's (GOD-30: the architect decides it by reading them).</summary>
    public static bool QuotesTheCode(TreeMark mark) =>
        (mark ?? throw new ArgumentNullException(nameof(mark))).Status is RowStatus.Fail or RowStatus.ByHand
        || RowWord(mark) == ReviewWord;

    /// <summary>The word of a row waiting on the architect that asks no counted job.</summary>
    public const string ToDoWord = "To do";

    /// <summary>The job a result's word says, of those it asks (<paramref name="jobs"/>), the button order's first; null
    /// for none.</summary>
    public static Job? AskOf(JobTally? jobs, string rowId)
    {
        ArgumentNullException.ThrowIfNull(rowId);
        return AskOf(jobs, [rowId]);
    }

    /// <summary>The job a folded rule line's word says, of those its places ask, the button order's first; null for
    /// none. The line and its opened rows say the same job (review round: a folded call rule's line said "Check by
    /// hand" over rows saying "Your call", since GOD-20 "Architect review").</summary>
    public static Job? AskOf(JobTally? jobs, IEnumerable<string> rowIds)
    {
        ArgumentNullException.ThrowIfNull(rowIds);
        if (jobs is null)
            return null;
        var asked = new HashSet<Job>();
        foreach (var id in rowIds)
            if (jobs.RowJobs.TryGetValue(id, out var mine))
                asked.UnionWith(mine);
        foreach (var j in new[] { Job.Checklist, Job.Question, Job.Fix, Job.Review })
            if (asked.Contains(j))
                return j;
        return null;
    }

    public static string Word(RowStatus s) => s switch
    {
        RowStatus.Fail => "Fail",
        RowStatus.NeedsYou => "Needs you",
        RowStatus.ByHand => ReviewWord,                // GOD-30: one name, "Architect review", never "Check by hand"
        RowStatus.Pass => "Pass",
        _ => "Not checked",
    };

    public static string Icon(RowStatus s) => s switch
    {
        RowStatus.Fail => "✕",          // ✕
        RowStatus.NeedsYou => "?",
        RowStatus.ByHand => "✎",        // ✎
        RowStatus.Pass => "✓",          // ✓
        _ => "–",                       // –
    };

    /// <summary>A status's colour as a mark (an edge, a filled button): Fail red, Needs you amber, Architect review blue,
    /// Pass green, Not checked grey (the design of 2026-12-14).</summary>
    public static string Colour(RowStatus s) => s switch
    {
        RowStatus.Fail => PanelTokens.TreeFail,
        RowStatus.NeedsYou => PanelTokens.TreeNeeds,
        RowStatus.ByHand => PanelTokens.TreeByHand,
        RowStatus.Pass => PanelTokens.TreePass,
        _ => PanelTokens.StatusNa,
    };

    /// <summary>A status's edge once the results are out of date: the stale bar grey for every status (the redesign's
    /// "Check again / what changed", Ben approved 2026-12-19: an edit greys every result behind one banner, "with no
    /// colour left at all"; GOD-12 item 5 had kept Fail, Needs you and Check by hand dimmed in their hue). Never green,
    /// never a hatch; the row's words ("◷ … last check: Fail") still say what it was, so colour is never the only
    /// signal.</summary>
    public static string StaleColour(RowStatus s) => PanelTokens.StatusStaleBar;

    /// <summary>A status's colour as words (its icon, word and counts): the same hue, a shade that reads as text.</summary>
    public static string Ink(RowStatus s) => s switch
    {
        RowStatus.Fail => PanelTokens.TreeFailInk,
        RowStatus.NeedsYou => PanelTokens.TreeNeedsInk,
        RowStatus.ByHand => PanelTokens.TreeByHandInk,
        RowStatus.Pass => PanelTokens.TreePassInk,
        _ => PanelTokens.StatusNa,
    };

    public static string TagWord(NeedsTag t) => t switch
    {
        NeedsTag.Answer => "Answer",
        NeedsTag.FixModel => "Fix model",
        _ => "Measure",
    };

    /// <summary>"1 fail", "12 need you", "88 to check by hand", "140 pass".</summary>
    public static string CountWords(RowStatus s, int n) => s switch
    {
        RowStatus.Fail => n == 1 ? "1 fail" : $"{n} fail",
        RowStatus.NeedsYou => n == 1 ? "1 needs you" : $"{n} need you",
        RowStatus.ByHand => $"{n} to review",
        RowStatus.Pass => n == 1 ? "1 passes" : $"{n} pass",
        _ => $"{n} not checked",
    };

    /// <summary>A count beside its icon: "88", or for Architect review with some reviewed, "88 · 6 reviewed".</summary>
    public static string CountShort(RowStatus s, StatusCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return s == RowStatus.ByHand && counts.Done > 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{counts.ByHand} · {counts.Done} reviewed")
            : counts.Of(s).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>"88 to review, 6 reviewed by you": as a screen reader says the review count with some reviewed (GOD-30:
    /// the count stays whole; a Reviewed tick never changes a count).</summary>
    public static string ByHandWords(int all, int done) => $"{all} to review, {done} reviewed by you";

    /// <summary>The status a filter shows (null for All).</summary>
    public static RowStatus? StatusOf(PaneFilter f) => f switch
    {
        PaneFilter.Fail => RowStatus.Fail,
        PaneFilter.NeedsYou => RowStatus.NeedsYou,
        PaneFilter.ByHand => RowStatus.ByHand,
        PaneFilter.Pass => RowStatus.Pass,
        _ => null,
    };

    /// <summary>A filter button's words: "✕ Fail 1", "Needs input 20", "Architect review 300", "Architect review 300 · 6
    /// reviewed", "All": every button counts rules (<see cref="FilterCount"/>, GOD-121; plan A4's jobs retired).</summary>
    public static string ChipWords(PaneFilter f, StatusCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        if (FilterWord(f) is { } w)
            // its tree mark first ("? Needs input 253", "✎ Architect review 253"): the tree's "?" and "✎" counts are its
            return $"{Icon(StatusOfRules(f)!.Value)} {w} {CountShort(StatusOfRules(f)!.Value, counts)}";
        return StatusOf(f) is { } s ? $"{Icon(s)} {Word(s)} {CountShort(s, counts)}" : "All";
    }

    /// <summary>Said under a "Not checked" row the checker answered with "met as you stated".</summary>
    public const string MetAsStatedWhy = "Met as you stated: Gordium didn't measure it";

    /// <summary>Said under a "Not checked" row that doesn't apply here.</summary>
    public const string NotApplicableWhy = "Doesn't apply to this building";

    /// <summary>Said under a row of a law whose rules didn't run on this check.</summary>
    public const string LawDownWhy = "This law's rules didn't run on this check: the next check runs them";

    // ---- the filter, kept among the pane's open keys ----------------------------------------------------------------

    public const string FilterPrefix = "filter:";

    public static string FilterKey(PaneFilter f) => FilterPrefix + f.ToString().ToLowerInvariant();

    /// <summary>The filter a button's key names (<see cref="FilterKey"/>), or null for any other key.</summary>
    public static PaneFilter? FilterFromKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        foreach (var f in Keyed)
            if (key == FilterKey(f))
                return f;
        return null;
    }

    /// <summary>The filter chosen among the open keys (All when none is).</summary>
    public static PaneFilter FilterOf(IReadOnlySet<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var f in Keyed)
            if (f != PaneFilter.All && open.Contains(FilterKey(f)))
                return f;
        return PaneFilter.All;
    }

    /// <summary>The filter a check opens on: Fail when anything fails (the coordinator's decision, 2026-12-14: the first
    /// fail was some 170 words down under All), else All. The tree under it is still by book, chapter and section, and
    /// All one click away; the verdict and the counts are the same either way.</summary>
    public static PaneFilter OpensOn(ResultViewsModel model) => OpensOn(model, null);

    /// <summary>The few grey words or the mark a tree line keeps beside its counts (the compact lines, review round 1,
    /// finding 1): a line Gordium doesn't check yet ("Chapters 1–2") the tree's grey "not checked" mark (–), its words
    /// "Not checked by Gordium yet" on hover (<see cref="AsideTip"/>), in its screen-reader name and in Details' coverage
    /// lines (GOD-12 item 6: the words beside every such group crowded the tree); a line with nothing to check keeps its
    /// words "Nothing to check here", so the two never look alike; the same mark (–) where something inside isn't checked
    /// yet, one mark so the line's name keeps its room (the render of 2026-12-14 cut "2025 Building Code" to "2025 Bu…"
    /// beside "part not checked"); else none.</summary>
    public static string? Aside(CodeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Greyed)
            return node.State == CodeState.NotCheckedYet ? NotCheckedMark : node.Line;
        return node.Line.Contains("not checked yet", StringComparison.Ordinal) ? PartNotChecked : null;
    }

    /// <summary>What a tree line's mark means, on hover: "Not checked by Gordium yet" for a line not checked, what
    /// <see cref="PartNotChecked"/> means for a part; null where the line's words are shown (nothing to hover for).</summary>
    public static string? AsideTip(CodeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Greyed)
            return node.State == CodeState.NotCheckedYet ? node.Line : null;
        return Aside(node) == PartNotChecked ? PartNotCheckedWords : null;
    }

    /// <summary>Beside a line Gordium doesn't check yet: Not checked's grey mark, the tree's own (<see cref="Icon"/>).</summary>
    public const string NotCheckedMark = "–";

    /// <summary>Shown beside a line's counts when something inside it isn't checked yet: Not checked's grey mark.</summary>
    public const string PartNotChecked = "–";

    /// <summary>What the grey mark means, on hover.</summary>
    public const string PartNotCheckedWords = "Part of this isn't checked by Gordium yet (Details says what)";

    /// <summary>The filter a check of a project opens on, given the filter the architect had on its check before (null
    /// for a project's first check here): that one kept (a "Save and check again" never takes them off the questions
    /// they are answering: review of #481), but Fail with nothing failing any more is All; a first check, Fail when
    /// anything fails, else All.</summary>
    public static PaneFilter OpensOn(ResultViewsModel model, PaneFilter? before)
    {
        ArgumentNullException.ThrowIfNull(model);
        var fails = model.Sets is not null && model.Work.Fails.Count > 0;
        return before switch
        {
            null => fails ? PaneFilter.Fail : PaneFilter.All,
            PaneFilter.Fail when !fails => PaneFilter.All,
            { } kept => kept,
        };
    }

    /// <summary>Chooses <paramref name="f"/> among the open keys: every other filter's key taken away (one at a time).</summary>
    public static void Choose(ISet<string> open, PaneFilter f)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var other in Keyed)
            open.Remove(FilterKey(other));
        if (f != PaneFilter.All)
            open.Add(FilterKey(f));
    }

    /// <summary>The filter a button's key chooses, pressed while <paramref name="now"/> is chosen: its own, or All when it
    /// is the one chosen already (pressed again, it lets go).</summary>
    public static PaneFilter Pressed(PaneFilter now, PaneFilter pressed) => pressed == now ? PaneFilter.All : pressed;

    // ---- statuses ---------------------------------------------------------------------------------------------------

    /// <summary>A rule's status, as the verdict line counts it (<see cref="RuleWork"/>): fails, waits on you, to check by
    /// hand, complies everywhere (Pass), else not checked (not counted on the buttons).</summary>
    public static RowStatus RuleStatus(RuleWork work, string rule, Verdict worst)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(rule);
        if (work.Fails.Contains(rule))
            return RowStatus.Fail;
        if (work.NeedsInput.Contains(rule))
            return RowStatus.NeedsYou;
        if (work.ForReview.Contains(rule))
            return RowStatus.ByHand;
        // Pass the rules that comply everywhere (RuleWork.Passes, the Pass button's: GOD-121, one set), never another
        return work.Passes.Contains(rule) && worst == Verdict.Complies ? RowStatus.Pass : RowStatus.NotChecked;
    }

    /// <summary>The kind of the first thing each result in review asks of the architect, by result id (What to fix's groups
    /// of every result, in their order: <see cref="ResultViews.FromYou(FixKind)"/>).</summary>
    public static IReadOnlyDictionary<string, FixKind> AskKinds(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var kinds = new Dictionary<string, FixKind>(StringComparer.Ordinal);
        // what is put in the model alone (GOD-121): an open question about the law is architect review, its row blue
        foreach (var g in (model.WholeFix ?? model.Fix).Where(g => ResultViews.NeedsInput(g.Kind)))
            foreach (var r in g.Rows.Concat(g.Cards.SelectMany(c => c.Rows)))
                kinds.TryAdd(r.Id, g.Kind);
        return kinds;
    }

    public static NeedsTag TagOf(FixKind kind) => kind switch
    {
        FixKind.Mark or FixKind.FixModel => NeedsTag.FixModel,
        FixKind.Measure or FixKind.Survey => NeedsTag.Measure,
        _ => NeedsTag.Answer,
    };

    /// <summary>A row's own status: what it is in this place (a rule failing elsewhere may comply here, and says so).
    /// Pass only for the checker's "complies" (safety rule 3): what is met as stated, doesn't apply or isn't checked is
    /// grey; a result in review needs you where it asks you something (or where the checker tells nothing apart), else
    /// it is to check by hand; a law's that didn't run is not checked.</summary>
    public static TreeMark MarkOf(ResultRow row, RuleWork work, IReadOnlyDictionary<string, FixKind> asks, int depth)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(asks);
        switch (row.Verdict)
        {
            case Verdict.DoesNotComply:
                return new TreeMark(RowStatus.Fail, null, depth);
            case Verdict.Complies when row.Tone == Tone.Complies:
                return new TreeMark(RowStatus.Pass, null, depth);
            case Verdict.Complies:                              // a word the add-in doesn't know: never green
                return new TreeMark(RowStatus.NotChecked, null, depth);
            case Verdict.NeedsReview:
                if (work.LawsDown.Contains(row.RuleKey))
                    return new TreeMark(RowStatus.NotChecked, null, depth, LawDownWhy);
                if (asks.TryGetValue(row.Id, out var kind))
                    return new TreeMark(RowStatus.NeedsYou, TagOf(kind), depth);
                // an answer that tells nothing apart asks nothing to put in the model: architect review (GOD-121)
                return new TreeMark(RowStatus.ByHand, null, depth);
            case Verdict.MetAsStated:
                return new TreeMark(RowStatus.NotChecked, null, depth, MetAsStatedWhy);
            case Verdict.NotApplicable:
                return new TreeMark(RowStatus.NotChecked, null, depth, NotApplicableWhy);
            default:
                return new TreeMark(RowStatus.NotChecked, null, depth, work.LawsDown.Contains(row.RuleKey) ? LawDownWhy : null);
        }
    }

    private static int Rank(RowStatus s) => s switch
    {
        RowStatus.Fail => 0,
        RowStatus.NeedsYou => 1,
        RowStatus.ByHand => 2,
        RowStatus.NotChecked => 3,
        _ => 4,
    };

    /// <summary>The worse of two statuses (a node's edge: its worst row; grey before green).</summary>
    public static RowStatus Worse(RowStatus a, RowStatus b) => Rank(a) <= Rank(b) ? a : b;

    // ---- the counts -------------------------------------------------------------------------------------------------

    /// <summary>The tree's counts and colours: each node's counts (its rules, each counted once, at the first place in
    /// the code's order it has its worst verdict, so the books' counts add up to the buttons'), each node's edge (its
    /// worst row) and each result's status.</summary>
    public sealed class Tally
    {
        internal Tally(Dictionary<CodeNode, StatusCounts> counts, Dictionary<CodeNode, RowStatus> edges,
                       Dictionary<string, TreeMark> marks, StatusCounts total, Dictionary<CodeNode, HashSet<RowStatus>> inside,
                       Dictionary<CodeNode, int>? notChecked = null, Dictionary<CodeNode, int>? lawsDown = null)
        {
            Counts = counts;
            NotChecked = notChecked ?? new Dictionary<CodeNode, int>(ReferenceEqualityComparer.Instance);
            LawsDown = lawsDown ?? new Dictionary<CodeNode, int>(ReferenceEqualityComparer.Instance);
            Edges = edges;
            Marks = marks;
            Total = total;
            _inside = inside;
        }

        private readonly Dictionary<CodeNode, HashSet<RowStatus>> _inside;

        /// <summary>Each node's counts (by reference: two nodes alike are two nodes).</summary>
        public IReadOnlyDictionary<CodeNode, StatusCounts> Counts { get; }

        /// <summary>Each node's rules not checked, those of the verdict's "N not checked" (<see cref="RuleWork.NotChecked"/>:
        /// no filter button counts them; a filter's grey line says them: review round 4 of GOD-28), each rule once, where
        /// <see cref="Counts"/> counts it.</summary>
        public IReadOnlyDictionary<CodeNode, int> NotChecked { get; }

        /// <summary>Each node's laws that didn't run, the verdict's "N laws didn't run" (<see cref="RuleWork.LawsDown"/>),
        /// said apart on a filter's grey line as the verdict says them (review rounds 6 and 7 of GOD-28).</summary>
        public IReadOnlyDictionary<CodeNode, int> LawsDown { get; }

        /// <summary>Each node's edge: the status of its worst row (not checked where it holds none, or isn't all checked).</summary>
        public IReadOnlyDictionary<CodeNode, RowStatus> Edges { get; }

        /// <summary>Each result's status, by id (depth 0: the tree sets the depth it draws it at).</summary>
        public IReadOnlyDictionary<string, TreeMark> Marks { get; }

        /// <summary>The books' counts added up: the buttons' counts (pinned equal to the verdict line's).</summary>
        public StatusCounts Total { get; }

        /// <summary>Whether a node holds a row of <paramref name="s"/>.</summary>
        public bool Holds(CodeNode n, RowStatus s) => _inside.TryGetValue(n, out var set) && set.Contains(s);
    }

    /// <summary>The tally of <paramref name="model"/>'s tree (<see cref="ResultViewsModel.Code"/>).</summary>
    public static Tally Count(ResultViewsModel model, HandChecks? checks = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var work = model.Work;
        var done = HandChecks.DoneRules(work, checks);
        var asks = AskKinds(model);
        var all = new List<ResultRow>();
        void Collect(CodeNode n)
        {
            all.AddRange(n.Rows);
            foreach (var c in n.Children)
                Collect(c);
        }
        foreach (var b in model.Code)
            Collect(b);
        var worst = RuleCounts.ByRule(all.Select(r => (r.Verdict, r.RuleKey)));
        // each rule's home: the first of its results, in the code's order, with its worst verdict
        var home = new Dictionary<string, string>(StringComparer.Ordinal);       // rule -> result id
        foreach (var r in all)
            if (r.Verdict == worst[r.RuleKey])
                home.TryAdd(r.RuleKey, r.Id);
        var marks = new Dictionary<string, TreeMark>(StringComparer.Ordinal);
        foreach (var r in all)
        {
            var m = MarkOf(r, work, asks, 0);
            // the tick, where offered: never the status (a ticked row is still to check by hand: HandChecks rule 1)
            marks.TryAdd(r.Id, HandChecks.Offered(r, m, work) ? m with { Done = checks?.Has(r) == true } : m);
        }
        var counts = new Dictionary<CodeNode, StatusCounts>(ReferenceEqualityComparer.Instance);
        var edges = new Dictionary<CodeNode, RowStatus>(ReferenceEqualityComparer.Instance);
        var inside = new Dictionary<CodeNode, HashSet<RowStatus>>(ReferenceEqualityComparer.Instance);
        var counted = new HashSet<string>(StringComparer.Ordinal);
        var notChecked = new Dictionary<CodeNode, int>(ReferenceEqualityComparer.Instance);
        var lawsDown = new Dictionary<CodeNode, int>(ReferenceEqualityComparer.Instance);
        (StatusCounts, RowStatus?) Walk(CodeNode n)
        {
            var c = StatusCounts.Zero;
            var nc = 0;
            var ld = 0;
            RowStatus? edge = null;
            var holds = new HashSet<RowStatus>();
            foreach (var child in n.Children)
            {
                var (cc, ce) = Walk(child);
                c = c.Plus(cc);
                nc += notChecked[child];
                ld += lawsDown[child];
                if (ce is { } e)
                    edge = edge is { } had ? Worse(had, e) : e;
                holds.UnionWith(inside[child]);
            }
            var onlyNotApplying = false;
            foreach (var r in n.Rows)
            {
                var m = marks[r.Id];
                // a place the rule doesn't apply to never greys what complies beside it (the counts and the node's own
                // state rank it below complies: review round 3); alone, it is not checked
                if (m.Why == NotApplicableWhy)
                    onlyNotApplying = true;
                else
                    edge = edge is { } had ? Worse(had, m.Status) : m.Status;
                holds.Add(m.Status);
                if (home[r.RuleKey] == r.Id && counted.Add(r.RuleKey))
                {
                    var st = RuleStatus(work, r.RuleKey, worst[r.RuleKey]);
                    c = c.With(st);
                    // the rules the verdict's "N not checked" counts, no other (review round 5: a rule that doesn't
                    // apply, or met as stated, was checked), and the laws that didn't run apart, as it says them (round
                    // 6: they were counted nowhere, no filter showing them; round 7: said as the verdict says them)
                    if (work.NotChecked.Contains(r.RuleKey))
                        nc++;
                    else if (work.LawsDown.Contains(r.RuleKey))
                        ld++;
                    if (st == RowStatus.ByHand && done.Contains(r.RuleKey))
                        c = c with { Done = c.Done + 1 };
                }
            }
            if (edge is null && onlyNotApplying)
                edge = RowStatus.NotChecked;
            // a node holding nothing, or part of it not checked, is never green
            var shown = edge is null ? RowStatus.NotChecked
                : edge == RowStatus.Pass && n.State != CodeState.Complies ? RowStatus.NotChecked : edge.Value;
            counts[n] = c;
            notChecked[n] = nc;
            lawsDown[n] = ld;
            edges[n] = shown;
            inside[n] = holds;
            return (c, edge is null ? null : shown);
        }
        var total = StatusCounts.Zero;
        foreach (var b in model.Code)
            total = total.Plus(Walk(b).Item1);
        return new Tally(counts, edges, marks, total, inside, notChecked, lawsDown);
    }

    /// <summary>The buttons' counts: the verdict line's (<see cref="RuleWork"/>): fails, rules waiting on you, to check by
    /// hand, and rules that comply everywhere.</summary>
    public static StatusCounts Buttons(RuleWork work, IReadOnlySet<string>? done = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        return new StatusCounts(work.Fails.Count, work.NeedsInput.Count, work.ForReview.Count, work.Complies)
        {
            Done = done?.Count(work.ByHand.Contains) ?? 0,
        };
    }

    /// <summary>A rule line's status, of its places: the worst, a place it doesn't apply to left out unless every place
    /// is one (as the counts rank it: review round 3, a rule complying at two places and not applying at a third read
    /// "Not checked" while counted a pass).</summary>
    public static RowStatus LineStatus(IEnumerable<TreeMark> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        var all = places.ToList();
        var applying = all.Where(m => m.Why != NotApplicableWhy).Select(m => m.Status).ToList();
        return applying.Count > 0 ? applying.Aggregate(Worse) : RowStatus.NotChecked;
    }

    /// <summary>A filter button's name for a screen reader; once stale, said as the last check's ("Last check: ✓ Pass
    /// 140"), never as current (review round 3).</summary>
    public static string ChipName(PaneFilter filter, StatusCounts counts, bool stale, bool chosen) =>
        (stale ? "Last check: " : "") + ChipWords(filter, counts) + (chosen ? ", chosen" : "");

    /// <summary>A row's status in words: "✓ Pass"; once stale, "◷ Stale · last check: Pass", never a status said as
    /// current over results that may not hold now (review round 2: a stale row still read "✓ Pass").</summary>
    public static string StatusText(TreeMark mark, bool stale)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return stale ? $"{StaleIcon} Stale · last check: {RowWord(mark)}"
            : mark.Done == true ? ReviewedText
            : $"{IconOf(mark)} {RowWord(mark)}";
    }

    /// <summary>A ticked row's status words (GOD-30): "✎ Reviewed by you · still open", drawn grey, never a ✓ and never
    /// green: Reviewed is the architect's own note, and the rule stays open and counted.</summary>
    public static readonly string ReviewedText = $"{Icon(RowStatus.ByHand)} Reviewed by you · still open";

    /// <summary>Said of a ticked row to a screen reader, after its status (still "Architect review").</summary>
    public const string DoneSpoken = "reviewed by you, still open";

    /// <summary>The clock said before a stale row's last status.</summary>
    public const string StaleIcon = "◷";

    /// <summary>The "Needs you" tag a row shows beside its word: none for a fix that is Gordium's limit (live eval of #518:
    /// "Gordium can't measure this yet [Fix model]"), its tag otherwise.</summary>
    public static NeedsTag? ShownTag(TreeMark mark) =>
        (mark ?? throw new ArgumentNullException(nameof(mark))).Limit && mark.Tag is NeedsTag.FixModel or NeedsTag.Measure ? null : mark.Tag;

    /// <summary>A row's name for a screen reader: its status (once stale, the stale words first), its tag, its rule.</summary>
    public static string RowName(TreeMark mark, bool stale, string name)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var said = $"{RowWord(mark)}{(ShownTag(mark) is { } t ? " (" + TagWord(t) + ")" : "")}{(mark.Done == true ? ", " + DoneSpoken : "")}";
        return stale ? $"{StatusLook.Word(PanelStatus.Stale)}. Last check: {said}: {name}" : $"{said}: {name}";
    }

    // ---- the tree's entries ---------------------------------------------------------------------------------------

    private static string NodeKey(string parent, int index) => parent + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Your answer applies to all 14 rules that ask it, in 2 code books (…)": said under a question asked on its
    /// row, beside Save.</summary>
    public static string AppliesWords(int rules, IReadOnlyList<string> books)
    {
        ArgumentNullException.ThrowIfNull(books);
        var all = rules == 1 ? "the 1 rule that asks it" : $"all {rules} rules that ask it";
        var where = books.Count switch
        {
            0 => "",
            1 => $", in the {books[0]}",
            _ => $", in {books.Count} code books ({string.Join("; ", books)})",
        };
        return $"Your answer applies to {all}{where}.";
    }

    /// <summary>The code books <paramref name="rows"/> are in, in the books' order.</summary>
    public static IReadOnlyList<string> BooksOf(ResultViewsModel model, IReadOnlyDictionary<string, string> bookOf, IEnumerable<ResultRow> rows)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(bookOf);
        ArgumentNullException.ThrowIfNull(rows);
        var mine = rows.Select(r => bookOf.TryGetValue(r.Id, out var b) ? b : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. model.Code.Select(b => b.Title).Distinct(StringComparer.Ordinal).Where(mine.Contains)];
    }

    /// <summary>The questions the rows in review ask, by result id (the questions card's: a follow-up held back is asked
    /// on its parent): every question a result asks, in the card's order (review round 1 of GOD-12 PR 7: only its first
    /// was drawn, and with the flat list gone a second question could be reached nowhere), each with the card holding
    /// every result that asks it.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<ProjectQuestion>> QuestionsByRow(ResultViewsModel model, IReadOnlyList<SetupField>? fields, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        var byRow = new Dictionary<string, List<ProjectQuestion>>(StringComparer.Ordinal);
        foreach (var g in (model.WholeFix ?? model.Fix).Where(g => g.Kind == FixKind.Answer))
            foreach (var q in ProjectQuestions.Of(g, fields, draft))
                foreach (var r in q.Card.Rows)
                {
                    if (!byRow.TryGetValue(r.Id, out var mine))
                        byRow[r.Id] = mine = [];
                    if (!mine.Any(m => m.Card.Key == q.Card.Key))
                        mine.Add(q);
                }
        return byRow.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<ProjectQuestion>)kv.Value, StringComparer.Ordinal);
    }

    /// <summary>The tree's entries, pruned by <paramref name="filter"/> (fails always kept: safety rule 2): each book,
    /// chapter and section with its counts and edge; an open section's rules, each a row with its status (a rule of more
    /// than one place, none failing, one line opening to them); a question asked on its row with its control, once per
    /// section, and, once answered, what the answer applies to and Save.</summary>
    internal static void Entries(List<ListEntry> entries, ResultViewsModel model, Tally tally, PaneFilter filter,
                                 IReadOnlySet<string> open, IReadOnlyDictionary<string, ListRow> byId, bool stale,
                                 IReadOnlyList<SetupField>? fields, SetupDraft? draft, JobTally? jobs = null, bool grouped = true,
                                 IReadOnlyDictionary<string, ElementFacts>? facts = null, HandChecks? checks = null)
    {
        var want = StatusOf(filter);
        // under Architect review, each law section's rules to check by hand with its "I checked the by-hand rules here" (GOD-20)
        var hand = filter == PaneFilter.Review && model.Work.Told ? HandSections.Of(model) : null;
        // a filter lists its own rules (GOD-121: FilterRules, the rules its button counts, each listed and counted in
        // the tree once), and every fail (safety rule 2): Needs input and Architect review every open place of each of
        // their rules (a place in review, or of a rule to check by hand), Pass the places of its rules that comply; a
        // failing rule's places in review are listed too where they ask the filter's job, as before (never only under All)
        var job = JobsOf(filter);
        var tallied = jobs ?? JobTally.None;
        var mine = FilterRules(filter, model.Work);
        var questions = fields is null ? new Dictionary<string, IReadOnlyList<ProjectQuestion>>() : QuestionsByRow(model, fields, draft);
        var answers = model.Fix.FirstOrDefault(g => g.Kind == FixKind.Answer) ?? model.WholeFix?.FirstOrDefault(g => g.Kind == FixKind.Answer);
        var bookOf = CalmPane.BookOf(model);
        bool Shows(ResultRow r, RowStatus s)
        {
            if (mine is null || s == RowStatus.Fail)
                return true;
            if (job is { } j)
                return mine.Contains(r.RuleKey) ? tallied.RowJobs.ContainsKey(r.Id)
                     : model.Work.Fails.Contains(r.RuleKey) && tallied.AsksAny(r.Id, j);
            return s == want && mine.Contains(r.RuleKey);
        }
        var listing = new Dictionary<CodeNode, bool>(ReferenceEqualityComparer.Instance);
        bool NodeShows(CodeNode n)
        {
            if (listing.TryGetValue(n, out var had))
                return had;
            var shows = mine is null || n.Rows.Any(r => tally.Marks.TryGetValue(r.Id, out var m) && Shows(r, m.Status)) || n.Children.Any(NodeShows);
            listing[n] = shows;
            return shows;
        }
        var filtered = want is not null || job is not null;
        // a result asking a fix said a limit of Gordium's own where every fix it asks is one (GOD-18)
        bool LimitOf(string id) => AskOf(jobs, id) == Job.Fix && tallied.GordiumFix.Contains(id);
        HashSet<string>? asked = null;                     // the questions asked in the section being drawn
        // the section's lines ticked "Reviewed", gathered for its "Reviewed by you (N)" at its end (GOD-12 item
        // 2b): where they are listed alone, never their status, counts or filter
        List<ListEntry>? byYou = null;
        HashSet<string>? byYouHolds = null;               // its results: what "Reviewed by you (N)" counts (review round 2:
                                                           // it counted rule lines, a line of 3 places as 1, and called them results)

        // a row's line, into the section's "Reviewed by you" when ticked done (a place under a rule's line stays under it)
        void Row(ResultRow r, int depth, List<ListEntry>? into = null, bool inGroup = false)
        {
            if (!byId.TryGetValue(r.Id, out var p) || !tally.Marks.TryGetValue(r.Id, out var mark))
                return;
            var to = into ?? (byYou is not null && mark.Done == true ? byYou : entries);
            if (into is null && ReferenceEquals(to, byYou))
                byYouHolds!.Add(r.Id);
            to.Add(new ListRowEntry(p) { Mark = mark with { Depth = depth, Ask = AskOf(jobs, r.Id), InGroup = inGroup, Limit = LimitOf(r.Id) } });
            if (mark.Status == RowStatus.NeedsYou)
                Questions(r, to);
        }

        // every question a result in review asks not yet asked in the section, each once, each on its own key
        void Questions(ResultRow r, List<ListEntry> to)
        {
            if (!questions.TryGetValue(r.Id, out var mine) || asked is null)
                return;
            foreach (var q in mine)
            {
                if (!asked.Add(q.Card.Key))
                    continue;
                var books = BooksOf(model, bookOf, q.Card.Rows);
                var status = stale ? PanelStatus.Stale : PanelStatus.Review;
                to.Add(new QuestionEntry(q, CalmPane.OnRowKey(r.Id, q.Card.Key), false, status) { Books = books.Count, OnRow = true });
                // what an answer applies to and Save, always under it (never brought in by the first key typed: a list
                // drawn again under the typing took the keyboard from the box, review round 1)
                if (q.Field is not null && answers is not null)
                    to.Add(new AnswerFootEntry(answers, [q], null)
                    {
                        Note = AppliesWords(RuleCounts.Rules(q.Card.Rows), books),
                        Elsewhere = ResultViewList.Elsewhere(model, answers, [q], fields, draft),
                    });
            }
        }

        // a rule's results as drawn (GOD-17): each run of one rule, status, job and cause one group line (its questions
        // under it, once), opened to its results; every other result its row. Only how they are drawn changes: each result
        // is listed once, with its own status, and every count stays the tally's
        void Grouped(IReadOnlyList<ResultRow> rows, int depth, string scope, List<ListEntry>? into = null)
        {
            if (!grouped)
            {
                foreach (var r in rows)
                    Row(r, depth, into);
                return;
            }
            Func<ResultRow, TreeMark> markOf = r => tally.Marks.TryGetValue(r.Id, out var m) ? m with { Ask = AskOf(jobs, r.Id), Limit = LimitOf(r.Id) }
                                                                                               : new TreeMark(RowStatus.NotChecked, null, 0);
            foreach (var (row, group) in IssueGroups.Of([.. rows.Where(r => byId.ContainsKey(r.Id) && tally.Marks.ContainsKey(r.Id))], markOf, scope, facts))
            {
                if (row is not null)
                {
                    Row(row, depth, into);
                    continue;
                }
                var g = group!;
                var to = into ?? entries;
                var groupOpen = open.Contains(g.Key);
                var placed = byId[g.Rows[0].Id].Status;
                to.Add(new IssueGroupEntry(g, groupOpen, placed) { Mark = new TreeMark(g.Status, null, depth, g.Why) { Ask = g.Ask, Limit = g.Limit } });
                if (g.Status == RowStatus.NeedsYou)
                    foreach (var r in g.Rows)
                        Questions(r, to);
                if (groupOpen)
                    foreach (var r in g.Rows)
                        Row(r, depth + 1, to, inGroup: true);
            }
        }

        void Node(CodeNode n, string key, int depth)
        {
            if (!NodeShows(n) || (filtered && n.Greyed))
                return;
            if (n.Level == CodeLevel.Rule && n.Rows.Count > 0)
            {
                var rows = n.Rows.Where(r => tally.Marks.TryGetValue(r.Id, out var m) && Shows(r, m.Status)).ToList();
                // a rule of one place, or one failing somewhere: its rows, never under a rule line (repeated fails of one cause one
        // red issue group line, GOD-17: a red line never holds anything but fails);
                // under a filter its rows too, each its own place's status: a folded line speaks for the whole rule, and
                // of only the places a filter keeps it said "✓ Pass" for a rule still open (review round 2)
                if (filtered || rows.Count == 1 || rows.Any(r => tally.Marks[r.Id].Status == RowStatus.Fail))
                {
                    Grouped(rows, depth, key);
                    return;
                }
                if (rows.Count == 0)
                    return;
                var worst = RuleCounts.ByRule(rows.Select(r => (r.Verdict, r.RuleKey)))[rows[0].RuleKey];
                var lineStatus = LineStatus(rows.Select(r => tally.Marks[r.Id]));
                var lineOpen = open.Contains(key);
                var placed = rows.Where(r => r.Verdict == worst).Select(r => byId.TryGetValue(r.Id, out var pp) ? pp.Status : (PanelStatus?)null)
                                 .OfType<PanelStatus>().DefaultIfEmpty(stale ? PanelStatus.Stale : PanelStatus.Review).First();
                // a rule whose every place is ticked done: its line (and its places) in "Reviewed by you"
                var lineTo = byYou is not null && rows.All(r => tally.Marks[r.Id].Done == true) ? byYou : entries;
                if (ReferenceEquals(lineTo, byYou))
                    byYouHolds!.UnionWith(rows.Select(r => r.Id));
                lineTo.Add(new RuleLineEntry(key, rows[0].RuleKey, ResultViewList.RuleLineName(rows), worst, placed, rows, lineOpen)
                { Mark = new TreeMark(lineStatus, null, depth) { Ask = AskOf(jobs, rows.Select(r => r.Id)),
                                                                 Limit = AskOf(jobs, rows.Select(r => r.Id)) == Job.Fix && rows.All(r => LimitOf(r.Id)) } });
                // opened: its places, grouped where they have more than one cause (one cause: the line is that group)
                if (lineOpen)
                {
                    // (its places ticked done leave for "Reviewed by you": the rest one group is still the line's own: review round 1)
                    var items = IssueGroups.Of(rows, r => tally.Marks[r.Id] with { Ask = AskOf(jobs, r.Id), Limit = LimitOf(r.Id) }, key, facts);
                    if (items.Count(i => i.Group is not null) == 1 && items.All(i => i.Group is not null || tally.Marks[i.Row!.Id].Done == true))
                        foreach (var r in rows)
                            Row(r, depth + 1, lineTo);
                    else
                        Grouped(rows, depth + 1, key, lineTo);
                }
                return;
            }
            var canOpen = n.Children.Count > 0 || n.Rows.Count > 0;
            var isOpen = canOpen && open.Contains(key);
            // under a filter, its own count and the fails alone: the line counts what it lists (GOD-121)
            var counts = Shown(tally.Counts.TryGetValue(n, out var c) ? c : StatusCounts.Zero, filter);
            var edge = tally.Edges.TryGetValue(n, out var e) ? e : RowStatus.NotChecked;
            entries.Add(new CodeNodeEntry(n, key, depth, isOpen, canOpen, ResultViewList.StatusOf(n.State, stale)) { Counts = counts, Edge = edge });
            if (!isOpen)
                return;
            // the section's one tick for its rules to check by hand, at its head: ticks every open place of exactly them
            if (hand is not null && hand.ByNode.TryGetValue(n, out var handSection) && handSection.Places.Count > 0)
                entries.Add(new HandSectionTickEntry(key + HandSections.Suffix, handSection, depth + 1, HandSections.Done(handSection, checks), stale));
            var outer = asked;
            var (outerYou, outerHolds) = (byYou, byYouHolds);
            var section = n.Rows.Count > 0 || n.Children.Any(ch => ch.Level == CodeLevel.Rule);    // a section (or a book of rules)
            if (section)
            {
                asked = new HashSet<string>(StringComparer.Ordinal);
                (byYou, byYouHolds) = (new List<ListEntry>(), new HashSet<string>(StringComparer.Ordinal));
            }
            else
                (byYou, byYouHolds) = (null, null);
            for (var i = 0; i < n.Children.Count; i++)
                Node(n.Children[i], NodeKey(key, i), depth + 1);
            Grouped([.. n.Rows.Where(r => tally.Marks.TryGetValue(r.Id, out var m) && Shows(r, m.Status))], depth + 1, key);
            // what was ticked done, folded at the section's end (GOD-12 item 2b)
            if (byYou is { Count: > 0 } done)
            {
                var groupKey = CheckedByYou.KeyOf(key);
                var groupOpen = open.Contains(groupKey);
                entries.Add(new CheckedByYouEntry(groupKey, byYouHolds!.Count, byYouHolds, groupOpen, depth + 1, stale, "result"));
                if (groupOpen)
                    entries.AddRange(done);
            }
            asked = outer;
            (byYou, byYouHolds) = (outerYou, outerHolds);
        }

        for (var i = 0; i < model.Code.Count; i++)
            Node(model.Code[i], NodeKey("", i), 0);
        // a filter never hides a book silently (Ben, 2026-12-20): each book it shows nothing of, one grey line
        if (filtered)
            foreach (var book in model.Code)
                if ((!NodeShows(book) || book.Greyed) && !ZoningSwitch.On && FailLetter.BookName(book.Title) == ResultViews.ZoningOffTitle)
                    entries.Add(new HiddenBookEntry(ResultViews.ZoningOffTitle, ZoningSwitch.NotCheckedLine, stale) { ZoningOff = true });
                else if (!NodeShows(book) || book.Greyed)
                {
                    var rules = tally.Counts.TryGetValue(book, out var bc) ? bc.Fail + bc.NeedsYou + bc.ByHand + bc.Pass : 0;
                    var lawsDown = tally.LawsDown.TryGetValue(book, out var bl) ? bl : 0;
                    entries.Add(new HiddenBookEntry(FailLetter.BookName(book.Title), FailLetter.HiddenWords(FailLetter.BookName(book.Title), filter,
                        rules, tally.NotChecked.TryGetValue(book, out var bn) ? bn : 0, lawsDown, DownWhy(book, model.Work)), stale)
                        { LawDown = rules == 0 && lawsDown > 0 });
                }
    }

    /// <summary>Why a book's law didn't run (<see cref="RuleWork.LawsDownWhy"/>), from its first line of a law down in the
    /// code's order; null where none says.</summary>
    private static string? DownWhy(CodeNode book, RuleWork work)
    {
        foreach (var r in book.Rows)
            if (work.LawsDownWhy.TryGetValue(r.RuleKey, out var why))
                return why;
        return book.Children.Select(c => DownWhy(c, work)).FirstOrDefault(w => w is not null);
    }

    /// <summary>The keys that open the tree down to every failing result: its book, chapter, section (and rule): a book
    /// with a fail opens to the failing section on first view; every other book starts folded.</summary>
    public static IEnumerable<string> FailPaths(ResultViewsModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var keys = new List<string>();
        void Walk(CodeNode n, string key, List<string> path)
        {
            path.Add(key);
            if (n.Rows.Any(r => r.Verdict == Verdict.DoesNotComply))
                foreach (var k in path)
                    if (!keys.Contains(k))
                        keys.Add(k);
            for (var i = 0; i < n.Children.Count; i++)
                Walk(n.Children[i], NodeKey(key, i), path);
            path.RemoveAt(path.Count - 1);
        }
        for (var i = 0; i < model.Code.Count; i++)
            Walk(model.Code[i], NodeKey("", i), []);
        return keys;
    }
}
