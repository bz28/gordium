using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The building checklist pre-ticked from the model (plan A2, Ben approved 2026-12-15): an elevator or lift, a ramp
/// or a shaft opening drawn in the design checked is a suggestion with what was found, taken only by the architect's
/// click; none drawn is said ("none found: …", with where it looked), never suggested as none; a line the model draws one on is never
/// answered "none" by "None of the others". Each test fails when its part is taken out.</summary>
public sealed class ChecklistFromModelTests
{
    private static RevitModel Model(params DrawnFeature[] drawn) => new()
    {
        Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress,
        Phases = ["p1", "p2"], PhaseChecked = "p2", Drawn = drawn,
    };

    private static IReadOnlyList<ChecklistItem> Items(RevitModel m, SetupDraft? draft = null) =>
        BuildingChecklist.Items(SetupScreen.Build(m, [], null, draft));

    [Fact]
    public void What_is_drawn_is_suggested_with_what_was_found_and_what_isnt_is_only_said()
    {
        var m = Model(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                      new DrawnFeature(ChecklistFromModel.Elevator, "e2", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                      new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1", "Ramps"));
        var items = Items(m);
        var lift = items.Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Equal("Yes", lift.Value);
        Assert.Equal("2 elevators or lifts drawn: Elevator - Hydraulic : 3500 lb (Specialty Equipment)", lift.Words);
        var ramp = items.Single(i => i.Mark == Marks.NoRamps).Hint!;
        Assert.Equal("No", ramp.Value);                                         // "This house has no ramps: No": it has one
        Assert.Equal("Yes", items.Single(i => i.Mark == Marks.NoRamps).Choices.Single(c => c.Value == ramp.Value).Label);
        var shaft = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.Null(shaft.Value);                                               // none drawn: said, never "none"
        Assert.StartsWith(ChecklistFromModel.NoneWords + ": no Shaft Opening, floor opening", shaft.Words);   // where it looked (S1)
        Assert.False(shaft.Unsure);
        Assert.Null(items.Single(i => i.Mark == Marks.FireRatedGlazing).Hint);  // not read from the model at all
        // nothing is chosen by itself
        Assert.All(items, i => Assert.True(i.Blank(null)));
    }

    [Fact]
    public void None_of_the_others_never_answers_none_where_one_is_drawn()
    {
        var m = Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings"),
                      new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1", "Ramps"));
        var draft = new SetupDraft();
        var stated = BuildingChecklist.NoneOfTheOthersChoices(Items(m, draft), draft);
        Assert.DoesNotContain(stated, x => x.Mark == Marks.ShaftsOrFloorOpenings || x.Mark == Marks.NoRamps);
        Assert.Contains((Marks.ElevatorsOrLifts, "No"), stated);                // none drawn: the statement covers it
        // the model's suggestions, taken by the click: the drawn lines alone, as suggested
        var use = ChecklistFromModel.Suggested(Items(m, draft), draft);
        Assert.Equal(2, use.Count);
        Assert.Contains((Marks.NoRamps, "No"), use);
        Assert.Contains((Marks.ShaftsOrFloorOpenings, "Yes"), use);
        // review round 1: the card's count and words are the lines it covers, the drawn ones said left to the architect
        Assert.Equal(stated.Count, BuildingChecklist.Coverable(Items(m, draft), draft).Count);
        Assert.DoesNotContain(BuildingChecklist.Coverable(Items(m, draft), draft), i => i.Hint is { Drawn: true });
        Assert.Equal("The 2 lines the model shows one on are left for you to answer.", BuildingChecklist.DrawnLeftWords(Items(m, draft), draft));
        var ticked = new SetupDraft();
        ticked.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(Items(m, ticked), ticked));
        Assert.Empty(BuildingChecklist.Coverable(Items(m, ticked), ticked));     // nothing "more blank since" to cover
        // answered by the architect: no longer suggested
        draft.Choose(Marks.ShaftsOrFloorOpenings, "No");
        Assert.DoesNotContain(ChecklistFromModel.Suggested(Items(m, draft), draft), x => x.Mark == Marks.ShaftsOrFloorOpenings);
    }

    [Fact]
    public void Only_the_design_checked_and_never_when_not_read()
    {
        // demolished in the phase checked: not in the building
        var gone = Model(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator", "Generic Models", PhaseDemolished: "p2"));
        Assert.Null(Items(gone).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Value);
        // not read: nothing said or suggested, and "None of the others" covers the line as any blank one
        var unread = new RevitModel { Document = "x.rvt", ProjectMarks = TestPlaces.Placed(null), ProjectAddress = TestPlaces.IthacaAddress };
        Assert.All(Items(unread), i => Assert.Null(i.Hint));
        Assert.Empty(ChecklistFromModel.Of(unread));
    }

    /// <summary>Review round 1: the Revit reader looks for elevators in Vertical Circulation too (Revit's own category for
    /// them since 2022), beside the categories they are often drawn in; pinned on its words (Revit isn't on CI).</summary>
    [Fact]
    public void The_reader_looks_in_vertical_circulation_too()
    {
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Matches(@"new\[\] \{ BuiltInCategory\.OST_VerticalCirculation, BuiltInCategory\.OST_SpecialityEquipment,\s*BuiltInCategory\.OST_GenericModel, BuiltInCategory\.OST_MechanicalEquipment \}", reader);
        Assert.Contains("foreach (var c in new[] { BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_FloorOpening })", reader, StringComparison.Ordinal);
        Assert.Contains("if (ChecklistFromModel.IsElevatorInstance(c.ToString(), family, type))", reader, StringComparison.Ordinal);
        // review round 2: Revit's own category says elevator whatever the name; a borrowed one only by the name
        Assert.True(ChecklistFromModel.IsElevatorInstance("OST_VerticalCirculation", "Hydraulic Passenger", "2500 lb"));
        Assert.False(ChecklistFromModel.IsElevatorInstance("OST_VerticalCirculation", "Exterior Stair", null));
        Assert.False(ChecklistFromModel.IsElevatorInstance("OST_GenericModel", "Hydraulic Passenger", "2500 lb"));
        Assert.True(ChecklistFromModel.IsElevatorInstance("OST_GenericModel", "M_Elevator-Electric", null));
        // review round 3: a stair or ramp lift is a lift wherever it is; a ramp family in Vertical Circulation is a ramp
        Assert.True(ChecklistFromModel.IsElevatorInstance("OST_VerticalCirculation", "Stair Lift", null));
        Assert.True(ChecklistFromModel.IsElevatorInstance("OST_VerticalCirculation", "Inclined Platform", "Ramp Lift"));
        Assert.True(ChecklistFromModel.IsRampInstance("OST_VerticalCirculation", "Curb Ramp", null));
        Assert.False(ChecklistFromModel.IsRampInstance("OST_VerticalCirculation", "Ramp Lift", null));
        Assert.False(ChecklistFromModel.IsRampInstance("OST_GenericModel", "Curb Ramp", null));
        Assert.Contains("else if (ChecklistFromModel.IsRampInstance(c.ToString(), family, type))", reader, StringComparison.Ordinal);
        Assert.Contains("drawn.AddRange(Of(BuiltInCategory.OST_Ramps)", reader, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Elevator - Hydraulic", true)]
    [InlineData("Passenger Elevators", true)]
    [InlineData("Wheelchair Lift", true)]
    [InlineData("Escalator", true)]
    [InlineData("Moving Walk 1200", true)]
    [InlineData("M_Elevator-Electric", true)]
    [InlineData("Elevator_Hydraulic", true)]
    [InlineData("Lift_Platform", true)]
    [InlineData("Moving_Walk", true)]
    [InlineData("Duplex Lift Station", false)]
    [InlineData("Sewage_Lift_Station", false)]
    [InlineData("Car Lift", false)]
    [InlineData("Vehicle_Lift", false)]
    [InlineData("Platform Lift", true)]
    [InlineData("Liftgate", false)]
    [InlineData("Uplift anchor", false)]
    [InlineData("Lifted slab", false)]
    // eval 2026-12-15, C2: the names the eval found missed (a missed name makes the line "none found", which "None of the
    // others" may cover, setting the elevator rules aside); the car/vehicle exclusion sets aside a garage car LIFT only
    [InlineData("Car Elevator", true)]
    [InlineData("Vehicle Elevator", true)]
    [InlineData("Car_Elevator", true)]
    [InlineData("Moving Walkway", true)]
    [InlineData("MovingWalk", true)]
    [InlineData("Travelator", true)]
    [InlineData("Stairlift", true)]
    [InlineData("Platformlift", true)]
    [InlineData("Homelift", true)]
    [InlineData("Wheelchairlift", true)]
    [InlineData("LULA", true)]
    [InlineData("VPL", true)]
    [InlineData("Inclinator", true)]
    [InlineData("Truck lift", false)]
    [InlineData("Auto-Lift", false)]
    [InlineData("Dumbwaiter", false)]                 // not an elevator: its hoistway is a shaft (IsDumbwaiter)
    [InlineData(null, false)]
    public void An_elevator_is_read_from_its_family_or_type_name_by_whole_words(string? name, bool elevator) =>
        Assert.Equal(elevator, ChecklistFromModel.IsElevator(name));

    /// <summary>C2: a dumbwaiter isn't an elevator under the checklist's line (ASME A17.1 defines it apart: a car for
    /// materials only; the line's rules are people's), but its hoistway is a shaft (BCNYS 3002.1): read on the Shafts
    /// line, by the Revit reader before the elevator test.</summary>
    [Fact]
    public void A_dumbwaiter_is_read_as_a_shaft()
    {
        Assert.True(ChecklistFromModel.IsDumbwaiter("Dumbwaiter"));
        Assert.True(ChecklistFromModel.IsDumbwaiter("Dumb_Waiter - 100 lb"));
        Assert.False(ChecklistFromModel.IsDumbwaiter("Waiter station"));
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        var dumb = reader.IndexOf("if (ChecklistFromModel.IsDumbwaiter(family) || ChecklistFromModel.IsDumbwaiter(type))", StringComparison.Ordinal);
        Assert.True(dumb >= 0 && dumb < reader.IndexOf("else if (ChecklistFromModel.IsElevatorInstance(c.ToString(), family, type))", StringComparison.Ordinal));
        Assert.Contains("drawn.Add(Feature(ChecklistFromModel.Shaft, fi, named));", reader, StringComparison.Ordinal);
    }

    /// <summary>S1: what the read couldn't see (a linked model not loaded, a floor's outline not read) leaves a line
    /// with none found not sure: said with why, nothing suggested, and never covered by "None of the others"; a gap of
    /// one kind leaves the others as they were. One drawn still suggests (what is drawn is drawn).</summary>
    [Fact]
    public void A_line_the_read_cant_be_sure_of_is_never_covered_as_none()
    {
        var m = Model() with
        {
            DrawnGaps = [new(null, "linked model \"Core.rvt\" isn't loaded, so what it draws isn't read"),
                         new(ChecklistFromModel.Shaft, "1 floor's outline couldn't be read")],
        };
        var draft = new SetupDraft();
        var items = Items(m, draft);
        var lift = items.Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.True(lift.Unsure);
        Assert.Null(lift.Value);
        Assert.Contains("Core.rvt", lift.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("floor's outline", lift.Words, StringComparison.Ordinal);       // the shafts' gap alone
        Assert.Contains("floor's outline", items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Words, StringComparison.Ordinal);
        var stated = BuildingChecklist.NoneOfTheOthersChoices(items, draft);
        Assert.DoesNotContain(stated, x => x.Mark == Marks.ElevatorsOrLifts || x.Mark == Marks.ShaftsOrFloorOpenings || x.Mark == Marks.NoRamps);
        Assert.Contains((Marks.FireRatedGlazing, "No"), stated);                 // a line not read from the model: as before
        Assert.Empty(ChecklistFromModel.Suggested(items, draft));
        Assert.Contains("can't be sure of", BuildingChecklist.DrawnLeftWords(items, draft), StringComparison.Ordinal);
        // fully read, none found: coverable as before
        Assert.Contains((Marks.ElevatorsOrLifts, "No"), BuildingChecklist.NoneOfTheOthersChoices(Items(Model(), draft), draft));
        // one drawn in a link: suggested, said where
        var linked = Model(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator", "Specialty Equipment, in linked model \"Core.rvt\"") { Linked = "Core.rvt" });
        Assert.Equal("Yes", Items(linked).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Value);
        // the Revit reader reads links, floor openings and floors' holes, and records the gaps (Revit isn't on CI)
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("ReadDrawnIn(linked, name, demolished, option, drawn, gaps, depth + 1);", reader, StringComparison.Ordinal);
        Assert.Contains("isn't loaded, so what it draws isn't read", reader, StringComparison.Ordinal);
        Assert.Contains("BuiltInCategory.OST_ShaftOpening, BuiltInCategory.OST_FloorOpening", reader, StringComparison.Ordinal);
        Assert.Contains("ChecklistFromModel.Holes(loops)", reader, StringComparison.Ordinal);
        Assert.Contains("DrawnGaps = drawn?.Gaps ?? [],", reader, StringComparison.Ordinal);
    }

    /// <summary>A2's eval fixes (F1): a linked model's features and gaps carry the design option and phase of the link
    /// instance they are read through in this model, so a link placed only in a secondary option, or demolished, is
    /// filtered as this model's own elements are: no "From the model: Yes", nothing sent as drawn (the checker would
    /// refuse the architect's correct No), and its gap (not loaded) leaves no line unsure.</summary>
    [Fact]
    public void A_link_outside_the_design_checked_suggests_and_sends_nothing()
    {
        RevitModel Optioned(params DrawnFeature[] drawn) => Model(drawn) with
        {
            OptionSets = [new("wing", "Wing", [new("w1", "Narrow", true), new("w2", "Wide", false)])],
        };
        var inWide = Optioned(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator", "Specialty Equipment, in linked model \"Core.rvt\"",
                                               DesignOption: "w2") { Linked = "Core.rvt" });
        var draft = new SetupDraft();
        var lift = Items(inWide, draft).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Null(lift.Value);
        Assert.False(lift.Unsure);
        Assert.Empty(ChecklistFromModel.Suggested(Items(inWide, draft), draft));
        Assert.Empty(ChecklistFromModel.FeaturesDrawn(inWide)!["elevator"]!.AsArray());
        // the same link in the option checked: drawn
        var inNarrow = Optioned(new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator", "Specialty Equipment, in linked model \"Core.rvt\"",
                                                 DesignOption: "w1") { Linked = "Core.rvt" });
        Assert.Equal("Yes", Items(inNarrow).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Value);
        Assert.Single(ChecklistFromModel.FeaturesDrawn(inNarrow)!["elevator"]!.AsArray());
        // a demolished link: not drawn either
        var gone = Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings, in linked model \"Core.rvt\"",
                                          PhaseDemolished: "p1") { Linked = "Core.rvt" });
        Assert.Null(Items(gone).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Value);
        Assert.Empty(ChecklistFromModel.FeaturesDrawn(gone)!["shaft"]!.AsArray());
        // a gap from a link outside the design checked leaves the lines as they were; one inside it, unsure
        var gapOut = Optioned() with { DrawnGaps = [new(null, "linked model \"Core.rvt\" isn't loaded, so what it draws isn't read", DesignOption: "w2"),
                                                    new(ChecklistFromModel.Shaft, "1 floor's outline couldn't be read in linked model \"Old.rvt\"", PhaseDemolished: "p2")] };
        Assert.All(Items(gapOut).Where(i => i.Hint is not null), i => Assert.False(i.Hint!.Unsure));
        Assert.Contains((Marks.ElevatorsOrLifts, "No"), BuildingChecklist.NoneOfTheOthersChoices(Items(gapOut, draft), draft));
        var gapIn = Optioned() with { DrawnGaps = [new(null, "linked model \"Core.rvt\" isn't loaded, so what it draws isn't read", DesignOption: "w1")] };
        Assert.True(Items(gapIn).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Unsure);
        // the Revit reader carries the top link instance's option and phase onto what it reads through it (Revit isn't on CI)
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("var demolished = link is null ? Id(li.DemolishedPhaseId) : linkDemolished;", reader, StringComparison.Ordinal);
        Assert.Contains("var option = link is null ? Id(li.DesignOption?.Id) : linkOption;", reader, StringComparison.Ordinal);
        Assert.Contains("link is null ? Id(e.DemolishedPhaseId) : linkDemolished, link is null ? Id(e.DesignOption?.Id) : linkOption)", reader, StringComparison.Ordinal);
        Assert.Contains("DrawnGap Gap(string? kind, string words) => new(kind, words, linkDemolished, linkOption);", reader, StringComparison.Ordinal);
        Assert.Contains("gaps.Add(new(null, $\"{where} isn't loaded, so what it draws isn't read\", demolished, option));", reader, StringComparison.Ordinal);
        Assert.Contains("gaps.Add(new(null, $\"{where} couldn't be read\", demolished, option));", reader, StringComparison.Ordinal);
    }

    /// <summary>A2's eval fixes (F2): the "none found" words name only where the reader looks: elevators, lifts and
    /// dumbwaiters are read by name in Specialty Equipment, Generic Models and Mechanical Equipment (and Vertical
    /// Circulation), never "any family" (a "Lift and Slide" door isn't a lift).</summary>
    [Fact]
    public void The_none_found_words_name_the_categories_looked_in()
    {
        var items = Items(Model());
        var lift = items.Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Words;
        var shaft = items.Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Words;
        Assert.Equal(ChecklistFromModel.NoneWords + ": nothing in Vertical Circulation but a stair, ramp or dumbwaiter, and nothing in Specialty Equipment, Generic Models or Mechanical Equipment"
                     + " named an elevator, lift, escalator or moving walk, in this model or its loaded links", lift);
        Assert.Equal(ChecklistFromModel.NoneWords + ": no Shaft Opening, floor opening or hole in a floor's outline, and nothing in Vertical Circulation,"
                     + " Specialty Equipment, Generic Models or Mechanical Equipment named a dumbwaiter, in this model or its loaded links", shaft);
        // review round 2 (R2-1): Vertical Circulation's stairs and ramps aren't read as elevators (nor a dumbwaiter: a
        // shaft), so the words never say "no Vertical Circulation" of a model that draws a spiral stair there
        Assert.False(ChecklistFromModel.IsElevatorInstance(ChecklistFromModel.VerticalCirculation, "Spiral Stair", null));
        Assert.False(ChecklistFromModel.IsElevatorInstance(ChecklistFromModel.VerticalCirculation, "Ramp", null));
        Assert.DoesNotContain("no Vertical Circulation", lift, StringComparison.Ordinal);
        // the words' categories are the reader's, and only those
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Matches(@"foreach \(var c in new\[\] \{ BuiltInCategory\.OST_VerticalCirculation, BuiltInCategory\.OST_SpecialityEquipment,\s*"
                       + @"BuiltInCategory\.OST_GenericModel, BuiltInCategory\.OST_MechanicalEquipment \}\)", reader);
        Assert.Equal("Specialty Equipment, Generic Models or Mechanical Equipment", ChecklistFromModel.NamedIn);
        Assert.DoesNotContain("OfClass(typeof(FamilyInstance))", reader, StringComparison.Ordinal);
    }

    /// <summary>A2's eval fixes (F3): an opening whose outline or box can't be read can't be told from a stair's
    /// enclosure, so it is a gap ("1 opening's outline couldn't be read"), never a sure shaft: the line is unsure,
    /// nothing is suggested or sent, and "None of the others" doesn't cover it.</summary>
    [Fact]
    public void An_opening_whose_outline_cant_be_read_is_not_a_sure_shaft()
    {
        var m = Model() with { DrawnGaps = [new(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read")] };
        var draft = new SetupDraft();
        var hint = Items(m, draft).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.True(hint.Unsure);
        Assert.Null(hint.Value);
        Assert.Contains("1 opening's outline couldn't be read", hint.Words, StringComparison.Ordinal);
        Assert.Empty(ChecklistFromModel.Suggested(Items(m, draft), draft));
        Assert.Empty(ChecklistFromModel.FeaturesDrawn(m)!["shaft"]!.AsArray());
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(Items(m, draft), draft), x => x.Mark == Marks.ShaftsOrFloorOpenings);
        // the Revit reader: no outline or box, a gap and no feature (Revit isn't on CI)
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs")).Replace("\r\n", "\n");
        Assert.Matches(@"if \(outline is null \|\| box is null\)\s*\{\s*openingsUnread\.Add\(InDesign\(e\)\);\s*continue;\s*\}\s*drawn\.Add\(Feature\(ChecklistFromModel\.Shaft, e, e\.Name, StairIn\(stairs, outline, box\.Min\.Z, box\.Max\.Z\)\)\);", reader);
        Assert.Contains("Unread(openingsUnread, \"opening's outline\", \"openings' outlines\");", reader, StringComparison.Ordinal);
    }

    /// <summary>Review round 2 (R2-2): an element of this model whose outline can't be read (an opening, a floor) is
    /// recorded with its own phase demolished and design option, so one demolished, or in a secondary option, leaves
    /// the Shafts line as it was; one in the design checked still makes it unsure.</summary>
    [Fact]
    public void An_unread_outline_outside_the_design_checked_leaves_the_line_sure()
    {
        var gone = Model() with { DrawnGaps = [new(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read", PhaseDemolished: "p2"),
                                               new(ChecklistFromModel.Shaft, "1 floor's outline couldn't be read", PhaseDemolished: "p1")] };
        var hint = Items(gone).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.False(hint.Unsure);
        Assert.StartsWith(ChecklistFromModel.NoneWords, hint.Words);
        var optioned = Model() with
        {
            OptionSets = [new("wing", "Wing", [new("w1", "Narrow", true), new("w2", "Wide", false)])],
            DrawnGaps = [new(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read", DesignOption: "w2")],
        };
        Assert.False(Items(optioned).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Unsure);
        var kept = optioned with { DrawnGaps = [new(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read", DesignOption: "w1")] };
        Assert.True(Items(kept).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Unsure);
        // the Revit reader: each unread element's own phase and option in this model, its link instance's in a link
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("link is null ? (Id(e.DemolishedPhaseId), Id(e.DesignOption?.Id)) : (linkDemolished, linkOption);", reader, StringComparison.Ordinal);
        Assert.Contains("foreach (var (demolished, option) in unreadIn)", reader, StringComparison.Ordinal);
        Assert.Contains("demolished, option) { Counted = (one, many) });", reader, StringComparison.Ordinal);
    }

    /// <summary>Review round 3 (R3-1): each element that couldn't be read is its own gap with its own phase and option;
    /// those in the design checked are counted together after the filter ("2 openings' outlines couldn't be read": the
    /// main model's and the primary option's), one demolished never counted.</summary>
    [Fact]
    public void Unread_outlines_in_the_design_checked_are_counted_together()
    {
        DrawnGap Opening(string? demolished = null, string? option = null) =>
            new(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read", demolished, option) { Counted = ("opening's outline", "openings' outlines") };
        var m = Model() with
        {
            OptionSets = [new("wing", "Wing", [new("w1", "Narrow", true), new("w2", "Wide", false)])],
            DrawnGaps = [Opening(), Opening(option: "w1"), Opening(demolished: "p2"), Opening(option: "w2"),
                         new(ChecklistFromModel.Shaft, "1 floor's outline couldn't be read") { Counted = ("floor's outline", "floors' outlines") }],
        };
        var hint = Items(m).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.True(hint.Unsure);
        Assert.Equal("none found in what Gordium could read, but 2 openings' outlines couldn't be read; 1 floor's outline couldn't be read: answer it", hint.Words);
        // a linked model's: its words kept after the count
        var linked = Model() with
        {
            DrawnGaps = [.. Enumerable.Repeat(new DrawnGap(ChecklistFromModel.Shaft, "1 opening's outline couldn't be read in linked model \"Core.rvt\"")
                                              { Counted = ("opening's outline", "openings' outlines") }, 3)],
        };
        Assert.Contains("3 openings' outlines couldn't be read in linked model \"Core.rvt\"", Items(linked).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Words, StringComparison.Ordinal);
        Assert.Contains("unread.Add(InDesign(floor));", reader, StringComparison.Ordinal);
        Assert.Contains("Unread(unread, \"floor's outline\", \"floors' outlines\");", reader, StringComparison.Ordinal);
    }

    /// <summary>Live run on Snowdon Towers (2026-12-16): "Elevator Door-Center" families were counted and named as
    /// elevators ("16 elevators or lifts drawn"). An elevator's door, frame, sill, button… is a part of one: never
    /// counted or named as an elevator, but it still shows the building has one (only parts drawn: still Yes, and sent).</summary>
    [Theory]
    [InlineData("Elevator Door-Center", null, true)]
    [InlineData("Elevator Door - Single", "36\" x 84\"", true)]
    [InlineData("Hoistway Door", null, true)]
    [InlineData("ElevatorDoor", null, true)]
    [InlineData("Elevator_Frame", null, true)]
    [InlineData("Elevator Call Button", null, true)]
    [InlineData("Elevator Cab Interior", null, true)]
    [InlineData("Elevator Sill", null, true)]
    [InlineData(null, "Elevator Door", true)]
    [InlineData("Elevator-Hydraulic", "3500 lbs", false)]
    [InlineData("Elevator - Hydraulic", "Door Opening 42\"", false)]       // the family decides: a whole elevator
    [InlineData("Wheelchair Lift", null, false)]
    [InlineData("Escalator", null, false)]
    [InlineData("Outdoor Lift", null, false)]
    // review round 2 (R2-3): a part word further on in a whole lift's name isn't one
    [InlineData("Stair Lift - Straight Rail", null, false)]
    [InlineData("Platform Lift - Glass Panel", null, false)]
    [InlineData("Platform Lift - 2 Doors", null, false)]
    [InlineData("Elevator Guide Rail", null, true)]
    // review round 3 (R3-2): by its words: a kind of lift makes it whole whatever part word follows; a part word first
    // ("Door - Elevator") is a part
    [InlineData("Stair Lift - Rail", null, false)]
    [InlineData("Stairlift Rail", null, false)]
    [InlineData("Platform Lift - Door", null, false)]
    [InlineData("Hall Lantern - Elevator", null, true)]
    [InlineData("Door - Elevator", null, true)]
    [InlineData("Call Button - Elevator", null, true)]
    [InlineData("Elevator-Hydraulic : 3500 lbs", null, false)]
    [InlineData("Elevator Door-Center : 48\" x 84\"", null, true)]
    public void An_elevators_door_or_part_is_not_an_elevator(string? family, string? type, bool part) =>
        Assert.Equal(part, ChecklistFromModel.IsElevatorPart(family, type));

    [Fact]
    public void An_elevators_doors_are_not_counted_as_elevators()
    {
        var doors = Enumerable.Range(1, 15).Select(i => new DrawnFeature(ChecklistFromModel.Elevator, $"d{i}", "Elevator Door-Center : 48\" x 84\"",
                                                                         "Specialty Equipment") { Part = true });
        var m = Model([new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator-Hydraulic : 3500 lbs", "Vertical Circulation"), .. doors]);
        var lift = Items(m).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Equal("Yes", lift.Value);
        Assert.Equal("1 elevator or lift drawn: Elevator-Hydraulic : 3500 lbs (Vertical Circulation); and 15 elevator doors or parts", lift.Words);
        Assert.Equal(["Elevator-Hydraulic : 3500 lbs (Vertical Circulation)"],
                     ChecklistFromModel.FeaturesDrawn(m)!["elevator"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("the model shows 1 elevator or lift", ChecklistFromModel.Shown(m)[Marks.ElevatorsOrLifts.Guid]);
        // only doors drawn: they still show one (Yes, sent), said as doors or parts
        var onlyDoors = Model([.. doors.Take(2)]);
        var hint = Items(onlyDoors).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Equal("Yes", hint.Value);
        Assert.Equal("2 elevator doors or parts drawn: Elevator Door-Center : 48\" x 84\" (Specialty Equipment)", hint.Words);
        Assert.Single(ChecklistFromModel.FeaturesDrawn(onlyDoors)!["elevator"]!.AsArray());
        Assert.Equal("the model shows 2 elevator doors or parts", ChecklistFromModel.Shown(onlyDoors)[Marks.ElevatorsOrLifts.Guid]);
        // the Revit reader marks each elevator read by its name (Revit isn't on CI)
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("drawn.Add(Feature(ChecklistFromModel.Elevator, fi, named) with { Part = ChecklistFromModel.IsElevatorPart(family, type) });", reader, StringComparison.Ordinal);
    }

    /// <summary>Live run on Snowdon Towers (2026-12-16): Elevators stated No over 16 drawn elevators left the rules in
    /// needs review (the checker doesn't use a No features_drawn overrules), but What changed said nothing of it. It now
    /// says "stated, but not used: the model shows N elevators or lifts"; a Yes stated says nothing more.</summary>
    [Fact]
    public void A_no_the_model_overrules_is_said_not_used_in_what_changed()
    {
        var elevators = Enumerable.Range(1, 16).Select(i => new DrawnFeature(ChecklistFromModel.Elevator, $"e{i}", "Elevator-Hydraulic : 3500 lbs", "Vertical Circulation")).ToArray();
        RevitModel Stated(int? yes) => Model(elevators) with
        {
            ProjectMarks = TestPlaces.Placed(yes is { } v ? new Dictionary<Guid, MarkValue> { [Marks.ElevatorsOrLifts.Guid] = new(true, v) } : null),
        };
        var before = SetupScreen.Build(Stated(null), [], null).Fields;
        var no = Stated(0);
        var shown = ChecklistFromModel.Shown(no);
        Assert.Equal("the model shows 16 elevators or lifts", shown[Marks.ElevatorsOrLifts.Guid]);
        var said = PaneWords.FactsChanged(before, SetupScreen.Build(no, [], null).Fields, HasNone.NotUsed(null, null, shown));
        Assert.Equal("No", SetupScreen.Build(no, [], null).Fields.Single(f => f.Mark == Marks.ElevatorsOrLifts).CurrentChoice!.Value);
        Assert.Contains(", stated, but not used: the model shows 16 elevators or lifts", said, StringComparison.Ordinal);
        var yes = Stated(1);
        var saidYes = PaneWords.FactsChanged(before, SetupScreen.Build(yes, [], null).Fields, HasNone.NotUsed(null, null, ChecklistFromModel.Shown(yes)));
        Assert.DoesNotContain("not used", saidYes, StringComparison.Ordinal);
        // the none value of each line: No on Elevators and Shafts, Yes on a has-none tick
        Assert.Equal("No", ChecklistFromModel.NoneValue(Marks.ElevatorsOrLifts));
        Assert.Equal("No", ChecklistFromModel.NoneValue(Marks.ShaftsOrFloorOpenings));
        Assert.Equal("Yes", ChecklistFromModel.NoneValue(Marks.NoRamps));
        Assert.Equal("Yes", ChecklistFromModel.NoneValue(Marks.NoBasements));
        // the check passes what the read shows to What changed (Revit isn't on CI)
        var check = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "CheckProject.cs"));
        Assert.Contains("HasNone.NotUsed(run.Prepared.Inside?.Ticks, model?.HasNoneNotUsed, run.Prepared.Inside?.DrawnShown)", check, StringComparison.Ordinal);
    }

    /// <summary>S1: a floor's holes are the loops of its sketch lying inside another (an island in a hole isn't one).</summary>
    [Fact]
    public void A_floors_holes_are_its_inner_loops()
    {
        IReadOnlyList<(double X, double Y)> Square(double x, double y, double size) =>
            [(x, y), (x + size, y), (x + size, y + size), (x, y + size)];
        var outer = Square(0, 0, 100);
        var hole = Square(10, 10, 20);
        var island = Square(15, 15, 5);
        var apart = Square(200, 0, 50);                                          // a second slab beside: not a hole
        var holes = ChecklistFromModel.Holes([outer, hole, island, apart]);
        Assert.Single(holes);
        Assert.Same(hole, holes[0]);
        Assert.Empty(ChecklistFromModel.Holes([outer]));
        Assert.True(ChecklistFromModel.Inside(hole, (12, 12)));
        Assert.False(ChecklistFromModel.Inside(hole, (40, 40)));
    }

    /// <summary>S2: a shaft or floor opening a stair stands in may be an interior exit stair's enclosure (not one of the
    /// Shafts line's) or an open stair's opening (one): said apart, never suggested alone, never covered as none, and
    /// never sent to the checker as a shaft drawn; beside another opening it is said too.</summary>
    [Fact]
    public void An_opening_a_stair_stands_in_is_said_apart()
    {
        var stairOnly = Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings") { AroundStair = true });
        var draft = new SetupDraft();
        var hint = Items(stairOnly, draft).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.Null(hint.Value);
        Assert.True(hint.Unsure);
        Assert.Contains("a stair stands in", hint.Words, StringComparison.Ordinal);
        Assert.Contains("exit stair", hint.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(BuildingChecklist.NoneOfTheOthersChoices(Items(stairOnly, draft), draft), x => x.Mark == Marks.ShaftsOrFloorOpenings);
        Assert.Empty(ChecklistFromModel.FeaturesDrawn(stairOnly)!["shaft"]!.AsArray());
        var both = Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings") { AroundStair = true },
                         new DrawnFeature(ChecklistFromModel.Shaft, "s2", "Chute", "Shaft Openings"));
        var bothHint = Items(both).Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!;
        Assert.Equal("Yes", bothHint.Value);
        Assert.StartsWith("1 shaft or floor opening drawn: Chute (Shaft Openings); and 1 opening a stair stands in", bothHint.Words);
        // the Revit reader marks one by a stair's box standing in its outline
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("StairIn(stairs, outline, box.Min.Z, box.Max.Z)", reader, StringComparison.Ordinal);
    }

    /// <summary>C1: the description sends what the model draws (features_drawn: docs/interior/interior_description_format.md),
    /// so the checker's guard holds: a No stated over a drawn elevator isn't taken. Only the design checked; a shaft a
    /// stair stands in left out; nothing read, nothing sent (never "none").</summary>
    [Fact]
    public void The_description_sends_what_the_model_draws()
    {
        var house = FakeHouse.Draw("1_ranch_compliant").Model();
        Assert.Null(InteriorReader.Read(house).Interior["features_drawn"]);
        var drawn = house with
        {
            Phases = ["p1", "p2"], PhaseChecked = "p2",
            Drawn = [new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                     new DrawnFeature(ChecklistFromModel.Elevator, "e2", "Old Lift", "Generic Models", PhaseDemolished: "p2"),
                     new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings") { AroundStair = true },
                     new DrawnFeature(ChecklistFromModel.Shaft, "s2", "Chute", "Shaft Openings"),
                     new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1", "Ramps")],
        };
        var sent = InteriorReader.Read(drawn).Interior["features_drawn"]!.AsObject();
        Assert.Equal(["Elevator - Hydraulic : 3500 lb (Specialty Equipment)"], sent["elevator"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(["Chute (Shaft Openings)"], sent["shaft"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(["elevator", "shaft"], sent.Select(kv => kv.Key).Order(StringComparer.Ordinal));
    }
}
