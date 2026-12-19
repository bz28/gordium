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
            Assert.Null(YesNoAnswer.Selected(null, f.CurrentChoice?.Value ?? f.Current));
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
}
