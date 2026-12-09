using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The five facts before a check (the architect-experience redesign, Ben's decisions of 2026-12-06): the zoning
/// district, the use, the occupancy group(s), the stories above grade plane, the sprinklers and new or existing work are
/// required; "Check without them" is gone and "Check zoning only" stays while only the district is known; every other
/// fact is asked later, in its topic, never a gate. A suggestion is only ever a suggestion with its source, chosen only by
/// Accept and written only by Save. Code that governs says its code, its edition and basis from the data, the facts that
/// decide it and the one legal choice (R101.2's exception), never a weaker code than the facts require; an earlier
/// edition Gordium doesn't have is said plainly and nothing is checked. Expected values typed from the decisions and the
/// law, never from the code under test.</summary>
public sealed class FiveFactsTests
{
    private static MarkValue YesNo(bool v) => new(true, v ? 1 : 0);

    private static readonly MarkedElement[] Building =
    [
        new() { UniqueId = "r1", BuiltInCategory = Marks.Rooms, Name = "Bedroom", Number = "1", Placement = RoomPlacement.Placed,
                Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(true) } },
        new() { UniqueId = "w1", BuiltInCategory = Marks.Windows, Name = "36 x 60", Family = "Casement", TypeUniqueId = "tw" },
        new() { UniqueId = "d1", BuiltInCategory = Marks.Doors, Name = "36 x 80", Family = "Single-Flush", TypeUniqueId = "td" },
    ];

    private static readonly CodeInForce[] Codes =
    [
        new("City of Ithaca Code, Chapter 325 Zoning", "City of Ithaca", null, "Every lot", "checks_part", "Zoning", "https://x"),
        new("2025 Residential Code of New York State (RCNYS)", "New York State", "19 NYCRR Part 1220", "Houses (R101.2)", "checks_part", "Egress", null)
            { Edition = "2025", InForce = "In force since 2025-12-31 for one- and two-family dwellings (19 NYCRR §1220.2(a))." },
        new("2025 Building Code of New York State (BCNYS)", "New York State", "19 NYCRR Part 1221", "Every other building (101.2)", "checks_part", "Egress", null)
            { Edition = "2025", InForce = "Incorporated by 19 NYCRR Part 1221 and in force since 2025-12-31." },
        new("2025 Plumbing Code of New York State (PCNYS)", "New York State", "19 NYCRR Part 1222", "Plumbing", "not_yet", null, null),
    ];

    private static readonly PlaceOptions Options = new(
        ["R-1b", "R-3a"],
        [("one_family_detached", "One-family dwelling, detached"), ("multiple_family", "Multiple family dwelling")],
        new Dictionary<string, IReadOnlyList<UseChoice>>())
    {
        BuildingCodeUses = ["multiple_family"], Codes = Codes,
    };

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null, IReadOnlyList<StoryLevel>? levels = null, double? grade = null) =>
        new() { Document = "x.rvt", Marked = Building, ProjectMarks = TestPlaces.Placed(project), StoryLevels = levels, GradePlane = grade, ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupDraft Draft(params (MarkDefinition Mark, string Value)[] chosen)
    {
        var d = new SetupDraft();
        foreach (var (m, v) in chosen)
            d.Choose(m, v);
        return d;
    }

    private static SetupScreen Screen(SetupDraft? draft = null, RevitModel? model = null, EditionChoice? edition = null) =>
        SetupScreen.Build(model ?? Model(), [], Options, draft, edition: edition);

    private static readonly (MarkDefinition, string)[] AllFive =
    [
        (Marks.Zone, "R-3a"), (Marks.Use, "multiple_family"), (Marks.OccupancyGroups, "R-2"), (Marks.StoriesAboveGradePlane, "3"),
        (Marks.SprinklerSystem, "None"), (Marks.ProjectWork, "New building"),
    ];

    // ---- the five facts ---------------------------------------------------------------------------------------------

    [Fact]
    public void The_five_facts_are_required_and_nothing_else_is()
    {
        Assert.Equal([Marks.Zone, Marks.Use, Marks.OccupancyGroups, Marks.StoriesAboveGradePlane, Marks.SprinklerSystem, Marks.ProjectWork],
                     SetupFacts.Required);
        var s = Screen();
        Assert.Equal(["Zoning district", "Use", "Occupancy groups", "Stories above grade plane", "Sprinklers and new or existing"],
                     s.Steps.Select(x => x.Title));
        // the sprinklers' step asks new or existing too: one step, two answers
        Assert.Equal(Marks.ProjectWork, s.Steps[^1].Second!.Mark);
        // the lot facts and the marks in the model are no steps and never what the gate waits for
        Assert.DoesNotContain(Marks.LotSurveyed.Name, s.Needed);
        Assert.DoesNotContain(Marks.StreetEdge.Name, s.Needed);
        Assert.DoesNotContain(s.Needed, k => k is "escape_opening" or "exit_door" or "sleeping_room");
        Assert.Equal(SetupFacts.Required.Select(m => m.Name).ToHashSet(), s.Needed.ToHashSet());
        // the lot's facts are still asked, folded with the other optional facts (never dropped)
        Assert.Contains(SetupSteps.MoreFields(s), f => f.Mark == Marks.LotSurveyed);
        Assert.Contains(SetupSteps.MoreFields(s), f => f.Mark == Marks.StreetEdge);
    }

    /// <summary>#456's finding at Buffalo (the address decides the codes): a place whose zoning Gordium doesn't check asks
    /// no district, so 4 facts decide, never "5"; its use is said in the building code's words, never "As the zoning chart
    /// names it". Here the district is always asked (Ithaca): the form is unchanged.</summary>
    [Fact]
    public void Where_no_district_is_asked_the_headline_counts_4_facts_and_the_use_is_in_the_building_codes_words()
    {
        var ithaca = Screen();
        Assert.Equal(5, ithaca.FactCount);
        Assert.Same(ithaca.Fields, SetupFacts.WithoutDistrict(ithaca.Fields));
        var use = ithaca.Fields.Single(f => f.Mark == Marks.Use);
        Assert.False(use.NoZoning);
        Assert.Equal("As the zoning chart names it.", SetupSteps.Help(use, null));
        // the district not asked (#456 leaves it out of the fields at such a place)
        var fields = SetupFacts.WithoutDistrict([.. ithaca.Fields.Where(f => f.Mark != Marks.Zone)]);
        var elsewhere = ithaca with { Fields = fields };
        Assert.Equal(4, elsewhere.FactCount);
        Assert.Equal("4 facts decide which laws apply", elsewhere.Headline);
        Assert.Equal("4 facts decide which laws apply", SetupSteps.Headline(ithaca.Steps, elsewhere.FactCount));
        // one number everywhere (the demo-video filming of 288 Linwood: "4 facts decide" over a "5 FACTS DECIDE" heading)
        Assert.All(SetupSteps.Of(elsewhere, null), s => Assert.Equal("4 FACTS DECIDE WHICH LAWS APPLY", s.Section));
        Assert.All(SetupSteps.Of(ithaca, null), s => Assert.Equal(SetupSteps.Facts, s.Section));
        var plain = fields.Single(f => f.Mark == Marks.Use);
        Assert.True(plain.NoZoning);
        Assert.Equal(SetupFacts.UseNoZoning, plain.Law);
        Assert.DoesNotContain("zoning chart", SetupSteps.Help(plain, null)!, StringComparison.Ordinal);
        Assert.DoesNotContain("zoning chart", plain.Law, StringComparison.Ordinal);
        Assert.DoesNotContain("City", plain.Law, StringComparison.Ordinal);
        Assert.Equal("Helps decide the code: a house or townhouse, or another building.", SetupSteps.Help(plain, null));
        // R101.2's limits said with it, never "a one-family dwelling is the Residential Code's" whatever its height
        Assert.Contains("no more than three stories above grade plane", plain.Law, StringComparison.Ordinal);
        Assert.Contains("detached", plain.Law, StringComparison.Ordinal);
        // a use Gordium doesn't know: never "the City's uses" there
        var typed = SetupFacts.WithoutDistrict([.. ithaca.Fields.Where(f => f.Mark != Marks.Zone)
                                                    .Select(f => f.Mark == Marks.Use ? f with { Problem = "“x” isn't one of the City's uses Gordium knows. Choose one." } : f)]);
        Assert.Equal("“x” isn't one of the uses Gordium knows. Choose one.", typed.Single(f => f.Mark == Marks.Use).Problem);
        // the address promises no district there
        if (fields.SingleOrDefault(f => f.Mark == Marks.Address) is { } address)
            Assert.DoesNotContain("district", SetupSteps.Help(address, null)!, StringComparison.Ordinal);
        // the form's headline as it is redrawn says the same count (SetupView's refresh)
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
        Assert.Contains("SetupSteps.Headline(live, _screen.FactCount)", view, StringComparison.Ordinal);
    }

    /// <summary>The client-model eval of 2026-12-08: one Setup form said "4 facts decide which laws apply", "0 of 5 set" and
    /// "5 steps left to set" at once (a Buffalo address not given yet: the address was a numbered step the headline
    /// didn't count). Every number on the form now counts the same steps, or says what else it counts: the headline the
    /// facts, the count "Address and 4 facts" (4 + 1 = 5), Start the steps left (5 - 0 = 5). Expected words typed from the
    /// form as an architect reads it, never from the code under test.</summary>
    [Fact]
    public void Every_count_on_the_form_counts_the_same_steps_with_or_without_a_district_or_an_address()
    {
        static (string Headline, string Progress, string Start) Said(SetupScreen s, SetupDraft? d = null)
        {
            var live = SetupSteps.Of(s, d);
            return (SetupSteps.Headline(live, s.FactCount), SetupSteps.Progress(live), PaneWords.StartWaits(live.Count(x => !x.Done), false));
        }
        var none = new Dictionary<Guid, MarkValue>();
        RevitModel Bare(string? address, Dictionary<Guid, MarkValue>? marks = null) =>
            new() { Document = "x.rvt", Marked = Building, ProjectMarks = marks ?? none, ProjectAddress = address };
        // a place with no zoning rulebook (Buffalo), no address given yet: the worker places nothing, no district is asked
        var noPlace = Options with { Place = new PlaceInfo(null, null, false, "Address: needed to know which codes apply", null, null) };
        var buffalo = SetupScreen.Build(Bare(null), [], noPlace);
        Assert.Equal(["Address", "Use", "Occupancy groups", "Stories above grade plane", "Sprinklers and new or existing"],
                     buffalo.Steps.Select(x => x.Title));
        Assert.Equal(("4 facts decide which laws apply", "Address and 4 facts: 0 of 5 set", "5 steps left to set"), Said(buffalo));
        // as it is filled, the numbers move together: one set, four left
        Assert.Equal(("4 facts decide which laws apply", "Address and 4 facts: 1 of 5 set", "4 steps left to set"),
                     Said(buffalo, Draft((Marks.Use, "one_family_detached"))));
        // the address given (New York State's own law, no district): only the four facts are steps
        var state = Options with { Place = new PlaceInfo("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, "Local zoning is not checked", null) };
        var given = SetupScreen.Build(Bare("288 Main St, Buffalo, NY 14209"), [], state);
        Assert.Equal(("4 facts decide which laws apply", "0 of 4 set", "4 steps left to set"), Said(given));
        // the City of Ithaca, where the district is asked: five facts, and the address a sixth step while none is given
        var ithaca = SetupScreen.Build(Bare(null), [], Options with { Place = PlaceInfo.Ithaca });
        Assert.Equal(["Address", "Zoning district", "Use", "Occupancy groups", "Stories above grade plane", "Sprinklers and new or existing"],
                     ithaca.Steps.Select(x => x.Title));
        Assert.Equal(("5 facts decide which laws apply", "Address and 5 facts: 0 of 6 set", "6 steps left to set"), Said(ithaca));
        Assert.Equal(("5 facts decide which laws apply", "0 of 5 set", "5 steps left to set"), Said(Screen()));
        // a fact holding what the check would refuse is a step too (a street edge typed by hand): said, so 5 + 1 = 6
        var typed = Screen(model: Model(new Dictionary<Guid, MarkValue> { [Marks.StreetEdge.Guid] = new(true, Text: "the south one") }));
        Assert.Equal(("5 facts decide which laws apply", "5 facts and 1 to correct: 0 of 6 set", "6 steps left to set"), Said(typed));
        // the form as drawn says what it says as redrawn (SetupView: the headline, its count and Start all from `live`)
        Assert.Equal(buffalo.Headline, Said(buffalo).Headline);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupView.cs"));
        Assert.Contains("_count.Text = SetupSteps.Progress(live);", view, StringComparison.Ordinal);
        Assert.Contains("PaneWords.StartWaits(live.Count(s => !s.Done), _screen.Edition.Blocked)", view, StringComparison.Ordinal);
    }

    /// <summary>Review rounds 1 to 3 of the honest counts: the footer counts the facts left and the facts to correct apart,
    /// as the count line does ("5 facts and 1 to correct"), never every step a "fact" ("Answer the 5 facts left" stood
    /// under "4 facts and 1 to correct"); a fact corrected in the form, before Save, is said "corrected", never still "to
    /// correct" under "Everything the check needs is set".</summary>
    [Fact]
    public void The_footer_and_the_count_say_the_facts_and_the_corrections_apart()
    {
        var typed = Screen(model: Model(new Dictionary<Guid, MarkValue> { [Marks.StreetEdge.Guid] = new(true, Text: "the south one") }));
        // the district chosen first: while it is blank the footer says only that nothing is checked without it (round 2)
        var zone = Draft((Marks.Zone, "R-3a"));
        Assert.Equal("5 facts and 1 to correct: 1 of 6 set", SetupSteps.Progress(SetupSteps.Of(typed, zone)));
        Assert.Equal("Saves 1 fact to Project Information (one undo). Answer the 4 facts left and correct street edge to start the check.",
                     PaneWords.FactsFooter(typed, zone));
        // the edge picked on the plan (in the form, before Save): corrected, never still "to correct" under "Everything the
        // check needs is set" (review round 2)
        var all = Draft([.. AllFive, (Marks.StreetEdge, StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(10, 0, 0))]))]);
        var done = SetupSteps.Of(typed, all);
        Assert.Equal(("Everything the check needs is set", "5 facts and 1 corrected: 6 of 6 set"), (SetupSteps.Headline(done, typed.FactCount), SetupSteps.Progress(done)));
        // three to correct (an edge typed by hand, two counts the check can't read): still never "facts" (round 3)
        var three = Screen(model: Model(new Dictionary<Guid, MarkValue>
        {
            [Marks.StreetEdge.Guid] = new(true, Text: "the south one"), [Marks.DwellingUnits.Guid] = new(true, 0),
            [Marks.UnitsInAttachedBuilding.Guid] = new(true, 0),
        }));
        Assert.Equal("5 facts and 3 to correct: 1 of 8 set", SetupSteps.Progress(SetupSteps.Of(three, zone)));
        Assert.Equal("Saves 1 fact to Project Information (one undo). Answer the 4 facts left and correct the 3 holding a problem to start the check.",
                     PaneWords.FactsFooter(three, zone));
        // a place with no district (an address given, New York State's own law): the four facts, nothing blocking
        var state = Options with { Place = new PlaceInfo("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, "Local zoning is not checked", null) };
        var given = SetupScreen.Build(new RevitModel { Document = "x.rvt", Marked = Building, ProjectMarks = new Dictionary<Guid, MarkValue>(), ProjectAddress = "288 Main St, Buffalo, NY 14209" }, [], state);
        Assert.Equal("Answer the 4 facts left to start the check.", PaneWords.FactsFooter(given, new SetupDraft()));
    }

    /// <summary>Review round 5 of the honest counts: "5 FACTS DECIDE WHICH LAWS APPLY" stood over six numbered rows, the
    /// sixth a street edge typed by hand (a fact to correct). The headings come from the one list of steps: the facts'
    /// heading over exactly the facts it counts, any fact to correct under its own heading, the address under its own;
    /// the headline's number, the heading's and the count line's parts are the rows under each. Expected headings and
    /// row counts typed from the form as an architect reads it, never from the code under test.</summary>
    [Fact]
    public void Every_heading_sits_over_exactly_the_rows_it_counts()
    {
        static IReadOnlyList<(string Heading, int Rows)> Drawn(SetupScreen s, SetupDraft? d = null) =>
            [.. SetupSteps.Of(s, d).GroupBy(x => x.Section).Select(g => (g.Key, g.Count()))];   // as SetupView draws them
        var typed = Screen(model: Model(new Dictionary<Guid, MarkValue> { [Marks.StreetEdge.Guid] = new(true, Text: "the south one") }));
        Assert.Equal([("5 FACTS DECIDE WHICH LAWS APPLY", 5), ("TO CORRECT BEFORE THE CHECK", 1)], Drawn(typed));
        Assert.Equal("5 facts decide which laws apply", typed.Headline);
        Assert.Equal("5 facts and 1 to correct: 0 of 6 set", SetupSteps.Progress(typed.Steps));
        var three = Screen(model: Model(new Dictionary<Guid, MarkValue>
        {
            [Marks.StreetEdge.Guid] = new(true, Text: "the south one"), [Marks.DwellingUnits.Guid] = new(true, 0),
            [Marks.UnitsInAttachedBuilding.Guid] = new(true, 0),
        }));
        Assert.Equal([("5 FACTS DECIDE WHICH LAWS APPLY", 5), ("TO CORRECT BEFORE THE CHECK", 3)], Drawn(three));
        // corrected in the form, before Save: still its own row under its own heading, the facts' heading still five
        var all = Draft([.. AllFive, (Marks.StreetEdge, StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(10, 0, 0))]))]);
        Assert.Equal([("5 FACTS DECIDE WHICH LAWS APPLY", 5), ("TO CORRECT BEFORE THE CHECK", 1)], Drawn(typed, all));
        // no address given, no district asked (a place with no zoning rulebook): the address, then four facts
        var noPlace = Options with { Place = new PlaceInfo(null, null, false, "Address: needed to know which codes apply", null, null) };
        var buffalo = SetupScreen.Build(new RevitModel { Document = "x.rvt", Marked = Building, ProjectMarks = new Dictionary<Guid, MarkValue>(),
                                                         ProjectAddress = null }, [], noPlace);
        Assert.Equal([("WHERE THE PROJECT IS", 1), ("4 FACTS DECIDE WHICH LAWS APPLY", 4)], Drawn(buffalo));
        Assert.Equal("4 facts decide which laws apply", buffalo.Headline);
        // the invariant on every form above: the number in the headline and in the facts' heading is the rows under it
        foreach (var s in new[] { typed, three, buffalo, Screen() })
        {
            var facts = s.Steps.Count(SetupSteps.IsFact);
            Assert.Equal(facts, s.FactCount);
            Assert.All(s.Steps.Where(SetupSteps.IsFact), x => Assert.Equal($"{facts} FACTS DECIDE WHICH LAWS APPLY", x.Section));
        }
    }

    [Fact]
    public void The_headline_never_grows_as_the_form_is_filled()
    {
        // UX audit of 2026-12-06: "Set 7 things" became "Set 9" once the use was chosen
        Assert.Equal("5 facts decide which laws apply", Screen().Headline);
        Assert.Equal("5 facts decide which laws apply", Screen(Draft((Marks.Use, "multiple_family"))).Headline);
        Assert.Equal("5 facts decide which laws apply", Screen(Draft((Marks.Use, "one_family_detached"))).Headline);
        Assert.Equal(5, Screen(Draft((Marks.Use, "one_family_detached"))).Steps.Count);
        Assert.Equal("Everything the check needs is set", Screen(Draft(AllFive)).Headline);
    }

    [Fact]
    public void Start_waits_for_all_five_and_check_zoning_only_needs_the_district()
    {
        Assert.False(SetupSteps.CanStart(Screen()));
        Assert.False(SetupSteps.ZoningOnly(Screen()));                                // nothing is checked without the district
        var zoneOnly = Screen(Draft((Marks.Zone, "R-3a")));
        Assert.False(SetupSteps.CanStart(zoneOnly));
        Assert.True(SetupSteps.ZoningOnly(zoneOnly));
        for (var left = 1; left < AllFive.Length; left++)
        {
            // any one of the five blank: never Start
            var s = Screen(Draft([.. AllFive.Where((_, i) => i != left)]));
            Assert.False(SetupSteps.CanStart(s), AllFive[left].Item1.Name);
            Assert.True(SetupSteps.ZoningOnly(s));
            Assert.EndsWith(", or check zoning only.", PaneWords.FactsFooter(s, Draft([.. AllFive.Where((_, i) => i != left)])), StringComparison.Ordinal);
        }
        // the card under the five facts points up to them; Start waiting says what for (eval of the UX stack: a greyed
        // "Save 2 and check", and "from the facts below" with the facts above)
        Assert.StartsWith("Decided when it is checked, from the facts above", Screen().Governing!.Why, StringComparison.Ordinal);
        Assert.Equal("3 steps left to set", PaneWords.StartWaits(3, false));
        Assert.Equal("1 step left to set", PaneWords.StartWaits(1, false));
        Assert.Equal("Choose the edition in force", PaneWords.StartWaits(0, true));
        var all = Screen(Draft(AllFive));
        // Why / Change's edition in the architect's words, from the list's fields (eval of the UX stack: the source's
        // provenance note, with its pointers into the repository, was shown as it is)
        Assert.Equal("2025, in force since 2025-12-31 under 19 NYCRR Part 1221.", all.Governing!.Code!.Said);
        Assert.Equal("2025, in force under 19 NYCRR Part 1221.",
                     new CodeEditionLine("x", "2025", null, "README", "19 NYCRR Part 1221").Said);
        Assert.Null(new CodeEditionLine("x", null, null, null).Said);
        Assert.Null(new CodeEditionLine("x", null, "2025-12-31", "y", "19 NYCRR Part 1221").Said);
        Assert.True(SetupSteps.CanStart(all));
        Assert.False(SetupSteps.ZoningOnly(all));
        // eval of the UX stack: the last fact typed after the form was drawn starts the check as the footer says (no
        // redraw while typing); a typed value that can't be written never does
        var drawn = Draft([.. AllFive.Where(f => f.Item1 != Marks.StoriesAboveGradePlane)]);
        var before = Screen(drawn);
        Assert.False(SetupSteps.CanStart(before, drawn));
        drawn.Choose(Marks.StoriesAboveGradePlane, "2");
        Assert.True(SetupSteps.CanStart(before, drawn));
        Assert.False(SetupSteps.ZoningOnly(before, drawn));                              // never beside Start
        Assert.True(SetupSteps.ZoningOnly(before, Draft([.. AllFive.Where(f => f.Item1 != Marks.StoriesAboveGradePlane)])));
        // the district chosen and Stories emptied over a held count: never Check zoning only, whose Save would refuse the
        // emptied box (final pass, review round 2: the only pin of this had no district, so it held without the guard)
        var held = Model(new Dictionary<Guid, MarkValue> { [Marks.StoriesAboveGradePlane.Guid] = new(true, 3) });
        var zoned = Draft((Marks.Zone, "R-3a"));
        Assert.True(SetupSteps.ZoningOnly(Screen(zoned, held), zoned));
        var emptied = Draft((Marks.Zone, "R-3a"), (Marks.StoriesAboveGradePlane, ""));
        var emptiedScreen = Screen(emptied, held);
        Assert.True(SetupSteps.ZoningOnly(SetupSteps.Of(emptiedScreen, emptied)));         // the steps alone would offer it
        Assert.False(SetupSteps.ZoningOnly(emptiedScreen, emptied));
        // an optional number box (More facts) emptied over a held count: Start waits and the footer says why, never
        // "Then checks" over a Save that refuses it and checks nothing (final pass, review round 3)
        var units = Model(new Dictionary<Guid, MarkValue> { [Marks.DwellingUnits.Guid] = new(true, 2) });
        var five = Draft(AllFive);
        Assert.True(SetupSteps.CanStart(Screen(five, units), five));
        var blankUnits = Draft([.. AllFive, (Marks.DwellingUnits, "")]);
        var blankScreen = Screen(blankUnits, units);
        var unitsBox = blankScreen.Fields.Single(f => f.Mark == Marks.DwellingUnits);
        Assert.False(unitsBox.Required);
        Assert.True(blankUnits.Emptied(unitsBox));
        Assert.False(SetupSteps.CanStart(blankScreen, blankUnits));
        Assert.False(SetupSteps.CanStart(blankScreen));
        var unitsFoot = PaneWords.FactsFooter(blankScreen, blankUnits);
        Assert.Contains(SetupDraft.EmptiedShort(unitsBox), unitsFoot, StringComparison.Ordinal);
        Assert.DoesNotContain("Then checks", unitsFoot, StringComparison.Ordinal);
        Assert.DoesNotContain("Checks;", unitsFoot, StringComparison.Ordinal);
        // drawn once, as the step, never again in More facts (review round 4)
        Assert.Contains(blankScreen.Steps, s => s.Field?.Mark == Marks.DwellingUnits);
        Assert.DoesNotContain(SetupSteps.MoreFields(blankScreen), f => f.Mark == Marks.DwellingUnits);
        Assert.Contains(SetupSteps.MoreFields(Screen(five, units)), f => f.Mark == Marks.DwellingUnits);
        Assert.StartsWith("Saves", PaneWords.FactsFooter(before, drawn), StringComparison.Ordinal);
        Assert.Contains("Then checks;", PaneWords.FactsFooter(before, drawn), StringComparison.Ordinal);
        drawn.Choose(Marks.StoriesAboveGradePlane, "two");
        Assert.False(SetupSteps.CanStart(before, drawn));
        Assert.Equal("Check zoning only", PaneWords.CheckZoningOnly);
        // Check without them is gone from the form
        Assert.DoesNotContain("PaneWords.CheckWithout", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupView.cs")),
                              StringComparison.Ordinal);
    }

    [Fact]
    public void A_zoning_only_check_is_one_with_any_of_the_five_but_the_district_blank()
    {
        RevitModel With(params MarkDefinition[] set) => Model(set.ToDictionary(m => m.Guid, m => new MarkValue(true, Text: "x")));
        Assert.True(FiveFacts.ZoningOnly(With(Marks.Zone)));
        Assert.True(FiveFacts.ZoningOnly(With(Marks.Zone, Marks.Use, Marks.OccupancyGroups, Marks.StoriesAboveGradePlane, Marks.SprinklerSystem)));
        Assert.False(FiveFacts.ZoningOnly(With([.. SetupFacts.Required])));
        Assert.Equal([Marks.ProjectWork], FiveFacts.Blank(With(Marks.Zone, Marks.Use, Marks.OccupancyGroups, Marks.StoriesAboveGradePlane, Marks.SprinklerSystem)));
    }

    // ---- suggestions: only ever suggestions, with their source ------------------------------------------------------

    [Fact]
    public void The_group_is_suggested_only_where_the_code_names_the_use_and_only_chosen_by_accept()
    {
        var s = Screen(Draft((Marks.Use, "multiple_family")));
        var g = Assert.Single(s.Suggestions);
        Assert.Equal((Marks.OccupancyGroups, "R-2"), (g.Mark, g.Value));
        Assert.Contains("BCNYS 310.3", g.Basis, StringComparison.Ordinal);                 // the code's own words, quoted
        Assert.False(s.Steps.Single(x => x.Field?.Mark == Marks.OccupancyGroups).Done);  // a suggestion is not the fact
        Assert.Empty(Screen(Draft((Marks.Use, "one_family_detached"))).Suggestions);      // R-3 isn't suggested (Ben's tweak)
        // Accept chooses it in the form only; nothing is written until Save
        var d = Draft((Marks.Use, "multiple_family"));
        FactSuggestions.Accept(d, s.Suggestions);
        Assert.Equal("R-2", d.Chosen(Marks.OccupancyGroups));
        var after = Screen(d);
        Assert.True(after.Steps.Single(x => x.Field?.Mark == Marks.OccupancyGroups).Done);
        Assert.Empty(after.Suggestions);
        Assert.DoesNotContain(Marks.OccupancyGroups.Guid, Model().ProjectMarks.Keys);
        // every group unticked (#434's ticks: "" is not stated): the step is open again and so is the suggestion
        // (merge train 10, round 2: it stayed hidden while the step asked for a group)
        d.Choose(Marks.OccupancyGroups, "");
        var cleared = Screen(d);
        Assert.False(cleared.Steps.Single(x => x.Field?.Mark == Marks.OccupancyGroups).Done);
        var back = Assert.Single(cleared.Suggestions);
        Assert.Equal((Marks.OccupancyGroups, "R-2"), (back.Mark, back.Value));
        d.Choose(Marks.OccupancyGroups, "  ");                                          // a box of spaces is blank too (round 3)
        Assert.Single(Screen(d).Suggestions);
    }

    [Fact]
    public void The_stories_are_suggested_only_when_the_ground_is_known_with_the_working_per_level()
    {
        StoryLevel L(string n, double e, bool rooms = true, bool not = false) => new(n, e, rooms, not);
        // the ground not known: each level said, nothing suggested (Ben's tweak: otherwise ask)
        var none = StoryCount.Of([L("Level 1", 0), L("Level 2", 10), L("Roof", 20, rooms: false)], null);
        Assert.Null(none.Suggested);
        Assert.All(none.Lines.Where(l => l.Level.HasRooms), l => Assert.Equal(StoryCall.NotTold, l.Call));
        // ground known, every level told: Level 1 and 2 counted (floors at or above the grade plane), the roof marked Not a story
        var told = StoryCount.Of([L("Level 1", 0), L("Level 2", 10), L("Roof", 20, rooms: false, not: true)], 0);
        Assert.Equal(2, told.Suggested);
        Assert.Equal([StoryCall.Counted, StoryCall.Counted, StoryCall.Skipped], told.Lines.Select(l => l.Call));
        Assert.Equal("Roof (20'-0\"): not counted, you marked it Not a story", told.Lines[2].Words);
        // a roof with no rooms and no mark: a story nobody drew rooms on, or not one: can't tell, so no suggestion
        Assert.Null(StoryCount.Of([L("Level 1", 0), L("Roof", 20, rooms: false)], 0).Suggested);
        // a level below the grade plane: it may still be a story above it (R202 item 2): never a count
        var below = StoryCount.Of([L("Basement", -9), L("Level 1", 1)], 0);
        Assert.Null(below.Suggested);
        // its ask is said under the levels' lines, in their fold: they are above it (eval of the UX stack)
        Assert.Equal("Gordium can't count them from the levels (above): type the stories above grade plane.", below.Ask);
        Assert.Contains("12 ft", below.Lines[0].Words, StringComparison.Ordinal);
        // on the form: suggested with the working as its source, chosen only by Accept
        var s = Screen(Draft((Marks.Use, "multiple_family")), Model(levels: [L("Level 1", 0), L("Level 2", 10), L("Level 3", 20)], grade: 0));
        var st = s.Suggestions.Single(x => x.Mark == Marks.StoriesAboveGradePlane);
        Assert.Equal("3", st.Value);
        Assert.Contains("Level 3 (20'-0\"): counted", st.Basis, StringComparison.Ordinal);
        Assert.Contains("STORY ABOVE GRADE PLANE", st.Basis, StringComparison.Ordinal);
        Assert.False(s.Steps.Single(x => x.Field?.Mark == Marks.StoriesAboveGradePlane).Done);
        // review round 1: with nothing suggested, the form still shows the working per level under the stories (folded)
        Assert.NotNull(Screen(Draft((Marks.Use, "multiple_family")), Model(levels: [L("Level 1", 0)])).Stories);
        Assert.Contains("_screen.Stories is { Lines.Count: > 0 } stories && stories.Suggested is null",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupView.cs")), StringComparison.Ordinal);
    }

    // ---- Code that governs and its edition ---------------------------------------------------------------------------

    [Fact]
    public void Code_that_governs_says_the_code_its_edition_and_basis_from_the_data()
    {
        var bc = Screen(Draft((Marks.Use, "multiple_family"))).Governing!;
        Assert.Equal("This building: 2025 Building Code of New York State (BCNYS) · in force since 2025-12-31", bc.Headline);
        Assert.Equal("Incorporated by 19 NYCRR Part 1221 and in force since 2025-12-31.", bc.Code!.InForce);
        Assert.Equal("City of Ithaca Code, Chapter 325 Zoning", bc.Plus);
        // never a weaker code than the facts require: the use already puts it under the Building Code
        Assert.False(bc.ExceptionOffered);
        // a house: decided at the check from the facts that decide it, never assumed; the exception offered
        var house = Screen(Draft((Marks.Use, "one_family_detached"))).Governing!;
        Assert.Null(house.Code);
        Assert.Equal("This building: decided when it is checked", house.Headline);
        Assert.True(house.ExceptionOffered);
        Assert.Equal(GoverningCode.DecidingFacts, house.Deciding);
        // R101.2's exception chosen: the Building Code, said as the architect's choice
        var chosen = Screen(Draft((Marks.Use, "one_family_detached"), (Marks.FollowsBuildingCode, "Yes"))).Governing!;
        Assert.StartsWith("2025 Building Code", chosen.Code!.Title, StringComparison.Ordinal);
        Assert.Contains("R101.2's exception", chosen.Why, StringComparison.Ordinal);
        // after a check: the check's own decision, its why and the law's words, while the deciding facts stand
        var w = new WhichCode("residential_code", "2025 Residential Code of New York State", "a detached one-family dwelling, 2 stories (R101.2)", null,
                              [new CodeCite("R101.2", "24", "not more than three stories above grade plane", "2025 Residential Code of New York State")]);
        var checkedUnder = GoverningCode.Of(Options, w, false, "one_family_detached", null, EditionChoice.InForce);
        Assert.Equal("This building: 2025 Residential Code of New York State (RCNYS) · in force since 2025-12-31", checkedUnder.Headline);
        Assert.Equal(["R101.2, p.24: “not more than three stories above grade plane”"], checkedUnder.Law);
        Assert.Null(GoverningCode.Of(Options, w, true, "one_family_detached", null, EditionChoice.InForce).Code);   // a fact changed since
        // independent review rounds 2 and 3 of PR 2: that check's reason and law's words are never shown under an earlier
        // edition's headline
        var blocked = GoverningCode.Of(Options, w, false, "one_family_detached", null, EditionChoice.Read("earlier:2020"));
        Assert.Null(blocked.Code);
        Assert.Equal(GoverningCode.BlockedWhy, blocked.Why);
        Assert.Empty(blocked.Law);
    }

    [Fact]
    public void An_earlier_edition_is_said_plainly_not_covered_and_nothing_is_checked()
    {
        Assert.Equal(["2025"], GoverningCode.EditionsOf(Codes));                     // only editions Gordium has rulebooks for
        var earlier = EditionChoice.Read("earlier:2020");
        Assert.Equal("2020", earlier.Earlier);
        Assert.Equal("earlier:2020", earlier.Words);
        Assert.Null(EditionChoice.Read("").Earlier);
        Assert.Null(EditionChoice.Read("2019").Earlier);
        var s = Screen(Draft(AllFive), edition: earlier);
        Assert.Equal("Gordium checks the 2025 codes only; this project's 2020 code isn't covered yet. Nothing is checked against the " +
                     "wrong edition: the check waits until you choose the edition in force.", s.Governing!.NotCovered);
        Assert.False(SetupSteps.CanStart(s));
        Assert.False(SetupSteps.ZoningOnly(s));
        // and with only the district set, where Check zoning only is otherwise offered: never on an earlier edition (the
        // edition alone hides it: review round 7 of PR 3)
        Assert.True(SetupSteps.ZoningOnly(Screen(Draft((Marks.Zone, "R-3a")))));
        Assert.False(SetupSteps.ZoningOnly(Screen(Draft((Marks.Zone, "R-3a")), edition: earlier)));
        Assert.Contains(SetupScreen.EditionKey, s.Needed);
        Assert.Equal(s.Governing.NotCovered, PaneWords.FactsFooter(s, Draft(AllFive)));
        Assert.True(SetupSteps.CanStart(Screen(Draft(AllFive))));
        // only a year before every edition Gordium has is taken as earlier
        Assert.True(GoverningCode.IsEarlier("2020", ["2025"]));
        Assert.False(GoverningCode.IsEarlier("2025", ["2025"]));
        Assert.False(GoverningCode.IsEarlier("20x0", ["2025"]));
        // independent review of PR 2: with no editions known (no codes list), no year is taken as earlier
        Assert.False(GoverningCode.IsEarlier("2020", []));
        Assert.False(GoverningCode.IsEarlier("2030", []));
        // and no edition Gordium has is said to govern a project on an earlier edition, or one whose edition can't be read
        // (independent review of PR 2: "This building: 2025 Building Code …" over "its 2020 code isn't covered")
        Assert.StartsWith("This building: 2025 ", Screen(Draft(AllFive)).Governing!.Headline, StringComparison.Ordinal);
        Assert.Null(s.Governing.Code);
        Assert.Equal("This building: its 2020 code, which Gordium doesn't check yet", s.Governing.Headline);
        // round 2: nor the reason and law's words of the edition Gordium has under it
        Assert.Equal(GoverningCode.BlockedWhy, s.Governing.Why);
        Assert.Empty(s.Governing.Law);
        // and the edition in force can always be chosen back, the worker's codes list or not
        Assert.Equal([("2025 (Gordium checks it)", ""), ("An earlier edition (the permit was applied for before)", "earlier")],
                     GoverningCode.EditionItems(["2025"]));
        Assert.Equal([("The edition in force (Gordium checks it)", ""), ("An earlier edition (the permit was applied for before)", "earlier")],
                     GoverningCode.EditionItems([]));
        var unreadable = Screen(Draft(AllFive), edition: EditionChoice.Read("2020 IRC")).Governing!;
        Assert.Null(unreadable.Code);
        Assert.Equal("This building: the edition isn't known yet", unreadable.Headline);
        // never sent to the checker
        Assert.DoesNotContain(Marks.CodeEdition, Marks.All);
    }

    /// <summary>Review round 1: an earlier edition is a hard stop. The gate shows the form even where everything missing
    /// was checked anyway before; Save and check and Check project never send it; the headline never says all is set.</summary>
    [Fact]
    public void An_earlier_edition_is_never_sent_anyway()
    {
        Assert.True(SetupGate.NeverSent([SetupScreen.EditionKey]));
        Assert.Equal(SetupStep.Show, SetupGate.Decide([SetupScreen.EditionKey], [SetupScreen.EditionKey]));
        Assert.Equal(SetupStep.Show, SetupGate.Decide([SetupScreen.EditionKey, Marks.Use.Name], [SetupScreen.EditionKey, Marks.Use.Name]));
        Assert.Equal(SetupStep.SendAnyway, SetupGate.Decide([Marks.Use.Name], [Marks.Use.Name]));       // an ordinary gap, as before
        var s = Screen(Draft(AllFive), edition: EditionChoice.Read("earlier:2020"));
        Assert.NotEqual("Everything the check needs is set", s.Headline);
        var src = Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin");
        Assert.Contains("if (SetupGate.NeverSent(screen.Needed))", File.ReadAllText(Path.Combine(src, "SetupFlow.cs")), StringComparison.Ordinal);
        Assert.Contains("if (step != SetupStep.Show && CodeEditionMark.Read(doc).Blocked)", File.ReadAllText(Path.Combine(src, "CheckProject.cs")), StringComparison.Ordinal);
    }

    /// <summary>Review round 1: the occupancy group (one of the five) and every Project Information fact the code choice
    /// reads decide it: a change to any drops the last check's decision.</summary>
    [Fact]
    public void Every_fact_the_code_choice_reads_is_a_deciding_fact()
    {
        foreach (var m in new[] { Marks.Use, Marks.StoriesAboveGradePlane, Marks.OccupancyGroups, Marks.DwellingUnits, Marks.SeparateMeansOfEgress,
                                  Marks.TownhouseUnits, Marks.CareFacility, Marks.BedAndBreakfast, Marks.FollowsBuildingCode })
            Assert.Contains(m, GoverningCode.DecidingFacts);
    }

    /// <summary>Review round 1: Check zoning only says what it does (Zoning shown alone, a fail anywhere still shown, the
    /// blank facts' rules in review), never that every other law's rules need review; a problem in the sprinklers' second
    /// answer holds it back too.</summary>
    [Fact]
    public void Check_zoning_only_says_what_it_does()
    {
        var d = Draft((Marks.Zone, "R-3a"));
        var footer = PaneWords.FactsFooter(Screen(d), d);
        Assert.Equal("Saves 1 fact to Project Information (one undo). Answer the 4 facts left to start the check, or check zoning only.", footer);
        Assert.DoesNotContain("every other law's rules", footer, StringComparison.Ordinal);
        // what it does, said where it is clicked
        Assert.Contains("shows Zoning alone, every other topic off (a fail anywhere still shows); the rules a blank fact decides need review, never a pass",
                        File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupView.cs")), StringComparison.Ordinal);
        var work = new SetupField(Marks.ProjectWork, "Work", FieldKind.Choice, SetupFacts.NeededGroup, true, [], "x", "law", "a problem");
        var zone = new SetupField(Marks.Zone, "Zone", FieldKind.Choice, SetupFacts.NeededGroup, true, [new("R-3a", "R-3a")], "R-3a", "law", null);
        var sprinklers = new SetupField(Marks.SprinklerSystem, "Sprinklers", FieldKind.Choice, SetupFacts.NeededGroup, true, [], null, "law", null);
        Assert.False(SetupSteps.ZoningOnly([new SetupTask(Marks.Zone.Name, "Zoning district", SetupSteps.Facts, zone, null, true),
                                            new SetupTask(Marks.SprinklerSystem.Name, "Sprinklers", SetupSteps.Facts, sprinklers, null, false) { Second = work }]));
        // a forced zoning-only choice is never kept over the project's own: every write of a choice goes through KeepSets
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/ResultsView.cs"));
        Assert.Contains("if (_content?.ZoningOnly != true)", view, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(view, @"\bSaveSets\(choice\.Words\(\)\)"));   // KeepSets' own
    }

    /// <summary>Review round 2: words on Gordium: Code edition Gordium can't read ("2020", "2020 IRC") are never the
    /// edition in force: said, and nothing checked until the edition is chosen.</summary>
    [Theory]
    [InlineData("2020")]
    [InlineData("2020 IRC")]
    [InlineData("earlier 2020")]
    public void Edition_words_gordium_cant_read_stop_the_check(string words)
    {
        var e = EditionChoice.Read(words);
        Assert.True(e.Blocked);
        Assert.Equal(words, e.Unreadable);
        var s = Screen(Draft(AllFive), edition: e);
        Assert.True(SetupGate.NeverSent(s.Needed));
        Assert.False(SetupSteps.CanStart(s));
        Assert.False(SetupSteps.ZoningOnly(s));
        Assert.Equal($"Gordium can't read “{words}” in Gordium: Code edition. Choose the edition under Why / Change: nothing is checked until then.",
                     s.Governing!.NotCovered);
        Assert.False(EditionChoice.Read("").Blocked);
        Assert.False(EditionChoice.Read("  ").Blocked);
        Assert.Contains("CodeEditionMark.Read(doc).Blocked", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/CheckProject.cs")), StringComparison.Ordinal);
        // the docs say it too (review round 3): never "unreadable: the edition in force", never "Check now anyway"
        Assert.DoesNotContain("unreadable: the edition in force", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/CodeEditionMark.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("Check now anyway, as a link beside Save", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Reading/PaneWords.cs")), StringComparison.Ordinal);
    }

    /// <summary>Review round 2: every Project Information fact code_scope.decide reads (its READS, read here from
    /// code_scope.py) makes the last check's decision stale when it changes.</summary>
    [Fact]
    public void Every_fact_the_decision_reads_makes_it_stale()
    {
        var py = File.ReadAllText(Path.Combine(Env.Repo, "packages/design_checker/design_checker/code_scope.py"));
        var reads = System.Text.RegularExpressions.Regex.Match(py, @"READS = \(([^)]*)\)").Groups[1].Value;
        var keys = System.Text.RegularExpressions.Regex.Matches(reads, "\"([a-z_]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("accessory_dwelling_unit", keys);
        foreach (var key in keys)
            if (Marks.All.FirstOrDefault(m => m.Categories.Contains(Marks.ProjectInformation) && m.Feeds.Split(' ')[0] == "facts." + key) is { } mark)
                Assert.Contains(mark, GoverningCode.StaleFacts);
        Assert.All(GoverningCode.DecidingFacts, m => Assert.Contains(m, GoverningCode.StaleFacts));
        Assert.Contains("GoverningCode.StaleFacts.Select(", File.ReadAllText(Path.Combine(Env.Repo, "apps/revit_addin/src/Gordium.Revit.Addin/SetupFlow.cs")), StringComparison.Ordinal);
    }

    /// <summary>Review round 1: the lot's facts left the gate but are still always asked (never folded under topics off).</summary>
    [Fact]
    public void The_lot_facts_are_still_always_asked()
    {
        Assert.True(ProjectQuestions.AlwaysAsked("facts.lot_surveyed"));
        Assert.True(ProjectQuestions.AlwaysAsked("facts.street_line"));
    }

    [Fact]
    public void A_second_state_or_edition_slots_in_from_data()
    {
        // Maine's books as data (regulations/jurisdictions/maine/maine_state: IBC 2009 and NFPA 101 2012): their editions
        // listed from the data alone, newest first, with nothing in the pane naming them
        CodeInForce[] maine =
        [
            new("International Building Code 2009", "Maine", "Chapter 1", "Buildings", "checks_part", "Egress", null) { Edition = "2009", InForce = "Named by the 2016 rule." },
            new("NFPA 101 Life Safety Code 2012", "Maine", "Chapter 2", "Life safety", "checks_part", "Egress", null) { Edition = "2012", InForce = "Named in 2016." },
        ];
        Assert.Equal(["2012", "2009"], GoverningCode.EditionsOf(maine));
        Assert.Equal("Gordium checks the 2012 and 2009 codes only; this project's 2003 code isn't covered yet. Nothing is checked against the " +
                     "wrong edition: the check waits until you choose the edition in force.", GoverningCode.NotCoveredWords(GoverningCode.EditionsOf(maine), "2003"));
        // an older worker sends no edition: none said, never a guess
        var older = GoverningCode.LineOf("2025 Building Code of New York State", [new("2025 Building Code of New York State (BCNYS)", "NY", "1221", "x", "checks_part", "E", null)]);
        Assert.Equal(new CodeEditionLine("2025 Building Code of New York State (BCNYS)", null, null, null, "1221"), older);
        Assert.Null(older!.Said);      // Why / Change says no edition then, never "This edition, in force under 1221"
    }
}
