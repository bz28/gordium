using W = System.Windows;

namespace Gordium.Revit.Addin;

// TEMPORARY (GOD-21 PR 2): the step contract as agreed with PR 1, until its SetupFlow.cs lands on this branch; this file
// is deleted by the merge that brings it.

/// <summary>One screen of the guided Setup.</summary>
internal interface ISetupStep
{
    string Name { get; }
    string Question { get; }
    W.UIElement Body();
    string SummaryLine { get; }
    bool NeedsConfirm { get; }
}
