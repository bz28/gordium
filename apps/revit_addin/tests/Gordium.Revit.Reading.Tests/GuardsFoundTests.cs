using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>
/// The guards found (2026-12-14, as the stairs found of 2026-12-08: no real permit model's guards were read, each for
/// want of the architect's tick "these are all the guards and handrails" or beside what keeps the stairs from being
/// all). Each railing on no stair that nothing says may be a guard along a stair is read without the tick
/// (<c>guards_found</c>), measured as any; the list of the building's guards (<c>guards</c>) is still sent only on the
/// tick with nothing that could hide one, so nothing reads "no guards", and the measuring adds a part for the guards
/// the model may leave out. The guard rules are over open sides, for which a guard only stands in (words): never a pass.
/// </summary>
public sealed class GuardsFoundTests
{
    private const string Loft = "4_loft";

    private static InteriorReadResult Read(FakeHouse h) => InteriorReader.Read(h.Model());

    private static string[] Ids(InteriorReadResult r) =>
        [.. (r.Interior["guards_found"] as JsonArray ?? []).Select(g => g!["id"]!.GetValue<string>()).Order(StringComparer.Ordinal)];

    [Fact]
    public void Without_the_tick_the_guard_drawn_is_read_as_found_never_as_all()
    {
        var ticked = Read(FakeHouse.Draw(Loft));
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        var read = Read(house);
        Assert.Null(read.Interior["guards"]);                                     // never the building's guards
        var found = read.Interior["guards_found"]!.AsArray();
        // the guard exactly as read with the tick (the same reading, only not known to be all): house 4's loft guard,
        // 3 ft over its 9 ft walking surface as drawn (DoorGuardTests worked it by hand)
        Assert.Equal(ticked.Interior["guards"]!.ToJsonString(), found.ToJsonString());
        Assert.Equal(9.0, found.Single()!["walking_surface"]!.GetValue<double>(), 9);
        Assert.Equal(12.0, found.Single()!["top"]!.GetValue<double>(), 9);
        Assert.Equal(1, read.GuardsFound);
        var why = Assert.Single(read.GuardsNotRead);
        Assert.StartsWith(Marks.AllGuards.Name + " is not set on Project Information", why, StringComparison.Ordinal);
        Assert.Equal(why, Assert.Single(read.Interior["guards_not_complete"]!.AsArray())!.GetValue<string>());
        Assert.Contains("Guards: 1 railing found and read as guards, but not known to be every guard", ResultText.InsideWords(read),
                        StringComparison.Ordinal);
        // the measuring: the guard found, and the guards the model may leave out (never "guards not read")
        Assert.Contains(InteriorTests.Problems(house, read), p => p.Contains("guards the model may leave out", StringComparison.Ordinal));
        Assert.DoesNotContain(InteriorTests.Problems(house, read), p => p.Contains("guard not read", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_tick_and_nothing_hiding_one_the_guards_are_all_as_before()
    {
        var read = Read(FakeHouse.Draw(Loft));
        Assert.NotNull(read.Interior["guards"]);
        Assert.Null(read.Interior["guards_found"]);
        Assert.Null(read.Interior["guards_not_complete"]);
        Assert.Equal(0, read.GuardsFound);
    }

    [Fact]
    public void Beside_a_stair_blocker_far_away_the_guard_drawn_is_found_only()
    {
        // something that may be a stair the reader doesn't walk keeps the guards from being all; 50 ft from the guard it
        // never keeps the guard from being found
        var house = FakeHouse.Draw(Loft);
        var at = house.Railings!.Single(r => r.Host is null).Path[0].Start;
        house.StairCandidates.Add(new("ip", "OST_GenericModel", "Hand stair", "an in-place family",
                                      Box: new RevitBox(new Xyz(at.X + 50, at.Y + 50, at.Z), new Xyz(at.X + 53, at.Y + 60, at.Z + 9))));
        var read = Read(house);
        Assert.Null(read.Interior["guards"]);
        Assert.Single(read.Interior["guards_found"]!.AsArray());
        Assert.Contains(read.Interior["guards_not_complete"]!.AsArray(), w => w!.GetValue<string>().Contains("\"Hand stair\"", StringComparison.Ordinal));
    }

    [Fact]
    public void A_railing_beside_what_may_be_a_stair_drawn_by_hand_is_never_found()
    {
        // review round 1: a railing along an in-place, DirectShape or generic "stair" has no Revit run to be near: held
        // back within 1 ft of its box, and wherever it is when its box isn't known
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        var at = house.Railings!.Single(r => r.Host is null).Path[0].Start;
        // its box's near side 6 in from the guard's start, from 9 ft below it to its height: a stair up to it
        house.StairCandidates.Add(new("ds", "OST_GenericModel", "Stair by hand", "a DirectShape",
                                      Box: new RevitBox(new Xyz(at.X + 0.5, at.Y + 0.5, at.Z - 9), new Xyz(at.X + 3.5, at.Y + 10, at.Z))));
        Assert.Null(Read(house).Interior["guards_found"]);
        house.StairCandidates[^1] = house.StairCandidates[^1] with { Box = null };
        Assert.Null(Read(house).Interior["guards_found"]);
        // a ramp (the live eval, Auburn: a "Handrail - Pipe" on a ramp): a railing hosted on it, or near its box, or any
        // where the ramps couldn't be read, is never found; a ramp 50 ft off keeps nothing from being found
        InteriorReadResult WithRamp(Func<FakeHouse, RampRecord?> ramp, Action<FakeHouse>? also = null)
        {
            var h = FakeHouse.Draw(Loft);
            h.ProjectMarks.Remove(Marks.AllGuards.Guid);
            if (ramp(h) is { } m)
                h.Ramps!.Add(m);
            also?.Invoke(h);
            return Read(h);
        }
        RevitBox Off(double dx, double dy) => new(new Xyz(at.X + dx, at.Y + dy, at.Z - 3), new Xyz(at.X + dx + 4, at.Y + dy + 12, at.Z));
        Assert.Null(WithRamp(_ => new RampRecord("ramp-1", "Ramp", Box: Off(0.5, 0.5))).Interior["guards_found"]);
        Assert.Null(WithRamp(_ => new RampRecord("ramp-1", "Ramp")).Interior["guards_found"]);                  // no box
        Assert.Null(WithRamp(_ => null, h => h.Ramps = null).Interior["guards_found"]);                           // not read
        Assert.Null(WithRamp(_ => new RampRecord("ramp-1", "Ramp", Box: Off(50, 50)),
                             h => h.SetRailing(h.Railings!.Single(x => x.Host is null).UniqueId, x => x with { Host = "ramp-1" })).Interior["guards_found"]);
        Assert.Single(WithRamp(_ => new RampRecord("ramp-1", "Ramp", Box: Off(50, 50))).Interior["guards_found"]!.AsArray());
        // a Revit stair with no run to measure from (neither made of components nor sketched): none found either
        var unrun = FakeHouse.Draw(Loft);
        unrun.ProjectMarks.Remove(Marks.AllGuards.Guid);
        unrun.Stairs[0] = unrun.Stairs[0] with { IsByComponent = false, Sketched = false };
        Assert.Null(Read(unrun).Interior["guards_found"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_railing_on_no_stair_near_a_run_is_never_found_with_the_stairs_all_or_found_only(bool stairsTicked)
    {
        // a railing beside a flight can't be told from a guard along it (not read yet): never found, only listed why
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        if (!stairsTicked)
            house.ProjectMarks.Remove(Marks.AllStairs.Guid);                      // the loft stair found only
        var st = house.StairDrawing("ls");
        // half a foot off the stair's side, along its first 3 ft: within NearRun (1 ft) of the run
        var part = new RailingPart("free-top", RailingPartKind.TopRail, [house.StairBox(st, 0, 3, -0.6, -0.5, 3, 3.1)]);
        var (x0, y0) = FakeHouse.StairAt(st, 0, -0.55);
        var (x1, y1) = FakeHouse.StairAt(st, 3, -0.55);
        house.Railings!.Add(new RailingRecord
        {
            UniqueId = "free", Name = "Free-standing rail", Path = [new PathCurve(house.Fake.Place(x0, y0, 0), house.Fake.Place(x1, y1, 0), true)],
            BaseLevelElevation = 0, BaseOffset = 0, Parts = [new("free", RailingPartKind.Railing, []), part], Near = [],
        });
        var read = Read(house);
        Assert.Equal(stairsTicked, read.Interior["stairs"] is not null);
        Assert.Null(read.Interior["guards"]);
        var loft = Read(FakeHouse.Draw(Loft)).Interior["guards"]!.AsArray().Single()!["id"]!.GetValue<string>();
        Assert.Equal([loft], Ids(read));                                          // the loft guard, never the free rail
        Assert.Contains(read.GuardsNotRead, w => w.Contains("Railing \"Free-standing rail\"", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_stairs_found_only_the_guards_are_found_never_all_and_say_why_from_the_flights_read()
    {
        // review round 1: the guards ticked as all, the stairs found only (their tick not set, nothing blocking), the
        // loft stair's railing beside its wall: the guards' list is never sent as all (a guard along a stair not drawn
        // as one may be missing), and why is said from the flights read, never "the stairs aren't read"
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        var read = Read(house);
        Assert.NotNull(read.Interior["stairs_found"]);
        Assert.Null(read.Interior["guards"]);
        Assert.Single(read.Interior["guards_found"]!.AsArray());
        Assert.Equal([InteriorReader.StairsFoundOnly], read.GuardsNotRead);
        Assert.DoesNotContain(read.GuardsNotRead, w => w.Contains("the stairs aren't read", StringComparison.Ordinal));
        Assert.Equal(InteriorReader.StairsFoundOnly, Assert.Single(read.Interior["guards_not_complete"]!.AsArray())!.GetValue<string>());
    }

    [Fact]
    public void With_no_stair_found_and_none_not_stated_the_reasons_never_say_stairs_were_found()
    {
        // review round 2: the loft with its stair and the stair's railing taken out, no tick for the stairs or the
        // guards, "no stairs" not stated: the loft guard is found, and why the guards may not be all says no stair is
        // found, never "the stairs are found only"
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllStairs.Guid);
        house.ProjectMarks.Remove(Marks.NoStairs.Guid);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        house.Stairs.Clear();
        house.Railings!.RemoveAll(r => r.Host is not null);
        var read = Read(house);
        Assert.Null(read.Interior["stairs_found"]);
        Assert.Single(read.Interior["guards_found"]!.AsArray());
        Assert.Contains(InteriorReader.StairsNotAll, read.GuardsNotRead);
        Assert.DoesNotContain(InteriorReader.StairsFoundOnly, read.GuardsNotRead);
    }

    [Fact]
    public void Beside_a_link_or_model_the_reader_cant_see_into_no_railing_is_found_and_a_closed_workset_is_said()
    {
        // review round 2: a stair in a link not loaded, a link whose extent isn't known, or a coordination model may
        // stand anywhere, so no railing is found; a closed workset is said in the reasons, the guards still found
        InteriorReadResult With(Action<FakeHouse> change)
        {
            var house = FakeHouse.Draw(Loft);
            house.ProjectMarks.Remove(Marks.AllGuards.Guid);
            change(house);
            return Read(house);
        }
        Assert.Null(With(h => h.Links.Add(new InteriorLink("link-1", "Stairs.rvt", false, null, 0, 0, false))).Interior["guards_found"]);
        Assert.Null(With(h => h.Links.Add(new InteriorLink("link-1", "Stairs.rvt", true, null, 0, 0, false, Stairs: 1))).Interior["guards_found"]);
        Assert.Null(With(h => h.CoordinationModels = 1).Interior["guards_found"]);
        // a loaded link far from the guard, holding links of its own, whose extent isn't known (review round 4); the
        // same link holding none keeps nothing from being found
        var far = new RevitBox(new Xyz(500, 500, 0), new Xyz(510, 510, 10));
        Assert.Null(With(h => h.Links.Add(new InteriorLink("link-1", "Site.rvt", true, far, 0, 0, true))).Interior["guards_found"]);
        Assert.Single(With(h => h.Links.Add(new InteriorLink("link-1", "Site.rvt", true, far, 0, 0, false))).Interior["guards_found"]!.AsArray());
        var closed = With(h => h.Worksets.Add(new WorksetRecord("w9", "Stair core", false)));
        Assert.Single(closed.Interior["guards_found"]!.AsArray());
        Assert.Contains(closed.Interior["guards_not_complete"]!.AsArray(), w => w!.GetValue<string>().Contains("Workset \"Stair core\" is closed", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_stairs_not_read_no_railing_is_found()
    {
        // "no stairs" ticked beside a stair drawn: the stairs aren't read, so whether a railing stands beside one isn't
        // known, and none is found; and with the stairs or the railings not readable at all, none either
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        house.ProjectMarks[Marks.NoStairs.Guid] = new(true, 1);
        var read = Read(house);
        Assert.Null(read.Interior["stairs"]);
        Assert.Null(read.Interior["stairs_found"]);
        Assert.Null(read.Interior["guards_found"]);
        Assert.Contains(read.GuardsNotRead, w => w.Contains("the stairs aren't read", StringComparison.Ordinal));
        var unread = FakeHouse.Draw(Loft);
        unread.ProjectMarks.Remove(Marks.AllGuards.Guid);
        var model = unread.Model();
        Assert.Null(InteriorReader.Read(model with { Interior = model.Interior! with { Stairs = null } }).Interior["guards_found"]);
        unread.Railings = null;
        Assert.Null(Read(unread).Interior["guards_found"]);
    }

    [Fact]
    public void No_guard_drawn_sends_nothing_found_never_none()
    {
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        house.Railings!.RemoveAll(r => r.Host is null);
        var read = Read(house);
        Assert.Null(read.Interior["guards"]);
        Assert.Null(read.Interior["guards_found"]);                              // never guards_found: []
    }

    [Fact]
    public void Stated_none_beside_a_guard_drawn_sends_nothing_found()
    {
        // "This house has no guards" Yes with a railing drawn on no stair: the two disagree, so neither is taken
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks[Marks.NoGuards.Guid] = new(true, 1);
        var read = Read(house);
        Assert.Null(read.Interior["guards"]);
        Assert.Null(read.Interior["guards_found"]);
    }

    [Fact]
    public void The_marking_list_says_the_guards_found_are_read()
    {
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        house.ProjectMarks[Marks.NoGuards.Guid] = new(true, 0);                  // No
        var lines = MarkingList.Build(house.Model()).HasNoneLines;
        Assert.Contains(lines, l => l.StartsWith($"{Marks.NoGuards.Name}: No (on Project Information): not stated as none, so " +
                                                 "1 railing is found and read as guards, not known to be every guard (", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("no guards are read for egress", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_finished_phases_guards_are_found_never_a_demolished_one()
    {
        // the phase rule (#459) with the guards found: an existing guard taken out in New Construction is never found
        var house = FakeHouse.Draw(Loft);
        house.ProjectMarks.Remove(Marks.AllGuards.Guid);
        var before = Ids(Read(house));
        var railings = house.Railings!;
        var guard = railings.Single(r => r.Host is null);
        railings.Add(guard with { UniqueId = "guard-old", PhaseDemolished = FakeHouse.LastPhase });
        railings.Add(guard with { UniqueId = "guard-kept" });
        var read = InteriorReader.Read(house.Model() with { PhaseChecked = FakeHouse.LastPhase, PhaseBuiltLast = FakeHouse.LastPhase });
        Assert.Equal([.. before.Append("guard-kept").Order(StringComparer.Ordinal)], Ids(read));   // never guard-old
        Assert.Equal(before.Length + 1, read.GuardsFound);
    }
}
