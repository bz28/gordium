using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

/// <summary>
/// GOD-53 (Iwo: "When I type 'alteration' in More facts, the search box lags behind my typing. Keep the text and caret
/// responsive and show results for the latest query, including when I paste or clear it"): the search never filters in a
/// keystroke. Each keystroke keeps the box's text and caret at once, and the search is applied once typing pauses
/// (<see cref="MoreFactsStep.SearchPause"/>, Ben's 120 ms), on the latest text; Enter, Tab, a click in the step, or the
/// keyboard leaving the box, applies it at once. Pinned on the four-unit and twelve-unit answers' forms, one topic open and every topic open:
/// <list type="number">
/// <item>typing "alteration" a letter at a time: no search applied in any keystroke (no row, no topic changed), the box
/// holding every letter with its caret at the end and the keyboard; after the pause, one search applied, on
/// "alteration";</item>
/// <item>each way of ending (the pause after typing, a paste, the box emptied, Enter, Tab, a click in the step, a click in
/// the box itself, the keyboard taken elsewhere, within the pause) ends on the form the latest text gives when applied at once (a form drawn
/// with that search kept); Tab never leaves the keyboard on a line the search hides, with a match after the box or none
/// (review round 2); a click in the step within the pause is spent on the search, never opening or shutting the fold it
/// landed on (review round 2); a click in the box only places the caret (review round 3).</item>
/// </list>
/// The keystroke's time and the search's are printed, never checked (a machine's speed is no pass or fail).
/// </summary>
internal static class SearchTyping
{
    private const string Word = "alteration";

    internal static void Run(RevitModel model, List<OpeningSides> sides, PlaceOptions options, string answers, Func<SetupDraft> filled)
    {
        foreach (var name in new[] { "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, name);
            if (!File.Exists(path))
            {
                // on CI every answer is made first: one missing is a failed check, never a check quietly left out
                if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                    Program.Check(false, $"GOD-53 search: {name} missing");
                else
                    Console.WriteLine($"GOD-53 search: {name} not there, left out");
                continue;
            }
            var raw = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("result").Clone();
            var settles = SetupSettles.Read(raw);
            var rules = SetupSettles.ReadRules(raw);
            SetupScreen Build(SetupDraft d) => SetupScreen.Build(model, sides, options, d, settles: settles, settleRules: rules);
            var label = Path.GetFileNameWithoutExtension(name).Replace("_check_answer", "", StringComparison.Ordinal);
            foreach (var allOpen in new[] { false, true })
            {
                var what = $"GOD-53 {label}, {(allOpen ? "every topic open" : "one topic open")}";
                Typing(what, Build, filled, allOpen);
                foreach (var end in Enum.GetValues<End>())
                    Ending(what, Build, filled, allOpen, end);
            }
        }
    }

    /// <summary>A pane showing the form on More facts, with the handlers SetupFlow's do (the draft, then the form drawn again).</summary>
    private sealed class Form
    {
        internal readonly ResultsView View = new(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        internal readonly Window Window;

        internal Form(Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, string? search = null)
        {
            var draft = filled();
            var open = new HashSet<string>(StringComparer.Ordinal) { SetupPages.MoreFactsKey };
            if (allOpen)
            {
                foreach (var t in FactTopics.Order)
                    open.Add(MoreFactsStep.TopicKey(t));
                open.Add(SetupView.ChecklistMoreKey);
                open.Add(SetupView.OffTopicKey);
            }
            if (search is { Length: > 0 })
                open.Add(MoreFactsStep.SearchKey + search);          // the search kept: the form applies it as it is drawn
            SetupHandlers h = null!;
            void Redraw() => View.RedrawSetup(build(draft), draft, h, null, open);
            h = new SetupHandlers((m, v) => { draft.Choose(m, v); Redraw(); }, (m, v) => draft.Choose(m, v), () => { }, () => { },
                                  _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw)
            {
                Forget = m => { draft.Forget(m); Redraw(); },
            };
            Window = new Window
            {
                Content = View, Width = 340, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
            };
            Window.Show();
            View.ShowSetup("GOD-53", build(draft), draft, h, null, open);
            Program.Settle(View);
        }

        internal SetupView Setup => Program.FindAll<SetupView>(View).Single();

        internal TextBox Box => Program.FindAll<TextBox>(Setup).Single(t => Equals(t.Tag, MoreFactsStep.SearchTag));

        /// <summary>The form as the search leaves it, by its logical tree (what is made, never WPF's lazily built parts of
        /// a fold first opened): each element shown or hidden, each fold open or closed, the words and names. The search
        /// box and its hint are the typing's, compared apart.</summary>
        internal string Rows()
        {
            var s = new StringBuilder();
            var search = (DependencyObject)LogicalTreeHelper.GetParent(Box);          // the box and its hint
            void Walk(DependencyObject d, int depth)
            {
                if (ReferenceEquals(d, search))
                    return;
                if (d is FrameworkElement e)
                {
                    s.Append(' ', depth).Append(e.GetType().Name).Append('|').Append(e.Tag as string).Append('|').Append(e.Visibility);
                    if (e is TextBlock t)
                        s.Append("|t:").Append(t.Text);
                    if (e is Expander x)
                        s.Append("|o:").Append(x.IsExpanded);
                    s.Append("|n:").Append(AutomationProperties.GetName(e)).Append('\n');
                }
                foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
                    Walk(c, depth + 1);
            }
            Walk(Setup, 0);
            return s.ToString();
        }

        /// <summary>The pane left to itself for <paramref name="ms"/> milliseconds (the dispatcher's timers fire).</summary>
        internal void Wait(int ms)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                Program.Settle(View);
                System.Threading.Thread.Sleep(5);
            }
            Program.Settle(View);
        }
    }

    /// <summary>Waits well past the pause, so a search waiting for it is applied.</summary>
    private static int PastThePause => (int)MoreFactsStep.SearchPause.TotalMilliseconds * 3;

    /// <summary>The form the latest text gives when applied at once: drawn with that search kept.</summary>
    private static string Reference(Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, string search)
    {
        var f = new Form(build, filled, allOpen, search);
        var rows = f.Rows();
        f.Window.Close();
        return rows;
    }

    private static void Type(TextBox box, string text)
    {
        box.Text = text;
        box.CaretIndex = text.Length;
    }

    /// <summary>Pin 1: typing a word a letter at a time applies no search in any keystroke; after the pause, one, on the word.</summary>
    private static void Typing(string what, Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen)
    {
        var f = new Form(build, filled, allOpen);
        var box = f.Box;
        box.Focus();
        var before = f.Rows();
        var passes = MoreFactsStep.FilterPasses;
        var keys = new List<double>();
        for (var i = 1; i <= Word.Length; i++)
        {
            var clock = Stopwatch.StartNew();
            Type(box, Word[..i]);
            f.View.UpdateLayout();                                   // the frame the pane paints next: the letter shown
            keys.Add(clock.Elapsed.TotalMilliseconds);
        }
        var still = f.Rows() == before;
        Program.Check(MoreFactsStep.FilterPasses == passes && still && box.Text == Word && box.CaretIndex == Word.Length && box.IsKeyboardFocused,
                      $"{what}: “{Word}” typed a letter at a time: no search applied in a keystroke (applied {MoreFactsStep.FilterPasses - passes}, " +
                      $"rows and topics {(still ? "unchanged" : "changed")}), the box “{box.Text}” with its caret at {box.CaretIndex} and the keyboard {(box.IsKeyboardFocused ? "kept" : "lost")}");
        f.Wait(PastThePause);
        var rows = f.Rows();
        var once = MoreFactsStep.FilterPasses - passes;              // counted before the reference form applies its own
        var reference = Reference(build, filled, allOpen, Word);
        Program.Check(once == 1 && rows == reference && rows != before && box.IsKeyboardFocused,
                      $"{what}: after the pause, the search applied once ({once}), on “{Word}”: the form “{Word}” gives at once " +
                      $"({(rows == reference ? "the same" : Differ(rows, reference))}), the keyboard {(box.IsKeyboardFocused ? "kept" : "lost")}");
        Type(box, "");
        Program.Settle(f.View);
        box.Focus();
        var search = Stopwatch.StartNew();                           // timed alone: the word put back and applied with
        Type(box, Word);                                             // Enter, laid out
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        f.View.UpdateLayout();
        Console.WriteLine($"timing {what}: keystrokes {string.Join(" ", keys.Select(k => k.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))} ms " +
                          $"(slowest {keys.Max():F1}), the search applied with its layout {search.Elapsed.TotalMilliseconds:F0} ms");
        f.Window.Close();
    }

    /// <summary>The ways a search ends: after the pause, a paste, the box emptied, Enter, Tab (on a word with a match, and
    /// on one with none: every fold hides), a click on a fold's header in the step, a click in the box itself, the keyboard taken elsewhere
    /// (by a click outside the step, such as the pane's own buttons).</summary>
    private enum End { Pause, Paste, Cleared, Enter, Tab, TabNoMatch, ClickFold, ClickInBox, FocusElsewhere }

    /// <summary>A word no fact's question holds.</summary>
    private const string NoMatch = "zzqx";

    /// <summary>Pin 2: each way of ending gives the form its latest text gives at once; Enter, Tab, a click on a fold and
    /// the keyboard taken elsewhere without waiting for the pause.</summary>
    private static void Ending(string what, Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, End end)
    {
        var f = new Form(build, filled, allOpen);
        var box = f.Box;
        box.Focus();
        // a search already applied before the box is emptied (the clear has something to take back)
        if (end == End.Cleared)
        {
            Type(box, "stair");
            f.Wait(PastThePause);
        }
        var latest = end switch { End.Paste => Word, End.Cleared => "", End.TabNoMatch => NoMatch, _ => "alt" };
        if (end == End.Paste)
            Type(box, Word);                                         // the whole word at once
        else if (end == End.Cleared)
            Type(box, "");
        else
            foreach (var i in Enumerable.Range(1, latest.Length))
                Type(box, latest[..i]);
        var passes = MoreFactsStep.FilterPasses;
        var atOnce = end is End.Enter or End.Tab or End.TabNoMatch or End.ClickFold or End.FocusElsewhere;
        var landed = "";                                             // where the keyboard or click ended, if wrong
        switch (end)
        {
            case End.Enter:
                box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                break;
            case End.Tab or End.TabNoMatch:
                // as WPF does: the key previewed on the box, then the keyboard moved to the next stop
                var tab = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                box.RaiseEvent(tab);
                if (!tab.Handled)
                    box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                f.View.UpdateLayout();
                if (Keyboard.FocusedElement is UIElement { IsVisible: false } hidden)
                    landed = $", the keyboard on a hidden {hidden.GetType().Name}";
                break;
            case End.ClickFold:
                // the mouse pressed on the first shown fold's header: tunnelled down to it as WPF does, then the header
                // takes the keyboard and its press only if the press wasn't spent
                var fold = Program.FindAll<Expander>(f.Setup).First(x => x.IsVisible && Equals(x.Tag, MoreFactsStep.TopicTag));
                var header = Program.FindAll<ToggleButton>(fold).First(t => t.IsVisible && !Equals(t.Tag, YesNoSwitch.SideTag));
                var wasOpen = fold.IsExpanded;
                var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                header.RaiseEvent(press);
                if (!press.Handled)
                {
                    Keyboard.Focus(header);
                    header.IsChecked = !header.IsChecked;                // the release: the fold opened or shut
                }
                if (!press.Handled)
                    landed = $", the press not spent (the fold {(wasOpen ? "open" : "shut")} toggled to {(fold.IsExpanded ? "open" : "shut")})";
                break;
            case End.ClickInBox:
                // the mouse pressed inside the box (on its text, a part of the box): it only places the caret, the
                // search left to the pause (review round 3)
                var inner = Program.FindAll<ScrollViewer>(box).FirstOrDefault() ?? (FrameworkElement)box;
                var inBox = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                inner.RaiseEvent(inBox);
                if (inBox.Handled || MoreFactsStep.FilterPasses != passes)
                    landed = $", the press in the box {(inBox.Handled ? "spent" : "let through")} and {MoreFactsStep.FilterPasses - passes} applied at once";
                break;
            case End.FocusElsewhere:
                // the keyboard taken out of the box by other than Tab or a click in the step (a click outside the step,
                // such as the pane's own buttons, takes it): a switch's side here stands for wherever it went
                Keyboard.Focus(Program.FindAll<ToggleButton>(f.Setup).First(t => t.IsVisible && Equals(t.Tag, YesNoSwitch.SideTag)));
                break;
        }
        var applied = MoreFactsStep.FilterPasses - passes;
        f.View.UpdateLayout();
        var now = f.Rows();
        f.Wait(PastThePause);
        var rows = f.Rows();
        var reference = Reference(build, filled, allOpen, latest);
        var ok = rows == reference && box.Text == latest && (!atOnce || applied == 1 && now == reference) && landed.Length == 0;
        Program.Check(ok, $"{what}: {end}: ends on the latest text “{latest}”, the form it gives at once ({(rows == reference ? "the same" : Differ(rows, reference))})" +
                          (atOnce ? $", applied at once without the pause ({applied}{(now == reference ? "" : ", not yet the form it gives")})" : "") + landed);
        f.Window.Close();
    }

    private static string Differ(string a, string b)
    {
        var (x, y) = (a.Split('\n'), b.Split('\n'));
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
            if (i >= x.Length || i >= y.Length || x[i] != y[i])
                return $"line {i}: “{(i < x.Length ? x[i] : "")}” vs “{(i < y.Length ? y[i] : "")}”";
        return "the same";
    }
}
