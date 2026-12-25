using Gordium.Worker;

namespace Gordium.Revit.Reading;

// Setup's code books screen (Linear GOD-21, the Setup redesign Ben approved on 2026-12-19: "Which codes apply"). Every
// book Gordium checks at the place is one row, ticked or not from the building's facts on screen 1, each with a one-line
// reason; the books in force Gordium doesn't check yet are listed underneath. Revit-free: decided and tested here.
//
// Two things a row's tick stands for, kept apart so a guess can never hide a rule:
// - Whether the book applies to this building (Applies): read from the same words the check reads. Each state book's
//   law says which buildings a check runs it for (the worker's codes list: `scope`, `runs_for`, each law's state.yaml);
//   the code that governs comes from GoverningCode (the last check's own decision, the use, or R101.2's exception), and
//   the work from Gordium: Project work. Where those can't tell yet, the book is "decided at the check" and shown ticked,
//   because the check may run it.
// - Whether the architect left it out (LeftOut): only their own untick, kept in Gordium: Code books (CodeBookTicks). A
//   book left out is never run; the check says "left out by you, not checked" in its place and the design is never
//   said to comply (design_checker/code_books.py). A book shown unticked because it doesn't apply is NOT left out: it
//   stays chosen, so if the check decides otherwise it still runs (the screen's reading is never the check's).
//
// The one book an architect may tick by hand is the Building Code for a house the Residential Code covers (RCNYS
// R101.2's exception): that tick writes Gordium: Follows the Building Code, never a code book choice.

/// <summary>Whether a code book applies to the building, as far as screen 1's facts tell.</summary>
public enum BookApplies
{
    /// <summary>It applies: the check runs it (unless the architect leaves it out).</summary>
    Yes,

    /// <summary>It doesn't apply to this building: the check won't run it.</summary>
    No,

    /// <summary>Not known until the check decides from the facts (a fact still blank): it may run, so it is ticked.</summary>
    AtCheck,
}

/// <summary>One row of the code books screen.</summary>
/// <param name="Book">The book, as the worker lists it.</param>
/// <param name="Applies">Whether it applies, from the facts.</param>
/// <param name="LeftOut">The architect unticked it (Gordium: Code books): never run, "left out by you, not checked".</param>
/// <param name="Reason">Why it is ticked or not, one line, always said.</param>
/// <param name="Override">Its tick is R101.2's exception (the Building Code for a house the Residential Code covers):
/// ticking or unticking it writes Gordium: Follows the Building Code, never a code book choice.</param>
public sealed record CodeBookRow(CodeInForce Book, BookApplies Applies, bool LeftOut, string Reason, bool Override = false)
{
    /// <summary>Whether the row shows ticked: it applies (or the check decides) and wasn't left out.</summary>
    public bool Ticked => Applies != BookApplies.No && !LeftOut;

    /// <summary>Whether the architect left out a book that would run: the row says <see cref="CodeBookRows.LeftOutWords"/>.</summary>
    public bool SaysLeftOut => Applies != BookApplies.No && LeftOut;

    /// <summary>The book's short name: its letters in brackets ("BCNYS"), else its title.</summary>
    public string Short => CodeBookRows.ShortName(Book.Title);
}

public static class CodeBookRows
{
    /// <summary>The words a book left out by the architect says, here and in the results (code_books.LEFT_OUT_SHORT).</summary>
    public const string LeftOutWords = "Left out by you, not checked";

    /// <summary>The screen's question.</summary>
    public const string Question = "Which codes apply";

    /// <summary>The heading over the books Gordium checks.</summary>
    public const string CheckedHeading = "CHECKED BY GORDIUM";

    /// <summary>The heading over the books in force Gordium doesn't check yet.</summary>
    public const string NotYetHeading = "IN FORCE, NOT CHECKED BY GORDIUM YET";

    /// <summary>The note at the foot: what unticking does.</summary>
    public const string UntickNote = "Untick a book and its rules say “left out by you, not checked”, never pass.";

    /// <summary>The fold of the facts that decide the code that step 1 doesn't ask ("THE FACTS THAT DECIDE IT · 5").</summary>
    public static string DecidingHeading(int count) => $"THE FACTS THAT DECIDE IT · {count}";

    /// <summary>The words beside a tick that can't be taken off: the only book that applies still ticked.</summary>
    public const string LastOne = "At least one code book that surely applies stays checked: tick another back before unticking this one.";

    /// <summary>The same, with no other book to tick: the one book that applies can't be left out.</summary>
    public const string OnlyOne = "The only code book that applies here: it can't be left out.";

    /// <summary>The same for a code the check still decides between, with no other book to tick.</summary>
    public const string BothAtCheck = "The check decides between this code and the other one here: both stay checked until it does.";

    /// <summary>Why a book that doesn't apply takes no tick, said on its tick's hover.</summary>
    public const string NotApplies = "Doesn't apply to this building, as your answers stand: the check won't run it. Change your answers on step 1 if they're wrong.";

    /// <summary>R101.2's exception in the law's words, on the link's hover.</summary>
    public const string OverrideTip = "RCNYS R101.2 exception: a house the Residential Code covers may be built to the Building Code instead, provided all of the Building Code's provisions are applied.";

    /// <summary>The link that takes R101.2's exception while the check still decides the code.</summary>
    public const string OverrideLink = "Design it to the Building Code instead (R101.2 exception)";

    /// <summary>The law's word for the Residential Code's buildings and the Building Code's (code_scope.RESIDENTIAL, BUILDING).</summary>
    public const string Residential = "residential_code";
    public const string Building = "building_code";

    /// <summary>The law's word for a book run only for work on an existing building (existing_work.RUNS_FOR).</summary>
    public const string ExistingWork = "existing_building_work";

    /// <summary>The line under the question: ticked from the answers, at the place.</summary>
    public static string Lead(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Place?.Name is { } name ? "Ticked from your answers, " + name : "Ticked from your answers";
    }

    /// <summary>Every book Gordium checks at the place, in the worker's order, each with its tick and reason (none while
    /// no place is decided, or the worker sent no list).</summary>
    public static IReadOnlyList<CodeBookRow> Of(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var books = CodeBookTicks.Books(screen);
        if (books.Count == 0)
            return [];
        var chosen = CodeBookTicks.Ticked(screen, draft);
        var facts = Facts(screen, draft, books);
        return books.Select(b => Row(b, facts, !chosen.Contains(b.Key!))).ToList();
    }

    /// <summary>The books in force at the place that Gordium doesn't check yet, in the worker's order.</summary>
    public static IReadOnlyList<CodeInForce> NotYet(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Place?.Jurisdiction is null || screen.Codes is not { } codes ? [] : codes.Where(c => !c.Checks).ToList();
    }

    /// <summary>Whether the architect may untick <paramref name="row"/> now: never when the books left ticked might run
    /// nothing (the check would check nothing), nor a book that doesn't apply (nothing to leave out). A book "decided at
    /// the check" may not run, so the books left must hold one that surely applies, or every book still decided at the
    /// check (whichever code it decides then runs: review round 2 of GOD-21 PR 2, Zoning and the Residential Code
    /// unticked left the Building Code alone, and a house then ran no book). An override row is always theirs to take
    /// back (it writes Follows the Building Code, never a book left out).</summary>
    public static bool CanUntick(IReadOnlyList<CodeBookRow> rows, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(row);
        if (row.Override)
            return true;
        if (!row.Ticked)
            return false;
        var left = rows.Where(r => r.Ticked && r != row).ToList();
        var atCheck = rows.Where(r => r.Applies == BookApplies.AtCheck && r.Book.Scope is not null).ToList();
        return left.Any(r => r.Applies == BookApplies.Yes || r.Override)
               || atCheck.Count > 0 && atCheck.All(left.Contains);
    }

    /// <summary>Why <paramref name="row"/>'s tick can't be taken off, on its hover: tick a book left out back first, or,
    /// with none to tick, it can't be left out at all.</summary>
    public static string KeptWords(IReadOnlyList<CodeBookRow> rows, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        // only a book left out can be ticked back to free this one: the override changes the code instead (review round 4)
        return rows.Any(r => r != row && r.SaysLeftOut) ? LastOne : row.Applies == BookApplies.AtCheck ? BothAtCheck : OnlyOne;
    }

    /// <summary>Whether the architect may tick <paramref name="row"/>: a book they left out (taking it back), or the
    /// override. A book that doesn't apply is never ticked by hand: the check wouldn't run it.</summary>
    public static bool CanTick(CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Override || row.SaysLeftOut;
    }

    /// <summary>What a click on <paramref name="row"/>'s tick chooses, as (mark, value) choices for the draft, or none
    /// when the click can't be taken (<see cref="CanTick"/>, <see cref="CanUntick"/>). The override chooses Gordium:
    /// Follows the Building Code (and takes a Building Code the architect had left out back in, so the choice runs);
    /// any other tick chooses Gordium: Code books for this place (<see cref="CodeBookTicks.Tick"/>).</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> Click(SetupScreen screen, SetupDraft draft, CodeBookRow row, bool on)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(row);
        var rows = Of(screen, draft);
        if (row.Override)
        {
            return on ? BuildingCode(screen, draft, row) : [(Marks.FollowsBuildingCode, "No")];
        }
        if (on ? !CanTick(row) : !CanUntick(rows, row))
            return [];
        return CodeBookTicks.Tick(screen, draft, row.Book.Key!, on) is { } t ? [(Marks.CodeBooks, t)] : [];
    }

    /// <summary>R101.2's exception chosen, by the Building Code row's tick or its link: Gordium: Follows the Building Code
    /// Yes, and the book put back in Gordium: Code books when the architect had left it out (never a code that governs
    /// while it stays left out: the check would then run none of it).</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value)> BuildingCode(SetupScreen screen, SetupDraft draft, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(row);
        var back = row.LeftOut && CodeBookTicks.Tick(screen, draft, row.Book.Key!, true) is { } text ? text : null;
        return back is null ? [(Marks.FollowsBuildingCode, "Yes")] : [(Marks.FollowsBuildingCode, "Yes"), (Marks.CodeBooks, back)];
    }

    /// <summary>Whether <paramref name="row"/> offers R101.2's exception as a link while the check decides the code (a
    /// Building Code row ticked "decided at the check" for a use R101.2 may cover).</summary>
    public static bool OffersOverride(SetupScreen screen, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(row);
        return row.Book.Scope == Building && row.Applies == BookApplies.AtCheck && !row.Override
               && screen.Governing is { ExceptionOffered: true } && !screen.Edition.Blocked;
    }

    /// <summary>What Gordium checks of <paramref name="book"/>, as the worker says it ("Gordium checks: Egress (NY State
    /// Residential Code 2025)"): Gordium checks part of each book, never all of it unless the worker says so.</summary>
    public static string ChecksWords(CodeInForce book)
    {
        ArgumentNullException.ThrowIfNull(book);
        return "Gordium checks: " + (book.CheckedPart ?? "its rules");
    }

    /// <summary>The fold of every other book Gordium has loaded here, and the other editions.</summary>
    public const string AddHeading = "+ Add another code";

    /// <summary>A book's name as the form and the results' coverage line say it: the data's short name ("NY Building
    /// Code", codes_in_force.py `short`), else the name in its results' heading ("NY State Building Code 2025"), else its
    /// title; a state book Gordium checks with its edition ("NY Building Code 2025"), or <paramref name="edition"/> when
    /// another edition is said (an earlier one the architect chose).</summary>
    public static string Name(CodeInForce book, string? edition = null)
    {
        ArgumentNullException.ThrowIfNull(book);
        var name = book.Short ?? InBrackets(book.CheckedPart) ?? book.Title;
        var year = book.Part is not null && book.Checks ? edition ?? book.Edition : null;
        if (year is null)
            return name;
        if (book.Edition is { } own && own != year && name.Contains(own, StringComparison.Ordinal))
            return name.Replace(own, year, StringComparison.Ordinal);
        return name.Contains(year, StringComparison.Ordinal) ? name : name + " " + year;
    }

    /// <summary>The words in the closing brackets of <paramref name="words"/> ("Egress (NY State Building Code 2025)":
    /// "NY State Building Code 2025"), or null.</summary>
    private static string? InBrackets(string? words) =>
        words is not null && words.TrimEnd().EndsWith(')') && words.LastIndexOf('(') is var i and > 0 ? words[(i + 1)..words.TrimEnd().LastIndexOf(')')].Trim() : null;

    /// <summary>Whether <paramref name="book"/> is a state book Gordium checks by its edition: one the edition choice
    /// (Gordium: Code edition) holds for.</summary>
    public static bool HasEdition(CodeInForce book)
    {
        ArgumentNullException.ThrowIfNull(book);
        return book.Checks && book.Part is not null && book.Edition is not null;
    }

    /// <summary>The one line a project kept under an edition Gordium has no rules for says (Gordium: Code edition
    /// earlier:YYYY, or words it can't read): nothing is checked, never a pass. The screen no longer offers one to choose
    /// (Ben, 2026-12-19); a saved one is still read and said.</summary>
    public static string EditionLine(EditionChoice edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return edition.Earlier is { } y ? $"Edition {y}: Gordium has no rules for it, not checked"
            : $"Edition “{edition.Unreadable}”: Gordium can't read it, not checked";
    }

    /// <summary>The button that takes the edition Gordium checks back ("Use 2025"; with no edition listed, the edition in force).</summary>
    public static string UseEdition(IReadOnlyList<string> editions)
    {
        ArgumentNullException.ThrowIfNull(editions);
        return editions.Count > 0 ? "Use " + editions[0] : "Use the edition in force";
    }

    /// <summary>The hover of the entry that takes the edition Gordium checks back.</summary>
    public const string InForceTip = "The edition Gordium has rules for: choosing it lets the check run again.";

    /// <summary>The open set's key of a book the architect added by hand on this screen though the facts rule it out.</summary>
    public static string AddedKey(string bookKey) => "codes.added:" + bookKey;

    /// <summary>The grey line under a book added by hand that the facts rule out: the law's reason, and that the check
    /// runs only the code the facts decide, so it isn't checked (never a pass).</summary>
    public static string AddedWords(CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return $"You added this. {row.Reason.TrimEnd('.')}. The check runs only the codes your answers decide, so it isn't checked.";
    }

    /// <summary>The line under the results' verdict (GOD-21): "Checked: Ithaca Zoning (Ch. 325), NY Building Code 2025
    /// (egress) · Not checked: plumbing, mechanical, fuel gas, fire, property maintenance, energy", from the books the
    /// check ran (the answer's own, <paramref name="ran"/> by key) and the books in force Gordium doesn't check (the
    /// place's codes list); null when the answer names no book (an older worker): never a book said checked that didn't run.
    /// A book whose law didn't run on this check (<paramref name="down"/>: its rules waiting on the rooms, or refused;
    /// <see cref="CodeBookRun.DownOf"/>) is said under Not checked with why, never under Checked (GOD-31: "Checked: NY
    /// Building Code 2025 (egress)" while egress waited on the rooms). With <paramref name="scope"/> (what of each book the
    /// check covered, <see cref="CalmPane.ScopeLine"/>), it is said in place of "Checked: …" (GOD-121).</summary>
    public static string? CoverageLine(IReadOnlyList<(string Key, string Title)> ran, IReadOnlyList<CodeInForce>? codes,
                                       IReadOnlyList<(string Key, string Title)>? leftOut = null,
                                       IReadOnlyDictionary<string, string>? down = null, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(ran);
        if (ran.Count == 0)
            return null;
        (string Name, string? Part) Named((string Key, string Title) b)
        {
            var book = (codes ?? []).FirstOrDefault(c => c.Key == b.Key);
            if (book is null)
                return (b.Title, null);
            var name = Name(book);
            // what Gordium checks of it, its results' heading's first word ("Egress (…)": "egress"), where the name doesn't say it
            var part = book.CheckedPart is { } cp && InBrackets(cp) is not null ? Before(cp, '(').Trim() : null;
            return (name, part is { Length: > 0 } && !name.Contains(part, StringComparison.OrdinalIgnoreCase) ? part.ToLowerInvariant() : null);
        }
        bool Down((string Key, string Title) b) => down is not null && down.ContainsKey(b.Key);
        var checkedNames = ran.Where(b => !Down(b)).Select(Named).Select(n => n.Part is { } p ? $"{n.Name} ({p})" : n.Name).ToList();
        // a book the architect left out first (the answer's own: chosen false), then a book whose law didn't run, then
        // those Gordium doesn't check
        var notChecked = (leftOut ?? []).Select(b => ((codes ?? []).FirstOrDefault(c => c.Key == b.Key) is { } c ? Name(c) : b.Title) + " (left out by you)")
                                        .Concat(ran.Where(Down).Select(b => (Named(b), down![b.Key]))
                                                   .Select(d => d.Item1.Part is { } p ? $"{d.Item1.Name} ({p} didn't run: {d.Item2})"
                                                                                      : $"{d.Item1.Name} (didn't run: {d.Item2})"))
                                        .Concat((codes ?? []).Where(c => !c.Checks).Select(c => Name(c))).ToList();
        // what the check covered, where the tree says it (CalmPane.ScopeLine, GOD-121): it names what of each book Gordium
        // checks, so it stands for "Checked:"; the books not checked follow it
        if (scope is { Length: > 0 })
            return notChecked.Count > 0 ? $"{scope} Not checked: {string.Join(", ", notChecked)}." : scope;
        var parts = new List<string>();
        if (checkedNames.Count > 0)
            parts.Add("Checked: " + string.Join(", ", checkedNames));
        if (notChecked.Count > 0)
            parts.Add("Not checked: " + string.Join(", ", notChecked));
        return string.Join(" · ", parts);
    }

    /// <summary>The use words the checker's R101.2 decision reads the deciding facts for (design_checker/code_scope.py:
    /// HOUSES' two-unit dwellings, ATTACHED, BED_AND_BREAKFAST), each named as that file names it.</summary>
    private static readonly HashSet<string> TwoUnits = new(StringComparer.Ordinal) { "two_family", "one_family_semi_detached" };
    private const string Attached = "one_family_attached";
    private const string BedAndBreakfastUse = "bed_and_breakfast_inn";

    /// <summary>The dwelling units R202 counts in the one building for <paramref name="use"/>, as code_scope.decide counts
    /// them: the use's own (a detached house or a bed and breakfast 1, a two-family or semi-detached pair 2, an attached
    /// use the units stated for the whole attached building), and whether one more is an accessory dwelling unit stated attached
    /// (ADU Yes, ADU detached No). Own is null while the count isn't known (an attached use's units blank or not a
    /// number).</summary>
    private static (int? Own, bool AttachedAdu) Units(SetupScreen screen, SetupDraft draft, string use)
    {
        int? own = use == Attached ? (int.TryParse(Value(screen, draft, Marks.UnitsInAttachedBuilding), out var u) ? u : null)
                 : TwoUnits.Contains(use) ? 2 : 1;
        return (own, IsYes(Value(screen, draft, Marks.AccessoryDwellingUnit)) && IsNo(Value(screen, draft, Marks.AduDetached)));
    }

    private static bool IsYes(string? v) => string.Equals(v, "Yes", StringComparison.OrdinalIgnoreCase);
    private static bool IsNo(string? v) => string.Equals(v, "No", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a deciding fact matters for this project, and whether the check can't decide the code while it is
    /// blank, as code_scope.decide reads it: Dwelling units and Care facility are read for every dwelling R101.2 may cover,
    /// a blank taken as the use's own count and no care (a reading said to confirm, never blocking); a separate means of
    /// egress decides any building of two dwelling units (a two-family or semi-detached pair, a house with an accessory
    /// dwelling unit attached, two attached units: blank, undecided) and is read for every dwelling (said No of one unit
    /// or a townhouse, a conflict); an attached use waits on the units of its whole attached building, then, at three or
    /// more, on whether each is a townhouse unit; a bed and breakfast on whether it is R202's bed and breakfast dwelling.
    /// A fact already answered is shown too (<see cref="Deciding"/>), so an answer the check reads as a conflict is seen and
    /// corrected where it is asked (review round 2). Any other fact doesn't change the code for this use.</summary>
    private static (bool Shown, bool Blocks) Matters(MarkDefinition m, string use, (int? Own, bool AttachedAdu) units)
    {
        if (m == Marks.DwellingUnits || m == Marks.CareFacility)
            return (true, false);
        // whether it is R202's bed and breakfast dwelling is read first, whatever else is stated (review round 3)
        if (m == Marks.BedAndBreakfast)
            return use == BedAndBreakfastUse ? (true, true) : (false, false);
        // past it, a bed and breakfast with an accessory dwelling unit attached is a person's check whatever is answered
        if (use == BedAndBreakfastUse && units.AttachedAdu)
            return (false, false);
        if (m == Marks.SeparateMeansOfEgress)
            return units.Own + (units.AttachedAdu ? 1 : 0) == 2 ? (true, true) : (use == Attached, false);
        if (m == Marks.UnitsInAttachedBuilding)
            return use == Attached ? (true, true) : (false, false);
        // three or more attached units are a townhouse only if each is a townhouse unit (one holding an accessory dwelling
        // unit: a person's check, so nothing to wait on)
        if (m == Marks.TownhouseUnits)
            return use == Attached ? (true, units.Own >= 3 && !units.AttachedAdu) : (false, false);
        return (false, false);
    }

    /// <summary>The deciding facts that matter for this project and that the check can't decide the code without, left
    /// blank: while one is, the two codes wait on it (<see cref="NeedsAnswer"/>).</summary>
    public static IReadOnlyList<SetupField> BlankDeciding(SetupScreen screen, SetupDraft draft) =>
        [.. Deciding(screen, draft).Where(x => x.Blocks && Value(screen, draft, x.Field.Mark) is null).Select(x => x.Field)];

    /// <summary>Every deciding fact that matters for this project, answered or blank, plus any other with a saved answer,
    /// asked inline under the books (Ben, 2026-12-19: an answer seen and corrected where it is asked; nothing below the
    /// list for a blank fact that doesn't matter): none where the use alone puts the building under the Building Code,
    /// none while the edition is one Gordium doesn't check or there is no list of books, none that step 1 asks. A fact
    /// that doesn't matter here and holds only a typed answer stays where it was typed, step 4 (review of #611: step 4
    /// asks every fact the code books don't). Another answer can make it matter (a one-family house given an attached
    /// accessory dwelling unit: Separate means of egress); it then moves under the books with its answer, still asked
    /// once.</summary>
    public static IReadOnlyList<SetupField> AskedDeciding(SetupScreen screen, SetupDraft draft) =>
        [.. Deciding(screen, draft).Select(x => x.Field)];

    /// <summary>The facts step 4 leaves out because the code books screen asks them: exactly those it draws, the facts
    /// asked inline for this project (<see cref="AskedDeciding"/>) and R101.2's "Designed to the Building Code", the
    /// Building Code row's own choice; none while there is no list of books (the screen asks nothing then, so step 4 keeps
    /// them all: review round 4). Never a fact the screen doesn't draw (review of #611: every deciding fact was left out,
    /// so an apartment's Care facility, which the use alone leaves undrawn there, was asked on neither step).</summary>
    public static IReadOnlySet<MarkDefinition> AskedUnderBooks(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Codes is null)
            return new HashSet<MarkDefinition>();
        return new HashSet<MarkDefinition>(AskedDeciding(screen, draft ?? new SetupDraft()).Select(f => f.Mark).Append(Marks.FollowsBuildingCode));
    }

    private static IReadOnlyList<(SetupField Field, bool Blocks)> Deciding(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        // the use alone decides (no exception offered: GoverningCode's byUse), or the edition isn't one Gordium checks
        // or there is no list of books yet (the checker not started, or the list failed): the screen asks nothing then, so
        // nothing is said asked there (review round 3: step 4 kept no place for it)
        if (screen.Governing is not { ExceptionOffered: true } g || screen.Edition.Blocked || screen.Codes is null
            || Value(screen, draft, Marks.Use) is not { } use)
            return [];
        var units = Units(screen, draft, use);
        var marks = g.Deciding.Append(Marks.UnitsInAttachedBuilding).Distinct();
        return [.. marks.Where(m => m != Marks.FollowsBuildingCode)
                        .Select(m => (Field: screen.Fields.FirstOrDefault(f => f.Mark == m), Matters: Matters(m, use, units)))
                        // a saved answer always shown, so one the check reads as a conflict is corrected here; one only
                        // typed for a fact that doesn't matter here stays on step 4, which asks it then (it moves here, with
                        // its answer, only once another answer makes it matter) (review rounds 3 and 4; review of #611: step 4 asks what this screen doesn't)
                        .Where(x => x.Field is not null && (x.Matters.Shown || x.Field.Current is { Length: > 0 })
                                    && !screen.Steps.Any(s => s.Field?.Mark == x.Field.Mark))
                        .Select(x => (x.Field!, x.Matters.Blocks))];
    }

    /// <summary>Whether <paramref name="row"/> waits on a blank fact that decides it (<see cref="BlankDeciding"/>): one of
    /// the two codes R101.2 decides between, still decided at the check. Drawn as needing an answer, never as a confident
    /// tick; the check, sent without the fact, says the code needs review (code_scope.decide), never pass.</summary>
    public static bool NeedsAnswer(SetupScreen screen, SetupDraft draft, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Applies == BookApplies.AtCheck && !row.LeftOut && row.Book.Scope is Residential or Building
               && BlankDeciding(screen, draft).Count > 0;
    }

    /// <summary>Under the Building Code in the Add list while the last check put the house under the Residential Code:
    /// ticking it is R101.2's exception, never a second code added.</summary>
    public const string OverrideAddWords = "Ticking it designs this house to the Building Code instead of the Residential Code (R101.2 exception).";

    /// <summary>The words beside a book that waits on an answer.</summary>
    public const string NeedsAnswerWords = "needs an answer";

    /// <summary>The line over the blank facts: "To choose between NY Residential Code 2025 and NY Building Code 2025:",
    /// by the books' own names.</summary>
    public static string DecidingLead(IReadOnlyList<CodeBookRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var pair = rows.Where(r => r.Book.Scope is Residential or Building).Select(r => Name(r.Book)).ToList();
        return pair.Count == 2 ? $"To choose between {pair[0]} and {pair[1]}:" : "To decide which code applies:";
    }

    /// <summary>Whether <paramref name="row"/> is one of the two codes R101.2 decides between: by the law's scope words,
    /// or, only from an older worker that sends no scope for any book, a state law (a part of the state's rules) run for
    /// no work of its own. A current worker's state law with no scope runs for every building: never one of the pair.
    /// An older worker's Existing Building Code (no runs_for either) can't be told apart from the two and is folded in
    /// with them, as the summary row did before it read these rows; the worker shipped with this add-in sends both words
    /// (codes_in_force.codes).</summary>
    public static bool IsGoverningPair(IReadOnlyList<CodeBookRow> rows, CodeBookRow row)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(row);
        return row.Book.Scope is Residential or Building
               || OlderWorker(rows) && row.Book.RunsFor is null && row.Book.Part is not null;
    }

    /// <summary>Whether the list came from an older worker: no book carries the law's scope or work words.</summary>
    public static bool OlderWorker(IReadOnlyList<CodeBookRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.All(r => r.Book.Scope is null && r.Book.RunsFor is null);
    }

    /// <summary>The short name of a book: the letters in brackets at its title's end ("BCNYS"), else the title.</summary>
    public static string ShortName(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var open = title.LastIndexOf('(');
        return open >= 0 && title.EndsWith(')') && title.Length - open > 2 ? title[(open + 1)..^1] : title;
    }

    // ---- the facts each row is read from ----------------------------------------------------------------------------

    /// <summary>The facts the rows read: the code that governs as decided (its law word: residential_code,
    /// building_code, or null while the check decides), how (by the last check, the use, the architect's exception),
    /// the use's words, and the work (new, existing, or null).</summary>
    private sealed record BookFacts(string? Governs, string How, string? Why, string? UseWords, string? Work, bool Blocked);

    private const string ByCheck = "check";
    private const string ByUse = "use";
    private const string ByYou = "you";

    private static BookFacts Facts(SetupScreen screen, SetupDraft draft, IReadOnlyList<CodeInForce> books)
    {
        var g = screen.Governing;
        // as Setup.Build reads it: "Yes" is the exception taken, anything else not
        var follows = string.Equals(Value(screen, draft, Marks.FollowsBuildingCode), "Yes", StringComparison.OrdinalIgnoreCase);
        var use = Value(screen, draft, Marks.Use);
        var useWords = use is null ? null
            : screen.Fields.FirstOrDefault(x => x.Mark == Marks.Use)?.Choices.FirstOrDefault(c => c.Value == use)?.Label ?? use;
        // the code that governs as GoverningCode said it (the last check's decision, the use, or the exception), by the
        // book it names; its law word is that book's own scope (never a title read for words)
        var governs = g?.Code is { } code ? books.FirstOrDefault(b => b.Title == code.Title)?.Scope : null;
        var how = g?.Code is null ? "" : !g.ExceptionOffered ? ByUse : follows && governs == Building ? ByYou : ByCheck;
        var work = ProjectWorkWords.Table.Of(Value(screen, draft, Marks.ProjectWork));
        return new BookFacts(governs, how, g?.Why, useWords, work, screen.Edition.Blocked);
    }

    /// <summary>A fact as the form holds it: the draft's choice, else the field's saved value (null: blank, or not asked).</summary>
    private static string? Value(SetupScreen screen, SetupDraft draft, MarkDefinition mark) =>
        draft.Chosen(mark) is { } chosen ? (chosen.Trim().Length == 0 ? null : chosen.Trim())
            : screen.Fields.FirstOrDefault(x => x.Mark == mark)?.Current;

    private static CodeBookRow Row(CodeInForce b, BookFacts f, bool leftOut)
    {
        if (b.Key == CodeBookTicks.Zoning)
            return new(b, BookApplies.Yes, leftOut, Capital(Before(b.Covers, ':')));
        if (b.Scope is { } scope)
            return ScopeRow(b, scope, f, leftOut);
        if (b.RunsFor == ExistingWork)
            return WorkRow(b, f, leftOut);
        // a book for every building (no scope nor work of its own), or an older worker: shown ticked, run as checked
        return new(b, BookApplies.Yes, leftOut, Capital(b.Covers));
    }

    /// <summary>The Residential Code's row or the Building Code's (RCNYS R101.2, BCNYS 101.2).</summary>
    private static CodeBookRow ScopeRow(CodeInForce b, string scope, BookFacts f, bool leftOut)
    {
        var house = scope == Residential;
        if (f.Blocked || f.Governs is null)
            return new(b, BookApplies.AtCheck, leftOut, house
                ? "Applies if it is a 1–2 family house or townhouse, 3 stories or fewer (R101.2): decided at the check"
                : "Applies to every other building (101.2): decided at the check");
        var mine = f.Governs == scope;
        var reason = (f.How, house, mine) switch
        {
            (ByUse, false, true) => $"{f.UseWords ?? "This use"}: not a 1–2 family house or townhouse (R101.2)",
            (ByUse, true, false) => "Only 1–2 family houses and townhouses, 3 stories or fewer (R101.2)",
            (ByYou, false, true) => "You chose the Building Code for this house (R101.2 exception)",
            (ByYou, true, false) => "You chose the Building Code instead (R101.2 exception)",
            (_, _, true) => "The last check: " + Uncapital(f.Why ?? "it governs"),
            (_, true, false) => "The last check found the Building Code governs (R101.2)",
            _ => "The last check found the Residential Code governs (R101.2)",
        };
        // R101.2's exception: the Building Code for a house the Residential Code covers, ticked by hand, or taken back
        var over = !house && (f.How == ByYou || f.How == ByCheck && f.Governs == Residential);
        return new(b, mine ? BookApplies.Yes : BookApplies.No, leftOut, reason, over);
    }

    /// <summary>The Existing Building Code's row: run only where work on an existing building is stated, and not for a
    /// house under the Residential Code (existing_work.runs: its work is the Residential Code's Appendix BO).</summary>
    private static CodeBookRow WorkRow(CodeInForce b, BookFacts f, bool leftOut) => f.Work switch
    {
        "existing" when f.Governs == Residential =>
            new(b, BookApplies.No, leftOut, "A house: its existing-building work is checked under the Residential Code (Appendix BO)"),
        "existing" when f.Governs is null =>
            new(b, BookApplies.AtCheck, leftOut, "Work on an existing building: runs unless the Residential Code governs (decided at the check)"),
        "existing" => new(b, BookApplies.Yes, leftOut, "Work on an existing building (EBCNYS 101.2)"),
        "new" => new(b, BookApplies.No, leftOut, "New work: no existing building to alter"),
        _ => new(b, BookApplies.No, leftOut, "Only for work on an existing building: new or existing isn't answered yet"),
    };

    private static string Before(string words, char at) => words.IndexOf(at) is var i and > 0 ? words[..i] : words;

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Uncapital(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;
}
