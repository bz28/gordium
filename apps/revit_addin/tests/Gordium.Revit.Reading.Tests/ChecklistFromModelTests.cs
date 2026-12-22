using System.Text.Json;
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
        Assert.Equal("drawn in elevator or lift families: Elevator - Hydraulic : 3500 lb (Specialty Equipment)", lift.Words);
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
        Assert.Contains("unread.Add(InDesign(floor));", reader, StringComparison.Ordinal);
        Assert.Contains("Unread(unread, \"floor's outline\", \"floors' outlines\");", reader, StringComparison.Ordinal);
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
    }

    /// <summary>Review round 4 (live run on Snowdon Towers, 2026-12-16: "16 elevators or lifts drawn" counted 15
    /// "Elevator Door-Center" families): which elevator-named families are a whole elevator and which its doors or
    /// parts can't be told from their names (each guess flipped in review rounds 2 to 4), so the Elevators line never
    /// claims a count: it says the families drawn, by name and category (the first 2 and "and N more"). Still Yes, and
    /// every one sent as drawn.</summary>
    [Fact]
    public void The_elevators_line_names_the_families_drawn_never_a_count()
    {
        var doors = Enumerable.Range(1, 15).Select(i => new DrawnFeature(ChecklistFromModel.Elevator, $"d{i}", "Elevator Door-Center : 48\" x 84\"",
                                                                         "Specialty Equipment"));
        var m = Model([new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator-Hydraulic : 3500 lbs", "Vertical Circulation"), .. doors]);
        var lift = Items(m).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!;
        Assert.Equal("Yes", lift.Value);
        Assert.Equal("drawn in elevator or lift families: Elevator-Hydraulic : 3500 lbs (Vertical Circulation), Elevator Door-Center : 48\" x 84\" (Specialty Equipment)",
                     lift.Words);
        Assert.DoesNotMatch(@"\d+ elevators? or lifts?", lift.Words);
        Assert.Equal(["Elevator-Hydraulic : 3500 lbs (Vertical Circulation)", "Elevator Door-Center : 48\" x 84\" (Specialty Equipment)"],
                     ChecklistFromModel.FeaturesDrawn(m)!["elevator"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("the model shows elevator or lift families drawn (Elevator-Hydraulic : 3500 lbs (Vertical Circulation), Elevator Door-Center : 48\" x 84\" (Specialty Equipment))",
                     ChecklistFromModel.Shown(m)[Marks.ElevatorsOrLifts.Guid]);
        // more than two families: the first two and how many more
        var three = Model([.. m.Drawn!, new DrawnFeature(ChecklistFromModel.Elevator, "e2", "Freight Elevator : 5000 lbs", "Specialty Equipment")]);
        Assert.EndsWith("(Specialty Equipment) and 1 more", Items(three).Single(i => i.Mark == Marks.ElevatorsOrLifts).Hint!.Words, StringComparison.Ordinal);
        // the Shafts line keeps its count: Shaft Openings and floor openings are Revit's own categories
        Assert.StartsWith("2 shafts or floor openings drawn: ", Items(Model(new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings"),
                                                                            new DrawnFeature(ChecklistFromModel.Shaft, "s2", "Shaft Opening", "Shaft Openings")))
                                                                       .Single(i => i.Mark == Marks.ShaftsOrFloorOpenings).Hint!.Words, StringComparison.Ordinal);
        // no guess from the names is left: no elevator count words, no part flag, the reader reads every elevator-named one alike
        var source = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "ChecklistFromModel.cs"));
        Assert.DoesNotContain("IsElevatorPart", source, StringComparison.Ordinal);
        Assert.DoesNotContain("d.Part", source, StringComparison.Ordinal);
        Assert.Contains("var words = kind == Elevator ? $\"{ElevatorFamilies}: {Named(sure)}\"", source, StringComparison.Ordinal);
        Assert.Contains("kind == Elevator ? $\"the model shows elevator or lift families drawn ({Named(found)})\"", source, StringComparison.Ordinal);
        var reader = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("drawn.Add(Feature(ChecklistFromModel.Elevator, fi, named));", reader, StringComparison.Ordinal);
        Assert.DoesNotContain("Part =", reader, StringComparison.Ordinal);
        // No comment or string anywhere in the add-in still says an elevator count (a count by family name can't be
        // trusted; review round 4 found comments quoting "16 elevators or lifts" as what the code says).
        foreach (var file in new[] { "Gordium.Revit.Reading", "Gordium.Revit.Addin" }
                     .SelectMany(d => Directory.GetFiles(Path.Combine(Env.Repo, "apps", "revit_addin", "src", d), "*.cs", SearchOption.AllDirectories)))
        {
            // Comment lines joined, so a count split over two lines is still seen; only the Snowdon history note may quote it.
            var text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), @"\s*\r?\n\s*///\s*", " ");
            foreach (System.Text.RegularExpressions.Match hit in System.Text.RegularExpressions.Regex.Matches(text, @"\d+ elevators? or lifts?"))
                Assert.True(text[Math.Max(0, hit.Index - 120)..hit.Index].Contains("Snowdon", StringComparison.Ordinal),
                            $"{Path.GetFileName(file)}: ...{text[Math.Max(0, hit.Index - 60)..Math.Min(text.Length, hit.Index + 40)]}...");
        }
    }

    /// <summary>Live run on Snowdon Towers (2026-12-16): Elevators stated No over 16 drawn elevators left the rules in
    /// needs review (the checker doesn't use a No features_drawn overrules), but What changed said nothing of it. It now
    /// says "stated, but not used: the model shows elevator or lift families drawn (…)" (never a count: round 4); a Yes
    /// stated says nothing more.</summary>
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
        Assert.Equal("the model shows elevator or lift families drawn (Elevator-Hydraulic : 3500 lbs (Vertical Circulation))", shown[Marks.ElevatorsOrLifts.Guid]);
        var said = PaneWords.FactsChanged(before, SetupScreen.Build(no, [], null).Fields, HasNone.NotUsed(null, null, shown));
        Assert.Equal("No", SetupScreen.Build(no, [], null).Fields.Single(f => f.Mark == Marks.ElevatorsOrLifts).CurrentChoice!.Value);
        Assert.Contains(", stated, but not used: the model shows elevator or lift families drawn (Elevator-Hydraulic : 3500 lbs (Vertical Circulation))", said, StringComparison.Ordinal);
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

    // GOD-97: what the last check read the model to show none of, offered as a reading the architect confirms

    private static readonly IReadOnlyDictionary<Guid, string> ReadNone = new Dictionary<Guid, string>
    {
        [Marks.NoBasements.Guid] = "the lowest floor of rooms is above the ground read outside 35 openings",
        [Marks.NoShipLadders.Guid] = "each of the 8 flights drawn is a stairway",
    };

    private static IReadOnlyList<ChecklistItem> Read(RevitModel m, SetupDraft? draft = null,
                                                     IReadOnlyDictionary<Guid, string>? readings = null) =>
        BuildingChecklist.Items(SetupScreen.Build(m, [], null, draft, noneReadings: readings ?? ReadNone));

    [Fact]
    public void A_reading_of_none_is_offered_and_taken_only_by_the_click()
    {
        var draft = new SetupDraft();
        var items = Read(Model(), draft);
        var basements = items.Single(i => i.Mark == Marks.NoBasements);
        Assert.True(basements.Hint!.ReadNone);
        Assert.False(basements.Hint.Drawn);                                    // never "the model shows one"
        Assert.Equal("Yes", basements.Hint.Value);                             // the tick's "has none"
        Assert.Equal($"{ChecklistFromModel.ReadNoneWords}: No · the lowest floor of rooms is above the ground read outside 35 openings",
                     ChecklistFromModel.HintWords(basements, draft));
        // the click takes it: the readings, and only those, as suggestions
        var use = ChecklistFromModel.Suggested(items, draft);
        Assert.Contains((Marks.NoBasements, "Yes"), use);
        Assert.Contains((Marks.NoShipLadders, "Yes"), use);
        Assert.DoesNotContain(use, x => x.Mark == Marks.NoAlternatingTreadDevices);   // no reading: nothing offered
        // review round 2: a "none" is never stated over a line folded away unseen (the fold closed: the first few only)
        var shown = BuildingChecklist.OnScreen(items, foldOpen: false);
        var folded = items.Where(i => i.Hint is { ReadNone: true } && !shown.Contains(i)).ToList();
        var seenOnly = ChecklistFromModel.Suggested(items, draft, shown);
        Assert.All(folded, i => Assert.DoesNotContain(seenOnly, x => x.Mark == i.Mark));
        Assert.Equal(use.Count - folded.Count, seenOnly.Count);
        Assert.Equal(use, ChecklistFromModel.Suggested(items, draft, BuildingChecklist.OnScreen(items, foldOpen: true)));
        // never taken without it: nothing chosen, nothing the check uses from the model
        Assert.All(items, i => Assert.True(i.Blank(draft)));
        Assert.All(items, i => Assert.False(i.ModelUsed));
        // answered by the architect: no longer offered, nor said beside their answer (review round 1)
        draft.Choose(Marks.NoBasements, "No");
        var answered = Read(Model(), draft);
        Assert.DoesNotContain(ChecklistFromModel.Suggested(answered, draft), x => x.Mark == Marks.NoBasements);
        Assert.Null(ChecklistFromModel.HintWords(answered.Single(i => i.Mark == Marks.NoBasements), draft));
        // a line with its own hint under the reading says that hint again once answered
        var ramps = new Dictionary<Guid, string>(ReadNone) { [Marks.NoRamps.Guid] = "each room's floor is flat" };
        draft.Choose(Marks.NoRamps, "No");
        var ramp = Read(Model(), draft, ramps).Single(i => i.Mark == Marks.NoRamps);
        Assert.True(ramp.Hint!.ReadNone);
        Assert.StartsWith(ChecklistFromModel.NoneWords, ChecklistFromModel.HintWords(ramp, draft));
        // no check held: no reading
        Assert.Null(Items(Model()).Single(i => i.Mark == Marks.NoBasements).Hint);
    }

    [Fact]
    public void A_reading_never_overrules_what_the_model_draws_or_cant_be_sure_of()
    {
        var drawn = new ChecklistHint(Marks.NoRamps, "No", "1 Ramp element drawn: Ramp 1 (Ramps)");
        var readings = new Dictionary<Guid, string> { [Marks.NoRamps.Guid] = "none" };
        Assert.Same(drawn, ChecklistFromModel.WithReading(Marks.NoRamps, drawn, readings, "Yes"));
        var unsure = new ChecklistHint(Marks.NoRamps, null, "none found in what Gordium could read, but …") { Unsure = true };
        Assert.Same(unsure, ChecklistFromModel.WithReading(Marks.NoRamps, unsure, readings, "Yes"));
        // a sure "none found" gains the reading, its words kept after the reading's
        var none = new ChecklistHint(Marks.NoRamps, null, "none found: no Ramp in this model");
        var got = ChecklistFromModel.WithReading(Marks.NoRamps, none, readings, "Yes")!;
        Assert.True(got.ReadNone);
        Assert.Equal("none; none found: no Ramp in this model", got.Words);
        Assert.Same(none, ChecklistFromModel.WithReading(Marks.NoRamps, none, new Dictionary<Guid, string>(), "Yes"));
        // the model's features not read: the Ramps line gets no reading (the checker's sees floors, not Ramp elements);
        // a line this read doesn't cover (Basements) gets one without a hint
        Assert.Null(ChecklistFromModel.WithReading(Marks.NoRamps, null, readings, "Yes"));
        var basements = new Dictionary<Guid, string> { [Marks.NoBasements.Guid] = "above the ground" };
        Assert.True(ChecklistFromModel.WithReading(Marks.NoBasements, null, basements, "Yes")!.ReadNone);
    }

    [Fact]
    public void The_device_ticks_are_checklist_lines_and_none_of_the_others_still_covers_a_reading()
    {
        Assert.True(BuildingChecklist.Covers(Marks.NoAlternatingTreadDevices));
        Assert.True(BuildingChecklist.Covers(Marks.NoShipLadders));
        var draft = new SetupDraft();
        var items = Read(Model(), draft);
        Assert.Equal("Ship's ladders", items.Single(i => i.Mark == Marks.NoShipLadders).Title);
        // a reading is neither drawn nor unsure: "None of the others" states it none, as the architect's statement
        Assert.Contains((Marks.NoShipLadders, "Yes"), BuildingChecklist.NoneOfTheOthersChoices(items, draft));
    }

    /// <summary>Review of #572: a reading is kept until the next check, but the three read from the stairs rest on
    /// Gordium: These are all the stairs (the add-in sends every stair only while it is Yes). Set to No after the check
    /// (in the form, or in Revit), the card dropped none of them, and one click stated 1011.14's, 1011.15's and the ramp
    /// rules' "none". Each reading is now held with the answers its kind rests on and offered only while they stand.</summary>
    [Fact]
    public void A_reading_is_dropped_once_an_answer_it_rested_on_changes()
    {
        var yes = new MarkValue(true, Integer: 1);
        var placed = Model();
        var all = placed with { ProjectMarks = new Dictionary<Guid, MarkValue>(placed.ProjectMarks) { [Marks.AllStairs.Guid] = yes } };
        var read = new Dictionary<Guid, string>
        {
            [Marks.NoBasements.Guid] = "above the ground",
            [Marks.NoShipLadders.Guid] = "each flight is a stairway",
            [Marks.NoAlternatingTreadDevices.Guid] = "each flight is a stairway",
            [Marks.NoRamps.Guid] = "each room's floor is flat",
        };
        var held = NoneReadings.Hold(read, all, "read");
        // as at the check: every reading offered
        Assert.Equal(read.Keys.Order(), NoneReadings.Current(held, all, new SetupDraft(), "read").Keys.Order());
        // These are all the stairs set to No in the form (not yet saved): the three read from the stairs are dropped,
        // so the card offers them nowhere and the click can't state them; the basement's (the drawing's) stays
        var draft = new SetupDraft();
        draft.Choose(Marks.AllStairs, "No");
        var now = NoneReadings.Current(held, all, draft, "read");
        Assert.Equal([Marks.NoBasements.Guid], now.Keys);
        var items = Read(all, draft, now);
        foreach (var m in new[] { Marks.NoShipLadders, Marks.NoAlternatingTreadDevices, Marks.NoRamps })
        {
            Assert.DoesNotContain(ChecklistFromModel.Suggested(items, draft), x => x.Mark == m);
            Assert.False(items.Single(i => i.Mark == m).Hint is { ReadNone: true });
        }
        // the same set in Revit and the form reopened (no draft), or cleared, or Gordium: No stairs stated: dropped too
        // (review round 3: No stairs drops the basement's as well)
        var no = all with { ProjectMarks = new Dictionary<Guid, MarkValue>(all.ProjectMarks) { [Marks.AllStairs.Guid] = new(true, Integer: 0) } };
        Assert.Equal([Marks.NoBasements.Guid], NoneReadings.Current(held, no, null, "read").Keys);
        Assert.Equal([Marks.NoBasements.Guid], NoneReadings.Current(held, placed, null, "read").Keys);
        var noStairs = new SetupDraft();
        noStairs.Choose(Marks.NoStairs, "Yes");
        Assert.Empty(NoneReadings.Current(held, all, noStairs, "read"));     // the basement's too: it reads stair feet
        // chosen back as it was: offered again (the answers are compared, not "touched")
        var back = new SetupDraft();
        back.Choose(Marks.AllStairs, "Yes");
        Assert.Equal(4, NoneReadings.Current(held, all, back, "read").Count);
        // its own line answered since, either way (the click: Yes, none; by hand: No, has one): kept only to hold the
        // line's place first on the card, offered nowhere (the line isn't blank)
        var clicked = new SetupDraft();
        clicked.Choose(Marks.NoShipLadders, "Yes");
        Assert.Contains(Marks.NoShipLadders.Guid, NoneReadings.Current(held, all, clicked, "read").Keys);
        var clickedItems = Read(all, clicked, NoneReadings.Current(held, all, clicked, "read"));
        Assert.DoesNotContain(ChecklistFromModel.Suggested(clickedItems, clicked), x => x.Mark == Marks.NoShipLadders);
        Assert.False(ChecklistFromModel.HintWords(clickedItems.Single(i => i.Mark == Marks.NoShipLadders), clicked)?
                         .StartsWith(ChecklistFromModel.ReadNoneWords, StringComparison.Ordinal) ?? false);
        // a line already answered in the model at the check (No saved: the add-in sends only a Yes, so the worker read
        // it): its reading isn't held, so it neither shows nor lifts the line first
        var savedNo = all with { ProjectMarks = new Dictionary<Guid, MarkValue>(all.ProjectMarks) { [Marks.NoShipLadders.Guid] = new(true, Integer: 0) } };
        Assert.DoesNotContain(Marks.NoShipLadders.Guid, NoneReadings.Current(NoneReadings.Hold(read, savedNo, "read"), savedNo, null, "read").Keys);
        Assert.Equal(3, NoneReadings.Current(NoneReadings.Hold(read, savedNo, "read"), savedNo, null, "read").Count);
        var hasOne = new SetupDraft();
        hasOne.Choose(Marks.NoShipLadders, "No");
        Assert.Contains(Marks.NoShipLadders.Guid, NoneReadings.Current(held, all, hasOne, "read").Keys);
        var hasOneItems = Read(all, hasOne, NoneReadings.Current(held, all, hasOne, "read"));
        Assert.DoesNotContain(ChecklistFromModel.Suggested(hasOneItems, hasOne), x => x.Mark == Marks.NoShipLadders);
        Assert.Null(ChecklistFromModel.HintWords(hasOneItems.Single(i => i.Mark == Marks.NoShipLadders), hasOne));
        Assert.Equal(Marks.NoShipLadders, hasOneItems.First(i => i.Mark == Marks.NoShipLadders || i.Mark == Marks.NoBasements).Mark);
        // nothing held: nothing offered; no kind rests on its own tick, every stair-read one on These are all the stairs
        Assert.Empty(NoneReadings.Current(null, all, null, "read"));
        Assert.All(NoneReadings.Kinds, k => Assert.DoesNotContain(k.Mark, k.RestsOn));   // never its own: it holds its place
        Assert.All(NoneReadings.Kinds.Where(k => k.Kind != "basement"), k => Assert.Contains(Marks.AllStairs, k.RestsOn));
        // the basement's reading compares floors with the ground read, read only from a Toposolid taken as finished
        // ground: that answer set to No (or cleared) since drops it, and only it (review round of GOD-162)
        var topo = new SetupDraft();
        topo.Choose(Marks.ToposolidFinished, "No");
        Assert.DoesNotContain(Marks.NoBasements.Guid, NoneReadings.Current(held, all, topo, "read").Keys);
        Assert.Equal(3, NoneReadings.Current(held, all, topo, "read").Count);
        var finished = all with { ProjectMarks = new Dictionary<Guid, MarkValue>(all.ProjectMarks) { [Marks.ToposolidFinished.Guid] = yes } };
        var heldFinished = NoneReadings.Hold(read, finished, "read");
        Assert.Contains(Marks.NoBasements.Guid, NoneReadings.Current(heldFinished, finished, null, "read").Keys);
        Assert.DoesNotContain(Marks.NoBasements.Guid, NoneReadings.Current(heldFinished, all, null, "read").Keys);
    }

    /// <summary>Review round of GOD-162: a reading also rests on what it read from the drawing (an element's Gordium: Not
    /// a stair, a level's No rooms on this level, the phases), which no Setup answer records. Any change to the model
    /// other than the check's own drops every reading (the form's own Save too: it checks again, which reads them again);
    /// an undo or redo drops them whatever it undid.</summary>
    [Fact]
    public void Every_reading_is_dropped_once_the_model_changes_after_its_check()
    {
        var held = NoneReadings.Hold(new Dictionary<Guid, string> { [Marks.NoShipLadders.Guid] = "each flight is a stairway" }, Model(), "read");
        Assert.Same(held, NoneReadings.AfterChange(held, [ResultRows.MarksTransaction], committed: true));
        Assert.Same(held, NoneReadings.AfterChange(held, [ResultRows.AreasTransaction, ResultRows.SwingsTransaction], committed: true));
        Assert.Null(NoneReadings.AfterChange(held, ["Modify element attributes"], committed: true));     // Not a stair un-ticked
        Assert.Null(NoneReadings.AfterChange(held, [ResultRows.MarksTransaction, "Phase"], committed: true));
        Assert.Null(NoneReadings.AfterChange(held, [SetupWrites.FactsTransaction], committed: true));
        Assert.Null(NoneReadings.AfterChange(held, [ResultRows.MarksTransaction], committed: false));    // an undo
        Assert.Null(NoneReadings.AfterChange(held, [], committed: false));
        Assert.Null(NoneReadings.AfterChange(null, [ResultRows.MarksTransaction], committed: true));
    }

    /// <summary>Review round of GOD-162: a design option switched, a link loaded or a workset opened raises no change
    /// event, yet changes what is read (the option being edited is what's read). The readings are held with the state
    /// the check read the model in (the add-in's ReadingsContext), offered only while it is the same, and never where it
    /// isn't known (a workshared project, one with links).</summary>
    [Fact]
    public void A_reading_is_offered_only_in_the_state_the_model_was_read_in()
    {
        var read = new Dictionary<Guid, string> { [Marks.NoShipLadders.Guid] = "each flight is a stairway" };
        var model = Model();
        var held = NoneReadings.Hold(read, model, "option 1|phases 1,2");
        Assert.Single(NoneReadings.Current(held, model, null, "option 1|phases 1,2"));
        Assert.Empty(NoneReadings.Current(held, model, null, "option 2|phases 1,2"));       // another design option
        Assert.Empty(NoneReadings.Current(held, model, null, null));                        // not known now
        Assert.Empty(NoneReadings.Current(NoneReadings.Hold(read, model, null), model, null, null));   // never known
    }

    /// <summary>Review round of GOD-162: the button keeps the answers it was drawn with; a model change drops the
    /// readings at once but the form is redrawn later (Revit idle), so a click in between stated a dropped reading. The
    /// click now states only what the form offers as it is then.</summary>
    [Fact]
    public void The_click_states_only_what_the_form_still_offers()
    {
        var model = Model();
        var reading = new Dictionary<Guid, string> { [Marks.NoShipLadders.Guid] = "each flight is a stairway" };
        var drawnWith = ChecklistFromModel.Suggested(Read(model, null, reading), null);
        Assert.Contains(drawnWith, x => x.Mark == Marks.NoShipLadders);
        // as drawn: stated
        Assert.Contains(ChecklistFromModel.StillOffered(drawnWith, Read(model, null, reading), null, foldOpen: true),
                        x => x.Mark == Marks.NoShipLadders);
        // the reading dropped since (the model changed): not stated, whatever the button was drawn with
        Assert.DoesNotContain(ChecklistFromModel.StillOffered(drawnWith, Read(model, null, new Dictionary<Guid, string>()), null, foldOpen: true),
                              x => x.Mark == Marks.NoShipLadders);
    }

    [Fact]
    public void The_readings_are_read_from_the_answer_and_the_kinds_are_the_workers()
    {
        using var answer = JsonDocument.Parse("""
            {"none_readings": {"basement": "below", "ships_ladder": "", "alternating_tread_device": 3, "attic": "x"}}
            """);
        var read = NoneReadings.Read(answer.RootElement);
        Assert.Equal("below", read[Marks.NoBasements.Guid]);
        Assert.Single(read);                                                   // empty, not text or not known: left out
        using var none = JsonDocument.Parse("{}");
        Assert.Empty(NoneReadings.Read(none.RootElement));
        var json = Env.RunCode("import json; from model_measurement.interior import none_readings as r; print(json.dumps(list(r.KINDS)))");
        using var kinds = JsonDocument.Parse(json);
        Assert.Equal(kinds.RootElement.EnumerateArray().Select(e => e.GetString()), NoneReadings.Kinds.Select(k => k.Kind));
        Assert.All(NoneReadings.Kinds, k => Assert.Contains(HasNone.Claims, c => c.Kind == k.Kind && c.Mark == k.Mark));
    }
}
