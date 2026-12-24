using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Gordium.Revit.Addin;
using Gordium.Revit.Reading;

namespace Gordium.Revit.PaneRenders;

/// <summary>A screen reader's Toggle on the pane's ticks and chips is the press a click is (GOD-182): WPF's own
/// ToggleButton and CheckBox flip IsChecked on a Toggle without raising Click, and the pane acts only in Click, so the
/// tick showed a choice Gordium never acted on or saved.</summary>
internal static class Toggles
{
    /// <summary>The control's screen reader Toggle (its automation peer's), or null.</summary>
    internal static IToggleProvider? Provider(ToggleButton t) =>
        UIElementAutomationPeer.CreatePeerForElement(t)?.GetPattern(PatternInterface.Toggle) as IToggleProvider;

    /// <summary>A screen reader's Toggle on <paramref name="t"/>, as Narrator sends it.</summary>
    internal static void Toggle(ToggleButton t) => Provider(t)?.Toggle();

    /// <summary>Every tick and chip the pane drew under <paramref name="root"/> (an open list's too) presses as a click
    /// on a Toggle; a control's own template parts (an Expander's header, a dropdown's arrow) are WPF's and act on
    /// IsChecked, not Click. Fails on revert of any one site to a plain CheckBox or ToggleButton.</summary>
    internal static void EveryOnePressesAsClick(DependencyObject root, string name)
    {
        var all = Program.FindAll<ToggleButton>(root).Where(t => t.TemplatedParent is null).ToList();
        var plain = all.Where(t => t is not IPressesAsClick).ToList();
        Program.Check(plain.Count == 0,
                      $"{name}: every tick and chip ({all.Count}) does on a screen reader's Toggle what a click does" +
                      (plain.Count == 0 ? "" : $" (plain: {string.Join(", ", plain.Select(t => $"{t.GetType().Name} \"{AutomationProperties.GetName(t)}\" {t.Tag}"))})"));
    }

    /// <summary>The two kinds themselves, on a page with the panel's styles: a Toggle flips the tick and raises Click once
    /// (the handler sees the new state), Toggle again flips it back; the state a screen reader reads is IsChecked; a
    /// disabled one refuses (no Click, no flip); each keeps the panel's own style and its role (a check box says it is
    /// one). Fails on revert (a plain CheckBox or ToggleButton: flipped, no Click).</summary>
    internal static void BothKinds()
    {
        foreach (var make in new Func<ToggleButton>[] { () => new ClickTick { Content = "Bedroom 1" }, () => new ClickToggle { Content = "Fails" } })
        {
            var on = make();
            var off = make();
            off.IsEnabled = false;
            var page = new StackPanel();
            page.Children.Add(on);
            page.Children.Add(off);
            PanelLook.Apply(page, PanelTheme.Light);
            var window = new Window
            {
                Content = page, Width = 340, Height = 120, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
                Left = -20000, Top = -20000, ShowActivated = false,
            };
            window.Show();
            Program.Settle(page);
            var kind = on is CheckBox ? "tick" : "chip";
            var clicks = new List<bool?>();
            on.Click += (_, _) => clicks.Add(on.IsChecked);
            var offClicks = 0;
            off.Click += (_, _) => offClicks++;
            var toggle = Provider(on);
            toggle?.Toggle();
            var first = (clicks.ToList(), on.IsChecked, toggle?.ToggleState);
            toggle?.Toggle();
            Program.Check(toggle is not null && first.Item1 is [true] && first.IsChecked == true && first.ToggleState == ToggleState.On
                          && clicks is [true, false] && on.IsChecked == false && toggle.ToggleState == ToggleState.Off,
                          $"{kind}: a screen reader's Toggle is a click: ticked with one Click, then unticked with another " +
                          $"(clicks {string.Join(", ", clicks.Select(c => c?.ToString() ?? "null"))}; shown {on.IsChecked})");
            var refused = false;
            try
            {
                Provider(off)?.Toggle();
            }
            catch (ElementNotEnabledException)
            {
                refused = true;
            }
            Program.Check(refused && offClicks == 0 && off.IsChecked == false,
                          $"{kind}: a disabled one refuses a Toggle, unflipped, no Click ({offClicks} clicks)");
            var style = page.TryFindResource(on is CheckBox ? typeof(CheckBox) : typeof(ToggleButton)) as Style;
            var role = UIElementAutomationPeer.CreatePeerForElement(on)?.GetAutomationControlType();
            Program.Check(style is not null && ReferenceEquals(on.Style, style)
                          && role == (on is CheckBox ? AutomationControlType.CheckBox : AutomationControlType.Button),
                          $"{kind}: the panel's own {(on is CheckBox ? "CheckBox" : "ToggleButton")} style, its role {role}");
            window.Close();
        }
    }
}
