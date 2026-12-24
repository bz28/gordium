using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>A tick or chip whose screen reader Toggle is the same press as a mouse click or the keyboard's Space
/// (GOD-182). WPF's own ToggleButton and CheckBox flip IsChecked on a screen reader's Toggle without raising Click, and
/// the pane acts only in Click: the tick then showed a choice Gordium never acted on or saved. Every ToggleButton and
/// CheckBox the pane makes is one of these (the pane renders and PressAsClickTests check it).</summary>
internal interface IPressesAsClick;

/// <summary>A CheckBox (the panel's CheckBox style) whose screen reader Toggle clicks it: IsChecked flips and Click is
/// raised, as a mouse click or Space does (GOD-182); the keyboard's + and - are a click too.</summary>
internal sealed class ClickTick : C.CheckBox, IPressesAsClick
{
    internal ClickTick() => SetResourceReference(StyleProperty, typeof(C.CheckBox));   // the panel's CheckBox style

    /// <summary>A press, as a click: the tick flips, then Click.</summary>
    internal void Press() => OnClick();

    /// <summary>The keyboard's + and - (WPF's CheckBox sets the tick on them with no Click: review round 1 of GOD-182,
    /// the same shown-but-never-saved tick) are a click when the click lands on the key's state (+ ticks an unticked
    /// tick, - unticks a ticked one), else nothing: never a state set behind the pane's back.</summary>
    protected override void OnKeyDown(W.Input.KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        bool? wanted = IsThreeState ? null : e.Key switch
        {
            W.Input.Key.OemPlus or W.Input.Key.Add => true,
            W.Input.Key.OemMinus or W.Input.Key.Subtract => false,
            _ => null,
        };
        if (wanted is not { } on)
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
        // a press Space began ends here, as WPF's own other-key branch ends it (review round 2: else Space let go clicked
        // a second time, flipping the tick back): no click on Space let go; the mouse let go only while Space is held
        IsPressed = false;
        if (IsMouseCaptured && W.Input.Keyboard.IsKeyDown(W.Input.Key.Space))
            ReleaseMouseCapture();
        if ((IsChecked == false) == on)          // a click's next state: unticked to ticked; ticked (or half) to unticked
            OnClick();
    }

    protected override W.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>The CheckBox's peer (its name, its check box role, its toggle state read from IsChecked), with Toggle a
    /// click.</summary>
    private sealed class Peer(ClickTick tick) : W.Automation.Peers.CheckBoxAutomationPeer(tick), W.Automation.Provider.IToggleProvider
    {
        void W.Automation.Provider.IToggleProvider.Toggle()
        {
            if (!IsEnabled())
                throw new W.Automation.ElementNotEnabledException();
            tick.Press();
        }
    }
}

/// <summary>A ToggleButton (the panel's ToggleButton style) whose screen reader Toggle clicks it: IsChecked flips and
/// Click is raised, as a mouse click or Space does (GOD-182).</summary>
internal sealed class ClickToggle : C.Primitives.ToggleButton, IPressesAsClick
{
    internal ClickToggle() => SetResourceReference(StyleProperty, typeof(C.Primitives.ToggleButton));   // the panel's ToggleButton style

    /// <summary>A press, as a click: the toggle flips, then Click.</summary>
    internal void Press() => OnClick();

    protected override W.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>The ToggleButton's peer (its name, its toggle state read from IsChecked), with Toggle a click.</summary>
    private sealed class Peer(ClickToggle toggle) : W.Automation.Peers.ToggleButtonAutomationPeer(toggle), W.Automation.Provider.IToggleProvider
    {
        void W.Automation.Provider.IToggleProvider.Toggle()
        {
            if (!IsEnabled())
                throw new W.Automation.ElementNotEnabledException();
            toggle.Press();
        }
    }
}
