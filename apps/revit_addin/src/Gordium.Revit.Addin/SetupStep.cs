using W = System.Windows;

namespace Gordium.Revit.Addin;

/// <summary>One screen of the Setup flow (Linear GOD-21; docs/decisions/2026-12-19_setup_flow.md): The project, Code
/// books, Rooms &amp; marks, More facts. The frame draws every screen the same way (its progress bar, "Step N of 4 ·
/// Name", the question in large type, Back / Continue) and the summary screen a project already set up opens on (one row
/// per screen); each screen gives only what is its own. Each is made anew with the form, from one
/// <see cref="SetupControls"/>, so its draft and its folds are the form's.</summary>
internal interface ISetupStep
{
    /// <summary>The screen's name: "The project" (SetupPages.Name).</summary>
    string Name { get; }

    /// <summary>The one question it asks, in large type: "Where is it, and what is it?" (SetupPages.Question).</summary>
    string Question { get; }

    /// <summary>The screen's content, under its question (made once, on the first call).</summary>
    W.UIElement Body();

    /// <summary>Its row on the summary screen: what the form holds for it, blanks said blank (SetupSummary).</summary>
    string SummaryLine { get; }

    /// <summary>Its summary row's dot: filled when done, hollow when partly (the design pass, screen 6; neutral, never a
    /// pass mark: SetupSummary.ProjectDone and the others).</summary>
    bool Done { get; }

    /// <summary>Its summary row is highlighted, to confirm again before the next check (only the code books, when a fact
    /// that decides them changed: SetupSummary.BooksNeedConfirm).</summary>
    bool NeedsConfirm { get; }
}
