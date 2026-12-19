namespace Gordium.Revit.Reading;

// Setup as a guided flow of four screens (Linear GOD-21; Ben approved the design on 2026-12-19, docs/decisions/
// 2026-12-19_setup_flow.md): The project, Code books, Rooms & marks, More facts, and, for a project already set up, one
// summary screen. Revit-free: each screen's name, question and summary line are decided here and tested; the Revit layer
// only draws them. Nothing here writes, and nothing decides a result: the lines only say what the form holds.

/// <summary>A screen of the Setup flow: the four steps, in order, and the summary a project already set up opens on.</summary>
public enum SetupPage
{
    /// <summary>One row per step with its answers and an Edit link (a project already set up).</summary>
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

    /// <summary>Kept beside a step's key while it was opened by the summary's Edit: Back and Continue return there.</summary>
    public const string FromSummaryKey = "tab:from_summary";

    /// <summary>A step's name: "The project", "Code books", "Rooms &amp; marks", "More facts" ("Setup" for the summary).</summary>
    public static string Name(SetupPage page) => page switch
    {
        SetupPage.Project => "The project",
        SetupPage.CodeBooks => "Code books",
        SetupPage.Rooms => "Rooms & marks",
        SetupPage.MoreFacts => "More facts",
        _ => "Setup",
    };

    /// <summary>A step's one question, in large type under its name.</summary>
    public static string Question(SetupPage page) => page switch
    {
        SetupPage.Project => "Where is it, and what is it?",
        SetupPage.CodeBooks => "Which codes apply",
        SetupPage.Rooms => "Which rooms are for sleeping?",
        SetupPage.MoreFacts => "More facts",
        _ => "Setup",
    };

    /// <summary>The line over the question: "Step 1 of 4 · The project" (the summary: "Setup").</summary>
    public static string StepWords(SetupPage page) =>
        page == SetupPage.Summary ? Name(page) : $"Step {(int)page} of {Count} · {Name(page)}";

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

    /// <summary>Whether the step shown was opened by the summary's Edit.</summary>
    public static bool FromSummary(IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        return open.Contains(FromSummaryKey) && !open.Contains(SummaryKey);
    }

    /// <summary>Keeps <paramref name="page"/> as the screen shown: every other screen's key taken out, so one at most is
    /// kept; <paramref name="fromSummary"/>: opened by the summary's Edit.</summary>
    public static void Show(ISet<string> open, SetupPage page, bool fromSummary = false)
    {
        ArgumentNullException.ThrowIfNull(open);
        foreach (var k in Keys)
            open.Remove(k);
        open.Remove(FromSummaryKey);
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

    /// <summary>A fact as the form holds it: chosen and not saved, else saved; null when blank.</summary>
    private static string? Held(SetupField f, SetupDraft? draft) =>
        (draft?.Chosen(f.Mark) ?? f.CurrentChoice?.Value ?? f.Current) is { } v && v.Trim().Length > 0 ? v.Trim() : null;

    /// <summary>A choice's label ("Multiple family dwelling"), or the value itself.</summary>
    private static string Label(SetupField f, string value) => f.Choices.FirstOrDefault(c => c.Value == value)?.Label ?? value;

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
        var blank = facts.Count(x => !x.Done);
        if (blank > 0)
            parts.Add($"{blank} of {facts.Count} facts blank");
        return string.Join(" · ", parts);
    }

    /// <summary>Step 2's line: the books ticked, by title, or why none is listed yet.</summary>
    public static string BooksLine(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (screen.Codes is null)
            return "Listed once Gordium's checker has started";
        var books = CodeBookTicks.Books(screen);
        if (books.Count == 0)
            return screen.Codes.Any(c => c.Checks) ? "Known once the address places the project" : "Gordium checks none of the codes here yet";
        var ticked = CodeBookTicks.Ticked(screen, draft ?? new SetupDraft());
        var titles = books.Where(b => ticked.Contains(b.Key!)).Select(b => b.Title).ToList();
        return titles.Count == 0 ? "None ticked" : string.Join(" · ", titles);
    }

    /// <summary>Step 3's line: the sleeping rooms ticked, and the marks inside the building set.</summary>
    public static string RoomsLine(SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var parts = new List<string>
        {
            screen.Rooms.Count == 0 ? "No rooms drawn yet"
                : $"{screen.Rooms.Count(r => r.Ticked)} of {screen.Rooms.Count} rooms ticked as sleeping rooms",
        };
        var lines = SetupSteps.MoreLines(screen);
        if (lines.Count > 0)
            parts.Add($"{lines.Count(l => l.Done)} of {lines.Count} marks set");
        return string.Join(" · ", parts);
    }

    /// <summary>Step 4's line: how many of the facts it shows are answered ("3 of 17 answered"); the facts that decide the
    /// code are asked under the code books (MoreFactsStep leaves them out of its fold), so not counted here.</summary>
    public static string MoreLine(SetupScreen screen, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var deciding = screen.Governing?.Deciding ?? [];
        var fields = SetupSteps.MoreFields(screen).Where(f => !deciding.Contains(f.Mark)).Concat(SetupSteps.OffTopicFields(screen))
                               .Concat(BuildingChecklist.Items(screen).Select(i => i.Field))
                               .DistinctBy(f => f.Mark.Guid).ToList();
        return fields.Count == 0 ? "Nothing else to answer" : $"{fields.Count(f => Held(f, draft) is not null)} of {fields.Count} answered";
    }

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

    /// <summary>Whether the code books row is highlighted, to confirm again before the next check: a fact the code choice
    /// reads changed since the last check (in Revit, or chosen here and not saved), and the books haven't been
    /// confirmed (Continue on the code books step) with the facts as they are now.</summary>
    public static bool BooksNeedConfirm(SetupScreen screen, SetupDraft? draft, IReadOnlyCollection<string> open)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(open);
        var changed = screen.DecidingChangedSince || draft is not null && GoverningCode.StaleFacts.Any(draft.Chose);
        return changed && !open.Contains(ConfirmedKey(screen, draft));
    }
}
