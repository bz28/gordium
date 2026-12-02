using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Confirm the readings" on the Gordium: Use card (the coordinator's item 5, 2026-12-02): the rooms whose use
/// the checker read from their Function (view.room_use_readings, model_measurement/routes/room_use.py listed), shown
/// before anything is written, and what confirming writes: exactly the readings shown and ticked, each as Gordium:
/// Use's own word, never a room the list didn't show.</summary>
public sealed class UseReadingsTests
{
    private static JsonObject Reading(string id, string name, string use, string function) => new()
    {
        ["id"] = id, ["name"] = name, ["use"] = use, ["function"] = function,
    };

    private static JsonElement Answer(params JsonNode?[] readings) =>
        JsonDocument.Parse(new JsonObject
        {
            ["view"] = new JsonObject { ["items"] = new JsonArray(), ["room_use_readings"] = new JsonArray(readings) },
        }.ToJsonString()).RootElement;

    private static JsonElement Europa() => Answer(
        Reading("k7", "Commercial Kitchen (7)", "Kitchen", "Commercial kitchen"),
        Reading("s8", "Dry Storage (8)", "Accessory storage", "Accessory storage or mechanical equipment room"),
        Reading("e9", "Employee (9)", "Other", "Business area"));

    [Fact]
    public void The_readings_are_the_workers_in_its_order_each_room_once_and_only_gordium_use_words()
    {
        var got = UseReadings.Read(Answer(
            Reading("k7", "Commercial Kitchen (7)", "Kitchen", "Commercial kitchen"),
            Reading("k7", "Commercial Kitchen (7)", "Other", "Commercial kitchen"),           // the same room twice: its first
            Reading("w1", "Warehouse", "Storage", "Warehouse"),                                 // not one of Gordium: Use's words
            Reading("", "No id", "Other", "Business area"),                                    // no id
            new JsonObject { ["id"] = "x", ["name"] = "No function", ["use"] = "Other" },       // no function
            JsonValue.Create("not a reading"),
            Reading("e9", "Employee (9)", "Other", "Business area")));
        Assert.Equal([new UseReading("k7", "Commercial Kitchen (7)", "Kitchen", "Commercial kitchen"),
                      new UseReading("e9", "Employee (9)", "Other", "Business area")], got);
        Assert.Empty(UseReadings.Read(JsonDocument.Parse("{\"view\": {}}").RootElement));      // none sent: none offered
        Assert.Empty(UseReadings.Read(JsonDocument.Parse("{\"view\": {\"room_use_readings\": 3}}").RootElement));
    }

    [Fact]
    public void Only_the_gordium_use_card_offers_the_confirm_and_only_with_readings()
    {
        var readings = UseReadings.Read(Europa());
        Assert.True(UseReadings.Offered("rooms[].use", readings));
        Assert.False(UseReadings.Offered("rooms[].function", readings));
        Assert.False(UseReadings.Offered(null, readings));
        Assert.False(UseReadings.Offered("rooms[].use", []));
        Assert.Equal("Confirm the 3 readings…", UseReadings.ButtonWords(3));
        Assert.Equal("Confirm the reading…", UseReadings.ButtonWords(1));
        Assert.Equal("Commercial Kitchen (7): Kitchen, from its Function Commercial kitchen", UseReadings.Line(readings[0]));
        Assert.Equal("Confirm 2 rooms", UseReadings.ConfirmWords(2));
    }

    /// <summary>Confirming writes exactly the readings shown and ticked: Gordium: Use, the word shown, on each room's
    /// own UniqueId, each once; a room unticked is left for the architect; an id the list never showed (a room with a
    /// stated use, Pass through Yes, a warehouse) is never written, even if named among those left out.</summary>
    [Fact]
    public void Confirming_writes_exactly_the_readings_shown_and_ticked_never_another_room()
    {
        var shown = UseReadings.Read(Europa());
        var all = UseReadings.Writes(shown, []);
        Assert.Equal(["k7", "s8", "e9"], all.Select(w => w.Element));
        Assert.All(all, w => Assert.Same(Marks.Use, w.Mark));
        Assert.All(all, w => Assert.False(w.OnType));
        Assert.Equal(["Kitchen", "Accessory storage", "Other"], all.Select(w => w.Value.Text));
        Assert.All(all, w => Assert.NotNull(RoomUses.Table.Of(w.Value.Text)));      // each a word the reader reads back
        var some = UseReadings.Writes(shown, ["s8", "warehouse", "stated-use-room"]);
        Assert.Equal(["k7", "e9"], some.Select(w => w.Element));
        Assert.Empty(UseReadings.Writes(shown, ["k7", "s8", "e9"]));
        Assert.Empty(UseReadings.Writes([], []));
        var twice = UseReadings.Writes([.. shown, shown[0]], []);
        Assert.Equal(3, twice.Count);
        // a reading whose word isn't Gordium: Use's (never sent by the worker, never read here) is never written
        Assert.Empty(UseReadings.Writes([new UseReading("x", "X", "Storage", "Warehouse")], []));
    }
}
