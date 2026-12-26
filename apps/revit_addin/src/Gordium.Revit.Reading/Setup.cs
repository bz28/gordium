using System.Globalization;
using System.Text.RegularExpressions;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// The Setup form (docs/decisions/2026-11-22_setup_form.md; design pass pieces 7 and 9 merged): when Check project finds
// facts the check needs missing, the panel shows one form where the architect states them, instead of "Nothing was
// checked: fill these in first" and the Mark facts dialog. Every decision is here, without Revit: which facts the form
// lists (whatever Marks.All binds to Project Information: data, so a mark added there appears with no change here),
// each field's kind and its allowed values (the rulebooks' districts, Gordium's use words), the interior facts as a
// checklist with counts, the suggestions and what each is based on, which facts are needed before the check runs by
// itself, and the words by building type. The Revit layer only reads the marks, shows this, and writes what the
// architect chose (one transaction per Save or accept). Nothing here writes, and nothing is ever written that the
// architect didn't choose: a suggestion is data until the architect's click accepts it, a blank stays blank.

/// <summary>How a project fact is entered in the form.</summary>
public enum FieldKind
{
    /// <summary>One of a known list (a dropdown): the zone, the use, the ground's markers.</summary>
    Choice,

    /// <summary>Yes or No (two toggles; neither pressed is not stated).</summary>
    YesNo,

    /// <summary>A whole number (the stories).</summary>
    Number,

    /// <summary>A length, as typed in the project's length units (a decimal number, 0 or more: the distance from a
    /// stream), never rounded; saved in feet, so Revit shows the same length.</summary>
    Feet,

    /// <summary>The street edge: picked on the plan by a click (the check's own street pick), never typed.</summary>
    StreetPick,

    /// <summary>Text with no known list (a mark whose words Gordium doesn't list yet).</summary>
    Text,
}

/// <summary>One choice of a <see cref="FieldKind.Choice"/> field: the word written to the mark, and its label.</summary>
public sealed record FieldChoice(string Value, string Label)
{
    /// <summary>The choice's plain name, without the notes the dropdown adds to its label (a use's zoning note: "(Not
    /// permitted by right in B-2a: …)", "— not allowed in R-1a"): what a sentence naming it says (GOD-64 live eval: the
    /// groups' confirm line repeated the whole zoning note). The label itself when the choice has no note. Taken from the
    /// label only when the choice is made: a copy <c>with { Label = … }</c> keeps the old name (set Name too).</summary>
    public string Name { get; init; } = Label;
}

/// <summary>One project fact in the form: a mark on Project Information, how it is entered, its allowed values, what it
/// holds now, and the law it answers (the mark's own tooltip, in the building's words).</summary>
/// <param name="Mark">The mark it reads and writes.</param>
/// <param name="Label">Its name in the form ("Zone", "This building has no stairs").</param>
/// <param name="Kind">How it is entered.</param>
/// <param name="Group">The form's heading it sits under.</param>
/// <param name="Required">The check sends nothing without it (host_core.facts.REQUIRED; ProjectFacts.Read).</param>
/// <param name="Choices">The allowed values (Choice fields; Yes/No for YesNo), else empty.</param>
/// <param name="Current">What the mark holds now, as the form writes it (the word, "Yes" or "No", the number), or null
/// when not stated.</param>
/// <param name="Law">The law it answers: the mark's description, in the building's words.</param>
/// <param name="Problem">Why what it holds can't be used (a word not in the list, a count under 1), or null.</param>
public sealed record SetupField(MarkDefinition Mark, string Label, FieldKind Kind, string Group, bool Required,
                                IReadOnlyList<FieldChoice> Choices, string? Current, string Law, string? Problem)
{
    /// <summary>Stated, and usable.</summary>
    public bool IsSet => Current is not null && Problem is null;

    /// <summary>For a length field: the unit it is shown and typed in (the project's, as Revit's dialogs show it).</summary>
    public LengthUnit LengthUnit { get; init; } = LengthUnits.Feet;

    /// <summary>The use asked where no zoning district is (a place whose zoning Gordium doesn't check: the address decides,
    /// #456): said in the building code's words, never the zoning chart's (<see cref="SetupFacts.WithoutDistrict"/>).</summary>
    public bool NoZoning { get; init; }

    /// <summary>For a length field: the feet the mark holds, exactly (null when blank).</summary>
    public double? HeldFeet { get; init; }

    /// <summary>A choice of several at once (the occupancy groups: a mixed building has more than one): the mark holds
    /// them as one text, comma separated (<see cref="OccupancyGroupWords.Join"/>), and the form ticks each; never read
    /// as one of its choices unless it holds exactly that one.</summary>
    public bool Many { get; init; }

    /// <summary>A building fact the last check said settles only results of topics (check sets) that are off: the form
    /// folds it under "N more for topics that are off", never drops it (SetupSettles.OffTopic;
    /// docs/decisions/2026-12-04_check_first_topics.md). Never a required, always-asked or stated fact.</summary>
    public bool OffTopic { get; init; }

    /// <summary>The label of what it holds now (a use's name, not its word), or null.</summary>
    public string? CurrentLabel => Current is null ? null : CurrentChoice?.Label ?? Current;

    /// <summary>The choice the check reads what the mark holds as (SetupFacts.Reads, the one matcher: a ground word in
    /// any case, a zone or use word for word), or null: what the form shows selected.</summary>
    public FieldChoice? CurrentChoice => Current is null ? null : Choices.FirstOrDefault(c => SetupFacts.Reads(Mark, Current, [c]));

    /// <summary>The choice a list shows selected: the architect's <paramref name="chosen"/>, else what the check reads the
    /// mark as (<see cref="CurrentChoice"/>); -1 for none. Never the mark's raw text: "(leave blank)" typed in Revit is
    /// the not-stated choice's value, and shown selected beside its problem, choosing it again changed nothing (review
    /// round 2 of #493's eval fixes). The Setup form's and the pane's lists both use it.</summary>
    public int SelectedIndex(string? chosen)
    {
        var value = chosen ?? CurrentChoice?.Value;
        return value is null ? -1 : Choices.ToList().FindIndex(c => c.Value == value);
    }
}

/// <summary>A window's or door's rooms on each side and its level (FamilyInstance.FromRoom / ToRoom in the phase checked,
/// its LevelId): what the escape-opening and exit-door suggestions are based on. Read by the Revit layer; never sent.</summary>
public sealed record OpeningSides(string Id, string? FromRoom, string? ToRoom, string? LevelId, string? LevelName, double? LevelElevation)
{
    /// <summary>Why the one room Revit gives it isn't known to be its room (<see cref="InteriorReader.RoomsUnsure"/>: it
    /// doesn't stand beside that room alone in its wall), or null: then it serves no room here, as the checker counts it
    /// (GOD-220: Setup credited a window the checker said was no room's).</summary>
    public string? RoomUnsure { get; init; }

    /// <summary>With <see cref="RoomUnsure"/>, the rooms it may be the escape opening of (the check's
    /// <c>room_candidates</c>), or null: any room.</summary>
    public IReadOnlyList<string>? MayBeIn { get; init; }
}

/// <summary>One suggestion: a value Gordium proposes for one mark on one element (or type), and what it is based on.
/// Only shown; written only when the architect accepts it (<see cref="SetupWrites.Accept"/>).</summary>
/// <param name="Element">The element's UniqueId, or its type's when <paramref name="OnType"/>.</param>
/// <param name="OnType">A type mark: set once on the type.</param>
/// <param name="Mark">Which mark.</param>
/// <param name="Value">The value proposed, as Revit stores it.</param>
/// <param name="Words">The value in words ("Yes", "Casement").</param>
/// <param name="Label">The element (or type) in the architect's words.</param>
/// <param name="Basis">What the suggestion is based on, in plain words.</param>
public sealed record Suggestion(string Element, bool OnType, MarkDefinition Mark, MarkValue Value, string Words,
                                string Label, string Basis)
{
    /// <summary>The write accepting it makes.</summary>
    public MarkWrite Write => new(Element, OnType, Mark, Value, Label);

    /// <summary>Taken from the architect's own note on it ("EGRESS": RevitNotes), not Gordium's reading of the model.</summary>
    public bool Noted { get; init; }
}

/// <summary>One fact inside the building, as one line of the checklist: how many of its elements (or types) are set,
/// the unset ones to select, why Gordium can't read it from the model, what a blank leaves, and the suggestions.</summary>
/// <param name="Key">Its id (what "Check now anyway" remembers).</param>
/// <param name="Mark">The mark it sets.</param>
/// <param name="Title">"Escape opening".</param>
/// <param name="Noun">What is counted ("windows and doors", "window and door types").</param>
/// <param name="Set">How many are set to something Gordium reads.</param>
/// <param name="Total">How many there are.</param>
/// <param name="Unset">The elements to select for it (an unset type's every instance), by UniqueId.</param>
/// <param name="PerType">Set once on each type (Edit Type in Properties), not on each element.</param>
/// <param name="Needed">The check runs by itself only once it is done (a blank one leaves a whole kind unread).</param>
/// <param name="WhyAsked">Why Gordium can't read it from the model.</param>
/// <param name="IfBlank">What a blank one leaves.</param>
/// <param name="Suggestions">What Gordium proposes, each with its basis (only for unset ones).</param>
/// <param name="Notes">More the architect should know (the makers' clear openings Gordium holds).</param>
public sealed record ChecklistLine(string Key, MarkDefinition Mark, string Title, string Noun, int Set, int Total,
                                   IReadOnlyList<string> Unset, bool PerType, bool Needed, string WhyAsked, string IfBlank,
                                   IReadOnlyList<Suggestion> Suggestions, IReadOnlyList<string> Notes)
{
    /// <summary>Nothing left to set (nothing of the kind drawn counts as done: there is nothing to set).</summary>
    public bool Done => DoneWhen ?? Set >= Total;

    /// <summary>What is not set, named one per line's own unit (a per-type line's types: "Casement 3'-0\" × 5'-0\" (12)"),
    /// listed on its page so it shows what its count counts (Revit walkthrough test16: "33 of 93" over an empty page).
    /// Empty when not named.</summary>
    public IReadOnlyList<string> UnsetNames { get; init; } = [];

    /// <summary>The tag shown beside each unset name on its page, in <see cref="UnsetNames"/>' order, null for none (the
    /// clear opening: "Test stamp", "To confirm", "Not confirmed now", "The check decides": GOD-74 live re-check). By
    /// position, never by name: two types of one name keep their own (review round 2). Empty for every other line.</summary>
    public IReadOnlyList<string?> UnsetTags { get; init; } = [];

    /// <summary>Where each set one's value came from, one line each, said on the line's page after its notes, never in its
    /// card's tooltip (the clear opening: each confirmed type, who confirmed it and its Clear source; GOD-74). Empty for
    /// every other line.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>A line whose blank has its own meaning says when it is done itself (the exits: once one is marked).</summary>
    public bool? DoneWhen { get; init; }

    /// <summary>"Escape opening: 0 of 119 set" (or the line's own words).</summary>
    public string Count => CountWords ?? (Total == 0 && NotAsked == 0 ? $"{Title}: no {Noun} drawn"
        : $"{Title}: {Set} of {Total} {Noun} set" + (NotAsked > 0 ? $"; {NotAsked} not asked" : ""));

    /// <summary>How many of the kind need no mark (the escape and exit lines: MootMarks), said beside the count.</summary>
    public int NotAsked { get; init; }

    /// <summary>The line's own count words, or null.</summary>
    public string? CountWords { get; init; }

    /// <summary>The values saved on its elements (or types), each in words with how many hold it ("Bedroom", 21), in the
    /// order first met: only a value the mark holds, never a blank and never a suggestion (GOD-21's step 3, a set line
    /// opened). Empty when not read.</summary>
    public IReadOnlyList<(string Words, int Count)> Saved { get; init; } = [];

    /// <summary>The elements holding a saved value (a type's every instance), by UniqueId: what "Select in model" selects
    /// on a set line.</summary>
    public IReadOnlyList<string> SavedIds { get; init; } = [];

    /// <summary>A per-room Yes / No line's rooms (Can be locked, Pass through), each with what its mark holds (null: not
    /// set, or set to nothing Gordium reads): what step 3 draws as tick boxes (GOD-21 idea 2, <see cref="TickBoxes"/>).
    /// Empty for every other line.</summary>
    public IReadOnlyList<YesNoElement> YesNo { get; init; } = [];

    /// <summary>What may need one Yes among the line's elements (the flat tick lists, Ben 2026-12-20: each bedroom its
    /// escape window, each dwelling unit its exit door; every room, which are bedrooms <see cref="FlatTicks.Bedrooms"/>
    /// says): the page's header counts them, and its Save's confirmation names every one left with none ticked. Writes
    /// nothing.</summary>
    public IReadOnlyList<NeedsOne> NeedsOne { get; init; } = [];

    /// <summary>A line answered with a word per element (PickLists: How windows open, Room use, Exits, Room function).</summary>
    public IReadOnlyList<PickElement> Picks { get; init; } = [];

    /// <summary>The menus' word for "this is none" that Save writes as blank (Exits: "Not an exit"), or null.</summary>
    public string? NoneWord { get; init; }
}

/// <summary>One element of a line whose answer is a word from a list (GOD-21: How windows open, Room use, Exits, Room
/// function), for the drop-down's small menus.</summary>
/// <param name="Id">What the mark is written on: the room's or door's UniqueId, or the type's for a type's mark.</param>
/// <param name="Name">It in the architect's words.</param>
/// <param name="Group">The heading it is listed under: its level, or Windows / Doors for a type.</param>
/// <param name="Value">The word its mark holds when it is one of <paramref name="Words"/>; null for blank or a word
/// Gordium doesn't read (the checker reads both as not stated).</param>
/// <param name="Words">The words it may take, in the list's order.</param>
/// <param name="OnType">The mark is on the type.</param>
public sealed record PickElement(string Id, string Name, string Group, string? Value, IReadOnlyList<string> Words, bool OnType = false);

/// <summary>One element of a per-element Yes / No line.</summary>
/// <param name="Id">Its UniqueId.</param>
/// <param name="Name">It in the architect's words ("Bedroom 1 (101)").</param>
/// <param name="Level">Its level's name, or null.</param>
/// <param name="Value">What its mark holds: Yes, No, or null when blank (never read as No).</param>
public sealed record YesNoElement(string Id, string Name, string? Level, bool? Value)
{
    /// <summary>A window's or door's room it serves, by name (its boxes are grouped by it, not by level), or null: a room's
    /// own line, grouped by <see cref="Level"/>; "" for an opening that serves no room.</summary>
    public string? Room { get; init; }

    /// <summary>The room it serves is a sleeping room (marked, or suggested by its name or room data): listed first.</summary>
    public bool SleepingRoom { get; init; }

    /// <summary>Its size in words ("3'-0\" × 5'-0\""), or null.</summary>
    public string? Size { get; init; }

    /// <summary>A door (else a window or a room).</summary>
    public bool Door { get; init; }

    /// <summary>A window's or door's mark as the plans tag it ("WN32"), or null.</summary>
    public string? Tag { get; init; }

    /// <summary>A window's or door's heading in the flat tick list: its room's apartment ("Apartment 304"), else its
    /// room's level; "" for one that serves no room. Grouping only.</summary>
    public string? Group { get; init; }

    /// <summary>A window's or door's room as its row says it: in an apartment its own name ("Bedroom 2"), else its
    /// name and number; "" for none.</summary>
    public string? Place { get; init; }

    /// <summary>The dwelling unit its room is in, from the rooms' numbers ("304"), or null: its row says "Bedroom 2,
    /// Apt 304" (Ben, 2026-12-20).</summary>
    public string? Unit { get; init; }
}

/// <summary>One room or dwelling unit that may need one Yes among its windows or doors: a bedroom its escape window
/// (RCNYS R319.1, BCNYS 1031.2), a dwelling unit its exit door (RCNYS R318.2: <see cref="StepThreeLaw"/>). Every room is one, since the
/// architect may tick any as a sleeping room: <see cref="FlatTicks.Bedrooms"/> says which are bedrooms now.</summary>
/// <param name="Key">The room's UniqueId, or "unit:" and the unit's number.</param>
/// <param name="Name">The room or unit as the confirmation names it ("Bedroom 2", "Apartment 304").</param>
/// <param name="Group">Its apartment or level ("Apartment 304"), or "".</param>
/// <param name="Members">The UniqueIds of the windows and doors asked of it (never one not asked: MootMarks).</param>
public sealed record NeedsOne(string Key, string Name, string Group, IReadOnlyList<string> Members)
{
    /// <summary>It needs one as the model alone shows it: a dwelling unit always; a room the Sleeping rooms page ticks
    /// with no tick of the architect's (marked Yes, or blank and ticked by its name, a bed or a note). The
    /// architect's own tick there, saved or not, decides over it (<see cref="FlatTicks.Bedrooms"/>).</summary>
    public bool Taken { get; init; } = true;

    /// <summary>The windows and doors whose room isn't known that may be its (<see cref="OpeningSides.RoomUnsure"/>): one
    /// of them Yes is no escape opening of its own, but the check then needs review for it rather than failing it
    /// (GOD-220).</summary>
    public IReadOnlyList<string> Maybe { get; init; } = [];

    /// <summary>Its level as the model names it ("Level 1"), or "" (a unit's doors, a hand-built group): the escape
    /// openings page names a bedroom with none linked by it (GOD-72, <see cref="FlatTicks.Unlinked"/>).</summary>
    public string Level { get; init; } = "";
}

/// <summary>Everything the Setup form shows, made from the model's marks alone.</summary>
/// <param name="Noun">The building in words ("house", "building").</param>
/// <param name="Fields">The project facts, in the form's order.</param>
/// <param name="Lines">The checklist, needed ones first.</param>
/// <param name="FixFirst">The Rooms on the plan not read there (not enclosed, redundant) and the unplaced Rooms marked or
/// named a sleeping room, each a line: their own rules
/// and their story's escape routes need review until fixed.</param>
/// <param name="Needed">What is still needed before the check runs by itself: each field's mark name or line's key.</param>
public sealed record SetupScreen(string Noun, IReadOnlyList<SetupField> Fields, IReadOnlyList<ChecklistLine> Lines,
                                 IReadOnlyList<string> FixFirst, IReadOnlyList<string> Needed)
{
    /// <summary>Every needed fact is set: the check runs by itself.</summary>
    public bool Ready => Needed.Count == 0;

    /// <summary>The Building Code governs as far as the form can tell (<see cref="SetupSteps.BuildingCodeGoverns"/>):
    /// the occupancy group and the sprinkler system are then required steps.</summary>
    public bool BuildingCode { get; init; }

    /// <summary>A floor of rooms the last check said may stand below the ground (<see cref="Gordium.Revit.Reading.BasementShown"/>),
    /// or null: the checklist's Basements line then says it, and "None of the others" never states it none.</summary>
    public BasementShown? BasementShown { get; init; }

    /// <summary>What the last check read the model to show none of, by tick (<see cref="Gordium.Revit.Reading.NoneReadings"/>):
    /// the checklist offers each on its line, taken only by the architect's click. Empty: none read, or no check held.</summary>
    public IReadOnlyDictionary<Guid, string> NoneReadings { get; init; } = new Dictionary<Guid, string>();

    /// <summary>A Residential Code check is held: its answer's <c>setup_facts_unread</c> kept and still current (Build's
    /// <c>unread</c>, dropped the moment the form may say another code). Such a check counts no line, and the next one
    /// like it wouldn't either (<see cref="BuildingChecklist.CountsLaterWords"/>).</summary>
    public bool ResidentialHeld { get; init; }

    /// <summary>The building facts the last check took from the model (its <c>setup_facts</c> leaves them out: no answer
    /// settles a row, as a blank line the model draws one on is read Yes, design_checker/code_scope.py), shown on the
    /// checklist only for that: the line says what the model shows and that Gordium uses it, with nothing to answer
    /// (<see cref="ChecklistItem.UsesModel"/>; review of #491: Snowdon's Shafts dropped off the card after a check).</summary>
    public IReadOnlySet<string> ModelSettled { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The use the occupancy groups were last confirmed for (<see cref="Marks.GroupsSetForUse"/>), or null: none
    /// kept (a project set up before GOD-64; <see cref="GroupsFollowUse"/>).</summary>
    public string? GroupsSetFor { get; init; }

    /// <summary>The street edge kept on Project Information in words ("the south edge, 100'-0\""), when the Revit
    /// layer could say it; null otherwise.</summary>
    public string? StreetWords { get; init; }

    /// <summary>How many of Gordium's spot-grade markers the project holds, of each set (the Ground row says them:
    /// SpotGrades.State, GOD-218); none when the Revit layer didn't count them.</summary>
    public SpotCounts Spots { get; init; } = SpotCounts.None;

    /// <summary>The numbered steps (<see cref="SetupSteps.Of"/>), with the draft as it was when the screen was made.</summary>
    public IReadOnlyList<SetupTask> Steps { get; init; } = [];

    /// <summary>The place the project holds (the "Gordium: Place" mark's text; "" none): a Look up's place chosen and not
    /// saved differs from it (<see cref="SetupFacts.PlaceChanged"/>).</summary>
    public string PlaceHeld { get; init; } = "";

    /// <summary>The address the project holds (ProjectFacts.Address), or null: with the draft's, the address the place
    /// is for (SetupFacts.PlaceChanged).</summary>
    public string? AddressSaved { get; init; }

    /// <summary>The rooms of the Sleeping rooms tab, each with its tick and why (<see cref="SleepingRooms.Rows"/>).</summary>
    public IReadOnlyList<SleepingRoomRow> Rooms { get; init; } = [];

    /// <summary>The rooms the model has that Gordium can't read (not enclosed, redundant, or not placed and maybe a
    /// sleeping room: <see cref="RoomsNotRead.Of"/>): step 3's card for them, never done while any is left (GOD-221).</summary>
    public IReadOnlyList<RoomNotRead> RoomsNotRead { get; init; } = [];

    /// <summary>How many other rooms are only in schedules (<see cref="Reading.RoomsNotRead.OthersUnplaced"/>): counted on
    /// that card's page.</summary>
    public int OthersUnplaced { get; init; }

    /// <summary>Every code in force at the place's addresses, from the worker (<see cref="PlaceOptions.Codes"/>); null
    /// until it answers, or when it couldn't make the list (<see cref="CodesProblem"/>).</summary>
    public IReadOnlyList<CodeInForce>? Codes { get; init; }

    /// <summary>Why the worker couldn't make the codes list, or null.</summary>
    public string? CodesProblem { get; init; }

    /// <summary>The place the project's address is in, as the worker decided it (<see cref="PlaceOptions.Place"/>: Ben's
    /// adjustment 6), or null until it answers (an older worker: the City of Ithaca).</summary>
    public PlaceInfo? Place { get; init; }

    /// <summary>The districts Gordium has rules for (the place's options), or null until the worker answers: an address
    /// lookup's district is offered only when it is one of them.</summary>
    public IReadOnlyList<string>? Zones { get; init; }

    /// <summary>The address lookup: none yet, running, or what it found.</summary>
    public AddressLookupState? Lookup { get; init; }

    /// <summary>What the Gordium: Code books mark holds now (SavedBooks), or null: blank, every book.</summary>
    public string? BooksHeld { get; init; }

    /// <summary>Whether the code books ticked leave zoning out (<see cref="CodeBookTicks.ZoningLeftOut(RevitModel, PlaceOptions?, SetupDraft?)"/>):
    /// then no district is asked, nor offered by a Look up.</summary>
    public bool ZoningLeftOut { get; init; }

    /// <summary>Revit's own Project Address, shown in the address box while Gordium: Address is blank (null: none).</summary>
    public string? ProjectAddress { get; init; }

    /// <summary>The stories above grade plane counted from the model's levels (<see cref="StoryCount"/>), or null when
    /// the levels weren't read.</summary>
    public StoryCount? Stories { get; init; }

    /// <summary>The key <see cref="Needed"/> lists while the project is said to be under an earlier edition.</summary>
    public const string EditionKey = "code_edition";

    /// <summary>The key <see cref="Needed"/> lists while the district shown is one the address lookup isn't sure of and the
    /// architect hasn't confirmed or changed (<see cref="ScreenOne.Doubt"/>).</summary>
    public const string ZoneDoubtKey = "zone_unconfirmed";

    /// <summary>The key <see cref="Needed"/> holds while the occupancy groups held aren't confirmed for the use now
    /// (<see cref="GroupsFollowUse.Stale"/>): never sent until they are, as a doubted district (GOD-64).</summary>
    public const string GroupsStaleKey = "groups_unconfirmed";

    /// <summary>The lookup's doubt about the district, said on the district field (<see cref="ScreenOne.Doubt"/> with the
    /// draft the screen was built with), or null.</summary>
    public ZoneDoubt? ZoneDoubt { get; init; }

    /// <summary>The code that governs, its edition and the facts that decide it (<see cref="GoverningCode"/>).</summary>
    public GoverningCode? Governing { get; init; }

    /// <summary>Whether a fact the code choice reads changed in Revit since the last check decided the code (false with
    /// no check kept): the Setup summary then asks the code books to be confirmed again (<see cref="SetupSummary"/>).</summary>
    public bool DecidingChangedSince { get; init; }

    /// <summary>Whether a check of this project is kept (the code it was checked under is known): only then can the code
    /// books be asked to be confirmed again (a first setup walks through them in order).</summary>
    public bool CheckedBefore { get; init; }

    /// <summary>The edition chosen on Project Information (<see cref="Marks.CodeEdition"/>).</summary>
    public EditionChoice Edition { get; init; } = EditionChoice.InForce;

    /// <summary>The topics card the pane shows while this project's check runs (<see cref="CheckFirst.Preview"/>), or null
    /// when the worker sent no topics with its options (an older one).</summary>
    public TopicsCard? Preview { get; init; }

    /// <summary>The suggestions for the five facts (<see cref="FactSuggestions"/>), each chosen only by Accept.</summary>
    public IReadOnlyList<FactSuggestion> Suggestions { get; init; } = [];

    /// <summary>What the model shows of the building checklist's lines (plan A2: <see cref="ChecklistFromModel"/>), by mark.</summary>
    public IReadOnlyDictionary<Guid, ChecklistHint> Drawn { get; init; } = new Dictionary<Guid, ChecklistHint>();

    /// <summary>By each "has none" list tick's mark (no stairs, doors, guards), how many of its kind the model draws
    /// (<see cref="NoneTicksDrawn.Of"/>; a kind not read left out): step 4 doesn't ask a blank tick drawn against, and
    /// says a Yes drawn against (GOD-88).</summary>
    public IReadOnlyDictionary<Guid, int> NoneDrawn { get; init; } = new Dictionary<Guid, int>();

    /// <summary>How each building fact settles rules as the last check said (its
    /// <c>setup_fact_rules</c>), or null: the building checklist asks the biggest first (plan A3).</summary>
    public SettleCounts? SettleRules { get; init; }

    /// <summary>How many facts decide which laws apply: the five, or four where no zoning district is asked (a place whose
    /// zoning Gordium doesn't check: the address decides, #456; Buffalo's permit models). Never a count that grows as the
    /// form is filled. Counted from the facts the form asks (<see cref="SetupSteps.FactMarks"/>), the very list its
    /// numbered fact steps are made from, so the headline and the steps' count agree (client-model eval of 2026-12-08);
    /// five before any field is read.</summary>
    public int FactCount => Fields.Count == 0 ? 5 : SetupSteps.FactMarks(this).Count;

    /// <summary>The form's headline: "5 facts decide which laws apply" ("4 facts" where no district is asked).</summary>
    public string Headline => Edition.Blocked ? SetupSteps.FactsWords(FactCount) : SetupSteps.Headline(Steps, FactCount);   // never "everything set" while the edition blocks it

    /// <summary>Made from the model's marks, the openings' sides, the place's options (null while the worker hasn't
    /// answered: the zone and use are then typed), what the architect has chosen but not saved, the kept street edge in words (null when not known), and
    /// whether the kept edges are still edges of the lot (false: the property line changed, so a problem the form
    /// waits for, as the check would refuse it; null when not known), and the building facts the last check said can
    /// still settle a row (its <c>setup_facts</c>, <see cref="SetupSettles.Read"/>; null: no check yet, or none said,
    /// so every fact is shown).</summary>
    public static SetupScreen Build(RevitModel model, IReadOnlyList<OpeningSides>? sides, PlaceOptions? options,
                                    SetupDraft? draft = null, string? streetWords = null,
                                    bool? streetOnLot = null, IReadOnlySet<string>? settles = null,
                                    AddressLookupState? lookup = null, IReadOnlySet<string>? offTopic = null,
                                    EditionChoice? edition = null, WhichCode? checkedUnder = null, bool decidingChangedSince = false,
                                    CheckSetChoice? sets = null, bool setsAsked = false, IReadOnlySet<string>? unread = null,
                                    BasementShown? basement = null, SettleCounts? settleRules = null,
                                    IReadOnlyDictionary<Guid, string>? noneReadings = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var use = draft?.Chosen(Marks.Use) ?? Marks.Text(SetupFacts.Get(model, Marks.Use));
        var noun = SetupWords.Noun(use);
        var follows = draft?.Chosen(Marks.FollowsBuildingCode) is { } f ? f == "Yes" : Marks.YesNo(SetupFacts.Get(model, Marks.FollowsBuildingCode));
        var governs = SetupSteps.BuildingCodeGoverns(use, follows, options);
        // a core fact chosen but not saved (an occupancy group, the sprinkler system...) may change what settles: every
        // fact shown until the next check says again
        if (draft is not null && SetupFacts.AlwaysAsked.Append(Marks.Use).Any(draft.Chose))
        {
            settles = offTopic = null;                    // the use chosen may change which code governs, too
            settleRules = null;
        }
        // the checklist lines the Residential Code reads none of come back the moment the form may say another code:
        // the Building Code by its own reading of the facts, or any fact the code choice reads chosen and not saved
        // (Follows Building Code, the use, the units...): never hidden on a check's stale answer (Revit eval 2026-12-15)
        if (governs || draft is not null && SetupFacts.AlwaysAsked.Concat(GoverningCode.StaleFacts).Any(draft.Chose))
            unread = null;
        // what the model draws of the checklist's lines (plan A2): a line it draws one on stays on the card even where the
        // check said no answer settles a row (the checker took the model's Yes), so the card still says what Gordium used
        var drawn = ChecklistFromModel.Of(model);
        var drawnFacts = drawn.Values.Where(h => h.Drawn && h.Mark.Feeds.StartsWith("building.", StringComparison.Ordinal))
                              .Select(h => h.Mark.Feeds["building.".Length..]).ToHashSet(StringComparer.Ordinal);
        var modelSettled = settles is null ? [] : drawnFacts.Where(f => !settles.Contains(f) && !(unread?.Contains(f) ?? false))
                                                             .ToHashSet(StringComparer.Ordinal);
        var fields = SetupFacts.Fields(model, options, draft, noun, governs, settles, offTopic, unread, modelSettled).Select(f =>
            f.Mark == Marks.StreetEdge && streetOnLot == false && f.Current is not null && f.Problem is null
                ? f with { Problem = SetupSteps.StreetOffLot } : f).ToList();
        var routes = !SetupWords.IsDwelling(use) && use is not null || SetupChecklist.AnyRouteMark(model);
        // the code the last check decided, while nothing that decides it has changed since: the step 3 suggestions cite its
        // sections where the form's own facts don't already say the Building Code (StepThreeLaw.Code)
        var checkedCode = checkedUnder is { Decided: true } && !decidingChangedSince ? checkedUnder.Code : null;
        var lines = SetupChecklist.Build(model, sides ?? [], noun, routes, governs, draft?.Chosen(Marks.OccupancyGroups), use, checkedCode);
        var fixFirst = MarkReading.RoomBlockers(model).Concat(MarkReading.UnplacedMaybeSleeping(model)).Select(e =>
            $"Room {ElementNames.Of("Rooms", e.Name, e.Number, null, 0)} " + (e.Placement switch
            {
                RoomPlacement.Unplaced => "isn't placed, but is marked, named or (its Occupancy or Department) said a sleeping room. Place it in its area, mark it Sleeping room No, or delete it.",
                RoomPlacement.NotEnclosed => "isn't enclosed: check its walls are Room Bounding, or close the gap with a room separation line.",
                RoomPlacement.Redundant => "is in the same area as another room: delete one.",
                _ => "can't be read where it is placed: check it is placed in an enclosed area, or delete it.",
            }) + (e.Placement is RoomPlacement.Unplaced ? " Until then, its sleeping-room rules need review."
                  : " Until then, its own rules and its story's escape routes need review.")).ToList();
        var needed = SetupGate.Needed(model, fields, lines);
        // an earlier edition than Gordium has: nothing is checked against the wrong one (Ben, 2026-12-06)
        edition ??= EditionChoice.InForce;
        if (edition.Blocked)
            needed = [.. needed, EditionKey];
        var governing = GoverningCode.Of(options, checkedUnder, decidingChangedSince, use, follows, edition);
        var screen = new SetupScreen(noun, fields, lines, fixFirst, needed)
        {
            BuildingCode = governs, StreetWords = streetWords, BasementShown = basement,
            NoneReadings = noneReadings ?? new Dictionary<Guid, string>(), Rooms = SleepingRooms.Rows(model, draft),
            RoomsNotRead = Reading.RoomsNotRead.Of(model), OthersUnplaced = Reading.RoomsNotRead.OthersUnplaced(model),
            ResidentialHeld = unread is not null, ModelSettled = modelSettled,
            Codes = options?.Codes, CodesProblem = options?.CodesProblem, Place = options?.Place, Zones = options?.Zones, Lookup = lookup,
            ProjectAddress = model.ProjectAddress is { } pa && !string.IsNullOrWhiteSpace(pa) ? pa.Trim() : null,
            BooksHeld = model.ProjectMarks.TryGetValue(Marks.CodeBooks.Guid, out var books) ? Marks.Text(books) : null,
            GroupsSetFor = model.ProjectMarks.TryGetValue(Marks.GroupsSetForUse.Guid, out var setFor) && Marks.Text(setFor)?.Trim() is { Length: > 0 } kept ? kept : null,
            ZoningLeftOut = CodeBookTicks.ZoningLeftOut(model, options, draft),
            PlaceHeld = Marks.Text(SetupFacts.Get(model, Marks.Place)) ?? "",
            AddressSaved = ProjectFacts.Address(model),
        };
        var stories = model.StoryLevels is { } levels ? StoryCount.Of(levels, model.GradePlane) : null;
        // a district the lookup isn't sure of, shown and not confirmed: the form waits for it, and no check is sent on it,
        // anyway or not (SetupGate.NeverSent: never a pass resting on a district nobody confirmed)
        var doubt = ScreenOne.Doubt(screen, draft);
        screen = screen with { ZoneDoubt = doubt, Needed = doubt is { Shown: true } ? [.. needed, ZoneDoubtKey] : needed };
        // occupancy groups held for another use (or none kept): the form waits for them to be confirmed, and no check is
        // sent on them, anyway or not (GOD-64: a bed and breakfast was checked as the A-1 set for the use before)
        if (GroupsFollowUse.Stale(screen, draft) is not null)
            screen = screen with { Needed = [.. screen.Needed, GroupsStaleKey] };
        var steps = SetupSteps.Of(screen, draft);
        return screen with
        {
            Steps = steps, Stories = stories, Suggestions = FactSuggestions.Of(fields, draft, stories),
            Governing = governing, Edition = edition, SettleRules = settleRules, Drawn = drawn, NoneDrawn = NoneTicksDrawn.Of(model),
            DecidingChangedSince = checkedUnder is not null && decidingChangedSince,
            CheckedBefore = checkedUnder is not null,
            // the topics card shown while the check runs (decision 3), from the place's catalog the worker sent with its options;
            // only for the full check: a zoning-only check (a fact still blank) shows Zoning alone, so no card promises topics
            // it won't open on (review round 2)
            Preview = SetupSteps.CanStart(steps) && !edition.Blocked && options?.CheckSets is { } cs && CheckSetCatalog.OfCatalog(cs) is { } catalog
                ? CheckFirst.Preview(catalog, setsAsked ? CheckSetChoice.All : sets ?? CheckSetChoice.All, screen, setsAsked) : null,
        };
    }
}

/// <summary>The project facts: every mark Marks.All binds to Project Information, as a form field.</summary>
public static class SetupFacts
{
    /// <summary>Stands for Project Information's own UniqueId in a <see cref="MarkWrite"/> (the Revit layer writes it to
    /// <c>Document.ProjectInformation</c>).</summary>
    public const string ProjectInformation = "gordium:project-information";

    // ---- the place: one state (review round 6 of the place) --------------------------------------------------------
    // Where the lot is, is ONE state: the place a Look up found plus the exact address it was found for, the one chosen
    // and not saved, else the saved one (the Gordium: Place mark). Everything the form shows of it (the Codes tab, the
    // district asked, the Look up's finding) and what a check sends are derived from it for the address the form holds,
    // on every draw and every send; the last lookup is kept only for its words, shown while they agree with it. Rounds
    // 2 to 5 each found a way the form's place and the check's parted while the place was also remembered elsewhere.

    /// <summary>What a Look up of <paramref name="address"/> makes the place hold (Ben, 2026-12-08: a lot is placed
    /// where Gordium has zoning only by that place's own parcel map): the place the map found the lot in, at an address
    /// point the lookup is sure of; outside (<see cref="SavedPlace.Outside"/>) when the maps say the lot is in another
    /// town; null, nothing changed, for anything else: the maps unreachable ("offline", "error", and a "not_found" or
    /// "multiple" a service down can give), or a point the lookup doubts. Each written for this address.</summary>
    public static string? PlaceFound(AddressFinding found, string address)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (found.Found && found.Place is { } place && found.Statuses.TryGetValue("address", out var sure) && sure == "suggested")
            return SavedPlace.Write(place, address);
        return found.OutsidePlace ? SavedPlace.Outside(address) : null;
    }

    /// <summary>The address the form holds: the one chosen and not saved, else the project's (<paramref name="saved"/>:
    /// ProjectFacts.Address).</summary>
    public static string? AddressNow(SetupDraft draft, string? saved)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return draft.Chosen(Marks.Address) is { } chosen && chosen.Trim().Length > 0 ? chosen.Trim() : saved;
    }

    /// <summary>THE place, for <paramref name="address"/>: what the place chosen and not saved says of it, else what the
    /// saved one (<paramref name="held"/>, the mark's text) says: a jurisdiction, "" outside, or null: nothing found for
    /// this address. A place found for another address says nothing of this one.</summary>
    public static string? PlaceAt(SetupDraft draft, string? held, string? address)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return SavedPlace.Found(draft.Chosen(Marks.Place), address) ?? SavedPlace.Found(held, address);
    }

    /// <summary>Whether the place for the address the form holds differs from the saved one: no field, but unsaved all
    /// the same. The form counts it, and neither a check from the header nor one starting by itself runs until it is
    /// saved (the check reads the place saved).</summary>
    public static bool PlaceChanged(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var address = AddressNow(draft, screen.AddressSaved);
        return SavedPlace.Found(draft.Chosen(Marks.Place), address) is { } chosen && chosen != SavedPlace.Found(screen.PlaceHeld, address);
    }

    /// <summary>A box typed in (the draft only, no redraw while typing): emptied, nothing chosen, except a number or
    /// length box, kept emptied so Save refuses it over a value the model holds (SetupDraft.Emptied; the final pass's
    /// live run, 2026-12-08: Stories emptied over 0 was forgotten, still "Set", and checked as 0 with nothing said). The
    /// place is untouched: it says which address it was found for.</summary>
    public static void Typed(SetupDraft draft, MarkDefinition mark, string value)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Trim().Length == 0 && mark.Kind is not (MarkValueKind.Integer or MarkValueKind.Length or MarkValueKind.Area))
            draft.Forget(mark);
        else
            draft.Choose(mark, value);
    }

    /// <summary>A Look up of <paramref name="sent"/> starting: the address chosen (forgotten when the project holds it,
    /// <paramref name="held"/>). The place stays until the answer: it says which address it was found for.</summary>
    public static void LookingUp(SetupDraft draft, string? held, string sent)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(sent);
        if (held != sent)
            draft.Choose(Marks.Address, sent);
        else
            draft.Forget(Marks.Address);
    }

    /// <summary>A Look up of <paramref name="sent"/> answered: the place it found chosen, for that address (PlaceFound;
    /// nothing changed when it found none for sure). An address typed since keeps nothing of it: the place says which
    /// address it was found for.</summary>
    public static void LookedUp(SetupDraft draft, AddressFinding found, string sent)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(sent);
        if (PlaceFound(found, sent) is { } place)
            draft.Choose(Marks.Place, place);
    }

    /// <summary>The lookup the form shows, derived from the place: none while it was for the address the form holds
    /// but what it found is not THE place for it (<see cref="PlaceAt"/>: Undo changes, Revit's Undo of the place saved,
    /// a later lookup), so the form never says "outside the City" while the check runs the City's zoning, nor the
    /// reverse. A lookup running, one that placed nothing for sure, or one for another address shows as it is.</summary>
    public static AddressLookupState? LookupShown(AddressLookupState? lookup, SetupDraft draft, string? held, string? address)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return lookup is { Finding: { } found } && SavedPlace.SameAddress(lookup.Address, address)
               && PlaceFound(found, lookup.Address) is { } place && SavedPlace.Found(place, address) != PlaceAt(draft, held, address)
            ? null : lookup;
    }

    /// <summary>Whether <paramref name="lookup"/> is for the address the box shows (<paramref name="box"/>), compared as
    /// the place is (SavedPlace.SameAddress: case and spaces aside): the view's test for the lines found, the Codes tab's
    /// "at" heading and the outside banner, so it never says "Found for …, not the address above" over the place it
    /// applies (review round 6 of the place).</summary>
    public static bool LookupFor(AddressLookupState? lookup, string? box) =>
        lookup is not null && SavedPlace.SameAddress(AddressLookupRun.Sendable(box), lookup.Address);

    /// <summary>The place's options as the form shows them: only those asked for the address and place the form holds
    /// now (<paramref name="address"/>, <paramref name="place"/>), else none until the worker answers for them, so the
    /// Codes tab, its books and the district asked never describe a place the form no longer holds (review round 6 of
    /// the place: a lookup answering outside left the City's options, heading and district question on screen).</summary>
    public static PlaceOptions? OptionsFor(PlaceOptions? options, string? askedAddress, string? askedPlace, string? address, string? place) =>
        options is not null && askedAddress == address && askedPlace == place ? options : null;

    /// <summary>The write of the place chosen and not saved, for <paramref name="addressSaved"/> (the address the
    /// project holds once this Save is written), or null: none chosen, one found for another address (never saved
    /// over this one's), or the mark holds it already. Never a field: the architect never types it.</summary>
    public static MarkWrite? PlaceWrite(RevitModel? model, SetupDraft draft, string? addressSaved)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Chosen(Marks.Place) is not { } chosen || SavedPlace.Found(chosen, addressSaved) is null)
            return null;
        var held = model is not null && model.ProjectMarks.TryGetValue(Marks.Place.Guid, out var v) ? Marks.Text(v) ?? "" : "";
        return chosen == held ? null : new MarkWrite(ProjectInformation, false, Marks.Place, new MarkValue(true, Text: chosen), "Project Information");
    }

    /// <summary>The write of the code books ticked in the Codes tab (chosen in <paramref name="draft"/> at the place
    /// <paramref name="screen"/> is at, not saved yet; every book ticked: blank), or null when none is chosen here or the
    /// mark holds it already. Never a field: the books are ticked, not typed.</summary>
    public static MarkWrite? BooksWrite(RevitModel? model, SetupDraft draft, SetupScreen screen)
    {
        // only when the books sent change (Changed), so the footer, the gate and Save agree
        if (CodeBookTicks.Chosen(screen, draft) is not { } chosen || !CodeBookTicks.Changed(screen, draft))
            return null;
        var text = CodeBookTicks.Written(screen, chosen);
        var held = model is not null && model.ProjectMarks.TryGetValue(Marks.CodeBooks.Guid, out var v) ? Marks.Text(v) ?? "" : "";
        return text == held ? null : new MarkWrite(ProjectInformation, false, Marks.CodeBooks, new MarkValue(true, Text: text), "Project Information");
    }

    /// <summary>Whether a window or door type's clear opening is confirmed (GOD-74): its stamp holds for the type's values
    /// now (<see cref="ClearStamp.Why"/>, as InteriorReader.ClearNow reads them), and it isn't a test stamp
    /// (<see cref="ClearStamp.IsTest"/>: neither the check nor Setup takes it), nor one set on an eval's assumption
    /// (<see cref="ClearStamp.IsAssumption"/>: To confirm, though the check takes its size). A stamp naming
    /// a maker's parameter is checked against no value here (the type's parameters are read with the inside of the
    /// model): never "confirmed" on a guess.</summary>
    public static bool ClearConfirmedNow(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed)) is not null && ClearStampWhy(e) is null;
    }

    /// <summary>A type's <c>Gordium: Clear source</c> in quotes, as the line shows it beside each stamp (GOD-74: the
    /// architect sees where each confirmed size came from), or "blank".</summary>
    public static string SourceWords(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return Marks.Text(MarkReading.Value(e, Marks.ClearSource))?.Trim() is { Length: > 0 } source ? $"“{source}”" : "blank";
    }

    /// <summary>A confirmed type's note: who confirmed it and when, as its stamp says, and the Clear source confirmed
    /// ("confirmed by An Architect on 2026-12-21, Clear source “…”"): a stamp written by an eval says so in its own words
    /// (review round 1 of the GOD-74 fix).</summary>
    public static string ConfirmedWords(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var stamp = Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed));
        return $"confirmed{ByAt(stamp)}, Clear source {SourceWords(e)}";
    }

    /// <summary>" by {who} on {when}", as the stamp says them (either left out when the stamp has none).</summary>
    private static string ByAt(string? stamp) =>
        (ClearStamp.By(stamp)?.Trim() is { Length: > 0 } b ? $" by {b}" : "") + (ClearStamp.At(stamp)?.Trim() is { Length: > 0 } a ? $" on {a}" : "");

    /// <summary>A type's clear-opening tag, as the line's page shows it beside the type: "Confirmed", "To confirm" (an eval's
    /// assumption still holding), "Test stamp", "The check decides" (a stamp against a maker's parameter), "Not confirmed
    /// now" (a stamp that no longer holds); null with no stamp (GOD-74 live re-check: the tags stood only on a done line,
    /// which a type holding any of them never is).</summary>
    public static string? ClearTag(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var stamp = Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed));
        if (stamp is null)
            return null;
        if (ClearConfirmedNow(e))
            return ConfirmedTag;
        if (ClearStamp.IsTest(stamp))
            return TestStampTag;
        if (InteriorReader.MappedName(stamp) is not null)
            return CheckDecidesTag;
        return ClearStamp.IsAssumption(stamp) && StampHolds(e) is null ? ToConfirmTag : NotConfirmedTag;
    }

    public const string ConfirmedTag = "Confirmed", ToConfirmTag = "To confirm", TestStampTag = "Test stamp",
                        CheckDecidesTag = "The check decides", NotConfirmedTag = "Not confirmed now";

    /// <summary>Why a type's stamp doesn't confirm its clear opening now (<see cref="ClearConfirmedNow"/>), or null.</summary>
    public static string? ClearStampWhy(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var why = StampHolds(e);
        var stamp = Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed));
        // set on an eval's assumption, never an architect's confirmation: To confirm (docs/revit/ui_design_pass.md, "The
        // marking checklist"; GOD-74 live re-check: four eval-stamped door types counted as answered). The check takes its
        // size while it holds
        if (ClearStamp.IsAssumption(stamp))
            return why is null
                ? $"to confirm: set{ByAt(stamp)}, not confirmed by an architect, Clear source {SourceWords(e)}: the check takes this size " +
                  "(where it fits the opening as drawn) until the type is confirmed; confirm this type's clear opening"
                // no longer holding, or against a maker's parameter: tagged as the check reads it, never "To confirm", and
                // never "since … was confirmed" of a stamp no architect confirmed (review round 2)
                : $"set{ByAt(stamp)} on an assumption, not by an architect, Clear source {SourceWords(e)}; " +
                  NoArchitectsWords(why);
        // a test stamp (the trial's Record houses): its sizes are the trial's, made up, never an architect's confirmation,
        // so never counted confirmed here (GOD-74: two door types read "confirmed" over a Clear source saying "made up"),
        // and never measured from by the check either (InteriorReader.TestStamped; GOD-74 live re-check: four doors
        // "complied" with BCNYS 1010.1.1 on one)
        if (ClearStamp.IsTest(stamp))
            return $"test stamp (written by the trial's Record houses, not an architect), Clear source {SourceWords(e)}" + (why is null
                ? ": the check takes no size from it, so this type's size rules need review; confirm this type's clear opening"
                : $"; {NoArchitectsWords(why)}");
        return why;
    }

    /// <summary>A stamp's reason (<see cref="ClearStamp.Why"/>, <see cref="StampHolds"/>) said of a stamp no architect
    /// confirmed (an eval's assumption, a test stamp): never "confirmed", "who confirmed it" or "confirm … again" (review
    /// rounds 2 to 4).</summary>
    private static string NoArchitectsWords(string why) =>
        why.Replace("since its clear opening was confirmed", "since it was set", StringComparison.Ordinal)
           .Replace("who confirmed it and when", "who set it and when", StringComparison.Ordinal)
           .Replace(": confirm it again", ": confirm this type's clear opening", StringComparison.Ordinal)
           .Replace(": confirm the clear opening again", ": confirm this type's clear opening", StringComparison.Ordinal)
           .Replace("confirmed against the maker's parameter", "set against the maker's parameter", StringComparison.Ordinal);

    /// <summary>Whether a type's stamp is set on an eval's assumption and still holds (<see cref="ClearStamp.IsAssumption"/>):
    /// To confirm, though the check takes its size.</summary>
    public static bool AssumptionTaken(MarkedElement e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var stamp = Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed));
        return ClearStamp.IsAssumption(stamp) && InteriorReader.MappedName(stamp) is null && StampHolds(e) is null;
    }

    /// <summary>Why the stamp doesn't hold as the check reads it (<see cref="ClearStamp.Why"/>, on the values
    /// InteriorReader.ClearNow reads), or null; a stamp against a maker's parameter: the check decides.</summary>
    private static string? StampHolds(MarkedElement e)
    {
        var stamp = Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed));
        if (InteriorReader.MappedName(stamp) is { } maker)
            return $"confirmed against the maker's parameter {maker}, which Project details can't read: the check decides";
        var door = MarkReading.KindOf(e) == MarkedKind.Door;
        return ClearStamp.Why(stamp, new ClearValues(e.TypeUniqueId, e.TypeWidth, e.TypeHeight, Marks.Text(MarkReading.Value(e, Marks.Operation)),
                                  Marks.Length(MarkReading.Value(e, Marks.ClearWidth)), Marks.Length(MarkReading.Value(e, Marks.ClearHeight)),
                                  door ? null : Marks.Length(MarkReading.Value(e, Marks.ClearOffset)), Marks.Text(MarkReading.Value(e, Marks.ClearSource)),
                                  InteriorReader.MappedName(stamp), null, door), new Dictionary<string, double>());
    }

    /// <summary>What Save and check writes, in one undo: the facts chosen (each forgotten once written), the place for
    /// the address saved with them, the code books ticked, and the Sleeping rooms tab's ticks; with what it refuses. The one list the pane
    /// writes and the place's action test replays.</summary>
    public static (IReadOnlyList<MarkWrite> Writes, IReadOnlyList<string> Problems) SaveWrites(RevitModel model, SetupDraft draft, SetupScreen screen)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(screen);
        var (writes, problems) = draft.Writes(screen.Fields);
        // the use the groups are ticked (or kept) for, beside them (GOD-64), worked out before the draft forgets the ticks
        var groupsFor = writes.Any(w => w.Mark == Marks.OccupancyGroups) || draft.Chosen(Marks.OccupancyGroups) is not null
            ? GroupsFollowUse.Write(screen, draft) : null;
        // groups ticked here and confirmed for the use now (kept beside them now, or already): saved, so the form's own
        // ticks go, never left to hide a use changed later in Properties (review rounds 1 and 3)
        var groupsKept = draft.Chosen(Marks.OccupancyGroups) is not null && GroupsFollowUse.Stale(screen, draft) is null
                         && screen.Fields.FirstOrDefault(f => f.Mark == Marks.OccupancyGroups) is { } gf && draft.Writes([gf]).Problems.Count == 0;
        if (groupsFor is not null)
            writes = [.. writes, groupsFor];
        // groups written while they wait to be confirmed for the use now: the use kept beside them is cleared, so they
        // are asked again, never taken as confirmed for a use they weren't ticked under (review round 2)
        else if (writes.Any(w => w.Mark == Marks.OccupancyGroups) && GroupsFollowUse.Stale(screen, draft) is not null
                 && screen.GroupsSetFor is not null)
            writes = [.. writes, new MarkWrite(ProjectInformation, false, Marks.GroupsSetForUse, new MarkValue(true, Text: ""), "Project Information")];
        foreach (var w in writes)
            draft.Forget(w.Mark);
        // confirmed and kept: the form's own ticks go too, so a use changed later (in Properties) asks for them again,
        // never hidden behind a choice left in the form (review round 1)
        if (groupsKept)
            draft.Forget(Marks.OccupancyGroups);
        // the use the ticks were made under goes with them, never before them: ticks left in the form (waiting to be
        // confirmed for the use now) keep it, so they stay waiting (review round 4)
        if (draft.Chosen(Marks.OccupancyGroups) is null)
            draft.Forget(Marks.GroupsSetForUse);
        if (writes.Any(w => w.Mark == Marks.StreetEdge))
            draft.PickedWords = null;
        // the address the project holds once written: the one written, else the one it holds (a refused one isn't)
        var addressSaved = writes.FirstOrDefault(w => w.Mark == Marks.Address) is { } a ? Marks.Text(a.Value) : ProjectFacts.Address(model);
        if (PlaceWrite(model, draft, addressSaved) is { } place)
        {
            writes = [.. writes, place];
            draft.Forget(Marks.Place);
        }
        // the code books ticked in the Codes tab (Linear GOD-7 item 4): in the same one undo
        if (BooksWrite(model, draft, screen) is { } books)
        {
            writes = [.. writes, books];
            draft.Forget(Marks.CodeBooks);
        }
        return (writes.Concat(TickBoxes.AllWrites(screen, draft)).ToList(), problems);
    }

    /// <summary>The five facts a check starts with (Ben's decision 1 of 2026-12-06: required before checking): the zoning
    /// district, the use, the occupancy group(s), the stories above grade plane, and the sprinkler system with new or
    /// existing work. They decide which laws apply, so the check never floods every rule with every group's results.
    /// Every other fact (the property line's source, the street edge, the marks in the model) is asked in the topic that
    /// uses it; left blank, the check sends without it and the rules it decides need review, never a pass
    /// (ProjectCheck.PrepareAsync's anyway).</summary>
    public static IReadOnlyList<MarkDefinition> Required { get; } =
        [Marks.Zone, Marks.Use, Marks.OccupancyGroups, Marks.StoriesAboveGradePlane, Marks.SprinklerSystem, Marks.ProjectWork];

    /// <summary>The headings, in the form's order: the needed facts (the numbered steps), then the "More facts"
    /// fold's plain sub-heads.</summary>
    public const string NeededGroup = "Needed to check";
    public const string LotGroup = "The lot";
    public const string DwellingsGroup = "Dwellings";
    public const string CodeGroup = "Building code";
    public const string DrawnGroup = "What is drawn";
    public const string NoneGroup = "What the {0} has none of";
    public const string OtherGroup = "Other facts";

    /// <summary>The dwelling's own facts (its units, an ADU, a home business, rooms let), under "Dwellings".</summary>
    private static readonly HashSet<Guid> Dwelling =
    [
        Marks.DwellingUnits.Guid, Marks.UnitsInAttachedBuilding.Guid, Marks.RoomsLetForProfit.Guid, Marks.AdusOnParcel.Guid,
        Marks.AccessoryDwellingUnit.Guid, Marks.AduDetached.Guid, Marks.HomeOccupation.Guid, Marks.OwnerOccupied.Guid,
        Marks.UnrelatedPersons.Guid, Marks.FunctionalFamilyUnit.Guid,
        Marks.HomeOccupationArea.Guid, Marks.HomeOccupationUnitArea.Guid, Marks.AduExistingBuilding.Guid,
        Marks.AduBedrooms.Guid, Marks.AduFloorArea.Guid, Marks.MainBuildingFloorArea.Guid,
    ];

    /// <summary>The choices of a Text mark whose words Gordium lists (by GUID). The zone and use come from the place's
    /// options; a text mark not here is typed (and checked by the worker). A mark added to Marks.cs with its own word
    /// list adds one line here.</summary>
    private static readonly Dictionary<Guid, Func<IReadOnlyList<FieldChoice>>> Listed = new()
    {
        [Marks.GroundFrom.Guid] = () => Marks.GroundWords.Select(w => new FieldChoice(w.Word, w.Word)).ToList(),
        [Marks.OccupancyGroups.Guid] = () => OccupancyGroupWords.Words.Select(w => new FieldChoice(w, w)).ToList(),
        // the groups before a change of occupancy: ticked from the same list, in one menu (GOD-80), never typed
        [Marks.PreviousOccupancyGroups.Guid] = () => OccupancyGroupWords.Words.Select(w => new FieldChoice(w, w)).ToList(),
        [Marks.SprinklerSystem.Guid] = () => SprinklerWords.Table.Words.Select(w => new FieldChoice(w, w)).ToList(),
        [Marks.R2SleepingUnits.Guid] = () => R2UnitWords.Table.Words.Select(w => new FieldChoice(w, w)).ToList(),
        [Marks.StandpipeSystem.Guid] = () => StandpipeWords.Table.Words.Select(w => new FieldChoice(w, w)).ToList(),
        // the type, or not stated: optional, so a word not listed is corrected to a type or to blank (live eval of #493:
        // "Type 5B" held the check with only the twelve to choose), never to a type Gordium guesses
        [Marks.ConstructionType.Guid] = () => [.. ConstructionTypeWords.Table.Words.Select(w => new FieldChoice(w, w)),
                                               new FieldChoice(LeaveBlank, LeaveBlankWords)],
        [Marks.SmokeproofEnclosures.Guid] = () => SmokeproofWords.Table.Words.Select(w => new FieldChoice(w, w)).ToList(),
        [Marks.ProjectWork.Guid] = () => ProjectWorkWords.Table.Words.Select(w => new FieldChoice(w, w)).ToList(),
        // or not stated: a method or a level kept after the work changed is cleared by this choice (GOD-59, GOD-81)
        [Marks.ExistingBuildingMethod.Guid] = () => [.. ExistingMethodWords.Table.Words.Select(w => new FieldChoice(w, w)),
                                                     new FieldChoice(LeaveBlank, LeaveBlankWords)],
        [Marks.AlterationLevel.Guid] = () => [.. AlterationLevelWords.Table.Words.Select(w => new FieldChoice(w, w)),
                                              new FieldChoice(LeaveBlank, LeaveBlankWords)],
    };

    /// <summary>The choice that clears an optional mark (the construction type, the existing building method, the alteration level): Save writes it blank, not stated. Never
    /// a word the mark is read as (<see cref="Reads"/>): typed in Revit, it is a word to correct like any other.</summary>
    public const string LeaveBlank = "(leave blank)";

    /// <summary>How the form lists <see cref="LeaveBlank"/>.</summary>
    public const string LeaveBlankWords = "Not stated (leave blank)";

    /// <summary>The height of a choice's list: every choice shown, never the last cut off (live eval of #493: VB, the
    /// twelfth type, cut at the list's foot), at least the 280 the other lists have.</summary>
    public static double DropDownHeight(int choices) => Math.Max(280, DropDownRows(choices));

    /// <summary>How tall a choice's lines are, all shown (26 px each, and the list's padding).</summary>
    public static double DropDownRows(int choices) => choices * 26 + 8;

    /// <summary>The least a list is drawn when the pane is short (a few lines, scrolled inside).</summary>
    public const double DropDownLeast = 120;

    /// <summary>The height of a choice's list in the room the pane gives it (live eval of #666, 2026-12-25: with Revit
    /// at 640 px tall, a 15-line list ran past the pane and the window and never scrolled): <see cref="DropDownHeight"/>,
    /// but no taller than the larger of the room below and above the dropdown, inside the pane (less a margin), so a
    /// long list scrolls inside itself; never under <see cref="DropDownLeast"/>.</summary>
    public static double DropDownHeightIn(int choices, double below, double above) => DropDownIn(choices, below, above).Height;

    /// <summary>Which way a choice's list opens, and how tall, in the room the pane gives it: down when every line fits
    /// below or there is at least as much room below as above, else up (review of the live fix: WPF opens a list down
    /// whenever the monitor has room, past a short pane, so the direction is chosen here, with the cap of that side).</summary>
    public static (double Height, bool Up) DropDownIn(int choices, double below, double above)
    {
        // whether every line fits below is the rows' own height, never the 280 px floor (focused review: a short list
        // opened up although it fitted below)
        var rows = DropDownRows(choices);
        var up = !(rows <= below - 8 || below >= above);
        return (Math.Min(DropDownHeight(choices), Math.Max(DropDownLeast, (up ? above : below) - 8)), up);
    }

    /// <summary>What a project mark holds, or null.</summary>
    public static MarkValue? Value(RevitModel model, MarkDefinition m)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Get(model, m);
    }

    internal static MarkValue? Get(RevitModel model, MarkDefinition m) =>
        model.ProjectMarks.TryGetValue(m.Guid, out var v) ? v : null;

    /// <summary>The heading a mark sits under, from what it feeds (data: a new mark finds its heading by its Feeds).</summary>
    public static string Group(MarkDefinition m, string noun)
    {
        if (Required.Contains(m))
            return NeededGroup;
        if (m == Marks.AllStairs || m == Marks.AllGuards)
            return DrawnGroup;
        if (Dwelling.Contains(m.Guid))
            return DwellingsGroup;
        if (m.Feeds.StartsWith("building.", StringComparison.Ordinal))
            return CodeGroup;
        if (m.Feeds.Contains("has_none", StringComparison.Ordinal) || m.Feeds.EndsWith(": []", StringComparison.Ordinal))
            return string.Format(CultureInfo.InvariantCulture, NoneGroup, noun);
        if (m.Feeds.StartsWith("facts.", StringComparison.Ordinal))
            return string.Format(CultureInfo.InvariantCulture, LotGroup, noun);
        return OtherGroup;
    }

    private static int Order(string group) => group switch
    {
        NeededGroup => 0,
        LotGroup => 1,
        DwellingsGroup => 2,
        CodeGroup => 3,
        DrawnGroup => 4,
        OtherGroup => 6,
        _ => 5,
    };

    /// <summary>The facts a check sent anyway leaves out (ProjectFacts.Read gave none for them): a required one not
    /// set, the street edge not picked (or not one Gordium wrote), and an optional one holding what Gordium can't read.</summary>
    public static IReadOnlyList<MarkDefinition> NotSent(RevitModel model, ProjectFactsRead read)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(read);
        var left = new List<MarkDefinition>();
        // no address: nothing is sent at all, and it is what is missing first (cold review of the blank address)
        if (read.Facts["address"] is null)
            left.Add(Marks.Address);
        // at a place with no zoning rulebook, no zone and none of the lot's own facts (zoning's alone: never "checked
        // without" them there)
        foreach (var (m, key) in new[] { (Marks.Zone, "zone"), (Marks.Use, "use"), (Marks.LotSurveyed, "lot_surveyed") })
            if (read.Facts[key] is null && (m == Marks.Use || read.Zoning))
                left.Add(m);
        if (read.StreetEdges is null && read.Zoning)
            left.Add(Marks.StreetEdge);
        if (Marks.Text(Get(model, Marks.GroundFrom)) is not null && read.Facts["grade_from"] is null)
            left.Add(Marks.GroundFrom);
        if (Marks.Count(Get(model, Marks.Stories)) is not null && read.Facts["stories"] is null)
            left.Add(Marks.Stories);
        // the dwelling's own counts (which New York code governs reads them): one set under its least isn't sent
        foreach (var (m, key) in new[] { (Marks.DwellingUnits, "dwelling_units"), (Marks.UnitsInAttachedBuilding, "attached_units_in_building"),
                     (Marks.RoomsLetForProfit, "rooms_let_for_profit"), (Marks.AdusOnParcel, "adus_on_parcel") })
            if (Marks.Count(Get(model, m)) is not null && read.Facts[key] is null)
                left.Add(m);
        // the house's own facts (UI design change 20): one holding what Gordium can't send
        left.AddRange(ProjectFacts.HouseFacts(model, null, read.LotFactsInUse).Select(p => p.Mark));
        return left;
    }

    /// <summary>The least a whole-number mark takes: 1 for one whose words say "1 or more" (the stories), else 0.</summary>
    public static int Least(MarkDefinition m) => m.Description.Contains("1 or more", StringComparison.Ordinal) ? 1 : 0;

    /// <summary>The building facts asked of every project whatever a check says can settle (who the building is, how
    /// high, how it is sprinklered, whether it is work on an existing building): never left out of the form.</summary>
    public static IReadOnlyList<MarkDefinition> AlwaysAsked { get; } =
        [Marks.OccupancyGroups, Marks.StoriesAboveGradePlane, Marks.SprinklerSystem, Marks.ProjectWork];

    /// <summary>Optional facts always shown, whatever a check says can settle, but none of what the facts above do (a
    /// choice not saved never opens every other fact, a saved one never drops the kept list, and its card is never
    /// asked first): the type of construction (Chapters 5 and 6's B2), so the architect can state it before any rule
    /// reads it (B3, B4) and it never decides which code governs.</summary>
    public static IReadOnlyList<MarkDefinition> AlwaysShown { get; } = [Marks.ConstructionType];

    /// <summary>Whether the form shows <paramref name="m"/>: every fact but a building fact the last check said can
    /// settle no row (<paramref name="settles"/>: its <c>setup_facts</c>, design_checker/setup_facts.py), unless it is
    /// required, always asked, set, holds a value, or the architect chose one not saved. Null: every fact shown.
    /// <paramref name="unread"/>: the facts the last check said nothing it would run reads (its <c>setup_facts_unread</c>,
    /// <see cref="SetupSettles.ReadUnread"/>: the Residential Code alone), of which only the building checklist's lines
    /// are left out (<see cref="BuildingChecklist.Covers"/>: never a fact Code that governs or More facts asks), on the
    /// same terms; null: none left out for it. <paramref name="modelSettled"/>: the checklist's facts the check took from
    /// the model (<see cref="SetupScreen.ModelSettled"/>), still shown so the card says so.</summary>
    public static bool Shown(MarkDefinition m, IReadOnlySet<string>? settles, bool required, MarkValue? held, string? chosen,
                             IReadOnlySet<string>? unread = null, IReadOnlySet<string>? modelSettled = null)
    {
        const string building = "building.";
        if (required || AlwaysAsked.Contains(m) || AlwaysShown.Contains(m)
            || !m.Feeds.StartsWith(building, StringComparison.Ordinal))
            return true;
        if (held is { HasValue: true } || chosen is not null)
            return true;                                  // a stated fact is never hidden
        var name = m.Feeds[building.Length..];
        if (unread is not null && unread.Contains(name) && BuildingChecklist.Covers(m))
            return false;                                 // a checklist line nothing the check would run reads
        if (modelSettled is not null && modelSettled.Contains(name) && BuildingChecklist.Covers(m))
            return true;                                  // the model's reading taken: said on the card, nothing asked
        return settles is null || settles.Contains(name);
    }

    /// <summary>Whether a field is folded under the topics that are off: a building fact named in
    /// <paramref name="offTopic"/>, neither required nor always asked, and holding nothing saved (a stated fact is never
    /// folded away). A fact chosen in the fold but not saved stays in it, shown with its choice, until the next check
    /// (review round 2: it jumped to the closed More facts as it was clicked).</summary>
    private static bool OffTopic(SetupField f, IReadOnlySet<string> offTopic)
    {
        const string building = "building.";
        return !f.Required && !AlwaysAsked.Contains(f.Mark)
               && f.Mark.Feeds.StartsWith(building, StringComparison.Ordinal) && offTopic.Contains(f.Mark.Feeds[building.Length..])
               && f.Current is null && f.Problem is null;
    }

    /// <summary>Every project fact as a field; <paramref name="buildingCode"/>: the Building Code governs, so the
    /// occupancy group and the sprinkler system are required too (<see cref="SetupSteps.BuildingCodeFacts"/>);
    /// <paramref name="settles"/>: the building facts the last check said can still settle a row (<see cref="Shown"/>),
    /// or null for every one; <paramref name="unreadFacts"/>: the facts nothing the last check would run reads (<see cref="Shown"/>).</summary>
    public static IReadOnlyList<SetupField> Fields(RevitModel model, PlaceOptions? options, SetupDraft? draft, string noun,
                                                   bool buildingCode = false, IReadOnlySet<string>? settles = null,
                                                   IReadOnlySet<string>? offTopic = null, IReadOnlySet<string>? unreadFacts = null,
                                                   IReadOnlySet<string>? modelSettled = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var zone = draft?.Chosen(Marks.Zone) ?? Marks.Text(Get(model, Marks.Zone));
        var fields = new List<SetupField>();
        // zoning off (GOD-109): only the lot facts a code book in use reads (the worker's facts_read, over the books ticked)
        var inUse = ZoningSwitch.LotFactsInUse(options?.FactsRead, CodeBookTicks.SentNow(model, options, draft) ?? CodeBookTicks.Keys(options?.Codes));
        var unsendable = ProjectFacts.HouseFacts(model, null, inUse).ToDictionary(p => p.Mark.Guid, p => p.Problem);
        foreach (var m in Marks.All.Where(m => m.Categories.Contains(Marks.ProjectInformation)))
        {
            // the district only where Gordium has the place's zoning (the address decides: Ben's adjustment 6); at a place
            // with none (New York State outside Ithaca) it isn't asked, so it is no step and nothing waits for it
            if (m == Marks.Zone && (options?.Place is { Zoning: false } || CodeBookTicks.ZoningLeftOut(model, options, draft)))
                continue;
            // zoning off (GOD-109, ZoningSwitch): no district and none of the lot's own facts, which zoning alone reads
            // (yards, lot width); kept in the model, unread
            if (!ZoningSwitch.On && (m == Marks.Zone || !ZoningSwitch.Reads(inUse, m)))
                continue;
            // the code books are ticked in the Codes tab, never typed (review round 1 of the ticks: as a field the raw
            // text showed under More facts and Save counted one untick twice)
            if (m == Marks.CodeBooks)
                continue;
            // the place a Look up found goes with its address, never typed (PlaceWrite saves it): as a field its raw text
            // showed under More facts, and Save counted the address and the place as two facts
            if (m == Marks.Place)
                continue;
            var v = Get(model, m);
            var required = Required.Contains(m);
            if (!Shown(m, settles, required, v, draft?.Chosen(m), unreadFacts, modelSettled))
                continue;                                 // settles no row of the last check: not asked
            var group = required ? NeededGroup : Group(m, noun);
            var label = SetupWords.Label(m, noun);
            var law = SetupWords.InBuildingWords(m.Description, noun);
            switch (m.Kind)
            {
                case MarkValueKind.YesNo:
                {
                    var yes = Marks.YesNo(v);
                    // a building fact set to neither Yes nor No: BuildingFacts asks it again, so the form says so and waits
                    var unread = yes is null && v is { HasValue: true } && m.Feeds.StartsWith("building.", StringComparison.Ordinal)
                                 ? "It holds a value that isn't Yes or No. Choose Yes or No." : null;
                    fields.Add(new(m, label, FieldKind.YesNo, group, required, [new("Yes", "Yes"), new("No", "No")],
                                   yes is null ? null : yes.Value ? "Yes" : "No", law, unread));
                    break;
                }
                case MarkValueKind.Integer:
                {
                    var n = Marks.Count(v);
                    var least = Least(m);
                    fields.Add(new(m, label, FieldKind.Number, group, required, [],
                                   n?.ToString(CultureInfo.InvariantCulture), law,
                                   n is { } k && k < least ? $"{k} isn't a count Gordium reads: {least} or more" : null));
                    break;
                }
                case MarkValueKind.Text when m == Marks.StreetEdge:
                {
                    var text = Marks.Text(v);
                    fields.Add(new(m, label, FieldKind.StreetPick, group, required, [], text, law,
                                   text is not null && StreetEdges.Parse(text) is null
                                       ? "The street edge was typed by hand. Pick it on the plan." : null));
                    break;
                }
                case MarkValueKind.Text:
                {
                    var text = Marks.Text(v);
                    var choices = Choices(m, options, zone);
                    // the occupancy groups are ticked, each group a choice (a mixed building, Europa's A-2, F-1 and S-2:
                    // 2026-12-02); the groups held are read as a list, never as one choice (Reads)
                    var kind = choices is { Count: > 0 } ? FieldKind.Choice : FieldKind.Text;
                    string? problem = null;
                    // set exactly when the check reads it (Reads: the zone and use exactly, as the checker matches them;
                    // the ground's words in any case, as ProjectFacts.Read does); a zone or use in another case is a
                    // problem (choose it from the list), kept as typed so a Save writes it over
                    if (text is not null && kind == FieldKind.Choice && !Reads(m, text, choices!))
                        // the not-stated choice's own value typed in Revit is a word to correct, never "another case"
                        problem = choices!.Any(c => c.Value != LeaveBlank && string.Equals(c.Value, text, StringComparison.OrdinalIgnoreCase))
                                  ? $"“{text}” is typed in another case. Choose it from the list."
                                  : m == Marks.Zone ? $"Gordium has no rules for “{text}”. Choose a district."
                                  : m == Marks.Use ? $"“{text}” isn't one of the City's uses Gordium knows. Choose one."
                                  : Many(m) ? $"“{text}” isn't a list of the Building Code's groups. Tick the groups."
                                  : m == Marks.ConstructionType ? $"“{text}” isn't a construction type the code lists (IA to VB). Choose one, More than one type, or leave it not stated."
                                  : $"“{text}” isn't one of Gordium's words. Choose one.";
                    fields.Add(new(m, label, kind, group, required, choices ?? [], text, Plain.TryGetValue(m.Guid, out var plain) ? plain : law, problem)
                    {
                        Many = Many(m) && kind == FieldKind.Choice,
                    });
                    break;
                }
                case MarkValueKind.Length or MarkValueKind.Area:
                {
                    // shown and typed in the project's length units, as Revit's own dialogs show it; feet inside
                    // an area likewise in the project's area units, square feet inside
                    var area = m.Kind == MarkValueKind.Area;
                    var unit = area ? AreaUnits.Of(model.AreaDisplayUnits) : LengthUnits.Of(model.DisplayUnits);
                    var shown = LengthUnits.Shown(Marks.Length(v), unit);
                    var note = unit.Known ? ""
                        : area ? $" This project's area units ({model.AreaDisplayUnits}) aren't ones Gordium reads: type square feet here."
                        : $" This project's length units ({model.DisplayUnits}) aren't ones Gordium reads: type feet here.";
                    fields.Add(new(m, area ? SetupWords.Label(m, noun, areaUnit: unit.Symbol) : SetupWords.Label(m, noun, unit.Symbol),
                                   FieldKind.Feet, group, required, [], shown, law + note, null)
                    {
                        LengthUnit = unit,
                        HeldFeet = Marks.Length(v),
                    });
                    break;
                }
                default:
                    break;
            }
            // a house fact holding what Gordium can't send (another kind of value, under its least): said, so the form
            // waits for it, never shown as blank
            if (unsendable.TryGetValue(m.Guid, out var why) && fields.Count > 0 && fields[^1].Mark == m && fields[^1].Problem is null)
                fields[^1] = fields[^1] with { Problem = why };
        }
        // a building fact that settles only results of topics turned off: folded in the form, never dropped
        if (offTopic is { Count: > 0 })
            fields = [.. fields.Select(f => OffTopic(f, offTopic) ? f with { OffTopic = true } : f)];
        // stable: Marks.All's order within each heading; the use in the building code's words where no district is asked
        return WithoutDistrict(fields.OrderBy(f => Order(f.Group)).ToList());
    }

    /// <summary>The marks the checker reads word for word (it chooses the rulebook by the zone and matches the use
    /// against the chart's list exactly); every other listed word is read in any case (ProjectFacts.Read's ground).</summary>
    public static IReadOnlyList<MarkDefinition> ReadExactly { get; } = [Marks.Zone, Marks.Use];

    /// <summary>Whether the check reads <paramref name="text"/> as one of <paramref name="choices"/>: the one matcher the
    /// form's "set" and its problems use, the same as the check's own reading of each mark.</summary>
    public static bool Reads(MarkDefinition m, string text, IReadOnlyList<FieldChoice> choices) =>
        Many(m)
            // groups: read as the list they are (ProjectCheck sends every group), each one of the choices; against one
            // choice, only a text of exactly that group (a list is never read as its first group)
            ? OccupancyGroupWords.Parse(text) is { } groups && groups.All(g => choices.Any(c => c.Value == g))
            : choices.Any(c => c.Value != LeaveBlank && string.Equals(c.Value, text.Trim(),
                                             ReadExactly.Contains(m) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));

    /// <summary>The marks that hold several choices at once (<see cref="SetupField.Many"/>): the occupancy groups, and
    /// those before a change of occupancy (GOD-80: ticked in the same many-answer menu, the list said on the field; every
    /// one unticked clears the answer, not stated, so its rules need review).</summary>
    public static bool Many(MarkDefinition m) => m == Marks.OccupancyGroups || m == Marks.PreviousOccupancyGroups;

    /// <summary>The fields as a place with no zoning district asks them (none of them the district: a place whose zoning
    /// Gordium doesn't check, the address deciding, #456): the use in the building code's words, never the zoning chart's
    /// (live eval of Buffalo's 288 Linwood: "As the zoning chart names it" where no zoning is checked). Unchanged where
    /// the district is asked.</summary>
    public static IReadOnlyList<SetupField> WithoutDistrict(IReadOnlyList<SetupField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count == 0 || fields.Any(f => f.Mark == Marks.Zone))
            return fields;
        // the address's help too (no district to suggest: review of this change)
        return [.. fields.Select(f => f.Mark == Marks.Address ? f with { NoZoning = true } : f.Mark != Marks.Use ? f : f with
        {
            Law = UseNoZoning, NoZoning = true,
            Problem = f.Problem?.Replace("one of the City's uses", "one of the uses", StringComparison.Ordinal),
        })];
    }

    /// <summary>The use's help where no zoning is checked: what it decides there, in the building code's words.</summary>
    /// (review of this change: R101.2 covers its dwellings only up to three stories above grade plane, each unit with a
    /// separate means of egress, and its exception lets the Building Code be applied instead; code_scope.py quotes it)
    public const string UseNoZoning = "What the building is used for. Where Gordium checks no zoning, the use helps decide which code " +
                                      "governs: detached one- and two-family dwellings, townhouses and the other buildings R101.2 lists " +
                                      "are the Residential Code's when no more than three stories above grade plane, each unit with a " +
                                      "separate means of egress (or the Building Code where you apply it: R101.2's exception); every " +
                                      "other building is the Building Code's.";

    /// <summary>The form's own help for a mark whose tooltip is written in Gordium's words (the use: its tooltip names the
    /// stored words and the room uses too). The tooltip in Revit stays as it is.</summary>

    private static readonly Dictionary<Guid, string> Plain = new()
    {
        [Marks.Use.Guid] = "What the building is used for, as the City of Ithaca's zoning chart names it. A use the district's " +
                           "chart doesn't list is still yours to state: its use row then won't comply (a special-permit use needs review), never a pass.",
    };

    /// <summary>A Text mark's allowed values, or null when Gordium lists none (typed). The zone: the districts with a
    /// rulebook; the use: every use of the city, by its name, the district's own first (permitted first, each
    /// special-permit one saying so), then the others "not listed for" the district (as host_core.facts.district_use_names
    /// keeps a use the district doesn't list): the architect can always state the true use. Both null until the worker
    /// has answered (typed meanwhile).</summary>
    public static IReadOnlyList<FieldChoice>? Choices(MarkDefinition m, PlaceOptions? options, string? zone)
    {
        if (m == Marks.Zone)
            return options?.Zones.Select(z => new FieldChoice(z, z)).ToList();
        if (m == Marks.Use)
        {
            if (options is null)
                return null;
            var names = options.Uses.ToDictionary(u => u.Id, u => u.Name, StringComparer.Ordinal);
            var district = zone is not null && options.DistrictUses.TryGetValue(zone, out var d) ? d : null;
            if (district is not { Count: > 0 })
                return options.Uses.Select(u => new FieldChoice(u.Id, u.Name)).ToList();
            var listed = district.Select(u => new FieldChoice(u.Id, u.Permitted == false && u.Note is { } note ? $"{u.Name} ({note})" : u.Name) { Name = u.Name }).ToList();
            var ids = district.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
            return listed.Concat(options.Uses.Where(u => !ids.Contains(u.Id))
                .Select(u => new FieldChoice(u.Id, $"{u.Name} — not allowed in {zone}") { Name = u.Name })).ToList();
        }
        return Listed.TryGetValue(m.Guid, out var list) ? list() : null;
    }
}

/// <summary>What the architect chose in the form and hasn't saved: only what they touched, nothing else.</summary>
public sealed class SetupDraft
{
    private readonly Dictionary<Guid, string> _chosen = [];

    /// <summary>The architect chose <paramref name="value"/> for <paramref name="mark"/> ("Yes", a word, a number as typed).</summary>
    public void Choose(MarkDefinition mark, string value)
    {
        Set(mark, value);
        // a district picked or typed by the architect's own hand is theirs: it settles a lookup's doubt about the
        // district (ScreenOne.Doubt), the same value as the map's included (GOD-21 walkthrough, 2026-12-19)
        if (mark == Marks.Zone)
            _zoneConfirmed = value;
    }

    /// <summary>The architect chose <paramref name="value"/> for <paramref name="mark"/> from what Gordium found there
    /// (<paramref name="source"/>, said in the form's chip beside it: <see cref="SetupSources"/>), by their own click.
    /// Never a confirmation of a district the lookup doubts: only <see cref="ConfirmZone"/> or a hand pick is.</summary>
    public void Choose(MarkDefinition mark, string value, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Set(mark, value);
        _sources[mark.Guid] = (value, source);
    }

    private void Set(MarkDefinition mark, string value)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(value);
        // a hand answer that changes the value is the architect's, even one equal to a map's (a box's Enter over the same
        // value keeps where it came from: review round 2 of part 1)
        if (!(_chosen.TryGetValue(mark.Guid, out var was) && was == value))
            _sources.Remove(mark.Guid);
        _chosen[mark.Guid] = value;
        _noneOfTheOthers.Remove(mark.Guid);               // a hand answer ends "None of the others"' claim on the line
    }

    /// <summary>The architect confirmed <paramref name="zone"/> as the lot's district, over a lookup that isn't sure of it
    /// (the district field's Confirm: <see cref="ScreenOne.Doubt"/>). Kept through Save (the district then held is the
    /// one confirmed), forgotten by <see cref="Clear"/> and by a new lookup (<see cref="ForgetZoneConfirmed"/>).</summary>
    public void ConfirmZone(string zone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zone);
        _zoneConfirmed = zone;
    }

    /// <summary>Whether the architect confirmed or chose <paramref name="zone"/> by hand (<see cref="ConfirmZone"/>, a hand
    /// pick of the district).</summary>
    public bool ZoneConfirmed(string zone) => _zoneConfirmed is not null && _zoneConfirmed == zone;

    /// <summary>A new lookup starts: what was confirmed against the last one no longer answers its doubt.</summary>
    public void ForgetZoneConfirmed() => _zoneConfirmed = null;

    private string? _zoneConfirmed;

    /// <summary>Where the value chosen for <paramref name="mark"/> came from, while it is still the value that came from
    /// there (a value chosen by hand since has none); null for a value typed or chosen by hand, or nothing chosen.</summary>
    public string? SourceOf(MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return _sources.TryGetValue(mark.Guid, out var s) && Chosen(mark) == s.Value ? s.Source : null;
    }

    private readonly Dictionary<Guid, (string Value, string Source)> _sources = [];

    /// <summary>The choice taken back (the field shows what the mark holds again); Save forgets what it wrote.</summary>
    public void Forget(MarkDefinition mark)
    {
        _chosen.Remove(mark.Guid);
        _noneOfTheOthers.Remove(mark.Guid);
        _sources.Remove(mark.Guid);
    }

    public string? Chosen(MarkDefinition mark) => _chosen.TryGetValue(mark.Guid, out var v) ? v : null;

    /// <summary>The picked street edges in words ("the south edge, 100'-0\""), as the pick said them; null when none
    /// was picked in the form (or the words weren't known).</summary>
    public string? PickedWords { get; set; }

    /// <summary>The street edges the architect picked on the plan, kept in the draft as the Street edge mark's text
    /// (exactly as StreetEdges.Keep writes it): nothing is written until Save, which writes it with the other facts in
    /// the one transaction. Returns the text; none picked changes nothing.</summary>
    public string? Pick(IReadOnlyList<PickedEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        if (edges.Count == 0)
            return null;
        string? text = null;
        StreetEdges.Keep(edges, t => { text = t; return true; }, new Dictionary<string, object?>());
        Choose(Marks.StreetEdge, text!);
        return text;
    }

    public int Count => _chosen.Count;

    // a room's own answer: true Yes, false No, null left blank by the architect over Gordium's pre-tick (GOD-76)
    private readonly Dictionary<string, bool?> _rooms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _seen = new(StringComparer.Ordinal);

    /// <summary>The architect chose Yes (true) or No (false) for a room in the Sleeping rooms list (not saved yet). A No
    /// only by its Mark No (RoomChips), never by a plain click.</summary>
    public void TickRoom(string room, bool ticked)
    {
        ArgumentNullException.ThrowIfNull(room);
        _rooms[room] = ticked;
    }

    /// <summary>The architect's Yes or No for a room in the tab, or null when they didn't give one (untouched, or left
    /// blank: <see cref="RoomLeftBlank"/>).</summary>
    public bool? RoomTick(string room) => _rooms.TryGetValue(room, out var t) ? t : null;

    /// <summary>The architect cleared Gordium's pre-tick on a room (GOD-76): it stays blank (never written, its
    /// sleeping-room rules in review), until they choose again.</summary>
    public void LeaveRoomBlank(string room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _rooms[room] = null;
    }

    /// <summary>Whether the architect left the room blank over Gordium's pre-tick (<see cref="LeaveRoomBlank"/>).</summary>
    public bool RoomLeftBlank(string room) => _rooms.TryGetValue(room, out var t) && t is null;

    /// <summary>The architect's own answer for a room taken back: it shows what the model or Gordium's reading says again.</summary>
    public void ForgetRoom(string room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _rooms.Remove(room);
    }

    /// <summary>The statement "the rooms not ticked are not sleeping rooms" taken off one room (a chip pressed: its own
    /// answer replaces it).</summary>
    public void UnstateNotSleeping(string room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _statedNot.Remove(room);
    }

    /// <summary>The rooms the Sleeping rooms tab has shown on screen, by UniqueId with the name each had: Save writes a
    /// room's tick only if it was shown under the name it has when Save reads the model (a room drawn after, or renamed
    /// since, is never written unseen). Set only by the tab drawn on screen.</summary>
    public void SeeRooms(IEnumerable<SleepingRoomRow> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        foreach (var r in rooms)
            _seen[r.Id] = r.Name;
    }

    /// <summary>Whether the tab showed this room, under this name.</summary>
    public bool Saw(string room, string name) => _seen.TryGetValue(room, out var was) && was == name;

    /// <summary>The tab has been shown with at least one room.</summary>
    public bool RoomsSeen => _seen.Count > 0;

    private readonly Dictionary<string, string> _statedNot = new(StringComparer.Ordinal);

    /// <summary>The architect stated, with the tab's own tick, that the rooms it showed unticked are not sleeping
    /// rooms: these rooms, by UniqueId with the name each had, exactly those shown when they ticked it (a room drawn
    /// since, or renamed since, is not covered: it stays blank until they tick again). Only these, left unticked and
    /// not marked, are written No. Never set by Gordium: a No is never suggested (it could hide a bedroom).</summary>
    public void StateNotSleeping(IEnumerable<SleepingRoomRow> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        foreach (var r in rooms)
            _statedNot[r.Id] = r.Name;
    }

    /// <summary>The statement taken back: no room left unticked is written No.</summary>
    public void TakeBackNotSleeping() => _statedNot.Clear();

    /// <summary>Whether the architect's statement covers this room, under the name it had when they made it.</summary>
    public bool StatedNot(string room, string name) => _statedNot.TryGetValue(room, out var was) && was == name;

    /// <summary>The architect has made the statement for at least one room.</summary>
    public bool OthersNotSleeping => _statedNot.Count > 0;

    /// <summary>The ticks, the rooms shown and the statement forgotten (after a Save wrote them, or Undo changes): the
    /// per-room Yes / No lines' too.</summary>
    public void ForgetRooms()
    {
        ForgetRoomAnswers();
        _seen.Clear();
        _statedNot.Clear();
        _marked.Clear();
        _statedNo.Clear();
        _picked.Clear();
    }

    /// <summary>The rooms' Yes and No forgotten once written; a room left blank over Gordium's pre-tick is kept (never
    /// written, so the model is still blank and Gordium would pre-tick it again: the next Save would write the Yes the
    /// architect cleared; review round 1 of GOD-76). Only <see cref="Clear"/> (Undo changes, another project) or the
    /// architect's own next answer ends it.</summary>
    private void ForgetRoomAnswers()
    {
        foreach (var k in _rooms.Where(kv => kv.Value is not null).Select(kv => kv.Key).ToList())
            _rooms.Remove(k);
    }

    /// <summary>One list's answers forgotten once its own Save wrote them whole (step 3's list pages, ListPages.Writes):
    /// <paramref name="mark"/>'s ticks, statement and picks; null, the sleeping rooms' ticks and statement (the rooms
    /// shown stay seen). Kept, they would stand over a Ctrl+Z or a later change in Properties and be written again by
    /// Save and check (review round 1 of the list pages).</summary>
    public void ForgetList(MarkDefinition? mark)
    {
        if (mark is null)
        {
            ForgetRoomAnswers();
            _statedNot.Clear();
            return;
        }
        foreach (var k in _marked.Keys.Where(k => k.Mark == mark.Guid).ToList())
            _marked.Remove(k);
        foreach (var k in _statedNo.Keys.Where(k => k.Mark == mark.Guid).ToList())
            _statedNo.Remove(k);
        foreach (var k in _picked.Keys.Where(k => k.Mark == mark.Guid).ToList())
            _picked.Remove(k);
    }

    // ---- a line answered with a word per element (How windows open, Room use, Exits, Room function: GOD-21) -------

    private readonly Dictionary<(Guid Mark, string Id), (string Word, string Name)> _picked = [];

    /// <summary>The architect picked <paramref name="word"/> for <paramref name="id"/>'s <paramref name="mark"/> from its
    /// menu, shown under <paramref name="name"/> (not saved: Save writes it only while the element still has that name);
    /// null takes their pick back (never a blank written: "Not set" is no answer).</summary>
    public void Pick(MarkDefinition mark, string id, string name, string? word)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(name);
        if (word is null)
            _picked.Remove((mark.Guid, id));
        else
            _picked[(mark.Guid, id)] = (word, name);
    }

    /// <summary>The architect's pick for the element, while it has the name it was picked under; else null.</summary>
    public string? Picked(MarkDefinition mark, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return _picked.TryGetValue((mark.Guid, id), out var t) && t.Name == name ? t.Word : null;
    }

    // ---- a per-room Yes / No line's tick boxes (Can be locked, Pass through: GOD-21 idea 2) -----------------------

    private readonly Dictionary<(Guid Mark, string Id), (bool Yes, string Name)> _marked = [];
    private readonly Dictionary<(Guid Mark, string Id), string> _statedNo = [];

    /// <summary>The architect ticked (Yes) or unticked (No) <paramref name="id"/>'s box for <paramref name="mark"/>, shown
    /// under <paramref name="name"/> (not saved yet: Save writes it only while the element still has that name).</summary>
    public void TickMark(MarkDefinition mark, string id, string name, bool yes)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(name);
        _marked[(mark.Guid, id)] = (yes, name);
        _statedNo.Remove((mark.Guid, id));                // a hand answer ends the statement's claim on the box
    }

    /// <summary>The architect's own Yes or No for the box taken back, and any statement over it (GOD-76: a second click
    /// clears an unsaved answer): it shows what the model holds again.</summary>
    public void ForgetMarkTick(MarkDefinition mark, string id)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(id);
        _marked.Remove((mark.Guid, id));
        _statedNo.Remove((mark.Guid, id));
    }

    /// <summary>The architect's own tick for the box, while the element has the name it was ticked under; else null.</summary>
    public bool? MarkTick(MarkDefinition mark, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return _marked.TryGetValue((mark.Guid, id), out var t) && t.Name == name ? t.Yes : null;
    }

    /// <summary>"The unticked ones are No": the architect's own statement for exactly these boxes (each by UniqueId with
    /// the name it was shown under), never one they didn't see. Never set by Gordium.</summary>
    public void StateMarksNo(MarkDefinition mark, IEnumerable<(string Id, string Name)> boxes)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(boxes);
        foreach (var (id, name) in boxes)
            _statedNo[(mark.Guid, id)] = name;
    }

    /// <summary>The statement taken back for <paramref name="mark"/>: every box it covered blank again.</summary>
    public void TakeBackMarksNo(MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        foreach (var key in _statedNo.Keys.Where(k => k.Mark == mark.Guid).ToList())
            _statedNo.Remove(key);
    }

    /// <summary>Whether the statement covers the box, under the name it had when made.</summary>
    public bool StatedMarkNo(MarkDefinition mark, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return _statedNo.TryGetValue((mark.Guid, id), out var was) && was == name;
    }

    /// <summary>Whether <paramref name="chosen"/> is what the field's mark holds already: a length by the feet it
    /// parses to against the feet the mark holds (never the shown text, rounded to 6 places: 6.096 typed over a mark
    /// holding 19.999999999999996 ft is written, so it is 20 ft); anything else by its text.</summary>
    private static bool Holds(SetupField f, string chosen)
    {
        // blank over blank: nothing to write; only for a list that offers not stated (a number box given the same text
        // is a change Save refuses, never "held")
        if (chosen == SetupFacts.LeaveBlank && f.Kind == FieldKind.Choice && f.Choices.Any(c => c.Value == SetupFacts.LeaveBlank))
            return f.Current is null;
        if (f.Kind != FieldKind.Feet)
            return chosen == f.Current;
        return f.HeldFeet is { } held && double.TryParse(chosen, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var typed)
               && double.IsFinite(typed) && f.LengthUnit.ToFeet(typed) == held;
    }

    private readonly Dictionary<Guid, string> _noneOfTheOthers = [];

    /// <summary>The architect ticked the building checklist's "None of the others" (<see cref="BuildingChecklist"/>):
    /// each line it covers chosen as its "none" value, and kept as the statement's, so unticking takes back exactly
    /// those choices (never a line the architect answered themself, before or since). Never set by Gordium.</summary>
    public void StateNoneOfTheOthers(IEnumerable<(MarkDefinition Mark, string Value)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var (mark, value) in lines)
        {
            Choose(mark, value);
            _noneOfTheOthers[mark.Guid] = value;
        }
    }

    /// <summary>The statement taken back: each line it chose, still holding its choice, back to blank.</summary>
    public void TakeBackNoneOfTheOthers()
    {
        foreach (var (guid, value) in _noneOfTheOthers)
            if (_chosen.TryGetValue(guid, out var now) && now == value)
                _chosen.Remove(guid);
        _noneOfTheOthers.Clear();
    }

    /// <summary>Whether the statement still answers <paramref name="mark"/>'s line (chosen by it, not changed since).</summary>
    public bool NoneOfTheOthersStates(MarkDefinition mark) =>
        (mark ?? throw new ArgumentNullException(nameof(mark))) is var m && _noneOfTheOthers.TryGetValue(m.Guid, out var value)
        && _chosen.TryGetValue(m.Guid, out var now) && now == value;

    /// <summary>The lines the statement still answers (chosen by it, not changed since).</summary>
    public int NoneOfTheOthersCount =>
        _noneOfTheOthers.Count(kv => _chosen.TryGetValue(kv.Key, out var now) && now == kv.Value);

    /// <summary>Whether More facts drew the Existing building work topic first in this draft because a fact of it blocked
    /// the check beside New building (<see cref="ExistingWorkFacts.TopicOrder"/>, GOD-232): it stays first while any of
    /// its facts is still being chosen, so it never jumps away as it is settled. Taken back with every answer.</summary>
    public bool ExistingTopicRaised { get; set; }

    public void Clear()
    {
        ExistingTopicRaised = false;
        _chosen.Clear();
        _noneOfTheOthers.Clear();
        _sources.Clear();
        _zoneConfirmed = null;
        PickedWords = null;
        ForgetRooms();
        _rooms.Clear();                                   // the rooms left blank too: every answer taken back
    }

    /// <summary>Whether the draft changes <paramref name="f"/>: something is chosen, and it isn't what the mark holds
    /// already (<see cref="Holds"/>: a length by its feet, never its text), or the field holds a problem (a Save writes
    /// over it). The one rule Save's count, "not saved yet" and <see cref="Writes"/> all use, so the button never
    /// counts a fact Save won't write, or greys out over one it will (review round 4 of change 20).</summary>
    public bool Changes(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        // the groups: what is ticked against what the mark holds, as lists (order and case aside); every group unticked
        // over groups held is a change (Save clears the mark: not stated, never a default group)
        // over a text that isn't groups ("A-2 F-1"), none ticked changes nothing: the architect's text is never erased by
        // a tick and an untick (review round 1); ticking groups writes over it
        if (f.Many)
            return Chosen(f.Mark) is { } ticked && OccupancyGroupWords.Normal(ticked) != OccupancyGroupWords.Normal(f.Current)
                   && !(OccupancyGroupWords.Normal(ticked).Length == 0 && f.Problem is not null);
        return Emptied(f) || Chosen(f.Mark) is { } raw && raw.Trim() is { Length: > 0 } chosen && !(f.Problem is null && Holds(f, chosen));
    }

    /// <summary>A number or length box emptied over a value the model holds (the coordinator's final pass, 2026-12-08:
    /// Stories above grade plane emptied over 0 was checked as 0, nothing said). Revit can't empty a number once set (its
    /// own Project Information dialog refuses: "Enter a value or a formula starting with \"=\""), so Save never writes
    /// it: it is refused with what the model still holds, and the check waits (SetupFlow starts it only with no problem).
    /// Blank is never read as 0.</summary>
    public bool Emptied(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Kind is FieldKind.Number or FieldKind.Feet && f.Current is not null
               && Chosen(f.Mark) is { } raw && raw.Trim().Length == 0;
    }

    /// <summary>Whether the architect chose something for <paramref name="mark"/> that may change what the form shows:
    /// any choice, blank too (every occupancy group unticked clears the mark), except a number or length box left blank
    /// (an emptied box is never written: <see cref="Emptied"/>). Review round 2 of the final pass: "non-blank only" missed
    /// every group unticked.</summary>
    public bool Chose(MarkDefinition mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return Chosen(mark) is { } c
               && (c.Trim().Length > 0 || mark.Kind is not (MarkValueKind.Integer or MarkValueKind.Length or MarkValueKind.Area));
    }

    /// <summary>The footer's short words for an emptied number or length box (<see cref="Emptied"/>), said as it is typed;
    /// Save's refusal says the whole of it (<see cref="EmptiedWords"/>).</summary>
    public static string EmptiedShort(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return $"{Named(f)} left blank: the model holds {f.Current}.";
    }

    /// <summary>A field's name in words, without the label's unit ("Stories above grade plane (count)": the pane renders'
    /// 02j5, final pass review round 4: the words read "(count): left blank" and the foot grew past 70 px).</summary>
    private static string Named(SetupField f) =>
        f.Label.LastIndexOf(" (", StringComparison.Ordinal) is var i and > 0 && f.Label.EndsWith(')') ? f.Label[..i] : f.Label;

    /// <summary>What Save says of an emptied number or length box (<see cref="Emptied"/>).</summary>
    public static string EmptiedWords(SetupField f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return $"{Named(f)}: left blank, but the model still holds {f.Current} (Revit can't empty a number once set): type " +
               (f.Kind == FieldKind.Number ? $"the right whole number, {SetupFacts.Least(f.Mark)} or more" : $"the right one, in {f.LengthUnit.Words}") +
               ": not saved";
    }

    /// <summary>The writes a Save makes: each field the architect chose a value for that differs from what the mark
    /// holds, as Revit stores it; a choice that isn't an allowed value is refused with why (and not written). A field
    /// not touched is never written: a blank stays blank.</summary>
    public (IReadOnlyList<MarkWrite> Writes, IReadOnlyList<string> Problems) Writes(IReadOnlyList<SetupField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var writes = new List<MarkWrite>();
        var problems = new List<string>();
        foreach (var f in fields)
        {
            if (!Changes(f))
                continue;                                   // nothing chosen, or what it holds already
            if (Emptied(f))
            {
                problems.Add(EmptiedWords(f));              // never written, never read as 0: the check waits
                continue;
            }
            var chosen = Chosen(f.Mark)!.Trim();
            MarkValue? value = f.Kind switch
            {
                // the groups ticked, as one text in the book's order ("A-2, F-1, S-2"); none ticked clears the mark (not
                // stated: its rules need review); a text that isn't groups is refused, never written
                FieldKind.Choice when f.Many => chosen.Length == 0 ? new MarkValue(true, Text: "")
                    : OccupancyGroupWords.Parse(chosen) is { } groups && groups.All(g => f.Choices.Any(c => c.Value == g))
                        ? new MarkValue(true, Text: OccupancyGroupWords.Join(groups)) : null,
                FieldKind.YesNo when chosen is "Yes" or "No" => new MarkValue(true, chosen == "Yes" ? 1 : 0),
                FieldKind.Number when int.TryParse(chosen, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                                      && n >= SetupFacts.Least(f.Mark) => new MarkValue(true, n),
                // not stated: the mark cleared (its rules need review), never a type
                FieldKind.Choice when chosen == SetupFacts.LeaveBlank && f.Choices.Any(c => c.Value == chosen) => new MarkValue(true, Text: ""),
                FieldKind.Choice when f.Choices.FirstOrDefault(c => c.Value == chosen) is { } c => new MarkValue(true, Text: c.Value),
                FieldKind.Feet when double.TryParse(chosen, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var typed)
                                    && double.IsFinite(typed) && typed >= 0 => new MarkValue(true, Number: f.LengthUnit.ToFeet(typed)),
                FieldKind.Text => new MarkValue(true, Text: chosen),
                // the street edge: only edges Gordium's pick kept (never typed text)
                FieldKind.StreetPick when StreetEdges.Parse(chosen) is not null => new MarkValue(true, Text: chosen),
                _ => null,
            };
            if (value is null)
            {
                problems.Add(f.Kind switch
                {
                    FieldKind.Number => $"{f.Label}: \"{chosen}\" isn't a whole number {SetupFacts.Least(f.Mark)} or more: not saved",
                    FieldKind.Feet => $"{f.Label}: \"{chosen}\" isn't {(f.LengthUnit.Quantity == "area" ? "an area" : "a length")} in {f.LengthUnit.Words}, 0 or more (a number such as 18.5): not saved",
                    FieldKind.StreetPick => $"{f.Label}: pick it on the plan",
                    _ => $"{f.Label}: \"{chosen}\" isn't one of its choices: not saved",
                });
                continue;
            }
            writes.Add(new MarkWrite(SetupFacts.ProjectInformation, false, f.Mark, value, "Project Information"));
        }
        return (writes, problems);
    }
}

/// <summary>The writes the form makes, each one Revit transaction (one Ctrl+Z), named for Gordium: both names are not
/// the check's own (ResultRows.ChangesTheCheck), so results shown go stale after either.</summary>
public static class SetupWrites
{
    /// <summary>The Save of the project facts.</summary>
    public const string FactsTransaction = "Gordium: project facts";

    /// <summary>The architect's accept of one or more suggestions.</summary>
    public const string SuggestionsTransaction = "Gordium: suggestions accepted";

    /// <summary>A list page's own Save on step 3 (ListPages.Writes): never the facts' name, whose Save forgets every
    /// tick and pick in the draft; not the check's own, so results shown go stale after it as after the others.</summary>
    public const string ListTransaction = "Gordium: rooms and openings saved";

    /// <summary>The writes accepting <paramref name="accepted"/> makes: exactly those, never another of the line's.</summary>
    public static IReadOnlyList<MarkWrite> Accept(IEnumerable<Suggestion> accepted) =>
        accepted.Select(s => s.Write).DistinctBy(w => (w.Element, w.Mark.Guid)).ToList();
}

/// <summary>What Check project does with what is missing (<see cref="SetupGate.Decide"/>).</summary>
public enum SetupStep
{
    /// <summary>The Setup form, nothing sent.</summary>
    Show,

    /// <summary>Sent as Check now anyway sends: what is missing was already checked anyway for.</summary>
    SendAnyway,

    /// <summary>Nothing needed is missing: the check as before.</summary>
    Send,
}

/// <summary>Whether the form shows, and whether the check runs by itself.</summary>
public static class SetupGate
{
    /// <summary>What is still needed: each required project fact not set (or holding something unusable), any other
    /// project fact holding something unusable (the check would refuse it), and each needed checklist line not done.</summary>
    public static IReadOnlyList<string> Needed(RevitModel model, IReadOnlyList<SetupField> fields, IReadOnlyList<ChecklistLine> lines)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(lines);
        // the five facts and what the check would refuse (a fact holding what Gordium can't read); the marks in the model
        // are asked in the topics that use them, never a gate (Ben's decision 1 of 2026-12-06); and the address, which
        // decides the place (Ben, 2026-12-08: never assumed)
        ArgumentNullException.ThrowIfNull(model);
        var needed = fields.Where(f => f.Required && !f.IsSet || f.Problem is not null).Select(f => f.Mark.Name).ToList();
        if (ProjectFacts.Address(model) is null)
            needed.Insert(0, Marks.Address.Name);
        return needed;
    }

    /// <summary>What Check project does: shows the form (something needed missing), sends anyway (missing only what the
    /// architect already chose Check now anyway for this session: sent as Check now anyway sends, each fact left out
    /// said, never a pick first), or sends.</summary>
    public static SetupStep Decide(IReadOnlyCollection<string> needed, IReadOnlyCollection<string>? anywayFor) =>
        needed.Count == 0 ? SetupStep.Send : ShowSetup(needed, anywayFor) ? SetupStep.Show : SetupStep.SendAnyway;

    /// <summary>Whether nothing may be checked at all, whatever was checked anyway before: the project is said to be under
    /// an earlier edition than Gordium has (review round 1 of the five facts: "anyway" once sent it against the 2025 books).</summary>
    public static bool NeverSent(IReadOnlyCollection<string> needed) =>
        (needed ?? throw new ArgumentNullException(nameof(needed))).Contains(SetupScreen.EditionKey)
        || needed.Contains(Marks.Address.Name)        // nor with no address: it decides the place (Ben, 2026-12-08)
        || needed.Contains(SetupScreen.ZoneDoubtKey)   // nor on a district the lookup doubts, unconfirmed (GOD-21 walkthrough)
        || needed.Contains(SetupScreen.GroupsStaleKey); // nor on occupancy groups set for another use (GOD-64)

    /// <summary>Whether Check project shows the form: something needed is missing, unless the architect already chose
    /// "Check now anyway" for exactly what is missing (or more) in this session: a fact newly missing shows it again.</summary>
    public static bool ShowSetup(IReadOnlyCollection<string> needed, IReadOnlyCollection<string>? anywayFor) =>
        needed.Count > 0 && (NeverSent(needed) || !(anywayFor is not null && needed.All(anywayFor.Contains)));

    /// <summary>What the gate needs that Project Information alone shows, read before a check draws any progress (Ben,
    /// 2026-12-19: a project not set up showed "Reading the model..." for a second, then Project details): the address
    /// (written or Revit's own), and each of the five facts with no value (the district aside: a place without Gordium's
    /// zoning never asks it). Always a part of what <see cref="Needed"/> finds once the model is read, never more, so
    /// <see cref="ShowSetup"/> over it shows the form only where the full gate would; anything it can't see (a value
    /// Gordium can't read, an edition not checked) is the full gate's, after the read, as before.</summary>
    public static IReadOnlyList<string> NeededBeforeRead(IReadOnlyDictionary<Guid, MarkValue> projectMarks, string? revitAddress)
    {
        ArgumentNullException.ThrowIfNull(projectMarks);
        // set as the full gate reads it (SetupFacts.Fields: Marks.Count for a count, Marks.Text for words): blank is unset
        static bool Set(MarkDefinition m, MarkValue? v) =>
            m.Kind == MarkValueKind.Integer ? Marks.Count(v) is not null : Marks.Text(v) is not null;
        var needed = SetupFacts.Required.Where(m => m != Marks.Zone && !Set(m, projectMarks.TryGetValue(m.Guid, out var v) ? v : null))
                                        .Select(m => m.Name).ToList();
        var typed = projectMarks.TryGetValue(Marks.Address.Guid, out var a) ? Marks.Text(a) : null;
        if (!ProjectFacts.Given(typed) && !ProjectFacts.Given(revitAddress))
            needed.Insert(0, Marks.Address.Name);
        return needed;
    }

    /// <summary>Whether a check opens the form at once, before any progress is drawn (<see cref="NeededBeforeRead"/>).</summary>
    public static bool ShowBeforeRead(IReadOnlyDictionary<Guid, MarkValue> projectMarks, string? revitAddress,
                                      IReadOnlyCollection<string>? anywayFor) =>
        ShowSetup(NeededBeforeRead(projectMarks, revitAddress), anywayFor);

    /// <summary>Whether a check from the header is refused while the form is shown: what the check reads (the model)
    /// differs from what the form shows (a fact typed, a box emptied over what the model holds, a place not saved). A
    /// room's tick not saved is read blank, its rules in review, never a pass: never a block for looking.</summary>
    public static bool Unsaved(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        // a code book ticked or unticked and not saved too: the check reads the books saved (review of the ticks)
        // a saved Yes or No ticked over and not saved too (TickBoxes.ChangesHeld): the check would read the saved one
        return screen.Fields.Any(draft.Changes) || SetupFacts.PlaceChanged(screen, draft) || CodeBookTicks.Changed(screen, draft)
               || TickBoxes.ChangesHeld(screen, draft);
    }

    /// <summary>After a write or an edit (a Save, an accept, a value set in Properties, an undo): the check runs by
    /// itself only when the form was waiting for something needed and now nothing needed is missing; never on an edit
    /// to a form that had nothing to wait for (Mark facts opened on a project already set), and never over a choice the
    /// form holds unsaved (<paramref name="draft"/>: the final pass's live run, 2026-12-08: Stories typed 3 and not saved,
    /// the edition written back to 2025, and the check ran by itself on the 0 the model held; an emptied box the same).
    /// Save and check writes the choices first.</summary>
    public static bool RunsByItself(SetupScreen before, SetupScreen after, SetupDraft? draft = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        // a room ticked in the Sleeping rooms tab is a choice unsaved too (final pass, review round 3: the gate looked at
        // the fields only, where Undo changes and the footer count the ticks)
        return !before.Ready && after.Ready
            && !(draft is not null && (after.Fields.Any(draft.Changes) || TickBoxes.AllWrites(after, draft).Count > 0
                                       // a Look up's place not saved too (review round 2 of the place: a Properties edit
                                       // ran the check by itself under the place saved, the Codes tab showing the new one)
                                       || SetupFacts.PlaceChanged(after, draft)
                                       // a code book ticked or unticked and not saved: the check reads the books saved
                                       || CodeBookTicks.Changed(after, draft)));
    }
}

/// <summary>The form's words by building type.</summary>
public static class SetupWords
{
    /// <summary>The Codes tab's lead while no place is known (no address, one Gordium can't place, or its answer not
    /// back yet): never a state's or a city's codes named (cold review of the blank address).</summary>
    public static string CodesLeadNowhere => ZoningSwitch.On
        ? "Which codes apply depends on where the project is: the list shows once Gordium can tell where its address is."
        : "Which codes apply depends on where the project is: the list shows once its state and ZIP code are typed in step 1.";

    /// <summary>Which lead the Codes tab says: no place known (the worker placed no address: none given, or one it can't
    /// place), or none asked yet with no list → null; else whether the place has zoning (a list with no place answer is
    /// the City's, as before the worker answered with its place).</summary>
    public static bool? CodesZoning(PlaceInfo? place, bool listed) =>
        place is { Jurisdiction: null } ? null : place?.Zoning ?? (listed ? true : null);

    /// <summary>The code books step's line under its lists: other codes and local laws may apply (the calm Setup, GOD-7;
    /// GOD-21's code books step). It names no city's zoning (live eval of Buffalo's 288 Linwood: "the city's zoning"
    /// headed a list with none).</summary>
    public const string OthersMayApply = "Other codes and local laws may apply too: check those yourself.";

    /// <summary>The old Codes tab's lead once a place is known: only the codes Gordium checks are listed, and others may
    /// apply (<see cref="OthersMayApply"/>).</summary>
    public const string OthersApply = "The codes Gordium checks here, and what it checks of each. " + OthersMayApply;

    /// <summary>The old Codes tab's lead line: <see cref="OthersApply"/>; null (no place known): <see cref="CodesLeadNowhere"/>,
    /// never a state's or a city's codes named.</summary>
    public static string CodesLead(bool? zoning) => zoning is null ? CodesLeadNowhere : OthersApply;

    /// <summary>Whether a use word is a dwelling the residential code calls a house (one- or two-family).</summary>
    public static bool IsDwelling(string? use) =>
        use is { } u && (u.StartsWith("one_family", StringComparison.Ordinal) || u.StartsWith("two_family", StringComparison.Ordinal));

    /// <summary>"house" for a one- or two-family dwelling; "building" for any other use or none stated (never "house"
    /// on a building that isn't one).</summary>
    public static string Noun(string? use) => IsDwelling(use) ? "house" : "building";

    private static readonly Regex House = new(@"\bhouse\b", RegexOptions.CultureInvariant);
    private static readonly Regex HouseCap = new(@"\bHouse\b", RegexOptions.CultureInvariant);

    /// <summary>Words written for a house, said for this building ("This house has no stairs" → "This building has no
    /// stairs" on a day care). The law's words, quoted ("..."), are never changed (review round 1: §325-8B(1)'s "a one
    /// family house or a two-family house" was shown as "a one family building").</summary>
    public static string InBuildingWords(string words, string noun)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (noun == "house")
            return words;
        var parts = words.Split('"');
        for (var i = 0; i < parts.Length; i += 2)                 // the even parts are outside the quotes
            parts[i] = HouseCap.Replace(House.Replace(parts[i], noun), char.ToUpperInvariant(noun[0]) + noun[1..]);
        return string.Join('"', parts);
    }

    /// <summary>A mark's name in the form: without "Gordium: ", in the building's words, with what its number is:
    /// "(count)", or a length's unit as the form takes it (<paramref name="lengthUnit"/>, the project's: "(mm)"; feet
    /// when not given), an area's likewise (<paramref name="areaUnit"/>: "(m²)"; square feet when not given; review
    /// round 1: an area was labelled with the length unit, "(mm)").</summary>
    public static string Label(MarkDefinition m, string noun, string? lengthUnit = null, string? areaUnit = null)
    {
        var name = m.Name.StartsWith("Gordium: ", StringComparison.Ordinal) ? m.Name["Gordium: ".Length..] : m.Name;
        var unit = m.Kind == MarkValueKind.Length ? lengthUnit ?? LengthUnits.Feet.Symbol
            : m.Kind == MarkValueKind.Area ? areaUnit ?? AreaUnits.SquareFeet.Symbol : Marks.Unit(m);
        return InBuildingWords(name, noun) + (unit is not null ? $" ({unit})" : "");
    }

    /// <summary>What a check started with no address says: nothing is sent without it (Ben, 2026-12-08).</summary>
    public const string NoAddressSent = "Type the project's address first: it decides which codes apply. Nothing was checked.";

    /// <summary>The form's notice when a check sent nothing, in plain words from what is missing (never the marks'
    /// typing instructions): the street edge kept no longer on the lot (or matching two edges), the address, or the
    /// facts not set.</summary>

    public static string NothingSent(StreetRefusal refused, IReadOnlyList<MarkDefinition> notSet, string noun, string? lengthUnit = null,
                                     string? areaUnit = null)
    {
        ArgumentNullException.ThrowIfNull(notSet);
        if (refused == StreetRefusal.NoLongerAnEdge)
            return "The property line changed, so the street edge needs picking again. Nothing was checked.";
        if (refused == StreetRefusal.Ambiguous)
            return "The street edge matches two edges of the lot (an arc and its chord), so it needs picking again. Nothing was checked.";
        var names = notSet.Select(m => SetupSteps.Title(m, Label(m, noun, lengthUnit, areaUnit)).ToLowerInvariant()).ToList();
        if (notSet.Contains(Marks.Address))
            return NoAddressSent;
        if (notSet.Contains(Marks.Zone))
            return "Choose the zoning district first: it decides which rules apply. Nothing was checked" +
                   (names.Count > 1 ? $"; also not set: {string.Join(", ", names.Where(n => n != "zoning district"))}." : ".");
        return names.Count == 0 ? "Nothing was checked. Set the facts above, then Save and check."
            : $"Nothing was checked: not set: {string.Join(", ", names)}. Set them above, then Save and check.";
    }

    /// <summary>What a fact not set leaves when the architect checks anyway: each is needs review, never a pass.</summary>
    public static string SentWithout(MarkDefinition m, string noun, string? lengthUnit = null, string? areaUnit = null) =>
        m == Marks.Use ? "Use not set: every rule that turns on the use needs review."
        : m == Marks.LotSurveyed ? "Lot surveyed not set: the property line is read as traced from the tax map (its 2 ft accuracy), never as surveyed."
        : m == Marks.StreetEdge ? "Street edge not picked: the front yard, the yards measured from it and the lot width need review."
        : m == Marks.Zone ? "Zone not set: the district chooses the rules, so nothing can be checked without it."
        : m == Marks.Stories ? "Stories holds a count under 1 (a count is 1 or more), so it wasn't sent: height and stories need review."
        : $"{Label(m, noun, lengthUnit, areaUnit)}: what it holds isn't one of Gordium's words, so it wasn't sent: the rows it decides need review.";
}

/// <summary>The facts inside the building, as the checklist's lines.</summary>
public static class SetupChecklist
{
    /// <summary>Where a window's or door's row says it is when the room Revit gives it may not be its room
    /// (<see cref="OpeningSides.RoomUnsure"/>): listed with the ones serving no room, never under that room (GOD-220).</summary>
    public const string UnsurePlace = "room not known";

    /// <summary>A family or type name to the operation it says, the first that matches (windows, then doors).</summary>
    private static readonly (Regex Name, string Word)[] WindowOperations =
    [
        (Rx(@"\bcasement"), "Casement"), (Rx(@"\bdouble[\s_-]*hung"), "Double hung"), (Rx(@"\bsingle[\s_-]*hung"), "Single hung"),
        (Rx(@"\bawning"), "Awning"), (Rx(@"\bhopper"), "Hopper"), (Rx(@"\btilt[\s_-]*(and[\s_-]*)?turn"), "Tilt-turn"),
        (Rx(@"\bpivot"), "Pivot"), (Rx(@"\b(slider|sliding|glider)"), "Horizontal slider"), (Rx(@"\b(fixed|picture)\b"), "Fixed"),
    ];

    private static readonly (Regex Name, string Word)[] DoorOperations =
    [
        (Rx(@"\bpocket"), "Pocket door"), (Rx(@"\b(bi[\s_-]*fold|folding)"), "Folding door"),
        (Rx(@"\b(slid(ing|er)|glider)"), "Sliding door"),
        (Rx(@"\b(single|double)[\s_-]*(flush|panel|glass|glazed)|\b(flush|panel|hinged|swing|french)\b"), "Side-hinged door"),
    ];

    private static Regex Rx(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The operation word a type's family and name say, or null.</summary>
    internal static string? OperationFromName(string? family, string? name, bool door)
    {
        var text = string.Join(" ", new[] { family, name }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return (door ? DoorOperations : WindowOperations).FirstOrDefault(o => o.Name.IsMatch(text)).Word;
    }

    /// <summary>Whether any escape-route mark (a room's use, lock or pass-through, a door's exit) is set.</summary>
    internal static bool AnyRouteMark(RevitModel model) =>
        MarkReading.InDesign(model).Any(e =>
            new[] { Marks.Use, Marks.CanBeLocked, Marks.PassThrough, Marks.Exit }.Any(m =>
                MarkReading.KindOf(e) is MarkedKind.Room or MarkedKind.Door && m.Categories.Contains(e.BuiltInCategory)
                && MarkReading.Value(e, m) is { HasValue: true } v && (v.Text is null || !string.IsNullOrWhiteSpace(v.Text))));

    /// <summary>The word an element's mark holds, as the list writes it, when it is one of <paramref name="table"/>'s; else
    /// null (blank, or a word Gordium doesn't read: not stated).</summary>
    private static string? Word(MarkedElement e, MarkDefinition m, WordTable table) =>
        Marks.Text(MarkReading.Value(e, m)) is { } w && table.Of(w) is not null
            ? table.Words.First(x => string.Equals(x, w.Trim(), StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Each room a menu of <paramref name="table"/>'s words, under its level (GOD-21's drop-downs).</summary>
    private static List<PickElement> Pick(IEnumerable<MarkedElement> rooms, MarkDefinition m, WordTable table) =>
        [.. rooms.Select(r => new PickElement(r.UniqueId, RoomName(r), TickBoxes.LevelOf(r.LevelName), Word(r, m, table), table.Words))];

    /// <summary>A window's or door's tag alone ("WN01": its Mark), else its name.</summary>
    private static string Tag(MarkedElement e) => string.IsNullOrWhiteSpace(e.Number) ? OpeningName(e) : e.Number.Trim();

    private static string RoomName(MarkedElement e) => ElementNames.Of("Rooms", e.Name, e.Number, null, 0);

    private static string OpeningName(MarkedElement e) =>
        ElementNames.Of(MarkReading.KindOf(e) == MarkedKind.Door ? "Doors" : "Windows", e.Name, null, e.Number, 0);

    /// <summary>What an unconfirmed clear opening leaves, true of every type <paramref name="unconfirmed"/> holds: none is
    /// measured (a test stamp's included: the check refuses it), except one set on an eval's assumption while it holds (the
    /// check takes it: To confirm) and a stamp against a maker's parameter (the check decides): never "none is measured"
    /// over a size the check uses (review round 1 of the GOD-74 fix).</summary>
    internal static string ClearIfBlank(IReadOnlyList<MarkedElement> unconfirmed)
    {
        var stamps = unconfirmed.Select(e => Marks.Text(MarkReading.Value(e, Marks.ClearConfirmed))).ToList();
        var words = "Not confirmed: the check takes no clear opening, so the opening's size rules need review.";
        if (unconfirmed.Any(SetupFacts.AssumptionTaken))     // only one that still holds (review round 2)
            words += " Except one set on an assumption (To confirm): the check takes its size, where it fits the opening as drawn.";
        if (stamps.Any(s => !ClearStamp.IsTest(s) && InteriorReader.MappedName(s) is not null))
            words += " A stamp against a maker's parameter: the check decides.";
        return words;
    }

    private static string TypeName(MarkedElement e) =>
        string.Join(": ", new[] { e.Family, e.Name }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } l ? l : e.TypeUniqueId ?? e.UniqueId;

    private static string Feet(double? ft) => ft is { } f
        ? $"{(int)Math.Floor(f + 1e-9)}'-{Math.Round((f - Math.Floor(f + 1e-9)) * 12, 1).ToString("0.#", CultureInfo.InvariantCulture)}\""
        : "?";

    /// <summary>The room use (escape routes) a room's Revit Occupancy or Department suggests, where its name says nothing
    /// of its own (RevitNotes.NameSaysNothing), with the basis; null for none.</summary>
    private static (string Word, string Basis)? UseFromFields(MarkedElement r)
    {
        if (!RevitNotes.NameSaysNothing(r.Name))
            return null;
        foreach (var (where, text) in RevitNotes.ReadableFields(r))
            if (MarkingList.UseFromWholeText(text) is { } word)
                return (word, $"{where} is \"{text!.Trim()}\"");
        return null;
    }

    /// <summary>The line's Why?, with why some aren't asked where any isn't.</summary>
    internal static string WhyNotAsked(string why, int notAsked, string reason, Func<int, string> noun) =>
        notAsked == 0 ? why : $"{why} {notAsked} {noun(notAsked)} {(notAsked == 1 ? "isn't" : "aren't")} asked: {reason}.";

    /// <summary>The checklist: needed lines first (a blank one leaves a whole kind unread), then the others; each with
    /// its counts, the unset elements, why Gordium asks, and its suggestions.</summary>
    /// <param name="model">The model's marks (RevitMarks.Model).</param>
    /// <param name="sides">Each window's and door's rooms and level.</param>
    /// <param name="noun">The building in words.</param>
    /// <param name="routes">Show the escape-route lines (a building that isn't a house, or one already marked).</param>
    /// <param name="buildingCode">The Building Code governs: show the rooms' functions line (its occupant loads).</param>
    /// <param name="groupsTyped">The occupancy groups the form holds, chosen and not saved yet (null: as saved).</param>
    /// <param name="projectUse">The project's use the form holds (null: as saved): Residential is offered only for a
    /// building of dwelling units (<see cref="MarkingList.DwellingUses"/>).</param>
    /// <param name="checkedCode">The code the last check decided ("residential_code", "building_code"), while none of the
    /// facts that decide it has changed since; else null. With <paramref name="buildingCode"/>,
    /// it says which code's sections the suggestions cite (<see cref="StepThreeLaw.Code"/>).</param>
    public static IReadOnlyList<ChecklistLine> Build(RevitModel model, IReadOnlyList<OpeningSides> sides, string noun, bool routes,
                                                     bool buildingCode = false, string? groupsTyped = null, string? projectUse = null,
                                                     string? checkedCode = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(sides);
        var design = MarkReading.InDesign(model).ToList();
        var rooms = design.Where(e => MarkReading.KindOf(e) == MarkedKind.Room && e.Placement == RoomPlacement.Placed).ToList();
        var windows = design.Where(e => MarkReading.KindOf(e) == MarkedKind.Window).ToList();
        var doors = design.Where(e => MarkReading.KindOf(e) == MarkedKind.Door).ToList();
        var openings = windows.Concat(doors).ToList();
        var side = sides.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var roomById = rooms.ToDictionary(r => r.UniqueId, StringComparer.Ordinal);
        bool? Yes(MarkedElement e, MarkDefinition m) => Marks.YesNo(MarkReading.Value(e, m));
        // the code whose sections the suggestions cite: never the Residential Code's R318.2 on a building the Building Code
        // governs (live Revit check, 2026-12-20: an R-2 apartment building's doors to the outside were pre-ticked "Each
        // dwelling unit needs one exit door (R318.2): keep Yes on its main one")
        var code = StepThreeLaw.Code(buildingCode, checkedCode);

        // ---- sleeping rooms: suggested Yes from the name only; never a suggested No (it could hide a bedroom)
        var sleepingSuggested = new HashSet<string>(StringComparer.Ordinal);
        var sleepSuggestions = new List<Suggestion>();
        foreach (var r in rooms.Where(r => Yes(r, Marks.SleepingRoom) is null))
            if (r.Name is { } n && SleepingRooms.NameSays(n) is not null)
            {
                sleepingSuggested.Add(r.UniqueId);
                sleepSuggestions.Add(new(r.UniqueId, false, Marks.SleepingRoom, new MarkValue(true, 1), "Yes", RoomName(r),
                                         $"named \"{n.Trim()}\""));
            }
            else if (RevitNotes.Sleeping(r) is { } said)          // its Revit Occupancy or Department ("Bedroom")
            {
                sleepingSuggested.Add(r.UniqueId);
                sleepSuggestions.Add(new(r.UniqueId, false, Marks.SleepingRoom, new MarkValue(true, 1), "Yes", RoomName(r), said.Basis));
            }
        // how the Sleeping rooms page ticks each room from the model alone (marked, or ticked by its name, a bed drawn in it
        // or a note): a room it ticks is a bedroom here too, so its windows are pre-ticked like any bedroom's and the
        // escape page counts the same bedrooms it does (review round 2 of #546: a den with a bed was counted, never
        // pre-ticked)
        var pageTicks = SleepingRooms.Rows(model, null).ToDictionary(r => r.Id, r => r.Ticked, StringComparer.Ordinal);
        bool SleepingRoom(string? id) => id is not null && roomById.TryGetValue(id, out var r)
                                         && (Yes(r, Marks.SleepingRoom) == true || sleepingSuggested.Contains(r.UniqueId)
                                             || pageTicks.GetValueOrDefault(r.UniqueId));
        bool NotSleeping(string? id) => id is not null && roomById.TryGetValue(id, out var r) && Yes(r, Marks.SleepingRoom) == false;

        // ---- each window's operation, set or as its name says (for "operable")
        string? OperationOf(MarkedElement e) =>
            Marks.Text(MarkReading.Value(e, Marks.Operation)) ?? OperationFromName(e.Family, e.Name, MarkReading.KindOf(e) == MarkedKind.Door);

        // ---- which blank escape and exit marks the law makes moot: never asked (MootMarks; the checker decides again)
        OpeningSides? SideOf(MarkedElement e) => side.TryGetValue(e.UniqueId, out var s) ? s : null;
        var escapeMoot = openings.Where(o => Yes(o, Marks.EscapeOpening) is null && MootMarks.Escape(SideOf(o), roomById))
                                 .Select(o => o.UniqueId).ToHashSet(StringComparer.Ordinal);
        var exitMoot = doors.Where(d => Yes(d, Marks.ExitDoor) is null && MootMarks.Exit(SideOf(d), roomById))
                            .Select(d => d.UniqueId).ToHashSet(StringComparer.Ordinal);
        // every one moot: the checker leaves the kind unread (no door to the outside drawn may be one drawn some other
        // way), so each is asked as before, never a line done with nothing marked (review round 2)
        if (escapeMoot.Count > 0 && escapeMoot.Count == openings.Count)
            escapeMoot.Clear();
        if (exitMoot.Count > 0 && exitMoot.Count == doors.Count)
            exitMoot.Clear();

        // ---- escape openings
        // the architect's own note ("EGRESS": RevitNotes), read on a window or door that opens only: a fixed one can't be an
        // escape opening, whatever its note says, so it keeps main's suggestions (review of the final commit, 2026-12-06)
        RevitNotes.Note? Noted(MarkedElement o) =>
            string.Equals(OperationOf(o), "Fixed", StringComparison.OrdinalIgnoreCase) ? null : RevitNotes.EscapeOpening(o);
        var escapeSuggestions = new List<Suggestion>();
        var unsetOpenings = openings.Where(o => Yes(o, Marks.EscapeOpening) is null && !escapeMoot.Contains(o.UniqueId)).ToList();
        // each window by the room it serves as its row says it (Served, below: round 4 of #681, a bedroom's window onto a
        // porch drawn as a Room was suggested for the porch when Revit called the porch its From room)
        foreach (var group in windows.GroupBy(Served).Where(g => g.Key is not null && SleepingRoom(g.Key)))
        {
            var room = roomById[group.Key!];
            var only = Yes(room, Marks.SleepingRoom) is null ? $"; {RoomName(room)} is only suggested as a sleeping room" : "";
            var already = group.FirstOrDefault(w => Yes(w, Marks.EscapeOpening) == true);
            // never a window the architect marked No (it isn't their escape opening), nor a fixed one, nor one whose own note
            // says something else of it ("NOT EGRESS", "Egress?": RevitNotes.Contrary), which is never suggested Yes by any
            // rule (the labelling eval, 2026-12-06), nor one not asked (between two rooms: MootMarks), whose suggestion would
            // be taken away below and leave only the other windows' Nos (review round 2 of the labelling eval, 2026-12-06)
            var operable = group.Where(w => Yes(w, Marks.EscapeOpening) != false && !escapeMoot.Contains(w.UniqueId)
                                            && !string.Equals(OperationOf(w), "Fixed", StringComparison.OrdinalIgnoreCase)
                                            && RevitNotes.Contrary(w) is null).ToList();
            // the architect's own note first ("EGRESS" in its Comments or type name: RevitNotes), else the largest
            var noted = operable.Where(w => Noted(w) is not null)
                                .OrderByDescending(w => (w.TypeWidth ?? 0) * (w.TypeHeight ?? 0))
                                .ThenBy(w => w.UniqueId, StringComparer.Ordinal).FirstOrDefault();
            var chosen = already ?? noted ?? operable.OrderByDescending(w => (w.TypeWidth ?? 0) * (w.TypeHeight ?? 0))
                                            .ThenBy(w => w.UniqueId, StringComparer.Ordinal).FirstOrDefault();
            foreach (var w in group.Where(w => Yes(w, Marks.EscapeOpening) is null))
            {
                if (ReferenceEquals(w, chosen) && ReferenceEquals(w, noted))
                    escapeSuggestions.Add(new(w.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 1), "Yes", OpeningName(w),
                        $"{Noted(w)!.Basis}, in {RoomName(room)}, a sleeping room: your note, taken as its escape " +
                        $"opening{(OperationOf(w) is null ? " (its operation not set)" : "")}; the law measures its clear opening, " +
                        $"which the check reads once set{only}") { Noted = true });
                else if (ReferenceEquals(w, chosen))
                    escapeSuggestions.Add(new(w.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 1), "Yes", OpeningName(w),
                        $"the largest operable window of {RoomName(room)}, a sleeping room, by its frame ({Feet(w.TypeWidth)} x " +
                        $"{Feet(w.TypeHeight)}){(OperationOf(w) is null ? ", its operation not set" : "")}: the law measures its " +
                        $"clear opening, which the check reads once set{only}. If another window is the intended one, tick it and untick this one"));
                else if (Noted(w) is not null || (RevitNotes.Contrary(w) is not null
                                                  && !string.Equals(OperationOf(w), "Fixed", StringComparison.OrdinalIgnoreCase)))
                    continue;   // noted as an escape opening, or an operable one whose note says something else of it ("Egress?",
                                // "Andersen Egress Casement"): never a suggested No, doubt is read as nothing (review round)
                else if (chosen is not null)
                    escapeSuggestions.Add(new(w.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 0), "No", OpeningName(w),
                        $"{RoomName(room)}'s escape opening is {(already is not null ? "marked" : "suggested")} as {OpeningName(chosen)}; " +
                        StepThreeLaw.EscapeOne(code)));
                else if (string.Equals(OperationOf(w), "Fixed", StringComparison.OrdinalIgnoreCase))
                    escapeSuggestions.Add(new(w.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 0), "No", OpeningName(w),
                        "a fixed window doesn't open, so it can't be an escape opening"));
            }
        }
        foreach (var o in unsetOpenings.Where(o => escapeSuggestions.All(s => s.Element != o.UniqueId)))
        {
            side.TryGetValue(o.UniqueId, out var s);
            var touching = new[] { s?.FromRoom, s?.ToRoom }.Where(id => id is not null && roomById.ContainsKey(id)).ToList();
            // No only when every room it opens to is marked not a sleeping room (a room unmarked could be one)
            if (touching.Count > 0 && touching.All(NotSleeping) && Noted(o) is null && RevitNotes.Contrary(o) is null)
                escapeSuggestions.Add(new(o.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 0), "No", OpeningName(o),
                    $"it opens only to {string.Join(" and ", touching.Select(id => RoomName(roomById[id!])))}, marked not a sleeping room"));
        }

        // a window or door the architect noted as an escape opening anywhere else (a basement's, a room not marked):
        // suggested Yes on their own note, never a No
        foreach (var o in unsetOpenings.Where(o => escapeSuggestions.All(x => x.Element != o.UniqueId)))
            if (Noted(o) is { } note)
                escapeSuggestions.Add(new(o.UniqueId, false, Marks.EscapeOpening, new MarkValue(true, 1), "Yes", OpeningName(o),
                    $"{note.Basis}: your note") { Noted = true });
        escapeSuggestions.RemoveAll(x => escapeMoot.Contains(x.Element));

        // ---- exit doors: a door to the outside on the entry level (the lowest level with one)
        var exitSuggestions = new List<Suggestion>();
        bool HasRoom(string? id) => id is not null && roomById.ContainsKey(id);
        var outside = doors.Where(d => side.TryGetValue(d.UniqueId, out var s) && HasRoom(s.FromRoom) != HasRoom(s.ToRoom)).ToList();
        var entry = outside.Select(d => side[d.UniqueId]).Where(s => s.LevelElevation is not null)
                           .OrderBy(s => s.LevelElevation).FirstOrDefault();
        foreach (var d in doors.Where(d => Yes(d, Marks.ExitDoor) is null && !exitMoot.Contains(d.UniqueId)))
        {
            if (RevitNotes.ExitDoor(d) is { } note)               // the architect's own "EGRESS" on the door
            {
                exitSuggestions.Add(new(d.UniqueId, false, Marks.ExitDoor, new MarkValue(true, 1), "Yes", OpeningName(d),
                    $"{note.Basis}: your note. {StepThreeLaw.NotedExitDoor(code)}") { Noted = true });
                continue;
            }
            if (!side.TryGetValue(d.UniqueId, out var s))
                continue;
            // a door whose own note says something else of it ("NOT EGRESS", "Egress?": RevitNotes.Contrary) is never
            // suggested Yes, whatever else it is: the architect decides it (the labelling eval, 2026-12-06)
            if (outside.Contains(d) && entry is not null && s.LevelId == entry.LevelId && RevitNotes.Contrary(d) is null)
                exitSuggestions.Add(new(d.UniqueId, false, Marks.ExitDoor, new MarkValue(true, 1), "Yes", OpeningName(d),
                    $"a door to the outside on {entry.LevelName ?? "the lowest level"} (one side has no Room: outside, or a space " +
                    $"with no Room such as a garage); {entry.LevelName ?? "that level"} is taken as the entry level, the lowest " +
                    $"with a door to the outside. {StepThreeLaw.ExitDoor(code, routes)}"));
            // a Room that may be outdoors (a porch, a deck: MootMarks) leaves the door asked, as it may be the exit: never
            // a suggested No (review round 2 of the labelling eval, 2026-12-06)
            else if (HasRoom(s.FromRoom) && HasRoom(s.ToRoom) && !MootMarks.MayBeOutdoors(roomById[s.FromRoom!])
                     && !MootMarks.MayBeOutdoors(roomById[s.ToRoom!]))
                exitSuggestions.Add(new(d.UniqueId, false, Marks.ExitDoor, new MarkValue(true, 0), "No", OpeningName(d),
                    $"it is between two rooms ({RoomName(roomById[s.FromRoom!])} and {RoomName(roomById[s.ToRoom!])}), not a door to the outside"));
        }

        // ---- operations, per type
        var types = openings.Where(o => o.TypeUniqueId is not null).GroupBy(o => o.TypeUniqueId!, StringComparer.Ordinal).ToList();
        var opSuggestions = new List<Suggestion>();
        var opUnset = new List<string>();
        var opSet = 0;
        foreach (var t in types)
        {
            var first = t.First();
            var door = MarkReading.KindOf(first) == MarkedKind.Door;
            var word = Marks.Text(MarkReading.Value(first, Marks.Operation));
            if (word is not null && Operations.ForOpening(word, door) is not null)
            {
                opSet++;
                continue;
            }
            opUnset.AddRange(t.Select(e => e.UniqueId));
            if (word is null && OperationFromName(first.Family, first.Name, door) is { } suggested)
                opSuggestions.Add(new(t.Key, true, Marks.Operation, new MarkValue(true, Text: suggested), suggested, TypeName(first),
                    $"its family and type are named \"{TypeName(first)}\" ({t.Count()} {(door ? "door" : "window")}{(t.Count() == 1 ? "" : "s")})"));
        }

        // ---- the makers' clear openings, per type: confirmed by the architect's stamp only
        // confirmed only where the check confirms it: the stamp holding for the type's values now (ClearStamp.Why), and
        // never a test stamp (which the check refuses too) or an eval's assumption (To confirm: the check takes it, said on
        // the line), never any stamp at all
        // (GOD-74: a stamp for another size, a copied type or a test stamp read "confirmed" here while the check said the
        // clear opening needs review)
        var clearSet = types.Count(t => SetupFacts.ClearConfirmedNow(t.First()));
        var clearUnset = types.Where(t => !SetupFacts.ClearConfirmedNow(t.First())).SelectMany(t => t.Select(e => e.UniqueId)).ToList();
        var clearNotes = ClearPrefills.Plan(model).Select(p => p.Line).ToList();
        // a type whose stamp no longer holds: said why, so it is confirmed again (GOD-74, review round 1)
        clearNotes.AddRange(types.Where(t => Marks.Text(MarkReading.Value(t.First(), Marks.ClearConfirmed)) is not null
                                             && !SetupFacts.ClearConfirmedNow(t.First()))
                                 .Select(t => $"{TypeName(t.First())}: {SetupFacts.ClearStampWhy(t.First())}")
                                 .OrderBy(n => n, StringComparer.Ordinal));   // by type name, before the confirmed ones (review round 1)
        // each type confirmed, with the Clear source its stamp confirmed, so a size taken from a made-up or wrong source is
        // seen (GOD-74, agreed in the Dec 21 review: "each confirmed type shows its source"); on the page, never in the
        // card's tooltip (one line a type: review round 2)
        var clearSources = types.Where(t => SetupFacts.ClearConfirmedNow(t.First()))
                                .Select(t => $"{TypeName(t.First())}: {SetupFacts.ConfirmedWords(t.First())}")
                                .OrderBy(n => n, StringComparer.Ordinal).ToList();

        string Blank(MarkDefinition m) => SetupWords.InBuildingWords(m.Description, noun);
        // each window and door asked, with the room it serves (sleeping rooms first), its size and what its mark holds, for
        // the tick boxes (GOD-21 idea 2, extended to the openings: Ben 2026-12-19); never one not asked (MootMarks)
        // never the room Revit gives one that may not be its room (RoomUnsure): it serves none here, as in the check (GOD-220)
        // between a room and one maybe outdoors (a balcony, a porch drawn as a Room) the indoor room's, whichever side Revit
        // calls From (round 3 of #681: a bedroom's balcony door swinging in served the balcony, and the bedroom was named
        // as having no escape window linked)
        string? Served(MarkedElement o)
        {
            if (!side.TryGetValue(o.UniqueId, out var s) || s.RoomUnsure is not null)
                return null;
            var from = s.FromRoom is { } f && roomById.ContainsKey(f) ? f : null;
            var to = s.ToRoom is { } t && roomById.ContainsKey(t) ? t : null;
            if (from is not null && to is not null && MootMarks.MayBeOutdoors(roomById[from]) && !MootMarks.MayBeOutdoors(roomById[to]))
                return to;
            return from ?? to;
        }
        // in the flat tick list's order (Ben, 2026-12-20): by apartment (or level), a bedroom's openings before the
        // others' so its windows sit together, then by room and mark; those serving no room last
        List<YesNoElement> Openings(IEnumerable<MarkedElement> of, MarkDefinition m, HashSet<string> moot) =>
            [.. of.Where(o => !moot.Contains(o.UniqueId)).Select(o => (o, room: Served(o) is { } id ? roomById[id] : null))
                  .OrderBy(x => x.room is null ? 1 : 0)
                  .ThenBy(x => x.room is null ? "" : RoomNames.SortKey(GroupOf(x.room)), StringComparer.OrdinalIgnoreCase)
                  .ThenBy(x => SleepingRoom(x.room?.UniqueId) ? 0 : 1)
                  .ThenBy(x => x.room is null ? "" : RoomNames.SortKey(RowName(x.room)), StringComparer.OrdinalIgnoreCase)
                  .ThenBy(x => x.room?.UniqueId ?? "", StringComparer.Ordinal)
                  .ThenBy(x => RoomNames.SortKey(Tag(x.o)), StringComparer.OrdinalIgnoreCase)
                  .Select(x => new YesNoElement(x.o.UniqueId, OpeningName(x.o), null, Yes(x.o, m))
            {
                Room = x.room is { } r ? RoomName(r) : "", SleepingRoom = SleepingRoom(x.room?.UniqueId),
                Size = x.o.TypeWidth is not null || x.o.TypeHeight is not null ? $"{Feet(x.o.TypeWidth)} × {Feet(x.o.TypeHeight)}" : null,
                Door = MarkReading.KindOf(x.o) == MarkedKind.Door, Tag = Tag(x.o),
                Group = x.room is { } g ? GroupOf(g) : "",
                Place = x.room is { } p ? RowName(p) : side.TryGetValue(x.o.UniqueId, out var sd) && sd.RoomUnsure is not null ? UnsurePlace : "",
                Unit = x.room is { } u ? UnitKey(u) : null,
            })];
        // each bedroom and dwelling unit that needs one Yes (the flat tick lists, Ben 2026-12-20): a bedroom's own windows
        // and doors, under its apartment (from the rooms' numbers: a unit two or more rooms share, RoomNames.UnitOf) or
        // its level
        var unitOf = rooms.Where(r => RoomNames.UnitOf(r.Number) is not null).ToDictionary(r => r.UniqueId, r => RoomNames.UnitOf(r.Number)!, StringComparer.Ordinal);
        foreach (var lone in unitOf.GroupBy(kv => kv.Value).Where(g => g.Count() < 2).SelectMany(g => g).ToList())
            unitOf.Remove(lone.Key);                         // one room alone is no apartment (review round 3: "BR-1")
        // a prefix that may be its level's own number ("10-01" on Level 10, "L1-01" on Level 1) numbers the level, not a
        // unit (rounds 4 to 8: RoomNames.IsLevel)
        foreach (var level in rooms.Where(r => unitOf.TryGetValue(r.UniqueId, out var u) && RoomNames.IsLevel(u, r.LevelName)).Select(r => unitOf[r.UniqueId]).Distinct().ToList())
            foreach (var id in unitOf.Where(kv => kv.Value == level).Select(kv => kv.Key).ToList())
                unitOf.Remove(id);
        string GroupOf(MarkedElement r) => unitOf.TryGetValue(r.UniqueId, out var u) ? $"Apartment {u}" : TickBoxes.LevelOf(r.LevelName);
        string? UnitKey(MarkedElement r) => unitOf.TryGetValue(r.UniqueId, out var u) ? u : null;
        var escapeRows = new List<NeedsOne>();
        // the openings asked whose room isn't known, with the rooms they may be in (null: any)
        var unsureOf = openings.Where(o => !escapeMoot.Contains(o.UniqueId) && side.TryGetValue(o.UniqueId, out var u) && u.RoomUnsure is not null)
                               .Select(o => (o.UniqueId, side[o.UniqueId].MayBeIn)).Select(t => (Id: t.UniqueId, In: t.MayBeIn)).ToList();
        var served = openings.Where(o => !escapeMoot.Contains(o.UniqueId)).ToLookup(Served);
        // every room, one with no opening drawn too (it needs the architect: review round 3): which are bedrooms is the
        // Sleeping rooms page's, the draft's ticks over the model's (FlatTicks.Bedrooms; review round 1 of #546: a room
        // ticked there but not saved was never warned of), so each says how that page shows it from the model alone
        // (marked, or ticked by its name, a bed or a note) and whether the model holds it Yes
        var bedrooms = rooms;
        string RowName(MarkedElement r) => unitOf.ContainsKey(r.UniqueId) && !string.IsNullOrWhiteSpace(r.Name)
            // under its apartment the room's own name ("Bedroom 1"), its number added where two share a name
            ? rooms.Count(b => GroupOf(b) == GroupOf(r) && string.Equals(b.Name?.Trim(), r.Name.Trim(), StringComparison.OrdinalIgnoreCase)) > 1
                ? $"{r.Name.Trim()} ({r.Number!.Trim()})" : r.Name.Trim()
            : RoomName(r);
        foreach (var room in bedrooms.OrderBy(r => RoomNames.SortKey(GroupOf(r)), StringComparer.OrdinalIgnoreCase)
                                     .ThenBy(r => RoomNames.SortKey(RowName(r)), StringComparer.OrdinalIgnoreCase))
        {
            // named as its rows say it: "Bedroom 2, Apt 304" in an apartment, else its name and number, in normal case
            // (review round 1 of #546: "BEDROOM 2, Apartment 304"; live check of build 19: one form in one message)
            var said = RoomNames.NormalCase(RowName(room));
            escapeRows.Add(new(room.UniqueId, unitOf.TryGetValue(room.UniqueId, out var unit) ? $"{said}, Apt {unit}" : said,
                               GroupOf(room), [.. served[room.UniqueId].Select(o => o.UniqueId)])
            { Taken = SleepingRoom(room.UniqueId), Maybe = [.. unsureOf.Where(u => u.In is null || u.In.Contains(room.UniqueId)).Select(u => u.Id)], Level = room.LevelName?.Trim() ?? "" });
        }
        // a unit's doors to the outside, where the rooms' numbers name the units; a house (one unit) its doors to the
        // outside. A unit with a door to a room of no unit (a corridor, a shared hall: its real way out, between two
        // rooms and so never asked) needs none here: its only door asked may be a balcony's, and the confirmation would
        // wrongly call the unit without an exit door (review round 3 of #541).
        var exitRows = new List<NeedsOne>();
        var askedDoors = doors.Where(d => !exitMoot.Contains(d.UniqueId)).ToList();
        if (unitOf.Count > 0)
            foreach (var u in unitOf.Values.Distinct(StringComparer.Ordinal).OrderBy(RoomNames.SortKey, StringComparer.OrdinalIgnoreCase))
            {
                bool In(string? id) => id is not null && unitOf.TryGetValue(id, out var x) && x == u;
                bool Other(string? id) => id is not null && roomById.ContainsKey(id) && !In(id);
                var touching = doors.Where(d => side.TryGetValue(d.UniqueId, out var s) && In(s.FromRoom) != In(s.ToRoom)).ToList();
                if (touching.Any(d => side[d.UniqueId] is var s && (In(s.FromRoom) ? Other(s.ToRoom) : Other(s.FromRoom))))
                    continue;                                // a door into another room: the unit's way out isn't asked here
                var outOf = touching.Where(askedDoors.Contains).ToList();
                if (outOf.Count > 0)
                    exitRows.Add(new($"unit:{u}", $"Apt {u}", TickBoxes.LevelOf(rooms.First(r => In(r.UniqueId)).LevelName),
                                     [.. outOf.Select(d => d.UniqueId)]));
            }
        // a house of one dwelling unit only (review round 8): a two-family or attached house, or one with an accessory
        // dwelling unit, has an exit door per unit (RCNYS R318.2), so "the house" needing one would misstate it
        else if (noun == "house" && projectUse is { } one && one.StartsWith("one_family_detached", StringComparison.Ordinal)
                 && Marks.YesNo(SetupFacts.Get(model, Marks.AccessoryDwellingUnit)) != true)
        {
            var out1 = outside.Where(askedDoors.Contains).ToList();   // doors to the outside (one side no Room)
            if (out1.Count > 0)
                exitRows.Add(new("unit:house", "The house", "", [.. out1.Select(d => d.UniqueId)]));
        }
        var lines = new List<ChecklistLine>
        {
            new("sleeping_room", Marks.SleepingRoom, "Sleeping room", "rooms",
                rooms.Count(r => Yes(r, Marks.SleepingRoom) is not null), rooms.Count,
                rooms.Where(r => Yes(r, Marks.SleepingRoom) is null).Select(r => r.UniqueId).ToList(), false, true,
                "Revit doesn't record what a room is used for, and the law's test is the use (a room used or meant for sleeping), not its name.",
                Blank(Marks.SleepingRoom), sleepSuggestions, []),
            new("escape_opening", Marks.EscapeOpening, "Escape opening", "windows and doors",
                openings.Count - escapeMoot.Count - unsetOpenings.Count, openings.Count - escapeMoot.Count,
                unsetOpenings.Select(o => o.UniqueId).ToList(), false, true,
                WhyNotAsked("Which opening is a room's emergency escape and rescue opening is the design's intent; Revit doesn't record it.",
                            escapeMoot.Count, MootMarks.EscapeWhy, n => n == 1 ? "window or door" : "windows and doors"),
                Blank(Marks.EscapeOpening), escapeSuggestions, [])
            { NotAsked = escapeMoot.Count, YesNo = Openings(openings, Marks.EscapeOpening, escapeMoot), NeedsOne = escapeRows },
            new("exit_door", Marks.ExitDoor, "Exit door", "doors",
                doors.Count(d => Yes(d, Marks.ExitDoor) is not null), doors.Count - exitMoot.Count,
                doors.Where(d => Yes(d, Marks.ExitDoor) is null && !exitMoot.Contains(d.UniqueId)).Select(d => d.UniqueId).ToList(), false, true,
                WhyNotAsked($"Which door is the {noun}'s required exit is the design's intent; Revit doesn't record it.",
                            exitMoot.Count, MootMarks.ExitWhy, n => n == 1 ? "door" : "doors"),
                Blank(Marks.ExitDoor), exitSuggestions, [])
            { NotAsked = exitMoot.Count, YesNo = Openings(doors, Marks.ExitDoor, exitMoot), NeedsOne = exitRows },
            new("operation", Marks.Operation, "Operation", "window and door types", opSet, types.Count, opUnset, true, false,
                "Revit's families don't say how a window or door opens in a way Gordium can read, and the law measures each kind's opening its own way.",
                Blank(Marks.Operation), opSuggestions, [])
            {
                // each type a menu of its own kind's words (a door's never a window's), under Windows or Doors (GOD-21)
                Picks = [.. types.Select(t => t.First()).OrderBy(e => MarkReading.KindOf(e) == MarkedKind.Door ? 1 : 0).Select(e =>
                {
                    var door = MarkReading.KindOf(e) == MarkedKind.Door;
                    var word = Marks.Text(MarkReading.Value(e, Marks.Operation));
                    var words = door ? Operations.Words.Where(w => Operations.ForDoor(w) is not null).ToList() : Operations.Words;
                    return new PickElement(e.TypeUniqueId!, TypeName(e), door ? "Doors" : "Windows",
                                           Operations.ForOpening(word, door) is not null ? words.First(w => string.Equals(w, word!.Trim(), StringComparison.OrdinalIgnoreCase)) : null,
                                           words, OnType: true);
                })],
            },
            new("clear_opening", Marks.ClearConfirmed, "Clear opening confirmed", "window and door types", clearSet, types.Count,
                clearUnset, true, false,
                "The law needs the clear opening; Revit stores the frame size. Gordium fills a maker's published clear opening as a " +
                "draft only where it holds that maker's data for the exact product; otherwise take it from the maker's tables.",
                ClearIfBlank(types.Select(t => t.First()).Where(e => !SetupFacts.ClearConfirmedNow(e)).ToList()), [], clearNotes)
            {
                UnsetNames = [.. types.Where(t => !SetupFacts.ClearConfirmedNow(t.First()))
                                      .Select(t => $"{TypeName(t.First())} ({t.Count()})")],
                // each unconfirmed type's tag beside its name, where the architect looks: never only on a done line
                UnsetTags = [.. types.Where(t => !SetupFacts.ClearConfirmedNow(t.First())).Select(t => SetupFacts.ClearTag(t.First()))],
                Sources = clearSources,
            },
        };
        if (routes)
        {
            var useSuggestions = rooms.Where(r => Marks.Text(MarkReading.Value(r, Marks.Use)) is null)
                .Select(r => MarkingList.UseFromName(r.Name) is { } named ? (Room: r, Word: named, Basis: $"named \"{r.Name!.Trim()}\"")
                             : UseFromFields(r) is { } read ? (Room: r, Word: read.Word, Basis: read.Basis) : (Room: r, Word: (string?)null, Basis: ""))
                .Where(x => x.Word is not null)
                .Select(x => new Suggestion(x.Room.UniqueId, false, Marks.Use, new MarkValue(true, Text: x.Word), x.Word!, RoomName(x.Room),
                                            x.Basis)).ToList();
            int Given(MarkDefinition m, IEnumerable<MarkedElement> of, Func<MarkValue?, bool> ok) => of.Count(e => ok(MarkReading.Value(e, m)));
            string? LevelOfDoor(MarkedElement d) => side.TryGetValue(d.UniqueId, out var s) ? s.LevelName : null;
            List<string> NotGiven(MarkDefinition m, IEnumerable<MarkedElement> of, Func<MarkValue?, bool> ok) =>
                of.Where(e => !ok(MarkReading.Value(e, m))).Select(e => e.UniqueId).ToList();
            bool Use(MarkValue? v) => RoomUses.Table.Of(Marks.Text(v)) is not null;
            bool YesNoSet(MarkValue? v) => Marks.YesNo(v) is not null;
            bool ExitSet(MarkValue? v) => ExitKinds.Table.Of(Marks.Text(v)) is not null;
            const string route = "A route never passes through a room left blank, and a door left blank is not an exit (Gordium never guesses one).";
            lines.Add(new("room_use", Marks.Use, "Room use (escape routes)", "rooms", Given(Marks.Use, rooms, Use), rooms.Count,
                          NotGiven(Marks.Use, rooms, Use), false, false,
                          "What each room is (a corridor, a kitchen, a closet) decides whether an escape route may pass through it; Revit doesn't record it.",
                          route, useSuggestions, [])
                      { Picks = Pick(rooms, Marks.Use, RoomUses.Table) });
            // each room with what its mark holds, for the tick boxes (GOD-21 idea 2): a blank stays blank (null)
            List<YesNoElement> Each(MarkDefinition m) =>
                [.. rooms.Select(r => new YesNoElement(r.UniqueId, RoomName(r), r.LevelName, Marks.YesNo(MarkReading.Value(r, m))))];
            lines.Add(new ChecklistLine("can_be_locked", Marks.CanBeLocked, "Can be locked", "rooms", Given(Marks.CanBeLocked, rooms, YesNoSet), rooms.Count,
                          NotGiven(Marks.CanBeLocked, rooms, YesNoSet), false, false,
                          "Whether a room can be locked against those passing through is hardware and operation, not drawn in Revit.", route, [], [])
                      { YesNo = Each(Marks.CanBeLocked) });
            // asked of every room, a corridor too: the checker reads each answer of a corridor's (blank: it is never crossed,
            // routes/floor.py _room and decision 1a's "No lockable or pass_through: not crossable"; Yes: occupant_load.py;
            // No: discharge_level.py), so none is "changes nothing" (review round 5)
            lines.Add(new ChecklistLine("pass_through", Marks.PassThrough, "Pass through", "rooms", Given(Marks.PassThrough, rooms, YesNoSet), rooms.Count,
                          NotGiven(Marks.PassThrough, rooms, YesNoSet), false, false,
                          "Whether a room is accessory to those it serves, with a discernible path (IBC 1014.2 item 1), is the design's intent.", route, [], [])
                      { YesNo = Each(Marks.PassThrough) });
            // only the exits are marked: every other door stays blank (not an exit), so the line counts the exits
            var exits = Given(Marks.Exit, doors, ExitSet);
            lines.Add(new("exit", Marks.Exit, "Exits", "doors", exits, doors.Count,
                          NotGiven(Marks.Exit, doors, ExitSet), false, false,
                          "Which doors are the building's exits, and which kind (IBC 1016.1's list), is the design's intent; " +
                          "mark only the exits (every other door stays blank).", route, [], [])
            {
                // each door a menu: the kinds, or "Not an exit" (Save writes it blank: not an exit is the blank's meaning)
                Picks = [.. doors.Select(d => new PickElement(d.UniqueId, OpeningName(d), TickBoxes.LevelOf(LevelOfDoor(d)), Word(d, Marks.Exit, ExitKinds.Table), ExitKinds.Words))],
                NoneWord = PickLists.NotAnExit,
                DoneWhen = exits > 0,
                CountWords = $"Exits: {exits} {(exits == 1 ? "door" : "doors")} marked as {(exits == 1 ? "an exit" : "exits")}",
            });
        }
        if (buildingCode)
            lines.Add(FunctionLine(model, rooms, doors, side, groupsTyped, projectUse ?? Marks.Text(SetupFacts.Get(model, Marks.Use))));
        // each line's saved values, counted from the marks on its elements (a type's once), never a blank
        IReadOnlyList<MarkedElement> Counted(ChecklistLine l) => l.Key switch
        {
            "escape_opening" or "operation" or "clear_opening" => openings,
            "exit_door" or "exit" => doors,
            _ => rooms,
        };
        return [.. lines.Select(l => WithSaved(l, Counted(l)))];
    }

    /// <summary><paramref name="l"/> with its saved values (<see cref="ChecklistLine.Saved"/>) read from
    /// <paramref name="elements"/>: a Yes / No mark said Yes or No (a sleeping room "Sleeping" or "Not sleeping"), a word
    /// as the mark holds it (its first letter capital), the clear opening's stamp "Confirmed"; a type's mark counted once
    /// per type, its every instance selected.</summary>
    private static ChecklistLine WithSaved(ChecklistLine l, IReadOnlyList<MarkedElement> elements)
    {
        string? Words(MarkedElement e)
        {
            var v = MarkReading.Value(e, l.Mark);
            if (Marks.YesNo(v) is { } yes)
                return l.Mark == Marks.SleepingRoom ? (yes ? "Sleeping" : "Not sleeping") : yes ? "Yes" : "No";
            if (Marks.Text(v) is not { } text)
                return null;
            // the clear opening's stamp "Confirmed" only where it holds as the check reads it, a test stamp "Test stamp", an
            // eval's assumption "To confirm",
            // any other "Not confirmed now" (GOD-74: never "Confirmed" over a stamp the check doesn't take)
            if (l.Mark == Marks.ClearConfirmed)
                return SetupFacts.ClearTag(e);                // as its note says (review round 4)
            return char.ToUpperInvariant(text[0]) + text[1..];
        }
        var groups = l.PerType
            ? elements.Where(o => o.TypeUniqueId is not null).GroupBy(o => o.TypeUniqueId!, StringComparer.Ordinal)
                      .Select(t => (Words: Words(t.First()), Ids: t.Select(e => e.UniqueId).ToList())).ToList()
            : elements.Select(e => (Words: Words(e), Ids: new List<string> { e.UniqueId })).ToList();
        var saved = groups.Where(g => g.Words is not null).ToList();
        return l with
        {
            Saved = [.. saved.GroupBy(g => g.Words!, StringComparer.Ordinal).Select(g => (g.Key, g.Count()))],
            SavedIds = [.. saved.SelectMany(g => g.Ids)],
        };
    }

    /// <summary>The rooms' Table 1004.5 functions (the Building Code's occupant loads), with a suggestion from each unset
    /// room's name (<see cref="MarkingList.FunctionFromName"/>), written only when accepted. Never one for a room an
    /// exit enclosure or exit passageway door opens onto (either side: the enclosure, never guessed which), a corridor,
    /// a closet or a toilet. Not needed to check: a room left blank has its occupant load at needs review. The groups
    /// are those the form holds (<c>groupsTyped</c>: chosen and not saved yet, else as saved; review round 1: a
    /// suggestion is written by Accept, apart from Save, so it is offered on what the form shows).</summary>
    private static ChecklistLine FunctionLine(RevitModel model, List<MarkedElement> rooms, List<MarkedElement> doors,
                                              Dictionary<string, OpeningSides> side, string? groupsTyped, string? projectUse)
    {
        var typed = groupsTyped ?? Marks.Text(SetupFacts.Get(model, Marks.OccupancyGroups));
        var groups = typed is null ? null : OccupancyGroupWords.Parse(typed);
        var enclosed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in doors)
            if (ExitKinds.Table.Of(Marks.Text(MarkReading.Value(d, Marks.Exit))) is ExitKinds.Enclosure or ExitKinds.Passageway
                && side.TryGetValue(d.UniqueId, out var s))
                foreach (var id in new[] { s.FromRoom, s.ToRoom })
                    if (id is not null)
                        enclosed.Add(id);
        bool Set(MarkedElement r) => RoomFunctions.Of(Marks.Text(MarkReading.Value(r, Marks.RoomFunction))) is not null;
        var suggestions = new List<Suggestion>();
        foreach (var r in rooms.Where(r => Marks.Text(MarkReading.Value(r, Marks.RoomFunction)) is null && !enclosed.Contains(r.UniqueId)))
        {
            var use = RoomUses.Table.Of(Marks.Text(MarkReading.Value(r, Marks.Use)));
            // its name first; where the name says nothing of its own, its Revit Occupancy or Department (RevitNotes)
            var field = MarkingList.FunctionFromName(r.Name, use, groups, projectUse) is null && RevitNotes.NameSaysNothing(r.Name)
                ? RevitNotes.ReadableFields(r)
                            .Select(f => (f.Where, f.Text, Function: MarkingList.FunctionFromName(f.Text, use, groups, projectUse)))
                            .FirstOrDefault(f => f.Function is not null)
                : default;
            if ((MarkingList.FunctionFromName(r.Name, use, groups, projectUse) ?? field.Function) is not { } function)
                continue;
            var word = RoomFunctions.Table.WordFor(function);
            var basis = use == "accessory_storage" && function == "accessory_storage_mechanical"
                ? $"its {Marks.Use.Name} is Accessory storage"
                : (field.Function is not null ? $"{field.Where} is \"{field.Text!.Trim()}\"" : $"named \"{r.Name!.Trim()}\"") + (function == "residential"
                    ? $"; a building of dwelling units ({projectUse!.Replace('_', ' ')}, Group {string.Join(", ", groups!)}), so a room inside a " +
                      "dwelling unit (a shared lounge or dining room is Assembly unconcentrated instead)" : "");
            suggestions.Add(new(r.UniqueId, false, Marks.RoomFunction, new MarkValue(true, Text: word), word, RoomName(r), basis));
        }
        // counted: every room but those left blank by design (a room whose Use is a corridor, a closet or a toilet, and
        // the exit enclosure itself), unless it has one set (review round 1: the line never read done)
        var exits = EnteredExits(doors, side);
        bool BlankByDesign(MarkedElement r) => exits.ContainsKey(r.UniqueId)
            || RoomUses.Table.Of(Marks.Text(MarkReading.Value(r, Marks.Use))) is "corridor" or "closet" or "toilet";
        // typed at all: a word not in the list is the architect's too, counted and said (review round 6: on a closet it
        // was dropped unsaid, and read as no load of its own)
        string? Typed(MarkedElement r) => Marks.Text(MarkReading.Value(r, Marks.RoomFunction));
        var counted = rooms.Where(r => Typed(r) is not null || !BlankByDesign(r)).ToList();
        var unlisted = counted.Where(r => Typed(r) is not null && !Set(r)).ToList();
        // a function on a corridor or on the exit enclosure contradicts it (it holds no load of its own: the story's load
        // is then not worked out), so it is still to clear, never set (review round 3: the line read done)
        // an outdoor word on a corridor is none: the checker reads that room as outdoors whatever its use (an exterior
        // balcony a corridor runs along), so it is never one to clear (review round 4 of the outdoor rooms PR)
        bool Outdoor(MarkedElement r) =>
            RoomFunctions.Of(Marks.Text(MarkReading.Value(r, Marks.RoomFunction))) is { } f && RoomFunctions.Outdoor.Contains(f);
        bool Contradicts(MarkedElement r) => Set(r) && (exits.ContainsKey(r.UniqueId)
            || RoomUses.Table.Of(Marks.Text(MarkReading.Value(r, Marks.Use))) == "corridor" && !Outdoor(r));
        bool Done(MarkedElement r) => Set(r) && !Contradicts(r);
        // what each is, in the words of the door that enters it (review round 4: an exit passageway isn't a stair)
        string What(MarkedElement r) => exits.TryGetValue(r.UniqueId, out var kind)
            ? (kind == ExitKinds.Passageway ? "an exit passageway" : "an exit stair enclosure") : "a corridor";
        var clear = counted.Where(Contradicts).Select(r =>
            $"{RoomName(r)}: clear its {Marks.RoomFunction.Name} ({What(r)} holds no occupant load of its own; with one " +
            "stated, its story's load isn't worked out)").ToList();
        // on a corridor or the exit a word is to clear whatever it is (a listed one would be listed to clear: review round 7)
        bool ClearOnly(MarkedElement r) => exits.ContainsKey(r.UniqueId)
            || RoomUses.Table.Of(Marks.Text(MarkReading.Value(r, Marks.Use))) == "corridor";
        var notes = clear.Concat(unlisted.Select(r =>
            $"{RoomName(r)}: its {Marks.RoomFunction.Name} is \"{Typed(r)}\", not one of Table 1004.5's words, so its load " +
            (ClearOnly(r) ? $"and its story's need review: clear it ({What(r)} holds no occupant load of its own)"
                          : "and its story's need review: choose one from the list, or clear it"))).ToList();
        var done = counted.Count(Done);
        var line = new ChecklistLine("room_function", Marks.RoomFunction, "Room function (occupant loads)", "rooms", done, counted.Count,
                   counted.Where(r => !Done(r)).Select(r => r.UniqueId).ToList(), false, false,
                   "What each room is used for, in Table 1004.5's words, gives its occupant load factor; Revit doesn't record it.",
                   $"A room whose {Marks.Use.Name} is Corridor, Closet or Toilet, and an exit stair enclosure or exit passageway, " +
                   "stay blank (they aren't counted here unless one holds a function); any other room left blank has its occupant " +
                   "load, and its story's, at needs review.",
                   suggestions, notes);
        // the rooms to clear said in the count itself, never only behind "Why?" (review round 4: "Select 2" read as to set)
        line = line with { Picks = [.. Pick(counted, Marks.RoomFunction, RoomFunctions.Table).Select(p => p with { Words = RoomFunctions.Menu })] };
        if (clear.Count == 0 && unlisted.Count == 0)
            return line;
        var said = new List<string>();
        if (clear.Count > 0)
            said.Add($"{clear.Count} to clear (a function on {(clear.Count == 1 ? "a corridor or an exit" : "corridors or exits")}: " +
                     $"{string.Join(", ", counted.Where(Contradicts).Select(RoomName))})");
        if (unlisted.Count > 0)
            said.Add($"{unlisted.Count} with a word not in the list ({string.Join(", ", unlisted.Select(RoomName))})");
        return line with { CountWords = $"Room function: {done} of {counted.Count} rooms set, {string.Join(", ", said)}" };
    }

    /// <summary>The rooms an exit stair enclosure or exit passageway door enters, as the route reader reads it
    /// (RouteReader.ExitId): of the two rooms it joins, the one whose every door between two rooms is an exit of that
    /// kind; none where both or neither are (never a guess: both stay counted). Review round 2: the occupied room on
    /// the door's other side was left uncounted.</summary>
    private static Dictionary<string, string> EnteredExits(List<MarkedElement> doors, Dictionary<string, OpeningSides> side)
    {
        string? KindOf(MarkedElement d) => ExitKinds.Table.Of(Marks.Text(MarkReading.Value(d, Marks.Exit)));
        bool Only(string room, string kind) => doors
            .Where(d => side.TryGetValue(d.UniqueId, out var s) && (s.FromRoom == room || s.ToRoom == room))
            .All(d => side[d.UniqueId] is { FromRoom: null } or { ToRoom: null } || KindOf(d) == kind);
        var entered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in doors)
            if (KindOf(d) is ExitKinds.Enclosure or ExitKinds.Passageway && side.TryGetValue(d.UniqueId, out var s)
                && s.FromRoom is { } a && s.ToRoom is { } b)
            {
                var kind = KindOf(d)!;
                var enters = new[] { a, b }.Where(x => Only(x, kind)).ToList();
                if (enters.Count == 1)
                    entered[enters[0]] = kind;
            }
        return entered;
    }
}

/// <summary>A length unit the Setup form shows and takes a length mark in: its symbol, its words, the feet in one of it,
/// and whether it is the project's own (false: the project's units aren't ones Gordium reads, and feet are used).</summary>
public sealed record LengthUnit(string Symbol, string Words, double PerFoot, bool Known = true)
{
    /// <summary>What it measures, for the form's words: "length" (per foot), or "area" (an <see cref="AreaUnits"/> unit:
    /// <see cref="PerFoot"/> is then per square foot).</summary>
    public string Quantity { get; init; } = "length";

    /// <summary>A number typed in this unit, in feet: typed / units per foot, as Revit converts it (6.096 m is exactly
    /// 20 ft; times a feet-per-unit factor gave 19.999999999999996, which fails 20 ft).</summary>
    public double ToFeet(double typed) => typed / PerFoot;

    /// <summary>A length in feet, in this unit.</summary>
    public double FromFeet(double feet) => feet * PerFoot;
}

/// <summary>The project's length display unit (<c>RevitModel.DisplayUnits</c>, Revit's unit type id) as the Setup form
/// uses it, so a length typed there is the length Revit's own dialogs show for the same number (review round 2 of
/// change 20: feet typed in a meters project's dialog were 3.28 times too long).</summary>
public static class LengthUnits
{
    public static readonly LengthUnit Feet = new("ft", "feet", 1);

    private static readonly (string Id, LengthUnit Unit)[] Table =
    [
        ("feet", Feet), ("feetFractionalInches", Feet),
        ("inches", new("in", "inches", 12)), ("fractionalInches", new("in", "inches", 12)),
        ("millimeters", new("mm", "millimeters", 304.8)), ("centimeters", new("cm", "centimeters", 30.48)),
        ("decimeters", new("dm", "decimeters", 3.048)),
        ("meters", new("m", "meters", 0.3048)), ("metersCentimeters", new("m", "meters", 0.3048)),
    ];

    /// <summary>The unit of a Revit unit type id ("autodesk.unit.unit:millimeters-1.0.1"; "Feet", the reader's default,
    /// is feet); feet, marked not known, for any other (said beside the field, never a guessed conversion).</summary>
    public static LengthUnit Of(string? typeId)
    {
        if (string.IsNullOrWhiteSpace(typeId) || typeId == "Feet")
            return Feet;
        var colon = typeId.IndexOf(':', StringComparison.Ordinal);
        var id = (colon >= 0 ? typeId[(colon + 1)..] : typeId).Split('-')[0];
        return Table.FirstOrDefault(t => t.Id == id).Unit ?? Feet with { Known = false };
    }

    /// <summary>A length in feet as the form shows it in <paramref name="unit"/> (to 6 places, so 22.5 ft is 6858 mm,
    /// never 6858.000000000001), or null. An area likewise, from square feet in an <see cref="AreaUnits"/> unit.</summary>
    public static string? Shown(double? feet, LengthUnit unit) =>
        feet is { } f ? Math.Round(unit.FromFeet(f), 6).ToString("0.######", CultureInfo.InvariantCulture) : null;
}

/// <summary>The project's area display unit (<c>RevitModel.AreaDisplayUnits</c>) as the Setup form uses it, so an area
/// typed there is the area Revit's own dialogs show for the same number: each unit with how many of it make one square
/// foot (Revit's internal unit, which the mark holds and the check reads).</summary>
public static class AreaUnits
{
    public static readonly LengthUnit SquareFeet = new("sq ft", "square feet", 1) { Quantity = "area" };

    private static readonly (string Id, LengthUnit Unit)[] Table =
    [
        ("squareFeet", SquareFeet),
        ("squareInches", new("sq in", "square inches", 144) { Quantity = "area" }),
        ("squareMeters", new("m²", "square meters", 0.09290304) { Quantity = "area" }),
        ("squareCentimeters", new("cm²", "square centimeters", 929.0304) { Quantity = "area" }),
        ("squareMillimeters", new("mm²", "square millimeters", 92903.04) { Quantity = "area" }),
    ];

    /// <summary>The unit of a Revit unit type id ("autodesk.unit.unit:squareMeters-1.0.1"; "SquareFeet", the reader's
    /// default, is square feet); square feet, marked not known, for any other (said beside the field, never a guessed
    /// conversion).</summary>
    public static LengthUnit Of(string? typeId)
    {
        if (string.IsNullOrWhiteSpace(typeId) || typeId == "SquareFeet")
            return SquareFeet;
        var colon = typeId.IndexOf(':', StringComparison.Ordinal);
        var id = (colon >= 0 ? typeId[(colon + 1)..] : typeId).Split('-')[0];
        return Table.FirstOrDefault(t => t.Id == id).Unit ?? SquareFeet with { Known = false };
    }
}
