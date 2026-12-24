using System.Text.RegularExpressions;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-182: a screen reader's Toggle on any of the pane's ticks and chips is the press a click is. WPF's own
/// CheckBox and ToggleButton flip IsChecked on a Toggle without raising Click, and the pane acts only in Click, so the
/// tick showed a choice Gordium never acted on or saved. The pane renders check the press itself (Toggles.cs); this
/// checks every place in the add-in that makes one, including the dialogs the renders never open.</summary>
public sealed class PressAsClickTests
{
    private static string AddinDir() => Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin");

    /// <summary>No plain CheckBox or ToggleButton is made anywhere in the add-in's code: each is a ClickTick or a
    /// ClickToggle. Fails on revert of any one site.</summary>
    [Fact]
    public void No_view_makes_a_plain_tick_or_toggle()
    {
        var plain = new Regex(@"new\s+(System\.Windows\.Controls\.|C\.|W\.Controls\.)?(Primitives\.)?(CheckBox|ToggleButton|RadioButton)\b");
        var found = Directory.GetFiles(AddinDir(), "*.cs")
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Text: line)))
            .Where(l => plain.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}: {l.Text.Trim()}")
            .ToList();
        Assert.True(found.Count == 0, "plain ticks or toggles (a screen reader's Toggle on them raises no Click):\n" + string.Join("\n", found));
        var made = Directory.GetFiles(AddinDir(), "*.cs").Sum(f => Regex.Matches(File.ReadAllText(f), @"new (ClickTick|ClickToggle)\b").Count);
        Assert.True(made >= 20, $"the pane's ticks and chips are made as ClickTick or ClickToggle ({made})");
    }

    /// <summary>Every tick or toggle class of the add-in's own says its Toggle is a click (IPressesAsClick): the two shared
    /// ones, the Yes / No switch's side and the rooms' chip.</summary>
    [Fact]
    public void Every_own_tick_or_toggle_class_presses_as_a_click()
    {
        var subclass = new Regex(@"class\s+(\w+)(\([^)]*\))?\s*:\s*(C\.|System\.Windows\.Controls\.)?(Primitives\.)?(CheckBox|ToggleButton|RadioButton)\b([^\r\n{]*)");
        var classes = Directory.GetFiles(AddinDir(), "*.cs")
            .SelectMany(f => subclass.Matches(File.ReadAllText(f)).Select(m => (Name: m.Groups[1].Value, Bases: m.Groups[6].Value)))
            .ToList();
        Assert.Equal(["ChipBox", "ClickTick", "ClickToggle", "Side"], classes.Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.All(classes, c => Assert.Contains("IPressesAsClick", c.Bases, StringComparison.Ordinal));
    }

    /// <summary>The two shared classes' peers turn a Toggle into the click itself (OnClick: the flip, then Click), refuse
    /// it when disabled, and keep the panel's implicit style; a tick's + and - keys are a click too. The press itself is
    /// the pane renders' (Toggles.BothKinds).</summary>
    [Fact]
    public void The_shared_classes_peers_click()
    {
        var code = File.ReadAllText(Path.Combine(AddinDir(), "ClickToggles.cs"));
        Assert.Equal(2, Regex.Matches(code, @"void W\.Automation\.Provider\.IToggleProvider\.Toggle\(\)").Count);
        Assert.Equal(2, Regex.Matches(code, @"internal void Press\(\) => OnClick\(\);").Count);
        // each class uses its own peer (review round 1: without these the stock peer flips the tick with no Click)
        Assert.Equal(2, Regex.Matches(code, @"protected override W\.Automation\.Peers\.AutomationPeer OnCreateAutomationPeer\(\) => new Peer\(this\);").Count);
        // the keyboard's + and - on a tick are a click too (review round 1: WPF's CheckBox sets the tick on them with no Click)
        Assert.Contains("protected override void OnKeyDown(W.Input.KeyEventArgs e)", code, StringComparison.Ordinal);
        Assert.Contains("W.Input.Key.OemPlus or W.Input.Key.Add => true,", code, StringComparison.Ordinal);
        Assert.Contains("W.Input.Key.OemMinus or W.Input.Key.Subtract => false,", code, StringComparison.Ordinal);
        // and they end a press Space or the mouse began, so letting go never clicks a second time (review rounds 2, 3)
        Assert.Contains("IsPressed = false;\n        if (IsMouseCaptured)\n            ReleaseMouseCapture();", code.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(code, @"throw new W\.Automation\.ElementNotEnabledException\(\);").Count);
        Assert.Contains("SetResourceReference(StyleProperty, typeof(C.CheckBox));", code, StringComparison.Ordinal);
        Assert.Contains("SetResourceReference(StyleProperty, typeof(C.Primitives.ToggleButton));", code, StringComparison.Ordinal);
        Assert.Contains(": W.Automation.Peers.CheckBoxAutomationPeer(tick), W.Automation.Provider.IToggleProvider", code, StringComparison.Ordinal);
    }
}
