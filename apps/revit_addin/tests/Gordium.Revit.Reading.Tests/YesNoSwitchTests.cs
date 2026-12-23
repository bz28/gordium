using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The Yes / No switch (GOD-21, Ben approved 2026-12-19): neither side selected until the architect taps one;
/// the selected side tapped again takes their unsaved choice back; never a No the architect didn't give. A wrong default
/// No can turn a fail into a pass, so each test here fails if the switch starts answered, saves an answer not tapped,
/// or shows blank while the model holds an answer.</summary>
public sealed class YesNoSwitchTests
{
    private static RevitModel Model(Dictionary<Guid, MarkValue>? project = null) =>
        new() { Document = "x.rvt", Marked = [], ProjectMarks = TestPlaces.Placed(project), ProjectAddress = TestPlaces.IthacaAddress };

    private static SetupField Field(RevitModel model, MarkDefinition mark, SetupDraft? draft = null) =>
        SetupScreen.Build(model, [], null, draft).Fields.Single(f => f.Mark == mark);

    [Fact]
    public void A_fresh_switch_is_unanswered_and_saves_nothing()
    {
        var model = Model();
        var draft = new SetupDraft();
        var f = Field(model, Marks.CornerLot, draft);
        Assert.Equal(FieldKind.YesNo, f.Kind);
        Assert.Null(f.Current);
        // neither side selected
        Assert.Null(YesNoAnswer.Selected(draft.Chosen(f.Mark), f.Current));
        Assert.Equal(YesNoAnswer.NotAnswered, YesNoAnswer.Words(draft.Chosen(f.Mark), f.Current, v => v));
        // nothing written for it: a Save of the untouched form writes no Yes / No at all
        var screen = SetupScreen.Build(model, [], null, draft);
        var (writes, _) = draft.Writes(screen.Fields);
        Assert.DoesNotContain(writes, w => screen.Fields.Any(x => x.Mark == w.Mark && x.Kind == FieldKind.YesNo));
        Assert.Equal(0, draft.Count);
    }

    [Fact]
    public void Every_yes_no_fact_on_a_blank_model_starts_unanswered()
    {
        // no Yes / No field defaults to a side: each blank mark shows blank (the switch draws neither side selected)
        var fields = SetupScreen.Build(Model(), [], null, new SetupDraft()).Fields.Where(f => f.Kind == FieldKind.YesNo).ToList();
        Assert.NotEmpty(fields);
        Assert.All(fields, f =>
        {
            Assert.Null(f.Current);
            Assert.Null(f.CurrentChoice);                                // nothing the switch could start from
            // what the switch would show for a field nobody touched: what the field holds (as SetupControls.Segmented
            // passes it), so nothing; the drawn switch itself is checked on screen by render 03m
            Assert.Null(YesNoAnswer.Selected(new SetupDraft().Chosen(f.Mark), f.CurrentChoice?.Value ?? f.Current));
            // and every side of it is one click from answered: none is already the selected one
            Assert.All(SetupSteps.Choices(f), c => Assert.Equal(YesNoTap.Choose, YesNoAnswer.Tap(null, f.CurrentChoice?.Value ?? f.Current, c.Value)));
        });
    }

    [Fact]
    public void A_tap_chooses_and_the_same_side_again_clears_it_back_to_unanswered()
    {
        var model = Model();
        var draft = new SetupDraft();
        var f = Field(model, Marks.CornerLot, draft);
        Assert.Equal(YesNoTap.Choose, YesNoAnswer.Tap(draft.Chosen(f.Mark), f.Current, "No"));
        draft.Choose(f.Mark, "No");
        Assert.Equal("No", YesNoAnswer.Selected(draft.Chosen(f.Mark), f.Current));
        // the other side: chosen instead
        Assert.Equal(YesNoTap.Choose, YesNoAnswer.Tap(draft.Chosen(f.Mark), f.Current, "Yes"));
        // the selected side again: taken back, unanswered, and nothing to write
        Assert.Equal(YesNoTap.Forget, YesNoAnswer.Tap(draft.Chosen(f.Mark), f.Current, "No"));
        draft.Forget(f.Mark);
        Assert.Null(YesNoAnswer.Selected(draft.Chosen(f.Mark), f.Current));
        var (writes, _) = draft.Writes(SetupScreen.Build(model, [], null, draft).Fields);
        Assert.DoesNotContain(writes, w => w.Mark == Marks.CornerLot);
    }

    [Fact]
    public void A_saved_answer_is_never_shown_blank()
    {
        // the model holds No (saved before): shown selected; tapping it again keeps it (Revit's writer can't empty a
        // saved Yes / No), never a blank switch over a No the check would still read
        var model = Model(new() { [Marks.CornerLot.Guid] = new(true, 0) });
        var draft = new SetupDraft();
        var f = Field(model, Marks.CornerLot, draft);
        Assert.Equal("No", f.Current);
        Assert.Equal("No", YesNoAnswer.Selected(null, f.Current));
        Assert.Equal(YesNoTap.Keep, YesNoAnswer.Tap(null, f.Current, "No"));
        Assert.StartsWith("Saved as No", YesNoAnswer.Words(null, f.Current, v => v), StringComparison.Ordinal);
        // changed to Yes, then Yes tapped again: back to the saved No (said so), never blank
        Assert.Equal(YesNoTap.Choose, YesNoAnswer.Tap(null, f.Current, "Yes"));
        draft.Choose(f.Mark, "Yes");
        Assert.Contains("keep No", YesNoAnswer.Words("Yes", f.Current, v => v), StringComparison.Ordinal);
        Assert.Equal(YesNoTap.Forget, YesNoAnswer.Tap("Yes", f.Current, "Yes"));
        draft.Forget(f.Mark);
        Assert.Equal("No", YesNoAnswer.Selected(draft.Chosen(f.Mark), f.Current));
    }

    [Fact]
    public void A_has_none_line_says_its_own_sides()
    {
        // a "has none" line's sides are worded the other way (its "No" side is the value "Yes": No basements = Yes); the
        // words follow the side's label, never the stored value
        string Label(string v) => v == "Yes" ? "No" : "Yes";
        Assert.StartsWith("No, saved when you click Save", YesNoAnswer.Words("Yes", null, Label), StringComparison.Ordinal);
        Assert.Equal(YesNoTap.Forget, YesNoAnswer.Tap("Yes", null, "Yes"));
    }

    /// <summary>The switch on screen draws exactly this: its sides start from <see cref="YesNoAnswer.Selected"/> (no side
    /// set any other way), a tap goes through <see cref="YesNoAnswer.Tap"/>, and every yes/no fact in Setup is drawn by it
    /// with the draft's choice and the model's value kept apart (a "shown" value would hide which one a tap clears).</summary>
    [Fact]
    public void Every_yes_no_in_setup_is_the_switch_and_starts_from_what_is_held()
    {
        var ui = Env.SetupUi;
        Assert.Contains("YesNoSwitch.Make(name ?? SetupSteps.Title(f.Mark, f.Label), choices, _draft.Chosen(f.Mark), f.CurrentChoice?.Value ?? f.Current,", ui, StringComparison.Ordinal);
        Assert.Contains("var selected = YesNoAnswer.Selected(chosen, held);", ui, StringComparison.Ordinal);
        Assert.Contains("IsChecked = selected == c.Value", ui, StringComparison.Ordinal);
        Assert.Contains("switch (YesNoAnswer.Tap(chosen, held, value))", ui, StringComparison.Ordinal);
        // no side checked by hand anywhere in the switch: only from what the draft or the model holds
        var at = ui.IndexOf("internal static class YesNoSwitch", StringComparison.Ordinal);
        Assert.True(at >= 0, "the switch is among Setup's files (Env.SetupUiFiles)");
        Assert.DoesNotMatch(@"IsChecked\s*=\s*(true|false)\b", ui[at..]);
        // every Yes / No control in Setup goes through it (no ToggleButton row of its own)
        Assert.DoesNotContain("t.Click += (_, _) => ChooseFrom(t, f.Mark, c.Value);", ui, StringComparison.Ordinal);
        Assert.Contains("case FieldKind.YesNo:\n                return Segmented(f, SetupSteps.Choices(f), stretch: f.Required);", ui, StringComparison.Ordinal);
    }

    /// <summary>Review of GOD-54: the selected side's hover says the switch's own words, for every (chosen, held) pair
    /// and either side's labels (a "has none" line's Yes side writes No), never a second copy of them that can drift.</summary>
    [Fact]
    public void The_selected_side_says_the_switch_s_own_words_for_every_pair()
    {
        string?[] values = [null, "Yes", "No"];
        Func<string, string>[] labels = [v => v, v => v == "Yes" ? "No" : "Yes"];
        var selected = 0;
        foreach (var labelOf in labels)
            foreach (var chosen in values)
                foreach (var held in values)
                    foreach (var side in new[] { "Yes", "No" })
                    {
                        var words = YesNoSwitchState.SideWords(chosen, held, side, labelOf);
                        if (YesNoSwitchState.IsSelected(chosen, held, side))
                        {
                            selected++;
                            Assert.Equal(YesNoAnswer.Words(chosen, held, labelOf), words);
                        }
                        else
                            Assert.NotEqual(YesNoAnswer.Words(chosen, held, labelOf), words);
                    }
        Assert.Equal(16, selected);                                  // 8 answered pairs, 2 label sets: each one selected side
        Assert.Contains("Clicking Yes again changes nothing: click the other side", YesNoAnswer.Words(null, "Yes", v => v), StringComparison.Ordinal);
    }

    /// <summary>Review round 1: the hover words say "click" as the rest of the pane does (Revit is used with a mouse).</summary>
    [Fact]
    public void The_switch_words_say_click()
    {
        string Same(string v) => v;
        var said = new[]
        {
            YesNoAnswer.Words(null, null, Same), YesNoAnswer.Words("Yes", null, Same), YesNoAnswer.Words(null, "No", Same),
            YesNoAnswer.Words("Yes", "No", Same), YesNoAnswer.Words("No", "No", Same),
            // GOD-54: each side's own hover, and the undo arrow's
            YesNoSwitchState.SideWords(null, null, "Yes", Same), YesNoSwitchState.SideWords("Yes", null, "Yes", Same),
            YesNoSwitchState.SideWords("Yes", null, "No", Same), YesNoSwitchState.SideWords(null, "No", "No", Same),
            YesNoSwitchState.SideWords("Yes", "No", "Yes", Same), YesNoSwitchState.SideWords("No", "No", "No", Same),
            YesNoSwitchState.UndoWords(null, Same), YesNoSwitchState.UndoWords("No", Same),
        };
        Assert.All(said, w => Assert.DoesNotContain("Tap", w, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(said, w => w.Contains("Click", StringComparison.Ordinal));
    }

    /// <summary>Round 4: a side with the keyboard (one just clicked to take its answer back keeps it) shows a dashed ring
    /// in the muted ink, never the accent outline the selected side wears; the accent is the selected side's alone.</summary>
    [Fact]
    public void A_focused_side_never_looks_selected()
    {
        var ui = Env.SetupUi;
        Assert.Contains("Template = SideTemplate.Value,", ui, StringComparison.Ordinal);
        Assert.Contains("template.Triggers.Add(On(W.UIElement.IsKeyboardFocusedProperty, true, new W.Setter(W.UIElement.VisibilityProperty, W.Visibility.Visible, FocusRing)));", ui, StringComparison.Ordinal);
        Assert.Contains("focus.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, PanelTokens.TextMuted);", ui, StringComparison.Ordinal);
        Assert.Contains("focus.SetValue(System.Windows.Shapes.Shape.StrokeDashArrayProperty", ui, StringComparison.Ordinal);
        var template = ui[ui.IndexOf("SideTemplate = new(", StringComparison.Ordinal)..ui.IndexOf("template.Seal();", StringComparison.Ordinal)];
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(template, @"PanelTokens\.Accent"));   // only IsChecked's
    }
}
