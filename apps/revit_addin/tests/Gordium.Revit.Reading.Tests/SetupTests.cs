using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Setup form's decisions (Setup.cs; docs/decisions/2026-11-22_setup_form.md), without Revit: which facts it
/// lists and how each is entered, what a Save writes (only what the architect chose: a blank stays blank), that a
/// suggestion is never written by itself and each says what it is based on, when the form shows and when the check runs
/// by itself, that a write makes results stale, and the words by building type.</summary>
public sealed class SetupTests
{
    // ---- a small house: two bedrooms, a living room, a hall; windows and doors with their rooms --------------------

    private static MarkValue YesNo(bool? v) => v is { } b ? new(true, b ? 1 : 0) : new(false, 0);

    private static MarkedElement Room(string id, string name, bool? sleeping = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, Placement = RoomPlacement.Placed,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(sleeping) },
    };

    private static MarkedElement Window(string id, string type, string family, double w, double h, bool? escape = null, string? operation = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Windows, Name = type, Family = family, Number = id, TypeUniqueId = "t-" + family + type,
        TypeWidth = w, TypeHeight = h,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(escape) },
        Type = operation is null ? new Dictionary<Guid, MarkValue>() : new Dictionary<Guid, MarkValue> { [Marks.Operation.Guid] = new(true, Text: operation) },
    };

    private static MarkedElement Door(string id, string family = "Single-Flush", bool? exit = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = "36\" x 80\"", Family = family, Number = id, TypeUniqueId = "t-" + family,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(null), [Marks.ExitDoor.Guid] = YesNo(exit) },
    };

    private static readonly MarkedElement[] House =
    [
        Room("bed1", "Bedroom 1"), Room("bed2", "BR 2"), Room("living", "Living", sleeping: false), Room("hall", "Hall"),
        Window("w1", "36 x 60", "Casement", 3, 5), Window("w2", "48 x 60", "Fixed", 4, 5), Window("w3", "24 x 36", "Casement", 2, 3),
        Window("w4", "36 x 48", "Double Hung", 3, 4), Window("w5", "36 x 48", "Double Hung", 3, 4),
        Door("front"), Door("bed1door"), Door("upper", "Exterior Single"),
    ];

    private static readonly OpeningSides[] Sides =
    [
        new("w1", "bed1", null, "L1", "Level 1", 0), new("w2", "bed1", null, "L1", "Level 1", 0), new("w3", "bed1", null, "L1", "Level 1", 0),
        new("w4", "living", null, "L1", "Level 1", 0), new("w5", "hall", null, "L1", "Level 1", 0),
        new("front", "hall", null, "L1", "Level 1", 0), new("bed1door", "bed1", "hall", "L1", "Level 1", 0),
        new("upper", null, "bed2", "L2", "Level 2", 10),
    ];

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null, params MarkedElement[] marked) =>
        new() { Document = "house.rvt", Marked = marked.Length == 0 ? House : marked, ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static readonly PlaceOptions Options = new(
        ["R-1a", "R-1b", "R-2a"],
        [("one_family_detached", "One-family dwelling, detached"), ("two_family_detached", "Two-family dwelling, detached"),
         ("day_care", "Day care center")],
        new Dictionary<string, IReadOnlyList<UseChoice>>
        {
            ["R-1b"] = [new("one_family_detached", "One-family dwelling, detached", true, null),
                        new("two_family_detached", "Two-family dwelling, detached", false, "by special permit (zoning chart p.2)")],
        });

    private static Dictionary<Guid, MarkValue> AllStated() => new()
    {
        [Marks.Zone.Guid] = new(true, Text: "R-1b"), [Marks.Use.Guid] = new(true, Text: "one_family_detached"),
        [Marks.LotSurveyed.Guid] = new(true, 1), [Marks.StreetEdge.Guid] = new(true, Text: StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(60, 0, 0))])),
        [Marks.ProjectWork.Guid] = new(true, Text: "New building"),
        // the five facts (Ben's decision 1 of 2026-12-06)
        [Marks.OccupancyGroups.Guid] = new(true, Text: "R-3"), [Marks.StoriesAboveGradePlane.Guid] = new(true, 2),
        [Marks.SprinklerSystem.Guid] = new(true, Text: "None"),
        [Marks.GroupsSetForUse.Guid] = new(true, Text: "one_family_detached"),   // the groups confirmed for this use (GOD-64)
    };

    private static SetupScreen Screen(RevitModel model, SetupDraft? draft = null, PlaceOptions? options = null) =>
        SetupScreen.Build(model, Sides, options ?? Options, draft);

    // ---- the project facts --------------------------------------------------------------------------------------

    /// <summary>Data, not a hand list: every mark Marks.All binds to Project Information is a field, exactly once, in
    /// a heading found from what it feeds, so the marks another branch adds there appear with no change here.</summary>
    [Fact]
    public void Every_project_information_mark_is_a_field_once()
    {
        var fields = Screen(Model()).Fields;
        // but the code books, ticked in the Codes tab, and the place, which goes with the address a Look up found
        // (SetupFacts.PlaceWrite): never typed
        var want = Marks.All.Where(m => m.Categories.Contains(Marks.ProjectInformation) && m != Marks.CodeBooks && m != Marks.Place).Select(m => m.Guid).Order().ToList();
        Assert.Equal(want, fields.Select(f => f.Mark.Guid).Order().ToList());
        // the five facts (Ben's decision 1 of 2026-12-06), in Marks.All's order; the lot's facts are optional now
        Assert.Equal([Marks.Zone, Marks.Use, Marks.StoriesAboveGradePlane, Marks.OccupancyGroups, Marks.SprinklerSystem, Marks.ProjectWork],
                     fields.Where(f => f.Group == SetupFacts.NeededGroup).Select(f => f.Mark));
        Assert.All(fields, f => Assert.Equal(f.Required, SetupFacts.Required.Contains(f.Mark)));
        // a new mark's heading from its Feeds: building.* is which code, facts.* the lot, has_none what it has none of
        var code = new MarkDefinition("Gordium: Sprinkler system", Guid.NewGuid(), MarkValueKind.Text, MarkBinding.Instance,
                                      [Marks.ProjectInformation], "building.sprinkler_system", "x");
        Assert.Equal(SetupFacts.CodeGroup, SetupFacts.Group(code, "building"));
        Assert.Equal("The lot", SetupFacts.Group(Marks.CornerLot, "building"));
        Assert.Equal(SetupFacts.DwellingsGroup, SetupFacts.Group(Marks.AccessoryDwellingUnit, "building"));
        Assert.Equal("What the house has none of", SetupFacts.Group(Marks.NoStairs, "house"));
    }

    /// <summary>Each field's kind and allowed values: the zone the districts with a rulebook, the use the district's
    /// uses with their names (a special-permit one saying so), Yes/No toggles, a number for the stories, a pick for the
    /// street edge; each shows the law it answers (the mark's own words).</summary>
    [Fact]
    public void Fields_are_dropdowns_toggles_a_number_and_a_pick_with_their_law()
    {
        var fields = Screen(Model(new() { [Marks.Zone.Guid] = new(true, Text: "R-1b") })).Fields.ToDictionary(f => f.Mark.Guid);
        var zone = fields[Marks.Zone.Guid];
        Assert.Equal(FieldKind.Choice, zone.Kind);
        Assert.Equal(["R-1a", "R-1b", "R-2a"], zone.Choices.Select(c => c.Value));
        var use = fields[Marks.Use.Guid];
        // the district's own first, then every other city use, said not listed there (the true use can always be stated)
        Assert.Equal(["one_family_detached", "two_family_detached", "day_care"], use.Choices.Select(c => c.Value));
        // R2 #2: what the checker decides for a use the chart doesn't list (its use row: does not comply)
        Assert.Equal("Day care center — not allowed in R-1b", use.Choices[2].Label);
        Assert.DoesNotContain("needs review", use.Choices[2].Label, StringComparison.Ordinal);
        Assert.DoesNotContain("one_family_detached", use.Law, StringComparison.Ordinal);   // plain help, not Gordium's words
        Assert.Equal("Two-family dwelling, detached (by special permit (zoning chart p.2))", use.Choices[1].Label);
        Assert.Equal(FieldKind.YesNo, fields[Marks.LotSurveyed.Guid].Kind);
        Assert.Equal(FieldKind.Number, fields[Marks.Stories.Guid].Kind);
        Assert.Equal(FieldKind.StreetPick, fields[Marks.StreetEdge.Guid].Kind);
        Assert.Equal(FieldKind.Choice, fields[Marks.GroundFrom.Guid].Kind);
        Assert.Equal(Marks.Zone.Description, zone.Law);
        // before the worker answers, the zone and use are typed (never an empty dropdown)
        var none = SetupScreen.Build(Model(), Sides, null).Fields;
        Assert.Equal(FieldKind.Text, none.Single(f => f.Mark == Marks.Zone).Kind);
        // a zone typed that isn't a district Gordium has rules for: a problem, so needed
        var odd = Screen(Model(new() { [Marks.Zone.Guid] = new(true, Text: "B-1a") }));
        Assert.Contains("Gordium has no rules for “B-1a”", odd.Fields.Single(f => f.Mark == Marks.Zone).Problem);
        Assert.Contains(Marks.Zone.Name, odd.Needed);
    }

    /// <summary>A Save writes only what the architect chose, and only where it differs from what the mark holds: a
    /// field never touched is never written (a blank stays blank), a value not allowed is refused and not written.</summary>
    [Fact]
    public void A_save_writes_only_the_choices_and_a_blank_stays_blank()
    {
        var draft = new SetupDraft();
        var screen = Screen(Model(), draft);
        Assert.Empty(draft.Writes(screen.Fields).Writes);              // nothing chosen: nothing written
        draft.Choose(Marks.Zone, "R-1b");
        draft.Choose(Marks.LotSurveyed, "No");
        draft.Choose(Marks.Stories, "0");                              // under 1: refused
        draft.Choose(Marks.GroundFrom, "Toposolid");                   // not a choice: refused
        screen = Screen(Model(), draft);
        var (writes, problems) = draft.Writes(screen.Fields);
        Assert.Equal([Marks.Zone, Marks.LotSurveyed], writes.Select(w => w.Mark));
        Assert.All(writes, w => Assert.Equal(SetupFacts.ProjectInformation, w.Element));
        Assert.Equal(new MarkValue(true, Text: "R-1b"), writes[0].Value);
        Assert.Equal(new MarkValue(true, 0), writes[1].Value);          // No is 0, chosen; never a default
        Assert.Equal(2, problems.Count);
        // every other field (the corner lot, the use, every has-none tick) not touched: not written
        Assert.DoesNotContain(writes, w => w.Mark == Marks.CornerLot || w.Mark == Marks.Use || w.Mark == Marks.NoStairs);
        // the same value as the mark holds: nothing to write
        var held = new SetupDraft();
        held.Choose(Marks.Zone, "R-1b");
        Assert.Empty(held.Writes(Screen(Model(AllStated()), held).Fields).Writes);
    }

    /// <summary>Pick on plan writes nothing: the edge picked is a choice in the draft, "not saved yet", and Save writes
    /// it with the other facts in the same batch (one "Gordium: project facts" transaction, one Ctrl+Z), as the text
    /// Gordium's pick writes (StreetEdges.Keep's); typed text that isn't an edge Gordium wrote is never written.</summary>
    [Fact]
    public void Pick_on_plan_writes_nothing_until_save_and_save_writes_the_edge_with_the_other_facts()
    {
        var project = new Dictionary<Guid, MarkValue>();
        var model = Model(project);
        var draft = new SetupDraft();
        draft.Choose(Marks.Zone, "R-1b");
        var edge = new PickedEdge(new Xyz(0, 0, 0), new Xyz(60, 0, 0), true, 60, new Xyz(30, 0, 0));
        var text = draft.Pick([edge]);
        Assert.Empty(project);                                          // picked: nothing in the model
        var screen = Screen(model, draft);
        var street = screen.Fields.Single(f => f.Mark == Marks.StreetEdge);
        Assert.Null(street.Current);
        Assert.Null(street.Current);                                    // not saved: the mark still blank (no longer a gate: decision 1)
        Assert.DoesNotContain(Marks.StreetEdge.Name, screen.Needed);
        var kept = "";
        StreetEdges.Keep([edge], t => { kept = t; return true; }, new Dictionary<string, object?>());
        Assert.Equal(kept, text);
        var (writes, problems) = draft.Writes(screen.Fields);
        Assert.Empty(problems);
        Assert.Equal([Marks.Zone, Marks.StreetEdge], writes.Select(w => w.Mark));        // one Save, one batch
        Assert.Equal(new MarkValue(true, Text: kept), writes[1].Value);
        Assert.Equal(SetupFacts.ProjectInformation, writes[1].Element);
        Assert.Null(draft.Pick([]));                                    // nothing picked: the choice stays as it was
        Assert.Equal(kept, draft.Chosen(Marks.StreetEdge));
        var typed = new SetupDraft();
        typed.Choose(Marks.StreetEdge, "the front");
        Assert.Empty(typed.Writes(screen.Fields).Writes);
        // the Revit side: the form's pick keeps the edges in the draft and writes nothing itself
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        var pick = flow[flow.IndexOf("private static void PickStreet()", StringComparison.Ordinal)..];
        pick = pick[..pick.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("CheckProjectCommand.PickEdges(uidoc, log)", pick, StringComparison.Ordinal);
        Assert.Contains("Draft.Pick(kept)", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("PickStreet(uidoc", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("Transaction", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("Write(", pick, StringComparison.Ordinal);
    }

    // ---- the checklist and its suggestions ----------------------------------------------------------------------

    private static ChecklistLine Line(SetupScreen s, string key) => s.Lines.Single(l => l.Key == key);

    /// <summary>A line per fact with its counts, not a line per element; the unset ones selectable together.</summary>
    [Fact]
    public void The_checklist_is_one_line_per_fact_with_counts()
    {
        var s = Screen(Model());
        Assert.Equal("Sleeping room: 1 of 4 rooms set", Line(s, "sleeping_room").Count);
        // bed1door is between two rooms: its escape and exit marks are moot, never asked (MootMarksTests)
        Assert.Equal("Escape opening: 0 of 7 windows and doors set; 1 not asked", Line(s, "escape_opening").Count);
        // "openings", short enough for one line on its step at 73 windows and doors (pane renders, 02 childcare)
        Assert.Equal("0 of 7 openings marked; 1 not asked.", SetupSteps.LineCount(Line(s, "escape_opening")));
        Assert.True(SetupSteps.LineCount(Line(s, "escape_opening") with { Set = 0, Total = 73, NotAsked = 46 }).Length
                    <= "0 of 119 doors and windows marked Yes or No.".Length);
        Assert.EndsWith("1 window or door isn't asked: " + MootMarks.EscapeWhy + ".", Line(s, "escape_opening").WhyAsked);
        Assert.Equal(2, Line(s, "exit_door").Unset.Count);
        var op = Line(s, "operation");
        Assert.True(op.PerType);
        Assert.Equal(6, op.Total);                                     // per type: 4 window types, 2 door types
        Assert.Equal(8, op.Unset.Count);                               // every element of those types, to select
        Assert.All(s.Lines.Where(l => l.Key is "sleeping_room" or "escape_opening" or "exit_door"), l => Assert.True(l.Needed));
        Assert.All(s.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.WhyAsked)));
        Assert.Contains("Revit stores the frame size", Line(s, "clear_opening").WhyAsked);
    }

    /// <summary>A sleeping room is suggested from its name only ("Bedroom", "BR"), never from its area, and never as
    /// No (a suggested No could hide a bedroom).</summary>
    [Fact]
    public void Sleeping_rooms_are_suggested_from_their_names_only_and_never_as_no()
    {
        var sleep = Line(Screen(Model()), "sleeping_room").Suggestions;
        Assert.Equal(["bed1", "bed2"], sleep.Select(x => x.Element));
        Assert.All(sleep, x => Assert.Equal("Yes", x.Words));
        Assert.Equal("named \"Bedroom 1\"", sleep[0].Basis);
        Assert.DoesNotContain(sleep, x => x.Element == "hall");
    }

    /// <summary>In a sleeping room (marked or suggested), the largest operable window is suggested as its escape opening,
    /// saying so; its other windows No; a window in a room marked not sleeping No; a window in a room not known, none.</summary>
    [Fact]
    public void The_largest_operable_window_of_a_sleeping_room_is_suggested_saying_so()
    {
        var escape = Line(Screen(Model()), "escape_opening").Suggestions.ToDictionary(x => x.Element);
        Assert.Equal("Yes", escape["w1"].Words);                        // 3 x 5 casement: larger than w3; w2 is fixed
        Assert.Contains("the largest operable window of Bedroom 1 (bed1)", escape["w1"].Basis);
        Assert.Contains("only suggested as a sleeping room", escape["w1"].Basis);
        Assert.Equal("No", escape["w2"].Words);
        Assert.Equal("No", escape["w3"].Words);
        Assert.Equal("No", escape["w4"].Words);                         // Living: marked not a sleeping room
        Assert.Contains("marked not a sleeping room", escape["w4"].Basis);
        Assert.False(escape.ContainsKey("w5"));                         // Hall: not marked either way
        Assert.False(escape.ContainsKey("bed1door"));                   // opens to a sleeping room: the architect's
    }

    /// <summary>A door to the outside on the entry level (the lowest with one) is suggested as the exit door; a door
    /// between two rooms isn't asked at all (MootMarks); a door to the outside on another level, none.</summary>
    [Fact]
    public void An_outside_door_on_the_entry_level_is_suggested_as_the_exit_door()
    {
        var exit = Line(Screen(Model()), "exit_door").Suggestions.ToDictionary(x => x.Element);
        Assert.Equal("Yes", exit["front"].Words);
        Assert.Contains("taken as the entry level", exit["front"].Basis);
        Assert.False(exit.ContainsKey("bed1door"));
        Assert.False(exit.ContainsKey("upper"));
    }

    /// <summary>A bedroom's largest window between two rooms (a borrowed light into the hall: not asked) is never its
    /// suggested escape opening, so the window to the outside is, not suggested No (review round 2 of the labelling eval,
    /// 2026-12-06: the hall window was chosen, its Yes taken away, and only Nos were left).</summary>
    [Fact]
    public void A_window_between_two_rooms_is_never_the_suggested_escape_opening()
    {
        var model = Model(null, Room("bed1", "Bedroom 1"), Room("hall", "Hall"), Window("big", "60 x 72", "Casement", 5, 6),
                          Window("out", "36 x 60", "Casement", 3, 5));
        OpeningSides[] sides = [new("big", "bed1", "hall", "L1", "Level 1", 0), new("out", "bed1", null, "L1", "Level 1", 0)];
        var escape = Line(SetupScreen.Build(model, sides, Options, null), "escape_opening").Suggestions.ToDictionary(x => x.Element);
        Assert.Equal("Yes", escape["out"].Words);
        Assert.False(escape.ContainsKey("big"));
    }

    /// <summary>A door into a Room that may be outdoors (a porch, a deck) stays asked, as it may be the exit, and is never
    /// suggested No as "not a door to the outside"; a door between two rooms indoors isn't asked at all (review round 2
    /// of the labelling eval, 2026-12-06).</summary>
    [Theory]
    [InlineData("Front Porch")]
    [InlineData("Deck")]
    public void A_door_to_a_porch_is_never_suggested_no_as_the_exit_door(string outdoors)
    {
        var model = Model(null, Room("living", "Living"), Room("porch", outdoors), Room("hall", "Hall"), Door("pd"), Door("hd"));
        OpeningSides[] sides = [new("pd", "living", "porch", "L1", "Level 1", 0), new("hd", "living", "hall", "L1", "Level 1", 0)];
        var line = Line(SetupScreen.Build(model, sides, Options, null), "exit_door");
        Assert.DoesNotContain(line.Suggestions, x => x.Element == "pd" && x.Words == "No");
        Assert.Contains("pd", line.Unset);
        Assert.DoesNotContain("hd", line.Unset);
    }

    /// <summary>A type's operation is suggested from its family and type name, once per type; a type already set isn't.</summary>
    [Fact]
    public void An_operation_is_suggested_per_type_from_its_name()
    {
        var model = Model(null, [.. House.Where(e => e.UniqueId is not ("w4" or "w5")),
                                 Window("w4", "36 x 48", "Double Hung", 3, 4, operation: "Double hung"),
                                 Window("w5", "36 x 48", "Double Hung", 3, 4, operation: "Double hung")]);
        var op = Line(Screen(model), "operation").Suggestions.ToDictionary(x => x.Label, x => x);
        Assert.Equal("Casement", op["Casement: 36 x 60"].Words);
        Assert.True(op["Casement: 36 x 60"].OnType);
        Assert.Equal("Fixed", op["Fixed: 48 x 60"].Words);
        Assert.Equal("Side-hinged door", op["Single-Flush: 36\" x 80\""].Words);
        Assert.False(op.ContainsKey("Double Hung: 36 x 48"));         // set (w4 and w5 share the type)
        Assert.Null(SetupChecklist.OperationFromName("Window", "W-1", door: false));   // nothing said: nothing suggested
    }

    /// <summary>A suggestion is data: building the form writes nothing, a Save never carries one, and accepting one
    /// writes exactly that one.</summary>
    [Fact]
    public void A_suggestion_is_never_written_by_itself()
    {
        var draft = new SetupDraft();
        var s = Screen(Model(), draft);
        Assert.NotEmpty(s.Lines.SelectMany(l => l.Suggestions));
        Assert.Empty(draft.Writes(s.Fields).Writes);
        var one = Line(s, "sleeping_room").Suggestions[0];
        Assert.Equal([new MarkWrite("bed1", false, Marks.SleepingRoom, new MarkValue(true, 1), "Bedroom 1 (bed1)")], SetupWrites.Accept([one]));
    }

    // ---- when the form shows, and when the check runs by itself --------------------------------------------------

    [Fact]
    public void The_form_shows_while_a_needed_fact_is_missing_and_the_check_runs_once_none_is()
    {
        var s = Screen(Model());
        // the five facts only (Ben's decision 1 of 2026-12-06): the lot's facts and the marks are asked in their topics
        Assert.Equal([Marks.Zone.Name, Marks.Use.Name, Marks.StoriesAboveGradePlane.Name, Marks.OccupancyGroups.Name, Marks.SprinklerSystem.Name, Marks.ProjectWork.Name], s.Needed);
        Assert.True(SetupGate.ShowSetup(s.Needed, null));
        Assert.False(SetupGate.RunsByItself(s, s));
        // everything needed set: the form doesn't show, the check runs
        var marked = House.Select(e => e with
        {
            Instance = new Dictionary<Guid, MarkValue>(e.Instance.Select(p => KeyValuePair.Create(p.Key, YesNo(false)))),
        }).ToArray();
        var ready = Screen(Model(AllStated(), marked));
        Assert.Empty(ready.Needed);
        Assert.True(SetupGate.RunsByItself(s, ready));                 // the form was waiting: the check runs
        Assert.False(SetupGate.RunsByItself(ready, ready));            // nothing was waiting (Mark facts, all set): an edit runs nothing
        // a Look up's place not saved: never by itself either (the check reads the place saved, the Codes tab the new one)
        var placed = new SetupDraft();
        placed.Choose(Marks.Place, SavedPlace.Outside(ready.AddressSaved!)); // found outside the place the project holds
        Assert.NotEqual("", ready.PlaceHeld);
        Assert.False(SetupGate.RunsByItself(s, ready, placed));
        var heldPlace = new SetupDraft();
        heldPlace.Choose(Marks.Place, ready.PlaceHeld);                      // the place the project holds: nothing unsaved
        Assert.True(SetupGate.RunsByItself(s, ready, heldPlace));
        // the final pass's live run (2026-12-08): never by itself over a choice the form holds unsaved (Stories typed 3,
        // the model holding 2; or the box emptied): the check would run on what the model holds, not what the form shows
        var typed = new SetupDraft();
        typed.Choose(Marks.StoriesAboveGradePlane, "3");
        Assert.False(SetupGate.RunsByItself(s, Screen(Model(AllStated(), marked), typed), typed));
        var emptied = new SetupDraft();
        emptied.Choose(Marks.StoriesAboveGradePlane, "");
        Assert.False(SetupGate.RunsByItself(s, Screen(Model(AllStated(), marked), emptied), emptied));
        var same = new SetupDraft();
        same.Choose(Marks.StoriesAboveGradePlane, "2");                // what it holds already: no choice unsaved
        Assert.True(SetupGate.RunsByItself(s, Screen(Model(AllStated(), marked), same), same));
        Assert.True(SetupGate.RunsByItself(s, ready, new SetupDraft()));
        // a room ticked and not saved is a choice unsaved too (final pass, review round 3)
        var readyModel = Model(AllStated(), marked);
        var ticked = new SetupDraft();
        ticked.SeeRooms(SleepingRooms.Rows(readyModel, ticked));
        ticked.TickRoom("bed1", true);
        var tickedScreen = Screen(readyModel, ticked);
        Assert.NotEmpty(SleepingRooms.Writes(tickedScreen.Rooms, ticked));
        Assert.False(SetupGate.RunsByItself(s, tickedScreen, ticked));
        Assert.Contains("SetupGate.RunsByItself(before, screen, Draft)",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs")), StringComparison.Ordinal);
        Assert.False(SetupGate.ShowSetup(ready.Needed, null));
        // an optional fact (the operations, the corner lot) never holds the check back
        Assert.False(Line(ready, "operation").Done);
    }

    /// <summary>Check now anyway, remembered for exactly the facts missing then: the form isn't shown again for them,
    /// and is for a fact newly missing.</summary>
    [Fact]
    public void Check_now_anyway_is_remembered_for_the_same_facts_only()
    {
        var anyway = new HashSet<string> { Marks.Use.Name, "escape_opening" };
        Assert.False(SetupGate.ShowSetup([Marks.Use.Name], anyway));
        Assert.False(SetupGate.ShowSetup([Marks.Use.Name, "escape_opening"], anyway));
        Assert.True(SetupGate.ShowSetup([Marks.Use.Name, Marks.Zone.Name], anyway));
        Assert.False(SetupGate.ShowSetup([], null));
    }

    /// <summary>A Save or an accept is a change to the model: results shown go stale after either (never one of the
    /// check's own transactions).</summary>
    [Theory]
    [InlineData(SetupWrites.FactsTransaction)]
    [InlineData(SetupWrites.SuggestionsTransaction)]
    public void A_write_makes_the_results_stale(string transaction) =>
        Assert.True(ResultRows.ChangesTheCheck([transaction], committed: true));

    /// <summary>One Save is one batch of writes (the Revit layer writes a batch as one transaction, so one Ctrl+Z):
    /// applied to a stand-in for Revit's undo, undoing it gives back every value it changed, a blank one blank.</summary>
    [Fact]
    public void One_save_is_one_undo_step_that_restores_every_value()
    {
        var project = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "R-1a") };
        var draft = new SetupDraft();
        draft.Choose(Marks.Zone, "R-1b");
        draft.Choose(Marks.Use, "one_family_detached");
        draft.Choose(Marks.CornerLot, "Yes");
        var (writes, _) = draft.Writes(Screen(Model(project), draft).Fields);
        var undo = new UndoStack(project);
        undo.Transaction(SetupWrites.FactsTransaction, writes);
        Assert.Equal("R-1b", project[Marks.Zone.Guid].Text);
        Assert.Equal(1, project[Marks.CornerLot.Guid].Integer);
        Assert.Equal(1, undo.Count);                                    // one Save, one step
        undo.Undo();
        Assert.Equal("R-1a", project[Marks.Zone.Guid].Text);
        Assert.False(project.ContainsKey(Marks.Use.Guid));              // blank before: blank again
        Assert.False(project.ContainsKey(Marks.CornerLot.Guid));
        Assert.DoesNotContain(Screen(Model(project)).Fields, f => f.Mark == Marks.CornerLot && f.Current is not null);
    }

    /// <summary>A stand-in for Revit's undo: each transaction keeps what it overwrote; Undo puts it back.</summary>
    private sealed class UndoStack(Dictionary<Guid, MarkValue> marks)
    {
        private readonly Stack<List<(Guid Guid, MarkValue? Was)>> _steps = new();

        public int Count => _steps.Count;

        public void Transaction(string name, IReadOnlyList<MarkWrite> writes)
        {
            Assert.False(string.IsNullOrEmpty(name));
            _steps.Push(writes.Select(w => (w.Mark.Guid, marks.TryGetValue(w.Mark.Guid, out var v) ? v : (MarkValue?)null)).ToList());
            foreach (var w in writes)
                marks[w.Mark.Guid] = w.Value;
        }

        public void Undo()
        {
            foreach (var (guid, was) in _steps.Pop())
                if (was is null)
                    marks.Remove(guid);
                else
                    marks[guid] = was;
        }
    }

    // ---- words by building type ---------------------------------------------------------------------------------

    /// <summary>"house" only for a one- or two-family dwelling: a day care, or a use not stated, is "building".</summary>
    [Fact]
    public void The_words_follow_the_building_type()
    {
        Assert.Equal("house", SetupWords.Noun("one_family_detached"));
        Assert.Equal("house", SetupWords.Noun("two_family_semi_detached"));
        Assert.Equal("building", SetupWords.Noun("day_care"));
        Assert.Equal("building", SetupWords.Noun(null));
        Assert.Equal("This building has no stairs", SetupWords.Label(Marks.NoStairs, "building"));
        Assert.Equal("This house has no stairs", SetupWords.Label(Marks.NoStairs, "house"));
        var care = Screen(Model(new() { [Marks.Use.Guid] = new(true, Text: "day_care") }));
        Assert.Equal("building", care.Noun);
        // never the building called a house; a term of the law that holds the letters (a townhouse unit, the
        // household) is no such word (merged with the code decision's marks, 2026-11-22)
        var house = new System.Text.RegularExpressions.Regex(@"\bhouses?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // (the law's own words, quoted, are the law's: §325-8B(1)'s "one family house" is kept as written, review round 1
        // of the lot facts' fields)
        static string Unquoted(string s) => System.Text.RegularExpressions.Regex.Replace(s, "\"[^\"]*\"", "");
        Assert.DoesNotContain(care.Fields, f => house.IsMatch(f.Label) || house.IsMatch(Unquoted(f.Law)));
        Assert.Contains(care.Fields, f => f.Label == "This building has no stairs");
        // a building that isn't a house gets the escape-route lines
        Assert.Contains(care.Lines, l => l.Key == "room_use");
        Assert.DoesNotContain(Screen(Model(new() { [Marks.Use.Guid] = new(true, Text: "one_family_detached") })).Lines, l => l.Key == "room_use");
    }

    // ---- review round 1 -------------------------------------------------------------------------------------------

    /// <summary>R1 #1: after Check now anyway, a later Check with the same facts missing is sent anyway (as Check now
    /// anyway sends), never skipped with nothing sent; a fact newly missing shows the form; nothing missing sends.</summary>
    [Fact]
    public void A_later_check_with_the_same_facts_missing_is_sent_anyway()
    {
        var anyway = new HashSet<string> { Marks.Use.Name };
        Assert.Equal(SetupStep.SendAnyway, SetupGate.Decide([Marks.Use.Name], anyway));
        Assert.Equal(SetupStep.Show, SetupGate.Decide([Marks.Use.Name, Marks.Zone.Name], anyway));
        Assert.Equal(SetupStep.Show, SetupGate.Decide([Marks.Use.Name], null));
        Assert.Equal(SetupStep.Send, SetupGate.Decide([], anyway));
        // the add-in sends it as anyway: no street pick, read with anyway, the results' "Checked without"
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        // always sent with what is stated once the form's gate passes (decision 1): each blank fact's rules need review
        Assert.Contains("var anyway = step is SetupStep.SendAnyway or SetupStep.Send;", check, StringComparison.Ordinal);
        Assert.Contains("var ask = anyway ? StreetAsk.NotNeeded :", check, StringComparison.Ordinal);
        Assert.Contains("CheckRead.Begin(doc, check, new CheckRead.Before(added.Count, clear, view, ask, anyway, Again: false));", check, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Prepare(outside, inside, worker, anyway, place)", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckRead.cs")), StringComparison.Ordinal);
    }

    /// <summary>R1 #2: a city use the district's chart doesn't list (a day care in R-1b) is the architect's to state:
    /// kept, labelled not listed, no problem, not needed; only a word that isn't a city use at all is a problem.</summary>
    [Fact]
    public void A_city_use_the_district_doesnt_list_can_be_stated()
    {
        var s = Screen(Model(new() { [Marks.Zone.Guid] = new(true, Text: "R-1b"), [Marks.Use.Guid] = new(true, Text: "day_care") }));
        var use = s.Fields.Single(f => f.Mark == Marks.Use);
        Assert.Null(use.Problem);
        Assert.True(use.IsSet);
        Assert.DoesNotContain(Marks.Use.Name, s.Needed);
        Assert.Contains("not allowed in R-1b", use.CurrentLabel, StringComparison.Ordinal);
        var odd = Screen(Model(new() { [Marks.Use.Guid] = new(true, Text: "casino") })).Fields.Single(f => f.Mark == Marks.Use);
        Assert.Contains("isn't one of the City's uses", odd.Problem, StringComparison.Ordinal);
    }

    /// <summary>R1 #3: a window the architect marked No is never the one suggested; the next largest operable is.</summary>
    [Fact]
    public void A_window_marked_no_is_never_the_suggested_escape_opening()
    {
        var model = Model(null, [.. House.Where(e => e.UniqueId != "w1"), Window("w1", "36 x 60", "Casement", 3, 5, escape: false)]);
        var escape = Line(Screen(model), "escape_opening").Suggestions.ToDictionary(x => x.Element);
        Assert.False(escape.ContainsKey("w1"));
        Assert.Equal("Yes", escape["w3"].Words);
        Assert.DoesNotContain(escape.Values, x => x.Basis.Contains("as Window w1", StringComparison.Ordinal));
    }

    /// <summary>R1 #4: the check that runs by itself checks the form's own project, never the active one.</summary>
    [Fact]
    public void The_check_that_runs_by_itself_is_the_forms_project()
    {
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        var refreshed = flow[flow.IndexOf("private static void Refreshed(", StringComparison.Ordinal)..];
        refreshed = refreshed[..refreshed.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("CheckRun.Start(ui, doc)", refreshed, StringComparison.Ordinal);
        Assert.DoesNotContain("CheckProjectCommand.Check(ui)", refreshed, StringComparison.Ordinal);
    }

    /// <summary>R1 #5: the form's "Nothing was checked" is in plain words from what is missing: never Gordium's stored
    /// words or "when Check asks".</summary>
    [Fact]
    public void Nothing_sent_is_said_in_plain_words()
    {
        var words = SetupWords.NothingSent(StreetRefusal.None, [Marks.Zone, Marks.Use, Marks.StreetEdge], "building");
        Assert.StartsWith("Choose the zoning district first: it decides which rules apply.", words, StringComparison.Ordinal);
        Assert.Contains("use, street edge", words, StringComparison.Ordinal);
        Assert.DoesNotContain("one_family_detached", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Check asks", words, StringComparison.Ordinal);
        Assert.StartsWith("The property line changed, so the street edge needs picking again.", SetupWords.NothingSent(StreetRefusal.NoLongerAnEdge, [], "house"), StringComparison.Ordinal);
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("notice: clear + SetupWords.NothingSent(prepared.StreetRefused, notSet,", check, StringComparison.Ordinal);
        Assert.DoesNotContain("notice: clear + \"Nothing was checked: \" + string.Join", check, StringComparison.Ordinal);
    }

    /// <summary>R1 #6: a zone or use typed in another case isn't set (the checker reads it exactly): a problem, needed,
    /// and choosing the list's word writes it over.</summary>
    [Fact]
    public void A_word_typed_in_another_case_is_a_problem_and_a_save_writes_it_over()
    {
        var project = new Dictionary<Guid, MarkValue> { [Marks.Zone.Guid] = new(true, Text: "r-1b"), [Marks.Use.Guid] = new(true, Text: "One_Family_Detached") };
        var s = Screen(Model(project));
        var use = s.Fields.Single(f => f.Mark == Marks.Use);
        Assert.Contains("another case", use.Problem, StringComparison.Ordinal);
        Assert.Contains(Marks.Use.Name, s.Needed);
        Assert.Contains(Marks.Zone.Name, s.Needed);
        var draft = new SetupDraft();
        draft.Choose(Marks.Zone, "R-1b");
        draft.Choose(Marks.Use, "one_family_detached");
        var (writes, _) = draft.Writes(Screen(Model(project), draft).Fields);
        Assert.Equal([new MarkValue(true, Text: "R-1b"), new MarkValue(true, Text: "one_family_detached")], writes.Select(w => w.Value));
    }

    /// <summary>R1 #7: a box typed in counts at once, with no redraw (so the click on Save right after isn't lost to a
    /// redraw), and a typed count is in the Save's writes.</summary>
    [Fact]
    public void A_typed_value_counts_without_leaving_the_box()
    {
        var view = Env.SetupUi;
        Assert.Contains("text.TextChanged += (_, _) =>\n                {\n                    _do.Type(f.Mark, text.Text);\n                    SaveWords();", view, StringComparison.Ordinal);
        // no box that types a value waits for the keyboard to leave it. The one LostKeyboardFocus is the facts' search
        // (GOD-53): it types no value, only shows and hides lines, and applies its waiting search as the keyboard leaves
        var search = view[view.IndexOf("private W.UIElement SearchBox()", StringComparison.Ordinal)..];
        search = search[..search.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Equal(1, view.Split("LostKeyboardFocus").Length - 1);
        Assert.Contains("box.LostKeyboardFocus += (_, _) =>", search, StringComparison.Ordinal);
        foreach (var writes in new[] { "_do.", "_draft.", "_c." })           // the flow, the draft, the controls: no value
            Assert.DoesNotContain(writes, search, StringComparison.Ordinal);
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        var type = flow[flow.IndexOf("Type: (mark, value) =>", StringComparison.Ordinal)..];
        type = type[..type.IndexOf('\n', StringComparison.Ordinal)];
        Assert.DoesNotContain("Redraw", type, StringComparison.Ordinal);
        var draft = new SetupDraft();
        draft.Choose(Marks.Stories, "3");
        Assert.Equal([new MarkValue(true, 3)], draft.Writes(Screen(Model(), draft).Fields).Writes.Select(w => w.Value));
    }

    /// <summary>GOD-218 PR 2: plain spot grades are finished only where the architect says so ("Spot grades are the
    /// finished ground (no regrading near the house)": Yes finished, No existing, blank not sent, so height and stories
    /// need review); never sent with Finished spot grades, which are finished already (a No there would make them
    /// existing ground, measure.ground_not_finished), and said there as not read.</summary>
    [Theory]
    [InlineData("Spot grades", true, "finished")]
    [InlineData("Spot grades", false, "existing")]
    [InlineData("Spot grades", null, null)]
    [InlineData("Finished spot grades", false, null)]
    [InlineData("Finished spot grades", true, null)]
    [InlineData(null, true, null)]
    public void Plain_spot_grades_are_finished_only_where_the_architect_says_so(string? ground, bool? finished, string? sent)
    {
        var project = new Dictionary<Guid, MarkValue>(AllStated());
        if (ground is not null)
            project[Marks.GroundFrom.Guid] = new(true, Text: ground);
        if (finished is { } yes)
            project[Marks.SpotGradesFinished.Guid] = new(true, yes ? 1 : 0);
        var model = Model(project);
        Assert.Equal(sent, ProjectFacts.Read(model).Facts["grade_is"]?.GetValue<string>());
        var screen = Screen(model);
        Assert.Contains(screen.Fields, f => f.Mark == Marks.SpotGradesFinished);
        Assert.Equal(ground == "Finished spot grades", SpotGrades.FinishedNotReadNow(screen, new SetupDraft()));
        // a choice not saved yet decides it as the saved one would
        var draft = new SetupDraft();
        draft.Choose(Marks.GroundFrom, "Finished spot grades");
        Assert.True(SpotGrades.FinishedNotReadNow(screen, draft));
        Assert.Equal(SpotGrades.FinishedQuestion, SetupSteps.Question(screen.Fields.Single(f => f.Mark == Marks.SpotGradesFinished)));
        // the checker's reasons name it as the add-in does (model_measurement test_building_words.HOST_TICKS)
        Assert.Equal("Spot grades are the finished ground (no regrading near the house)", SpotGrades.FinishedQuestion);
        Assert.Equal(FactTopics.Lot, FactTopics.Of(Marks.SpotGradesFinished));
        // the Ground row's words follow the answer: stated finished, read as the finished set; No, the existing ground
        Assert.Equal(finished, SpotGrades.PlainStated(screen, new SetupDraft()));
        var state = SpotGrades.State(SpotKind.Plain, new SpotCounts(4, 0), finished, toposolidFinished: true);
        if (finished == true)
        {
            Assert.Equal("4 placed", state);
            // round 6: with the Toposolid not stated finished, the row says what the check will hold them to
            Assert.Equal("4 placed, read only where \"Toposolid is finished ground\" is Yes or the phases show the finished ground",
                         SpotGrades.State(SpotKind.Plain, new SpotCounts(4, 0), true, SpotGrades.ToposolidStated(screen, new SetupDraft())));
            Assert.Equal("4 placed, not read while \"Toposolid is finished ground\" is No",
                         SpotGrades.State(SpotKind.Plain, new SpotCounts(4, 0), true, false));
            Assert.Equal(SpotGrades.ToposolidQuestion, screen.Fields.Single(f => f.Mark == Marks.ToposolidFinished).Label);
            var topo = new SetupDraft();
            topo.Choose(Marks.ToposolidFinished, "Yes");
            Assert.True(SpotGrades.ToposolidStated(screen, topo));
        }
        else
            Assert.Contains("height and stories need review", state, StringComparison.Ordinal);
        Assert.Equal(finished == false, state.Contains("the existing ground", StringComparison.Ordinal));
        // round 3: the marks' help names each button and choice whole, in quotes, as the form shows it
        // in typographic quotes: a mark's help quotes the law alone in straight ones (HouseFactFieldsTests)
        Assert.Contains("“Place spot grades” or “Place finished spot grades”", Marks.GroundFrom.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("(Finished spot grades)", Marks.SpotGradesFinished.Description, StringComparison.Ordinal);
        // the grade plane whole, under both laws that define it (BCNYS 202, the height Revit checks; Ithaca §325-3B where
        // zoning is checked): the ground at the exterior walls, and the lowest point out to 6 ft (or the lot line) where
        // it slopes away
        Assert.Contains("(Building Code 202; Ithaca zoning §325-3B where zoning is checked)", Marks.SpotGradesFinished.Description, StringComparison.Ordinal);
        Assert.Contains("its lowest point between the building and the lot line, or within 6 ft of the building where the lot line is more than 6 ft away",
                        Marks.SpotGradesFinished.Description, StringComparison.Ordinal);
        // both kinds of marker, as the pick card asks (SpotGrades.PickWords): 6 ft out for the Building Code's height
        // (spots_bare), within 2 ft of each wall for zoning's grade plane (GOD-253)
        Assert.Contains("one beyond each corner, at least 6 ft out both ways from the building's outermost edge, roof overhangs and balconies included",
                        Marks.GroundFrom.Description, StringComparison.Ordinal);
        // the 2 ft markers are the Building Code stories' (story_place._bare_walls, GOD-258: near each end of every
        // wall where it stands on or overhangs the ground), never promised as zoning's: off in Revit (GOD-235), and
        // refusing the corner markers beside them (GOD-253)
        Assert.Contains("one just outside every corner of the outside walls, within 2 ft of it in plan, and one 1 ft outside the " +
                        "middle of every wall (along a curved wall, one every 3 ft, starting at each end, 1 ft out; along a long " +
                        "wall, more where the ground slopes; an upper story's corners and walls " +
                        "need their own only where it reaches past the story below, over the ground or on it: outside them, and " +
                        "under an overhang beside the walls below too)",
                        Marks.GroundFrom.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("Ithaca zoning", Marks.GroundFrom.Description, StringComparison.Ordinal);
        if (finished != true)       // round 2: the question named whole, in quotes, as the form asks it (#661)
            Assert.Contains("\"" + SpotGrades.FinishedQuestion + "\"", state, StringComparison.Ordinal);
        var answered = new SetupDraft();
        answered.Choose(Marks.SpotGradesFinished, "Yes");
        Assert.True(SpotGrades.PlainStated(screen, answered));
    }

    // ---- review round 2 -------------------------------------------------------------------------------------------

    /// <summary>R2 #1: the form calls a fact set exactly when the check reads it: the ground's words in any case (as
    /// ProjectFacts.Read sends grade_from), the zone and use word for word.</summary>
    [Fact]
    public void The_form_and_the_check_read_each_word_alike()
    {
        var project = new Dictionary<Guid, MarkValue>(AllStated()) { [Marks.GroundFrom.Guid] = new(true, Text: "spot grades") };
        var model = Model(project);
        var s = Screen(model);
        var ground = s.Fields.Single(f => f.Mark == Marks.GroundFrom);
        Assert.Null(ground.Problem);
        // R3: shown as the choice it is read as (the form shows it selected), never blank
        Assert.Equal("Spot grades", ground.CurrentLabel);
        Assert.Equal("Spot grades", ground.CurrentChoice?.Value);
        var view = Env.SetupUi;
        Assert.Contains("var shown = chosen ?? f.CurrentChoice?.Value ?? f.Current;", view, StringComparison.Ordinal);
        // a zone in another case: not shown as selected (its problem says why)
        Assert.Null(Screen(Model(new(AllStated()) { [Marks.Zone.Guid] = new(true, Text: "r-1b") })).Fields.Single(f => f.Mark == Marks.Zone).CurrentChoice);
        Assert.DoesNotContain(Marks.GroundFrom.Name, s.Needed);
        var read = ProjectFacts.Read(model);
        Assert.Equal("spot", read.Facts["grade_from"]!.GetValue<string>());
        Assert.DoesNotContain(read.Missing, w => w.StartsWith(Marks.GroundFrom.Name, StringComparison.Ordinal));
        // a word the check doesn't read: a problem in the form and missing in the check, both
        project[Marks.GroundFrom.Guid] = new(true, Text: "Toposolid");
        Assert.NotNull(Screen(Model(project)).Fields.Single(f => f.Mark == Marks.GroundFrom).Problem);
        Assert.Contains(ProjectFacts.Read(Model(project)).Missing, w => w.StartsWith(Marks.GroundFrom.Name, StringComparison.Ordinal));
        Assert.Equal([Marks.Zone, Marks.Use], SetupFacts.ReadExactly);
    }

    /// <summary>R2 #3: Check project knows the place's districts and uses before its gate decides, whatever the form
    /// was opened before (a stated zone or use is always checked against them).</summary>
    [Fact]
    public void The_gate_decides_with_the_places_options()
    {
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        var options = check.IndexOf("SetupRun.Options(check.Worker, log, doc);", StringComparison.Ordinal);
        // the gate: the Needs whose step decides form or check (the GOD-21 first-time screen's Project details reads the
        // form's screen alone, its step dropped, and its form asks the options itself: SetupFlow's AskOptions)
        var gate = check.IndexOf("var (setup, step) = check.Anyway ? (null, SetupStep.SendAnyway) : SetupRun.Needs(doc);", StringComparison.Ordinal);
        Assert.True(options > 0 && options < gate);
        Assert.Equal(1, check.Split("var (setup, step) =").Length - 1);                   // one gate
        Assert.Contains("var (setup, _) = SetupRun.Needs(doc);", check, StringComparison.Ordinal);
        Assert.Equal(3, check.Split("SetupRun.Needs(doc)").Length - 1);                   // the gate, its edition recheck, Project details' screen
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        // (kept with the address they were asked for: the address decides the place, 2026-12-07; and with the place a
        // Look up saved for it, never read from the address's words, 2026-12-08)
        Assert.Contains("if (asked.Wait(OptionsWait))\n                (_options, _optionsAddress, _optionsPlace) = (asked.Result, address, placed);", flow, StringComparison.Ordinal);
        Assert.Contains("OptionsForAddressAsync(address, placed)", flow, StringComparison.Ordinal);
        // with the options known, a zone in another case is caught by the gate
        var s = Screen(Model(new(AllStated()) { [Marks.Zone.Guid] = new(true, Text: "r-1b") }));
        Assert.Contains(Marks.Zone.Name, s.Needed);
    }

    /// <summary>R1 #8: a stories count under 1 left out says so, never "not one of Gordium's words".</summary>
    [Fact]
    public void A_stories_count_under_one_left_out_says_so()
    {
        var words = SetupWords.SentWithout(Marks.Stories, "house");
        Assert.DoesNotContain("words", words, StringComparison.Ordinal);
        Assert.Contains("1 or more", words, StringComparison.Ordinal);
    }

    /// <summary>What a fact left out of a check sent anyway does, in words: never a pass.</summary>
    [Fact]
    public void A_fact_left_out_says_its_rules_need_review()
    {
        Assert.Contains("needs review", SetupWords.SentWithout(Marks.Use, "house"));
        Assert.Contains("tax map", SetupWords.SentWithout(Marks.LotSurveyed, "house"));
        Assert.Contains("need review", SetupWords.SentWithout(Marks.StreetEdge, "house"));
    }
}
