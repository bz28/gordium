using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Place Rooms for me" on the enclosed-areas card (docs/decisions/2026-12-02_place_rooms_for_me.md): the card's
/// areas as the worker sends them (view.enclosed_areas), the name read from the note inside each (Auburn's room labels),
/// what starts unticked and why, and what placing writes: a Room in exactly the areas shown and ticked, named as the list
/// last showed them, never a group, an area or occupants read from a note.</summary>
public sealed class PlaceRoomsTests
{
    private static JsonElement Answer(JsonArray areas) =>
        JsonDocument.Parse(new JsonObject { ["view"] = new JsonObject { ["items"] = new JsonArray(), ["enclosed_areas"] = areas } }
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

    // a square room 40 ft by 40 ft round the origin, with a 4 ft square island (a column or a shaft inside it)
    private static readonly IReadOnlyList<IReadOnlyList<P2>> Square =
    [
        [new P2(-20, -20), new P2(20, -20), new P2(20, 20), new P2(-20, 20)],
        [new P2(8, 8), new P2(12, 8), new P2(12, 12), new P2(8, 12)],
    ];

    [Fact]
    public void The_areas_are_the_workers_in_its_order_each_once_and_only_with_an_id()
    {
        var got = PlaceRooms.Read(Answer(new JsonArray(
            Area("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),
            Area("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),          // twice: once
            Area("", "L1", "Level 1", 3),                                     // no id: left out
            new JsonObject { ["level"] = "L1" },                              // no id at all
            JsonValue.Create("not an area"),
            Area("enclosed-area:L2:no-point:0.2sf", null, null, null),       // no level: kept, never offered alone
            Area("enclosed-area:L1:5,6", "L1", "Level 1", -4))));             // a figure under 0: none
        Assert.Equal([new AreaToPlace("enclosed-area:L1:1,2", "L1", "Level 1", 1734.2),
                      new AreaToPlace("enclosed-area:L2:no-point:0.2sf", null, null, null),
                      new AreaToPlace("enclosed-area:L1:5,6", "L1", "Level 1", null)], got);
        Assert.Empty(PlaceRooms.Read(JsonDocument.Parse("{\"view\": {}}").RootElement));
        Assert.Empty(PlaceRooms.Read(JsonDocument.Parse("{\"view\": {\"enclosed_areas\": 3}}").RootElement));
    }

    [Fact]
    public void Only_the_enclosed_areas_card_offers_the_button_and_only_with_an_area_on_a_level()
    {
        var areas = PlaceRooms.Read(Answer(new JsonArray(Area("a", "L1", "Level 1", 20))));
        Assert.True(PlaceRooms.Offered("enclosed_areas", areas));
        Assert.False(PlaceRooms.Offered("field:rooms[].use", areas));
        Assert.False(PlaceRooms.Offered(null, areas));
        Assert.False(PlaceRooms.Offered("enclosed_areas", []));
        Assert.False(PlaceRooms.Offered("enclosed_areas", [new AreaToPlace("a", null, null, 20)]));   // nowhere to find it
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

    [Theory]
    [InlineData("TOTAL OCCUPANT LOAD BREWERY: 12")]      // no group in brackets, no area: a total, not a room's label
    [InlineData("67 FT MAX. TRAVEL DISTANCE")]
    [InlineData("TASTING AND VENDING")]                  // a name alone: a plain note, not a label
    [InlineData("1,734 SF")]                             // an area with no name
    [InlineData("")]
    public void A_note_that_isnt_a_room_label_isnt_read_as_one(string text) =>
        Assert.False(PlaceRooms.Label(text).IsRoomLabel);

    [Theory]
    [InlineData("TASTING AND VENDING", "TASTING AND VENDING")]
    [InlineData("  Office  ", "Office")]
    [InlineData("UP", null)]
    [InlineData("OPEN TO BELOW", null)]
    [InlineData("67 FT MAX. TRAVEL DISTANCE", null)]       // a figure: never a name
    [InlineData("TASTING\rAND VENDING", null)]              // two lines: not plain
    [InlineData("THIS IS A LONG NOTE OF SIX WORDS", null)]
    public void A_plain_note_names_a_room_only_as_one_short_line_of_letters(string text, string? name) =>
        Assert.Equal(name, PlaceRooms.PlainNameOf(text));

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
        var row = PlaceRooms.Propose("a1", "L1", "Level 1", 1712.4, inside, 0, 0, false, false);
        Assert.Equal("BREWERY", row.Name);
        Assert.Equal("BREWERY (F-2) / 1,734 SF / 9 OCCUPANTS", row.Note);
        Assert.True(row.Ticked);
        Assert.Equal("From the note “BREWERY (F-2) / 1,734 SF / 9 OCCUPANTS”; it reads Group F-2, 1,734 sq ft, 9 occupants: " +
                     "to check, never written", PlaceRooms.Detail(row));
        // what placing writes: the name only (RoomChosen has no group, no area, no use)
        Assert.Equal([new RoomChosen("a1", "L1", "BREWERY")],
                     PlaceRooms.Writes([row], ["a1"], new Dictionary<string, string> { ["a1"] = "BREWERY" }));
    }

    [Fact]
    public void Two_labels_naming_different_rooms_name_neither()
    {
        PlanNote[] inside = [new("BREWERY (F-2) 1,734 SF", 0, 0), new("DELIVERIES (U) 587.5 SF", 5, 5)];
        var row = PlaceRooms.Propose("a1", "L1", "Level 1", 2300, inside, 0, 0, false, false);
        Assert.Null(row.Name);
        Assert.Null(row.Note);
        Assert.Equal(["BREWERY", "DELIVERIES"], row.Others);
        Assert.Equal("Notes inside name it “BREWERY” and “DELIVERIES”: name it yourself", PlaceRooms.Detail(row));
        Assert.True(row.Ticked);                                          // a Room is still offered, named by Revit
    }

    [Fact]
    public void A_label_wins_over_plain_notes_and_one_plain_note_alone_names_it()
    {
        var labelled = PlaceRooms.Propose("a", "L1", "Level 1", 300, [new("EXISTING", 0, 0), new("TASTING (A-2) 300 SF", 1, 1)], 0, 0, false, false);
        Assert.Equal("TASTING", labelled.Name);
        var plain = PlaceRooms.Propose("b", "L1", "Level 1", 300, [new("TASTING AND VENDING", 1, 1), new("UP", 0, 0)], 0, 0, false, false);
        Assert.Equal("TASTING AND VENDING", plain.Name);
        Assert.Equal("From the note “TASTING AND VENDING”", PlaceRooms.Detail(plain));
        var none = PlaceRooms.Propose("c", "L1", "Level 1", 300, [], 0, 0, false, false);
        Assert.Null(none.Name);
        Assert.Equal("No note inside names it: Revit's own name unless you type one", PlaceRooms.Detail(none));
    }

    /// <summary>What starts unticked: a sliver under 10 sq ft (the smallest room a code sizes, a water closet
    /// compartment, is 11.7 sq ft), an area a stair or shaft stands in, a level that isn't a story, a name Gordium reads
    /// as outdoors; each says why, and only the ticked rows are ever written.</summary>
    [Fact]
    public void Slivers_stairs_shafts_roofs_and_outdoor_names_start_unticked_and_say_why()
    {
        var sliver = PlaceRooms.Propose("s", "L1", "Level 1", 8.3, [], 0, 0, false, false);
        Assert.Equal(Unticked.Sliver, sliver.Why);
        Assert.False(sliver.Ticked);
        Assert.StartsWith("Under 10 sq ft", PlaceRooms.WhyUnticked(sliver));
        Assert.Equal(Unticked.Sliver, PlaceRooms.Propose("n", "L1", "Level 1", double.NaN, [], 0, 0, false, false).Why);
        Assert.Equal(Unticked.No, PlaceRooms.Propose("w", "L1", "Level 1", 11.7, [], 0, 0, false, false).Why);   // a WC compartment
        var stair = PlaceRooms.Propose("t", "L1", "Level 1", 180, [new("STAIR 1 (B) 180 SF", 0, 0)], 0, 0, true, false);
        Assert.Equal(Unticked.StairOrShaft, stair.Why);
        Assert.Equal("STAIR 1", stair.Name);                              // named, but placed only when ticked
        Assert.Equal(Unticked.NotAStory, PlaceRooms.Propose("r", "R", "Brewery Roof", 1151.8, [], 0, 0, false, false).Why);
        Assert.Equal(Unticked.NotAStory, PlaceRooms.Propose("p", "P", "T.O. Parapet", 75.5, [], 0, 0, false, false).Why);
        Assert.Equal(Unticked.NotAStory, PlaceRooms.Propose("m", "M", "Mezzanine", 400, [], 0, 0, false, true).Why);  // marked
        Assert.Equal(Unticked.No, PlaceRooms.Propose("f", "F", "First Floor", 400, [], 0, 0, false, false).Why);
        var deck = PlaceRooms.Propose("d", "L1", "Level 1", 200, [new("DECK", 0, 0)], 0, 0, false, false);
        Assert.Equal(Unticked.OutdoorName, deck.Why);
        Assert.Contains("as outdoors", PlaceRooms.WhyUnticked(deck));
        Assert.Null(PlaceRooms.WhyUnticked(PlaceRooms.Propose("o", "L1", "Level 1", 200, [], 0, 0, false, false)));
    }

    [Fact]
    public void Placing_writes_exactly_the_rows_shown_and_ticked_named_as_last_shown()
    {
        var a = PlaceRooms.Propose("a", "L1", "Level 1", 1712, [new("BREWERY (F-2) 1,734 SF", 0, 0)], 0, 0, false, false);
        var b = PlaceRooms.Propose("b", "L1", "Level 1", 500, [], 0, 0, false, false);
        var c = PlaceRooms.Propose("c", "L1", "Level 1", 4, [], 0, 0, false, false);
        var names = new Dictionary<string, string> { ["a"] = "  BREWHOUSE ", ["b"] = "   ", ["c"] = "CHASE" };
        Assert.Equal([new RoomChosen("a", "L1", "BREWHOUSE"), new RoomChosen("b", "L1", null)],
                     PlaceRooms.Writes([a, b, c], ["a", "b", "x"], names));      // "x" never shown: never written
        Assert.Empty(PlaceRooms.Writes([a, b, c], [], names));
        Assert.Equal([new RoomChosen("a", "L1", "BREWERY")], PlaceRooms.Writes([a, a], ["a", "a"], new Dictionary<string, string> { ["a"] = "BREWERY" }));
        Assert.Equal("Place 2 Rooms", PlaceRooms.PlaceWords(2));
        Assert.Equal("Place 1 Room", PlaceRooms.PlaceWords(1));
    }

    [Fact]
    public void The_list_is_by_level_as_the_card_sends_them_the_largest_first()
    {
        AreaToPlace[] card = [new("x", "L2", "Level 2", 1), new("y", "L1", "Level 1", 1)];
        var rows = new[]
        {
            PlaceRooms.Propose("a", "L1", "Level 1", 20, [], 0, 0, false, false),
            PlaceRooms.Propose("b", "L2", "Level 2", 30, [], 0, 0, false, false),
            PlaceRooms.Propose("c", "L1", "Level 1", 900, [], 0, 0, false, false),
            PlaceRooms.Propose("d", "L2", "Level 2", 5, [], 0, 0, false, false),
        };
        Assert.Equal(["b", "d", "c", "a"], PlaceRooms.Ordered(rows, card).Select(r => r.AreaId));
    }

    [Fact]
    public void The_words_say_what_is_written_and_what_isnt()
    {
        Assert.Contains("in the phase New Construction", PlaceRooms.Intro(21, "New Construction"));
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
