using System.Text.Json;
using System.Text.RegularExpressions;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>How a row, a group or a count is coloured: red, amber, green, or grey (a rule set aside with its
/// reason). Never green for anything but what the worker said complies.</summary>
/// <summary>A result's colour: red, amber, green (what Gordium checked complies), the marked colour (met as the
/// architect states it: never green), grey.</summary>
public enum Tone { Fails, Review, Complies, Neutral, Met }

/// <summary>One of the law's own sentences a row was decided on, and where it is ("R319.2.2, 2025 Residential
/// Code of New York State (RCNYS), PDF p.102").</summary>
public sealed record LawQuote(string Text, string? Where);

/// <summary>A link the worker sent to where the law is (<c>detail.cited[]</c>: its citation and the source's page,
/// "§325-26, p.67" and a URL ending <c>#page=67</c>): what "Open the law" opens. Never made in the add-in.</summary>
public sealed record LawLink(string Citation, string Url);

/// <summary>One figure set against its limit, each in the worker's own words: a zoning row's <c>proposed</c> and
/// <c>sign</c> + <c>required</c>; an egress row's "net clear height 20 in, needs ≥ 24 in" as its measure, its figure
/// and what it needs. Never a number the worker didn't give.</summary>
/// <param name="What">What is measured ("net clear height"), or null when the row's name says it (zoning).</param>
/// <param name="Measured">The figure found ("20 in", "20'-0\""), or null when nothing was measured.</param>
/// <param name="How">How it was found: "measured", or "stated by the architect" (the stories count).</param>
/// <param name="Limit">What the law allows or needs ("≥ 24 in", "≤ 25%").</param>
public sealed record FigureLine(string? What, string? Measured, string How, string Limit);

/// <summary>A part's row's measured figure against its limit, as the checker worked them out for its comparison (the
/// worker's <c>figure</c>: design_checker panel_data.figure), on a pass as on a fail: the numbers, the rule's sign
/// ("≥", "≤") and its words ("33.5 in measured · ≥ 32 in needed", rounded never kinder; "worst …" over several
/// readings). Words and numbers only: never a status (the row's verdict is the checker's).</summary>
public sealed record RowFigure(double Measured, double Limit, string Unit, string Sign, int Readings, string Words)
{
    /// <summary>The room to spare (positive) or the shortfall (negative), in the rule's unit: how a worst figure of
    /// several places is picked (the least room).</summary>
    public double Margin => Sign is "≥" or ">" ? Measured - Limit : Limit - Measured;

    /// <summary>The worker's <c>figure</c>, or null unless it holds finite numbers, a sign and its words.</summary>
    public static RowFigure? Of(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("figure", out var f) || f.ValueKind != JsonValueKind.Object)
            return null;
        static double? Num(JsonElement o, string k) =>
            o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
        static string? Str(JsonElement o, string k) =>
            o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        if (Num(f, "measured") is not { } m || Num(f, "limit") is not { } l || Str(f, "sign") is not ("≥" or ">" or "≤" or "<") || Str(f, "words") is not { } w)
            return null;
        var readings = f.TryGetProperty("readings", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out var n) && n > 0 ? n : 1;
        return new RowFigure(m, l, Str(f, "unit") ?? "", Str(f, "sign")!, readings, w);
    }
}

/// <summary>
/// One row of a check as the text file and the results panel both say it (the one place its words are made):
/// its verdict, its name, how far off it is, the checker's reason, the law's section and quotes, and the Revit
/// elements it is about.
/// </summary>
/// <param name="Id">The worker's row id.</param>
/// <param name="Name">The row's name as the worker gives it.</param>
/// <param name="Verdict">The row's verdict as the add-in reads it (a word it doesn't know is needs review).</param>
/// <param name="VerdictWords">That verdict in words; an unknown word keeps the worker's own.</param>
/// <param name="Tone">Its colour, from the verdict alone.</param>
/// <param name="Figures">What was measured against what is allowed, in the worker's own figures, or null: a zoning
/// row's <c>proposed</c>, <c>sign</c> and <c>required</c> ("20'-0\" measured, ≥ 25'-0\" allowed", or "allowed 25'-0\""
/// when nothing was measured); an egress row's figures as its reason states them ("net clear height 20 in, needs ≥
/// 24 in"). Never a number the worker didn't give.</param>
/// <param name="HowFar">How far off (or the room to spare), in the worker's own words with their direction: its
/// <c>how_far</c> ("2'-6\" short", "116.16 ft to spare if confirmed": over every reading, never overstated), or its
/// <c>delta</c> from a worker that sends no how_far; null when it gives neither, never its bare signed <c>margin</c>.
/// Never worked out here.</param>
/// <param name="Reason">The worker's reason, each repeated part said once with its count, without the part the name
/// already says; null when none.</param>
/// <param name="Section">The law's section the row is decided on (an egress row's <c>code.section</c>, else the
/// citation the worker gives), or null.</param>
/// <param name="Quotes">The law's exact words the row was decided on, as the worker answered with them.</param>
/// <param name="Elements">The Revit elements it is about, by UniqueId (a zoning row's <c>objects</c>, an egress
/// row's <c>part.id</c>).</param>
public sealed record ResultRow(string Id, string Name, Verdict Verdict, string VerdictWords, Tone Tone, string? Figures,
                               string? HowFar, string? Reason, string? Section, IReadOnlyList<LawQuote> Quotes,
                               IReadOnlyList<string> Elements)
{
    /// <summary>The worker's own advice for the row (its <c>hint</c>: "To comply: reduce the footprint by at least 213
    /// sf.", "Enter bedrooms and parking spaces"), or null when it gives none.</summary>
    public string? Hint { get; init; }

    /// <summary>The rule this result is of (the worker's <c>rule</c>), or null when it sends none: then the result is
    /// its own rule (<see cref="RuleKey"/>). A rule checked in 3 places is 3 results of one rule (RuleCounts).</summary>
    public string? Rule { get; init; }

    /// <summary>The part kind the result is of (the worker's <c>part.part</c>, its rule's for_each: "means_of_egress_door",
    /// "stair"), or null for a rule of no part: what a group of results counts ("2 stair runs": <see cref="IssueGroups"/>).</summary>
    public string? Part { get; init; }

    /// <summary>How the result is fixed in the model (the worker's <c>fixed_on</c>): "type" (edit the element's type) or
    /// "placement" (move or re-place this one), or null where the rule says neither. Display only (GOD-17).</summary>
    public string? FixedOn { get; init; }

    /// <summary>The law the result is of (the worker's <c>law_key</c>: "new_york/new_york_state_building"), or null for
    /// the place's own zoning (its lines carry none): what changed leaves out the results of a law that didn't run in
    /// either check (<see cref="ResultModel.LawsNotRun"/>, GOD-222).</summary>
    public string? Law { get; init; }

    /// <summary>Whether this is a law's own line saying its rules didn't run (<see cref="CheckFirst.LawDown"/>:
    /// "egress.rules", "egress.waiting"): what changed never counts it as new or gone (#699 round 4).</summary>
    public bool LawDownLine { get; init; }

    /// <summary>The rule counted for this result: its <see cref="Rule"/>, else its own id.</summary>
    public string RuleKey => Rule ?? Id;

    /// <summary>What the checker asks of this result (its <c>asks[]</c>, as the pane reads them: ResultViews.Asks), each
    /// by its kind and key, in the answer's order. A "Reviewed" tick's fingerprint holds them where any is more
    /// than a plain confirm (<see cref="HandChecks.KeyOf"/>): a call that comes up since never hides under an old tick.</summary>
    public IReadOnlyList<RowAsk> Asks { get; init; } = [];

    /// <summary>The worker's links to the law's source at its page (<c>detail.cited</c>), each once.</summary>
    public IReadOnlyList<LawLink> Links { get; init; } = [];

    /// <summary>Gordium's readings of the law that decide this result (the worker's <c>detail.readings[].text</c>:
    /// "Gordium's reading · yours to confirm: …"), its words exactly, each once. Shown in the detail only, never in
    /// the row's name or status (GOD-184).</summary>
    public IReadOnlyList<string> Readings { get; init; } = [];

    /// <summary>The figures, each set against its limit, as <see cref="Figures"/> says them (the same words, split).</summary>
    public IReadOnlyList<FigureLine> FigureLines { get; init; } = [];

    /// <summary>The measured-vs-limit bar, from the worker's <c>limit_length</c> (two lengths in one unit), or null.</summary>
    public MeasureBar? Bar { get; init; }

    /// <summary>The figure measured against its limit (the worker's <c>figure</c>: <see cref="RowFigure"/>), on a pass as
    /// on a fail, or null where the checker sends none (a zoning row says its figures as proposed and required).</summary>
    public RowFigure? Figure { get; init; }

    /// <summary>Whether the reason already says the figures (an egress row's figures are read from its reason): the
    /// text file then says them once, in the reason; the panel shows the reason only when it says more.</summary>
    public bool FiguresInReason => Reason is not null && Figures is not null && Reason.Contains(Figures, StringComparison.Ordinal);

    /// <summary>Whether the reason says nothing beyond the figures (the panel then shows the figures alone).</summary>
    public bool ReasonIsFigures => Reason is not null && Reason == Figures;

    /// <summary>The row as one line of the text file: "[verdict] name: figures (how far). reason [elements]".</summary>
    public string Line(Func<string, string?>? element = null)
    {
        var said = new List<string>();
        if (Figures is not null && !FiguresInReason)
            said.Add(Figures + (HowFar is null ? "" : $" ({HowFar})"));
        if (Reason is { Length: > 0 })
            said.Add(Reason);
        var s = $"[{VerdictWords}] {Name}" + (said.Count > 0 ? ": " + string.Join(". ", said) : "");
        if (Elements.Count > 0)
        {
            var shown = Elements.Take(6).Select(id => element?.Invoke(id) ?? id).ToList();
            s += " [" + string.Join(", ", shown) + (Elements.Count > 6 ? $", {Elements.Count - 6} more" : "") + "]";
        }
        return s;
    }
}

/// <summary>One ask of a result, by its kind ("confirm", "decide", "open_question", "mark"...) and its key, as the
/// checker sent it (<see cref="ResultRow.Asks"/>).</summary>
public sealed record RowAsk(string Kind, string Key);

/// <summary>A line of a law's group (a part's rules, one cause): its rows, folded as the worker said.</summary>
public sealed record ResultLine(string Title, Tone Tone, bool Folded, IReadOnlyList<ResultRow> Rows);

/// <summary>One heading of the list, the worker's: its title and count, folded as the worker said (never a group
/// holding a failure: CheckResult), its rows, or its lines when it has them.</summary>
public sealed record ResultGroup(string Key, string Title, int Count, bool Folded, Tone Tone, IReadOnlyList<ResultRow> Rows,
                                 IReadOnlyList<ResultLine> Lines)
{
    /// <summary>Every row in it, in order (in its lines' order when it has lines).</summary>
    public IEnumerable<ResultRow> AllRows => Lines.Count == 0 ? Rows : Lines.SelectMany(l => l.Rows);
}

/// <summary>One count as the worker said it ("4 do not comply"), coloured by its words.</summary>
public sealed record CountChip(string Words, Tone Tone)
{
    /// <summary>Whether its words say something does not comply ("N do(es) not comply"): what it means, set from the
    /// worker's words when the answer is read and kept when the model changes (only its colour greys: ResultRows.Stale),
    /// so the count bar never hides a failure on a stale result.</summary>
    public bool IsFailure { get; init; }
}

/// <summary>A law's counts (the worker's <c>view.sections[]</c>: "Zoning (City of Ithaca)"), or the whole summary's
/// (<see cref="Title"/> null) from a worker that gives no sections.</summary>
public sealed record CountLine(string? Title, IReadOnlyList<CountChip> Chips);

/// <summary>A law whose rules didn't run on a check (GOD-222).</summary>
/// <param name="Key">The law's key (the worker's <c>law_key</c>).</param>
/// <param name="Name">Its name as its results' heading says it ("Egress (NY State Building Code 2025)").</param>
/// <param name="Why">Why, in a few words ("its rules are being re-validated, run the check again in a few minutes").</param>
public sealed record LawNotRun(string Key, string Name, string Why);

/// <summary>Everything the results panel shows for one check.</summary>
/// <param name="State">The worker's overall state.</param>
/// <param name="Headline">"Does not comply: ..." (the worker's state and summary, as the text file says it).</param>
/// <param name="Checked">The phase, design options and street line checked.</param>
/// <param name="Counts">The worker's counts, never recounted.</param>
/// <param name="Groups">The worker's groups, in its order, every row in one.</param>
/// <param name="Inside">What the inside reader left out.</param>
/// <param name="Stale">Why these results no longer stand for the model (it changed since the check), or null while
/// they do: everything is then grey (<see cref="ResultRows.Stale"/>), never green.</param>
public sealed record ResultModel(Verdict State, string Headline, string Checked, IReadOnlyList<CountLine> Counts,
                                 IReadOnlyList<ResultGroup> Groups, string Inside, string? Stale = null)
{
    /// <summary>Which code the building was checked against and why (the worker's <c>which_code</c>), or null when
    /// the answer doesn't say (then no line is shown).</summary>
    public WhichCode? Code { get; init; }

    /// <summary>The checker's accuracy warnings, in its words ("Lot lines: tax map, approximate (±2'-0")", "Grade: not set"):
    /// <see cref="AccuracyWarnings"/>; empty where nothing warns (GOD-122).</summary>
    public IReadOnlyList<string> Accuracy { get; init; } = [];

    /// <summary>The phase read, by name ("New Construction": PhaseChecked), shown under the verdict ("Read the New
    /// Construction phase"); null for a model with no phases.</summary>
    public string? PhaseRead { get; init; }

    /// <summary>Where the grade the check measured from came from, the checker's own line (<c>view.header.grade</c>,
    /// present.grade_label: "Grade: 4 finished spot grades you placed (your statement of the finished ground)"), said
    /// under Details as on the spreadsheet's Check sheet (GOD-241); null when the answer doesn't say (no line).</summary>
    public string? Grade { get; init; }

    /// <summary>Why the results are stale (<see cref="Stale"/> says it in words), or null while they stand.</summary>
    public StaleReason? StaleKind { get; init; }

    /// <summary>The building facts the check said a Setup answer can still settle a row with (<see cref="SetupSettles"/>),
    /// or null: the Setup form then asks every one.</summary>
    public IReadOnlySet<string>? SetupFacts { get; init; }

    /// <summary>The check's counts as the pane and the check log both say them (PaneWords.CountsSaid: every rule once,
    /// with its results, then the checker's parts to review), the same words in both places; "" for a model made without them.</summary>
    public string CountsSaid { get; init; } = "";

    /// <summary>Each of those facts' topics (<see cref="SetupSettles.ReadSets"/>), or null: no fact is then folded under
    /// the topics that are off.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>>? SetupFactSets { get; init; }

    /// <summary>How each of those facts settles rules (<see cref="SetupSettles.ReadRules"/>), or null.</summary>
    public SettleCounts? SetupFactRules { get; init; }

    /// <summary>The building facts nothing the check would run reads (<see cref="SetupSettles.ReadUnread"/>: the
    /// Residential Code alone), or null: every building checklist line is then shown.</summary>
    public IReadOnlySet<string>? SetupFactsUnread { get; init; }

    /// <summary>A floor of rooms the check said may stand below the ground (<see cref="Gordium.Revit.Reading.BasementShown"/>),
    /// or null.</summary>
    public BasementShown? BasementShown { get; init; }

    /// <summary>Each "has none" claim the check didn't take, by kind (<c>basement</c>), with why (the worker's
    /// <c>has_none_not_used</c>); empty when every claim was taken or none made.</summary>
    public IReadOnlyDictionary<string, string> HasNoneNotUsed { get; init; } = new Dictionary<string, string>();

    /// <summary>What the check read the model to show none of, by tick (<see cref="Reading.NoneReadings"/>): offered on
    /// the Setup checklist, never sent by themselves.</summary>
    public IReadOnlyDictionary<Guid, string> NoneReadings { get; init; } = new Dictionary<Guid, string>();

    /// <summary>The worker's cause cards, in its order (<see cref="CauseCards.Read"/>): "Fix these first".</summary>
    public IReadOnlyList<CauseCard> Causes { get; init; } = [];

    /// <summary>The rooms whose use the checker read from their Function (UseReadings.Read): what the
    /// "Confirm the readings" on a Gordium: Use result's page shows and writes; empty when it sends none.</summary>
    public IReadOnlyList<UseReading> UseReadings { get; init; } = [];

    /// <summary>The laws whose rules didn't run on this check (a law's own line saying so: its rules being
    /// re-validated, refused, or waiting on the rooms; <see cref="CodeBookRun.DownOf"/>), each with its name and why, in
    /// the answer's order: what changed says them rather than counting their results as gone or new (GOD-222).</summary>
    public IReadOnlyList<LawNotRun> LawsNotRun { get; init; } = [];

    /// <summary>The elements still keeping the stairs from being all whose name alone suggests no stair (the check's own
    /// read, InteriorReadResult.NotAStairSuggested): what a stair result's "Is this a stair?" shows and, confirmed, writes;
    /// empty when there are none.</summary>
    public IReadOnlyList<NotAStairSuggestion> NotAStairReadings { get; init; } = [];

    /// <summary>The same answer as "What to fix" and "By code" (<see cref="ResultViews.Build"/>; UI polish PR 3), or
    /// null for a model made without one (the pane then shows the plain list).</summary>
    public ResultViewsModel? Views { get; init; }

    /// <summary>The state's colour: green only for a check that complies and still stands; red for one that
    /// doesn't; amber otherwise; grey once the model changed.</summary>
    public Tone StateTone => Stale is not null ? Tone.Neutral : State switch
    {
        Verdict.DoesNotComply => Tone.Fails,
        Verdict.Complies => Tone.Complies,
        _ => Tone.Review,
    };
}

/// <summary>Why results no longer stand for the model: what the stale banner's title says (PaneWords.StaleTitle).</summary>
public enum StaleReason
{
    /// <summary>The model changed after the check (an edit, or one while the checker worked).</summary>
    ModelChanged,
    /// <summary>A check was cancelled: these are the earlier results, and the model may have changed since.</summary>
    Cancelled,
    /// <summary>A Look up since doubts the zoning district these results were checked on (GOD-21 walkthrough): they wait
    /// for it to be confirmed or changed, and a new check.</summary>
    ZoneDoubted,
}

/// <summary>The parts of the results panel, top to bottom (<see cref="ResultRows.Layout"/>).</summary>
public enum PanelPart
{
    /// <summary>"The model changed since this check (14:32): click Check again".</summary>
    Stale,
    /// <summary>Which code it was checked against and why (<see cref="WhichCode"/>), when the worker says.</summary>
    Code,
    /// <summary>The worker's state, one line.</summary>
    State,
    /// <summary>The worker's counts, one compact line of chips per law.</summary>
    Counts,
    /// <summary>The groups and their rows.</summary>
    Groups,
    /// <summary>What was not read from the model (folded).</summary>
    Inside,
    /// <summary>The phase, design options and street line checked, and where the files are (folded).</summary>
    Details,
}

/// <summary>
/// A check_site answer as rows (reading design note, section 9): the one model the text file
/// (<see cref="ResultText"/>) and the Revit results panel both read, so both say every row the same way. Nothing is
/// shown kinder than the worker said, nothing is recounted, and no figure is made that the worker didn't give.
/// </summary>
public static class ResultRows
{
    /// <summary>The whole panel: the worker's state and counts, and its groups with every row (none ever cut).</summary>
    public static ResultModel Build(CheckResult result, string? phase, IReadOnlyList<string> options, InteriorReadResult? inside,
                                    string? street = null, string? phaseWhy = null, string? ground = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(options);
        var rows = result.Items.ToDictionary(i => i.Id, Row, StringComparer.Ordinal);
        var groups = result.Groups.Select(g => new ResultGroup(
            g.Key, g.Title, g.Count, g.Folded, Worst(g.Items.Select(id => rows[id])),
            g.Lines.Count == 0 ? g.Items.Select(id => rows[id]).ToList() : [],
            g.Lines.Select(l => new ResultLine(l.Title, ToneOf(l.Status, l.StatusWord), l.Folded,
                                               l.Items.Select(id => rows[id]).ToList())).ToList())).ToList();
        return new ResultModel(result.State, ResultText.Headline(result), ResultText.CheckedWords(phase, options, street, phaseWhy, result.AfterRestart, ground),
                               Counts(result), groups, ResultText.InsideWords(inside))
        {
            PhaseRead = phase, Accuracy = AccuracyWarnings.Of(result.Raw), Grade = GradeLine(result.Raw),
            Code = WhichCode.Read(result.Raw), Causes = CauseCards.Read(result), Views = ResultViews.Build(result),
            SetupFacts = SetupSettles.Read(result.Raw), SetupFactSets = SetupSettles.ReadSets(result.Raw),
            SetupFactRules = SetupSettles.ReadRules(result.Raw),
            SetupFactsUnread = SetupSettles.ReadUnread(result.Raw),
            BasementShown = Reading.BasementShown.Read(result.Raw), HasNoneNotUsed = HasNone.ReadNotUsed(result.Raw),
            NoneReadings = Reading.NoneReadings.Read(result.Raw),
            UseReadings = Reading.UseReadings.Read(result.Raw),
            NotAStairReadings = inside?.NotAStairSuggested ?? [],
            CountsSaid = PaneWords.CountsSaid(rows.Values.Select(r => (r.Verdict, r.RuleKey)), result.Summary),
            LawsNotRun = NotRun(result),
        };
    }

    /// <summary>The checker's grade line (<c>view.header.grade</c>), word for word, or null when the answer has none:
    /// never words of the pane's own (GOD-241).</summary>
    public static string? GradeLine(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("view", out var v) &&
        v.ValueKind == JsonValueKind.Object && v.TryGetProperty("header", out var h) &&
        h.ValueKind == JsonValueKind.Object && h.TryGetProperty("grade", out var g) &&
        g.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(g.GetString())
            ? g.GetString() : null;

    /// <summary>The laws that didn't run on this check (<see cref="ResultModel.LawsNotRun"/>): each law's own line saying
    /// so, its name the line's <c>law</c> ("Egress (NY State Building Code 2025)"), why its <see cref="CodeBookRun.DownOf"/>
    /// words.</summary>
    private static IReadOnlyList<LawNotRun> NotRun(CheckResult result)
    {
        var why = CodeBookRun.DownOf(result);
        var out_ = new List<LawNotRun>();
        foreach (var i in result.Items)
            if (Text(i.Raw, "law_key") is { } key && why.TryGetValue(key, out var w) && out_.All(l => l.Key != key))
                out_.Add(new LawNotRun(key, Text(i.Raw, "law") ?? Text(i.Raw, "law_short") ?? key, w));
        return out_;
    }

    /// <summary>The panel's parts in the order it shows them: the stale notice (when stale), which code it was checked
    /// against (when the worker says), the state, the counts,
    /// then straight away the groups (the results list, ResultList), so the first failing row is on screen at the
    /// pane's docked height (Revit 2027 trial: ~420 px); what was not read and the details (phase, options, street
    /// line, files) after the rows, folded.</summary>
    public static IReadOnlyList<PanelPart> Layout(ResultModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var parts = new List<PanelPart>();
        if (model.Stale is not null)
            parts.Add(PanelPart.Stale);
        if (model.Code is not null)
            parts.Add(PanelPart.Code);                            // at the top of the summary, before the state
        parts.AddRange([PanelPart.State, PanelPart.Counts, PanelPart.Groups]);
        if (model.Inside.Length > 0)
            parts.Add(PanelPart.Inside);
        parts.Add(PanelPart.Details);
        return parts;
    }

    /// <summary>The transactions "Check my project" itself makes before it shows a result (adding Gordium's marks,
    /// keeping the street edge picked), and the pane's check-set choice kept on Project Information (never sent to the
    /// checker: docs/decisions/2026-11-29_check_sets.md): never a change that makes the result stale.</summary>
    public static readonly IReadOnlySet<string> OwnTransactions = new HashSet<string>(StringComparer.Ordinal)
    {
        MarksTransaction, StreetTransaction, AreasTransaction, SwingsTransaction, CheckSetsTransaction, HandChecksTransaction,
    };

    /// <summary>The pane's "Reviewed" ticks kept on Project Information (<see cref="HandChecks"/>): never sent to
    /// the checker, so never a change that makes the result stale.</summary>
    public const string HandChecksTransaction = "Gordium: hand checks done";

    /// <summary>The names of those transactions (the add-in names its transactions with these).</summary>
    public const string MarksTransaction = "Gordium: add the egress marks";
    public const string StreetTransaction = "Gordium: the street edge";
    public const string AreasTransaction = "Gordium: read the enclosed areas (rolled back)";
    public const string SwingsTransaction = "Gordium: read the door swings (rolled back)";
    public const string CheckSetsTransaction = "Gordium: check sets";

    /// <summary>Whether a change to the checked project (Revit's DocumentChanged) makes the shown results stale.
    /// <paramref name="committed"/>: whether it is a transaction committed (<c>e.Operation</c> is
    /// <c>TransactionCommitted</c>); an undo or redo (<c>TransactionUndone</c>, <c>TransactionRedone</c>) is stale
    /// whatever its names, which are the undone or redone transactions' own (undoing the check's street edge takes a
    /// fact away). A committed change is stale unless every transaction in it is the check's own (or it has none).</summary>
    public static bool ChangesTheCheck(IReadOnlyCollection<string> transactions, bool committed)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        return !committed || transactions.Count == 0 || transactions.Any(t => !OwnTransactions.Contains(t));
    }

    /// <summary>The results as shown once the model changed after the check (made at <paramref name="checkedAt"/>):
    /// every colour grey (the state, the counts, the groups, the lines, the rows: never a green "complies" for a
    /// model that may no longer comply), the words kept, and why said ("The model changed since this check (14:32):
    /// click Check again"), or <paramref name="why"/> when given (CheckWords: an answer whose model changed while
    /// the checker worked, or the earlier results after a cancelled check).</summary>
    public static ResultModel Stale(ResultModel model, DateTime checkedAt, string? why = null, StaleReason reason = StaleReason.ModelChanged)
    {
        ArgumentNullException.ThrowIfNull(model);
        static ResultRow Grey(ResultRow r) => r with { Tone = Tone.Neutral };
        return model with
        {
            Stale = why ?? $"The model changed since this check ({checkedAt:HH:mm}): {CheckWords.RunAgain}",
            StaleKind = reason,
            Counts = model.Counts.Select(c => c with { Chips = c.Chips.Select(x => x with { Tone = Tone.Neutral }).ToList() }).ToList(),
            Groups = model.Groups.Select(g => g with
            {
                Tone = Tone.Neutral, Rows = g.Rows.Select(Grey).ToList(),
                Lines = g.Lines.Select(l => l with { Tone = Tone.Neutral, Rows = l.Rows.Select(Grey).ToList() }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>The colour of a verdict: a word the add-in doesn't know is amber, never green.</summary>
    public static Tone ToneOf(Verdict v, string word) => !Verdicts.IsKnown(word) ? Tone.Review : v switch
    {
        Verdict.DoesNotComply => Tone.Fails,
        Verdict.Complies => Tone.Complies,
        Verdict.MetAsStated => Tone.Met,
        Verdict.NotApplicable => Tone.Neutral,
        _ => Tone.Review,
    };

    /// <summary>The most cautious tone of the rows: red, then amber, met as stated, green, grey; grey for none.</summary>
    private static Tone Worst(IEnumerable<ResultRow> rows)
    {
        var tones = rows.Select(r => r.Tone).ToList();
        return tones.Contains(Tone.Fails) ? Tone.Fails : tones.Contains(Tone.Review) ? Tone.Review
             : tones.Contains(Tone.Met) ? Tone.Met : tones.Contains(Tone.Complies) ? Tone.Complies : Tone.Neutral;
    }

    /// <summary>One row, as the worker answered it.</summary>
    public static ResultRow Row(CheckItem row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var raw = row.Raw;
        // an egress row's reason starts with its part, which its name already says: said once
        var reason = ResultText.Once(row.Reason);
        var part = row.Name.Split(" · ")[0];
        if (reason is not null && row.Name.Contains(" · ", StringComparison.Ordinal) && reason.StartsWith(part + ": ", StringComparison.Ordinal))
            reason = reason[(part.Length + 2)..];
        if (reason is { Length: 0 })
            reason = null;

        string? figures = null;
        var lines = new List<FigureLine>();
        var proposed = Text(raw, "proposed");
        var required = Text(raw, "required");
        if (proposed is not null && required is not null)
        {
            var sign = Text(raw, "sign") is { } g && !required.StartsWith(g, StringComparison.Ordinal) ? g + " " : "";
            // a value the architect states (the stories count: the worker's record says so): never called measured
            var how = row.Stated ? "stated by the architect" : "measured";
            figures = $"{proposed} {how}, {sign}{required} allowed";
            lines.Add(new FigureLine(null, proposed, how, sign + required));
        }
        else if (required is not null)
        {
            figures = $"allowed {required}";
            var sign = Text(raw, "sign") is { } g && !required.StartsWith(g, StringComparison.Ordinal) ? g + " " : "";
            lines.Add(new FigureLine(null, null, "not measured", sign + required));
        }
        else if (reason is not null && Stated(reason) is { } stated)
        {
            figures = stated;
            foreach (Match m in Needs.Matches(reason))
                if (FigureSplit.Match(m.Value) is { Success: true } x)
                    lines.Add(new FigureLine(x.Groups["what"].Value, x.Groups["got"].Value, "measured", x.Groups["need"].Value));
        }

        // the worker's how far in words with their direction (its how_far: "2'-6\" short", "116.16 ft to spare if
        // confirmed"); from a worker that sends none, its delta (an empty delta: it says nothing of how far); never
        // its bare signed margin ("−2'-6\"" says no direction: review of PR 4)
        var howFar = Text(raw, "how_far") ?? Text(raw, "delta");

        return new ResultRow(row.Id, row.Name, row.Status, ResultText.RowWords(row), ToneOf(row.Status, row.StatusWord),
                             figures, howFar, reason, Section(raw), Quotes(raw), ResultText.Elements(raw))
        {
            Hint = Text(raw, "hint"), Rule = Text(raw, "rule"), Readings = ReadingsOf(raw), Asks = [.. ResultViews.Asks(raw).Select(a => new RowAsk(a.Kind, a.Key))], Part = PartKind(raw), FixedOn = Text(raw, "fixed_on"), Law = Text(raw, "law_key"), LawDownLine = CheckFirst.LawDown(row), Links = Links(raw), FigureLines = lines, Bar = MeasureBar.Of(raw), Figure = RowFigure.Of(raw),
        };
    }

    // the worker's readings that decide the row (detail.readings[].text), each once, in its order
    private static List<string> ReadingsOf(JsonElement raw)
    {
        var got = new List<string>();
        if (raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.Object
            && d.TryGetProperty("readings", out var rs) && rs.ValueKind == JsonValueKind.Array)
            foreach (var r in rs.EnumerateArray())
                if (r.ValueKind == JsonValueKind.Object && Text(r, "text") is { Length: > 0 } t && !got.Contains(t))
                    got.Add(t);
        return got;
    }

    // the kind of part a row of a rule for each part is of: its part's own "part" ({part, id, name}), or null
    private static string? PartKind(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.Object ? Text(p, "part") : null;

    // one of the figures a reason states, split into its measure, its figure and what it needs (the same words)
    // (a measure named with its words in brackets too, as Needs takes it: "exit remoteness (the exits' distance apart
    // over the diagonal) 0.3, needs ≥ 1/3", so its detail shows the figures the list shows)
    private static readonly Regex FigureSplit = new(@"^(?<what>[a-z][a-z /'-]*?(?: \([^()]*\))?) (?<got>-?[0-9].*?), needs (?<need>[≥≤<>] .+)$",
                                              RegexOptions.CultureInvariant);

    /// <summary>The worker's links to the law (<c>detail.cited</c>: citation and link), each link once; a link
    /// that isn't a web or file address is left out (never opened).</summary>
    private static List<LawLink> Links(JsonElement raw)
    {
        var links = new List<LawLink>();
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("detail", out var d) || d.ValueKind != JsonValueKind.Object
            || !d.TryGetProperty("cited", out var cs) || cs.ValueKind != JsonValueKind.Array)
            return links;
        foreach (var c in cs.EnumerateArray())
            if (Text(c, "link") is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u)
                && u.Scheme is "https" or "http" or "file" && links.All(l => l.Url != url))
                links.Add(new LawLink(Text(c, "citation") ?? url, url));
        return links;
    }

    // "net clear height 20 in, needs ≥ 24 in" (or a limit the law writes as a fraction, "needs ≥ 1/3", and a measure
    // named with its words in brackets, "exit remoteness (the exits' distance apart over the diagonal) 0.3"): the measure,
    // the figure measured and the figure needed, as
    // each_part._first_failing writes them (the worker's numbers, copied, never computed)
    private static readonly Regex Needs = new(
        @"(?<=^|; |: )[a-z][a-z /'-]*?(?: \([^()]*\))? -?[0-9][0-9.,]*(?: (?:sq ft|[a-z%]+))?, needs [≥≤<>] -?[0-9][0-9.,]*(?:/[0-9]+)?(?: (?:sq ft|[a-z%]+))?(?=$|; |\. |, | \()",
        RegexOptions.CultureInvariant);

    /// <summary>The figures a reason states ("net clear height 20 in, needs ≥ 24 in"), each as it says it, or null
    /// when it states none: the whole reason when it is only that, so it is said once.</summary>
    internal static string? Stated(string reason)
    {
        var found = Needs.Matches(reason).Select(m => m.Value).ToList();
        return found.Count == 0 ? null : string.Join("; ", found);
    }

    /// <summary>The section an egress row is decided on (<c>code.section</c>), else the worker's citation.</summary>
    private static string? Section(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object)
            return null;
        if (raw.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Object && Text(c, "section") is { } s)
            return s;
        return raw.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.Object ? Text(d, "citation") : null;
    }

    /// <summary>The law's words the row was decided on: the worker's <c>detail.quotes</c> (each with where it is),
    /// else the one <c>code.quote</c>; none when it gives none (the panel then says so).</summary>
    private static List<LawQuote> Quotes(JsonElement raw)
    {
        var quotes = new List<LawQuote>();
        if (raw.ValueKind != JsonValueKind.Object)
            return quotes;
        if (raw.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.Object
            && d.TryGetProperty("quotes", out var qs) && qs.ValueKind == JsonValueKind.Array)
            foreach (var q in qs.EnumerateArray())
                if (q.ValueKind == JsonValueKind.Object && Text(q, "text") is { } t)
                    quotes.Add(new LawQuote(t, Text(q, "where")));
        if (quotes.Count == 0 && raw.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Object && Text(c, "quote") is { } one)
            quotes.Add(new LawQuote(one, Text(c, "section")));
        return quotes;
    }

    /// <summary>The worker's counts, its words exactly: each law's summary (<c>view.sections[]</c>) split at " · ",
    /// or the whole summary's when the sections can't be read. Each count is coloured by its own words: red only
    /// for "N do(es) not comply", green only for "N comply"/"N complies", amber for anything else.</summary>
    public static IReadOnlyList<CountLine> Counts(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var lines = new List<CountLine>();
        if (result.Raw.ValueKind == JsonValueKind.Object && result.Raw.TryGetProperty("view", out var view)
            && view.ValueKind == JsonValueKind.Object && view.TryGetProperty("sections", out var ss) && ss.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in ss.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object || Text(s, "title") is not { } title || Text(s, "summary") is not { } summary)
                {
                    lines.Clear();
                    break;                                             // one not readable: the whole summary instead
                }
                lines.Add(new CountLine(title, Chips(summary)));
            }
        }
        return lines.Count > 0 ? lines : [new CountLine(null, Chips(result.Summary))];
    }

    private static readonly Regex FailsWords = new(@"^(?:[^:]+: )?[0-9]+ (?:do|does) not comply$", RegexOptions.CultureInvariant);
    private static readonly Regex ComplyWords = new(@"^(?:[^:]+: )?[0-9]+ compl(?:y|ies)$", RegexOptions.CultureInvariant);
    // the checker's "2 met (as you stated)" (present.WORDS): the marked colour, never green (the architect's word alone)
    private static readonly Regex MetWords = new(@"^(?:[^:]+: )?[0-9]+ met \(as you stated\)$", RegexOptions.CultureInvariant);

    internal static List<CountChip> Chips(string summary) =>
        summary.Split(" · ", StringSplitOptions.RemoveEmptyEntries)
               .Select(p => new CountChip(p, FailsWords.IsMatch(p) ? Tone.Fails : ComplyWords.IsMatch(p) ? Tone.Complies
                                             : MetWords.IsMatch(p) ? Tone.Met : Tone.Review)
               {
                   IsFailure = FailsWords.IsMatch(p),
               })
               .ToList();

    /// <summary>A text field, or null when absent, empty or the worker's "—" (nothing measured).</summary>
    internal static string? Text(JsonElement raw, string name) =>
        raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } t && t != "—" ? t : null;
}
