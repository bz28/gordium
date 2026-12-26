using System.Runtime.CompilerServices;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The test assembly keeps the zoning code tested with the switch on (it stays, for when zoning comes back:
/// GOD-109, "delete nothing"); each test of the shipped state turns it off for itself (<see cref="ZoningSwitch.Scoped"/>).</summary>
internal static class ZoningOnForTests
{
    [ModuleInitializer]
    internal static void On() => ZoningSwitch.ForProcess(true);
}

/// <summary>Zoning off (Linear GOD-109, Ben's decision of 2026-12-21, <see cref="ZoningSwitch"/>): the check never asks
/// for zoning (no place a Look up found, no district, no lot facts, no street edge) and tells the checker so; Setup asks
/// only the state and ZIP code (no street address, Look up or district); every other fact is sent exactly as with zoning
/// on; and nothing saved is deleted.</summary>
public sealed class ZoningSwitchTests
{
    private const string Statewide = "regulations/jurisdictions/new_york/new_york_statewide";
    private const string Ithaca106 = "109 E Seneca St, Ithaca, NY 14850";

    /// <summary>What the worker's facts_read says of New York State's three books (design_checker code_books.facts_read,
    /// as it answered on 2026-12-22): the code choice's facts and the ground, never a zoning fact.</summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> StateRead = new[]
        { "new_york/new_york_state", "new_york/new_york_state_building", "new_york/new_york_state_existing_building" }
        .ToDictionary(k => k, _ => (IReadOnlyList<string>)["accessory_dwelling_unit", "adu_detached", "adus_on_parcel",
            "attached_units_in_building", "dwelling_units", "grade_elevation", "grade_from", "grade_is", "grade_points",
            "ground_assumed", "ground_is_flat", "home_occupation", "rooms_let_for_profit", "stories", "use"]);

    private static readonly PlaceInfo NewYorkState = new PlaceInfo(Statewide, "New York State", false, null,
                                                         "Gordium has no zoning rulebook for this address's town or city. If the lot is in the City of Ithaca, look its address up", null)
                                                     { FactsRead = StateRead };

    private static RevitModel Model(Dictionary<Guid, MarkValue> marks, string? projectAddress = null) =>
        new() { Document = "house.rvt", ProjectMarks = marks, ProjectAddress = projectAddress };

    /// <summary>An Ithaca project saved with zoning on: its address, the City saved for it by a Look up, a district, the
    /// lot's facts and street edge, and the building's facts.</summary>
    private static Dictionary<Guid, MarkValue> IthacaProject(string address = Ithaca106) => new()
    {
        [Marks.Address.Guid] = new(true, Text: address),
        [Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, address)),
        [Marks.Zone.Guid] = new(true, Text: "R-3a"),
        [Marks.Use.Guid] = new(true, Text: "bed_and_breakfast_inn"),
        [Marks.LotSurveyed.Guid] = new(true, 1),
        [Marks.CornerLot.Guid] = new(true, 0),
        [Marks.StreetEdge.Guid] = new(true, Text: StreetEdges.Format([(new Xyz(0, 0, 0), new Xyz(60, 0, 0))])),
        [Marks.Stories.Guid] = new(true, 3),
        [Marks.DwellingUnits.Guid] = new(true, 1),
    };

    [Fact]
    public void The_switch_ships_off_and_a_scope_turns_it_for_its_own_test_only()
    {
        Assert.False(ZoningSwitch.Shipped);
        Assert.True(ZoningSwitch.On);                       // this assembly: on (ZoningOnForTests)
        using (ZoningSwitch.Scoped(false))
            Assert.False(ZoningSwitch.On);
        Assert.True(ZoningSwitch.On);
    }

    [Theory]
    [InlineData("NY 14850", "NY 14850")]
    [InlineData(Ithaca106, "NY 14850")]
    [InlineData("109 E Seneca St\nIthaca, ny, 14850-1234", "NY 14850")]
    [InlineData("1 Main St, Brooklyn, NY 11201 USA.", "NY 11201")]
    [InlineData("109 E Seneca St", null)]
    [InlineData("Ithaca NY14850", null)]
    [InlineData("NY 148500", null)]
    [InlineData("", null)]
    public void The_state_and_zip_code_is_read_as_the_checker_reads_it(string address, string? expected) =>
        Assert.Equal(expected, StateZip.Of(address));

    [Fact]
    public void Typing_a_state_and_zip_code_keeps_the_street_saved_and_shows_only_what_was_typed()
    {
        Assert.Equal("NY 14850", StateZip.Into(null, "NY 14850"));
        Assert.Equal("109 E Seneca St, NY 14850", StateZip.Into("109 E Seneca St", "NY 14850"));
        Assert.Equal("109 E Seneca St, Ithaca, NY 14851", StateZip.Into(Ithaca106, "NY 14851"));
        Assert.Equal("109 E Seneca St, Ithaca", StateZip.Into(Ithaca106, ""));
        Assert.Equal("NY 14850", StateZip.Shown(null, Ithaca106));
        Assert.Equal("", StateZip.Shown(null, "109 E Seneca St"));
        Assert.Equal("NY 1", StateZip.Shown(StateZip.Into("109 E Seneca St", "NY 1"), "109 E Seneca St"));
        Assert.Equal("NY 14851", StateZip.Shown(StateZip.Into(Ithaca106, "NY 14851"), Ithaca106));
    }

    /// <summary>The check's request: with zoning off, the same project sends every fact it sends with zoning on but the
    /// zoning ones (the place a Look up found, the district, the lot's facts, the street edge), plus zoning_off; nothing
    /// zoning-related waits.</summary>
    [Fact]
    public void Off_the_request_is_the_same_but_for_zoning_and_says_zoning_off()
    {
        var model = Model(IthacaProject());
        var on = ProjectFacts.Read(model, PlaceInfo.Ithaca);
        Assert.True(on.Zoning);
        Assert.Equal(ProjectFacts.Jurisdiction, (string?)on.Facts["jurisdiction"]);
        Assert.Equal("R-3a", (string?)on.Facts["zone"]);
        Assert.NotNull(on.StreetEdges);

        using var _ = ZoningSwitch.Scoped(false);
        // the options the worker gives with zoning off: the state-wide place (no Look up's place is sent to it)
        Assert.Null(ProjectFacts.Placed(model));
        var off = ProjectFacts.Read(model, NewYorkState);
        Assert.False(off.Zoning);
        Assert.Empty(off.Missing);
        Assert.Null(off.StreetEdges);
        Assert.Equal(Statewide, (string?)off.Facts["jurisdiction"]);
        Assert.True((bool?)off.Facts[ZoningSwitch.Fact]);
        foreach (var zoningOnly in new[] { "zone", "lot_surveyed", "corner_lot" })
            Assert.Null(off.Facts[zoningOnly]);
        var zoningKeys = new HashSet<string> { "jurisdiction", "zone", "lot_surveyed", "corner_lot", ZoningSwitch.Fact };
        var same = off.Facts.Where(p => !zoningKeys.Contains(p.Key)).Select(p => (p.Key, p.Value?.ToJsonString())).ToList();
        Assert.Equal(on.Facts.Where(p => !zoningKeys.Contains(p.Key)).Select(p => (p.Key, p.Value?.ToJsonString())).ToList(), same);
        Assert.Contains(same, p => p.Key == "address" && p.Item2 == $"\"{Ithaca106}\"");
        // even with a place with zoning named (an older options answer): no zoning
        var stillOff = ProjectFacts.Read(model, PlaceInfo.Ithaca);
        Assert.False(stillOff.Zoning);
        Assert.Null(stillOff.Facts["zone"]);
        Assert.NotEqual(ProjectFacts.Jurisdiction, (string?)stillOff.Facts["jurisdiction"]);
        // and with no options at all: no zoning fact waits, nothing zoning-related is asked
        var unknown = ProjectFacts.Read(model);
        Assert.False(unknown.Zoning);
        Assert.Empty(unknown.Missing);
        Assert.Equal(StreetAsk.NotNeeded, StreetEdges.Ask(unknown, needed: true, viewShowsPropertyLine: true, active: true));
        // nothing saved is deleted: the model's marks are as they were
        Assert.Equal(IthacaProject().Count, model.ProjectMarks.Count);
    }

    [Fact]
    public void Off_the_check_waits_for_a_state_and_zip_code_never_a_street_address()
    {
        using var _ = ZoningSwitch.Scoped(false);
        var street = IthacaProject("109 E Seneca St");
        Assert.Contains(ProjectFacts.StateZipNeeded, ProjectFacts.Read(Model(street)).Missing);
        var none = IthacaProject();
        none.Remove(Marks.Address.Guid);
        Assert.Contains(ProjectFacts.StateZipNeeded, ProjectFacts.Read(Model(none)).Missing);
        var zipOnly = IthacaProject("NY 14850");
        Assert.DoesNotContain(ProjectFacts.Read(Model(zipOnly)).Missing, m => m.Contains("ZIP", StringComparison.Ordinal));
        Assert.DoesNotContain("by hand", ProjectFacts.StateZipNeeded, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Off_a_look_up_s_saved_place_reads_as_outside_and_is_kept()
    {
        var held = SavedPlace.Write(ProjectFacts.Jurisdiction, Ithaca106);
        Assert.Equal(ProjectFacts.Jurisdiction, SavedPlace.Found(held, Ithaca106));
        using var _ = ZoningSwitch.Scoped(false);
        Assert.Equal("", SavedPlace.Found(held, Ithaca106));
        Assert.Equal("", SavedPlace.Found(null, "NY 14850"));
        Assert.Null(SavedPlace.Found(held, null));
        Assert.Null(SavedPlace.For(held, Ithaca106));
    }

    /// <summary>Setup with zoning off: no district, no lot facts, no "Check zoning only", nothing greyed until a Look up;
    /// the address is a step only while its state and ZIP code is missing, and typing one finishes it.</summary>
    [Fact]
    public void Off_setup_asks_no_zoning_and_only_the_state_and_zip_code()
    {
        var options = new PlaceOptions([], [], new Dictionary<string, IReadOnlyList<UseChoice>>()) { Place = NewYorkState, FactsRead = StateRead };
        var on = SetupScreen.Build(Model(IthacaProject()), [], options with { Place = PlaceInfo.Ithaca });
        Assert.Contains(on.Fields, f => f.Mark == Marks.Zone);

        using var _ = ZoningSwitch.Scoped(false);
        foreach (var place in new[] { options, options with { Place = PlaceInfo.Ithaca }, null })
        {
            var screen = SetupScreen.Build(Model(IthacaProject()), [], place);
            Assert.DoesNotContain(screen.Fields, f => f.Mark == Marks.Zone);
            if (place is not null)                                  // the worker's map: the lot's zoning facts drop out
                foreach (var m in new[] { Marks.LotSurveyed, Marks.CornerLot, Marks.StreetEdge })
                    Assert.DoesNotContain(screen.Fields, f => f.Mark == m);
            Assert.False(SetupSteps.ZoningOnly(screen, new SetupDraft()));
            Assert.True(ScreenOne.Settled(screen, new SetupDraft()));
            Assert.Null(SetupSteps.AddressStep(screen));            // its state and ZIP code is saved
        }
        var street = SetupScreen.Build(Model(IthacaProject("109 E Seneca St")), [], options);
        var step = SetupSteps.AddressStep(street);
        Assert.NotNull(step);
        var draft = new SetupDraft();
        Assert.False(SetupSteps.Done(step!, draft));
        draft.Choose(Marks.Address, StateZip.Into("109 E Seneca St", "NY 14850"));
        Assert.True(SetupSteps.Done(step!, draft));
        Assert.True(ScreenOne.Settled(street, draft));             // never greyed waiting for a Look up
    }

    /// <summary>Review of #626 (Revit check, step 4 "Lot and site"): with zoning off, a fact no rule of a code book in
    /// use reads (here §325's stream and unrelated persons) is not shown, not sent and never missing, whatever it holds;
    /// it stays in the model. Every fact a building-code rule reads is still shown. With zoning on, each flips back.</summary>
    [Fact]
    public void Off_a_fact_no_book_in_use_reads_is_not_shown_sent_or_missing_and_every_building_code_fact_still_is()
    {
        var marks = IthacaProject();
        marks[Marks.StreamNearLot.Guid] = new(true, 1);
        marks[Marks.UnrelatedPersons.Guid] = new(true, -1);
        marks[Marks.GroundFrom.Guid] = new(true, Text: Marks.GroundWords[0].Word);
        var model = Model(marks);
        var options = new PlaceOptions([], [], new Dictionary<string, IReadOnlyList<UseChoice>>()) { Place = NewYorkState, FactsRead = StateRead };
        bool Shown(SetupScreen s, MarkDefinition m) => s.Fields.Any(f => f.Mark == m);

        var onRead = ProjectFacts.Read(Model(marks), PlaceInfo.Ithaca);
        Assert.True((bool?)onRead.Facts["stream_near_lot"]);
        Assert.Contains(onRead.Missing, m => m.StartsWith(Marks.UnrelatedPersons.Quoted, StringComparison.Ordinal));
        Assert.Contains(Marks.UnrelatedPersons, SetupFacts.NotSent(model, onRead));
        var onScreen = SetupScreen.Build(model, [], options with { Place = PlaceInfo.Ithaca });
        Assert.True(Shown(onScreen, Marks.StreamNearLot) && Shown(onScreen, Marks.UnrelatedPersons));

        using var _ = ZoningSwitch.Scoped(false);
        var off = ProjectFacts.Read(model, NewYorkState);
        Assert.Null(off.Facts["stream_near_lot"]);
        Assert.Null(off.Facts["unrelated_persons"]);
        Assert.DoesNotContain(off.Missing, m => m.StartsWith(Marks.UnrelatedPersons.Quoted, StringComparison.Ordinal) || m.StartsWith(Marks.StreamNearLot.Quoted, StringComparison.Ordinal));
        Assert.Empty(off.Missing);
        Assert.DoesNotContain(Marks.UnrelatedPersons, SetupFacts.NotSent(model, off));
        Assert.DoesNotContain(Marks.StreamNearLot, SetupFacts.NotSent(model, off));
        var screen = SetupScreen.Build(model, [], options);
        // no fact a book in use doesn't read: §325's facts gone on their own (derived from facts_read, never listed here)
        Assert.All(screen.Fields, f => Assert.True(ZoningSwitch.Reads(ZoningSwitch.LotFactsInUse(StateRead, null), f.Mark), f.Mark.Name));
        foreach (var m in new[] { Marks.StreamNearLot, Marks.StreamDistance, Marks.AbutsR1, Marks.PrimaryBuildings, Marks.PrimaryBuildingsSameUse,
                                  Marks.MainBuildingFloorArea, Marks.UnrelatedPersons, Marks.Zone, Marks.LotSurveyed })
            Assert.False(Shown(screen, m), m.Name);
        // every building-code fact still asked
        foreach (var m in new[] { Marks.Use, Marks.DwellingUnits, Marks.Stories, Marks.GroundFrom, Marks.RoomsLetForProfit })
            Assert.True(Shown(screen, m), m.Name);
        // and the request's building-code facts are as with zoning on
        foreach (var key in new[] { "use", "stories", "dwelling_units", "grade_from", "address" })
            Assert.Equal(onRead.Facts[key]?.ToJsonString(), off.Facts[key]?.ToJsonString());
        Assert.True(Marks.YesNo(model.ProjectMarks[Marks.StreamNearLot.Guid]));   // kept in the model, unread
    }

    [Fact]
    public void Off_the_pane_s_words_name_neither_zoning_nor_the_address()
    {
        using var _ = ZoningSwitch.Scoped(false);
        Assert.Equal("Checking egress rules", CheckSteps.Check);
        Assert.Equal("Add the state and ZIP code to continue.", PaneWords.NoAddress);
        foreach (var words in new[] { PaneWords.WelcomeIntro, PaneWords.FirstTimeWords, PaneWords.ExcelCaption, PaneWords.ExcelTip,
                                      SetupWords.CodesLeadNowhere, ExcelExport.FileName("House", new DateTime(2026, 12, 22)) })
        {
            Assert.DoesNotContain("zoning worksheet", words, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Ithaca", words, StringComparison.Ordinal);
            Assert.DoesNotContain("address", words, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("zoning and", words, StringComparison.OrdinalIgnoreCase);
        }
    }
}
