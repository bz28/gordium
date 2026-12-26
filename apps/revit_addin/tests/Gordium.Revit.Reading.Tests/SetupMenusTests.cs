using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-126 PR 3 (Ben's review of Dec 21, root cause 5: "four menu styles in Setup"): one menu style. GOD-55
/// (absorbing GOD-51, the existing building method menu slow to open): every single-answer question is the themed
/// dropdown, never a context menu built on each open. GOD-80: the groups before a change of occupancy are ticked in the
/// same many-answer menu as the occupancy groups, never typed. GOD-49: a fold inside a topic folds only itself.</summary>
public sealed class SetupMenusTests
{
    private static string Src(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static MarkValue Text(string t) => new(true, Text: t);

    // existing work with a change of occupancy: the groups before it are asked
    private static readonly Dictionary<Guid, MarkValue> Change = new()
    {
        [Marks.ProjectWork.Guid] = Text("Existing building work"), [Marks.ChangeOfOccupancy.Guid] = new(true, 1),
    };

    private static SetupField Previous(RevitModel model, SetupDraft? draft = null) =>
        SetupScreen.Build(model, [], null, draft).Fields.Single(f => f.Mark == Marks.PreviousOccupancyGroups);

    [Fact]
    public void A_single_answer_question_is_the_one_dropdown_never_a_context_menu()
    {
        var menu = Src("AnswerSwitch.cs");
        Assert.DoesNotContain("ContextMenu", menu, StringComparison.Ordinal);
        Assert.DoesNotContain("MenuItem", menu, StringComparison.Ordinal);
        Assert.Contains("var combo = new C.ComboBox", menu, StringComparison.Ordinal);
        // its list scrolls inside itself, sized as every other dropdown of the form
        Assert.Contains("MaxDropDownHeight = SetupFacts.DropDownHeight(choices.Count + 1)", menu, StringComparison.Ordinal);
        // "Clear answer" kept, the line before it never a row that can be chosen
        Assert.Contains("Content = ChooseMenu.ClearAnswer, IsEnabled = ChooseMenu.CanClear(chosen)", menu, StringComparison.Ordinal);
        Assert.Contains("Content = new C.Separator(), IsEnabled = false", menu, StringComparison.Ordinal);
        // no context menu anywhere in Setup's steps
        foreach (var file in new[] { "SetupControls.cs", "MoreFactsStep.cs", "ProjectStep.cs", "RoomsStep.cs", "CodeBooksStep.cs", "SetupView.cs" })
            Assert.DoesNotContain("ContextMenu", Src(file), StringComparison.Ordinal);
    }

    [Fact]
    public void The_many_answer_box_wears_the_dropdowns_look_and_Escape_leaves_the_keyboard_on_it()
    {
        var controls = Src("SetupControls.cs");
        Assert.Contains("box.SetResourceReference(W.FrameworkElement.StyleProperty, MenuBoxStyle);", controls, StringComparison.Ordinal);
        // the keyboard on the box before the list closes (its Closed draws the form again, and the new box takes it)
        Assert.Contains("                box.Focus();\n                popup.IsOpen = false;", controls, StringComparison.Ordinal);
        Assert.Contains("Child = new C.ScrollViewer { Content = list", controls, StringComparison.Ordinal);
        var styles = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "PanelStyles.xaml"));
        Assert.Contains("<Style x:Key=\"menu.box\" TargetType=\"ToggleButton\">", styles, StringComparison.Ordinal);
        // the same chevron as the ComboBox's
        Assert.Equal(2, styles.Split("Data=\"M 0 0 L 4 4 L 8 0\"").Length - 1);
        // a dropdown row that can't be chosen reads greyed ("Clear answer" with nothing to clear)
        var item = styles[styles.IndexOf("<Style TargetType=\"ComboBoxItem\">", StringComparison.Ordinal)..];
        Assert.Contains("<Trigger Property=\"IsEnabled\" Value=\"False\">\n              <Setter Property=\"Foreground\" Value=\"{DynamicResource text.muted}\" />",
                        item.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void The_groups_before_a_change_are_ticked_in_the_same_menu_as_the_groups()
    {
        var field = Previous(Model(Change));
        Assert.Equal(FieldKind.Choice, field.Kind);
        Assert.True(field.Many);
        Assert.Equal(OccupancyGroupWords.Words, field.Choices.Select(c => c.Value));
        // ticked: one list in the book's order, written as the checker reads it
        var draft = new SetupDraft();
        draft.Choose(Marks.PreviousOccupancyGroups, "R-3, B");
        var (writes, problems) = draft.Writes([Previous(Model(Change), draft)]);
        Assert.Empty(problems);
        Assert.Equal(OccupancyGroupWords.Join(["B", "R-3"]), writes.Single().Value.Text);
        Assert.True(SetupSteps.Done(Previous(Model(Change), draft), draft));
    }

    [Fact]
    public void Two_saved_groups_count_as_answered_as_they_did_before_Save()
    {
        // orchestrator review round 5 of #666 (live check 3): ticked B and R-3 read "3 answered", saved "2 answered" — the
        // saved list matched no single choice. It is read as the groups it is; words that aren't groups still don't count
        var saved = Model(new(Change) { [Marks.PreviousOccupancyGroups.Guid] = Text("B, R-3") });
        var empty = new SetupDraft();
        Assert.True(FactTopics.Answered(Previous(saved, empty), empty));
        var ticked = new SetupDraft();
        ticked.Choose(Marks.PreviousOccupancyGroups, "B, R-3");
        Assert.Equal(MoreFacts.Asked(SetupScreen.Build(Model(Change), [], null, ticked), ticked).Answered(ticked),
                     MoreFacts.Asked(SetupScreen.Build(saved, [], null, empty), empty).Answered(empty));
        var words = Model(new(Change) { [Marks.PreviousOccupancyGroups.Guid] = Text("garage") });
        Assert.False(FactTopics.Answered(Previous(words, empty), empty));
        Assert.True(FactTopics.Answered(Previous(Model(new(Change) { [Marks.PreviousOccupancyGroups.Guid] = Text("B") }), empty), empty));
    }

    [Fact]
    public void Every_group_unticked_leaves_the_answer_open_never_a_group()
    {
        // groups held, all unticked: cleared (not stated), so the rules it settles need review; never a group kept
        var held = Model(new(Change) { [Marks.PreviousOccupancyGroups.Guid] = Text("R-3") });
        var draft = new SetupDraft();
        draft.Choose(Marks.PreviousOccupancyGroups, "");
        var field = Previous(held, draft);
        var write = draft.Writes([field]).Writes.Single();
        Assert.Equal("", write.Value.Text);
        Assert.Null(Marks.Text(write.Value));                     // read as not stated
        Assert.False(SetupSteps.Done(field, draft));
        // nothing held and nothing ticked: nothing written, still open
        var blank = new SetupDraft();
        blank.Choose(Marks.PreviousOccupancyGroups, "");
        Assert.Empty(blank.Writes([Previous(Model(Change), blank)]).Writes);
        // words Revit holds that aren't groups: a problem to correct, never erased by unticking
        var typed = Model(new(Change) { [Marks.PreviousOccupancyGroups.Guid] = Text("garage") });
        var untick = new SetupDraft();
        untick.Choose(Marks.PreviousOccupancyGroups, "");
        Assert.NotNull(Previous(typed).Problem);
        Assert.Empty(untick.Writes([Previous(typed, untick)]).Writes);
    }

    [Fact]
    public void A_dropdown_on_a_results_page_keeps_its_own_keys()
    {
        // orchestrator review of #666: the question's menu is a ComboBox now, and its open list's Escape tunnelled through
        // the pane's keys, which took it as Back (the result's page left); Alt+Up / Alt+Down and Space are its own too
        var view = Src("ResultsView.cs");
        Assert.Contains("ReferenceEquals(_bodyHost.Child, _detail) && !MenuOpen(_detail) && !MenusOwnKey(e) && DetailKey(e))", view, StringComparison.Ordinal);
        Assert.Contains("if (Within<C.ComboBox>(e.OriginalSource) is null)", view, StringComparison.Ordinal);
        // and Space opens the menu's list itself (a WPF ComboBox doesn't): the render 16c checks it on a real page
        Assert.Contains("combo.IsDropDownOpen = true;", Src("AnswerSwitch.cs"), StringComparison.Ordinal);
        // Alt+Up / Alt+Down left to the dropdown, never a step to another result (orchestrator review round 2: unpinned)
        Assert.Contains("return key is I.Key.Up or I.Key.Down && I.Keyboard.Modifiers == I.ModifierKeys.Alt", view, StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_dropdown_never_changes_its_answer_on_a_key()
    {
        // orchestrator review round 2 of #666: Down, End or a typed letter on a closed ComboBox moved its selection, taken
        // as the architect's pick; a Save then wrote it. Those keys open the list; text search is off
        var menu = Src("AnswerSwitch.cs");
        Assert.Contains("combo.IsTextSearchEnabled = false;", menu, StringComparison.Ordinal);
        Assert.Contains("if (!combo.IsDropDownOpen && !alt && OpensList(key))", menu, StringComparison.Ordinal);
        // the root rule (review round 6): only a selection in the open list, or by a committing key there, is a pick;
        // any other (the wheel, a UI Automation Select while closed) is put back and passed on as nothing
        // a committing key in the open list keeps its pick (Enter closes the list, then selects): render 16c picks by Enter and a click
        Assert.Contains("else if (combo.IsDropDownOpen && (key is W.Input.Key.Enter or W.Input.Key.F4 || alt && key is W.Input.Key.Up or W.Input.Key.Down))\n            {\n                // WPF closes the list, then selects the highlighted line: that selection is the pick\n                committing = true;\n                combo.Dispatcher.BeginInvoke(() => committing = false, W.Threading.DispatcherPriority.Loaded);", menu, StringComparison.Ordinal);
        Assert.Contains("if (!combo.IsDropDownOpen && !committing)\n            {\n                reverting = true;\n                combo.SelectedItem = start;", menu, StringComparison.Ordinal);
        Assert.Contains("PickOnly(combo, () =>", menu, StringComparison.Ordinal);
        foreach (var key in new[] { "Space", "Up", "Down", "Left", "Right", "Home", "End", "PageUp", "PageDown" })
            Assert.Contains("W.Input.Key." + key, menu[menu.IndexOf("internal static bool OpensList(", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public void Setups_own_dropdowns_answer_only_on_a_pick_in_their_open_list()
    {
        // GOD-208: the district, the use, the sprinkler system (step 1's Choice dropdowns) and a room's function menu moved
        // their answer on a key or the wheel while closed; they share the question menu's rule (AnswerSwitch.PickOnly)
        Assert.Contains("AnswerSwitch.PickOnly(combo, () =>\n                {\n                    if (combo.SelectedItem is C.ComboBoxItem { Tag: string value })\n                        ChooseFrom(combo, f.Mark, value);",
                        Src("SetupControls.cs"), StringComparison.Ordinal);
        Assert.Contains("AnswerSwitch.PickOnly(menu, () =>", Src("RoomsStep.cs"), StringComparison.Ordinal);
        // no Setup dropdown passes a selection on by a handler of its own
        foreach (var file in new[] { "SetupControls.cs", "RoomsStep.cs", "MoreFactsStep.cs", "ProjectStep.cs", "CodeBooksStep.cs", "SetupView.cs" })
            Assert.DoesNotContain("SelectionChanged +=", Src(file), StringComparison.Ordinal);
    }

    [Fact]
    public void Tab_leaves_an_open_list_and_a_long_list_scrolls_inside_a_short_pane()
    {
        // live eval of #666 (2026-12-25), check 8: Tab in an open list moved through its lines and kept it open; now it
        // closes the list with the answer as it was and moves the keyboard on
        var menu = Src("AnswerSwitch.cs");
        Assert.Contains("else if (combo.IsDropDownOpen && key == W.Input.Key.Tab)", menu, StringComparison.Ordinal);
        var tab = menu[menu.IndexOf("else if (combo.IsDropDownOpen && key == W.Input.Key.Tab)", StringComparison.Ordinal)..];
        tab = tab[..tab.IndexOf("e.Handled = true;", StringComparison.Ordinal)];
        Assert.Contains("combo.IsDropDownOpen = false;", tab, StringComparison.Ordinal);
        Assert.Contains("combo.MoveFocus(", tab, StringComparison.Ordinal);
        // Shift+Tab goes back, Tab forward (orchestrator review round 5: only MoveFocus( was pinned)
        Assert.Contains("back ? W.Input.FocusNavigationDirection.Previous : W.Input.FocusNavigationDirection.Next", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("committing = true", tab, StringComparison.Ordinal);    // never a pick
        // check 1's caveat: the list held to the room the pane gives it (above or below), never past it
        // every row the list holds when it opens (round 5: a held value off the list and the separator were left out)
        Assert.Contains("combo.DropDownOpened += (_, _) => FitList(combo, combo.Items.Count);", menu, StringComparison.Ordinal);
        // the groups' ticks popup fitted the same way, before it opens
        Assert.Contains("AnswerSwitch.FitPopup(box, popup, frame, (choices.Count + 3) / 4);\n            popup.IsOpen = box.IsChecked == true;", Src("SetupControls.cs"), StringComparison.Ordinal);
        // FitPopup's own body (round 6, F9: the whole-file pin also matched FitList's line): its height and its direction
        var fitPopup = menu[menu.IndexOf("internal static void FitPopup(", StringComparison.Ordinal)..];
        fitPopup = fitPopup[..fitPopup.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("var (height, up) = SetupFacts.DropDownIn(lines, below, top);", fitPopup, StringComparison.Ordinal);
        Assert.Contains("frame.MaxHeight = height;", fitPopup, StringComparison.Ordinal);
        Assert.Contains("popup.Placement = up ? C.Primitives.PlacementMode.Top : C.Primitives.PlacementMode.Bottom;", fitPopup, StringComparison.Ordinal);
        Assert.Equal(SetupFacts.DropDownHeight(15), SetupFacts.DropDownHeightIn(15, 900, 100));          // room enough: every line
        Assert.Equal(292, SetupFacts.DropDownHeightIn(15, 300, 120));                                    // the larger room, less 8
        Assert.Equal(292, SetupFacts.DropDownHeightIn(15, 120, 300));                                    // above, when that is larger (and opens up)
        Assert.Equal(SetupFacts.DropDownLeast, SetupFacts.DropDownHeightIn(15, 40, 30));                 // never under the least
        Assert.True(SetupFacts.DropDownHeightIn(15, 300, 120) < SetupFacts.DropDownHeight(15));
        // and it opens toward that side (review of the fix: WPF opened it down past a short pane whatever the cap)
        Assert.False(SetupFacts.DropDownIn(15, 900, 100).Up);           // every line fits below
        Assert.False(SetupFacts.DropDownIn(15, 300, 120).Up);           // more room below
        Assert.False(SetupFacts.DropDownIn(3, 200, 400).Up);            // a short list fits below: down, though above is larger
        Assert.Equal(398, SetupFacts.DropDownRows(15));                 // one row height for both the fit and the cap
        Assert.Equal(Math.Max(280, SetupFacts.DropDownRows(15)), SetupFacts.DropDownHeight(15));
        Assert.False(SetupFacts.DropDownIn(15, 500, 900).Up);           // 15 lines (398 px) fit in 492 below
        Assert.Equal((292.0, true), SetupFacts.DropDownIn(15, 60, 300)); // little below, more above: up, held to above
        Assert.Contains("popup.Placement = up ? C.Primitives.PlacementMode.Top : C.Primitives.PlacementMode.Bottom;", menu, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fold_acts_only_on_its_own_event_never_one_passed_up_from_a_fold_inside_it()
    {
        // GOD-49: Expanded and Collapsed bubble; every Setup fold's handler goes through OwnFold, which checks the source
        var controls = Src("SetupControls.cs");
        Assert.Contains("if (ReferenceEquals(e.OriginalSource, fold))\n                act();", controls, StringComparison.Ordinal);
        foreach (var file in new[] { "SetupControls.cs", "MoreFactsStep.cs", "ProjectStep.cs", "RoomsStep.cs", "CodeBooksStep.cs", "SetupView.cs" })
        {
            var code = Src(file);
            Assert.DoesNotContain(".Expanded += (", code, StringComparison.Ordinal);
            Assert.DoesNotContain(".Collapsed += (", code, StringComparison.Ordinal);
        }
        var more = Src("MoreFactsStep.cs");
        Assert.Contains("fold.Collapsed += SetupControls.OwnFold(fold, () =>\n        {\n            if (_filtering)", more, StringComparison.Ordinal);
    }
}
