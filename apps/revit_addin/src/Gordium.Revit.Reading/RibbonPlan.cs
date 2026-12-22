namespace Gordium.Revit.Reading;

/// <summary>One button on the Gordium tab (docs/revit/ui_design_pass.md section 2.2).</summary>
/// <param name="Id">Revit's name for the button, kept stable. Revit names an add-in's Quick Access Toolbar copy and
/// keyboard shortcut by tab, panel and name, so moving a button to another panel loses them once: Mark facts, About,
/// Read inside and Record houses moved panels in the ribbon pass (PR 2); Check project and Set up moved to the Gordium
/// panel, and Summary and Export to Excel into the Export pull-down, in the GOD-21 ribbon (Results left it); the Export
/// pull-down's Summary and Excel workbook moved from the Results panel to the Gordium panel in GOD-30: a copy or shortcut
/// made before must be added again by the architect, once (nothing restores it).</param>
/// <param name="Text">The words under the icon; a line break where Revit should wrap a large button's words.</param>
/// <param name="ToolTip">One line, shown on hover.</param>
/// <param name="LongDescription">Up to three short lines, shown on a longer hover (Revit's LongDescription).</param>
/// <param name="Icon">The icon's name in <see cref="RibbonIcons"/>.</param>
/// <param name="AnyTime">Usable with no project open (About); the others keep Revit's default for an add-in
/// command (usable once a project is open), as before.</param>
/// <param name="WaitsForCheck">Greyed while a check runs (the Export pull-down's Summary and Excel workbook: the design
/// pass, screens 7 and 14, "nothing that starts or exports is live during a check"): they would export the previous
/// check, whose results the running one is about to replace. Their commands refuse then too
/// (<see cref="FollowedState.SummaryRefusal"/>, <see cref="ExcelExport.Refusal"/>), for a click Revit let through
/// before it greyed them.</param>
public sealed record RibbonButton(string Id, string Text, string ToolTip, IReadOnlyList<string> LongDescription, string Icon,
                                  bool AnyTime = false, bool WaitsForCheck = false)
{
    /// <summary>The button's words on one line ("Project details").</summary>
    public string Name => Text.Replace('\n', ' ');

    /// <summary>The long description as Revit takes it: its lines joined by line breaks.</summary>
    public string LongDescriptionText => string.Join("\n", LongDescription);
}

/// <summary>A pull-down on a panel (one button that drops its own list): the Gordium panel's Export (the summary and
/// the workbook, GOD-21 ribbon, Ben 2026-12-19), and the trial's test tools in one "Trial" pull-down, out of the
/// architect's way (UI polish, change 48).</summary>
/// <param name="Id">Revit's name for the pull-down.</param>
/// <param name="Text">Its words under the icon.</param>
/// <param name="ToolTip">One line, shown on hover.</param>
/// <param name="Icon">The icon's name in <see cref="RibbonIcons"/>.</param>
/// <param name="Buttons">Its buttons, in order.</param>
public sealed record RibbonPulldown(string Id, string Text, string ToolTip, string Icon, IReadOnlyList<RibbonButton> Buttons);

/// <summary>One panel of the Gordium tab, drawn left to right: its large buttons, then its small ones (one under the
/// other: Revit's stacked items when there are two or three), then its pull-down (if any).</summary>
/// <param name="Name">The panel's name, under it.</param>
/// <param name="Buttons">Its large buttons (32 px icon, words under it).</param>
/// <param name="Pulldown">Its pull-down, drawn large, after the rest.</param>
public sealed record RibbonPanel(string Name, IReadOnlyList<RibbonButton> Buttons, RibbonPulldown? Pulldown = null)
{
    /// <summary>Its small buttons (16 px icon, words beside it), after the large ones: two or three are stacked one
    /// under the other; one alone is drawn small too.</summary>
    public IReadOnlyList<RibbonButton> Small { get; init; } = [];

    /// <summary>Every button the panel holds, as drawn: its large ones, its small ones, then its pull-down's.</summary>
    public IEnumerable<RibbonButton> All =>
        Pulldown is null ? Buttons.Concat(Small) : Buttons.Concat(Small).Concat(Pulldown.Buttons);
}

/// <summary>
/// The Gordium tab as data (docs/revit/ui_design_pass.md section 2.2; the GOD-21 ribbon, Ben 2026-12-19): which panels
/// and buttons exist, their words and icons. An architect sees <b>Gordium</b> (Project details, Check and the Export
/// pull-down, in work order: GOD-30; both buttons open the Gordium pane, so there is no Show pane button; Export holds
/// the summary to print or save as PDF, and the Excel workbook) and <b>Help</b> (About, small); the trial's test tools are one <b>Trial</b> pull-down on the Help panel,
/// made only in a trial build or with <c>GORDIUM_TRIAL=1</c>. The add-in builds the ribbon from this list
/// (App.OnStartup), so what it shows is what is tested here. No Settings button yet: there is nothing to set.
/// </summary>
public static class RibbonPlan
{
    public const string Tab = "Gordium";

    /// <summary>The results pane's title, and its header's (design pass section 2.3: one pane, "Gordium"; the pane id
    /// stays the same, so Revit keeps where it is docked).</summary>
    public const string PaneTitle = "Gordium";

    /// <summary>The environment variable that adds the Trial panel to any build: exactly "1" (spaces around it allowed).</summary>
    public const string TrialVariable = "GORDIUM_TRIAL";

    public const string CheckProject = "gordium_check_project";
    public const string MarkFacts = "gordium_mark_for_egress";
    public const string Panel = "gordium_results_panel";
    public const string About = "gordium_about";
    public const string Summary = "gordium_summary";
    public const string ExportExcel = "gordium_export_excel";
    public const string CheckBoxHouse = "gordium_check_box_house";
    public const string RecordScenes = "gordium_record_scenes";
    public const string ReadInside = "gordium_read_interior";
    public const string RecordHouses = "gordium_record_houses";
    public const string TrialMenu = "gordium_trial";

    /// <summary>Whether the Trial panel is made: a trial build (install_trial_addin.ps1 builds one), or
    /// <c>GORDIUM_TRIAL</c> set to "1" in the environment Revit started with.</summary>
    public static bool TrialOn(bool trialBuild, string? variable) => trialBuild || variable?.Trim() == "1";

    public const string ExportMenu = "gordium_export";

    /// <summary>The Setup screens' name, on the ribbon and in the pane (Ben, 2026-12-19: "Project details", was Set up).</summary>
    public const string DetailsName = SetupPages.Title;

    // Project details and Check, two large buttons in work order (Ben, 2026-12-19; GOD-6's Set up left of Check project,
    // 2026-11-30, kept): both open the Gordium pane, so there is no Show pane button. A project not set up is sent to
    // Project details by Check itself, before any progress is drawn (SetupGate.ShowBeforeRead), and Save and check runs it
    private static readonly RibbonButton DetailsButton = new(MarkFacts, "Project\ndetails",
        ZoningSwitch.On ? "The address, and what Gordium can't read: lot, use, escape openings, exits"
                        : "The state and ZIP code, and what Gordium can't read: use, escape openings, exits",
        ["Opens Project details in the Gordium pane: what you choose is written when you click Save (or Accept).",
         ZoningSwitch.On ? "Steps: the project's facts, the codes in force at the address, its sleeping rooms, more facts."
                         : "Steps: the project's facts, the codes in force there, its sleeping rooms, more facts.",
         "Adds Gordium's fields if missing (and a maker's clear opening as a draft)."],
        RibbonIcons.MarkFacts);

    private static readonly RibbonButton CheckButton = new(CheckProject, "Check",
        ZoningSwitch.On ? "Check this design's egress, and zoning where Gordium has it, at its address"
                        : "Check this design's egress against the building codes in force there",
        ["Results open in the Gordium pane.",
         "Adds Gordium's fields if missing (and a maker's clear opening as a draft), then reads the model.",
         ZoningSwitch.On ? "If a fact is missing (zone, use…), the pane asks for it first, in Project details."
                         : "If a fact is missing (use…), the pane asks for it first, in Project details."],
        RibbonIcons.CheckProject);

    /// <summary>The Gordium panel's pull-down, after Check (GOD-30, the pane design pass: one panel in work order, Project
    /// details → Check → Export): the summary (a printable web page for now: its name says so, until a real PDF exists)
    /// and the Excel workbook.</summary>
    private static readonly RibbonPulldown Export = new(ExportMenu, "Export", "Save the last check: a summary to print, or an Excel workbook",
        RibbonIcons.Export,
    [
        new(Summary, "Summary (print or save as PDF)", "A printable summary of the last check (not a permit or approval)",
            ["Every result: proposed, required, its verdict and the code's exact words, as the checker said them.",
             "Opens in your browser to print or save as PDF; every needs review is for you to resolve.",
             "Only for results that still stand: after a change to the model, check again first."],
            RibbonIcons.Summary, WaitsForCheck: true),
        new(ExportExcel, "Excel workbook", ZoningSwitch.On ? "Last check as Excel: code tabs, and a zoning worksheet where zoning is checked"
                                                           : "Last check as Excel: one tab per building code chapter",
            [.. (ZoningSwitch.On ? new[] { "Where zoning is checked, its worksheet: measured values, the district's limits, what doesn't conform." } : []),
             "One tab per building code chapter checked, one row per clause; every needs review is for you.",
             "Only for results that still stand: after a change to the model, check again first."],
            RibbonIcons.Excel, WaitsForCheck: true),
    ]);

    /// <summary>Project details, Check, then Export: one panel in the order the work goes (GOD-30; the Results panel that
    /// held Export alone is gone).</summary>
    private static readonly RibbonPanel Main = new(Tab, [DetailsButton, CheckButton], Export);

    private static readonly RibbonButton AboutButton = new(About, "About", "That Gordium's rules are drafts, which build Revit loaded, and its log",
        ["Says the rules are drafts: drafted from the code's text, verified by code, not yet reviewed by an architect.",
         "Shows Revit's version, the add-in's build and the .NET runtime it runs on.",
         "Nothing is sent anywhere."],
        RibbonIcons.About, AnyTime: true);

    private static readonly RibbonPanel Help = new("Help", []) { Small = [AboutButton] };

    /// <summary>The trial's test tools, one pull-down (shown only in a trial build or with GORDIUM_TRIAL=1).</summary>
    private static readonly RibbonPulldown TrialTools = new(TrialMenu, "Trial", "Trial tools: test scenes and recordings (not for design work)",
        RibbonIcons.TrialTool,
    [
        new(CheckBoxHouse, "Check box house", "Trial: check the box house scene against its hand-worked verdicts",
            ["Starts Gordium's checker and checks conformance scene 01 (the box house).",
             "Compares every row with the scene's hand-worked verdicts; the result is logged."],
            RibbonIcons.TrialTool),
        new(RecordScenes, "Record scenes", "Trial: draw and record every conformance scene",
            ["Draws each scene in a new Revit model and reads it as a check would.",
             "Records it to test_data/host_conformance/recorded/revit/ and checks it by the suite's rules."],
            RibbonIcons.TrialTool),
        new(ReadInside, "Read inside", "Trial: read this project's inside as a check would, and log it",
            ["Reads the rooms, escape windows, doors and stairs, and says what is left out and why.",
             "Nothing is sent to the checker."],
            RibbonIcons.TrialTool),
        new(RecordHouses, "Record houses", "Trial: draw and record each hand-worked interior house",
            ["Draws each house in a new Revit project and reads it.",
             "Records it to test_data/interior_houses/recorded/revit/ and checks it against the hand-worked measures."],
            RibbonIcons.TrialTool),
    ]);

    /// <summary>The tab's panels in order: Gordium, Help (with the Trial pull-down when <paramref name="trial"/>).</summary>
    public static IReadOnlyList<RibbonPanel> Panels(bool trial) =>
        [Main, trial ? Help with { Pulldown = TrialTools } : Help];

    /// <summary>Every button on the tab, panel by panel (a pull-down's buttons after its panel's own).</summary>
    public static IEnumerable<RibbonButton> Buttons(bool trial) => Panels(trial).SelectMany(p => p.All);
}
