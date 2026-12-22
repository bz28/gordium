using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

using Gordium.Revit.Addin;

/// <summary>
/// How long showing an answer takes, from the checker's real answers (the pane's draw, 2026-12-14): the steps of
/// Revit's "show" (CheckProject.Answer's rows and words, then the pane's own Show, laid out and drawn), with the
/// answer's own names for the labels in place of Revit's, each the median of five runs after one to warm up, per
/// answer. What the show reads from Revit itself (each element's label, the project's marks) is in the check's log
/// line (show_answer_s, show_marks), measured in Revit.
/// <c>Gordium.Revit.PaneRenders &lt;out&gt; --timing</c>: a table on the console and in pane_timing.tsv; then the Setup
/// form's own (GOD-126: an answer draws the whole form again), in setup_timing.tsv (<see cref="Setup"/>).
/// </summary>
internal static class Timing
{
    internal static int Run(string output, string answers, PlaceOptions options, RevitModel model, List<OpeningSides> sides)
    {
        var table = new StringBuilder("answer\tresults\trows_ms\twords_ms\tpane_show_ms\tpane_drawn_ms\ttotal_ms\n");
        foreach (var name in new[] { "ithaca_106_house_check_answer.json", "children_odyssey_check_answer.json",
                                     "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, name);
            if (!File.Exists(path))
            {
                Console.WriteLine($"timing: {name} not there, left out");
                continue;
            }
            var answer = Program.Load(path);
            var labels = Program.Labels(answer);
            var runs = new List<double[]>();
            for (var n = 0; n < 6; n++)
            {
                var times = Once(answer, labels);
                if (n > 0)                                                    // the first warms up (the JIT is not the pane's)
                    runs.Add(times);
            }
            double Median(int i) => runs.Select(r => r[i]).Order().ElementAt(runs.Count / 2);
            var line = $"{Path.GetFileNameWithoutExtension(name)}\t{answer.Items.Count}\t{Median(0):F0}\t{Median(1):F0}\t{Median(2):F0}\t{Median(3):F0}\t{Median(4):F0}";
            table.AppendLine(line);
            Console.WriteLine("timing: " + line);
        }
        File.WriteAllText(Path.Combine(output, "pane_timing.tsv"), table.ToString(), new UTF8Encoding(false));
        Console.Write(table);
        Setup(output, answers, options, model, sides);
        return 0;
    }

    /// <summary>The columns of setup_timing.tsv, in order.</summary>
    internal static readonly string[] SetupColumns =
        ["answer", "facts", "form_elements", "screen_build_ms", "first_draw_ms", "yes_no_ms", "menu_open_ms", "menu_choice_ms",
         "fold_open_ms", "fold_close_ms", "search_key_ms"];

    /// <summary>
    /// How long the Setup form takes to answer a click (GOD-126, measured before its fixes), on its More facts step: the
    /// four-unit apartment's form (the Revit request's model the Setup renders draw) with each answer's own counts of what
    /// each fact settles (its setup_facts and setup_fact_rules, as SetupFlow reads them after a check), so the twelve-unit's
    /// form is the one with the most facts listed. Each action goes through the form's own controls and handlers, which do
    /// what SetupFlow's do, timed until the form is laid out and the pane's thread idle, as <see cref="Once"/> times the
    /// results: the form's first draw (the screen built, ShowSetup); a Yes / No toggle answered and a choice made in a
    /// "Choose… ▾" menu, each redrawing the whole form (the draft changed, the screen built again, ResultsView.RedrawSetup:
    /// a new form); a menu opened, a closed topic's fold opened then closed, and one key typed in the search (from empty:
    /// the topics with a match open), each changing the form in place (no redraw). The answer and the choice are always a
    /// change (the toggle's other side from what it shows, a choice not the one shown); one that changed nothing (the
    /// draft not changed, or no new form) is n/a, never a time. Each the median of five runs after one to warm up.
    /// Revit's own share (reading the model, its window) is in the Revit log (setup_click_ms).
    /// </summary>
    private static void Setup(string output, string answers, PlaceOptions options, RevitModel model, List<OpeningSides> sides)
    {
        var table = new StringBuilder(string.Join("\t", SetupColumns) + "\n");
        foreach (var name in new[] { "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, name);
            if (!File.Exists(path))
            {
                Console.WriteLine($"setup timing: {name} not there, left out");
                continue;
            }
            var raw = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("result").Clone();
            var settles = SetupSettles.Read(raw);
            var rules = SetupSettles.ReadRules(raw);
            SetupScreen Build(SetupDraft draft) => SetupScreen.Build(model, sides, options, draft, settles: settles, settleRules: rules);
            var runs = new List<double[]>();
            var (facts, elements) = (0, 0);
            for (var n = 0; n < 6; n++)
            {
                var (times, f, e) = SetupOnce(Build);
                (facts, elements) = (f, e);
                if (n > 0)                                                    // the first warms up
                    runs.Add(times);
            }
            string Median(int i)
            {
                var got = runs.Select(r => r[i]).Where(t => !double.IsNaN(t)).Order().ToList();
                return got.Count == 0 ? "n/a" : got[got.Count / 2].ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            }
            var line = string.Join("\t", new[] { Path.GetFileNameWithoutExtension(name), facts.ToString(System.Globalization.CultureInfo.InvariantCulture),
                                                 elements.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                                         .Concat(Enumerable.Range(0, SetupColumns.Length - 3).Select(Median)));
            table.AppendLine(line);
            Console.WriteLine("setup timing: " + line);
        }
        File.WriteAllText(Path.Combine(output, "setup_timing.tsv"), table.ToString(), new UTF8Encoding(false));
        Console.Write(table);
    }

    /// <summary>One run on a new pane: the form drawn on More facts, then each action once. Milliseconds of each (NaN where
    /// the form has no such control, or an answer changed nothing), the facts the step lists, and the form's elements once drawn (its size).</summary>
    private static (double[] Times, int Facts, int Elements) SetupOnce(Func<SetupDraft, SetupScreen> build)
    {
        var draft = new SetupDraft();
        var open = new HashSet<string> { SetupPages.MoreFactsKey };
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        // the flow's handlers for what these actions reach (SetupFlow.Handlers): the draft changed, then Redraw, which
        // builds the screen again and draws the whole form anew (the answers counted, to tell a change from a no-op)
        SetupHandlers? h = null;
        var changes = 0;
        void Redraw() => view.RedrawSetup(build(draft), draft, h!, null, open);
        h = new SetupHandlers((mark, value) => { draft.Choose(mark, value); changes++; Redraw(); }, (_, _) => { }, () => { }, () => { }, _ => { }, _ => { },
                              () => { }, () => { }, () => { }, Redraw)
        {
            Forget = mark => { draft.Forget(mark); changes++; Redraw(); },
            Page = (page, from) => { SetupPages.Show(open, page, from); Redraw(); },
        };
        var window = new Window
        {
            Content = view, Width = 340, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        Program.Settle(view);
        var times = Enumerable.Repeat(double.NaN, SetupColumns.Length - 3).ToArray();
        var clock = Stopwatch.StartNew();
        var screen = build(draft);
        times[0] = clock.Elapsed.TotalMilliseconds;                         // screen_build_ms
        view.ShowSetup("Timing", screen, draft, h, null, open);
        Program.Settle(view);
        times[1] = clock.Elapsed.TotalMilliseconds;                         // first_draw_ms (the build with it)
        var facts = MoreFacts.Items(screen, draft).Count + BuildingChecklist.Items(screen).Count;
        SetupView Form() => Program.FindAll<SetupView>(view).Single();
        var elements = Program.FindAll<FrameworkElement>(Form()).Count();
        double Timed(Action act)
        {
            var c = Stopwatch.StartNew();
            act();
            Program.Settle(view);
            return c.Elapsed.TotalMilliseconds;
        }
        // an answer timed only when it took: the draft changed and the form drawn anew; else NaN (n/a), never a no-op's time
        double Answered(Action act)
        {
            var (before, form) = (changes, Form());
            var t = Timed(act);
            return changes > before && !ReferenceEquals(Form(), form) ? t : double.NaN;
        }
        // a control shown: its topic's fold opened first when closed (not timed), as the architect opens it to reach it
        Button? Shown(string tag)
        {
            var b = Program.FindAll<Button>(Form()).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, tag));
            if (b is not null)
                return b;
            foreach (var fold in Program.FindAll<Expander>(Form()).Where(x => x.IsVisible && Equals(x.Tag, MoreFactsStep.TopicTag) && !x.IsExpanded).ToList())
            {
                fold.IsExpanded = true;
                Program.Settle(view);
                if (Program.FindAll<Button>(Form()).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, tag)) is { } found)
                    return found;
            }
            return null;
        }
        // (a) a Yes / No answered: the toggle's own key handler, as a click on the side it doesn't show answers it (N when
        // it shows Yes, else Y: Yes on a blank or a No)
        if (Shown(AnswerSwitch.ToggleTag) is { } toggle && PresentationSource.FromVisual(toggle) is { } source)
        {
            var key = System.Windows.Automation.AutomationProperties.GetItemStatus(toggle) == YesNoToggle.Words(ToggleFace.Yes) ? Key.N : Key.Y;
            times[2] = Answered(() => toggle.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent }));
        }
        // (b) a "Choose… ▾" menu: opened by its click (in place), then a choice other than the one it shows (drawn
        // semibold) clicked (the menu closes, as a click closes it)
        if (Shown(AnswerSwitch.MenuTag) is { ContextMenu: { } menu } button)
        {
            times[3] = Timed(() => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button)));
            if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled && !Equals(i.Tag, AnswerSwitch.ClearTag) && i.FontWeight != FontWeights.SemiBold) is { } item)
                times[4] = Answered(() =>
                {
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
                    menu.IsOpen = false;
                });
            menu.IsOpen = false;
        }
        // (c) a topic's fold opened, then closed (a closed one: the first is open): in place, the form not drawn again
        if (Program.FindAll<Expander>(Form()).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, MoreFactsStep.TopicTag) && !x.IsExpanded) is { } topic)
        {
            times[5] = Timed(() => topic.IsExpanded = true);
            times[6] = Timed(() => topic.IsExpanded = false);
        }
        // (d) one key typed in the search, from empty: in place, the form not drawn again
        if (Program.FindAll<TextBox>(Form()).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, MoreFactsStep.SearchTag)) is { } search)
            times[7] = Timed(() => search.Text = "s");
        window.Close();
        return (times, facts, elements);
    }

    /// <summary>One show of <paramref name="answer"/>, as CheckProject.Answered shows it: its rows, its words (the pane's
    /// and the text file's, every row), then a new pane given it and drawn. Milliseconds of each, and in all.</summary>
    private static double[] Once(CheckResult answer, IReadOnlyDictionary<string, string> labels)
    {
        var clock = Stopwatch.StartNew();
        var model = ResultRows.Build(answer, "New Construction", [], null);
        var rows = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        string? Label(string uid) => labels.TryGetValue(uid, out var l) ? l : null;
        _ = ResultText.Format(answer, "New Construction", [], null, Label) with { Counts = model.CountsSaid };
        _ = (ResultText.Format(answer, "New Construction", [], null, Label, maxOtherRows: int.MaxValue) with { Counts = model.CountsSaid }).ToString();
        var words = clock.Elapsed.TotalMilliseconds;
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = new Window
        {
            Content = view, Width = 340, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        Program.Settle(view);
        clock.Restart();
        view.EndProgress();
        view.Show(new PanelContent("Timing", DateTime.Now, model, [], 0, labels, "", ""));
        var show = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        Program.Settle(view);                                              // laid out and drawn, as Revit's pane draws it
        var drawn = clock.Elapsed.TotalMilliseconds;
        window.Close();
        return [rows, words, show, drawn, rows + words + show + drawn];
    }
}
