using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>Which of Gordium's two spot-grade marker sets (docs/revit/revit_reading_design.md section 5): the ground as it
/// is (<c>grade_from: spot</c>) or the finished ground the architect will grade to (<c>finished_spots</c>). The two are
/// never mixed: the check reads only the set <c>Gordium: Ground from</c> names (SiteReader.Grade).</summary>
public enum SpotKind
{
    /// <summary>A spot grade of the ground as it is (Ground from: Spot grades).</summary>
    Plain,

    /// <summary>A finished spot grade: the finished ground, as it will be when the work is done (Ground from: Finished spot grades).</summary>
    Finished,
}

/// <summary>How many of each marker the project holds (its own elements, any phase or option: Gordium's DirectShapes
/// whose ApplicationDataId is a spot or a finished grade).</summary>
public sealed record SpotCounts(int Plain, int Finished)
{
    public static readonly SpotCounts None = new(0, 0);

    public int Of(SpotKind kind) => kind == SpotKind.Plain ? Plain : Finished;
}

/// <summary>
/// Placing Gordium's spot-grade markers from the Setup form's Ground row (GOD-218): which set the button places, its
/// words, what the row says of the markers placed, the picking card's words, and the shape each marker is drawn with.
/// Every decision here, tested without Revit; the Revit layer (Addin GradeMarkers, SetupRun.PlaceSpots) only picks,
/// draws and counts. Each click lands on the ground (a Toposolid or an older topography surface, never a floor): Revit gives the point
/// with its elevation, so nothing is typed (a typed elevation is easily given against the wrong base point; Ben's call,
/// default chosen: none in v1).
/// </summary>
public static class SpotGrades
{
    /// <summary>The set the Ground row's button places: the one <paramref name="groundWord"/> (the architect's choice
    /// not saved yet, else the mark's) names, in any case as ProjectFacts.Read reads it; null when it names none (blank,
    /// or a word Gordium doesn't read): the row then asks for the choice first, never placing a set nothing reads.</summary>
    public static SpotKind? KindFor(string? groundWord)
    {
        var from = Marks.GroundWords.FirstOrDefault(w => string.Equals(w.Word, groundWord?.Trim(), StringComparison.OrdinalIgnoreCase)).GradeFrom;
        return from switch
        {
            "spot" => SpotKind.Plain,
            "finished_spots" => SpotKind.Finished,
            _ => null,
        };
    }

    /// <summary>The marker's name in Revit (Properties, a tooltip, a schedule): which set it is, said where Revit shows it.</summary>
    public static string MarkerName(SpotKind kind) => kind == SpotKind.Plain ? "Gordium spot grade" : "Gordium finished spot grade";

    /// <summary>What the set is called in a sentence.</summary>
    public static string Noun(SpotKind kind, int count) =>
        (kind == SpotKind.Plain ? "spot grade" : "finished spot grade") + (count == 1 ? "" : "s");

    /// <summary>The Ground row's button: "Place spot grades", "Place finished spot grades", or "Place more" once the
    /// set has markers.</summary>
    public static string Button(SpotKind kind, SpotCounts counts) =>
        counts.Of(kind) > 0 ? "Place more" : kind == SpotKind.Plain ? "Place spot grades" : "Place finished spot grades";

    /// <summary>The button's hover.</summary>
    public static string ButtonTip(SpotKind kind) =>
        kind == SpotKind.Plain
            ? "Click the ground as it is, at each wall of the building: each click places a Gordium spot grade there, at the ground's elevation"
            : "Click the finished ground you'll grade to, at each wall of the building: each click places a Gordium finished spot grade there, at the ground's elevation";

    /// <summary>The Lot and site question whether the plain spot grades are the finished ground (Marks.SpotGradesFinished;
    /// Ben's call, default chosen: GOD-218 PR 2).</summary>
    public const string FinishedQuestion = "Spot grades are the finished ground (no regrading near the house)";

    /// <summary>Said on that question while Ground from says Finished spot grades: its answer isn't read.</summary>
    public const string FinishedNotRead = "Not read: Ground from says Finished spot grades, which are the finished ground already.";

    /// <summary>Whether the finished question isn't read now: Ground from (the choice not saved yet, else the one saved)
    /// says Finished spot grades.</summary>
    public static bool FinishedNotReadNow(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var held = screen.Fields.FirstOrDefault(f => f.Mark == Marks.GroundFrom);
        var word = draft.Chosen(Marks.GroundFrom) ?? held?.CurrentChoice?.Value ?? held?.Current;
        return KindFor(word) == SpotKind.Finished;
    }

    /// <summary>Asked where Ground from names no set: the choice comes first.</summary>
    public const string ChooseFirst = "Choose Spot grades or Finished spot grades to place them.";

    /// <summary>What the Ground row says of the markers placed: the set Ground from names ("4 placed", "None placed
    /// yet: height and stories need review until there is one at each wall"), and the other set's markers where there
    /// are any, which the check doesn't read (never mixed: an architect who placed the wrong set sees it).</summary>
    public static string State(SpotKind kind, SpotCounts counts, bool? plainFinished = null, bool? toposolidFinished = null)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var n = counts.Of(kind);
        var other = kind == SpotKind.Plain ? SpotKind.Finished : SpotKind.Plain;
        // plain spot grades are the ground as it is: height and stories need review however many are placed (GOD-206,
        // measure.ground_not_finished), so their row never says a count settles it (review round 1)
        // PR 2: the plain set stated finished (Spot grades are the finished ground: Yes) is read as the finished set;
        // stated No, it is the existing ground; not stated, the ground as it is
        var finished = kind == SpotKind.Finished || plainFinished == true;
        var said = finished
            ? n == 0 ? "None placed yet: " + Waits + " until they surround the building" : $"{N(n)} placed"
            : (n == 0 ? "None placed yet" : $"{N(n)} placed") + (plainFinished == false ? ExistingNote : PlainNote);
        // round 6: the plain set stated finished is read only where the Toposolid under it is read as finished
        // (SiteReader.MarkerHeights, GroundReader.FinishedAt), which the form can say only of the mark, not the phases
        if (kind == SpotKind.Plain && plainFinished == true && toposolidFinished != true)
            said += toposolidFinished == false ? ToposolidNoNote : ToposolidNote;
        // the State's count after everything said of the ground, never before the Toposolid's note (round 2: it would
        // read as if the State's count waited on the Toposolid)
        if (finished && n == 0)
            said += Stands;
        var m = counts.Of(other);
        return m == 0 ? said : $"{said}. {N(m)} {Noun(other, m)} also placed, not read with {GroundWord(kind)}";
    }

    /// <summary>The markers of each set the check reads, of those given (each its set, the phase it is demolished in, its
    /// design option): the reader's own rule (SiteReader.InDesignChecked), so the row never counts a marker the check
    /// leaves out (review round 1: one placed while editing a secondary option).</summary>
    public static SpotCounts Count(RevitModel model, IEnumerable<(SpotKind Kind, string? PhaseDemolished, string? DesignOption)> markers)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(markers);
        int plain = 0, finished = 0;
        foreach (var (kind, gone, option) in markers)
            if (SiteReader.InDesignChecked(model, gone, option))
            {
                if (kind == SpotKind.Plain)
                    plain++;
                else
                    finished++;
            }
        return new SpotCounts(plain, finished);
    }

    /// <summary>What the plain set's row adds: what spot grades are, that height and stories stay to review, and the way
    /// on for every lot: the answer Yes, or finished spot grades on the finished ground, the regraded ground or, where
    /// nothing changes it, the ground as it is (§325-3B "GRADE, FINISHED": "the natural surface of the ground or the
    /// surface of the ground after completion of any change in contour"; GOD-241's skeptic: "where the ground will be
    /// graded" left a lot not being regraded no way on). GOD-260: the checker's own words (check.py, stops.py: choose
    /// "Finished spot grades" and place them, "Place finished spot grades"), each control named whole in quotes,
    /// "regrading" said only inside the question's own name (test_building_words).</summary>
    public const string PlainNote = ": the ground as it is, so " + Waits + " until you answer \"" +
                                    FinishedQuestion + "\" Yes, or choose \"Finished spot grades\" for \"Ground from\" " +
                                    "and place them (\"Place finished spot grades\") on the finished ground near the " +
                                    "building, as it will be when the work is done, or as it is where nothing changes" + Stands;

    /// <summary>What the plain set's row adds where they are stated not finished (No): the existing ground.</summary>
    public const string ExistingNote = ": the existing ground (\"" + FinishedQuestion + "\" is No), so " + Waits +
                                       " until the finished ground is given (\"Finished spot grades\")" + Stands;

    /// <summary>What waits on the finished ground (GOD-260, verified in the code): building height, and the zoning
    /// story count "Gordium: Stories" (the form's "Stories"), typed or not (places/ithaca_city/measure.py: _stories_whole returns missing on
    /// no grade before it reads a typed count; ground_not_finished replaces a typed value). Never the State's count:
    /// "Gordium: Stories above grade plane" is taken as stated (code_scope.stories_bound) for which code governs and
    /// its story limits, so <see cref="Stands"/> says so.</summary>
    public const string Waits = "building height and the zoning story count (\"Stories\", typed or not) need review";

    /// <summary>What still stands without the finished ground (<see cref="Waits"/>).</summary>
    public const string Stands = ". A count typed in \"Stories above grade plane\" still stands for the State's codes";

    /// <summary>The Toposolid mark's question as the form shows it (its field's label).</summary>
    public const string ToposolidQuestion = "Toposolid is finished ground";

    /// <summary>What the plain set's row adds, stated finished, where the Toposolid isn't stated finished: read only where
    /// the phases show it (round 6: the row said "4 placed" and the check then refused).</summary>
    public const string ToposolidNote = ", read only where \"" + ToposolidQuestion + "\" is Yes or the phases show the finished ground";

    /// <summary>The same where the Toposolid is stated not the finished ground: never read.</summary>
    public const string ToposolidNoNote = ", not read while \"" + ToposolidQuestion + "\" is No";

    /// <summary>What the project says of the Toposolid (the answer not saved yet, else the one saved): Yes, No, or null.</summary>
    public static bool? ToposolidStated(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var field = screen.Fields.FirstOrDefault(f => f.Mark == Marks.ToposolidFinished);
        var word = draft.Chosen(Marks.ToposolidFinished) ?? field?.CurrentChoice?.Value ?? field?.Current;
        return word == "Yes" ? true : word == "No" ? false : null;
    }

    /// <summary>What the project says of the plain spot grades (the answer not saved yet, else the one saved): Yes, No,
    /// or null (not stated).</summary>
    public static bool? PlainStated(SetupScreen screen, SetupDraft draft)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(draft);
        var field = screen.Fields.FirstOrDefault(f => f.Mark == Marks.SpotGradesFinished);
        var word = draft.Chosen(Marks.SpotGradesFinished) ?? field?.CurrentChoice?.Value ?? field?.Current;
        return word == "Yes" ? true : word == "No" ? false : null;     // a Yes/No field's own words (SetupScreen.Build)
    }

    private static string GroundWord(SpotKind kind) => kind == SpotKind.Plain ? "Spot grades" : "Finished spot grades";

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    // ---- placing (Revit's pick, on its thread) ----------------------------------------------------------------------

    /// <summary>The status bar's words while Revit waits for a click.</summary>
    public static string Prompt(SpotKind kind) =>
        kind == SpotKind.Plain
            ? "Click the Toposolid around the building to place a spot grade (the card says where). Esc when done."
            : "Click the finished Toposolid around the building to place a finished spot grade (the card says where). Esc when done.";

    /// <summary>The picking card's title.</summary>
    public static string PickTitle(SpotKind kind) =>
        kind == SpotKind.Plain ? "Click the ground around the building" : "Click the finished ground around the building";

    /// <summary>The picking card's words under its title.</summary>
    public const string PickWords = "On the top of a Toposolid, in a plan or 3D view: each click places a marker at the ground's " +
                                    "elevation. Place them around the building: one beyond each corner, at least 6 ft out both ways from the " +
                                    "building's outermost edge, roof overhangs and balconies included; and one just outside every corner of the " +
                                    "outside walls, within 2 ft of it in plan, and one 1 ft outside the middle of every wall. Along a curved " +
                                    "wall, one every 3 ft, starting at each end, 1 ft out; along a long wall, more where the ground slopes. An " +
                                    "upper story's corners " +
                                    "and walls need their own only where it reaches past the story below, over the ground or on it (outside " +
                                    "them, and under an overhang beside the walls below too). Floors, decks and patios aren't the ground; click the ground outside the walls. " +
                                    MarkerHeight;

    /// <summary>What a marker's own height counts for: nothing. Each check re-takes it from the ground under the
    /// marker (SiteReader.MarkerHeights), so a marker copied, moved or dragged up keeps no height of its own
    /// (live, 2026-12-25).</summary>
    public const string MarkerHeight = "A marker's own height is never used: each check takes the ground's height under it, " +
                                       "so a marker copied or moved is read at the ground where it now stands.";

    /// <summary>The picking card's last line.</summary>
    public const string PickEsc = "Esc or Done ends placing. The spot grades placed stay: one Undo in Revit removes them.";

    /// <summary>The picking card's link: it ends placing and keeps the markers placed, so never "Cancel".</summary>
    public const string PickStop = "Done";

    /// <summary>The picking card while spot grades are placed.</summary>
    public static PickCardWords PickCard(SpotKind kind) =>
        new(PickTitle(kind), kind == SpotKind.Finished ? Declares + " " + PickWords : PickWords, PickEsc, PickStop);

    /// <summary>What placing finished spot grades says, on the card before any click (Ben's call, default chosen,
    /// GOD-218): the architect's statement, as "No regrading near the house" is; Gordium takes the clicked ground's
    /// height there, never checks that it is the finished ground (docs/decisions/2026-12-25_placing_spot_grades.md).</summary>
    public const string Declares = "Placing finished spot grades declares that the ground you click is the finished ground: Gordium measures height and stories from it and doesn't check it further.";

    /// <summary>The undo step one placing session makes (Ben's call, default chosen: placed at once, each session one undo
    /// step, a proposed exception to the Setup flow's decision 2, docs/decisions/2026-12-25_placing_spot_grades.md).</summary>
    public static string UndoName(SpotKind kind, int count) => $"Gordium: place {N(count)} {Noun(kind, count)}";

    /// <summary>What the pane says once placing ends.</summary>
    public static string Done(SpotKind kind, int count) =>
        count == 0 ? "No spot grade placed."
                   : $"Placed {N(count)} {Noun(kind, count)}. One Undo in Revit removes them.";

    /// <summary>A click on something that isn't ground (the pick's filter lets only these through, so this is said only
    /// where Revit gave no point).</summary>
    public const string NoPoint = "Revit gave no point or surface there: click the top of a Toposolid, in a plan or 3D view.";

    /// <summary>A click on ground demolished in a phase, or in a design option the check doesn't read: the existing
    /// ground a regrading replaced, never the finished ground (review round 4).</summary>
    public const string NotChecked = "That ground is demolished in a phase, or in a design option the check doesn't read: click the finished ground, in a view of the phase checked that shows the option checked.";

    /// <summary>Placing refused while a design option is being edited: Revit puts what is drawn then into that option,
    /// which the check reads only while it is the option checked, so the row's count could disagree once editing ends (review round
    /// 5). Markers belong to the main model.</summary>
    public const string InOption = "Leave design option editing first (Manage, Design Options): spot grades placed now would go into that option, and be read only while it is the option checked.";

    /// <summary>Whether ground demolished in <paramref name="phaseDemolished"/> and in <paramref name="designOption"/> may
    /// be clicked: only what the check reads (SiteReader.InDesignChecked, as <see cref="Count"/>).</summary>
    public static bool Clickable(RevitModel model, string? phaseDemolished, string? designOption)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SiteReader.InDesignChecked(model, phaseDemolished, designOption);
    }

    /// <summary>The elevation a spot grade clicked at (<paramref name="x"/>, <paramref name="y"/>) (internal coordinates)
    /// is placed at: the ground there as the reader reads it (GroundReader.SpotAt: the highest ground of the design
    /// checked, a subdivision's top over its host), read from the grounds' own triangles; never the click's own Z, which
    /// in a plan view may be the view's cut height, and on a side or underside lies below the top (live check
    /// 2026-12-25; review round 1). Null with the words why where it isn't placed, as where a linked model (or a
    /// coordination model) may hold the ground there.</summary>
    public static double? GroundAt(RevitModel model, IReadOnlyList<GroundRecord>? grounds, double x, double y, out string? refused,
                                   IReadOnlyList<InteriorLink>? links = null, int coordination = 0)
    {
        var z = GroundReader.SpotAt(model, grounds, new P2(x, y), out var why, out var two, links, coordination);
        refused = z is not null ? null
            : two
                ? $"Not placed: {why}. Demolish the ground that isn't finished, or make a pad on the terrain a subdivision of it (Toposolid, Subdivide), then click again."
                : $"Not placed: {why ?? "the ground there isn't known"}.";
        return z;
    }

    /// <summary>Nothing to click: a project with no Toposolid or topography surface.</summary>
    public const string NoSurface = "Draw the ground first (a Toposolid), then place the spot grades on it: Gordium reads each one's elevation from what you click.";

    /// <summary>The project isn't the active one.</summary>
    public const string SwitchToIt = "This project isn't the active one: switch to it in Revit, then press Place again.";

    /// <summary>The categories a click may land on: the ground only (a Toposolid, an older topography surface), by
    /// Revit's built-in name. Never a floor (review rounds 1 and 2: the Level 1 slab beside a wall, a deck or a stoop
    /// against it, even a patio up to 18 in above grade, would put the ground at the floor's height and measure the
    /// building low), a wall, a roof or a family.</summary>
    public static readonly IReadOnlySet<string> Ground = new HashSet<string>(StringComparer.Ordinal)
    {
        "OST_Toposolid", "OST_Topography",
    };


    // ---- the marker's drawing -------------------------------------------------------------------------------------

    /// <summary>How far each arm of a marker's cross reaches from its point, ft (2 ft across: seen in a site plan at
    /// 1/16" = 1'-0", small beside a house).</summary>
    public const double Arm = 1.0;

    /// <summary>The lines a marker is drawn with, as offsets (ft) from its point, at its elevation: a cross for a spot
    /// grade; a cross in a diamond for a finished one, so the two sets are told apart on the plan. Lines only, never a
    /// solid: nothing a reader of what stands in a room could take for an obstacle. The point itself (one Point, which
    /// the reader reads: RevitRead.MarkerPoint) is drawn with them.</summary>
    public static IReadOnlyList<((double X, double Y) A, (double X, double Y) B)> Shape(SpotKind kind)
    {
        var cross = new List<((double, double), (double, double))> { ((-Arm, 0), (Arm, 0)), ((0, -Arm), (0, Arm)) };
        if (kind == SpotKind.Finished)
            cross.AddRange([((Arm, 0), (0, Arm)), ((0, Arm), (-Arm, 0)), ((-Arm, 0), (0, -Arm)), ((0, -Arm), (Arm, 0))]);
        return cross;
    }
}
