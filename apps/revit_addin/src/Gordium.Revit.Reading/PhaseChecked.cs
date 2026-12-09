namespace Gordium.Revit.Reading;

/// <summary>
/// The phase Gordium checks: the proposed building, as a permit set shows it (docs/revit/revit_reading_design.md,
/// section 1). Revit keeps one model through every phase: an element is built in one phase (<c>CreatedPhaseId</c>) and
/// may be demolished in a later one (<c>DemolishedPhaseId</c>), so the building in any phase is everything built by
/// then and not yet demolished. A Room is different: it belongs to one phase alone (<c>ROOM_PHASE</c>), and an
/// architect places the proposed rooms in the phase the proposed plans show (Revit's template calls it "New
/// Construction").
/// <list type="bullet">
/// <item><b>The last phase anything is built or demolished in</b> (<see cref="Decide"/>'s <c>lastBuilt</c>): the
/// building finished. A phase after it builds and demolishes nothing (a template's "Project Completion" left empty: the
/// live eval's Auburn model, 2026-12-08), so the building in it is that same building, element for element.</item>
/// <item><b>Of that phase and the empty ones after it, the last that holds a Room on the plan</b>: the same building, so
/// its rooms are the proposed rooms. With none there, that phase (no Room is read, and the rooms in earlier phases are
/// named: InteriorReader.RoomsInOtherPhases).</item>
/// <item>A Room of an earlier phase is the space as it was, never the proposed one: its use may have changed (a change of
/// occupancy, the work Auburn's permit set shows), so it is never read in the proposed phase. Where its space still
/// stands with no Room of the phase checked, that is an enclosed area with no Room, a space whose use isn't known (every
/// rule about it needs review).</item>
/// <item>Never the phase of the view open: the same model gives the same answer whatever view is open (principle 3).</item>
/// <item>Where Revit couldn't tell which phases are built in (<c>lastBuilt</c> not read), the last phase, as before.</item>
/// </list>
/// Nothing is built or demolished after the phase checked, so an element demolished in any of the document's phases is
/// gone by it and none is built after it (SiteReader.InDesignChecked's rule stays exact).
/// </summary>
public static class PhaseChecked
{
    /// <summary>The phase checked, by id, and why in words; null for a model with no phases.</summary>
    /// <param name="phases">The document's phases in order, first to last (<c>Document.Phases</c>), by id.</param>
    /// <param name="names">Their names (<c>Phase.Name</c>), in the same order; a phase without one is said by its id.</param>
    /// <param name="built">Whether Revit told which phases are built in: false, and the last phase is checked.</param>
    /// <param name="lastBuilt">The last phase any model element is built or demolished in (a Room aside, and a view's own
    /// element), by id; null with <paramref name="built"/> when none is (a model with nothing in it).</param>
    /// <param name="roomPhases">The phase of each Room on the plan in the design checked (a placed Room of the main model
    /// or of an option checked; not one kept only in a schedule), by id, one per Room or once per phase.</param>
    public static (string? Id, string? Why) Decide(IReadOnlyList<string> phases, IReadOnlyList<string> names, bool built,
                                                   string? lastBuilt, IEnumerable<string?> roomPhases)
    {
        ArgumentNullException.ThrowIfNull(phases);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(roomPhases);
        if (phases.Count == 0)
            return (null, null);
        string Name(int i) => i < names.Count && !string.IsNullOrWhiteSpace(names[i]) ? names[i] : phases[i];
        var last = phases.Count - 1;
        if (!built || lastBuilt is not null && !phases.Contains(lastBuilt))
            return (phases[last], "the last phase");
        var c = lastBuilt is null ? 0 : IndexOf(phases, lastBuilt);
        var withRooms = roomPhases.OfType<string>().Select(p => IndexOf(phases, p)).Where(i => i >= c).ToList();
        var r = withRooms.Count > 0 ? withRooms.Max() : c;
        if (r == last)
            return (phases[last], "the last phase");
        if (lastBuilt is null)
            return (phases[r], r == c ? "nothing is built or demolished in any phase: the first phase"
                                      : "the last phase with Rooms: nothing is built or demolished in any phase");
        var after = string.Join(", ", Enumerable.Range(c + 1, last - c).Select(i => $"\"{Name(i)}\""));
        return (phases[r], r == c
            ? $"the last phase anything is built or demolished in: nothing is in {after}"
            : $"the last phase with Rooms: nothing is built or demolished after \"{Name(c)}\"");
    }

    private static int IndexOf(IReadOnlyList<string> phases, string id)
    {
        for (var i = 0; i < phases.Count; i++)
            if (string.Equals(phases[i], id, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>The model's phase checked, by id: the Revit layer's (<see cref="RevitModel.PhaseChecked"/>) where it
    /// is one of the document's phases, else the last phase (a model read before the rule, or a made record); null for a
    /// model with no phases.</summary>
    public static string? Of(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Phases.Count == 0)
            return null;
        return model.PhaseChecked is { } p && model.Phases.Contains(p) ? p : model.Phases[^1];
    }

    /// <summary>The last phase anything is built or demolished in (<see cref="RevitModel.PhaseBuiltLast"/>) where the Revit
    /// layer read it and it is the phase checked or one before it (the phase checked is it, or an empty phase after it
    /// holding the Rooms), else the phase checked (<see cref="Of"/>): the phase the finished ground is built in
    /// (GroundReader.PhasesShow). Null for a model with no phases.</summary>
    public static string? BuiltLastOf(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var at = Of(model);
        return at is not null && model.PhaseBuiltLast is { } b && IndexOf(model.Phases, b) is var i and >= 0
               && i <= IndexOf(model.Phases, at) ? b : at;
    }

    /// <summary>A phase's name (<see cref="RevitModel.PhaseNames"/>), or its id where the names weren't read.</summary>
    public static string NameOf(RevitModel model, string id)
    {
        ArgumentNullException.ThrowIfNull(model);
        var i = IndexOf(model.Phases, id);
        return i >= 0 && i < model.PhaseNames.Count && !string.IsNullOrWhiteSpace(model.PhaseNames[i]) ? model.PhaseNames[i] : id;
    }

    /// <summary>Why the phase checked is the one it is, in words ("the last phase"), from the Revit layer
    /// (<see cref="RevitModel.PhaseCheckedWhy"/>), else "the last phase" where it is the last one; null otherwise.</summary>
    public static string? WhyOf(RevitModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (Of(model) is not { } p)
            return null;
        return model.PhaseChecked == p && model.PhaseCheckedWhy is { } why ? why : p == model.Phases[^1] ? "the last phase" : null;
    }
}
