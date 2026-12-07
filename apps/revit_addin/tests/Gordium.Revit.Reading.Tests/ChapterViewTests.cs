using System.Text;
using System.Text.Json.Nodes;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The results by chapter (ChapterView, ResultViewList's chapters view; Ben's GOD-5 and GOD-6, 2026-12-01):
/// one box per chapter in the code's order with its clauses' counts, clauses in the code's order, the three states
/// always told apart (met as stated counted and shown apart, never as complies; doesn't apply said quietly), the chapters not
/// checked named, every result in exactly one clause, and never a false pass: a clause with anything unsettled is
/// never complies, and nothing is a verdict's glyph once stale. Pinned with numbers on a small answer counted by hand,
/// and on the four-unit apartment's real answer counted from its own JSON.</summary>
public sealed class ChapterViewTests
{
    private const string Bc = "2025 Building Code of New York State (BCNYS)";
    private const string Zoning = "City of Ithaca Code, Chapter 325 Zoning (full text)";

    private static JsonObject Placed(JsonObject item, string document, string chapter, string chapterTitle, string section, string? piece,
                                     string? pieceTitle, string rule, string ruleName, string? set = null)
    {
        item["rule"] = rule;
        item["rule_name"] = ruleName;
        item["in_code"] = new JsonObject
        {
            ["document"] = document, ["chapter"] = chapter, ["chapter_title"] = chapterTitle, ["section"] = section,
            ["section_title"] = "Section " + section, ["piece"] = piece, ["piece_title"] = pieceTitle,
        };
        if (set is not null)
            item["check_set"] = set;
        return item;
    }

    private static JsonObject Section(string number, string coverage = "rules", bool whole = true, params string[] notYet) => new()
    {
        ["number"] = number, ["title"] = "Section " + number, ["coverage"] = coverage, ["whole"] = whole,
        ["pieces"] = new JsonArray(notYet.Select(p => (JsonNode)new JsonObject { ["id"] = p, ["title"] = "Piece " + p, ["coverage"] = "not_checked_yet" }).ToArray()),
    };

    private static JsonObject Chapter(string number, string title, string kind = "chapter", params JsonObject[] sections) => new()
    {
        ["number"] = number, ["kind"] = kind, ["title"] = title,
        ["sections"] = new JsonArray(sections.Select(s => (JsonNode)s).ToArray()),
    };

    /// <summary>The Building Code's contents: chapter 1 (not checked), 2 (definitions: nothing to check), 3, 4 and 5
    /// (not checked: a run), 10 (sections 1006, 1010 with rules, 1001 and 1002 none, 1006 with a piece not checked), 34
    /// (reserved); then the zoning's articles I (with a rule) and II (none).</summary>
    private static JsonArray Contents() =>
    [
        new JsonObject
        {
            ["document"] = Bc,
            ["chapters"] = new JsonArray(
                Chapter("1", "SCOPE AND ADMINISTRATION", "chapter", Section("101", "not_checked_yet")),
                Chapter("2", "DEFINITIONS", "chapter", Section("201", "not_for_checking"), Section("202", "not_for_checking")),
                Chapter("3", "OCCUPANCY CLASSIFICATION AND USE", "chapter", Section("308")),
                Chapter("4", "SPECIAL DETAILED REQUIREMENTS", "chapter", Section("401", "not_checked_yet")),
                Chapter("5", "GENERAL BUILDING HEIGHTS AND AREAS", "chapter", Section("501", "not_checked_yet")),
                Chapter("6", "TYPES OF CONSTRUCTION", "chapter", Section("601", "not_checked_yet")),
                Chapter("10", "MEANS OF EGRESS", "chapter", Section("1001", "not_checked_yet"), Section("1002", "not_checked_yet"),
                        Section("1006", "rules", true, "1006.3.4"), Section("1010")),
                Chapter("34", "RESERVED", "chapter")),
        },
        new JsonObject
        {
            ["document"] = Zoning,
            ["chapters"] = new JsonArray(
                Chapter("I", "General Provisions", "article", Section("325-3")),
                Chapter("II", "Zoning Districts", "article", Section("325-8", "not_checked_yet"))),
        },
    ];

    /// <summary>The small answer, counted by hand. Chapter 3: 308.5 needs review (asks the occupancy group). Chapter 10:
    /// 1006.2.1 one complies (occupant load and exits) and one needs review (stairs and doors: the clause spans two check
    /// sets, and needs review); 1010.1.1 one door fails and one complies (the clause fails); 1010.1.2 doesn't apply;
    /// 1010.1.3 met as stated beside one that complies; Table 1006.2.1 not checked yet (needs review). Article I: 325-3B
    /// complies. And one row with no place in a code, and any <paramref name="extra"/> after it.</summary>
    private static JsonObject SmallJson(params JsonObject[] extra)
    {
        JsonObject Item(string id, string status) => UxAnswers.Item(id, status, quote: $"words of {id}", where: $"{id}, {Bc}, PDF p.9");
        JsonObject[] items =
        [
            Placed(Asking(Item("a1", "needs_review"), "building.occupancy_groups"), Bc, "3", "OCCUPANCY CLASSIFICATION AND USE", "308", "308.5",
                   "Institutional Group I-4, day care facilities.", "r308", "Group I-4, day care facilities", "occupancy_and_special_uses"),
            Placed(Item("b1", "complies"), Bc, "10", "MEANS OF EGRESS", "1006", "1006.2.1", "Egress based on occupant load", "r1006", "Two exits", "occupant_load_and_exits"),
            Placed(Item("b2", "needs_review"), Bc, "10", "MEANS OF EGRESS", "1006", "1006.2.1", "Egress based on occupant load", "r1006b", "Two exits, the doors", "stairs_ramps_and_doors"),
            Placed(Item("c1", "does_not_comply"), Bc, "10", "MEANS OF EGRESS", "1010", "1010.1.1", "Size of doors", "r1010", "Door clear width", "stairs_ramps_and_doors"),
            Placed(Item("c2", "complies"), Bc, "10", "MEANS OF EGRESS", "1010", "1010.1.1", "Size of doors", "r1010", "Door clear width", "stairs_ramps_and_doors"),
            Placed(Item("d1", "not_applicable"), Bc, "10", "MEANS OF EGRESS", "1010", "1010.1.2", "Door swing", "r10102", "Door swing", "stairs_ramps_and_doors"),
            Placed(Item("e1", "met_as_stated"), Bc, "10", "MEANS OF EGRESS", "1010", "1010.1.3", "Door opening force", "r10103a", "Opening force", "door_hardware_and_labels"),
            Placed(Item("e2", "complies"), Bc, "10", "MEANS OF EGRESS", "1010", "1010.1.3", "Door opening force", "r10103b", "Opening force, stated", "door_hardware_and_labels"),
            Placed(Item("f1", "not_checked"), Bc, "10", "MEANS OF EGRESS", "1006", "Table 1006.2.1", "SPACES WITH ONE EXIT", "rt", "Common path", "occupant_load_and_exits"),
            Placed(Item("z1", "complies"), Zoning, "I", "General Provisions", "325-3", "325-3B:home_occupation", "HOME OCCUPATION", "rz", "Home occupation", "zoning"),
            UxAnswers.Item("g1", "needs_review"),
            .. extra,
        ];
        var groups = items.GroupBy(i => (string)i["status"]! switch { "does_not_comply" => "fails", "complies" or "not_applicable" or "met_as_stated" => "complies", _ => "review" })
                          .Select(g => UxAnswers.Group(g.Key, [.. g.Select(i => (string)i["id"]!)])).ToArray();
        return new JsonObject
        {
            ["view"] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()), ["summary"] = "s", ["state"] = "does_not_comply",
                ["groups"] = new JsonArray(groups.Select(g => (JsonNode)g).ToArray()), ["contents"] = Contents(),
                ["check_sets"] = new JsonObject
                {
                    ["sets"] = new JsonArray(new[] { "zoning", "occupancy_and_special_uses", "occupant_load_and_exits", "stairs_ramps_and_doors", "door_hardware_and_labels" }
                                             .Select(k => (JsonNode)new JsonObject { ["key"] = k, ["name"] = k == "zoning" ? "Zoning" : k, ["covers"] = k }).ToArray()),
                    ["presets"] = new JsonArray(
                        new JsonObject { ["key"] = "schematic_design", ["name"] = "Schematic design", ["sets"] = new JsonArray("zoning", "occupancy_and_special_uses", "occupant_load_and_exits") },
                        new JsonObject { ["key"] = "design_development", ["name"] = "Design development", ["sets"] = new JsonArray("stairs_ramps_and_doors", "door_hardware_and_labels") }),
                },
            },
            ["which_code"] = new JsonObject { ["title"] = "2025 Building Code", ["why"] = "a building of Group R-2" },
            ["report_error"] = null,
        };
    }

    private static JsonObject Asking(JsonObject item, string field)
    {
        item["asks"] = new JsonArray(new JsonObject
        {
            ["kind"] = "mark", ["key"] = "field:" + field, ["headline"] = "Set the occupancy group", ["why"] = "w",
            ["elements"] = new JsonArray(), ["field"] = field,
        });
        return item;
    }

    private static ResultModel Small(CheckSetChoice? choice = null, params JsonObject[] extra)
    {
        var m = ResultRows.Build(UxAnswers.Parse(SmallJson(extra)), null, [], null);
        return choice is null ? m : m with { Views = ResultViews.Filtered(m.Views!, choice) };
    }

    private static ResultModel Apartment()
    {
        var file = Path.Combine(UxAnswers.Here, "answers", "four_unit_apartment_check_answer.json");
        return UxAnswers.Model(UxAnswers.Parse(JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))!["result"]!.AsObject()));
    }

    private static IEnumerable<Clause> Clauses(ResultViewsModel v) => v.Chapters.SelectMany(b => b.Chapters).SelectMany(c => c.Clauses);

    // ---- the three states -------------------------------------------------------------------------------------------

    [Fact]
    public void A_clause_is_its_worst_row_and_never_complies_with_anything_unsettled()
    {
        Assert.Equal(ClauseState.Fails, ChapterView.StateOf([Verdict.Complies, Verdict.DoesNotComply, Verdict.NeedsReview]));
        Assert.Equal(ClauseState.Review, ChapterView.StateOf([Verdict.Complies, Verdict.NeedsReview]));
        Assert.Equal(ClauseState.Review, ChapterView.StateOf([Verdict.Complies, Verdict.NotChecked]));     // not checked yet: never a pass
        Assert.Equal(ClauseState.Review, ChapterView.StateOf([]));                                          // nothing to go on: never a pass
        Assert.Equal(ClauseState.Review, ChapterView.StateOf([Verdict.Complies, (Verdict)99]));            // a verdict this add-in doesn't know
        Assert.Equal(ClauseState.Complies, ChapterView.StateOf([Verdict.Complies, Verdict.NotApplicable]));
        Assert.Equal(ClauseState.Complies, ChapterView.StateOf([Verdict.MetAsStated]));
        Assert.Equal(ClauseState.NotApplicable, ChapterView.StateOf([Verdict.NotApplicable, Verdict.NotApplicable]));
    }

    [Fact]
    public void Each_state_its_own_glyph_met_as_stated_marked_and_nothing_a_verdict_once_stale()
    {
        Assert.Equal(PanelStatus.Fails, ChapterView.StatusOf(ClauseState.Fails, false, false));
        Assert.Equal(PanelStatus.Review, ChapterView.StatusOf(ClauseState.Review, false, false));
        Assert.Equal(PanelStatus.Complies, ChapterView.StatusOf(ClauseState.Complies, false, false));
        Assert.Equal(PanelStatus.MetAsStated, ChapterView.StatusOf(ClauseState.Complies, true, false));
        Assert.Equal(PanelStatus.NotApplicable, ChapterView.StatusOf(ClauseState.NotApplicable, false, false));
        foreach (var s in Enum.GetValues<ClauseState>())
            foreach (var stated in new[] { false, true })
                Assert.Equal(PanelStatus.Stale, ChapterView.StatusOf(s, stated, stale: true));
        // the three verdict glyphs: a triangle with !, a diamond with ?, a circle with ✓ (Ben: never two at once)
        var three = new[] { PanelStatus.Fails, PanelStatus.Review, PanelStatus.Complies }.Select(StatusLook.GlyphOf).ToList();
        Assert.Equal(3, three.Select(g => g.Outline).Distinct().Count());
        Assert.Equal(3, three.Select(g => g.Mark).Distinct().Count());
        Assert.Equal(PaneWords.MetAsStated, ResultViewList.ClauseWords(Clauses(Small().Views!).First(), PanelStatus.MetAsStated));
        Assert.DoesNotContain("Complies", ResultViewList.ClauseWords(Clauses(Small().Views!).First(), PanelStatus.MetAsStated), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PanelTheme.Light)]
    [InlineData(PanelTheme.Dark)]
    public void Each_glyphs_own_ink_holds_3_to_1_where_it_sits_and_the_complies_ink_is_complies_alone(PanelTheme theme)
    {
        var c = PanelTokens.Colours(theme);
        foreach (var s in StatusLook.All)
        {
            var ink = StatusLook.Ink(s);
            Assert.Contains(PanelTokens.MarksOn, p => p.Mark == ink && p.On.Contains(PanelTokens.BgPane) && p.On.Contains(PanelTokens.BgSurface)
                                                      && p.On.Contains(StatusLook.ChipBackground(s)));
            if (s != PanelStatus.Complies)
                Assert.NotEqual(c[PanelTokens.StatusPassGlyph], c[ink]);
        }
        // the Gordium colours (Ben's): the slate is the complies glyph itself; the cream is the pane
        if (theme == PanelTheme.Light)
        {
            Assert.Equal(Rgb.Parse("#5D767C"), c[PanelTokens.StatusPassGlyph]);
            Assert.Equal(Rgb.Parse("#E0D4B8"), c[PanelTokens.BgPane]);
            Assert.Equal(Rgb.Parse("#B8A47D"), c[PanelTokens.Line]);
            Assert.Equal((Rgb.Parse("#5D767C"), Rgb.Parse("#B8A47D"), Rgb.Parse("#A5875A")),
                         (c[PanelTokens.BrandSlate], c[PanelTokens.BrandSand], c[PanelTokens.BrandOchre]));
        }
    }

    // ---- chapters and clauses, counted by hand ----------------------------------------------------------------------

    [Fact]
    public void Each_code_its_chapters_in_the_codes_order_each_clause_in_its_order_counted()
    {
        var v = Small().Views!;
        Assert.Equal([Bc, Zoning, ResultViews.Unplaced], v.Chapters.Select(b => b.Document));
        var bc = v.Chapters[0];
        Assert.Equal("Governs this building: a building of Group R-2", bc.Note);
        Assert.Equal(["Chapter 3", "Chapter 10"], bc.Chapters.Select(c => c.Name));
        Assert.Equal("Occupancy Classification and Use", bc.Chapters[0].Sub);
        Assert.Equal("Means of Egress", bc.Chapters[1].Sub);
        var ch10 = bc.Chapters[1];
        Assert.Equal(["1006.2.1", "Table 1006.2.1", "1010.1.1", "1010.1.2", "1010.1.3"], ch10.Clauses.Select(c => c.Number));
        Assert.Equal("Spaces with One Exit", ch10.Clauses[1].Heading);          // the code's capitals in title case
        Assert.Equal([ClauseState.Review, ClauseState.Review, ClauseState.Fails, ClauseState.NotApplicable, ClauseState.Complies],
                     ch10.Clauses.Select(c => c.State));
        // met as stated counted apart, under its own ticked box (never the complies circle: review round 1)
        Assert.Equal((1, 2, 0, 1, 1), (ch10.Fails, ch10.Review, ch10.Complies, ch10.Stated, ch10.NotApplicable));
        Assert.Equal("5 clauses: 1 does not comply · 2 need review · 1 met (as you stated) · 1 doesn't apply", ch10.CountWords(stale: false));
        Assert.Equal([(PanelStatus.Fails, 1), (PanelStatus.Review, 2), (PanelStatus.MetAsStated, 1)], ch10.Glyphs);
        Assert.Equal([(PanelStatus.Review, 1)], bc.Chapters[0].Glyphs);
        Assert.Equal("5 clauses: 1 did not comply · 2 needed review · 1 was met (as you stated) · 1 didn't apply", ch10.CountWords(stale: true));
        // parts of Chapter 10 aren't checked: said once in the code's line (2026-12-02: the box said it on nearly every
        // chapter), so its box, whose counts already show a fail and reviews, needn't
        Assert.Null(ch10.Note);
        Assert.Null(bc.Chapters[0].Note);
        // the clause that fails lists its rows worst first; met as stated beside complies: complies, marked as stated
        var doors = ch10.Clauses[2];
        Assert.Equal("1010.1.1 Size of doors", doors.Title);
        Assert.Equal(["c1", "c2"], doors.Rows.Select(r => r.Id));
        Assert.Equal(["Door clear width"], doors.About);
        Assert.Equal(["words of c1", "words of c2"], doors.Quotes.Select(q => q.Text));
        Assert.Equal("c1, " + Bc + ", PDF p.9", doors.Quotes[0].Where);
        Assert.Null(doors.Settles);
        Assert.True(ch10.Clauses[4].AsStated);
        Assert.False(ch10.Clauses[0].AsStated);
        // a clause whose rows span two check sets is its worst row: needs review, never complies for the one that complies
        Assert.Equal(["b2", "b1"], ch10.Clauses[0].Rows.Select(r => r.Id));
        // the clause in review says what settles it: the question it waits on
        var group = bc.Chapters[0].Clauses.Single();
        Assert.Equal(("308.5", "Institutional Group I-4, day care facilities"), (group.Number, group.Heading));
        Assert.Equal("Set the occupancy group", group.Settles);
        // the zoning's article, its piece's number as the code prints it
        Assert.Equal("Article I", v.Chapters[1].Chapters.Single().Name);
        Assert.Equal("325-3B", v.Chapters[1].Chapters.Single().Clauses.Single().Number);
        // the row with no place in a code: its own, last, never dropped
        Assert.Equal(["g1"], v.Chapters[2].Chapters.Single().Clauses.Single().Rows.Select(r => r.Id));
    }

    [Fact]
    public void The_chapters_and_sections_not_checked_are_named_so_nobody_takes_them_for_passed()
    {
        var v = Small().Views!;
        // chapter 1 and the run 4 to 6 (three side by side: a range); 2 holds definitions only, 34 is reserved
        // and Chapter 10, only partly checked, named once here (2026-12-02), its parts listed when it is opened
        Assert.Equal("Not checked by Gordium yet: Chapters 1, 4–6; parts of Chapter 10 (listed in each).", v.Chapters[0].NotChecked);
        Assert.Equal("Not checked by Gordium yet: Article II.", v.Chapters[1].NotChecked);
        Assert.Null(v.Chapters[2].NotChecked);
        // in Chapter 10: 1001 and 1002 have no rules; 1006 has a piece not checked yet
        Assert.Equal("Not checked by Gordium yet: sections 1001, 1002; parts of 1006", v.Chapters[0].Chapters[1].Gaps);
        Assert.Null(v.Chapters[0].Chapters[0].Gaps);
        Assert.Equal("11–13, 15, A–C, 2.1", ChapterView.Runs(["11", "12", "13", "15", "A", "B", "C", "2.1"]));
        Assert.Equal("1, 2", ChapterView.Runs(["1", "2"]));
    }

    /// <summary>"Some sections not checked yet" is said once per code (its line names every chapter only partly
    /// checked); a chapter's box says it only where its counts would read as all clear: no fail and nothing to review
    /// (2026-12-02: it repeated on nearly every box).</summary>
    [Fact]
    public void A_box_says_some_sections_are_not_checked_only_where_its_counts_read_as_all_clear()
    {
        static Clause C(ClauseState state) => new("k" + state, "1010.1", "Doors", state, false, [], [], null, []);
        static ChapterBox Box(string? gaps, params ClauseState[] states) =>
            new("chapter:x|10", "chapter", "10", "Means of Egress", states.Select(C).ToList(), gaps);
        const string gaps = "Not checked by Gordium yet: sections 1001, 1002";
        Assert.Equal(ChapterBox.SomeNotChecked, Box(gaps, ClauseState.Complies).Note);
        Assert.Equal(ChapterBox.SomeNotChecked, Box(gaps, ClauseState.Complies, ClauseState.NotApplicable).Note);
        Assert.Equal(ChapterBox.SomeNotChecked, Box(gaps, ClauseState.NotApplicable).Note);
        Assert.Null(Box(gaps, ClauseState.Complies, ClauseState.Review).Note);
        Assert.Null(Box(gaps, ClauseState.Fails).Note);
        Assert.Null(Box(null, ClauseState.Complies).Note);
        Assert.Equal("Some sections not checked yet · 1 clause in a set turned off", (Box(gaps, ClauseState.Complies) with { Hidden = 1 }).Note);
        // the code's line: whole chapters first, then the ones only partly checked, each kind its own list
        Assert.Equal("Not checked by Gordium yet: parts of Chapters 3–5, 10 and Appendix B (listed in each).",
                     ChapterView.NotCheckedLine([], [("chapter", "3"), ("chapter", "4"), ("chapter", "5"), ("chapter", "10"), ("appendix", "B")]));
        Assert.Equal("Not checked by Gordium yet: Chapter 1.", ChapterView.NotCheckedLine([("chapter", "1")], []));
        Assert.Null(ChapterView.NotCheckedLine([], []));
    }

    /// <summary>The code's line says "(listed in each)" only where each chapter it names as partly checked has a box that
    /// lists its parts (review round 1: with a check set turned off, a chapter can have none).</summary>
    [Fact]
    public void The_codes_line_promises_listed_in_each_only_where_each_partly_checked_chapter_has_a_box()
    {
        var json = SmallJson();
        var ch3 = json["view"]!["contents"]![0]!["chapters"]!.AsArray().Single(c => (string?)c!["number"] == "3")!;
        ch3["sections"]![0]!["whole"] = false;                  // 308 only partly brought in
        var all = ResultRows.Build(UxAnswers.Parse(json), null, [], null).Views!;
        Assert.Equal("Not checked by Gordium yet: Chapters 1, 4–6; parts of Chapters 3, 10 (listed in each).",
                     all.Chapters.Single(b => b.Document == Bc).NotChecked);
        var zoning = ResultViews.Filtered(all, CheckSetChoice.All.Only("zoning", all.Sets!.Catalog)).Chapters.Single(b => b.Document == Bc);
        Assert.DoesNotContain(zoning.Chapters, c => c.Number == "3");                     // its one clause is in a set turned off
        Assert.Equal("Not checked by Gordium yet: Chapters 1, 4–6; parts of Chapters 3, 10.", zoning.NotChecked);
        Assert.Equal("Not checked by Gordium yet: parts of Chapter 3.", ChapterView.NotCheckedLine([], [("chapter", "3")], boxed: false));
    }

    [Fact]
    public void A_title_in_capitals_reads_in_title_case()
    {
        Assert.Equal("Occupancy Classification and Use", ChapterView.TitleCase("OCCUPANCY CLASSIFICATION AND USE"));
        Assert.Equal("Group U—Agricultural Buildings", ChapterView.TitleCase("GROUP U—AGRICULTURAL BUILDINGS"));
        // the code's own capitals kept: roman numerals, words with figures, known acronyms (review round 4)
        Assert.Equal("Type IIA Construction", ChapterView.TitleCase("TYPE IIA CONSTRUCTION"));
        Assert.Equal("Group R-2 Sprinklers (NFPA 13R)", ChapterView.TitleCase("GROUP R-2 SPRINKLERS (NFPA 13R)"));
        Assert.Equal("Types V-B and IV", ChapterView.TitleCase("TYPES V-B AND IV"));
        Assert.Equal("General Provisions", ChapterView.TitleCase("General Provisions"));
    }

    // ---- the code menu (the check sets as its options) ----------------------------------------------------------------

    [Fact]
    public void The_code_menu_filters_the_chapters_but_never_hides_a_fail_or_calls_a_filtered_chapter_unchecked()
    {
        var all = Small().Views!;
        var cat = all.Sets!.Catalog;
        var items = CodeMenu.Items(all.Sets);
        Assert.Equal(["All codes", "Schematic design", "Design development", "Zoning", "occupancy_and_special_uses", "occupant_load_and_exits",
                      "stairs_ramps_and_doors", "door_hardware_and_labels"], items.Select(i => i.Words));
        Assert.Equal(0, CodeMenu.Selected(items, all.Sets));
        var zoning = Small(CheckSetChoice.All.Only("zoning", cat)).Views!;
        Assert.Equal("Zoning only", zoning.Sets!.Choice.Title(cat));
        Assert.Equal(3, CodeMenu.Selected(CodeMenu.Items(zoning.Sets), zoning.Sets));
        // the zoning's article, the fail in Chapter 10 (a fail is never filtered) with the rest of its clause, and the row
        // of no set; Chapter 10's box says how many of its clauses are in sets turned off
        var rows = Clauses(zoning).SelectMany(c => c.Rows).Select(r => r.Id).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["c1", "c2", "g1", "z1"], rows);
        var ch10 = zoning.Chapters.Single(b => b.Document == Bc).Chapters.Single();
        Assert.Equal(4, ch10.Hidden);
        Assert.Equal("4 clauses in sets turned off", ch10.Note);
        // a clause whose rows span two sets, one set on: the clause is all its rows, so it needs review (review round 1:
        // it showed complies from the row on alone)
        var occupant = Small(CheckSetChoice.All.Only("occupant_load_and_exits", cat)).Views!;
        var spans = Clauses(occupant).Single(c => c.Number == "1006.2.1");
        Assert.Equal(ClauseState.Review, spans.State);
        Assert.Equal(["b2", "b1"], spans.Rows.Select(r => r.Id));
        // Chapter 3 is checked, only filtered out: never said not checked, and named as turned off (review round 2: it
        // vanished without a word)
        Assert.Equal(all.Chapters[0].NotChecked, zoning.Chapters.Single(b => b.Document == Bc).NotChecked);
        Assert.DoesNotContain(zoning.Chapters.Single(b => b.Document == Bc).Chapters, c => c.Number == "3");
        Assert.Equal("In check sets turned off: Chapter 3.", zoning.Chapters.Single(b => b.Document == Bc).Off);
        Assert.Null(all.Chapters[0].Off);
        // a code whose results are all turned off stays, its chapters named so
        var doors = Small(CheckSetChoice.All.Only("door_hardware_and_labels", cat)).Views!;
        var zoningBook = doors.Chapters.Single(b => b.Document == Zoning);
        Assert.Empty(zoningBook.Chapters);
        Assert.Equal("In check sets turned off: Article I.", zoningBook.Off);
        var listed = ResultViewList.Layout(doors, ResultList.Place(Small(CheckSetChoice.All.Only("door_hardware_and_labels", cat))),
                                           ResultsViewKind.Chapters, new HashSet<string>(), null, null, false);
        Assert.Contains(listed, e => e is NotCheckedEntry { Words: "In check sets turned off: Article I." });
        // a set the catalog doesn't know is every set (never a choice that hides everything); one set that is a phase's
        // whole is that phase
        Assert.True(CheckSetChoice.All.Only("no_such_set", cat).IsAll(cat));
        // a mix the menu has no line for: -1 (the menu says the mix's own title)
        var mix = CheckSetChoice.All.Toggle("zoning", false, cat);
        Assert.Equal(-1, CodeMenu.Selected(CodeMenu.Items(Small(mix).Views!.Sets!), Small(mix).Views!.Sets!));
    }

    // ---- the list the pane draws --------------------------------------------------------------------------------------

    private static IReadOnlyList<ListEntry> Layout(ResultModel m, IEnumerable<string> open) =>
        ResultViewList.Layout(m.Views!, ResultList.Place(m), ResultsViewKind.Chapters, open.ToHashSet(), null, null, m.Stale is not null);

    [Fact]
    public void The_chapters_open_at_first_where_something_fails_and_list_each_codes_foot_and_the_logo()
    {
        var m = Small();
        var entries = Layout(m, ResultViewList.OpenAtFirst(m.Views!));
        Assert.IsType<CodeBookEntry>(entries[0]);
        var chapters = entries.OfType<ChapterEntry>().ToList();
        Assert.Equal(["Chapter 3", "Chapter 10", "Article I", ChapterView.NoChapter], chapters.Select(c => c.Chapter.Name));
        // the parts not checked, the chapters not checked and an open clause's detail are keyboard stops, said in words
        // (review round 1)
        Assert.All(entries.Where(e => e is ChapterEndEntry { Gaps: not null } or NotCheckedEntry), e => Assert.True(ResultList.Stops(e)));
        Assert.Equal("Not checked by Gordium yet: Chapters 1, 4–6; parts of Chapter 10 (listed in each).",
                     ResultViewList.Spoken(entries.OfType<NotCheckedEntry>().First()));
        // a code's heading is a stop too, said with which code governs (review round 4: two "Chapter 3" boxes of two
        // codes couldn't be told apart by ear)
        var book = entries.OfType<CodeBookEntry>().First();
        Assert.True(ResultList.Stops(book));
        Assert.Equal(Bc + ". Governs this building: a building of Group R-2", ResultViewList.Spoken(book));
        Assert.Equal("Not checked by Gordium yet: sections 1001, 1002; parts of 1006",
                     ResultViewList.Spoken(entries.OfType<ChapterEndEntry>().Single(e => e.Gaps is not null)));
        Assert.False(ResultList.Stops(new ChapterEndEntry(null)));
        Assert.Equal([false, true, false, false], chapters.Select(c => c.Open));        // Chapter 10 holds the fail
        Assert.Equal(5, entries.OfType<ClauseEntry>().Count());
        Assert.Single(entries.OfType<ChapterEndEntry>(), e => e.Gaps is not null);
        Assert.Equal(2, entries.OfType<NotCheckedEntry>().Count());
        Assert.IsType<LogoEntry>(entries[^1]);
        Assert.Equal("Chapters", ResultViewList.Words(ResultsViewKind.Chapters));
        // retired where topics exist (Ben's decision 4 of 2026-12-06): Topics first, then By code
        Assert.Equal(ResultsViewKind.Topics, ResultViewList.Switch[0]);
        Assert.DoesNotContain(ResultsViewKind.Chapters, ResultViewList.Switch);
    }

    [Fact]
    public void Every_result_is_in_exactly_one_clause_and_can_be_reached()
    {
        foreach (var m in new[] { Small(), Apartment() })
        {
            var ids = Clauses(m.Views!).SelectMany(c => c.Rows).Select(r => r.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.Equal(m.Groups.SelectMany(g => g.AllRows).Select(r => r.Id).Order(StringComparer.Ordinal), ids.Order(StringComparer.Ordinal));
            foreach (var row in ResultList.Place(m))
            {
                var path = ResultViewList.PathTo(m.Views!, ResultsViewKind.Chapters, row.Row.Id);
                Assert.NotEmpty(path);
                Assert.Contains(Layout(m, path), e => e is ListRowEntry r && r.Row.Row.Id == row.Row.Id);
            }
        }
    }

    [Fact]
    public void On_the_apartment_no_clause_is_kinder_than_its_rows_and_nothing_is_a_verdict_once_stale()
    {
        var m = Apartment();
        var clauses = Clauses(m.Views!).ToList();
        Assert.NotEmpty(clauses);
        foreach (var c in clauses)
        {
            var verdicts = c.Rows.Select(r => r.Verdict).ToList();
            if (c.State == ClauseState.Complies)
                Assert.All(verdicts, v => Assert.Contains(v, new[] { Verdict.Complies, Verdict.MetAsStated, Verdict.NotApplicable }));
            if (verdicts.Contains(Verdict.DoesNotComply))
                Assert.Equal(ClauseState.Fails, c.State);
            if (verdicts.Any(v => v is Verdict.NeedsReview or Verdict.NotChecked) && !verdicts.Contains(Verdict.DoesNotComply))
                Assert.Equal(ClauseState.Review, c.State);
            Assert.Equal(c.AsStated, c.State == ClauseState.Complies && verdicts.Contains(Verdict.MetAsStated));
        }
        // every chapter's counts add up to its clauses; the chapters in each code in the code's own order
        foreach (var ch in m.Views!.Chapters.SelectMany(b => b.Chapters))
            Assert.Equal(ch.Clauses.Count, ch.Fails + ch.Review + ch.Complies + ch.Stated + ch.NotApplicable);
        var everything = m.Views.Chapters.SelectMany(b => b.Chapters).SelectMany(c => new[] { c.Key }.Concat(c.Clauses.Select(x => x.Key))).ToList();
        foreach (var model in new[] { m, ResultRows.Stale(m, DateTime.Now) })
        {
            var entries = Layout(model, everything);
            var stale = model.Stale is not null;
            Assert.All(entries.OfType<ClauseEntry>(), e =>
            {
                if (stale)
                    Assert.Equal(PanelStatus.Stale, e.Status);
                if (e.Status == PanelStatus.Complies)
                    Assert.Equal(ClauseState.Complies, e.Clause.State);
            });
            Assert.All(entries.OfType<ChapterEntry>(), e => Assert.Equal(stale, e.Stale));
        }
    }

    [Fact]
    public void The_keyboard_stops_on_and_opens_each_chapter_and_clause_and_says_their_state()
    {
        var m = Small();
        var open = ResultViewList.OpenAtFirst(m.Views!).ToHashSet();
        var entries = Layout(m, open);
        var ch3 = entries.OfType<ChapterEntry>().First();
        Assert.True(ResultList.Stops(ch3));
        Assert.Equal(ch3.Key, ResultViewList.KeyToggles(ch3, "Right"));
        Assert.Null(ResultViewList.KeyToggles(ch3, "Left"));
        var clause = entries.OfType<ClauseEntry>().First();
        Assert.True(ResultList.Stops(clause));
        Assert.Equal(clause.Key, ResultViewList.KeyToggles(clause, "Return"));
        Assert.Equal("Chapter 3, Occupancy Classification and Use, 1 clause: 1 needs review, folded", ResultViewList.Spoken(ch3));
        Assert.Equal("1006.2.1 Egress based on occupant load, Needs review, folded", ResultViewList.Spoken(clause));
        // an open clause: its detail (a stop, said whole: the code's words and where), then its rows (the list's own:
        // Show, the detail, the tick)
        open.Add(clause.Key);
        var opened = Layout(m, open).ToList();
        var at = opened.FindIndex(e => e is ClauseDetailEntry);
        Assert.True(at > 0 && opened[at + 1] is ListRowEntry { Row.Row.Id: "b2" });
        Assert.True(ResultList.Stops(opened[at]));
        Assert.Equal("1006.2.1 Egress based on occupant load. Two exits. Two exits, the doors. The code says: “words of b1” (b1, " + Bc + ", PDF p.9). " +
                     "The code says: “words of b2” (b2, " + Bc + ", PDF p.9). What settles it: r", ResultViewList.Spoken(opened[at]));
    }

    [Fact]
    public void A_clause_with_many_results_lists_the_first_few_then_show_all()
    {
        var m = Apartment();
        var big = Clauses(m.Views!).First(c => c.Rows.Count > ResultViewList.ClauseRowsAtFirst);
        var chapter = m.Views!.Chapters.SelectMany(b => b.Chapters).First(c => c.Clauses.Contains(big));
        var shut = Layout(m, [chapter.Key, big.Key]);
        var more = shut.OfType<ClauseMoreEntry>().Single();
        Assert.Equal(big.Rows.Count - ResultViewList.ClauseRowsAtFirst, more.Hidden);
        Assert.Equal(ResultViewList.ClauseRowsAtFirst, shut.OfType<ListRowEntry>().Count());
        var all = Layout(m, [chapter.Key, big.Key, ResultViewList.ClauseMoreKey(big)]);
        Assert.Equal(big.Rows.Count, all.OfType<ListRowEntry>().Count());
        Assert.Equal([chapter.Key, big.Key, ResultViewList.ClauseMoreKey(big)], ResultViewList.PathTo(m.Views!, ResultsViewKind.Chapters, big.Rows[^1].Id));
    }

    [Fact]
    public void In_a_view_with_no_questions_card_the_headline_points_to_what_to_fix()
    {
        // review round 1: the chapters view (the default) has no questions card, so "below" pointed nowhere
        const string said = "Nothing fails yet. 12 results can't be decided until the questions below are answered.";
        Assert.Equal(said, ResultViews.InView(said, ResultsViewKind.WhatToFix));
        Assert.Equal("Nothing fails yet. 12 results can't be decided until the questions in What to fix are answered.",
                     ResultViews.InView(said, ResultsViewKind.Chapters));
        Assert.Equal("It waits on the question in What to fix.", ResultViews.InView("It waits on the question below.", ResultsViewKind.ByCode));
        Assert.Equal("Nothing fails yet. 3 rules need review: each says what it needs where it is listed.",
                     ResultViews.InView(ResultViews.Headline([(Verdict.NeedsReview, "a"), (Verdict.NeedsReview, "b"), (Verdict.NeedsReview, "c")], 0), ResultsViewKind.Chapters));
        Assert.Contains("choose All codes", ResultViews.ShownSettled, StringComparison.Ordinal);
        Assert.StartsWith("Only the questions about the project, in What to fix, are listed:", ResultViews.InView(ResultViews.OnlyQuestions, ResultsViewKind.Chapters), StringComparison.Ordinal);
        Assert.Equal(ResultViews.OnlyQuestions, ResultViews.InView(ResultViews.OnlyQuestions, ResultsViewKind.WhatToFix));
        // the printed summary of part of the check names the menu's line too, never the chip it replaced (review round 2)
        var summary = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "ComplianceSummary.cs"), Encoding.UTF8);
        Assert.Contains("choose All codes in the ", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("turn on All sets", summary + ResultViews.ShownSettled, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        // the pane's top and its words said again (HeadlineWords, which the calm pane's Details says in its words)
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(view, @"ResultViews\.InView\(ResultViews\.HeadlineOf\(").Count);

        Assert.DoesNotContain("= ResultViews.HeadlineOf(", view, StringComparison.Ordinal);
    }

    [Fact]
    public void The_code_menu_applies_a_pick_once_when_it_closes_never_on_each_arrow()
    {
        // review round 1: each line Up and Down passed rebuilt the pane and wrote the choice to Project Information
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        var menu = view[view.IndexOf("    private C.ComboBox CodeMenuBox(", StringComparison.Ordinal)..];
        menu = menu[..menu.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("menu.DropDownClosed += ", menu, StringComparison.Ordinal);
        // every key that would change the closed menu opens it instead, text search is off, and a selection made with the
        // list closed is applied (review round 2: the menu could show a pick never applied)
        Assert.Contains("if (!menu.IsDropDownOpen && e.Key is I.Key.Up or I.Key.Down or I.Key.Home or I.Key.End or I.Key.PageUp or I.Key.PageDown)", menu, StringComparison.Ordinal);
        Assert.Contains("menu.IsTextSearchEnabled = false;", menu, StringComparison.Ordinal);
        Assert.Contains("            if (!menu.IsDropDownOpen)\n                Apply();", menu, StringComparison.Ordinal);
        var small = Small().Views!.Sets!;
        Assert.True(CodeMenu.SameSets(CheckSetChoice.All, small));
        Assert.False(CodeMenu.SameSets(CheckSetChoice.All.Pick("schematic_design"), small));
    }

    [Fact]
    public void A_chapter_numbered_with_no_title_is_other_rules_never_not_in_a_chapter()
    {
        var other = Placed(UxAnswers.Item("o1", "needs_review"), "Another book", "7", "x", "701", "701.1", "Piece", "ro", "A rule");
        ((JsonObject)other["in_code"]!).Remove("chapter_title");
        var v = Small(null, other).Views!;
        var box = v.Chapters.Single(b => b.Document == "Another book").Chapters.Single();
        Assert.Equal(("Chapter 7", ChapterView.OtherRules), (box.Name, box.Sub));
        Assert.Equal(ChapterView.NoChapter, v.Chapters.Single(b => b.Document == ResultViews.Unplaced).Chapters.Single().Name);
        // turned off, the part with no chapter is named by its name alone (review round 3: "Chapter Not in a chapter")
        var placed = Placed(UxAnswers.Item("q1", "needs_review"), "A third book", "x", "x", "1", null, null, "rq", "A rule", "zoning");
        ((JsonObject)placed["in_code"]!).Remove("chapter");
        var off = Small(CheckSetChoice.All.Only("door_hardware_and_labels", Small().Views!.Sets!.Catalog), placed).Views!;
        var third = off.Chapters.Single(b => b.Document == "A third book");
        Assert.Empty(third.Chapters);
        Assert.Equal("In check sets turned off: x.", third.Off);       // named as its box was: its chapter's title (review round 4)
    }
}
