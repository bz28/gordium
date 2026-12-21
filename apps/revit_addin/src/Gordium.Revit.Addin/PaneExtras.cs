using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Revit glue for the UI design pass's changes 13 to 15, beyond the pane's own view: Check project's status badge
/// (its LargeImage, Image and ToolTip swapped at runtime from <see cref="RibbonBadge"/>), the selection strip (Revit's
/// SelectionChanged, Revit 2023+, answered by <see cref="SelectionMap"/> in the pane's slot), and the compliance
/// summary's command (<see cref="SaveSummaryCommand"/>). It follows what the pane shows (ResultsView.Shown): every
/// count, status and word is the pane's rows'. It reads only; it never writes to the model.
/// </summary>
internal static class PaneExtras
{
    private static PushButton? _check;
    private static PanelTheme _theme = PanelTheme.Light;
    private static readonly FollowedState Followed = new();
    private static IReadOnlyDictionary<string, string> _labels = new Dictionary<string, string>();
    private static ResultsView? _view;
    private static SelectionMap? _map;

    // the selection the strip answers (in the project shown), and whether it is showing
    private static IReadOnlyList<string> _selected = [];
    private static string? _selectedIn;                   // the document they were selected in (DocKeys: identity)
    private static Dictionary<string, string?> _names = new(StringComparer.Ordinal);
    private static bool _stripOn;
    private static bool _all;
    private static bool _folded;                          // a result opened from it: only its title and line

    // a selection the pane made itself (a result's Show): never answered by the strip
    private static (HashSet<long> Ids, DateTime At)? _own;

    /// <summary>The check the badge, the strip and the summary follow (review round 1: its own project's changes and
    /// closing, whatever project the pane shows; the Setup form never replaces it).</summary>
    internal static FollowedState State => Followed;

    /// <summary>At startup, after the ribbon is built and its theme handler added: finds Check project's button, and
    /// follows the pane, Revit's selection and its theme (after the ribbon's own icon swap, so the badge is drawn
    /// back on).</summary>
    internal static void Start(UIControlledApplication app)
    {
        try
        {
            _check = app.GetRibbonPanels(RibbonPlan.Tab).SelectMany(p => p.GetItems()).OfType<PushButton>()
                        .FirstOrDefault(b => b.Name == RibbonPlan.CheckProject);
            _theme = Theme();
        }
        catch (Exception x)       // no badge is no reason to lose the strip or the add-in
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["badge"] = $"{x.GetType().Name}: {x.Message}" });
        }
        ResultsView.Shown += OnShown;
        app.SelectionChanged += OnSelectionChanged;
        app.ThemeChanged += OnThemeChanged;
        app.ControlledApplication.DocumentChanged += OnDocumentChanged;
        app.ControlledApplication.DocumentClosing += OnDocumentClosing;
        Trial.Log("pane_extras", new Dictionary<string, object?> { ["check_button"] = _check is not null });
    }

    internal static void Stop(UIControlledApplication app)
    {
        ResultsView.Shown -= OnShown;
        app.SelectionChanged -= OnSelectionChanged;
        app.ThemeChanged -= OnThemeChanged;
        app.ControlledApplication.DocumentChanged -= OnDocumentChanged;
        app.ControlledApplication.DocumentClosing -= OnDocumentClosing;
    }

    private static PanelTheme Theme() => PanelLook.OfRevit(UIThemeManager.CurrentTheme);

    // ---- what the pane shows: the badge, and the strip answered again ---------------------------------------------

    private static void OnShown(ResultsView view, PanelContent? content)
    {
        try
        {
            if (!ReferenceEquals(_view, view))
            {
                _view = view;
                view.LayoutUpdated += (_, _) => HideOverSetup();
            }
            var before = Followed.Check;
            Followed.Shown(content is null ? null : new FollowedCheck(content.Project, content.When, content.Model, content.Missing.Count,
                                                                      content.NotStated, content.ClearWords, content.MarksAdded, content.Key));
            if (!ReferenceEquals(before, Followed.Check))
                _labels = content?.Labels ?? new Dictionary<string, string>();
            Follow();
        }
        catch (Exception x)       // never out of the pane's redraw
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["shown"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>The badge and the strip drawn again from the check followed.</summary>
    private static void Follow()
    {
        ShowBadge();
        var check = Followed.Check;
        _map = check?.Model is { } model ? SelectionMap.Of(model, check.When) : null;
        if (_map is null || check?.Key is null || check.Key != _selectedIn)
            Hide();                                       // nothing to answer from, or another project's results
        else if (_stripOn)
            Draw();                                       // the same selection, from this answer (stale: the clocks)
    }

    /// <summary>A Look up doubts the district the followed check of the project keyed <paramref name="key"/> rests on:
    /// the badge, the selection strip, Summary and Excel take it as stale (their refusals say the district is in doubt).</summary>
    internal static void ZoneDoubted(string key)
    {
        if (Followed.Changed(key, StaleReason.ZoneDoubted))
            Follow();
    }

    /// <summary>Revit's DocumentChanged: a change that changes the check (ResultRows.ChangesTheCheck) to the project
    /// whose check is followed makes it stale, whichever project the pane shows. Never throws out of Revit's event.</summary>
    private static void OnDocumentChanged(object? sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
    {
        try
        {
            if (ResultRows.ChangesTheCheck(e.GetTransactionNames().ToList(),
                                           committed: e.Operation == Autodesk.Revit.DB.Events.UndoOperation.TransactionCommitted)
                && Followed.Changed(DocKeys.Of(e.GetDocument())))
                Follow();
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["document_changed"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>Revit's DocumentClosing: the check followed taken down when its project closes.</summary>
    private static void OnDocumentClosing(object? sender, Autodesk.Revit.DB.Events.DocumentClosingEventArgs e)
    {
        try
        {
            if (Followed.Closed(DocKeys.Of(e.Document)))
                Follow();
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["document_closing"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    // ---- 13: the badge --------------------------------------------------------------------------------------------

    private static void ShowBadge()
    {
        if (_check is null)
            return;
        var badge = Followed.Badge;
        _check.LargeImage = Image(RibbonBadge.Png(badge, 32, _theme));
        _check.Image = Image(RibbonBadge.Png(badge, 16, _theme));
        _check.ToolTip = badge.ToolTip;
    }

    /// <summary>Revit's ThemeChanged, after the ribbon's own swap to the plain icons: the badge drawn back, in the new theme.</summary>
    private static void OnThemeChanged(object? sender, Autodesk.Revit.UI.Events.ThemeChangedEventArgs e)
    {
        try
        {
            _theme = Theme();
            ShowBadge();
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["theme"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    private static ImageSource Image(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }

    // ---- 14: the selection strip ----------------------------------------------------------------------------------

    /// <summary>The pane is about to select <paramref name="ids"/> itself (a result's or a card's Show): that
    /// selection is the pane's, not the architect's, so the strip doesn't answer it (ResultsPane.ShowElements).</summary>
    internal static void OwnSelection(IEnumerable<ElementId> ids) => _own = ([.. ids.Select(i => i.Value)], DateTime.UtcNow);

    /// <summary>Revit's SelectionChanged (Revit 2023+): in the project whose results the pane shows, the results that
    /// mention what is selected, at the top of the pane; nothing selected, another project, or the pane's own
    /// selection puts it away. Never throws out of Revit's event.</summary>
    private static void OnSelectionChanged(object? sender, Autodesk.Revit.UI.Events.SelectionChangedEventArgs e)
    {
        try
        {
            if (_view is null || _map is null || Followed.Check is not { } check)
                return;
            var doc = e.GetDocument();
            var ids = e.GetSelectedElements();
            if (_own is { } own && DateTime.UtcNow - own.At < TimeSpan.FromSeconds(5) && own.Ids.SetEquals(ids.Select(i => i.Value)))
            {
                _own = null;
                return;                                   // the pane's own: the strip stays as it was
            }
            if (doc is null || check.Key is null || DocKeys.Of(doc) != check.Key || ids.Count == 0 || ids.Count > 5000)
            {
                Hide();
                return;
            }
            var uids = new List<string>();
            var names = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var id in ids)
                if (doc.GetElement(id) is { } el)
                {
                    uids.Add(el.UniqueId);
                    if (ids.Count == 1)
                        names[el.UniqueId] = _labels.TryGetValue(el.UniqueId, out var l) ? l : CheckProjectCommand.Label(doc, el.UniqueId);
                }
            if (uids.Count == 0)
            {
                Hide();
                return;
            }
            _selected = uids;
            _selectedIn = DocKeys.Of(doc);
            _names = names;
            _all = false;
            _folded = false;
            _stripOn = true;
            Draw();
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("pane_extras", new Dictionary<string, object?> { ["selection"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    private static void Draw()
    {
        if (_view is not { } view || _map is null || view.ShowsSetup || view.ShowsFirstCard)
            return;
        var answer = _map.Answer(_selected, uid => _names.TryGetValue(uid, out var n) ? n : null);
        view.SelectionSlot.Child = SelectionStrip.Build(answer, id =>
        {
            _folded = true;                               // the detail gets the pane; "List them" brings the list back
            Draw();
            view.OpenResult(id);
        }, Hide, _all, () =>
        {
            _all = true;
            Draw();
        }, _folded, () =>
        {
            _folded = false;
            Draw();
        });
    }

    private static void Hide()
    {
        _stripOn = false;
        if (_view is not null)
            _view.SelectionSlot.Child = null;
    }

    /// <summary>The Setup form, or "What should Gordium check first?" (no result is listed under it yet), shown in the
    /// pane: the strip put away (it is about results).</summary>
    private static void HideOverSetup()
    {
        if (_view is { SelectionSlot.Child: not null } view && (view.ShowsSetup || view.ShowsFirstCard))
            Hide();
    }
}

/// <summary>"Summary" (the UI design pass, change 15): the last check the pane shows as a printable HTML file the
/// architect saves (<see cref="ComplianceSummary"/>: the checker's rows and words only, headed "Not a permit or an
/// approval"), then opened in their browser to print or save as PDF. Refused, saying why, when nothing was checked or
/// the model changed after the check. Writes nothing to the model.</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class SaveSummaryCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) => Run(ref message);

    /// <summary>Its dialogs' title: Revit puts the add-in's name before it ("Gordium - Summary"), so never "Gordium" again
    /// (the client-model eval of 2026-12-07 read "Gordium - Gordium").</summary>
    internal const string SummaryTitle = "Summary";

    /// <summary>The ribbon's Summary and the pane's foot's (PR 7 of the redesign): one action, reading only the pane's state.</summary>
    internal static Result Run()
    {
        var message = "";
        var result = Run(ref message);
        if (result == Result.Failed && message.Length > 0)
            Autodesk.Revit.UI.TaskDialog.Show(SummaryTitle, message);
        return result;
    }

    private static Result Run(ref string message)
    {
        var state = PaneExtras.State;
        var refused = state.SummaryRefusal(ResultsPane.CheckRuns);   // a check waiting or running: never the previous one's
        if (refused is not null || state.Check is not { } check)
        {
            Autodesk.Revit.UI.TaskDialog.Show(SummaryTitle, refused ?? "Nothing to summarise.");
            return Result.Succeeded;
        }
        var path = Ask(check.Project, check.When, check.Model?.Views?.Sets);
        if (path is null)
            return Result.Cancelled;
        try
        {
            File.WriteAllText(path, state.SummaryHtml(DateTime.Now), new UTF8Encoding(false));
            Trial.Log("summary", new Dictionary<string, object?> { ["file"] = path, ["project"] = check.Project });
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return Result.Succeeded;
        }
        catch (Exception x)
        {
            Trial.Log("summary", new Dictionary<string, object?> { ["error"] = $"{x.GetType().Name}: {x.Message}" });
            message = $"The summary couldn't be saved: {x.Message}";
            return Result.Failed;
        }
    }

    private static string? Ask(string project, DateTime when, CheckSetsShown? sets)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save the compliance summary",
            FileName = ComplianceSummary.FileName(project, when, sets),
            DefaultExt = ".html",
            Filter = "Web page, printable (*.html)|*.html",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            AddExtension = true,
            OverwritePrompt = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}

/// <summary>"Export to Excel" (Linear GOD-5): the workbook of the last check the pane shows, as the checker wrote it
/// when it checked (<see cref="ExcelExport"/>: the City's zoning worksheet filled in, one tab per building code chapter,
/// then the full check), copied to where the architect saves it, then offered (Open in Excel, Show in folder). Refused, saying why, when nothing was
/// checked, the model changed after the check, or the checker couldn't write the workbook. Writes nothing to the model.</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class ExportExcelCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements) => Run(ref message);

    /// <summary>Its dialogs' title: Revit puts the add-in's name before it ("Gordium - Export to Excel"), never "Gordium -
    /// Gordium" (the client-model eval of 2026-12-07).</summary>
    internal const string ExportTitle = "Export to Excel";

    /// <summary>The ribbon's Export to Excel and the pane's foot's (PR 7 of the redesign): one action, reading only the
    /// pane's state.</summary>
    internal static Result Run()
    {
        var message = "";
        var result = Run(ref message);
        if (result == Result.Failed && message.Length > 0)
            Autodesk.Revit.UI.TaskDialog.Show(ExportTitle, message);
        return result;
    }

    private static Result Run(ref string message)
    {
        var check = PaneExtras.State.Check;
        var folder = ExcelExport.Folder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var written = check is not null ? ExcelExport.ReportPath(folder, check.When) : null;
        var why = ExcelExport.Refusal(check?.Model, check?.When ?? default, ResultsPane.CheckRuns, written is not null && File.Exists(written),
                                      written is null ? null : ExcelExport.ErrorOf(written));
        if (why is not null || check is null || written is null)
        {
            Autodesk.Revit.UI.TaskDialog.Show(ExportTitle, why ?? "Nothing to export.");
            return Result.Succeeded;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export to Excel",
            FileName = ExcelExport.FileName(check.Project, check.When),
            DefaultExt = ".xlsx",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog() != true)
            return Result.Cancelled;
        try
        {
            File.Copy(written, dialog.FileName, overwrite: true);
            Trial.Log("export_excel", new Dictionary<string, object?> { ["file"] = dialog.FileName, ["project"] = check.Project });
        }
        catch (Exception x)
        {
            Trial.Log("export_excel", new Dictionary<string, object?> { ["error"] = $"{x.GetType().Name}: {x.Message}" });
            message = $"The workbook couldn't be saved: {x.Message}";
            return Result.Failed;
        }
        // saved, then offered: never Excel opened over Revit unasked (eval of the UX stack); a file that won't open is
        // said as that, never as a save that failed (review round 1 of the eval fixes)
        try
        {
            var (title, where) = ExcelExport.Saved(dialog.FileName);
            var saved = new Autodesk.Revit.UI.TaskDialog(ExportTitle) { MainInstruction = title, MainContent = where,
                                                                      CommonButtons = TaskDialogCommonButtons.Close };
            saved.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, ExcelExport.SavedChoices[0]);
            saved.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, ExcelExport.SavedChoices[1]);
            var chose = saved.Show();
            if (chose == TaskDialogResult.CommandLink1)
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            else if (chose == TaskDialogResult.CommandLink2)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dialog.FileName}\"") { UseShellExecute = true });
        }
        catch (Exception x)
        {
            Trial.Log("export_excel", new Dictionary<string, object?> { ["open_error"] = $"{x.GetType().Name}: {x.Message}" });
            Autodesk.Revit.UI.TaskDialog.Show(ExportTitle, ExcelExport.OpenFailed(dialog.FileName, x.Message));
        }
        return Result.Succeeded;
    }
}
