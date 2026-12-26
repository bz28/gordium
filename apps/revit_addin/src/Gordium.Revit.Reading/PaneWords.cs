using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>What the pane shows at first: the welcome (nothing checked in it yet), the Setup form, or results.</summary>
public enum PaneShows { Welcome, Setup, Results, Error }

/// <summary>The pane's small line icons (UI polish change 46): drawn by the add-in in the text's colour, never a status
/// colour (a status has its own glyph, StatusLook).</summary>
public enum PaneIcon { Page, Review, Pencil, Pin, Form, Map, Ruler, Scales, Question }

/// <summary>
/// The pane's one vocabulary and its plain-words states (docs/revit/ui_design_pass.md, the intuitive pane, changes 1,
/// 2, 3, 6, 7, 9, 10, 11; Ben, 2026-11-23), Revit-free so they are tested: "results" (never "rows"), "needs review"
/// (the worker's "to review" said the same way), "set" a fact, "fix"; the first-run welcome and when it shows; the
/// header's button; the Setup footer; the results' first sentence; the filters' counts; what changed as a short list;
/// the error and stale states. Every count is a count of the worker's rows; nothing here makes or changes a verdict.
/// </summary>
public static class PaneWords
{
    /// <summary>"1 result", "130 results".</summary>
    public static string Results(int n) => $"{n} result{(n == 1 ? "" : "s")}";

    /// <summary>"3 rules (8 places)", "1 rule": result rows counted by rule (Ben's decision 5 of 2026-12-06).</summary>
    public static string RulesAndPlaces(IReadOnlyCollection<ResultRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var n = RuleCounts.Rules(rows);
        return RuleCounts.RulesWords(n) + RuleCounts.PlacesWords(n, rows.Count);
    }

    /// <summary>The first letter in capitals (the worker's reasons start lower case: they are written to follow a name).</summary>
    public static string Capital(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>What the questions card's Save says when Revit didn't take every answer (a write refused, or the
    /// transaction not committed): what was saved, if anything (one Ctrl+Z undoes it: review round 1, a partly saved
    /// set was said as "weren't saved" while Project Information had changed), what wasn't, and that nothing was
    /// checked.</summary>
    public static string AnswersNotSaved(IReadOnlyList<string> refused, int applied, string status)
    {
        ArgumentNullException.ThrowIfNull(refused);
        var saved = applied > 0 && status == "Committed";
        var why = refused.Count > 0 ? string.Join("; ", refused) : $"Revit didn't take the change ({status})";
        return saved
            ? $"Saved {applied} (Ctrl+Z undoes it), but not written: {why}. Nothing was checked: fix that on Project Information, or {CheckWords.RunAgain}{CheckWords.AtTop}."
            : $"Your answers weren't saved, so nothing was checked: {why}. They are still chosen in the card: try Save again.";
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    public static string And(IReadOnlyList<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Count switch
        {
            0 => "",
            1 => items[0],
            _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
        };
    }

    /// <summary>A count chip's words in the pane's vocabulary: the worker's "8 to review" counts parts of the building
    /// (each part with any result to review, once), never results, so it is "8 parts need review" (Europa's recording,
    /// 2026-12-02: "822 to review" beside "1,837 results" read as two answers to one question; <see cref="CountsMean"/>).</summary>
    public static string Count(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return ToReviewWords.Replace(words, m => Parts(int.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static readonly System.Text.RegularExpressions.Regex ToReviewWords =
        new(@"\b([0-9]+) to review\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>"1 part needs review", "822 parts need review": the checker's "to review" in the pane's words.</summary>
    public static string Parts(int n) => n == 1 ? "1 part needs review" : $"{n} parts need review";

    /// <summary>One law's parts in the checker's summary line: those to review ("819 to review", grouping.summary: each
    /// part once, however many of its results) and those Gordium can't read yet ("13 parts not read yet"). Law is the
    /// law's short name ("Egress"), or null for a line of one law.</summary>
    public sealed record LawParts(string? Law, int Review, int NotRead);

    private static readonly System.Text.RegularExpressions.Regex LawStart =
        new(@"^([A-Z][^:]*): (.*)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex ReviewChunk =
        new(@"^([0-9]+) to review$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex NotReadChunk =
        new(@"^([0-9]+) parts? not read yet$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The parts the checker's summary line counts, law by law, each law named as the line names it: "Zoning: 1
    /// does not comply · 9 need review · Egress: 819 to review · 13 parts not read yet" gives Egress 819 to review, 13
    /// not read (zoning's line counts results, "need review", never parts: it is in the results' count, not here). Only
    /// a law with parts to review or not read; none for a line that counts no parts (or null).</summary>
    public static IReadOnlyList<LawParts> PartsByLaw(string? summary)
    {
        if (summary is null)
            return [];
        var laws = new List<LawParts>();
        string? law = null;
        int review = 0, notRead = 0;
        void Close()
        {
            if (review > 0 || notRead > 0)
                laws.Add(new LawParts(law, review, notRead));
            review = notRead = 0;
        }
        foreach (var raw in summary.Split(" · "))
        {
            var chunk = raw.Trim();
            // a law's first count after its name ("Egress: 819 to review"); a chunk of a law's own words that holds a
            // colon ("sections not checked yet: can't tell which") starts lower case or with a digit, never a law
            if (LawStart.Match(chunk) is { Success: true } m)
            {
                Close();
                law = m.Groups[1].Value;
                chunk = m.Groups[2].Value;
            }
            else if (chunk.Length > 0 && char.IsUpper(chunk[0]) && !chunk.Contains(':', StringComparison.Ordinal))
            {
                Close();                                  // "Zoning complies": a law with no counts
                law = null;
                continue;
            }
            if (ReviewChunk.Match(chunk) is { Success: true } r)
                review += int.Parse(r.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
            else if (NotReadChunk.Match(chunk) is { Success: true } n)
                notRead += int.Parse(n.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
        }
        Close();
        return laws;
    }

    /// <summary>One law's parts in words: "Egress: 819 parts need review, 13 not read yet" (no law named for a line
    /// of one law).</summary>
    public static string PartsWords(LawParts p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var said = new List<string>();
        if (p.Review > 0)
            said.Add(Parts(p.Review));
        if (p.NotRead > 0)
            said.Add(p.Review > 0 ? $"{p.NotRead} not read yet" : p.NotRead == 1 ? "1 part not read yet" : $"{p.NotRead} parts not read yet");
        return (p.Law is { } law ? law + ": " : "") + string.Join(", ", said);
    }

    /// <summary>The check's counts in one line, the same words in the pane (its summary line, every check set on) and
    /// in the check log (check_project_result.txt and the Gordium log), so the two never seem to disagree (Europa's
    /// recording, 2026-12-02: the pane said 1,837 results, the log 822 to review): every rule once at its worst result,
    /// as the pane's summary line counts them (ResultViews.Summary,
    /// the redesign's count by rule), with the results they are; then each law's parts, the checker's own count, under the
    /// law's name ("2 rules fail · 600 need review · 41 comply (1,837 results); Egress: 819 parts need review, 13 not
    /// read yet"). Zoning's line counts results, not parts, so it adds no parts figure (review round 1 of #434: a total of
    /// parts dropped it silently). <see cref="CountsMean"/> says what each counts. Merge train 10 joined #434's one way
    /// of counting with #444's count by rule (#434 had counted results by verdict).</summary>
    public static string CountsSaid(IEnumerable<(Verdict Verdict, string Rule)> results, string? workerSummary)
    {
        ArgumentNullException.ThrowIfNull(results);
        var list = results.ToList();
        var words = list.Count == 0 ? ResultViews.Summary(list) : $"{ResultViews.Summary(list)} ({Results(list.Count)})";
        var parts = PartsByLaw(workerSummary);
        return parts.Count == 0 ? words : $"{words}; {string.Join("; ", parts.Select(PartsWords))}";
    }

    /// <summary>The pane's summary line under the headline: the counts as the log says them (<see cref="CountsSaid"/>)
    /// while every check set is on (the whole check, as the log counts it); with sets turned off, the sets' own counts
    /// (the log's whole-check counts would say more than is listed).</summary>
    public static string SummaryLine(ResultModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Views is not { } v ? model.CountsSaid
            : v.Sets is { IsAll: false } || model.CountsSaid.Length == 0 ? v.Summary : model.CountsSaid;
    }

    /// <summary>What the log says before the counts: the whole check, every check set, which the pane's line shows only
    /// while every set is on (with sets off it shows the sets' own counts; review round 1).</summary>
    public const string WholeCheck = "Whole check, every check set: ";

    /// <summary>What the counts count, said beside them wherever both are.</summary>
    public const string CountsMean = "A result is one rule checked on one part of the building (a room, a door, the lot). " +
                                     "Each rule is counted once, at its worst result. " +
                                     "A part that needs review is one part, or one rule about no single part, with results for you to review, " +
                                     "counted once however many it has (the checker's “to review”); the parts Gordium can't read yet are counted apart.";

    // ---- the first-run welcome (change 1) and the header (change 2) -------------------------------------------

    /// <summary>The welcome's title (UI polish: what the pane is for, in one line; the dock tab already says Gordium).</summary>
    public const string WelcomeTitle = "Check this design against the code";

    /// <summary>The welcome's one sentence on what Gordium does: true at every place, since it shows before a project
    /// is read (the demo filming, 2026-12-08: "against Ithaca zoning" on a Buffalo house); the Code books step names the
    /// place's own books (GOD-21: the Code books step, step 2 of Setup).</summary>
    public static string WelcomeIntro => ZoningSwitch.On ? WelcomeIntroZoning : WelcomeIntroNoZoning;

    /// <summary>The welcome's sentence with zoning on.</summary>
    public const string WelcomeIntroZoning =
        "Gordium measures your model and checks it, rule by rule, against parts of the codes at the project's address: " +
        "egress in New York State's building codes (outside New York City), and zoning where Gordium has that city's or town's " +
        "rulebook (so far, the City of Ithaca). Project details' Code books step lists what it checks and what it doesn't.";

    /// <summary>The welcome's sentence with zoning off (GOD-109, <see cref="ZoningSwitch"/>): the building codes only.</summary>
    public const string WelcomeIntroNoZoning =
        "Gordium measures your model and checks it, rule by rule, against parts of the building codes at the project's " +
        "state and ZIP code: egress in New York State's building codes (outside New York City). Zoning isn't checked for now. " +
        "Project details' Code books step lists what it checks and what it doesn't.";

    /// <summary>The welcome's three lines, each with its icon (<see cref="PaneIcon"/>): the code's own words, never a
    /// false pass, nothing written without a click.</summary>
    public static IReadOnlyList<(PaneIcon Icon, string Words)> WelcomeLines { get; } =
    [
        (PaneIcon.Page, "Every result shows the code's own words and page."),
        (PaneIcon.Review, "If Gordium can't measure something, it says Needs review. It never guesses a pass."),
        (PaneIcon.Pencil, "Nothing is written to your model without your click."),
    ];

    // ---- picking the street edge (UI polish change 9) ---------------------------------------------------------------

    /// <summary>The picking card's title, while Revit waits for the click.</summary>
    public const string PickTitle = "Click the lot edge along the street";

    public const string PickWords = "In any plan that shows the property line. Gordium asks you to confirm the edge before it keeps it.";

    public const string PickEsc = "Esc cancels.";

    /// <summary>The street edge's picking card (<see cref="PickTitle"/>, <see cref="PickWords"/>, <see cref="PickEsc"/>);
    /// the Ground row's Place says its own (SpotGrades, GOD-218).</summary>
    public static readonly PickCardWords StreetPick = new(PickTitle, PickWords, PickEsc);

    /// <summary>Under the card when the Setup form is behind it.</summary>
    public const string PickFormStays = "The form stays as you left it.";

    /// <summary>Under the welcome's button.</summary>
    public const string WelcomeAlso = "Also on the ribbon: Gordium › Check";

    /// <summary>Check on a project never set up (Ben, 2026-12-19): one short screen before Project details.</summary>
    public static string FirstTimeWords => ZoningSwitch.On
        ? "Before the first check, Gordium needs this project's details: address, codes, rooms, a few facts. About 2 minutes."
        : "Before the first check, Gordium needs this project's details: state and ZIP code, codes, rooms, a few facts. About 2 minutes.";

    /// <summary>The first-time screen's one button: Project details at step 1.</summary>
    public const string FirstTimeButton = "Fill in project details";

    /// <summary>The header's title before any project is known (the project's name once it is).</summary>
    public static string HeaderTitle(string? project) => string.IsNullOrWhiteSpace(project) ? RibbonPlan.PaneTitle : project.Trim();

    /// <summary>Ribbon's Results button when the pane can't be shown (the exception goes to the log only).</summary>
    public const string PaneWontOpen = "The Gordium pane couldn't open. Restart Revit; if it happens again, send the details to support.";

    /// <summary>Whether the welcome shows: only while no check's results have been shown in this pane (before the
    /// first, during the first check, after a first check failed or was cancelled), and never with results or the
    /// Setup form on screen.</summary>
    public static bool WelcomeShows(PaneShows shows, bool everShownResults) =>
        shows == PaneShows.Welcome && !everShownResults;

    /// <summary>Whether the header shows Check again: once a check's results were shown here (before that, the welcome's
    /// Check project and the Setup form's Save are the one action), and never while Project details are shown: there the
    /// form's foot holds the one check button, "Check again" or "Save and check" (design pass section 6, Ben 2026-12-20:
    /// the Summary had two). A check running keeps its Cancel in the header (the view's own rule).</summary>
    public static bool HeaderCheckAgain(PaneShows shows, bool everShownResults) =>
        everShownResults && shows is not (PaneShows.Welcome or PaneShows.Setup);

    /// <summary>The header's line under the title when nothing is checked yet.</summary>
    public const string NotCheckedYet = "Not checked yet";

    // ---- the Setup footer (change 3) ---------------------------------------------------------------------------

    /// <summary>The Setup footer before anything is chosen: what a blank does.</summary>
    public const string BlankFact = "A fact left blank makes its rules Needs review, never a pass.";

    /// <summary>The Setup footer (UI polish change 7): before a choice, <see cref="BlankFact"/>; after, what Save writes
    /// ("Saves 4 facts to Project Information (one undo).") and what stays unset, by name, with what that leaves
    /// ("Escape openings and exit doors still need marking: their rules will need review."). <paramref name="chosen"/>
    /// is what Save writes (<see cref="Unsaved"/>), so the footer and the button never disagree.</summary>
    public static string SetupFooter(int chosen, IReadOnlyList<string> unsetFacts, IReadOnlyList<string> unmarked,
                                     IReadOnlyList<string>? blockers = null, string? rooms = null)
    {
        blockers ??= [];
        ArgumentNullException.ThrowIfNull(unsetFacts);
        ArgumentNullException.ThrowIfNull(unmarked);

        // before a choice: a fact without which nothing is checked says so first (review round 3), never only that
        // a blank makes its rules need review
        if (chosen == 0 && rooms is null)
            return blockers.Count == 0 ? BlankFact
                : string.Join(" ", blockers) + (unsetFacts.Count + unmarked.Count > 0 ? " " + BlankFact : "");
        var words = new List<string>();
        if (chosen > 0)
            words.Add($"Saves {chosen} {(chosen == 1 ? "fact" : "facts")} to Project Information{(rooms is null ? " (one undo)" : "")}.");
        if (rooms is not null)                    // the Sleeping rooms tab's ticks: what Save writes on the rooms
            words.Add(rooms + (chosen > 0 ? " One undo for both." : " One undo."));
        words.AddRange(blockers);
        if (unsetFacts.Count > 0)
            words.Add($"{Capital(And(unsetFacts))} {(unsetFacts.Count == 1 ? "isn't" : "aren't")} set yet: {(unsetFacts.Count == 1 ? "its" : "their")} rules will need review.");
        // every checklist line is many elements ("escape openings", "the rooms left blank"): their rules, never "its"
        if (unmarked.Count > 0)
            words.Add($"{Capital(And(unmarked))} still need marking: their rules will need review.");
        return string.Join(" ", words);
    }

    /// <summary>The zoning district's step as the footer names it, and what the footer says while it isn't set.</summary>
    public const string ZoneStep = "zoning district";

    public const string NoZone = "Choose the zoning district: nothing can be checked without it.";

    /// <summary>The footer while the address is missing: the line under the address box says why it is needed, the
    /// footer says it once, short (Ben's walkthrough, 2026-12-19).</summary>
    public static string NoAddress => ZoningSwitch.On ? "Add the address to continue." : NoStateZip;

    /// <summary>The footer while the state and ZIP code is missing, with zoning off (GOD-109).</summary>
    public const string NoStateZip = "Add the state and ZIP code to continue.";

    /// <summary>What the footer says while the street edge kept is no longer an edge of the lot.</summary>
    public const string NoStreet = "Pick the street edge again: nothing can be checked until then.";

    /// <summary>The Setup form's one button: "Save and check". Save writes the facts chosen, then checks (anything still
    /// unset makes its rules need review, never a pass). Never a count on it (the calm Setup, client-model eval of
    /// 2026-12-07): Save writes every fact chosen (the address and More facts too; sprinklers and new-or-existing are two
    /// in one step), so "Save 6 and check" stood under "5 facts decide which laws apply"; what it writes is said on its
    /// hover ("Saves 6 facts to Project Information").</summary>
    public static string SaveAndCheck(int _) => "Save and check";

    /// <summary>Project details' one check button (design pass section 6): "Save and check" while anything chosen is not
    /// saved, else the header's own name for checking, "Check" before any check's results were shown here and "Check
    /// again" after (CheckWords.Idle): never "Start check".</summary>
    public static string SetupCheck(int changes, bool everShownResults) =>
        changes > 0 ? SaveAndCheck(changes) : CheckWords.Idle(everShownResults);

    /// <summary>Start's words while it waits (eval of the UX stack: a greyed "Save 2 and check" read as an action
    /// refused): what the architect still sets, "3 steps left to set" or "1 step left to set" (the numbered steps, as the
    /// count above says them; review round 1 of the eval fixes: "facts left to check" read as Gordium's), or the edition to choose.</summary>
    public static string StartWaits(int left, bool editionBlocked) =>
        editionBlocked ? "Choose the edition in force" : left == 1 ? "1 step left to set" : $"{left} steps left to set";

    /// <summary>Start's words while it waits, from the steps as typed: <see cref="ConfirmGroupsStart"/> when all that waits
    /// is the occupancy groups shown and waiting to be confirmed (GOD-64: never "1 step left to set" over groups shown),
    /// else <see cref="StartWaits(int, bool)"/>.</summary>
    public static string StartWaits(IReadOnlyList<SetupTask> live, bool editionBlocked)
    {
        ArgumentNullException.ThrowIfNull(live);
        var open = live.Where(s => !s.Done).ToList();
        return !editionBlocked && open.Count > 0 && open.All(s => s.ToConfirm) ? ConfirmGroupsStart : StartWaits(open.Count, editionBlocked);
    }

    /// <summary>Start's words while only the occupancy groups wait to be confirmed for the use (GOD-64).</summary>
    public const string ConfirmGroupsStart = "Confirm the occupancy groups";

    /// <summary>Start's words while a fact deciding the code books changed and they aren't confirmed again (GOD-21:
    /// Continue on the code books step confirms them; <see cref="SetupSummary.BooksNeedConfirm"/>).</summary>
    public const string ConfirmBooksFirst = "Confirm the code books first";

    /// <summary>The footer's line while only that waits: why, and how to confirm them.</summary>
    public const string ConfirmBooksWhy =
        "A fact that decides the code books changed since the last check: confirm them on the Code books step (its Continue or Done), then check.";

    /// <summary>The footer's words for a form and its draft: what Save writes (<see cref="Unsaved"/>: the same count
    /// the button says), and each numbered step still not set once it has, by its title (a fact to set, a mark to set
    /// on elements).</summary>
    public static string SetupFooter(SetupScreen screen, SetupDraft draft) => FactsFooter(screen, draft);

    /// <summary>The fields the draft changes (a choice that differs from what the model holds): what Save writes and
    /// counts ("Save 3 facts"), and what the footer calls chosen, not saved yet.</summary>
    public static int Unsaved(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        // a number box emptied over a held value is never written (SetupDraft.Emptied: Save refuses it), so never counted
        // as a fact Save writes (the final pass's live run: "Saves 1 fact" stood over the emptied Stories)
        return screen.Fields.Count(f => draft.Changes(f) && !draft.Emptied(f)) + TickBoxes.AllWrites(screen, draft).Count
               + (CodeBookTicks.Changed(screen, draft) ? 1 : 0) + (PlaceAlone(screen, draft) ? 1 : 0);
    }

    /// <summary>A Look up's place not saved, its address not changed with it (with the address, one fact: the place goes
    /// with it).</summary>
    private static bool PlaceAlone(SetupScreen screen, SetupDraft draft) =>
        SetupFacts.PlaceChanged(screen, draft) && !screen.Fields.Any(f => f.Mark == Marks.Address && draft.Changes(f));

    /// <summary>Whether the form holds anything not saved: a choice Save writes, or a number box emptied over a held value
    /// (never written, but Undo changes brings the held value back; the final pass's review round).</summary>
    public static bool AnyUnsaved(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        return Unsaved(screen, draft) > 0 || screen.Fields.Any(draft.Emptied);
    }

    /// <summary>Check zoning only: a link beside Start check while only the district is known (Ben's decision 1 of
    /// 2026-12-06): the results show Zoning alone, a fail anywhere still shown.</summary>
    public const string CheckZoningOnly = "Check zoning only";

    /// <summary>Check project or Check again over a form holding changes not saved (SetupRun.Unsaved): nothing checked,
    /// never a check of what the model holds while the form shows otherwise.</summary>
    public const string CheckUnsaved = "Project details shows facts not saved: the check would read what the model holds. Save and check them in the form, or Undo changes. Nothing was checked.";

    /// <summary>The results' foot (PR 7 of the redesign of 2026-12-06): what Summary and Excel say of the results shown,
    /// each as it prints it: the Summary stamps "Partial check" with topics off; the Excel workbook is the checker's own,
    /// every result whatever the topics (review round 1: the foot said Excel was stamped partial too). Stale: they refuse until the next check (ComplianceSummary.Refusal, ExcelExport.Refusal),
    /// said here before the click.</summary>
    public static string ExportWords(CheckSetsShown? sets, bool stale, bool checking = false) =>
        checking ? CheckingFoot
        : stale ? "Summary and Excel wait for a fresh check: these results are stale."
        : sets is { IsAll: false } ? "The Summary says \u201CPartial check\u201D: some topics are off. Excel lists every result."
        : "Summary and Excel list every topic.";

    /// <summary>The foot's own short label beside its buttons, one line at any pane width (review round 4 of PR 7): what
    /// <see cref="ExportWords"/> says in full on hover. Blank when every topic is on and the check is fresh.
    /// <paramref name="checking"/>: a check runs (GOD-21 walkthrough, 53_recheck_64s: the foot still said "Stale: run the
    /// check again" 64 s into the check it asked for): it says the check runs, never to run one.</summary>
    public static string ExportLabel(CheckSetsShown? sets, bool stale, bool checking = false) =>
        checking ? CheckWords.Waiting : stale ? StaleTopic : sets is { IsAll: false } ? "Partial check" : "";   // the topics' own stale words

    /// <summary>The foot's words on hover while a check runs: Summary, Excel and Save wait for it.</summary>
    public const string CheckingFoot = "A check is running: Summary, Excel and saving answers wait for its results.";

    /// <summary>Said when the ribbon's Summary or Excel workbook is clicked while a check runs (the design pass, screen 14:
    /// never the previous check's results while a new one is on its way): <paramref name="action"/> is what waits
    /// ("save the summary", "Export to Excel"). Nothing is saved.</summary>
    public static string ExportWhileChecking(string action) =>
        $"A check is running: {action} once it ends, from its results. Nothing was saved.";

    /// <summary>Said when an answer is saved (Enter on the card's foot) while a check runs: nothing is written.</summary>
    public const string SaveWhileChecking = "A check is running: save your answers once it ends. Nothing was written.";

    /// <summary>Said when a room use or a not-a-stair confirmation is asked for while a check waits or runs: its dialog
    /// isn't opened, so nothing is ticked only to be refused (review round 5 of GOD-45).</summary>
    public const string ConfirmWhileChecking = "A check is running: confirm these once it ends.";

    /// <summary>Whether the foot's Summary and Excel, and the pane foot's one Save, can be clicked: never while a check runs
    /// (they would act on results the check is about to replace, or start a second check).</summary>
    public static bool ActionsOpen(bool checking) => !checking;

    /// <summary>The results' foot's one button (the pane redesign, 2026-12-20: Export as one menu).</summary>
    public const string ExportButton = "Export ▾";

    /// <summary>The Export menu's items, as the ribbon's pull-down names them (RibbonPlan).</summary>
    public const string SummaryItem = "Summary (print or save as PDF)";
    public const string ExcelItem = "Excel workbook";

    /// <summary>Each Export item's caption under its name (the design pass, screen 14), and the item not built yet,
    /// shown greyed with "later" so the menu says what is coming without offering it.</summary>
    public static string SummaryCaption(CheckSetsShown? sets) =>
        sets is { IsAll: false }
            ? "Verdict, the topics on and every fail, with the code's words. Stamped “Partial check”. Not a permit or an approval."
            : "Verdict, every result and the code's words. Not a permit or an approval.";
    public static string ExcelCaption => ZoningSwitch.On
        ? "The zoning worksheet where zoning is checked, one tab per code chapter, one row per result."
        : "One tab per code chapter, one row per result.";       // zoning off (GOD-109): no zoning worksheet

    /// <summary>The Excel item's tooltip.</summary>
    public static string ExcelTip => ZoningSwitch.On
        ? "The check's workbook: the City's zoning worksheet, one tab per code chapter, every result"
        : "The check's workbook: one tab per code chapter, every result";
    public const string PermitSheetsItem = "Permit sheets", Later = "later";

    /// <summary>The foot's hint, where a second button was (one primary a screen: the header's): "Fixed something? Run the
    /// check again." (CheckWords.RunAgain: no words but the button's own label name it).</summary>
    public static string FootHint { get; } = $"Fixed something? {Capital(CheckWords.RunAgain)}.";

    /// <summary>The Export menu's last line, which check it exports: "From the check at 21:24 · Does not comply"; once
    /// stale, "From the check at 21:20, before the model changed" (its files then refuse, saying why: never exported as
    /// current).</summary>
    public static string ExportFrom(DateTime checkedAt, string verdict, bool stale, StaleReason reason = StaleReason.ModelChanged)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        var at = checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return stale ? $"From the check at {at}, {StaleBefore(reason)}" : $"From the check at {at} · {verdict}";
    }

    /// <summary>The foot's Summary button's tooltip, as the summary prints it (review round 2: it promised every result with
    /// topics off, where the summary lists the topics on and every fail, stamped "Partial check").</summary>
    public static string SummaryTip(CheckSetsShown? sets) =>
        sets is { IsAll: false }
            ? "A printable summary stamped \u201CPartial check\u201D: the topics on and every fail, with the law's words"
            : "A printable summary of every result, with the law's words";

    /// <summary>The five-facts form's footer line (Ben's decisions 1 and 3 of 2026-12-06): what Start does, what waits
    /// for it, or why nothing is checked (an earlier edition Gordium doesn't cover, or edition words it can't read).</summary>
    public static string FactsFooter(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (screen.Governing?.NotCovered is { } not)
            return not;
        // what Save writes (the same count the button says; never a number box emptied over a held value, which Save
        // refuses), then what the check waits for
        var chosen = screen.Fields.Count(f => draft.Changes(f) && !draft.Emptied(f)) + (CodeBookTicks.Changed(screen, draft) ? 1 : 0)
                     + (PlaceAlone(screen, draft) ? 1 : 0);
        var rooms = string.Join(" ", new[] { SleepingRooms.SaveWords(screen.Rooms, draft), TickBoxes.MarksSaveWords(screen, draft) }.OfType<string>()) is { Length: > 0 } said ? said : null;
        var save = chosen > 0 || rooms is not null ? SetupFooter(chosen, [], [], [], rooms) + " " : "";
        // a number box emptied over a held value: said, short, as it is typed (never only after a refused Save: the final
        // pass's review round), then what blocks or waits as ever (review round 2: never in their place)
        save += string.Concat(screen.Fields.Where(draft.Emptied).Select(f => SetupDraft.EmptiedShort(f) + " "));
        var open = SetupSteps.Of(screen, draft).Where(s => !s.Done).ToList();
        // short, so the foot stays slim (the pane renders' 02g: at most 70 px); the zoning-only link's tooltip says what it does
        if (open.Count == 0)
            return save + (save.Length > 0 ? "Then checks;" : "Checks;") + " marks and rooms come later, in their topics.";
        // a step whose absence stops the whole check (the zoning district, a street edge off the lot) says so, alone
        var blocking = SetupSteps.Blockers(open);
        // the address missing: said alone (it comes first: the district and the codes wait for it; Ben, 2026-12-19)
        // alone among what blocks, after what Save writes (the rooms ticked, a box emptied: said on every step where Save
        // is; screen 1's own footer is ScreenOne.ContinueWaits, the address alone: SleepingRoomsTests, CalmSetupTests)
        if (blocking.FirstOrDefault(b => b.Step.Field?.Mark == Marks.Address) is { Words: { } first })
            return save + first;
        if (blocking.Count > 0)
            return save + string.Join(" ", blocking.Select(b => b.Words));
        // the facts left and the facts to correct counted apart, as the count above says them ("5 facts and 1 to correct":
        // review round 1 of the honest counts, "Answer the 4 facts left" stood under 3 facts and 1 to correct)
        // a value shown and waiting to be confirmed (the groups set for another use) is no fact to answer: said apart (review
        // round 1 of the GOD-64 wording fix: "Answer occupancy groups" over groups shown)
        var facts = open.Where(s => SetupSteps.IsFact(s) && !s.ToConfirm).Select(s => s.Title.ToLowerInvariant()).ToList();
        var fix = open.Where(s => !SetupSteps.IsFact(s)).Select(s => s.Title.ToLowerInvariant()).ToList();
        var answer = facts.Count == 0 ? "" : facts.Count <= 2 && open.Count <= 2 ? $"answer {And(facts)}"
                     : facts.Count == 1 ? "answer the 1 fact left" : $"answer the {facts.Count} facts left";
        var confirm = open.Any(s => s.ToConfirm) ? ConfirmGroupsWords : "";
        var correct = fix.Count == 0 ? "" : fix.Count <= 2 ? $"correct {And(fix)}" : $"correct the {fix.Count} holding a problem";   // never "facts" (review round 3)
        return save + Capital(And([.. new[] { answer, confirm, correct }.Where(w => w.Length > 0)])) + " to start the check" +
               (SetupSteps.ZoningOnly(screen, draft) ? ", or check zoning only." : ".");
    }

    /// <summary>The footer's words for occupancy groups shown and waiting to be confirmed for the use (GOD-64).</summary>
    public const string ConfirmGroupsWords = "confirm the occupancy groups for the use";

    /// <summary>A requirement a fact the architect states meets (docs/decisions/2026-11-30_met_as_stated.md): its
    /// status word, never "Complies" (Gordium didn't verify it); its row's reason quotes the statement.</summary>
    public const string MetAsStated = "Met (as you stated)";

    /// <summary>What a met-as-stated result means, said once where such results are counted.</summary>
    public const string MetAsStatedMeans = "Met (as you stated): Gordium didn't verify these; they rest on what you stated on Project Information.";

    // ---- the results' top (change 7) ---------------------------------------------------------------------------

    /// <summary>The first sentence under the state: where to start (what fails, then fix 1).</summary>
    public static string StartHere(int fails, int fixes) => fails > 0
        ? fixes > 0 ? "Start with what fails, just below; then fix 1." : "Start with what fails, just below."
        : fixes > 0 ? "Nothing fails. Start with fix 1 below." : "";

    /// <summary>How many results a filter shows (the rows placed in its sections: needs review counts the results to
    /// check by hand too, as the filter shows them).</summary>
    public static int FilterCount(IReadOnlyList<ListRow> placed, ListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(placed);
        return filter switch
        {
            ListFilter.Fails => placed.Count(r => r.Section == ListSection.Fails),
            ListFilter.Review => placed.Count(r => r.Section is ListSection.Review or ListSection.ByHand),
            ListFilter.Complies => placed.Count(r => r.Section == ListSection.Complies),
            _ => placed.Count,
        };
    }

    /// <summary>The fold for the worker's count by law: "Counts by law (Zoning, Egress)".</summary>
    public static string CountsByLaw(IEnumerable<string?> laws, bool open) =>
        open ? "Hide the counts by law" : $"Counts by law ({string.Join(", ", laws.Where(l => l is not null))})";

    // ---- what changed (change 9) -------------------------------------------------------------------------------

    /// <summary>How many changed results are listed by name; the rest are counted.</summary>
    public const int ChangesListed = 4;

    /// <summary>Whether what changed is a list (some verdict changed), or the worker's one line ("Nothing changed
    /// since the check at 01:10.", "2 results say something new").</summary>
    public static bool ChangeIsList(CheckChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Rows.Count > 0;
    }

    /// <summary>"Since 14:32 · 3 rules changed (9 places)": counted by rule (Ben's decision 5 of 2026-12-06), the time of
    /// the check before when known.</summary>
    public static string ChangeHeading(CheckChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        // the results no longer in the check counted apart from those that changed (egress UI audit, finding 4: setting
        // the occupancy group took 148 rules for other groups out, and the heading said "196 results changed")
        // counted by rule, the places in brackets where they differ (Ben's decision 5 of 2026-12-06)
        // a rule left the check only when none of its places is in the newer check; a place gone from a rule still
        // checked elsewhere is a change of that rule (one door of 24 deleted: "1 rule changed", never "1 rule left")
        var since = change.Since is { } at ? $"Since {at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} · " : "";
        return since + (ChangeTally(change) is { Length: > 0 } tally ? tally : $"{RuleCounts.RulesWords(0)} changed");   // as before: "0 rules changed"
    }

    /// <summary>"3 rules changed (9 places) · 1 rule left the check": <see cref="ChangeHeading"/>'s count, without its
    /// time, said the same by the line under the header once a check ends (GOD-12 item 1, review round 1: the line
    /// counted places and rows that left the check as "196 results changed" over a card saying "35 changed · 161 left
    /// the check"), then each law that didn't run, or ran this time but not last time (<see cref="LawsWords"/>). Empty when no result
    /// changed and every law ran on both checks.</summary>
    public static string ChangeTally(CheckChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var goneRows = change.Rows.Where(r => r.After is null && !r.RuleStays).ToList();
        var changedRows = change.Rows.Where(r => r.After is not null || r.RuleStays).ToList();
        int gone = goneRows.Select(r => r.Rule).Distinct(StringComparer.Ordinal).Count(),
            n = changedRows.Select(r => r.Rule).Distinct(StringComparer.Ordinal).Count();
        var changed = $"{RuleCounts.RulesWords(n)} changed{RuleCounts.PlacesWords(n, changedRows.Count)}";
        var left = $"{RuleCounts.RulesWords(gone)} left the check{RuleCounts.PlacesWords(gone, goneRows.Count)}";
        var parts = new List<string>();
        if (n > 0)
            parts.Add(changed);
        if (gone > 0)
            parts.Add(left);
        // a law that didn't run, or ran this time but not last time: said by name with why, its results never counted as gone or
        // changed (GOD-222)
        if (LawsWords(change.NotRun, change.RanAgain) is { Length: > 0 } laws)
            parts.Add(laws);
        return string.Join(" · ", parts);
    }

    /// <summary>"Egress (NY State Building Code 2025) didn't run: its rules are being re-validated, run the check again
    /// in a few minutes" for each law that didn't run on the newer check, and "Egress (…) ran this time but not last time,
    /// so its 907 rules aren't compared with the last check" for each that ran on it but not on the check before, joined by
    /// " · "; "" when every law ran on both (GOD-222: a law held while it was re-validated read "907 rules left the
    /// check", then "907 rules changed", though no rule had changed).</summary>
    public static string LawsWords(IReadOnlyList<LawNotRun> notRun, IReadOnlyList<LawRanAgain> ranAgain)
    {
        ArgumentNullException.ThrowIfNull(notRun);
        ArgumentNullException.ThrowIfNull(ranAgain);
        // "didn't run", as the pane's other lines say it ("1 law didn't run", "(egress didn't run: …)"): never "this
        // time", said again while a law waits on the rooms check after check; "ran this time but not last time", never
        // "again": a law that waited on the rooms may run for the first time (wording skeptic, round 1)
        return string.Join(" · ", notRun.Select(l => $"{l.Name} didn't run: {l.Why}")
                                        .Concat(ranAgain.Select(l => $"{l.Name} ran this time but not last time, so its "
                                                                     + (l.Others > 0 ? $"{RuleCounts.RulesWords(l.Rules)} and {l.Others} other result{(l.Others == 1 ? "" : "s")} aren't"
                                                                        : l.Rules == 1 ? "1 rule isn't" : $"{l.Rules} rules aren't")
                                                                     + " compared with the last check")));
    }

    /// <summary>The changed results listed: the first <see cref="ChangesListed"/>, or every one once "Show all" is
    /// opened (<paramref name="all"/>), in the worker's order.</summary>
    public static IReadOnlyList<RowChange> ChangesShown(CheckChange change, bool all = false)
    {
        ArgumentNullException.ThrowIfNull(change);
        return all ? change.Rows : change.Rows.Take(ChangesListed).ToList();
    }

    /// <summary>"Show all 9" when more changed than are listed, "Show fewer" once open; null when every one is listed.</summary>
    public static string? ChangesMore(CheckChange change, bool all = false)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change.Rows.Count <= ChangesListed)
            return null;
        return all ? "Show fewer" : $"Show all {change.Rows.Count}";
    }

    /// <summary>What changed's one line when the architect changed a fact and no result changed at all (review round 2:
    /// "Nothing changed" beside "You changed: …" contradicted itself): "No result changed since 14:32."; else the
    /// checker's own line.</summary>
    public static string ChangeWords(CheckChange change, bool factsChanged)
    {
        ArgumentNullException.ThrowIfNull(change);
        return factsChanged && change.Rows.Count == 0 && change.Said == 0 && change.Compared && change.NotRun.Count == 0 && change.RanAgain.Count == 0
            ? "No result changed" + (change.Since is { } at ? $" since {at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}." : ".")
            : change.Words;
    }

    /// <summary>"2 more say something new (the same verdict)", or null.</summary>
    public static string? ChangesSaid(CheckChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.Said == 0 ? null
            : $"{change.Said} more result{(change.Said == 1 ? " says" : "s say")} something new with the same verdict.";
    }

    private static bool Same(SetupField a, SetupField b) =>
        a.Current == b.Current
        // the groups as lists ("B, R-2" is "R-2, B"), never one held group taken for another
        || a.Many && b.Many && a.Problem is null && b.Problem is null
           && OccupancyGroupWords.Normal(a.Current) == OccupancyGroupWords.Normal(b.Current)
        || a.Kind == b.Kind && a.Problem is null && b.Problem is null
           && (a.Kind == FieldKind.Feet ? a.HeldFeet is { } x && b.HeldFeet is { } y && x == y
               : a.CurrentChoice is { } c && b.CurrentChoice is { } d && c.Value == d.Value);

    /// <summary>What the architect changed between the two checks (change 40: "You changed: …"), from both checks'
    /// project facts as the Setup form reads them (null: not known for one of them); null when nothing changed.
    /// <paramref name="notUsed"/>: a "has none" tick stated Yes that this check didn't use, by its mark, with why
    /// (HasNone.NotUsed): said as "stated, but not used: why", never as used (Revit eval 2026-12-15, U2); likewise an
    /// Elevators or Shafts No the model's drawing overrules ("stated, but not used: the model shows elevator or lift
    /// families drawn (…)": ChecklistFromModel.Shown), each by the value that states its line none (ChecklistFromModel.NoneValue).</summary>
    public static string? FactsChanged(IReadOnlyList<SetupField>? before, IReadOnlyList<SetupField>? after,
                                       IReadOnlyDictionary<Guid, string>? notUsed = null)
    {
        if (before is null || after is null)
            return null;
        var old = before.GroupBy(f => f.Mark.Guid).ToDictionary(g => g.Key, g => g.First());
        var said = new List<string>();
        foreach (var f in after)
        {
            // what it holds and whether Gordium can read it (a value that isn't one of its words is its own state: never
            // said as cleared, and a change into it is said; review after #190/#191)
            // a problem counts only when both reads could tell (the zone's and use's lists come with the place's options,
            // which one read may not have had: the same value is then no change)
            // the same value held is no change, whatever the project's units now show it in (a length or an area: its
            // exact feet or square feet) or however a word is typed (a choice the check reads the same; review after
            // main 7bdad7c5: m² for sq ft said "You changed" of an area nobody touched)
            if (!old.TryGetValue(f.Mark.Guid, out var o) || Same(o, f) && (o.Problem == f.Problem || o.Kind != f.Kind))
                continue;
            var label = SetupSteps.Title(f.Mark, f.Label);
            said.Add(f.Problem is not null && o.Kind == f.Kind ? $"{label}: a value Gordium can't read"
                     : f.Current is null ? $"{label} cleared"
                     : f.Kind == FieldKind.StreetPick ? $"{label} picked again"            // never the edge's coordinates
                     : $"{label}: {f.CurrentLabel}"
                       + (notUsed is not null && notUsed.TryGetValue(f.Mark.Guid, out var why)
                          && f.CurrentChoice?.Value == ChecklistFromModel.NoneValue(f.Mark)
                          ? $", stated, but not used: {why}" : ""));
        }
        return said.Count == 0 ? null : "You changed: " + string.Join("; ", said) + ".";
    }

    /// <summary>What a screen reader says for What changed: every changed result, each on its line in the worker's
    /// order (the ones listed and the ones "Show all" opens: never a count of its own), then the results that say
    /// something new, in the card's own words (<see cref="ChangesSaid"/>; the count is the heading's, said before it:
    /// review round 5). A change that is no list: the worker's one line.</summary>
    public static string ChangesAll(CheckChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!ChangeIsList(change))
            return change.Words;
        var lines = change.Rows.Select(r => "• " + r.Words).ToList();
        if (ChangesSaid(change) is { } said)
            lines.Add(said);
        return string.Join("\n", lines);
    }

    /// <summary>A changed result's glyph status: its new verdict's (<see cref="ChangeTone"/>) while the results
    /// stand, the clock once they are stale (never a green complies for a model that may have changed).</summary>
    public static PanelStatus ChangeStatus(RowChange change, bool stale) => StatusLook.Of(ChangeTone(change), stale);

    /// <summary>A changed result's glyph: its new verdict's (the worker's; complies only from a known complies).</summary>
    public static Tone ChangeTone(RowChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return change.After switch
        {
            Verdict.DoesNotComply => Tone.Fails,
            Verdict.Complies => Tone.Complies,
            Verdict.MetAsStated => Tone.Met,
            Verdict.NotApplicable => Tone.Neutral,
            _ => Tone.Review,
        };
    }

    // ---- the error (change 10) and stale (change 11) states -----------------------------------------------------

    /// <summary>The error's title.</summary>
    public const string ErrorTitle = "Gordium couldn't finish this check";

    /// <summary>The error's one sentence: nothing passes, nothing changed.</summary>
    public const string ErrorWords = "Nothing was checked, so nothing here passes or fails. Your model wasn't changed.";

    /// <summary>The error's buttons.</summary>
    public const string TryAgain = "Try again";

    public const string CopyDetails = "Copy details for support";

    /// <summary>A topic's badge once its results are stale (the topics view, PR 3): what was checked before is never
    /// said to comply, whatever the reason.</summary>
    public static readonly string StaleTopic = $"Stale: {CheckWords.RunAgain}";

    /// <summary>The code menu's tooltip (independent review of PR 5: it named the Chapters and What to fix lists, retired
    /// where topics exist): the menu sets which topics are shown.</summary>
    public const string CodeMenuTip = "Codes shown. Gordium checks every code that applies; this only sets which topics are shown, the rest " +
                                      "folded into one line (By code always shows the whole code). Every fail is still shown at the top, and " +
                                      "the headline counts what is left out.";

    /// <summary>Said after "Still open: …" once the results are stale (model changed, or the check cancelled): the counts
    /// are the last check's (review round 2 of the check-first stack).</summary>
    public static readonly string StaleStillOpen = $" (from the last check, now stale: {CheckWords.RunAgain})";

    /// <summary>A stale topic's "+ N more" (the topics view): how many, never what they were.</summary>
    public static string StaleMore(int n) => n == 1 ? $"+ 1 more, stale: {CheckWords.RunAgain}" : $"+ {n} more, stale: {CheckWords.RunAgain}";

    /// <summary>When stale results are from, by why: "before the model changed", "before the check you cancelled".
    /// Every stale wording of the pane (the banner, the state line, a copied row, a result's detail) says it from here.</summary>
    public static string StaleBefore(StaleReason reason) => reason switch
    {
        StaleReason.Cancelled => "before the check you cancelled",
        StaleReason.ZoneDoubted => "before Gordium doubted the zoning district",
        _ => "before the model changed",
    };

    /// <summary>The state line's words once stale: "Does not comply (before the model changed)".</summary>
    public static string StaleState(string state, DateTime checkedAt) =>
        $"{state} (at {checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)})";

    /// <summary>The header's second line while the results stand: "Checked 14:32 · Read the New Construction phase" (the
    /// phase checked, PhaseChecked: the architect sees which phase's building and Rooms the results are of), or "Checked
    /// 14:32" for a model with no phases.</summary>
    public static string CheckedSub(DateTime checkedAt, string? phase) =>
        $"Checked {checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}" +
        (string.IsNullOrWhiteSpace(phase) ? "" : $" · Read {ResultText.PhaseWords(phase)}");

    /// <summary>The header's second line once stale (UI polish change 39): "Checked 14:32 · model changed since".</summary>
    public static string StaleSub(StaleReason reason, DateTime checkedAt) => reason switch
    {
        StaleReason.Cancelled => $"Checked {checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} · a later check was cancelled",
        StaleReason.ZoneDoubted => $"Checked {checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} · district in doubt since",
        _ => $"Checked {checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} · model changed since",
    };

    /// <summary>The out-of-date banner pinned under the header, beside its one button Check again (GOD-12 item 5: the
    /// banner scrolled away with the list; the redesign: one banner over everything greyed): "Model changed after 14:32:
    /// these results may not hold", or after a cancel "Results from 14:32, before the check you cancelled: they may not
    /// hold".</summary>
    public static string StaleStrip(StaleReason reason, DateTime checkedAt)
    {
        var at = checkedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return reason switch
        {
            StaleReason.Cancelled => $"Results from {at}, {StaleBefore(reason)}: they may not hold",
            StaleReason.ZoneDoubted => $"District in doubt after {at}: these results may not hold",
            _ => $"Model changed after {at}: these results may not hold",
        };
    }

    /// <summary>A copied row once stale: "... (checked 14:32, before the check you cancelled)".</summary>
    public static string StaleCopy(string line, DateTime checkedAt, StaleReason reason) =>
        $"{line} (checked {checkedAt:HH:mm}, {StaleBefore(reason)})";

    /// <summary>A result's detail once stale: what it says first, and its step's words (CheckWords.RunAgain, never the
    /// header button's name: review round 5 of GOD-12 PR 5).</summary>
    public static string StaleDetail(DateTime checkedAt, StaleReason reason) => reason switch
    {
        StaleReason.Cancelled => $"These results are from {checkedAt:HH:mm}, {StaleBefore(reason)}: this verdict may no longer hold. {CheckWords.RunAgainStart} before acting on it.",
        StaleReason.ZoneDoubted => $"Gordium isn't sure of the district since this check ({checkedAt:HH:mm}): this verdict may not hold. Confirm or change the district in Project details, then {CheckWords.RunAgain}.",
        _ => $"The model changed after this check ({checkedAt:HH:mm}): this verdict may no longer hold. {CheckWords.RunAgainStart} before acting on it.",
    };

    public static string StaleStep(StaleReason reason) => reason switch
    {
        StaleReason.Cancelled => $"{CheckWords.RunAgainStart}: these results are from {StaleBefore(reason)}.",
        StaleReason.ZoneDoubted => $"Confirm or change the district in Project details, then {CheckWords.RunAgain}.",
        _ => $"{CheckWords.RunAgainStart}: the model changed after this check.",
    };

    /// <summary>Show's refusal when none of the elements is in the model now (deleted since the check, in a linked model,
    /// or an area read from the walls): CheckWords.RunAgain, never the header button's name (a deletion makes the
    /// results stale, which renames it: review rounds 4 and 5 of GOD-12 PR 5).</summary>
    public static string NotInModelNow() =>
        "Its elements aren't in this model now (deleted since the check, in a linked model, or an area Gordium read from " +
        $"the walls): {CheckWords.RunAgain}{CheckWords.AtTop}.";

    /// <summary>The ribbon badge's tooltip once stale (PR #168), by why.</summary>
    public static string StaleBadgeTip(StaleReason reason, string at) => reason switch
    {
        StaleReason.Cancelled => $"These results are from the {at} check, {StaleBefore(reason)}. Click to check again.",
        StaleReason.ZoneDoubted => $"Gordium isn't sure of the district the {at} check used. Confirm it in Project details, then {CheckWords.RunAgain}.",
        _ => $"The model changed after the {at} check. Click to check again.",
    };

    /// <summary>The selection strip's line once stale (PR #168), by why: "2 results mentioned it at 14:32. The model
    /// changed since." (UI polish strings, selection strip).</summary>
    public static string StaleSelection(string mentioned, string at, StaleReason reason) => reason switch
    {
        StaleReason.Cancelled => $"{mentioned} at the check at {at}, {StaleBefore(reason)}, so {CheckWords.RunAgain}.",
        StaleReason.ZoneDoubted => $"{mentioned} at {at}. Gordium isn't sure of the district since.",
        _ => $"{mentioned} at {at}. The model changed since.",
    };

    /// <summary>Why no compliance summary is made of stale results (PR #168), by why.</summary>
    public static string StaleSummaryRefusal(string at, StaleReason reason) => reason switch
    {
        StaleReason.Cancelled => $"These results are from the check at {at}, {StaleBefore(reason)}, so they may not hold: {CheckWords.RunAgain}, then save the summary.",
        StaleReason.ZoneDoubted => $"Gordium isn't sure of the district the check at {at} used: confirm or change it in Project details and {CheckWords.RunAgain}, then save the summary.",
        _ => $"The model changed after the check at {at}, so its results may not hold: {CheckWords.RunAgain}, then save the summary.",
    };

    /// <summary>The stale banner's title, from why: "The model changed after this check (14:32)", or for a cancelled
    /// check "These results are from 14:32, before the check you cancelled".</summary>
    public static string StaleTitle(StaleReason reason, DateTime when) => reason switch
    {
        StaleReason.Cancelled => "Check cancelled",
        StaleReason.ZoneDoubted => "The zoning district is in doubt",
        _ => "The model changed after this check",
    };

    /// <summary>What stale means for the results below, from why.</summary>
    public static string StaleWords(StaleReason reason, DateTime when) => reason switch
    {
        StaleReason.Cancelled => $"These results are from {when.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}, before the check you cancelled, and may be out of date. They stay marked out of date until you {CheckWords.RunAgain}.",
        StaleReason.ZoneDoubted => $"These results are from {when.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)}, {StaleBefore(reason)}. They stay marked out of date until you confirm or change it and {CheckWords.RunAgain}.",
        _ => $"These results are from {when.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)} and may be out of date. They stay marked out of date until you {CheckWords.RunAgain}.",
    };

    /// <summary>The check's progress card's title.</summary>
    public static string Checking(string? project) => $"Checking {project ?? "this project"}…";
}

/// <summary>What the pane's picking card says while Revit waits for a click: its title, the words under it, its last line,
/// and its link's word ("Cancel" where nothing is kept; spot grades say "Done": the markers placed stay, review round 1).</summary>
public sealed record PickCardWords(string Title, string Words, string Esc, string Stop = "Cancel");
