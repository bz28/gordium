using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

using Gordium.Revit.Addin;

/// <summary>
/// Off-screen renders of the Gordium pane (the add-in's own view files), step by step through an architect's first run,
/// from the checker's real answers: the house (106 Ithaca Rd as Revit read it in the trial: the reader tests' answer)
/// and the childcare centre (Children's Odyssey), light and dark; and what each screen shows (words, buttons, fixes).
/// Usage: <c>Gordium.Revit.PaneRenders &lt;out dir&gt;</c>.
/// </summary>
internal static class Program
{
    private static readonly WorkerAbout About = new("1.3", "gordium.site/1", new string('f', 64), new Dictionary<string, string>());
    private static readonly StringBuilder Numbers = new();
    // the least width a checklist line's title keeps at the default 340 px pane (render 03f; about two words a line)
    private const double TitleLeast = 80;
    private static string _out = "";

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args[0];
        Directory.CreateDirectory(_out);
        // every screen drawn with zoning on, as before (the zoning code stays: GOD-109); the zoning-off screens turn it off
        // for themselves (02z)
        ZoningSwitch.ForProcess(true);
        var here = AppContext.BaseDirectory;
        var fix = Path.Combine(here, "fixtures");
        var answers = Path.Combine(here, "answers");
        var options = Options(Path.Combine(fix, "setup_options.json"));
        // how long showing an answer takes, step by step (Timing.cs)
        if (args.Length > 1 && args[1] == "--timing")
            return Timing.Run(_out, answers);
        // the egress audit: each answer given, as text and pictures (Audit.cs)
        if (args.Length > 1 && args[1] == "--audit")
        {
            var (_, auditModel, auditSides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
            return Audit.Run(_out, args[2..], Labels, (pane, name, height, act) => Step(pane, name, height, false, act),
                             SetupScreen.Build(auditModel, auditSides, options).Fields);
        }
        var house = Load(Path.Combine(answers, "ithaca_106_house_check_answer.json"));
        var houseAfter = Load(Path.Combine(answers, "ithaca_106_house_after_check_answer.json"));
        var childcare = Load(Path.Combine(answers, "children_odyssey_check_answer.json"));
        var apartment = Load(Path.Combine(answers, "four_unit_apartment_check_answer.json"));
        // the twelve-unit test building's answer (made, never committed: make_apartment_answer.py twelve_unit; CI's pane
        // renders make it first), drawn when it is there
        var twelvePath = Path.Combine(answers, "twelve_unit_apartment_check_answer.json");
        var twelve = File.Exists(twelvePath) ? Load(twelvePath) : null;
        if (twelve is null)
        {
            const string missing = "no twelve-unit answer, so its renders are left out (make it from the repository folder: " +
                                   "python apps/revit_addin/tools/evals/make_apartment_answer.py twelve_unit)";
            // on CI (.github/workflows/pane_renders.yml) its pictures are wanted: a missing answer fails, never passes quietly
            if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                Check(false, missing);
            else
                Console.WriteLine(missing);
        }
        // the same answer with three Chapter 10 results (one of them a question's) saying their rules are drafted
        // for Group I-4 only (since #182 no real result says it): what the scope note looks like where it shows
        var apartmentScoped = LoadSaying(Path.Combine(answers, "four_unit_apartment_check_answer.json"));
        // the four-unit apartment's Setup records (Ben's Revit trial, 2026-11-23): the Building Code governs its use
        foreach (var (n, r) in new[] { ("house", house), ("childcare", childcare) })
        {
            var cs = ResultRows.Build(r, "New Construction", [], null).Causes;
            Console.WriteLine($"{n}: {cs.Count} cause cards");
            foreach (var g in Fixes.Of(cs, Labels(r)))
                Console.WriteLine($"   tier {g.Tier} {g.Action}, {g.Rows.Count} results, {g.Members.Count} cards | {g.Title}");
        }
        Numbers.AppendLine("step\ttheme\theight\twords\tbuttons\tfixes shown\tfixes in all\tcause cards");
        foreach (var theme in new[] { PanelTheme.Light, PanelTheme.Dark })
            foreach (var make in new Func<PanelTheme, List<string>, Pane>[] { (t, a) => new Pane(t, a) })
            {
                var dark = theme == PanelTheme.Dark;
                // a: first open, before any check
                Step(make(theme, []), "01_welcome", 430, dark, _ => { });
                // the house (106 Ithaca Rd) and the childcare centre (Children's Odyssey)
                // the apartment's Setup (UI polish, PR 1): the form as Revit shows it in a docked pane of the trial's height
                // (740 px, Ben's screenshot), its numbered steps all above the fold; filled; More facts open; picking
                {
                    var (_, model, sides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
                    const string title = "Four-unit apartment";
                    var blank = SetupScreen.Build(model, sides, options, new SetupDraft());
                    // no address (Ben, 2026-12-08: never a place assumed): the address is the first step, said needed to
                    // know which codes apply, and the check waits for it
                    // the worker's answer with no address (check.place_answer's NO_ADDRESS): no place, no list, why
                    const string noAddressWhy = "Address: needed to know which codes apply. Type the project's address, with its town, state and ZIP code";
                    var nowhereOptions = options with
                    {
                        Zones = [], Place = new PlaceInfo(null, null, false, noAddressWhy, null, null), Codes = null, CodesProblem = noAddressWhy,
                    };
                    var nowhere = SetupScreen.Build(model with { ProjectAddress = null }, sides, nowhereOptions, new SetupDraft());
                    Step(make(theme, []), "02_setup_apartment_no_address", 740, dark, p =>
                    {
                        p.Setup(title, nowhere, new SetupDraft());
                        Settle(p.View);
                        // GOD-21: the address is the box at the top, never a second row under it (the design's screen 1)
                        var rows = FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).ToList();
                        Check(FindAll<TextBox>(p.View).Any(t => t.IsVisible && Equals(t.Tag, SetupView.AddressTag))
                              && rows.Count > 0 && !rows.Any(r => System.Windows.Automation.AutomationProperties.GetName(r).StartsWith("Address", StringComparison.Ordinal)),
                              "02 no address: the address is the box at the top, no row repeats it");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == SetupSteps.AddressAsk),
                              "02 no address: it says the address is needed to know which codes apply");
                        AddressFits(p.View, "02 no address", oneLine: true);
                        // typed (no redraw while typing), the line saying it is needed goes (review of screen 1)
                        var typedBox = FindAll<TextBox>(p.View).First(t => t.IsVisible && Equals(t.Tag, SetupView.AddressTag));
                        typedBox.Text = "408 Franklin St, Ithaca, NY 14850";
                        Settle(p.View);
                        Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == SetupSteps.AddressAsk),
                              "02 no address: typed, the line saying it is needed goes");
                        typedBox.Text = "";
                        Settle(p.View);
                        Check(!FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsEnabled, "02 no address: the check waits for it");
                        Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.CheckZoningOnly),
                              "02 no address: no Check zoning only");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.NoAddress),
                              "02 no address: the footer says only \"Add the address to continue.\" (Ben's walkthrough)");
                        // Continue greyed until an address is typed, normal once one is (Ben's walkthrough, 2026-12-19)
                        var next = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.ContinueTag));
                        var greyed = !next.IsEnabled;
                        typedBox.Text = "408 Franklin St, Ithaca, NY 14850";
                        Settle(p.View);
                        // typed, not looked up yet: Continue still waits, and says for what (Ben's walkthrough, 2026-12-19)
                        var waits = !next.IsEnabled && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == ScreenOne.LookUpFirst);
                        typedBox.Text = "";
                        Settle(p.View);
                        Check(greyed && waits && !next.IsEnabled, "02 no address: Continue greyed until the address is given and looked up, the footer says which");
                        // the zoning row always there, and it and the building rows greyed until the lookup answers
                        var said0 = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(said0.Contains(SetupSteps.Title(Marks.Zone, "")), "02 no address: the zoning district's row is on screen");
                        Check(rows.All(r => !r.IsEnabled), $"02 no address: the rows greyed until the lookup answers ({rows.Count(r => r.IsEnabled)} open)");
                    });
                    // its Codes tab: no state's or city's codes named, and why said once (cold review of the blank address)
                    Step(make(theme, []), "02_setup_codes_no_address", 600, dark, p =>
                    {
                        p.Setup(title, nowhere, new SetupDraft(), [SetupView.CodesTab]);
                        Settle(p.View);
                        var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(!said.Any(t => t.Contains("City of Ithaca", StringComparison.Ordinal) || t.Contains("Ithaca Zoning", StringComparison.Ordinal)),
                              "02 codes, no address: no place's codes named");
                        Check(!FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, CodeBooksStep.RowTag)), "02 codes, no address: no book ticked for a place not decided");
                        Check(said.Count(t => t.Contains("needed to know which codes apply", StringComparison.Ordinal)) == 1,
                              "02 codes, no address: why is said once");
                        Check(!said.Any(t => t.StartsWith("The list couldn't be made", StringComparison.Ordinal)), "02 codes, no address: never repeated as the list's problem");
                    });
                    Step(make(theme, []), "02_setup_apartment", 740, dark, p =>
                    {
                        p.Setup(title, blank, new SetupDraft());
                        StepsAboveFold(p.View, "02 apartment", 740);
                        HelpInInfoCodeFolded(p.View, "02 apartment");
                        Check(blank.Steps.All(st => st.Line is null), "02 apartment: the marks in the model are no step (Ben's decision 1 of 2026-12-06)");
                        NoAmberOnEmptyFields(p.View, "02 apartment");
                    });
                    // review round 5 of the honest counts: the longest count line ("Address, 5 facts and 3 to correct: ...")
                    // in a narrow docked pane wraps, never clips, with its bar still beside it; and each heading sits over
                    // exactly the rows it counts ("5 FACTS" over five, the three to correct under their own)
                    {
                        var wrong = model with
                        {
                            ProjectAddress = null,
                            ProjectMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks)
                            {
                                [Marks.StreetEdge.Guid] = new(true, Text: "the south one"), [Marks.DwellingUnits.Guid] = new(true, 0),
                                [Marks.UnitsInAttachedBuilding.Guid] = new(true, 0),
                            },
                        };
                        var narrow = SetupScreen.Build(wrong, sides, options, new SetupDraft());
                        Step(make(theme, []), "02_setup_count_narrow", 740, dark, p =>
                        {
                            p.Setup(title, narrow, new SetupDraft());
                            Settle(p.View);
                            // GOD-21: no count line (the step bar is the progress); the three to correct under their own
                            // heading, the facts under THE BUILDING (the district first, under the address), no row repeating it
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(!said.Any(t => t.Contains(" set", StringComparison.Ordinal) && t.Contains(" of ", StringComparison.Ordinal) && t.EndsWith(" set", StringComparison.Ordinal)),
                                  "02 narrow: no count line (\"N of M set\")");
                            var headings = said.Where(t => t is SetupSteps.ToCorrect or SetupSteps.Building).ToList();
                            var rows = FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag));
                            Check(headings.SequenceEqual([SetupSteps.Building, SetupSteps.ToCorrect]) && rows == 5 + 3,
                                  $"02 narrow: five facts, three to correct under their own heading ({string.Join(" / ", headings)}; {rows} rows)");
                            AddressFits(p.View, "02 narrow", oneLine: false);
                        }, width: 240);
                    }
                    var draft = Filled(blank, "apartment");
                    var filled = SetupScreen.Build(model, sides, options, draft);
                    Check(filled.BuildingCode, "apartment: multiple family is a use the Building Code governs, so the form asks for its two facts");
                    Check(filled.Steps.Any(st => st.Field?.Mark == Marks.OccupancyGroups) && filled.Steps.Any(st => st.Field?.Mark == Marks.SprinklerSystem),
                          "apartment: occupancy group and sprinkler system are numbered steps");
                    Step(make(theme, []), "03_setup_filled_apartment", 1150, dark, p =>
                    {
                        p.Setup(title, filled, draft);
                        HelpInInfoCodeFolded(p.View, "03 apartment");
                    });
                    Step(make(theme, []), "03b_setup_more_facts_open_apartment", 740, dark, p =>
                    {
                        p.Setup(title, filled, draft, [SetupView.MoreKey, SetupPages.MoreFactsKey]);
                        Settle(p.View);
                        var form = FindAll<SetupView>(p.View).Single();
                        var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                        // More facts' fold (the only fold open)
                        var more = FindAll<Expander>(form).Single(e => e.IsExpanded);
                        scroll.ScrollToVerticalOffset(more.TranslatePoint(new Point(0, 0), form).Y - 8);
                    });
                    // a mixed building's groups (Europa, a restaurant: A-2, F-1 and S-2; 2026-12-02): one box says them all
                    var mixed = Filled(blank, "apartment");
                    mixed.Choose(Marks.OccupancyGroups, "A-2, F-1, S-2");
                    var mixedScreen = SetupScreen.Build(model, sides, options, mixed);
                    Step(make(theme, []), "03c_setup_groups_mixed_apartment", 740, dark, p =>
                    {
                        p.Setup(title, mixedScreen, mixed);
                        Settle(p.View);
                        var form = FindAll<SetupView>(p.View).Single();
                        var box = FindAll<System.Windows.Controls.Primitives.ToggleButton>(form).SingleOrDefault(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
                        var said = box is null ? null : FindAll<TextBlock>(box).Select(TextOf).FirstOrDefault(t => t.Contains('-', StringComparison.Ordinal));
                        Check(said == "A-2, F-1, S-2" && mixedScreen.Steps.Single(st => st.Field?.Mark == Marks.OccupancyGroups).Done,
                              $"03c: the groups' box says all three groups (“{said}”), the step set");
                        HelpInInfoCodeFolded(p.View, "03c apartment");
                    });
                    // GOD-64: the groups held (A-1, ticked for a house) after the use is changed to a bed and breakfast:
                    // the step asks to confirm them for the new use, the groups still shown, and nothing is checked on them
                    var staleMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks)
                    {
                        [Marks.Use.Guid] = new(true, Text: "one_family_detached"), [Marks.OccupancyGroups.Guid] = new(true, Text: "A-1"),
                        [Marks.GroupsSetForUse.Guid] = new(true, Text: "one_family_detached"),
                    };
                    var staleModel = model with { ProjectMarks = staleMarks };
                    var staleDraft = new SetupDraft();
                    staleDraft.Choose(Marks.Use, "bed_and_breakfast_inn");
                    var staleScreen = SetupScreen.Build(staleModel, sides, options, staleDraft);
                    Step(make(theme, []), "03c2_setup_groups_confirm_new_use", 740, dark, p =>
                    {
                        p.Setup(title, staleScreen, staleDraft);
                        Settle(p.View);
                        var form = FindAll<SetupView>(p.View).Single();
                        var said = FindAll<TextBlock>(form).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(staleScreen.Steps.SingleOrDefault(st => st.Field?.Mark == Marks.OccupancyGroups) is { Done: false }
                              && said.Any(t => t.Contains("confirm them for", StringComparison.Ordinal))
                              && FindAll<Button>(form).Any(b => b.IsVisible && (b.Content as string == GroupsFollowUse.KeepWords || FindAll<TextBlock>(b).Select(TextOf).Contains(GroupsFollowUse.KeepWords)))
                              && staleScreen.Needed.Contains(SetupScreen.GroupsStaleKey),
                              "03c2: groups ticked for a house, the use now a bed and breakfast: the step asks to confirm them, Keep offered, no check sent");
                        // the live eval's wording (#601): the use by its plain name, the tag "To confirm" (never "Needed" over
                        // groups shown), and the summary "groups to confirm" (never "blank")
                        var line = said.FirstOrDefault(t => t.Contains("confirm them for", StringComparison.Ordinal)) ?? "(none)";
                        var tags = FindAll<TextBlock>(form).Where(t => t.IsVisible && Equals(t.Tag, ProjectStep.NeededTag)).Select(TextOf).ToList();
                        var summary = SetupSummary.ProjectLine(staleScreen, staleDraft);
                        Check(line.EndsWith("confirm them for “Bed-and-breakfast inn”.", StringComparison.Ordinal)
                              && tags.Contains(SetupSteps.ConfirmWord)
                              && summary.Contains(SetupSummary.ConfirmGroupsWords, StringComparison.Ordinal),
                              $"03c2: the line names the use plainly ({line}), a step's tag says To confirm ({string.Join(" | ", tags)}), " +
                              $"the summary says groups to confirm ({summary})");
                    });
                    // GOD-64 live re-check: a project not saved yet, the use chosen (multiple family), R-2 accepted from it ("From
                    // the use"), then the use changed to a bed and breakfast: the groups wait to be confirmed, and no chip says
                    // they come from the use (it read as Gordium's suggestion of R-2 for the bed and breakfast)
                    var unsavedMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks);
                    foreach (var m in new[] { Marks.Use, Marks.OccupancyGroups, Marks.GroupsSetForUse })
                        unsavedMarks.Remove(m.Guid);
                    var unsavedModel = model with { ProjectMarks = unsavedMarks };
                    var unsavedDraft = new SetupDraft();
                    unsavedDraft.Choose(Marks.Use, "multiple_family");
                    unsavedDraft.Choose(Marks.OccupancyGroups, "R-2", SetupSources.Use);
                    GroupsFollowUse.Confirm(SetupScreen.Build(unsavedModel, sides, options, unsavedDraft), unsavedDraft);
                    unsavedDraft.Choose(Marks.Use, "bed_and_breakfast_inn");
                    var unsavedScreen = SetupScreen.Build(unsavedModel, sides, options, unsavedDraft);
                    Step(make(theme, []), "03c3_setup_groups_confirm_new_use_unsaved", 740, dark, p =>
                    {
                        p.Setup(title, unsavedScreen, unsavedDraft);
                        Settle(p.View);
                        var form = FindAll<SetupView>(p.View).Single();
                        var said = FindAll<TextBlock>(form).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(said.Any(t => t.Contains("confirm them for “Bed-and-breakfast inn”", StringComparison.Ordinal))
                              && !said.Contains(SetupSources.Use),
                              $"03c3: R-2 accepted for a multiple family dwelling, the use then a bed and breakfast: the groups wait, and no " +
                              $"\"{SetupSources.Use}\" chip beside them ({string.Join(" | ", said.Where(t => t.StartsWith("From", StringComparison.Ordinal)))})");
                    });
                    // GOD-59 and GOD-81: More facts follows the project's work. Existing building work: its topic first
                    // (open), the alteration level held under the prescriptive method kept in view, saying it isn't used
                    // and how to clear it (never cleared by the form); a new building: the topic, holding nothing, not drawn
                    {
                        var kept = model with
                        {
                            ProjectMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks)
                            {
                                [Marks.ExistingBuildingMethod.Guid] = new(true, Text: "Prescriptive"),
                                [Marks.AlterationLevel.Guid] = new(true, Text: "Level 2"),
                            },
                        };
                        var existingDraft = Filled(blank, "apartment");
                        existingDraft.Choose(Marks.ProjectWork, "Existing building work");
                        var existingScreen = SetupScreen.Build(kept, sides, options, existingDraft);
                        Step(make(theme, []), "03p_setup_more_facts_existing_work_first_apartment", 900, dark, p =>
                        {
                            p.Setup(title, existingScreen, existingDraft, [SetupPages.MoreFactsKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var folds = FindAll<Expander>(form).Where(e => e.IsVisible && Equals(e.Tag, MoreFactsStep.TopicTag)).ToList();
                            // the header's whole words (its first text is the count, "5": review of GOD-81), as 03q reads them
                            var names = folds.Select(e => string.Join(" ", FindAll<TextBlock>((DependencyObject)e.Header).Select(TextOf))).ToList();
                            Check(folds.Count > 0 && names[0].Contains(FactTopics.Existing, StringComparison.Ordinal) && folds[0].IsExpanded,
                                  $"03p: Existing building work's topic first and open ({string.Join(" | ", names)})");
                            var notes = FindAll<TextBlock>(folds[0]).Where(t => t.IsVisible && Equals(t.Tag, MoreFactsStep.MoreNoteLineTag)).Select(TextOf).ToList();
                            Check(notes.SequenceEqual([ExistingWorkFacts.NotUsedWords]),
                                  $"03p: the level held under the prescriptive method says it isn't used, once ({string.Join(" | ", notes)})");
                            var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                            scroll.ScrollToVerticalOffset(folds[0].TranslatePoint(new Point(0, 0), form).Y - 8);
                        });
                        var newDraft = Filled(blank, "apartment");
                        newDraft.Choose(Marks.ProjectWork, "New building");
                        var newScreen = SetupScreen.Build(model, sides, options, newDraft);
                        Step(make(theme, []), "03q_setup_more_facts_new_building_apartment", 900, dark, p =>
                        {
                            p.Setup(title, newScreen, newDraft, [SetupPages.MoreFactsKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var names = FindAll<Expander>(form).Where(e => e.IsVisible && Equals(e.Tag, MoreFactsStep.TopicTag))
                                .Select(e => string.Join(" ", FindAll<TextBlock>((DependencyObject)e.Header).Select(TextOf))).ToList();
                            Check(names.Count > 0 && !names.Any(n => n.Contains(FactTopics.Existing, StringComparison.Ordinal)),
                                  $"03q: a new building, its existing-work topic holding nothing, not drawn ({string.Join(" | ", names)})");
                        });
                        // GOD-232 (found live on the twelve-unit): Existing building work with a method and a change of
                        // occupancy answered, then New building: the facts still block the check, so their topic is drawn
                        // first and open, each saying why and how to settle it (before: last and folded, reached only by search)
                        var blocking = model with
                        {
                            ProjectMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks)
                            {
                                [Marks.ProjectWork.Guid] = new(true, Text: "Existing building work"),
                                [Marks.ExistingBuildingMethod.Guid] = new(true, Text: "Work area"),
                                [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
                            },
                        };
                        var backToNew = Filled(blank, "apartment");
                        backToNew.Choose(Marks.ProjectWork, "New building");
                        var blockingScreen = SetupScreen.Build(blocking, sides, options, backToNew);
                        Step(make(theme, []), "03r_setup_more_facts_new_beside_existing_facts_apartment", 900, dark, p =>
                        {
                            p.Setup(title, blockingScreen, backToNew, [SetupPages.MoreFactsKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var folds = FindAll<Expander>(form).Where(e => e.IsVisible && Equals(e.Tag, MoreFactsStep.TopicTag)).ToList();
                            var names = folds.Select(e => string.Join(" ", FindAll<TextBlock>((DependencyObject)e.Header).Select(TextOf))).ToList();
                            Check(folds.Count > 0 && names[0].Contains(FactTopics.Existing, StringComparison.Ordinal) && folds[0].IsExpanded,
                                  $"03r: New building beside facts only existing work has: their topic first and open ({string.Join(" | ", names)})");
                            var notes = folds.Count == 0 ? [] : FindAll<TextBlock>(folds[0]).Where(t => t.IsVisible && Equals(t.Tag, MoreFactsStep.MoreNoteLineTag)).Select(TextOf).ToList();
                            Check(notes.Count == 2 && notes.All(n => n.StartsWith("Only existing building work has this", StringComparison.Ordinal)),
                                  $"03r: the method and the change of occupancy each say why they block the check ({string.Join(" | ", notes)})");
                            if (folds.Count > 0)
                            {
                                var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                                scroll.ScrollToVerticalOffset(folds[0].TranslatePoint(new Point(0, 0), form).Y - 8);
                            }
                        });
                    }
                    // GOD-55 and GOD-80 (GOD-126 PR 3): one menu style. Existing work with a change of occupancy: the
                    // method a dropdown (its list open: it scrolls inside, the answer marked), the groups before the change
                    // the same box as the occupancy groups', ticked; no context menu anywhere on the step
                    {
                        var changeDraft = Filled(blank, "apartment");
                        changeDraft.Choose(Marks.ProjectWork, "Existing building work");
                        changeDraft.Choose(Marks.ChangeOfOccupancy, "Yes");
                        changeDraft.Choose(Marks.ExistingBuildingMethod, "Prescriptive");
                        changeDraft.Choose(Marks.PreviousOccupancyGroups, "B, R-3");
                        var changeScreen = SetupScreen.Build(model, sides, options, changeDraft);
                        Step(make(theme, []), "03r_setup_more_facts_one_menu_style_apartment", 900, dark, p =>
                        {
                            p.Setup(title, changeScreen, changeDraft, [SetupPages.MoreFactsKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var fold = FindAll<Expander>(form).FirstOrDefault(e => e.IsVisible && Equals(e.Tag, MoreFactsStep.TopicTag) && e.IsExpanded);
                            var method = fold is null ? null : FindAll<ComboBox>(fold).FirstOrDefault(c => c.IsVisible && Equals(c.Tag, AnswerSwitch.MenuTag)
                                && System.Windows.Automation.AutomationProperties.GetItemStatus(c) == "Prescriptive");
                            Check(method is not null, "03r: the existing building method is the one dropdown, Prescriptive shown");
                            var before = fold is null ? null : FindAll<System.Windows.Controls.Primitives.ToggleButton>(fold).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
                            var beforeSaid = before is null ? "" : string.Join(" ", FindAll<TextBlock>(before).Select(TextOf));
                            Check(before is not null && beforeSaid == "B, R-3",
                                  $"03r: the groups before the change are ticked in the groups' box, the list said on it (“{beforeSaid}”)");
                            Check(!FindAll<ContextMenu>(form).Any() && FindAll<Button>(form).All(b => !Equals(b.Tag, AnswerSwitch.MenuTag)),
                                  "03r: no context menu or menu button on the step: every menu is the dropdown");
                            if (method is not null)
                            {
                                var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                                scroll.ScrollToVerticalOffset(Math.Max(0, method.TranslatePoint(new Point(0, 0), form).Y - 120));
                                Settle(p.View);
                                var offset = scroll.VerticalOffset;
                                method.IsDropDownOpen = true;
                                Settle(p.View);
                                var items = method.Items.OfType<ComboBoxItem>().Where(i => i.Content is string).ToList();
                                Check(method.IsDropDownOpen && items.Any(i => i.IsSelected && Equals(i.Tag, "Prescriptive"))
                                      && items.Any(i => Equals(i.Tag, AnswerSwitch.ClearTag)) && Math.Abs(scroll.VerticalOffset - offset) < 1,
                                      "03r: the open list marks Prescriptive, ends with Clear answer, and the page stays still");
                            }
                        });
                    }
                    // the building checklist (plan A1): the "does it have X?" facts once, on one card; blank, then with
                    // "None of the others" ticked over two lines answered by hand (its other lines folded open)
                    Step(make(theme, []), "03d_setup_building_checklist_blank_apartment", 1150, dark, p =>
                    {
                        p.Setup(title, filled, draft, [SetupView.ChecklistMoreKey, SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building)]);
                        Settle(p.View);
                        ChecklistShown(p.View, "03d blank", filled, draft, stated: false);
                        // GOD-87: before the tick, the lines it will cover named under it (shortened), never only a count
                        var coversCard = FindAll<StackPanel>(FindAll<SetupView>(p.View).Single()).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
                        var coversSaid = coversCard is null ? null : FindAll<TextBlock>(coversCard).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, MoreFactsStep.NoneCoversTag)) is { } ct ? TextOf(ct) : null;
                        var coversWanted = BuildingChecklist.CoversWords(BuildingChecklist.NoneCovers(BuildingChecklist.Items(filled), draft, foldOpen: true));
                        Check(coversSaid is not null && coversSaid == coversWanted && coversSaid.StartsWith("Covers: ", StringComparison.Ordinal),
                              $"03d: under \"None of the others\" the lines it will cover, named (“{coversSaid}”)");
                        var form = FindAll<SetupView>(p.View).Single();
                        var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                        var card = FindAll<StackPanel>(form).Single(x => Equals(x.Tag, SetupView.ChecklistTag));
                        scroll.ScrollToVerticalOffset(card.TranslatePoint(new Point(0, 0), form).Y - 8);
                    });
                    var listed = Filled(blank, "apartment");
                    listed.Choose(Marks.FireRatedGlazing, "Yes");
                    listed.Choose(Marks.SmokeBarriers, "No");
                    listed.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
                        BuildingChecklist.Items(SetupScreen.Build(model, sides, options, listed)), listed));
                    var listedScreen = SetupScreen.Build(model, sides, options, listed);
                    Step(make(theme, []), "03e_setup_building_checklist_none_of_the_others_apartment", 1500, dark, p =>
                    {
                        p.Setup(title, listedScreen, listed, [SetupView.ChecklistMoreKey, SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building)]);
                        Settle(p.View);
                        ChecklistShown(p.View, "03e none of the others", listedScreen, listed, stated: true);
                        var form = FindAll<SetupView>(p.View).Single();
                        var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                        var card = FindAll<StackPanel>(form).Single(x => Equals(x.Tag, SetupView.ChecklistTag));
                        scroll.ScrollToVerticalOffset(card.TranslatePoint(new Point(0, 0), form).Y - 8);
                    });
                    // plan A3: the checklist biggest first, from the twelve-unit's real answer with its checklist left
                    // blank (make_apartment_answer.py twelve_unit_unstated: its setup_facts and setup_fact_rules, the
                    // facts that can still settle a row and how many rules each)
                    var twelveUnstatedPath = Path.Combine(answers, "twelve_unit_apartment_unstated_check_answer.json");
                    if (File.Exists(twelveUnstatedPath) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(twelveUnstatedPath)).RootElement.GetProperty("result").Clone() is var twelveRaw
                        && SetupSettles.ReadRules(twelveRaw) is { } twelveRules && SetupSettles.Read(twelveRaw) is { } twelveSettles)
                    {
                        var rankedScreen = SetupScreen.Build(model, sides, options, null, settles: twelveSettles, settleRules: twelveRules);
                        Step(make(theme, []), "03f_setup_building_checklist_biggest_first_apartment", 1150, dark, p =>
                        {
                            p.Setup(title, rankedScreen, new SetupDraft(), [SetupView.ChecklistMoreKey, SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building)]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
                            var rows = card is null ? [] : FindAll<DockPanel>(card).Where(d => Equals(d.Tag, SetupView.ChecklistRowTag)).ToList();
                            // C6 (eval 2026-12-15): each line says what its answer settles alone, the rules it settles
                            // only beside another answer said apart, a line that moves the whole check said in words;
                            // the lines settling rules alone first, the most first
                            var ranked = BuildingChecklist.Items(rankedScreen);
                            var said = rows.Select(r => FindAll<TextBlock>(r).FirstOrDefault(t => Equals(t.Tag, SetupView.ChecklistRulesTag)) is { } t ? TextOf(t) : null).ToList();
                            var alone = ranked.Where(i => i.Rules is > 0).Select(i => i.Rules!.Value).ToList();
                            var saidUnder = rows.Select(r => FindAll<TextBlock>(r).FirstOrDefault(t => Equals(t.Tag, SetupView.ChecklistRulesUnderTag)) is { } t ? TextOf(t) : null).ToList();
                            Check(rows.Count > 0 && said.Take(ranked.Count).SequenceEqual(ranked.Take(rows.Count).Select(BuildingChecklist.RulesBeside))
                                  && saidUnder.Take(ranked.Count).SequenceEqual(ranked.Take(rows.Count).Select(BuildingChecklist.RulesUnder))
                                  && alone.Count > 0 && alone.SequenceEqual(alone.OrderByDescending(n => n))
                                  && ranked.TakeWhile(i => i.Rules is > 0).Count() == alone.Count,
                                  $"03f: the checklist's lines biggest first by what each settles alone, each saying it ({string.Join(" | ", said)})");
                            Check(rows.All(r => BuildingChecklist.Items(rankedScreen).Any(i => System.Windows.Automation.AutomationProperties.GetName(r).StartsWith(i.Title, StringComparison.Ordinal)
                                                                                          && (i.Rules is null || twelveSettles.Contains(i.Mark.Feeds["building.".Length..])))),
                                  "03f: every line one the twelve-unit's check said can still settle a row (moot ones hidden)");
                            // each line's title keeps a readable width beside its count and answers (a long count once
                            // left the Elevators line's title a letter wide)
                            var titles = rows.SelectMany(r => FindAll<TextBlock>(r).Where(t => ranked.Any(i => i.Title == TextOf(t)))).ToList();
                            Check(titles.Count == rows.Count && titles.All(t => t.ActualWidth >= TitleLeast),
                                  $"03f: every line's title at least {TitleLeast} px wide ({string.Join(", ", titles.Where(t => t.ActualWidth < TitleLeast).Select(t => $"{TextOf(t)} {t.ActualWidth:0}"))})");
                            scrollTo(p, card);
                        });
                        // GOD-97: what the twelve-unit's check read the model to show none of, offered on its lines as readings
                        // to confirm, taken only by "Use what the model shows"
                        var readings = NoneReadings.Read(twelveRaw);
                        var readScreen = SetupScreen.Build(model, sides, options, null, settles: twelveSettles, settleRules: twelveRules,
                                                           noneReadings: readings);
                        Step(make(theme, []), "03g_setup_building_checklist_readings_apartment", 1150, dark, p =>
                        {
                            // the "N more" fold closed, as the card opens (Revit eval of #572: the twelve-unit's four
                            // readings sat under "17 more", unseen): each line carrying a reading is shown above it
                            p.Setup(title, readScreen, new SetupDraft(), [SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building)]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
                            Check(BuildingChecklist.Items(readScreen).TakeWhile(i => i.Hint is { ReadNone: true }).Count()
                                  == BuildingChecklist.Items(readScreen).Count(i => i.Hint is { ReadNone: true }),
                                  "03g: the lines carrying a reading come first, right under Use what the model shows");
                            var said = card is null ? [] : FindAll<TextBlock>(card).Where(t => t.IsVisible).Select(TextOf).ToList();
                            var offered = BuildingChecklist.Items(readScreen).Count(i => i.Hint is { ReadNone: true });
                            Check(readings.Count > 0 && offered > 0
                                  && said.Count(t => t.StartsWith(ChecklistFromModel.ReadNoneWords, StringComparison.Ordinal)) == offered,
                                  $"03g: each reading of none said on its line, to confirm ({offered} of {readings.Count} read)");
                            Check(BuildingChecklist.Items(readScreen).All(i => i.Blank(null) && !i.ModelUsed),
                                  "03g: nothing answered or used without the click");
                            // review round 3: a search hides lines, so the button that would state a reading's "none"
                            // hides with them, said; cleared, it is back
                            bool UseShown() => card is not null && FindAll<Button>(card).Any(b => Equals(b.Tag, SetupView.UseModelTag) && b.IsVisible);
                            bool HiddenSaid() => card is not null && FindAll<TextBlock>(card).Any(t => t.IsVisible && TextOf(t) == FactTopics.UseHiddenWords);
                            var search = FindAll<TextBox>(form).Single(b => Equals(b.Tag, MoreFactsStep.SearchTag));
                            var before = UseShown();
                            // typed, then Enter: the search applies at once (GOD-53: else 120 ms after typing pauses)
                            void Search(string words)
                            {
                                search.Text = words;
                                search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                                Settle(p.View);
                            }
                            Search("glazing");
                            var searching = (UseShown(), HiddenSaid());
                            Search("");
                            Check(before && searching == (false, true) && UseShown() && !HiddenSaid(),
                                  $"03g: Use what the model shows hides while a search hides lines (shown {before}, searching {searching})");
                            scrollTo(p, card);
                        });
                        // GOD-21 More facts: every optional fact with what its answer settles as the twelve-unit's check
                        // counted it, the most first, the top few shown and the rest under "N more facts"; each Yes / No
                        // switch with neither side selected (nothing answered yet)
                        var moreDraft = new SetupDraft();
                        Step(make(theme, []), "03m_setup_more_facts_counts_apartment", 900, dark, p =>
                        {
                            p.Setup(title, rankedScreen, moreDraft, [SetupPages.MoreFactsKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, MoreFactsStep.MoreFactsTag));
                            Check(card is not null && FindAll<TextBlock>(card).Any(t => TextOf(t) == MoreFacts.Note),
                                  "03m: the More facts card, its note on top");
                            var facts = MoreFacts.Items(rankedScreen, moreDraft);
                            // GOD-29 (design pass section 5): the facts by topic, the first topic open; inside it the facts in
                            // the screen's order (the most rules first), each saying what it settles
                            var topics = FactTopics.Group(facts);
                            var folds = FindAll<Expander>(form).Where(e => e.IsVisible && Equals(e.Tag, MoreFactsStep.TopicTag)).ToList();
                            var names = folds.Select(e => FindAll<TextBlock>((DependencyObject)e.Header).Select(TextOf).ToList()).ToList();
                            Check(topics.All(t => names.Any(n => n.Contains(t.Name))) && folds.Count(e => e.IsExpanded) == 1 && folds[0].IsExpanded,
                                  $"03m: one fold per topic, the first open ({string.Join(" | ", names.Select(n => n.FirstOrDefault()))})");
                            Check(!names.SelectMany(n => n).Any(w => w.StartsWith("0 ", StringComparison.Ordinal) || w.Contains(" of ", StringComparison.Ordinal)),
                                  "03m: a topic's count never says \"0 of\" (optional facts never read as overdue)");
                            var first = topics.FirstOrDefault(t => names[0].Contains(t.Name));
                            var rows = FindAll<DockPanel>(folds[0]).Where(d => d.IsVisible && Equals(d.Tag, MoreFactsStep.MoreFactTag)).ToList();
                            var said = rows.Select(r => FindAll<TextBlock>(r).FirstOrDefault(t => Equals(t.Tag, MoreFactsStep.MoreRulesTag)) is { } t ? TextOf(t) : null).ToList();
                            Check(first is not null && rows.Count == first.Facts.Count && said.SequenceEqual(first.Facts.Select(MoreFacts.RulesWords)),
                                  $"03m: the open topic's facts in order, each saying what it settles ({string.Join(" | ", said)})");
                            // each blank yes/no fact the No | Yes switch with neither side selected ("Not answered",
                            // GOD-54: never a toggle whose blank looks like No) and no undo arrow; a yes/no fact whose answers
                            // aren't Yes and No (the lot's survey: Survey or Tax map) is a menu, blank as "Choose…" (Decision 5:
                            // any other single answer is a menu)
                            var blank = rows.Select((r, k) => (r, f: first!.Facts[k].Field))
                                .Where(x => x.f.Kind == FieldKind.YesNo && x.f.Current is null && moreDraft.Chosen(x.f.Mark) is null).ToList();
                            var switchSaid = blank.Where(x => YesNoSwitchState.Fits(SetupSteps.Choices(x.f)))
                                .Select(x => (x.f.Mark.Name, Said: Switches.All(x.r).SingleOrDefault() is { } w
                                    ? $"{Switches.Status(w)}, sides {string.Join(" | ", Switches.Sides(w).Select(t => $"{t.Content}{(t.IsChecked == true ? " (selected)" : "")}"))}"
                                      + (Switches.Undo(w) is null ? "" : ", undo arrow")
                                    : "no switch",
                                    Ok: Switches.All(x.r).SingleOrDefault() is { } v && Switches.Status(v) == ChooseMenu.NotAnswered && Switches.NeitherSelected(v)
                                        && Switches.Sides(v).Select(t => t.Content as string).SequenceEqual(["No", "Yes"]) && Switches.Undo(v) is null)).ToList();
                            Check(switchSaid.Count > 0 && switchSaid.All(x => x.Ok),
                                  $"03m: every blank fact's switch reads No | Yes with neither side selected and no undo arrow ({string.Join("; ", switchSaid.Select(x => $"{x.Name}: {x.Said}"))})");
                            var menuSaid = blank.Where(x => !YesNoSwitchState.Fits(SetupSteps.Choices(x.f)))
                                .Select(x => (x.f.Mark.Name, Said: FindAll<ComboBox>(x.r).SingleOrDefault(b => Equals(b.Tag, AnswerSwitch.MenuTag)) is { } m
                                    ? System.Windows.Automation.AutomationProperties.GetItemStatus(m) : "no menu")).ToList();
                            Check(menuSaid.All(x => x.Said == ChooseMenu.NotAnswered),
                                  $"03m: every blank yes/no fact with other answers is a menu, not answered ({string.Join(", ", menuSaid.Select(x => $"{x.Name}: {x.Said}"))})");
                            Check(FindAll<TextBox>(form).Any(b => b.IsVisible && Equals(b.Tag, MoreFactsStep.SearchTag)), "03m: the search over the facts");
                            // T10: R101.2's "Designed to the Building Code" asked once: on the code books step once the books
                            // are listed, never here then; on step 4 while there is no list, the code books step then asking
                            // nothing (review of #611: never on neither step)
                            var four = MoreFacts.Asked(rankedScreen, moreDraft);
                            var allSaid = FindAll<TextBlock>(form).Select(TextOf).ToList();
                            var askedHere = four.Fields.Any(f => f.Mark == Marks.FollowsBuildingCode);
                            var optional = SetupSteps.MoreFields(rankedScreen).Concat(SetupSteps.OffTopicFields(rankedScreen))
                                                     .Any(f => f.Mark == Marks.FollowsBuildingCode);
                            Check(askedHere == (rankedScreen.Codes is null && optional)
                                  && (askedHere || !allSaid.Any(t => t.Contains("Designed to the Building Code", StringComparison.Ordinal))),
                                  $"03m: \"Designed to the Building Code\" asked once: on step 4 only while the books aren't listed (listed: {rankedScreen.Codes is not null}, a fact of this use: {optional}, asked here: {askedHere})");
                            // T10: one total: each topic's count, as its fold says it, adds up to the summary row's
                            var drawnTopics = FactTopics.Group(four.Facts).Select(t => (t.Name, Fields: t.Facts.Select(f => f.Field).ToList()))
                                .Append((Name: FactTopics.Building, Fields: four.Checklist.Select(i => i.Field).ToList())).Where(t => t.Fields.Count > 0).ToList();
                            var headsSay = drawnTopics.All(t => names.Any(n => n.Contains(t.Name)
                                && n.Contains(FactTopics.CountWords(t.Fields.Count(f => FactTopics.Answered(f, moreDraft)), t.Fields.Count))));
                            var counted = drawnTopics.Sum(t => t.Fields.Count);
                            // the row as it says it once the code books are listed (this render's options list none, so the row
                            // waits: its words then carry no total to compare)
                            var listed = rankedScreen with { Codes = [] };
                            var line = SetupSummary.MoreLine(listed, moreDraft);
                            var listedTotal = MoreFacts.Asked(listed, moreDraft).Total;
                            Check(headsSay && counted + four.OffTopic.Count == four.Total
                                  && line.Contains($" of {listedTotal} answered", StringComparison.Ordinal)
                                  && SetupSummary.MoreLine(rankedScreen, moreDraft) == SetupSummary.MoreWaits,
                                  $"03m: each topic's fold says its count, and they add up ({counted}, + {four.OffTopic.Count} folded) to the summary row's total (“{line}”)");
                            // T10: two facts settling the same rules say so on both lines, never two counts that look added
                            var sameNamed = four.Facts.Where(i => i.SameAs is not null).Select(MoreFacts.RulesWords)
                                .Concat(four.Checklist.Where(i => i.SameAs is not null).Select(BuildingChecklist.RulesWords)).ToList();
                            Check(sameNamed.All(w => w is not null && w.Contains("the same ", StringComparison.Ordinal)),
                                  $"03m: each fact settling the same rules as another says so ({sameNamed.Count}: {string.Join(" | ", sameNamed.Take(4))})");
                            scrollTo(p, card);
                        });
                    }
                    else
                    {
                        const string missingUnstated = "no twelve-unit answer with its checklist left blank, so renders 03f and 03m are left out (make it " +
                                                       "from the repository folder: python apps/revit_addin/tools/evals/make_apartment_answer.py twelve_unit_unstated)";
                        // on CI its pictures are wanted: a missing answer fails, never passes quietly (as the twelve-unit's)
                        if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                            Check(false, missingUnstated);
                        else
                            Console.WriteLine(missingUnstated);
                    }
                    // plan A2: the checklist pre-ticked from the model: an elevator and a ramp drawn (as a model would
                    // list them), suggested with what was found, a shaft none drawn said; "None of the others" never
                    // answers a drawn line none
                    {
                        var drawnModel = model with
                        {
                            Drawn = [new DrawnFeature(ChecklistFromModel.Elevator, "e1", "Elevator - Hydraulic : 3500 lb", "Specialty Equipment"),
                                     new DrawnFeature(ChecklistFromModel.Ramp, "r1", "Ramp 1:12", "Ramps")],
                        };
                        var drawnDraft = Filled(blank, "apartment");
                        drawnDraft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
                            BuildingChecklist.Items(SetupScreen.Build(drawnModel, sides, options, drawnDraft)), drawnDraft));
                        var drawnScreen = SetupScreen.Build(drawnModel, sides, options, drawnDraft);
                        Step(make(theme, []), "03g_setup_building_checklist_from_model_apartment", 1150, dark, p =>
                        {
                            p.Setup(title, drawnScreen, drawnDraft, [SetupView.ChecklistMoreKey, SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building),
                                                                     MoreFactsStep.NotFoundKey]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
                            var hints = card is null ? [] : FindAll<TextBlock>(card).Where(t => Equals(t.Tag, SetupView.ChecklistHintTag)).Select(TextOf).ToList();
                            // GOD-87: the shaft's "none found" said once under "Not found in model" (opened here), never on its line
                            var notFound = card is null ? [] : FindAll<TextBlock>(card).Where(t => t.IsVisible && Equals(t.Tag, MoreFactsStep.NotFoundLineTag)).Select(TextOf).ToList();
                            var fold = card is null ? null : FindAll<Expander>(card).SingleOrDefault(e => Equals(e.Tag, MoreFactsStep.NotFoundTag));
                            Check(hints.Any(h => h.StartsWith("From the model: Yes · " + ChecklistFromModel.ElevatorFamilies + ": ", StringComparison.Ordinal))
                                  && !hints.Any(h => h.StartsWith(ChecklistFromModel.NoneWords, StringComparison.Ordinal))
                                  && fold is not null && (fold.Header is TextBlock head && TextOf(head) == BuildingChecklist.NotFoundHeading
                                                          || fold.Header is DependencyObject h && FindAll<TextBlock>(h).Any(t => TextOf(t) == BuildingChecklist.NotFoundHeading))
                                  && notFound.Any(h => h.Contains(ChecklistFromModel.NoneWords + ": no Shaft Opening", StringComparison.Ordinal)),
                                  $"03g: the elevator suggested on its line, the shaft's none found under \"{BuildingChecklist.NotFoundHeading}\" with where it looked ({string.Join(" | ", hints)} / {string.Join(" | ", notFound)})");
                            // GOD-87: ticked, it names the lines it answers
                            var covers = card is null ? null : FindAll<TextBlock>(card).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, MoreFactsStep.NoneCoversTag)) is { } c ? TextOf(c) : null;
                            Check(covers == BuildingChecklist.CoversWords(BuildingChecklist.NoneCovers(BuildingChecklist.Items(drawnScreen), drawnDraft, foldOpen: true))
                                  && covers is not null && !covers.Contains("Elevators or lifts", StringComparison.Ordinal),
                                  $"03g: the statement names the lines it covers, never a drawn one (“{covers}”)");
                            var items = BuildingChecklist.Items(drawnScreen);
                            Check(items.Single(i => i.Mark == Marks.ElevatorsOrLifts).Blank(drawnDraft) && items.Single(i => i.Mark == Marks.NoRamps).Blank(drawnDraft),
                                  "03g: None of the others left the drawn lines blank (never none where one is drawn)");
                            Check(card is not null && FindAll<Button>(card).Any(b => Equals(b.Tag, SetupView.UseModelTag) && b.IsVisible),
                                  "03g: \"Use what the model shows\" offered");
                            // the statement's words count the lines it covers; the drawn ones said left, never "untick and tick again"
                            var texts = card is null ? [] : FindAll<TextBlock>(card).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(!texts.Any(t => t.Contains("more blank since", StringComparison.Ordinal))
                                  && texts.Any(t => t == "The 2 lines the model shows one on are left for you to answer."),
                                  "03g: the drawn lines said left to the architect, no \"tick again\" note");
                            scrollTo(p, card);
                        });
                    }
                    // #491's review: a line the check takes from the model (shafts drawn, the check says no answer can
                    // settle a row) stays on the card with nothing to answer, named so, and the card never says "Every
                    // line is answered." over it
                    {
                        // the facts held in the model, as after a Save (a draft that chooses an always-asked fact drops
                        // the check's answer, round 4 of #491's review), the elevators line answered No there too
                        var held = Filled(blank, "apartment");
                        held.Choose(Marks.ElevatorsOrLifts, "No");
                        held.Choose(Marks.NoRamps, "Yes");          // the ticks always on the card (never hidden by a check),
                        held.Choose(Marks.NoBasements, "Yes");      // answered too, so only the shafts line is left blank
                        held.Choose(Marks.NoAlternatingTreadDevices, "Yes");   // (on the card since GOD-97)
                        held.Choose(Marks.NoShipLadders, "Yes");
                        var takenMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks);
                        // the fields of the form as filled (the Building Code's, so the checklist's lines among them)
                        var (heldWrites, heldProblems) = held.Writes(SetupScreen.Build(model, sides, options, held).Fields);
                        Check(heldProblems.Count == 0 && heldWrites.Any(w => w.Mark == Marks.ElevatorsOrLifts) && heldWrites.Any(w => w.Mark == Marks.Use),
                              $"03h: the facts and the elevators line held in the model ({string.Join("; ", heldProblems)})");
                        foreach (var w in heldWrites)
                            takenMarks[w.Mark.Guid] = w.Value;
                        var takenModel = model with
                        {
                            ProjectMarks = takenMarks,
                            Drawn = [new DrawnFeature(ChecklistFromModel.Shaft, "s1", "Shaft Opening", "Shaft Openings")],
                        };
                        var takenDraft = new SetupDraft();
                        var takenScreen = SetupScreen.Build(takenModel, sides, options, takenDraft,
                                                            settles: new HashSet<string>(StringComparer.Ordinal) { "elevators" });
                        Check(BuildingChecklist.Items(takenScreen).Any(i => i.ModelUsed),
                              "03h: the scenario has a line the check takes from the model");
                        Step(make(theme, []), "03h_setup_building_checklist_taken_from_model_apartment", 740, dark, p =>
                        {
                            p.Setup(title, takenScreen, takenDraft, [SetupView.ChecklistMoreKey, SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Building)]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
                            var rows = card is null ? [] : FindAll<DockPanel>(card).Where(d => Equals(d.Tag, SetupView.ChecklistRowTag)).ToList();
                            var names = rows.Select(r => System.Windows.Automation.AutomationProperties.GetName(r)).ToList();
                            var shaft = BuildingChecklist.Items(takenScreen).SingleOrDefault(i => i.Mark == Marks.ShaftsOrFloorOpenings);
                            Check(shaft is not null && shaft.UsesModel(takenDraft) && names.Count(n => n == shaft.Title + BuildingChecklist.TakenFromModel) == 1
                                  && !names.Any(n => n.EndsWith(", blank", StringComparison.Ordinal)),
                                  $"03h: the shafts line on the card, named taken from the model, no line blank ({string.Join(" | ", names)})");
                            var texts = card is null ? [] : FindAll<TextBlock>(card).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(texts.Contains(BuildingChecklist.AllAnsweredOrFromModel) && !texts.Contains(BuildingChecklist.AllAnswered)
                                  && texts.Any(t => t.EndsWith(ChecklistFromModel.UsedWords, StringComparison.Ordinal)),
                                  "03h: the card says every line is answered or taken from the model, the shafts hint says Gordium uses it");
                            scrollTo(p, card);
                        });
                    }
                    // GOD-88: Other facts asks only what is left: the apartment draws doors and (here) 8 stairs, so the blank
                    // "no doors" tick isn't asked, and a saved "no stairs" Yes stays, said drawn against (never cleared)
                    {
                        var drawnMarks = new Dictionary<Guid, MarkValue>(model.ProjectMarks) { [Marks.NoStairs.Guid] = new(true, 1) };
                        var stairsModel = model with
                        {
                            ProjectMarks = drawnMarks,
                            StairsAndRailings = [.. Enumerable.Range(1, 8).Select(i => new DrawnFeature(NoneTicksDrawn.Stair, "s" + i, "Stair " + i, "Stairs"))],
                        };
                        var otherDraft = Filled(blank, "apartment");
                        var otherScreen = SetupScreen.Build(stairsModel, sides, options, otherDraft);
                        Step(make(theme, []), "03n_setup_other_facts_drawn_apartment", 900, dark, p =>
                        {
                            p.Setup(title, otherScreen, otherDraft, [SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Other)]);
                            Settle(p.View);
                            var form = FindAll<SetupView>(p.View).Single();
                            var fold = FindAll<Expander>(form).FirstOrDefault(e => Equals(e.Tag, MoreFactsStep.TopicTag)
                                && FindAll<TextBlock>((DependencyObject)e.Header).Any(t => TextOf(t) == FactTopics.Other));
                            var rows = fold is null ? [] : FindAll<DockPanel>(fold).Where(d => d.IsVisible && Equals(d.Tag, MoreFactsStep.MoreFactTag)).ToList();
                            var said = rows.SelectMany(r => FindAll<TextBlock>(r)).Select(TextOf).ToList();
                            var noDoors = otherScreen.Fields.Single(f => f.Mark == Marks.NoDoors);
                            var noStairs = otherScreen.Fields.Single(f => f.Mark == Marks.NoStairs);
                            Check(fold is not null && otherScreen.NoneDrawn.GetValueOrDefault(Marks.NoDoors.Guid) > 0
                                  && !said.Contains(SetupSteps.Question(noDoors) ?? noDoors.Label),
                                  $"03n: the blank \"no doors\" tick isn't asked while doors are drawn ({string.Join(" | ", said.Take(12))})");
                            var against = rows.SelectMany(r => FindAll<TextBlock>(r)).FirstOrDefault(t => Equals(t.Tag, MoreFactsStep.MoreDrawnTag));
                            Check(said.Contains(SetupSteps.Question(noStairs) ?? noStairs.Label) && against is not null
                                  && TextOf(against) == "Yes, but 8 stairs are drawn, so Gordium doesn't use it",
                                  $"03n: the saved \"no stairs\" Yes stays, said drawn against (“{(against is null ? null : TextOf(against))}”)");
                            scrollTo(p, fold);
                        });
                    }
                    Step(make(theme, []), "04_picking_street_edge_apartment", 520, dark, p =>
                    {
                        p.Setup(title, blank, new SetupDraft());
                        p.Picking(true);
                        Settle(p.View);
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.PickTag)), "picking: the card says what Revit waits for");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.PickFormStays), "picking: the form stays as it was");
                    });
                    Step(make(theme, []), "04c_picking_ended_apartment", 740, dark, p =>
                    {
                        p.Setup(title, blank, new SetupDraft());
                        p.Picking(true);
                        p.Picking(false);
                        Settle(p.View);
                        Check(!FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.PickTag)) && FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)),
                              "picking ended: the form back, the card gone");
                    });
                    // GOD-218: the Ground row's Place spot grades, under More facts' lot topic. Finished spot grades chosen
                    // over four plain markers: the button places finished ones, and the row says none of them yet and the
                    // four plain ones apart, not read; then Revit's pick, the card saying what it waits for
                    var groundDraft = new SetupDraft();
                    groundDraft.Choose(Marks.GroundFrom, "Finished spot grades");
                    var groundScreen = SetupScreen.Build(model, sides, options, groundDraft) with { Spots = new SpotCounts(4, 0) };
                    Step(make(theme, []), "04d_setup_ground_place_spot_grades_apartment", 900, dark, p =>
                    {
                        p.Setup(title, groundScreen, groundDraft, [SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Lot)]);
                        Settle(p.View);
                        var line = FindAll<StackPanel>(p.View).SingleOrDefault(w => w.IsVisible && Equals(w.Tag, MoreFactsStep.SpotsTag));
                        var button = line is null ? null : FindAll<Button>(line).SingleOrDefault(b => Equals(b.Tag, MoreFactsStep.SpotsButtonTag));
                        var state = line is null ? null : FindAll<TextBlock>(line).SingleOrDefault(t => Equals(t.Tag, MoreFactsStep.SpotsStateTag));
                        Check(button is not null && button.Content as string == "Place finished spot grades",
                              $"04d: the Ground row places the set Ground from names (“{button?.Content}”)");
                        Check(state is not null && TextOf(state) == SpotGrades.State(SpotKind.Finished, new SpotCounts(4, 0)),
                              $"04d: the row says none of the set placed and the other set's apart, not read (“{(state is null ? null : TextOf(state))}”)");
                        // GOD-218 PR 2: the plain spot grades' finished question in the same topic, said not read while
                        // Ground from says Finished spot grades (never sent then)
                        var asked = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(asked.Contains(SpotGrades.FinishedQuestion) && asked.Contains(SpotGrades.FinishedNotRead),
                              "04d: \"Spot grades are the finished ground (no regrading near the house)\" asked under Lot and site, said not read with Finished spot grades");
                        // the line under the whole Ground row, never beside its menu
                        var groundRow = (line?.Parent as StackPanel)?.Children[0] as DockPanel;
                        Check(groundRow is not null && Equals(groundRow.Tag, MoreFactsStep.MoreFactTag) && !FindAll<StackPanel>(groundRow).Contains(line!),
                              "04d: the place line sits under the Ground row, full width");
                        scrollTo(p, (FrameworkElement?)groundRow ?? line);
                    });
                    Step(make(theme, []), "04e_picking_spot_grades_apartment", 520, dark, p =>
                    {
                        p.Setup(title, groundScreen, groundDraft, [SetupPages.MoreFactsKey, MoreFactsStep.TopicKey(FactTopics.Lot)]);
                        p.Picking(true, SpotGrades.PickCard(SpotKind.Finished));
                        Settle(p.View);
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == SpotGrades.PickTitle(SpotKind.Finished)),
                              "04e: the card says Revit waits for the finished ground's clicks");
                        Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.PickTitle),
                              "04e: never the street edge's words");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith(SpotGrades.Declares, StringComparison.Ordinal)),
                              "04e: the card says first that placing finished spot grades declares the ground clicked the finished ground");
                        // review round 1: the link ends placing and keeps what was placed, so it never says Cancel
                        var links = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                        Check(links.Contains(SpotGrades.PickStop) && !links.Contains("Cancel") && links.Contains(SpotGrades.PickEsc),
                              $"04e: the card's link says {SpotGrades.PickStop}, and that the markers placed stay ({string.Join(" | ", links)})");
                    });
                }
                // GOD-6's Setup: the address first, looked up (the real lookup of 106 Ithaca Rd, recorded, and of an
                // address in the Town of Ithaca); the Sleeping rooms tab, each tick with why; the Codes tab from the
                // real worker's list, and left in view under a check's progress after Save; the slim Save button
                {
                    var (_, hm, hs) = Fixture(Path.Combine(fix, "setup_ithaca106.json"));
                    const string title = "106 Ithaca Rd";
                    var god = God6.Made.Value;
                    var real = god.Options ?? options;
                    if (god.House is { } house106)
                    {
                        var typed = new SetupDraft();
                        typed.Choose(Marks.Address, "106 Ithaca Rd");
                        var lookup106 = new AddressLookupState("106 Ithaca Rd", null, house106);
                        // what the lookup stands by, filled in by itself as the flow does (SetupFlow.AutoFill: Ben's walkthrough)
                        foreach (var (m, v, src) in ScreenOne.Fills(SetupScreen.Build(hm, hs, real, typed, lookup: lookup106), typed))
                            typed.Choose(m, v, src);
                        var found = SetupScreen.Build(hm, hs, real, typed, lookup: lookup106);
                        // GOD-109: the same project with zoning off (as shipped): its state and ZIP code, one zoning line,
                        // no street address, Look up or district
                        Step(make(theme, []), "02z_setup_zoning_off", 740, dark, p =>
                        {
                            using var off = ZoningSwitch.Scoped(false);
                            var offDraft = new SetupDraft();
                            offDraft.Choose(Marks.Address, "NY 14850");
                            p.Setup(title, SetupScreen.Build(hm, hs, real, offDraft), offDraft);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(FindAll<TextBox>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ProjectStep.StateZipTag) && b.Text == "NY 14850"),
                                  "02z: the state and ZIP code box, holding NY 14850");
                            Check(said.Any(t => t.StartsWith(ZoningSwitch.NotChecked, StringComparison.Ordinal)), "02z: one 'Zoning: not checked' line");
                            Check(!FindAll<TextBox>(p.View).Any(b => b.IsVisible && Equals(b.Tag, SetupView.AddressTag)), "02z: no street address box");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && b.Content is string c && c.StartsWith("Look up", StringComparison.Ordinal)), "02z: no Look up");
                            Check(!said.Any(t => t.Contains("district", StringComparison.OrdinalIgnoreCase)), "02z: no district asked");
                            Check(!said.Any(t => t.Contains("by hand", StringComparison.OrdinalIgnoreCase)), "02z: never 'by hand'");
                        });
                        Step(make(theme, []), "02d_setup_address_found_house", 740, dark, p =>
                        {
                            p.Setup(title, found, typed);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            // Ben's walkthrough, 2026-12-19: one short found line with a maps chip, no Use button, the sure
                            // district filled in with its map's chip, the rows open (the lookup answered)
                            Check(said.Any(t => t.StartsWith("Found 106 Ithaca R", StringComparison.Ordinal) && t.EndsWith(" · R-1b", StringComparison.Ordinal)),
                                  $"02d: one found line, the address and the district ({said.FirstOrDefault(t => t.StartsWith("Found", StringComparison.Ordinal))})");
                            Check(!said.Any(t => t.StartsWith("The City's zoning map shows", StringComparison.Ordinal) || t.StartsWith("Found: ", StringComparison.Ordinal)),
                                  "02d: the long found lines are in the chip's hover, not on the form");
                            var chips = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, SetupFrame.ChipTag)).ToList();
                            Check(chips.Any(c => c.ToolTip is TextBlock tip && TextOf(tip).Contains("checked", StringComparison.Ordinal)),
                                  "02d: the maps named on the found chip's hover");
                            var use = FindAll<Button>(p.View).Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
                            Check(!use.Any(u => (u ?? "").StartsWith("Use ", StringComparison.Ordinal)), $"02d: no Use button ({string.Join(" | ", use)})");
                            Check(found.Steps.Single(st => st.Field?.Mark == Marks.Zone).Done && typed.SourceOf(Marks.Zone) is { } zs && zs.StartsWith("From ", StringComparison.Ordinal),
                                  "02d: the district the lookup stands by filled in, with its map as source (written on Save)");
                            Check(FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).All(d => d.IsEnabled),
                                  "02d: the lookup answered, the rows are open");
                            var box = FindAll<TextBox>(p.View).Single(t => Equals(t.Tag, SetupView.AddressTag));
                            Check(box.Text == "106 Ithaca Rd", "02d: the address is the form's first input, as typed");
                            Check(box.TranslatePoint(new Point(0, 0), p.View).Y < FindAll<DockPanel>(p.View).First(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).TranslatePoint(new Point(0, 0), p.View).Y,
                                  "02d: the address above the first step row");
                        });
                        var used = new SetupDraft();
                        used.Choose(Marks.Address, "106 Ithaca Rd");
                        foreach (var (m, v, _) in house106.Offers(real.Zones))
                            used.Choose(m, v);                      // as they are filled in by itself
                        var chosen = SetupScreen.Build(hm, hs, real, used, lookup: new AddressLookupState("106 Ithaca Rd", null, house106));
                        Step(make(theme, []), "02e_setup_address_used_house", 740, dark, p =>
                        {
                            p.Setup(title, chosen, used);
                            Settle(p.View);
                            Check(chosen.Steps.Single(st => st.Field?.Mark == Marks.Zone).Done, "02e: Use chose R-1b (written on Save)");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string ?? "").StartsWith("Use ", StringComparison.Ordinal)),
                                  "02e: nothing left to use");
                            var save = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                            // Save writes 3 facts (the footer says so); waiting on the facts left, Start says so, never a greyed
                            // "Save 3 and check" (eval of the UX stack)
                            var left = chosen.Steps.Count(st => !st.Done);
                            Check(!save.IsEnabled && left > 0 && (save.Content as string) == (left == 1 ? "1 step left to set" : $"{left} steps left to set"),
                                  $"02e: Start says what it waits for ({save.Content})");
                            // screen 1's footer names what Continue waits for (Ben's walkthrough, 2026-12-19); Save is on the last step
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("Answer use", StringComparison.Ordinal) && TextOf(t).EndsWith(" to continue.", StringComparison.Ordinal)),
                                  "02e: the footer names the answers Continue waits for");
                        });
                    }
                    // a district the lookup isn't sure of: never filled in, asked on its own row (Ben's walkthrough, 2026-12-19)
                    if (god.House is { } unsure)
                    {
                        var doubted = unsure with { Statuses = new Dictionary<string, string>(unsure.Statuses) { ["zone"] = "needs_review" } };
                        var asked = new SetupDraft();
                        asked.Choose(Marks.Address, "106 Ithaca Rd");
                        var askLookup = new AddressLookupState("106 Ithaca Rd", null, doubted);
                        var none = ScreenOne.Fills(SetupScreen.Build(hm, hs, real, asked, lookup: askLookup), asked);
                        var askScreen = SetupScreen.Build(hm, hs, real, asked, lookup: askLookup);
                        Step(make(theme, []), "02d2_setup_address_unsure_house", 740, dark, p =>
                        {
                            p.Setup(title, askScreen, asked);
                            Settle(p.View);
                            Check(none.All(f => f.Mark != Marks.Zone) && !askScreen.Steps.Single(st => st.Field?.Mark == Marks.Zone).Done,
                                  "02d2: an unsure district is never filled in");
                            // said on the district's own field, with Confirm beside the picker (GOD-21 walkthrough, 05_step1_review)
                            var doubt = FindAll<WrapPanel>(p.View).FirstOrDefault(w => w.IsVisible && Equals(w.Tag, ProjectStep.ZoneDoubtTag));
                            Check(doubt is not null && FindAll<TextBlock>(doubt).Any(t => TextOf(t) == "Gordium isn't sure of the district (the map shows R-1b): confirm or change.")
                                  && FindAll<Button>(doubt).Select(b => b.Content as string).SequenceEqual(["Confirm R-1b", "Change"]),
                                  "02d2: said on the district's field: Gordium isn't sure of the district (the map shows R-1b) [Confirm R-1b] [Change]");
                            ZoneFramed(p, "02d2");
                            Check(!FindAll<WrapPanel>(p.View).Any(w => w.IsVisible && Equals(w.Tag, ProjectStep.AskTag)), "02d2: said once, on the field");
                        });
                        // the walkthrough's case: the doubted district already on the field (held in Project Information, or
                        // Accepted): still said there, the step not done and no check run on it until Confirm or a change
                        var held = new SetupDraft();
                        held.Choose(Marks.Address, "106 Ithaca Rd");
                        held.Choose(Marks.Zone, "R-1b", SetupSources.Found(doubted, Marks.Zone));   // as Accept fills it
                        var heldScreen = SetupScreen.Build(hm, hs, real, held, lookup: askLookup);
                        Step(make(theme, []), "02d3_setup_address_unsure_held_house", 740, dark, p =>
                        {
                            p.Setup(title, heldScreen, held);
                            Settle(p.View);
                            Check(!heldScreen.Steps.Single(st => st.Field?.Mark == Marks.Zone).Done && SetupGate.NeverSent(heldScreen.Needed),
                                  "02d3: a doubted district on the field is not done, and no check runs on it");
                            var doubt = FindAll<WrapPanel>(p.View).FirstOrDefault(w => w.IsVisible && Equals(w.Tag, ProjectStep.ZoneDoubtTag));
                            Check(doubt is not null && FindAll<TextBlock>(doubt).Any(t => TextOf(t) == ScreenOne.DoubtWords)
                                  && FindAll<Button>(doubt).Select(b => b.Content as string).SequenceEqual(["Confirm R-1b", "Change"]),
                                  "02d3: Gordium isn't sure of the district: confirm or change. [Confirm R-1b] [Change], on the field");
                            ZoneFramed(p, "02d3");
                            var chips = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(!chips.Any(t => t.Contains("used live", StringComparison.Ordinal)) && chips.Any(t => t.EndsWith(", not sure", StringComparison.Ordinal)),
                                  "02d3: the district's chip says the map is not sure, never \"used live\"");
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("Confirm or change the zoning district", StringComparison.Ordinal)),
                                  "02d3: the footer says Continue waits for the district's confirmation");
                        });
                    }
                    // the address changed after the lookup: what was found is said as another address's, nothing offered
                    // (review round 2: Save could write a new address with the old one's district)
                    if (god.House is { } before)
                    {
                        var moved = new SetupDraft();
                        moved.Choose(Marks.Address, "110 Ithaca Rd");
                        var stale = SetupScreen.Build(hm, hs, real, moved, lookup: new AddressLookupState("106 Ithaca Rd", null, before));
                        Step(make(theme, []), "02h_setup_address_changed_house", 740, dark, p =>
                        {
                            p.Setup(title, stale, moved);
                            Settle(p.View);
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Found for 106 Ithaca Rd, not the address above: Look up again."),
                                  "02h: a lookup of another address is said as such");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string ?? "").StartsWith("Use ", StringComparison.Ordinal)),
                                  "02h: nothing offered from another address's lookup");
                        });
                    }
                    if (god.Outside is { } town)
                    {
                        var typed = new SetupDraft();
                        typed.Choose(Marks.Address, "953 Danby Rd");
                        var outside = SetupScreen.Build(hm, hs, real, typed, lookup: new AddressLookupState("953 Danby Rd", null, town));
                        Step(make(theme, []), "02f_setup_address_outside_house", 740, dark, p =>
                        {
                            p.Setup(title, outside, typed);
                            Settle(p.View);
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("Town of Ithaca", StringComparison.Ordinal)),
                                  "02f: an address outside the City says so, in the lookup's words");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string ?? "").StartsWith("Use ", StringComparison.Ordinal)),
                                  "02f: nothing offered from an address outside the City");
                        });
                    }
                    // the Sleeping rooms tab: a two-storey house's rooms, ticked from their names and a bed, each with why;
                    // Save writes the ticks Yes and leaves the rest blank until the architect says they aren't (never a No
                    // of Gordium's)
                    {
                        var rooms = God6Data.RoomsModel();
                        var seen = new SetupDraft();
                        seen.SeeRooms(SleepingRooms.Rows(rooms, seen));
                        var screen = SetupScreen.Build(rooms, [], real, seen);
                        Step(make(theme, []), "05_setup_sleeping_rooms_house", 900, dark, p =>
                        {
                            p.Setup(title, screen, seen, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                            Settle(p.View);
                            // GOD-21's Rooms & openings: the sleeping rooms an item (a NEEDS YOU card while a room is left blank),
                            // its Review the rooms by level, one 28 px row a room, why on its hover, the tick's source in a chip
                            // its own page (GOD-21's list pages): "‹ Back" and its name on top, in place of step 3's cards
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, RoomsStep.PageTitleTag) && TextOf(t) == "Sleeping rooms")
                                  && FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.PageBackTag))
                                  && !FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.ReviewTag)),
                                  "05: the sleeping rooms on their own page, Back and their name on top, no card beside them");
                            var roomRows = FindAll<CheckBox>(p.View).Where(d => d.IsVisible && Equals(d.Tag, RoomsStep.RoomTag)).ToList();
                            var rows = roomRows.Count;
                            Check(rows == screen.Rooms.Count && rows == 9, $"05: every room drawn has its row ({rows})");
                            Check(roomRows.All(r => r.Parent is FrameworkElement { Parent: Border pill } && pill.ActualHeight >= RoomsStep.RowHeight - 4 && pill.ActualHeight < 2 * RoomsStep.RowHeight + 1),
                                  "05: each room a compact chip, one line or two (its name never cut short)");
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            var whys = roomRows.Select(r => (r.ToolTip as TextBlock)?.Text).ToList();
                            foreach (var why in new[] { "Ticked because its name says Bedroom", "Ticked because its name says BR", "Ticked because its name says Nursery",
                                                        "Ticked because a bed is drawn in it (Bunk Bed: Twin)", "Not ticked: its name says Bedroom, but also closet",
                                                        "Marked not a sleeping room" })
                                Check(whys.Contains(why), $"05: \"{why}\" said on its room's hover");
                            // GOD-21 idea 2: Gordium's own ticks (names, a bed) say pre-ticked, the saved No "No" (GOD-76: on the chip)
                            var suggested = FindAll<TextBlock>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.SuggestedTag));
                            Check(suggested == 4, $"05: each tick Gordium read (3 names, 1 bed) says suggested ({suggested})");
                            var nos = FindAll<TextBlock>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.NoTag));
                            Check(nos == 1, $"05: the room marked not a sleeping room shows No beside its box ({nos})");
                            var boxes = FindAll<CheckBox>(p.View).Where(c => c.IsVisible && Equals(c.Tag, RoomsStep.RoomTag)).ToList();
                            Check(boxes.Count(c => c.IsChecked == true) == 4 && boxes.Count(c => c.IsChecked == false) == 1 && boxes.Count(c => c.IsChecked is null) == 4,
                                  "05: each chip holds its answer: 4 Yes, the saved No, the 4 not answered blank (never No)");
                            // GOD-76: a drawn check on each Yes, an empty outline on each blank, a draft dot on each unsaved pre-tick,
                            // a Mark No on every chip not No; no question mark anywhere
                            var checks = FindAll<Border>(p.View).Count(b => b.IsVisible && Equals(b.Tag, RoomsStep.YesTag) && b.Child is System.Windows.Shapes.Path);
                            var drafts = FindAll<System.Windows.Shapes.Ellipse>(p.View).Count(e => e.IsVisible && Equals(e.Tag, RoomsStep.DraftTag));
                            var markNos = FindAll<Button>(p.View).Count(b => b.IsVisible && Equals(b.Tag, RoomsStep.MarkNoTag));
                            Check(checks == 4 + 1 && drafts == 4 && markNos == 8 && !roomRows.SelectMany(r => FindAll<TextBlock>(r)).Any(t => TextOf(t).Contains('?', StringComparison.Ordinal)),
                                  $"05: a check on each Yes (and the key's), a draft dot on Gordium's 4 unsaved pre-ticks, Mark No on the 8 chips not No, no ? ({checks}, {drafts}, {markNos})");
                            // inside the card, no drop-down (Ben, 2026-12-19): the chips' key drawn, a pre-tick named for what Save does;
                            // the key itself never teaches tick and untick (GOD-76: a click, again blank, Mark No). The foot's
                            // "The unticked ones are No" is the architect's statement, not the key, so only the key's words are read.
                            var keyPanel = FindAll<WrapPanel>(p.View).SingleOrDefault(k => k.IsVisible && Equals(k.Tag, RoomsStep.ChipLegendTag));
                            var keySaid = keyPanel is null ? new List<string>() : FindAll<TextBlock>(keyPanel).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(FindAll<System.Windows.Controls.Primitives.Popup>(p.View).All(x => x.TemplatedParent is ComboBox)
                                  && keySaid.Contains(TickBoxes.TapWords) && keySaid.Contains(TickBoxes.PreTickedLegend)
                                  && said.Count(t => t == TickBoxes.PreTickedWord) == 4
                                  && !keySaid.Any(t => t.Contains("untick", StringComparison.OrdinalIgnoreCase) || t.Contains("Tap a room", StringComparison.Ordinal)),
                                  "05: the rooms inside the card as chips, with their key; Gordium's 4 ticks say pre-ticked (Save marks them)");
                            var blanks = FindAll<Border>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.BlankTag) && t.Child is null);
                            Check(blanks == 4 + 1, $"05: each room not answered an empty outline (never drawn as a No), and the key's ({blanks})");
                            Check(said.Contains("Level 1") && said.Contains("Level 2") && !said.Contains("LEVEL 1"),
                                  "05: the rooms under a plain label for each level (no heading rows, no fold)");
                            var save = FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, RoomsStep.SaveListTag));
                            Check(save?.ToolTip is string saveTip && saveTip.StartsWith("Marks 4 rooms as sleeping rooms.", StringComparison.Ordinal)
                                  && save.Content as string == "Save 4 rooms",
                                  "05: the page's Save says it marks the ticked rooms only");
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.NotAnsweredTag))
                                  && said.Contains(ListPages.ChipsWhy),
                                  "05: the amber line says what a room not answered leaves (never written No)");
                            var ask = FindAll<TextBlock>(p.View).SingleOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.AskTag));
                            var head = FindAll<StackPanel>(p.View).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, RoomsStep.PageHeadTag));
                            Check(said.Contains("4 Yes · 1 No · 4 not answered") && !said.Contains(TickBoxes.NotAnsweredLine(4))
                                  && ask is not null && TextOf(ask) == TickBoxes.Ask(RoomsMarks.SleepingKey) && head is not null && FindAll<TextBlock>(head).Contains(ask)
                                  && FindAll<CheckBox>(head).Any(c => c.IsVisible && Equals(c.Tag, RoomsStep.NeedsOnlyTag)),
                                  "05: the task under the page's heading, the head's counts (4 Yes · 1 No · 4 not answered) beside Hide answered, once");
                            var allNo = FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, RoomsStep.AllNoTag));
                            Check(allNo is { IsEnabled: true } && (allNo.ToolTip as string ?? "").Contains("3 rooms", StringComparison.Ordinal),
                                  "05: \"The unticked ones are No\" offered for the 3 it may cover (never the closet, named for a bedroom), never made for the architect");
                        }, width: 680);
                        // GOD-76: every answer a chip can show, on the chip itself: the architect's Yes and Mark No (each with
                        // the draft dot), the model's saved Yes (clicked: the page says how to change it) and saved No (no
                        // dot), Gordium's pre-ticks (pre-ticked, a dot), a pre-tick cleared to blank and the blanks (outlines)
                        {
                            var heldRooms = rooms with
                            {
                                Marked = [.. rooms.Marked.Select(e => e.UniqueId == "nursery"
                                    ? e with { Instance = new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, 1) } } : e)],
                            };
                            var chipsDraft = new SetupDraft();
                            chipsDraft.SeeRooms(SleepingRooms.Rows(heldRooms, chipsDraft));
                            chipsDraft.TickRoom("living", true);          // a click on a blank: Yes, not saved
                            chipsDraft.TickRoom("kitchen", false);        // Mark No: No, not saved
                            chipsDraft.LeaveRoomBlank("bed2");            // a click on Gordium's pre-tick: blank
                            var chipsScreen = SetupScreen.Build(heldRooms, [], real, chipsDraft);
                            Step(make(theme, []), "05r_setup_room_chips_answers_house", 900, dark, p =>
                            {
                                p.Setup(title, chipsScreen, chipsDraft, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey), RoomChips.HeldKey("nursery")]);
                                Settle(p.View);
                                var chips = FindAll<CheckBox>(p.View).Where(c => c.IsVisible && Equals(c.Tag, RoomsStep.RoomTag)).ToList();
                                CheckBox ChipOf(string name) => chips.Single(c => System.Windows.Automation.AutomationProperties.GetName(c).StartsWith(name + " (", StringComparison.Ordinal));
                                bool Has<T>(CheckBox c, string tag) where T : FrameworkElement => FindAll<T>((DependencyObject)((FrameworkElement)c.Parent).Parent).Any(x => x.IsVisible && Equals(x.Tag, tag));
                                var living = ChipOf("Living");
                                Check(living.IsChecked == true && Has<Border>(living, RoomsStep.YesTag) && Has<System.Windows.Shapes.Ellipse>(living, RoomsStep.DraftTag),
                                      "05r: a room clicked Yes shows a check and the draft dot (not saved yet)");
                                var kitchen = ChipOf("Kitchen");
                                Check(kitchen.IsChecked == false && Has<TextBlock>(kitchen, RoomsStep.NoTag) && Has<System.Windows.Shapes.Ellipse>(kitchen, RoomsStep.DraftTag)
                                      && !Has<Button>(kitchen, RoomsStep.MarkNoTag),
                                      "05r: a room marked No says No, with the draft dot, and no Mark No of its own");
                                var office = ChipOf("Office");
                                Check(office.IsChecked == false && Has<TextBlock>(office, RoomsStep.NoTag) && !Has<System.Windows.Shapes.Ellipse>(office, RoomsStep.DraftTag),
                                      "05r: the model's saved No says No, no draft dot");
                                var nursery = ChipOf("Nursery");
                                Check(nursery.IsChecked == true && !Has<System.Windows.Shapes.Ellipse>(nursery, RoomsStep.DraftTag) && Has<Button>(nursery, RoomsStep.MarkNoTag),
                                      "05r: the model's saved Yes: a check, no draft dot, its Mark No");
                                var bed2 = ChipOf("BR 2");
                                Check(bed2.IsChecked is null && Has<Border>(bed2, RoomsStep.BlankTag) && !Has<System.Windows.Shapes.Ellipse>(bed2, RoomsStep.DraftTag)
                                      && ((bed2.ToolTip as TextBlock)?.Text ?? "").StartsWith("Left blank by you", StringComparison.Ordinal),
                                      "05r: Gordium's pre-tick cleared by a click: an empty outline, no dot, why on hover");
                                var bed1 = ChipOf("Bedroom 1");
                                Check(bed1.IsChecked == true && Has<TextBlock>(bed1, RoomsStep.SuggestedTag) && Has<System.Windows.Shapes.Ellipse>(bed1, RoomsStep.DraftTag),
                                      "05r: Gordium's pre-tick: a check, pre-ticked, the draft dot (Save writes it)");
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(said.Contains(RoomChips.HeldWords("Nursery (204)")) || said.Any(t => t.StartsWith("Nursery", StringComparison.Ordinal) && t.Contains("is saved Yes in the model", StringComparison.Ordinal)),
                                      "05r: a click on the saved Yes said: nothing changed, Mark No or Revit changes it");
                                Check(said.Contains(TickBoxes.TapWords) && said.Contains(RoomChips.DraftWords) && said.Contains("not answered"),
                                      "05r: the key: Yes, No, not answered, not saved yet, and what a click and Mark No do");
                            }, width: 680);
                        }
                        var stated = new SetupDraft();
                        stated.SeeRooms(SleepingRooms.Rows(rooms, stated));
                        stated.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(rooms, stated), stated));   // as the tick does
                        var both = SetupScreen.Build(rooms, [], real, stated);
                        Step(make(theme, []), "05c_setup_sleeping_rooms_stated_house", 900, dark, p =>
                        {
                            p.Setup(title, both, stated, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.SaveListTag)
                                                                   && (b.ToolTip as string ?? "").StartsWith("Marks 4 rooms as sleeping rooms and 3 as not.", StringComparison.Ordinal)),
                                  "05c: with the architect's statement, Save marks the others not sleeping rooms");
                            // GOD-76: the head counts Yes / No / not answered (no "1 of 9 not answered yet" on a chip page); the
                            // statement covers the 3 others, the closet still the 1 not answered, named on its own line
                            Check(said.Contains("4 Yes · 4 No · 1 not answered") && SleepingRooms.LeftOutWords(SleepingRooms.Rows(rooms, stated), stated) is { } leftOut
                                  && leftOut.Contains("Bedroom 1 closet (203)", StringComparison.Ordinal) && said.Contains(leftOut),
                                  "05c: a room named for a bedroom (its closet) is never in the statement: still not answered, and named");
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.TakeBackTag)), "05c: the statement can be taken back");
                        });
                        {
                            var folded = new SetupDraft();
                            var foldedScreen = SetupScreen.Build(rooms, [], real, folded);
                            Step(make(theme, []), "05d_setup_rooms_every_level_shown_house", 700, dark, p =>
                            {
                                // every room shown inside the card (no fold, no drop-down: Ben, 2026-12-19)
                                p.Setup(title, foldedScreen, folded, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                                Settle(p.View);
                                var rows = FindAll<CheckBox>(p.View).Count(d => d.IsVisible && Equals(d.Tag, RoomsStep.RoomTag));
                                Check(rows == foldedScreen.Rooms.Count, $"05d: every room shown in the card ({rows})");
                                Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.LevelTag)), "05d: no fold buttons");
                                // closed, no room is drawn and no statement can be made
                                p.Setup(title, foldedScreen, folded, [SetupView.RoomsTab]);
                                Settle(p.View);
                                Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.AllNoTag)),
                                      "05d: closed, the statement isn't drawn");
                            }, width: 680);
                        }
                        // the apartment's rooms and its doors and windows: the marks the model can't show, under the rooms
                        {
                            var (_, flatsModel, flatsSides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
                            var marksDraft = new SetupDraft();
                            var marksScreen = SetupScreen.Build(flatsModel, flatsSides, real, marksDraft);
                            Step(make(theme, []), "05e_setup_rooms_and_marks_apartment", 900, dark, p =>
                            {
                                p.Setup("Four-unit apartment", marksScreen, marksDraft, [SetupView.RoomsTab]);
                                Settle(p.View);
                                var expected = RoomsMarks.Marks(marksScreen);
                                var sleepingDone = RoomsMarks.SleepingDone(marksScreen.Rooms, marksDraft);
                                var needs = expected.Count(l => !l.Done) + (sleepingDone ? 0 : 1);
                                var cards = FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, RoomsStep.NeedsTag));
                                Check(expected.Count > 0 && cards == needs, $"05e: one NEEDS YOU card per item not done ({cards} of {needs})");
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                // no question heading (Ben, 2026-12-20: the step label says what the screen is), nor in the body
                                Check(said.Count(t => t == RoomsMarks.Question) == 0, $"05e: no question heading ({said.Count(t => t == RoomsMarks.Question)})");
                                Check(said.Contains(RoomsMarks.NeedsHeading(needs)), $"05e: the NEEDS YOU heading ({RoomsMarks.NeedsHeading(needs)})");
                                // a chip or menu list's card says its page's count (walkthrough test16), or its own count words (the exits, a room
                                // to clear), as the add-in works it out; any other, its own line
                                string CardSays(ChecklistLine l) => FlatTicks.Applies(l) ? FlatTicks.CardLine(l, marksDraft)
                                    : l.YesNo.Count > 0 || l.Picks.Count > 0 ? ListPages.CardLine(marksScreen, marksDraft, l)
                                    : RoomsMarks.NeedsLine(l);
                                var missing = expected.Where(l => !l.Done).SelectMany(l => new[] { RoomsMarks.PlainName(l), CardSays(l) })
                                                      .Where(w => !said.Contains(w)).ToList();
                                Check(missing.Count == 0, "05e: each card by its plain name and its one status line" + (missing.Count == 0 ? "" : " (missing: " + string.Join(" | ", missing) + ")"));
                                Check(expected.All(l => l.Key != SetupSteps.SleepingRoomsKey), "05e: the sleeping rooms are their own item, never a mark twice");
                                // nothing accepted from a closed card (never a blind write)
                                Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.AcceptAllTag)), "05e: Accept all only inside a Review");
                                Check(!said.Contains("Do this later") && said.Contains(RoomsMarks.BlankNote), "05e: no Do this later; a blank never passes, said");
                            });
                            // GOD-74: the clear opening's page, each type's stamp as the check reads it. A door type stamped by the
                            // trial's Record houses (a valid stamp, its Clear source "made up") and a window type an architect
                            // confirmed: the door named a test stamp and not counted; the window counted, with its source shown
                            const string recordHouses = ClearStamp.TestBy;
                            const string madeUp = "the maker's clear opening (made up: the less favourable of house.yaml's drawn and stated clear opening, as the measuring code works it out)";
                            MarkedElement Stamped(string id, bool door, string family, string name, string type, double w, double h, string op,
                                                  double cw, double ch, double? off, string source, string by) =>
                                new()
                                {
                                    UniqueId = id, BuiltInCategory = door ? Marks.Doors : Marks.Windows, Name = name, Family = family, TypeUniqueId = type,
                                    TypeWidth = w, TypeHeight = h,
                                    Type = new Dictionary<Guid, MarkValue>
                                    {
                                        [Marks.Operation.Guid] = new(true, Text: op), [Marks.ClearWidth.Guid] = new(true, Number: cw),
                                        [Marks.ClearHeight.Guid] = new(true, Number: ch), [Marks.ClearSource.Guid] = new(true, Text: source),
                                        [Marks.ClearOffset.Guid] = off is { } o ? new(true, Number: o) : new(false),
                                        [Marks.ClearConfirmed.Guid] = new(true, Text: ClearStamp.Make(new ClearValues(type, w, h, op, cw, ch, off, source, Door: door), by, "2026-12-21")),
                                    },
                                };
                            var stampedWindow = Stamped("clear-w1", false, "Casement", "36 x 60", "clear-tw", 3, 5, "Casement", 2.9, 4.5, 2.0,
                                                        "Andersen 400 Series casement CN35, net clear opening (catalogue p.12)", "An Architect");
                            var recordDoors = new[] { "clear-d1", "clear-d2" }.Select(id => Stamped(id, true, "Single-Flush", "36 x 81", "clear-td", 3, 6.75,
                                                        "Side-hinged", 2.667, 6.5, null, madeUp, recordHouses)).ToList();
                            // a door type stamped on an eval's assumption (MarksRequest, as the twelve-unit sample's): To confirm
                            // (GOD-74 live re-check; docs/revit/ui_design_pass.md, "The marking checklist")
                            var evalDoor = Stamped("clear-d3", true, "Single-Flush", "36 x 84", "clear-te", 3, 7, "Side-hinged", 2.792, 6.938, null,
                                                   "the architect's door schedule", "eval assumption (Gordium standing in for a careful architect)");
                            foreach (var (label, opening) in new[] { ("05q_setup_clear_opening_test_stamp_apartment", recordDoors.Append(evalDoor).Append(stampedWindow).ToList()),
                                                                     ("05r_setup_clear_opening_confirmed_sources_apartment", new List<MarkedElement> { stampedWindow }) })
                            {
                                var clearModel = flatsModel with { Marked = [.. flatsModel.Marked.Where(e => e.BuiltInCategory != Marks.Doors && e.BuiltInCategory != Marks.Windows), .. opening] };
                                var clearDraft = new SetupDraft();
                                var clearScreen = SetupScreen.Build(clearModel, flatsSides, real, clearDraft);
                                Step(make(theme, []), label, 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", clearScreen, clearDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("clear_opening")]);
                                    Settle(p.View);
                                    var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    var line = clearScreen.Lines.Single(l => l.Key == "clear_opening");
                                    var test = opening.Count > 1;
                                    Check(line.Set == 1 && line.Total == (test ? 3 : 1),
                                          $"{label[..3]}: only the architect's stamp counts ({line.Set} of {line.Total})");
                                    Check(said.Any(t => t.Contains("confirmed by An Architect on 2026-12-21, Clear source “Andersen 400 Series", StringComparison.Ordinal)),
                                          $"{label[..3]}: the confirmed type shows its Clear source");
                                    Check(!test || said.Any(t => t.Contains("test stamp", StringComparison.Ordinal) && t.Contains("made up", StringComparison.Ordinal)
                                                               && t.Contains("the check takes no size from it", StringComparison.Ordinal)),
                                          $"{label[..3]}: the Record houses door named a test stamp, with its made-up source, never taken");
                                    // each unconfirmed type's tag beside its name on the page (GOD-74 live re-check: only a done line had them)
                                    var tags = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.UnsetTypeTag))
                                                                      .Select(b => TextOf((TextBlock)b.Child)).ToList();
                                    Check(!test || tags.Contains(SetupFacts.TestStampTag) && tags.Contains(SetupFacts.ToConfirmTag),
                                          $"{label[..3]}: the Test stamp and To confirm tags beside their types ({string.Join(", ", tags)})");
                                    Check(!test || said.Any(t => t.Contains("to confirm: set by eval assumption (Gordium standing in for a careful architect)", StringComparison.Ordinal)),
                                          $"{label[..3]}: the eval-stamped type is To confirm, naming who set it");
                                }, width: 680);
                            }
                            // GOD-21 idea 2: Locked rooms opened as tick boxes, every room not answered (the model holds no Can be
                            // locked): nothing ticked, no "No" beside any, the amber line counting them all
                            if (marksScreen.Lines.FirstOrDefault(l => l.Key == "can_be_locked") is { YesNo.Count: > 0 } lockedLine)
                                Step(make(theme, []), "05g_setup_locked_rooms_ticks_apartment", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", marksScreen, marksDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("can_be_locked")]);
                                    Settle(p.View);
                                    var ticks = TickBoxes.Of(lockedLine, marksDraft);
                                    var boxes = FindAll<CheckBox>(p.View).Where(c => c.IsVisible && Equals(c.Tag, RoomsStep.RoomTag)).ToList();
                                    Check(boxes.Count >= ticks.Boxes.Count && boxes.Count(c => c.IsChecked == true) == ticks.Boxes.Count(b => b.Answer == TickAnswer.Yes),
                                          $"05g: each room a box, ticked only where Yes ({boxes.Count})");
                                    var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(ticks.NotAnswered == 0 || said.Contains(ListPages.ChipsWhy),
                                          $"05g: the amber line says what the {ticks.NotAnswered} not answered leave");
                                    Check(said.Contains(TickBoxes.Ask("can_be_locked")) && said.Contains(TickBoxes.TapWords), "05g: what a tick asks, and the chips' key");
                                    Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.AllNoTag)) == (ticks.NotAnswered > 0),
                                          "05g: The unticked ones are No offered while any is not answered");
                                }, width: 680);
                            // GOD-76: the Locked rooms' chips clicked as an architect does: a double click on a blank (both
                            // clicks on the chip as first drawn) leaves it blank, never No; one click Yes; Mark No and a
                            // right-click No; a click on that No blank again
                            if (marksScreen.Lines.FirstOrDefault(l => l.Key == "can_be_locked") is { YesNo.Count: > 0 } lockLine
                                && TickBoxes.Of(lockLine, new SetupDraft()).Boxes.FirstOrDefault(b => b.Answer == TickAnswer.Blank) is { } blankBox)
                                Step(make(theme, []), "05s_setup_room_chip_clicks_apartment", 900, dark, p =>
                                {
                                    var clickDraft = new SetupDraft();
                                    p.Setup("Four-unit apartment", marksScreen, clickDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("can_be_locked")], null, live: true);
                                    Settle(p.View);
                                    var label = TickBoxes.BoxName(TickBoxes.Of(lockLine, clickDraft), blankBox);
                                    CheckBox Chip() => FindAll<CheckBox>(p.View).First(c => c.IsVisible && Equals(c.Tag, RoomsStep.RoomTag)
                                                                                      && System.Windows.Automation.AutomationProperties.GetName(c) == label);
                                    TickAnswer Now() => TickBoxes.Of(lockLine, clickDraft).Boxes.Single(b => b.Id == blankBox.Id).Answer;
                                    var first = Chip();
                                    first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, first));
                                    Check(Now() == TickAnswer.Yes, $"05s: one click on a blank chip gives Yes ({Now()})");
                                    first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, first));
                                    Settle(p.View);
                                    Check(Now() == TickAnswer.Blank && Chip().IsChecked is null && TickBoxes.Writes(lockLine, clickDraft).Count == 0,
                                          $"05s: a double click leaves it blank, never No, nothing to write ({Now()})");
                                    var markNo = FindAll<Button>((DependencyObject)((FrameworkElement)Chip().Parent).Parent).Single(b => Equals(b.Tag, RoomsStep.MarkNoTag));
                                    markNo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, markNo));
                                    Settle(p.View);
                                    Check(Now() == TickAnswer.No && Chip().IsChecked == false, $"05s: Mark No gives No ({Now()})");
                                    Chip().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, Chip()));
                                    Settle(p.View);
                                    Check(Now() == TickAnswer.Blank, $"05s: a click on an unsaved No clears it to blank ({Now()})");
                                    var pill = (Border)((FrameworkElement)Chip().Parent).Parent;
                                    pill.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonUpEvent });
                                    Settle(p.View);
                                    Check(Now() == TickAnswer.No, $"05s: a right-click on the chip does as Mark No ({Now()})");
                                }, width: 680);
                            // every mark with suggestions opened: each suggestion listed with its basis and its own Accept,
                            // the room function's caveat (a shared lounge or dining room is Assembly) said before any Accept
                            // (the apartment's use and groups chosen: the room functions are the Building Code's, R-2's)
                            var whyDraft = new SetupDraft();
                            whyDraft.Choose(Marks.Zone, "R-3a");
                            whyDraft.Choose(Marks.Use, "multiple_family");
                            whyDraft.Choose(Marks.OccupancyGroups, "R-2");
                            whyDraft.Choose(Marks.StoriesAboveGradePlane, "3");
                            whyDraft.Choose(Marks.SprinklerSystem, "None");
                            whyDraft.Choose(Marks.ProjectWork, "New building");
                            // one unit's room named as its living room, as a drawn set names it (the caveat's case)
                            var living = flatsModel with
                            {
                                Marked = [.. flatsModel.Marked.Select(e => e.Name == "APARTMENT SOUTH L1" ? e with { Name = "Living Room" } : e)],
                            };
                            var whyScreen = SetupScreen.Build(living, flatsSides, real, whyDraft);
                            // each card with suggestions opened (its Review: suggestions, notes, the Why fold)
                            var opened = RoomsMarks.Marks(whyScreen).Where(l => !l.Done && l.Suggestions.Count > 0).ToList();
                            Check(opened.SelectMany(l => l.Suggestions).Any(s => s.Basis.Contains("Assembly unconcentrated", StringComparison.Ordinal)),
                                  "05f: the apartment's rooms are suggested a function with its caveat (the fixture holds the case)");
                            Step(make(theme, []), "05f_setup_marks_why_open_apartment", 1400, dark, p =>
                            {
                                // each list on its own page (GOD-21's list pages), one at a time; a Review page drawn last (the
                                // picture). The tick and menu lines are checked in 05h and 05i; their suggestions' reasons said here
                                var menus = opened.Where(l => l.YesNo.Count > 0 || l.Picks.Count > 0).ToList();
                                var reviews = opened.Where(l => l.YesNo.Count == 0 && l.Picks.Count == 0).ToList();
                                var said = new List<string>();
                                var whyOpen = 0;
                                var accepts = 0;
                                var notes = 0;
                                foreach (var l in menus.Concat(reviews))
                                {
                                    p.Setup("Four-unit apartment", whyScreen, whyDraft, [SetupView.RoomsTab, SetupControls.WhyKey(l), RoomsStep.OpenKey(l.Key)]);
                                    Settle(p.View);
                                    var here = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    said.AddRange(here);
                                    notes += here.Count(t => t == RoomsMarks.NoSuggestionNote);
                                    whyOpen += FindAll<StackPanel>(p.View).Count(x => x.IsVisible && Equals(x.Tag, RoomsStep.MarkWhyTag));
                                    accepts += FindAll<Button>(p.View).Count(b => b.IsVisible && Equals(b.Tag, RoomsStep.AcceptAllTag));
                                }
                                var sugs = reviews.SelectMany(l => l.Suggestions).ToList();
                                Check(sugs.All(s => said.Contains($"{s.Label}: {s.Words}") && said.Contains("Based on: " + s.Basis)),
                                      $"05f: each suggestion listed with what it is based on ({sugs.Count})");
                                Check(menus.Where(l => l.Picks.Count > 0).SelectMany(l => l.Suggestions).All(s => said.Any(t => t.EndsWith("· based on " + s.Basis, StringComparison.Ordinal))),
                                      "05f: each menu line's suggestions said with what they are based on, before Accept all");
                                Check(said.Any(t => t.Contains("a shared lounge or dining room is Assembly unconcentrated instead", StringComparison.Ordinal)),
                                      "05f: the room function's caveat is said before any Accept");
                                Check(reviews.SelectMany(l => l.Notes).All(said.Contains), "05f: each mark's notes said");
                                Check(whyOpen == reviews.Count, $"05f: each list with suggestions on its own page ({whyOpen} of {reviews.Count})");
                                Check(accepts == reviews.Count(l => l.Suggestions.Count > 0) + menus.Count(l => l.Suggestions.Count > 0),
                                      $"05f: Accept all in each page's foot ({accepts})");
                                Check(notes == reviews.Count, "05f: each Review says one with no suggestion stays needs review");
                            });
                            // the escape windows as one flat tick list (Ben, 2026-12-20): every window asked one tick box saying
                            // its room and apartment, Gordium's pre-ticks looking like ticks, nothing written before the page's Save
                            if (whyScreen.Lines.FirstOrDefault(l => l.Key == "escape_opening") is { YesNo.Count: > 0 } escape)
                                Step(make(theme, []), "05h_setup_escape_windows_ticks_apartment", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", whyScreen, whyDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening")]);
                                    Settle(p.View);
                                    FlatPage(p, "05h", whyScreen, whyDraft, escape);
                                }, width: 680);
                            // GOD-21's menus (Ben, 2026-12-19): Room use as the tick lists, a menu per room in place of the
                            // tick; a suggestion pre-chosen and tagged, never counted answered; Not set never written
                            if (whyScreen.Lines.FirstOrDefault(l => l.Key == "room_use") is { Picks.Count: > 0 } useLine)
                                Step(make(theme, []), "05i_setup_room_use_menus_apartment", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", whyScreen, whyDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("room_use")]);
                                    Settle(p.View);
                                    var list = PickLists.Of(useLine, whyDraft);
                                    Check(FindAll<System.Windows.Controls.Primitives.Popup>(p.View).All(x => x.TemplatedParent is ComboBox), "05i: the menus inside the card (no drop-down)");
                                    var rows = FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, RoomsStep.PickTag)).ToList();
                                    Check(rows.Count == list.Boxes.Count, $"05i: each room a row with its menu ({rows.Count} of {list.Boxes.Count})");
                                    var menus = rows.Select(r => FindAll<ComboBox>(r).Single()).ToList();
                                    Check(menus.Select(m => m.SelectedItem as string).SequenceEqual(list.Boxes.Select(b => b.Shown ?? PickLists.NotSet)),
                                          "05i: each menu shows the room's word, its suggestion, or Not set");
                                    var tags = FindAll<TextBlock>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.SuggestedTag));
                                    Check(tags == list.Boxes.Count(b => b.Pending), $"05i: each suggestion says so ({tags})");
                                    Check(PickLists.Writes(useLine, whyDraft).Count == 0, "05i: nothing shown is written by Save, a suggestion included");
                                    // GOD-208: a room's closed menu never changes on a key or a move (as Shift+Down or the wheel
                                    // make): Down opens it, a move is put back, nothing written
                                    if (menus.FirstOrDefault() is { } roomMenu)
                                    {
                                        var was = roomMenu.SelectedIndex;
                                        roomMenu.SelectedIndex = (was + 1) % roomMenu.Items.Count;
                                        Settle(p.View);
                                        Check(roomMenu.SelectedIndex == was && PickLists.Writes(useLine, whyDraft).Count == 0,
                                              $"05i: a room's menu moved while closed is put back, nothing written (GOD-208; selected {roomMenu.SelectedIndex}, was {was})");
                                        roomMenu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(roomMenu)!, 0, Key.Down) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                        roomMenu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(roomMenu)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
                                        Settle(p.View);
                                        Check(roomMenu.IsDropDownOpen && roomMenu.SelectedIndex == was, "05i: Down on a room's closed menu opens its list, the room's word kept (GOD-208)");
                                        roomMenu.IsDropDownOpen = false;
                                        Settle(p.View);
                                    }
                                    // GOD-79: named by what reads it, and its line says so (never read as Room function asked again)
                                    var words = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(words.Contains(PickLists.RoomUseAsk) && !words.Contains(PickLists.RoomFunctionAsk)
                                          && RoomsMarks.PlainName(useLine) == "Room use (escape routes)",
                                          $"05i: the page is \"Room use (escape routes)\", its line saying the escape routes read it");
                                }, width: 680);
                            // GOD-79: the other room list, named by what reads it: the occupant count (BCNYS Table 1004.5)
                            if (whyScreen.Lines.FirstOrDefault(l => l.Key == "room_function") is { Picks.Count: > 0 } functionLine)
                                Step(make(theme, []), "05i2_setup_room_function_menus_apartment", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", whyScreen, whyDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("room_function")]);
                                    Settle(p.View);
                                    var words = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(words.Contains(PickLists.RoomFunctionAsk) && !words.Contains(PickLists.RoomUseAsk)
                                          && RoomsMarks.PlainName(functionLine) == "Room function (occupant count)",
                                          $"05i2: the page is \"Room function (occupant count)\", its line naming Table 1004.5's occupant load factor");
                                }, width: 680);
                        }
                        // the step 3 redesign (Ben, 2026-12-19): escape windows one pick per bedroom, under its apartment, each
                        // tagged; unit entry doors one per apartment; Pass through asked of the corridor too
                        {
                            var (flats, flatSides) = God6Data.FlatsModel();
                            var flatDraft = new SetupDraft();
                            flatDraft.Choose(Marks.Use, "multiple_family");
                            flatDraft.Choose(Marks.OccupancyGroups, "R-2");
                            var flatScreen = SetupScreen.Build(flats, flatSides, real, flatDraft);
                            var escapeLine = flatScreen.Lines.Single(l => l.Key == "escape_opening");
                            Step(make(theme, []), "05j_setup_escape_flat_ticks_flats", 1100, dark, p =>
                            {
                                p.Setup("Four flats", flatScreen, flatDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening")]);
                                Settle(p.View);
                                FlatPage(p, "05j", flatScreen, flatDraft, escapeLine);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                var labels = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, RoomsStep.FlatLabelTag)).Select(TextOf).ToList();
                                Check(new[] { "101", "102", "103", "104" }.All(u => labels.Any(t => t.Contains($", Apt {u}", StringComparison.Ordinal)))
                                      && !said.Any(t => t.StartsWith("Apartment ", StringComparison.Ordinal)),
                                      "05j: one flat list, no headings: each row says its room and apartment (\"Bedroom 2, Apt 304\")");
                                Check(FlatTicks.Bedrooms(escapeLine, flatDraft).Count == 6 && said.Contains(FlatTicks.Header(escapeLine, flatDraft)!),
                                      $"05j: the head counts the bedrooms with one ticked ({FlatTicks.Header(escapeLine, flatDraft)})");
                            }, width: 680);
                            // GOD-220 meeting GOD-72: the bedroom's only window has a room that isn't known: still named, to review,
                            // its words say the window may be its (never "no window beside this room")
                            {
                                var (usModel, usSides) = God6Data.FlatsModelUnlinkedUnsure();
                                var usDraft = new SetupDraft();
                                usDraft.Choose(Marks.Use, "multiple_family");
                                usDraft.Choose(Marks.OccupancyGroups, "R-2");
                                var usScreen = SetupScreen.Build(usModel, usSides, real, usDraft);
                                var usEscape = usScreen.Lines.Single(l => l.Key == "escape_opening");
                                Step(make(theme, []), "05j3_setup_escape_bedroom_window_room_not_known_flats", 1200, dark, p =>
                                {
                                    var open = new HashSet<string> { SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening") };
                                    p.Setup("Four flats", usScreen, usDraft, open, null, live: true);
                                    Settle(p.View);
                                    var cards = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.UnlinkedTag)).ToList();
                                    string? Part(Border card, string tag) => FindAll<TextBlock>(card).Where(t => Equals(t.Tag, tag)).Select(TextOf).FirstOrDefault();
                                    var want = FlatTicks.Unlinked(usEscape, usDraft);
                                    Check(want.Count == 1 && want[0].Key == "103-3" && want[0].Maybe.SequenceEqual(["wn10"]) && cards.Count == 1
                                          && Part(cards[0], RoomsStep.UnlinkedTitleTag) == "Bedroom 2, Apt 103 (Level 1): no escape window linked"
                                          && Part(cards[0], RoomsStep.UnlinkedHelpTag) == FlatTicks.UnlinkedHelpFor(want[0])
                                          && Part(cards[0], RoomsStep.UnlinkedHelpTag) != FlatTicks.UnlinkedHelp
                                          && Part(cards[0], RoomsStep.UnlinkedStatusTag) == FlatTicks.UnlinkedStatus,
                                          $"05j3: the bedroom whose window's room isn't known named, to review, its words saying the window may be its ({cards.Count})");
                                });
                            }
                            // GOD-72: a bedroom with no escape window linked, named at the top of the Escape openings page (screen 4),
                            // with what to check in Revit and Show in model; "To review", whatever is ticked
                            {
                                var (unlinked, unlinkedSides) = God6Data.FlatsModelUnlinked();
                                var unDraft = new SetupDraft();
                                unDraft.Choose(Marks.Use, "multiple_family");
                                unDraft.Choose(Marks.OccupancyGroups, "R-2");
                                var unScreen = SetupScreen.Build(unlinked, unlinkedSides, real, unDraft);
                                var unEscape = unScreen.Lines.Single(l => l.Key == "escape_opening");
                                Step(make(theme, []), "05j2_setup_escape_bedroom_no_window_linked_flats", 1200, dark, p =>
                                {
                                    var open = new HashSet<string> { SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening") };
                                    p.Setup("Four flats", unScreen, unDraft, open, null, live: true);
                                    Settle(p.View);
                                    FlatPage(p, "05j2", unScreen, unDraft, unEscape);
                                    List<Border> Cards() => FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.UnlinkedTag)).ToList();
                                    string? Part(Border card, string tag) => FindAll<TextBlock>(card).Where(t => Equals(t.Tag, tag)).Select(TextOf).FirstOrDefault();
                                    var want = FlatTicks.Unlinked(unEscape, unDraft);
                                    var cards = Cards();
                                    Check(want.Count == 1 && want[0].Key == "103-3" && cards.Count == 1
                                          && Part(cards[0], RoomsStep.UnlinkedTitleTag) == "Bedroom 2, Apt 103 (Level 1): no escape window linked"
                                          && Part(cards[0], RoomsStep.UnlinkedHelpTag) == FlatTicks.UnlinkedHelp
                                          && Part(cards[0], RoomsStep.UnlinkedStatusTag) == FlatTicks.UnlinkedStatus,
                                          $"05j2: the bedroom with no window linked named at the top, \"To review\", with what to check in Revit ({cards.Count})");
                                    if (cards.Count != 1)
                                        return;                                 // the rest reads the one card
                                    var amber = ((SolidColorBrush)p.View.FindResource(PanelTokens.StatusReview)).Color;
                                    var status = FindAll<TextBlock>(cards[0]).First(t => Equals(t.Tag, RoomsStep.UnlinkedStatusTag));
                                    Check(status.Foreground is SolidColorBrush sb && sb.Color == amber, "05j2: \"To review\" in the review colour");
                                    var drop = FindAll<StackPanel>(p.View).First(x => x.IsVisible && Equals(x.Tag, RoomsStep.DropTag));
                                    Check(cards[0].TransformToVisual(p.View).Transform(new Point()).Y < drop.TransformToVisual(p.View).Transform(new Point()).Y,
                                          "05j2: named above the Windows and Doors lists");
                                    var show = FindAll<Button>(cards[0]).Single(b => Equals(b.Tag, RoomsStep.UnlinkedShowTag));
                                    Check(Equals(show.Content, RoomsStep.ShowInModel) || FindAll<TextBlock>(show).Any(t => TextOf(t) == RoomsStep.ShowInModel),
                                          "05j2: its button says \"Show in model\", as the page's other Show buttons");
                                    var zooms = p.Zooms;
                                    show.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, show));
                                    Check(p.Zooms == zooms + 1 && p.Zoomed.SequenceEqual(["103-3"]), "05j2: Show in model selects and zooms to the room");
                                    // GOD-72 asked "No link" and "Unselected" removed: gone since the Dec 20-21 tick lists; never back
                                    var words = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(!words.Any(t => t.Contains("No link", StringComparison.OrdinalIgnoreCase) || t.Contains("Unselected", StringComparison.OrdinalIgnoreCase)),
                                          "05j2: no \"No link\" or \"Unselected\" anywhere on the page");
                                    // every window and door on the page ticked: the bedroom still named, still to review
                                    foreach (var b in FindAll<CheckBox>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.FlatBoxTag) && b.IsChecked != true).ToList())
                                    {
                                        b.IsChecked = true;
                                        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                                    }
                                    Settle(p.View);
                                    Check(Cards() is [var again] && Part(again, RoomsStep.UnlinkedStatusTag) == FlatTicks.UnlinkedStatus,
                                          "05j2: every box ticked, the bedroom still named and to review");
                                    var first = new SetupDraft();               // the picture shows the page as first drawn
                                    first.Choose(Marks.Use, "multiple_family");
                                    first.Choose(Marks.OccupancyGroups, "R-2");
                                    p.Setup("Four flats", unScreen, first, open, null, live: true);
                                    Settle(p.View);
                                }, width: 680);
                            }
                            // its Save's confirmation: what will be No, Gordium's ticks never touched, every bedroom left with none
                            Step(make(theme, []), "05n_setup_escape_confirm_flats", 1100, dark, p =>
                            {
                                p.Setup("Four flats", flatScreen, flatDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening"), ListPages.ConfirmKey("escape_opening")]);
                                Settle(p.View);
                                var c = FlatTicks.Confirm(escapeLine, flatDraft, FlatTicks.Seen(FlatTicks.Rows(escapeLine, flatDraft)));
                                var text = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.ConfirmTextTag));
                                var nos = c.Writes.Where(w => w.Value.Integer == 0).Select(w => FlatTicks.NoName(escapeLine.YesNo.Single(e => e.Id == w.Element))).ToList();
                                // live check of build 19: what fails first; more Nos than 3 counted, each named in the
                                // list folded under the words; the room said one way ("Apt")
                                var noList = FindAll<Expander>(p.View).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, RoomsStep.NoListTag));
                                // in a scroll of capped height: open, Go back and Save stay in view (review round 7)
                                var listed = noList?.Content is ScrollViewer { MaxHeight: RoomsStep.NoListMaxHeight, Content: StackPanel sp } ? sp.Children.OfType<TextBlock>().Select(TextOf).ToList() : [];
                                Check(text is not null && TextOf(text) == c.Text && c.Without.Count > 0
                                      && c.Text.StartsWith(c.Without.Count == 1 ? "1 bedroom has no escape opening ticked (" : $"{c.Without.Count} bedrooms", StringComparison.Ordinal)
                                      && c.Without.All(g => c.Text.Contains(g.Name, StringComparison.Ordinal))
                                      && c.Folded && noList is { IsExpanded: false } && listed.SequenceEqual(nos)
                                      && c.No > 3 && c.Text.Contains($"{c.No} ", StringComparison.Ordinal) && !c.Text.Contains("Apartment", StringComparison.Ordinal),
                                      $"05n: what fails first, every bedroom with none named, every No in the folded list ({(text is null ? "none" : TextOf(text))})");
                                var amber = ((SolidColorBrush)p.View.FindResource(PanelTokens.StatusReview)).Color;
                                Check(c.Without.Count == 0 || text!.Foreground is SolidColorBrush b && b.Color == amber, "05n: amber when a bedroom is left with none");
                                Check(FindAll<Button>(p.View).Count(x => x.IsVisible && (Equals(x.Tag, RoomsStep.ConfirmSaveTag) || Equals(x.Tag, RoomsStep.GoBackTag))) == 2
                                      && !FindAll<Button>(p.View).Any(x => x.IsVisible && Equals(x.Tag, RoomsStep.PageSaveTag)),
                                      "05n: Save and Go back, the page's Save gone");
                                // something fails: Go back the primary and first, Save plain (live check of build 19)
                                var footButtons = FindAll<Button>(p.View).Where(x => x.IsVisible && (Equals(x.Tag, RoomsStep.ConfirmSaveTag) || Equals(x.Tag, RoomsStep.GoBackTag))).ToList();
                                var primaryStyle = (Style)p.View.FindResource("button.primary");
                                Check(footButtons.Count == 2 && Equals(footButtons[0].Tag, RoomsStep.GoBackTag)
                                      && footButtons[0].Style == primaryStyle && footButtons[1].Style != primaryStyle,
                                      "05n: Go back first and the primary (accent), Save plain, when a bedroom is left with none");
                                Check(TickBoxes.AllWrites(flatScreen, flatDraft).Count == 0, "05n: nothing written until its Save");
                            }, width: 680);
                            var exitLine = flatScreen.Lines.Single(l => l.Key == "exit_door");
                            Step(make(theme, []), "05k_setup_unit_doors_flat_ticks_flats", 900, dark, p =>
                            {
                                p.Setup("Four flats", flatScreen, flatDraft, [SetupView.RoomsTab, RoomsStep.OpenKey("exit_door")]);
                                Settle(p.View);
                                FlatPage(p, "05k", flatScreen, flatDraft, exitLine);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(exitLine.NeedsOne.Select(g => g.Name).SequenceEqual(["Apt 101", "Apt 104"])
                                      && said.Contains(FlatTicks.Header(exitLine, flatDraft)!),
                                      $"05k: the units needing an exit door counted in the head ({FlatTicks.Header(exitLine, flatDraft)})");
                                // apartments, a use the Building Code covers: each pre-tick's hover cites the Building Code's
                                // own section, never the Residential Code's R318.2 or "keep Yes on its main one" (live Revit
                                // check, 2026-12-20)
                                var preWhy = FlatTicks.Rows(exitLine, flatDraft).Where(r => r.Source == FlatSource.PreTicked).Select(r => r.Why).ToList();
                                Check(preWhy.Count > 0 && preWhy.All(w => w.Contains("(BCNYS 1006.3.3)", StringComparison.Ordinal)
                                                                         && !w.Contains("R318.2", StringComparison.Ordinal)
                                                                         && !w.Contains("main one", StringComparison.Ordinal)),
                                      $"05k: each pre-ticked door's hover cites BCNYS 1006.3.3, never R318.2 ({preWhy.FirstOrDefault()})");
                                // the first row's hover drawn to its own picture beside the pane's (a hover is its own window, as
                                // a drop-down is), its words exactly as the row holds them, so a PR can show what the architect reads
                                // drawn as the pane's own hover style draws it (PanelStyles.xaml, ToolTip: bg.surface, line, text, the
                                // caption type, corners 4, padding 8,4), in the theme drawn (review round 4: a white box in dark)
                                var hoverRow = FindAll<FrameworkElement>(p.View).FirstOrDefault(e => e.IsVisible && Equals(e.Tag, RoomsStep.FlatRowTag) && e.ToolTip is TextBlock);
                                Check(hoverRow?.ToolTip is TextBlock first && TextOf(first).StartsWith("Pre-ticked by Gordium: ", StringComparison.Ordinal),
                                      "05k: the hover drawn is a pre-ticked door's");
                                if (hoverRow?.ToolTip is TextBlock hover)
                                {
                                    var words = new TextBlock { Text = TextOf(hover), TextWrapping = TextWrapping.Wrap, MaxWidth = hover.MaxWidth };
                                    words.SetResourceReference(TextBlock.ForegroundProperty, "text");
                                    words.SetResourceReference(TextBlock.FontFamilyProperty, "type.caption.family");
                                    words.SetResourceReference(TextBlock.FontSizeProperty, "type.caption.size");
                                    var tip = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 4, 8, 4), Child = words };
                                    tip.SetResourceReference(Border.BackgroundProperty, "bg.surface");
                                    tip.SetResourceReference(Border.BorderBrushProperty, "line");
                                    PanelLook.Apply(tip, theme);                    // the theme drawn, as the pane has it
                                    var host = new Window { Content = tip, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                                                            Left = -20000, Top = -20000, ShowActivated = false };
                                    try
                                    {
                                        host.Show();
                                        Render(tip, Path.Combine(_out, $"05k_setup_unit_doors_flat_ticks_flats_built_900{(dark ? "_dark" : "")}_hover.png"));
                                    }
                                    finally
                                    {
                                        host.Close();
                                    }
                                }
                            }, width: 680);
                            // GOD-21's list pages (Ben, 2026-12-19): step 3 a short list of cards; a card opens its list's own page
                            // in place of them; Back (and Esc) closes it keeping every pick, the card counting those not saved;
                            // Accept, written whole, returns to step 3 saying what was saved. Drawn live, as the flow redraws.
                            Step(make(theme, []), "05m_setup_step3_cards_flats", 900, dark, p =>
                            {
                                var navDraft = new SetupDraft();
                                navDraft.Choose(Marks.Use, "multiple_family");
                                navDraft.Choose(Marks.OccupancyGroups, "R-2");
                                var navScreen = SetupScreen.Build(flats, flatSides, real, navDraft);
                                var navEscape = navScreen.Lines.Single(l => l.Key == "escape_opening");
                                var open = new HashSet<string> { SetupView.RoomsTab };
                                p.Setup("Four flats", navScreen, navDraft, open, null, live: true);
                                Settle(p.View);
                                List<Button> Cards() => FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.ReviewTag)).ToList();
                                Button? CardOf(string name) => Cards().FirstOrDefault(b => FindAll<TextBlock>(b).Any(t => TextOf(t) == name));
                                void Click(Button? b) => b?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                                Button? Tagged(string tag) => FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, tag));
                                var needs = RoomsMarks.Marks(navScreen).Count(l => !l.Done) + (RoomsMarks.SleepingDone(navScreen.Rooms, navDraft) ? 0 : 1);
                                Check(Cards().Count == needs && CardOf("Escape openings") is not null && Tagged(RoomsStep.PageBackTag) is null,
                                      $"05m: step 3 a list of cards, one per list that needs you ({Cards().Count} of {needs})");
                                Click(CardOf("Escape openings"));
                                Settle(p.View);
                                var title = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.PageTitleTag));
                                Check(ListPages.Open(open) == "escape_opening" && title is not null && TextOf(title) == "Escape openings" && Cards().Count == 0
                                      && Tagged(RoomsStep.PageBackTag) is not null,
                                      "05m: a card opens its list's page in place of step 3's cards, Back and its name on top");
                                var foot = FindAll<Border>(p.View).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, SetupView.FootTag));
                                var save = Tagged(RoomsStep.PageSaveTag);
                                Check(save is not null && foot is not null && FindAll<Button>(foot).Contains(save)
                                      && !FindAll<SetupView>(p.View).Single().IsAncestorOf(foot),
                                      "05m: the page's Save pinned in the foot, outside the scrolling page");
                                // live check of build 19: the release of the card's click lands on the row drawn under the
                                // cursor; a release with no press on the row shows nothing, a press and release on it zooms
                                var rowFace = FindAll<Border>(p.View).First(x => x.IsVisible && Equals(x.Tag, RoomsStep.FlatRowTag));
                                void Mouse(RoutedEvent ev) => rowFace.RaiseEvent(new MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = ev });
                                var zoomed = p.Zooms;
                                Mouse(UIElement.MouseLeftButtonUpEvent);
                                Check(p.Zooms == zoomed, "05m: a release with no press on the row (the card's click) shows nothing in the model");
                                Mouse(UIElement.MouseLeftButtonDownEvent);
                                Mouse(UIElement.MouseLeftButtonUpEvent);
                                Check(p.Zooms == zoomed + 1, "05m: a click on the row shows it in the model");
                                var progress = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.ProgressTag));
                                // the design's "14 of 36 not answered" at the top (Ben, 2026-12-21); the bedrooms' line in the page
                                var (navNeed, navTotal) = ListPages.Counts(navScreen, navDraft, "escape_opening");
                                var bedroomsLine = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.BedroomsTag));
                                Check(progress is not null && TextOf(progress) == ListPages.Progress(navNeed, navTotal)
                                      && bedroomsLine is not null && TextOf(bedroomsLine) == FlatTicks.Header(navEscape, navDraft),
                                      $"05m: the head counts what is not answered ({(progress is null ? "none" : TextOf(progress))}), the bedrooms with one ticked under it");
                                // the architect unticks Gordium's first pre-tick, then Back: kept, counted on the card, nothing written
                                var first = FlatTicks.Rows(navEscape, navDraft).First(r => r.Source == FlatSource.PreTicked);
                                var box = FindAll<CheckBox>(p.View).First(b => b.IsVisible && Equals(b.Tag, RoomsStep.FlatBoxTag)
                                    && System.Windows.Automation.AutomationProperties.GetName(b) == FlatTicks.AccessibleName(navEscape, first));
                                box.IsChecked = false;
                                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                Settle(p.View);
                                Check(FlatTicks.Rows(navEscape, navDraft).Single(r => r.E.Id == first.E.Id) is { Ticked: false, Source: FlatSource.Yours } && p.Saved.Count == 0,
                                      "05m: a click unticks it, the architect's own, nothing written");
                                Click(Tagged(RoomsStep.PageBackTag));
                                Settle(p.View);
                                var unsaved = ListPages.Unsaved(navScreen, navDraft, "escape_opening");
                                var unsavedLine = CardOf("Escape openings") is { } card ? FindAll<TextBlock>(card).FirstOrDefault(t => Equals(t.Tag, RoomsStep.UnsavedTag)) : null;
                                Check(ListPages.Open(open) is null && unsaved == 1 && unsavedLine is not null && TextOf(unsavedLine) == ListPages.UnsavedWords(navScreen, navDraft, "escape_opening"),
                                      $"05m: Back keeps the untick, the card saying {ListPages.UnsavedWords(navScreen, navDraft, "escape_opening")}");
                                // Esc closes the page too
                                Click(CardOf("Escape openings"));
                                Settle(p.View);
                                var inPage = FindAll<TextBlock>(p.View).First(t => t.IsVisible && Equals(t.Tag, RoomsStep.PageTitleTag));
                                inPage.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(inPage)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                Settle(p.View);
                                Check(ListPages.Open(open) is null && CardOf("Escape openings") is not null, "05m: Esc closes the page, back to step 3's cards");
                                // Save: first the confirmation, nothing written; Go back writes nothing; Save then writes what it said
                                Click(CardOf("Escape openings"));
                                Settle(p.View);
                                Click(Tagged(RoomsStep.PageSaveTag));
                                Settle(p.View);
                                var c = FlatTicks.Confirm(navEscape, navDraft, FlatTicks.Seen(FlatTicks.Rows(navEscape, navDraft)));
                                var text = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.ConfirmTextTag));
                                Check(text is not null && TextOf(text) == c.Text && p.Saved.Count == 0 && c.Without.Count > 0,
                                      "05m: the page's Save shows its confirmation first, nothing written; the unticked bedroom named");
                                Click(Tagged(RoomsStep.GoBackTag));
                                Settle(p.View);
                                Check(p.Saved.Count == 0 && Tagged(RoomsStep.PageSaveTag) is not null, "05m: Go back writes nothing, back to the list");
                                Click(Tagged(RoomsStep.PageSaveTag));
                                Settle(p.View);
                                Click(Tagged(RoomsStep.ConfirmSaveTag));
                                Settle(p.View);
                                var savedLine = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, RoomsStep.SavedLineTag));
                                Check(p.Saved.Count == 1 && p.Saved[0].Writes.Select(w => (w.Element, w.Value.Integer)).SequenceEqual(c.Writes.Select(w => (w.Element, w.Value.Integer)))
                                      && ListPages.Open(open) is null && savedLine is not null && TextOf(savedLine) == FlatTicks.SavedWords(c.Writes, "Escape openings")
                                      && ListPages.Unsaved(navScreen, navDraft, "escape_opening") == 0,
                                      $"05m: Save writes exactly what it said and returns to step 3, saying {(savedLine is null ? "nothing" : TextOf(savedLine))}");
                            }, width: 680);
                            // "None of these" (Ben, 2026-12-21; the design pass, screen 4): every tick in the Windows list taken
                            // off, the Doors list as it was, nothing written; the page's Save then says each bedroom left with none
                            Step(make(theme, []), "05q_setup_escape_none_of_these_flats", 1100, dark, p =>
                            {
                                var noneDraft = new SetupDraft();
                                noneDraft.Choose(Marks.Use, "multiple_family");
                                noneDraft.Choose(Marks.OccupancyGroups, "R-2");
                                var noneScreen = SetupScreen.Build(flats, flatSides, real, noneDraft);
                                var noneEscape = noneScreen.Lines.Single(l => l.Key == "escape_opening");
                                var open = new HashSet<string> { SetupView.RoomsTab, RoomsStep.OpenKey("escape_opening") };
                                p.Setup("Four flats", noneScreen, noneDraft, open, null, live: true);
                                Settle(p.View);
                                var before = FlatTicks.Lists(FlatTicks.Rows(noneEscape, noneDraft));
                                var doorsBefore = before.FirstOrDefault(x => x.Name == FlatTicks.DoorsList).Rows?.Select(r => r.Ticked).ToList() ?? [];
                                var none = FindAll<Button>(p.View).First(b => b.IsVisible && Equals(b.Tag, RoomsStep.NoneOfTheseTag));
                                Check(before[0].Name == FlatTicks.WindowsList && before[0].Rows.Any(r => r.Ticked) && none.IsEnabled && doorsBefore.Count > 0,
                                      "05q: the Windows list has ticks, its None of these usable, and a Doors list to stay as it was");
                                none.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, none));
                                Settle(p.View);
                                var after = FlatTicks.Lists(FlatTicks.Rows(noneEscape, noneDraft));
                                Check(after[0].Rows.All(r => !r.Ticked)
                                      && (after.FirstOrDefault(x => x.Name == FlatTicks.DoorsList).Rows?.Select(r => r.Ticked).ToList() ?? []).SequenceEqual(doorsBefore)
                                      && p.Saved.Count == 0 && TickBoxes.AllWrites(noneScreen, noneDraft).All(w => w.Value.Integer == 0),
                                      "05q: None of these unticks every window, the doors as they were, nothing written");
                                var boxes = FindAll<CheckBox>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.FlatBoxTag)).ToList();
                                Check(boxes.Take(after[0].Rows.Count).All(b => b.IsChecked != true), "05q: the windows' boxes drawn unticked");
                                var c = FlatTicks.Confirm(noneEscape, noneDraft, FlatTicks.Seen(FlatTicks.Rows(noneEscape, noneDraft)));
                                Check(c.Without.Count > 0 && c.Without.All(g => c.Text.Contains(g.Name, StringComparison.Ordinal)) && c.Text.EndsWith("Save anyway?", StringComparison.Ordinal),
                                      $"05q: Save would name every bedroom left with none ({c.Without.Count}) and ask first");
                            }, width: 680);
                            // Save and check is a save (coordinator, 2026-12-20): every window of a bedroom unticked by the
                            // architect, then Save and check: its confirmation first, nothing saved or checked; Go back
                            // saves nothing; "Save anyway and check" goes ahead
                            Step(make(theme, []), "05o_setup_save_and_check_confirm_flats", 900, dark, p =>
                            {
                                // the five facts chosen, on the summary, where Save and check is offered and can be clicked
                                var scDraft = new SetupDraft();
                                scDraft.Choose(Marks.Zone, "R-3a");
                                scDraft.Choose(Marks.Use, "multiple_family");
                                scDraft.Choose(Marks.OccupancyGroups, "R-2");
                                scDraft.Choose(Marks.StoriesAboveGradePlane, "3");
                                scDraft.Choose(Marks.SprinklerSystem, "None");
                                scDraft.Choose(Marks.ProjectWork, "New building");
                                var scScreen = SetupScreen.Build(flats, flatSides, real, scDraft, setsAsked: true);
                                var scEscape = scScreen.Lines.Single(l => l.Key == "escape_opening");
                                var bed = FlatTicks.Bedrooms(scEscape, scDraft).First(g => g.Members.Count > 0);
                                foreach (var id in bed.Members)
                                    scDraft.TickMark(Marks.EscapeOpening, id, scEscape.YesNo.Single(e => e.Id == id).Name, false);
                                var open = new HashSet<string> { SetupPages.SummaryKey, SetupSummary.ConfirmedKey(scScreen, scDraft) };
                                p.Setup("Four flats", scScreen, scDraft, open, null, live: true);
                                Settle(p.View);
                                Button? Shown(string tag) => FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && b.IsEnabled && Equals(b.Tag, tag));
                                void Click(Button? b) => b?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                                Check(Shown(SetupView.SaveTag) is not null,
                                      $"05o: Save and check offered and clickable (left: {string.Join(", ", SetupSteps.Of(scScreen, scDraft).Where(st => !st.Done).Select(st => st.Key))})");
                                var warning = FlatTicks.SaveAndCheckWarning(scScreen, scDraft);
                                Check(warning is not null && warning.Contains(bed.Name, StringComparison.Ordinal), $"05o: the warning names the bedroom ({warning})");
                                Click(Shown(SetupView.SaveTag));
                                Settle(p.View);
                                var text = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, SetupView.SaveCheckConfirmTextTag));
                                Check(text is not null && TextOf(text) == warning && p.SaveAndChecks == 0 && Shown(SetupView.SaveTag) is null,
                                      "05o: Save and check shows the confirmation first, nothing saved or checked, its button gone");
                                Click(Shown(SetupView.SaveCheckBackTag));
                                Settle(p.View);
                                Check(p.SaveAndChecks == 0 && !FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, SetupView.SaveCheckConfirmTextTag)),
                                      "05o: Go back saves nothing and checks nothing");
                                Click(Shown(SetupView.SaveTag));
                                Settle(p.View);
                                // leaving the summary drops it: never kept behind another screen (review round 3)
                                SetupPages.Show(open, SetupPage.Project);
                                p.Setup("Four flats", scScreen, scDraft, open, null, live: true);
                                Settle(p.View);
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, SetupView.SaveCheckConfirmTextTag)) && p.SaveAndChecks == 0,
                                      "05o: another screen never keeps the confirmation");
                                SetupPages.Show(open, SetupPage.Summary);
                                open.Add(SetupSummary.ConfirmedKey(scScreen, scDraft));
                                p.Setup("Four flats", scScreen, scDraft, open, null, live: true);
                                Settle(p.View);
                                Click(Shown(SetupView.SaveTag));
                                Settle(p.View);
                                Click(Shown(SetupView.SaveAnywayTag));
                                Settle(p.View);
                                Check(p.SaveAndChecks == 1, "05o: Save anyway and check goes ahead");
                                // review round 4: opened from Check zoning only on step 1, then the last fact typed (no
                                // redraw): zoning only is no longer offered, so its Save anyway neither shows enabled nor acts
                                scDraft.Forget(Marks.StoriesAboveGradePlane);
                                SetupPages.Show(open, SetupPage.Project);
                                open.Add(FlatTicks.ZoningOnlyConfirmKey);
                                p.Setup("Four flats", scScreen, scDraft, open, null, live: true);
                                Settle(p.View);
                                Check(SetupSteps.ZoningOnly(scScreen, scDraft) && Shown(SetupView.SaveAnywayTag) is not null,
                                      "05o: from Check zoning only, its Save anyway offered while zoning only is");
                                var anyway = FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, SetupView.SaveAnywayTag));
                                var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                    && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                stories.Text = "3";                     // a keystroke: the draft follows, no redraw
                                Settle(p.View);
                                Check(!SetupSteps.ZoningOnly(scScreen, scDraft) && !anyway.IsEnabled, "05o: the last fact typed greys its Save anyway at once");
                                anyway.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, anyway));
                                Settle(p.View);
                                Check(p.SaveAndChecks == 1, "05o: and a click on it then saves and checks nothing (the gate asked again at the click)");
                            }, width: 680);
                            // GOD-45 (the live check of 2026-12-20): from Save and check's click until the check begins, the
                            // foot greyed and a second click ignored, and usable again once it ends without one
                            Step(make(theme, []), "05p_setup_save_waits_for_the_check", 900, dark, p =>
                            {
                                var wDraft = new SetupDraft();
                                wDraft.Choose(Marks.Zone, "R-3a");
                                wDraft.Choose(Marks.Use, "multiple_family");
                                wDraft.Choose(Marks.OccupancyGroups, "R-2");
                                wDraft.Choose(Marks.StoriesAboveGradePlane, "3");
                                wDraft.Choose(Marks.SprinklerSystem, "None");
                                wDraft.Choose(Marks.ProjectWork, "New building");
                                var wScreen = SetupScreen.Build(flats, flatSides, real, wDraft, setsAsked: true);
                                var wOpen = new HashSet<string> { SetupPages.SummaryKey, SetupSummary.ConfirmedKey(wScreen, wDraft) };
                                p.Setup("Four flats", wScreen, wDraft, wOpen, null, live: true);
                                Settle(p.View);
                                Button? Save() => FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, SetupView.SaveTag));
                                void Click(Button? b) => b?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                                Check(Save() is { IsEnabled: true } && FlatTicks.SaveAndCheckWarning(wScreen, wDraft) is null,
                                      "05p: Save and check offered, nothing to confirm first");
                                // GOD-45's second half: a tip of the pane closes once Revit's window is left (a dialog over it,
                                // another program in front), never while it is still the one in use; a tip of anything else is
                                // never followed. Windows' answer stood in for (these windows are never in front)
                                var readHost = PaneTips.HostLeft;
                                var left = false;
                                PaneTips.HostLeft = _ => left;
                                try
                                {
                                    var tip = new ToolTip { Content = "tip", PlacementTarget = Save() };
                                    var otherTip = new ToolTip { Content = "other", PlacementTarget = new Button() };
                                    tip.IsOpen = true;
                                    otherTip.IsOpen = true;
                                    Settle(p.View);
                                    Check(tip.IsOpen && PaneTips.OpenIn(p.View) == 1, $"05p: the pane's open tip followed, another's not ({PaneTips.OpenIn(p.View)})");
                                    PaneTips.Tick();
                                    Check(tip.IsOpen, "05p: Revit's window still in use: the tip stays");
                                    left = true;
                                    PaneTips.Tick();
                                    Check(!tip.IsOpen && PaneTips.OpenIn(p.View) == 0,
                                          $"05p: Revit's window left (a dialog over it): the pane's tip closes (open {tip.IsOpen}, followed {PaneTips.OpenIn(p.View)})");
                                    otherTip.IsOpen = false;
                                    // review round 1: the look every PaneTips.Every closes it by itself (never Tick by hand):
                                    // in Revit it is the only thing that does, a dialog open
                                    left = false;
                                    tip.IsOpen = true;
                                    Settle(p.View);
                                    left = true;
                                    Wait(PaneTips.Every * 4);
                                    Check(!tip.IsOpen && PaneTips.OpenIn(p.View) == 0, $"05p: the look every {PaneTips.Every.TotalMilliseconds:0} ms closes the tip by itself once Revit is left (open {tip.IsOpen})");
                                    left = false;
                                    tip.IsOpen = true;
                                    Wait(PaneTips.Every * 4);
                                    Check(tip.IsOpen, "05p: and leaves it open while Revit is in use");
                                    tip.IsOpen = false;
                                    Settle(p.View);
                                    // review round 2: asked as it opens, never shown for a look's time first (it flashed on
                                    // every control crossed with another program in front)
                                    left = true;
                                    tip.IsOpen = true;
                                    Settle(p.View);                     // well under a look's time: only the open's own ask can close it
                                    Check(!tip.IsOpen && PaneTips.OpenIn(p.View) == 0, $"05p: a tip opened with Revit's window left closes within one dispatcher turn, never up to a look's time (open {tip.IsOpen}, followed {PaneTips.OpenIn(p.View)})");
                                    left = false;
                                    // review round 3: open (and followed) before the pane is hidden, so only hiding can close it
                                    tip.IsOpen = true;
                                    Settle(p.View);
                                    Check(tip.IsOpen && PaneTips.OpenIn(p.View) == 1, $"05p: open again with Revit in use (open {tip.IsOpen}, followed {PaneTips.OpenIn(p.View)})");
                                    p.View.Visibility = Visibility.Collapsed;   // the pane hidden (its tab closed)
                                    Settle(p.View);
                                    Check(!tip.IsOpen && PaneTips.OpenIn(p.View) == 0, "05p: the pane hidden: its tip closes");
                                    p.View.Visibility = Visibility.Visible;
                                    Settle(p.View);
                                }
                                finally
                                {
                                    PaneTips.HostLeft = readHost;
                                }
                                Click(Save());
                                p.Click();                              // the pane busy from that click, as ResultsPane.CheckAsked makes it
                                Settle(p.View);
                                Check(p.SaveAndChecks == 1 && Save() is { IsEnabled: false }, "05p: from the click until the check begins, Save and check is greyed");
                                Click(Save());                          // a click that still lands (queued before it greyed) is ignored
                                Settle(p.View);
                                Check(p.SaveAndChecks == 1, "05p: a second click while the check waits saves and checks nothing");
                                p.Setup("Four flats", wScreen, wDraft, wOpen, null, live: true);   // a redraw meanwhile (Save's own write reads the facts again)
                                Settle(p.View);
                                Check(Save() is { IsEnabled: false }, "05p: the form drawn again while the check waits keeps its foot greyed");
                                p.NothingSent();                        // the save ended with no check (a fact missing, a write refused)
                                Settle(p.View);
                                Check(Save() is { IsEnabled: true }, "05p: the save ended without a check: Save and check usable again");
                                Click(Save());
                                Check(p.SaveAndChecks == 2, "05p: and a click on it then saves and checks");
                                p.Click();                              // the picture: the foot as it waits for that check
                                Settle(p.View);
                            }, width: 680);
                            var passLine = flatScreen.Lines.Single(l => l.Key == "pass_through");
                            Check(passLine.YesNo.Any(e => e.Id == "c1") && passLine.NotAsked == 0,
                                  "05l: Pass through asked of the corridor too (left blank, a route never crosses it: decision 1a; review round 5)");
                        }
                        var ticked = new SetupDraft();
                        ticked.SeeRooms(SleepingRooms.Rows(rooms, ticked));
                        ticked.TickRoom("den", false);
                        ticked.TickRoom("office", true);
                        var changed = SetupScreen.Build(rooms, [], real, ticked);
                        Step(make(theme, []), "05b_setup_sleeping_rooms_changed_house", 900, dark, p =>
                        {
                            p.Setup(title, changed, ticked, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            // GOD-21 idea 2: the architect's untick is a No ("No" beside it), their tick a Yes; each says why on hover
                            var whys = FindAll<CheckBox>(p.View).Where(d => d.IsVisible && Equals(d.Tag, RoomsStep.RoomTag)).Select(r => (r.ToolTip as TextBlock)?.Text).ToList();
                            Check(whys.Contains(SleepingRooms.YesByYou) && whys.Contains(SleepingRooms.NoByYou), "05b: the architect's own answers say so");
                            var nos = FindAll<TextBlock>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.NoTag));
                            Check(nos == 1, $"05b: the den, unticked by the architect, shows No; the office, ticked over its saved No, none ({nos})");
                        });
                    }
                    // GOD-221: a bedroom whose facade wall isn't Room Bounding (not enclosed), and one only in a schedule: step 3
                    // lists them first on a card of their own (never done, never a pass), its page names each with its level and
                    // what to do, and the Sleeping rooms page says they aren't listed there (before: they vanished)
                    {
                        var twoStorey = God6Data.RoomsModel();
                        var open = twoStorey with
                        {
                            Marked = [.. twoStorey.Marked.Select(e => e.UniqueId == "bed2" ? e with { Placement = RoomPlacement.NotEnclosed } : e),
                                      new MarkedElement { UniqueId = "guest", BuiltInCategory = Marks.Rooms, Name = "Guest bedroom", Number = "206",
                                                          LevelName = "Level 2", Placement = RoomPlacement.Unplaced, Instance = new Dictionary<Guid, MarkValue>() }],
                        };
                        var seen = new SetupDraft();
                        seen.SeeRooms(SleepingRooms.Rows(open, seen));
                        var screen = SetupScreen.Build(open, [], real, seen);
                        Step(make(theme, []), "05u_setup_rooms_not_read_cards_house", 900, dark, p =>
                        {
                            p.Setup(title, screen, seen, [SetupView.RoomsTab]);
                            Settle(p.View);
                            var cards = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.ReviewTag)).ToList();
                            var first = cards.Select(c => string.Join(" | ", FindAll<TextBlock>(c).Select(TextOf))).FirstOrDefault();
                            Check(cards.Count > 1 && FindAll<TextBlock>(cards[0]).Any(t => TextOf(t) == RoomsNotRead.Name),
                                  $"05u: the rooms Gordium can't read are step 3's first card ({first})");
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("2 rooms to review · 1 not enclosed · 1 not placed"), "05u: the card counts them to review, by why");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, RoomsStep.SetTag)
                                                                   && FindAll<TextBlock>(b).Any(t => TextOf(t) == RoomsNotRead.Name)),
                                  "05u: never under ALL SET");
                        });
                        Step(make(theme, []), "05v_setup_rooms_not_read_page_house", 900, dark, p =>
                        {
                            p.Setup(title, screen, seen, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsNotRead.Key)]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("BR 2 (202) · Level 2") && said.Contains(RoomsNotRead.Line(RoomPlacement.NotEnclosed))
                                  && said.Contains("Guest bedroom (206) · Level 2") && said.Contains(RoomsNotRead.Line(RoomPlacement.Unplaced)),
                                  $"05v: each room by its name and level, with what to do ({string.Join(" | ", said)})");
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string) == RoomsStep.ShowInModel),
                                  "05v: Show in model in the foot");
                            Check(!said.Any(t => t.Contains("All answered", StringComparison.Ordinal) || t.Contains("check by hand", StringComparison.OrdinalIgnoreCase)),
                                  "05v: never \"All answered\", never \"check by hand\"");
                        });
                        // GOD-236: Show in model on that page, its line drawn as Revit's answer gives it (the selection, the tags
                        // and the zoom are Revit's: a live check); here, the button's wiring and the line it says
                        Step(make(theme, []), "05y_setup_rooms_not_read_shown_house", 900, dark, p =>
                        {
                            p.ShowsRooms = new RoomsShown(1, 1, 1, "Level 2", true, true, false, true);
                            p.Setup(title, screen, seen, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsNotRead.Key)], null, live: true);
                            Settle(p.View);
                            var show = FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && (b.Content as string) == RoomsStep.ShowInModel);
                            show?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, show));
                            Settle(p.View);
                            var line = RoomsNotRead.ShownLine(p.ShowsRooms, 1);
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == line),
                                  $"05y: Show in model says it is zoomed to and its tag shows where it is ({line})");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("check by hand", StringComparison.OrdinalIgnoreCase)),
                                  "05y: never \"check by hand\" on the page");
                        });
                        Step(make(theme, []), "05w_setup_sleeping_rooms_not_read_note_house", 900, dark, p =>
                        {
                            p.Setup(title, screen, seen, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                            Settle(p.View);
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, RoomsStep.NotReadNoteTag) && TextOf(t) == RoomsNotRead.SleepingNote(2)),
                                  "05w: the Sleeping rooms page says 2 rooms aren't listed, and why");
                        });
                        // every room one Gordium can't read: the Sleeping rooms page says so, never "No rooms are drawn yet"
                        var allOpen = open with { Marked = [.. open.Marked.Select(e => e with { Placement = RoomPlacement.NotEnclosed })] };
                        var noneSeen = new SetupDraft();
                        var noneRead = SetupScreen.Build(allOpen, [], real, noneSeen);
                        Step(make(theme, []), "05x_setup_sleeping_rooms_none_read_house", 700, dark, p =>
                        {
                            p.Setup(title, noneRead, noneSeen, [SetupView.RoomsTab, RoomsStep.OpenKey(RoomsMarks.SleepingKey)]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, RoomsStep.NotReadNoteTag)
                                                                     && TextOf(t) == RoomsNotRead.SleepingNote(noneRead.RoomsNotRead.Count))
                                  && !said.Any(t => t.StartsWith("No rooms are drawn yet", StringComparison.Ordinal) || t == "All answered")
                                  && said.Contains(RoomsNotRead.NothingToAnswer)
                                  && !FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string) == "Done"),
                                  $"05x: every room unreadable: the note, never \"No rooms are drawn yet\", \"All answered\" or Done ({string.Join(" | ", said)})");
                        });
                    }
                    // the code books (GOD-21): each book Gordium checks ticked from the facts with its reason, the books in force
                    // it doesn't check yet listed apart in grey (Ben, 2026-12-19, replacing GOD-7's "only those it checks")
                    {
                        var typed = new SetupDraft();
                        typed.Choose(Marks.Address, "106 Ithaca Rd");
                        var codes = SetupScreen.Build(hm, hs, real, typed);
                        Check(god.Options?.Codes is { Count: > 0 }, $"06: the real worker gives the codes ({god.Problem ?? "no problem"})");
                        // every row drawn as CodeBookRows decides it (GOD-21's redesign, Ben 2026-12-19): only the books that
                        // apply in "Codes we'll check", each by its name with why on its hover, its tick as decided (half-set
                        // while a blank fact decides it); every other book under "+ Add another code", folded
                        void Drawn(Pane p, string at, SetupScreen screen, SetupDraft draft)
                        {
                            var expected = CodeBookRows.Of(screen, draft);
                            var top = expected.Where(r => r.Ticked).ToList();
                            var rows = FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, CodeBooksStep.RowTag)).ToList();
                            Check(rows.Count == top.Count && top.Count > 0, $"{at}: each book that applies has its row ({rows.Count} of {top.Count})");
                            foreach (var (row, r) in rows.Zip(top))
                            {
                                var tick = FindAll<CheckBox>(row).Single();
                                var name = FindAll<TextBlock>(row).Single(t => Equals(t.Tag, CodeBooksStep.ReasonTag));
                                var waits = CodeBookRows.NeedsAnswer(screen, draft, r);
                                Check(tick.IsChecked == (waits ? null : true) && tick.IsEnabled == CodeBookRows.CanUntick(expected, r),
                                      $"{at}: {r.Short}'s tick as decided ({tick.IsChecked}/{tick.IsEnabled})");
                                Check(TextOf(name).StartsWith(CodeBookRows.Name(r.Book, CodeBookRows.HasEdition(r.Book) ? screen.Edition.Earlier : null), StringComparison.Ordinal)
                                      && name.ToolTip is TextBlock tip && TextOf(tip).StartsWith(r.Reason, StringComparison.Ordinal),
                                      $"{at}: {r.Short} by its name, its reason on hover ({r.Reason})");
                                Check(FindAll<TextBlock>(row).Any(t => t.IsVisible && Equals(t.Tag, CodeBooksStep.NeedsAnswerTag)) == waits,
                                      $"{at}: {r.Short} says needs an answer only while a blank fact decides it");
                            }
                            var add = FindAll<Expander>(p.View).SingleOrDefault(x => Equals(x.Tag, CodeBooksStep.AddTag));
                            Check(expected.Any(r => !r.Ticked) == (add is not null), $"{at}: every other book is under + Add another code");
                        }
                        Step(make(theme, []), "06_setup_codes_house", 900, dark, p =>
                        {
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            Settle(p.View);
                            Drawn(p, "06", codes, typed);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            // the design pass, screen 3: "No heading: the step label says it"
                            Check(!said.Any(t => t.StartsWith("Codes we", StringComparison.Ordinal)), "06: no heading over the list: the step label says it");
                            // GOD-21's redesign: nothing below the list; the books in force not checked go to the results' line
                            var notYet = codes.Codes!.Where(c => !c.Checks).Select(c => CodeBookRows.Name(c)).ToList();
                            Check(notYet.Count > 0 && !notYet.Any(said.Contains) && !said.Contains(SetupWords.OthersMayApply)
                                  && !said.Any(t => t.StartsWith("Gordium checks: ", StringComparison.Ordinal)),
                                  "06: no not-checked list, no other-codes line, no Gordium checks line on the screen");
                            Check(!FindAll<CheckBox>(p.View).Any(c => notYet.Any(t => (System.Windows.Automation.AutomationProperties.GetName(c) ?? "").EndsWith(t, StringComparison.Ordinal))),
                                  "06: a book Gordium doesn't check takes no tick, in the list or the Add list");
                            Check(!FindAll<ComboBox>(p.View).Any(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Code edition"),
                                  "06: no edition dropdown (each edition is an entry of the Add list)");
                        });
                        // the bug seen live: a new R-2 building had the Residential and Existing Building codes ticked
                        {
                            var flats = new SetupDraft();
                            flats.Choose(Marks.Address, "106 Ithaca Rd");
                            flats.Choose(Marks.Use, "multiple_family");
                            flats.Choose(Marks.ProjectWork, "New building");
                            var flatsScreen = SetupScreen.Build(hm, hs, real, flats);
                            Step(make(theme, []), "06c_setup_codes_new_apartments", 900, dark, p =>
                            {
                                p.Setup(title, flatsScreen, flats, [SetupView.CodesTab]);
                                Settle(p.View);
                                Drawn(p, "06c", flatsScreen, flats);
                                var on = FindAll<CheckBox>(p.View).Where(c => c.IsVisible && Equals(c.Tag, CodeBooksStep.TickTag) && c.IsChecked == true)
                                                                  .Select(c => System.Windows.Automation.AutomationProperties.GetName(c)).ToList();
                                Check(on.Count == 2 && on.Any(n => n.Contains("Zoning", StringComparison.Ordinal)) && on.Any(n => n.Contains("(BCNYS)", StringComparison.Ordinal)),
                                      $"06c: a new apartment building ticks zoning and the Building Code only ({string.Join(", ", on)})");
                            });
                        }
                        // one book left ticked: the others left out by you, the last one can't be taken off
                        {
                            var books = CodeBookTicks.Books(codes);
                            var one = new SetupDraft();
                            one.Choose(Marks.Address, "106 Ithaca Rd");
                            one.Choose(Marks.CodeBooks, SavedBooks.Write(codes.Place!.Jurisdiction!, [books[0].Key!]));
                            var oneScreen = SetupScreen.Build(hm, hs, real, one);
                            Step(make(theme, []), "06b_setup_codes_one_book_house", 900, dark, p =>
                            {
                                p.Setup(title, oneScreen, one, [SetupView.CodesTab]);
                                Settle(p.View);
                                Drawn(p, "06b", oneScreen, one);
                                var rows = CodeBookRows.Of(oneScreen, one);
                                Check(rows.Count(r => r.Ticked) == 1 && rows.Any(r => r.SaysLeftOut), "06b: one book ticked, a book that applies said left out by you");
                            });
                        }
                        // the five facts (Ben's decisions of 2026-12-06), on the apartment's records with the real worker's
                        // options: the group suggested from the use with its source, Code that governs with its edition and
                        // basis from the worker's list, Why / Change open; then an earlier edition, said plainly not covered
                        {
                            var (_, am, asides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
                            var five = new SetupDraft();
                            five.Choose(Marks.Zone, "R-3a");
                            five.Choose(Marks.Use, "multiple_family");
                            var fiveScreen = SetupScreen.Build(am, asides, real, five);
                            Step(make(theme, []), "02j_setup_five_facts_apartment", 900, dark, p =>
                            {
                                p.Setup("Four-unit apartment", fiveScreen, five, []);
                                Settle(p.View);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(said.Contains(SetupSteps.Building) && !said.Any(t => t.EndsWith("facts decide which laws apply", StringComparison.OrdinalIgnoreCase)),
                                      "02j: one THE BUILDING heading, no headline nor count over the facts (GOD-21)");
                                Check(FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)) == 5, "02j: five steps");
                                Check(FindAll<WrapPanel>(p.View).Any(w => w.IsVisible && Equals(w.Tag, SetupView.SuggestionTag)), "02j: the group is suggested, with Accept");
                                ScreenOneAsApproved(p.View);
                                // GOD-21: step 1 holds the five facts only; the code's card is gone from it (02j0 has the code books step)
                                Check(!said.Any(t => t.StartsWith("Checks against", StringComparison.Ordinal) || t.StartsWith("This building:", StringComparison.Ordinal)),
                                      "02j: no Checks against card on step 1 (GOD-21: the code books step says the code)");
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Check without them"), "02j: Check without them is gone");
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.CheckZoningOnly), "02j: Check zoning only, the district known");
                                var start = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                Check(!start.IsEnabled, "02j: Start waits for the five facts");
                            });
                            // GOD-21 (Ben, 2026-12-19): the code books step holds what step 1's "Checks against" card held:
                            // the code's why and law words on its reason's hover, the facts that decide it in a fold, the edition
                            Step(make(theme, []), "02j0_setup_codes_edition_apartment", 900, dark, p =>
                            {
                                p.Setup("Four-unit apartment", fiveScreen, five, [SetupView.CodesTab, CodeBooksStep.AddKey]);
                                Settle(p.View);
                                var governs = FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, CodeBooksStep.RowTag))
                                    .Select(d => FindAll<TextBlock>(d).FirstOrDefault(t => Equals(t.Tag, CodeBooksStep.ReasonTag)))
                                    .FirstOrDefault(t => t?.ToolTip is TextBlock w && TextOf(w).Contains("R101.2", StringComparison.Ordinal));
                                Check(governs?.ToolTip is TextBlock,
                                      "02j0: the code that governs says why, in the law's words, on its name's hover");
                                // apartments: the use decides the code, so no fact is asked (R101.2 can't apply)
                                Check(!FindAll<StackPanel>(p.View).Any(x => x.IsVisible && Equals(x.Tag, CodeBooksStep.DecidingTag)),
                                      "02j0: no deciding fact asked where the use decides the code");
                                // Ben's walkthrough (2026-12-19): every book not ticked is in the Add list and can be ticked
                                // (full control); none greyed; no earlier-edition entry
                                var added = FindAll<CheckBox>(p.View).Where(c => c.IsVisible && Equals(c.Tag, CodeBooksStep.TickTag) && c.IsChecked != true).ToList();
                                Check(added.Count > 0 && added.All(c => c.IsEnabled), "02j0: every book in the Add list can be ticked");
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("earlier edition", StringComparison.Ordinal)),
                                      "02j0: no earlier edition offered");
                                Check(FindAll<ComboBox>(p.View).Where(c => c.IsVisible && c.SelectedIndex >= 0)
                                          .All(c => c.SelectionBoxItem is string { Length: > 0 } || c.SelectionBoxItem is not (null or string)),
                                      "02j0: every chosen dropdown draws its choice");
                            });
                            // the stories counted from the model's levels (the grade plane known, every level told): suggested
                            // with its chip beside Accept (Ben's walkthrough, 2026-12-19; review: the occupancy's alone was pinned)
                            var levelled = am with
                            {
                                StoryLevels = [new StoryLevel("Level 1", 0, true, false), new StoryLevel("Level 2", 10, true, false), new StoryLevel("Level 3", 20, true, false)],
                                GradePlane = 0,
                            };
                            var levelScreen = SetupScreen.Build(levelled, asides, real, five);
                            Step(make(theme, []), "02j6_setup_stories_from_levels", 900, dark, p =>
                            {
                                p.Setup("Four-unit apartment", levelScreen, five);
                                Settle(p.View);
                                var row = FindAll<WrapPanel>(p.View).FirstOrDefault(w => w.IsVisible && Equals(w.Tag, SetupView.SuggestionTag)
                                    && FindAll<Button>(w).Any(b => b.Content is "Accept 3"));
                                Check(row is not null && FindAll<TextBlock>(row).Any(t => TextOf(t) == SetupSources.Levels),
                                      "02j6: three levels counted: \"Accept 3\" with its chip From the model's levels");
                            });
                            // the calm Setup, review round 1 of PR B: an earlier edition says nothing is checked yet, its list in
                            // reach to take it back (GOD-21: on the code books step, never a fold to open)
                            var earlierScreen = SetupScreen.Build(am, asides, real, five, edition: new EditionChoice("2020"));
                            Step(make(theme, []), "02j1_setup_earlier_edition_apartment", 900, dark, p =>
                            {
                                var kept = new HashSet<string> { SetupView.CodesTab, CodeBooksStep.AddKey };
                                p.Setup("Four-unit apartment", earlierScreen, five, kept);
                                Settle(p.View);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(said.Contains("Edition 2020: Gordium has no rules for it, not checked"),
                                      "02j1: a saved earlier edition is said in one line, not checked");
                                Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Content, "Use 2025")),
                                      "02j1: Use 2025 takes the edition Gordium checks back");
                                Check(!FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, CodeBooksStep.RowTag)
                                          && FindAll<TextBlock>(d).Any(t => TextOf(t).Contains("Building Code", StringComparison.Ordinal) || TextOf(t).Contains("Residential Code", StringComparison.Ordinal))),
                                      "02j1: a state book of an edition Gordium doesn't check is never listed ticked");
                                Check(!FindAll<Button>(p.View).Any(t => t.IsVisible && Equals(t.Tag, CodeBooksStep.OverrideTag)),
                                      "02j1: no Building Code override while nothing is checked");
                                // the edition taken back (the form drawn again, in force): the warning goes
                                p.Setup("Four-unit apartment", fiveScreen, five, kept);
                                Settle(p.View);
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("not checked", StringComparison.Ordinal) && TextOf(t).StartsWith("Edition", StringComparison.Ordinal)),
                                      "02j1: the edition taken back, nothing says it isn't covered");
                                // review round 3: with no list of books (the checker not started, or its list failed) the
                                // earlier edition is still said and still taken back here: never a check stuck with no way out
                                var noList = SetupScreen.Build(am, asides, real with { Codes = null, CodesProblem = "the list failed" }, five,
                                                               edition: new EditionChoice("2020"));
                                p.Setup("Four-unit apartment", noList, five, kept);
                                Settle(p.View);
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Edition 2020: Gordium has no rules for it, not checked")
                                      && FindAll<Button>(p.View).Any(c => c.IsVisible && Equals(c.Content, "Use the edition in force")),
                                      "02j1: no list of books, the earlier edition is said and its list is in reach");
                            });
                            // GOD-7 (Ben, 2026-12-07): no "Which phase are you in?" card, ever; the form itself stays in view
                            // while the check runs, on whichever tab, to look at (read only), its progress and Cancel above it
                            var all5 = new SetupDraft();
                            all5.Choose(Marks.Zone, "R-3a");
                            all5.Choose(Marks.Use, "multiple_family");
                            all5.Choose(Marks.OccupancyGroups, "R-2");
                            all5.Choose(Marks.StoriesAboveGradePlane, "3");
                            all5.Choose(Marks.SprinklerSystem, "None");
                            all5.Choose(Marks.ProjectWork, "New building");
                            var started = SetupScreen.Build(am, asides, real, all5, setsAsked: true);
                            Check(SetupSteps.CanStart(started),
                                  $"02l: the five facts chosen start the full check (left: {string.Join(", ", started.Steps.Where(st => !st.Done).Select(st => st.Key))})");
                            bool PhaseAsked(Pane p) =>
                                FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Any(t => t.IsVisible && (t.Tag as string)?.StartsWith("preset:", StringComparison.Ordinal) == true)
                                || FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFirst.Title);
                            Step(make(theme, []), "02l_form_in_view_while_checking_apartment", 900, dark, p =>
                            {
                                p.Setup("Four-unit apartment", started, all5, key: "doc-l");
                                p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-l");
                                Settle(p.View);
                                Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)), "02l: the check's progress and Cancel show");
                                Check(FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)),
                                      "02l: the form's facts stay in view while the check runs (GOD-7: Setup can be looked at)");
                                // GOD-7 item 2's root cause: the whole form was disabled, its tabs too; now the screens' bar
                                // works (GOD-21: its four parts, each a button to its screen) and the fields under it are read only
                                var tabs = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, SetupFrame.SegmentTag)).ToList();
                                Check(tabs.Count == SetupPages.Count && tabs.All(b => b.IsEnabled), $"02l: the four screens' parts are usable while the check runs ({tabs.Count(b => b.IsEnabled)} of {tabs.Count})");
                                Check(FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).All(d => !d.IsEnabled),
                                      "02l: the facts under the tabs are read only while the check runs");
                                Check(!PhaseAsked(p), "02l: no phase is asked, ever (GOD-7)");
                                // the results, even shown as a first check's (the card's old trigger): no card, the list at once
                                p.Show("Four-unit apartment", DateTime.Now, ResultRows.Build(apartment, "New Construction", [], null), new Dictionary<string, string>(),
                                       key: "doc-l", chooseFirst: true);
                                Settle(p.View);
                                Check(!p.ShowsFirstCard && !PhaseAsked(p), "02l: a first check's results open on the list, no phase card (GOD-7)");
                            });
                            // GOD-21 part 1: the summary a project already set up opens on, one row per step with Edit; the
                            // code books row highlighted while a fact deciding them changed since the last check (here the
                            // five chosen and not saved on a project checked before), and Save waits for their Continue
                            var returning = started with { CheckedBefore = true };
                            Step(make(theme, []), "02m_setup_summary_confirm_books_apartment", 740, dark, p =>
                            {
                                p.Setup("Four-unit apartment", returning, all5, [SetupPages.SummaryKey]);
                                Settle(p.View);
                                var rows = FindAll<Border>(p.View).Where(b => b.IsVisible && (Equals(b.Tag, SetupFrame.SummaryRowTag) || Equals(b.Tag, SetupFrame.ConfirmRowTag))).ToList();
                                Check(rows.Count == SetupPages.Count, $"02m: one summary row per step ({rows.Count})");
                                Check(rows.Count(b => Equals(b.Tag, SetupFrame.ConfirmRowTag)) == 1
                                      && System.Windows.Automation.AutomationProperties.GetName(rows.Single(b => Equals(b.Tag, SetupFrame.ConfirmRowTag))).StartsWith(SetupPages.Name(SetupPage.CodeBooks), StringComparison.Ordinal),
                                      "02m: only the code books row is highlighted");
                                Check(FindAll<Button>(p.View).Count(b => b.IsVisible && Equals(b.Tag, SetupFrame.EditTag)) == SetupPages.Count, "02m: an Edit (or Confirm) per row");
                                var save = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                Check(save.IsVisible && !save.IsEnabled && (save.Content as string) == PaneWords.ConfirmBooksFirst, $"02m: Save waits for the books ({save.Content})");
                            });
                            Step(make(theme, []), "02n_setup_summary_apartment", 740, dark, p =>
                            {
                                p.Setup("Four-unit apartment", returning, all5, [SetupPages.SummaryKey, SetupSummary.ConfirmedKey(returning, all5)]);
                                Settle(p.View);
                                Check(!FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, SetupFrame.ConfirmRowTag)), "02n: confirmed, no row highlighted");
                                Check(FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)) is { IsVisible: true, IsEnabled: true }, "02n: Save and check offered");
                                // the design pass, screen 6: a dot per row, filled when done, hollow when partly, never a pass green
                                var summaryRows = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, SetupFrame.SummaryRowTag)).ToList();
                                var dots = summaryRows.Select(r => FindAll<System.Windows.Shapes.Ellipse>(r).SingleOrDefault()).ToList();
                                var pass = ((SolidColorBrush)p.View.FindResource(PanelTokens.StatusPass)).Color;
                                Check(summaryRows.Count == 4 && dots.All(d => d is not null && (Equals(d.Tag, SetupFrame.DoneDotTag) || Equals(d.Tag, SetupFrame.PartlyDotTag)))
                                      && dots.All(d => !(d!.Fill is SolidColorBrush f && f.Color == pass) && !(d.Stroke is SolidColorBrush k && k.Color == pass))
                                      && dots.Zip(new[] { SetupSummary.ProjectDone(returning, all5), SetupSummary.BooksDone(returning, all5), SetupSummary.RoomsDone(returning, all5), SetupSummary.MoreDone(returning, all5) })
                                             .All(x => Equals(x.First!.Tag, x.Second ? SetupFrame.DoneDotTag : SetupFrame.PartlyDotTag))
                                      // a filled dot really drawn (review round 3 of #569): a done one filled, a partly one hollow
                                      && dots.Any(d => Equals(d!.Tag, SetupFrame.DoneDotTag))
                                      && dots.All(d => Equals(d!.Tag, SetupFrame.DoneDotTag) ? d.Fill is SolidColorBrush : d.Fill is null),
                                      $"02n: a dot per row, filled done or hollow partly, never green ({string.Join(", ", dots.Select(d => d?.Tag))})");
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(said.Any(t => t.EndsWith(" answered · " + SetupSummary.Optional, StringComparison.Ordinal)), "02n: More facts says its count is optional");
                            });
                            // the frame over a step: its four parts, "Project details · Step 2 of 4", the question; Back and Continue
                            Step(make(theme, []), "02o_setup_frame_code_books_apartment", 740, dark, p =>
                            {
                                p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab]);
                                Settle(p.View);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                // "Step 2 of 4 · Code books" and no question heading under it (Ben, 2026-12-20: all four removed)
                                Check(said.Contains(SetupPages.StepName(SetupPage.CodeBooks)) && !said.Contains(SetupPages.Question(SetupPage.CodeBooks))
                                      && !said.Contains(CodeBookRows.Question),
                                      "02o: the step's line, and no question heading");
                                // decision 2 (Ben, 2026-12-20): no grey list of the books in force Gordium doesn't check
                                Check(!said.Contains(CodeBookRows.NotYetHeading) && !said.Any(t => t.StartsWith("Also in force", StringComparison.OrdinalIgnoreCase)),
                                      "02o: no \"in force, not checked\" list");
                                // each book says why it applies, on screen under its name (design pass section 3)
                                var whys = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, CodeBooksStep.WhyTag)).Select(TextOf).ToList();
                                var bookRows = FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, CodeBooksStep.RowTag));
                                Check(bookRows > 0 && whys.Count > 0 && whys.All(w => w.Length > 0), $"02o: a why line under the books ({whys.Count} of {bookRows} rows)");
                                var parts = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, SetupFrame.SegmentTag)).ToList();
                                Check(parts.Count == SetupPages.Count, "02o: the four parts");
                                // each part's line drawn across it (CI's render of 40f7b01: the button style left it 0 px wide)
                                var lines = parts.Select(b => FindAll<Border>(b).FirstOrDefault(x => x.Height == 4)).ToList();
                                Check(lines.All(l => l is { ActualWidth: > 20 }), $"02o: each part's line is drawn ({string.Join(", ", lines.Select(l => $"{l?.ActualWidth ?? 0:0}"))} px)");
                                Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, SetupView.BackTag))
                                      && FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, SetupView.ContinueTag)), "02o: Back and Continue");
                                Check(!FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsVisible, "02o: Save and check waits for the last step");
                                // only the district and use chosen (Check zoning only offered on step 1, 02j): never on step 2
                                p.Setup("Four-unit apartment", fiveScreen, five, [SetupView.CodesTab]);
                                Settle(p.View);
                                Check(SetupSteps.ZoningOnly(fiveScreen, five) && !FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.ZoningOnlyTag)),
                                      "02o: Check zoning only is step 1's only");
                            });
                            // the Codes tab open when the check starts (Save opens it, GOD-6) stays in view while it runs, and so
                            // when Save's own write shows the form anew during it; no card over it
                            Step(make(theme, []), "07d_check_started_on_save_apartment", 900, dark, p =>
                            {
                                bool Codes() => FindAll<DockPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, CodeBooksStep.RowTag));
                                p.Setup("Four-unit apartment", started, all5, key: "doc-s");                       // the Project tab, before Save
                                p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-s"); // Save: the Codes tab
                                p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-1), "doc-s");               // and the check begun
                                Settle(p.View);
                                // a check begun from Project details moves to the Results tab, its progress there (GOD-21 idea 3)
                                Check(p.Tab == PaneTab.Results && !PhaseAsked(p), "07d: after Save, the check's progress on the Results tab, no phase card");
                                p.Progress(CheckStage.Checking, DateTime.Now);
                                p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-s"); // Project details opened again
                                Settle(p.View);
                                Check(Codes() && !PhaseAsked(p), "07d: Project details opened during the check: the codes in force, no phase card");
                            });
                            // the two-fact draft (only zone and use): there only the edition hides Check zoning only (review round 7)
                            // eval of the UX stack (live, Revit 2027): the last of the five typed into its box, then Tab
                            // (no Enter, no redraw), Start wakes as the footer says "Then checks"; it stayed grey
                            {
                                var four = new SetupDraft();
                                four.Choose(Marks.Zone, "R-3a");
                                four.Choose(Marks.Use, "multiple_family");
                                four.Choose(Marks.OccupancyGroups, "R-2");
                                four.Choose(Marks.SprinklerSystem, "None");
                                four.Choose(Marks.ProjectWork, "New building");
                                var fourScreen = SetupScreen.Build(am, asides, real, four);
                                Step(make(theme, []), "02j2_last_fact_typed_starts", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", fourScreen, four);
                                    Settle(p.View);
                                    var start = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                    Check(!start.IsEnabled, "02j2: Start waits while the stories are blank");
                                    var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                        && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                    stories.Text = "2";                     // a keystroke: the draft follows, no redraw
                                    Settle(p.View);
                                    // the calm Setup: ready, the sentence is Start's tooltip, never a line under it
                                    Check(start.ToolTip is TextBlock tip && TextOf(tip).Contains("Then checks;", StringComparison.Ordinal)
                                          && !FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("Then checks;", StringComparison.Ordinal)),
                                          "02j2: Start's tooltip says the check starts; no line under it");
                                    Check(start.IsEnabled, "02j2: Start wakes with the last fact typed, as the footer says, without Enter");
                                    // eval of the UX stack: each row's "Set" follows the typing too
                                    var saidNow = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(!saidNow.Any(t => t.EndsWith(" of 5 set", StringComparison.Ordinal)), "02j2: no count line (GOD-21: the step bar is the progress)");
                                    Check(FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)
                                              && System.Windows.Automation.AutomationProperties.GetName(d).EndsWith(", set", StringComparison.Ordinal)) == 5,
                                          "02j2: every row says set, the typed one too");
                                    bool ZoningLink() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.ZoningOnlyTag));
                                    Check(!ZoningLink(), "02j2: Check zoning only goes as Start wakes (never both)");
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!start.IsEnabled, "02j2: emptied again, Start waits again");
                                    Check((start.Content as string) == "1 step left to set", $"02j2: waiting, Start says what for ({start.Content})");
                                    Check(SetRows(p) == 4, $"02j2: emptied, its row's Set goes ({SetRows(p)} of 5 set)");
                                    Check(ZoningLink(), "02j2: emptied again, Check zoning only is back");
                                });
                                // the final pass's live run (2026-12-08, the 4-unit copy): Stories held 0, the box emptied and
                                // Save and check pressed: still "Set", and checked as 0 with nothing said. Emptied over a held
                                // count, the step is not set, Start waits, and Save would refuse it saying what the model holds
                                var heldZero = am with { ProjectMarks = new Dictionary<Guid, MarkValue>(am.ProjectMarks) { [Marks.StoriesAboveGradePlane.Guid] = new(true, 0) } };
                                var zeroDraft = new SetupDraft();
                                zeroDraft.Choose(Marks.Zone, "R-3a");
                                zeroDraft.Choose(Marks.Use, "multiple_family");
                                zeroDraft.Choose(Marks.OccupancyGroups, "R-2");
                                zeroDraft.Choose(Marks.SprinklerSystem, "None");
                                zeroDraft.Choose(Marks.ProjectWork, "New building");
                                var zeroScreen = SetupScreen.Build(heldZero, asides, real, zeroDraft);
                                Step(make(theme, []), "02j5_a_held_count_emptied_waits", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", zeroScreen, zeroDraft);
                                    Settle(p.View);
                                    var start = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                    var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                        && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                    Check(start.IsEnabled && stories.Text == "0", $"02j5: Stories held 0 and the five set: Start offered ({stories.Text})");
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!start.IsEnabled && (start.Content as string) == "1 step left to set",
                                          $"02j5: emptied over the held 0, Start waits ({start.Content})");
                                    Check(SetRows(p) == 4, $"02j5: emptied over the held 0, its row's Set goes ({SetRows(p)} of 5 set)");
                                    Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("Saves 1 fact", StringComparison.Ordinal)),
                                          "02j5: the footer never says Save writes the emptied box");
                                    Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("Stories above grade plane left blank: the model holds 0.", StringComparison.Ordinal)
                                                                               && TextOf(t).EndsWith("Answer stories to continue.", StringComparison.Ordinal)),
                                          "02j5: the footer says why, as it is typed, and still what the check waits for");
                                    var foot5 = FindAll<Border>(p.View).Single(b => b.IsVisible && Equals(b.Tag, SetupView.FootTag));
                                    // the foot's buttons and three lines (what Save writes, the emptied box, what waits), as any
                                    // footer saying a Save and what waits; never more (02g's 70 px is the blank form's two lines)
                                    Check(foot5.ActualHeight <= 80, $"02j5: with the emptied box said, the foot is at most three lines ({foot5.ActualHeight:0} px)");
                                    Check(FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.UndoTag)), "02j5: Undo changes brings the 0 back");
                                    Check(!FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.ZoningOnlyTag)),
                                          "02j5: no Check zoning only, whose Save would refuse the emptied box");
                                    Check(zeroDraft.Writes(zeroScreen.Fields).Problems.Any(w => w.StartsWith("Stories above grade plane: left blank, but the model still holds 0", StringComparison.Ordinal)),
                                          "02j5: Save would refuse it, saying the model still holds 0");
                                });
                                // eval of the UX stack: drawn with nothing chosen, a typed fact brings Undo changes (and an emptied
                                // box takes it away), the step's circle and "1 of 5 set", without a redraw
                                var nothing = new SetupDraft();
                                var nothingScreen = SetupScreen.Build(am, asides, real, nothing);
                                Step(make(theme, []), "02j4_typing_updates_the_form", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", nothingScreen, nothing);
                                    Settle(p.View);
                                    bool Undo() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.UndoTag));
                                    Check(!Undo() && SetRows(p) == 0, "02j4: nothing chosen, no Undo, no row set");
                                    var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                        && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                    stories.Text = "2";
                                    Settle(p.View);
                                    Check(Undo(), "02j4: a typed fact brings Undo changes");
                                    Check(SetRows(p) == 1, "02j4: the typed row says Set");
                                    Check(FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)
                                              && System.Windows.Automation.AutomationProperties.GetName(d).StartsWith("Stories above grade plane, set", StringComparison.Ordinal)),
                                          "02j4: the typed row says set");
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!Undo() && SetRows(p) == 0, "02j4: emptied, Undo and its Set go");
                                });
                                // review round 2 of the eval fixes: drawn with all five chosen (no link offered then), a box
                                // emptied after brings Check zoning only, as Start greys
                                var allFive = new SetupDraft();
                                allFive.Choose(Marks.Zone, "R-3a");
                                allFive.Choose(Marks.Use, "multiple_family");
                                allFive.Choose(Marks.OccupancyGroups, "R-2");
                                allFive.Choose(Marks.StoriesAboveGradePlane, "2");
                                allFive.Choose(Marks.SprinklerSystem, "None");
                                allFive.Choose(Marks.ProjectWork, "New building");
                                var allScreen = SetupScreen.Build(am, asides, real, allFive);
                                Step(make(theme, []), "02j3_a_fact_emptied_offers_zoning_only", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", allScreen, allFive);
                                    Settle(p.View);
                                    bool ZoningLink() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.ZoningOnlyTag));
                                    var start = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                    Check(start.IsEnabled && !ZoningLink(), "02j3: all five chosen, Start and no zoning-only link");
                                    var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                        && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!start.IsEnabled && ZoningLink(), "02j3: a fact emptied, Start greys and Check zoning only is offered");
                                });
                            }
                            var earlier = SetupScreen.Build(am, asides, real, five, edition: EditionChoice.Read("earlier:2020"));
                            Step(make(theme, []), "02k_setup_earlier_edition_apartment", 900, dark, p =>
                            {
                                // step 1 (the form opens there, GOD-21): no zoning-only check and no Start on an edition not covered
                                p.Setup("Four-unit apartment", earlier, five, []);
                                Settle(p.View);
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.CheckZoningOnly), "02k: nothing is checked, zoning only included");
                                Check(!FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsEnabled, "02k: Start never runs on an edition Gordium doesn't cover");
                                // the Code books step, where the edition is said (CodeBooksStep.EditionBlocked; the picture shows it)
                                p.Setup("Four-unit apartment", earlier, five, [SetupView.CodesTab]);
                                Settle(p.View);
                                // one line (Ben's walkthrough, 2026-12-19): the edition, no rules, not checked; the long words on its hover
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Edition 2020: Gordium has no rules for it, not checked"
                                                                          && t.ToolTip is not null),
                                      "02k: an earlier edition is said plainly not covered");
                                // all five facts chosen (02j3's draft, where Start is enabled on the edition covered): only the
                                // edition keeps Start off (review round 1 of PR #540: with two facts, Start was off for them alone)
                                var allFive = new SetupDraft();
                                allFive.Choose(Marks.Zone, "R-3a");
                                allFive.Choose(Marks.Use, "multiple_family");
                                allFive.Choose(Marks.OccupancyGroups, "R-2");
                                allFive.Choose(Marks.StoriesAboveGradePlane, "2");
                                allFive.Choose(Marks.SprinklerSystem, "None");
                                allFive.Choose(Marks.ProjectWork, "New building");
                                var covered = SetupScreen.Build(am, asides, real, allFive);
                                p.Setup("Four-unit apartment", covered, allFive);
                                Settle(p.View);
                                Check(FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsEnabled, "02k: the five facts, the edition covered: Start runs");
                                p.Setup("Four-unit apartment", SetupScreen.Build(am, asides, real, allFive, edition: EditionChoice.Read("earlier:2020")), allFive);
                                Settle(p.View);
                                Check(!FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsEnabled, "02k: the five facts, an earlier edition: Start never runs");
                                // the picture: the code books step, where the edition is said
                                p.Setup("Four-unit apartment", earlier, five, [SetupView.CodesTab]);
                                Settle(p.View);
                            });
                        }
                        Step(make(theme, []), "07_setup_codes_while_checking_house", 740, dark, p =>
                        {
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-6));
                            Settle(p.View);
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)), "07: the check's progress shows");
                            Check(FindAll<DockPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, CodeBooksStep.RowTag)), "07: the codes stay in view under it, after Save");
                        });
                        // Save and check as it runs in Revit: a change the check didn't make itself (Save's own write;
                        // the read's filling of makers' clear openings) reads the facts again, so the form is shown anew
                        // while the checker works (2026-12-02: its progress then dropped to the form's foot, and the header
                        // lost Cancel, for the rest of the check). The progress stays at the top, under the header's Cancel
                        Step(make(theme, []), "07b_setup_shown_again_while_checking_house", 740, dark, p =>
                        {
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-8));
                            p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-6));
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            Settle(p.View);
                            var cards = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)).ToList();
                            Check(cards.Count == 1, $"07b: one progress card ({cards.Count})");
                            var cardTop = cards.Count == 0 ? double.MaxValue : cards[0].TranslatePoint(new Point(0, 0), p.View).Y;
                            var codesTop = FindAll<DockPanel>(p.View).Where(s => s.IsVisible && Equals(s.Tag, CodeBooksStep.RowTag))
                                                                       .Select(s => s.TranslatePoint(new Point(0, 0), p.View).Y).DefaultIfEmpty(-1).Min();
                            Console.WriteLine($"07b: the progress card's top at {cardTop:0} px, the first code's at {codesTop:0} px");
                            Check(cardTop < 120 && cardTop < codesTop, $"07b: the progress is at the top, above the codes ({cardTop:0} px, codes at {codesTop:0} px)");
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Content, CheckWords.Cancel)), "07b: Cancel is in the header");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("Checking (", StringComparison.Ordinal)),
                                  "07b: the progress is said once, in its card (no line under the header too)");
                        });
                    }
                    // the slim Save button (GOD-6: "a lot smaller in vertical size"), measured
                    Step(make(theme, []), "02g_setup_footer_house", 740, dark, p =>
                    {
                        var blank = SetupScreen.Build(hm, hs, real, new SetupDraft());
                        p.Setup(title, blank, new SetupDraft(), [SetupPages.MoreFactsKey]);   // step 4, where Save is shown (GOD-21)
                        Settle(p.View);
                        var save = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                        Check(save.IsVisible, "02g: Save and check shown on the last step");
                        var foot = FindAll<Border>(p.View).Single(b => b.IsVisible && Equals(b.Tag, SetupView.FootTag));
                        Console.WriteLine($"02g: Save button {save.ActualHeight:0} px tall, the foot {foot.ActualHeight:0} px");
                        Check(save.ActualHeight <= 22, $"02g: the Save button is slim ({save.ActualHeight:0} px)");
                        Check(foot.ActualHeight <= 70, $"02g: the foot is at most 70 px ({foot.ActualHeight:0} px)");
                    });
                }
                // the results as two views (UI polish PR 3): the four-unit apartment's real answer (Ben's 2026-11-23
                // request), What to fix (the default) and By code, light and dark; stale By code never green
                {
                    const string title = "Four-unit apartment";
                    var when = new DateTime(2026, 11, 23, 11, 42, 0);
                    var rows = ResultRows.Build(apartment, "New Construction", [], null);
                    var views = rows.Views!;
                    Check(views.Fix.Count > 0 && views.Code.Count > 0, "apartment: both views have entries");
                    Step(make(theme, []), "13_what_to_fix_apartment", 900, dark, p => p.Show(title, when, rows, Labels(apartment), view: ResultsViewKind.WhatToFix));
                    // GOD-32: a result's page where its reading sits at or within a hair of its limit (the near-limit
                    // answer: make_near_limit_answer.py, made by CI), its figure and how-far words this commit's
                    // checker's: a render of main's beside a pull request's shows only how those words changed
                    var nearPath = Path.Combine(answers, "near_limit_check_answer.json");
                    if (File.Exists(nearPath))
                    {
                        var near = Load(nearPath);
                        var nearRows = ResultRows.Build(near, "New Construction", [], null);
                        foreach (var item in near.Items)
                            Step(make(theme, []), $"47_how_far_{item.Id.Replace("near.", "", StringComparison.Ordinal)}", 900, dark, p =>
                            {
                                p.Show(title, when, nearRows, Labels(near));
                                p.OpenResult(item.Id);
                                Settle(p.View);
                                // its page open, its how-far words on it (every result's page says them; a pass has no callout)
                                var howFar = item.Raw.GetProperty("how_far").GetString()!;
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                // its own page (its id line, "near.… · section", shown only on a result's page), its words on it
                                Check(said.Any(t => t.StartsWith(item.Id + " · ", StringComparison.Ordinal))
                                      && said.Any(t => t.Contains(howFar, StringComparison.Ordinal)),
                                      $"47 {item.Id}: its own page is open and says its how-far words ({howFar})");
                            });
                    }
                    else if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                        Check(false, "no near-limit answer (make_near_limit_answer.py), so its renders are left out");
                    // GOD-31: the line under the verdict says a code book Checked only if its law ran: the apartment as
                    // checked (egress ran), egress waiting on the rooms, and both NY laws waiting (the governing code not
                    // decided: the second law's line "egress.waiting#<key>"), each made as CheckProject makes it
                    foreach (var (scene, waiting) in new (string, string[])[]
                             {
                                 ("46a_coverage_egress_ran_apartment", []),
                                 ("46b_coverage_egress_waiting_apartment", [BuildingCode]),
                                 ("46c_coverage_both_laws_waiting_apartment", [ResidentialCode, BuildingCode]),
                             })
                    {
                        var answer = waiting.Length == 0 ? apartment : LawsWaiting(Path.Combine(answers, "four_unit_apartment_check_answer.json"), waiting);
                        var model = ResultRows.Build(answer, "New Construction", [], null);
                        var codes = God6.Made.Value.Options?.Codes;
                        var line = CodeBookRows.CoverageLine([.. (model.Views?.Sets?.Books ?? []).Select(b => (b.Key, b.Title))], codes,
                                                             [.. (model.Views?.Sets?.LeftOutBooks ?? []).Select(b => (b.Key, b.Title))],
                                                             CodeBookRun.DownOf(answer),
                                                             // what of each book the check covered, as CheckProject says it (GOD-121)
                                                             model.Views is { } covered ? CalmPane.ScopeLine(covered) : null);
                        Step(make(theme, []), scene, 900, dark, p =>
                        {
                            p.Show(title, when, model, Labels(answer), coverage: line);
                            Settle(p.View);
                            var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, "pane.coverage")).Select(TextOf).ToList();
                            Console.WriteLine($"{scene}: {string.Join(" | ", shown)}");
                            var said = string.Join(" ", shown);
                            Check(line is not null && said.Contains(line, StringComparison.Ordinal), $"{scene}: the coverage line shown under the verdict ({said})");
                            // GOD-121: what of each book Gordium checks, from the check's own tree, then the books not checked
                            const string Scope = "Gordium checks rules from ";
                            if (waiting.Length == 0)
                                Check(said.StartsWith(Scope, StringComparison.Ordinal) && said.Contains("Building Code chapters", StringComparison.Ordinal)
                                      && !said.Contains("didn't run", StringComparison.Ordinal), $"{scene}: egress ran, so its chapters are said checked ({said})");
                            else
                            {
                                // what is said checked: the part before "Not checked:"
                                var ran = said.Split(" Not checked: ")[0];
                                // zoning ran in every scene: its articles said; a law waiting never said checked
                                Check(ran.StartsWith(Scope, StringComparison.Ordinal) && ran.Contains("Zoning", StringComparison.Ordinal)
                                      && said.Contains(" Not checked: ", StringComparison.Ordinal) && !ran.Contains("Building Code", StringComparison.Ordinal) && !ran.Contains("Residential Code", StringComparison.Ordinal)
                                      // each waiting book said once, after Not checked, with why
                                      && Regex.Matches(said.Split(" Not checked: ")[^1], "didn't run: no rooms drawn yet").Count == waiting.Length,
                                      $"{scene}: a law waiting on the rooms is never said checked, but not checked with why ({said})");
                            }
                        });
                    }
                    // PR #653: a law whose rules weren't used says what to do in that line, not "its rules couldn't be
                    // used" (Gordium's files changed after it started; its rules being re-validated)
                    foreach (var (scene, down) in new (string, string)[]
                             {
                                 ("46d_coverage_restart_apartment", "Gordium's files changed after it started; close and reopen Revit or Rhino to check with them"),
                                 ("46e_coverage_revalidating_apartment", "its rules are being re-validated; run the check again in a few minutes"),
                             })
                    {
                        var answer = LawsWaiting(Path.Combine(answers, "four_unit_apartment_check_answer.json"), [BuildingCode], down);
                        var model = ResultRows.Build(answer, "New Construction", [], null);
                        var codes = God6.Made.Value.Options?.Codes;
                        var line = CodeBookRows.CoverageLine([.. (model.Views?.Sets?.Books ?? []).Select(b => (b.Key, b.Title))], codes,
                                                             [.. (model.Views?.Sets?.LeftOutBooks ?? []).Select(b => (b.Key, b.Title))],
                                                             CodeBookRun.DownOf(answer));
                        Step(make(theme, []), scene, 900, dark, p =>
                        {
                            p.Show(title, when, model, Labels(answer), coverage: line);
                            Settle(p.View);
                            var said = string.Join(" ", FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, "pane.coverage")).Select(TextOf));
                            Console.WriteLine($"{scene}: {said}");
                            Check(said.Contains($"(egress didn't run: {down})", StringComparison.Ordinal)
                                  && !said.Contains(CodeBookRun.RulesNotUsed, StringComparison.Ordinal),
                                  $"{scene}: the line under the verdict says what to do ({said})");
                        });
                        // GOD-213 (#657's live check: "– Hidden  gov.ny.building.2025.pdf: not checked"): under a filter,
                        // the book whose law didn't run is one "Not checked" line saying why, by its own name, never "Hidden"
                        Step(make(theme, []), scene.Replace("_apartment", "_filtered_apartment", StringComparison.Ordinal), 900, dark, p =>
                        {
                            p.Show(title, when, model, Labels(answer), coverage: line);
                            Settle(p.View);
                            if (!p.IsOpen(PaneTree.FilterKey(PaneFilter.Pass)))
                                p.Toggle(PaneTree.FilterKey(PaneFilter.Pass));
                            Settle(p.View);
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            var bc = list.Items.OfType<HiddenBookItem>().Where(h => h.Entry.LawDown).ToList();
                            var chips = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Console.WriteLine($"{scene} filtered: {string.Join(" | ", bc.Select(h => h.Entry.Words))}");
                            Check(bc.Count == 1 && bc[0].Entry.Book == "BCNYS" && bc[0].Entry.Words == $"BCNYS: not checked · {down}",
                                  $"{scene} filtered: the down book's one line says it isn't checked and why ({string.Join(" | ", bc.Select(h => h.Entry.Words))})");
                            Check(chips.Contains(PaneTree.NotCheckedMark + " " + FailLetter.NotCheckedChip) && chips.Contains($"BCNYS · {down}")
                                  && !chips.Any(c => c.Contains(".pdf", StringComparison.Ordinal)),
                                  $"{scene} filtered: its chip says Not checked, and no book is named by its file");
                        });
                    }
                    // GOD-222: Check again while the Building Code's rules are re-validated, then once they ran again: the line
                    // under the header (and What changed) names the law and why, never "907 rules left the check" nor, the
                    // check after, "907 rules changed" (no rule changed: the law was held for a few minutes)
                    {
                        var heldAnswer = LawsWaiting(Path.Combine(answers, "four_unit_apartment_check_answer.json"), [BuildingCode],
                                                     "its rules are being re-validated, run the check again in a few minutes");
                        var held = ResultRows.Build(heldAnswer, "New Construction", [], null);
                        var ran = ResultRows.Build(apartment, "New Construction", [], null);
                        foreach (var (scene, before, beforeLabels, after, afterLabels, says) in new[]
                                 {
                                     ("46f_law_not_run_status_apartment", ran, Labels(apartment), held, Labels(heldAnswer),
                                      "Egress (NY State Building Code 2025) didn't run: its rules are being re-validated, run the check again in a few minutes"),
                                     ("46g_law_ran_again_status_apartment", held, Labels(heldAnswer), ran, Labels(apartment),
                                      // counted from the answer's own items, apart from the pane's reading of them: its rules
                                      // (each once) and its other results (no rule)
                                      $"Egress (NY State Building Code 2025) ran this time but not last time, so its {LawCounts(apartment, heldAnswer).Rules} rules and "
                                      + $"{LawCounts(apartment, heldAnswer).Others} other results aren't compared with the last check"),
                                 })
                            Step(make(theme, []), scene, 900, dark, p =>
                            {
                                p.Show(title, when, before, beforeLabels, key: "doc-a");
                                p.Click();
                                p.Progress(CheckStage.Reading, when.AddMinutes(9), "doc-a");
                                p.Progress(CheckStage.Checking, when.AddMinutes(9));
                                p.Show(title, when.AddMinutes(9), after, afterLabels, key: "doc-a");
                                Settle(p.View);
                                var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                var line = shown.Where(t => t.StartsWith("Check done", StringComparison.Ordinal)).ToList();
                                Console.WriteLine($"{scene}: {string.Join(" | ", line)}");
                                Check(line.Count == 1 && line[0].Contains(says, StringComparison.Ordinal)
                                      && !Regex.IsMatch(line[0], @"\d+ rules? (left the check|changed)"),
                                      $"{scene}: the line under the header says the law didn't run, or ran again, by name ({string.Join(" | ", line)})");
                                Check(!shown.Any(t => Regex.IsMatch(t, @"\d{3,} (rules?|rows?) (left the check|changed)")),
                                      $"{scene}: no count of the held law's rules said left or changed anywhere");
                            });
                    }
                    // ST-16 (Ben's rule of 2026-12-17): elements only their names say are no stair keep the stairs in
                    // review, and the pane asks "Is this a stair?" of them, "not a stair" pre-ticked, never cleared
                    // without the architect's click (the check's own read, as InteriorReader gives it)
                    {
                        NotAStairSuggestion[] named =
                        [
                            new("gm-drain", "OST_GenericModel", "6\" Wide", "Trench_Drain_3936", "named a drain"),
                            new("gm-hood", "OST_GenericModel", "Canopy_Range_Hood_2309", "Canopy_Range_Hood_2309", "named a hood"),
                        ];
                        var asked = rows with { NotAStairReadings = named };
                        // the pane the architect gets (check sets: the calm pane, no cards): a stair result's page carries
                        // the button (review round 2)
                        var stairRow = rows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => NotAStairReadings.AskedOn(views, r.Id, named) > 0);
                        var plainRow = rows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => NotAStairReadings.AskedOn(views, r.Id, named) == 0
                                                                                                  && r.Verdict == Verdict.NeedsReview);
                        Check(stairRow is not null && plainRow is not null, "13s2: the apartment has a result waiting on the stairs, and one not");
                        if (stairRow is not null && plainRow is not null)
                        {
                            Step(make(theme, []), "13s2_is_this_a_stair_detail_apartment", 900, dark, p =>
                            {
                                p.Show(title, when, asked, Labels(apartment));
                                p.OpenResult(plainRow.Id);
                                Settle(p.View);
                                Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag)),
                                      "13s2: the plain result's page is open (so its check below means something)");
                                Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, NotAStairReadings.ButtonTag)),
                                      "13s2: no Is this a stair? on a result that doesn't wait on the stairs");
                                p.OpenResult(stairRow.Id);                                 // the picture: the stair result's page
                                Settle(p.View);
                                var ask = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, NotAStairReadings.ButtonTag)).ToList();
                                Check(ask.Count == 1 && System.Windows.Automation.AutomationProperties.GetName(ask[0]) == NotAStairReadings.ButtonWords(2),
                                      $"13s2: Is this a stair? (2 elements) on a stair result's page in the calm pane ({ask.Count} shown)");
                            });
                        }
                    }
                    // the room uses read from their Functions (make_apartment_answer.py four_unit_use_read; CI makes it): the
                    // Gordium: Use card's "Confirm the readings" was only on that card, in a list the calm pane never shows;
                    // like "Is this a stair?" (13s2) it is on each page of a result waiting on that card, and on no other
                    var useReadPath = Path.Combine(answers, "four_unit_use_read_check_answer.json");
                    if (!File.Exists(useReadPath))
                    {
                        const string noUseRead = "no use-read answer, so render 16u is left out (make it from the repository folder: " +
                                                 "python apps/revit_addin/tools/evals/make_apartment_answer.py four_unit_use_read)";
                        if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                            Check(false, noUseRead);
                        else
                            Console.WriteLine(noUseRead);
                    }
                    else
                    {
                        var useRead = Load(useReadPath);
                        var useRows = ResultRows.Build(useRead, "New Construction", [], null);
                        var useViews = useRows.Views!;
                        var useAll = useRows.Groups.SelectMany(g => g.AllRows).ToList();
                        var useRow = useAll.FirstOrDefault(r => UseReadings.AskedOn(useViews, r.Id, useRows.UseReadings) > 0);
                        var otherRow = useAll.FirstOrDefault(r => UseReadings.AskedOn(useViews, r.Id, useRows.UseReadings) == 0
                                                                  && r.Verdict == Verdict.NeedsReview);
                        Check(useRows.UseReadings.Count == 4, $"16u: the four apartments' uses read from their Functions ({useRows.UseReadings.Count})");
                        Check(useRow is not null && otherRow is not null, "16u: a result waiting on the Gordium: Use card, and one not");
                        // an unconfirmed reading never passes: the result asking to confirm it is in review
                        Check(useRow is null || useRow.Verdict == Verdict.NeedsReview, "16u: the result waiting on the readings needs review");
                        if (useRow is not null && otherRow is not null)
                        {
                            Step(make(theme, []), "16u_confirm_the_readings_detail_apartment", 900, dark, p =>
                            {
                                p.Show(title, when, useRows, Labels(useRead));
                                p.OpenResult(otherRow.Id);
                                Settle(p.View);
                                Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag)),
                                      "16u: the other result's page is open (so its check below means something)");
                                Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, UseReadings.ButtonTag)),
                                      "16u: no Confirm the readings on a result that doesn't wait on the room uses");
                                p.OpenResult(useRow.Id);                                   // the picture: the room-use result's page
                                Settle(p.View);
                                var confirm = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, UseReadings.ButtonTag)).ToList();
                                Check(confirm.Count == 1 && System.Windows.Automation.AutomationProperties.GetName(confirm[0]) == UseReadings.ButtonWords(4),
                                      $"16u: Confirm the 4 readings on a room-use result's page in the calm pane ({confirm.Count} shown)");
                            });
                        }
                    }
                    // GOD-223: the "no ramps" tick held back by the add-in (16h) and refused by the checker (16i): the ramp
                    // result's page, whose reason says the statement isn't used and why (make_apartment_answer.py
                    // four_unit_ramp_held four_unit_ramp_refused; CI makes them). The words are the worker's: the step
                    // checks the page is the ramp result's and shows its reason as the worker sent it
                    foreach (var (name, step) in new[] { ("four_unit_ramp_held", "16h_ramp_tick_held_back_detail_apartment"),
                                                         ("four_unit_ramp_refused", "16i_ramp_tick_refused_detail_apartment") })
                    {
                        var rampPath = Path.Combine(answers, $"{name}_check_answer.json");
                        if (!File.Exists(rampPath))
                        {
                            var none = $"no {name} answer, so render {step[..3]} is left out (make it from the repository folder: " +
                                       $"python apps/revit_addin/tools/evals/make_apartment_answer.py {name})";
                            if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                                Check(false, none);
                            else
                                Console.WriteLine(none);
                            continue;
                        }
                        var rampAnswer = Load(rampPath);
                        var rampRows = ResultRows.Build(rampAnswer, "New Construction", [], null);
                        var rampRow = rampRows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => r.Id == "egress.general.bc_1012_2_slope");
                        Check(rampRow is not null && rampRow.Verdict == Verdict.NeedsReview,
                              $"{step[..3]}: the ramp slope result (BCNYS 1012.2) is there, in review");
                        // what the scene is for: the row says why the tick isn't used (held: "isn't used: <why>"; refused: "the tick
                        // can't be read (<why>)"), both after the tick quoted whole; a revert leaves it out
                        Check(rampRow is null || (rampRow.Reason ?? "").Contains("Gordium: This house has no ramps\" is ticked, but", StringComparison.Ordinal),
                              $"{step[..3]}: the ramp slope result says the \"no ramps\" tick isn't used ({rampRow?.Reason})");
                        if (rampRow is null)
                            continue;
                        Step(make(theme, []), step, 900, dark, p =>
                        {
                            p.Show(title, when, rampRows, Labels(rampAnswer));
                            p.OpenResult(rampRow.Id);
                            Settle(p.View);
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag)),
                                  $"{step[..3]}: the ramp result's page is open");
                        });
                    }
                    // GOD-7 (Ben, 2026-12-07): no phase and no pick that turns a topic off; the phase-filtered renders
                    // (13c-13f, the first-check card 13g-13q, 13k-13l, 02h-02i) are gone with them
                    Step(make(theme, []), "13b_what_to_fix_card_open_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), view: ResultsViewKind.WhatToFix);
                        p.Toggle(ResultViewList.CardKey(views.Fix.First(g => g.Kind == FixKind.Answer).Cards[0]));
                    });
                    Step(make(theme, []), "14_by_code_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment));
                        p.UseView(ResultsViewKind.ByCode);
                        // the Building Code's Chapter 10 opened (the apartment's egress rules)
                        var bc = views.Code.Select((d, i) => (d, i)).First(x => x.d.Title.StartsWith("2025 Building Code", StringComparison.Ordinal));
                        var ch10 = bc.d.Children.Select((c, i) => (c, i)).First(x => x.c.Number == "10");
                        if (!p.IsOpen($"/{bc.i}"))
                            p.Toggle($"/{bc.i}");                                  // its book (folded at first in the calm list)
                        p.Toggle($"/{bc.i}/{ch10.i}");
                        // review round 5: the list item the keyboard focuses carries the words a screen reader says and
                        // the tooltip (which code governs, the law's quoted words), not only the drawing inside it
                        Settle(p.View);
                        var items = FindAll<ListBoxItem>(p.View).ToList();
                        var book = items.FirstOrDefault(i => System.Windows.Automation.AutomationProperties.GetName(i).Contains("Governs this building", StringComparison.Ordinal));
                        Check(book is not null && (book.ToolTip as string ?? "").Contains("R101.2", StringComparison.Ordinal),
                              "14 By code: the governing book's list item says which code governs, with the law's words in its tooltip");
                        Check(items.Where(i => i.DataContext is CodeNodeItem).All(i => System.Windows.Automation.AutomationProperties.GetName(i).Length > 0),
                              "14 By code: every node's list item has words for a screen reader");
                    });
                    // UI polish PR 4: the questions asked in the card (changes 22 to 24), the result detail (28 to 32)
                    var (_, setupModel, setupSides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
                    var questions = SetupScreen.Build(setupModel, setupSides, options).Fields;
                    var answerGroup = views.Fix.First(g => g.Kind == FixKind.Answer);
                    Step(make(theme, []), "16_questions_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
                        // the occupancy groups' question is a box of ticks (Europa, 2026-12-02): a list control like a dropdown
                        var combos = FindAll<ComboBox>(p.View).Count(c => c.IsVisible)
                                     + FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Count(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
                        // answered in place (GOD-29, Decision 6): each yes/no question its No | Yes switch with neither side
                        // selected ("Not answered", GOD-54), any other single answer its "Choose… ▾" menu
                        var switches = Switches.All(p.View).ToList();
                        // (the "Choose…" menus are ComboBoxes too since GOD-55: counted above)
                        Check(combos >= 2 && switches.Count >= 2, $"16 questions: asked in the card ({combos} menus and lists, {switches.Count} No | Yes switches)");
                        Check(switches.All(w => Switches.NeitherSelected(w) && Switches.Status(w) == ChooseMenu.NotAnswered && Switches.Undo(w) is null
                                                && Switches.Sides(w).Select(t => t.Content as string).SequenceEqual(["No", "Yes"])),
                              "16 questions: every switch reads No | Yes with neither side selected, \"Not answered\", no undo arrow (never a No nobody gave)");
                        // no Save of the card's own: the pane foot's one Save, shown only once something is chosen
                        ToAnswerFoot(p.View);
                        Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string)?.StartsWith("Save", StringComparison.Ordinal) == true),
                              "16 questions: no Save until an answer is chosen (nothing is written before), none in the card");
                        var cardScoped = answerGroup.Rows.Any(r => views.Scoped.Contains(r.Id));
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, EntryView.ScopeTag)) == cardScoped, $"16 questions: the scope note is in the card only when its own results say it ({cardScoped})");
                    });
                    // GOD-29, GOD-54: a question answered on its card (its Yes side clicked): the side filled, the undo arrow
                    // beside it, the keyboard kept on the side; the pane foot's one Save counts it. The selected side clicked
                    // again, or the undo arrow, drops the choice: neither side selected again, nothing to save
                    Step(make(theme, []), "16t_questions_answered_in_place_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
                        var name = Switches.Name(Switches.All(p.View).First());
                        StackPanel Now(string n) => Switches.All(p.View).First(w => Switches.Name(w) == n);
                        Button? Save() => FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.SaveFootTag));
                        Switches.Click(Switches.Side(Now(name), "Yes"));
                        Settle(p.View);
                        var focused = Keyboard.FocusedElement as FrameworkElement;
                        Check(Switches.Status(Now(name)) == "Yes" && Switches.Selected(Now(name)) == "Yes" && Switches.Undo(Now(name)) is not null
                              && focused is not null && System.Windows.Automation.AutomationProperties.GetName(focused) == $"{name}: Yes",
                              $"16t: clicking Yes fills the Yes side, the undo arrow beside it, the keyboard on Yes ({Switches.Status(Now(name))}, " +
                              $"keyboard on {(focused is null ? "nothing" : System.Windows.Automation.AutomationProperties.GetName(focused))})");
                        Check(Switches.Undo(Now(name)) is { } arrow && System.Windows.Automation.AutomationProperties.GetName(arrow) == YesNoSwitchState.UndoName(name),
                              "16t: the undo arrow is named for its question");
                        Check(Save() is { IsEnabled: true } one && one.Content as string == ProjectQuestions.SaveWords(1),
                              $"16t: the pane foot says {ProjectQuestions.SaveWords(1)} ({Save()?.Content})");
                        // the selected side again: the choice dropped, neither side selected, no Save
                        Switches.Click(Switches.Side(Now(name), "Yes"));
                        Settle(p.View);
                        Check(Switches.NeitherSelected(Now(name)) && Switches.Status(Now(name)) == ChooseMenu.NotAnswered && Switches.Undo(Now(name)) is null
                              && Save() is null or { IsVisible: false },
                              $"16t: clicking the selected Yes again drops it: neither side selected, no undo arrow, nothing to save ({Switches.Status(Now(name))}, {Save()?.Content})");
                        // No, then the undo arrow: back to not answered, nothing written
                        Switches.Click(Switches.Side(Now(name), "No"));
                        Settle(p.View);
                        Check(Switches.Selected(Now(name)) == "No" && Switches.Undo(Now(name)) is not null, "16t: clicking No fills the No side, the undo arrow beside it");
                        Switches.Click(Switches.Undo(Now(name))!);
                        Settle(p.View);
                        focused = Keyboard.FocusedElement as FrameworkElement;
                        Check(Switches.NeitherSelected(Now(name)) && Switches.Undo(Now(name)) is null && Save() is null or { IsVisible: false }
                              && focused is not null && System.Windows.Automation.AutomationProperties.GetName(focused) == $"{name}: No",
                              $"16t: the undo arrow drops the No: neither side selected, nothing to save, the keyboard on the side it was on " +
                              $"({Switches.Status(Now(name))}, keyboard on {(focused is null ? "nothing" : System.Windows.Automation.AutomationProperties.GetName(focused))})");
                        // answered again for the picture: Yes, its arrow beside it
                        Switches.Click(Switches.Side(Now(name), "Yes"));
                        Settle(p.View);
                    });
                    // GOD-21 walkthrough (53_recheck_64s): an answer chosen, then a check begun: Save, Summary and Excel greyed
                    // while it runs, the foot saying "Checking…", never "Stale: run the check again" over the check it asked for
                    Step(make(theme, []), "16w_questions_while_checking_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
                        // the design pass, screen 14: Export ▾ holds Summary and Excel, each with its caption, then Permit
                        // sheets greyed with "later"
                        var exportMenu = FindAll<Button>(p.View).First(b => b.IsVisible && Equals(b.Tag, ResultsView.ExportButtonTag)).ContextMenu;
                        var items = exportMenu?.Items.OfType<MenuItem>().ToList() ?? [];
                        string Said(MenuItem? m) => m?.Header is DependencyObject h ? string.Join(" | ", FindAll<TextBlock>(h).Select(TextOf)) : m?.Header as string ?? "";
                        MenuItem? Item(string tag) => items.FirstOrDefault(m => Equals(m.Tag, tag));
                        Check(Said(Item(ResultsView.ExportSummaryTag)) == $"{PaneWords.SummaryItem} | {PaneWords.SummaryCaption(null)}" && Item(ResultsView.ExportSummaryTag)!.IsEnabled
                              && Said(Item(ResultsView.ExportExcelTag)) == $"{PaneWords.ExcelItem} | {PaneWords.ExcelCaption}"
                              && Said(Item(ResultsView.ExportPermitTag)) == $"{PaneWords.PermitSheetsItem} | {PaneWords.Later}" && !Item(ResultsView.ExportPermitTag)!.IsEnabled
                              && items.IndexOf(Item(ResultsView.ExportPermitTag)!) == 2,
                              $"16w: Export ▾ says Summary and Excel with their captions, then Permit sheets greyed, later ({string.Join(" / ", items.Select(Said))})");
                        // the pane foot's one Save (GOD-29: none in the card)
                        Button? Save() => FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.SaveFootTag));
                        foreach (var f in questions.Where(f => f.Choices.Count > 0 && f.Current is null))
                        {
                            p.Answer(f.Mark, f.Choices[0].Value);
                            Settle(p.View);
                            if (Save() is { IsEnabled: true })
                                break;
                        }
                        Check(Save() is { IsEnabled: true }, "16w: an answer chosen, Save is on before the check");
                        p.Click();
                        Settle(p.View);
                        // clicked, before Revit takes the check: the results and their foot are still drawn, so Export ▾ is
                        // there, greyed (GOD-28 review round 13: after Progress it is gone with the results, which proves nothing)
                        Check(FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, ResultsView.ExportButtonTag)).ToList() is [_, ..] exports
                              && exports.All(b => !b.IsEnabled),
                              "16w: Export ▾ is there and greyed once the check is clicked");
                        p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-20));
                        Settle(p.View);
                        // the redesign's "Check running" (PR #544): the results, and their questions card's Save, give way to the progress
                        // card; whatever is still drawn is greyed. Either way it can't be clicked during the check
                        Check(Save() is not { IsEnabled: true }, "16w: Save can't be clicked while the check runs (gone with the results, or greyed)");
                        // Summary and Excel are in the one Export ▾ menu (GOD-28): gone with the results, or its button greyed
                        Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && b.IsEnabled
                                                                && (b.Content as string == PaneWords.ExportButton || b.Content as string is "Summary" or "Export to Excel")),
                              "16w: Export ▾ (Summary, Excel) can't be clicked while the check runs (gone with the results, or greyed)");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckWords.Waiting)
                              && !FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.StaleTopic),
                              "16w: the foot says Checking…, never Stale: run the check again");
                    });
                    // GOD-45: the foot's Save N answers and check, clicked: greyed from the click until the check begins, a
                    // second click writes nothing, and usable again once it ends with no check (a write refused)
                    Step(make(theme, []), "16x_answers_save_waits_for_the_check_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
                        Button? Save() => FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.SaveFootTag));
                        void Click(Button? b) => b?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
                        foreach (var f in questions.Where(f => f.Choices.Count > 0 && f.Current is null))
                        {
                            p.Answer(f.Mark, f.Choices[0].Value);
                            Settle(p.View);
                            if (Save() is { IsEnabled: true })
                                break;
                        }
                        Check(Save() is { IsEnabled: true }, "16x: an answer chosen, Save is on");
                        Click(Save());
                        Settle(p.View);
                        Check(p.SavedAnswers == 1 && Save() is not { IsEnabled: true }, $"16x: from the click until the check begins, Save is greyed ({p.SavedAnswers} saved)");
                        var greyed = FindAll<Button>(p.View).FirstOrDefault(b => Equals(b.Tag, ResultsView.SaveFootTag));
                        Click(greyed);                          // a click that still lands is refused
                        Settle(p.View);
                        Check(p.SavedAnswers == 1, "16x: a second click while the check waits writes nothing");
                        p.EndProgress();                        // the write ended with no check (ResultsPane.CheckAskEnded)
                        Settle(p.View);
                        Check(Save() is { IsEnabled: true }, "16x: the save ended without a check: Save usable again");
                        Click(Save());
                        Settle(p.View);
                        Check(p.SavedAnswers == 2, "16x: and a click on it then saves");
                    });
                    var exits = rows.Groups.SelectMany(g => g.AllRows).First(r => r.Name.Contains("Two exits", StringComparison.Ordinal) && r.Name.Contains("APARTMENT SOUTH L1", StringComparison.Ordinal));
                    // GOD-184: a result one of Gordium's readings decides (the four-unit apartment's three-exits rows: a
                    // space over 500 needs three) shows the reading on its page, under the law's words; not on its row
                    var decided = rows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => r.Readings.Count > 0 && r.Rule is { } id && id.StartsWith("general.", StringComparison.Ordinal));
                    Check(decided is not null, "17r: a Building Code result the apartment's check rests on a reading for carries it");
                    if (decided is not null)
                        Step(make(theme, []), "17r_detail_reading_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(decided.Id);
                            Settle(p.View);
                            var lines = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, DetailView.ReadingTag)).Select(TextOf).ToList();
                            Check(lines.Count == decided.Readings.Count && lines.SequenceEqual(decided.Readings),
                                  $"17r: each of the result's {decided.Readings.Count} readings on its page, the worker's words ({lines.Count} drawn)");
                            Check(!decided.Line().Contains("Gordium's reading", StringComparison.Ordinal), "17r: the reading is not on the row's line");
                        });
                    foreach (var why in new[] { false, true })
                        Step(make(theme, []), why ? "17b_detail_why_open_apartment" : "17_detail_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(exits.Id);
                            Settle(p.View);
                            var callout = FindAll<Border>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag));
                            Check(callout is not null, "17 detail: one callout with the headline");
                            var asked = ResultViews.CardsOf(views, exits.Id).Count(c => c.Kind == FixKind.Answer);
                            // GOD-29 (design pass section 12): the page asks its questions itself, each with its control,
                            // under "To decide this, Gordium needs"; no button sending the architect away to answer
                            var box = FindAll<StackPanel>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag));
                            var heads = ResultViews.QuestionsOf(views, exits.Id, questions, new SetupDraft()).Select(q => q.Card.Headline).ToList();
                            var onPage = box is null ? [] : FindAll<TextBlock>(box).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(box is not null && onPage.Contains(DetailPages.NeedsWords) && heads.Count == asked && heads.All(onPage.Contains),
                                  $"17 detail: its {asked} questions asked on the page ({heads.Count(onPage.Contains)} of {heads.Count} drawn)");
                            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as TextBlock)?.Text is { } t && t.StartsWith("Answer ", StringComparison.Ordinal)),
                                  "17 detail: no \"Answer N questions\" button");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "MEASURED AGAINST THE LIMIT"), "17 detail: nothing measured, so no Measured block");
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "WHAT THE CODE SAYS"), "17 detail: What the code says");
                            // GOD-12 item 3: no What to do box; the several asks listed inside the callout, every one
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Equals("What to do", StringComparison.OrdinalIgnoreCase)), "17 detail: no What to do box");
                            var exitAsks = ResultViews.CardsOf(views, exits.Id).Count(c => c.Kind is not (FixKind.Fails or FixKind.NotChecked or FixKind.Done));
                            var inBox = callout is null ? 0 : FindAll<DockPanel>(callout).Count(d => d.IsVisible && Equals(d.Tag, DetailView.AskTag));
                            Check(exitAsks > 1 && inBox >= exitAsks, $"17 detail: each of its {exitAsks} asks listed in the callout ({inBox} lines)");
                            Check(!FindAll<CheckBox>(p.View).Any(b => b.IsVisible), "17 detail: no tick on a result that waits on questions (no Mark as looked at)");
                            if (why)
                            {
                                var link = FindAll<Button>(p.View).First(b => b.IsVisible && (b.Content as TextBlock)?.Text == "Why?");
                                link.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                Settle(p.View);
                                Check(FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, DetailView.WhyTag)), "17b detail: Why? opens the checker's own words");
                            }
                        });
                    // GOD-12 item 2a: a result to check by hand has the saved "Reviewed" in its headline box
                    var byHand = rows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => HandChecks.DoneOf(r.Id, views, HandChecks.None) is not null);
                    Check(byHand is not null, "17c: the apartment has a result to check by hand that offers the tick");
                    if (byHand is not null)
                        Step(make(theme, []), "17c_detail_by_hand_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(byHand.Id);
                            Settle(p.View);
                            var callout = FindAll<Border>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag));
                            var tick = callout is null ? null : FindAll<CheckBox>(callout).SingleOrDefault(b => Equals(b.Tag, DetailView.DoneTag));
                            Check(tick is { IsVisible: true, IsEnabled: true, IsChecked: false }, "17c: the Reviewed tick in the headline box, not ticked");
                            Check(tick?.Content is TextBlock { Text: HandChecks.TickWords }, "17c: it says Reviewed");
                            Check((tick?.ToolTip as string)?.Contains("Reviewed never makes a rule pass", StringComparison.Ordinal) == true, "17c: its hover says Reviewed never makes a rule pass");
                            Check(FindAll<CheckBox>(p.View).Count(b => b.IsVisible) == 1, "17c: one tick on the page (no Mark as looked at)");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Equals("What to do", StringComparison.OrdinalIgnoreCase) || TextOf(t).Contains("looked at", StringComparison.OrdinalIgnoreCase))),
                                  "17c: no What to do box, no looked at");
                        });
                    // review round 1 of GOD-12 PR 4: the page's tick ticked, its save refused (Revit busy: never ran; or
                    // refused, Project Information keeping it not done), the tick on the page goes back to what is saved
                    if (byHand is not null)
                        foreach (var (kept, how) in new[] { ((bool?)null, "never ran"), (false, "refused") })
                        {
                            Action<bool?>? refuse = null;
                            Step(new Pane(theme, [], (_, _, answer) => refuse = answer), $"17d_detail_tick_refused_{(kept is null ? "busy" : "kept")}_apartment", 900, dark, p =>
                            {
                                p.Show(title, when, rows, Labels(apartment), questions);
                                p.OpenResult(byHand.Id);
                                Settle(p.View);
                                CheckBox? Tick() => FindAll<CheckBox>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.DoneTag));
                                var tick = Tick();
                                Check(tick is { IsChecked: false, IsEnabled: true }, $"17d ({how}): the page offers the tick, not ticked");
                                if (tick is null)
                                    return;
                                tick.IsChecked = true;
                                tick.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, tick));
                                Settle(p.View);
                                Check(Tick()?.IsChecked == true && refuse is not null, $"17d ({how}): ticked, its save asked");
                                refuse?.Invoke(kept);
                                Settle(p.View);
                                Check(Tick() is { IsChecked: false }, $"17d ({how}): the save {how}, the page's tick back to not done (as saved)");
                            });
                        }
                    // review round 1 of GOD-12 PR 6: ticked on its open page, the result goes into its section's "Checked by
                    // you"; the page keeps it, so unticking there is saved and the page still steps and goes back
                    if (byHand is not null)
                    {
                        var asked = new List<string>();
                        var saves = new List<(string Key, bool Done)>();
                        Step(new Pane(theme, asked, (key, done, _) => saves.Add((key, done))), "17e_detail_tick_untick_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(byHand.Id);
                            Settle(p.View);
                            CheckBox? Tick() => FindAll<CheckBox>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.DoneTag));
                            void Click(bool on)
                            {
                                if (Tick() is not { } box)
                                    return;
                                box.IsChecked = on;
                                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                Settle(p.View);
                            }
                            Click(true);
                            Check(Tick() is { IsChecked: true } && saves is [(_, true)], $"17e: ticked on the page, saved ({saves.Count} saves)");
                            Click(false);
                            Check(Tick() is { IsChecked: false } && saves.Count == 2 && !saves[1].Done && saves[1].Key == saves[0].Key,
                                  $"17e: unticked on the same page, that saved too ({string.Join(", ", saves.Select(s => s.Done))})");
                            // GOD-182: a screen reader's Toggle ticks and saves as the click does, then unticks and saves
                            for (var i = 0; i < 2; i++)
                            {
                                if (Tick() is { } t)
                                    Toggles.Toggle(t);
                                Settle(p.View);
                            }
                            Check(saves.Count == 4 && saves[2] == (saves[0].Key, true) && saves[3] == (saves[0].Key, false) && Tick() is { IsChecked: false },
                                  $"17e: a screen reader's Toggle ticks and unticks it, each saved as a click's ({string.Join(", ", saves.Select(s => s.Done))})");
                            asked.Clear();
                            p.StepDetail(1);
                            p.StepDetail(-1);
                            Settle(p.View);
                            Check(asked.Any(a => a.StartsWith("select ", StringComparison.Ordinal)), $"17e: the page still steps to another result ({string.Join(", ", asked)})");
                            p.BackToList();
                            Settle(p.View);
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            Check(!list.Items.OfType<CheckedByYouItem>().Any(), "17e: back on the list, nothing in Reviewed by you (unticked)");
                            p.OpenResult(byHand.Id);
                            Settle(p.View);
                        });
                        // review round 2 of GOD-12 PR 6: a ticked result opened from elsewhere (the selection strip) under the
                        // Check by hand filter opens its folded "Reviewed by you" there: the filter is kept, never reset to All
                        Step(new Pane(theme, [], (_, _, _) => { }), "17f_detail_ticked_opened_under_by_hand_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(byHand.Id);
                            Settle(p.View);
                            if (FindAll<CheckBox>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.DoneTag)) is { } box)
                            {
                                box.IsChecked = true;
                                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                Settle(p.View);
                            }
                            p.BackToList();
                            Settle(p.View);
                            p.Toggle(PaneTree.FilterKey(PaneFilter.ByHand));
                            Settle(p.View);
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.ByHand)), "17f: the Check by hand filter chosen");
                            CheckedByYouEntry? Holding() => FindAll<ListBox>(p.View).First(l => l.IsVisible).Items.OfType<CheckedByYouItem>()
                                .Select(y => y.Entry).FirstOrDefault(y => y.Holds.Contains(byHand.Id));
                            if (Holding() is { Open: true } opened)                  // opened from its page: folded again
                            {
                                p.Toggle(opened.Key);
                                Settle(p.View);
                            }
                            Check(Holding() is { Open: false }, "17f: the ticked result is in a folded Reviewed by you under the filter");
                            p.OpenResult(byHand.Id);
                            Settle(p.View);
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.ByHand)), "17f: opening it kept the Check by hand filter (never reset to All)");
                            Check(FindAll<CheckBox>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.DoneTag)) is { IsChecked: true },
                                  "17f: its page is open, ticked");
                            p.BackToList();
                            Settle(p.View);
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.ByHand)), "17f: back on the list, still under Check by hand");
                        });
                    }
                    // GOD-29: a question answered on its result's page (its No side clicked): the pane foot's one Save counts
                    // it, and back on the list the same question shows the same answer (one draft)
                    Step(make(theme, []), "18_detail_answered_in_place_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        p.OpenResult(exits.Id);
                        Settle(p.View);
                        var box = FindAll<StackPanel>(p.View).Single(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag));
                        var onPage = Switches.All(box).FirstOrDefault();
                        Check(onPage is not null, "18: the page holds a No | Yes switch for its question");
                        if (onPage is null)
                            return;
                        var name = Switches.Name(onPage);
                        Check(Switches.NeitherSelected(onPage) && Switches.Status(onPage) == ChooseMenu.NotAnswered, "18: neither side selected to start");
                        Switches.Click(Switches.Side(onPage, "No"));
                        Settle(p.View);
                        box = FindAll<StackPanel>(p.View).Single(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag));
                        Check(Switches.All(box).Any(w => Switches.Name(w) == name && Switches.Selected(w) == "No" && Switches.Status(w) == "No" && Switches.Undo(w) is not null),
                              "18: clicking No answers No on the page, the undo arrow beside it");
                        var save = FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.SaveFootTag));
                        Check(save is { IsEnabled: true } && save.Content as string == ProjectQuestions.SaveWords(1), $"18: the pane foot says {ProjectQuestions.SaveWords(1)} ({save?.Content})");
                        p.BackToList();
                        Settle(p.View);
                        var copies = Switches.All(p.View).Where(w => Switches.Name(w) == name).ToList();
                        Check(copies.All(w => Switches.Selected(w) == "No"),
                              $"18: back on the list, the same question says No ({copies.Count} shown)");
                        p.OpenResult(exits.Id);
                        Settle(p.View);
                    });
                    // the scope note where it shows (the answer changed one way): once under the Building Code in By code, and
                    // in the questions card for the card's own result
                    var scopedRows = ResultRows.Build(apartmentScoped, "New Construction", [], null);
                    Step(make(theme, []), "14s_by_code_scope_note_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, scopedRows, Labels(apartmentScoped), questions);
                        p.UseView(ResultsViewKind.ByCode);
                        Settle(p.View);
                        var notes = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, EntryView.ScopeTag)).ToList();
                        Check(notes.Count == 1, $"14s: the scope note once, under the Building Code whose results say it ({notes.Count})");
                    });
                    // GOD-12 item 4: the four-unit building stated as a house of Group A-1 (make_apartment_answer.py
                    // four_unit_use_conflict; CI makes it): the use and the group disagree, so the checker still asks over a use
                    // already set; the question says to correct one, and the checker's reason shows under it
                    var conflictPath = Path.Combine(answers, "four_unit_use_conflict_check_answer.json");
                    if (!File.Exists(conflictPath))
                    {
                        const string noConflict = "no use-conflict answer, so render 16c is left out (make it from the repository folder: " +
                                                  "python apps/revit_addin/tools/evals/make_apartment_answer.py four_unit_use_conflict)";
                        if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                            Check(false, noConflict);
                        else
                            Console.WriteLine(noConflict);
                    }
                    else
                    {
                        var conflict = Load(conflictPath);
                        var conflictRows = ResultRows.Build(conflict, "New Construction", [], null);
                        var conflictFields = questions.Select(f => f.Mark == Marks.Use ? f with { Current = "one_family_detached", Problem = null }
                                                                  : f.Mark == Marks.OccupancyGroups ? f with { Current = "A-1", Problem = null } : f).ToList();
                        Step(make(theme, []), "16c_question_still_asked_use_conflict", 1100, dark, p =>
                        {
                            p.Show(title, when, conflictRows, Labels(conflict), conflictFields);
                            // as the architect reaches it (GOD-12 item 7): the result's page, which asks it itself (GOD-29)
                            var asking = ResultViews.CardsOf(conflictRows.Views!, conflictRows.Groups.SelectMany(g => g.AllRows)
                                .First(r => ResultViews.CardsOf(conflictRows.Views!, r.Id).Any(c => c.Field == "facts.use")).Id)
                                .First(c => c.Field == "facts.use").Rows[0].Id;
                            p.OpenResult(asking);
                            Settle(p.View);
                            var page = FindAll<StackPanel>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag));
                            var said = page is null ? [] : FindAll<TextBlock>(page).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("Correct the use or the occupancy group: they disagree")
                                  && FindAll<ComboBox>(page!).Any(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag)),
                                  $"16c: the result's page asks to correct the use or the group, its menu beside it ({string.Join(" | ", said.Take(4))})");
                            // GOD-55 (orchestrator review of #666): Escape in the menu's open list closes the list, never the page
                            if (page is not null && FindAll<ComboBox>(page).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag)) is { } menu)
                            {
                                menu.IsDropDownOpen = true;
                                Settle(p.View);
                                var item = FindAll<ComboBoxItem>(menu).FirstOrDefault() ?? (DependencyObject)menu;
                                ((UIElement)item).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual((Visual)item) ?? PresentationSource.FromVisual(menu)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                Settle(p.View);
                                Check(FindAll<StackPanel>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag)),
                                      "16c: Escape in the question's open menu leaves the result's page shown");
                                // live eval of #666, check 1 and check 8: the open list fits the pane; Tab leaves it closed, the
                                // answer as it was
                                menu.IsDropDownOpen = true;
                                Settle(p.View);
                                // toward the side with room, no taller than that side's room inside the pane (live check 1)
                                var paneRoot = (FrameworkElement)PresentationSource.FromVisual(menu)!.RootVisual;
                                var menuTop = menu.TransformToAncestor(paneRoot).Transform(new Point(0, 0)).Y;
                                var roomBelow = paneRoot.ActualHeight - (menuTop + menu.ActualHeight);
                                var placed = menu.Template.FindName("PART_Popup", menu) as System.Windows.Controls.Primitives.Popup;
                                var opensUp = placed?.Placement == System.Windows.Controls.Primitives.PlacementMode.Top;
                                var side = opensUp ? menuTop : roomBelow;
                                Check(placed is not null && (menu.MaxDropDownHeight <= side - 8 || menu.MaxDropDownHeight <= SetupFacts.DropDownLeast)
                                      && opensUp == SetupFacts.DropDownIn(menu.Items.Count, roomBelow, menuTop).Up,
                                      $"16c: the open list opens {(opensUp ? "up" : "down")}, held to that side's room ({menu.MaxDropDownHeight:0} of {side:0} px)");
                                var tabWas = menu.SelectedIndex;
                                menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                Settle(p.View);
                                var landed = Keyboard.FocusedElement as DependencyObject;
                                Check(!menu.IsDropDownOpen && menu.SelectedIndex == tabWas
                                      && FindAll<StackPanel>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag))
                                      && landed is not null && !ReferenceEquals(landed, menu) && landed is not ComboBoxItem,
                                      $"16c: Tab in the open list closes it, the answer as it was, the keyboard on to the next field ({landed?.GetType().Name ?? "none"})");
                                // Space on the closed menu opens its list, the page still shown (the button it replaced did)
                                menu.IsDropDownOpen = false;
                                Settle(p.View);
                                menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                Settle(p.View);
                                Check(menu.IsDropDownOpen && FindAll<StackPanel>(p.View).Any(b => b.IsVisible && Equals(b.Tag, DetailView.AnswersTag)),
                                      "16c: Space on the question's menu opens its list, the result's page kept");
                                menu.IsDropDownOpen = false;
                                Settle(p.View);
                                // a key on the closed menu never answers (orchestrator review round 2 of #666): Down and End
                                // open the list, the answer and the Save count as they were
                                string? SaveSaid() => FindAll<Button>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.SaveFootTag))?.Content as string;
                                var before = (menu.SelectedIndex, SaveSaid());
                                foreach (var key in new[] { Key.Down, Key.End })
                                {
                                    menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                    menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
                                    Settle(p.View);
                                    var now = FindAll<ComboBox>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag));
                                    Check(now is not null && ReferenceEquals(now, menu) && menu.IsDropDownOpen && (menu.SelectedIndex, SaveSaid()) == before,
                                          $"16c: {key} on the closed menu opens its list and answers nothing (selected {menu.SelectedIndex}, was {before.SelectedIndex}; Save “{SaveSaid()}”)");
                                    menu.IsDropDownOpen = false;
                                    Settle(p.View);
                                }
                                // a selection moved while the menu is closed (as the wheel or a UI Automation Select move it) is put
                                // back and answers nothing (focused review round 6)
                                menu.SelectedIndex = menu.SelectedIndex + 1 < menu.Items.Count ? menu.SelectedIndex + 1 : 0;
                                Settle(p.View);
                                var menuNow = FindAll<ComboBox>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag));
                                Check(ReferenceEquals(menuNow, menu) && (menu.SelectedIndex, SaveSaid()) == before,
                                      $"16c: a selection moved on the closed menu is put back, nothing answered (selected {menu.SelectedIndex}, was {before.SelectedIndex}; Save “{SaveSaid()}”)");
                                // and a real pick still answers (focused review round 7): Enter in the open list (WPF closes the
                                // list, then selects), and a click (it selects while the list is open)
                                int Other(ComboBox c) => c.Items.IndexOf(c.Items.OfType<ComboBoxItem>().First(i => i.Tag is string t && t != AnswerSwitch.ClearTag
                                                                                                      && !ReferenceEquals(i, c.SelectedItem) && i.IsEnabled));
                                menu.IsDropDownOpen = true;
                                Settle(p.View);
                                menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                menu.IsDropDownOpen = false;                                      // as WPF's Enter: closed, then selected
                                menu.SelectedIndex = Other(menu);
                                Settle(p.View);
                                var afterEnter = FindAll<ComboBox>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag));
                                Check(afterEnter is not null && !ReferenceEquals(afterEnter, menu) && SaveSaid() != before.Item2,
                                      $"16c: Enter on a line of the open list answers it (Save “{before.Item2}” → “{SaveSaid()}”)");
                                if (afterEnter is not null)
                                {
                                    var saidNow = SaveSaid();
                                    afterEnter.IsDropDownOpen = true;
                                    Settle(p.View);
                                    afterEnter.SelectedIndex = Other(afterEnter);                 // as a click: selected while open
                                    Settle(p.View);
                                    var afterClick = FindAll<ComboBox>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag));
                                    Check(afterClick is not null && !ReferenceEquals(afterClick, afterEnter),
                                          $"16c: a click on a line of the open list answers it (the menu drawn again; Save “{saidNow}” → “{SaveSaid()}”)");
                                    // Enter on the line already shown changes nothing and keeps the menu; once the dispatcher
                                    // settles, the guard is back: a move while closed is put back (focused review round 8)
                                    if (afterClick is not null)
                                    {
                                        var saidClick = SaveSaid();
                                        afterClick.IsDropDownOpen = true;
                                        Settle(p.View);
                                        afterClick.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(afterClick)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                        afterClick.IsDropDownOpen = false;
                                        Settle(p.View);
                                        var kept = afterClick.SelectedIndex;
                                        afterClick.SelectedIndex = Other(afterClick);
                                        Settle(p.View);
                                        var afterMove = FindAll<ComboBox>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, AnswerSwitch.MenuTag));
                                        Check(ReferenceEquals(afterMove, afterClick) && afterClick.SelectedIndex == kept && SaveSaid() == saidClick,
                                              $"16c: after an Enter that changed nothing, a move on the closed menu is still put back (selected {afterClick.SelectedIndex}, was {kept})");
                                    }
                                }
                            }
                            var still = page is null ? [] : FindAll<TextBlock>(page).Where(t => t.IsVisible && Equals(t.Tag, EntryView.StillAskedTag)).Select(TextOf).ToList();
                            Check(still.Count > 0 && still.All(w => w.StartsWith(ProjectQuestions.StillAskedLead, StringComparison.Ordinal) && w.Contains("occupancy groups stated (A-1)", StringComparison.Ordinal)),
                                  $"16c: under the question, why it is asked again, in the checker's words ({still.Count}: {still.FirstOrDefault()})");
                        });
                    }
                    Step(make(theme, []), "16s_questions_scope_note_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, scopedRows, Labels(apartmentScoped), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
                        ToAnswerFoot(p.View);
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, EntryView.ScopeTag)), "16s: the scope note in the card, for its own result");
                    });
                    // UI polish PR 4b: What changed with what the architect changed (change 40; two checks of one
                    // project, the second after the sprinkler system and corner lot were answered), the proportion bar
                    // (18), the selection strip (41), the printable summary in By code order (38)
                    // the house (106 Ithaca Rd) before and after its lot facts were answered: its two real answers, and its
                    // Setup facts before and after (no ADU, no stream nearby, a garage for 2 cars)
                    var (_, houseModel, houseSides) = Fixture(Path.Combine(fix, "setup_ithaca106.json"));
                    var houseAnswered = new RevitModel
                    {
                        Document = houseModel.Document, Marked = houseModel.Marked, DisplayUnits = houseModel.DisplayUnits, ProjectAddress = houseModel.ProjectAddress,
                        ProjectMarks = new Dictionary<Guid, MarkValue>(houseModel.ProjectMarks)
                        {
                            [Marks.AccessoryDwellingUnit.Guid] = new(true, 0),
                            [Marks.StreamNearLot.Guid] = new(true, 0),
                            [Marks.GarageCars.Guid] = new(true, 2),
                        },
                    };
                    Step(make(theme, []), "19_what_changed_house", 900, dark, p =>
                    {
                        p.Show("106 Ithaca Rd", when, ResultRows.Build(house, "New Construction", [], null), Labels(house),
                               SetupScreen.Build(houseModel, houseSides, options).Fields, key: "render:what-changed");
                        p.Show("106 Ithaca Rd", when.AddMinutes(9), ResultRows.Build(houseAfter, "New Construction", [], null), Labels(houseAfter),
                               SetupScreen.Build(houseAnswered, houseSides, options).Fields, key: "render:what-changed");
                        Settle(p.View);
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ChangeTag)), "19: What changed sits at the top");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("You changed: ", StringComparison.Ordinal)), "19: it says what you changed");
                        Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("hover for all", StringComparison.Ordinal)), "19: no \"hover for all\"");
                        Check(FindAll<Grid>(p.View).Any(g => g.IsVisible && Equals(g.Tag, ResultsView.BarTag)), "19: the proportion bar under the summary line");
                        NoComplies(FindAll<Grid>(p.View).First(g => Equals(g.Tag, ResultsView.BarTag)), "19: the bar has no green while results need review");
                    });
                    Step(make(theme, []), "20_selection_strip_apartment", 740, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        var map = SelectionMap.Of(rows, when);
                        var wall = map.Elements.OrderByDescending(u => map.For([u]).Count).First();
                        p.Strip(map.Answer([wall], _ => "Wall “LS New 6\"”"));
                        Settle(p.View);
                        var strip = FindAll<Border>(p.View).Single(b => b.IsVisible && Equals(b.Tag, SelectionStrip.Tag));
                        var links = FindAll<Button>(strip).Count(b => b.IsVisible && (b.Content as TextBlock)?.Text is { } t && !t.StartsWith("Show all", StringComparison.Ordinal));
                        Check(links == SelectionMap.Shown, $"20: the strip lists the top {SelectionMap.Shown} ({links})");
                        Check(FindAll<Button>(strip).Any(b => b.IsVisible && b.Content as string == "Clear"), "20: Clear puts it away");
                    });
                    if (!dark)
                        File.WriteAllText(Path.Combine(_out, "21_summary_by_code_apartment.html"),
                                          ComplianceSummary.Html(rows, title, when, when.AddMinutes(3)), new UTF8Encoding(false));
                    // UI polish PR 5: the check's progress as three steps (change 12), a message per failure with no raw
                    // text anywhere (13, 14), the time-out with Try again with more time (15), the read failure in the
                    // pane (16), the slim stale banner (39)
                    Step(make(theme, []), "22_checking_steps_apartment", 740, dark, p =>
                    {
                        p.Setup(title, SetupScreen.Build(setupModel, setupSides, options, new SetupDraft()), new SetupDraft());
                        p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-47));
                        p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-45));
                        p.Step("Measuring the building…");
                        Settle(p.View);
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)), "22: the progress card");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckSteps.Check), "22: the checking step");
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).EndsWith(CheckSteps.Long, StringComparison.Ordinal)), "22: after 40 s, large models take longer");
                        // begun from Project details: the Results tab, the progress there; the form a tab away (GOD-21 idea 3)
                        Check(p.Tab == PaneTab.Results && !FindAll<SetupView>(p.View).Any(v => v.IsVisible), "22: the check's progress on the Results tab, the form a click away");
                    });
                    // the redesign's "Check running": over results, the results go (never shown greyed as "being
                    // replaced"), the progress on the Results tab with a bar that fills by step; an edit during the check
                    // never brings them back; a cancel does, marked out of date behind its banner
                    Step(make(theme, []), "22b_checking_over_results_apartment", 740, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                        p.Click();
                        p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-3), "apt");
                        Settle(p.View);
                        double Bar() => FindAll<ProgressBar>(p.View).Single(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressBarTag)).Value;
                        var reading = Bar();
                        p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-1), "apt");
                        p.Stale();                                       // an edit while it runs
                        Settle(p.View);
                        Check(p.Tab == PaneTab.Results && FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)),
                              "22b: the progress on the Results tab");
                        Check(!FindAll<ListBox>(p.View).Any(l => l.IsVisible), "22b: the old results gone while it runs, an edit too");
                        Check(!FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.StaleStripTag)), "22b: no out-of-date banner over the progress");
                        Check(!FindAll<ProgressBar>(p.View).Any(b => b.IsVisible && b.IsIndeterminate), "22b: the bar fills, never a spinner");
                        Check(reading > 0 && Bar() > reading && Bar() < 1, $"22b: the bar fills by step ({reading:0.00} then {Bar():0.00})");
                        NoComplies(p.View, "22b checking over results");
                        p.Cancelled(PanelHad.Results);
                        Settle(p.View);
                        Check(FindAll<ListBox>(p.View).Any(l => l.IsVisible), "22b: cancelled, the earlier results back");
                        OutOfDate(p.View, "22b cancelled");
                    });
                    // review round 1 of PR 3: a check begun from a result's detail lands back on it; one that fails
                    // over out-of-date results keeps the header's button; a cancel over "Not checked yet" brings it back
                    Step(make(theme, []), "22c_check_from_detail_then_fail_apartment", 740, dark, p =>
                    {
                        bool Detail() => FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "WHAT THE CODE SAYS");
                        var exitsRow = rows.Groups.SelectMany(g => g.AllRows).First(r => r.Name.Contains("Two exits", StringComparison.Ordinal));
                        p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                        p.OpenResult(exitsRow.Id);
                        Settle(p.View);
                        Check(Detail(), "22c: the result's detail open");
                        p.Click();
                        p.Progress(CheckStage.Reading, DateTime.Now, "apt");
                        Settle(p.View);
                        Check(!Detail(), "22c: the detail gone while the check runs");
                        p.Show(title, when.AddMinutes(1), rows, Labels(apartment), questions, key: "apt");
                        Settle(p.View);
                        Check(Detail(), "22c: the answer lands back on the result's detail");
                        p.Stale();
                        p.Click();
                        p.Progress(CheckStage.Reading, DateTime.Now, "apt");
                        p.FailedAfterCheck(CheckFailures.Of(new WorkerExitedException("e", 1, ""), "d"));
                        Settle(p.View);
                        Check(FindAll<Button>(p.View).Any(b => b.IsVisible && ButtonWords(b) == CheckWords.CheckAgain && !Equals(b.Tag, ResultsView.StaleAgainTag)),
                              "22c: a check failed over out-of-date results: the header's Check again still there");
                        Check(!FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.StaleStripTag)), "22c: no out-of-date banner over the error");
                        p.NotChecked(title, "apt");
                        p.Progress(CheckStage.Reading, DateTime.Now, "apt");
                        p.Cancelled(PanelHad.Missing);
                        Settle(p.View);
                        Check(FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, ResultsView.NotCheckedTag)),
                              "22c: cancelled over Not checked yet: its card back, never an empty list");
                    });
                    // review round 3 of PR 3: a detail lands back only on the project it was open on (row ids are rule ids)
                    Step(make(theme, []), "22d_detail_never_opens_on_another_project_apartment", 740, dark, p =>
                    {
                        bool Detail() => FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "WHAT THE CODE SAYS");
                        var exitsRow = rows.Groups.SelectMany(g => g.AllRows).First(r => r.Name.Contains("Two exits", StringComparison.Ordinal));
                        p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                        p.OpenResult(exitsRow.Id);
                        Settle(p.View);
                        Check(Detail(), "22d: the result's detail open on apt");
                        p.Click();
                        p.Progress(CheckStage.Reading, DateTime.Now, "other");
                        p.Show("Other project", when.AddMinutes(1), rows, Labels(apartment), questions, key: "other");
                        Settle(p.View);
                        Check(!Detail(), "22d: another project checked: its list, never the same rule's detail opened");
                    });
                    // review round 4 of PR 3: landing back keeps the architect's filter; a row it hides lands on the filtered
                    // list with no fold opened for it (never the filter reset to All to show it, as the selection strip does)
                    Step(make(theme, []), "22e_detail_hidden_by_filter_keeps_it_apartment", 740, dark, p =>
                    {
                        bool Detail() => FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "WHAT THE CODE SAYS");
                        // the apartment's real answer has no fail (the Fail filter would fall back to All): one stair result made
                        // to fail, far from the passing zoning use row, so the filter stays and hides that row
                        var failRows = ResultRows.Build(LoadFailing(Path.Combine(answers, "four_unit_apartment_check_answer.json"),
                                                                cs => cs == "stairs_ramps_and_doors"), "New Construction", [], null);
                        var all = failRows.Groups.SelectMany(g => g.AllRows).ToList();
                        var hasFail = all.Any(r => r.Verdict == Verdict.DoesNotComply);
                        Check(hasFail, "22e: the apartment has a fail (the Fail filter stays after a check only then)");
                        if (!hasFail) return;
                        // a passing row with a fold a fresh check leaves closed: opened for it and left open, they'd leak
                        var first = ResultViewList.OpenAtFirst(failRows.Views!).ToHashSet(StringComparer.Ordinal);
                        IEnumerable<string> Closed(string id) => CalmPane.PathTo(failRows.Views!, id, questions).Where(k => !first.Contains(k));
                        var passing = all.First(r => r.Verdict == Verdict.Complies && Closed(r.Id).Any());
                        p.Show(title, when, failRows, Labels(apartment), questions, key: "apt");
                        p.OpenResult(passing.Id);
                        Settle(p.View);
                        Check(Detail(), "22e: a passing result's detail open");
                        p.Toggle(PaneTree.FilterKey(PaneFilter.Fail));
                        Settle(p.View);
                        p.Click();
                        p.Progress(CheckStage.Reading, DateTime.Now, "apt");
                        p.Show(title, when.AddMinutes(1), failRows, Labels(apartment), questions, key: "apt");
                        Settle(p.View);
                        Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.Fail)), "22e: the Fail filter kept after the check");
                        Check(!Detail(), "22e: the passing result the Fail filter hides: the filtered list, never the filter reset to show it");
                        Check(!Closed(passing.Id).Any(p.IsOpen), "22e: no fold opened for the hidden row is left open (round 4: they leaked)");
                    });
                    var failures = new (string Name, CheckFailure Failure)[]
                    {
                        ("23_error_timeout", CheckFailures.Of(new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(60), Silent = true, Command = "check_site" },
                            "WorkerTimeoutException: The Gordium checker said nothing for 60 s while answering check_site (logged to C:\\x\\results.jsonl)") with { Project = "Four-unit apartment" }),
                        ("24_error_read", CheckFailures.ReadFailed("Nothing was checked: InvalidOperationException: boom (logged to C:\\x\\results.jsonl)") with { Project = "Four-unit apartment" }),
                        ("25_error_closed", CheckFailures.Closed()),
                        // GOD-227: the project closed after its check finished: never "before the check finished", nor "Nothing was checked"
                        ("25b_error_closed_after_check", CheckFailures.OnClose(checking: false, results: true)),
                        ("25c_error_closed_no_results", CheckFailures.OnClose(checking: false, results: false)),
                        ("26_error_unreadable", CheckFailures.Of(new WorkerProtocolException("p"), "WorkerProtocolException: result.view.groups is null") with { Project = "Four-unit apartment" }),
                        // PR #653: zoning's rules unused until a restart, or while they are re-validated (the worker's words)
                        ("26b_error_zoning_restart", CheckFailures.Of(new WorkerRefusedException("check_site",
                            "Gordium's files changed after it started: close and reopen Revit (or Rhino) to check with them. The zoning rules "
                            + "(regulations\\jurisdictions\\new_york\\ithaca_city\\5_zoning_rules\\R-1b.yaml) weren't used "
                            + "(packages/model_measurement/model_measurement/plugin_measuring.py)", null), "WorkerRefusedException") with { Project = "Four-unit apartment" }),
                        ("26c_error_zoning_revalidating", CheckFailures.Of(new WorkerRefusedException("check_site",
                            "Rules being re-validated: the zoning rules (regulations\\jurisdictions\\new_york\\ithaca_city\\5_zoning_rules\\R-1b.yaml) "
                            + "are validated before they are used, and Gordium is validating them again now. Run the check again in a few minutes: "
                            + "no certificate at regulations/jurisdictions/new_york/ithaca_city/7_published_rulebooks/R-1b.published.json", null),
                            "WorkerRefusedException") with { Project = "Four-unit apartment" }),
                    };
                    foreach (var (name, failure) in failures)
                        Step(make(theme, []), name, 430, dark, p =>
                        {
                            p.Failed(failure);
                            Settle(p.View);
                            var card = FindAll<StackPanel>(p.View).Single(s => s.IsVisible && Equals(s.Tag, ResultsView.ErrorTag));
                            Check(FindAll<FrameworkElement>(card).Prepend(card).All(e => e.ToolTip is null), $"{name}: no tooltip on the error card (change 14)");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Contains("Exception", StringComparison.Ordinal) || TextOf(t).Contains("results.jsonl", StringComparison.Ordinal))),
                                  $"{name}: no raw text on screen");
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == failure.Title), $"{name}: its own title");
                            // the design pass, screen 15: the header keeps the failed check's project name (a closed one: none)
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.HeaderTitle(failure.Project)),
                                  $"{name}: the header says {PaneWords.HeaderTitle(failure.Project)}");
                            if (name == "25c_error_closed_no_results")
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Contains("before the check finished", StringComparison.Ordinal)
                                                                                           || TextOf(t).Contains("results were for", StringComparison.Ordinal)))
                                      && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFailures.ClosedNothing),
                                      "25c: closed with no results: never \"before the check finished\" or \"these results\"");
                            if (name == "25b_error_closed_after_check")
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Contains("before the check finished", StringComparison.Ordinal)
                                                                                           || TextOf(t).StartsWith("Nothing was checked", StringComparison.Ordinal)))
                                      && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFailures.ClosedResults),
                                      "25b: closed after its check: never \"before the check finished\" or \"Nothing was checked\"");
                            if (name == "23_error_timeout")
                                Check(failure.Title == "The check took too long" && failure.Action == FailureAction.TryAgainWithMoreTime, "23: the check's own time-out, with more time");
                            // the redesign's "Errors and empty states": the grey stopped icon, never the "?" of needs
                            // review; the safety line first after the title, in bold; at most one primary button
                            var glyphs = FindAll<Viewbox>(card.Parent as FrameworkElement ?? card).Where(v => v.IsVisible).Select(v => v.ToolTip as string).ToList();
                            Check(glyphs.Contains(StatusLook.Word(PanelStatus.Stopped)) && !glyphs.Contains(StatusLook.Word(PanelStatus.Review)),
                                  $"{name}: the stopped icon, never needs review's ({string.Join(", ", glyphs)})");
                            var lines = card.Children.OfType<TextBlock>().Where(t => t.IsVisible).ToList();
                            Check(lines.Count >= 3 && TextOf(lines[0]) == failure.Title && Equals(lines[1].Tag, ResultsView.SafetyTag)
                                  // a card with its own safety line (GOD-227: a project closed after its check) says it, never "Nothing was checked"
                                  && (failure.SafetyLine is { } own ? TextOf(lines[1]) == own
                                      : TextOf(lines[1]).StartsWith("Nothing was checked, so nothing here passes or fails.", StringComparison.Ordinal))
                                  && lines[1].FontWeight == FontWeights.SemiBold && TextOf(lines[2]) == failure.Words,
                                  $"{name}: title, the safety line in bold, then the cause");
                            var primaries = FindAll<Button>(card).Count(b => b.IsVisible && b.Style == p.View.TryFindResource("button.primary"));
                            Check(primaries == (failure.ActionWords is null ? 0 : 1), $"{name}: one primary button ({primaries})");
                        });
                    Step(make(theme, []), "27_stale_slim_apartment", 740, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        p.Stale();
                        Settle(p.View);
                        // the calm pane: the verdict's line says the counts are the last check's
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Contains("needed review", StringComparison.Ordinal)
                                                                               || TextOf(t).Contains(" · Before the model changed: ", StringComparison.Ordinal))),
                              "27: counts in the past tense");
                        NoComplies(p.View, "27 stale slim");
                        OutOfDate(p.View, "27 stale slim");
                        // its hover never says Details has the same counts (Details says the past split: round 4, F7)
                        var staleLine = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, ResultsView.VerdictLineTag));
                        var staleTip = staleLine?.ToolTip as string;
                        Check(staleLine is not null && (staleTip is null || (TextOf(staleLine).Contains("Before the model changed: ", StringComparison.Ordinal)
                                                                             ? staleTip == CalmPane.VerdictMean : staleTip != CalmPane.VerdictMean))
                              && staleTip?.Contains("Details", StringComparison.Ordinal) != true,
                              $"27: the stale verdict line's hover says the counts only where it has them, never Details ({staleTip ?? "none"})");
                    });
                    // the live eval of #592 (2026-12-25): out of date with zoning not checked, Details' count line named it
                    // "1 wasn't checked yet" beside the verdict line's "Zoning: not checked": now both say it by name
                    {
                        var zoningOff = ResultRows.Build(LoadZoningOff(Path.Combine(answers, "four_unit_apartment_check_answer.json")),
                                                        "New Construction", [], null);
                        Step(make(theme, []), "27z_stale_zoning_not_checked_apartment", 740, dark, p =>
                        {
                            p.Show(title, when, zoningOff, Labels(apartment), questions);
                            p.Stale();
                            Settle(p.View);
                            p.Toggle(CalmPane.DetailsKey);                   // Details opened: its count line
                            Settle(p.View);
                            ScrollToItem(p.View, i => i is DetailsTopItem);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            var past = said.Where(t => t.Contains("needed review", StringComparison.Ordinal)).ToList();
                            static bool BeforeSettled(string t) => t.IndexOf(ZoningSwitch.NotChecked, StringComparison.Ordinal) is var b and >= 0
                                && (t.IndexOf("complied", StringComparison.Ordinal) is var c && (c < 0 || b < c))
                                && (t.IndexOf("didn't apply", StringComparison.Ordinal) is var d && (d < 0 || b < d));
                            Check(past.Count > 0 && past.All(t => BeforeSettled(t) && !t.Contains("wasn't checked yet", StringComparison.Ordinal)),
                                  $"27z: out of date, the past counts name zoning not checked, never \"1 wasn't checked yet\" ({string.Join(" | ", past)})");
                            // and the book's own line under the count line says why, never a count of "1 rule" (as
                            // ResultViews.CodeTree says a whole book not checked)
                            var bookLines = said.Where(t => t.Contains("Gordium doesn't check zoning for now", StringComparison.Ordinal)).ToList();
                            Check(bookLines.Count > 0 && !said.Any(t => t.StartsWith("City of Ithaca", StringComparison.Ordinal)
                                                                          && System.Text.RegularExpressions.Regex.IsMatch(t, @"\b1 rule\b|not checked yet ·")),
                                  $"27z: the zoning book's line says why it wasn't checked, never \"1 rule\" ({string.Join(" | ", said.Where(t => t.StartsWith("City of Ithaca", StringComparison.Ordinal)))})");
                        });
                    }
                    // GOD-12 item 5: scrolled to the list's end, the strip pinned under the header still says the model changed
                    Step(make(theme, []), "27b_stale_scrolled_apartment", 430, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        p.Stale();
                        Settle(p.View);
                        foreach (var sv in FindAll<ScrollViewer>(p.View).Where(v => v.IsVisible))
                            sv.ScrollToEnd();
                        Settle(p.View);
                        Check(FindAll<ScrollViewer>(p.View).Any(v => v.IsVisible && v.VerticalOffset > 0), "27b: the list scrolled");
                        OutOfDate(p.View, "27b stale scrolled");
                        var strip = FindAll<Border>(p.View).Single(b => Equals(b.Tag, ResultsView.StaleStripTag));
                        var top = strip.TransformToAncestor(p.View).Transform(new Point(0, 0)).Y;
                        Check(top >= 0 && top < 120, $"27b: the strip stays at the top of the pane ({top:0} px down)");
                    });
                    // GOD-21 idea 3: the tabs. Switching never starts a check; results kept behind Project details are
                    // greyed by a change made meanwhile, and read as stale on the Results tab
                    {
                        var asked = new List<string>();
                        var tabRooms = God6Data.RoomsModel();
                        var tabDraft = new SetupDraft();
                        var tabScreen = SetupScreen.Build(tabRooms, [], null, tabDraft);
                        Step(make(theme, asked), "27c_tabs_results_stale_apartment", 740, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results, "27c: results shown, the Results tab selected");
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.TabsTag)), "27c: the tabs are at the top");
                            p.Setup(title, tabScreen, tabDraft, [], "apt");
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Details, "27c: Project details shown, its tab selected");
                            p.Stale();                                       // the model changed while the form was shown
                            p.ClickTab(PaneTab.Results);
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results, "27c: the Results tab shows the last results again");
                            OutOfDate(p.View, "27c stale on the Results tab");
                            p.ClickTab(PaneTab.Results);                     // the tab already shown: nothing
                            p.ClickTab(PaneTab.Details);
                            Check(asked.Contains("details tab"), "27c: Project details asks for the form where it was left");
                            Check(!asked.Contains("check again") && !asked.Contains("results tab none"),
                                  $"27c: switching tabs never starts a check ({string.Join(", ", asked)})");
                        }, width: 680);
                        // a Look up on Project details doubts the district the results were checked on: the Results tab
                        // shows them greyed, saying why, never as current (merge of #541 into the GOD-21 walkthrough fixes)
                        Step(make(theme, []), "27c2_tabs_results_zone_doubted_apartment", 740, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                            p.Setup(title, tabScreen, tabDraft, [], "apt");
                            p.ZoneDoubted();
                            p.ClickTab(PaneTab.Results);
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results, "27c2: the Results tab shows the last results again");
                            // the redesign's PR 3: one button, the out-of-date banner's Check again (the header's hidden)
                            var again = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, ResultsView.StaleAgainTag)).ToList();
                            Check(again.Count == 1, $"27c2: greyed, the banner's one Check again ({again.Count})");
                            var strip = FindAll<Border>(p.View).SingleOrDefault(b => Equals(b.Tag, ResultsView.StaleStripTag));
                            Check(strip is { IsVisible: true } && FindAll<TextBlock>(strip).Any(t => TextOf(t).StartsWith("District in doubt after ", StringComparison.Ordinal)),
                                  "27c2: the strip says the district is in doubt, never that the model changed");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("odel changed", StringComparison.Ordinal)),
                                  "27c2: nothing says the model changed");
                        }, width: 680);
                        var asked2 = new List<string>();
                        Step(make(theme, asked2), "27d_tabs_not_checked_house", 430, dark, p =>
                        {
                            p.Setup(title, tabScreen, tabDraft, [], "house");
                            Settle(p.View);
                            p.ClickTab(PaneTab.Results);                     // nothing held: decided on Revit's thread
                            Check(asked2.SequenceEqual(["results tab none"]), $"27d: no results held, asked to decide, nothing checked ({string.Join(", ", asked2)})");
                            p.NotChecked(title, "house");
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results && FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, ResultsView.NotCheckedTag)),
                                  "27d: set up, never checked: Not checked yet with Check, on the Results tab");
                            Check(!asked2.Contains("check again"), "27d: Not checked yet starts nothing by itself");
                            // a check begun from Project details: the Results tab at once, its progress there; cancelled with
                            // nothing to go back to, the form comes back
                            p.Setup(title, tabScreen, tabDraft, [], "house");
                            Settle(p.View);
                            p.Progress(CheckStage.Reading, DateTime.Now, "house");
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results && FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)),
                                  "27d: Check from Project details selects Results, its progress there");
                            p.Cancelled(PanelHad.Missing);
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Details, "27d: cancelled, the form back as it was");
                            // a street edge being picked: a tab click leaves its card (with Cancel) as it is (review round 1)
                            p.Picking(true);
                            var before = asked2.Count;
                            p.ClickTab(PaneTab.Results);
                            Check(asked2.Count == before, $"27d: a tab click during a pick does nothing ({string.Join(", ", asked2)})");
                            p.Picking(false);
                            // Not checked yet's Check: its progress in the card's place, the button gone (review round 1)
                            p.NotChecked(title, "house");
                            p.Progress(CheckStage.Reading, DateTime.Now, "house");
                            Settle(p.View);
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag))
                                  && !FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, ResultsView.NotCheckedTag)),
                                  "27d: Not checked yet's Check shows the progress in its place");
                        }, width: 680);
                        // a check begun from Project details with results held, cancelled: the form back, the results kept
                        // and read as the cancelled check's earlier ones (review round 1: they were wiped)
                        Step(make(theme, []), "27e_tabs_cancel_with_results_apartment", 740, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions, key: "apt");
                            p.Setup(title, tabScreen, tabDraft, [], "apt");
                            p.Progress(CheckStage.Reading, DateTime.Now, "apt");
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results, "27e: Check from Project details selects Results, the last results there");
                            p.Cancelled(PanelHad.Missing);
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Details, "27e: cancelled, the form back");
                            p.ClickTab(PaneTab.Results);
                            Settle(p.View);
                            Check(p.Tab == PaneTab.Results, "27e: the earlier results still on the Results tab");
                            var strip = FindAll<Border>(p.View).SingleOrDefault(b => Equals(b.Tag, ResultsView.StaleStripTag));
                            Check(strip is { IsVisible: true } && FindAll<TextBlock>(strip).Any(t => TextOf(t).StartsWith("Results from ", StringComparison.Ordinal)
                                                                                               && TextOf(t).Contains("cancelled", StringComparison.Ordinal)),
                                  "27e: the strip says they are from before the check cancelled");
                        }, width: 680);
                    }
                    Step(make(theme, []), "15_by_code_stale_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment));
                        p.UseView(ResultsViewKind.ByCode);
                        p.Stale();
                        NoComplies(p.View, "15 By code stale");
                        OutOfDate(p.View, "15 By code stale");
                    });
                }
                // the twelve-unit test building (test_data/test_sites/new_york/ithaca_city/twelve_unit_apartment), its
                // Revit request checked by today's checker: What to fix, By code with the Building Code's Chapter 10 open,
                // and the detail of its first result that doesn't comply (a planted mistake), light and dark
                if (twelve is not null)
                {
                    const string title = "Twelve-unit apartment";
                    var when = new DateTime(2026, 11, 29, 10, 0, 0);
                    var rows = ResultRows.Build(twelve, "New Construction", [], null);
                    var views = rows.Views!;
                    Check(views.Fix.Count > 0 && views.Code.Count > 0, "twelve-unit: both views have entries");
                    Step(make(theme, []), "30_what_to_fix_twelve_unit", 900, dark, p => p.Show(title, when, rows, Labels(twelve), view: ResultsViewKind.WhatToFix));
                    Step(make(theme, []), "31_by_code_twelve_unit", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(twelve));
                        p.UseView(ResultsViewKind.ByCode);
                        var bc = views.Code.Select((d, i) => (d, i)).FirstOrDefault(x => x.d.Title.StartsWith("2025 Building Code", StringComparison.Ordinal));
                        var ch10 = bc.d?.Children.Select((c, i) => (c, i)).FirstOrDefault(x => x.c.Number == "10");
                        Check(ch10 is { c: not null }, "twelve-unit By code: the Building Code's Chapter 10 is there to open");
                        if (ch10 is { c: not null } open)
                        {
                            if (!p.IsOpen($"/{bc.i}"))
                                p.Toggle($"/{bc.i}");
                            p.Toggle($"/{bc.i}/{open.i}");
                        }
                    });
                    var fails = rows.Groups.SelectMany(g => g.AllRows).FirstOrDefault(r => r.Verdict == Verdict.DoesNotComply);
                    if (fails is not null)
                        Step(make(theme, []), "32_detail_fails_twelve_unit", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(twelve));
                            p.OpenResult(fails.Id);
                        });
                    else
                        Console.WriteLine("twelve-unit: no result fails, so no detail of one is drawn");
                }
                // GOD-241: the grade line under Details, the checker's own words (view.header.grade) for each ground the
                // twelve-unit's answers give: finished spot grades placed, plain spot grades (not stated as finished),
                // and none placed (make_apartment_answer.py twelve_unit_finished_spots, twelve_unit_plain_spots)
                foreach (var (gtag, file, says) in new[] {
                             ("finished_spots", "twelve_unit_apartment_finished_spots_check_answer.json", "finished spot grades you placed (your statement of the finished ground)"),
                             ("plain_spots", "twelve_unit_apartment_plain_spots_check_answer.json", "spot grades (not stated as finished)"),
                             ("none", "twelve_unit_apartment_check_answer.json", "Grade: not set") })
                {
                    var gpath = Path.Combine(answers, file);
                    if (!File.Exists(gpath))
                    {
                        var why = $"40g {gtag}: no answer {file} (make it: python apps/revit_addin/tools/evals/make_apartment_answer.py)";
                        if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                            Check(false, why);
                        else
                            Console.WriteLine(why);
                        continue;
                    }
                    var ganswer = Load(gpath);
                    var grows = ResultRows.Build(ganswer, "New Construction", [], null);
                    var sent = ganswer.Raw.GetProperty("view").GetProperty("header").GetProperty("grade").GetString();
                    Step(make(theme, []), $"40g_details_grade_{gtag}_twelve_unit", 900, dark, p =>
                    {
                        p.Show("Twelve-unit apartment", new DateTime(2026, 12, 25, 9, 30, 0), grows, Labels(ganswer));
                        p.Toggle(CalmPane.DetailsKey);
                        ScrollToItem(p.View, i => i is DetailsTopItem);
                        var line = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, ResultsView.GradeTag)).Select(TextOf).ToList();
                        Check(line.Count == 1 && line[0] == sent && sent!.Contains(says, StringComparison.Ordinal),
                              $"40g {gtag}: Details says the checker's grade line word for word (sent: {sent}; shown: {string.Join(" | ", line)})");
                        Check(!line.Any(l => l.Contains("(finished)", StringComparison.Ordinal)) || gtag == "finished_spots",
                              $"40g {gtag}: never \"(finished)\" for ground the measuring doesn't take as finished");
                    });
                }
                // the first view (Topics since Ben's decision 4 of 2026-12-06), then the results by chapter (GOD-5 and GOD-6,
                // the first view from 2026-12-01; retired from the switch where topics exist), the four-unit and twelve-unit
                // buildings: a chapter open, a clause open, the code menu's pick of one set, stale, and the foot (the
                // chapters not checked, the logo)
                foreach (var (tag, title, answer) in new[] { ("apartment", "Four-unit apartment", (CheckResult?)apartment), ("twelve_unit", "Twelve-unit apartment", twelve) })
                {
                    if (answer is null)
                        continue;
                    var when = new DateTime(2026, 12, 1, 9, 30, 0);
                    var rows = ResultRows.Build(answer, "New Construction", [], null);
                    var views = rows.Views!;
                    var labels = Labels(answer);
                    var books = views.Chapters;
                    var inClauses = books.SelectMany(b => b.Chapters).SelectMany(c => c.Clauses).SelectMany(c => c.Rows).Select(r => r.Id).ToList();
                    Check(books.Count > 0 && inClauses.Count == inClauses.Distinct().Count() && inClauses.Count == rows.Groups.SelectMany(g => g.AllRows).Count(),
                          $"{tag} chapters: every result in exactly one clause ({inClauses.Count})");
                    var firstOpen = ResultViewList.OpenAtFirst(views).ToHashSet();
                    // the chapter with the most clauses that fail, then in review; its first clause that fails, else
                    // the first in review the code's words are quoted for, else its first
                    var chapter = books.SelectMany(b => b.Chapters).OrderByDescending(c => c.Fails).ThenByDescending(c => c.Review).First();
                    var clause = chapter.Clauses.FirstOrDefault(c => c.State == ClauseState.Fails)
                                 ?? chapter.Clauses.FirstOrDefault(c => c.State == ClauseState.Review && c.Quotes.Count > 0) ?? chapter.Clauses[0];
                    void OpenChapter(Pane pane)
                    {
                        if (!firstOpen.Contains(chapter.Key))
                            pane.Toggle(chapter.Key);
                    }
                    // the one default view (Ben's decision 4 of 2026-12-06; review round 1 of PR 5: this step still looked
                    // for the chapters first): Topics where the answer sends check sets, its fails from every topic pinned
                    // first under their head, found by its tag
                    Step(make(theme, []), $"40_first_view_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        Settle(p.View);
                        var first = views.Sets is not null ? ResultsViewKind.Topics : ResultsViewKind.WhatToFix;
                        Check(p.View_ == first, $"40 {tag}: {ResultViewList.Words(first)} is the first view ({ResultViewList.Words(p.View_)})");
                        var failing = rows.Groups.SelectMany(g => g.AllRows).Any(r => r.Verdict == Verdict.DoesNotComply);
                        if (views.Sets is not null)
                        {
                            CalmChecks(p, rows, $"40 {tag}", failing);
                            // it opens on Fail exactly when something fails (the coordinator, 2026-12-14), the verdict as ever
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.Fail)) == failing, $"40 {tag}: opens on the Fail filter exactly when something fails ({failing})");
                            if (failing)
                            {
                                // the compact lines (2026-12-14): the words above the first fail (188 before), said apart:
                                // the header, verdict and filter buttons above the tree, and the tree's lines
                                var said = WordsBeforeFirstFail(p);
                                // (the Fail filter's list is the numbered letter since GOD-28: its first item is the "tree")
                                var aboveTree = WordsAbove(p, i => i is CodeNodeItem or FailItemItem);
                                Console.WriteLine($"40 {tag}: {said} words before the first fail ({aboveTree} above the tree, {said - aboveTree} in its lines)");
                                // pinned at the compact lines' 94 (50 above the tree, 44 in its 3 lines: 17 names' words, 27
                                // count marks and numbers); the sub-lines back give 191 (141 in the tree)
                                Check(said is >= 0 and < 100 && aboveTree >= 0 && said - aboveTree < 50,
                                      $"40 {tag}: under 100 words before the first fail, under 50 in the tree's lines ({said}: {said - aboveTree} in the tree)");
                            }
                            // every book, chapter and section line is ONE line: its name, nothing under it, never wrapped
                            var (treeLines, tall) = NotOneLine(p);
                            Check((treeLines > 0 || failing) && tall.Count == 0,
                                  $"40 {tag}: each of the {treeLines} tree lines is one line ({(tall.Count == 0 ? "all" : "not: " + string.Join("; ", tall.Take(3)))})");
                        }
                    });
                    // the one tree (2026-12-14): the Needs input filter (GOD-20; was Questions. GOD-12 item 7: the "Needs
                    // you" view no control opened is retired; "Answer N questions" opens this one), a filter button pressed
                    // by a click where it is drawn, the tree at the pane's narrowest (240 px), then Details
                    if (views.Sets is not null)
                    {
                        Step(make(theme, []), $"40b_questions_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.Toggle(PaneTree.FilterKey(PaneFilter.NeedsInput));
                            Settle(p.View);
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.NeedsInput)), $"40b {tag}: the Needs input filter chosen");
                            Check(!p.IsOpen(PaneTree.FilterKey(PaneFilter.NeedsYou)) && PaneTree.FilterFromKey(PaneTree.FilterKey(PaneFilter.NeedsYou)) is null,
                                  $"40b {tag}: no key names a Needs you view");
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            // GOD-12 item 7: by book and chapter, as Pass and the other filters, never one flat list of asks
                            Check(!list.Items.OfType<FixCardItem>().Any() && !list.Items.OfType<QuestionItem>().Any(q => !q.Entry.OnRow)
                                  && list.Items.OfType<CodeNodeItem>().Any(n => n.Entry.Counts is { NeedsYou: > 0 }),
                                  $"40b {tag}: the Needs input filter is the tree, its books' lines counting what needs you, no flat list");
                            // opened, a question is asked on its row as in the other filters
                            for (var i = 0; i < 40 && !Results(list).Any(r => r.Status == RowStatus.NeedsYou); i++)
                            {
                                var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open && n.Entry.Counts is { NeedsYou: > 0 });
                                if (shut is null)
                                    break;
                                p.Toggle(shut.Entry.Key);
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            }
                            Check(Results(list).Any(r => r.Status == RowStatus.NeedsYou) && Results(list).All(r => r.Status is RowStatus.NeedsYou or RowStatus.Fail),
                                  $"40b {tag}: opened, its rows wait on you (or fail)");
                            // no filter hides a fail
                            var fails = rows.Groups.SelectMany(g => g.AllRows).Where(r => r.Verdict == Verdict.DoesNotComply).Select(r => r.Id).Distinct().Count();
                            Check(Results(list).Where(r => r.Verdict == Verdict.DoesNotComply).Select(r => r.Id).Distinct().Count() == fails,
                                  $"40b {tag}: every fail still listed under Needs input ({fails})");
                        });
                        // a filter button pressed by a mouse click where it is drawn: the element WPF hits there takes the
                        // press, as in Revit (the coordinator, 2026-12-08: a link once did nothing live)
                        Step(make(theme, []), $"40d_filter_clicked_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            Settle(p.View);
                            var chip = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                .FirstOrDefault(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "needsinput"));
                            Check(chip is not null, $"40d {tag}: the Needs input button is drawn");
                            if (chip is null)
                                return;
                            chip.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, chip));
                            Settle(p.View);
                            Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.NeedsInput)), $"40d {tag}: the click chooses Needs input");
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            var shown = Results(list).ToList();
                            Check(shown.All(r => Listed(views, PaneFilter.NeedsInput, r.Id, r.Status)),
                                  $"40d {tag}: only the places of rules needing input, and fails, shown ({shown.Count})");
                            // pressed again, it lets go: everything shown
                            var again = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).First(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "needsinput"));
                            again.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, again));
                            Settle(p.View);
                            Check(PaneTree.FilterOf(new HashSet<string>(PaneTree.Filters.Select(PaneTree.FilterKey).Where(p.IsOpen))) == PaneFilter.All,
                                  $"40d {tag}: pressed again, it lets go");
                        });
                        // GOD-12 item 6: under All with every book open, a line Gordium doesn't check yet ("Chapters 1–2") shows the
                        // tree's grey mark (–), its words on hover and in its screen-reader name, never beside it; a line with
                        // nothing to check keeps its words, so the two never look alike
                        Step(make(theme, []), $"40h_not_checked_marks_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                            Settle(p.View);
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            foreach (var book in list.Items.OfType<CodeNodeItem>().Where(n => n.Entry.Depth == 0 && n.Entry.CanOpen && !n.Entry.Open).Select(n => n.Entry.Key).ToList())
                                p.Toggle(book);
                            Settle(p.View);
                            var greyed = list.Items.OfType<CodeNodeItem>().Where(n => n.Entry.Node is { Greyed: true, State: CodeState.NotCheckedYet }).ToList();
                            Check(greyed.Count > 0, $"40h {tag}: some lines not checked by Gordium yet are listed ({greyed.Count})");
                            var asides = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, EntryView.TreeAsideTag)).ToList();
                            Check(!asides.Any(t => TextOf(t).Contains("Not checked by Gordium yet", StringComparison.Ordinal)),
                                  $"40h {tag}: no \"Not checked by Gordium yet\" beside a line");
                            Check(asides.Any(t => TextOf(t) == PaneTree.NotCheckedMark && Equals(t.ToolTip, "Not checked by Gordium yet")),
                                  $"40h {tag}: the grey mark, its words on hover");
                            Check(asides.Where(t => TextOf(t) != PaneTree.NotCheckedMark).All(t => TextOf(t) == "Nothing to check here"),
                                  $"40h {tag}: any other words beside a line are \"Nothing to check here\" ({string.Join(" | ", asides.Select(TextOf).Distinct())})");
                            Check(greyed.All(n => ResultViewList.Spoken(n.Entry)!.Contains("Not checked by Gordium yet", StringComparison.Ordinal)),
                                  $"40h {tag}: a screen reader still says \"Not checked by Gordium yet\"");
                        });
                        // GOD-12 item 2b: a rule of one place ticked "Reviewed" by a click on its box leaves its section
                        // for the section's "Reviewed by you (1)", folded at the section's end: a tick and the words (no "done by you"),
                        // in the by-hand blue, never green; opened, the row is there, still Check by hand; the counts the same
                        if (views.Work.ByHandPlaces.Any(x => x.Value.Count == 1))
                            Step(make(theme, []), $"40k_checked_by_you_{tag}", 900, dark, p =>
                            {
                                p.Show(title, when, rows, labels);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                                Settle(p.View);
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                bool Single(RowItem r) => r.Mark?.Done is not null && views.Work.ByHandPlaces.TryGetValue(r.Row.Row.RuleKey, out var at) && at.Count == 1;
                                for (var i = 0; i < 40 && !list.Items.OfType<RowItem>().Any(Single); i++)
                                {
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open && n.Entry.Counts is { ByHand: > 0 });
                                    if (shut is null)
                                        break;
                                    p.Toggle(shut.Entry.Key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                var one = list.Items.OfType<RowItem>().FirstOrDefault(Single);
                                Check(one is not null, $"40k {tag}: a row of one place offers the tick");
                                if (one is null)
                                    return;
                                // the filter bar's counts (every status; the by-hand rules done said apart, so left out here)
                                StatusCounts? Bar() => FindAll<ListBox>(p.View).First(l => l.IsVisible).Items.OfType<FilterBarItem>().FirstOrDefault()?.Entry.Counts is { } bc ? bc with { Done = 0 } : null;
                                var chipsBefore = Bar();
                                list.ScrollIntoView(one);
                                Settle(p.View);
                                var box = list.ItemContainerGenerator.ContainerFromItem(one) is DependencyObject oc
                                    ? FindAll<CheckBox>(oc).FirstOrDefault(b => Equals(b.Tag, EntryView.DoneTickTag)) : null;
                                if (box is null)
                                {
                                    Check(false, $"40k {tag}: the row's tick drawn");
                                    return;
                                }
                                box.IsChecked = true;                                   // as a click toggles it
                                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                Check(!list.Items.OfType<RowItem>().Any(r => r.Row.Row.Id == one.Row.Row.Id), $"40k {tag}: the ticked row left its section's list");
                                var group = list.Items.OfType<CheckedByYouItem>().SingleOrDefault(g => g.Entry.Holds.Contains(one.Row.Row.Id));
                                Check(group is { Entry: { Open: false, Lines: 1, Noun: "result" } }, $"40k {tag}: one \"Reviewed by you (1)\", folded, holds it");
                                if (group is null)
                                    return;
                                // at its section's end: the lines after it are never deeper in the tree than it sits
                                var at = list.Items.IndexOf(group);
                                var next = list.Items.Cast<object>().Skip(at + 1).FirstOrDefault(x => x is RowItem or RuleLineItem or CodeNodeItem or CheckedByYouItem);
                                var nextDepth = next switch { RowItem r => r.Mark?.Depth, RuleLineItem l => l.Entry.Mark?.Depth, CodeNodeItem n => n.Entry.Depth, _ => null };
                                Check(nextDepth is null || nextDepth < group.Entry.Depth, $"40k {tag}: at its section's end ({nextDepth} after depth {group.Entry.Depth})");
                                Check(chipsBefore is not null && Bar() == chipsBefore, $"40k {tag}: the filter counts never move ({chipsBefore} → {Bar()})");
                                list.ScrollIntoView(group);
                                Settle(p.View);
                                if (list.ItemContainerGenerator.ContainerFromItem(group) is FrameworkElement gc)
                                {
                                    var texts = FindAll<TextBlock>(gc).Where(t => t.IsVisible).ToList();
                                    Check(texts.Any(t => TextOf(t) == CheckedByYou.Mark) && texts.Any(t => TextOf(t) == "Reviewed by you (1)") && !texts.Any(t => TextOf(t).Contains("done by you", StringComparison.Ordinal)),
                                          $"40k {tag}: a tick and \"Reviewed by you (1)\", never \"done by you\" again ({string.Join(" | ", texts.Select(TextOf))})");
                                    var blue = ((SolidColorBrush)gc.FindResource(PanelTokens.TreeByHandInk)).Color;
                                    var edgeBlue = ((SolidColorBrush)gc.FindResource(PanelTokens.TreeByHand)).Color;
                                    Check(texts.All(t => t.Foreground is SolidColorBrush b && b.Color == blue), $"40k {tag}: its words in the by-hand blue");
                                    Check(FindAll<System.Windows.Shapes.Rectangle>(gc).Any(r => r.IsVisible && r.Fill is SolidColorBrush f && f.Color == edgeBlue), $"40k {tag}: its edge the by-hand blue");
                                    NoComplies(gc, $"40k {tag}: Reviewed by you");
                                    Check(System.Windows.Automation.AutomationProperties.GetName(gc).StartsWith("Reviewed by you, 1 result (still open, never a pass", StringComparison.Ordinal),
                                          $"40k {tag}: a screen reader hears it ({System.Windows.Automation.AutomationProperties.GetName(gc)})");
                                }
                                else
                                    Check(false, $"40k {tag}: the group drawn");
                                // opened: the row is there, still Check by hand, ticked
                                p.Toggle(group.Entry.Key);
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                var back = list.Items.OfType<RowItem>().SingleOrDefault(r => r.Row.Row.Id == one.Row.Row.Id);
                                Check(back is { Mark: { Status: RowStatus.ByHand, Done: true } } && list.Items.IndexOf(back) > list.Items.IndexOf(list.Items.OfType<CheckedByYouItem>().First(g => g.Entry.Key == group.Entry.Key)),
                                      $"40k {tag}: opened, the row listed under it, still Check by hand, ticked");
                                // GOD-30: the ticked row says "✎ Reviewed by you · still open", in grey (never a status
                                // colour, never a ✓), and its rule stays counted under Architect review
                                if (back is not null)
                                {
                                    list.ScrollIntoView(back);
                                    Settle(p.View);
                                    if (list.ItemContainerGenerator.ContainerFromItem(back) is FrameworkElement bc)
                                    {
                                        var muted = ((SolidColorBrush)bc.FindResource(PanelTokens.TextMuted)).Color;
                                        var word = FindAll<TextBlock>(bc).FirstOrDefault(t => t.IsVisible && TextOf(t) == PaneTree.ReviewedText);
                                        Check(word is { Foreground: SolidColorBrush wb } && wb.Color == muted,
                                              $"40k {tag}: the ticked row says \"{PaneTree.ReviewedText}\" in grey");
                                        Check(!FindAll<TextBlock>(bc).Any(t => t.IsVisible && TextOf(t).Contains('✓')), $"40k {tag}: no ✓ on the ticked row");
                                        NoComplies(bc, $"40k {tag}: the ticked row");
                                    }
                                }
                                list.ScrollIntoView(list.Items.OfType<CheckedByYouItem>().First(g => g.Entry.Key == group.Entry.Key));
                            });
                        // GOD-20: Architect review (was "Your call") holds every rule to check by hand, which "For you to
                        // check against the code's words" listed at the foot before: chosen and opened down to the first,
                        // its rows each their own status, every fail kept; no line at the foot says the code's words
                        if (views.Work.ByHand.Count > 0)
                            Step(make(theme, []), $"40l_architect_review_{tag}", 900, dark, p =>
                            {
                                p.Show(title, when, rows, labels);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.Review));
                                Settle(p.View);
                                Check(p.IsOpen(PaneTree.FilterKey(PaneFilter.Review)), $"40l {tag}: the Architect review filter chosen");
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                for (var i = 0; i < 40 && !Results(list).Any(r => r.Status == RowStatus.ByHand); i++)
                                {
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open && n.Entry.Counts is { ByHand: > 0 });
                                    if (shut is null)
                                        break;
                                    p.Toggle(shut.Entry.Key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                var shown = Results(list).ToList();
                                Check(shown.Any(r => r.Status == RowStatus.ByHand && views.Work.ByHandPlaces.Values.Any(ps => ps.Any(x => x.Id == r.Id))),
                                      $"40l {tag}: a rule to check by hand listed under Architect review");
                                Check(shown.All(r => Listed(views, PaneFilter.Review, r.Id, r.Status)),
                                      $"40l {tag}: only the places of rules for architect review, and fails, shown ({shown.Count})");
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("check against the code's words", StringComparison.Ordinal)),
                                      $"40l {tag}: no section at the foot");
                                var rowWords = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && TextOf(t).EndsWith(PaneTree.ReviewWord, StringComparison.Ordinal)).ToList();
                                Check(rowWords.Count > 0, $"40l {tag}: its rows say \"{PaneTree.ReviewWord}\"");
                                // GOD-30: the list opens on one sentence saying what it is and that Reviewed never passes
                                Check(list.Items.OfType<ReviewIntroItem>().Count() == 1
                                      && list.Items.IndexOf(list.Items.OfType<ReviewIntroItem>().First()) == list.Items.IndexOf(list.Items.OfType<FilterBarItem>().First()) + 1,
                                      $"40l {tag}: one line after the filters says what Architect review is");
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == ReviewIntroEntry.Words), $"40l {tag}: \"{ReviewIntroEntry.Words}\" drawn");
                                // the filter, its rows and the sentence's edge share one colour, the review blue
                                var blueEdge = ((SolidColorBrush)p.View.FindResource(PanelTokens.TreeByHand)).Color;
                                Check(FindAll<FrameworkElement>(p.View).FirstOrDefault(e => e.IsVisible && Equals(e.Tag, EntryView.ReviewIntroTag)) is { } intro
                                      && FindAll<System.Windows.Shapes.Rectangle>(intro).Any(r => r.Fill is SolidColorBrush f && f.Color == blueEdge),
                                      $"40l {tag}: the sentence's edge is the review blue");
                                Check(PaneTree.ColourOf(PaneFilter.Review) == RowStatus.ByHand, $"40l {tag}: the filter is drawn in the rows' blue");
                                // the code's own words on an architect review row that has them (the checker's quote)
                                var quotedRow = list.Items.OfType<RowItem>().FirstOrDefault(r => r.Mark is { Status: RowStatus.ByHand, InGroup: false }
                                                                                                && r.Row.Row.Quotes.FirstOrDefault()?.Text is { Length: > 0 });
                                Check(quotedRow is not null, $"40l {tag}: an architect review row with the code's words listed");
                                if (quotedRow is not null)
                                {
                                    list.ScrollIntoView(quotedRow);
                                    Settle(p.View);
                                    Check(list.ItemContainerGenerator.ContainerFromItem(quotedRow) is FrameworkElement qc
                                          && FindAll<TextBlock>(qc).Any(t => t.IsVisible && TextOf(t).StartsWith("“", StringComparison.Ordinal)),
                                          $"40l {tag}: the architect review row shows the code's words on its card");
                                    list.ScrollIntoView(list.Items[0]);
                                    Settle(p.View);
                                }
                            });
                        // GOD-215: an escape window's area well rows standing on Gordium's reading of its room's floor (the
                        // twelve-unit's casements, no maker's clear opening confirmed): the tree opened down to the first,
                        // its card saying the reading and the mark that settles it
                        static bool OnFloor(string? why) => why is not null && why.Contains("isn't below grade", StringComparison.Ordinal);
                        static bool Holds(CodeNode n) => n.Rows.Any(r => OnFloor(r.Reason)) || n.Children.Any(Holds);
                        // required on the twelve-unit (its casements give no maker's clear opening): never quietly skipped
                        if (tag == "twelve_unit" || views.Code.Any(n => Holds(n)))
                            Step(make(theme, []), $"40w_area_well_reading_{tag}", 900, dark, p =>
                            {
                                Check(views.Code.Any(n => Holds(n)), $"40w {tag}: an escape window's area well row stands on the floor reading");
                                p.Show(title, when, rows, labels);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));          // the whole tree, as All shows it
                                Settle(p.View);
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                bool Shown(ListBox l) => l.Items.OfType<RowItem>().Any(r => OnFloor(r.Row.Row.Reason))
                                                         || l.Items.OfType<IssueGroupItem>().Any(g => g.Entry.Open && g.Entry.Group.Rows.Any(r => OnFloor(r.Reason)));
                                var opened = new List<string>();
                                for (var i = 0; i < 60 && !Shown(list); i++)
                                {
                                    var group = list.Items.OfType<IssueGroupItem>().FirstOrDefault(g => !g.Entry.Open && g.Entry.Group.Rows.Any(r => OnFloor(r.Reason)));
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(x => x.Entry.CanOpen && !x.Entry.Open && Holds(x.Entry.Node));
                                    // a rule's line, its places folded under it (many escape windows, one rule)
                                    var line = list.Items.OfType<RuleLineItem>().FirstOrDefault(l => !l.Entry.Open && l.Entry.Places.Any(r => OnFloor(r.Reason)));
                                    var key = group?.Entry.Key ?? line?.Entry.Key ?? shut?.Entry.Key;
                                    if (key is null)
                                        break;
                                    opened.Add(line?.Entry.Name ?? shut?.Entry.Node.Title ?? key);
                                    p.Toggle(key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                Check(Shown(list), $"40w {tag}: an escape window's area well row on the floor reading is shown (opened {string.Join(" > ", opened)}; {list.Items.Count} lines: {string.Join(", ", list.Items.Cast<object>().Select(x => x.GetType().Name).Distinct())})");
                                ScrollToItem(p.View, x => x is RowItem r && OnFloor(r.Row.Row.Reason)
                                                          || x is IssueGroupItem g && g.Entry.Group.Rows.Any(r => OnFloor(r.Reason)));
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("Gordium: Below", StringComparison.Ordinal)),
                                      $"40w {tag}: its card names the mark that settles it (Gordium: Below grade)");
                            });
                        // GOD-20 (Gordium's default, 2026-12-19): under Architect review each law section's rules to
                        // check by hand have one "I checked the by-hand rules here"; clicked, every open place of exactly its rules
                        // is ticked (each row still Architect review, never a pass), and no count moves (GOD-30)
                        if (views.Work.Told && HandSections.Of(views).ByNode.Values.Any(x => x.Places.Count > 0))
                            Step(make(theme, []), $"40m_section_tick_{tag}", 900, dark, p =>
                            {
                                p.Show(title, when, rows, labels);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.Review));
                                Settle(p.View);
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                for (var i = 0; i < 40 && !list.Items.OfType<HandSectionTickItem>().Any(); i++)
                                {
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open && n.Entry.Counts is { ByHand: > 0 });
                                    if (shut is null)
                                        break;
                                    p.Toggle(shut.Entry.Key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                var item = list.Items.OfType<HandSectionTickItem>().FirstOrDefault();
                                Check(item is not null, $"40m {tag}: a section's \"{HandSections.TickWords}\" under Architect review");
                                if (item is null)
                                    return;
                                var section = item.Entry.Section;
                                // every filter's count, in rules (GOD-121)
                                var before = string.Join(" | ", PaneTree.Filters.Select(f => PaneTree.FilterCount(f, PaneTree.Buttons(views.Work))));
                                var passBefore = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                    .First(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "pass")).Content is Border { Child: TextBlock pt } ? TextOf(pt) : "";
                                list.ScrollIntoView(item);
                                Settle(p.View);
                                var box = list.ItemContainerGenerator.ContainerFromItem(item) is DependencyObject c
                                    ? FindAll<CheckBox>(c).FirstOrDefault(b => Equals(b.Tag, EntryView.DoneTickTag)) : null;
                                Check(box is { IsChecked: false, IsEnabled: true } && box.Content is TextBlock bt && TextOf(bt) == HandSections.Words(section),
                                      $"40m {tag}: the box says \"{HandSections.Words(section)}\", not ticked");
                                if (box is null)
                                    return;
                                // review round 5: its hover and its screen-reader name say it ticks only the section's
                                // rules to check by hand, counted (its calls and open questions stay open)
                                Check(box.ToolTip as string == HandSections.Tip(section)
                                      && System.Windows.Automation.AutomationProperties.GetName(box) == HandSections.Name(section),
                                      $"40m {tag}: the box's hover and name say its {section.Rules.Count} by-hand rules only");
                                box.IsChecked = true;                                   // as a click toggles it
                                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                var again = list.Items.OfType<HandSectionTickItem>().FirstOrDefault(h => h.Entry.Key == item.Entry.Key);
                                Check(again is { Entry.Done: true }, $"40m {tag}: the section's box ticked");
                                var ticks = HandChecks.None.WithAll(section.Places, true);
                                Check(HandChecks.DoneRules(views.Work, ticks).SetEquals(section.Rules), $"40m {tag}: exactly its {section.Rules.Count} rules done");
                                var after = string.Join(" | ", PaneTree.Filters.Select(f => PaneTree.FilterCount(f, PaneTree.Buttons(views.Work, HandChecks.DoneRules(views.Work, ticks)))));
                                // GOD-30 (the pane design pass): a Reviewed tick never changes a count, a section's included
                                Check(after == before, $"40m {tag}: no count moves ({before} -> {after})");
                                // the pane's own line after the click says it (never only the model recounted): the whole line
                                // CalmPane.CountLine says with its rules reviewed, its words taken from the code (never typed
                                // here). Read off the verdict box by its tag, the list scrolled back to its top first (on CI
                                // the deep section's scroll left the top unrealised)
                                list.ScrollIntoView(list.Items[0]);
                                Settle(p.View);
                                var lineSaid = CalmPane.CountLine(views.Work, section.Rules.Count);
                                var verdictBox = FindAll<StackPanel>(p.View).FirstOrDefault(b => Equals(b.Tag, ResultsView.VerdictTag));
                                var shown = verdictBox is null ? "" : string.Join(" | ", FindAll<TextBlock>(verdictBox).Select(TextOf));
                                // and its Architect review count is still the button's, from before the tick (GOD-121: one
                                // count per filter; GOD-30: the section's rules said reviewed beside it)
                                Check(shown.Contains(lineSaid, StringComparison.Ordinal)
                                      && lineSaid.Contains($"{views.Work.ByHand.Count} for architect review ({section.Rules.Count} reviewed by you)", StringComparison.Ordinal),
                                      $"40m {tag}: the line still says {views.Work.ByHand.Count} for architect review, its rules reviewed beside them ({lineSaid} / {shown})");
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                // its rows still Architect review, each "Reviewed by you · still open" (GOD-30 review rounds 2
                                // and 3: read off what the pane drew, every place of the section, never an empty list): its
                                // "Reviewed by you" groups opened, each place's row found, its mark and its drawn words read
                                var mine = section.Places.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
                                // (only the folded ones toggled, so one already open is never shut: review round 4)
                                var groups = list.Items.OfType<CheckedByYouItem>().Where(g => g.Entry.Holds.Overlaps(mine) && !g.Entry.Open).Select(g => g.Entry.Key).ToList();
                                Check(groups.Count > 0, $"40m {tag}: its places gathered under \"Reviewed by you\" ({groups.Count})");
                                foreach (var k in groups)
                                {
                                    p.Toggle(k);
                                    Settle(p.View);
                                }
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                var drawn = 0;
                                foreach (var id in mine)
                                {
                                    var row = list.Items.OfType<RowItem>().FirstOrDefault(r => r.Row.Row.Id == id);
                                    if (row is not { Mark: { Status: RowStatus.ByHand, Done: true } })
                                        continue;
                                    list.ScrollIntoView(row);
                                    Settle(p.View);
                                    if (list.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement rc
                                        && FindAll<TextBlock>(rc).Any(t => t.IsVisible && TextOf(t) == PaneTree.ReviewedText)
                                        && !FindAll<TextBlock>(rc).Any(t => t.IsVisible && TextOf(t).Contains('✓')))
                                        drawn++;
                                }
                                Check(drawn == mine.Count, $"40m {tag}: each of its {mine.Count} places drawn as Architect review, \"{PaneTree.ReviewedText}\", no ✓ ({drawn})");
                                // none of its places passes: read while they are drawn (review round 4: once folded back into
                                // "Reviewed by you", no row of them is on the list to read)
                                Check(list.Items.OfType<RowItem>().Count(r => mine.Contains(r.Row.Row.Id)) == mine.Count
                                      && !list.Items.OfType<RowItem>().Any(r => mine.Contains(r.Row.Row.Id) && r.Mark?.Status == RowStatus.Pass),
                                      $"40m {tag}: none of its places passes");
                                foreach (var k in groups)
                                {
                                    p.Toggle(k);
                                    Settle(p.View);
                                }
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                list.ScrollIntoView(list.Items[0]);             // the filter bar drawn again, at the top
                                Settle(p.View);
                                var passAfter = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                    .First(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "pass")).Content is Border { Child: TextBlock pa } ? TextOf(pa) : "";
                                Check(passBefore == passAfter, $"40m {tag}: the Pass count never moves ({passBefore} / {passAfter})");
                                // the keyboard (review round 3 of GOD-20: the list's key gate let no key reach the line): Enter
                                // on the line unticks the section, Enter again ticks it back
                                bool EnterOn(string key, bool onBox = false)
                                {
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                    var line = list.Items.OfType<HandSectionTickItem>().FirstOrDefault(h => h.Entry.Key == key);
                                    if (line is null)
                                        return false;
                                    list.ScrollIntoView(line);
                                    Settle(p.View);
                                    if (list.ItemContainerGenerator.ContainerFromItem(line) is not ListBoxItem at)
                                        return false;
                                    // on the line, or on its box (where a click leaves the keyboard: review round 4)
                                    var tickBox = FindAll<CheckBox>(at).FirstOrDefault(b => Equals(b.Tag, EntryView.DoneTickTag));
                                    Check(!onBox || tickBox is not null, $"40m {tag}: the section's box is drawn");
                                    if (onBox && tickBox is null)
                                        return false;
                                    UIElement target = onBox ? tickBox! : at;
                                    target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                    return list.Items.OfType<HandSectionTickItem>().FirstOrDefault(h => h.Entry.Key == key)?.Entry.Done == true;
                                }
                                Check(!EnterOn(item.Entry.Key), $"40m {tag}: Enter on the line unticks the section");
                                Check(EnterOn(item.Entry.Key), $"40m {tag}: Enter on the line ticks it again");
                                Check(!EnterOn(item.Entry.Key, onBox: true), $"40m {tag}: Enter on its box unticks it");
                                Check(EnterOn(item.Entry.Key, onBox: true), $"40m {tag}: Enter on its box ticks it again");
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                list.ScrollIntoView(list.Items.OfType<HandSectionTickItem>().First(h => h.Entry.Key == item.Entry.Key));
                                Settle(p.View);
                            });
                        // "Reviewed" (PR 2 of the one tree, 2026-12-14): a section opened and two rules of one place
                        // each ticked by a click on their box: the rows stay "Check by hand", the lines say the rules left and
                        // done, and the verdict never says Complies (since plan A5 under All: Check by hand is no button)
                        if (views.Work.ByHandPlaces.Count(x => x.Value.Count == 1) >= 2)
                            Step(make(theme, []), $"40g_done_ticks_{tag}", 900, dark, p =>
                            {
                                p.Show(title, when, rows, labels);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                                Settle(p.View);
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                // open the way down to the first section holding a rule of one place to check by hand
                                bool Single(RowItem r) => r.Mark?.Done is not null && views.Work.ByHandPlaces.TryGetValue(r.Row.Row.RuleKey, out var at) && at.Count == 1;
                                // (under All since plan A5: only lines holding a rule to check by hand are opened, more of them)
                                for (var i = 0; i < 40 && !list.Items.OfType<RowItem>().Any(Single); i++)
                                {
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open
                                                                                                     && n.Entry.Counts is { ByHand: > 0 });
                                    if (shut is null)
                                        break;
                                    p.Toggle(shut.Entry.Key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                var pick = list.Items.OfType<RowItem>().Where(Single).Take(2).ToList();
                                Check(pick.Count == 2, $"40g {tag}: two rows of one place each offer the tick ({pick.Count})");
                                var passBefore = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                    .First(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "pass")).Content is Border { Child: TextBlock pt } ? TextOf(pt) : "";
                                var ticks = HandChecks.None;
                                foreach (var item in pick)
                                {
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                    var now = list.Items.OfType<RowItem>().First(r => r.Row.Row.Id == item.Row.Row.Id);
                                    list.ScrollIntoView(now);
                                    Settle(p.View);
                                    var box = list.ItemContainerGenerator.ContainerFromItem(now) is DependencyObject c
                                        ? FindAll<CheckBox>(c).FirstOrDefault(b => Equals(b.Tag, EntryView.DoneTickTag)) : null;
                                    Check(box is { IsChecked: false, IsEnabled: true }, $"40g {tag}: {item.Row.Row.Id} offers \"{HandChecks.TickWords}\", not ticked");
                                    if (box is null)
                                        return;
                                    box.IsChecked = true;                                   // as a click toggles it
                                    box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
                                    Settle(p.View);
                                    ticks = ticks.With(item.Row.Row, true);
                                }
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                list.ScrollIntoView(list.Items[0]);                      // the verdict and the buttons, at the top
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                // GOD-12 item 2b: the ticked rows left their sections for each one's "Reviewed by you", folded;
                                // opened, they are listed there as before
                                var gathered = list.Items.OfType<CheckedByYouItem>().ToList();
                                Check(!list.Items.OfType<RowItem>().Any(r => r.Mark?.Done == true) && gathered.Count > 0 && gathered.All(g => !g.Entry.Open)
                                      && gathered.SelectMany(g => g.Entry.Holds).Order().SequenceEqual(pick.Select(r => r.Row.Row.Id).Order()),
                                      $"40g {tag}: the two ticked rows gathered, folded, in \"Reviewed by you\" ({gathered.Count} groups)");
                                foreach (var g in gathered)
                                    p.Toggle(g.Entry.Key);
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                list.ScrollIntoView(list.Items[0]);
                                Settle(p.View);
                                var ticked = list.Items.OfType<RowItem>().Where(r => r.Mark?.Done == true).ToList();
                                Check(ticked.Select(r => r.Row.Row.Id).Order().SequenceEqual(pick.Select(r => r.Row.Row.Id).Order()),
                                      $"40g {tag}: the two rows ticked, no other ({ticked.Count})");
                                Check(ticked.All(r => r.Mark!.Status == RowStatus.ByHand), $"40g {tag}: a ticked row is still Check by hand, never Pass");
                                var done = HandChecks.DoneRules(views.Work, ticks);
                                // the line under the verdict says the rules done (GOD-20: the fold at the foot that said them is gone)
                                Check(done.Count == 2 && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("(2 reviewed by you)", StringComparison.Ordinal)),
                                      $"40g {tag}: the line says the 2 rules reviewed by you");
                                var passAfter = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                    .First(t => t.IsVisible && Equals(t.Tag, EntryView.FilterChipTag + "pass")).Content is Border { Child: TextBlock pa } ? TextOf(pa) : "";
                                Check(passBefore.Length > 0 && passBefore == passAfter, $"40g {tag}: the Pass count never moves ({passBefore} → {passAfter})");
                                // the section line holding the ticked rules brought into view first (a banner above the
                                // verdict, GOD-122, moves it down past the realised rows)
                                if (list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.Counts is { Done: > 0 }) is { } doneLine)
                                {
                                    list.ScrollIntoView(doneLine);
                                    Settle(p.View);
                                }
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains(" reviewed", StringComparison.Ordinal) && !TextOf(t).Contains("left", StringComparison.Ordinal)
                                                                         && t.Parent is FrameworkElement { Tag: string tg } && tg == EntryView.TreeCountsTag),
                                      $"40g {tag}: a section's counts say its rules, those reviewed beside them (GOD-30: never \"left\")");
                                // the compact lines with the done counts in them: each tree line still one line, its counts too
                                var (doneLines, doneTall) = NotOneLine(p);
                                Check(doneLines > 0 && doneTall.Count == 0,
                                      $"40g {tag}: with rules done, each of the {doneLines} tree lines is still one line ({(doneTall.Count == 0 ? "all" : "not: " + string.Join("; ", doneTall.Take(3)))})");
                                var verdict = FindAll<StackPanel>(p.View).FirstOrDefault(s => s.IsVisible && Equals(s.Tag, ResultsView.VerdictTag));
                                Check(verdict is not null && !FindAll<TextBlock>(verdict).Any(t => TextOf(t).StartsWith("Complies", StringComparison.Ordinal)),
                                      $"40g {tag}: the verdict never says Complies while rules are left");
                                // one checkbox a row (Ben, 2026-12-14): a row with the Done tick has no "Looked at" box; a row
                                // waiting on you keeps its "Looked at"
                                int Boxes(RowItem r, Func<CheckBox, bool> which)
                                {
                                    var l = FindAll<ListBox>(p.View).First(x => x.IsVisible);
                                    var at = l.Items.OfType<RowItem>().First(x => x.Row.Row.Id == r.Row.Row.Id);
                                    l.ScrollIntoView(at);
                                    Settle(p.View);
                                    return l.ItemContainerGenerator.ContainerFromItem(at) is DependencyObject c ? FindAll<CheckBox>(c).Count(which) : -1;
                                }
                                bool Looked(CheckBox b) => b.Tag is CauseCardsView.TickTag;
                                var offered = list.Items.OfType<RowItem>().Where(r => r.Mark?.Done is not null).Take(6).ToList();
                                foreach (var r in offered)
                                    Check(Boxes(r, b => Equals(b.Tag, EntryView.DoneTickTag)) == 1 && Boxes(r, Looked) == 0,
                                          $"40g {tag}: {r.Row.Row.Id} has the Done tick alone, no \"Looked at\" beside it");
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                // a question's row has no "Looked at": its answer is its own progress (design pass section 10)
                                bool Waits(RowItem r) => r.Mark is { Status: RowStatus.NeedsYou, Done: null } && LookedAt.Offered(r.Row, r.Mark);
                                bool Asks(RowItem r) => r.Mark is { Status: RowStatus.NeedsYou, Done: null } && LookedAt.Tickable(r.Row) && !LookedAt.Offered(r.Row, r.Mark);
                                for (var i = 0; i < 12 && !list.Items.OfType<RowItem>().Any(Waits); i++)
                                {
                                    var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(x => x.Entry.CanOpen && !x.Entry.Open);
                                    if (shut is null)
                                        break;
                                    p.Toggle(shut.Entry.Key);
                                    Settle(p.View);
                                    list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                }
                                var waiting = list.Items.OfType<RowItem>().FirstOrDefault(Waits);
                                var asking = list.Items.OfType<RowItem>().FirstOrDefault(Asks);
                                Check(waiting is not null || asking is not null || views.Work.FromYou.Count == 0, $"40g {tag}: a row waiting on you is shown under All");
                                if (asking is not null)
                                    Check(Boxes(asking, Looked) == 0, $"40g {tag}: a question's row has no \"Looked at\" ({asking.Row.Row.Id})");
                                if (waiting is not null)
                                    Check(Boxes(waiting, Looked) == 1 && Boxes(waiting, b => Equals(b.Tag, EntryView.DoneTickTag)) == 0,
                                          $"40g {tag}: a row waiting on you keeps its \"Looked at\" ({waiting.Row.Row.Id})");
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                // scrolled to the first ticked row, for the picture
                                list.ScrollIntoView(list.Items.OfType<RowItem>().FirstOrDefault(r => r.Mark?.Done == true) ?? (object)list.Items[0]);
                                Settle(p.View);
                            });
                        // the colours (the design of 2026-12-14): each button pressed in turn is filled with its status's
                        // colour, sampled off the drawn pixels; a fail's edge red. Fail pressed last: the picture is the
                        // Fail filter
                        Step(make(theme, []), $"40f_fail_filter_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            Settle(p.View);
                            // a job's button (plan A4; GOD-20: Needs input) in the Needs you amber; Needs you is no button since A4
                            foreach (var f in new[] { PaneFilter.NeedsInput, PaneFilter.Pass, PaneFilter.Fail })
                            {
                                var name = EntryView.FilterChipTag + f.ToString().ToLowerInvariant();
                                var chip = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, name));
                                Check(chip is not null, $"40f {tag}: the {f} button is drawn");
                                if (chip is null)
                                    continue;
                                chip.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, chip));
                                Settle(p.View);
                                var face = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Where(t => t.IsVisible && Equals(t.Tag, name))
                                    .SelectMany(FindAll<Border>).FirstOrDefault(b => Equals(b.Tag, EntryView.FilterFaceTag));
                                var st = PaneTree.ColourOf(f)!.Value;
                                // a filter shows its own rules' places, and every fail (GOD-121, safety rule 2)
                                {
                                    var shownRows = Results(FindAll<ListBox>(p.View).First(l => l.IsVisible)).ToList();
                                    Check(shownRows.All(r => Listed(views, f, r.Id, r.Status)),
                                          $"40f {tag}: under {f} only its rules' places, and fails ({shownRows.Count} rows)");
                                }
                                // at its edge too (x=1, in the face's border): filled to its edge, never a frame of the chosen style around it
                                Check(face is not null && Coloured(p.View, face, new Point(3, face.ActualHeight / 2), PaneTree.Colour(st), st, out var got)
                                      && Coloured(p.View, face, new Point(1, face.ActualHeight / 2), PaneTree.Colour(st), st, out _),
                                      $"40f {tag}: the chosen {f} button filled with its colour ({(face is null ? "none" : Seen(p.View, face, new Point(3, face.ActualHeight / 2)))})");
                            }
                            if (!rows.Groups.SelectMany(g => g.AllRows).Any(r => r.Verdict == Verdict.DoesNotComply))
                                return;
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            var fail = FirstFail(list);
                            var box = fail is null ? null : list.ItemContainerGenerator.ContainerFromItem(fail) as ListBoxItem;
                            var edge = box is null ? null : FindAll<System.Windows.Shapes.Rectangle>(box).FirstOrDefault(r => r.IsVisible && r.ActualWidth >= 3 && r.ActualHeight > 10);
                            Check(edge is not null && Coloured(p.View, edge, new Point(edge.ActualWidth / 2, edge.ActualHeight / 2), PaneTree.Colour(RowStatus.Fail), RowStatus.Fail, out _),
                                  $"40f {tag}: a fail's left edge is red ({(edge is null ? "none" : Seen(p.View, edge, new Point(edge.ActualWidth / 2, edge.ActualHeight / 2)))})");
                        });
                        // GOD-17: a rule's repeated results with one cause are one row: under Fail, a group of fails red, its head
                        // ("✕ Fail · 2 stair runs"), its worst case; its Show lists each result under it with its own Show in model;
                        // Select all asks Revit for every element at once; the counts the same, folded or open
                        var failGroup = PaneTree.Count(views).Marks.Where(kv => kv.Value.Status == RowStatus.Fail)
                                                .GroupBy(kv => rows.Groups.SelectMany(g => g.AllRows).First(r => r.Id == kv.Key).RuleKey).Any(g => g.Count() > 1);
                        var groupAsked = new List<string>();
                        var facts = FactsOf(tag == "apartment" ? "four_unit_apartment" : "twelve_unit_apartment");
                        Step(make(theme, groupAsked), $"41a_issue_groups_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels, facts: facts);
                            // a group of fails is in the tree under All (the Fail filter's list is the numbered letter
                            // since GOD-28: a rule failing in several places one item there, Show N)
                            p.Toggle(PaneTree.FilterKey(failGroup ? PaneFilter.All : PaneFilter.NeedsInput));
                            Settle(p.View);
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            for (var i = 0; i < 40 && !list.Items.OfType<IssueGroupItem>().Any(g => !failGroup || g.Entry.Group.Status == RowStatus.Fail); i++)
                            {
                                var shut = list.Items.OfType<CodeNodeItem>().FirstOrDefault(n => n.Entry.CanOpen && !n.Entry.Open);
                                if (shut is null)
                                    break;
                                p.Toggle(shut.Entry.Key);
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            }
                            var group = failGroup ? list.Items.OfType<IssueGroupItem>().FirstOrDefault(g => g.Entry.Group.Status == RowStatus.Fail)
                                                  : list.Items.OfType<IssueGroupItem>().FirstOrDefault();
                            Check(group is not null, $"41a {tag}: a rule's repeated results are one row ({(failGroup ? "fails" : "fixes")})");
                            if (group is null)
                                return;
                            var g = group.Entry.Group;
                            Check(g.Rows.Count >= 2 && g.Rows.All(r => PaneTree.Count(views).Marks[r.Id].Status == g.Status),
                                  $"41a {tag}: the group holds {g.Rows.Count} results, every one {g.Status}");
                            StatusCounts? Bar() => FindAll<ListBox>(p.View).First(l => l.IsVisible).Items.OfType<FilterBarItem>().FirstOrDefault()?.Entry.Counts;
                            var countsBefore = Bar();
                            list.ScrollIntoView(group);
                            Settle(p.View);
                            var box = list.ItemContainerGenerator.ContainerFromItem(group) as ListBoxItem;
                            Check(box is not null && FindAll<TextBlock>(box).Any(t => TextOf(t) == IssueGroups.Head(g, false)),
                                  $"41a {tag}: its head drawn ({IssueGroups.Head(g, false)})");
                            if (g.Status == RowStatus.Fail)
                            {
                                var edge = box is null ? null : FindAll<System.Windows.Shapes.Rectangle>(box).FirstOrDefault(r => r.IsVisible && r.ActualWidth >= 3 && r.ActualHeight > 10);
                                Check(edge is not null && Coloured(p.View, edge, new Point(edge.ActualWidth / 2, edge.ActualHeight / 2), PaneTree.Colour(RowStatus.Fail), RowStatus.Fail, out _),
                                      $"41a {tag}: a group of fails is red at its edge");
                                Check(box is not null && FindAll<TextBlock>(box).Any(t => TextOf(t).StartsWith("worst ", StringComparison.Ordinal)),
                                      $"41a {tag}: a group of fails says its worst case");
                            }
                            var show = box is null ? null : FindAll<Button>(box).FirstOrDefault(b => Equals(b.Tag, EntryView.IssueShowTag));
                            Check(show is not null, $"41a {tag}: Show {g.Rows.Count} drawn");
                            show?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, show));
                            Settle(p.View);
                            list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            var opened = list.Items.OfType<IssueGroupItem>().FirstOrDefault(x => x.Entry.Key == group.Entry.Key);
                            var under = opened is null ? [] : list.Items.Cast<object>().Skip(list.Items.IndexOf(opened) + 1).Take(g.Rows.Count).OfType<RowItem>().ToList();
                            Check(opened is { Entry.Open: true } && under.Select(r => r.Row.Row.Id).SequenceEqual(g.Rows.Select(r => r.Id))
                                  && under.All(r => r.Mark is { InGroup: true } && r.Mark.Status == g.Status),
                                  $"41a {tag}: Show lists its {g.Rows.Count} results right under it, each its own row");
                            Check(Equals(Bar(), countsBefore), $"41a {tag}: the counts the same, folded or open");
                            if (opened is not null)
                            {
                                list.ScrollIntoView(opened);                         // drawn (a long list under All)
                                Settle(p.View);
                            }
                            if (opened is not null && list.ItemContainerGenerator.ContainerFromItem(opened) is ListBoxItem ob
                                && FindAll<Button>(ob).FirstOrDefault(b => Equals(b.Tag, EntryView.IssueSelectTag)) is { } all)
                            {
                                all.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, all));
                                Settle(p.View);
                                Check(groupAsked.Contains("zoom " + g.Rows[0].Id), $"41a {tag}: Select all asks Revit for them together ({string.Join(", ", groupAsked.TakeLast(2))})");
                            }
                            else
                                Check(g.Elements.Count == 0, $"41a {tag}: Select all {g.Rows.Count} in model drawn");
                            list.ScrollIntoView(opened ?? (object)list.Items[0]);
                            Settle(p.View);
                        });
                        // GOD-17: a group whose rule is fixed on the element's type is split by Revit type: the type named, how far
                        // an edit reaches ("this type: 40 doors · 18 here"), Edit type asking Revit for Type Properties on it; a group
                        // fixed where it is placed is split by level, the level in its head
                        var typeAsked = new List<string>();
                        Step(make(theme, typeAsked), $"41b_issue_groups_by_type_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels, facts: facts);
                            p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                            Settle(p.View);
                            var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            // every book, chapter, section and rule line opened (review round 2: stopping at the first type
                            // group left the level groups folded away), then the groups looked for
                            for (var i = 0; i < 400; i++)
                            {
                                var shut = list.Items.Cast<object>().FirstOrDefault(x => x is CodeNodeItem { Entry: { CanOpen: true, Open: false } } || x is RuleLineItem { Entry.Open: false });
                                if (shut is null)
                                    break;
                                p.Toggle(shut is CodeNodeItem n ? n.Entry.Key : ((RuleLineItem)shut).Entry.Key);
                                Settle(p.View);
                                list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                            }
                            var typed = list.Items.OfType<IssueGroupItem>().FirstOrDefault(g => g.Entry.Group.Split?.By == SplitBy.Type);
                            var leveled = list.Items.OfType<IssueGroupItem>().Where(g => g.Entry.Group.Split?.By == SplitBy.Level).ToList();
                            // the twelve-unit building has both (its doors' ratings fixed on their types, its rooms' egress
                            // where they are): each must be drawn there, never a step passing with nothing checked
                            Check(leveled.Count > 0 || tag != "twelve_unit", $"41b {tag}: a group split by level drawn");
                            Check(leveled.All(g => IssueGroups.Head(g.Entry.Group, false).EndsWith(" · " + g.Entry.Group.Split!.Name, StringComparison.Ordinal)),
                                  $"41b {tag}: a group split by level names its level ({leveled.Count} drawn)");
                            Check(typed is not null || tag != "twelve_unit", $"41b {tag}: a group split by type drawn");
                            if (typed is null)
                            {
                                Console.WriteLine($"41b {tag}: no group split by type in this building's tree");
                                return;
                            }
                            var g = typed.Entry.Group;
                            list.ScrollIntoView(typed);
                            Settle(p.View);
                            var box = list.ItemContainerGenerator.ContainerFromItem(typed) as ListBoxItem;
                            var words = box is null ? [] : FindAll<TextBlock>(box).Select(TextOf).ToList();
                            Check(words.Contains(IssueGroups.TypeWords(g)!) && (IssueGroups.ReachWords(g) is not { } reach || words.Contains(reach)),
                                  $"41b {tag}: the type and how far an edit reaches drawn ({IssueGroups.TypeWords(g)}; {IssueGroups.ReachWords(g)})");
                            // every button whole inside the list's visible area (a 340 px pane wraps them; never cut at its
                            // edge), and a wrapped line apart from the one above it (focused review of the fix)
                            var viewer = FindAll<ScrollViewer>(list).First();
                            var (left, right) = (viewer.TranslatePoint(new Point(0, 0), p.View).X, viewer.TranslatePoint(new Point(0, 0), p.View).X + viewer.ViewportWidth);
                            var shown = box is null ? [] : FindAll<Button>(box).Where(b => b.IsVisible).Select(b => (L: b.TranslatePoint(new Point(0, 0), p.View),
                                                                                       W: b.ActualWidth, H: b.ActualHeight)).ToList();
                            Check(shown.Count > 0 && shown.All(b => b.L.X >= left - 0.5 && b.L.X + b.W <= right + 0.5),
                                  $"41b {tag}: the group's buttons are whole, inside the list");
                            // the top line ends flush with the group's text column (focused review: a trailing gap left it 8 px short)
                            var column = box is null ? null : FindAll<StackPanel>(box).FirstOrDefault(x => Equals(x.Tag, EntryView.IssueGroupTag));
                            var top = shown.Count == 0 ? 0 : shown.Min(b => b.L.Y);
                            Check(column is not null && shown.Count > 0
                                  && Math.Abs(shown.Where(b => b.L.Y == top).Max(b => b.L.X + b.W) - (column.TranslatePoint(new Point(0, 0), p.View).X + column.ActualWidth)) <= 0.5,
                                  $"41b {tag}: the group's first line of buttons ends flush with its column");
                            // they do wrap at 340 px there (else the spacing below measures nothing)
                            Check(tag != "twelve_unit" || shown.Select(b => b.L.Y).Distinct().Count() > 1, $"41b {tag}: the group's three buttons wrap at 340 px");
                            Check(shown.All(a => shown.All(b => a == b || a.L.Y == b.L.Y || a.L.Y + a.H + 3.5 <= b.L.Y || b.L.Y + b.H + 3.5 <= a.L.Y)),
                                  $"41b {tag}: a wrapped line of buttons stands apart from the one above it");
                            var edit = box is null ? null : FindAll<Button>(box).FirstOrDefault(b => Equals(b.Tag, EntryView.IssueEditTypeTag));
                            Check(edit is not null && Equals(edit.Content, IssueGroups.EditTypeWords), $"41b {tag}: Edit type drawn");
                            edit?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, edit));
                            Settle(p.View);
                            Check(typeAsked.Contains("edit type " + g.Split!.Element), $"41b {tag}: Edit type asks Revit for its type's properties");
                        });
                        // GOD-18: under All, what holds most results back is said once at the top: whose fix it is ("Your fix" or
                        // "Gordium can't measure this yet", never a fix for Gordium's limit), its reach, and Open in Needs input pressing
                        // that filter; the counts the same
                        var blockers = Blockers.Of(views);
                        if (blockers.Count > 0)
                            Step(make(theme, []), $"42a_blockers_{tag}", 900, dark, p =>
                            {
                                p.Show(title, when, rows, labels, facts: facts);
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                                Settle(p.View);
                                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                                var shown = list.Items.OfType<BlockerItem>().ToList();
                                Check(shown.Count == Math.Min(Blockers.Shown, blockers.Count) && list.Items.OfType<BlockersHeadItem>().Count() == 1,
                                      $"42a {tag}: the biggest blockers said once at the top ({shown.Count})");
                                foreach (var b in shown)
                                {
                                    list.ScrollIntoView(b);
                                    Settle(p.View);
                                    var box = list.ItemContainerGenerator.ContainerFromItem(b) as ListBoxItem;
                                    var words = box is null ? [] : FindAll<TextBlock>(box).Select(TextOf).ToList();
                                    Check(words.Contains(Blockers.ReachWords(b.Entry.Blocker) is var r && b.Entry.Blocker.ElementWords is { } el ? el + " · " + r : Blockers.ReachWords(b.Entry.Blocker)),
                                          $"42a {tag}: its reach drawn ({Blockers.ReachWords(b.Entry.Blocker)})");
                                    if (b.Entry.Blocker.Owner is { } o)
                                        Check(words.Contains(Blockers.Words(o)), $"42a {tag}: whose fix drawn ({Blockers.Words(o)})");
                                    if (b.Entry.Blocker.Owner == BlockerOwner.Gordium)
                                    {
                                        Check(!words.Any(w => w.StartsWith("Fix the model", StringComparison.Ordinal)), $"42a {tag}: a Gordium limit never says Fix the model");
                                        // the label said once, the headline under it without it (review rounds 2 and 3)
                                        Check(words.Count(w => w.Contains(Blockers.GordiumLimit, StringComparison.Ordinal)) == 1 && words.Contains(Blockers.LineWords(b.Entry.Blocker)),
                                              $"42a {tag}: \"{Blockers.GordiumLimit}\" said once, the headline as {Blockers.LineWords(b.Entry.Blocker)}");
                                    }
                                }
                                var counts = list.Items.OfType<FilterBarItem>().First().Entry.Counts;
                                var first = shown.FirstOrDefault();
                                var open = first is null ? null : list.ItemContainerGenerator.ContainerFromItem(first) is ListBoxItem fb
                                    ? FindAll<Button>(fb).FirstOrDefault(x => Equals(x.Tag, EntryView.BlockerOpenTag)) : null;
                                Check(open is not null, $"42a {tag}: Open in drawn");
                                list.ScrollIntoView(list.Items[0]);
                                Settle(p.View);
                                if (open is null || first is null)
                                    return;
                                var want = first.Entry.Blocker.Filter;
                                open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, open));
                                Settle(p.View);
                                Check(p.IsOpen(PaneTree.FilterKey(want)), $"42a {tag}: Open in presses {want}");
                                Check(Equals(FindAll<ListBox>(p.View).First(l => l.IsVisible).Items.OfType<FilterBarItem>().First().Entry.Counts, counts),
                                      $"42a {tag}: the counts the same");
                                // the picture: All again, the blockers at the top
                                p.Toggle(PaneTree.FilterKey(PaneFilter.All));
                                Settle(p.View);
                            });
                        // the pane at its narrowest: the buttons wrap, the counts and words never clip past the edge
                        Step(make(theme, []), $"40e_narrow_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            Settle(p.View);
                            var bar = FindAll<DockPanel>(p.View).FirstOrDefault(d => d.IsVisible && Equals(d.Tag, EntryView.FilterBarTag));
                            Check(bar is not null && bar.ActualWidth <= 240, $"40e {tag}: the filter buttons fit the narrow pane ({bar?.ActualWidth ?? 0:0})");
                            var chips = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                .Where(t => t.IsVisible && t.Tag is string k && k.StartsWith(EntryView.FilterChipTag, StringComparison.Ordinal)).ToList();
                            Check(chips.Count == PaneTree.Filters.Count && chips.All(c => c.TranslatePoint(new Point(c.ActualWidth, 0), p.View).X <= p.View.ActualWidth + 0.5),
                                  $"40e {tag}: every filter button inside the pane ({chips.Count})");
                            CalmChecks(p, rows, $"40e {tag}", rows.Groups.SelectMany(g => g.AllRows).Any(r => r.Verdict == Verdict.DoesNotComply));
                        }, width: 240);
                        // GOD-244: "How it was checked" open, without and with the Toposolid read as the lot's ground,
                        // said under the phase read as Gordium's reading to confirm (the four-unit only: one pair)
                        if (tag == "apartment")
                            foreach (var (shot, ground) in new[] { ("40i_how_checked_no_ground", (string?)null),
                                                                   ("40i_how_checked_ground_read", ResultText.GroundWords(true, "Finished grade", 341207)) })
                                Step(make(theme, []), $"{shot}_{tag}", 900, dark, p =>
                                {
                                    var said = ResultRows.Build(answer, "New Construction", [], null, ground: ground) with { Views = rows.Views };
                                    p.Show(title, when, said, labels);
                                    p.Toggle(CalmPane.DetailsKey);
                                    ScrollToItem(p.View, i => i is DetailsTopItem);
                                    var how = FindAll<Expander>(p.View).FirstOrDefault(x => Equals(x.Header, DetailsEntry.HowCheckedWords));
                                    if (how is not null)
                                        how.IsExpanded = true;
                                    ScrollToItem(p.View, i => i is FoldItem f && f.Title == DetailsEntry.HowCheckedWords);
                                    var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(t => t.Text).ToList();
                                    Check(how is not null, $"40i {tag}: the How it was checked fold is there");
                                    Check(shown.Any(t => t.Contains("The Toposolid (type Finished grade", StringComparison.Ordinal)) == (ground is not null),
                                          $"40i {tag}: the ground read is said exactly when one was ({ground is not null})");
                                });
                        Step(make(theme, []), $"40c_details_open_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.Toggle(CalmPane.DetailsKey);
                            ScrollToItem(p.View, i => i is DetailsTopItem);
                            var menu = FindAll<ComboBox>(p.View).SingleOrDefault(c => c.IsVisible && Equals(c.Tag, ResultsView.CodeMenuTag));
                            // All codes, then each code book the check ran by its name (#456: the address decides the
                            // books), never a phase or a topic; the header rows aren't choices
                            string[] lines = [CodeMenu.AllWords, .. (views.Sets?.Books ?? []).Select(b => b.Title)];
                            var choices = menu?.Items.OfType<ComboBoxItem>().Where(i => i.Tag is CheckSetChoice).Select(i => i.Content as string).ToList();
                            Check(choices is not null && choices.SequenceEqual(lines),
                                  $"40c {tag}: the code menu under Details holds All codes and each book that ran, no phase (GOD-7: {string.Join(", ", lines)}; shown: {(choices is null ? "no menu" : string.Join(", ", choices))})");
                            Check(!FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, EntryView.TopicTag)),
                                  $"40c {tag}: no topics under Details (GOD-7: by code book)");
                            Check(!FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, EntryView.PinnedFailsTag)),
                                  $"40c {tag}: the fails not pinned again under Details");
                            // the words the tree's one lines leave out, said under Details: one line a code book, its
                            // "not checked yet" coverage with it (the compact lines, 2026-12-14)
                            var coverage = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, EntryView.CoverageTag)).Select(TextOf).ToList();
                            Check(coverage.SequenceEqual(CalmPane.Coverage(views)) && coverage.Count == views.Code.Count
                                  && coverage.Any(c => c.Contains("not checked yet", StringComparison.Ordinal)),
                                  $"40c {tag}: each code book's coverage under Details ({coverage.Count} of {views.Code.Count}: {string.Join(" | ", coverage.Take(2))})");
                        });
                        // round 4, F7: zoning only (Setup's Check zoning only), Details opened: the verdict line still counts
                        // every rule, the buttons' counts, and says so; Details counts the topics shown and says that
                        var zoningOnly = ResultViews.Filtered(views, CheckSetChoice.All.Only(FiveFacts.ZoningSet, views.Sets!.Catalog));
                        if (zoningOnly.Sets is { IsAll: false })
                            Step(make(theme, []), $"40o_zoning_only_details_{tag}", 900, dark, p =>
                            {
                                var part = rows with { Views = zoningOnly };
                                p.Show(title, when, part, labels);
                                p.Toggle(CalmPane.DetailsKey);
                                Settle(p.View);
                                var said = CalmPane.Verdict(part, when);
                                var line = FindAll<TextBlock>(p.View).FirstOrDefault(t => t.IsVisible && Equals(t.Tag, ResultsView.VerdictLineTag));
                                Check(line is not null && line.ToolTip as string == said.Mean
                                      && (said.Mean is null || !said.Mean.Contains("Details", StringComparison.Ordinal)),
                                      $"40o {tag}: the verdict line's hover, never that Details has its counts ({line?.ToolTip ?? "none"})");
                                var tips = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(t => t.ToolTip as string).ToList();
                                Check(tips.Contains(CalmPane.PartDetailsMean) && !tips.Contains(CalmPane.DetailsMean),
                                      $"40o {tag}: Details' count line says it counts the topics shown, not the buttons' counts");
                            });
                    }
                    // the chapters (retired from the switch where topics exist: decision 4); drawn here while their code
                    // stays, opened as UseView opens them
                    Step(make(theme, []), $"41_chapter_open_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.UseView(ResultsViewKind.Chapters);
                        OpenChapter(p);
                        ScrollToItem(p.View, i => i is ChapterItem c && c.Entry.Key == chapter.Key);
                        Check(FindAll<FrameworkElement>(p.View).Count(e => e.IsVisible && Equals(e.Tag, ChapterEntries.ClauseTag)) > 0, $"41 {tag}: {chapter.Name}'s clauses listed");
                        ClausesSayTheirState(p.View, $"41 {tag}");
                    });
                    Step(make(theme, []), $"42_clause_open_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.UseView(ResultsViewKind.Chapters);
                        OpenChapter(p);
                        p.Toggle(clause.Key);
                        ScrollToItem(p.View, i => i is ClauseItem c && c.Entry.Key == clause.Key);
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ChapterEntries.ClauseDetailTag)), $"42 {tag}: {clause.Title} open to its detail");
                        Check(clause.Quotes.Count == 0 || FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).StartsWith("“", StringComparison.Ordinal)),
                              $"42 {tag}: the code's own words quoted");
                        ClausesSayTheirState(p.View, $"42 {tag}");
                    });
                    if (views.Sets is { } menuSets && menuSets.Catalog.Set("zoning") is not null)
                        Step(make(theme, []), $"43_code_menu_zoning_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            // Linear GOD-7: the zoning code book picked by its name where the answer names its books
                            // ("City of Ithaca Code, Chapter 325 Zoning"); an older answer, the Zoning set
                            var book = menuSets.Books.FirstOrDefault(b => b.Key == "zoning");
                            var all = menuSets.Choice.Pick(CheckSetCatalog.All);
                            p.Sets(book is not null ? all with { Book = book.Key, BookTitle = book.Title } : menuSets.Choice.Only("zoning", menuSets.Catalog));
                            p.Toggle(CalmPane.DetailsKey);                   // the calm pane: the code menu is under Details
                            ScrollToItem(p.View, i => i is DetailsTopItem);
                            Settle(p.View);
                            var menu = FindAll<ComboBox>(p.View).Single(c => Equals(c.Tag, ResultsView.CodeMenuTag));
                            var named = book?.Title ?? "Zoning";
                            Check(menu.SelectedItem is ComboBoxItem { Content: string shownName } && shownName == named, $"43 {tag}: the code menu shows {named}");
                            var shownRows = p.ShownChapters.SelectMany(b => b.Chapters).SelectMany(c => c.Clauses).SelectMany(c => c.Rows).ToList();
                            var fails = rows.Groups.SelectMany(g => g.AllRows).Count(r => r.Verdict == Gordium.Worker.Verdict.DoesNotComply);
                            Check(shownRows.Count(r => r.Verdict == Gordium.Worker.Verdict.DoesNotComply) == fails, $"43 {tag}: every fail still listed, in whatever set ({fails})");
                        });
                    Step(make(theme, []), $"44_chapters_stale_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.UseView(ResultsViewKind.Chapters);
                        OpenChapter(p);
                        p.Toggle(clause.Key);
                        p.Stale();
                        NoComplies(p.View, $"44 {tag} chapters stale");
                        OutOfDate(p.View, $"44 {tag} chapters stale");
                    });
                    Step(make(theme, []), $"45_chapters_foot_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.UseView(ResultsViewKind.Chapters);
                        Settle(p.View);
                        var list = FindAll<ListBox>(p.View).First();
                        FindAll<ScrollViewer>(list).First().ScrollToBottom();
                        Settle(p.View);
                        Check(FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ChapterEntries.LogoTag)), $"45 {tag}: the logo at the foot");
                        var named = FindAll<TextBlock>(p.View).Where(x => x.IsVisible && Equals(x.Tag, ChapterEntries.NotCheckedTag)).Select(TextOf).ToList();
                        var last = books.LastOrDefault(b => b.NotChecked is not null)?.NotChecked;
                        Check(last is null || named.Contains(last), $"45 {tag}: the chapters not checked are named ({last})");
                    });
                }
                foreach (var (tag, title, setupFile, answer) in new[] { ("house", "106 Ithaca Rd", "setup_ithaca106.json", house), ("childcare", "Children's Odyssey", "setup_childcare.json", childcare) })
                {
                    if (dark && tag == "childcare")
                        continue;                       // dark: the house only
                    var (setupTitle, model, sides) = Fixture(Path.Combine(fix, setupFile));
                    var blank = SetupScreen.Build(model, sides, options, new SetupDraft());
                    // b: Check project with facts missing: the Setup form
                    Step(make(theme, []), $"02_setup_{tag}", 740, dark, p =>
                    {
                        p.Setup(title, blank, new SetupDraft());
                        StepsAboveFold(p.View, $"02 {tag}", 740);
                        HelpInInfoCodeFolded(p.View, $"02 {tag}");
                        Check(blank.Steps.All(st => st.Line is null), $"02 {tag}: the marks in the model are no step (Ben's decision 1 of 2026-12-06)");
                        NoAmberOnEmptyFields(p.View, $"02 {tag}");
                    });
                    // what Gordium suggests for a mark drawn in the model: in its Why? fold on step 3, Rooms & marks (GOD-21: the
                    // marks are step 3's alone, never on step 4 too), on the Accept all under the suggestions; folded, the
                    // mark's line says how many are suggested, never the suggestion's words
                    var suggestedMark = RoomsMarks.Marks(blank).FirstOrDefault(l => SetupSteps.SuggestsLine(l) is not null);
                    if (tag == "childcare")                     // its doors and windows drawn: never skipped without a word
                        Check(suggestedMark is not null, $"02b {tag}: a mark Gordium suggests for, on step 3");
                    if (suggestedMark is { } suggested)
                        Step(make(theme, []), $"02b_setup_mark_suggested_{tag}", 1000, dark, p =>
                        {
                            SuggestionsOnAccept(p, title, blank, $"02b {tag}", suggested);
                        });
                    // c: the form filled in, then the check running
                    var draft = Filled(blank, tag);
                    var filled = SetupScreen.Build(model, sides, options, draft);
                    Step(make(theme, []), $"03_setup_filled_{tag}", 740, dark, p =>
                    {
                        p.Setup(title, filled, draft);
                        HelpInInfoCodeFolded(p.View, $"03 {tag}");
                    });
                    // the property line from a survey: its help line (the third this step can show) is one line too
                    if (tag == "house")
                    {
                        var surveyed = Filled(blank, tag);
                        surveyed.Choose(Marks.LotSurveyed, "Yes");
                        Step(make(theme, []), $"03c_setup_surveyed_{tag}", 740, dark, p =>
                        {
                            p.Setup(title, SetupScreen.Build(model, sides, options, surveyed), surveyed);
                            HelpInInfoCodeFolded(p.View, $"03c {tag}");
                        });
                    }
                    Step(make(theme, []), $"04_checking_{tag}", 430, dark, p =>
                    {
                        p.Setup(title, filled, draft);
                        p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4));
                    });
                    // d: the results' top
                    var labels = Labels(answer);
                    var rows = ResultRows.Build(answer, "New Construction", [], null);
                    var when = new DateTime(2026, 11, 22, 14, 32, 0);
                    foreach (var h in new[] { 430, 900 })
                        Step(make(theme, []), $"05_results_{tag}", h, dark, p => p.Show(title, when, rows, labels));
                    // e: the first card opened on its rows
                    Step(make(theme, []), $"06_card_open_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.OpenFirstFix();
                        ScrollToCards(p.View);
                    });
                    // the pane as narrow as Revit docks it in the trial (narrower than at 340: Revit draws the same words wider): the fix's button stays one
                    // line and its link wraps under it, never squeezed to a letter a line (Revit 2027 trial, 2026-11-23)
                    if (!dark)
                        Step(make(theme, []), $"06_card_open_{tag}_narrow", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.OpenFirstFix();
                            ScrollToCards(p.View);
                            Settle(p.View);
                            var tall = FindAll<Button>(p.View).Where(b => b.IsVisible && b.Content is string && b.ActualHeight > 40).ToList();   // a button of words, not a wrapped link
                            Check(tall.Count == 0, $"{tag} narrow: no button taller than a line ({tall.Count})");
                        }, width: 280);
                    // the form shown again (its facts read again after Save): one foot, no error
                    if (!dark)
                        Step(make(theme, []), $"03_setup_again_{tag}", 430, dark, p =>
                        {
                            p.Setup(title, filled, draft);
                            p.Setup(title, filled, draft);
                            Check(true, $"{tag}: the Setup form shown twice");
                        });
                    // f: a row's detail (the first card's first row)
                    Step(make(theme, []), $"07_detail_{tag}", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.OpenResult(p.FirstFixRows[0]);
                    });
                    if (tag != "house")
                        continue;
                    // g: after the fix (the lot facts set) and Check again: what changed
                    var afterLabels = Labels(houseAfter);
                    Step(make(theme, []), "08_what_changed_house", 430, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Show(title, when.AddMinutes(9), ResultRows.Build(houseAfter, "New Construction", [], null), afterLabels);
                    });
                    // h: a project with nothing missing that just runs: Check project straight to checking
                    Step(make(theme, []), "09_just_runs_house", 430, dark, p => p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-6)));
                    // GOD-12 item 1: Check again clicked says "Checking…" at once (greyed until Revit takes it); the check ended
                    // says so under the header, "Check done · no result changed" or "… · N rules changed", till the next action (the
                    // time only in the header's line above, "Checked 14:41 · Read …": the Revit spot-check saw it twice)
                    Step(make(theme, []), "09b_clicked_house", 430, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Click();
                        var again = FindAll<Button>(p.View).Where(b => b.IsVisible && b.Content is string).ToList();
                        Check(again.Any(b => (string)b.Content == CheckWords.Waiting && !b.IsEnabled), "09b: the clicked button says Checking… and is greyed");
                        Check(!again.Any(b => (string)b.Content == CheckWords.CheckAgain), "09b: no Check again while the click waits");
                    });
                    foreach (var (name, after, afterLabelsOf) in new[] { ("09c_checked_nothing_changed_house", rows, labels),
                                                                        ("09d_checked_results_changed_house", ResultRows.Build(houseAfter, "New Construction", [], null), afterLabels) })
                        Step(make(theme, []), name, 430, dark, p =>
                        {
                            p.Show(title, when, rows, labels, key: "doc-h");          // by the document's key, as a check is compared
                            p.Click();
                            p.Progress(CheckStage.Reading, when.AddMinutes(9), "doc-h");
                            p.Progress(CheckStage.Checking, when.AddMinutes(9));
                            p.Show(title, when.AddMinutes(9), after, afterLabelsOf, key: "doc-h");
                            // the status line, and the time said once: in the header's line ("Checked 14:41 · Read …")
                            var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            var said = shown.Where(t => t.StartsWith("Check done", StringComparison.Ordinal)).ToList();
                            Check(shown.Count(t => t.Contains("14:41", StringComparison.Ordinal)) == 1, $"{name}: the time is said once ({string.Join(" | ", shown.Where(t => t.Contains("14:41", StringComparison.Ordinal)))})");
                            var line = said.FirstOrDefault();
                            Check(said.Count == 1, $"{name}: the line under the header says the check ended ({string.Join(" | ", said)})");
                            Check(name.Contains("nothing", StringComparison.Ordinal) ? line == "Check done · no result changed"
                                  : line is not null && System.Text.RegularExpressions.Regex.IsMatch(line, @"^Check done · \d+ rules? (changed|left the check)( \(\d+ places\))?( · .*)?$"),
                                  $"{name}: it says what changed ({line})");
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && (string?)(b.Content as string) == CheckWords.CheckAgain && b.IsEnabled),
                                  $"{name}: the button is Check again, usable");
                        });
                    // the error state, and stale
                    Step(make(theme, []), "10_error_house", 430, dark, p => p.Failed(CheckFailures.Of(new WorkerExitedException("exited", 1, ""),
                        CheckWords.CheckerStopped("the worker exited with code 1") + @" (logged to C:\Users\you\AppData\Local\Gordium\trial\results.jsonl)") with { Project = title }));
                    Step(make(theme, []), "11_stale_house", 430, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Stale();
                        NoComplies(p.View, "11 stale");
                        OutOfDate(p.View, "11 stale");
                    });
                    // stale after What changed (its list has "now complies"): every glyph the clock, never green
                    Step(make(theme, []), "12_stale_what_changed_house", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Show(title, when.AddMinutes(9), ResultRows.Build(houseAfter, "New Construction", [], null), afterLabels);
                        p.Stale();
                        NoComplies(p.View, "12 stale after What changed");
                        OutOfDate(p.View, "12 stale after What changed");
                    });
                }
            }
        // what a picture can't show: the wheel over the lists, and a Yes / No click in More facts (Interaction.cs)
        {
            var (_, im, isides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
            Interaction.Wheel(apartment, Labels(apartment), SetupScreen.Build(im, isides, options).Fields);
            Interaction.SetupClicks(im, isides, options, Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment"));
            // Europa's recording (2026-12-02): a dropdown choice at the form's top keeps the rows still; the groups ticked
            Interaction.SetupChoiceAtTop(im, isides, options);
            Interaction.RoomsLaterGoesOn(im, isides, options);
            Interaction.SetupWheelWithGapKept(im, isides, options);
            // #434's ticks start from no group chosen: the redesign's Filled picks R-2, one of the five facts (merge train 10)
            var noGroups = Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment");
            noGroups.Forget(Marks.OccupancyGroups);
            Interaction.GroupTicks(im, isides, options, noGroups);
            // the same ticks by a screen reader's Toggle (GOD-182: Toggles.cs), from no group chosen again
            var noGroupsAgain = Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment");
            noGroupsAgain.Forget(Marks.OccupancyGroups);
            Interaction.GroupTicks(im, isides, options, noGroupsAgain, screenReader: true);
            // a tick and a chip themselves: a screen reader's Toggle is a click (GOD-182)
            Toggles.BothKinds();
            // GOD-208: Setup's own closed dropdowns never answer on a key or a move
            Interaction.ClosedDropdownsNeverAnswer(im, isides, options);
            // GOD-49: a fold inside a topic folds only itself
            Interaction.NestedFoldKeepsTopic(im, isides, options, Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment"));
            // a switch's side pressed by a screen reader or Space as by a click (review of #617: Switches.cs)
            Switches.ScreenReaderToggle();
            // GOD-53: the facts' search never filters in a keystroke, and ends on the latest text (SearchTyping.cs)
            SearchTyping.Run(im, isides, options, answers, () => Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment"));
            // GOD-52: a Yes / No tap in More facts shows at once, the form drawn whole only after the paint (InstantTaps.cs)
            InstantTaps.Run(im, isides, options, answers, () => Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment"));
        }
        // the Gordium tab and Check's badge in each state, light and dark (GOD-30: RibbonRender)
        foreach (var dark in new[] { false, true })
            RibbonRender.Draw(_out, dark, Check);
        File.WriteAllText(Path.Combine(_out, "numbers.tsv"), Numbers.ToString());
        Console.WriteLine(Numbers.ToString());
        Console.WriteLine(Failures == 0 ? "ALL CHECKS OK" : $"{Failures} CHECKS FAILED");
        return Failures == 0 ? 0 : 1;                  // never a count a shell cuts to 8 bits (256 fails read as 0)
    }

    /// <summary>The form as an architect fills it in: the facts a check needs chosen (nothing written: a draft).</summary>
    private static SetupDraft Filled(SetupScreen blank, string tag)
    {
        var draft = new SetupDraft();
        foreach (var f in blank.Fields.Where(f => f.Required && f.Current is null))
        {
            var pick = f.Mark == Marks.Zone ? (tag == "house" ? "R-1b" : tag == "apartment" ? "R-3a" : f.Choices.FirstOrDefault()?.Value)
                : f.Mark == Marks.Use ? (tag == "house" ? "one_family_detached" : tag == "apartment" ? "multiple_family" : f.Choices.FirstOrDefault(c => c.Value.Contains("day_care"))?.Value ?? f.Choices.FirstOrDefault()?.Value)
                : f.Mark == Marks.LotSurveyed ? "No"
                // the five facts (Ben's decision 1 of 2026-12-06): a house is R-3, a two-story building, no sprinklers, new
                : f.Mark == Marks.OccupancyGroups ? (tag == "apartment" ? "R-2" : tag == "house" ? "R-3" : f.Choices.FirstOrDefault()?.Value)
                : f.Mark == Marks.StoriesAboveGradePlane ? "2"
                : f.Mark == Marks.SprinklerSystem ? "None"
                : f.Mark == Marks.ProjectWork ? "New building"
                : f.Kind == FieldKind.YesNo ? "Yes" : null;
            if (pick is not null && f.Kind != FieldKind.StreetPick)
                draft.Choose(f.Mark, pick);
        }
        return draft;
    }

    /// <summary>Scrolls the Setup form to <paramref name="el"/> (its top just below the pane's top).</summary>
    private static void scrollTo(Pane p, FrameworkElement? el)
    {
        if (el is null)
            return;
        var form = FindAll<SetupView>(p.View).Single();
        var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
        scroll.ScrollToVerticalOffset(el.TranslatePoint(new Point(0, 0), form).Y - 8);
    }

    /// <summary>The building checklist's card (plan A1): every line of <see cref="BuildingChecklist.Items"/> drawn once (the
    /// fold opened or not), none of them in More facts too; a line blank shows no answer chosen; "None of the
    /// others" ticked exactly when the statement answers a line, its words saying it is the architect's.</summary>
    private static void ChecklistShown(FrameworkElement view, string what, SetupScreen screen, SetupDraft draft, bool stated)
    {
        var form = FindAll<SetupView>(view).Single();
        var items = BuildingChecklist.Items(screen);
        var card = FindAll<StackPanel>(form).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecklistTag));
        var rows = card is null ? [] : FindAll<DockPanel>(card).Where(d => Equals(d.Tag, SetupView.ChecklistRowTag)).ToList();
        var names = rows.Select(r => System.Windows.Automation.AutomationProperties.GetName(r)).ToList();
        Check(card is { IsVisible: true } && rows.Count == items.Count
              && items.All(i => names.Count(n => n == i.Title + (i.UsesModel(draft) ? BuildingChecklist.TakenFromModel
                                                                  : i.Blank(draft) ? ", blank" : "")) == 1),
              $"{what}: the checklist card draws each of its {items.Count} lines once ({rows.Count} drawn)");
        var blankRows = rows.Where(r => System.Windows.Automation.AutomationProperties.GetName(r).EndsWith(", blank", StringComparison.Ordinal)).ToList();
        Check(blankRows.Count == BuildingChecklist.Blank(items, draft).Count
              && blankRows.All(r => !FindAll<System.Windows.Controls.Primitives.ToggleButton>(r).Any(t => t.IsChecked == true)),
              $"{what}: {blankRows.Count} line(s) blank, none showing an answer");
        var box = card is null ? null : FindAll<CheckBox>(card).SingleOrDefault(c => Equals(c.Tag, SetupView.NoneOfTheOthersTag));
        Check(box is { IsVisible: true } && box.IsChecked == stated
              && FindAll<TextBlock>(card!).Any(t => t.IsVisible && TextOf(t).StartsWith("Your statement:", StringComparison.Ordinal)),
              $"{what}: \"{BuildingChecklist.NoneOfTheOthers}\" {(stated ? "ticked" : "not ticked")}, said to be the architect's statement");
        Check(!SetupSteps.MoreFields(screen).Any(f => BuildingChecklist.Covers(f.Mark)), $"{what}: no checklist line in More facts too");
    }

    /// <summary>The fact rows saying Set (GOD-21: no count line, each row's own Set; its name ends ", set").</summary>
    private static int SetRows(Pane p) => FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)
        && System.Windows.Automation.AutomationProperties.GetName(d).EndsWith(", set", StringComparison.Ordinal));

    /// <summary>Every numbered step of the Setup form is above the fold of a docked pane <paramref name="fold"/> px tall
    /// (UI polish change 1: Ben saw "6 facts to set" and found 4; the other 2 were ~1,100 px down).</summary>
    private static void StepsAboveFold(FrameworkElement view, string what, int fold)
    {
        Settle(view);
        // the form's scroll viewport (the header above it, the sticky footer below): each step's title within it
        var form = FindAll<SetupView>(view).Single();
        var scroll = FindAll<ScrollViewer>(view).First(v => v.Content == form);
        var steps = FindAll<DockPanel>(form).Where(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).ToList();
        var bottom = steps.Count == 0 ? 0 : steps.Max(d => d.TranslatePoint(new Point(0, 22), scroll).Y);
        Check(steps.Count > 0 && bottom <= scroll.ViewportHeight,
              $"{what}: {steps.Count} steps, the last one's title at {bottom:0} px of a {scroll.ViewportHeight:0} px view (pane {fold} px)");
    }

    /// <summary>The calm Setup (docs/decisions/2026-12-07_calm_pane.md): each fact's help sentence is on its title's hover,
    /// never a line under its box, and no ⓘ anywhere (GOD-7: it did nothing when clicked); the code is one line
    /// ("Checks against: … ›"), its card folded under it.</summary>
    private static void HelpInInfoCodeFolded(FrameworkElement view, string what)
    {
        Settle(view);
        var form = FindAll<SetupView>(view).Single();
        var helps = FindAll<TextBlock>(form).Where(t => t.IsVisible && Equals(t.Tag, SetupView.HelpTag)).ToList();
        var steps = FindAll<DockPanel>(form).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag));
        Check(helps.Count > 0 && helps.All(i => i.ToolTip is TextBlock tip && TextOf(tip).Length > 0),
              $"{what}: {helps.Count} facts' help on their titles' hover ({steps} steps)");
        Check(!FindAll<TextBlock>(form).Any(t => t.IsVisible && TextOf(t).Contains('ⓘ', StringComparison.Ordinal)),
              $"{what}: no ⓘ in the form (GOD-7)");
        // GOD-21: the code's card is gone from step 1 (the code books step says the code)
        Check(!FindAll<TextBlock>(form).Any(t => t.IsVisible && TextOf(t).StartsWith("Checks against", StringComparison.Ordinal)),
              $"{what}: no Checks against line on step 1");
    }

    /// <summary>A line's suggestions: step 3's card counts them, never saying the suggestion's words; its page (opened
    /// last, the picture) says them on its Accept's hover (GOD-21's list pages: the card and its page are two screens).</summary>
    private static void SuggestionsOnAccept(Pane p, string title, SetupScreen screen, string what, ChecklistLine line)
    {
        // step 3's NEEDS YOU card (GOD-21's redesign): its plain name and its one line of counts
        p.Setup(title, screen, new SetupDraft(), [SetupPages.RoomsKey]);
        Settle(p.View);
        var form = FindAll<SetupView>(p.View).Single();
        var status = FlatTicks.Applies(line) ? FlatTicks.CardLine(line, null)
            : line.YesNo.Count > 0 || line.Picks.Count > 0 ? ListPages.CardLine(screen, null, line) : RoomsMarks.NeedsLine(line);
        var said = SetupSteps.SuggestsLine(line)!;
        var card = FindAll<DockPanel>(form).FirstOrDefault(d => d.IsVisible && Equals(d.Tag, RoomsStep.NeedsTag)
            && FindAll<TextBlock>(d).Any(t => TextOf(t) == RoomsMarks.PlainName(line)));
        var counted = card is not null && FindAll<TextBlock>(card).Any(t => TextOf(t) == status && !TextOf(t).Contains(said, StringComparison.Ordinal));
        Check(counted, $"{what}: step 3's “{RoomsMarks.PlainName(line)}” card says “{status}”" + (card is null ? " (no card)" : counted ? "" : " (no status line)"));
        // its page: its Accept (in the foot, pinned) and what it rests on
        p.Setup(title, screen, new SetupDraft(), [SetupPages.RoomsKey, RoomsStep.OpenKey(line.Key)]);
        Settle(p.View);
        var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
        if (FlatTicks.Applies(line))
        {
            // a flat tick list (Ben, 2026-12-20): no Accept, one Save (its confirmation first), the pre-ticks said once on top
            Check(!FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as string ?? "").StartsWith("Accept", StringComparison.Ordinal))
                  && (FlatTicks.PreTickLine(line, null) is not { } pre || shown.Contains(pre)),
                  $"{what}: the “{RoomsMarks.PlainName(line)}” page has no Accept, and says Gordium pre-ticked");
            return;
        }
        // a chip page's one Accept counts its chips' suggestions ("Accept 72"); a review or menu page's, "Accept all N"
        var acceptSays = line.YesNo.Count > 0 ? $"Accept {PendingOthers(line)}" : RoomsMarks.AcceptAll(line.Suggestions.Count);
        var all = FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, RoomsStep.AcceptAllTag)
            && b.Content is string c && c == acceptSays);
        Check(all is not null && (line.YesNo.Count > 0 || all.ToolTip is string tip && tip.Contains(said, StringComparison.Ordinal)),
              $"{what}: on the “{RoomsMarks.PlainName(line)}” page, its “{acceptSays}”" + (line.YesNo.Count > 0 ? "" : $" says “{said}”") + (all is null ? " (no Accept)" : ""));
    }

    /// <summary>Gordium's suggestions on a chip page's chips, which its one Accept takes.</summary>
    private static int PendingOthers(ChecklistLine line)
    {
        var shown = TickBoxes.Of(line, null).Boxes.Where(b => b.Pending).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        return line.Suggestions.Count(x => !x.OnType && shown.Contains(x.Element));
    }

    /// <summary>The design pass, screen 2 (Ben, 2026-12-21): a doubted district's field framed in amber, label, picker and
    /// buttons inside; its label whole, never under its source chip (02d3 drew "Zoni" under "…zoning map, not sure").</summary>
    private static void ZoneFramed(Pane p, string what)
    {
        var amber = ((SolidColorBrush)p.View.FindResource(PanelTokens.StatusReview)).Color;
        var frame = FindAll<Border>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ProjectStep.ZoneFrameTag));
        Check(frame is { BorderBrush: SolidColorBrush edge } && edge.Color == amber
              && FindAll<WrapPanel>(frame).Any(w => Equals(w.Tag, ProjectStep.ZoneDoubtTag)) && FindAll<ComboBox>(frame).Any(),
              $"{what}: the district's field framed in amber, its picker and its doubt inside");
        var label = frame is null ? null : FindAll<TextBlock>(frame).FirstOrDefault(t => t.IsVisible && TextOf(t) == SetupSteps.Title(Marks.Zone, ""));
        var chip = frame is null ? null : FindAll<Border>(frame).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, SetupFrame.ChipTag));
        bool Overlaps(FrameworkElement a, FrameworkElement b)
        {
            var ra = a.TransformToAncestor(p.View).TransformBounds(new Rect(a.RenderSize));
            var rb = b.TransformToAncestor(p.View).TransformBounds(new Rect(b.RenderSize));
            return ra.IntersectsWith(rb) && !ra.IsEmpty && Rect.Intersect(ra, rb) is { Width: > 0.5, Height: > 0.5 };
        }
        var whole = label is null ? 0 : MeasureText(label);
        Check(label is not null && label.ActualWidth + 0.5 >= whole && (chip is null || !Overlaps(label, chip)),
              $"{what}: the label \"Zoning district\" whole, its source chip never over it");
    }

    /// <summary>The width <paramref name="t"/>'s words want on one line, in its own font (a copy measured, the tree untouched).</summary>
    private static double MeasureText(TextBlock t)
    {
        var copy = new TextBlock { Text = TextOf(t), FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, FontStyle = t.FontStyle };
        copy.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return copy.DesiredSize.Width;
    }

    /// <summary>A flat tick list's page (Ben, 2026-12-20): every window (or door) asked one row, its tick box as the model and
    /// the draft say (a pre-tick a plain tick, never "suggested"), its mark, size and room; "not answered" on each blank;
    /// the pre-tick line once on top; no menu; nothing written; one Save, the primary.</summary>
    private static void FlatPage(Pane p, string what, SetupScreen screen, SetupDraft draft, ChecklistLine line)
    {
        IReadOnlyList<FlatRow> rows = FlatTicks.Split(line) ? [.. FlatTicks.Lists(FlatTicks.Rows(line, draft)).SelectMany(x => x.Rows)] : FlatTicks.Rows(line, draft);
        var drawn = FindAll<Border>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.FlatRowTag)).ToList();
        if (FlatTicks.Split(line))
        {
            // Escape openings (Ben, 2026-12-21; the design pass, screen 4): two drop-down tick lists, Windows on top and
            // Doors below, each open with its box saying what is ticked, each ending "None of these"
            var lists = FlatTicks.Lists(FlatTicks.Rows(line, draft));
            var names = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, RoomsStep.DropLabelTag)).Select(TextOf).ToList();
            var nones = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.NoneOfTheseTag)).ToList();
            var drops = FindAll<StackPanel>(p.View).Where(s => s.IsVisible && Equals(s.Tag, RoomsStep.DropTag)).ToList();
            var boxSays = drops.Select(s => FindAll<TextBlock>(s).Where(t => Equals(t.Tag, RoomsStep.DropSaysTag)).Select(TextOf).FirstOrDefault()).ToList();
            var boxBlank = drops.Select(s => FindAll<TextBlock>(s).FirstOrDefault(t => Equals(t.Tag, RoomsStep.DropBlankTag))).ToList();
            // the count of rows not answered drawn whole, however many marks are ticked (round 2 of #569: the live page cut it off)
            Check(boxBlank.Zip(lists).All(x => x.First is null ? FlatTicks.ListBlank(x.Second.Rows) is null
                                                               : TextOf(x.First) == FlatTicks.ListBlank(x.Second.Rows) && x.First.ActualWidth + 0.5 >= MeasureText(x.First)),
                  $"{what}: each box's count of rows not answered drawn whole ({string.Join(" / ", boxBlank.Select(b => b is null ? "none" : TextOf(b)))})");
            // in the lists' order (Windows first when there are windows: 05h's apartment asks doors only)
            Check(names.SequenceEqual(lists.Select(x => x.Name)) && names.Count > 0 && (names[0] == FlatTicks.WindowsList) == lists.Any(x => x.Name == FlatTicks.WindowsList)
                  && nones.Count == lists.Count && nones.All(b => FindAll<TextBlock>(b).Any(t => TextOf(t) == FlatTicks.NoneOfThese))
                  && boxSays.SequenceEqual(lists.Select(x => FlatTicks.ListTicked(x.Rows))),
                  $"{what}: two drop-down lists, {string.Join(" then ", names)}, each saying its ticks and ending \"None of these\"");
        }
        Check(drawn.Count == rows.Count && rows.Count == line.YesNo.Count, $"{what}: each one asked a row ({drawn.Count} of {line.YesNo.Count})");
        var labels = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, RoomsStep.FlatLabelTag)).Select(TextOf).ToList();
        Check(labels.SequenceEqual(rows.Select(FlatTicks.Label)), $"{what}: each row its mark, size and room, in the page's order");
        var boxes = FindAll<CheckBox>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.FlatBoxTag)).ToList();
        Check(boxes.Select(b => b.IsChecked == true).SequenceEqual(rows.Select(r => r.Ticked)), $"{what}: each box ticked as its row ({rows.Count(r => r.Ticked)} ticked)");
        var blanks = FindAll<TextBlock>(p.View).Count(t => t.IsVisible && Equals(t.Tag, RoomsStep.BlankTag) && TextOf(t) == FlatTicks.NotAnsweredWord);
        Check(blanks == rows.Count(r => r.Source == FlatSource.NotAnswered), $"{what}: \"not answered\" on each blank ({blanks})");
        var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
        Check(!said.Any(t => t.Contains("suggest", StringComparison.OrdinalIgnoreCase)), $"{what}: no \"suggested\" on the page");
        var pre = FlatTicks.PreTickLine(line, draft);
        Check(pre is null || said.Count(t => t == pre) == 1, $"{what}: the pre-tick line once ({pre})");
        Check(!FindAll<ComboBox>(p.View).Any(c => c.IsVisible), $"{what}: no menu");
        Check(TickBoxes.AllWrites(screen, draft).Count == 0 && ListPages.Writes(screen, draft, line.Key).Count == 0, $"{what}: nothing written before Save");
        var primary = FindAll<Button>(p.View).Where(b => b.IsVisible && Equals(b.Tag, RoomsStep.PageSaveTag)).ToList();
        Check(primary.Count == 1 && primary[0].Content as string == FlatTicks.SaveWord, $"{what}: one Save, in the foot");
    }

    /// <summary>On a form with nothing set, the review colour only on what waits on the architect (Decision 4, Ben
    /// 2026-12-20, reversing UI polish change 8: amber means "waits on you" in setup too): each needed fact's "Needed"
    /// (tagged, beside a step not set), a choice or a pick still to make; never on anything else.</summary>
    private static void NoAmberOnEmptyFields(FrameworkElement view, string what)
    {
        Settle(view);
        var amber = ((SolidColorBrush)view.FindResource(PanelTokens.StatusReview)).Color;
        var shown = FindAll<TextBlock>(view).Where(t => t.IsVisible && t.Foreground is SolidColorBrush b && b.Color == amber).ToList();
        var said = shown.Select(TextOf).ToList();
        Check(shown.All(t => TextOf(t).Contains("Choose", StringComparison.Ordinal) || TextOf(t).Contains("Pick it", StringComparison.Ordinal)
                             || TextOf(t) == SetupSteps.NeededWord && Equals(t.Tag, ProjectStep.NeededTag)),
              $"{what}: amber only on what waits on you ({string.Join(" | ", said)})");
    }

    /// <summary>A stale pane shows no complies colour anywhere: no shape filled or stroked in status.pass.</summary>
    private static void NoComplies(FrameworkElement view, string what)
    {
        Settle(view);
        var pass = ((SolidColorBrush)view.FindResource(PanelTokens.StatusPass)).Color;
        var passGlyph = ((SolidColorBrush)view.FindResource(PanelTokens.StatusPassGlyph)).Color;      // the complies glyph's own ink
        // and the one tree's pass green, as an edge and as words (GOD-12 item 5: a stale pass edge is grey, never green)
        var treePass = ((SolidColorBrush)view.FindResource(PanelTokens.TreePass)).Color;
        var treePassInk = ((SolidColorBrush)view.FindResource(PanelTokens.TreePassInk)).Color;
        bool Green(Brush? b) => b is SolidColorBrush c && (c.Color == pass || c.Color == passGlyph || c.Color == treePass || c.Color == treePassInk);
        // the logo's slate is the brand's, never a verdict's
        static bool InLogo(DependencyObject d)
        {
            for (DependencyObject? x = d; x is not null; x = VisualTreeHelper.GetParent(x))
                if (x is FrameworkElement { Tag: ChapterEntries.LogoTag })
                    return true;
            return false;
        }
        var green = FindAll<System.Windows.Shapes.Shape>(view).Count(s => s.IsVisible && !InLogo(s) && (Green(s.Fill) || Green(s.Stroke)))
                    + FindAll<TextBlock>(view).Count(t => t.IsVisible && !InLogo(t) && Green(t.Foreground));
        Check(green == 0, $"{what}: nothing in a complies colour ({green})");
    }

    /// <summary>The redesign's "Check again / what changed" (GOD-12 item 5 before it), on a pane whose results are out of
    /// date: one banner pinned under the header says the model changed, with one button, Check again (its screen-reader
    /// name why); no "Update" anywhere, no second check button (the header's hidden), and nothing drawn in stripes.</summary>
    private static void OutOfDate(FrameworkElement view, string what)
    {
        Settle(view);
        Check(!FindAll<Button>(view).Any(b => b.IsVisible && ButtonWords(b) == "Update"), $"{what}: no Update button (the redesign: Check again)");
        var strip = FindAll<Border>(view).SingleOrDefault(b => Equals(b.Tag, ResultsView.StaleStripTag));
        Check(strip is { IsVisible: true } && FindAll<TextBlock>(strip).Any(t => TextOf(t).StartsWith("Model changed after ", StringComparison.Ordinal)
                                                                                  || TextOf(t).StartsWith("Results from ", StringComparison.Ordinal)),
              $"{what}: the banner under the header says the results are out of date");
        var again = FindAll<Button>(view).Where(b => b.IsVisible && ButtonWords(b) == CheckWords.CheckAgain).ToList();
        Check(again.Count == 1 && strip is not null && FindAll<Button>(strip).Contains(again[0]),
              $"{what}: one Check again, the banner's ({again.Count})");
        Check(again.All(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Check again: ", StringComparison.Ordinal)),
              $"{what}: Check again's screen-reader name says why");
        // and only the strip says so (the Revit spot-check of GOD-12: a banner under it said it again); its longer
        // words are its tooltip
        var said = FindAll<TextBlock>(view).Where(t => t.IsVisible).Select(TextOf)
            .Where(t => t.Contains("The model changed after this check", StringComparison.Ordinal) || t.StartsWith("These results are from ", StringComparison.Ordinal)).ToList();
        Check(said.Count == 0, $"{what}: one stale notice, the strip ({string.Join(" | ", said)})");
        var striped = FindAll<System.Windows.Shapes.Shape>(view).Count(x => x.IsVisible && (x.Fill is LinearGradientBrush || x.Stroke is LinearGradientBrush));
        Check(striped == 0, $"{what}: nothing drawn in stripes ({striped})");
    }

    /// <summary>A button's words: its text, or its text block's.</summary>
    private static string? ButtonWords(Button b) => b.Content switch
    {
        string w => w,
        TextBlock t => TextOf(t),
        _ => null,
    };

    internal static int Failures;

    /// <summary>The calm pane's checks (docs/decisions/2026-12-07_calm_pane.md) on a pane just shown: the verdict at the
    /// top over every rule, its count line saying the rules to check by hand, the filter buttons saying its counts, a fail
    /// shown at first exactly when something fails (the one tree, 2026-12-14), the code menu folded under Details, no
    /// topics anywhere (GOD-7), the code books listed, and no pass word while anything is open.</summary>
    static void CalmChecks(Pane p, ResultModel rows, string tag, bool failing)
    {
        Settle(p.View);
        var verdict = CalmPane.Verdict(rows, new DateTime(2026, 12, 1, 9, 30, 0));
        var box = FindAll<StackPanel>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.VerdictTag));
        // the verdict ONE line (Ben, 2026-12-20): its title, then its counts, what isn't checked among them, all drawn
        var oneLine = CalmPane.OneLine(verdict, CalmPane.Showing(rows, verdict));
        var drawnLine = box is null ? null : FindAll<TextBlock>(box).FirstOrDefault(t => Equals(t.Tag, ResultsView.VerdictLineTag));
        Check(drawnLine is not null && TextOf(drawnLine) == oneLine && drawnLine.TextWrapping == TextWrapping.Wrap && drawnLine.TextTrimming == TextTrimming.None,
              $"{tag}: the verdict at the top, one line, nothing cut ({(drawnLine is null ? "none" : TextOf(drawnLine))})");
        var work = rows.Views!.Work;
        // GOD-121: every button counts rules, Architect review its rules in review that ask nothing to put in the model
        // (a call, an open question, the code's words to check), Needs input the rest in review, the two adding up
        var buttonCounts = PaneTree.Buttons(work);
        Check(PaneTree.FilterCount(PaneFilter.Review, buttonCounts) == work.ForReview.Count
              && PaneTree.FilterCount(PaneFilter.NeedsInput, buttonCounts) == work.NeedsInput.Count,
              $"{tag}: Needs input and Architect review count their rules ({work.NeedsInput.Count}, {work.ForReview.Count})");
        Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains("check against the code's words", StringComparison.Ordinal)),
              $"{tag}: no section at the foot says the code's words");
        // the one tree (2026-12-14): the filter buttons count what the verdict line counts; a fail is shown at first, its
        // book opened down to it, exactly when something fails
        var counts = PaneTree.Buttons(work);
        var bar = FindAll<DockPanel>(p.View).FirstOrDefault(d => d.IsVisible && Equals(d.Tag, EntryView.FilterBarTag));
        // every button counts rules (GOD-121): its filter's, the verdict line's, the tree's
        Check(bar is not null && PaneTree.Filters.All(f => FindAll<TextBlock>(bar).Any(t => TextOf(t) == PaneTree.ChipWords(f, counts))),
              $"{tag}: the filter buttons say the verdict line's counts ({counts.Short})");
        // the line says each filter's count as its button does (GOD-121: one unit everywhere)
        Check(drawnLine is not null
              // (the first count names rules: "818 rules need input")
              && (work.NeedsInput.Count == 0 || Regex.IsMatch(TextOf(drawnLine), $@"\b{work.NeedsInput.Count} (rules? )?needs? input"))
              && (work.ForReview.Count == 0 || Regex.IsMatch(TextOf(drawnLine), $@"\b{work.ForReview.Count} (rules? )?for architect review"))
              && !TextOf(drawnLine).Contains(" to do", StringComparison.Ordinal),
              $"{tag}: the verdict's line says each filter's rules, the buttons' counts");
        // its hover says the counts are rules, as the buttons count them, never the old parts and results (round 3, F5)
        Check(drawnLine?.ToolTip as string == verdict.Mean && (verdict.Mean is null || !verdict.Mean.Contains("Details", StringComparison.Ordinal)),
              $"{tag}: the verdict line's hover says its counts are rules ({drawnLine?.ToolTip})");
        // a fail shown at first exactly when something fails: the numbered letter's items (the Fail filter's list)
        var shownList = FindAll<ListBox>(p.View).First(l => l.IsVisible);
        var failRows = Results(shownList).Count(r => r.Status == RowStatus.Fail) + shownList.Items.OfType<FailItemItem>().Count();
        Check(failRows > 0 == failing, $"{tag}: a fail shown at first exactly when something fails ({failing}, {failRows})");
        Check(shownList.Items.OfType<FailItemItem>().Count() == FailLetter.Of(rows.Views!).Count,
              $"{tag}: every failing rule numbered in the letter ({FailLetter.Of(rows.Views!).Count})");
        Check(!FindAll<ComboBox>(p.View).Any(c => c.IsVisible && Equals(c.Tag, ResultsView.CodeMenuTag)), $"{tag}: the code menu folded under Details");
        Check(!FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, EntryView.TopicTag)), $"{tag}: no topics (GOD-7: by code book)");
        var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
        var books = list.Items.OfType<CodeNodeItem>().Where(i => i.Entry.Depth == 0).Select(i => i.Entry.Node.Title).ToList();
        // under the filter a check opens on: All, every book its line; Fail (when anything fails), the letter alone, each
        // book holding no fail said in a grey line (a filter never hides a book silently)
        var opensOn = PaneTree.OpensOn(rows.Views!);
        var tally = PaneTree.Count(rows.Views!);
        if (opensOn == PaneFilter.All)
            Check(books.Count > 0 && books.SequenceEqual(rows.Views!.Code.Select(c => c.Title)),
                  $"{tag}: each code book its one line, in the code's order, under All ({string.Join(" | ", books)})");
        else
        {
            var hiddenBooks = list.Items.OfType<HiddenBookItem>().Select(h => h.Entry.Book).ToList();
            var wantHidden = rows.Views!.Code.Where(c => !tally.Holds(c, RowStatus.Fail) || c.Greyed).Select(c => FailLetter.BookName(c.Title)).ToList();
            Check(books.Count == 0 && hiddenBooks.SequenceEqual(wantHidden),
                  $"{tag}: under {opensOn} the letter alone, a grey line for each book with no fail ({string.Join(" | ", hiddenBooks)})");
        }
        var inOthers = CalmPane.BookOf(rows.Views!).Where(b => b.Value == ResultViews.Unplaced).Select(b => b.Key).ToList();
        // no row in a catch-all of no book: every line is in its code book (the coordinator's final pass, 2026-12-08)
        Check(inOthers.Count == 0, $"{tag}: every line in its own code book, none in {ResultViews.Unplaced} ({string.Join(", ", inOthers.Take(5))})");
        if (verdict.Title != CalmPane.ComplyTitle)
            foreach (var w in CalmPane.PassWords)
                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && t.Tag is null && TextOf(t).StartsWith(w, StringComparison.Ordinal)),
                      $"{tag}: no line opens on \"{w}\" while anything is open");
    }

    /// <summary>Each clause drawn says its own state with one glyph (never two), and a clause that fails or needs
    /// review never wears the complies glyph (never a false pass).</summary>
    private static void ClausesSayTheirState(FrameworkElement view, string what)
    {
        Settle(view);
        var lines = FindAll<FrameworkElement>(view).Where(e => e.IsVisible && Equals(e.Tag, ChapterEntries.ClauseTag)).ToList();
        var two = lines.Count(l => FindAll<Viewbox>(l).Count() != 1);
        var kinder = lines.Count(l => l.DataContext is ClauseItem c && c.Entry.Clause.State is ClauseState.Fails or ClauseState.Review
                                      && FindAll<Viewbox>(l).Any(g => System.Windows.Automation.AutomationProperties.GetName(g) == StatusLook.Word(PanelStatus.Complies)));
        Check(two == 0 && kinder == 0, $"{what}: {lines.Count} clauses, each one glyph ({two} not), none that fails or needs review drawn as complying ({kinder})");
    }

    /// <summary>Scrolls the pane's list so the first item <paramref name="which"/> picks is at the top.</summary>
    private static void ScrollToItem(FrameworkElement view, Func<object, bool> which)
    {
        Settle(view);
        var list = FindAll<ListBox>(view).First();
        var at = Enumerable.Range(0, list.Items.Count).FirstOrDefault(i => which(list.Items[i]), -1);
        if (at < 0)
            return;
        var sv = FindAll<ScrollViewer>(list).First();
        list.ScrollIntoView(list.Items[at]);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(at) is FrameworkElement box)
            sv.ScrollToVerticalOffset(sv.VerticalOffset + box.TranslatePoint(new Point(0, 0), sv).Y - 8);
        Settle(view);
    }


    internal static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok)
            Failures++;
    }

    private static void Step(Pane pane, string name, int height, bool dark, Action<Pane> act, int width = 340)
    {
        // a local run of some steps only (GORDIUM_RENDERS_ONLY: their names' starts, comma-separated); CI runs them all
        if (Environment.GetEnvironmentVariable("GORDIUM_RENDERS_ONLY") is { Length: > 0 } only
            && !only.Split(',').Any(o => name.StartsWith(o.Trim(), StringComparison.Ordinal)))
            return;
        var window = new Window
        {
            Content = pane.View, Width = width, Height = height, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        act(pane);
        Settle(pane.View);
        var file = $"{name}_built{(height == 430 ? "" : "_" + height)}{(dark ? "_dark" : "")}.png";
        Toggles.EveryOnePressesAsClick(pane.View, file);      // GOD-182: every tick and chip on this screen
        Render(pane.View, Path.Combine(_out, file));
        // an open drop-down (step 3's lists, GOD-21) is its own window: drawn to its own picture beside the pane's
        foreach (var (popup, i) in FindAll<System.Windows.Controls.Primitives.Popup>(pane.View).Where(x => x.IsOpen && x.Child is FrameworkElement).Select((x, i) => (x, i)))
            Render((FrameworkElement)popup.Child, Path.Combine(_out, file.Replace(".png", $"_dropdown{(i == 0 ? "" : i + 1)}.png", StringComparison.Ordinal)));
        var (words, buttons) = Measure(pane.View);
        var welcome = FindAll<TextBlock>(pane.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.WelcomeTitle);
        Check(welcome == name is "01_welcome" or "09_just_runs_house", $"{file}: the welcome {(welcome ? "shows" : "doesn't show")} (only before the first results, never over them)");
        var (shown, total, cards) = pane.Cards;
        Numbers.AppendLine($"{name}\t{(dark ? "dark" : "light")}\t{height}\t{words}\t{buttons}\t{shown}\t{total}\t{cards}");
        Console.WriteLine($"{file}: {words} words, {buttons} buttons, fixes {shown}/{total} of {cards} cause cards");
        window.Close();
    }

    /// <summary>Whether <paramref name="hit"/> is <paramref name="target"/> or drawn inside it.</summary>
    private static bool Within(DependencyObject hit, DependencyObject target)
    {
        for (DependencyObject? d = hit; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, target))
                return true;
        return false;
    }

    /// <summary>Screen 1 as Ben approved it in his live walkthrough (2026-12-19): the sprinklers and the work as two
    /// labelled rows, the work New | Existing with nothing pressed; the stories box as wide as a number field; the group
    /// ticks' words at the box's left in regular type; a suggestion's source chip beside its Accept.</summary>
    private static void ScreenOneAsApproved(FrameworkElement view)
    {
        var said = FindAll<TextBlock>(view).Where(t => t.IsVisible).Select(TextOf).ToList();
        Check(said.Contains(SetupSteps.SprinklersLabel) && said.Contains(SetupSteps.ProjectWorkLabel) && !said.Contains("Sprinklers and new or existing"),
              "02j: Sprinklers and New or existing work, each its own label");
        var work = FindAll<System.Windows.Controls.Primitives.ToggleButton>(view)
            .Where(t => t.IsVisible && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith(SetupSteps.ProjectWorkLabel + ":", StringComparison.Ordinal)).ToList();
        Check(work.Select(t => t.Content as string).SequenceEqual(["New", "Existing"]) && work.All(t => t.IsChecked != true),
              $"02j: the work is New | Existing, nothing pressed until clicked ({string.Join(" | ", work.Select(t => $"{t.Content}={t.IsChecked}"))})");
        Check(!FindAll<ComboBox>(view).Any(c => c.IsVisible && System.Windows.Automation.AutomationProperties.GetName(c) == SetupSteps.Title(Marks.ProjectWork, "")),
              "02j: no dropdown for the work");
        var stories = FindAll<TextBox>(view).SingleOrDefault(t => t.IsVisible && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
        Check(stories is { ActualWidth: >= 89 }, $"02j: the stories box reads as a number field ({stories?.ActualWidth:0} px wide)");
        var ticks = FindAll<System.Windows.Controls.Primitives.ToggleButton>(view).Single(t => t.IsVisible && Equals(t.Tag, SetupView.GroupsTag));
        var words = FindAll<TextBlock>(ticks).First(t => t.IsVisible && TextOf(t) != "▾");
        var left = words.TranslatePoint(new Point(0, 0), ticks).X;
        Check(left <= ticks.Padding.Left + 2 && words.FontStyle == FontStyles.Normal,
              $"02j: the group ticks' words at the box's left ({left:0} px in), regular, as a dropdown's");
        var chip = FindAll<WrapPanel>(view).Where(w => w.IsVisible && Equals(w.Tag, SetupView.SuggestionTag))
            .SelectMany(w => FindAll<Border>(w)).FirstOrDefault(b => Equals(b.Tag, SetupFrame.ChipTag));
        Check(chip is not null && FindAll<TextBlock>(chip).Any(t => TextOf(t) == SetupSources.Use),
              "02j: the suggestion says where it comes from (From the use) beside its Accept");
    }

    /// <summary>The address box keeps its minimum width and its "Address of the lot" hint stays on one line, never
    /// broken letter by letter (GOD-21: screen 1 is the first thing an architect sees); Look up beside the box when it
    /// fits (<paramref name="oneLine"/>), under it in a narrow pane.</summary>
    private static void AddressFits(FrameworkElement view, string name, bool oneLine)
    {
        var box = FindAll<TextBox>(view).Single(t => Equals(t.Tag, SetupView.AddressTag));
        var look = FindAll<Button>(view).First(b => b.IsVisible && b.Content is "Look up");
        var hint = FindAll<TextBlock>(view).First(t => t.IsVisible && TextOf(t) == "Address of the lot");
        var lineHeight = hint.FontSize * hint.FontFamily.LineSpacing;
        // the box whole inside the pane (a squeezed row clips it past the edge, its MinWidth still reported): review of the fix
        var right = box.TranslatePoint(new Point(box.ActualWidth, 0), view).X;
        Check(box.ActualWidth >= ProjectStep.AddressMinWidth - 1 && right <= view.ActualWidth,
              $"{name}: the address box {box.ActualWidth:0} px wide (at least {ProjectStep.AddressMinWidth:0}), its right edge at {right:0} of {view.ActualWidth:0} px");
        // one line: under two lines' height (CI: one Caption line is 22 px tall, its line spacing over 1.5 of the size)
        Check(hint.TextWrapping == TextWrapping.NoWrap && hint.ActualHeight < lineHeight * 1.9,
              $"{name}: the hint on one line, never broken letter by letter ({hint.ActualHeight:0} px)");
        var lookAt = look.TranslatePoint(new Point(0, 0), view);
        var below = lookAt.Y >= box.TranslatePoint(new Point(0, box.ActualHeight), view).Y;
        var beside = lookAt.X >= right;            // never over the box (a squeezed box at its MinWidth runs under Look up)
        Check(oneLine ? beside && !below : below, $"{name}: Look up {(oneLine ? "beside" : "under")} the address box, never over it");
    }

    /// <summary>The dispatcher run for <paramref name="time"/>, its timers ticking as in the pane.</summary>
    internal static void Wait(TimeSpan time)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var stop = new System.Windows.Threading.DispatcherTimer(time, System.Windows.Threading.DispatcherPriority.Send,
                                                                (_, _) => frame.Continue = false, System.Windows.Threading.Dispatcher.CurrentDispatcher);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        stop.Stop();
    }

    internal static void Settle(FrameworkElement v)
    {
        for (var i = 0; i < 3; i++)
        {
            v.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>Scrolls the pane's list to the questions card's foot (its scope note and Save): the list draws only
    /// what is on screen, and a card of many questions puts its foot below the fold.</summary>
    private static void ToAnswerFoot(FrameworkElement view)
    {
        Settle(view);
        foreach (var list in FindAll<ListBox>(view).Where(l => l.IsVisible))
            if (list.Items.OfType<AnswerFootItem>().FirstOrDefault() is { } foot)
            {
                list.ScrollIntoView(foot);
                Settle(view);
                return;
            }
    }

    /// <summary>Scrolls the pane's list so its "Fix these first" entry is at the top.</summary>
    private static void ScrollToCards(FrameworkElement view)
    {
        Settle(view);
        var list = FindAll<ListBox>(view).FirstOrDefault();
        if (list is null)
            return;
        var at = Enumerable.Range(0, list.Items.Count).FirstOrDefault(i => list.Items[i].GetType().Name is "CausesItem");
        if (at <= 0)
            return;
        var sv = FindAll<ScrollViewer>(list).First();
        list.ScrollIntoView(list.Items[at]);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(at - 1) is FrameworkElement box)
            sv.ScrollToVerticalOffset(sv.VerticalOffset + box.TranslatePoint(new Point(0, 0), sv).Y);
        list.UpdateLayout();
    }

    /// <summary>The words an architect sees on screen (every visible text inside the pane's frame) and the buttons.</summary>
    internal static (int Words, int Buttons) Measure(FrameworkElement view)
    {
        var frame = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
        bool OnScreen(FrameworkElement e)
        {
            if (!e.IsVisible || e.ActualHeight < 1)
                return false;
            try
            {
                var r = e.TransformToAncestor(view).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                // clipped by a scroll viewer: count only what its viewport shows
                for (DependencyObject? p = VisualTreeHelper.GetParent(e); p is not null && p != view; p = VisualTreeHelper.GetParent(p))
                    if (p is ScrollContentPresenter sp)
                        r.Intersect(sp.TransformToAncestor(view).TransformBounds(new Rect(0, 0, sp.ActualWidth, sp.ActualHeight)));
                return !r.IsEmpty && r.Height >= 4 && r.IntersectsWith(frame);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
        var words = FindAll<TextBlock>(view).Where(OnScreen).Sum(t => Regex.Matches(TextOf(t), @"\S+").Count);
        var buttons = FindAll<System.Windows.Controls.Primitives.ButtonBase>(view).Count(b => OnScreen(b) && b is not CheckBox);
        return (words, buttons);
    }

    private static string TextOf(TextBlock t) =>
        t.Text is { Length: > 0 } x ? x : new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text;

    // a question of the questions card, by the pane's own rule (a "mark" ask is a project question only with a facts. or
    // building. field; review after #202: a door's field-less mark, or rooms[].function, is a per-element mark)
    private static bool Asked(System.Text.Json.Nodes.JsonNode? ask) =>
        ResultViews.KindOf((string?)ask!["kind"], (string?)ask["field"]) == FixKind.Answer;

    /// <summary>The answer with its place's zoning not checked (the host turned it off, as the checker's code_books item
    /// says it: code_not_checked, its own line "Zoning: not checked"), for the counts that name a book not checked.</summary>
    internal static CheckResult LoadZoningOff(string path)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))!;
        var view = node["result"]!["view"]!;
        // zoning turned off, the check runs the state law alone (check.py: _check_state_law), so no zoning result is in
        // the answer beside the book's own line (review of #723: the render had both, a screen no real check draws)
        var items = view["items"]!.AsArray();
        var zoning = items.Where(i => i!["law_key"] is null).Select(i => (string)i!["id"]!).ToHashSet();
        foreach (var i in items.Where(i => zoning.Contains((string)i!["id"]!)).ToList())
            items.Remove(i);
        var groups = view["groups"]!.AsArray();
        foreach (var g in groups.ToList())
        {
            var ids = g!["items"]!.AsArray();
            foreach (var id in ids.Where(x => zoning.Contains((string)x!)).ToList())
                ids.Remove(id);
            if (ids.Count == 0 && (string?)g["key"] != "not_checked")
                groups.Remove(g);
        }
        view["items"]!.AsArray().Add(new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = "code_books.zoning", ["rule"] = null, ["name"] = ZoningSwitch.NotChecked, ["group"] = "code_books",   // the checker's own (code_books._item), listed under not_checked
            ["status"] = "not_checked", ["mark"] = "–", ["proposed"] = "", ["required"] = "", ["margin"] = "", ["sign"] = "",
            ["objects"] = new System.Text.Json.Nodes.JsonArray(), ["code_not_checked"] = true,
            // the checker's own words (code_books.ZONING_OFF_WHY): what a real zoning-off check says
            ["reason"] = "Gordium doesn't check zoning for now: this check covers the building codes only, so the design "
                         + "isn't said to comply with zoning. Review zoning against the local zoning code yourself",
            ["code_book"] = "zoning",
            ["detail"] = new System.Text.Json.Nodes.JsonObject
            {
                ["line"] = "", ["quotes"] = new System.Text.Json.Nodes.JsonArray(), ["citation"] = "",
                ["links"] = new System.Text.Json.Nodes.JsonArray(),
            },
        });
        view["groups"]!.AsArray().First(g => g!["key"]!.GetValue<string>() == "not_checked")!["items"]!.AsArray().Add("code_books.zoning");
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(JsonDocument.Parse(node["result"]!.ToJsonString()).RootElement, About)])!;
    }

    internal static CheckResult LoadSaying(string path)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))!;
        var items = node["result"]!["view"]!["items"]!.AsArray();
        var picked = items.Where(i => (string?)i!["in_code"]?["chapter"] == "10"
                                      && ((string?)i!["in_code"]?["document"])?.StartsWith("2025 Building Code", StringComparison.Ordinal) == true
                                      && i!["asks"] is System.Text.Json.Nodes.JsonArray a && !a.Any(Asked)).Take(2)
                          .Concat(items.Where(i => (string?)i!["in_code"]?["chapter"] == "10"
                                                   && ((string?)i!["in_code"]?["document"])?.StartsWith("2025 Building Code", StringComparison.Ordinal) == true
                                                   && i!["asks"] is System.Text.Json.Nodes.JsonArray a && a.Any(Asked)).Take(1));
        foreach (var i in picked)
            i!["reason"] = "the building holds another occupancy: this rulebook's rules are " + ResultViews.DraftedFor + ", so a person checks";
        var doc = JsonDocument.Parse(node.ToJsonString());
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About)])!;
    }

    /// <summary>The answer with its first result in a set <paramref name="set"/> takes made to fail (its words say so): what the
    /// line for a fail in a set turned off looks like (the apartment's real answer has no fail).</summary>
    internal static CheckResult LoadFailing(string path, Func<string?, bool> set)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))!;
        var groups = node["result"]!["view"]!["groups"]!.AsArray();
        // a result of the set whose line holds others too (a line is never left with none)
        var shared = groups.SelectMany(g => g!["lines"] is System.Text.Json.Nodes.JsonArray ls ? ls : [])
                           .Where(l => l!["items"]!.AsArray().Count > 1).SelectMany(l => l!["items"]!.AsArray()).Select(i => (string)i!).ToHashSet();
        var item = node["result"]!["view"]!["items"]!.AsArray().First(i => set((string?)i!["check_set"]) && shared.Contains((string)i!["id"]!))!;
        item["status"] = "does_not_comply";
        item["reason"] = "made to fail for this picture: the line for a fail in a set turned off";
        var id = (string)item["id"]!;
        foreach (var g in groups)
        {
            if (g!["items"] is System.Text.Json.Nodes.JsonArray ids)
                for (var k = ids.Count - 1; k >= 0; k--)
                    if ((string?)ids[k] == id)
                        ids.RemoveAt(k);
            if (g["lines"] is System.Text.Json.Nodes.JsonArray lines)
                foreach (var l in lines)
                    if (l!["items"] is System.Text.Json.Nodes.JsonArray li)
                        for (var k = li.Count - 1; k >= 0; k--)
                            if ((string?)li[k] == id)
                                li.RemoveAt(k);
        }
        groups.Insert(0, new System.Text.Json.Nodes.JsonObject
        {
            ["key"] = "fails", ["title"] = "Does not comply", ["count"] = 1, ["folded"] = false,
            ["items"] = new System.Text.Json.Nodes.JsonArray(id),
        });
        node["result"]!["view"]!["state"] = "does_not_comply";
        var doc = JsonDocument.Parse(node.ToJsonString());
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(doc.RootElement.GetProperty("result").Clone(), About)])!;
    }

    private const string BuildingCode = "new_york/new_york_state_building";
    private const string ResidentialCode = "new_york/new_york_state";

    /// <summary>The Building Code's rules (each once) and its other results (no rule) in an answer that aren't in
    /// <paramref name="held"/> (the check before, the law held), from its items' own <c>law_key</c> and <c>rule</c> (scene
    /// 46g's count, apart from the pane's reading of them).</summary>
    private static (int Rules, int Others) LawCounts(CheckResult answer, CheckResult held)
    {
        var heldIds = held.Items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var mine = answer.Items.Where(i => !heldIds.Contains(i.Id)).Where(i => i.Raw.TryGetProperty("law_key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == BuildingCode)
                         .Select(i => i.Raw.TryGetProperty("rule", out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } s && s != "—" ? s : null)
                         .ToList();
        return (mine.OfType<string>().Distinct(StringComparer.Ordinal).Count(), mine.Count(r => r is null));
    }

    /// <summary>The answer at <paramref name="path"/> as if each law of <paramref name="laws"/> waited on the rooms (GOD-31's
    /// renders of the line under the verdict): its results taken out and a "waiting" line in their place with the fields
    /// that line reads as design_checker/egress.py's _waiting_item gives them (no rule: "—", which the pane reads as none; status
    /// not checked; law_key; law, the results title;
    /// waiting "no rooms drawn yet"; a second law's id made its own by its key, "egress.waiting#&lt;key&gt;"), each book said
    /// ran. Not a whole waiting answer: the line sits in the not-checked group (the checker gives the law its own), its
    /// reason is short, and where both laws run (the governing code undecided) the checker's "which code governs" review
    /// line is left out (a law whose rules weren't used, <paramref name="down"/> given, keeps its own in its group, as the
    /// worker sends it); the summaries keep the answer's own words. None of these is read by the coverage line.</summary>
    private static CheckResult LawsWaiting(string path, string[] laws, string? down = null)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))!.AsObject();
        var view = root["result"]!["view"]!.AsObject();
        var items = view["items"]!.AsArray();
        // a law whose rules weren't used keeps its "which code governs" line, as the worker sends it (egress.py: its scope
        // items whatever its rules' problems; #699 round 3), in its own law's group as the worker puts it
        bool Kept(System.Text.Json.Nodes.JsonNode? i) => down is not null && i?["id"]?.GetValue<string>() is { } id && id.StartsWith("egress.code_scope", StringComparison.Ordinal);
        bool Gone(System.Text.Json.Nodes.JsonNode? i) => i?["law_key"]?.GetValue<string>() is { } k && laws.Contains(k) && !Kept(i);
        var kept = items.Where(Kept).Where(i => i?["law_key"]?.GetValue<string>() is { } k && laws.Contains(k))
                        .Select(i => i!["id"]!.GetValue<string>()).ToList();
        var gone = items.Where(Gone).Select(i => i!["id"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        foreach (var i in items.Where(Gone).ToList())
            items.Remove(i);
        var groups = view["groups"]!.AsArray();
        foreach (var g in groups.Where(g => laws.Contains(g!["key"]!.GetValue<string>().Split(':')[0])
                                            && !g!["items"]!.AsArray().Any(x => kept.Contains(x!.GetValue<string>()))).ToList())
            groups.Remove(g);
        foreach (var g in groups)
        {
            var ids = g!["items"]!.AsArray();
            foreach (var x in ids.Where(x => gone.Contains(x!.GetValue<string>())).ToList())
                ids.Remove(x);
        }
        var notChecked = groups.First(g => g!["key"]!.GetValue<string>() == "not_checked")!["items"]!.AsArray();
        for (var n = 0; n < laws.Length; n++)
        {
            var id = (down is null ? "egress.waiting" : "egress.rules") + (n == 0 ? "" : "#" + laws[n]);
            var line = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = id, ["rule"] = "—", ["name"] = down is null ? "Egress: waiting, no rooms drawn yet"
                           : down.Contains("re-validated", StringComparison.Ordinal) ? "Egress rules: being re-validated" : "Egress rules: restart to use them",
                ["group"] = "not_checked",
                ["status"] = down is null ? "not_checked" : "needs_review", ["mark"] = "–", ["proposed"] = "", ["required"] = "", ["margin"] = "", ["sign"] = "",
                ["objects"] = new System.Text.Json.Nodes.JsonArray(), ["law_key"] = laws[n],
                ["law"] = laws[n] == BuildingCode ? "Egress (NY State Building Code 2025)" : "Egress (NY State Residential Code 2025)",
                ["law_short"] = "Egress",
                ["reason"] = down is null ? "Escape windows, stairs and the exit door are checked once the rooms are drawn. Until then this is not a pass"
                                          : down + ". None of the Building Code rules was used in this check, so review this law for now",
                ["detail"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["line"] = "", ["quotes"] = new System.Text.Json.Nodes.JsonArray(), ["citation"] = "",
                    ["links"] = new System.Text.Json.Nodes.JsonArray(),
                },
            };
            // a law waiting on the rooms says so in its waiting words; one whose rules weren't used, in its down words
            line[down is null ? "waiting" : "down"] = down ?? "no rooms drawn yet";
            items.Add(line);
            notChecked.Add(id);
        }
        foreach (var b in view["code_books"]!.AsArray())
            if (laws.Contains(b!["key"]!.GetValue<string>()))
                b!["ran"] = true;
        foreach (var s in view["sections"]!.AsArray())
            if (down is null && laws.Contains(s!["key"]!.GetValue<string>()))
                s!["state"] = "waiting";
        view["state"] = "needs_review";
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(JsonDocument.Parse(root["result"]!.ToJsonString()).RootElement, About)])!;
    }

    internal static CheckResult Load(string path)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(doc.RootElement.GetProperty("result"), About)])!;
    }

    /// <summary>What Revit would say of each element of a test building (GOD-17: its type, how many of that type the
    /// building holds, its level), from its request (test_data/test_sites/new_york/ithaca_city/&lt;folder&gt;): a door's,
    /// window's or stair's type is its name without its mark ("Single-Flush: 36\" x 84\" (D01)" is of
    /// "Single-Flush: 36\" x 84\""), its level its own (a door's), its room's (a window's), the level at its foot (a
    /// stair's), as Revit reads them. Empty when the request isn't found.</summary>
    internal static Dictionary<string, ElementFacts> FactsOf(string folder)
    {
        var facts = new Dictionary<string, ElementFacts>(StringComparer.Ordinal);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "test_data")))
            dir = dir.Parent;
        var path = dir is null ? null : Path.Combine(dir.FullName, "test_data", "test_sites", "new_york", "ithaca_city", folder, "revit_check_site_request.json");
        if (path is null || !File.Exists(path))
            return facts;
        var inside = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8)).RootElement.GetProperty("interior");
        IEnumerable<JsonElement> All(string key) => inside.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];
        string? S(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var levels = All("levels").Select(l => (Id: S(l, "id"), Name: S(l, "name"), At: l.TryGetProperty("elevation", out var z) ? z.GetDouble() : 0)).ToList();
        string? LevelName(string? id) => levels.FirstOrDefault(l => l.Id == id).Name;
        var roomLevel = All("rooms").Where(r => S(r, "id") is not null).ToDictionary(r => S(r, "id")!, r => LevelName(S(r, "level")));
        var elements = new List<(string Id, string Type, string? Level)>();
        static string TypeOf(string name) => Regex.Replace(name, @"\s*\([^()]*\)$", "");
        foreach (var d in All("doors"))
            if (S(d, "id") is { } id && S(d, "name") is { } name)
                elements.Add((id, TypeOf(name), LevelName(S(d, "level"))));
        foreach (var w in All("openings"))
            if (S(w, "id") is { } id && S(w, "name") is { } name)
                elements.Add((id, TypeOf(name), S(w, "room") is { } room && roomLevel.TryGetValue(room, out var at) ? at : null));
        foreach (var st in All("stairs"))
            if (S(st, "id") is { } id && S(st, "name") is { } name)
            {
                var foot = st.TryGetProperty("bottom_elevation", out var b) ? b.GetDouble() : 0;
                elements.Add((id, TypeOf(name), levels.Where(l => l.At <= foot + 0.01).OrderByDescending(l => l.At).FirstOrDefault().Name));
            }
        var counts = elements.GroupBy(e => e.Type).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (id, type, level) in elements)
        {
            var f = new ElementFacts("type:" + type, type, counts[type], level);
            facts[id] = f;                                     // by its own UniqueId, as Revit's are (ElementFacts.UidOf)
        }
        foreach (var (id, level) in roomLevel)
            facts.TryAdd(id, new ElementFacts(null, null, 0, level));
        return facts;
    }

    /// <summary>Each element a name, as the answer gives it (what Revit would label it).</summary>
    internal static Dictionary<string, string> Labels(CheckResult r)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var i in r.Items)
        {
            var raw = i.Raw;
            if (raw.TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                && p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !id.GetString()!.Contains(' '))
                labels.TryAdd(id.GetString()!, n.GetString()!.Split(" › ")[^1]);
            if (raw.TryGetProperty("causes", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var c in cs.EnumerateArray())
                    if (c.TryGetProperty("rooms", out var rs) && rs.ValueKind == JsonValueKind.Array)
                        foreach (var room in rs.EnumerateArray())
                            labels[room.GetProperty("id").GetString()!] = room.GetProperty("name").GetString()!;
            if (raw.TryGetProperty("objects", out var os) && os.ValueKind == JsonValueKind.Array)
                foreach (var o in os.EnumerateArray())
                    labels.TryAdd(o.GetString()!, i.Name == "Lot coverage" ? "Building: House" : "Lot line " + (labels.Count + 1));
        }
        return labels;
    }

    /// <summary>The colour drawn at a point of an element, read off the pane's own pixels.</summary>
    internal static Color PixelAt(FrameworkElement root, FrameworkElement e, Point at)
    {
        root.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var pt = e.TranslatePoint(at, root);
        var px = new byte[4];
        bmp.CopyPixels(new Int32Rect(Math.Clamp((int)pt.X, 0, bmp.PixelWidth - 1), Math.Clamp((int)pt.Y, 0, bmp.PixelHeight - 1), 1, 1), px, 4, 0);
        return Color.FromRgb(px[2], px[1], px[0]);
    }

    private static string Seen(FrameworkElement root, FrameworkElement e, Point at) => PixelAt(root, e, at).ToString();

    /// <summary>Whether the pixel drawn is the status's token (within 6 a channel) and of its hue: red, amber, blue or
    /// green, never a grey (the coordinator's check of 2026-12-14: the first build drew every status a grey).</summary>
    internal static bool Coloured(FrameworkElement root, FrameworkElement e, Point at, string token, RowStatus status, out Color got)
    {
        got = PixelAt(root, e, at);
        var want = ((SolidColorBrush)e.FindResource(token)).Color;
        bool Near(byte a, byte b) => Math.Abs(a - b) <= 6;
        var (r, g, b) = ((int)got.R, (int)got.G, (int)got.B);
        var hue = status switch
        {
            RowStatus.Fail => r > g + 60 && r > b + 60,
            RowStatus.NeedsYou => r > b + 80 && g > b + 40,
            RowStatus.ByHand => b > r + 60 && b > g + 20,
            RowStatus.Pass => g > r + 50 && g > b + 30,
            _ => false,
        };
        return Near(got.R, want.R) && Near(got.G, want.G) && Near(got.B, want.B) && hue;
    }

    /// <summary>Every result the list shows, its own row or folded in an issue group (GOD-17: a group's results are listed
    /// under it once it is opened), each with its status in the tree and its verdict.</summary>
    /// <summary>Whether a result may be listed under <paramref name="f"/> (GOD-121): a fail, a place of one of the filter's
    /// rules (<see cref="PaneTree.FilterRules"/>), or a place of a failing rule (its places in review asking the filter's job).</summary>
    internal static bool Listed(ResultViewsModel views, PaneFilter f, string id, RowStatus? status)
    {
        if (status == RowStatus.Fail || PaneTree.FilterRules(f, views.Work) is not { } rules)
            return true;
        IEnumerable<ResultRow> Under(CodeNode n) => n.Rows.Concat(n.Children.SelectMany(Under));
        var rule = views.Code.SelectMany(Under).Concat(views.Work.ByHandPlaces.Values.SelectMany(x => x)).FirstOrDefault(r => r.Id == id)?.RuleKey;
        return rule is not null && (rules.Contains(rule) || views.Work.Fails.Contains(rule));
    }

    internal static IEnumerable<(string Id, RowStatus? Status, Verdict Verdict)> Results(ListBox list) =>
        list.Items.OfType<RowItem>().Select(r => (r.Row.Row.Id, r.Mark?.Status, r.Row.Row.Verdict))
            .Concat(list.Items.OfType<IssueGroupItem>().Where(g => !g.Entry.Open)
                        .SelectMany(g => g.Entry.Group.Rows.Select(r => (r.Id, (RowStatus?)g.Entry.Group.Status, r.Verdict))));

    /// <summary>The first failing line the list shows: a fail's row, or a group of fails (GOD-17), whichever is first.</summary>
    internal static object? FirstFail(ListBox list) =>
        list.Items.Cast<object>().FirstOrDefault(i => i is RowItem { Mark.Status: RowStatus.Fail } || i is IssueGroupItem { Entry.Group.Status: RowStatus.Fail }
                                                      || i is FailItemItem);

    /// <summary>The words drawn above the first failing row (the verdict, the buttons, the lines down to it): how much an
    /// architect reads before the first fail.</summary>
    internal static int WordsBeforeFirstFail(Pane p)
    {
        Settle(p.View);
        var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
        var fail = FirstFail(list);
        if (fail is null || list.ItemContainerGenerator.ContainerFromItem(fail) is not FrameworkElement box)
            return -1;
        var top = box.TranslatePoint(new Point(0, 0), p.View).Y;
        return FindAll<TextBlock>(p.View).Where(t => t.IsVisible && t.ActualHeight > 0 && t.TranslatePoint(new Point(0, 0), p.View).Y < top)
                                         .Sum(t => TextOf(t).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>The tree's lines drawn (book, chapter, section) and those not one line: a name taller than a line, anything
    /// under the name, or counts (reviewed counts included: "✎ 88 · 6 reviewed") taller than a line.</summary>
    internal static (int Lines, List<string> NotOne) NotOneLine(Pane p)
    {
        Settle(p.View);
        var names = FindAll<TextBlock>(p.View).Where(t => t.IsVisible && Equals(t.Tag, EntryView.TreeLineTag)).ToList();
        var notOne = names.Where(t => t.ActualHeight > 1.6 * t.FontSize * 1.4
                                      || t.Parent is Panel words && words.Children.OfType<UIElement>().Count(c => c.Visibility == Visibility.Visible) != 1)
                          .Select(TextOf).ToList();
        notOne.AddRange(FindAll<StackPanel>(p.View).Where(s => s.IsVisible && Equals(s.Tag, EntryView.TreeCountsTag))
                                                   .SelectMany(s => s.Children.OfType<TextBlock>())
                                                   .Where(t => t.ActualHeight > 1.6 * t.FontSize * 1.4).Select(t => "counts " + TextOf(t)));
        return (names.Count, notOne);
    }

    /// <summary>The words drawn above the first list item that matches (the tree's first line), or -1 if none is drawn.</summary>
    internal static int WordsAbove(Pane p, Func<object, bool> first)
    {
        Settle(p.View);
        var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
        var item = list.Items.Cast<object>().FirstOrDefault(first);
        if (item is null || list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement box)
            return -1;
        var top = box.TranslatePoint(new Point(0, 0), p.View).Y;
        return FindAll<TextBlock>(p.View).Where(t => t.IsVisible && t.ActualHeight > 0 && t.TranslatePoint(new Point(0, 0), p.View).Y < top)
                                         .Sum(t => TextOf(t).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    internal static void Render(FrameworkElement v, string file)
    {
        v.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(v.ActualWidth), (int)Math.Ceiling(v.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        enc.Save(f);
    }

    internal static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t)
                yield return t;
            foreach (var d in FindAll<T>(c))
                yield return d;
            // an open drop-down's list (step 3's tick lists, GOD-21): in its own window, searched as if inline
            if (c is System.Windows.Controls.Primitives.Popup { IsOpen: true, Child: { } inPopup })
            {
                if (inPopup is T pt)
                    yield return pt;
                foreach (var d in FindAll<T>(inPopup))
                    yield return d;
            }
        }
    }

    // ---- the Setup fixtures (the unmarked models' records, as the Setup renders of PR #164 read them) ------------

    private static PlaceOptions Options(string file)
    {
        var j = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
        var uses = j.GetProperty("uses").EnumerateObject().Select(p => (p.Name, p.Value.GetString()!)).ToList();
        var district = j.GetProperty("district_uses").EnumerateObject().ToDictionary(d => d.Name, d => (IReadOnlyList<UseChoice>)d.Value.EnumerateArray()
            .Select(u => new UseChoice(u.GetProperty("id").GetString()!, u.GetProperty("name").GetString()!,
                                       u.GetProperty("permitted").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null },
                                       u.GetProperty("note").ValueKind == JsonValueKind.String ? u.GetProperty("note").GetString() : null)).ToList());
        return new PlaceOptions(j.GetProperty("zones").EnumerateArray().Select(z => z.GetString()!).ToList(), uses, district)
        {
            BuildingCodeUses = j.TryGetProperty("building_code_uses", out var bc) ? bc.EnumerateArray().Select(u => u.GetString()!).ToList() : [],
        };
    }

    private static MarkValue? Yes(JsonElement m, string key) =>
        m.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? new MarkValue(true, v.GetBoolean() ? 1 : 0) : null;

    private static MarkValue? Word(JsonElement m, string key, Func<string, string>? map = null) =>
        m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? new MarkValue(true, Text: map is null ? v.GetString() : map(v.GetString()!)) : null;

    private static (string, RevitModel, List<OpeningSides>) Fixture(string file)
    {
        var j = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
        var marked = new List<MarkedElement>();
        foreach (var e in j.GetProperty("elements").EnumerateArray())
        {
            var m = e.GetProperty("marks");
            var inst = new Dictionary<Guid, MarkValue>();
            void Put(MarkDefinition d, MarkValue? v)
            {
                if (v is not null)
                    inst[d.Guid] = v;
            }
            var cat = e.GetProperty("cat").GetString()!;
            if (cat == "OST_Rooms")
            {
                Put(Marks.SleepingRoom, Yes(m, "sleeping"));
                Put(Marks.Use, Word(m, "use"));
                Put(Marks.CanBeLocked, Yes(m, "lockable"));
                Put(Marks.PassThrough, Yes(m, "pass_through"));
            }
            else
                Put(Marks.Exit, Word(m, "exit", k => ExitKinds.Table.WordFor(k)));
            string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            double? D(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            marked.Add(new MarkedElement
            {
                UniqueId = e.GetProperty("id").GetString()!, BuiltInCategory = cat, Name = S("name"), Number = S("number"), Family = S("family"),
                TypeUniqueId = S("type"), TypeWidth = D("w"), TypeHeight = D("h"), Placement = cat == "OST_Rooms" ? RoomPlacement.Placed : null,
                Instance = inst,
            });
        }
        var sides = j.GetProperty("sides").EnumerateArray().Select(s => new OpeningSides(s.GetProperty("id").GetString()!,
            s.GetProperty("from").ValueKind == JsonValueKind.String ? s.GetProperty("from").GetString() : null,
            s.GetProperty("to").ValueKind == JsonValueKind.String ? s.GetProperty("to").GetString() : null, "L1", "Level 1", 0)).ToList();
        // a fixture with an address was looked up before (its place saved for it, as Save keeps a lookup's place): screen 1's
        // rows open (ScreenOne.Settled; Ben's walkthrough, 2026-12-19: greyed only until a lookup answers)
        var marks = new Dictionary<Guid, MarkValue>();
        if (AddressOf(file) is { } at)
            marks[Marks.Place.Guid] = new(true, Text: SavedPlace.Write(ProjectFacts.Jurisdiction, at));
        return (j.GetProperty("title").GetString()!, new RevitModel { Document = file, Marked = marked, ProjectMarks = marks,
                                                                       ProjectAddress = AddressOf(file) }, sides);
    }

    /// <summary>Each fixture project's address, as Revit's Project Address gives it (Ben, 2026-12-08: Gordium never
    /// assumes a place, so a project with none has the address asked first): 106 Ithaca Rd's own, and the four-unit
    /// apartment's, the demo model's (a City of Ithaca lot, 408 Franklin St, looked up 2026-12-08).</summary>
    internal static string? AddressOf(string file) => Path.GetFileName(file) switch
    {
        "setup_ithaca106.json" => "106 Ithaca Rd, Ithaca, NY 14850",
        "setup_apartment.json" => "408 Franklin St, Ithaca, NY 14850",
        _ => null,
    };
}
