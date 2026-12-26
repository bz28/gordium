namespace Gordium.Revit.Reading;

// Setup as a guided flow of four screens (Linear GOD-21; Ben approved the design on 2026-12-19, docs/decisions/
// 2026-12-19_setup_flow.md): The project, Code books, Rooms & marks, More facts, and, for a project already set up, one
// summary screen. Revit-free: each screen's name, question and summary line are decided here and tested; the Revit layer
// only draws them. Nothing here writes, and nothing decides a result: the lines only say what the form holds.

/// <summary>A screen of the Setup flow: the four steps, in order, and the summary a project already set up opens on.</summary>
public enum SetupPage
{
    /// <summary>One row per step with its answers, the whole row opening its step (GOD-57; a project already set up).</summary>
    Summary = 0,

    /// <summary>Step 1: the address, then the building's five facts.</summary>
    Project = 1,

    /// <summary>Step 2: the code books, ticked from the facts.</summary>
    CodeBooks = 2,

    /// <summary>Step 3: the rooms used for sleeping, and the marks the model can't show.</summary>
    Rooms = 3,

    /// <summary>Step 4: every other fact.</summary>
    MoreFacts = 4,
}

/// <summary>The four steps' names and questions, and which one the form shows (kept with the folds the architect opened,
/// one key at most).</summary>
public static class SetupPages
{
    /// <summary>Whether a press on a step's Back or Continue is the second of a double click (the mouse's click count,
    /// which counts by time and place, not by button): it lands on the next step's button drawn in the same place, and
    /// is never taken (Revit walkthrough test16: Back from step 4 went to step 2).</summary>
    public static bool SecondClick(int clickCount) => clickCount > 1;

    /// <summary>Whether a step's foot says, under its button, what the check waits for: only where that is on the step
    /// itself (design audit, 2026-12-19: step 3's foot said step 1's "Choose the zoning district"). Step 1 names its
    /// own missing answers (ScreenOne.ContinueWaits); the code books, their confirming; any other step says nothing,
    /// its Start button naming what it waits for.</summary>
    public static bool FootSays(SetupPage page, bool booksToConfirm) =>
        page == SetupPage.Project || page == SetupPage.CodeBooks && booksToConfirm;

    /// <summary>How many steps the flow has (the progress bar's segments).</summary>
    public const int Count = 4;

    /// <summary>The steps in order.</summary>
    public static IReadOnlyList<SetupPage> Steps { get; } = [SetupPage.Project, SetupPage.CodeBooks, SetupPage.Rooms, SetupPage.MoreFacts];

    /// <summary>The keys the form's open set holds for the screen shown (none: step 1). The Code books and Rooms keys are
    /// the old Codes and Sleeping rooms tabs' own, so what a check's progress leaves in view is unchanged.</summary>
    public const string CodeBooksKey = "tab:codes";
    public const string RoomsKey = "tab:rooms";
    public const string MoreFactsKey = "tab:more";
    public const string SummaryKey = "tab:summary";

    /// <summary>Kept beside a step's key while it was opened by a summary row: Back and Continue return there.</summary>
    public const string FromSummaryKey = "tab:from_summary";

    /// <summary>The screens' own name, on the ribbon button that opens them, over every step and as the summary's title
    /// (Ben, 2026-12-19: "Project details", was Setup).</summary>
    public const string Title = "Project details";

    /// <summary>A step's name: "The project", "Code books", "Rooms &amp; openings", "More facts" ("Project details" for
    /// the summary).</summary>
    public static string Name(SetupPage page) => page switch
    {
        SetupPage.Project => "The project",
        SetupPage.CodeBooks => "Code books",
        SetupPage.Rooms => "Rooms & openings",
        SetupPage.MoreFacts => "More facts",
        _ => Title,
    };

    /// <summary>A step's one question, in large type under its name.</summary>
    public static string Question(SetupPage page) => page switch
    {
        SetupPage.Project => "Where is it, and what is it?",
        SetupPage.CodeBooks => "Which codes apply",
        SetupPage.Rooms => RoomsMarks.Question,
        SetupPage.MoreFacts => "More facts",
        _ => Title,
    };

    /// <summary>The line over the question: "Project details · Step 1 of 4" (the summary: "Project details"); the
    /// step's own question, in large type under it, says what it asks.</summary>
    public static string StepWords(SetupPage page) =>
        page == SetupPage.Summary ? Title : $"{Title} · Step {(int)page} of {Count}";

    /// <summary>A step named for a link to it (the progress bar's parts, Back and Continue): "Step 2 of 4 · Code books"
    /// (the summary: "Project details").</summary>
    public static string StepName(SetupPage page) =>
        page == SetupPage.Summary ? Title : $"Step {(int)page} of {Count} · {Name(page)}";

    /// <summary>The key a screen is kept by in the open set, or null for step 1 (no key).</summary>
    public static string? Key(SetupPage page) => page switch
    {
        SetupPage.CodeBooks => CodeBooksKey,
        SetupPage.Rooms => RoomsKey,
        SetupPage.MoreFacts => MoreFactsKey,
        SetupPage.Summary => SummaryKey,
        _ => null,
    };

    private static readonly string[] Keys = [SummaryKey, RoomsKey, CodeBooksKey, MoreFactsKey];

    /// <summary>The screen the open set says is shown (Rooms before Code books, as the old tabs were read: one key at most
    /// is ever kept, <see cref="Show"/>).</summary>
    public static SetupPage Of(IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.Contains(SummaryKey) ? SetupPage.Summary
            : open.Contains(RoomsKey) ? SetupPage.Rooms
            : open.Contains(CodeBooksKey) ? SetupPage.CodeBooks
            : open.Contains(MoreFactsKey) ? SetupPage.MoreFacts
            : SetupPage.Project;
    }

    /// <summary>Whether the step shown was opened by a summary row.</summary>
    public static bool FromSummary(IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.Contains(FromSummaryKey) && !open.Contains(SummaryKey);
    }

    /// <summary>Keeps <paramref name="page"/> as the screen shown: every other screen's key taken out, so one at most is
    /// kept; <paramref name="fromSummary"/>: opened by a summary row.</summary>
    public static void Show(ISet<string> open, SetupPage page, bool fromSummary = false)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var k in Keys)
            open.Remove(k);
        open.Remove(FromSummaryKey);
        ListPages.Clear(open);                                  // a list's page is never kept behind another screen
        open.Remove(FlatTicks.SaveCheckConfirmKey);               // nor Save and check's confirmation (review round 3 of #546)
        open.Remove(FlatTicks.ZoningOnlyConfirmKey);
        if (Key(page) is { } key)
            open.Add(key);
        if (fromSummary && page != SetupPage.Summary)
            open.Add(FromSummaryKey);
    }

    /// <summary>The screen Continue goes to: the next step, the summary for a step opened from it, or null on the last
    /// step (there Continue is Save and check) and on the summary.</summary>
    public static SetupPage? Next(SetupPage page, bool fromSummary) =>
        page == SetupPage.Summary ? null
        : fromSummary ? SetupPage.Summary
        : page == SetupPage.MoreFacts ? null
        : page + 1;

    /// <summary>The screen Back goes to: the step before, the summary for a step opened from it, or null on step 1 and
    /// on the summary (no Back).</summary>
    public static SetupPage? Back(SetupPage page, bool fromSummary) =>
        page == SetupPage.Summary ? null
        : fromSummary ? SetupPage.Summary
        : page == SetupPage.Project ? null
        : page - 1;

    /// <summary>Whether the project is already set up, as Project Information holds it (never what is chosen and not
    /// saved): every step the check waits for is set, and the edition is one Gordium checks.</summary>
    public static bool SetUp(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return !screen.Edition.Blocked && SetupSteps.CanStart(SetupSteps.Of(screen, null));
    }

    /// <summary>The screen Setup opens on: the summary for a project already set up with nothing to say (a check refused
    /// says why on step 1, where the facts are), else step 1.</summary>
    public static SetupPage Opening(SetupScreen screen, string? notice) =>
        notice is not { Length: > 0 } && SetUp(screen) ? SetupPage.Summary : SetupPage.Project;
}

/// <summary>The summary screen's rows: one line per step saying what the form holds (chosen and not saved, else saved),
/// and whether the code books must be confirmed again. Every value comes from the screen; a blank is said blank, never
/// filled in.</summary>
public static class SetupSummary
{
    /// <summary>The code books row's words when it is highlighted.</summary>
    public const string ConfirmWords = "A fact that decides the code books changed: confirm them again.";

    /// <summary>The open set's key prefix for code books confirmed with the facts as they are.</summary>
    public const string ConfirmedPrefix = "books_confirmed:";

    /// <summary>Step 1's line's words while the occupancy groups shown wait to be confirmed for the use (GOD-64).</summary>
    public const string ConfirmGroupsWords = "groups to confirm";

    /// <summary>A fact as the form holds it: chosen and not saved, else saved; null when blank.</summary>
    private static string? Held(SetupField f, SetupDraft? draft) =>
        (draft?.Chosen(f.Mark) ?? f.CurrentChoice?.Value ?? f.Current) is { } v && v.Trim().Length > 0 ? v.Trim() : null;

    /// <summary>A choice's plain name ("Multiple family dwelling"), never the dropdown's zoning note (review round 1 of the
    /// GOD-64 wording fix), or the value itself.</summary>
    private static string Label(SetupField f, string value) => f.Choices.FirstOrDefault(c => c.Value == value)?.Name ?? value;

    /// <summary>Step 1's line: the address (or that none is given), then each of the facts the form holds, and how many of
    /// the facts are still blank ("12 Oak St · district R-3a · Multiple family dwelling · R-2 · 3 stories · 2 of 5 facts
    /// blank").</summary>
    public static string ProjectLine(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        SetupField? F(MarkDefinition m) => screen.Fields.FirstOrDefault(f => f.Mark == m);
        var parts = new List<string>();
        var address = F(Marks.Address) is { } a ? Held(a, draft) : null;
        parts.Add(address ?? screen.ProjectAddress ?? "No address yet");
        if (F(Marks.Zone) is { } z && Held(z, draft) is { } zone)
            parts.Add("district " + zone);
        if (F(Marks.Use) is { } u && Held(u, draft) is { } use)
            parts.Add(Label(u, use));
        if (F(Marks.OccupancyGroups) is { } g && Held(g, draft) is { } groups)
            parts.Add(groups);
        if (F(Marks.StoriesAboveGradePlane) is { } s && Held(s, draft) is { } stories)
            parts.Add(stories == "1" ? "1 story" : stories + " stories");
        var facts = SetupSteps.Of(screen, draft).Where(SetupSteps.IsFact).ToList();
        // a value shown and waiting to be confirmed (the groups set for another use) isn't blank: said apart (GOD-64 live
        // eval: "1 of 5 facts blank" with R-2 shown)
        var blank = facts.Count(x => !x.Done && !x.ToConfirm);
        if (blank > 0)
            parts.Add($"{blank} of {facts.Count} facts blank");
        if (facts.Any(x => !x.Done && x.ToConfirm))
            parts.Add(ConfirmGroupsWords);
        return string.Join(" · ", parts);
    }

    /// <summary>Step 2's line: the books that apply, as the form can tell them, never a book ticked that doesn't apply to
    /// this building (GOD-21 PR 2's review: a new R-2 apartment's row named the Residential Code). The place's own law
    /// (zoning) when ticked, then the state code that governs as <see cref="GoverningCode"/> decides it (the last check's
    /// decision, the use, or R101.2's exception), or that the check decides it; then a book run only for some work where
    /// it applies (the Existing Building Code for work on an existing building). Read from the Code books step's own rows
    /// (<see cref="CodeBookRows"/>), the one source of what applies. Never a book Gordium doesn't check.</summary>
    public static string BooksLine(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Codes is null)
            return "Listed once Gordium's checker has started";
        var books = CodeBookTicks.Books(screen);
        if (books.Count == 0)
            return screen.Codes.Any(c => c.Checks) ? "Known once the address places the project" : "Gordium checks none of the codes here yet";
        if (screen.Edition.Blocked)
            return PaneWords.Capital(screen.Governing?.BlockedChecks ?? "nothing yet: the edition isn't one Gordium checks");
        var rows = CodeBookRows.Of(screen, draft ?? new SetupDraft());
        var parts = Checked(screen, rows);
        // a book still ticked that doesn't apply is no book checked (skeptic of the fix: "None ticked" over a tick)
        return parts.Count > 0 ? PaneWords.Capital(string.Join(" · ", parts))
            : rows.Any(r => !r.LeftOut) ? "None ticked that applies" : "None ticked";
    }

    /// <summary>The books the check will run, as step 2's summary line names them: ticked, and applying or decided at the
    /// check (one of R101.2's pair, by the law's scope words or the code that governs).</summary>
    private static List<string> Checked(SetupScreen screen, IReadOnlyList<CodeBookRow> rows)
    {
        var parts = new List<string>();
        // the two codes R101.2 decides between (the law's scope words; an older worker's state codes by the code that
        // governs): named once, as the code that governs, or as the check's decision while it still decides
        var pair = rows.Where(r => CodeBookRows.IsGoverningPair(rows, r)).ToList();
        var governs = screen.Governing?.Code?.Title;
        BookApplies Of(CodeBookRow r) => r.Book.Scope is not null ? r.Applies
            : governs is null ? BookApplies.AtCheck : r.Book.Title == governs ? BookApplies.Yes : BookApplies.No;
        var pairSaid = false;
        foreach (var r in rows)
        {
            if (!pair.Contains(r))
            {
                // the place's own law, and a book run for some work: named where it applies or the check decides it
                if (!r.LeftOut && r.Applies != BookApplies.No)
                    parts.Add(r.Applies == BookApplies.AtCheck ? CodeBookRows.Name(r.Book) + ", decided at the check" : CodeBookRows.Name(r.Book));
                continue;
            }
            if (pairSaid)
                continue;
            pairSaid = true;
            if (pair.FirstOrDefault(p => Of(p) == BookApplies.Yes) is { } sure)
            {
                if (!sure.LeftOut)
                    parts.Add(CodeBookRows.Name(sure.Book));
            }
            else if (pair.Where(p => Of(p) == BookApplies.AtCheck).ToList() is { Count: > 0 } open && open.Any(p => !p.LeftOut))
                // one left out: the check may decide that one, and then no state code is checked (skeptic of the fix)
                parts.Add(open.All(p => !p.LeftOut) ? "the state code, decided at the check"
                                                    : "the state code, decided at the check, if it is one ticked");
        }
        return parts;
    }

    /// <summary>Step 3's line: the sleeping rooms ticked, then the lists that still need the architect, named as step 3's
    /// cards name them ("Needs you: Clear opening size, Room function"; Revit walkthrough test16: the summary said "8 of 10
    /// marks set" without saying which), or "all set".</summary>
    public static string RoomsLine(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var parts = new List<string>
        {
            screen.Rooms.Count > 0 ? $"{screen.Rooms.Count(r => r.Ticked)} of {screen.Rooms.Count} rooms ticked as sleeping rooms"
            : screen.RoomsNotRead.Count > 0 ? "No room Gordium can read yet"          // never "no rooms drawn" (GOD-221)
            : "No rooms drawn yet",
        };
        // the rooms Gordium can't read are a list that needs the architect: named first, as on step 3's cards (GOD-221,
        // review round 1: "every list set" beside them)
        var open = (screen.RoomsNotRead.Count > 0 ? [RoomsNotRead.Name] : new List<string>())
            .Concat(RoomsMarks.Marks(screen).Where(l => !l.Done).Select(RoomsMarks.PlainName)).ToList();
        if (open.Count > 0)
            parts.Add("Needs you: " + string.Join(", ", open));
        else if (RoomsMarks.Marks(screen).Count > 0)
            parts.Add("every list set");
        return string.Join(" · ", parts);
    }

    /// <summary>Step 4's line: how many of the facts it shows are answered ("3 of 17 answered"); the facts that decide the
    /// code are asked under the code books (MoreFactsStep leaves them out of its fold), so not counted here.
    /// No number while the worker's list of code books isn't known yet (no list and no problem said): which facts the
    /// code books ask, and so leave out of this count, waits for it, and a count made before it ("1 of 94") changed by
    /// itself once it came ("1 of 86"): never a number that changes with no action of the architect's. A list the worker
    /// couldn't make (its problem said) is final: every fact is counted, as step 4 shows them all.</summary>
    public static string MoreLine(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Codes is null && screen.CodesProblem is null)
            return MoreWaits;
        var (answered, total) = MoreCounts(screen, draft);
        return total == 0 ? "Nothing else to answer" : $"{answered} of {total} answered · {Optional}";
    }

    /// <summary>Step 4's facts counted (MoreLine's numbers): answered, and in all, from the one list the step draws
    /// (<see cref="MoreFacts.Asked"/>).</summary>
    private static (int Answered, int Total) MoreCounts(SetupScreen screen, SetupDraft? draft)
    {
        var four = MoreFacts.Asked(screen, draft);
        return (four.Answered(draft), four.Total);
    }

    /// <summary>Said after step 4's count (the design pass, screen 6: "2 of 94 answered · optional"): its facts are never
    /// needed to check, so a low count never reads as overdue.</summary>
    public const string Optional = "optional";

    // ---- the summary rows' dots (the design pass, screen 6: "A dot per row: filled = done, hollow = partly; neutral
    // colours, never a pass mark"). Done is the form's own bookkeeping, never a result: a step done says nothing passes.

    /// <summary>Step 1 done: an address given and every one of its facts set (a doubted district is not set: SetupSteps).</summary>
    public static bool ProjectDone(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var address = screen.Fields.FirstOrDefault(f => f.Mark == Marks.Address) is { } a ? Held(a, draft) : null;
        return (address ?? screen.ProjectAddress) is { Length: > 0 } && SetupSteps.Of(screen, draft).Where(SetupSteps.IsFact).All(x => x.Done);
    }

    /// <summary>Step 2 done: the books are listed, the edition is one Gordium checks, and a book that applies is ticked:
    /// the same books its line names (<see cref="BooksLine"/>; review round 4 of #569: a dot filled beside "None ticked
    /// that applies").</summary>
    public static bool BooksDone(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Codes is not null && !screen.Edition.Blocked && CodeBookTicks.Books(screen).Count > 0
               && Checked(screen, CodeBookRows.Of(screen, draft ?? new SetupDraft())).Count > 0;
    }

    /// <summary>Step 3 done: rooms drawn, none Gordium can't read, every room's sleeping room answer set, and every list set.</summary>
    public static bool RoomsDone(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        // a room Gordium can't read keeps step 3 open: only fixing it in Revit settles it (GOD-221)
        return screen.Rooms.Count > 0 && screen.RoomsNotRead.Count == 0 && RoomsMarks.SleepingDone(screen.Rooms, draft)
               && RoomsMarks.Marks(screen).All(l => l.Done);
    }

    /// <summary>Step 4 done: every fact it counts answered (none left blank); else partly, which is fine: it is optional.</summary>
    public static bool MoreDone(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Codes is null && screen.CodesProblem is null)
            return false;                                   // not counted yet (MoreWaits): never done
        var (answered, total) = MoreCounts(screen, draft);
        return answered == total;
    }

    /// <summary>Step 4's summary line until the list of code books is known (<see cref="MoreLine"/>).</summary>
    public const string MoreWaits = "Counted once the code books are listed";

    /// <summary>What the code books rest on, as the form holds it now: every fact the code choice reads
    /// (<see cref="GoverningCode.StaleFacts"/>) and the books ticked. Confirmed under this, a change to any of them asks
    /// again.</summary>
    public static string Basis(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var facts = GoverningCode.StaleFacts.Select(m => screen.Fields.FirstOrDefault(f => f.Mark == m) is { } f
            ? Held(f, draft) ?? "" : draft?.Chosen(m) ?? "");
        var books = CodeBookTicks.Ticked(screen, draft ?? new SetupDraft()).Order(StringComparer.Ordinal);
        return string.Join("\u001f", facts) + "\u001e" + string.Join("\u001f", books);
    }

    /// <summary>The open set's key for the code books confirmed with the facts as they are now.</summary>
    public static string ConfirmedKey(SetupScreen screen, SetupDraft? draft) => ConfirmedPrefix + Basis(screen, draft);

    /// <summary>Whether the code books row is highlighted, to confirm again before the next check: the project was checked
    /// before (<see cref="SetupScreen.CheckedBefore"/>: a first setup walks through the books in order), a fact the code
    /// choice reads changed since (in Revit, or chosen here and not saved), and the books haven't been confirmed (Continue
    /// on the code books step) with the facts as they are now.</summary>
    public static bool BooksNeedConfirm(SetupScreen screen, SetupDraft? draft, IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(open);
        // chosen here and different from what Project Information holds (SetupDraft.Changes: the same value chosen again,
        // or an unchanged answer given on step 4, changes nothing: review round 1 of part 1)
        var changed = screen.CheckedBefore && (screen.DecidingChangedSince || draft is not null && GoverningCode.StaleFacts.Any(m =>
            screen.Fields.FirstOrDefault(f => f.Mark == m) is { } f ? draft.Changes(f) : draft.Chose(m)));
        return changed && !open.Contains(ConfirmedKey(screen, draft));
    }
}

/// <summary>Where an answer on the Setup form came from, said in a small chip beside it (GOD-21: every value Gordium
/// found is shown with its source; a value typed or chosen by hand has none). Only while the value chosen is still the
/// one that came from there (<see cref="SetupDraft.SourceOf"/>), and only until Save (Project Information then holds it).</summary>
public static class SetupSources
{
    /// <summary>A suggestion with no more particular source.</summary>
    public const string Suggested = "Suggested by Gordium";

    /// <summary>The occupancy group from the use (<see cref="GroupSuggestion"/>: the Building Code names that use in one group).</summary>
    public const string Use = "From the use";

    /// <summary>The source the form's chip says beside <paramref name="mark"/>'s value (<see cref="SetupDraft.SourceOf"/>),
    /// or null. "From the use" only while the groups are what the use now chosen suggests (<see cref="GroupSuggestion"/>)
    /// and don't wait to be confirmed for it (<see cref="GroupsFollowUse.Stale"/>): never beside groups that came from an
    /// earlier use (GOD-64 live re-check: R-2 from a multiple family dwelling read as Gordium's suggestion for a bed and
    /// breakfast; review: kept with "Keep these groups", it came back).</summary>
    public static string? Shown(SetupScreen screen, SetupDraft draft, MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(mark);
        var source = draft.SourceOf(mark);
        if (mark != Marks.OccupancyGroups || source != Use)
            return source;
        var use = draft.Chosen(Marks.Use) ?? screen.Fields.FirstOrDefault(f => f.Mark == Marks.Use)?.Current;
        return GroupsFollowUse.Stale(screen, draft) is null && GroupSuggestion.For(use)?.Group == draft.Chosen(mark) ? source : null;
    }

    /// <summary>The stories from the model's levels (<see cref="StoryCount"/>).</summary>
    public const string Levels = "From the model's levels";

    /// <summary>What the model shows, taken on the building checklist.</summary>
    public const string Model = "From the model";

    /// <summary>A found fact whose map the lookup didn't name.</summary>
    public const string Lookup = "From the address lookup";

    /// <summary>The lookup's name for each fact it offers (<see cref="AddressFinding.Offers"/>), by the fact's mark.</summary>
    private static string? FactName(MarkDefinition mark) =>
        mark == Marks.Zone ? "zone" : mark == Marks.CornerLot ? "corner_lot" : null;

    /// <summary>The source of <paramref name="mark"/>'s value in <paramref name="finding"/>: the map the lookup names for
    /// it ("From City of Ithaca zoning map, used live"), else <see cref="Lookup"/>.</summary>
    public static string Found(AddressFinding finding, MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(mark);
        return FactName(mark) is { } name && finding.Sources.TryGetValue(name, out var s) && s.Length > 0 ? "From " + s : Lookup;
    }

    /// <summary>The one line a Look up found, under the address: the place, the district and the corner lot, each only
    /// when the lookup stands by it (<see cref="AddressFinding.Sure"/>), joined by " · "; null when it found none of them
    /// (its own lines say why). The place only where the lookup stands by the address it found it at (as
    /// SetupScreen's place is taken); the district only with zoning checked (<paramref name="zoning"/>: zoning unticked,
    /// no district is offered).</summary>
    public static string? FoundLine(AddressFinding finding, string? placeName, bool zoning = true)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (!finding.Found)
            return null;
        var parts = new List<string>();
        foreach (var (_, words) in Said(finding, placeName, zoning))
            parts.Add(words);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>What the found line says, each with the lookup's name for its fact: the place (where the lookup stands
    /// by the address it found it at, as <see cref="SetupFacts"/> takes the place: its status "suggested"), the district
    /// (with zoning ticked), the corner lot.</summary>
    private static IEnumerable<(string Fact, string Words)> Said(AddressFinding finding, string? placeName, bool zoning)
    {
        if (finding.Place is not null && finding.Statuses.TryGetValue("address", out var a) && a == "suggested"
            && !string.IsNullOrWhiteSpace(placeName))
            yield return ("address", placeName);
        if (zoning && finding.Zone is { } zone && finding.Sure("zone"))
            yield return ("zone", "district " + zone);
        if (finding.CornerLot is { } corner && finding.Sure("corner_lot"))
            yield return ("corner_lot", corner == "yes" ? "a corner lot" : "not a corner lot");
    }

    /// <summary>The found line's chip: the one source of what it says by name ("From City of Ithaca zoning map, used
    /// live"), "From N maps" for several (each named on its hover, <see cref="AddressFinding.SourcesLine"/>), or
    /// <see cref="Lookup"/>. Only the facts the line says count (the address the place was found at, the district, the
    /// corner lot), never the lot's area or parcel.</summary>
    public static string FoundChip(AddressFinding finding, string? placeName = null, bool zoning = true)
    {
        ArgumentNullException.ThrowIfNull(finding);
        var sources = Said(finding, placeName, zoning).Select(x => finding.Sources.TryGetValue(x.Fact, out var s) ? s : "").Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        return sources.Count switch
        {
            0 => Lookup,
            1 => "From " + sources[0],
            var n => $"From {n.ToString(System.Globalization.CultureInfo.InvariantCulture)} maps",
        };
    }
}

/// <summary>Screen 1 as Ben approved it in his live walkthrough (2026-12-19): what the address lookup found said in one
/// line; a found fact the lookup stands by filled in by itself (chosen in the draft with its source's chip, written only
/// on Save, as every choice), one it isn't sure of asked on its own row, never filled; the zoning and building rows
/// greyed until the lookup has answered (or failed, so the architect types them); Continue greyed until every answer on
/// the screen is in, the footer naming what is missing. A blank still never passes: these decide only what the form
/// shows and when Continue opens.</summary>
public static class ScreenOne
{
    /// <summary>The address the form holds now: the one typed or chosen, else Gordium's saved one, else Revit's.</summary>
    public static string? AddressNow(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var held = screen.Fields.FirstOrDefault(f => f.Mark == Marks.Address)?.Current;
        return draft.Chosen(Marks.Address) is { } typed ? typed : held ?? screen.ProjectAddress;
    }

    /// <summary>Whether the lookup has answered for the address the form holds (found it, or failed: the rows then open so
    /// the architect types the answers), or, with no lookup this session, the address the project holds, unchanged, is
    /// already placed by a lookup of it (its saved place: SetupFacts.PlaceAt, never the worker's options, which may place
    /// it by the address's words). An
    /// address typed and not looked up, or one never placed, is not settled: Look up first.</summary>
    public static bool Settled(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var field = screen.Fields.FirstOrDefault(f => f.Mark == Marks.Address);
        if (field is null || !ZoningSwitch.On)
            return true;                                   // no address asked, or zoning off (no Look up): nothing to wait for
        var now = AddressNow(screen, draft);
        if (string.IsNullOrWhiteSpace(now))
            return false;
        if (screen.Lookup is { } lookup && SetupFacts.LookupFor(lookup, now))
            return !lookup.Running;
        // a place saved for this very address (SavedPlace: only a lookup of it saves one, outside included), never the
        // worker's options' place, which may come from the address's words alone (review: "NY 14850" placed New York State)
        return !draft.Changes(field) && SetupFacts.PlaceAt(draft, screen.PlaceHeld, now) is not null;
    }

    /// <summary>The found facts the lookup stands by (<see cref="AddressFinding.Offers"/>: <see cref="AddressFinding.Sure"/>,
    /// a district Gordium has rules for, zoning ticked) that nothing holds yet (no choice, no value in the model), each
    /// with its source: filled in by itself. Never a fact the lookup doubts, never over a value held or chosen.</summary>
    public static IReadOnlyList<(MarkDefinition Mark, string Value, string Source)> Fills(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (screen.Lookup is not { Finding: { Found: true } found } lookup || !SetupFacts.LookupFor(lookup, AddressNow(screen, draft)))
            return [];
        return found.Offers(screen.ZoningLeftOut ? null : screen.Zones)
                    .Where(o => draft.Chosen(o.Mark) is null
                                && screen.Fields.FirstOrDefault(f => f.Mark == o.Mark) is var held
                                && (held is null || held.Current is null && held.Problem is null))   // never over text it can't read
                    .Select(o => (o.Mark, o.Value, SetupSources.Found(found, o.Mark))).ToList();
    }

    /// <summary>The district the map shows that is not filled in by itself, asked on its own row: the lookup not sure of
    /// it ("Map shows CBD-60, not sure. Accept?"), or the model holding another ("Map shows R-1b; the project holds R-2.
    /// Accept?"). Null when there is none to ask, or the district shown is already the map's.</summary>
    public static (string Value, string Words, string Source)? ZoneAsk(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (screen.ZoningLeftOut || screen.Zones is not { } zones
            || screen.Lookup is not { Finding: { Found: true, Zone: { } zone } found } lookup || !SetupFacts.LookupFor(lookup, AddressNow(screen, draft))
            || !zones.Contains(zone))
            return null;
        var shown = draft.Chosen(Marks.Zone) ?? screen.Fields.FirstOrDefault(f => f.Mark == Marks.Zone)?.Current;
        if (shown == zone)
            return null;
        var source = SetupSources.Found(found, Marks.Zone);
        if (!found.Sure("zone"))
            // nothing shown yet, or the map's own district shown: the district field itself says the doubt (Doubt)
            return shown is null ? null : (zone, $"Map shows {zone}, not sure. Accept?", source);
        return shown is null ? null : (zone, $"Map shows {zone}; the project holds {shown}. Accept?", source);
    }

    /// <summary>A district the address lookup isn't sure of (its zone's status not "suggested": part of the lot off the
    /// map, a rezoning that may not be on it...), said on the district field itself until the architect confirms it or
    /// changes it (GOD-21 walkthrough, 2026-12-19: the doubt sat in a closed "3 things to review" fold while the field
    /// showed the district as found "used live"). <see cref="ZoneDoubt.Shown"/>: the field shows that very district (held
    /// in the project, or chosen in the form): until confirmed it is no answer, so the zoning step is not done and no
    /// check is sent on it (SetupSteps.Of, SetupGate.NeverSent). Null when there is no doubt to say: zoning left out, no
    /// lookup for the address the form holds, the lookup sure of the district or naming none, another district shown
    /// (the architect's own), or the district confirmed or picked by hand (<see cref="SetupDraft.ZoneConfirmed"/>).</summary>
    public static ZoneDoubt? Doubt(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        draft ??= new SetupDraft();
        if (screen.ZoningLeftOut
            || screen.Lookup is not { Finding: { Found: true, Zone: { } zone } found } lookup || found.Sure("zone")
            || !SetupFacts.LookupFor(lookup, AddressNow(screen, draft)))
            return null;
        var field = screen.Fields.FirstOrDefault(f => f.Mark == Marks.Zone);
        if (field is null || draft.ZoneConfirmed(zone))
            return null;
        var shown = draft.Chosen(Marks.Zone) ?? field.Current;
        // another district shown is the architect's own answer (ZoneAsk offers the map's beside it); nothing shown, the
        // map's district is offered to confirm only where Gordium has its rules (never an unknown district chosen)
        if (shown is not null && shown != zone || shown is null && screen.Zones?.Contains(zone) != true)
            return null;
        var why = found.Reasons.TryGetValue("zone", out var r) ? r : null;
        return new ZoneDoubt(zone, shown is not null, shown is not null ? DoubtWords : $"{DoubtStart} (the map shows {zone}): confirm or change.", why);
    }

    /// <summary>Whether a check rests on a district the lookup doubts and the architect hasn't confirmed: the district and
    /// address the check itself sent (<paramref name="sent"/>, recorded as it was sent), compared with the lookup; nothing
    /// is worked out again from the form (Ben, 2026-12-20: review rounds 5 to 9 of #542 each found a way a district worked
    /// out from the form's address, ticks or options disagreed with the one the check sent). A district picked by hand
    /// confirms only itself (<see cref="SetupDraft.ZoneConfirmed"/>).</summary>
    public static bool SentDoubted(AddressLookupState? lookup, SentDistrict? sent, SetupDraft? draft) =>
        sent is { Zone: { } zone } && lookup is { Finding: { Found: true, Zone: { } doubted } found } && !found.Sure("zone")
        && doubted == zone && SetupFacts.LookupFor(lookup, sent.Address) && !(draft ?? new SetupDraft()).ZoneConfirmed(zone);

    /// <summary>The district field's Confirm (the architect's click): the district the lookup doubts (<see cref="Doubt"/>,
    /// only while it is <paramref name="zone"/>, the one the button named) chosen with its map's source where the field
    /// doesn't show it yet, and confirmed. Nothing is written until Save. Returns whether it confirmed.</summary>
    public static bool Confirm(SetupScreen screen, SetupDraft draft, string zone)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        if (Doubt(screen, draft) is not { } doubt || doubt.Zone != zone || screen.Lookup?.Finding is not { } found)
            return false;
        if (!doubt.Shown)
            draft.Choose(Marks.Zone, zone, SetupSources.Found(found, Marks.Zone));
        draft.ConfirmZone(zone);
        return true;
    }

    /// <summary>The district field's words while the lookup isn't sure of the district it shows.</summary>
    public const string DoubtWords = DoubtStart + ": confirm or change.";

    /// <summary>The words over results checked before a Look up that doubts the district they were checked on (merge of
    /// #541: its Results tab shows the kept results again; never as current while the district they rest on is in doubt).</summary>
    public static string DoubtedSince(DateTime checkedAt) =>
        $"Gordium isn't sure of the district since this check ({checkedAt:HH:mm}): confirm or change it in Project details, then {CheckWords.RunAgain}.";

    /// <summary>The district's source chip while its doubt is said on the field: the map named, never "used live" beside
    /// "Gordium isn't sure of the district" (GOD-21 walkthrough, 05_step1_review: the chip read as the district in use).
    /// The source's first part (the map's name) with ", not sure"; any other chip unchanged.</summary>
    public static string ChipWords(string source, ZoneDoubt? doubt)
    {
        ArgumentNullException.ThrowIfNull(source);
        return doubt is { Shown: true } ? source.Split(',')[0].TrimEnd() + ", not sure" : source;
    }

    private const string DoubtStart = "Gordium isn't sure of the district";

    /// <summary>The footer while the district shown waits to be confirmed or changed.</summary>
    public const string ConfirmZoneFirst = "Confirm or change the zoning district to continue.";

    /// <summary>The short words for each screen 1 answer still missing, in the form's order ("stories", "sprinklers").</summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<SetupTask> live, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(live);
        var words = new List<string>();
        foreach (var s in live.Where(s => SetupSteps.IsFact(s) && s.Field is { } f && f.Mark != Marks.Address))
        {
            if (!SetupSteps.Done(s.Field!, draft))
                words.Add(Short(s.Field!.Mark));
            if (s.Second is { } second && !SetupSteps.Done(second, draft))
                words.Add(Short(second.Mark));
        }
        return words;
    }

    private static string Short(MarkDefinition m) =>
        m == Marks.Zone ? "zoning district" : m == Marks.Use ? "use" : m == Marks.OccupancyGroups ? "occupancy groups"
        : m == Marks.StoriesAboveGradePlane ? "stories" : m == Marks.SprinklerSystem ? "sprinklers"
        : m == Marks.ProjectWork ? "new or existing" : SetupSteps.Title(m, m.Name).ToLowerInvariant();

    /// <summary>What screen 1's Continue waits for, said under it; null once every answer is in (Continue opens).</summary>
    public static string? ContinueWaits(SetupScreen screen, SetupDraft draft, IReadOnlyList<SetupTask> live)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (SetupSteps.AddressMissing(live))
            return PaneWords.NoAddress;
        if (!Settled(screen, draft))
            return LookUpFirst;
        var missing = Missing(live, draft);
        // a number box emptied over a held value said first, as it is typed (the final pass's review round: never only
        // after a refused Save), as the check's footer says it
        var emptied = string.Concat(screen.Fields.Where(draft.Emptied).Select(f => SetupDraft.EmptiedShort(f) + " "));
        // a district the lookup isn't sure of, shown and not confirmed: never an answer (Doubt)
        if (Doubt(screen, draft) is { Shown: true })
            return missing.Count == 0 ? emptied + ConfirmZoneFirst
                : $"{emptied}Confirm or change the zoning district, and answer {PaneWords.And(missing)} to continue.";
        return missing.Count == 0 ? null : $"{emptied}Answer {PaneWords.And(missing)} to continue.";
    }

    /// <summary>The footer while an address is typed but not looked up yet.</summary>
    public const string LookUpFirst = "Look up the address to continue.";

    /// <summary>The found line: "Found 109 E Seneca St · CBD-60", the street address as the State's geocoder writes it
    /// (up to its first comma), the district only where the lookup stands by it and zoning is ticked; null when nothing
    /// was found.</summary>
    public static string? FoundShort(AddressFinding finding, bool zoning)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (!finding.Found)
            return null;
        // the address said as found only where the lookup stands by it; doubted, said so on the line itself (review)
        var parts = new List<string> { finding.Address is { } a ? "Found " + a.Split(',')[0].Trim() + (finding.Sure("address") ? "" : " (not sure)") : "Found the lot" };
        if (zoning && finding.Zone is { } zone && finding.Sure("zone"))
            parts.Add(zone);
        return string.Join(" · ", parts);
    }

    /// <summary>The lines to review, folded under one amber line ("2 things to review"): every line the
    /// lookup doubts or asks, kept, none dropped; but the one the district field itself says (<paramref name="onField"/>:
    /// <see cref="Doubt"/> shown there), never said twice.</summary>
    public static IReadOnlyList<string> ToCheck(AddressFinding finding, ZoneDoubt? onField = null)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (!finding.Found)
            return [];
        var said = onField is not null && onField.Zone == finding.Zone ? finding.ZoneUnsureLine : null;
        return finding.Lines.Where(l => l.Doubt && l.Words != said).Select(l => l.Words).ToList();
    }

    /// <summary>The fold's line: "1 thing to review", "3 things to review" (Ben, 2026-12-19: the results' "Check by hand"
    /// is another thing, a rule's status).</summary>
    public static string ToCheckLine(int n) => n == 1 ? "1 thing to review" : $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} things to review";
}

/// <summary>A district the address lookup isn't sure of, said on the district field (<see cref="ScreenOne.Doubt"/>).</summary>
/// <param name="Zone">The district the map shows.</param>
/// <param name="Shown">Whether the field shows that district now (held or chosen): then it waits for Confirm or a change,
/// and nothing is checked on it; false: nothing is shown, and Confirm chooses it.</param>
/// <param name="Words">What the field says ("Gordium isn't sure of the district: confirm or change.").</param>
/// <param name="Why">The lookup's reason for its doubt, or null.</param>
public sealed record ZoneDoubt(string Zone, bool Shown, string Words, string? Why);

/// <summary>The address and district a check sent (its request's lot facts, "address" and "zone"; null where it sent none:
/// a place with no zoning, or zoning unticked, sends no district). Recorded as it is sent, so the results it gives are
/// judged against what was checked, never against the form.</summary>
public sealed record SentDistrict(string? Address, string? Zone)
{
    /// <summary>What a request's lot facts sent.</summary>
    public static SentDistrict Of(System.Text.Json.Nodes.JsonObject facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new(facts["address"]?.GetValue<string>(), facts["zone"]?.GetValue<string>());
    }
}
