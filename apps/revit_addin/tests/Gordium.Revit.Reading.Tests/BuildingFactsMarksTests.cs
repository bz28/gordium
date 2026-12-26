using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The building facts the Building Code's rules already read but no Revit mark stated until now
/// (docs/decisions/2026-11-28_revit_marks_building_facts.md, PR A): Chapter 4 part f's stage, platform or technical
/// production area (202, 410.5), aircraft-related occupancy (Section 412) and service corridor (202, 415.11.3), and
/// section group 9h's assembly spaces (1030.1). Each a Yes/No on Project Information, sent in the building block only
/// when set (blank is not stated, never No: No sets flags aside and lifts bands, so it is never assumed); the Setup form
/// lists each; a card for each opens Project Information on its mark.</summary>
public sealed class BuildingFactsMarksTests
{
    private static readonly (MarkDefinition Mark, string Key)[] Each =
    [
        (Marks.StagesOrPlatforms, "stages_or_platforms"), (Marks.AircraftRelatedOccupancy, "aircraft_related_occupancy"),
        (Marks.ServiceCorridors, "service_corridors"), (Marks.AssemblySpaces, "assembly_spaces"),
        // PR B: Chapter 9's manual fire alarm system (907.2, 907.5)
        (Marks.ManualFireAlarmSystem, "manual_fire_alarm_system"),
        // Chapters 5 and 6's B3: an exception Chapters 4 and 5 give beyond the height, story and area tables
        (Marks.SpecialHeightAreaProvisions, "special_height_area_provisions"),
        // Chapters 5 and 6's B3 part 2: areas with no walls under a roof or floor (202 AREA, BUILDING)
        (Marks.UnwalledCoveredAreas, "unwalled_covered_areas"),
    ];

    public static TheoryData<string> Keys => [.. Each.Select(e => e.Key)];

    private static RevitModel Model(Dictionary<Guid, MarkValue> marks) => new() { Document = "b.rvt", ProjectMarks = marks };

    [Theory]
    [MemberData(nameof(Keys))]
    public void Each_is_a_yes_no_sent_only_when_set_listed_and_answering_its_card(string key)
    {
        var (m, _) = Each.Single(e => e.Key == key);
        Assert.Contains(m, Marks.All);
        Assert.Equal((MarkValueKind.YesNo, MarkBinding.Instance, "building." + key), (m.Kind, m.Binding, m.Feeds));
        Assert.Equal([Marks.ProjectInformation], m.Categories);
        Assert.Equal("{\"" + key + "\":true}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 1) })).Building!.ToJsonString());
        Assert.Equal("{\"" + key + "\":false}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 0) })).Building!.ToJsonString());
        foreach (var blank in new MarkValue?[] { null, new(false, 0), new(false) })
        {
            var marks = new Dictionary<Guid, MarkValue>();
            if (blank is { } b)
                marks[m.Guid] = b;
            var read = BuildingFacts.Read(Model(marks));
            Assert.Null(read.Building);                                       // blank: not stated, never No
            Assert.Empty(read.NotRead);
        }
        var held = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, 2) }));
        Assert.Equal([m], held.NotRead);                                     // neither Yes nor No: asked again
        Assert.Equal("{\"" + key + "\":2}", held.Building!.ToJsonString());  // sent as held: the check says it can't read it
        Assert.Contains(held.Missing, w => w.StartsWith(m.Quoted, StringComparison.Ordinal));
        var field = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal((FieldKind.YesNo, SetupFacts.CodeGroup, false), (field.Kind, field.Group, field.Required));
        var card = new CauseCard($"field:building.{key}", CauseKind.Mark, "Say whether", [], ["r"], null, "review") { Fields = [$"building.{key}"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        Assert.Equal(CardAction.ProjectInformation, CauseCards.Action(card, null));
    }

    [Fact]
    public void The_standpipe_mark_sends_its_class_word_only_when_one_is_set()
    {
        var m = Marks.StandpipeSystem;
        Assert.Contains(m, Marks.All);
        Assert.Equal((MarkValueKind.Text, MarkBinding.Instance, "building.standpipe_system"), (m.Kind, m.Binding, m.Feeds));
        foreach (var (typed, word) in new[] { ("None", "none"), ("Class I", "class_i"), ("Class II", "class_ii"), ("Class III", "class_iii") })
            Assert.Equal("{\"standpipe_system\":\"" + word + "\"}",
                         BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: typed) })).Building!.ToJsonString());
        foreach (var blank in new MarkValue?[] { null, new(false) })
        {
            var marks = new Dictionary<Guid, MarkValue>();
            if (blank is { } b)
                marks[m.Guid] = b;
            Assert.Null(BuildingFacts.Read(Model(marks)).Building);            // blank: not stated, never None
        }
        var held = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: "Class 3") }));
        Assert.Equal([m], held.NotRead);                                       // a word not listed: asked again
        Assert.Equal("{\"standpipe_system\":\"Class 3\"}", held.Building!.ToJsonString());
        var field = SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m);
        Assert.Equal(SetupFacts.CodeGroup, field.Group);
        var card = new CauseCard("field:building.standpipe_system", CauseKind.Mark, "Set", [], ["r"], null, "review") { Fields = ["building.standpipe_system"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        // None is no standpipe anywhere; a class is that class throughout; part of the building or two classes, blank
        // (review round 1 of PR B: "throughout" alone made None the answer for a garage's standpipes, setting aside the
        // flags that bind any system provided)
        foreach (var each in new[] { "905.3.1", "905.3.7", "905.4", "905.4.1", "905.4.2", "never none", "Blank: each needs review.",
                                     "None: no standpipe anywhere in the building.", "that class throughout the building",
                                     "Standpipes in only part of the building, or of two classes: leave it blank.",
                                     "no Group R-3, no Group R-2 townhouses", "stated as one group, B or E",
                                     "sprinklered throughout with NFPA 13" })
            Assert.Contains(each, m.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void The_manual_fire_alarm_mark_names_what_yes_sets_aside_and_what_it_doesnt()
    {
        var words = Marks.ManualFireAlarmSystem.Description;
        foreach (var each in new[] { "907.2.1", "907.2.2", "907.2.4", "907.2.7.1", "907.2.8.1", "907.2.9.1", "907.2.10.1",
                                     "in accordance with BCNYS Section 907.5", "equipped throughout" })
            Assert.Contains(each, words, StringComparison.Ordinal);
        // a manual system alone doesn't meet Groups E, H and I's sections, nor Group A's in two or more groups
        // (Group E's assembly portions); blank and No never set anything aside
        Assert.Contains("Groups E, H and I's sections ask more", words, StringComparison.Ordinal);
        Assert.Contains("907.2.1, in a building stated as one group", words, StringComparison.Ordinal);
        Assert.Contains("Blank: as for No.", words, StringComparison.Ordinal);
        Assert.Contains("leave it blank", words, StringComparison.Ordinal);
    }

    [Fact]
    public void The_smokeproof_mark_sends_all_none_and_some_and_a_blank_as_nothing()
    {
        // the building facts' marks, PR C: a word, so it can go back to not stated (a Revit Yes/No can't be cleared),
        // and Some, a real answer, is sent as itself: stated, so the checker never asks it again, while a blank is
        // unanswered and asked where an answer settles a row (GOD-11's eval of 2026-12-15: 909.20's sixteen rows)
        var m = Marks.SmokeproofEnclosures;
        Assert.Contains(m, Marks.All);
        Assert.Equal((MarkValueKind.Text, MarkBinding.Instance, "building.smokeproof_enclosures"), (m.Kind, m.Binding, m.Feeds));
        foreach (var all in new[] { "All", "all", " ALL " })
            Assert.Equal("{\"smokeproof_enclosures\":true}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: all) })).Building!.ToJsonString());
        foreach (var none in new[] { "None", " none " })
            Assert.Equal("{\"smokeproof_enclosures\":false}", BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: none) })).Building!.ToJsonString());
        foreach (var some in new[] { "Some", " some " })
        {
            var read = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: some) }));
            Assert.Equal("{\"smokeproof_enclosures\":\"some\"}", read.Building!.ToJsonString());   // Some: stated as itself
            Assert.Empty(read.NotRead);
        }
        foreach (var blank in new MarkValue?[] { null, new(false), new(true, Text: "") })
        {
            var marks = new Dictionary<Guid, MarkValue>();
            if (blank is { } b)
                marks[m.Guid] = b;
            var read = BuildingFacts.Read(Model(marks));
            Assert.Null(read.Building);                                       // blank: not stated
            Assert.Empty(read.NotRead);
        }
        foreach (var other in new[] { "Yes", "true", "Al" })
        {
            var held = BuildingFacts.Read(Model(new() { [m.Guid] = new(true, Text: other) }));
            Assert.Equal([m], held.NotRead);                                 // a word not listed: asked again
            Assert.Equal("{\"smokeproof_enclosures\":\"" + other + "\"}", held.Building!.ToJsonString());
        }
        Assert.Equal(SetupFacts.CodeGroup, SetupScreen.Build(Model([]), [], null, null).Fields.Single(f => f.Mark == m).Group);
        var card = new CauseCard("field:building.smokeproof_enclosures", CauseKind.Mark, "Set", [], ["r"], null, "review") { Fields = ["building.smokeproof_enclosures"] };
        Assert.Equal([m], CauseCards.MarksOf(card));
        // a stated fact sets flags aside, never a pass
        foreach (var each in new[] { "909.20 and 1023.12", "1023.12; 403.5.4 in a high-rise", "405.7.2 (it asks every required stairway",
                                     "1023.12.1", "1023.12.2", "not a high-rise and not an aircraft-related occupancy",
                                     "909.20's checks are set aside only where Gordium: Smoke control or pressurization is No too", "909.6.3", "412.2.2.1",
                                     "Some: every check shows.", "Blank: every check shows." })
            Assert.Contains(each, m.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("pass", m.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Each_quotes_the_law_and_says_what_yes_no_and_blank_do()
    {
        // each quote is the law's words exactly (the Python side checks each against the labels' quotes:
        // design_checker/tests/test_building_fact_marks.py)
        Assert.Contains("\"A space within a building utilized for entertainment or presentations, which includes overhead hanging curtains, drops, scenery or stage effects other than lighting and sound.\"",
                        Marks.StagesOrPlatforms.Description, StringComparison.Ordinal);
        // each definition whole (review round 1: TECHNICAL PRODUCTION AREA's galleries and catwalks, PLATFORM's
        // theater-in-the-round stages and horizontal sliding curtains, left out, could lead to a wrong No)
        Assert.Contains("\"Open elevated areas or spaces intended for entertainment technicians to walk on and occupy for servicing and operating entertainment technology systems and equipment. Galleries, including fly and lighting galleries, gridirons, catwalks, and similar areas are designed for these purposes.\"",
                        Marks.StagesOrPlatforms.Description, StringComparison.Ordinal);
        foreach (var each in new[] { "worship", "head table", "lecturers and speakers", "boxing and wrestling rings",
                                     "theater-in-the-round stages", "horizontal sliding curtains" })
            Assert.Contains(each, Marks.StagesOrPlatforms.Description, StringComparison.Ordinal);
        foreach (var each in new[] { "airport traffic control tower", "aircraft hangar", "aircraft paint hangar",
                                     "aircraft manufacturing facility", "heliport", "helistop" })
            Assert.Contains(each, Marks.AircraftRelatedOccupancy.Description, StringComparison.Ordinal);
        Assert.Contains("\"A fully enclosed passage used for transporting HPM and purposes other than required means of egress.\"",
                        Marks.ServiceCorridors.Description, StringComparison.Ordinal);
        Assert.Contains("\"A room or space used for assembly purposes that contains seats, tables, displays, equipment or other material shall comply with this section.\"",
                        Marks.AssemblySpaces.Description, StringComparison.Ordinal);
        foreach (var (m, _) in Each.Where(e => e.Mark != Marks.ManualFireAlarmSystem))
        {
            Assert.Contains("Yes:", m.Description, StringComparison.Ordinal);
            Assert.Contains("No:", m.Description, StringComparison.Ordinal);
            Assert.Contains("Blank:", m.Description, StringComparison.Ordinal);
        }
        // blank never reads as No: for the three Chapter 4 facts every rule reading them is a flag or a band, so blank
        // shows what Yes shows; the assembly checks are flags too, but Yes also makes seating possible on a story
        // (occupant_load.py) where blank doesn't, so its words differ
        foreach (var m in new[] { Marks.StagesOrPlatforms, Marks.AircraftRelatedOccupancy, Marks.ServiceCorridors })
            Assert.Contains("Blank: as for Yes.", m.Description, StringComparison.Ordinal);
        Assert.Contains("Blank: the checks that turn on it need review.", Marks.AssemblySpaces.Description, StringComparison.Ordinal);
        // a room's Function outranks the mark (code_scope.building_measures): said in each tooltip it applies to
        foreach (var m in new[] { Marks.StagesOrPlatforms, Marks.AircraftRelatedOccupancy, Marks.AssemblySpaces, Marks.SpecialEgressSpaces })
            Assert.Contains("makes it Yes, whatever this says", m.Description, StringComparison.Ordinal);
        Assert.Contains("Function is Stage or platform", Marks.StagesOrPlatforms.Description, StringComparison.Ordinal);
        Assert.Contains("Function is Aircraft hangar", Marks.AircraftRelatedOccupancy.Description, StringComparison.Ordinal);
        Assert.Contains("Function is Mall building (covered or open)", Marks.SpecialEgressSpaces.Description, StringComparison.Ordinal);
        Assert.Contains("any story may seat people served by aisles", Marks.AssemblySpaces.Description, StringComparison.Ordinal);
    }
}
