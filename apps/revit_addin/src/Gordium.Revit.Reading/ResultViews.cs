using Gordium.Worker;
using System.Text.Json;

namespace Gordium.Revit.Reading;

// The results as two views of one answer (UI polish changes 17 to 21, 23 to 27 and 33 to 37; Ben approved 2026-11-23):
// "What to fix" groups what needs review by what the architect can do next, from the checker's own asks
// (result.view.items[].asks, docs/revit/checker_ui_data.md); "By code" places every row in its document's chapters
// and sections (items[].in_code, view.contents). Revit-free: what each view says is decided here and tested; the
// Revit layer only draws it. The rules: every row is in both views, never hidden (a row the data can't place goes in a
// group or node of its own, said so); every count is of the checker's rows, said by rule (each rule once at its worst place's verdict, its places in brackets where they differ: Ben's decision 5 of 2026-12-06); nothing here works out a verdict;
// a group or chapter is never green while anything in it fails, needs review or isn't checked yet.

/// <summary>The results views: What to fix and By code (change 17), and the chapters (Ben's GOD-5 and GOD-6,
/// 2026-12-01), the pane's default since (added last, so a view remembered by name keeps its meaning).</summary>
public enum ResultsViewKind { WhatToFix, ByCode, Chapters, Topics }

/// <summary>What the architect can do about a group of results, in the order the groups are shown (change 21): what
/// fails first; then what needs review, by the kind of work: what needs something from the architect (in Revit, by
/// hand, or an open question about the law: <see cref="ResultViews.FromYou(FixKind)"/>), then what is for the architect
/// to confirm against the code (the decisions it leaves to judgment, the code's words to check the design against), so
/// the list reads in the headline's two parts; then what Gordium hasn't checked; then what complies or doesn't apply
/// (folded, so no row is ever out of the view).</summary>
public enum FixKind { Fails, Answer, Mark, FixModel, Survey, Measure, OpenQuestion, Decide, Confirm, NotChecked, Done }

/// <summary>One thing to do, the checker's ask (<c>asks[]</c>, one key for every row asking the same), and the rows
/// waiting on it.</summary>
/// <param name="Key">The ask's key (rows with the same key ask the same thing), or the row's id for a row with no ask.</param>
/// <param name="Kind">Its group.</param>
/// <param name="Headline">What to do, in a few words (the ask's <c>headline</c>); a row with no ask: its name.</param>
/// <param name="Why">The checker's own words behind "Why?" (the ask's <c>why</c>, or the row's reason), or null.</param>
/// <param name="Field">The fact or mark that answers it (<c>building.occupancy_groups</c>, <c>doors[].exit</c>), or null.</param>
/// <param name="Elements">The elements it names (UniqueIds), each once.</param>
/// <param name="Rows">The rows waiting on it, each once, in the answer's order.</param>
public sealed record FixCard(string Key, FixKind Kind, string Headline, string? Why, string? Field,
                             IReadOnlyList<string> Elements, IReadOnlyList<ResultRow> Rows)
{
    private readonly string? _title;

    /// <summary>The card's one line in the list: its <see cref="Headline"/>, or, where the same words head other cards
    /// of its group, the rule its results are about ("Corridor width kept clear (BCNYS 1020.4)"), so the cards can be
    /// told apart (egress UI audit, finding 3: 29 cards read "Check this by hand: a person decides it"). The checker's
    /// words stay the headline: the detail page's steps and the card's tooltip say them.</summary>
    public string Title { get => _title ?? Headline; init => _title = value; }

    /// <summary>On a follow-up question, the question it hangs on (the ask's <c>depends_on</c>), else null.</summary>
    public DependsOn? DependsOn { get; init; }

    /// <summary>On a card of the code's words to check (<see cref="FixKind.Confirm"/>), the section of the code it
    /// holds, as the checker names it ("Chapter 7 · 716 Opening Protectives": the ask's <c>topic</c>), else null.</summary>
    public string? Topic { get; init; }

    /// <summary>Whose fix it is (GOD-18: the ask's <c>owner</c>, the checker's reviewed table): the architect's (the model
    /// to fix, a fact to state) or Gordium's limit (Gordium can't measure this yet); null for a decision, a question of
    /// the law, or an older checker that says neither.</summary>
    public BlockerOwner? Owner { get; init; }
}

/// <summary>A follow-up question's parent (an ask's <c>depends_on</c>, docs/revit/checker_ui_data.md): the fact of the
/// question it hangs on ("facts.accessory_dwelling_unit" for "Is the ADU detached?"), and that question's answers that
/// make the follow-up moot, in the form's words ("No" for the checker's <c>false</c>, "Yes" for <c>true</c>, a word
/// as it is).</summary>
public sealed record DependsOn(string Field, IReadOnlyList<string> MootIf);

/// <summary>One group of "What to fix": its kind, title, the cards in it and every row it holds (each once).</summary>
public sealed record FixGroup(FixKind Kind, string Title, string? Sub, IReadOnlyList<FixCard> Cards, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>"See 3 rules (8 places)", "See 1 rule": counted by rule (Ben's decision 5 of 2026-12-06); what is settled
    /// says its own split (<see cref="ResultViews.SettledWords"/>: review round 2), never a rule that fails elsewhere.</summary>
    public string SeeWords => See is { } own ? "See " + own
        : "See " + RuleCounts.RulesWords(RuleCounts.Rules(Rows)) + RuleCounts.PlacesWords(RuleCounts.Rules(Rows), Rows.Count);

    /// <summary>The count "See" says when it isn't every rule of <see cref="Rows"/> (what is settled), or null.</summary>
    public string? See { get; init; }
}

/// <summary>A node's state in "By code", the worst inside it (change 34): fails, then needs review, then not checked
/// yet (a row Gordium didn't check, or a part of the document it has no rules for), then complies only when every row
/// inside complies and nothing inside is unchecked; doesn't apply when every row inside doesn't; nothing to check
/// (a definitions chapter, no rows) last.</summary>
public enum CodeState { Fails, Review, NotCheckedYet, Complies, NotApplicable, NothingToCheck, MetAsStated }

/// <summary>What a node of "By code" is.</summary>
public enum CodeLevel { Document, Chapter, Section, Rule, Others }

/// <summary>One node of the "By code" tree: a document, chapter (or article), section, a rule with its rows, or a fold
/// of the parts Gordium hasn't checked ("30 other chapters"), each with its state from the rows inside.</summary>
/// <param name="Level">Document, chapter, section, rule, or a fold of greyed ones.</param>
/// <param name="Number">"10", "II", "1006", "325-8", a rule's piece "1006.2.1"; null for a document or a fold.</param>
/// <param name="Title">The document's, chapter's, section's or rule's title.</param>
/// <param name="Note">A document's "Governs this building: …" line, or null.</param>
/// <param name="State">The worst state inside (<see cref="ResultViews.StateOf"/>).</param>
/// <param name="Line">The status line: "62 need review · 26 sections not checked yet".</param>
/// <param name="Greyed">Gordium has no row here (not checked yet, or nothing to check): drawn greyed, never hidden.</param>
/// <param name="Children">The nodes inside, in the document's order (greyed runs folded).</param>
/// <param name="Rows">A rule's rows (its parts); empty above the rule.</param>
public sealed record CodeNode(CodeLevel Level, string? Number, string Title, string? Note, CodeState State, string Line,
                              bool Greyed, IReadOnlyList<CodeNode> Children, IReadOnlyList<ResultRow> Rows)
{
    /// <summary>What the document calls it, from its contents: "chapter", "article", "appendix", "section", or
    /// "part" (a piece of a section); a fold's is its nodes' when they share one, else "part".</summary>
    public string Kind { get; init; } = "part";

    /// <summary>The law's own words behind the governing book's <see cref="Note"/> (which_code's cited sections and
    /// quotes, as the which-code line's tooltip says them: <see cref="WhichCode.Tooltip"/>), or null (review round 3:
    /// the quotes are shown where the choice is).</summary>
    public string? NoteTooltip { get; init; }

    /// <summary>A document's scope note (change 24: "Gordium's Building Code egress rules are drafted for day care
    /// (Group I-4) so far…"), said once under the book its rows say it of, or null.</summary>
    public string? Scope { get; init; }
}

/// <summary>Both views of one answer, and the words at the top of either.</summary>
/// <param name="Summary">"98 rules need review · 8 not checked yet · 1 complies" (by rule, worst first, zero counts left out; change 18).</param>
/// <param name="Headline">What the state means (change 19).</param>
/// <param name="Fix">"What to fix": the groups in their order, only the ones with rows.</param>
/// <param name="Code">"By code": one node per document.</param>
public sealed record ResultViewsModel(string Summary, string Headline, IReadOnlyList<FixGroup> Fix, IReadOnlyList<CodeNode> Code)
{
    /// <summary>Whether By code says which code governs and why (a document's "Governs this building: …"): only then may
    /// the pane leave the which-code line off its top (UI polish PR 3 review round 3: with no contents, or no reason
    /// sent, the code choice would otherwise be shown nowhere).</summary>
    public bool ShowsWhichCode => Code.Any(d => d.Note is not null);

    /// <summary>What the headline is said of: each row's verdict and rule, and how many in review wait on the
    /// questions card (<see cref="ResultViews.HeadlineOf"/> says it again as the card's questions change).</summary>
    public IReadOnlyList<(Verdict Verdict, string Rule)> HeadlineRows { get; init; } = [];

    /// <summary>How many rules in review (their worst verdict) wait on a question of the questions card.</summary>
    public int OnQuestions { get; init; }

    /// <summary>How many rules in review (their worst verdict) need something the architect can do (<see cref="ResultViews.FromYou"/>); the
    /// rest in review are the code's words to check or a decision; null: not told apart (every one counted as needing
    /// something, as before).</summary>
    public int? FromYou { get; init; }

    /// <summary>The ids of the rows the scope note is said of (<see cref="ResultViews.DraftedForOneGroup"/>).</summary>
    public IReadOnlySet<string> Scoped { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The scope note (change 24), said once where it matters (the questions card and the book in By code),
    /// or null when no row says its rules are drafted for one group only.</summary>
    public string? Scope { get; init; }

    /// <summary>The check sets the answer sends and what the architect chose to see first (<see cref="ResultViews.Filtered"/>),
    /// or null when the answer sends none (an older worker: nothing is filtered).</summary>
    public CheckSetsShown? Sets { get; init; }

    /// <summary>The answer the views were made from, kept so the views can be made again for another choice.</summary>
    internal CheckResult? Source { get; init; }

    /// <summary>The results by chapter (<see cref="ChapterView"/>; Ben's GOD-5 and GOD-6): each code with results, its
    /// chapters in its order, each chapter's clauses; the rows the check sets list, every fail included.</summary>
    public IReadOnlyList<CodeBook> Chapters { get; init; } = [];

    /// <summary>What to fix's groups of every result, whatever the check sets (a result's detail asks what its own asks
    /// are, wherever it is listed: <see cref="ResultViews.CardsOf"/>), or null when it is <see cref="Fix"/>.</summary>
    internal IReadOnlyList<FixGroup>? WholeFix { get; init; }

    /// <summary>The questions about the project for topics that are off (none of their results listed, none always
    /// asked: <see cref="ProjectQuestions.ByTopic"/>), folded under the questions card's "N more for topics that are
    /// off", never dropped; null when there are none (every topic on, or every question asked).</summary>
    public FixGroup? OffAnswers { get; init; }

    /// <summary>What every rule of the answer leaves to do, whatever the check sets (<see cref="RuleWork"/>): the one
    /// place the verdict line, the stacks, the ribbon's counts and the exports take their counts from.</summary>
    public RuleWork Work { get; init; } = RuleWork.None;
}

/// <summary>Every rule of an answer by what it leaves to do (the calm pane, Ben's approval of 2026-12-07): each rule once,
/// at its worst place, over every result (ticked and unticked topics alike: a phase or a tick never changes it). Made once,
/// in <see cref="ResultViews.Build"/>, from the checker's own verdicts and asks, by the same test as the headline's split
/// (<see cref="ResultViews.FromYou(FixKind)"/>): a rule in review "waits on you" when one of its places in review asks
/// something the architect does (a question, a mark, a model fix, a survey, a measure, an open question about the law);
/// the rest in review are "to check by hand" (the code's words to check, a decision the code leaves to judgment): the
/// group the headline called "for you to confirm against the code". An answer with no asks at all (an older checker) isn't
/// told apart: every rule in review waits on you, none is said to be by hand.</summary>
/// <param name="Fails">The rules that fail in some place.</param>
/// <param name="FailPlaces">How many places fail (the rows that do not comply).</param>
/// <param name="FromYou">The rules in review that wait on something from the architect.</param>
/// <param name="ByHand">The rules in review the architect checks by hand against the code.</param>
/// <param name="NotChecked">The rules Gordium doesn't check yet.</param>
/// <param name="Settled">The rules settled everywhere, by their worst verdict (complies, met as stated, doesn't apply).</param>
public sealed record RuleWork(IReadOnlySet<string> Fails, int FailPlaces, IReadOnlySet<string> FromYou, IReadOnlySet<string> ByHand,
                              IReadOnlySet<string> NotChecked, IReadOnlyList<RuleTally> Settled)
{
    /// <summary>No rule at all (a model made without an answer).</summary>
    public static RuleWork None { get; } = new(new HashSet<string>(), 0, new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), []);

    /// <summary>The lines of a law whose rules didn't run on this check (its "rules" or "waiting" line: no rule of its own,
    /// in review), said apart ("1 law didn't run"), never counted as a rule to check by hand.</summary>
    public IReadOnlySet<string> LawsDown { get; init; } = new HashSet<string>();

    /// <summary>Why each of <see cref="LawsDown"/> didn't run, in a few words, by its line's rule key, as the coverage
    /// line says it (<see cref="CodeBookRun.DownOf"/>: its <c>waiting</c> or <c>down</c> words, "its rules are being
    /// re-validated, run the check again in a few minutes"): a filter's line for its book says it (GOD-213).</summary>
    public IReadOnlyDictionary<string, string> LawsDownWhy { get; init; } = new Dictionary<string, string>();

    /// <summary>The not-checked lines that are whole code books Gordium doesn't check here (the worker's
    /// <c>code_not_checked</c>: "Local zoning: not checked" where Gordium has no zoning rulebook, a book left out in
    /// Setup), by their names in the answer's order: the verdict's line names them (client-model eval of 2026-12-08: it
    /// said "1 not checked yet" and never what). Each is one of <see cref="NotChecked"/>.</summary>
    public IReadOnlyList<string> NotCheckedBooks { get; init; } = [];

    /// <summary>Whether the answer tells the work apart (some result in review sends asks); false for an older checker,
    /// whose rules in review are then said to need review, never "wait on you" with nothing asked.</summary>
    public bool Told { get; init; } = true;

    /// <summary>Each rule to check by hand (<see cref="ByHand"/>) with its places still open (every result of it that is
    /// neither complies, met as stated nor doesn't apply), from every result of the answer: a rule is done by hand only
    /// when every one of these is ticked (<see cref="HandChecks.DoneRules"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ResultRow>> ByHandPlaces { get; init; } =
        new Dictionary<string, IReadOnlyList<ResultRow>>(StringComparer.Ordinal);

    /// <summary>How many rules are still open: they fail, wait on the architect, are to check by hand, aren't checked,
    /// or are a law's that didn't run.</summary>
    public int Open => Fails.Count + Review;

    /// <summary>How many rules are in review or not checked (what the ribbon's amber count says).</summary>
    public int Review => FromYou.Count + ByHand.Count + NotChecked.Count + LawsDown.Count;

    /// <summary>How many rules comply everywhere.</summary>
    public int Complies => Settled.FirstOrDefault(t => t.Verdict == Verdict.Complies)?.Rules ?? 0;

    /// <summary>The rules of the "Needs input" filter (GOD-121): <see cref="FromYou"/> where the answer tells the work apart;
    /// none where it doesn't (an older checker asks nothing to put in the model: review round 1 of GOD-20).</summary>
    public IReadOnlySet<string> NeedsInput => Told ? FromYou : new HashSet<string>();

    /// <summary>The rules of the "Architect review" filter (GOD-121): <see cref="ByHand"/>; every rule in review where the
    /// answer tells nothing apart. With <see cref="NeedsInput"/>, every rule in review once.</summary>
    public IReadOnlySet<string> ForReview => Told ? ByHand : FromYou.Concat(ByHand).ToHashSet(StringComparer.Ordinal);

    /// <summary>The rules that comply everywhere (their worst verdict complies): the Pass filter's (<see cref="PaneTree.FilterRules"/>),
    /// <see cref="Complies"/> of them.</summary>
    public IReadOnlySet<string> Passes { get; init; } = new HashSet<string>();
}

/// <summary>One check set as the picker lists it: its set, whether it is on, and its rules (each counted once, at its
/// worst place: Ben's decision 5 of 2026-12-06).</summary>
public sealed record SetCount(CheckSet Set, bool On, int Fails, int Review, int Results)
{
    /// <summary>"2 rules fail · 29 need review", "29 rules need review", or "41 rules" when nothing in it fails or needs review, or "No results".</summary>
    public string Words => Results == 0 ? "No results"
        : Fails == 0 && Review == 0 ? (Results == 1 ? "1 rule" : $"{Results} rules")
        : string.Join(" · ", new[] { Fails > 0 ? (Fails == 1 ? "1 rule fails" : $"{Fails} rules fail") : null,
                                     // the first count names rules (review round 9: "29 need review" alone under a set's tick)
                                     Review > 0 ? $"{(Fails > 0 ? Review.ToString(System.Globalization.CultureInfo.InvariantCulture) : RuleCounts.RulesWords(Review))} {(Review == 1 ? "needs review" : "need review")}" : null }.OfType<string>());
}

/// <summary>What the check-set choice did to the views (the design's safety rules, each pinned in CheckSetsTests; rule 4's
/// partial-summary stamp is part 3's): which sets are on, how many rules are in sets turned off (always said in the headline), the
/// fails in sets turned off (never hidden: one line with Show), and the next phase to suggest once nothing in this one
/// needs the architect (suggested, never required).</summary>
/// <param name="Catalog">The sets and presets.</param>
/// <param name="Choice">What the architect chose.</param>
/// <param name="Counts">Each set in order, on or off, with its results.</param>
/// <param name="Off">How many results are in sets turned off, the fails among them included.</param>
/// <param name="OffFails">The results that fail in sets turned off, in the answer's order.</param>
/// <param name="Next">The preset after this one, suggested when nothing shown fails or needs something from the
/// architect; else null.</param>
public sealed record CheckSetsShown(CheckSetCatalog Catalog, CheckSetChoice Choice, IReadOnlyList<SetCount> Counts, int Off,
                                    IReadOnlyList<ResultRow> OffFails, PhasePreset? Next)
{
    /// <summary>The code books the check ran, by name (<see cref="CodeBookRun.Of"/>): the code menu's lines.</summary>
    public IReadOnlyList<CodeBookRun> Books { get; init; } = [];

    /// <summary>The code books the architect left out of the check (<see cref="CodeBookRun.LeftOutOf"/>): said not checked.</summary>
    public IReadOnlyList<CodeBookRun> LeftOutBooks { get; init; } = [];

    /// <summary>The code books the fails left out of the view are in (<see cref="CodeBookRun.BookOf"/>), when one book is
    /// shown alone (<see cref="CheckSetChoice.Book"/>): the headline names them by book, never by a topic that is on
    /// (review round 1).</summary>
    public IReadOnlyList<string> OffFailBooks { get; init; } = [];

    /// <summary>A book's name as the check named it ("Zoning" for the place's own).</summary>
    private string BookName(string key) =>
        Books.FirstOrDefault(b => b.Key == key)?.Title ?? (key == "zoning" ? "Zoning" : key);

    /// <summary>The books the fails off are in, by name.</summary>
    private string OffFailBookNames => string.Join("; ", OffFailBooks.Select(BookName).Distinct(StringComparer.Ordinal));

    /// <summary>Whether every set is on: the permit view.</summary>
    public bool IsAll => Choice.IsAll(Catalog);

    /// <summary>The fails in sets turned off, in words: "2 rules fail in sets you've turned off", saying where they are when
    /// all of them are in an earlier phase than the one shown ("Schematic design has 2 that fail: fix them before
    /// Design development?").</summary>
    public string? OffFailsWords
    {
        get
        {
            if (OffFails.Count == 0)
                return null;
            // counted by rule, the places in brackets where they differ (Ben's decision 5 of 2026-12-06)
            var n = Math.Max(OffFailRules, 1);
            if (Choice.Book is not null)
                return $"{RuleCounts.FailWords(n, OffFails.Count)} in {(OffFailBooks.Count > 1 ? "other code books" : "another code book")} ({OffFailBookNames}).";
            var head = RuleCounts.FailWords(n, OffFails.Count) + (OffFailSets.Distinct(StringComparer.Ordinal).Count() > 1 ? " in sets you've turned off" : " in a set you've turned off");
            var shown = Choice.PresetShown(Catalog) is { } p && p != CheckSetCatalog.All ? Catalog.Preset(p) : null;
            var sets = OffFailSets.Select(Catalog.PresetOf).Distinct().ToList();
            if (shown is not null && sets.Count == 1 && sets[0] is { } earlier
                && IndexOf(earlier) < IndexOf(shown))
                return $"{head}: {Choice.NameOf(earlier.Key, Catalog)} has {(n == 1 ? "1 that fails" : $"{n} that fail")}. " +
                       $"Fix {(n == 1 ? "it" : "them")} before {Choice.NameOf(shown.Key, Catalog)}?";
            return head + ".";
        }
    }

    /// <summary>The sets the fails turned off are in.</summary>
    public IReadOnlyList<string> OffFailSets { get; init; } = [];

    /// <summary>How many rules fail in sets turned off (a rule failing in 3 places is one, as the headline counts).</summary>
    public int OffFailRules { get; init; }

    /// <summary>The headline's sentence for the fails from sets turned off, shown all the same, said after the fails of
    /// the sets on (where those fail too; else <see cref="OffFailsLead"/> leads): "Also shown, from sets turned off: 2
    /// rules that fail (Stairs, ramps and doors). A fail always shows."; null when none (or every set is on). Named by their sets, the code menu's own names.</summary>
    public string? AlsoShownWords
    {
        get
        {
            if (IsAll || OffFails.Count == 0)
                return null;
            var rules = Math.Max(OffFailRules, 1);
            if (Choice.Book is not null)
                return $"Also shown, from {(OffFailBooks.Count > 1 ? "other code books" : "another code book")}: {(rules == 1 ? "1 rule that fails" : $"{rules} rules that fail")}" +
                       $"{RuleCounts.PlacesWords(rules, OffFails.Count)} ({OffFailBookNames}). A fail always shows.";
            var names = string.Join("; ", OffFailSets.Select(k => Catalog.Set(k)?.Name ?? k).Distinct(StringComparer.Ordinal));
            return $"Also shown, from sets turned off: {(rules == 1 ? "1 rule that fails" : $"{rules} rules that fail")}{RuleCounts.PlacesWords(rules, OffFails.Count)}" +
                   (names.Length > 0 ? $" ({names})" : "") + ". A fail always shows.";
        }
    }

    /// <summary>The headline's first sentence when results fail in sets turned off and none in the sets on: "From a set
    /// you've turned off, 1 rule fails (Stairs, ramps and doors), listed all the same: fix it first."; null when none
    /// fails off (or every set is on). Named by their sets, never as the chosen sets' own.</summary>
    public string? OffFailsLead
    {
        get
        {
            if (IsAll || OffFails.Count == 0)
                return null;
            var rules = Math.Max(OffFailRules, 1);
            if (Choice.Book is not null)
                return $"From {(OffFailBooks.Count > 1 ? "other code books" : "another code book")}, {RuleCounts.FailWords(rules, OffFails.Count)}" +
                       $" ({OffFailBookNames}), listed all the same: fix {(rules == 1 ? "it" : "them")} first.";
            var names = string.Join("; ", OffFailSets.Select(k => Catalog.Set(k)?.Name ?? k).Distinct(StringComparer.Ordinal));
            var many = OffFailSets.Distinct(StringComparer.Ordinal).Count() > 1;
            return $"From {(many ? "sets" : "a set")} you've turned off, {RuleCounts.FailWords(rules, OffFails.Count)}" +
                   (names.Length > 0 ? $" ({names})" : "") + $", listed all the same: fix {(rules == 1 ? "it" : "them")} first.";
        }
    }

    /// <summary>How many rules are in sets turned off, those that fail there included (each rule once).</summary>
    public int OffRules { get; init; }

    /// <summary>The ids of every result in a set turned off, the fails among them included.</summary>
    public IReadOnlySet<string> OffIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether a result is listed in a view of this choice: in a set turned on, in no set, or failing (a
    /// fail is never left out).</summary>
    public bool Listed(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !OffIds.Contains(row.Id) || row.Verdict == Verdict.DoesNotComply;
    }

    /// <summary>The sets turned off, by name, in the pane's order.</summary>
    public IReadOnlyList<string> OffNames => [.. Counts.Where(c => !c.On).Select(c => c.Set.Name)];

    private int IndexOf(PhasePreset p) => Catalog.Presets.ToList().FindIndex(x => x.Key == p.Key);

    /// <summary>The headline's own sentence for what is off ("410 more rules are in sets you haven't turned on."),
    /// or null when every set is on or nothing is in the sets off (the fails off are said in the headline itself).</summary>
    public string? OffWords
    {
        get
        {
            // counted by rule (Ben's decision 5 of 2026-12-06): the rules off that don't fail (those are said apart)
            var more = OffRules - OffFailRules;
            if (IsAll || more <= 0)
                return null;
            if (Choice.Book is not null)
                return more == 1 ? "1 more rule is in another code book." : $"{more} more rules are in other code books.";
            return more == 1 ? "1 more rule is in a set you haven't turned on." : $"{more} more rules are in sets you haven't turned on.";
        }
    }
}

/// <summary>Names in the code's order: runs of digits compared as numbers ("Chapter 7 · 716" before "Chapter 10 ·
/// 1003", "1009" before "1010"), the rest as ordinal text.</summary>
public sealed class CodeOrder : IComparer<string?>
{
    public static readonly CodeOrder Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                    i++;
                while (j < y.Length && char.IsAsciiDigit(y[j]))
                    j++;
                // as numbers: the shorter run (leading zeros aside) is the smaller; equal lengths, digit by digit
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0)
                    return c;
                continue;
            }
            if (x[i] != y[j])
                return x[i].CompareTo(y[j]);
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}

public static class ResultViews
{
    /// <summary>The node of the rows the checker sends with no place in a document (<c>in_code</c>): the
    /// not-checked-yet gaps, the code choice. Shown last, never dropped.</summary>
    public const string Unplaced = "Other results";

    /// <summary>The chapter a place's own not-checked-yet lines are listed under in its book (By code's tree).</summary>
    public const string NotCheckedYetTitle = "Not checked yet";

    /// <summary>The chapter a state law's own lines of no rule (the interior drawing, which code governs) are listed under
    /// in its book (By code's tree).</summary>
    public const string AboutTitle = "About this check";

    /// <summary>The part of a book holding its real rules the code's contents give no place (never "Not checked yet", never
    /// a catch-all of no book).</summary>
    public const string OtherRulesTitle = "Other rules";

    /// <summary>Both views of a check's answer. Every row of the answer is in both, once per place it is asked about
    /// in "What to fix" (a row waiting on two asks is in both cards, and once in each group's count) and exactly once
    /// in "By code".</summary>
    /// <remarks>Both views of a check's answer for a check-set choice (<see cref="CheckSetChoice"/>): "What to fix" lists
    /// the results in the sets turned on, and every result of no set; By code stays the whole code, every row in its
    /// place. The safety rules (docs/decisions/2026-11-29_check_sets.md): nothing here changes a verdict or what the
    /// checker ran; the questions about the project are asked for the topics on and always for the required and core
    /// facts, the rest folded under "N more for topics that are off", never dropped
    /// (docs/decisions/2026-12-04_check_first_topics.md); a result that fails
    /// in a set turned off is never hidden (counted in the headline as a fail, and listed under one line with Show:
    /// <see cref="CheckSetsShown.OffFails"/>); the headline and the summary line always say how many are off.</remarks>
    public static ResultViewsModel Build(CheckResult result, CheckSetChoice? choice = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        choice ??= CheckSetChoice.All;
        var rows = result.Items.Select(i => (Item: i, Row: ResultRows.Row(i))).ToList();
        var scoped = rows.Where(r => DraftedForOneGroup(r.Item.Raw)).ToList();
        var catalog = CheckSetCatalog.Of(result.Raw);
        var on = catalog is null ? null : choice.On(catalog).ToHashSet(StringComparer.Ordinal);
        // a row is off only when its set is one the catalog knows and the choice turned off: a row of no set, or of a
        // set the add-in doesn't know (a later worker's), is always shown
        // ... and a row of another code book than the one picked in the code menu (choice.Book), whatever its set
        bool IsOff((CheckItem Item, ResultRow Row) r) =>
            on is not null && (choice.Book is { } book && CodeBookRun.BookOf(r.Item.Raw) != book
                               || CheckSetCatalog.SetOf(r.Item.Raw) is { } s && catalog!.Set(s) is not null && !on.Contains(s));
        var off = rows.Where(IsOff).ToList();
        var shown = off.Count == 0 ? rows : rows.Where(r => !IsOff(r)).ToList();
        var offFails = off.Where(r => r.Row.Verdict == Verdict.DoesNotComply).ToList();
        var fix = FixGroups(shown);
        var wholeFix = off.Count > 0 ? FixGroups(rows) : null;
        // what the headline is said of: the results shown and every fail, wherever it is (a fail is never filtered)
        var said = shown.Concat(offFails).ToList();
        var saidIds = said.Select(r => r.Row.Id).ToHashSet(StringComparer.Ordinal);
        FixGroup? offAnswers = null;
        var setOf = rows.ToDictionary(r => r.Row.Id, r => CheckSetCatalog.SetOf(r.Item.Raw), StringComparer.Ordinal);
        var asOrdered = wholeFix is null && catalog is not null && choice.Order.Count > 0;
        if (asOrdered)
        {
            // every topic on, reordered: the questions in the architect's order too (nothing folded)
            fix = [.. fix.Select(g => g.Kind != FixKind.Answer ? g
                       : AnswerGroup(ProjectQuestions.InTopicOrder(g.Cards, choice.Ordered(catalog!), r => setOf.GetValueOrDefault(r.Id)), rows))];
        }
        if (wholeFix is not null)
        {
            // the questions about the project (docs/decisions/2026-12-04_check_first_topics.md): those of the topics on
            // (any of their results listed) and those always asked (the required and core facts, check-sets safety
            // rule 5) are the card's; those of topics off only are folded under it, never dropped (left blank, their
            // results stay in review)
            var asked = new List<FixGroup>();
            foreach (var g in wholeFix.Where(g => g.Kind == FixKind.Answer))
            {
                var (onCards, offCards) = ProjectQuestions.ByTopic(g.Cards, r => saidIds.Contains(r.Id));
                // in the architect's order of the topics (PR 3), where they reordered them: the questions of the first
                // topic first (the always-asked facts before them), else as they are (the most results first)
                if (catalog is not null && choice.Order.Count > 0)
                {
                    onCards = ProjectQuestions.InTopicOrder(onCards, choice.Ordered(catalog), r => setOf.GetValueOrDefault(r.Id));
                    offCards = ProjectQuestions.InTopicOrder(offCards, choice.Ordered(catalog), r => setOf.GetValueOrDefault(r.Id));
                }
                // every question off: the group stays, named for what it holds, so its fold is still reached
                asked.Add(onCards.Count > 0 ? AnswerGroup(onCards, rows)
                          : AnswerGroup(onCards, rows) with { Title = ProjectQuestions.OnlyOffTitle, Sub = ProjectQuestions.OffBlank });
                if (offCards.Count > 0)
                    offAnswers = AnswerGroup(offCards, rows);
            }
            fix = [.. fix.Where(g => g.Kind != FixKind.Answer).Concat(asked).OrderBy(g => g.Kind)];
        }
        // the headline says the results of the sets turned on; a fail from a set turned off is shown all the same, and
        // said in a sentence of its own after, by its set (never counted as a fail of the sets chosen: Ben's
        // coordinator, 2026-12-02, "never attribute a fail to the wrong code")
        var headlineRows = shown.Select(r => (r.Row.Verdict, r.Row.RuleKey)).ToList();
        // counted by rule (Ben's decision 5 of 2026-12-06): the rules whose worst verdict is needs review, each once
        var worst = RuleCounts.ByRule(headlineRows);
        bool InReview(ResultRow r) => r.Verdict == Verdict.NeedsReview && worst.TryGetValue(r.RuleKey, out var w) && w == Verdict.NeedsReview;
        // the rules in review that wait on a question of the questions card (never more than there are)
        var answers = fix.Where(g => g.Kind == FixKind.Answer).ToList();
        // a follow-up held back until its parent is answered still waits on the questions (on its parent): its rows
        // are the group's; only the questions shown are "the question(s) below"
        var onQuestions = answers.SelectMany(g => g.Rows).Where(r => saidIds.Contains(r.Id))
                                 .Where(InReview).Select(r => r.RuleKey).Distinct(StringComparer.Ordinal).Count();
        // the rules in review that need something the architect can do: each counted once, whatever else it asks
        // (counted as the list groups them, so the list reads in the headline's two parts); an answer with no asks
        // at all (an older checker) isn't told apart: every rule in review is said to need something, as before
        var review = said.Where(r => r.Row.Verdict == Verdict.NeedsReview).ToList();
        int? fromYou = review.All(r => Asks(r.Item.Raw).Count == 0) ? null
            : fix.Where(g => NeedsInput(g.Kind)).SelectMany(g => g.Rows).Where(r => saidIds.Contains(r.Id))
                 .Where(InReview).Select(r => r.RuleKey).Distinct(StringComparer.Ordinal).Count();
        CheckSetsShown? sets = null;
        if (catalog is not null)
        {
            var counts = catalog.Sets.Select(s =>
            {
                var mine = rows.Where(r => CheckSetCatalog.SetOf(r.Item.Raw) == s.Key).Select(r => r.Row).ToList();
                // counted by rule, each rule once at its worst place (Ben's decision 5 of 2026-12-06)
                return new SetCount(s, on!.Contains(s.Key), RuleCounts.Rules(mine, Verdict.DoesNotComply),
                                    RuleCounts.Rules(mine, Verdict.NeedsReview), RuleCounts.Rules(mine));
            }).ToList();
            // the next phase, suggested once nothing shown fails or needs something from the architect (never required)
            var at = choice.PresetShown(catalog) is { } p && p != CheckSetCatalog.All
                ? catalog.Presets.ToList().FindIndex(x => x.Key == p) : -1;
            var settled = !said.Any(r => r.Row.Verdict == Verdict.DoesNotComply) && (fromYou ?? review.Count) == 0;
            sets = new CheckSetsShown(catalog, choice, counts, off.Count, [.. offFails.Select(r => r.Row)],
                                      settled && at >= 0 && at + 1 < catalog.Presets.Count ? catalog.Presets[at + 1] : null)
            {
                // a fail of another book may be in no set (review round 1: a null was listed as a set)
                OffFailSets = [.. offFails.Select(r => CheckSetCatalog.SetOf(r.Item.Raw)).OfType<string>().Distinct(StringComparer.Ordinal)],
                OffFailBooks = choice.Book is null ? []
                    : [.. offFails.Select(r => CodeBookRun.BookOf(r.Item.Raw)).Where(b => b != choice.Book).Distinct(StringComparer.Ordinal)],
                OffFailRules = offFails.Select(r => r.Row.RuleKey).Distinct(StringComparer.Ordinal).Count(),
                OffRules = off.Select(r => r.Row.RuleKey).Distinct(StringComparer.Ordinal).Count(),
                OffIds = off.Select(r => r.Row.Id).ToHashSet(StringComparer.Ordinal),
                Books = CodeBookRun.Of(result.Raw),
                LeftOutBooks = CodeBookRun.LeftOutOf(result.Raw),
            };
        }
        var model = new ResultViewsModel(SummaryOf(said.Select(r => r.Row), sets),
                                         Headline(headlineRows, onQuestions, answers.Sum(g => ProjectQuestions.Of(g, null).Count), fromYou),
                                         fix, CodeTree(result, rows, scoped.Select(r => r.Row).ToHashSet()))
        {
            Scope = scoped.Count == 0 ? null : ScopeWords(scoped.Count),
            Scoped = scoped.Select(r => r.Row.Id).ToHashSet(StringComparer.Ordinal),
            HeadlineRows = headlineRows,
            OnQuestions = onQuestions,
            FromYou = fromYou,
            Sets = sets,
            Source = result,
            WholeFix = wholeFix,
            OffAnswers = offAnswers,
            // the rows the check sets list and every fail, wherever it is (a fail is never filtered), each once
            Chapters = ChapterView.Build(result.Raw, said, rows),
            // every rule, whatever the check sets (the calm pane's verdict: never only the topics ticked)
            Work = WorkOf(rows, wholeFix ?? fix),
        };
        return model with { Headline = WithSets(model.Headline, sets, fix.Any(g => g.Kind == FixKind.Answer && g.Cards.Count > 0)) };
    }

    /// <summary>What every rule leaves to do (<see cref="RuleWork"/>), from every row and What to fix's groups of every
    /// row (<paramref name="groups"/>): each rule once at its worst verdict; a rule in review waits on you when one of its
    /// places in review is in a group of work the architect does (<see cref="FromYou(FixKind)"/>), else it is to check by
    /// hand; with no ask on any row in review, every rule in review waits on you (as the headline counts it).</summary>
    internal static RuleWork WorkOf(IReadOnlyList<(CheckItem Item, ResultRow Row)> rows, IReadOnlyList<FixGroup> groups)
    {
        var worst = RuleCounts.ByRule(rows.Select(r => (r.Row.Verdict, r.Row.RuleKey)));
        HashSet<string> Worst(Verdict v) => worst.Where(w => w.Value == v).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
        // a law that didn't run: its own line, said apart (never a rule to check by hand, nor one not checked yet)
        var down = rows.Where(r => r.Row.Verdict is Verdict.NeedsReview or Verdict.NotChecked && CheckFirst.LawDown(r.Item))
                       .Select(r => r.Row.RuleKey).Where(k => worst[k] is Verdict.NeedsReview or Verdict.NotChecked)
                       .ToHashSet(StringComparer.Ordinal);
        var review = Worst(Verdict.NeedsReview);
        review.ExceptWith(down);
        var told = rows.Any(r => r.Row.Verdict == Verdict.NeedsReview && Asks(r.Item.Raw).Count > 0);
        // the rules "Needs input" (GOD-121): a place in review asks something to put in the model; the rest in review are
        // "Architect review" (an open question about the law among them: GOD-20), so the two filters split them exactly
        var fromYou = !told ? review
            : groups.Where(g => NeedsInput(g.Kind)).SelectMany(g => g.Rows)
                    .Where(r => r.Verdict == Verdict.NeedsReview && review.Contains(r.RuleKey))
                    .Select(r => r.RuleKey).ToHashSet(StringComparer.Ordinal);
        var byHand = review.Where(k => !fromYou.Contains(k)).ToHashSet(StringComparer.Ordinal);
        var settled = RuleCounts.Of(rows.Select(r => (r.Row.Verdict, r.Row.RuleKey)))
                                .Where(t => t.Verdict is Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable).ToList();
        var notChecked = Worst(Verdict.NotChecked);
        notChecked.ExceptWith(down);
        // a whole book not checked is said by its name (its line's own words), each once; any other is counted
        var books = rows.Where(r => r.Row.Verdict == Verdict.NotChecked && notChecked.Contains(r.Row.RuleKey) && CodeNotChecked(r.Item.Raw))
                        .GroupBy(r => r.Row.RuleKey, StringComparer.Ordinal).Select(g => g.First().Row.Name).ToList();
        return new RuleWork(Worst(Verdict.DoesNotComply), rows.Count(r => r.Row.Verdict == Verdict.DoesNotComply), fromYou, byHand,
                            notChecked, settled)
        {
            LawsDown = down, Told = told, NotCheckedBooks = books, Passes = Worst(Verdict.Complies),
            LawsDownWhy = rows.Where(r => down.Contains(r.Row.RuleKey) && CheckFirst.LawDown(r.Item))
                              .GroupBy(r => r.Row.RuleKey, StringComparer.Ordinal)
                              .ToDictionary(g => g.Key, g => CodeBookRun.DownWords(g.First().Item), StringComparer.Ordinal),
            ByHandPlaces = rows.Where(r => byHand.Contains(r.Row.RuleKey)
                                           && r.Row.Verdict is not (Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable))
                               .GroupBy(r => r.Row.RuleKey, StringComparer.Ordinal)
                               .ToDictionary(g => g.Key, g => (IReadOnlyList<ResultRow>)[.. g.Select(r => r.Row)], StringComparer.Ordinal),
        };
    }

    /// <summary>Whether a line is a whole code book Gordium doesn't check here (the worker's <c>code_not_checked</c>, a
    /// line of no rule: design_checker/code_books.py).</summary>
    internal static bool CodeNotChecked(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("code_not_checked", out var c) && c.ValueKind == JsonValueKind.True
        && (Str(raw, "rule") is not { Length: > 0 } rule || rule == "—") && Str(raw, "name") is { Length: > 0 };

    /// <summary>A questions group of some of the questions (<see cref="ProjectQuestions.ByTopic"/>): its cards, their
    /// results in the answer's order, and its words as the card counts them (a follow-up held back isn't one yet).</summary>
    private static FixGroup AnswerGroup(IReadOnlyList<FixCard> cards, List<(CheckItem Item, ResultRow Row)> rows)
    {
        var all = rows.Select(r => r.Row).Where(r => cards.Any(c => c.Rows.Contains(r))).ToList();
        var (title, sub) = GroupWords(FixKind.Answer, ProjectQuestions.Arrange(cards, _ => null), all);
        return new FixGroup(FixKind.Answer, title, sub, cards, all);
    }

    /// <summary>The same answer's views for another check-set choice (the picker's chips and toggles), or the model as
    /// it is when it wasn't made from an answer it kept.</summary>
    public static ResultViewsModel Filtered(ResultViewsModel model, CheckSetChoice choice)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Source is { } source ? Build(source, choice) : model;
    }

    /// <summary>The summary line of the results said, and how many are in sets turned off ("· 410 in sets turned
    /// off"): what is off is always counted.</summary>
    private static string SummaryOf(IEnumerable<ResultRow> rows, CheckSetsShown? sets)
    {
        var words = Summary(rows);
        var more = sets is null || sets.IsAll ? 0 : sets.OffRules - sets.OffFailRules;
        // one book shown: the rest are in other code books, not in sets turned off (review round 3)
        return more > 0 ? $"{words} · {more} {(sets!.Choice.Book is null ? "in sets turned off" : "in other code books")}" : words;
    }

    /// <summary>The headline with the phase it is said of first ("Schematic design: …") and what is off after (safety
    /// rule 2: always counted). A fail in a set turned off is said by its set, never as the chosen sets' own: where nothing
    /// fails in the sets on, it is said first ("From a set you've turned off, 1 rule fails (Stairs, ramps and doors), listed
    /// all the same: fix it first.") and the sentence about the sets on never says "nothing fails" ("In the sets on, …");
    /// where the sets on fail too, their fails lead and it follows in a sentence of its own ("Also shown, from sets turned
    /// off: …"). Unchanged when every set is on.</summary>
    public static string WithSets(string headline, CheckSetsShown? sets, bool questions = false)
    {
        if (sets is null || sets.IsAll)
            return headline;
        // with sets turned off, never "complies": only what is shown is settled (safety rule 4, said in the pane too)
        if (headline.StartsWith(AllComply, StringComparison.Ordinal))
            headline = ShownSettled;
        else if (headline == NoResults)
            headline = sets.OffFails.Count > 0 ? NoneOn : questions ? OnlyQuestions : NoneShown;   // a fail is listed: never "nothing is"
        // a fail in a set turned off, where nothing fails in the sets on: said first, by its set, and the sentence about
        // the sets on never says "nothing fails" (UX audit of 2026-12-06: the title read "Does not comply" over "Nothing
        // fails yet"); a fail of the sets on leads as before, the fails off said after it
        if (sets.OffFailsLead is { } lead && !Fails(headline))
        {
            var rest = headline.StartsWith(NothingFailsYet, StringComparison.Ordinal) ? "In the sets on, " + headline[NothingFailsYet.Length..]
                : headline.StartsWith(NothingFailsNorReview, StringComparison.Ordinal) ? "In the sets on, nothing needs review" + headline[NothingFailsNorReview.Length..]
                : headline;
            var first = $"{sets.Choice.Title(sets.Catalog)}: {lead} {rest}";
            return sets.OffWords is { } more ? $"{first} {more}" : first;
        }
        var said = $"{sets.Choice.Title(sets.Catalog)}: {headline}";
        if (sets.OffWords is { } offWords)
            said = $"{said} {offWords}";
        return sets.AlsoShownWords is { } also ? $"{said} {also}" : said;
    }

    // the headline's openings WithSets says otherwise when a fail is in a set turned off
    private const string NothingFailsYet = "Nothing fails yet. ";
    private const string NothingFailsNorReview = "Nothing fails and nothing needs review";

    /// <summary>Whether a headline is one of what fails ("1 rule fails. Fix it first…").</summary>
    private static bool Fails(string headline) =>
        headline.StartsWith("1 rule fails", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(headline, @"^\d+ rules fail");

    /// <summary>Whether a group's work is something the architect does in Revit or for the model: a question, a mark, a
    /// fix in the model, a survey, a measure by hand, or an open question about the law (an answer on it moves the
    /// result). A decision the code leaves to judgment and the code's words to check are a person's own reading.</summary>
    public static bool FromYou(FixKind kind) =>
        kind is FixKind.Answer or FixKind.Mark or FixKind.FixModel or FixKind.Survey or FixKind.Measure or FixKind.OpenQuestion;

    /// <summary>Whether a group's work is something to put in the model before Gordium can check the rule: a question about
    /// the project, a mark, a fix in the model, a survey or a measure (the "Needs input" filter, GOD-20). An open question
    /// about the law, a decision the code leaves to judgment and the code's words to check are the architect's own reading
    /// ("Architect review"). The one test that splits the rules in review between the two filters (GOD-121: a rule is
    /// "Needs input" when any of its places in review asks one of these, else "Architect review"), the pane's buttons, its
    /// tree, its lists, its verdict line, the Summary and Excel (present.py's <c>_NEEDS_INPUT</c>) alike.</summary>
    public static bool NeedsInput(FixKind kind) =>
        kind is FixKind.Answer or FixKind.Mark or FixKind.FixModel or FixKind.Survey or FixKind.Measure;

    /// <summary>The headline as the questions card stands (<paramref name="fields"/>, <paramref name="draft"/>): "the
    /// question below" or "the questions below" counts the questions the card shows now (review round 1: a follow-up
    /// brought in by an answer chosen in the card made two, with the sentence still saying one). The results waiting
    /// on the questions are counted as at the check: a choice saves nothing until Save and check again.</summary>
    public static string HeadlineOf(ResultViewsModel model, IReadOnlyList<SetupField>? fields, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        return WithSets(Headline(model.HeadlineRows, model.OnQuestions,
                                 model.Fix.Where(g => g.Kind == FixKind.Answer).Sum(g => ProjectQuestions.Of(g, fields, draft).Count), model.FromYou),
                        model.Sets, model.Fix.Any(g => g.Kind == FixKind.Answer && g.Cards.Count > 0));
    }

    /// <summary>The headline as a view other than What to fix says it: the questions it points to are in What to fix
    /// ("the questions in What to fix", never "below", where none are); What to fix's own words unchanged.</summary>
    public static string InView(string headline, ResultsViewKind view, bool hasSets = false)
    {
        ArgumentNullException.ThrowIfNull(headline);
        // where the questions are: What to fix's card, or inside each topic where topics replace it (decision 4)
        var where = hasSets ? view == ResultsViewKind.Topics ? "inside each topic" : "inside each topic in Topics" : "in What to fix";
        return view == ResultsViewKind.WhatToFix ? headline
            : headline.Replace("the questions below", $"the questions {where}", StringComparison.Ordinal)
                      .Replace("the question below", $"the question {where}", StringComparison.Ordinal)
                      .Replace("says below what it needs", "says what it needs where it is listed", StringComparison.Ordinal)
                      .Replace("Only the questions about the project are listed:", $"Only the questions about the project, {where}, are listed:", StringComparison.Ordinal);
    }

    // ---- the scope note (change 24) ---------------------------------------------------------------------------

    /// <summary>The checker's words for a rule drafted for one occupancy group only ("this rulebook's rules are drafted
    /// for Group I-4 only", in a result's reason or an ask's why). Since #182 no New York rule says them; the note stays
    /// for a rulebook that does, and shows only then.</summary>
    public const string DraftedFor = "drafted for Group I-4 only";

    /// <summary>Whether the checker says of this row (its reason, or an ask's why) that its rules are drafted for Group
    /// I-4 only: the rows the scope note is said for.</summary>
    public static bool DraftedForOneGroup(JsonElement raw)
    {
        if (Str(raw, "reason")?.Contains(DraftedFor, StringComparison.Ordinal) == true)
            return true;
        return raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("asks", out var asks) && asks.ValueKind == JsonValueKind.Array
               && asks.EnumerateArray().Any(a => Str(a, "why")?.Contains(DraftedFor, StringComparison.Ordinal) == true);
    }

    /// <summary>The scope note in words, for the results that say it: how many, and what to do. Said of those results
    /// only, never of all egress (the Chapter 10 rules cover every group since #181 and #182).</summary>
    public static string ScopeWords(int results) =>
        (results == 1 ? "1 Building Code result is" : $"{results} Building Code results are") +
        " drafted for day care (Group I-4) only so far. For any other group, " + (results == 1 ? "it stays" : "they stay") +
        " Needs review: decide " + (results == 1 ? "it" : "them") + " against the code's words.";

    // ---- the top: one summary line and the headline sentence --------------------------------------------------

    /// <summary>The summary line, counted by rule (Ben's decision 5 of 2026-12-06): "2 rules fail · 600 need review · 41
    /// comply", each rule once at its worst verdict (<see cref="RuleCounts"/>), worst first, zero counts left out; "No
    /// results" for none. Every verdict the add-in knows is counted (an unknown word is already needs review).</summary>
    public static string Summary(IEnumerable<(Verdict Verdict, string Rule)> rows) => RuleCounts.Line(RuleCounts.Of(rows));

    /// <summary>The summary line of result rows, by their rules.</summary>
    public static string Summary(IEnumerable<ResultRow> rows) => RuleCounts.Line(RuleCounts.Of(rows));

    /// <summary>The summary line in the past tense, for results the model changed after (UI polish change 39: "1 rule
    /// failed · 132 needed review"): what the check said then, never what holds now. Counted by rule.</summary>
    public static string SummaryPast(IEnumerable<(Verdict Verdict, string Rule)> rows) => RuleCounts.Line(RuleCounts.Of(rows), past: true);

    /// <summary>The past-tense line of result rows, by their rules.</summary>
    public static string SummaryPast(IEnumerable<ResultRow> rows) => RuleCounts.Line(RuleCounts.Of(rows), past: true);

    /// <summary>The past-tense line of result rows, a whole code book not checked named by its own line, as the verdict
    /// line names it (<see cref="RuleWork.NotCheckedBooks"/>, <see cref="CalmPane.CountLine"/>: "1 rule failed · Zoning:
    /// not checked"), never counted as "1 wasn't checked yet" (live eval of #592, 2026-12-25: Details said that beside the
    /// verdict line's "Zoning: not checked"). The other rules not checked are counted as before.</summary>
    public static string SummaryPast(IEnumerable<ResultRow> rows, IReadOnlyList<string> notCheckedBooks) =>
        SummaryPast((rows ?? throw new ArgumentNullException(nameof(rows))).Select(r => (r.Verdict, r.RuleKey)), notCheckedBooks);

    /// <summary>The same, of (verdict, rule) pairs.</summary>
    public static string SummaryPast(IEnumerable<(Verdict Verdict, string Rule)> rows, IReadOnlyList<string> notCheckedBooks)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(notCheckedBooks);
        if (notCheckedBooks.Count == 0)
            return SummaryPast(rows);
        var tallies = RuleCounts.Of(rows)
            .Select(t => t.Verdict == Verdict.NotChecked ? t with { Rules = t.Rules - notCheckedBooks.Count } : t)
            .Where(t => t.Rules > 0).ToList();
        // the books right after the open counts (fails, review, not checked), before the settled ones, as the verdict line
        // and the up-to-date Details line put them (review round 1)
        var said = tallies.Select((t, i) => RuleCounts.Words(t, first: i == 0, past: true)).ToList();
        var at = tallies.FindLastIndex(t => t.Verdict is Verdict.DoesNotComply or Verdict.NeedsReview or Verdict.NotChecked) + 1;
        said.InsertRange(at, notCheckedBooks);
        return string.Join(" · ", said);
    }

    /// <summary>The headline sentence (change 19): what fails first; else that nothing fails yet and how many rules
    /// wait on the architect; never that the design complies (a check where everything Gordium checked complies still
    /// says Gordium doesn't check everything). <paramref name="onQuestions"/>: how many of the rules in review wait on
    /// a question of the questions card (null: all of them, as the approved words say). Only those are said to wait on
    /// the questions (egress UI audit: "80 results can't be decided until the questions below are answered" with 2
    /// waiting on the one question left, the rest on marks and checks by hand). <paramref name="fromYou"/>: how many of
    /// them need something the architect can do (<see cref="FromYou(FixKind)"/>; null: all of them). The rest are said
    /// apart, so the total is split, never shrunk (Ben, 2026-11-29: "664 need review" read as 664 things to do, when 510
    /// were the code's words to check or a decision it leaves to judgment): "609 rules need review: 99 need something
    /// from you and 510 are for you to confirm against the code. 45 of the 99 wait on the questions below."</summary>
    public static string Headline(IEnumerable<(Verdict Verdict, string Rule)> rows, int? onQuestions = null, int? questions = null,
                                  int? fromYou = null)
    {
        var list = rows.ToList();
        // counted by rule, each rule once at its worst verdict, its places in brackets where they differ (Ben's decision 5
        // of 2026-12-06: "2 rules fail (3 places)"); onQuestions and fromYou are counts of the rules in review
        var tallies = RuleCounts.Of(list);
        RuleTally Of(Verdict v) => tallies.FirstOrDefault(t => t.Verdict == v) ?? new RuleTally(v, 0, 0);
        var f = Of(Verdict.DoesNotComply);
        var r = Of(Verdict.NeedsReview);
        var n = Of(Verdict.NotChecked);
        int fails = f.Rules, review = r.Rules, notChecked = n.Rules;
        if (fails > 0)
            return RuleCounts.FailWords(fails, f.Places) + (fails == 1 ? ". Fix it first" : ". Fix them first")
                   + (review == 0 ? "." : $"; {Rules(r)} also need{(review == 1 ? "s" : "")} review.");
        if (review > 0)
        {
            var asked = Math.Min(onQuestions ?? review, review);
            // the card's own count: "the question below" when it asks one (review round 1)
            var below = questions == 1 ? "the question below" : "the questions below";
            var you = Math.Min(fromYou ?? review, review);
            if (you < review)
            {
                // the total split in two, each rule once: what needs something from the architect, and what is for the
                // architect to confirm against the code (the code's words to check, the decisions it leaves to judgment)
                var check = review - you;
                if (you == 0)
                    return $"Nothing fails yet. {Rules(r)} need{(review == 1 ? "s" : "")} review: " +
                           (review == 1 ? "it is for you to confirm against the code." : "each is for you to confirm against the code.");
                asked = Math.Min(asked, you);
                var waiting = asked == 0 ? ""
                    : you == 1 ? $" It waits on {below}."
                    : asked == you ? $" All {you} wait on {below}."
                    : $" {asked} of the {you} wait{(asked == 1 ? "s" : "")} on {below}.";
                return $"Nothing fails yet. {Rules(r)} need{(review == 1 ? "s" : "")} review: {you} need{(you == 1 ? "s" : "")} something from you and " +
                       $"{check} {(check == 1 ? "is" : "are")} for you to confirm against the code.{waiting}";
            }
            return asked == review ? $"Nothing fails yet. {Rules(r)} can't be decided until {below} {(questions == 1 ? "is" : "are")} answered."
                : asked == 0 ? $"Nothing fails yet. {Rules(r)} need{(review == 1 ? "s" : "")} review: {(review == 1 ? "it" : "each")} says below what it needs."
                : $"Nothing fails yet. {Rules(r)} need{(review == 1 ? "s" : "")} review; {asked} of them wait{(asked == 1 ? "s" : "")} on {below}.";
        }
        if (notChecked > 0)
            return $"Nothing fails and nothing needs review, but {Rules(n)} {(notChecked == 1 ? "is" : "are")} not checked by Gordium yet: review {(notChecked == 1 ? "it" : "them")} against the code's words.";
        return list.Count == 0
            ? NoResults
            : AllComply + " Gordium doesn't check every part of the code: see By code for what it covers.";
    }

    /// <summary>"600 rules (655 places)", "1 rule".</summary>
    private static string Rules(RuleTally t) => RuleCounts.RulesWords(t.Rules) + RuleCounts.PlacesWords(t.Rules, t.Places);

    /// <summary>The headline's words when the check gave no results.</summary>
    public const string NoResults = "Gordium gave no results for this project.";

    /// <summary>The headline's words, with check sets turned off, when nothing is listed: the sets are off, not the
    /// results missing.</summary>
    public const string NoneShown = "Nothing is listed: no check set holding a result is turned on. Choose a phase or turn on a set.";

    /// <summary>The same, when fails from sets turned off are listed (a fail always shows: said after it).</summary>
    public const string NoneOn = "No check set holding a result is turned on: choose a phase or turn on a set.";

    /// <summary>The same, when the questions about the project are still listed (they are always asked).</summary>
    public const string OnlyQuestions = "Only the questions about the project are listed: no check set holding a result is turned on. Choose a phase or turn on a set.";

    /// <summary>The headline's words when every result complies: said only with every check set on.</summary>
    public const string AllComply = "Every result Gordium checked complies.";

    /// <summary>The headline's words, with check sets turned off, when nothing shown fails, needs review or isn't
    /// checked: never "complies", since the sets off weren't looked at here.</summary>
    public const string ShownSettled = "Nothing in the sets turned on fails or needs review. That isn't the whole check: choose All codes before relying on it.";

    // ---- "What to fix" ------------------------------------------------------------------------------------------

    /// <summary>The kind of work an ask is: a fact on Project Information (<c>facts.</c> or <c>building.</c>) is a
    /// question to answer; any other mark is an element to mark; the code's words to check are a checklist; an unknown
    /// kind is a person's to decide (never dropped).</summary>
    public static FixKind KindOf(string? kind, string? field) => kind switch
    {
        "mark" when field is not null && (field.StartsWith("facts.", StringComparison.Ordinal) || field.StartsWith("building.", StringComparison.Ordinal)) => FixKind.Answer,
        "mark" => FixKind.Mark,
        "fix_model" => FixKind.FixModel,
        "survey" => FixKind.Survey,
        "measure" => FixKind.Measure,
        "open_question" => FixKind.OpenQuestion,
        "confirm" => FixKind.Confirm,
        _ => FixKind.Decide,
    };

    private static List<FixGroup> FixGroups(List<(CheckItem Item, ResultRow Row)> rows)
    {
        // each rule's worst verdict over every row here: what is settled is counted only for rules settled everywhere
        // (review round 1: a rule failing at one door was also counted under "Complies or doesn't apply")
        var worst = RuleCounts.ByRule(rows.Select(r => (r.Row.Verdict, r.Row.RuleKey)));
        // card key -> (kind, headline, why, field, elements, rows), in the order first asked
        var cards = new Dictionary<(FixKind, string), (string Headline, string? Why, string? Field, List<string> Elements, List<ResultRow> Rows)>();
        var order = new List<(FixKind, string)>();
        var parents = new Dictionary<(FixKind, string), DependsOn>();
        var topics = new Dictionary<(FixKind, string), string>();
        var owners = new Dictionary<(FixKind, string), BlockerOwner>();
        var mixed = new HashSet<(FixKind, string)>();             // cards whose asks give different whys
        void Add(FixKind kind, string key, string headline, string? why, string? field, IEnumerable<string> elements, ResultRow row,
                 DependsOn? dependsOn = null, string? topic = null, BlockerOwner? owner = null)
        {
            if (!cards.TryGetValue((kind, key), out var c))
            {
                c = (headline, why, field, [], []);
                cards[(kind, key)] = c;
                order.Add((kind, key));
            }
            else if (!string.Equals(c.Why, why, StringComparison.Ordinal))
                mixed.Add((kind, key));
            if (dependsOn is not null)
                parents.TryAdd((kind, key), dependsOn);              // the first ask with the key that names one
            if (topic is not null)
                topics.TryAdd((kind, key), topic);
            // whose fix (GOD-18): Gordium's only where every ask of the key says so, so a fix of the architect's is
            // never said to be Gordium's
            if (owner is { } o)
                owners[(kind, key)] = owners.TryGetValue((kind, key), out var had) && had != o ? BlockerOwner.You : o;
            foreach (var e in elements)
                if (!c.Elements.Contains(e))
                    c.Elements.Add(e);
            if (!c.Rows.Contains(row))
                c.Rows.Add(row);
        }
        foreach (var (item, row) in rows)
        {
            switch (row.Verdict)
            {
                case Verdict.DoesNotComply:
                    Add(FixKind.Fails, "row:" + row.Id, row.Name, row.Reason, null, row.Elements, row);
                    continue;
                case Verdict.NotChecked:
                    Add(FixKind.NotChecked, "not_checked", NotCheckedWords, null, null, [], row);
                    continue;
                case Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable:
                    Add(FixKind.Done, "done", "Complies or doesn't apply", null, null, [], row);
                    continue;
            }
            // needs review: each ask the checker made, or, with none (an older checker), the row itself for a person
            var asks = Asks(item.Raw);
            if (asks.Count == 0)
            {
                Add(FixKind.Decide, "row:" + row.Id, row.Name, row.Reason, null, row.Elements, row);
                continue;
            }
            foreach (var a in asks)
                Add(KindOf(a.Kind, a.Field), a.Key, a.Headline, a.Why, a.Field, a.Elements, row, a.DependsOn, a.Topic, a.Owner);
        }
        return order.GroupBy(k => k.Item1).OrderBy(g => g.Key).Select(g =>
        {
            var list = g.Select(k => (k, c: cards[k]))
                        // a section of the code's words to check holds many rules, each its own why (on its page): the
                        // card's hover gives none rather than one rule's for all (review round 1)
                        .Select(x => new FixCard(x.k.Item2, x.k.Item1, x.c.Headline,
                                                 x.k.Item1 == FixKind.Confirm && mixed.Contains(x.k) ? null : x.c.Why,
                                                 x.c.Field, x.c.Elements, x.c.Rows)
                        {
                            DependsOn = parents.GetValueOrDefault(x.k),
                            Topic = topics.GetValueOrDefault(x.k),
                            Owner = owners.TryGetValue(x.k, out var who) ? who : null,
                        })
                        .OrderByDescending(c => c.Rows.Count).ToList();   // stable: ties keep the answer's order
            // cards of the group headed by the same words: each named by the rule its results are about, or, where two
            // would share that name (one rule on two elements), by its one result's whole name; else the words stay
            list = Named(list);
            // the code's words to check: a checklist in the code's order, each section's card named by its topic
            if (g.Key == FixKind.Confirm)
                list = [.. list.Select(c => c.Topic is { Length: > 0 } t ? c with { Title = t } : c)
                               .OrderBy(c => c.Topic is null).ThenBy(c => c.Title, CodeOrder.Instance)];
            var all = rows.Select(r => r.Row).Where(r => list.Any(c => c.Rows.Contains(r))).ToList();
            // the questions card counts the questions it shows: a follow-up held back until its parent is answered isn't one yet
            var (title, sub) = GroupWords(g.Key, g.Key == FixKind.Answer ? ProjectQuestions.Arrange(list, _ => null) : list, all, worst);
            // what is settled: "See" counts as its title does (review round 2: "See 4 rules" beside "2 rules")
            return new FixGroup(g.Key, title, sub, list, all) { See = g.Key == FixKind.Done ? SettledWords(all, worst) : null };
        }).ToList();
    }

    /// <summary>The cards of one group, those headed by the same words named apart (<see cref="FixCard.Title"/>): by
    /// the rule their results are about; where that still leaves two alike, a one-result card by its result's whole name
    /// ("Level 1 › CORRIDOR L1 (3) · …"); a card that can't be told apart so keeps the checker's words (review round 1).</summary>
    public static List<FixCard> Named(IReadOnlyList<FixCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var repeated = cards.GroupBy(c => c.Headline, StringComparer.Ordinal).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var byRule = cards.Select(c => repeated.Contains(c.Headline) ? RuleOf(c.Rows) : null).ToList();
        var twice = byRule.OfType<string>().GroupBy(t => t, StringComparer.Ordinal).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var titles = cards.Select((c, i) => byRule[i] is not { } t ? null : !twice.Contains(t) ? t : c.Rows.Count == 1 ? c.Rows[0].Name : null).ToList();
        // a whole name shared too (or a card left with its words beside one renamed alike): those keep the checker's words
        var shared = titles.OfType<string>().GroupBy(t => t, StringComparer.Ordinal).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        return [.. cards.Select((c, i) => titles[i] is { } t && !shared.Contains(t) ? c with { Title = t } : c)];
    }

    /// <summary>Each distinct rule name of <paramref name="rows"/>, as their names end after the place (" · ").</summary>
    public static IReadOnlyList<string> RuleNames(IEnumerable<ResultRow> rows) =>
        [.. rows.Select(r => r.Name[(r.Name.LastIndexOf(" \u00B7 ", StringComparison.Ordinal) is var i and >= 0 ? i + 3 : 0)..].Trim())
                .Distinct(StringComparer.Ordinal)];

    /// <summary>The rule a card's results are about, as their names end ("Egress · Corridor width kept clear (BCNYS
    /// 1020.4)" → "Corridor width kept clear (BCNYS 1020.4)"), when they are all about one; else null.</summary>
    public static string? RuleOf(IReadOnlyList<ResultRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var rules = RuleNames(rows);
        return rules.Count == 1 && rules[0].Length > 0 ? rules[0] : null;
    }

    /// <summary>A group's title and its one sub line (strings.md, "What to fix": action groups).</summary>
    public static (string Title, string? Sub) GroupWords(FixKind kind, IReadOnlyList<FixCard> cards, IReadOnlyList<ResultRow> rows,
                                                        IReadOnlyDictionary<string, Verdict>? worst = null)
    {
        var n = cards.Count;
        // counted by rule, places in brackets where they differ (Ben's decision 5 of 2026-12-06)
        var ruleCount = RuleCounts.Rules(rows);
        var counted = RuleCounts.RulesWords(ruleCount) + RuleCounts.PlacesWords(ruleCount, rows.Count);
        // what is settled: only the rules settled everywhere (each rule's worst over the whole answer, <paramref
        // name="worst"/>), never a rule that fails or needs review somewhere else; that rule's settled places are said
        // apart (review round 1)
        if (kind == FixKind.Done && worst is not null)
            counted = SettledWords(rows, worst);
        string S(int k, string one, string many) => k == 1 ? one : many;
        return kind switch
        {
            FixKind.Fails => ($"Fails · {counted}", "What must change in the design."),
            FixKind.Answer => ($"Answer {n} {S(n, "question", "questions")} about the project", "Set on Project Information."),
            FixKind.Mark => ($"Mark {n} {S(n, "kind", "kinds")} of element", "Gordium can't tell these from the model until they are marked."),
            FixKind.FixModel => ($"Fix {n} {S(n, "thing", "things")} in the model", "As drawn, these can't be measured."),
            FixKind.Survey => ("Get a survey", "The property line is traced from the tax map (±2 ft)."),
            FixKind.Measure => ($"Measure {n} {S(n, "thing", "things")} by hand", "Gordium doesn't read or measure these yet."),
            FixKind.Decide => ($"{n} {S(n, "decision", "decisions")} the code leaves to you", "The code leaves these to judgment, yours or the building official's. Gordium shows the words; you decide."),
            FixKind.OpenQuestion => ($"{n} open {S(n, "question", "questions")} about the law", "The law reads more than one way here, so these can't pass yet."),
            FixKind.Confirm => ($"Check the design against {n} code {S(n, "section", "sections")}", "What Gordium doesn't decide (labels, ratings, how things are installed…): read the code's words and check the design meets them."),
            FixKind.NotChecked => (NotCheckedWords, $"{(ruleCount == 1 ? "1 rule" : $"{ruleCount} rules")}{RuleCounts.PlacesWords(ruleCount, rows.Count)} Gordium doesn't check yet. Review these against the code's words."),
            // met as stated among them: named, and what it means said once (never read as Gordium's "complies")
            _ when cards.Any(c => c.Rows.Any(r => r.Verdict == Verdict.MetAsStated)) =>
                ($"Complies, met (as you stated) or doesn't apply · {counted}", PaneWords.MetAsStatedMeans),
            _ => ($"Complies or doesn't apply · {counted}", null),
        };
    }

    /// <summary>Settled places counted by rule: "2 rules (3 places)" for the rules whose worst verdict anywhere is settled,
    /// then "and 2 places of rules listed above" for the settled places of rules that fail or need review elsewhere (never
    /// called rules that comply).</summary>
    public static string SettledWords(IReadOnlyList<ResultRow> rows, IReadOnlyDictionary<string, Verdict> worst)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(worst);
        static bool Settled(Verdict v) => v is Verdict.Complies or Verdict.MetAsStated or Verdict.NotApplicable;
        var mine = rows.Where(r => !worst.TryGetValue(r.RuleKey, out var w) || Settled(w)).ToList();
        var others = rows.Count - mine.Count;
        var n = RuleCounts.Rules(mine);
        var otherWords = $"{(others == 1 ? "1 place" : $"{others} places")} of rules listed above";
        // only places of other rules: said as places, never "no rule" (review round 3; the topic fold says it alike)
        if (n == 0)
            return otherWords;
        var words = RuleCounts.RulesWords(n) + RuleCounts.PlacesWords(n, mine.Count);
        return others == 0 ? words : $"{words}, and {otherWords}";
    }

    /// <summary>The cards of What to fix that list row <paramref name="rowId"/>, in their groups' order: the checker's
    /// asks for it (a row in no card of asks, such as what fails, gives the group's own row card). The questions are
    /// the ones the questions card shows (<see cref="ProjectQuestions.Of"/>, from <paramref name="fields"/> and
    /// <paramref name="draft"/>): a follow-up held back or moot is not offered, its row on the question shown above it.</summary>
    public static IReadOnlyList<FixCard> CardsOf(ResultViewsModel model, string rowId, IReadOnlyList<SetupField>? fields = null,
                                                 SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        // every result's own asks, wherever the check sets list it (a result opened from By code or a search too)
        return [.. (model.WholeFix ?? model.Fix).SelectMany(g => g.Kind == FixKind.Answer ? ProjectQuestions.Of(g, fields, draft).Select(q => q.Card) : g.Cards)
                            .Where(c => c.Rows.Any(r => r.Id == rowId))];
    }

    /// <summary>The questions a result asks, each with its field, in the questions card's order (follow-ups held back or
    /// hidden as the card holds them: <see cref="ProjectQuestions.Of"/>), each once: what its detail page answers in
    /// place (design pass section 12).</summary>
    public static IReadOnlyList<ProjectQuestion> QuestionsOf(ResultViewsModel model, string rowId, IReadOnlyList<SetupField>? fields = null,
                                                             SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. (model.WholeFix ?? model.Fix).Where(g => g.Kind == FixKind.Answer).SelectMany(g => ProjectQuestions.Of(g, fields, draft))
                    .Where(q => q.Card.Rows.Any(r => r.Id == rowId)).DistinctBy(q => q.Card.Key)];
    }

    /// <summary>The fields the pane foot's one Save counts and writes (GOD-29, review round 1): those of the questions
    /// the results ask now (<see cref="ProjectQuestions.Of"/> over each "Answer" group, and a topic's turned off:
    /// <see cref="ProjectQuestions.Folded"/>), each once. A follow-up held back or made moot by its parent's answer is
    /// not asked, so an answer chosen for it before is neither counted nor written (as the questions card's Save did:
    /// AnswerFootEntry.Saving).</summary>
    public static IReadOnlyList<SetupField> AskedFields(ResultViewsModel model, IReadOnlyList<SetupField> fields, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(draft);
        var groups = (model.WholeFix ?? model.Fix).Where(g => g.Kind == FixKind.Answer).ToList();
        var asked = groups.SelectMany(g => ProjectQuestions.Of(g, fields, draft));
        if (model.OffAnswers is { } off)
            asked = asked.Concat(ProjectQuestions.Folded(groups.FirstOrDefault(), off, fields, draft));
        return [.. asked.Select(q => q.Field).OfType<SetupField>().DistinctBy(f => f.Mark.Guid)];
    }

    /// <summary>One ask as the checker sent it (<c>asks[]</c>): its kind, key, headline, why, field and elements, and
    /// on a follow-up question the question it hangs on (<c>depends_on</c>), else null.</summary>
    public sealed record Ask(string Kind, string Key, string Headline, string? Why, string? Field, IReadOnlyList<string> Elements,
                             DependsOn? DependsOn = null, string? Topic = null, BlockerOwner? Owner = null);

    /// <summary>A row's asks; an ask without a key or a headline is not one the pane can show, so it is left out here
    /// and the row, if that leaves it none, is shown for a person to decide (never dropped).</summary>
    public static IReadOnlyList<Ask> Asks(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("asks", out var asks) || asks.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<Ask>();
        foreach (var a in asks.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object || Str(a, "key") is not { Length: > 0 } key || Str(a, "headline") is not { Length: > 0 } headline)
                continue;
            var elements = a.TryGetProperty("elements", out var es) && es.ValueKind == JsonValueKind.Array
                ? CauseCards.Uids(es.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!))
                : [];
            list.Add(new Ask(Str(a, "kind") ?? "decide", key, headline, Str(a, "why"), Str(a, "field"), elements, DependsOnOf(a),
                             Str(a, "topic") is { Length: > 0 } topic ? topic : null, Blockers.OwnerOf(Str(a, "owner"))));
        }
        return list;
    }

    /// <summary>An ask's <c>depends_on</c> ({field, moot_if?}), its moot answers in the form's words (true "Yes", false
    /// "No", a word or a number as written); null when it has none or names no field (then it is asked as any other).</summary>
    public static DependsOn? DependsOnOf(JsonElement ask)
    {
        if (ask.ValueKind != JsonValueKind.Object || !ask.TryGetProperty("depends_on", out var d) || Str(d, "field") is not { Length: > 0 } field)
            return null;
        var moot = new List<string>();
        if (d.TryGetProperty("moot_if", out var m) && m.ValueKind == JsonValueKind.Array)
            foreach (var v in m.EnumerateArray())
                switch (v.ValueKind)
                {
                    case JsonValueKind.True: moot.Add("Yes"); break;
                    case JsonValueKind.False: moot.Add("No"); break;
                    case JsonValueKind.String: moot.Add(v.GetString()!); break;
                    case JsonValueKind.Number: moot.Add(v.GetRawText()); break;
                }
        return new DependsOn(field, moot);
    }

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ---- "By code" ----------------------------------------------------------------------------------------------

    /// <summary>Where a row's rule is (<c>in_code</c>), or null.</summary>
    public sealed record InCode(string Document, string? Chapter, string? ChapterTitle, string? Section, string? SectionTitle,
                                string? Piece, string? PieceTitle);

    public static InCode? InCodeOf(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("in_code", out var c) && c.ValueKind == JsonValueKind.Object
        && Str(c, "document") is { Length: > 0 } doc
            ? new InCode(doc, Str(c, "chapter"), Str(c, "chapter_title"), Str(c, "section"), Str(c, "section_title"),
                         Str(c, "piece"), Str(c, "piece_title"))
            : null;

    /// <summary>A section as the contents list it: its coverage, whether all of it was brought in, and its pieces
    /// Gordium has no rules for yet (<c>not_checked_yet</c>, <c>not_brought_in</c>).</summary>
    internal sealed record ContentsSection(string Number, string Title, string Coverage, bool Whole, List<(string Id, string Title)> Unchecked);

    internal sealed record ContentsChapter(string Number, string Kind, string Title, List<ContentsSection> Sections);

    internal sealed record Contents(string Document, List<ContentsChapter> Chapters)
    {
        /// <summary>The book's key (<c>view.contents[].key</c>: the law's key, "zoning" for the place's), or null.</summary>
        public string? Key { get; init; }
    }

    private static readonly HashSet<string> UncheckedCoverage = new(StringComparer.Ordinal) { "not_checked_yet", "not_brought_in" };

    internal static List<Contents> ContentsOf(JsonElement result)
    {
        var list = new List<Contents>();
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("contents", out var docs) || docs.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var d in docs.EnumerateArray())
        {
            if (d.ValueKind != JsonValueKind.Object || Str(d, "document") is not { Length: > 0 } name)
                continue;
            var chapters = new List<ContentsChapter>();
            if (d.TryGetProperty("chapters", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var c in cs.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
                {
                    var sections = new List<ContentsSection>();
                    if (c.TryGetProperty("sections", out var ss) && ss.ValueKind == JsonValueKind.Array)
                        foreach (var s in ss.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
                        {
                            // a piece not yet checked, or a section only partly brought in, keeps its section from
                            // green (change 34); "whole" missing is read as partly brought in, never as all of it
                            var notYet = new List<(string, string)>();
                            if (s.TryGetProperty("pieces", out var ps) && ps.ValueKind == JsonValueKind.Array)
                                foreach (var piece in ps.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object))
                                    if (UncheckedCoverage.Contains(Str(piece, "coverage") ?? "not_brought_in"))
                                        notYet.Add((Str(piece, "id") ?? "", Str(piece, "title") ?? ""));
                            var whole = s.TryGetProperty("whole", out var w) && w.ValueKind == JsonValueKind.True;
                            sections.Add(new ContentsSection(Str(s, "number") ?? "", Str(s, "title") ?? "",
                                                             Str(s, "coverage") ?? "not_brought_in", whole, notYet));
                        }
                    chapters.Add(new ContentsChapter(Str(c, "number") ?? "", Str(c, "kind") ?? "chapter", Str(c, "title") ?? "", sections));
                }
            list.Add(new Contents(name, chapters) { Key = Str(d, "key") });
        }
        return list;
    }

    /// <summary>The key the check gives the place's own zoning book in <c>view.code_books</c>.</summary>
    internal const string ZoningBookKey = "zoning";

    /// <summary>The book the place's own lines are listed in where the check names no zoning book for it (a place Gordium
    /// has no zoning rulebook for, such as Buffalo: "Local zoning: not checked").</summary>
    public const string LocalZoningTitle = "Local zoning";

    /// <summary>That book's title while zoning is off (GOD-109, <see cref="ZoningSwitch"/>): its one line "Zoning: not
    /// checked" listed under "Zoning".</summary>
    public const string ZoningOffTitle = "Zoning";

    /// <summary>Every code book the answer names (<c>view.code_books</c>: key and title, chosen or not, run or not), in
    /// its order; empty from an older worker or where a line can't be read.</summary>
    internal static List<(string Key, string Title)> BookTitles(JsonElement result)
    {
        var list = new List<(string Key, string Title)>();
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view) || view.ValueKind != JsonValueKind.Object
            || !view.TryGetProperty("code_books", out var books) || books.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var b in books.EnumerateArray())
            if (Str(b, "key") is { Length: > 0 } key && Str(b, "title") is { Length: > 0 } title)
                list.Add((key, title));
        return list;
    }

    /// <summary>The governing code's title and why (<c>which_code</c>), or nulls.</summary>
    internal static (string? Title, string? Why) WhichCodeOf(JsonElement result) =>
        result.ValueKind == JsonValueKind.Object && result.TryGetProperty("which_code", out var w) && w.ValueKind == JsonValueKind.Object
            ? (Str(w, "title"), Str(w, "why"))
            : (null, null);

    private static List<CodeNode> CodeTree(CheckResult result, List<(CheckItem Item, ResultRow Row)> rows, HashSet<ResultRow> scoped)
    {
        var placed = rows.Select(r => (r.Row, In: InCodeOf(r.Item.Raw), Rule: Str(r.Item.Raw, "rule") ?? r.Row.Id,
                                       RuleName: Str(r.Item.Raw, "rule_name") ?? r.Row.Name)).ToList();
        // a row the contents don't place is in the book its law's other results are in (GOD-7: the results by code
        // book, each book one line of the calm list, never a catch-all called "Other results"): a state law's by its
        // law_key; the place's own (no law_key: its zoning rules, and its check's own lines, such as the objects on the
        // lot not included or lot facts that disagree; live eval 2026-12-08) in the place's zoning book. A place's own
        // line of what it doesn't check yet goes under "Not checked yet"; a real rule that lost its place under "Other
        // rules" (never "Not checked yet": review round 2); any other line of no rule under "About this check". Other
        // results only where no book of its law is listed at all.
        var homes = rows.Select(r => Str(r.Item.Raw, "law_key") is { Length: > 0 } law ? "law:" + law
            : CheckSetCatalog.SetOf(r.Item.Raw) is { } s && !CheckFirst.PlaceSets.Contains(s) ? null : "place").ToList();
        // the place's book is the one its zoning rules are in (a row of the place's own topic), never one a row of no
        // topic happens to sit in
        var votes = rows.Select((r, i) => homes[i] == "place" && !(CheckSetCatalog.SetOf(r.Item.Raw) is { } s && CheckFirst.PlaceSets.Contains(s))
                                          ? null : homes[i]).ToList();
        var bookOf = placed.Select((p, i) => (p.In, Home: votes[i])).Where(x => x.In is not null && x.Home is not null)
            .GroupBy(x => x.Home!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.In!.Document, StringComparer.Ordinal).OrderByDescending(d => d.Count()).First().Key,
                          StringComparer.Ordinal);
        for (var i = 0; i < placed.Count; i++)
        {
            if (placed[i].In is not null || homes[i] is not { } home || !bookOf.TryGetValue(home, out var book))
                continue;
            var real = Str(rows[i].Item.Raw, "rule") is { Length: > 0 } rule && rule != "—";
            var moved = placed[i];
            moved.In = new InCode(book, null, real ? OtherRulesTitle
                                  : home == "place" && rows[i].Row.Verdict == Verdict.NotChecked ? NotCheckedYetTitle : AboutTitle,
                                  null, null, null, null);
            placed[i] = moved;
        }
        // a book the contents don't list (the 2025 Existing Building Code, whose contents Gordium hasn't read yet; the
        // local zoning of a place Gordium has no zoning rulebook for): its rows are in a book of their own, named as the
        // check names it (view.code_books), never in "Other results" (client-model eval of 2026-12-08: the Existing
        // Building Code's 118 rules and "Local zoning: not checked" stood there, the book never named)
        var titles = BookTitles(result.Raw);
        var contents = ContentsOf(result.Raw);
        var named = new Dictionary<string, string>(StringComparer.Ordinal);       // row id -> the book's title
        for (var i = 0; i < placed.Count; i++)
        {
            if (placed[i].In is not null || homes[i] is not { } home || bookOf.ContainsKey(home))
                continue;
            var key = home == "place" ? ZoningBookKey : home["law:".Length..];
            // the book's contents, by its key (Ithaca's zoning is "City of Ithaca Code, Chapter 325 Zoning" in code_books,
            // its contents "... (full text)"), else by its title
            var listed = contents.FirstOrDefault(d => d.Key == key)?.Document;
            if ((listed ?? titles.Where(t => t.Key == key).Select(t => (string?)t.Title).FirstOrDefault()
                 ?? (home == "place" ? ZoningSwitch.On ? LocalZoningTitle : ZoningOffTitle : null)) is not { } title)
                continue;
            if (listed is not null || contents.Any(d => d.Document == title))
            {
                // the book's contents are listed though none of its rows is placed in them: in the book, as above
                var real = Str(rows[i].Item.Raw, "rule") is { Length: > 0 } rule && rule != "—";
                var moved = placed[i];
                moved.In = new InCode(title, null, real ? OtherRulesTitle
                                      : home == "place" && rows[i].Row.Verdict == Verdict.NotChecked ? NotCheckedYetTitle : AboutTitle,
                                      null, null, null, null);
                placed[i] = moved;
            }
            else
                named[rows[i].Row.Id] = title;
        }
        var (governs, why) = WhichCodeOf(result.Raw);
        var used = new HashSet<ResultRow>();
        var docs = new List<CodeNode>();
        foreach (var doc in contents)
        {
            var mine = placed.Where(p => p.In?.Document == doc.Document).ToList();
            var isGoverning = governs is not null && doc.Document.StartsWith(governs, StringComparison.Ordinal);
            if (mine.Count == 0 && !isGoverning)
                continue;   // a book that governs nothing here and holds no row (the Residential Code of an apartment)
            var chapters = new List<CodeNode>();
            foreach (var chapter in doc.Chapters)
            {
                var (cn, ct, sections) = (chapter.Number, chapter.Title, chapter.Sections);
                var inChapter = mine.Where(p => p.In!.Chapter == cn).ToList();
                var secNodes = new List<CodeNode>();
                foreach (var sec in sections)
                {
                    var inSection = inChapter.Where(p => p.In!.Section == sec.Number).ToList();
                    secNodes.Add(inSection.Count == 0
                        ? Empty(CodeLevel.Section, sec.Number, sec.Title, NothingIn(sec)) with { Kind = "section" }
                        : Node(CodeLevel.Section, sec.Number, sec.Title, null, Fold([.. Rules(inSection), .. Unchecked(sec)]), []) with { Kind = "section" });
                }
                // a row whose section the contents don't list stays in its chapter, under its own section
                foreach (var g in inChapter.Where(p => sections.All(s => s.Number != p.In!.Section)).GroupBy(p => p.In!.Section ?? ""))
                    secNodes.Add(Node(CodeLevel.Section, g.Key.Length == 0 ? null : g.Key, g.First().In!.SectionTitle ?? "Other rules", null, Rules(g.ToList()), []) with { Kind = "section" });
                chapters.Add((inChapter.Count == 0
                    ? Empty(CodeLevel.Chapter, cn, ct, sections.Count > 0 && sections.All(NothingIn))
                    : Node(CodeLevel.Chapter, cn, ct, null, Fold(secNodes), [])) with { Kind = chapter.Kind });
                used.UnionWith(inChapter.Select(p => p.Row));
            }
            // a row whose chapter the contents don't list: its own chapter, never dropped; grouped by number and title,
            // so the rows moved into a book under different titles (Other rules, Not checked yet, About this check: all of
            // no number) are each under their own, never under the first one's (the final pass's review round)
            foreach (var g in mine.Where(p => doc.Chapters.All(c => c.Number != p.In!.Chapter))
                                  .GroupBy(p => (Number: p.In!.Chapter ?? "", Title: p.In!.ChapterTitle ?? "Other rules")))
            {
                chapters.Add(Node(CodeLevel.Chapter, g.Key.Number.Length == 0 ? null : g.Key.Number, g.Key.Title, null, Rules(g.ToList()), []));
                used.UnionWith(g.Select(p => p.Row));
            }
            var note = isGoverning && why is not null ? $"Governs this building: {why}" : null;
            var scopedHere = mine.Count(p => scoped.Contains(p.Row));
            docs.Add(Node(CodeLevel.Document, null, doc.Document, note, Fold(chapters), []) with
            {
                NoteTooltip = note is null ? null : Gordium.Revit.Reading.WhichCode.Read(result.Raw)?.Tooltip,
                Scope = scopedHere == 0 ? null : ScopeWords(scopedHere),
            });
        }
        // the books the contents don't list, in the check's order of its books (the local zoning of a place with no
        // zoning rulebook last): every row of the book right under it (it has no chapters to put them in)
        foreach (var g in placed.Where(p => !used.Contains(p.Row) && named.ContainsKey(p.Row.Id))
                                .GroupBy(p => named[p.Row.Id], StringComparer.Ordinal)
                                .OrderBy(g => titles.FindIndex(t => t.Title == g.Key) is var k and >= 0 ? k : titles.Count))
        {
            var isGoverning = governs is not null && g.Key.StartsWith(governs, StringComparison.Ordinal);
            var note = isGoverning && why is not null ? $"Governs this building: {why}" : null;
            var scopedHere = g.Count(p => scoped.Contains(p.Row));
            docs.Add(Node(CodeLevel.Document, null, g.Key, note, Rules(g.ToList()), []) with
            {
                NoteTooltip = note is null ? null : Gordium.Revit.Reading.WhichCode.Read(result.Raw)?.Tooltip,
                Scope = scopedHere == 0 ? null : ScopeWords(scopedHere),
            });
            used.UnionWith(g.Select(p => p.Row));
        }
        // a row the contents can't place (no in_code, or a document they don't list) and of no book the check names: its
        // own document node, last
        var left = placed.Where(p => !used.Contains(p.Row)).ToList();
        foreach (var g in left.GroupBy(p => p.In?.Document ?? ""))
            docs.Add(Node(CodeLevel.Document, null, g.Key.Length == 0 ? Unplaced : g.Key, null,
                          g.Key.Length == 0 ? Rules(g.ToList()) : Chapters(g.ToList()), []));
        // a whole book Gordium doesn't check here (the local zoning of a place with no zoning rulebook, a book left out in
        // Setup): its line says why, as the check says it ("Gordium has no zoning rulebook for this address's town or
        // city. Check the local zoning code by hand"), never "1 rule not checked yet", as the verdict names it (review
        // round 1); the workbook's copy is present.book_line, and the workbook's zoning section says the same reason
        var whole = rows.Where(r => CodeNotChecked(r.Item.Raw)).ToDictionary(r => r.Row, r => Str(r.Item.Raw, "reason"));
        return [.. docs.Select(d => Under(d).ToList() is { Count: > 0 } all && all.All(whole.ContainsKey)
            ? d with { Line = all.Select(r => whole[r]).Distinct().ToList() is [{ Length: > 0 } why] ? why : BookNotCheckedLine }
            : d)];
    }

    /// <summary>The line of a whole code book not checked here when its lines give no one reason.</summary>
    public const string BookNotCheckedLine = "Not checked";

    private static IEnumerable<ResultRow> Under(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(Under));

    private static List<CodeNode> Chapters(List<(ResultRow Row, InCode? In, string Rule, string RuleName)> rows) =>
        rows.GroupBy(p => (Number: p.In?.Chapter ?? "", Title: p.In?.ChapterTitle ?? "Other rules"))
            .Select(g => Node(CodeLevel.Chapter, g.Key.Number.Length == 0 ? null : g.Key.Number, g.Key.Title, null, Rules(g.ToList()), [])).ToList();

    /// <summary>A section's rules, each with its rows (a rule's parts: "8 spaces"), in the answer's order.</summary>
    private static List<CodeNode> Rules(List<(ResultRow Row, InCode? In, string Rule, string RuleName)> rows) =>
        rows.GroupBy(p => p.Rule).Select(g =>
        {
            var piece = g.First().In?.Piece;
            return Node(CodeLevel.Rule, piece, g.First().RuleName, null, [], g.Select(p => p.Row).ToList());
        }).ToList();

    /// <summary>Whether a section holds nothing to check: the contents say so (definitions, references), all of it
    /// was brought in, and no piece of it is waiting for rules (review round 2: a definitions section only partly
    /// brought in is not checked yet, never "nothing to check").</summary>
    internal static bool NothingIn(ContentsSection sec) =>
        sec.Coverage == "not_for_checking" && sec.Whole && sec.Unchecked.Count == 0;

    /// <summary>A chapter or section with no row: greyed; "nothing to check" only where nothing in it is to check
    /// (<see cref="NothingIn"/>, for a chapter: every section); anything else is not checked yet by Gordium, which a
    /// parent counts against green.</summary>
    private static CodeNode Empty(CodeLevel level, string? number, string title, bool nothing)
    {
        return new CodeNode(level, number, title, null, nothing ? CodeState.NothingToCheck : CodeState.NotCheckedYet,
                            nothing ? "Nothing to check here" : NotCheckedWords, true, [], []);
    }

    /// <summary>The pieces of a section that has rows which Gordium has no rules for yet, and the rest of a section
    /// only partly brought in: greyed "not checked yet" parts beside its rules, so the section is never green
    /// (change 34) while part of it isn't checked. The rest is named plainly, "The rest of 1006", its line saying it
    /// isn't checked yet (never "brought in", Gordium's own word); a section brought in part by part to its end is
    /// whole (the checker's contents), so it has no such part.</summary>
    private static List<CodeNode> Unchecked(ContentsSection sec)
    {
        var parts = sec.Unchecked.Select(p => new CodeNode(CodeLevel.Rule, p.Id.Length == 0 ? null : p.Id, p.Title, null,
                                                           CodeState.NotCheckedYet, NotCheckedWords, true, [], [])).ToList();
        if (!sec.Whole)
            parts.Add(new CodeNode(CodeLevel.Rule, null, RestOf(sec.Number), null, CodeState.NotCheckedYet, NotCheckedWords, true, [], []));
        return parts;
    }

    /// <summary>The one phrase for what Gordium has no rules for yet, everywhere in the pane (2026-12-02: two wordings
    /// were in use), as the chapters' line says it (<see cref="ChapterView.NotCheckedLead"/>).</summary>
    internal const string NotCheckedWords = "Not checked by Gordium yet";

    /// <summary>The part of a section only partly brought in that isn't: "The rest of 1006" (its line says not checked yet).</summary>
    internal static string RestOf(string section) => $"The rest of {section}";

    private static string Plural(string kind, int n) => n == 1 ? kind : kind switch
    {
        "appendix" => "appendices",
        _ => kind + "s",
    };

    /// <summary>Each run of two or more greyed nodes folded, where it is, into one node holding them ("Articles
    /// III–IV", "26 sections"; never hidden: it opens to the list); a single greyed node stays as it is.</summary>
    private static List<CodeNode> Fold(List<CodeNode> nodes)
    {
        var shown = new List<CodeNode>();
        for (var i = 0; i < nodes.Count;)
        {
            // a run: greyed nodes of one kind side by side (chapters, then appendices, are two runs)
            var j = i;
            while (j < nodes.Count && nodes[j].Greyed && (j == i || nodes[j].Kind == nodes[i].Kind))
                j++;
            if (j - i < 2)
            {
                shown.Add(nodes[i]);
                i = Math.Max(j, i + 1);
                continue;
            }
            var run = nodes.GetRange(i, j - i);
            var kind = run[0].Kind;
            var state = run.Any(n => n.State == CodeState.NotCheckedYet) ? CodeState.NotCheckedYet : CodeState.NothingToCheck;
            var words = Plural(kind, run.Count);
            // a range only for the document's own numbered parts listed side by side ("Articles III–IV"); a
            // section's pieces not checked yet aren't side by side with each other in the section: counted instead
            var title = kind != "part" && run[0].Number is { Length: > 0 } first && run[^1].Number is { Length: > 0 } last
                ? $"{char.ToUpperInvariant(words[0])}{words[1..]} {first}–{last}"
                : $"{run.Count} {(i == 0 ? "" : "other ")}{words}";
            shown.Add(new CodeNode(CodeLevel.Others, null, title, null, state,
                                   state == CodeState.NotCheckedYet ? NotCheckedWords : "Nothing to check here", true, run, []) { Kind = kind });
            i = j;
        }
        return shown;
    }

    private static CodeNode Node(CodeLevel level, string? number, string title, string? note, List<CodeNode> children, List<ResultRow> rows)
    {
        var all = AllRows(children).Concat(rows).ToList();
        var state = StateOf(all.Select(r => r.Verdict).ToList(), GreyedInside(children).Any(c => c.State == CodeState.NotCheckedYet));
        return new CodeNode(level, number, title, note, state, Line(all, children), false, children, rows);
    }

    private static IEnumerable<ResultRow> AllRows(IEnumerable<CodeNode> nodes) =>
        nodes.SelectMany(n => n.Rows.Concat(AllRows(n.Children)));

    /// <summary>The worst state inside (change 34): complies only when every row complies (or doesn't apply, with at
    /// least one that complies) and nothing inside is not checked yet.</summary>
    public static CodeState StateOf(IReadOnlyCollection<Verdict> verdicts, bool anythingUnchecked)
    {
        if (verdicts.Contains(Verdict.DoesNotComply))
            return CodeState.Fails;
        if (verdicts.Contains(Verdict.NeedsReview))
            return CodeState.Review;
        if (anythingUnchecked || verdicts.Contains(Verdict.NotChecked))
            return CodeState.NotCheckedYet;
        if (verdicts.Contains(Verdict.MetAsStated))          // the architect's word alone: never green
            return CodeState.MetAsStated;
        if (verdicts.Contains(Verdict.Complies))
            return CodeState.Complies;
        return verdicts.Count > 0 ? CodeState.NotApplicable : CodeState.NothingToCheck;
    }

    /// <summary>The greyed nodes inside, at any depth (a greyed chapter is one chapter, not its sections).</summary>
    private static IEnumerable<CodeNode> GreyedInside(IEnumerable<CodeNode> nodes) =>
        nodes.SelectMany(c => c.Level == CodeLevel.Others ? c.Children : c.Greyed ? [c] : GreyedInside(c.Children));

    /// <summary>"62 rules need review · 26 sections not checked yet": the rules inside by verdict (each once), then the parts of the
    /// document inside that Gordium hasn't checked, by what they are.</summary>
    private static string Line(List<ResultRow> rows, List<CodeNode> children)
    {
        var parts = new List<string>();
        var summary = rows.Count == 0 ? null : Summary(rows);      // by rule (decision 5 of 2026-12-06)
        if (summary is not null)
            parts.Add(summary);
        // the parts at the next level Gordium hasn't checked, by what they are ("8 articles not checked yet"); what
        // is unchecked deeper down is said once, not counted level by level (the line stays short: change 34)
        var here = children.SelectMany(c => c.Level == CodeLevel.Others ? c.Children : c.Greyed ? [c] : Array.Empty<CodeNode>())
                           .Where(c => c.State == CodeState.NotCheckedYet).ToList();
        foreach (var g in here.GroupBy(c => c.Kind))
            parts.Add($"{g.Count()} {Plural(g.Key, g.Count())} not checked yet");
        if (children.Any(c => !c.Greyed && GreyedInside(c.Children).Any(x => x.State == CodeState.NotCheckedYet)))
        {
            if (here.Count == 0)
                parts.Add("parts inside not checked yet");
            else
                parts[^1] += ", nor parts of the others";
        }
        return parts.Count == 0 ? "Nothing to check here" : string.Join(" · ", parts);
    }
}
