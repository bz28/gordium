namespace Gordium.Revit.Reading;

// Linear GOD-88 ("ask only the remaining questions in other facts"): the "this building has no stairs / doors / guards"
// ticks were asked in step 4's Other facts while the model draws stairs, doors or guards, where only a No could be true.
// A BLANK tick is no question while its kind is drawn, so it isn't asked; a Yes that what is drawn contradicts stays,
// said so ("Yes, but 8 stairs are drawn"), since Gordium doesn't use it (HasNone.Read: a tick drawn against is never
// sent); a saved value is never cleared or hidden. Revit-free: the counts come from what the Revit layer read.

/// <summary>How many of each "has none" list tick's kind the model draws in the design checked (GOD-88).</summary>
public static class NoneTicksDrawn
{
    /// <summary>A stair the Setup read lists (<see cref="RevitModel.StairsAndRailings"/>): any model element in Stairs.</summary>
    public const string Stair = "stair";

    /// <summary>A railing the Setup read lists that is on no stair (a guard, as <see cref="HasNone"/> reads one).</summary>
    public const string Guard = "guard";

    /// <summary>A railing the Setup read lists that is on a stair (hosted by one, or one of a stair's own railings, as
    /// <see cref="StairReader.OnStair"/> reads it: a handrail, or a guard along the stair's open side; GOD-82): listed
    /// beside "These are all the guards and handrails", never counted as a guard on no stair.</summary>
    public const string StairRailing = "stair_railing";

    /// <summary>An element in Railings that isn't a Revit Railing (in-place or a family, GOD-82): the checker's reader
    /// takes it as a stair candidate, never a guard (RevitInterior's StairsOf), so it is listed apart, said not measured,
    /// and never counted as a guard (review round 2 of #659: it was headed as a guard).</summary>
    public const string UnreadRailing = "railing_unread";

    /// <summary>The ticks this applies to: the description's own lists (stairs, doors, guards).</summary>
    public static IReadOnlyList<MarkDefinition> Ticks { get; } = [Marks.NoStairs, Marks.NoDoors, Marks.NoGuards];

    /// <summary>By each tick's mark, how many of its kind the model draws in the design checked; a kind not read is
    /// left out (never read as none drawn: its tick is then asked as before). Doors: the marked doors the Setup reads;
    /// stairs and guards: the inside's read where a check's model holds it, else the Setup's own list.</summary>
    public static IReadOnlyDictionary<Guid, int> Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        bool In(string? demolished, string? option) => SiteReader.InDesignChecked(model, demolished, option);
        var out_ = new Dictionary<Guid, int> { [Marks.NoDoors.Guid] = MarkReading.Doors(model).Count };
        if (model.Interior is { Stairs: { } stairs } inside)
        {
            out_[Marks.NoStairs.Guid] = stairs.Count(s => In(s.PhaseDemolished, s.DesignOption));
            if (inside.Railings is { } railings)
                out_[Marks.NoGuards.Guid] = railings.Count(r => In(r.PhaseDemolished, r.DesignOption) && !stairs.Any(s => StairReader.OnStair(s, r)));
        }
        else if (model.StairsAndRailings is { } drawn)
        {
            out_[Marks.NoStairs.Guid] = drawn.Count(d => d.Kind == Stair && In(d.PhaseDemolished, d.DesignOption));
            out_[Marks.NoGuards.Guid] = drawn.Count(d => d.Kind == Guard && !d.NotRevit && In(d.PhaseDemolished, d.DesignOption));
        }
        return out_;
    }

    /// <summary>Whether <paramref name="field"/> is a blank list tick whose kind the model draws (<paramref name="drawn"/>,
    /// <see cref="Of"/>): no question then, so step 4 doesn't ask it. Blank: nothing chosen in the form, nothing held in
    /// the model (a value held, even one no choice matches, is never hidden).</summary>
    public static bool Moot(SetupField field, IReadOnlyDictionary<Guid, int> drawn, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(drawn);
        return drawn.TryGetValue(field.Mark.Guid, out var n) && n > 0
               && draft?.Chosen(field.Mark) is null && field.Current is null && field.CurrentChoice is null;
    }

    /// <summary>"Yes, but 8 stairs are drawn, so Gordium doesn't use it" while the tick says Yes (chosen, else held) and
    /// its kind is drawn; null otherwise.</summary>
    public static string? ContradictedWords(SetupField field, IReadOnlyDictionary<Guid, int> drawn, SetupDraft? draft)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(drawn);
        if (!drawn.TryGetValue(field.Mark.Guid, out var n) || n <= 0)
            return null;
        var shown = draft?.Chosen(field.Mark) ?? field.CurrentChoice?.Value ?? field.Current;
        if (!string.Equals(shown, "Yes", StringComparison.OrdinalIgnoreCase))
            return null;
        var (one, many) = field.Mark == Marks.NoStairs ? ("stair", "stairs") : field.Mark == Marks.NoDoors ? ("door", "doors") : ("guard", "guards");
        return n == 1 ? $"Yes, but 1 {one} is drawn, so Gordium doesn't use it" : $"Yes, but {n} {many} are drawn, so Gordium doesn't use it";
    }
}
