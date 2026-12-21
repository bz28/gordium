using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Step 3's exit-door and escape-window suggestions cite the governing code's own section (StepThreeLaw). The
/// live Revit check of 2026-12-20: on an R-2 apartment building, which the Building Code governs, the three doors to the
/// outside on Level 1 were pre-ticked "Each dwelling unit needs one exit door (R318.2): keep Yes on its main one".
/// R318.2 is the Residential Code's, for one- and two-family dwellings; "keep Yes on its main one" could lead an architect
/// to untick a real building exit. RCNYS R318.2 stays for a house; under the Building Code, BCNYS 1006.3.3 (each story's
/// exits), and never advice to untick a door that may be an exit; with the code not known yet, both.</summary>
public sealed class StepThreeLawTests
{
    private static MarkValue YesNo(bool? v) => v is { } b ? new(true, b ? 1 : 0) : new(false, 0);

    private static MarkedElement Room(string id, string name, bool? sleeping = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = id, LevelName = "Level 1", Placement = RoomPlacement.Placed,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = YesNo(sleeping) },
    };

    private static MarkedElement Door(string id, string? comments = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = "36\" x 84\"", Family = "Single-Flush", Number = id, TypeUniqueId = "t-door",
        TypeWidth = 3, TypeHeight = 7, Comments = comments,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(null), [Marks.ExitDoor.Guid] = YesNo(null) },
    };

    private static MarkedElement Window(string id, double w, double h) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Windows, Name = $"{w} x {h}", Family = "Casement", Number = id, TypeUniqueId = $"t-{w}-{h}",
        TypeWidth = w, TypeHeight = h,
        Instance = new Dictionary<Guid, MarkValue> { [Marks.EscapeOpening.Guid] = YesNo(null) },
        Type = new Dictionary<Guid, MarkValue> { [Marks.Operation.Guid] = new(true, Text: "Casement") },
    };

    private static OpeningSides Side(string id, string? from, string? to) => new(id, from, to, "l1", "Level 1", 0);

    // the live check's building in small: a corridor and a stair on Level 1, each with a door to the outside (D20, D22),
    // a door noted EGRESS (D21), and a bedroom with a large and a small window
    private static readonly MarkedElement[] Marked =
    [
        Room("c1", "Corridor"), Room("s1", "Stair 1"), Room("bed", "Bedroom 1", sleeping: true),
        Door("d20"), Door("d21", "EGRESS"), Door("d22"), Window("big", 4, 5), Window("small", 2, 3),
    ];

    private static readonly OpeningSides[] Sides =
        [Side("d20", "c1", null), Side("d21", "c1", null), Side("d22", "s1", null), Side("big", "bed", null), Side("small", "bed", null)];

    private static IReadOnlyList<ChecklistLine> Lines(string noun, bool buildingCode, string? use = null, string? checkedCode = null,
                                                      bool routes = false) =>
        SetupChecklist.Build(new RevitModel { Document = "b.rvt", Marked = Marked, ProjectMarks = new Dictionary<Guid, MarkValue>() },
                             Sides, noun, routes, buildingCode, null, use, checkedCode);

    private static Dictionary<string, Suggestion> Suggested(IReadOnlyList<ChecklistLine> lines, string key) =>
        lines.Single(l => l.Key == key).Suggestions.ToDictionary(s => s.Element, StringComparer.Ordinal);

    private static void BuildingCodeWords(IReadOnlyList<ChecklistLine> lines, bool routes)
    {
        var exit = Suggested(lines, "exit_door");
        foreach (var id in new[] { "d20", "d22" })
        {
            Assert.Equal("Yes", exit[id].Words);                          // still pre-ticked: a door to the outside may be an exit
            Assert.Contains("(BCNYS 1006.3.3)", exit[id].Basis, StringComparison.Ordinal);
            Assert.DoesNotContain("R318.2", exit[id].Basis, StringComparison.Ordinal);
            Assert.DoesNotContain("main one", exit[id].Basis, StringComparison.Ordinal);
            Assert.DoesNotContain("dwelling unit", exit[id].Basis, StringComparison.Ordinal);
            Assert.Contains("keep Yes on every door to the outside that is one", exit[id].Basis, StringComparison.Ordinal);
            Assert.Equal(routes, exit[id].Basis.Contains("Building exits", StringComparison.Ordinal));
        }
        Assert.Equal("Yes", exit["d21"].Words);
        Assert.EndsWith("your note. " + StepThreeLaw.BuildingExit, exit["d21"].Basis, StringComparison.Ordinal);
        Assert.DoesNotContain("R318.2", exit["d21"].Basis, StringComparison.Ordinal);
        var escape = Suggested(lines, "escape_opening");
        Assert.Equal("No", escape["small"].Words);
        Assert.EndsWith("(BCNYS 1031.2)", escape["small"].Basis, StringComparison.Ordinal);
        Assert.DoesNotContain("R319.1", escape["small"].Basis, StringComparison.Ordinal);
    }

    private static void ResidentialCodeWords(IReadOnlyList<ChecklistLine> lines)
    {
        var exit = Suggested(lines, "exit_door");
        foreach (var id in new[] { "d20", "d22" })
        {
            Assert.Equal("Yes", exit[id].Words);
            Assert.EndsWith("Each dwelling unit needs one exit door (RCNYS R318.2): keep Yes on its main one", exit[id].Basis, StringComparison.Ordinal);
            Assert.DoesNotContain("BCNYS", exit[id].Basis, StringComparison.Ordinal);
        }
        Assert.EndsWith("your note. Each dwelling unit needs one exit door (RCNYS R318.2)", exit["d21"].Basis, StringComparison.Ordinal);
        var escape = Suggested(lines, "escape_opening");
        Assert.EndsWith("one per sleeping room is what the law asks (RCNYS R319.1)", escape["small"].Basis, StringComparison.Ordinal);
    }

    /// <summary>The live check's case: an R-2 apartment building under the Building Code cites BCNYS 1006.3.3, never
    /// R318.2, and never says to keep Yes on one door only; its escape windows cite BCNYS 1031.2.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_apartment_building_under_the_Building_Code_cites_its_own_sections(bool routes) =>
        BuildingCodeWords(Lines("building", buildingCode: true, use: "multiple_family", routes: routes), routes);

    /// <summary>A one- or two-family house the check put under the Residential Code (R101.2 items 1 and 2) keeps RCNYS
    /// R318.2 and its advice to keep Yes on each unit's main door, and R319.1 for its escape windows.</summary>
    [Theory]
    [InlineData("one_family_detached")]
    [InlineData("two_family")]
    public void A_one_or_two_family_house_cites_the_Residential_Code(string use) =>
        ResidentialCodeWords(Lines("house", buildingCode: false, use: use, checkedCode: CodeBookRows.Residential));

    /// <summary>The form's own facts saying the Building Code win over a last check's Residential Code (never a weaker
    /// code than the facts require: R101.2's exception taken since).</summary>
    [Fact]
    public void The_Building_Code_by_the_form_wins_over_a_last_check_that_said_Residential() =>
        BuildingCodeWords(Lines("house", buildingCode: true, use: "one_family_detached", checkedCode: CodeBookRows.Residential), routes: false);

    /// <summary>A house the last check put under the Building Code (four stories, say) cites the Building Code; a building
    /// the last check put under the Residential Code (a townhouse) cites the Residential Code.</summary>
    [Fact]
    public void The_last_checks_code_decides_where_the_form_doesnt()
    {
        BuildingCodeWords(Lines("house", buildingCode: false, use: "one_family_detached", checkedCode: CodeBookRows.Building), routes: false);
        ResidentialCodeWords(Lines("house", buildingCode: false, use: "one_family_attached", checkedCode: CodeBookRows.Residential));
    }

    /// <summary>The code not known yet (no use, or a house never checked: review round 2, the form's own reading of a
    /// house is never the Residential Code): both codes' sections, and never advice to untick one.</summary>
    [Theory]
    [InlineData("building", null)]
    [InlineData("house", "one_family_detached")]
    [InlineData("house", "two_family")]
    public void With_the_code_not_known_both_codes_are_cited_and_nothing_is_unticked(string noun, string? use)
    {
        var lines = Lines(noun, buildingCode: false, use: use);
        var exit = Suggested(lines, "exit_door");
        foreach (var id in new[] { "d20", "d22" })
        {
            Assert.Contains(StepThreeLaw.Unsettled, exit[id].Basis, StringComparison.Ordinal);
            Assert.Contains("(RCNYS R318.2)", exit[id].Basis, StringComparison.Ordinal);
            Assert.Contains("(BCNYS 1006.3.3)", exit[id].Basis, StringComparison.Ordinal);
            Assert.DoesNotContain("main one", exit[id].Basis, StringComparison.Ordinal);
            Assert.EndsWith(StepThreeLaw.KeepEvery, exit[id].Basis, StringComparison.Ordinal);
        }
        Assert.Contains("(RCNYS R318.2)", exit["d21"].Basis, StringComparison.Ordinal);
        Assert.Contains("(BCNYS 1006.3.3)", exit["d21"].Basis, StringComparison.Ordinal);
        var small = Suggested(lines, "escape_opening")["small"].Basis;
        Assert.Contains("RCNYS R319.1", small, StringComparison.Ordinal);
        Assert.Contains("BCNYS 1031.2", small, StringComparison.Ordinal);
    }

    // ---- through the Setup form, as the pane builds it ---------------------------------------------------------------

    private static PlaceOptions Options() =>
        new([], [("one_family_detached", "One-family dwelling, detached"), ("two_family", "Two-family dwelling"),
                 ("multiple_family", "Apartments")], new Dictionary<string, IReadOnlyList<UseChoice>>())
        { Place = PlaceInfo.Ithaca, BuildingCodeUses = ["multiple_family"] };

    private static RevitModel Model(string use, params (MarkDefinition Mark, MarkValue Value)[] facts)
    {
        var marks = new Dictionary<Guid, MarkValue>
        {
            [Marks.Address.Guid] = new(true, Text: "408 Franklin St, Ithaca, NY 14850"), [Marks.Use.Guid] = new(true, Text: use),
        };
        foreach (var (m, v) in facts)
            marks[m.Guid] = v;
        return new RevitModel { Document = "b.rvt", Marked = Marked, ProjectMarks = marks };
    }

    private static IReadOnlyList<ChecklistLine> FormLines(string use, WhichCode? checkedUnder = null, bool changedSince = false) =>
        SetupScreen.Build(Model(use), Sides, Options(), checkedUnder: checkedUnder, decidingChangedSince: changedSince).Lines;

    private static void NotKnownWords(IReadOnlyList<ChecklistLine> lines)
    {
        var exit = Suggested(lines, "exit_door");
        Assert.Contains(StepThreeLaw.Unsettled, exit["d20"].Basis, StringComparison.Ordinal);
        Assert.DoesNotContain("main one", exit["d20"].Basis, StringComparison.Ordinal);
        Assert.EndsWith(StepThreeLaw.KeepEvery, exit["d20"].Basis, StringComparison.Ordinal);
    }

    /// <summary>Review round 2: a house the check couldn't decide (care, a home occupation, rooms let, an accessory
    /// dwelling unit, attached units: code_scope.decide answers no code), or one never checked, or one whose deciding facts
    /// changed since, is never told the Residential Code's "keep Yes on its main one": both codes are cited.</summary>
    [Fact]
    public void A_house_the_check_did_not_decide_cites_both_codes()
    {
        var undecided = new WhichCode(null, null, null, "state whether people outside the household receive care here", []);
        NotKnownWords(FormLines("one_family_detached", undecided));
        NotKnownWords(FormLines("one_family_detached"));
        var rc = new WhichCode(CodeBookRows.Residential, "2025 Residential Code of New York State", "A house (R101.2)", null, []);
        NotKnownWords(FormLines("two_family", rc, changedSince: true));
    }

    /// <summary>The form passes the code on: Apartments (a use the Building Code covers) cite the Building Code, a
    /// one-family house the Residential Code once a check decided it; a last check's decision counts only while the facts
    /// behind it are unchanged.</summary>
    [Fact]
    public void The_form_cites_the_code_its_facts_and_last_check_say()
    {
        BuildingCodeWords(FormLines("multiple_family"), routes: true);
        var rc = new WhichCode(CodeBookRows.Residential, "2025 Residential Code of New York State", "A house (R101.2)", null, []);
        ResidentialCodeWords(FormLines("one_family_detached", rc));
        var bc = new WhichCode(CodeBookRows.Building, "2025 Building Code of New York State", "Four stories (R101.2)", null, []);
        BuildingCodeWords(FormLines("one_family_detached", bc), routes: false);
        NotKnownWords(FormLines("one_family_detached", bc, changedSince: true));
        // the form's facts saying the Building Code win over a last check's Residential Code
        BuildingCodeWords(FormLines("multiple_family", rc), routes: true);
    }
}
