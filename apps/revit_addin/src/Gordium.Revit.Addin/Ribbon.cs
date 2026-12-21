using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using RevitButton = Autodesk.Revit.UI.RibbonButton;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Gordium tab, built from <see cref="RibbonPlan"/> (docs/revit/ui_design_pass.md section 2.2; UI polish change
/// 48; the GOD-21 ribbon, Ben 2026-12-19; GOD-30): Gordium (Project details and Check, large, then the Export pull-down:
/// Summary (print or save as PDF), Excel workbook; in work order), Help (About small, and the Trial
/// pull-down only in a trial build or with <c>GORDIUM_TRIAL=1</c>). Each button's 16 and 32 px icons are drawn by <see cref="RibbonIcons"/> in Revit's theme;
/// Revit doesn't switch an add-in's images by theme, so they are swapped on ThemeChanged (as Autodesk's own sample
/// does: The Building Coder, "Dark Icons", 2023). The request files the trial runs by (App's Idling handler) never
/// depend on a button: they work with or without the Trial panel.
/// </summary>
internal static class Ribbon
{
#if GORDIUM_TRIAL_BUILD
    /// <summary>A trial build (install_trial_addin.ps1 builds one, <c>-p:GordiumTrial=true</c>): the Trial panel always.</summary>
    internal const bool TrialBuild = true;
#else
    /// <summary>Not a trial build: the Trial panel only with <c>GORDIUM_TRIAL=1</c>.</summary>
    internal const bool TrialBuild = false;
#endif

    /// <summary>The command each button runs, by its id.</summary>
    private static readonly Dictionary<string, Type> Commands = new(StringComparer.Ordinal)
    {
        [RibbonPlan.CheckProject] = typeof(CheckProjectCommand),
        [RibbonPlan.MarkFacts] = typeof(MarkForEgressCommand),        // Project details: opens the Setup form in the pane
        [RibbonPlan.Panel] = typeof(TogglePanelCommand),              // not on the ribbon since the GOD-21 ribbon
        [RibbonPlan.Summary] = typeof(SaveSummaryCommand),
        [RibbonPlan.ExportExcel] = typeof(ExportExcelCommand),
        [RibbonPlan.About] = typeof(AboutCommand),
        [RibbonPlan.CheckBoxHouse] = typeof(CheckBoxHouseCommand),
        [RibbonPlan.RecordScenes] = typeof(RecordScenesCommand),
        [RibbonPlan.ReadInside] = typeof(ReadInteriorCommand),
        [RibbonPlan.RecordHouses] = typeof(RecordHousesCommand),
    };

    private static readonly List<(RevitButton Button, string Icon)> Made = [];
    private static readonly Dictionary<(string, int, PanelTheme), ImageSource> Images = [];
    private static PanelTheme _theme = PanelTheme.Light;

    /// <summary>Whether this session shows the Trial panel.</summary>
    internal static bool TrialOn() =>
        RibbonPlan.TrialOn(TrialBuild, Environment.GetEnvironmentVariable(RibbonPlan.TrialVariable));

    /// <summary>Makes the tab, its panels and buttons, with the icons of Revit's current theme.</summary>
    internal static void Build(UIControlledApplication app)
    {
        try
        {
            app.CreateRibbonTab(RibbonPlan.Tab);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // the tab already exists (another Gordium build loaded): add the panels to it
        }
        try
        {
            _theme = Theme();
        }
        catch (Exception x)       // a theme that can't be read: the light icons, and the log says why
        {
            Trial.Log("ribbon", new Dictionary<string, object?> { ["theme"] = $"{x.GetType().Name}: {x.Message}" });
        }
        var trial = TrialOn();
        foreach (var plan in RibbonPlan.Panels(trial))
        {
            var panel = app.CreateRibbonPanel(RibbonPlan.Tab, plan.Name);
            foreach (var b in plan.Buttons)
                Add(b, data => panel.AddItem(data) as PushButton);
            AddSmall(panel, plan.Small);
            if (plan.Pulldown is { } menu)
            {
                try
                {
                    var data = new PulldownButtonData(menu.Id, menu.Text)
                    {
                        ToolTip = menu.ToolTip, Image = Image(menu.Icon, 16, _theme), LargeImage = Image(menu.Icon, 32, _theme),
                    };
                    if (panel.AddItem(data) is PulldownButton made)
                    {
                        Made.Add((made, menu.Icon));
                        foreach (var b in menu.Buttons)
                            Add(b, made.AddPushButton);
                    }
                }
                catch (Exception x)       // a pull-down that can't be made never takes the other buttons down
                {
                    Trial.Log("ribbon", new Dictionary<string, object?> { ["button"] = menu.Id, ["error"] = $"{x.GetType().Name}: {x.Message}" });
                }
            }
        }
        Trial.Log("ribbon", new Dictionary<string, object?>
        {
            ["trial"] = trial, ["trial_build"] = TrialBuild, ["theme"] = _theme.ToString(),
            ["buttons"] = Made.Select(m => m.Button.Name).ToList(),
        });
    }

    /// <summary>A panel's small buttons: two or three stacked one under the other (Revit's AddStackedItems); one alone is
    /// added as a panel button and then drawn small (<see cref="DrawSmall"/>). A stack that can't be made falls back to
    /// one button each, never none.</summary>
    private static void AddSmall(Autodesk.Revit.UI.RibbonPanel panel, IReadOnlyList<Gordium.Revit.Reading.RibbonButton> small)
    {
        if (small.Count == 1)
        {
            Add(small[0], data => panel.AddItem(data) as PushButton);
            DrawSmall(panel.Name, small[0].Id);
            return;
        }
        if (small.Count is 2 or 3)
        {
            try
            {
                var data = small.Select(Data).ToList();
                var made = data.Count == 2 ? panel.AddStackedItems(data[0], data[1]) : panel.AddStackedItems(data[0], data[1], data[2]);
                foreach (var (item, b) in made.Zip(small))
                    if (item is PushButton button)
                        Made.Add((button, b.Icon));
                return;
            }
            catch (Exception x)       // a stack that can't be made: each button on its own, as before
            {
                Trial.Log("ribbon", new Dictionary<string, object?> { ["stack"] = panel.Name, ["error"] = $"{x.GetType().Name}: {x.Message}" });
            }
        }
        foreach (var b in small)
            Add(b, data => panel.AddItem(data) as PushButton);
    }

    /// <summary>A lone panel button drawn small (its 16 px icon, its words beside it), as a stacked one is. Revit's API
    /// makes a lone panel button large and has no size of its own, so this goes through the ribbon's own controls
    /// (AdWindows, where Revit draws its ribbon; Autodesk's samples and The Building Coder use it the same way). Never
    /// throws: a button it can't find or change stays large, and the log says why.</summary>
    private static void DrawSmall(string panel, string id)
    {
        try
        {
            // Revit names an add-in's control "CustomCtrl_%CustomCtrl_%{tab}%{panel}%{button id}"
            var suffix = $"%{RibbonPlan.Tab}%{panel}%{id}";
            var item = Autodesk.Windows.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t => t.Id == RibbonPlan.Tab)?.Panels
                .SelectMany(p => p.Source.Items).FirstOrDefault(i => i.Id?.EndsWith(suffix, StringComparison.Ordinal) == true);
            if (item is null)
            {
                Trial.Log("ribbon", new Dictionary<string, object?> { ["small"] = id, ["error"] = "not found on the ribbon: drawn large" });
                return;
            }
            item.Size = Autodesk.Windows.RibbonItemSize.Standard;
            item.ShowText = true;
            if (item is Autodesk.Windows.RibbonButton button)
                button.Orientation = System.Windows.Controls.Orientation.Horizontal;
        }
        catch (Exception x)       // a button left large is still a button
        {
            Trial.Log("ribbon", new Dictionary<string, object?> { ["small"] = id, ["error"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>A button's data for Revit: its command, words, tooltips and icons.</summary>
    private static PushButtonData Data(Gordium.Revit.Reading.RibbonButton b)
    {
        var data = new PushButtonData(b.Id, b.Text, Assembly.GetExecutingAssembly().Location, Commands[b.Id].FullName)
        {
            ToolTip = b.ToolTip,
            LongDescription = b.LongDescriptionText,
            Image = Image(b.Icon, 16, _theme),
            LargeImage = Image(b.Icon, 32, _theme),
        };
        if (b.AnyTime)
            data.AvailabilityClassName = typeof(AnyTime).FullName;
        else if (b.WaitsForCheck)
            data.AvailabilityClassName = typeof(NotWhileChecking).FullName;
        return data;
    }

    /// <summary>One push button made by <paramref name="add"/> (a panel's AddItem, or a pull-down's AddPushButton).</summary>
    private static void Add(Gordium.Revit.Reading.RibbonButton b, Func<PushButtonData, PushButton?> add)
    {
        try
        {
            if (add(Data(b)) is { } made)
                Made.Add((made, b.Icon));
        }
        catch (Exception x)       // one button that can't be made never takes the others (or the add-in) down
        {
            Trial.Log("ribbon", new Dictionary<string, object?> { ["button"] = b.Id, ["error"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    /// <summary>Revit's ThemeChanged: the buttons' icons swapped to the new theme's. Never throws out of Revit's event.</summary>
    internal static void OnThemeChanged(object? sender, Autodesk.Revit.UI.Events.ThemeChangedEventArgs e)
    {
        try
        {
            var theme = Theme();
            if (theme == _theme)
                return;
            _theme = theme;
            foreach (var (button, icon) in Made)
            {
                button.Image = Image(icon, 16, theme);
                button.LargeImage = Image(icon, 32, theme);
            }
        }
        catch (Exception x)       // never out of Revit's event
        {
            Trial.Log("ribbon", new Dictionary<string, object?> { ["theme"] = $"{x.GetType().Name}: {x.Message}" });
        }
    }

    private static PanelTheme Theme() => PanelLook.OfRevit(UIThemeManager.CurrentTheme);

    /// <summary>An icon as WPF reads it, drawn once per size and theme.</summary>
    private static ImageSource? Image(string icon, int size, PanelTheme theme)
    {
        if (Images.TryGetValue((icon, size, theme), out var made))
            return made;
        try
        {
            using var png = new MemoryStream(RibbonIcons.Png(icon, size, theme));
            var image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            return Images[(icon, size, theme)] = image;
        }
        catch (Exception x)       // an icon that can't be drawn leaves its button with words only, never no button
        {
            Trial.Log("ribbon", new Dictionary<string, object?> { ["icon"] = $"{icon} {size} {theme}", ["error"] = $"{x.GetType().Name}: {x.Message}" });
            return null;
        }
    }
}

/// <summary>Usable with no project open (Panel, About): Revit otherwise greys an add-in's button until one is.</summary>
public sealed class AnyTime : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
}

/// <summary>Usable once a project is open (Revit's default for an add-in command) and no check waits or runs: the
/// Export pull-down's Summary and Excel workbook (RibbonButton.WaitsForCheck), greyed during a check as the pane's Export
/// is (the design pass, screens 7 and 14), so they never export the previous check. Their commands refuse then too.</summary>
public sealed class NotWhileChecking : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        try
        {
            return applicationData.ActiveUIDocument is not null && !ResultsPane.CheckRuns;
        }
        catch (Exception)         // Revit asks often; never throw out of it (the command still refuses if it runs)
        {
            return true;
        }
    }
}

/// <summary>The pane toggle (on the ribbon until the GOD-21 ribbon; Check and Project details open the pane now): shows the Gordium pane, or hides it when it is showing. Revit keeps where it is docked.</summary>
[Transaction(TransactionMode.ReadOnly)]
public sealed class TogglePanelCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            var pane = commandData.Application.GetDockablePane(ResultsPane.Id);
            if (pane.IsShown())
                pane.Hide();
            else
                pane.Show();
            return Result.Succeeded;
        }
        catch (Exception e)
        {
            Trial.Log("results_panel", new Dictionary<string, object?> { ["toggle"] = $"{e.GetType().Name}: {e.Message}" });
            message = PaneWords.PaneWontOpen;
            return Result.Failed;
        }
    }
}
