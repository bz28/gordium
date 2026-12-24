using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

/// <summary>
/// GOD-52 (Iwo: "When I change a Yes or No answer, the switch takes long enough to respond that I'm unsure the click
/// registered"): a Yes / No tap on a fact under one of Set up › More facts' topics, or on a
/// building checklist line, shows at once (the off-topic fold's facts draw as before). The click changes the draft, the switch, its undo
/// arrow, its topic's "N answered" and the footer in place, and draws nothing whole; the form is drawn again once the pane
/// has painted (ResultsView.RedrawSetup, at the dispatcher's Loaded priority: after the render, before any input). Pinned
/// on the four-unit and twelve-unit answers' forms (each with its own counts of what each fact settles), with one topic
/// open and with every topic open:
/// <list type="number">
/// <item>the tap's own work: no form drawn whole in the click (0 rows built anew, not every row), the switch, the arrow,
/// the draft, the topic's count and the footer changed by the click itself, then one form drawn after it;</item>
/// <item>the same form: once drawn, the form is the one a tap drawn at once gives (every element's kind, tag, words, state);</item>
/// <item>no click lost or stale: a second tap on the same switch or another, the undo arrow, Back, Undo changes or Save
/// clicked while the redraw waits act on the draft as it is and end exactly where they end with the form drawn at once.</item>
/// </list>
/// The time from the tap to the switch shown (the click and its layout) and the redraw after it are printed, never
/// checked (a machine's speed is no pass or fail).
/// </summary>
internal static class InstantTaps
{
    internal static void Run(RevitModel model, List<OpeningSides> sides, PlaceOptions options, string answers, Func<SetupDraft> filled)
    {
        foreach (var name in new[] { "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, name);
            if (!File.Exists(path))
            {
                // on CI every answer is made first: one missing is a failed check, never a check quietly left out
                if (Environment.GetEnvironmentVariable("GORDIUM_PANE_RENDERS_CI") == "1")
                    Program.Check(false, $"GOD-52 taps: {name} missing");
                else
                    Console.WriteLine($"GOD-52 taps: {name} not there, left out");
                continue;
            }
            var raw = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("result").Clone();
            var settles = SetupSettles.Read(raw);
            var rules = SetupSettles.ReadRules(raw);
            SetupScreen Build(SetupDraft d) => SetupScreen.Build(model, sides, options, d, settles: settles, settleRules: rules);
            var label = Path.GetFileNameWithoutExtension(name).Replace("_check_answer", "", StringComparison.Ordinal);
            foreach (var allOpen in new[] { false, true })
            {
                var what = $"GOD-52 {label}, {(allOpen ? "every topic open" : "one topic open")}";
                OneTap(what, Build, filled, allOpen, checklist: false);
                OneTap(what + ", a building checklist line", Build, filled, allOpen, checklist: true);
                foreach (var then in Enum.GetValues<Then>())
                    NoStaleClick(what, Build, filled, allOpen, then);
            }
        }
    }

    /// <summary>A pane showing the form on More facts, as SetupFlow's handlers do it: the choice in the draft, then the
    /// form drawn again (at once when made "at once": the reference, the form drawn in the click as before
    /// GOD-52).</summary>
    private sealed class Form
    {
        internal readonly ResultsView View = new(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        internal readonly SetupDraft Draft;
        internal readonly HashSet<string> Open;
        internal readonly Window Window;
        internal readonly List<string> Saved = [];
        private readonly Func<SetupDraft, SetupScreen> _build;
        private readonly bool _atOnce;
        private SetupHandlers _h = null!;

        internal Form(Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, bool atOnce)
        {
            _build = build;
            _atOnce = atOnce;
            Draft = filled();
            Open = new HashSet<string>(StringComparer.Ordinal) { SetupPages.MoreFactsKey };
            if (allOpen)
            {
                foreach (var t in FactTopics.Order)
                    Open.Add(MoreFactsStep.TopicKey(t));
                Open.Add(SetupView.ChecklistMoreKey);
                Open.Add(SetupView.OffTopicKey);
            }
            _h = new SetupHandlers((m, v) => { Draft.Choose(m, v); Redraw(); }, (m, v) => Draft.Choose(m, v),
                                   () => Saved.Add(Snapshot(Draft)), () => { Draft.Clear(); Redraw(); },
                                   _ => { }, _ => { }, () => { }, () => { }, () => { }, Redraw)
            {
                Forget = m => { Draft.Forget(m); Redraw(); },
                Page = (page, from) => { SetupPages.Show(Open, page, from); Redraw(); },
            };
            Window = new Window
            {
                Content = View, Width = 340, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
            };
            Window.Show();
            View.ShowSetup("GOD-52", build(Draft), Draft, _h, null, Open);
            Program.Settle(View);
        }

        private void Redraw() => View.RedrawSetup(_build(Draft), Draft, _h, null, Open, force: _atOnce);

        internal SetupView Setup => Program.FindAll<SetupView>(View).Single();

        /// <summary>A switch row by its question's name, in the form as it is now.</summary>
        internal StackPanel? Row(string name) => Switches.All(Setup).FirstOrDefault(r => Switches.Name(r) == name);

        internal T? Tagged<T>(string tag) where T : FrameworkElement =>
            Program.FindAll<T>(View).FirstOrDefault(x => x.IsVisible && Equals(x.Tag, tag));
    }

    /// <summary>What the draft holds, in words (each mark chosen and its value), to compare two runs.</summary>
    private static string Snapshot(SetupDraft draft) =>
        string.Join("; ", Marks.All.Select(m => (m.Name, V: draft.Chosen(m))).Where(x => x.V is not null).Select(x => $"{x.Name}={x.V}").Order(StringComparer.Ordinal));

    /// <summary>The form as the architect and a screen reader meet it: each element's kind, tag, words, whether it is
    /// selected, shown and enabled, its accessible name, status and hover words, in tree order (no sizes: a gap kept
    /// under the tabs is not a difference; nor the keyboard's ring, which only the clicked form has).</summary>
    internal static string Signature(DependencyObject root)
    {
        var s = new StringBuilder();
        foreach (var e in Program.FindAll<FrameworkElement>(root))
        {
            // where the keyboard is (a side's own ring) is the tap's, not the form's: the form drawn at once has no click
            if (e is System.Windows.Shapes.Rectangle { TemplatedParent: YesNoSwitch.Side })
                continue;
            s.Append(e.GetType().Name).Append('|').Append(e.Tag as string).Append('|').Append(e.Visibility).Append('|').Append(e.IsEnabled);
            switch (e)
            {
                case TextBlock t:
                    s.Append("|t:").Append(t.Text);
                    break;
                case ToggleButton b:
                    s.Append("|c:").Append(b.IsChecked);
                    break;
                case TextBox x:
                    s.Append("|x:").Append(x.Text);
                    break;
                case Expander x:
                    s.Append("|o:").Append(x.IsExpanded);
                    break;
            }
            s.Append("|n:").Append(AutomationProperties.GetName(e)).Append("|s:").Append(AutomationProperties.GetItemStatus(e))
             .Append("|h:").Append(AutomationProperties.GetHelpText(e)).Append("|tip:").Append(e.ToolTip as string).Append('\n');
        }
        return s.ToString();
    }

    /// <summary>A blank switch to tap: the first in an open topic, on screen; its "Yes" side.</summary>
    private static (StackPanel Row, string Name)? Blank(Form f, string? not = null, bool checklist = false)
    {
        var row = Switches.All(f.Setup).FirstOrDefault(r => Switches.NeitherSelected(r) && Switches.Name(r) != not && OnChecklist(r) == checklist);
        return row is null ? null : (row, Switches.Name(row));
    }

    /// <summary>Whether a switch row is a building checklist line's (else a fact's row).</summary>
    private static bool OnChecklist(StackPanel row)
    {
        for (DependencyObject? d = row; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { Tag: SetupView.ChecklistRowTag })
                return true;
        return false;
    }

    /// <summary>The topic count over a switch row: its fold's "N answered".</summary>
    private static string? TopicCount(StackPanel row) =>
        Fold(row) is { } fold ? Program.FindAll<TextBlock>((DependencyObject)fold.Header).FirstOrDefault(t => Equals(t.Tag, MoreFactsStep.TopicCountTag))?.Text : null;

    /// <summary>The topic's fold a switch row sits in.</summary>
    private static Expander? Fold(StackPanel row)
    {
        for (DependencyObject? d = row; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is Expander { Tag: MoreFactsStep.TopicTag } fold)
                return fold;
        return null;
    }

    /// <summary>What the tap changes in place, in words: its switch row, its topic's head (the fold's name and count), and
    /// the footer (Save's words, Undo changes).</summary>
    private static string InPlace(Form f, StackPanel row) =>
        Signature(row) + "\nhead " + (Fold(row) is { } fold ? AutomationProperties.GetName(fold) + "\n" + Signature((DependencyObject)fold.Header) : "none")
        + "\nfoot " + (f.Tagged<FrameworkElement>(SetupView.FootTag) is { } foot ? Signature(foot) : "none");

    private static int Answered(string? count) =>
        count is not null && count.EndsWith(" answered", StringComparison.Ordinal) ? int.Parse(count.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) : 0;

    /// <summary>Pin 1 and 2: one tap's own work and what it shows at once, then the form drawn once after the paint, the
    /// same as a form drawn at once.</summary>
    private static void OneTap(string what, Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, bool checklist)
    {
        var f = new Form(build, filled, allOpen, atOnce: false);
        if (Blank(f, checklist: checklist) is not var (row, name))
        {
            // a checklist line is on screen only with its topic open: there it must be
            if (checklist && !allOpen)
                Console.WriteLine($"{what}: no checklist line open, left out");
            else
                Program.Check(false, $"{what}: a blank Yes / No to tap");
            f.Window.Close();
            return;
        }
        var form = f.Setup;
        var (drawn, waited) = (f.View.SetupRedraws, f.View.SetupRedrawsWaited);
        var countBefore = TopicCount(row);
        var chosenBefore = f.Draft.Count;
        var undoLink = f.Tagged<FrameworkElement>(SetupView.UndoTag) is not null;
        var clock = Stopwatch.StartNew();
        Switches.Click(Switches.Side(row, "Yes"));
        var click = clock.Elapsed.TotalMilliseconds;
        f.View.UpdateLayout();                                    // the frame the pane paints next: the tap shown
        var shown = clock.Elapsed.TotalMilliseconds;
        // 1: in the click, nothing drawn whole; the switch, its arrow, the draft, the count and the footer changed
        var same = ReferenceEquals(f.Setup, form);
        Program.Check(same && f.View.SetupRedraws == drawn && f.View.SetupRedrawsWaited == waited + 1 && f.View.SetupRedrawWaits,
                      $"{what}: “{name}” tapped Yes: no form drawn whole in the click (forms drawn {f.View.SetupRedraws - drawn}, " +
                      $"redraws waiting for the paint {f.View.SetupRedrawsWaited - waited}; the same form {same})");
        var countNow = TopicCount(row);
        var undoNow = f.Tagged<FrameworkElement>(SetupView.UndoTag) is not null;
        Program.Check(Switches.Selected(row) == "Yes" && Switches.Status(row) == "Yes" && Switches.Undo(row) is not null
                      && f.Draft.Count == chosenBefore + 1 && Answered(countNow) == Answered(countBefore) + 1 && undoNow,
                      $"{what}: “{name}” tapped Yes shows at once: selected {Switches.Selected(row) ?? "none"}, status {Switches.Status(row)}, " +
                      $"arrow {(Switches.Undo(row) is null ? "missing" : "shown")}, the draft {f.Draft.Count - chosenBefore} chosen, " +
                      $"the topic “{countBefore}” → “{countNow}”, Undo changes {(undoLink ? "shown already" : undoNow ? "shown" : "missing")}");
        var atTap = InPlace(f, row);
        clock.Restart();
        Program.Settle(f.View);
        var redraw = clock.Elapsed.TotalMilliseconds;
        Program.Check(!ReferenceEquals(f.Setup, form) && f.View.SetupRedraws == drawn + 1 && !f.View.SetupRedrawWaits,
                      $"{what}: after the paint, the form drawn once (forms drawn {f.View.SetupRedraws - drawn})");
        // what the click showed in place is what the form drawn after it shows: the switch (sides, status, hover words,
        // arrow), its topic's count and name, the footer
        var afterRow = f.Row(name);
        var drawnNow = afterRow is null ? "no row" : InPlace(f, afterRow);
        Program.Check(atTap == drawnNow, $"{what}: the switch, its topic's count and the footer shown by the click are what the form drawn after shows ({Differ(atTap, drawnNow)})");
        // 2: the form drawn after the paint is the one drawn at once, from the same draft
        var reference = new Form(build, () => f.Draft, allOpen, atOnce: true);   // the same draft, drawn at once
        var (a, b) = (Signature(f.Setup), Signature(reference.Setup));
        Program.Check(a == b, $"{what}: the form drawn after the paint is the form drawn at once ({Lines(a)} lines; {Differ(a, b)})");
        Console.WriteLine($"timing {what}: tap to switch shown {shown:F1} ms (the click {click:F1}), the form drawn after the paint {redraw:F0} ms, " +
                          $"{Program.FindAll<FrameworkElement>(f.Setup).Count()} elements");
        reference.Window.Close();
        f.Window.Close();
    }

    private static int Lines(string s) => s.Count(c => c == '\n');

    private static string Differ(string a, string b)
    {
        if (a == b)
            return "identical";
        var (x, y) = (a.Split('\n'), b.Split('\n'));
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
            if (i >= x.Length || i >= y.Length || x[i] != y[i])
                return $"line {i}: “{(i < x.Length ? x[i] : "")}” vs “{(i < y.Length ? y[i] : "")}”";
        return "differ";
    }

    /// <summary>What comes after the first tap, while its redraw waits.</summary>
    private enum Then { SameSideAgain, OtherSwitch, UndoArrow, Back, UndoChanges, Save }

    /// <summary>Pin 3: a tap, then <paramref name="then"/> before the redraw runs, ends where the same two clicks end with
    /// the form drawn at once: the draft, what Save was given, and the form.</summary>
    private static void NoStaleClick(string what, Func<SetupDraft, SetupScreen> build, Func<SetupDraft> filled, bool allOpen, Then then)
    {
        string? Run(bool atOnce, out bool waitedWhenSecond)
        {
            var f = new Form(build, filled, allOpen, atOnce);
            waitedWhenSecond = false;
            if (Blank(f) is not var (_, first))
            {
                f.Window.Close();
                return null;
            }
            var other = Blank(f, not: first)?.Name;
            Switches.Click(Switches.Side(f.Row(first)!, "Yes"));
            waitedWhenSecond = f.View.SetupRedrawWaits;            // the deferred run: the second click comes before the redraw
            switch (then)
            {
                case Then.SameSideAgain:
                    Switches.Click(Switches.Side(f.Row(first)!, "Yes"));
                    break;
                case Then.OtherSwitch when other is not null:
                    Switches.Click(Switches.Side(f.Row(other)!, "No"));
                    break;
                case Then.UndoArrow:
                    Switches.Click(Switches.Undo(f.Row(first)!)!);
                    break;
                case Then.Back when f.Tagged<Button>(SetupView.BackTag) is { } back:
                    Switches.Click(back);
                    break;
                case Then.UndoChanges when f.Tagged<Button>(SetupView.UndoTag) is { } undo:
                    Switches.Click(undo);
                    break;
                case Then.Save when f.Tagged<Button>(SetupView.SaveTag) is { IsEnabled: true } save:
                    Switches.Click(save);
                    break;
                default:
                    f.Window.Close();
                    return null;                                    // nothing of its kind on this form
            }
            Program.Settle(f.View);
            var end = $"draft {Snapshot(f.Draft)}\nsaved {string.Join(" / ", f.Saved)}\npage {SetupPages.Of(f.Open)}\n{Signature(f.Setup)}";
            f.Window.Close();
            return end;
        }
        var deferred = Run(atOnce: false, out var waited);
        var reference = Run(atOnce: true, out _);
        if (deferred is null || reference is null)
        {
            Console.WriteLine($"{what}: {then} after a tap: no such control on this form, left out");
            return;
        }
        Program.Check(waited && deferred == reference,
                      $"{what}: a tap, then {then} before its redraw, ends as with the form drawn at once (redraw waiting at the second click {waited}; {Differ(deferred, reference)})");
    }
}
