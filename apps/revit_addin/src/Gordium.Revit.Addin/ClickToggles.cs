using W = System.Windows;
using C = System.Windows.Controls;

namespace Gordium.Revit.Addin;

/// <summary>A tick or chip whose screen reader Toggle is the same press as a mouse click or the keyboard's Space
/// (GOD-182). WPF's own ToggleButton and CheckBox flip IsChecked on a screen reader's Toggle without raising Click, and
/// the pane acts only in Click: the tick then showed a choice Gordium never acted on or saved. Every ToggleButton and
/// CheckBox the pane makes is one of these (the pane renders and PressAsClickTests check it).</summary>
internal interface IPressesAsClick;

/// <summary>A CheckBox (the panel's CheckBox style) whose screen reader Toggle clicks it: IsChecked flips and Click is
/// raised, as a mouse click or Space does (GOD-182).</summary>
internal sealed class ClickTick : C.CheckBox, IPressesAsClick
{
    internal ClickTick() => SetResourceReference(StyleProperty, typeof(C.CheckBox));   // the panel's CheckBox style

    /// <summary>A press, as a click: the tick flips, then Click.</summary>
    internal void Press() => OnClick();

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
