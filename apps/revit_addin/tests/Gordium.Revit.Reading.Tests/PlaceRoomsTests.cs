using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Place Rooms for me" (docs/decisions/2026-12-02_place_rooms_for_me.md): the offer as the worker sends it
/// (view.place_rooms), the name read from the room label inside each area (Auburn's labels), what starts unticked and
/// why (Europa's first live run), and what placing writes: a Room in exactly the areas shown and ticked, named as the
/// list last showed them, never a group, an area or occupants read from a label.</summary>
public sealed class PlaceRoomsTests
{
    private static JsonElement Answer(JsonObject offer) =>
        JsonDocument.Parse(new JsonObject { ["view"] = new JsonObject { ["items"] = new JsonArray(), ["place_rooms"] = offer } }
            .ToJsonString()).RootElement;

    private static JsonObject Area(string id, string? level, string? name, double? sf)
    {
        var o = new JsonObject { ["id"] = id };
        if (level is not null)
            o["level"] = level;
        if (name is not null)
            o["level_name"] = name;
        if (sf is not null)
            o["area_sq_ft"] = sf;
        return o;
    }

    // a square area of the given size round (x, 0), its notes given
    private static FoundArea Found(string id, string level, string name, double z, double sf, double x = 0, PlanNote[]? notes = null,
                                   bool stair = false, bool floor = true, string? inRoom = null, bool notStory = false, double? side = null)
    {
        var h = (side ?? Math.Sqrt(sf)) / 2;
        IReadOnlyList<IReadOnlyList<P2>> loops = [[new P2(x - h, -h), new P2(x + h, -h), new P2(x + h, h), new P2(x - h, h)]];
        return new FoundArea(id, level, name, z, sf, x, 0, loops, notes ?? [], stair, floor, inRoom, notStory);
    }

    // a room 40 ft square round the origin, with a 4 ft square island (a column or a shaft inside it)
    private static readonly IReadOnlyList<IReadOnlyList<P2>> Square =
    [
        [new P2(-20, -20), new P2(20, -20), new P2(20, 20), new P2(-20, 20)],
        [new P2(8, 8), new P2(12, 8), new P2(12, 12), new P2(8, 12)],
    ];

    [Fact]
    public void The_offer_is_the_workers_its_cards_and_areas_each_once()
    {
        var got = PlaceRooms.Read(Answer(new JsonObject
        {
            ["cards"] = new JsonArray("enclosed_areas", "enclosed_areas", "", 3),
            ["areas"] = new JsonArray(
                Area("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),
                Area("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),          // twice: once
                Area("", "L1", "Level 1", 3),                                     // no id: left out
                new JsonObject { ["level"] = "L1" },                              // no id at all
                JsonValue.Create("not an area"),
                Area("enclosed-area:L2:no-point:0.2sf", null, null, null),       // no level: kept, never offered alone
                Area("enclosed-area:L1:5,6", "L1", "Level 1", -4)),              // a figure under 0: none
        }));
        Assert.Equal(new[] { "enclosed_areas" }, got.Cards.ToArray());
        Assert.Equal([new AreaToPlace("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),
                      new AreaToPlace("enclosed-area:L2:no-point:0.2sf", null, null, null),
                      new AreaToPlace("enclosed-area:L1:5,6", "L1", "Level 1", null)], got.Areas);
        Assert.False(got.EveryLevel);
        Assert.True(PlaceRooms.Read(Answer(new JsonObject { ["cards"] = new JsonArray("reason:x"), ["every_level"] = true })).EveryLevel);
        Assert.False(PlaceRooms.Read(Answer(new JsonObject { ["every_level"] = "yes" })).EveryLevel);
        Assert.Same(PlaceRoomsOffer.None, PlaceRooms.Read(JsonDocument.Parse("{\"view\": {}}").RootElement));
        Assert.Same(PlaceRoomsOffer.None, PlaceRooms.Read(JsonDocument.Parse("{\"view\": {\"place_rooms\": 3}}").RootElement));
    }

    [Fact]
    public void Only_the_offers_cards_have_the_button_and_only_with_somewhere_to_place()
    {
        var offer = PlaceRooms.Read(Answer(new JsonObject
        {
            ["cards"] = new JsonArray("enclosed_areas"), ["areas"] = new JsonArray(Area("a", "L1", "Level 1", 20)),
        }));
        Assert.True(PlaceRooms.Offered("enclosed_areas", offer));
        Assert.False(PlaceRooms.Offered("field:rooms[].use", offer));
        Assert.False(PlaceRooms.Offered(null, offer));
        Assert.False(PlaceRooms.Offered("enclosed_areas", PlaceRoomsOffer.None));
        var nowhere = offer with { Areas = [new AreaToPlace("a", null, null, 20)] };
        Assert.False(PlaceRooms.Offered("enclosed_areas", nowhere));                  // nowhere to find it
        var every = new PlaceRoomsOffer(new HashSet<string> { "reason:no room is read from this model (x)" }, [], true);
        Assert.True(PlaceRooms.Offered("reason:no room is read from this model (x)", every));
        Assert.False(PlaceRooms.Offered("enclosed_areas", every));
    }

    /// <summary>Auburn's room labels (test_data/permit_models/422_auburn_ave/statements.yaml), each as Revit gives a
    /// text note's words (lines broken at \r), and on one line with dashes.</summary>
    [Theory]
    [InlineData("BREWERY (F-2)\r1,734 SF\r9 OCCUPANTS", "BREWERY", "F-2", 1734.0, 9)]
    [InlineData("BREWERY (F-2) – 1,734 SF – 9 OCCUPANTS", "BREWERY", "F-2", 1734.0, 9)]
    [InlineData("DELIVERIES (U) - 587.5 SF - 3 OCCUPANTS", "DELIVERIES", "U", 587.5, 3)]
    [InlineData("FUTURE MERCANTILE SPACE (M)\n1,116 SF\n37 OCCUPANTS", "FUTURE MERCANTILE SPACE", "M", 1116.0, 37)]
    [InlineData("UTILITY ROOM - 138 SF - 1 OCCUPANT", "UTILITY ROOM", null, 138.0, 1)]
    [InlineData("BEDROOM 2\r120 SQ FT", "BEDROOM 2", null, 120.0, null)]
    [InlineData("Dining (a-2) 665 s.f.", "Dining", "A-2", 665.0, null)]
    public void A_room_labels_name_group_area_and_occupants_are_read(string text, string name, string? group, double? sf, int? occupants)
    {
        var got = PlaceRooms.Label(text);
        Assert.Equal(new NoteLabel(name, group, sf, occupants), got);
        Assert.True(got.IsRoomLabel);
    }

    /// <summary>A note that isn't a room label names nothing: Europa's first live run named a 62 sq ft area "FE" (a fire
    /// extinguisher's tag) and a 1,314 sq ft one "not part of work area".</summary>
    [Theory]
    [InlineData("TOTAL OCCUPANT LOAD BREWERY: 12")]      // no group in brackets, no area: a total, not a room's label
    [InlineData("67 FT MAX. TRAVEL DISTANCE")]
    [InlineData("TASTING AND VENDING")]
    [InlineData("FE")]
    [InlineData("not part of work area")]
    [InlineData("1,734 SF")]                             // an area with no name
    [InlineData("")]
    public void A_note_that_isnt_a_room_label_names_nothing(string text)
    {
        Assert.False(PlaceRooms.Label(text).IsRoomLabel);
        var row = PlaceRooms.Propose(Found("a", "L1", "Level 1", 0, 300, notes: [new(text, 0, 0)]));
        Assert.Null(row.Name);
        Assert.Null(row.Note);
    }

    [Fact]
    public void A_point_in_an_island_isnt_in_the_area()
    {
        Assert.True(PlaceRooms.Inside(Square, 0, 0));
        Assert.False(PlaceRooms.Inside(Square, 10, 10));                 // in the island
        Assert.False(PlaceRooms.Inside(Square, 30, 0));                  // outside
    }

    [Fact]
    public void The_one_label_inside_names_the_area_and_its_readings_are_shown_never_taken()
    {
        PlanNote[] inside = [new("BREWERY (F-2)\r1,734 SF\r9 OCCUPANTS", 2, 3), new("TOTAL OCCUPANT LOAD BREWERY: 12", -5, -5),
                             new("BREWERY (F-2)\r1,734 SF\r9 OCCUPANTS", 15, 15)];   // a second copy of the same label
        var row = PlaceRooms.Propose(Found("a1", "L1", "Level 1", 0, 1712.4, notes: inside));
        Assert.Equal("BREWERY", row.Name);
        Assert.Equal("BREWERY (F-2) / 1,734 SF / 9 OCCUPANTS", row.Note);
        Assert.Equal(["TOTAL OCCUPANT LOAD BREWERY: 12"], row.NotesInside);
        Assert.True(row.Ticked);
        Assert.Equal("From the label “BREWERY (F-2) / 1,734 SF / 9 OCCUPANTS”; it reads Group F-2, 1,734 sq ft, 9 occupants: " +
                     "to check, never written", PlaceRooms.Detail(row));
        // what placing writes: the name only (RoomChosen has no group, no area, no use)
        Assert.Equal([new RoomChosen("a1", "L1", "BREWERY")],
                     PlaceRooms.Writes([row], ["a1"], new Dictionary<string, string> { ["a1"] = "BREWERY" }));
    }

    [Fact]
    public void Two_labels_naming_different_rooms_name_neither_and_other_notes_are_shown()
    {
        var row = PlaceRooms.Propose(Found("a1", "L1", "Level 1", 0, 2300,
                                           notes: [new("BREWERY (F-2) 1,734 SF", 0, 0), new("DELIVERIES (U) 587.5 SF", 5, 5)]));
        Assert.Null(row.Name);
        Assert.Equal(["BREWERY", "DELIVERIES"], row.Others);
        Assert.Equal("Room labels inside name it “BREWERY” and “DELIVERIES”: name it yourself", PlaceRooms.Detail(row));
        Assert.True(row.Ticked);                                          // a Room is still offered, named by Revit
        var plain = PlaceRooms.Propose(Found("b", "L1", "Level 1", 0, 1314, notes: [new("not part of work area", 0, 0), new("FE", 1, 1)]));
        Assert.Equal("No room label inside (notes inside: “not part of work area”, “FE”): Revit's own name unless you type one",
                     PlaceRooms.Detail(plain));
        Assert.Equal("No note inside: Revit's own name unless you type one", PlaceRooms.Detail(PlaceRooms.Propose(Found("c", "L1", "Level 1", 0, 300))));
    }

    /// <summary>What starts unticked, each saying why: a sliver under 10 sq ft (the smallest room a code sizes, a water
    /// closet compartment, is 11.7 sq ft), a stair or shaft in it, inside another level's Room, no floor under it (the
    /// "3rd Floor" area inside Europa's parapets), a roof or datum level, an outdoor name; only ticked rows are written.</summary>
    [Fact]
    public void Slivers_stairs_rooms_above_roofs_datums_and_outdoor_names_start_unticked_and_say_why()
    {
        var sliver = PlaceRooms.Propose(Found("s", "L1", "Level 1", 0, 8.3));
        Assert.Equal(Unticked.Sliver, sliver.Why);
        Assert.False(sliver.Ticked);
        Assert.StartsWith("Under 10 sq ft", PlaceRooms.WhyUnticked(sliver));
        Assert.Equal(Unticked.Sliver, PlaceRooms.Propose(Found("n", "L1", "Level 1", 0, double.NaN, side: 1)).Why);
        Assert.Equal(Unticked.No, PlaceRooms.Propose(Found("w", "L1", "Level 1", 0, 11.7)).Why);   // a WC compartment
        var stair = PlaceRooms.Propose(Found("t", "L1", "Level 1", 0, 180, notes: [new("STAIR 1 (B) 180 SF", 0, 0)], stair: true));
        Assert.Equal(Unticked.StairOrShaft, stair.Why);
        Assert.Equal("STAIR 1", stair.Name);                              // named, but placed only when ticked
        var inRoom = PlaceRooms.Propose(Found("p", "P", "Patio Level", 0.9, 400, inRoom: "“Bar” on 1st floor"));
        Assert.Equal(Unticked.InRoom, inRoom.Why);
        Assert.Equal("It lies inside the Room “Bar” on 1st floor, whose height takes it in: the same space. Tick it only if it " +
                     "is a room of its own.", PlaceRooms.WhyUnticked(inRoom));
        var roof = PlaceRooms.Propose(Found("r", "F3", "3rd Floor", 23.83, 1323.4, floor: false));
        Assert.Equal(Unticked.NoFloor, roof.Why);
        Assert.StartsWith("No floor is drawn under it on 3rd Floor", PlaceRooms.WhyUnticked(roof));
        foreach (var datum in new[] { "Brewery Roof", "T.O. Parapet", "t.o. masonry", "b.o. concrete", "top of concrete",
                                      "First Floor Top Plate", "Banquet Parapet", "Building Pad 1", "Kitchen Crawl Space" })
            Assert.Equal(Unticked.NotAStory, PlaceRooms.Propose(Found("d", "D", datum, 10, 400)).Why);
        foreach (var floor in new[] { "1st floor", "2nd Floor", "banquet", "Mercantile", "First Floor", "Level 1", "Basement Floor",
                                      "Patio Level", "Kitchen Slab Level", "Platform 2", "Toronto" })
            Assert.Equal(Unticked.No, PlaceRooms.Propose(Found("f", "F", floor, 0, 400)).Why);
        Assert.Equal(Unticked.NotAStory, PlaceRooms.Propose(Found("m", "M", "Mezzanine", 9, 400, notStory: true)).Why);  // marked
        var deck = PlaceRooms.Propose(Found("k", "L1", "Level 1", 0, 200, notes: [new("DECK - 200 SF", 0, 0)]));
        Assert.Equal(Unticked.OutdoorName, deck.Why);
        Assert.Contains("as outdoors", PlaceRooms.WhyUnticked(deck));
        Assert.Null(PlaceRooms.WhyUnticked(PlaceRooms.Propose(Found("o", "L1", "Level 1", 0, 200))));
    }

    /// <summary>One floor drawn on two levels: Auburn's "Level 1" and "First Floor" (both at 0 ft) give the same areas,
    /// and Europa's datum levels just over its 1st floor repeat its areas: the lower is kept ticked, the higher unticked
    /// and said; a level a full story up is a floor of its own; a row already unticked never keeps another out.</summary>
    [Fact]
    public void One_floor_drawn_on_two_levels_is_ticked_once_on_the_lower()
    {
        var rows = PlaceRooms.Proposals(
        [
            Found("first", "FF", "First Floor", 0, 1700, x: 0),
            Found("level1", "L1", "Level 1", 0, 1700, x: 0),
            Found("patio", "PL", "Patio Level", 0.9, 1700, x: 0.5),
            Found("second", "L2", "2nd Floor", 13, 1700, x: 0),
            Found("apart", "PL", "Patio Level", 0.9, 400, x: 500),          // no area below it: its own
        ]);
        Assert.Equal(["first", "level1", "patio", "apart", "second"], rows.Select(r => r.AreaId));
        var by = rows.ToDictionary(r => r.AreaId);
        Assert.Equal(Unticked.No, by["first"].Why);
        Assert.Equal(Unticked.SameFloor, by["level1"].Why);
        Assert.Equal("First Floor", by["level1"].Over);
        Assert.Equal(Unticked.SameFloor, by["patio"].Why);
        Assert.Equal(Unticked.No, by["second"].Why);
        Assert.Equal(Unticked.No, by["apart"].Why);
        Assert.Contains("one floor drawn on two levels, so its Room goes on First Floor", PlaceRooms.WhyUnticked(by["level1"]));
        // the lower unticked (no floor under it): it keeps nothing out
        var datum = PlaceRooms.Proposals([Found("low", "TC", "Slab", 0, 1700, floor: false), Found("high", "L1", "1st floor", 0.67, 1700)]);
        Assert.Equal(Unticked.NoFloor, datum[0].Why);
        Assert.Equal(Unticked.No, datum[1].Why);
    }

    [Fact]
    public void Placing_writes_exactly_the_rows_shown_and_ticked_named_as_last_shown()
    {
        var a = PlaceRooms.Propose(Found("a", "L1", "Level 1", 0, 1712, notes: [new("BREWERY (F-2) 1,734 SF", 0, 0)]));
        var b = PlaceRooms.Propose(Found("b", "L1", "Level 1", 0, 500));
        var c = PlaceRooms.Propose(Found("c", "L1", "Level 1", 0, 4));
        var names = new Dictionary<string, string> { ["a"] = "  BREWHOUSE ", ["b"] = "   ", ["c"] = "CHASE" };
        Assert.Equal([new RoomChosen("a", "L1", "BREWHOUSE"), new RoomChosen("b", "L1", null)],
                     PlaceRooms.Writes([a, b, c], ["a", "b", "x"], names));      // "x" never shown: never written
        Assert.Empty(PlaceRooms.Writes([a, b, c], [], names));
        Assert.Equal([new RoomChosen("a", "L1", "BREWERY")], PlaceRooms.Writes([a, a], ["a", "a"], new Dictionary<string, string> { ["a"] = "BREWERY" }));
        Assert.Equal("Place 2 Rooms", PlaceRooms.PlaceWords(2));
        Assert.Equal("Place 1 Room", PlaceRooms.PlaceWords(1));
    }

    [Fact]
    public void The_list_is_by_level_lowest_first_the_largest_area_first()
    {
        var rows = PlaceRooms.Proposals(
        [
            Found("a", "L1", "Level 1", 0, 20, x: 0),
            Found("b", "L2", "Level 2", 10, 30, x: 100),
            Found("c", "L1", "Level 1", 0, 900, x: 200),
            Found("d", "L2", "Level 2", 10, 15, x: 300),
        ]);
        Assert.Equal(["c", "a", "b", "d"], rows.Select(r => r.AreaId));
    }

    [Fact]
    public void The_words_say_what_is_written_and_what_isnt()
    {
        Assert.Contains("in the phase New Construction (the one Gordium checks)", PlaceRooms.Intro(21, "New Construction"));
        Assert.StartsWith("Revit finds 21 enclosed areas with no Room.", PlaceRooms.Intro(21, null));
        Assert.Contains("never writes it", PlaceRooms.ReadingsMeans);
        Assert.Equal("Level 1: 18 areas", PlaceRooms.LevelHeading("Level 1", 18));
        Assert.Equal("1,712 sq ft", PlaceRooms.AreaWords(1712.4));
        Assert.Equal("8.3 sq ft", PlaceRooms.AreaWords(8.31));
        Assert.Equal("Placed 14 Rooms (Ctrl+Z undoes it).", PlaceRooms.Placed(14, []));
        Assert.Equal("Placed 1 Room (Ctrl+Z undoes it); Revit refused 1: X on Level 1: Revit refused it (no).",
                     PlaceRooms.Placed(1, ["X on Level 1: Revit refused it (no)"]));
        Assert.EndsWith("Nothing was checked.", PlaceRooms.Placed(0, ["a"]));
        Assert.Equal("Place Rooms for me…", PlaceRooms.ButtonWords);
        Assert.Equal("Revit places a Room only on a level with a floor plan, so these are left as they are: 2nd Floor (8 areas), " +
                     "Patio Level (1 area). If one is a floor, make its floor plan (View, Plan Views, Floor Plan), then click Place " +
                     "Rooms for me again.", PlaceRooms.NoPlanWords([("2nd Floor", 8), ("Patio Level", 1)]));
        Assert.StartsWith("No Room can be placed. Revit places", PlaceRooms.NoneFound([("2nd Floor", 8)], null));
        Assert.StartsWith("Gordium couldn't find", PlaceRooms.NoneFound([], null));
        Assert.Equal("why", PlaceRooms.NoneFound([("2nd Floor", 8)], "why"));
        Assert.Null(PlaceRooms.RefusedEveryLevel([], []));
        Assert.Equal("No Room placed: the closed workset “Interiors” and the linked model “MEP.rvt” could hold Rooms Gordium " +
                     "can't see, so a Room placed could be a second one. Open the workset or bind the link, check again, then " +
                     "click Place Rooms for me.", PlaceRooms.RefusedEveryLevel(["Interiors"], ["MEP.rvt"]));
    }

    /// <summary>The look at the areas is rolled back: it never greys the results it was opened from (the first live run
    /// did); any other transaction rolled back, or one of the architect's committed, still does.</summary>
    [Fact]
    public void The_rolled_back_look_never_makes_the_results_stale()
    {
        Assert.False(ResultRows.ChangesTheCheck([PlaceRooms.LookTransaction], committed: false, rolledBack: true));
        Assert.True(ResultRows.ChangesTheCheck(["Move"], committed: false, rolledBack: true));
        Assert.True(ResultRows.ChangesTheCheck([PlaceRooms.LookTransaction], committed: false));      // an undo, a redo
        Assert.True(ResultRows.ChangesTheCheck([PlaceRooms.Transaction], committed: true));           // the Rooms placed
        Assert.True(ResultRows.ChangesTheCheck([], committed: false, rolledBack: true));
    }

    /// <summary>The id the list finds an area by is the reader's own (InteriorReader.AreaKey, the description's
    /// unknown_spaces id): its level and its point inside in shared feet, or its area where Revit gives no point.</summary>
    [Fact]
    public void An_areas_id_is_the_one_the_reader_sends()
    {
        var shared = Transform3.Translation(new Xyz(100, 200, 0));
        Assert.Equal("enclosed-area:L1:101.5,202.25", InteriorReader.AreaKey(new EnclosedArea("Level 1", 20, false, new Xyz(1.5, 2.25, 0), "L1"), shared));
        Assert.Equal("enclosed-area:L1:no-point:0.25sf", InteriorReader.AreaKey(new EnclosedArea("Level 1", 0.25, false, null, "L1"), shared));
        Assert.Equal("enclosed-area:Level 1:101.5,202.25", InteriorReader.AreaKey(new EnclosedArea("Level 1", 20, false, new Xyz(1.5, 2.25, 0)), shared));
    }
}
