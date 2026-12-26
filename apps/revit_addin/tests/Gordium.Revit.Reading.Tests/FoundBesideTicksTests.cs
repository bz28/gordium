using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Linear GOD-82 (under GOD-125, "Setup: No is always a deliberate choice"): step 4 asked "These are all the
/// stairs" and "These are all the guards and handrails" with nothing beside them, so a Yes or a No was given blind.
/// Beside each tick the form now lists what Gordium found, by level, bottom up, each with Show; the railings on a stair
/// (handrails, or guards along it) apart from the other railings (guards). The tick stays blank until the architect
/// clicks it.</summary>
public sealed class FoundBesideTicksTests
{
    private static DrawnFeature Stair(string id, string? level, double? elevation, string name = "Stair") =>
        new(NoneTicksDrawn.Stair, id, name, "Stairs") { Level = level, LevelElevation = elevation };

    private static DrawnFeature Railing(string kind, string id, string? level, double? elevation) =>
        new(kind, id, kind == NoneTicksDrawn.Guard ? "Guard 42\"" : "Handrail - Pipe", "Railings") { Level = level, LevelElevation = elevation };

    private static RevitModel Model(IReadOnlyList<DrawnFeature>? drawn, Dictionary<Guid, MarkValue>? project = null) =>
        new()
        {
            Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress,
            StairsAndRailings = drawn,
        };

    // the twelve-unit's shape: a stair on Level 1 and Level 2 (listed out of order), a guard on Level 3, handrails on the
    // stairs, and one stair demolished (never listed: not in the design checked)
    private static readonly DrawnFeature[] Drawn =
    [
        Stair("s2", "Level 2", 10, "Stair B"),
        Stair("s1", "Level 1", 0, "Stair A"),
        Stair("s3", "Level 1", 0, "Stair C"),
        Stair("gone", "Level 1", 0, "Old stair") with { PhaseDemolished = "p1" },
        Stair("fam", null, null, "Spiral stair family") with { NotRevit = true },
        Stair("up", "Level 1", 0, "Stair D") with { Multistory = true, TopLevel = "Level 4" },
        Stair("up2", "Level 2", 10, "Stair E") with { Multistory = true },
        Railing(NoneTicksDrawn.Guard, "g1", "Level 3", 20),
        Railing(NoneTicksDrawn.StairRailing, "h1", "Level 1", 0),
        Railing(NoneTicksDrawn.StairRailing, "h2", "Level 2", 10),
        Railing(NoneTicksDrawn.UnreadRailing, "inplace", "Level 2", 10) with { NotRevit = true },
    ];

    private static MoreFact Fact(RevitModel model, MarkDefinition tick, SetupDraft? draft = null)
    {
        draft ??= new SetupDraft();
        return MoreFacts.Asked(SetupScreen.Build(model, [], null, draft), draft).Facts.Single(f => f.Field.Mark == tick);
    }

    [Fact]
    public void The_stairs_found_are_listed_beside_their_tick_by_level_bottom_up()
    {
        var model = Model(Drawn) with { Phases = ["p1"] };
        var found = Fact(model, Marks.AllStairs).Found;
        Assert.NotNull(found);
        var stairs = Assert.Single(found!.Groups);
        Assert.Equal(FoundBesideTicks.StairsHeading, stairs.Heading);
        // Level 1, then Level 2, then the stair whose level wasn't read; the demolished one left out
        Assert.Equal(["Level 1", "Level 2", FoundBesideTicks.NoLevel], stairs.Levels.Select(l => l.Level));
        Assert.Equal(["s1", "s3", "up"], stairs.Levels[0].Elements.Select(e => e.UniqueId));
        Assert.DoesNotContain("gone", stairs.Levels.SelectMany(l => l.Elements).Select(e => e.UniqueId));
        Assert.Equal(6, found.Count);
        // the family stair is listed, said not measured (the stair read takes Revit Stairs only)
        Assert.True(stairs.Levels[2].Elements.Single().NotRead);
        Assert.Equal("Spiral stair family (not a Revit stair: not measured)", FoundBesideTicks.Line(stairs.Levels[2].Elements.Single(), stairs.Levels[2], stair: true));
        // a multistory stair says the levels it repeats to, so the upper levels never look stairless, and that its
        // copies aren't measured (the stair read's blockers); a stair of one storey says neither
        Assert.Equal("Stair D (repeats Level 1 to Level 4: its copies aren't measured yet)", FoundBesideTicks.Line(stairs.Levels[0].Elements[2], stairs.Levels[0], stair: true));
        Assert.Equal("Stair A", FoundBesideTicks.Line(stairs.Levels[0].Elements[0], stairs.Levels[0], stair: true));
        // one whose reach wasn't read: still said multistory, its copies not measured
        Assert.Equal("Stair E (a multistory stair: its copies aren't measured yet)", FoundBesideTicks.Line(stairs.Levels[1].Elements[1], stairs.Levels[1], stair: true));
        Assert.Equal("Gordium found 6 stairs: 3 on Level 1, 2 on Level 2, 1 with no level read.", FoundBesideTicks.Words(found));
        // each level's Show all selects exactly that level's stairs, as FoundPanel builds it
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("[.. level.Elements.Select(e => e.UniqueId)]", step, StringComparison.Ordinal);
        Assert.Equal(["s2", "up2"], stairs.Levels[1].Elements.Select(e => e.UniqueId));
    }

    [Fact]
    public void The_railings_on_a_stair_are_listed_apart_from_the_others()
    {
        var found = Fact(Model(Drawn), Marks.AllGuards).Found;
        Assert.NotNull(found);
        // named by where they are, as the checker reads them: a railing on a stair may be its handrail or a guard along it
        Assert.Equal([FoundBesideTicks.OnStairHeading, FoundBesideTicks.OtherHeading, FoundBesideTicks.UnreadHeading], found!.Groups.Select(g => g.Heading));
        Assert.Equal(["Level 1", "Level 2"], found.Groups[0].Levels.Select(l => l.Level));
        Assert.Equal(["g1"], found.Groups[1].Levels.SelectMany(l => l.Elements).Select(e => e.UniqueId));
        Assert.Equal("Gordium found 2 railings on a stair and 1 other railing, and 1 railing it doesn't measure.", FoundBesideTicks.Words(found));
        // an in-place or family railing is listed apart (never headed as a guard: review round 2), said not measured,
        // and never counted as a guard
        var inplace = found.Groups[2].Levels[0];
        // a railing on a multistory stair says so, never that it is one (review round 7)
        var onLevel = new FoundLevel("Level 1", []);
        Assert.Equal("Handrail (on a multistory stair: its copies aren't measured yet)",
                     FoundBesideTicks.Line(new FoundElement("r", "Handrail", Multistory: true), onLevel, stair: false));
        Assert.Equal("Handrail (repeats Level 1 to Level 4: its copies aren't measured yet)",
                     FoundBesideTicks.Line(new FoundElement("r", "Handrail", TopLevel: "Level 4", Multistory: true), onLevel, stair: false));
        Assert.Equal("Handrail - Pipe (not a Revit railing: not measured)", FoundBesideTicks.Line(inplace.Elements.Single(), inplace, stair: false));
        Assert.Equal(1, NoneTicksDrawn.Of(Model(Drawn))[Marks.NoGuards.Guid]);
        // a railing on a stair is never counted as a guard on no stair: with only those drawn, "no guards" is still asked
        var handrailsOnly = Model([Stair("s1", "Level 1", 0), Railing(NoneTicksDrawn.StairRailing, "h1", "Level 1", 0)]);
        Assert.Equal(0, NoneTicksDrawn.Of(handrailsOnly)[Marks.NoGuards.Guid]);
        Assert.Contains(MoreFacts.Asked(SetupScreen.Build(handrailsOnly, [], null), null).Fields, f => f.Mark == Marks.NoGuards);
        // no other fact carries a list
        Assert.All(MoreFacts.Asked(SetupScreen.Build(Model(Drawn), [], null), null).Facts.Where(f => !FoundBesideTicks.Ticks.Contains(f.Field.Mark)),
                   f => Assert.Null(f.Found));
    }

    [Fact]
    public void The_tick_stays_blank_until_the_architect_clicks_it()
    {
        var model = Model(Drawn);
        var draft = new SetupDraft();
        var screen = SetupScreen.Build(model, [], null, draft);
        foreach (var tick in FoundBesideTicks.Ticks)
        {
            var fact = Fact(model, tick, draft);
            Assert.NotNull(fact.Found);
            // nothing chosen, nothing held, the switch blank (neither side), and no suggestion offers it
            Assert.Null(draft.Chosen(tick));
            Assert.Null(fact.Field.Current);
            Assert.Null(fact.Field.CurrentChoice);
            Assert.False(FactTopics.Answered(fact.Field, draft));
            Assert.DoesNotContain(screen.Suggestions, s => s.Mark == tick);
            Assert.DoesNotContain(ChecklistFromModel.Suggested(MoreFacts.Asked(screen, draft).Checklist, draft), x => x.Mark == tick);
        }
        // clicked: the click is the answer, the list still beside it
        draft.Choose(Marks.AllStairs, "No");
        var after = Fact(model, Marks.AllStairs, draft);
        Assert.Equal("No", draft.Chosen(Marks.AllStairs));
        Assert.NotNull(after.Found);
        Assert.Null(draft.Chosen(Marks.AllGuards));
    }

    [Fact]
    public void Nothing_found_and_not_read_are_said_apart()
    {
        var none = Fact(Model([]), Marks.AllStairs).Found!;
        Assert.True(none.Read);
        Assert.Equal(0, none.Count);
        Assert.Equal("Gordium found no stair drawn in the model.", FoundBesideTicks.Words(none));
        Assert.Equal("Gordium found no railing drawn in the model.", FoundBesideTicks.Words(Fact(Model([]), Marks.AllGuards).Found!));
        // the list couldn't be made: said so, never "none found"
        var unread = Fact(Model(null), Marks.AllGuards).Found!;
        Assert.False(unread.Read);
        Assert.Equal(FoundBesideTicks.NotListedWords, FoundBesideTicks.Words(unread));
    }

    [Fact]
    public void The_Revit_read_gives_each_its_level_and_the_step_draws_the_list_with_Show()
    {
        var marks = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitMarks.cs"));
        Assert.Contains("Level = level?.Name, LevelElevation = level?.Elevation", marks, StringComparison.Ordinal);
        // on a stair as the stair read takes it (StairReader.OnStair): a stair's own railings, or hosted by any stair,
        // sketched ones too (orchestrator review of #659: only a Revit Stairs host was read as a stair)
        Assert.Contains("ownRailings.TryGetValue(r.Id, out var own) ? own", marks, StringComparison.Ordinal);
        Assert.Contains("r.HasHost && doc.GetElement(r.HostId) is { Category.BuiltInCategory: BuiltInCategory.OST_Stairs } host ? host : null;", marks, StringComparison.Ordinal);
        Assert.Contains("Feature(OnStair(r) ? NoneTicksDrawn.StairRailing : NoneTicksDrawn.Guard, r, notRevit: false)", marks, StringComparison.Ordinal);
        Assert.Contains(": Feature(NoneTicksDrawn.UnreadRailing, e, notRevit: true));", marks, StringComparison.Ordinal);
        // a railing on a multistory stair repeats with it (review round 2)
        Assert.Contains("kind == NoneTicksDrawn.StairRailing && e is Railing on && StairOf(on) is { } stair ? Repeats(stair)", marks, StringComparison.Ordinal);
        // a stair sketched the old way is measured (RevitInterior.LegacySketched), so never said "not measured"
        Assert.Contains("notRevit: e is not Stairs && !RevitInterior.LegacySketched(doc, e)", marks, StringComparison.Ordinal);
        Assert.Contains("BuiltInParameter.STAIRS_BASE_LEVEL_PARAM", marks, StringComparison.Ordinal);
        // Show opens a stair's own level plan (live check of #659, session 9: Show read Element.LevelId, invalid for a stair,
        // so no plan was tried and Revit asked to search its closed views): one shared reading of an element's level
        var pane = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsPane.cs"));
        Assert.Contains("RevitMarks.LevelIdOf(doc, el)", pane, StringComparison.Ordinal);
        Assert.DoesNotContain("doc.GetElement(id)?.LevelId", pane, StringComparison.Ordinal);
        Assert.Contains("ElementId LevelId(Element e) => LevelIdOf(doc, e);", marks, StringComparison.Ordinal);
        var levelOf = marks[marks.IndexOf("internal static ElementId LevelIdOf(", StringComparison.Ordinal)..];
        Assert.Contains("e.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM)", levelOf[..levelOf.IndexOf("\n    }\n", StringComparison.Ordinal)], StringComparison.Ordinal);
        // (the level read is pinned by the two lines above: ShowView.Order, unchanged here, already puts that level's plan
        // first; narrow review of #659: an Order assertion here passed with the fix reverted)
        // none of the views tried shows it: Revit's own search still runs (an elevation may), and if it ends with nothing
        // shown, the pane says so (review round 9: an early return said "no view" where one did)
        var flow = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFlow.cs"));
        Assert.Contains("var opened = ResultsPane.OpenViewShowing(uidoc, doc, ids);", flow, StringComparison.Ordinal);
        Assert.Contains("uidoc.ShowElements(ids);", flow, StringComparison.Ordinal);
        // shown: the earlier "no view" line clears (live eval of #659, session 13: it stayed through Shows that worked);
        // not shown: said whole, never cut at three lines with the rest in a tooltip (same eval)
        Assert.Contains("if (opened || ResultsPane.ShowsAny(uidoc, doc, ids))\n                ResultsPane.Unsay(ShowView.NothingShownLines);\n            else\n                ResultsPane.Say(ids.Any(id => doc.GetElement(id) is { } el && RevitMarks.LevelIdOf(doc, el) != ElementId.InvalidElementId)\n                                    ? ShowView.NoViewShows : ShowView.NoViewShowsNoLevel, whole: true);", flow, StringComparison.Ordinal);
        Assert.Equal(2, flow.Split("ResultsPane.Say(ShowView.RevitShowedNone);").Length - 1);
        // the two Setup actions that select without Zoom clear it too: Select when it says no line of its own, and the
        // rooms' Show in model once its rooms are selected (narrow check of #659)
        Assert.Contains("ResultsPane.Say(SetupSteps.SelectedWords(ids.Count, opened));\n        else\n            ResultsPane.Unsay(ShowView.NothingShownLines);", flow, StringComparison.Ordinal);
        Assert.Contains("uidoc.Selection.SetElementIds([.. rooms.Select(r => r.Id), .. tags.Select(t => t.Id)]);\n        ResultsPane.Unsay(ShowView.NothingShownLines);", flow, StringComparison.Ordinal);
        Assert.Equal(3, flow.Split("ResultsPane.Unsay(ShowView.NothingShownLines);").Length - 1);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"));
        Assert.Contains("if (ShowView.Without(_status.Text, lines) is { } rest)\n            Say(rest, announce: false);", view, StringComparison.Ordinal);
        Assert.Contains("internal static void Unsay(IReadOnlyList<string> lines) => Ui(() => _view?.Unsay(lines));", pane, StringComparison.Ordinal);
        Assert.Equal([ShowView.NoViewShows, ShowView.NoViewShowsNoLevel, ShowView.RevitShowedNone], ShowView.NothingShownLines);
        Assert.Equal("", ShowView.Without(ShowView.NoViewShows, ShowView.NothingShownLines));
        Assert.Equal("", ShowView.Without(ShowView.NoViewShowsNoLevel, ShowView.NothingShownLines));
        // Save's warning after the line stays, only the line goes (focused review of this fix: both went)
        Assert.Equal("Saved, but 2 facts weren't written.", ShowView.Without(ShowView.RevitShowedNone + " Saved, but 2 facts weren't written.", ShowView.NothingShownLines));
        Assert.Null(ShowView.Without("Checked 14:32 · no result changed", ShowView.NothingShownLines));
        Assert.Null(ShowView.Without("", ShowView.NothingShownLines));
        Assert.Null(ShowView.Without(null, ShowView.NothingShownLines));
        Assert.Null(ShowView.Without("Selected", ShowView.NothingShownLines));
        // the line names nothing as tried (Gordium tries only some views, and Revit's search may have been cancelled): only
        // what to do next, in Revit's own button names, OK and Cancel (orchestrator checks and live eval 13 of #659)
        Assert.Equal("Selected, but Gordium found no view that shows it. If Revit asked to search its closed views and you chose Cancel, Show again and choose OK. Otherwise it may be hidden in every view (for example by Visibility/Graphics, its phase or the view range), or there's no plan of its level or 3D view yet.", ShowView.NoViewShows);
        Assert.Equal("Selected, but Gordium found no view that shows it, and couldn't read its level. If Revit asked to search its closed views and you chose Cancel, Show again and choose OK. Otherwise it may be hidden in every view (for example by Visibility/Graphics, its phase or the view range), or there's no plan of its level or 3D view yet.", ShowView.NoViewShowsNoLevel);
        Assert.DoesNotContain("answer Yes", flow + ShowView.NoViewShows, StringComparison.Ordinal);
        Assert.DoesNotContain("no plan of its level or 3D view shows it", flow, StringComparison.Ordinal);
        // each view tried on its own: one that throws is passed over, and the next tried (orchestrator check of #659)
        Assert.Contains("return ShowView.FirstOpened(ShowView.Order(Candidates(doc), level), id =>", pane, StringComparison.Ordinal);
        var tried = new List<long>();
        Assert.Equal(3L, ShowView.FirstOpened([1L, 2L, 3L, 4L], id =>
        {
            tried.Add(id);
            return id == 1 ? throw new InvalidOperationException("won't open") : id == 3;
        }, e => e is InvalidOperationException));
        Assert.Equal([1L, 2L, 3L], tried);
        Assert.Null(ShowView.FirstOpened([1L, 2L], id => id == 1 ? throw new InvalidOperationException() : false, e => e is InvalidOperationException));
        Assert.Throws<FormatException>(() => ShowView.FirstOpened([1L], _ => throw new FormatException(), e => e is InvalidOperationException));
        Assert.DoesNotContain("no view in the model shows it", flow, StringComparison.Ordinal);
        Assert.DoesNotContain("no open view shows it", flow, StringComparison.Ordinal);
        // each doc comment sits on its own member
        Assert.Contains("    /// Never changes the model.</summary>\n    internal static bool OpenViewShowing(", pane, StringComparison.Ordinal);
        Assert.Contains("whether anything was shown).</summary>\n    internal static bool ShowsAny(", pane, StringComparison.Ordinal);
        Assert.Contains("the form says the list couldn't be made (GOD-82).</summary>\n    private static List<DrawnFeature>? ReadStairsAndRailings(Document doc)", marks, StringComparison.Ordinal);
        // each named as Setup names an element, by its Mark, else its type and id: never four stairs all "Stair" (live check)
        Assert.Contains("FoundName(e), e.Category?.Name", marks, StringComparison.Ordinal);
        Assert.Contains("? ElementNames.Of(e.Category?.Name, e.Name, null, mark, e.Id.Value)", marks, StringComparison.Ordinal);
        // no Mark: its type and Revit's id, so two of one type are told apart (review round 2: the branch was unpinned)
        // no Mark: its type's name (a Stairs instance's own name is just "Stair": live check, session 9) and Revit's id
        Assert.Contains(": $\"{ElementNames.Of(e.Category?.Name, TypeName(doc, e) ?? e.Name, null, null, e.Id.Value)}, id {e.Id.Value.ToString(CultureInfo.InvariantCulture)}\";", marks, StringComparison.Ordinal);
        Assert.Equal("Stair: Stair", ElementNames.Of("Stairs", "Stair", null, null, 341207));
        Assert.Equal("Stair S1-1", ElementNames.Of("Stairs", "Stair", null, "S1-1", 341207));
        // a multistory stair's reach as the stair read finds it (review round 3): never a one-storey stair's own top
        Assert.Contains("BuiltInParameter.STAIRS_MULTISTORY_TOP_LEVEL_PARAM", marks, StringComparison.Ordinal);
        Assert.Contains("group.GetStairsPlacementLevels(s)", marks, StringComparison.Ordinal);
        // GetStairsPlacementLevels gives base levels: the highest copy's reach is its base raised by the stair's own
        // height (review round 4), never the highest base level itself
        Assert.Contains("var reached = highest.Elevation + (ownTop.Elevation - own.Elevation);", marks, StringComparison.Ordinal);
        // two levels at that height: the building story, else none named, never the first one found (review round 5)
        Assert.Contains("BuiltInParameter.LEVEL_IS_BUILDING_STORY", marks, StringComparison.Ordinal);
        Assert.Contains("return (true, there.Count == 1 ? there[0] : null);", marks, StringComparison.Ordinal);
        Assert.Contains("TopLevel = multistory && reaches is not null", marks, StringComparison.Ordinal);    // a one-storey stair: never
        var step = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "MoreFactsStep.cs"));
        Assert.Contains("both.Children.Add(FoundPanel(found));", step, StringComparison.Ordinal);
        Assert.Contains("CauseCardsView.Link(words, () => _do.Zoom(ids))", step, StringComparison.Ordinal);
        // the list never answers: the panel calls no Choose
        var panel = step[step.IndexOf("private W.UIElement FoundPanel(", StringComparison.Ordinal)..step.IndexOf("private W.UIElement PlaceRow(", StringComparison.Ordinal)];   // FoundPanel and ShowLink, never main's Ground row
        Assert.Contains("private C.Button ShowLink(", panel, StringComparison.Ordinal);                     // ShowLink is in the slice
        Assert.Contains("CauseCardsView.Link(words, () => _do.Zoom(ids))", panel, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose", panel, StringComparison.Ordinal);
    }
}
