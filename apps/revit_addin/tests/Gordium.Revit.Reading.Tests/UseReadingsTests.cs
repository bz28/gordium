using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>"Confirm the readings" for the Gordium: Use card, on its results' pages (the coordinator's item 5, 2026-12-02): the rooms whose use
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

    /// <summary>The calm pane (an answer with check sets) lists no cards, so the Gordium: Use card's "Confirm the readings"
    /// never showed: like "Is this a stair?" (NotAStairReadings.AskedOn, ST-16), each result waiting on that card offers it
    /// on its own page, all the check's readings; a result asking anything else, or an answer sending no readings, offers
    /// nothing. Keyed on the ask's field, never on a name.</summary>
    [Fact]
    public void A_result_waiting_on_the_gordium_use_card_offers_the_confirm_on_its_own_page()
    {
        static JsonObject Asking(JsonObject item, string field)
        {
            item["asks"] = new JsonArray(new JsonObject
            {
                ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Say " + field, ["why"] = "w",
                ["elements"] = new JsonArray(), ["field"] = field,
            });
            return item;
        }
        JsonObject Answer(bool readings)
        {
            var items = new JsonArray(Asking(UxAnswers.Item("u1", "needs_review", name: "Kitchen (7) corridor"), UseReadings.Field),
                                      Asking(UxAnswers.Item("u2", "needs_review"), UseReadings.Field),
                                      Asking(UxAnswers.Item("f1", "needs_review", name: "Gordium: Use"), "rooms[].function"),
                                      UxAnswers.Item("p1", "complies"));
            var view = new JsonObject
            {
                ["items"] = items, ["summary"] = "s", ["state"] = "needs_review",
                ["groups"] = new JsonArray(UxAnswers.Group("review", ["u1", "u2", "f1"]), UxAnswers.Group("complies", ["p1"])),
            };
            if (readings)
                view["room_use_readings"] = new JsonArray(Reading("k7", "Commercial Kitchen (7)", "Kitchen", "Commercial kitchen"),
                                                          Reading("e9", "Employee (9)", "Other", "Business area"));
            return new JsonObject { ["view"] = view, ["report_error"] = null };
        }
        var model = UxAnswers.Model(UxAnswers.Parse(Answer(readings: true)));
        var views = model.Views!;
        Assert.Equal(2, model.UseReadings.Count);
        // each result whose own asks hold the Gordium: Use card: all the readings, the card's own
        Assert.Equal(2, UseReadings.AskedOn(views, "u1", model.UseReadings));
        Assert.Equal(2, UseReadings.AskedOn(views, "u2", model.UseReadings));
        Assert.All(new[] { "u1", "u2" }, id => Assert.Contains(ResultViews.CardsOf(views, id), c => UseReadings.Offered(c.Field, model.UseReadings)));
        // a result asking another field (named after the mark itself: a name never offers it), one asking nothing: none
        Assert.Equal(0, UseReadings.AskedOn(views, "f1", model.UseReadings));
        Assert.Equal(0, UseReadings.AskedOn(views, "p1", model.UseReadings));
        Assert.Equal(0, UseReadings.AskedOn(views, "no-such-row", model.UseReadings));
        // nothing read: no button on any page, though the card still asks for Gordium: Use
        var none = UxAnswers.Model(UxAnswers.Parse(Answer(readings: false)));
        Assert.Empty(none.UseReadings);
        Assert.Equal(0, UseReadings.AskedOn(none.Views!, "u1", none.UseReadings));
        Assert.Equal(0, UseReadings.AskedOn(views, "u1", []));
        Assert.Equal("pane.confirm_use_readings", UseReadings.ButtonTag);
        Assert.NotEqual(NotAStairReadings.ButtonTag, UseReadings.ButtonTag);
    }

    /// <summary>One place for the confirm, as "Is this a stair?" (#522's review round 3): the result's page carries it
    /// (DetailView, its tag the renders find), and the What to fix card no longer does (a list the calm pane never shows).</summary>
    [Fact]
    public void The_confirm_is_on_the_results_page_and_nowhere_else()
    {
        string Src(string file) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var detail = Src("DetailView.cs");
        Assert.Contains("host.UseReadingsAsked(d.Id) is > 0 and var uses", detail, StringComparison.Ordinal);
        Assert.Contains("confirm.Tag = UseReadings.ButtonTag;", detail, StringComparison.Ordinal);
        Assert.Contains("host.ConfirmUseReadings);", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("UseReadings", Src("ResultsList.cs"), StringComparison.Ordinal);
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

    /// <summary>The cold review's finding 2 (2026-12-02): the confirm shows the rooms a route may cross once confirmed
    /// (Other, Day care) apart from the end-only ones, under words saying that confirming them says the room is no
    /// corridor or lobby, which is what the reading held back on; and, where a room was read from the row for
    /// storerooms and mechanical rooms alike, that confirming counts it in the storage area (finding 4).</summary>
    [Fact]
    public void The_rooms_a_route_may_cross_once_confirmed_are_shown_apart_under_what_confirming_says()
    {
        var shown = UseReadings.Read(Europa());
        Assert.Equal(["e9"], UseReadings.MayBeCrossed(shown).Select(r => r.Id));
        Assert.Equal(["k7", "s8"], UseReadings.EndOnly(shown).Select(r => r.Id));
        Assert.Equal(shown.Count, UseReadings.MayBeCrossed(shown).Count + UseReadings.EndOnly(shown).Count);
        Assert.Contains("not a corridor or lobby", UseReadings.OtherMeans, StringComparison.Ordinal);
        Assert.Contains("untick any room people walk through to reach an exit", UseReadings.OtherMeans, StringComparison.Ordinal);
        Assert.Contains("no escape route passes through it", UseReadings.EndOnlyMeans, StringComparison.Ordinal);
        Assert.True(UseReadings.SaysMechanical(shown));                     // Dry Storage (8)'s Function is that row
        Assert.False(UseReadings.SaysMechanical(UseReadings.MayBeCrossed(shown)));
        Assert.Contains("storage area (508.2.3)", UseReadings.MechanicalMeans, StringComparison.Ordinal);
        Assert.Contains("mark its \"Gordium: Use\" Workroom", UseReadings.MechanicalMeans, StringComparison.Ordinal);   // a word
        Assert.Contains("Workroom", RoomUses.Words);                        // Gordium: Use has (round 2, finding 1)
        Assert.Contains(UseReadings.MechanicalFunction, UseReadings.MechanicalMeans, StringComparison.Ordinal);
        Assert.Contains(UseReadings.MechanicalFunction, RoomFunctions.Table.Words);   // the dropdown's own word
        var day = UseReadings.Read(Answer(Reading("d1", "Nap (1)", "Day care", "Day care")));
        Assert.Single(UseReadings.MayBeCrossed(day));
    }

    /// <summary>The cold review's finding 3: a write Revit refuses is said in the confirm's own words (Gordium: Use, and
    /// Mark for egress to bind it to Rooms), never the questions card's (Project Information, Save).</summary>
    [Fact]
    public void A_refused_write_is_said_in_the_confirms_own_words()
    {
        var none = UseReadings.NotWritten(["Room Kitchen: Gordium: Use = Kitchen (the element has no such parameter)"], 0, "RolledBack");
        Assert.StartsWith("No room use was confirmed, so nothing was checked: Room Kitchen", none, StringComparison.Ordinal);
        Assert.Contains("Mark for egress", none, StringComparison.Ordinal);
        var part = UseReadings.NotWritten(["Room B: Gordium: Use = Other (Revit refused it)"], 2, "Committed");
        // round 2 of the cold review: what was written and what wasn't, apart; the Mark for egress advice only where a
        // room has no Gordium: Use to write, never where Revit refused a write it had
        Assert.Equal("Confirmed 2 room uses (Ctrl+Z undoes it); these weren't written: Room B: Gordium: Use = Other " +
                     "(Revit refused it). Nothing was checked.", part);
        Assert.DoesNotContain("Mark for egress", part, StringComparison.Ordinal);
        Assert.Contains("Mark for egress", UseReadings.NotWritten(["Room C: Gordium: Use = Kitchen " + UseReadings.NoParameter], 1,
                                                                  "Committed"), StringComparison.Ordinal);
        foreach (var words in new[] { none, part, UseReadings.NotWritten([], 0, "Failed") })
        {
            Assert.DoesNotContain("Project Information", words, StringComparison.Ordinal);
            Assert.DoesNotContain("Save", words, StringComparison.Ordinal);
        }
        Assert.Contains("(Failed)", UseReadings.NotWritten([], 0, "Failed"), StringComparison.Ordinal);
    }

    /// <summary>Europa's live check (2026-12-07): each room's line in the confirm was a string as the box's Content, one
    /// line, cut off at the 520-wide dialog's edge ("from its Function Accessory storage or mechanical e"). Each line is
    /// a wrapping TextBlock, so the whole Function is read before it is confirmed.</summary>
    [Fact]
    public void Each_rooms_line_in_the_confirm_wraps_never_cut_off()
    {
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var at = view.IndexOf("public void ConfirmUseReadings()", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var body = view[at..view.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.DoesNotContain("Content = Reading.UseReadings.Line(r)", body, StringComparison.Ordinal);
        Assert.Contains("Content = new C.TextBlock { Text = Reading.UseReadings.Line(r), TextWrapping = W.TextWrapping.Wrap }",
                        body, StringComparison.Ordinal);
        // the list's scroller never scrolls sideways, so a wrapping line gets the dialog's width to wrap in
        Assert.DoesNotContain("HorizontalScrollBarVisibility", body, StringComparison.Ordinal);
    }
}
