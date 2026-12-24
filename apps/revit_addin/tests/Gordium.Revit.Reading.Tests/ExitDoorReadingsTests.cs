using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-98: a stair's door straight outside, read by the check but not marked, is suggested on the Setup's Exits
/// line as "Exterior door at discharge" and written only by Accept. The add-in writes "Not an exit" as a blank, so an
/// unmarked door may be one the architect refused: never sent by itself, never suggested over any word the mark holds or
/// over the architect's own contrary note.</summary>
public sealed class ExitDoorReadingsTests
{
    private const string Why = "D22 leads straight outside from Stair 1's floor on Level 1, the lowest level";

    private static MarkedElement Door(string id, string? exit = null, string? comments = null) => new()
    {
        UniqueId = id, BuiltInCategory = Marks.Doors, Name = "Single-Flush", Family = "Single-Flush", Number = id.ToUpperInvariant(),
        LevelName = "Level 1", TypeUniqueId = "type-door", TypeWidth = 3, TypeHeight = 7, Comments = comments,
        Instance = exit is null ? [] : new Dictionary<Guid, MarkValue> { [Marks.Exit.Guid] = new MarkValue(true, Text: exit) },
    };

    private static ChecklistLine Exits(IReadOnlyDictionary<string, string>? read, params MarkedElement[] doors)
    {
        var model = new RevitModel { Document = "flats", Marked = [.. doors], ProjectMarks = new Dictionary<Guid, MarkValue>() };
        return SetupChecklist.Build(model, [], "building", routes: true, exitDoorReadings: read).Single(l => l.Key == "exit");
    }

    [Fact]
    public void The_answers_readings_are_read_by_door_and_anything_else_is_left_out()
    {
        using var json = System.Text.Json.JsonDocument.Parse(
            """{"exit_door_readings": {"d22": "why", "d23": 3, "": "no id", "d24": ""}}""");
        var read = ExitDoorReadings.Read(json.RootElement);
        Assert.Equal(["d22"], read.Keys);
        Assert.Equal("why", read["d22"]);
        using var none = System.Text.Json.JsonDocument.Parse("""{"exit_door_readings": ["d22"]}""");
        Assert.Empty(ExitDoorReadings.Read(none.RootElement));
        using var older = System.Text.Json.JsonDocument.Parse("""{"sections": []}""");
        Assert.Empty(ExitDoorReadings.Read(older.RootElement));
    }

    [Fact]
    public void A_door_read_is_suggested_exterior_door_at_discharge_with_its_reason_and_written_only_by_accept()
    {
        var line = Exits(new Dictionary<string, string> { ["d22"] = Why }, Door("d22"), Door("d23"));
        var s = Assert.Single(line.Suggestions);
        Assert.Equal(("d22", "Exterior door at discharge"), (s.Element, s.Value.Text));
        Assert.Contains(Why, s.Basis, StringComparison.Ordinal);
        Assert.StartsWith("the last check's reading: ", s.Basis, StringComparison.Ordinal);   // never as if read now (round 1)
        Assert.Equal(ExitKinds.Discharge, ExitKinds.Table.Of(s.Value.Text));        // the word the checker reads
        var draft = new SetupDraft();
        var box = PickLists.Of(line, draft).Boxes.Single(b => b.Id == "d22");
        Assert.True(box is { Shown: "Exterior door at discharge", Pending: true, Mine: false });
        Assert.Empty(PickLists.Writes(line, draft));                                // Save never writes a suggestion
        Assert.Equal(1, PickLists.Of(line, draft).NotAnswered);                     // it waits for the click
    }

    [Fact]
    public void A_door_out_offered_keeps_the_exits_line_needing_the_architect_though_other_exits_are_marked()
    {
        // GOD-98's live Revit check: 7 exits marked, D22 offered, and step 3 filed Exits under "All set" (reading unseen)
        var read = new Dictionary<string, string> { ["d22"] = Why };
        var offered = Exits(read, Door("d22"), Door("d05", exit: "Exterior door at discharge"));
        Assert.Single(offered.Suggestions);
        Assert.False(offered.Done);
        // nothing offered (none read, or the door now marked): marked exits make the line done, as before
        Assert.True(Exits(null, Door("d22"), Door("d05", exit: "Exterior door at discharge")).Done);
        Assert.True(Exits(read, Door("d22", exit: "Exterior door at discharge"), Door("d05", exit: "Exterior door at discharge")).Done);
        Assert.False(Exits(null, Door("d22"), Door("d05")).Done);                    // no exit marked: never done
    }

    [Fact]
    public void The_exits_card_says_a_door_out_waits_to_be_confirmed_and_stops_once_the_architect_picks()
    {
        // review of the live check's fix: the card read "Exits: 1 door marked as an exit", as if finished
        var line = Exits(new Dictionary<string, string> { ["d22"] = Why }, Door("d22"), Door("d05", exit: "Exterior door at discharge"));
        var screen = new SetupScreen("building", [], [line], [], []);
        Assert.StartsWith("Exits: 1 door marked as an exit · 1 suggested", ListPages.CardLine(screen, null, line), StringComparison.Ordinal);
        var draft = new SetupDraft();
        draft.Pick(Marks.Exit, "d22", line.Picks.Single(e => e.Id == "d22").Name, PickLists.NotAnExit);
        Assert.DoesNotContain("suggested", ListPages.CardLine(screen, draft, line), StringComparison.Ordinal);
        var none = Exits(null, Door("d22"), Door("d05", exit: "Exterior door at discharge"));
        Assert.DoesNotContain("suggested", ListPages.CardLine(new SetupScreen("building", [], [none], [], []), null, none), StringComparison.Ordinal);
    }

    [Fact]
    public void Never_suggested_over_a_word_the_mark_holds_or_the_architects_contrary_note()
    {
        var read = new Dictionary<string, string> { ["a"] = Why, ["b"] = Why, ["c"] = Why, ["d"] = Why };
        var line = Exits(read, Door("a", exit: "Exit stair enclosure"), Door("b", exit: "Fire door"),
                         Door("c", comments: "NOT EGRESS"), Door("d", exit: "Exterior door at discharge"));
        Assert.Empty(line.Suggestions);
    }

    [Fact]
    public void A_door_the_check_didnt_read_or_no_reading_at_all_suggests_nothing()
    {
        Assert.Empty(Exits(null, Door("d22")).Suggestions);
        Assert.Empty(Exits(new Dictionary<string, string>(), Door("d22")).Suggestions);
        Assert.Empty(Exits(new Dictionary<string, string> { ["elsewhere"] = Why }, Door("d22")).Suggestions);
    }

    [Fact]
    public void The_architects_not_an_exit_pick_overrides_the_suggestion_and_writes_nothing_over_a_blank()
    {
        var line = Exits(new Dictionary<string, string> { ["d22"] = Why }, Door("d22"));
        var draft = new SetupDraft();
        draft.Pick(Marks.Exit, "d22", line.Picks.Single(p => p.Id == "d22").Name, PickLists.NotAnExit);
        var box = PickLists.Of(line, draft).Boxes.Single(b => b.Id == "d22");
        Assert.True(box is { Shown: PickLists.NotAnExit, Pending: false, Mine: true });
        Assert.Empty(PickLists.Writes(line, draft));                                // blank already: not an exit
    }

    [Fact]
    public void No_accept_writes_the_suggestion_over_the_architects_not_an_exit()
    {
        // review round 1 (two skeptics): the pick writes nothing over a blank, so the page's Accept didn't see it and
        // wrote "Exterior door at discharge" over the architect's refusal; any pick now answers the door
        var line = Exits(new Dictionary<string, string> { ["d22"] = Why, ["d23"] = Why }, Door("d22"), Door("d23"));
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.Pick(Marks.Exit, "d22", line.Picks.Single(p => p.Id == "d22").Name, PickLists.NotAnExit);
        Assert.Equal(["d23"], ListPages.NotAnswered(screen, draft, "exit", line.Suggestions).Select(s => s.Element));
        var writes = ListPages.AcceptWrites(screen, draft, "exit", line.Suggestions);
        Assert.DoesNotContain(writes, w => w.Element == "d22");
        Assert.Equal(["d23"], writes.Select(w => w.Element));
        Assert.True(draft.HasPick(Marks.Exit, "d22") && !draft.HasPick(Marks.Exit, "d23"));
        // the card's own Accept takes none the architect picked either
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("SetupWrites.Accept([.. accepted.Where(s => !ListPages.PickedOn(Screen(), Draft, s))])", flow, StringComparison.Ordinal);
        Assert.True(ListPages.PickedOn(screen, draft, line.Suggestions.Single(x => x.Element == "d22")));
        Assert.False(ListPages.PickedOn(screen, draft, line.Suggestions.Single(x => x.Element == "d23")));
        // the flow keeps each Exit pick's refusal and suggests only the doors not refused (ExitRefusals, tested below)
        Assert.Contains("ExitPicked(_doc, id, word);", flow, StringComparison.Ordinal);
        Assert.Contains("_doc is null ? null : ExitDoorsOffered(_doc));", flow, StringComparison.Ordinal);
        Assert.Contains("Refused.Offered(Key(doc), ExitDoors.TryGetValue(Key(doc), out var outs) ? outs.Offered(CheckProjectCommand.ReadingsContext(doc)) : null)", flow, StringComparison.Ordinal);
    }

    /// <summary>The merge review of #585 and #607 (two skeptics): the doors out were kept until the next check whatever
    /// changed, and on a workshared project or one with links, where the readings of none are never offered; a stair
    /// moved or the ground regraded since, Accept could write a mark the check had read on another model. Held as the
    /// readings of none are now. Fails on revert.</summary>
    [Fact]
    public void The_doors_out_are_offered_only_on_the_model_they_were_read_on()
    {
        var doors = new Dictionary<string, string>(StringComparer.Ordinal) { ["d22"] = "Stair 1's door straight out" };
        var held = new ExitDoorsHeld(doors, "ctx-a");
        Assert.Same(doors, held.Offered("ctx-a"));
        Assert.Null(held.Offered("ctx-b"));                     // a design option switched, a link loaded since
        Assert.Null(held.Offered(null));                        // a workshared project, one with links: never
        Assert.Null(new ExitDoorsHeld(doors, null).Offered(null));
        // a change that changes the check drops them (a Setup Save or Accept among them); the pane's own marks writes don't
        Assert.Null(ExitDoorsHeld.AfterChange(held, ["Move"], committed: true));
        Assert.Null(ExitDoorsHeld.AfterChange(held, [ResultRows.OwnTransactions.First()], committed: false));
        Assert.Same(held, ExitDoorsHeld.AfterChange(held, [ResultRows.OwnTransactions.First()], committed: true));
        // the flow holds them so: stored only with a context, dropped by a change and by a change it can't follow
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("if (exitDoors is { Count: > 0 } && readingsContext is not null)\n            ExitDoors[Key(doc)] = new ExitDoorsHeld(exitDoors, readingsContext);", flow, StringComparison.Ordinal);
        Assert.Contains("if (ExitDoors.TryGetValue(key, out var outs) && ExitDoorsHeld.AfterChange(outs, transactions, committed) is null)\n            ExitDoors.Remove(key);", flow, StringComparison.Ordinal);
        Assert.Contains("ExitDoors.Clear();", flow, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refusal_outlives_the_saves_that_forget_the_pick_until_the_architect_takes_it_back()
    {
        // round 1: a Save forgets the pick (it writes nothing over a blank), so the refusal is kept apart, by project
        var refusals = new ExitRefusals();
        var read = new Dictionary<string, string> { ["d22"] = Why, ["d23"] = Why };
        Assert.Same(read, refusals.Offered("p1", read));                            // nothing refused: as read
        refusals.Picked("p1", "d22", PickLists.NotAnExit);
        Assert.Equal(["d23"], refusals.Offered("p1", read)!.Keys);                  // the refused door never offered
        Assert.Equal(["d22", "d23"], refusals.Offered("p2", read)!.Keys.Order());   // another project's own
        // the line built from what is offered: no suggestion on the refused door, the other still suggested
        var line = Exits(refusals.Offered("p1", read), Door("d22"), Door("d23"));
        Assert.Equal(["d23"], line.Suggestions.Select(x => x.Element));
        refusals.Picked("p1", "d22", "Exit stair enclosure");                       // another word picked: ends it
        Assert.Equal(["d22", "d23"], refusals.Offered("p1", read)!.Keys.Order());
        refusals.Picked("p1", "d23", PickLists.NotAnExit);
        refusals.Picked("p1", "d23", null);                                         // the pick taken back: ends it
        Assert.Equal(2, refusals.Offered("p1", read)!.Count);
        Assert.Null(refusals.Offered("p1", null));
    }

    [Fact]
    public void A_pick_made_under_an_old_name_is_matched_alike_by_both_accepts()
    {
        // round 4: the page's Accept matched a pick by name, the card's didn't; both now match it as the box shows it
        var line = Exits(new Dictionary<string, string> { ["d22"] = Why }, Door("d22"));
        var screen = new SetupScreen("building", [], [line], [], []);
        var draft = new SetupDraft();
        draft.Pick(Marks.Exit, "d22", "an old name", PickLists.NotAnExit);       // picked before a rename
        var s = line.Suggestions.Single();
        Assert.False(PickLists.Of(line, draft).Boxes.Single().Mine);              // the box no longer shows the pick
        Assert.False(ListPages.PickedOn(screen, draft, s));                       // the card's Accept takes it
        Assert.Equal(["d22"], ListPages.NotAnswered(screen, draft, "exit", line.Suggestions).Select(x => x.Element));
        draft.Pick(Marks.Exit, "d22", line.Picks.Single().Name, PickLists.NotAnExit);   // picked under its name
        Assert.True(ListPages.PickedOn(screen, draft, s));
        Assert.Empty(ListPages.NotAnswered(screen, draft, "exit", line.Suggestions));
    }
}
