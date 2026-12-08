using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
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
    private static string _out = "";

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args[0];
        Directory.CreateDirectory(_out);
        var here = AppContext.BaseDirectory;
        var fix = Path.Combine(here, "fixtures");
        var answers = Path.Combine(here, "answers");
        var options = Options(Path.Combine(fix, "setup_options.json"));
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
                    Step(make(theme, []), "02_setup_apartment", 740, dark, p =>
                    {
                        p.Setup(title, blank, new SetupDraft());
                        StepsAboveFold(p.View, "02 apartment", 740);
                        HelpInInfoCodeFolded(p.View, "02 apartment");
                        Check(blank.Steps.All(st => st.Line is null), "02 apartment: the marks in the model are no step (Ben's decision 1 of 2026-12-06)");
                        NoAmberOnEmptyFields(p.View, "02 apartment");
                    });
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
                        p.Setup(title, filled, draft, [SetupView.MoreKey]);
                        Settle(p.View);
                        var form = FindAll<SetupView>(p.View).Single();
                        var scroll = FindAll<ScrollViewer>(p.View).First(v => v.Content == form);
                        // More facts' fold (Code that governs has its own Why / Change fold above it)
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
                        var found = SetupScreen.Build(hm, hs, real, typed, lookup: new AddressLookupState("106 Ithaca Rd", null, house106));
                        Step(make(theme, []), "02d_setup_address_found_house", 740, dark, p =>
                        {
                            p.Setup(title, found, typed);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("The City's zoning map shows R-1b."), "02d: the lookup's district said as the map's");
                            var use = FindAll<Button>(p.View).Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
                            Check(use.Contains("Use R-1b and not a corner lot"), $"02d: the district offered, chosen only by a click ({string.Join(" | ", use)})");
                            Check(found.Steps.Single(st => st.Field?.Mark == Marks.Zone).Done == false, "02d: found, the zoning district is still not set (never taken unchosen)");
                            var box = FindAll<TextBox>(p.View).Single(t => Equals(t.Tag, SetupView.AddressTag));
                            Check(box.Text == "106 Ithaca Rd", "02d: the address is the form's first input, as typed");
                            Check(box.TranslatePoint(new Point(0, 0), p.View).Y < FindAll<DockPanel>(p.View).First(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)).TranslatePoint(new Point(0, 0), p.View).Y,
                                  "02d: the address above the first numbered step");
                        });
                        var used = new SetupDraft();
                        used.Choose(Marks.Address, "106 Ithaca Rd");
                        foreach (var (m, v, _) in house106.Offers(real.Zones))
                            used.Choose(m, v);                      // as the Use button chooses them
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
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("Saves 3 facts to Project Information", StringComparison.Ordinal)),
                                  "02e: Save writes the address, the district and the corner lot");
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
                            p.Setup(title, screen, seen, [SetupView.RoomsTab]);
                            Settle(p.View);
                            var rows = FindAll<StackPanel>(p.View).Count(s => s.IsVisible && Equals(s.Tag, SetupView.RoomTag));
                            Check(rows == screen.Rooms.Count && rows == 9, $"05: every room drawn has its row ({rows})");
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            foreach (var why in new[] { "Ticked because its name says Bedroom", "Ticked because its name says BR", "Ticked because its name says Nursery",
                                                        "Ticked because a bed is drawn in it (Bunk Bed: Twin)", "Not ticked: its name says Bedroom, but also closet",
                                                        "Marked not a sleeping room" })
                                Check(said.Contains(why), $"05: \"{why}\" said beside its room");
                            Check(said.Any(t => t.Contains("Marks 4 rooms as sleeping rooms.", StringComparison.Ordinal)),
                                  "05: the foot says Save marks the ticked rooms only");
                            Check(said.Any(t => t.StartsWith("Left blank after Save:", StringComparison.Ordinal)),
                                  "05: the rooms left unticked are said to stay blank (egress waits on them), never written No");
                            Check(FindAll<CheckBox>(p.View).Any(c => c.IsVisible && Equals(c.Tag, SetupView.OthersTag) && c.IsChecked != true),
                                  "05: the statement that the others aren't sleeping rooms is the architect's tick, not made");
                        });
                        var stated = new SetupDraft();
                        stated.SeeRooms(SleepingRooms.Rows(rooms, stated));
                        stated.StateNotSleeping(SleepingRooms.Uncovered(SleepingRooms.Rows(rooms, stated), stated));   // as the tick does
                        var both = SetupScreen.Build(rooms, [], real, stated);
                        Step(make(theme, []), "05c_setup_sleeping_rooms_stated_house", 900, dark, p =>
                        {
                            p.Setup(title, both, stated, [SetupView.RoomsTab]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Any(t => t.Contains("Marks 4 rooms as sleeping rooms and 3 as not.", StringComparison.Ordinal)),
                                  "05c: with the architect's statement, Save marks the others not sleeping rooms");
                            Check(said.Any(t => t.StartsWith("Left blank after Save: Bedroom 1 closet (203)", StringComparison.Ordinal)),
                                  "05c: a room named for a bedroom (its closet) is never in the statement: it needs its own untick");
                        });
                        var ticked = new SetupDraft();
                        ticked.SeeRooms(SleepingRooms.Rows(rooms, ticked));
                        ticked.TickRoom("den", false);
                        ticked.TickRoom("office", true);
                        var changed = SetupScreen.Build(rooms, [], real, ticked);
                        Step(make(theme, []), "05b_setup_sleeping_rooms_changed_house", 900, dark, p =>
                        {
                            p.Setup(title, changed, ticked, [SetupView.RoomsTab]);
                            Settle(p.View);
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("Ticked by you") && said.Contains("Unticked by you"), "05b: the architect's own ticks say so");
                        });
                    }
                    // the Codes tab: every code in force at the address, Gordium's own and the ones it doesn't check yet
                    {
                        var typed = new SetupDraft();
                        typed.Choose(Marks.Address, "106 Ithaca Rd");
                        var codes = SetupScreen.Build(hm, hs, real, typed);
                        Check(god.Options?.Codes is { Count: > 0 }, $"06: the real worker gives the codes ({god.Problem ?? "no problem"})");
                        Step(make(theme, []), "06_setup_codes_house", 900, dark, p =>
                        {
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            Settle(p.View);
                            var rows = FindAll<StackPanel>(p.View).Count(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag));
                            Check(rows == (codes.Codes?.Count ?? -1), $"06: every code in the worker's list has its row ({rows} of {codes.Codes?.Count})");
                            var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                            Check(said.Contains("2025 Fire Code of New York State (FCNYS)") && said.Contains("Not checked by Gordium yet"),
                                  "06: a code Gordium doesn't check yet is named, as not checked");
                            Check(said.Contains("Gordium checks: Egress (NY State Residential Code 2025)"), "06: what Gordium checks of a code is said");
                            Check(said.Contains("Codes in force in City of Ithaca"), "06: with no lookup of the address, the list is the place's, never said to be the address's");
                        });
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
                                p.Setup("Four-unit apartment", fiveScreen, five, [SetupView.ChecksAgainstKey, SetupView.GoverningKey]);
                                Settle(p.View);
                                var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(said.Contains("5 facts decide which laws apply"), "02j: the five facts' heading, never a count that grows");
                                Check(FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)) == 5, "02j: five steps");
                                Check(FindAll<WrapPanel>(p.View).Any(w => w.IsVisible && Equals(w.Tag, SetupView.SuggestionTag)), "02j: the group is suggested, with Accept");
                                Check(said.Any(t => t.StartsWith("This building: 2025 Building Code of New York State (BCNYS) · in force since 2025-12-31", StringComparison.Ordinal)),
                                      "02j: Code that governs says the code, its edition and since when, from the worker's list");
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Check without them"), "02j: Check without them is gone");
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.CheckZoningOnly), "02j: Check zoning only, the district known");
                                var start = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
                                Check(!start.IsEnabled, "02j: Start waits for the five facts");
                                // eval of the UX stack (live, Revit 2027): the edition box was editable, and the pane's
                                // dropdown template draws SelectionBoxItem, which WPF fills only for a box that isn't, so
                                // "2025 (Gordium checks it)" was chosen but never drawn: every chosen dropdown shows it
                                var edition = FindAll<ComboBox>(p.View).SingleOrDefault(c => c.IsVisible
                                    && System.Windows.Automation.AutomationProperties.GetName(c) == "Code edition");
                                Check(edition is { SelectedIndex: >= 0 } && edition.SelectionBoxItem is string { Length: > 0 },
                                      "02j: the edition chosen is drawn in its box (Why / Change open)");
                                Check(FindAll<ComboBox>(p.View).Where(c => c.IsVisible && c.SelectedIndex >= 0)
                                          .All(c => c.SelectionBoxItem is string { Length: > 0 } || c.SelectionBoxItem is not (null or string)),
                                      "02j: every chosen dropdown draws its choice");
                                // eval of the UX stack: Why / Change said the edition in the source's maintainers' words
                                // (the real worker's list: "sibling folder new_york_state/", "README"); the architect's now
                                var shown = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                Check(shown.Any(t => t.StartsWith("Edition: 2025, in force since 2025-12-31 under 19 NYCRR Part", StringComparison.Ordinal))
                                      && !shown.Any(t => t.Contains("sibling folder", StringComparison.Ordinal) || t.Contains("README", StringComparison.Ordinal)),
                                      "02j: the edition said in the architect's words, never the source's notes");
                            });
                            // the calm Setup, review round 1 of PR B: an earlier edition opens "Checks against" by itself (its
                            // edition list under Why / Change in reach), says nothing is checked yet, never the 2025 code
                            var earlierScreen = SetupScreen.Build(am, asides, real, five, edition: new EditionChoice("2020"));
                            Step(make(theme, []), "02j1_setup_earlier_edition_apartment", 900, dark, p =>
                            {
                                var kept = new HashSet<string>();     // nothing opened: the blocked edition opens what it needs
                                p.Setup("Four-unit apartment", earlierScreen, five, kept);
                                Settle(p.View);
                                var line = FindAll<Expander>(p.View).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecksAgainstTag));
                                Check(line is { IsVisible: true, IsExpanded: true, Header: TextBlock h }
                                      && TextOf(h) == "Checks against: nothing yet: the 2020 edition isn't one Gordium checks",
                                      $"02j1: an earlier edition opens Checks against by itself, said not checked ({(line?.Header is TextBlock hh ? TextOf(hh) : "missing")})");
                                Check(FindAll<ComboBox>(p.View).Any(c => c.IsVisible && System.Windows.Automation.AutomationProperties.GetName(c) == "Code edition"),
                                      "02j1: the edition's list is in reach to take it back");
                                // review round 2 of PR B: the edition taken back (the form drawn again, in force), the line
                                // stays open on the choice just made, now naming the code
                                p.Setup("Four-unit apartment", fiveScreen, five, kept);
                                Settle(p.View);
                                var back = FindAll<Expander>(p.View).SingleOrDefault(x => Equals(x.Tag, SetupView.ChecksAgainstTag));
                                Check(back is { IsVisible: true, IsExpanded: true, Header: TextBlock bh } && !TextOf(bh).Contains("nothing yet", StringComparison.Ordinal),
                                      "02j1: the edition taken back, Checks against stays open, naming the code");
                            });
                            // a check started from the form on its Project tab (Check project from the ribbon; Save opens the
                            // Codes tab first: render 07d): the topics card holds the form's place while it runs (decision 3),
                            // the phase asked once (decision 2), each topic "checking" with a reason from the facts
                            // all five facts chosen, as Save starts the full check (the card shows only for it: review round 2
                            // of PR 3; with two facts the card was rightly absent and every step below was skipped)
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
                            if (started.Preview is not null)
                                Step(make(theme, []), "02l_checking_topics_apartment", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-l");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-l");
                                    Settle(p.View);
                                    Check(FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag)), "02l: the topics card shows while the check runs");
                                    Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)), "02l: with the check's progress and Cancel above it");
                                    var said = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(said.Contains(CheckFirst.Title) && said.Contains(CheckFirst.CheckingIntro), "02l: Which phase are you in?, every rule checked either way");
                                    Check(said.Count(t => t == CheckFirst.CheckingWords) >= 5, "02l: each topic says checking, never a count it doesn't have");
                                    Check(!FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Any(t => t.IsVisible && (t.Tag as string)?.StartsWith("preset:", StringComparison.Ordinal) == true && t.IsChecked == true),
                                          "02l: no phase pressed until the architect picks one");
                                    // independent review of PR 3: a phase picked by keyboard keeps the keyboard on that phase
                                    // in the card drawn again (the next key goes on from it)
                                    var phase = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                        .First(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design");
                                    phase.Focus();
                                    phase.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    var focused = System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
                                    Check(focused is not null && !ReferenceEquals(focused, phase) && (focused.Tag as string) == "preset:schematic_design"
                                          && FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag)
                                                                                    && FindAll<FrameworkElement>(e).Contains(focused)),
                                          $"02l: a phase picked by keyboard keeps the keyboard in the card drawn again (on {(focused?.Tag as string) ?? focused?.GetType().Name ?? "nothing"})");
                                });
                            else
                                Check(false, "02l: the real worker sent no topics with its options");
                            // eval of the UX stack (live, Revit 2027): the phase buttons jumped ~20 px under the pointer as
                            // the progress card above them gained and lost its stage line ("Reading rooms, 57 of 60"); the
                            // topics card stays put through the read, its slices, the check, its stage and its long wait
                            if (started.Preview is not null)
                                Step(make(theme, []), "02s_topics_card_stays_put", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-s2");
                                    p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-1), "doc-s2");
                                    Settle(p.View);
                                    double PhaseTop() => FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                        .Where(t => t.IsVisible && (t.Tag as string)?.StartsWith("preset:", StringComparison.Ordinal) == true)
                                        .Select(t => t.TranslatePoint(new Point(0, 0), p.View).Y).DefaultIfEmpty(double.NaN).Min();
                                    var first = PhaseTop();
                                    Check(!double.IsNaN(first), "02s: the phase buttons show while the read runs");
                                    var moves = new List<string>();
                                    void Still(string when)
                                    {
                                        Settle(p.View);
                                        var now = PhaseTop();
                                        if (double.IsNaN(now) || Math.Abs(now - first) > 0.5)
                                            moves.Add($"{when}: {first:0.#} to {now:0.#} px");
                                    }
                                    p.Step("Reading rooms, 57 of 60");
                                    Still("a slice of the read");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-s2");
                                    Still("the check begun");
                                    p.Step("Measuring the building…");
                                    Still("the checker's stage");
                                    // a stage longer than the pane is wide stays one line (eval of the UX stack: a message that
                                    // wrapped to two lines would push the phase buttons down)
                                    var longSaid = "Checking the rules of Chapter 10 Means of Egress against every room, door, stair and window the model draws, one by one";
                                    p.Step(longSaid);
                                    Still("a long stage from the checker");
                                    var line = FindAll<TextBlock>(p.View).SingleOrDefault(t => t.IsVisible && Equals(t.Tag, ResultsView.StepLineTag));
                                    Check(line is not null && line.ActualHeight < 2 * line.FontSize * 1.1 && Equals(line.ToolTip, longSaid),
                                          $"02s: a long stage is one line, its whole words on hover ({line?.ActualHeight:0.#} px)");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-50), "doc-s2");
                                    Still("a long check (its longer note)");
                                    Check(moves.Count == 0, $"02s: the phase buttons never move while the check runs ({string.Join("; ", moves)})");
                                });
                            // independent review round 3 of PR 3: the card drawn again when the read ends (Reading to
                            // Checking) keeps the keyboard where it was on the card
                            if (started.Preview is not null)
                                Step(make(theme, []), "02r_keyboard_kept_when_the_read_ends", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-r");
                                    p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-2), "doc-r");
                                    Settle(p.View);
                                    var held = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                        .First(t => t.IsVisible && (t.Tag as string) == "preset:design_development");
                                    held.Focus();
                                    Check(ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, held), "02r: the keyboard on a phase while the model is read");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-1), "doc-r");
                                    Settle(p.View);
                                    var kept = System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
                                    Check(kept is not null && !ReferenceEquals(kept, held) && (kept.Tag as string) == "preset:design_development",
                                          $"02r: the card drawn again when the read ends keeps the keyboard (on {(kept?.Tag as string) ?? kept?.GetType().Name ?? "nothing"})");
                                });
                            // review round 1 of PR 3: a phase picked while a check ran that was then cancelled applies to no
                            // later check: another project's first results still ask which phase
                            if (started.Preview is not null)
                                Step(make(theme, []), "02n_pick_cancelled_then_another_project", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-a");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-a");
                                    Settle(p.View);
                                    var chip = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                        .First(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design");
                                    chip.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.Cancelled(PanelHad.Missing);
                                    p.Show("Twelve-unit apartment", DateTime.Now, ResultRows.Build(apartment, "New Construction", [], null), new Dictionary<string, string>(), key: "doc-b", chooseFirst: true);
                                    Settle(p.View);
                                    Check(p.ShowsFirstCard, "02n: another project's first results still ask which phase (a cancelled check's pick applies to none)");
                                });
                            // review round 2 of PR 3, each fix drawn on its own: the card is the running check's project's only
                            // (another project's form opened while it runs keeps its plain form, nothing picked for it), a pick
                            // is forgotten when that check is cancelled, never laid over a zoning-only answer, marks the first
                            // card answered (the write refused on a read-only model: these renders keep nothing), and a screen
                            // reader hears "checking", never "0 rules"
                            if (started.Preview is not null)
                                Step(make(theme, []), "02o_pick_is_that_checks_project_only", 900, dark, p =>
                                {
                                    static System.Windows.Controls.Primitives.ToggleButton Chip(FrameworkElement v) =>
                                        FindAll<System.Windows.Controls.Primitives.ToggleButton>(v).First(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design");
                                    bool Card() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag));
                                    var results = ResultRows.Build(apartment, "New Construction", [], null);
                                    // (1) A checks; its phase picked; B's form opened while A runs: no card on B, A's pick kept for A
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-o1");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-o1");
                                    Settle(p.View);
                                    Check(FindAll<CheckBox>(p.View).Any(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b).Contains(", " + CheckFirst.CheckingWords + ".", StringComparison.Ordinal)),
                                          "02o: a screen reader hears each topic checking, never a count it doesn't have");
                                    Chip(p.View).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.Setup("Twelve-unit apartment", started, all5, key: "doc-o2");
                                    Settle(p.View);
                                    Check(!Card(), "02o: another project's form opened while a check runs shows no topics card (its phase never picked for it)");
                                    p.Show("Four-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o1", chooseFirst: true);
                                    Settle(p.View);
                                    Check(p.View_ == ResultsViewKind.Topics && p.Phase == "schematic_design" && !p.ShowsFirstCard, "02o: A's results open on the topics picked for A, the card answered");
                                    // (1b) A's next check on a read-only model (the pick's write refused: Project Information still
                                    // blank, so it reads every topic and asks first): the card was answered, never asked again
                                    p.Show("Four-unit apartment", DateTime.Now.AddSeconds(1), results, new Dictionary<string, string>(), key: "doc-o1", chooseFirst: true, sets: CheckSetChoice.All);
                                    Settle(p.View);
                                    Check(!p.ShowsFirstCard, "02o: a phase picked while the check ran answers the card for good (a read-only model keeps no choice to say so)");
                                    // (2) the same project, its check cancelled: its pick applies to no later check
                                    // (Project Information read with the next check as a read-only model leaves it: every topic, so the
                                    // filter applied is what the pane laid over it, never a choice kept from the pick)
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-o3");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-o3");
                                    Settle(p.View);
                                    Chip(p.View).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.Cancelled(PanelHad.Missing);
                                    p.Show("Four-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o3", sets: CheckSetChoice.All);
                                    Settle(p.View);
                                    Check(p.Phase != "schematic_design", "02o: a cancelled check's pick doesn't open its project's next results");
                                    // (3) a pick, then a zoning-only answer: Zoning alone, as forced, never the pick
                                    // (the answer's topics are Zoning alone, as CheckProject forces them for a zoning-only check)
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-o4");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-o4");
                                    Settle(p.View);
                                    Chip(p.View).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    var zoningAlone = CheckSetChoice.All.Only(FiveFacts.ZoningSet, results.Views!.Sets!.Catalog);
                                    p.Show("Four-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o4", zoningOnly: true, sets: zoningAlone);
                                    Settle(p.View);
                                    Check(p.Phase != "schematic_design", "02o: a zoning-only answer is never opened on a phase picked while it ran (Topics is every check's first view now: decision 4)");
                                    // (4) a pick waiting for A's results; another project's results shown first (B's stale redraw): B's
                                    // own, its card still asked; then A's open on A's pick
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-o5");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-o5");
                                    Settle(p.View);
                                    Chip(p.View).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.Show("Twelve-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o6", chooseFirst: true, sets: CheckSetChoice.All);
                                    Settle(p.View);
                                    Check(p.ShowsFirstCard && p.Phase != "schematic_design",
                                          "02o: another project's results never open on a phase picked for the one being checked");
                                    p.Show("Four-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o5", chooseFirst: true, sets: CheckSetChoice.All);
                                    Settle(p.View);
                                    Check(p.View_ == ResultsViewKind.Topics && p.Phase == "schematic_design" && !p.ShowsFirstCard,
                                          "02o: the checked project's results still open on its pick (another's shown meanwhile never used it up)");
                                    // (5) a pick, then the check failed: its project's next results don't open on it
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-o7");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-o7");
                                    Settle(p.View);
                                    Chip(p.View).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.Failed(CheckFailures.Of(new WorkerExitedException("exited", 1, ""), CheckWords.CheckerStopped("the worker exited with code 1")));
                                    p.Show("Four-unit apartment", DateTime.Now, results, new Dictionary<string, string>(), key: "doc-o7", sets: CheckSetChoice.All);
                                    Settle(p.View);
                                    Check(p.Phase != "schematic_design", "02o: a failed check's pick doesn't open its project's next results");
                                });
                            // review round 3 of PR 3: the card is the checked document's, given when the check begins (Check
                            // project runs on Revit's active document), never the form on screen: B's form shown while A is
                            // checked has none; A's own form shown later in the same check has it
                            if (started.Preview is not null)
                                Step(make(theme, []), "02p_card_is_the_checked_documents", 900, dark, p =>
                                {
                                    bool Card() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag));
                                    p.Setup("Twelve-unit apartment", started, all5, key: "doc-p2");
                                    p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-2), "doc-p1");
                                    Settle(p.View);
                                    Check(!Card(), "02p: a check of another project never shows this form's topics card");
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-p1");
                                    Settle(p.View);
                                    Check(Card(), "02p: the checked project's own form, shown while it runs, has its topics card");
                                });
                            // review round 4 of PR 3: a check that ends with nothing sent (a fact still missing) shows no
                            // results, so a phase picked while it read applies to no later check: the project's next results
                            // open on what Project Information keeps then
                            if (started.Preview is not null)
                                Step(make(theme, []), "02q_pick_then_nothing_sent", 900, dark, p =>
                                {
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-q");
                                    p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-1), "doc-q");
                                    Settle(p.View);
                                    FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).First(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design")
                                        .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    p.NothingSent();
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-q");
                                    Settle(p.View);
                                    p.Show("Four-unit apartment", DateTime.Now, ResultRows.Build(apartment, "New Construction", [], null), new Dictionary<string, string>(),
                                           key: "doc-q", sets: CheckSetChoice.Read("preset=design_development"));
                                    Settle(p.View);
                                    Check(p.Phase == "design_development",   // Topics is every check's first view now (decision 4): the phase says the pick was dropped
                                          $"02q: a check that sent nothing leaves no pick for the next one (its results open on what Project Information keeps: {p.Phase})");
                                });
                            // review rounds 3 and 4 of PR 3: the Codes tab open when the check starts stays in view while it runs
                            // (GOD-6), with the topics card over it (decision 3), and so when the form is shown anew during it
                            if (started.Preview is not null)
                                Step(make(theme, []), "07c_codes_kept_while_checking_apartment", 900, dark, p =>
                                {
                                    bool Card() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag));
                                    bool Codes() => FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag));
                                    p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-c");
                                    p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-4), "doc-c");
                                    Settle(p.View);
                                    Check(Codes() && Card(), "07c: the Codes tab stays in view when the check starts, the topics card over it");
                                    p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-c");
                                    Settle(p.View);
                                    Check(Codes() && Card(), "07c: and both when the form is shown anew while it runs");
                                });
                            // review round 4 of PR 3: the check started on Save, in the state Save leaves (SetupFlow.SaveAndCheck:
                            // the Codes tab opened, GOD-6, then the check begun for this document; Save's own write shows the form
                            // again with the same tabs): the topics card (decision 3) over the codes, both in view, a pick kept so
                            if (started.Preview is not null)
                                Step(make(theme, []), "07d_check_started_on_save_apartment", 900, dark, p =>
                                {
                                    bool Card() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag));
                                    bool Codes() => FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag));
                                    double Top(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), p.View).Y;
                                    p.Setup("Four-unit apartment", started, all5, key: "doc-s");                       // the Project tab, before Save
                                    p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-s"); // Save: the Codes tab
                                    p.Progress(CheckStage.Reading, DateTime.Now.AddSeconds(-1), "doc-s");               // and the check begun
                                    Settle(p.View);
                                    Check(Card() && Codes(), "07d: after Save, the topics card and the codes in force, both in view");
                                    p.Progress(CheckStage.Checking, DateTime.Now);
                                    p.Setup("Four-unit apartment", started, all5, [SetupView.CodesTab], key: "doc-s"); // Save's write read again
                                    Settle(p.View);
                                    Check(Card() && Codes(), "07d: and both when Save's own write shows the form again");
                                    var card = FindAll<FrameworkElement>(p.View).FirstOrDefault(e => e.IsVisible && Equals(e.Tag, ResultsView.PreviewTag));
                                    var code = FindAll<StackPanel>(p.View).FirstOrDefault(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag));
                                    Check(card is not null && code is not null && Top(card) < Top(code), "07d: the card first, the codes under it");
                                    FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).First(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design")
                                        .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                    Settle(p.View);
                                    Check(Card() && Codes() && FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View)
                                              .Any(t => t.IsVisible && (t.Tag as string) == "preset:schematic_design" && t.IsChecked == true),
                                          "07d: a phase picked there is pressed, the codes still under it");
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
                                    // eval of the UX stack: the count, the step's circle and "Set" follow the typing too
                                    var saidNow = FindAll<TextBlock>(p.View).Where(t => t.IsVisible).Select(TextOf).ToList();
                                    Check(saidNow.Contains("5 of 5 set") && saidNow.Contains("Everything the check needs is set"),
                                          "02j2: the count and the headline follow the typing (5 of 5 set)");
                                    Check(FindAll<DockPanel>(p.View).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)
                                              && System.Windows.Automation.AutomationProperties.GetName(d).EndsWith(", set", StringComparison.Ordinal)) == 5,
                                          "02j2: every step's circle says set, the typed one too");
                                    bool ZoningLink() => FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, SetupView.ZoningOnlyTag));
                                    Check(!ZoningLink(), "02j2: Check zoning only goes as Start wakes (never both)");
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!start.IsEnabled, "02j2: emptied again, Start waits again");
                                    Check((start.Content as string) == "1 step left to set", $"02j2: waiting, Start says what for ({start.Content})");
                                    Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "4 of 5 set"), "02j2: emptied, the count goes back");
                                    Check(ZoningLink(), "02j2: emptied again, Check zoning only is back");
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
                                    bool Said(string w) => FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == w);
                                    Check(!Undo() && Said("0 of 5 set"), "02j4: nothing chosen, no Undo, 0 of 5 set");
                                    var stories = FindAll<TextBox>(p.View).Single(t => t.IsVisible
                                        && System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Stories above grade plane", StringComparison.Ordinal));
                                    stories.Text = "2";
                                    Settle(p.View);
                                    Check(Undo(), "02j4: a typed fact brings Undo changes");
                                    Check(Said("1 of 5 set"), "02j4: the count follows the typing");
                                    Check(FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag)
                                              && System.Windows.Automation.AutomationProperties.GetName(d).StartsWith("Step 4: Stories above grade plane, set", StringComparison.Ordinal)),
                                          "02j4: the typed step's circle says set");
                                    stories.Text = "";
                                    Settle(p.View);
                                    Check(!Undo() && Said("0 of 5 set"), "02j4: emptied, Undo and the count go back");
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
                                p.Setup("Four-unit apartment", earlier, five, [SetupView.GoverningKey]);
                                Settle(p.View);
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith("Gordium checks the 2025 codes only; this project's 2020 code isn't covered yet", StringComparison.Ordinal)),
                                      "02k: an earlier edition is said plainly not covered");
                                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.CheckZoningOnly), "02k: nothing is checked, zoning only included");
                                Check(!FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag)).IsEnabled, "02k: Start never runs on an edition Gordium doesn't cover");
                            });
                        }
                        Step(make(theme, []), "07_setup_codes_while_checking_house", 740, dark, p =>
                        {
                            p.Setup(title, codes, typed, [SetupView.CodesTab]);
                            p.Progress(CheckStage.Checking, DateTime.Now.AddSeconds(-6));
                            Settle(p.View);
                            Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ProgressTag)), "07: the check's progress shows");
                            Check(FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag)), "07: the codes stay in view under it, after Save");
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
                            var codesTop = FindAll<StackPanel>(p.View).Where(s => s.IsVisible && Equals(s.Tag, SetupView.CodeTag))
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
                        p.Setup(title, blank, new SetupDraft());
                        Settle(p.View);
                        var save = FindAll<Button>(p.View).Single(b => Equals(b.Tag, SetupView.SaveTag));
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
                    // check sets and phase presets (docs/decisions/2026-11-29_check_sets.md): schematic design chosen
                    // (the headline counts what is off), the sets' fold open (each set's toggle and counts), and a
                    // fail in a set turned off (this answer has none: one Chapter 8 result made to fail here, so the
                    // line shows), never hidden
                    if (views.Sets is not null)
                    {
                        var sd = CheckSetChoice.All.Pick("schematic_design");
                        Step(make(theme, []), "13c_sets_schematic_design_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), view: ResultsViewKind.WhatToFix);
                            p.Sets(sd);
                            Settle(p.View);
                            var shown = p.ShownSets!;
                            Check(shown.Off > 0 && FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).Contains("more rules are in sets you haven't turned on", StringComparison.Ordinal)),
                                  "13c: the headline counts what is off");
                            var menu = FindAll<ComboBox>(p.View).Single(c => Equals(c.Tag, ResultsView.CodeMenuTag));
                            Check(menu.Items.OfType<ComboBoxItem>().Count(i => i.Tag is CheckSetChoice) == 1 + shown.Catalog.Presets.Count + shown.Catalog.Sets.Count,
                                  "13c: the code menu has All codes, each phase and each set");
                            Check(menu.SelectedItem is ComboBoxItem { Content: string picked } && picked == shown.Choice.Title(shown.Catalog),
                                  "13c: the code menu shows the phase picked");
                        });
                        Step(make(theme, []), "13d_sets_open_apartment", 1100, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), view: ResultsViewKind.WhatToFix);
                            p.Sets(sd);
                            p.Toggle(ResultViewList.SetsKey);
                            Settle(p.View);
                            Check(FindAll<CheckBox>(p.View).Count(b => b.IsVisible) >= 5, "13d: the sets' toggles are listed");
                        });
                        var failing = LoadFailing(Path.Combine(answers, "four_unit_apartment_check_answer.json"),
                                                  s => s is not null && !views.Sets!.Catalog.Preset("schematic_design")!.Sets.Contains(s));
                        var failRows = ResultRows.Build(failing, "New Construction", [], null);
                        Step(make(theme, []), "13e_sets_fail_in_a_set_off_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, failRows, Labels(failing), view: ResultsViewKind.WhatToFix);
                            p.Sets(sd);
                            Settle(p.View);
                            Check(p.ShownSets!.OffFails.Count == 1, "13e: the one fail made is in a set turned off");
                            Check(FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).StartsWith("1 rule fails in a set you've turned off", StringComparison.Ordinal)),
                                  "13e: the fail in a set turned off is one line, shown");
                            // said apart by its set, never as schematic design's own fail (2026-12-02)
                            Check(FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).Contains("From a set you've turned off, 1 rule fails", StringComparison.Ordinal)),
                                  "13e: the headline says first that it fails, in a set turned off");
                            // UX audit 2026-12-06: never "Does not comply" over "Nothing fails yet"
                            Check(!FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).Contains("Nothing fails", StringComparison.Ordinal)),
                                  "13e: nothing on screen says nothing fails while a result fails");
                            Check(!FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x).StartsWith("Schematic design: 1 rule fails", StringComparison.Ordinal)),
                                  "13e: the headline never counts it as schematic design's");
                        });
                        Step(make(theme, []), "13f_sets_fail_shown_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, failRows, Labels(failing), view: ResultsViewKind.WhatToFix);
                            p.Sets(sd);
                            p.Toggle(ResultViewList.OffFailsKey);
                        });
                        // the project's first check (no choice kept on Project Information): "What should Gordium check
                        // first?" before any result (CheckFirst; docs/decisions/2026-12-04_check_first_topics.md), the
                        // topics that apply ticked by design development, those that don't folded with why; then Show results
                        FirstCardSteps(make, theme, dark, "apartment", title, when, rows, Labels(apartment));
                        // one result made to fail in a topic the card leaves unticked (outside design development: review
                        // round 2, 13e's fail sits in a design development topic)
                        var unticked = LoadFailing(Path.Combine(answers, "four_unit_apartment_check_answer.json"),
                                                   s => s is not null && !views.Sets!.Catalog.Preset(CheckFirst.FirstPreset)!.Sets.Contains(s));
                        var failingFirst = ResultRows.Build(unticked, "New Construction", [], null);
                        Step(make(theme, []), "13j_first_card_fail_unticked_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, failingFirst, Labels(unticked), chooseFirst: true);
                            Settle(p.View);
                            Check(p.ShowsFirstCard, "13j: the card is shown");
                            var card = CheckFirst.Of(failingFirst.Views!, CheckFirst.FirstChoice(failingFirst.Views!.Sets!.Catalog))!;
                            Check(card.OffFailsWords is not null, "13j: the made fail is in a topic the card leaves unticked");
                            Check(card.OffFailsWords is { } offFails && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == offFails),
                                  "13j: a fail in a topic left unticked is said on the card, and that it is listed all the same");
                            // UX audit 2026-12-06: said above every topic (above the fold), in the fails' colour, and the
                            // topic's own fail count beside its name in the same colour
                            var offLine = FindAll<DockPanel>(p.View).FirstOrDefault(d => d.IsVisible && Equals(d.Tag, TopicsCardView.OffFailsTag));
                            var firstTick = FindAll<CheckBox>(p.View).First(b => b.IsVisible && b.Tag is string tg && tg.StartsWith("set:", StringComparison.Ordinal));
                            Check(offLine is not null && offLine.TranslatePoint(new Point(0, 0), p.View).Y < firstTick.TranslatePoint(new Point(0, 0), p.View).Y
                                  && offLine.TranslatePoint(new Point(0, 0), p.View).Y < 400,
                                  "13j: the fail left unticked is said above every topic, in the first screenful");
                            var failInk = (Brush)p.View.FindResource(StatusLook.Ink(PanelStatus.Fails));
                            Check(offLine is not null && FindAll<TextBlock>(offLine).Any(t => TextOf(t) == card.OffFailsWords && SameInk(t.Foreground, failInk)),
                                  "13j: in the fails' colour");
                            Check(FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, TopicsCardView.TopicFailsTag)
                                                                       && FindAll<TextBlock>(d).Any(t => TextOf(t) == "1 rule fails" && SameInk(t.Foreground, failInk))),
                                  "13j: the failing topic's own count, in the fails' colour");
                        });
                    }
                    Step(make(theme, []), "13b_what_to_fix_card_open_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), view: ResultsViewKind.WhatToFix);
                        p.Toggle(ResultViewList.CardKey(views.Fix.First(g => g.Kind == FixKind.Answer).Cards[0]));
                    });
                    // questions only for the topics on (docs/decisions/2026-12-04_check_first_topics.md, PR 2): design
                    // development on, the questions card asks its topics' questions and the core facts, the rest folded
                    // under "N more for topics that are off" (closed, then opened); and the Setup form's facts the same way
                    if (views.Sets is not null)
                    {
                        var (_, qModel, qSides) = Fixture(Path.Combine(fix, "setup_apartment.json"));
                        var qFields = SetupScreen.Build(qModel, qSides, options).Fields;
                        var dd = CheckSetChoice.All.Pick(CheckFirst.FirstPreset);
                        var ddViews = ResultViews.Filtered(views, dd);
                        Check(ddViews.OffAnswers is { Cards.Count: > 0 }, "13k: design development folds some questions of the topics off");
                        var answerKey = ResultViewList.GroupKey(ddViews.Fix.Single(g => g.Kind == FixKind.Answer));
                        foreach (var (step, openOff) in new[] { ("13k_questions_topics_off_folded_apartment", false), ("13l_questions_topics_off_open_apartment", true) })
                            Step(make(theme, []), step, 1100, dark, p =>
                            {
                                p.Show(title, when, rows, Labels(apartment), questions: qFields, view: ResultsViewKind.WhatToFix);
                                p.Sets(dd);
                                if (!p.IsOpen(answerKey))
                                    p.Toggle(answerKey);
                                if (openOff)
                                    p.Toggle(ResultViewList.OffQuestionsKey);
                                Settle(p.View);
                                var n = ProjectQuestions.Folded(ddViews.Fix.Single(g => g.Kind == FixKind.Answer), ddViews.OffAnswers!, qFields).Count;
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == ProjectQuestions.OffWords(n)),
                                      $"{step[..3]}: the fold says how many questions are for topics off ({n})");
                                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == ProjectQuestions.OffBlank),
                                      $"{step[..3]}: the fold says a blank leaves its results in review");
                            });
                        var settles = rows.SetupFacts;
                        var off = SetupSettles.OffTopic(rows.SetupFactSets, views.Sets.Catalog, dd);
                        Check(off.Count > 0, "02h: design development folds some of the apartment's Setup facts");
                        var offScreen = SetupScreen.Build(qModel, qSides, options, new SetupDraft(), settles: settles, offTopic: off);
                        foreach (var (step, open) in new[] { ("02h_setup_topics_off_folded_apartment", (HashSet<string>?)null),
                                                             ("02i_setup_topics_off_open_apartment", new HashSet<string> { SetupView.OffTopicKey }) })
                            Step(make(theme, []), step, 1300, dark, p =>
                            {
                                p.Setup(title, offScreen, new SetupDraft(), open);
                                Settle(p.View);
                                var fold = FindAll<Expander>(p.View).SingleOrDefault(x => Equals(x.Tag, SetupView.OffTopicTag));
                                Check(fold is not null && fold.IsExpanded == (open is not null), $"{step[..3]}: the Setup form's fold of facts for topics off");
                                Check(SetupFacts.AlwaysAsked.All(m => !offScreen.Fields.Single(f => f.Mark == m).OffTopic), $"{step[..3]}: no core fact is folded");
                            });
                    }
                    Step(make(theme, []), "14_by_code_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment));
                        p.UseView(ResultsViewKind.ByCode);
                        // the Building Code's Chapter 10 opened (the apartment's egress rules)
                        var bc = views.Code.Select((d, i) => (d, i)).First(x => x.d.Title.StartsWith("2025 Building Code", StringComparison.Ordinal));
                        var ch10 = bc.d.Children.Select((c, i) => (c, i)).First(x => x.c.Number == "10");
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
                        var yesNo = FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Count(t => t.IsVisible && (t.Content as string) is "Yes" or "No");
                        Check(combos >= 2 && yesNo >= 2, $"16 questions: asked in the card ({combos} dropdowns, {yesNo} Yes/No buttons)");
                        var save = FindAll<Button>(p.View).SingleOrDefault(b => b.IsVisible && b.Content as string == ProjectQuestions.SaveWords(0));
                        Check(save is { IsEnabled: false }, "16 questions: Save is off until an answer is chosen (nothing is written before)");
                        var cardScoped = answerGroup.Rows.Any(r => views.Scoped.Contains(r.Id));
                        Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, EntryView.ScopeTag)) == cardScoped, $"16 questions: the scope note is in the card only when its own results say it ({cardScoped})");
                    });
                    var exits = rows.Groups.SelectMany(g => g.AllRows).First(r => r.Name.Contains("Two exits", StringComparison.Ordinal) && r.Name.Contains("APARTMENT SOUTH L1", StringComparison.Ordinal));
                    foreach (var why in new[] { false, true })
                        Step(make(theme, []), why ? "17b_detail_why_open_apartment" : "17_detail_apartment", 900, dark, p =>
                        {
                            p.Show(title, when, rows, Labels(apartment), questions);
                            p.OpenResult(exits.Id);
                            Settle(p.View);
                            var callout = FindAll<Border>(p.View).SingleOrDefault(b => b.IsVisible && Equals(b.Tag, DetailView.CalloutTag));
                            Check(callout is not null, "17 detail: one callout with the headline");
                            var asked = ResultViews.CardsOf(views, exits.Id).Count(c => c.Kind == FixKind.Answer);
                            Check(FindAll<Button>(p.View).Any(b => b.IsVisible && (b.Content as TextBlock)?.Text == $"Answer {asked} questions"), $"17 detail: Answer {asked} questions beside it");
                            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "MEASURED AGAINST THE LIMIT"), "17 detail: nothing measured, so no Measured block");
                            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "WHAT THE CODE SAYS"), "17 detail: What the code says");
                            if (why)
                            {
                                var link = FindAll<Button>(p.View).First(b => b.IsVisible && (b.Content as TextBlock)?.Text == "Why?");
                                link.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                                Settle(p.View);
                                Check(FindAll<StackPanel>(p.View).Any(s => s.IsVisible && Equals(s.Tag, DetailView.WhyTag)), "17b detail: Why? opens the checker's own words");
                            }
                        });
                    Step(make(theme, []), "18_detail_answer_goes_to_questions_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        p.OpenResult(exits.Id);
                        p.Answer();
                        Settle(p.View);
                        Check(FindAll<ComboBox>(p.View).Any(c => c.IsVisible), "18: Answer N questions goes back to the questions card, open");
                        // review round 1 of PR 5: with check sets the questions are asked inside each topic, so Answer opens
                        // the result's topic in Topics (never the retired What to fix, no view's button pressed), the
                        // keyboard on its first question there
                        // the calm pane (2026-12-07): its question among the top asks (the keyboard on it), else inside its
                        // topic under Details; the view switch is under Details, never a line pressed above the list
                        (IReadOnlyList<string> Keys, string? Focus)? way = CalmPane.AnswerWay(views, exits.Id, questions, null);
                        if (views.Sets is null)
                            way = ResultViewList.AnswerWay(views, exits.Id, questions, null) is { } old ? (old.Keys, old.Focus) : null;
                        var expected = views.Sets is not null ? ResultsViewKind.Topics : ResultsViewKind.WhatToFix;
                        Check(way is not null && p.View_ == expected, $"18: Answer opens {ResultViewList.Words(expected)} ({ResultViewList.Words(p.View_)})");
                        if (way is { Focus: { } focus })
                        {
                            Check(way.Value.Keys.All(p.IsOpen), "18: the result's question is open where it is asked");
                            var on = FindAll<ListBox>(p.View).First(l => l.IsVisible).SelectedItem;
                            Check(on is QuestionItem q && q.Entry.Key == focus || on is FixCardItem c && c.Entry.Key == focus,
                                  "18: the keyboard on the result's first question");
                        }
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
                    Step(make(theme, []), "16s_questions_scope_note_apartment", 1100, dark, p =>
                    {
                        p.Show(title, when, scopedRows, Labels(apartmentScoped), questions, view: ResultsViewKind.WhatToFix);
                        Settle(p.View);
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
                        Document = houseModel.Document, Marked = houseModel.Marked, DisplayUnits = houseModel.DisplayUnits,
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
                        Check(!FindAll<SetupView>(p.View).Any(v => v.IsVisible), "22: the form is hidden behind the progress");
                    });
                    var failures = new (string Name, CheckFailure Failure)[]
                    {
                        ("23_error_timeout", CheckFailures.Of(new WorkerTimeoutException("t") { Limit = TimeSpan.FromSeconds(60), Silent = true, Command = "check_site" },
                            "WorkerTimeoutException: The Gordium checker said nothing for 60 s while answering check_site (logged to C:\\x\\results.jsonl)")),
                        ("24_error_read", CheckFailures.ReadFailed("Nothing was checked: InvalidOperationException: boom (logged to C:\\x\\results.jsonl)")),
                        ("25_error_closed", CheckFailures.Closed()),
                        ("26_error_unreadable", CheckFailures.Of(new WorkerProtocolException("p"), "WorkerProtocolException: result.view.groups is null")),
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
                            if (name == "23_error_timeout")
                                Check(failure.Title == "The check took too long" && failure.Action == FailureAction.TryAgainWithMoreTime, "23: the check's own time-out, with more time");
                        });
                    Step(make(theme, []), "27_stale_slim_apartment", 740, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment), questions);
                        p.Stale();
                        Settle(p.View);
                        var banner = FindAll<StackPanel>(p.View).Single(s => s.IsVisible && Equals(s.Tag, ResultsView.StaleTag));
                        Check(!FindAll<Button>(banner).Any(), "27: the stale banner has no button (the header's is the one)");
                        // the calm pane: the verdict's line says the counts are the last check's
                        Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && (TextOf(t).Contains("needed review", StringComparison.Ordinal)
                                                                               || TextOf(t).StartsWith("Before the model changed: ", StringComparison.Ordinal))),
                              "27: counts in the past tense");
                        NoComplies(p.View, "27 stale slim");
                    });
                    Step(make(theme, []), "15_by_code_stale_apartment", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(apartment));
                        p.UseView(ResultsViewKind.ByCode);
                        p.Stale();
                        NoComplies(p.View, "15 By code stale");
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
                    if (views.Sets is not null)
                        FirstCardSteps(make, theme, dark, "twelve_unit", title, when, rows, Labels(twelve));
                    Step(make(theme, []), "31_by_code_twelve_unit", 900, dark, p =>
                    {
                        p.Show(title, when, rows, Labels(twelve));
                        p.UseView(ResultsViewKind.ByCode);
                        var bc = views.Code.Select((d, i) => (d, i)).FirstOrDefault(x => x.d.Title.StartsWith("2025 Building Code", StringComparison.Ordinal));
                        var ch10 = bc.d?.Children.Select((c, i) => (c, i)).FirstOrDefault(x => x.c.Number == "10");
                        Check(ch10 is { c: not null }, "twelve-unit By code: the Building Code's Chapter 10 is there to open");
                        if (ch10 is { c: not null } open)
                            p.Toggle($"/{bc.i}/{open.i}");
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
                            CalmChecks(p, rows, $"40 {tag}", failing);
                    });
                    // the calm pane (docs/decisions/2026-12-07_calm_pane.md): the stack to check by hand opened, then Details
                    if (views.Sets is not null)
                    {
                        Step(make(theme, []), $"40b_check_by_hand_open_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.Toggle(CalmPane.ByHandKey);
                            ScrollToItem(p.View, i => i is ByHandItem);
                            Check(views.Work.ByHand.Count == 0 || p.IsOpen(CalmPane.ByHandKey), $"40b {tag}: the stack to check by hand opens");
                            Check(views.Work.ByHand.Count == 0 || FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == ByHandEntry.Means),
                                  $"40b {tag}: the stack says what checking by hand means");
                        });
                        Step(make(theme, []), $"40c_details_open_{tag}", 900, dark, p =>
                        {
                            p.Show(title, when, rows, labels);
                            p.Toggle(CalmPane.DetailsKey);
                            ScrollToItem(p.View, i => i is DetailsTopItem);
                            Check(FindAll<ComboBox>(p.View).Any(c => c.IsVisible && Equals(c.Tag, ResultsView.CodeMenuTag)),
                                  $"40c {tag}: the phase menu under Details");
                            Check(FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, EntryView.TopicTag)),
                                  $"40c {tag}: the topics under Details");
                            Check(!FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, EntryView.PinnedFailsTag)),
                                  $"40c {tag}: the fails not pinned again under Details");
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
                            p.Sets(menuSets.Choice.Only("zoning", menuSets.Catalog));
                            Settle(p.View);
                            OpenDetails(p);                                  // the calm pane: the phase menu under Details
                            ScrollToItem(p.View, i => i is DetailsTopItem);
                            var menu = FindAll<ComboBox>(p.View).Single(c => Equals(c.Tag, ResultsView.CodeMenuTag));
                            Check(menu.SelectedItem is ComboBoxItem { Content: "Zoning" }, $"43 {tag}: the code menu shows Zoning");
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
                    // what Gordium suggests for a line drawn in the model: under its Why?, never on the count's line (the
                    // marks are in More facts now, no step of the form (decision 1), so the count may wrap)
                    if (blank.Lines.FirstOrDefault(l => SetupSteps.SuggestsLine(l) is not null) is { } suggested)
                        Step(make(theme, []), $"02b_setup_why_open_{tag}", 1000, dark, p =>
                        {
                            p.Setup(title, blank, new SetupDraft(), [SetupView.MoreKey, "why:" + suggested.Key]);   // the marks are in More (decision 1)
                            SuggestionsUnderWhy(p.View, $"02b {tag}", suggested);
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
                    // the error state, and stale
                    Step(make(theme, []), "10_error_house", 430, dark, p => p.Failed(CheckFailures.Of(new WorkerExitedException("exited", 1, ""),
                        CheckWords.CheckerStopped("the worker exited with code 1") + @" (logged to C:\Users\you\AppData\Local\Gordium\trial\results.jsonl)")));
                    Step(make(theme, []), "11_stale_house", 430, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Stale();
                        NoComplies(p.View, "11 stale");
                    });
                    // stale after What changed (its list has "now complies"): every glyph the clock, never green
                    Step(make(theme, []), "12_stale_what_changed_house", 900, dark, p =>
                    {
                        p.Show(title, when, rows, labels);
                        p.Show(title, when.AddMinutes(9), ResultRows.Build(houseAfter, "New Construction", [], null), afterLabels);
                        p.Stale();
                        NoComplies(p.View, "12 stale after What changed");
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
            Interaction.SetupWheelWithGapKept(im, isides, options);
            // #434's ticks start from no group chosen: the redesign's Filled picks R-2, one of the five facts (merge train 10)
            var noGroups = Filled(SetupScreen.Build(im, isides, options, new SetupDraft()), "apartment");
            noGroups.Forget(Marks.OccupancyGroups);
            Interaction.GroupTicks(im, isides, options, noGroups);
        }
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

    /// <summary>The calm Setup (docs/decisions/2026-12-07_calm_pane.md): each fact's help sentence is in the ⓘ beside its
    /// title, never a line under its box; the code is one line ("Checks against: … ›"), its card folded under it.</summary>
    private static void HelpInInfoCodeFolded(FrameworkElement view, string what)
    {
        Settle(view);
        var form = FindAll<SetupView>(view).Single();
        var infos = FindAll<TextBlock>(form).Where(t => t.IsVisible && Equals(t.Tag, SetupView.InfoTag)).ToList();
        var steps = FindAll<DockPanel>(form).Count(d => d.IsVisible && Equals(d.Tag, SetupView.StepTag));
        Check(infos.Count > 0 && infos.All(i => i.ToolTip is TextBlock tip && TextOf(tip).Length > 0),
              $"{what}: {infos.Count} facts' help in their ⓘ ({steps} steps)");
        Check(!FindAll<TextBlock>(form).Any(t => t.IsVisible && TextOf(t) == "ⓘ" && !Equals(t.Tag, SetupView.InfoTag)),
              $"{what}: no help line under a box");
        // the code's card drawn (the place has a codes list): its line is there, folded, at most two lines at this width
        var card = FindAll<StackPanel>(form).Any(x => Equals(x.Tag, SetupView.GoverningTag));
        var code = FindAll<Expander>(form).FirstOrDefault(x => Equals(x.Tag, SetupView.ChecksAgainstTag));
        Check(!card || code is { IsVisible: true, IsExpanded: false, Header: TextBlock h } && TextOf(h).StartsWith("Checks against: ", StringComparison.Ordinal)
                       && h.ActualHeight <= h.FontSize * 2.9,
              $"{what}: the code is one line, folded ({(code?.Header is TextBlock hh ? $"{hh.ActualHeight:0} px: {TextOf(hh)}" : card ? "missing" : "no card")})");
    }

    /// <summary>A line's suggestions are said under its Why? (opened), once: what Gordium suggests never rides on the
    /// count's line (where it once wrapped the count to three lines).</summary>
    private static void SuggestionsUnderWhy(FrameworkElement view, string what, ChecklistLine line)
    {
        Settle(view);
        var form = FindAll<SetupView>(view).Single();
        var said = SetupSteps.SuggestsLine(line)!;
        var texts = FindAll<TextBlock>(form).Where(t => t.IsVisible).ToList();
        var count = texts.Single(t => TextOf(t).StartsWith(SetupSteps.LineCount(line), StringComparison.Ordinal));
        var under = texts.Count(t => TextOf(t) == said);
        Check(under == 1 && !TextOf(count).Contains(said, StringComparison.Ordinal),
              $"{what}: \"{said}\" said {under} time(s), under Why?, not on the count's line (\"{TextOf(count)}\")");
    }

    /// <summary>No text in the review colour on a form with nothing set (UI polish change 8: status colours are for
    /// results; an empty field is a task, not a warning), other than a problem a field holds.</summary>
    private static void NoAmberOnEmptyFields(FrameworkElement view, string what)
    {
        Settle(view);
        var amber = ((SolidColorBrush)view.FindResource(PanelTokens.StatusReview)).Color;
        var said = FindAll<TextBlock>(view).Where(t => t.IsVisible && t.Foreground is SolidColorBrush b && b.Color == amber).Select(TextOf).ToList();
        Check(said.All(w => w.Contains("Choose", StringComparison.Ordinal) || w.Contains("Pick it", StringComparison.Ordinal)),
              $"{what}: no amber \"needed\" ({string.Join(" | ", said)})");
    }

    /// <summary>A stale pane shows no complies colour anywhere: no shape filled or stroked in status.pass.</summary>
    private static void NoComplies(FrameworkElement view, string what)
    {
        Settle(view);
        var pass = ((SolidColorBrush)view.FindResource(PanelTokens.StatusPass)).Color;
        var passGlyph = ((SolidColorBrush)view.FindResource(PanelTokens.StatusPassGlyph)).Color;      // the complies glyph's own ink
        bool Green(Brush? b) => b is SolidColorBrush c && (c.Color == pass || c.Color == passGlyph);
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

    internal static int Failures;

    /// <summary>Details opened (the calm pane: the phase menu and the topics are under it), drawn.</summary>
    static void OpenDetails(Pane p)
    {
        if (!p.IsOpen(CalmPane.DetailsKey))
            p.Toggle(CalmPane.DetailsKey);
        Settle(p.View);
    }

    /// <summary>The calm pane's checks (docs/decisions/2026-12-07_calm_pane.md) on a pane just shown: the verdict at the
    /// top over every rule, its count line saying the rules to check by hand, the fails stack first and open exactly
    /// when something fails, the code menu and the topics folded under Details, and no pass word while anything is open.</summary>
    static void CalmChecks(Pane p, ResultModel rows, string tag, bool failing)
    {
        Settle(p.View);
        var verdict = CalmPane.Verdict(rows, new DateTime(2026, 12, 1, 9, 30, 0));
        var box = FindAll<StackPanel>(p.View).FirstOrDefault(b => b.IsVisible && Equals(b.Tag, ResultsView.VerdictTag));
        Check(box is not null && FindAll<TextBlock>(box).Any(t => TextOf(t) == verdict.Title), $"{tag}: the verdict at the top ({verdict.Title})");
        var work = rows.Views!.Work;
        Check(work.ByHand.Count == 0 || FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).Contains($"{work.ByHand.Count} to check by hand", StringComparison.Ordinal)),
              $"{tag}: the count line says the {work.ByHand.Count} rules to check by hand");
        Check(FindAll<FrameworkElement>(p.View).Any(e => e.IsVisible && Equals(e.Tag, EntryView.FailsHeadTag)) == failing,
              $"{tag}: the fails stack shown exactly when something fails ({failing})");
        Check(!FindAll<ComboBox>(p.View).Any(c => c.IsVisible && Equals(c.Tag, ResultsView.CodeMenuTag)), $"{tag}: the code menu folded under Details");
        Check(!FindAll<DockPanel>(p.View).Any(d => d.IsVisible && Equals(d.Tag, EntryView.TopicTag)), $"{tag}: the topics folded under Details");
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

    /// <summary>"What should Gordium check first?" on a building's first check: the card (the results wait under it),
    /// its fold of the topics that don't apply opened, a tick changed (the card drawn again, the results still waiting),
    /// and Show results (the card gone, the results listed for the choice, the choice kept for the team).</summary>
    private static void FirstCardSteps(Func<PanelTheme, List<string>, Pane> make, PanelTheme theme, bool dark, string tag, string title,
                                       DateTime when, ResultModel rows, IReadOnlyDictionary<string, string> labels)
    {
        var views = rows.Views!;
        var card = CheckFirst.Of(views, CheckFirst.FirstChoice(views.Sets!.Catalog))!;
        Step(make(theme, []), $"13g_first_card_{tag}", 900, dark, p =>
        {
            p.Show(title, when, rows, labels, chooseFirst: true);
            Settle(p.View);
            Check(p.ShowsFirstCard, $"13g {tag}: the first check opens on the card");
            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFirst.Title), $"13g {tag}: the card's title");
            Check(!FindAll<ListBox>(p.View).Any(l => l.IsVisible), $"13g {tag}: no result is listed under the card");
            var boxes = FindAll<CheckBox>(p.View).Where(b => b.IsVisible && b.Tag is string s && s.StartsWith("set:", StringComparison.Ordinal)).ToList();
            Check(boxes.Count == card.Applying.Count, $"13g {tag}: one tick per topic that applies ({boxes.Count} of {card.Applying.Count})");
            Check(boxes.Count(b => b.IsChecked == true) == card.OnCount, $"13g {tag}: design development's topics ticked ({card.OnCount})");
            Check(FindAll<System.Windows.Controls.Primitives.ToggleButton>(p.View).Any(b => b.IsVisible && Equals(b.Tag, "preset:design_development") && b.IsChecked == true),
                  $"13g {tag}: Design development pressed");
            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFirst.Foot), $"13g {tag}: the safety line");
            // every reason wraps inside the pane, and every rule count is whole on screen (the first renders cut both)
            var paneRight = p.View.ActualWidth;
            Check(card.Applying.All(t => FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x) == t.Reason
                                                                             && x.TranslatePoint(new Point(x.ActualWidth, 0), p.View).X <= paneRight + 0.5)),
                  $"13g {tag}: each topic's reason wraps inside the pane");
            Check(card.Applying.All(t => FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x) == t.RulesWords
                                                                             && x.TranslatePoint(new Point(x.ActualWidth, 0), p.View).X <= paneRight + 0.5)),
                  $"13g {tag}: each topic's rule count is on screen whole");
            if (card.NotApplyingWords is { } words)
                Check(FindAll<Expander>(p.View).Any(x => x.IsVisible && x.IsExpanded == false && Equals(x.Tag, "not_applying")),
                      $"13g {tag}: {words}, folded");
            // review round 4: a click on a ticked topic's words unticks it, as a click on its box does
            var tickedTopic = card.Applying.First(t => t.On);
            var topicWords = FindAll<StackPanel>(p.View).First(sp => sp.IsVisible && sp.Children.OfType<TextBlock>().Any(x => TextOf(x) == tickedTopic.Reason));
            topicWords.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                             { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Settle(p.View);
            Check(FindAll<CheckBox>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "set:" + tickedTopic.Set.Key)).IsChecked == false
                  && FindAll<CheckBox>(p.View).Count(b => b.IsVisible && b.Tag is string tg && tg.StartsWith("set:", StringComparison.Ordinal) && b.IsChecked == true) == card.OnCount - 1,
                  $"13g {tag}: a click on a topic's words unticks it");
            // review round 1: a result opened from elsewhere (the selection strip) never replaces the card
            p.OpenResult(views.Fix.SelectMany(g => g.Rows).First().Id);
            p.OpenRow(views.Fix.SelectMany(g => g.Rows).First().Id);
            Settle(p.View);
            Check(p.ShowsFirstCard, $"13g {tag}: a result opened while the card is up leaves the card as it is");
        });
        if (card.NotApplying.Count > 0)
            Step(make(theme, []), $"13h_first_card_not_applying_open_{tag}", 900, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                Settle(p.View);
                FindAll<Expander>(p.View).Single(x => Equals(x.Tag, "not_applying")).IsExpanded = true;
                Settle(p.View);
                Check(card.NotApplying.All(t => FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x) == t.Reason)),
                      $"13h {tag}: each topic that doesn't apply says why");
            });
        // PR 3: drag a topic on the card (escape windows to the top), Show results: the topics in that order, the
        // order kept with the choice; Next topic; a check again lands back on the topic the architect was in; and
        // "Reorder or change topics" brings the card back, with Cancel
        if (card.Applying.Count(t => t.On) >= 2)
        {
            var ticked = card.Applying.Where(t => t.On).Select(t => t.Set.Key).ToList();
            var last = ticked[^1];
            var sawn = new List<string>();
            Step(make(theme, sawn), $"13m_first_card_reordered_{tag}", 900, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                p.DropTopic(last, card.Applying[0].Set.Key, after: false);
                Settle(p.View);
                var first = FindAll<CheckBox>(p.View).First(b => b.IsVisible && b.Tag is string s && s.StartsWith("set:", StringComparison.Ordinal));
                Check(Equals(first.Tag, "set:" + last), $"13m {tag}: the topic dragged to the top is listed first");
                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == CheckFirst.OrderWords), $"13m {tag}: the card says how to reorder");
            });
            Step(make(theme, sawn), $"13n_topics_in_your_order_{tag}", 1100, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                p.DropTopic(last, card.Applying[0].Set.Key, after: false);
                Settle(p.View);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Settle(p.View);
                OpenDetails(p);                     // the calm pane: the topics are under Details (2026-12-07)
                Check(p.View_ == ResultsViewKind.Topics, $"13n {tag}: the results open by topic");
                Check(sawn.Any(a => a.StartsWith("sets preset=design_development; order=" + last + ",", StringComparison.Ordinal)),
                      $"13n {tag}: the order kept with the choice on Project Information");
                ScrollToItem(p.View, i => i is TopicItem);       // under Details, past the stacks (the twelve-unit's are long)
                var heads = FindAll<DockPanel>(p.View).Where(d => d.IsVisible && Equals(d.Tag, EntryView.TopicTag)).ToList();
                Check(heads.Count > 0 && FindAll<TextBlock>(heads[0]).Any(t => TextOf(t).StartsWith("1 · ", StringComparison.Ordinal)
                                                                             && TextOf(t).EndsWith(card.Applying.Single(x => x.Set.Key == last).Set.Name, StringComparison.Ordinal)),
                      $"13n {tag}: the dragged topic is topic 1");
                Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith(ResultViews.AllComply, StringComparison.Ordinal)),
                      $"13n {tag}: never complies with topics off");
                // Summary and Export to Excel in the results' foot (PR 7 of the redesign), saying the stamp they print
                Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, ResultsView.ExportTag))
                      && FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == "Partial check" && (t.ToolTip as string ?? "").StartsWith("The Summary says \u201CPartial check\u201D", StringComparison.Ordinal))
                      && FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Content, "Export to Excel")),
                      $"13n {tag}: Summary and Export to Excel at the results' foot, saying Partial check");
                // one line at the pane's width (review round 4 of PR 7: the sentence wrapped to four lines under the list)
                var foot = FindAll<Border>(p.View).First(b => b.IsVisible && Equals(b.Tag, ResultsView.ExportTag));
                var button = FindAll<Button>(foot).First(b => Equals(b.Content, "Export to Excel"));
                Check(foot.ActualHeight <= button.ActualHeight + foot.Padding.Top + foot.Padding.Bottom + foot.BorderThickness.Top + 2,
                      $"13n {tag}: the export foot is one line ({foot.ActualHeight:0} px, its button {button.ActualHeight:0} px)");
            });
            // the questions inside each topic (Ben's decision of 2026-12-06): the first topic on with asks, opened: at most
            // three asked before its results, the rest folded under "N more questions"
            Step(make(theme, []), $"13r_topic_asks_{tag}", 1100, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Settle(p.View);
                OpenDetails(p);                     // the calm pane: the topics are under Details (2026-12-07)
                var filtered = ResultViews.Filtered(views, CheckFirst.FirstChoice(views.Sets!.Catalog));
                var topics = TopicView.Of(filtered)!;
                // both apartments have topics whose results wait on a question or a mark: none asking is a fail (review
                // round 1), never a step passed without checking anything
                var asked = topics.On.FirstOrDefault(b => TopicAsks.Of(filtered, b, null, null).More.Count > 0)
                            ?? topics.On.FirstOrDefault(b => TopicAsks.Of(filtered, b, null, null).First.Count > 0);
                Check(asked is not null, $"13r {tag}: a topic on asks what its results wait on");
                if (asked is null)
                    return;
                if (!p.IsOpen(asked.Key))
                    p.Toggle(asked.Key);
                Settle(p.View);
                ScrollToItem(p.View, i => i is TopicAskItem);
                Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && Equals(t.Tag, EntryView.TopicAskTag)), $"13r {tag}: the topic says what its answers settle");
                // what the pane lists under the topic (its items, drawn or scrolled away), counted, not the model asked again
                // (review round 1): its asks before "N more questions", at most three, at least one
                var prefix = ResultViewList.TopicAskKey(asked) + "|";
                var listed = FindAll<ListBox>(p.View).Where(l => l.IsVisible).SelectMany(l => l.Items.Cast<object>()).ToList();
                var drawn = listed.Count(i => i is QuestionItem q && q.Entry.Key.StartsWith(prefix, StringComparison.Ordinal)
                                              || i is FixCardItem c && c.Entry.Key.StartsWith(prefix, StringComparison.Ordinal));
                Check(drawn is >= 1 and <= TopicAsks.Shown, $"13r {tag}: at most {TopicAsks.Shown} asked at once ({drawn} listed)");
                Check(listed.OfType<MoreQuestionsItem>().Any(m => m.Entry.Key == ResultViewList.TopicAskMoreKey(asked))
                      == (TopicAsks.Of(filtered, asked, null, null).More.Count > 0), $"13r {tag}: the rest folded under \"N more questions\"");
            });
            // one line per rule (Ben's decision 5 of 2026-12-06; PR 6 review round 1: drawn and checked): the first topic on
            // with a rule in several places, opened; its line drawn by its tag, saying its name and how many places, the
            // places counted again here from the topic's own results
            Step(make(theme, []), $"13s_rule_lines_{tag}", 1100, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Settle(p.View);
                OpenDetails(p);                     // the calm pane: the topics are under Details (2026-12-07)
                var topics = TopicView.Of(ResultViews.Filtered(views, CheckFirst.FirstChoice(views.Sets!.Catalog)))!;
                var box = topics.On.FirstOrDefault(b => b.Rows.GroupBy(r => r.RuleKey).Any(g => g.Count() > 1));
                Check(box is not null, $"13s {tag}: a topic on has a rule in several places");
                if (box is null)
                    return;
                if (!p.IsOpen(box.Key))
                    p.Toggle(box.Key);
                Settle(p.View);
                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                var item = list.Items.OfType<RuleLineItem>().FirstOrDefault(i => i.Entry.Key.Contains(box.Key, StringComparison.Ordinal));
                Check(item is not null, $"13s {tag}: the topic lists a rule's line");
                if (item is null)
                    return;
                var places = box.Rows.Count(r => r.RuleKey == item.Entry.Rule);
                Check(item.Entry.Places.Count == places && places > 1, $"13s {tag}: the line holds the rule's {places} places in the topic ({item.Entry.Places.Count})");
                list.ScrollIntoView(item);
                Settle(p.View);
                var drawn = FindAll<FrameworkElement>(p.View).Where(e => e.IsVisible && Equals(e.Tag, EntryView.RuleLineTag)).ToList();
                Check(drawn.Any(d => FindAll<TextBlock>(d).Any(t => TextOf(t) == item.Entry.Name)
                                     && FindAll<TextBlock>(d).Any(t => TextOf(t) == item.Entry.PlacesWords
                                                                       && t.Text.StartsWith($"{places} places", StringComparison.Ordinal))),
                      $"13s {tag}: the line drawn says \"{item.Entry.Name}\", \"{item.Entry.PlacesWords}\" ({drawn.Count} lines drawn)");
            });
            Step(make(theme, []), $"13o_topics_next_topic_{tag}", 1100, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Settle(p.View);
                OpenDetails(p);                     // the calm pane: the topics are under Details (2026-12-07)
                var topics = TopicView.Of(ResultViews.Filtered(views, CheckFirst.FirstChoice(views.Sets!.Catalog)))!;
                p.NextTopic(topics.On[0].Key, topics.On[1].Key);
                Settle(p.View);
                Check(FindAll<StackPanel>(p.View).Count(s => s.IsVisible && Equals(s.Tag, EntryView.TopicNextTag)) >= 1, $"13o {tag}: Next topic at the foot of an open topic");
                // the foot is the list's last entry: scrolled to, as the architect would (a virtualized list draws only
                // what is in view: the first CI renders looked for it unscrolled)
                var list = FindAll<ListBox>(p.View).First(l => l.IsVisible);
                list.ScrollIntoView(list.Items[^1]);
                Settle(p.View);
                Check(FindAll<Border>(p.View).Any(b => b.IsVisible && b.Child is StackPanel { Tag: var t } && Equals(t, EntryView.StillOpenTag)) || topics.StillOpen is null,
                      $"13o {tag}: what is still open, said at the foot");
                // UX audit 2026-12-06: a topic turned off says it is off and what isn't shown, never "Nothing fails", and
                // with nothing failing it wears no status glyph
                Check(!FindAll<TextBlock>(p.View).Any(x => x.IsVisible && TextOf(x) == "Nothing fails"), $"13o {tag}: no topic off says nothing fails");
                // the topics off folded into one line (Ben's decision 4 of 2026-12-06), saying what isn't reviewed there;
                // opened, each topic off says Off and how many of its results aren't shown (review round 1 of PR 5: this
                // looked for the topics off unfolded)
                var offBoxes = topics.Topics.Where(t => !t.On && t.Set is not null).ToList();
                if (offBoxes.Count > 0)
                {
                    ScrollToItem(p.View, i => i is OffTopicsItem);
                    Check(FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, EntryView.OffTopicsTag)),
                          $"13o {tag}: the topics off folded into one line");
                    p.Toggle(ResultViewList.OffTopicsKey);
                    ScrollToItem(p.View, i => i is TopicItem t && t.Entry.Key == offBoxes[0].Key);
                    Check(offBoxes.Where(t => t.Fails == 0).All(t => t.Badge(false).StartsWith("Off: ", StringComparison.Ordinal))
                          && FindAll<Border>(p.View).Any(b => b.IsVisible && Equals(b.Tag, EntryView.TopicOffTag)),
                          $"13o {tag}: opened, each topic off says Off and how many of its results aren't shown");
                }
            });
            Step(make(theme, []), $"13p_check_again_lands_on_the_topic_{tag}", 1100, dark, p =>
            {
                // a project's key, as Revit gives every document one: the view kept for the project is what a check
                // again shows (eval of 2026-12-06: with no key the check again showed the chapters, and IsOpen passed
                // on the topic's key alone)
                var project = $"render:13p_{tag}";
                p.Show(title, when, rows, labels, key: project, chooseFirst: true);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Settle(p.View);
                OpenDetails(p);                     // the calm pane: the topics are under Details (2026-12-07)
                Check(p.View_ == ResultsViewKind.Topics, $"13p {tag}: Show results opens the Topics view");
                var topics = TopicView.Of(ResultViews.Filtered(views, CheckFirst.FirstChoice(views.Sets!.Catalog)))!;
                var third = topics.On[Math.Min(2, topics.On.Count - 1)];
                p.Toggle(third.Key);
                // a check again: the same project, later
                p.Show(title, when.AddMinutes(5), rows, labels, key: project);
                Settle(p.View);
                Check(p.View_ == ResultsViewKind.Topics, $"13p {tag}: a check again stays in the Topics view");
                Check(p.IsOpen(third.Key), $"13p {tag}: a check again opens the topic the architect was in");
            });
            Step(make(theme, []), $"13q_reorder_again_{tag}", 900, dark, p =>
            {
                p.Show(title, when, rows, labels, chooseFirst: true);
                FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                p.ChooseTopics();
                Settle(p.View);
                Check(p.ShowsFirstCard, $"13q {tag}: Reorder or change topics brings the card back");
                Check(FindAll<Button>(p.View).Any(b => b.IsVisible && Equals(b.Tag, "cancel")), $"13q {tag}: with Cancel");
            });
        }
        // review round 3: a first check gone stale shows no card (its counts would read as current); checked again, it does
        Step(make(theme, []), $"13h2_first_card_held_while_stale_{tag}", 900, dark, p =>
        {
            p.Show(title, when, rows, labels, chooseFirst: true);
            Settle(p.View);
            Check(p.ShowsFirstCard, $"13h2 {tag}: the card, before the model changes");
            p.Stale();
            Settle(p.View);
            Check(!p.ShowsFirstCard, $"13h2 {tag}: stale, no card");
            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t) == card.IntroWords) == false, $"13h2 {tag}: stale, no card's words");
            p.Show(title, when.AddMinutes(5), rows, labels, chooseFirst: true);
            Settle(p.View);
            Check(p.ShowsFirstCard, $"13h2 {tag}: checked again, the card");
        });
        var asked = new List<string>();
        Step(make(theme, asked), $"13i_first_card_shown_{tag}", 900, dark, p =>
        {
            p.Show(title, when, rows, labels, chooseFirst: true);
            Settle(p.View);
            var show = FindAll<Button>(p.View).Single(b => b.IsVisible && Equals(b.Tag, "show"));
            show.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Settle(p.View);
            Check(!p.ShowsFirstCard, $"13i {tag}: Show results takes the card away");
            Check(p.ShownSets is { } s && s.Choice.PresetShown(s.Catalog) == "design_development", $"13i {tag}: the results listed for design development");
            Check(asked.Contains("sets preset=design_development"), $"13i {tag}: the choice kept on Project Information");
            // the calm pane: the header names the phase; its menu is under Details
            Check(FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).EndsWith("· Design development", StringComparison.Ordinal)),
                  $"13i {tag}: the header names the phase");
            OpenDetails(p);
            ScrollToItem(p.View, i => i is DetailsTopItem);
            var menu = FindAll<ComboBox>(p.View).Single(c => Equals(c.Tag, ResultsView.CodeMenuTag));
            Check(menu.SelectedItem is ComboBoxItem { Content: string picked } && picked == "Design development", $"13i {tag}: the code menu says the phase");
            Check(!FindAll<TextBlock>(p.View).Any(t => t.IsVisible && TextOf(t).StartsWith(ResultViews.AllComply, StringComparison.Ordinal)),
                  $"13i {tag}: never complies with topics off");
        });
    }

    /// <summary>Whether two brushes paint the same colour (a resource reference may hand back a copy).</summary>
    private static bool SameInk(Brush? a, Brush b) => a is SolidColorBrush x && b is SolidColorBrush y && x.Color == y.Color;

    internal static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok)
            Failures++;
    }

    private static void Step(Pane pane, string name, int height, bool dark, Action<Pane> act, int width = 340)
    {
        var window = new Window
        {
            Content = pane.View, Width = width, Height = height, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        act(pane);
        Settle(pane.View);
        var file = $"{name}_built{(height == 430 ? "" : "_" + height)}{(dark ? "_dark" : "")}.png";
        Render(pane.View, Path.Combine(_out, file));
        var (words, buttons) = Measure(pane.View);
        var welcome = FindAll<TextBlock>(pane.View).Any(t => t.IsVisible && TextOf(t) == PaneWords.WelcomeTitle);
        Check(welcome == name is "01_welcome" or "09_just_runs_house", $"{file}: the welcome {(welcome ? "shows" : "doesn't show")} (only before the first results, never over them)");
        var (shown, total, cards) = pane.Cards;
        Numbers.AppendLine($"{name}\t{(dark ? "dark" : "light")}\t{height}\t{words}\t{buttons}\t{shown}\t{total}\t{cards}");
        Console.WriteLine($"{file}: {words} words, {buttons} buttons, fixes {shown}/{total} of {cards} cause cards");
        window.Close();
    }

    internal static void Settle(FrameworkElement v)
    {
        for (var i = 0; i < 3; i++)
        {
            v.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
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

    internal static CheckResult Load(string path)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        return (CheckResult)typeof(CheckResult).GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new WorkerAnswer(doc.RootElement.GetProperty("result"), About)])!;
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
        return (j.GetProperty("title").GetString()!, new RevitModel { Document = file, Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>() }, sides);
    }
}
