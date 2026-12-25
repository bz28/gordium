using System.Globalization;
using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>
/// The stairs, section 7 step 4 of docs/revit/revit_interior_reading_design.md: each run of a component stair is a
/// flight of the interior description (<c>stairs</c>), read from what is drawn and checked against what was typed.
/// The rules are the note's sections 2 and 4:
/// <list type="bullet">
/// <item><c>stairs</c> is sent only when the architect has ticked <c>Gordium: These are all the stairs</c> (Yes) and
/// nothing could be a stair the reader doesn't walk (a stair neither made of components nor read as sketched the old way:
/// <see cref="SketchedFlights"/>, a multistory stair, anything in
/// Stairs, Railings or Generic Models that isn't a Stairs or a Railing, a closed workset, an unloaded link, a link
/// holding stairs, a coordination model). Nothing found is never "none": with no stair found the list is left out.</item>
/// <item>A flight found is never dropped: a value that can't be read exactly is left out, with its reason.</item>
/// <item><c>bottom_elevation</c>: the top of the floor or landing in front of the first riser, as drawn (below the
/// first tread), even where it stands off the run's own base. <c>nosings</c>: each tread's front edge from the run's own
/// geometry, then the edge of the floor or landing at the head, as drawn (above the last tread, nothing of the run
/// above it): so a first or last riser taller or shorter than the run's is sent as it is drawn, and the checker
/// measures it. Sent only when the run's own risers (base to top) and treads agree with the stair's typed
/// <c>ActualRiserHeight</c> and <c>ActualTreadDepth</c>, and the counts with the run's own. A run that isn't straight
/// sends neither.</item>
/// <item><c>sides</c>: on each side, the band from the middle of the flight to 6 in past its tread ends, from 1 in
/// under the line of nosings to 80 in over it, searched for anything: the innermost wall faces there in one plane
/// (one wall a story stacked up the stair) running the whole band together are the side line, the walls judged for
/// anything else they carry; nothing at all but this stair's railing read as its handrail there (below) is
/// <c>open</c>; anything else (a column, the stair's own support rising into it, a railing not read as below) leaves
/// <c>sides</c> out. A vertical face is judged exactly up the run (a roof's
/// side rising more slowly than the stair is in the band only where it is).</item>
/// <item><c>handrails</c> (step 5): a railing on this stair, read exactly (flat faces, straight edges), whose part over
/// the flight's plan on one side (to the wall face, or with no wall to the tread ends) lies between there and the
/// flight's middle, none of it more than 38 in over the nosings, is its handrail there, not a side: its handrails (and
/// its top rail where its type is marked <c>Gordium: Top rail is handrail</c> Yes; unset with a top rail: none sent,
/// the side still read) each give their edge nearest the middle, as far as they run over the flight. Sent only on the
/// tick <c>Gordium: These are all the guards and handrails</c> and with both sides read; none found is then an empty
/// list. One on a side with no wall, or reaching beyond the flight's plan (round a landing, up the next flight), is
/// never counted as beside a wall, so the guards stay unread. Any other railing beside the flight (not the stair's;
/// round; higher) leaves <c>sides</c> and <c>handrails</c> out, and the guards with them.</item>
/// <item><c>overhead</c>: the downward flat faces of everything over the flight and over 1011.3's stretch one tread
/// depth past its bottom riser, clipped to that plan (a floor's stairwell opening taken out exactly), each above the
/// line of nosings (past the bottom riser, that line carried down at its first slope, never below the floor);
/// anything there it can't read exactly, this stair's own railing reaching over it higher than 38 in over the
/// nosings, or something crossing the line leaves <c>overhead</c> out. The ground, and a railing Gordium read that
/// isn't this stair's where all of it over the flight is more than 80 in over the line (the next stair's), are read as
/// any solid; any other railing over it refuses.</item>
/// <item>A loaded link reaching the flight's plan leaves its bottom, nosings, sides and overhead out.</item>
/// </list>
/// </summary>
public static class StairReader
{
    private const double Sixteenth = InteriorReader.Sixteenth;
    private const double Inch = 1.0 / 12;

    /// <summary>Whether a point s along a flight is on the step at <paramref name="line"/> (a nosing, or the riser line at
    /// the head) rather than on the one below it: at the line or past it, 1/16 in to spare ahead of it (the reader's
    /// tolerance), but exactly 1/16 in ahead (within a billionth of a foot, so floating-point noise never decides) on the
    /// lower one, which is walked higher over and so never kinder than the model. The one convention for that boundary:
    /// a front read on its line (<see cref="FrontOf"/>'s ends and across), what is walked there (Flight.Walked) and the
    /// steps a face is judged over (Flight.OverWalked) all take it (review round 5).</summary>
    private static bool OnStep(double s, double line) => s >= line - Sixteenth + 1e-9;

    /// <summary>The style of a sketched stair's one run (<see cref="StairRecord.Sketched"/>): the stair element itself,
    /// never a Revit <c>StairsRunStyle</c>.</summary>
    public const string LegacySketch = "LegacySketch";

    /// <summary>The strip in front of the first riser, and past the last, where the floor is looked for (ft).</summary>
    public const double Strip = 1.0 / 12;

    /// <summary>A landing's least depth in front of the first riser (ft): a slab whose top covers it there is the floor
    /// at the foot, the ground under it set aside (R311.7.6: "not less than 36 inches measured in the direction of
    /// travel"; IBC 1011.6 asks no less of a stair 36 in wide).</summary>
    public const double Landing = 3.0;

    /// <summary>How far round a run its surroundings are gathered in plan (ft, the add-in's RevitInterior.RunOf): the
    /// landing's depth in front of its first nosing (where the run's box starts, its first tread's front), and a foot
    /// more; a run turned in plan moves each axis of its box less than that.</summary>
    public const double Around = Landing + 1.0;

    /// <summary>The categories whose top may be the landing's floor in front of a first riser: a floor, a structural
    /// foundation's slab, a roof, a stair's landing, the ground.</summary>
    private static readonly HashSet<string> LandingFloor = new(StringComparer.Ordinal)
    {
        "OST_Floors", "OST_StructuralFoundation", "OST_Roofs", "OST_StairsLandings", "OST_Toposolid", "OST_Topography",
    };

    /// <summary>The deepest a riser board's top may be along the run (ft): 2 in, a fifth of the shallowest tread
    /// the code allows (10 in), and four times Revit's default riser (1/2 in).</summary>
    public const double RiserBoard = 2.0 / 12;

    /// <summary>How far past the tread ends a side is looked for (ft): beyond the 1 1/2 in a stringer may take.</summary>
    public const double SideReach = 0.5;

    /// <summary>How far over the line of nosings a side is looked for: the headroom the code asks (80 in).</summary>
    public const double SideHeight = 80.0 / 12;

    /// <summary>The lowest a handrail may be (34 in): a stair's own support under it can't narrow the width above it.</summary>
    public const double HandrailLow = 34.0 / 12;

    /// <summary>The highest a handrail may be (38 in, R320.2): a railing of the stair's beside the flight wholly at
    /// or under it over the flight is a handrail, inside the width at the handrail, never narrowing the width above it
    /// (step 5).</summary>
    public const double HandrailHigh = 38.0 / 12;

    /// <summary>What the flights made of the railings beside them (step 5): those read as a handrail beside a wall on
    /// every flight they stand by, wholly over the flights' plans, and those refused (on an open side, reaching beyond
    /// a flight's plan, not the stair's, not read exactly). The guards are read only when every railing on a stair is one
    /// of the first (<see cref="GuardReader"/>).</summary>
    public sealed class RailingUse
    {
        public HashSet<string> BesideWall { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Refused { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>A railing and its parts.</summary>
    public static readonly IReadOnlySet<string> Railings = new HashSet<string>(StringComparer.Ordinal)
    {
        "OST_StairsRailing", "OST_RailingTopRail", "OST_RailingHandRail", "OST_RailingSupport", "OST_RailingTermination",
        "OST_StairsRailingBaluster", "OST_StairsRailingRail",
    };

    // ---- what stops the stairs being read -----------------------------------------------------------------------

    /// <summary>Why no stair can be read, the architect's tick first, then each thing that could be a stair the reader
    /// doesn't walk (<see cref="Blockers"/>). Empty when the stairs can be read.</summary>
    public static List<string> NotRead(RevitModel model)
    {
        if (model.Interior is null)
            return ["the model's inside wasn't read"];
        var why = new List<string>();
        if (MarkReading.AllStairs(model) is not true)
            why.Add($"{Marks.AllStairs.Name} is {(MarkReading.AllStairs(model) is false ? "No" : "not set")} on Project " +
                    "Information: until it says Yes, a stair not drawn as one would go unchecked");
        why.AddRange(Blockers(model));
        return why;
    }

    /// <summary>Everything in the model that could be a stair the reader doesn't walk: listed first in the marking
    /// list (design note, section 2).</summary>
    public static List<string> Blockers(RevitModel model)
    {
        if (model.Interior is not { } records)
            return [];
        var why = new List<string>();
        if (records.Stairs is null)
            why.Add("the stairs couldn't be read");
        foreach (var s in records.Stairs ?? [])
        {
            if (!SiteReader.InDesignChecked(model, s.PhaseDemolished, s.DesignOption))
                continue;
            // a stair sketched the old way is read as one (SketchedFlights): a flight it can't read is sent with its
            // fields left out, its rules needing review; one neither made of components nor read as sketched isn't
            if (!s.IsByComponent && !s.Sketched)
                why.Add($"Stair \"{s.Name ?? s.UniqueId}\" isn't made of runs and landings, nor read as a stair sketched the old way: it isn't read");
            // a sketched stair repeated up the building, as a multistory stair's: its copies aren't read (review round 1)
            if (s is { Sketched: true, MultistoryTopLevel: { } upTo })
                why.Add($"Stair \"{s.Name ?? s.UniqueId}\" is sketched the old way and repeated up to {upTo} (its Multistory Top Level), whose copies aren't read yet");
            if (s.MultistoryStairsId is not null)
                why.Add($"Stair \"{s.Name ?? s.UniqueId}\" is one of a multistory stair, whose copies on other levels aren't read yet");
        }
        // one line per category and kind (a real model has hundreds alike: Pacific Continental's 272 grilles), each
        // element still listed by id in the Revit layer's log
        foreach (var g in records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
                                                             && !InsideWindowOrDoor(c) && !ClearedByArchitect(c) && !c.GradeMarker
                                                             && NotAStairByItsFamily(c) is null && Suggested(c) is null)
                     .GroupBy(c => (c.BuiltInCategory, c.Kind)))
        {
            var cat = g.Key.BuiltInCategory.Replace("OST_", "");
            var list = g.ToList();
            if (list.Count == 1)
                why.Add($"{cat} \"{list[0].Name ?? list[0].UniqueId}\" is {list[0].Kind}: {DrawnThisWay}");
            else
            {
                var names = list.GroupBy(c => c.Name ?? "(no name)").OrderByDescending(n => n.Count()).ThenBy(n => n.Key, StringComparer.Ordinal)
                    .Select(n => $"{n.Key} x{n.Count()}").ToList();
                why.Add($"{list.Count} {cat} elements are each {g.Key.Kind} ({names.Count} " + (names.Count == 1 ? "type" : "types") + ": " +
                        string.Join(", ", names) + "; each listed by id in the log): " + DrawnThisWay);
            }
        }
        // what its name (or OmniClass) suggests is no stair: still a blocker (ST-16, Ben 2026-12-17: a name never takes
        // anything out of checking), one line per category, the suggestion said so the pane's confirm can settle it
        foreach (var g in NotAStairSuggestions(model).GroupBy(s => s.Category))
        {
            var list = g.ToList();
            var cat = g.Key.Replace("OST_", "");
            if (list.Count == 1)
                why.Add($"{cat} \"{list[0].Name}\" is {list[0].Says}, so it may be no stair, but a name never clears one: " +
                        $"{SuggestionAsk}");
            else
            {
                var names = list.GroupBy(s => $"{s.Name} ({s.Says})").OrderByDescending(n => n.Count()).ThenBy(n => n.Key, StringComparer.Ordinal)
                    .Select(n => $"{n.Key} x{n.Count()}").ToList();
                why.Add($"{list.Count} {cat} elements are named or classed as something no one walks up ({names.Count} " +
                        (names.Count == 1 ? "type" : "types") + ": " + string.Join(", ", names) + "; each listed by id in the log), " +
                        $"so each may be no stair, but a name never clears one: {SuggestionAskMany}");
            }
        }
        foreach (var w in model.UserWorksets.Where(w => !w.IsOpen))
            why.Add($"Workset \"{w.Name}\" is closed: a stair could be in it (open it)");
        foreach (var link in records.Links)
        {
            if (!link.Loaded)
                why.Add($"Linked model \"{link.Name}\" isn't loaded: a stair could be in it");
            else if (link.HasLinks)
                why.Add($"Linked model \"{link.Name}\" holds links of its own, which aren't read: a stair could be in one");
            else if (link.Stairs > 0)
                why.Add($"Linked model \"{link.Name}\" holds {link.Stairs} stairs, railings or generic models: a linked model's stairs aren't read yet");
        }
        if (records.CoordinationModels > 0)
            why.Add($"{records.CoordinationModels} coordination model(s) linked: what is in one isn't read, and a stair could be in it");
        return why;
    }

    // ---- the architect's "Not a stair" (Ben, 2026-11-20, Q2) ---------------------------------------------------

    /// <summary>The kinds the architect's <c>Gordium: Not a stair</c> can never clear: a stair Revit itself knows as one.</summary>
    private static readonly HashSet<string> StairKinds = new(StringComparer.Ordinal) { "a multistory stair", "a stair not made of components" };

    private static bool MarkedNotAStair(IReadOnlyDictionary<Guid, MarkValue>? marks) =>
        marks is not null && Marks.YesNo(marks.TryGetValue(Marks.NotAStair.Guid, out var v) ? v : null) is true;

    /// <summary>A candidate the architect marked <c>Gordium: Not a stair</c> Yes (unset or No: not stated, so it still
    /// stops the stairs being read): any element in Generic Models, Stairs or Railings that isn't a Revit stair (a
    /// multistory stair, a stair not made of components: a conflict instead, <see cref="NotAStairConflicts"/>).</summary>
    public static bool ClearedByArchitect(StairCandidate c) => MarkedNotAStair(c.InstanceMarks) && !StairKinds.Contains(c.Kind);

    /// <summary>Every element in the design checked cleared by the architect's <c>Gordium: Not a stair</c>, one line
    /// per category and type ("Not a stair (architect): GenericModel "Wall niche" x 7, ids in the log"), listed in the
    /// marking list and the Read inside log so each exemption is traceable. Empty when none is.</summary>
    public static List<string> NotAStairLines(RevitModel model) =>
        model.Interior is not { } records ? []
        : records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption) && ClearedByArchitect(c))
            .GroupBy(c => (Cat: c.BuiltInCategory.Replace("OST_", ""), Name: c.Name ?? "(no name)"))
            .OrderBy(g => g.Key.Cat, StringComparer.Ordinal).ThenBy(g => g.Key.Name, StringComparer.Ordinal)
            .Select(g => $"Not a stair (architect): {g.Key.Cat} \"{g.Key.Name}\" x {g.Count()}, ids in the log").ToList();

    /// <summary>What still stops "no <paramref name="what"/>" being read as none (GOD-231): each element in the design
    /// checked cleared only by the architect's <c>Gordium: Not a stair</c> Yes, one line per category and name. That mark
    /// says the element is not a stair, a stair's part or a guard; it never says it is not a ramp, an alternating tread
    /// device or a ship's ladder (the code defines a ramp and an alternating tread device apart from a stair, BCNYS 202, and
    /// gives ship's ladders their own section, 1011.15), so it clears the stairs alone and
    /// the ramp and ladder ticks stay held back. Clearing those needs a mark or word that says so; none exists yet.
    /// Empty when nothing was cleared so.</summary>
    public static List<string> ClearedAsNoStairOnly(RevitModel model, string what, string whats) =>
        model.Interior is not { } records ? []
        : records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
                                             && !InsideWindowOrDoor(c) && !c.GradeMarker && ClearedByArchitect(c)
                                             && NotAStairByItsFamily(c) is null)    // its geometry clears it for every kind
            .GroupBy(c => (Cat: c.BuiltInCategory.Replace("OST_", ""), Name: c.Name ?? "(no name)"))
            .OrderBy(g => g.Key.Cat, StringComparer.Ordinal).ThenBy(g => g.Key.Name, StringComparer.Ordinal)
            .Select(g => g.Count() == 1
                ? $"{g.Key.Cat} \"{g.Key.Name}\" is marked \"{Marks.NotAStair.Name}\" Yes, which says it isn't a stair, " +
                  $"not that it isn't {Article(what)} {what}, so Gordium can't tell there's no {what}"
                : $"{g.Key.Cat} \"{g.Key.Name}\" x {g.Count()} are marked \"{Marks.NotAStair.Name}\" Yes, which says they " +
                  $"aren't stairs, not that they aren't {whats}, so Gordium can't tell there's no {what}")
            .ToList();

    /// <summary>The stairs' blockers (<see cref="Blockers"/>) as a ramp or ladder tick says them (GOD-231, cold review of
    /// #703): a line whose name suggests no stair asks to confirm it isn't one, which clears the stairs only, so for this
    /// tick it says that instead of sending the architect to a confirm that can't settle it; a generic or in-place
    /// family's line says what it could hide is that kind (round 3: not "every stair").</summary>
    public static List<string> BlockersFor(RevitModel model, string what) =>
        [.. Blockers(model).Select(l => l.EndsWith(SuggestionAsk, StringComparison.Ordinal) ? l[..^SuggestionAsk.Length] + NotForThis(what, false)
            : l.EndsWith(SuggestionAskMany, StringComparison.Ordinal) ? l[..^SuggestionAskMany.Length] + NotForThis(what, true)
            : l.EndsWith(DrawnThisWay, StringComparison.Ordinal) ? l[..^DrawnThisWay.Length] + $"{Article(what)} {what} drawn this way isn't read, so Gordium can't tell there's no {what}"
            : l)];

    /// <summary>How a generic or in-place family's line ends (<see cref="Blockers"/>).</summary>
    private const string DrawnThisWay = "a stair or its railing drawn this way isn't read, so Gordium can't tell every stair is read";

    /// <summary>What a name-suggested line says on a ramp or ladder tick (<see cref="BlockersFor"/>), of one or of several.</summary>
    public static string NotForThis(string what, bool many) => many
        ? $"confirming they aren't stairs (Is this a stair? in the pane, or Gordium: Not a stair Yes) settles the stairs, " +
          $"not this tick: that says they aren't stairs, not that they aren't {what}s, so Gordium can't tell there's no {what}"
        : $"confirming it isn't a stair (Is this a stair? in the pane, or Gordium: Not a stair Yes) settles the stairs, " +
          $"not this tick: that says it isn't a stair, not that it isn't {Article(what)} {what}, so Gordium can't tell there's no {what}";

    private static string Article(string what) => "aeiou".Contains(what[0], StringComparison.Ordinal) ? "an" : "a";

    // ---- what a generic family's own family says (the live eval on real permit models, 2026-12-08) ----------------

    /// <summary>Along all three of its own axes (its own Z lies flat in a family placed on a wall's face), an element
    /// smaller than this (in) can't be stood on, so it holds no
    /// tread or landing: a foot is about 4 in wide, and a tread of an alternating tread device or a ship's ladder (the
    /// narrowest things climbed as stairs: BCNYS 1011.14, 1011.15) is about 7 in wide or more. Gordium's reading, kept
    /// below both (review round 2: 12 in would clear a loose block of such a tread).</summary>
    public const double StandOnInches = 6;

    /// <summary>The words that make a family's name suggest what it is, each a fixture, furnishing or opening no one walks
    /// up (whole words of its family or type name, any case): those the live eval found blocking the stairs of every real
    /// permit model (a trench drain, toilet paper dispensers, an eyewash, glass block windows, cast iron radiators, an
    /// umbrella, industrial shelving, smoke detectors, a cooktop, a range hood, a grab bar) and their plain kin. Only ever
    /// a suggestion the architect confirms (<see cref="NameSays"/>), never a clearing (ST-16).</summary>
    public static readonly IReadOnlyDictionary<string, string> FixtureWords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["drain"] = "a drain", ["dispenser"] = "a dispenser", ["eyewash"] = "an eyewash", ["window"] = "a window",
        ["radiator"] = "a radiator", ["umbrella"] = "an umbrella", ["shelving"] = "shelving", ["shelf"] = "a shelf",
        ["shelves"] = "shelves", ["detector"] = "a detector", ["cooktop"] = "a cooktop", ["hood"] = "a hood",
        ["grab"] = "a grab bar", ["opening"] = "an opening",
    };

    /// <summary>The OmniClass Numbers (Table 23, Products) whose class is no stair: a door or a window (23.30.10, 23.30.20;
    /// a cased opening in Generic Models carries the doors'), each with its words. A label the family's author typed, as
    /// its name is: only a suggestion (<see cref="NameSays"/>).</summary>
    public static readonly IReadOnlyList<(string Prefix, string What)> NotStairClasses = [("23.30.10", "a door"), ("23.30.20", "a window")];

    /// <summary>Words that may name something walked up: a family whose name holds one (anywhere, any case) is never
    /// cleared by its own geometry nor suggested no stair by its name ("Stair window", "Step shelf").</summary>
    private static readonly string[] WalkWords = ["stair", "step", "ladder", "ramp", "tread", "riser", "landing", "platform", "deck", "bleacher", "seat",
                                                  "attic", "access", "hatch", "stoop", "porch", "loft",
                                                  // a stair inside a structure's own geometry (review round 3: "Multi-Tier
                                                  // Shelving", "Wide Span Shelving Mezzanine", "Catwalk Shelving")
                                                  "mezz", "walk", "gallery", "spiral", "rung", "climb", "tier", "balcony", "bridge"];

    /// <summary>What a blocker whose name suggests no stair asks (<see cref="NotAStairSuggestions"/>).</summary>
    public const string SuggestionAsk = "confirm it isn't a stair (the button Is this a stair? on a stair result's page in the pane, or " +
                                        "Gordium: Not a stair Yes on it); until then Gordium can't tell every stair is read";

    /// <summary>What a line of several such blockers asks (<see cref="SuggestionAsk"/>, said of them all).</summary>
    public const string SuggestionAskMany = "confirm which aren't stairs (the button Is this a stair? on a stair result's " +
                                            "page in the pane, or Gordium: Not a stair Yes on each); until then Gordium " +
                                            "can't tell every stair is read";

    /// <summary>A Generic Model loadable family the reader can tell for certain is no stair from its own geometry, or null
    /// (then it still stops the stairs being known to be all, its name at most suggesting it: <see cref="NameSays"/>).
    /// Only a loadable family in Generic Models (never an in-place family, a DirectShape, or anything in Stairs or
    /// Railings: a stair modelled by hand may be any of those), and never one named as anything walked up
    /// (<see cref="WalkWords"/>):
    /// <list type="bullet">
    /// <item>nothing solid: Revit gave its geometry and none of it can be stood on (a void cutting a wall, lines), and it
    /// holds no shared nested family (whose geometry isn't its own);</item>
    /// <item>too small to stand on: smaller than <see cref="StandOnInches"/> along all three of its own axes, and it
    /// holds no shared nested family.</item>
    /// </list>
    /// Its name or OmniClass never clears it (ST-16, Ben 2026-12-17: a name may only pre-fill a suggestion the architect
    /// confirms, never take anything out of checking).</summary>
    public static string? NotAStairByItsFamily(StairCandidate c)
    {
        if (Names(c) is not { } names || c.Family is not { } f)
            return null;
        // a name of anything walked up: never cleared, whatever else (review round 1: before the geometry, so a "Stair"
        // family whose parts aren't its own geometry is never cleared as nothing solid)
        if (names.Any(n => WalkWords.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))))
            return null;
        // its own geometry judged only where it is all of it: a family with shared nested parts (a maker's steel stair, its
        // stringers and treads nested families of their own) isn't "nothing solid" or "too small" for its own solids
        if (f.NothingSolid && !f.HasSubComponents)
            return "nothing in it is solid (a cut or lines), so nothing in it can be stood on";
        // all three of its own sizes: its own Z lies flat in a family placed on a wall's face (review round 3)
        if (f.Size is { } z && !f.HasSubComponents && z.X * 12 < StandOnInches && z.Y * 12 < StandOnInches && z.Z * 12 < StandOnInches)
            return FormattableString.Invariant($"it is {z.X * 12:0.#} by {z.Y * 12:0.#} by {z.Z * 12:0.#} in, too small to stand on");
        return null;
    }

    /// <summary>What a Generic Model loadable family's own labels suggest it is, where they suggest no stair and its
    /// geometry doesn't settle it (<see cref="NotAStairByItsFamily"/> null): "classed a door (OmniClass 23.30.10.00)" by
    /// its type's OmniClass Number (<see cref="NotStairClasses"/>), or "named a drain" by a word of
    /// <see cref="FixtureWords"/> (or its plural) as a whole word of its family or type name; null when they say nothing,
    /// or it holds a word of anything walked up (<see cref="WalkWords"/>). Only a suggestion: the element still stops the
    /// stairs being known to be all (<see cref="Blockers"/>) until the architect confirms it (<c>Gordium: Not a
    /// stair</c> Yes, the pane's confirm writing it).</summary>
    public static string? NameSays(StairCandidate c)
    {
        if (Names(c) is not { } names || c.Family is not { } f || NotAStairByItsFamily(c) is not null
            || names.Any(n => WalkWords.Any(w => n.Contains(w, StringComparison.OrdinalIgnoreCase))))
            return null;
        if (f.OmniClass is { } omni && NotStairClasses.FirstOrDefault(k => omni.StartsWith(k.Prefix, StringComparison.Ordinal)) is { What: { } cls })
            return $"classed {cls} (OmniClass {omni})";
        foreach (var n in names)
            foreach (var word in System.Text.RegularExpressions.Regex.Split(n, "[^A-Za-z]+"))
                // the word or its plural ("Bosch Cooktops NGMP055UC", Rhode Island's live read)
                if (FixtureWords.TryGetValue(word, out var what)
                    || (word.Length > 3 && word.EndsWith('s') && FixtureWords.TryGetValue(word[..^1], out what)))
                    return $"named {what}";
        return null;
    }

    /// <summary>What <see cref="NameSays"/> suggests of an element the architect hasn't answered: one they marked
    /// <c>Gordium: Not a stair</c> No (it may be a stair) is never suggested no stair again, nor pre-ticked to be
    /// overwritten (review round 1): it stays a blocker of its own, as any element nothing clears.</summary>
    public static string? Suggested(StairCandidate c) =>
        Marks.YesNo(c.InstanceMarks is { } m && m.TryGetValue(Marks.NotAStair.Guid, out var v) ? v : null) is false ? null : NameSays(c);

    /// <summary>A Generic Model loadable family's family and type names (those given), or null for anything else.</summary>
    private static List<string>? Names(StairCandidate c) =>
        c.BuiltInCategory == "OST_GenericModel" && c.Kind == "a loadable family" && c.Family is { } f
            ? new[] { f.FamilyName, c.Name }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList()
            : null;

    /// <summary>Every element in the design checked that still stops the stairs being all only because nothing but its
    /// name or OmniClass says it is no stair (<see cref="NameSays"/>): the pane asks "Is this a stair?" of each, "Not a
    /// stair" pre-ticked, and writes <c>Gordium: Not a stair</c> Yes only on the architect's confirm. Each in the model's
    /// order; empty when none.</summary>
    public static List<NotAStairSuggestion> NotAStairSuggestions(RevitModel model) =>
        model.Interior is not { } records ? []
        : records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
                                             && !InsideWindowOrDoor(c) && !ClearedByArchitect(c) && !c.GradeMarker)
            .Select(c => (c, Says: Suggested(c))).Where(x => x.Says is not null)
            .Select(x => new NotAStairSuggestion(x.c.UniqueId, x.c.BuiltInCategory, x.c.Name ?? x.c.Family?.FamilyName ?? x.c.UniqueId,
                                                 x.c.Family?.FamilyName, x.Says!))
            .ToList();

    /// <summary>Every element in the design checked cleared by its own family's evidence (<see cref="NotAStairByItsFamily"/>),
    /// one line per category, name and reason ("Not a stair (its family): GenericModel "Bracket" x 5: it is 4 by 5.5 by 3
    /// in, too small to stand on, ids in the log"), so each is traceable. Empty when none is.</summary>
    public static List<string> NotAStairByFamilyLines(RevitModel model) =>
        model.Interior is not { } records ? []
        : records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
                                             && !InsideWindowOrDoor(c) && !ClearedByArchitect(c) && !c.GradeMarker)
            .Select(c => (c, Why: NotAStairByItsFamily(c))).Where(x => x.Why is not null)
            .GroupBy(x => (Cat: x.c.BuiltInCategory.Replace("OST_", ""), Name: x.c.Name ?? "(no name)", x.Why))
            .OrderBy(g => g.Key.Cat, StringComparer.Ordinal).ThenBy(g => g.Key.Name, StringComparer.Ordinal)
            .Select(g => $"Not a stair (its family): {g.Key.Cat} \"{g.Key.Name}\" x {g.Count()}: {g.Key.Why}, ids in the log").ToList();

    /// <summary>Every Revit stair or railing in the design checked marked <c>Gordium: Not a stair</c> Yes: the mark
    /// can't clear one (it is read as what it is: a stair checked, never a stair skipped), so each is a conflict,
    /// listed first in the marking list.</summary>
    public static List<string> NotAStairConflicts(RevitModel model)
    {
        if (model.Interior is not { } records)
            return [];
        var why = new List<string>();
        const string Read = "the mark can't clear a Revit stair or railing: it is read as one (clear the mark, or delete the element if it isn't one)";
        foreach (var s in (records.Stairs ?? []).Where(s => SiteReader.InDesignChecked(model, s.PhaseDemolished, s.DesignOption) && MarkedNotAStair(s.InstanceMarks)))
            why.Add($"Stair \"{s.Name ?? s.UniqueId}\" is marked {Marks.NotAStair.Name} Yes, but {Read}");
        foreach (var r in (records.Railings ?? []).Where(r => SiteReader.InDesignChecked(model, r.PhaseDemolished, r.DesignOption) && MarkedNotAStair(r.InstanceMarks)))
            why.Add($"Railing \"{r.Name ?? r.UniqueId}\" is marked {Marks.NotAStair.Name} Yes, but {Read}");
        foreach (var c in records.StairCandidates.Where(c => SiteReader.InDesignChecked(model, c.PhaseDemolished, c.DesignOption)
                                                             && MarkedNotAStair(c.InstanceMarks) && StairKinds.Contains(c.Kind)))
            why.Add($"{c.BuiltInCategory.Replace("OST_", "")} \"{c.Name ?? c.UniqueId}\" ({c.Kind}) is marked {Marks.NotAStair.Name} Yes, but {Read}");
        return why;
    }

    /// <summary>A Generic Model family nested in a window or door (a grille's muntins: 272 of them in Autodesk's
    /// Pacific Continental sample, 2026-11-20), at any depth of nesting, whose box lies within that window's or door's
    /// box (1/16 in to spare): it is part of the window or door, not a stair or a guard, so it doesn't stop the stairs
    /// being read. Anything else stays a blocker: not nested, nested in anything else, sticking out of the window's
    /// box, or with a box Revit doesn't give.</summary>
    public static bool InsideWindowOrDoor(StairCandidate c)
    {
        if (c.BuiltInCategory != "OST_GenericModel" || c.Box is not { } box || c.NestedIn is not { Count: > 0 } hosts)
            return false;
        var own = World(box);
        return hosts.Any(h => h.BuiltInCategory is "OST_Windows" or "OST_Doors" && h.Box is { } hb && Within(own, World(hb)));
    }

    private static Box3 World(RevitBox b) => Box3.Turned(b.Min, b.Max, b.Transform ?? Transform3.Identity);

    private static bool Within(Box3 inner, Box3 outer)
    {
        const double t = InteriorReader.Sixteenth;
        return inner.Min.X >= outer.Min.X - t && inner.Min.Y >= outer.Min.Y - t && inner.Min.Z >= outer.Min.Z - t
            && inner.Max.X <= outer.Max.X + t && inner.Max.Y <= outer.Max.Y + t && inner.Max.Z <= outer.Max.Z + t;
    }

    /// <summary>Every flight of every stair in the design checked (the list is the caller's to send or not).</summary>
    public static JsonArray Flights(RevitModel model, List<InteriorNote> notes, JsonObject evidence, RailingUse? use = null)
    {
        var flights = new JsonArray();
        use ??= new RailingUse();
        foreach (var stair in model.Interior?.Stairs ?? [])
        {
            if (!SiteReader.InDesignChecked(model, stair.PhaseDemolished, stair.DesignOption))
                continue;
            if (stair.Sketched)
            {
                foreach (var f in SketchedFlights(model, stair, notes, evidence, use))
                    flights.Add(f);
                continue;
            }
            for (var k = 0; k < stair.Runs.Count; k++)
            {
                var name = stair.Runs.Count == 1 ? stair.Name ?? "Stair" : $"{stair.Name ?? "Stair"} (run {k + 1} of {stair.Runs.Count})";
                flights.Add(new Flight(model, stair, stair.Runs[k], name, notes, evidence, use).Read());
            }
        }
        use.BesideWall.ExceptWith(use.Refused);                     // beside a wall on one flight, refused on another
        return flights;
    }

    // ---- a stair sketched the old way ----------------------------------------------------------------------------

    /// <summary>How far in from the tread ends a stringer of a sketched stair's own housing the treads may stand (ft): 1 1/2
    /// in, a 2x stringer's actual thickness. What of the stair's own stands over a tread within it is that stringer
    /// (<c>Flight.SketchedOwn</c>), its inner face the tread's end there: never wider than drawn; and never its front
    /// (<see cref="FrontOf"/>).</summary>
    private const double StringerIn = 1.5 / 12;

    /// <summary>Every field of a flight, each left out with its reason when it isn't read.</summary>
    private static readonly string[] FlightFields = ["spiral", "bottom_elevation", "nosings", "sides", "handrails", "overhead"];

    /// <summary>A sketched stair's run, read from its sketch (<see cref="SketchFlights"/>), in shared coordinates: its frame
    /// (s up the run from <paramref name="Origin"/> along <paramref name="U"/>, a across it to the left looking up), its
    /// treads (each nosing's s, its ends' a and its height), its last riser line (<paramref name="Back"/>), the heights of
    /// its foot and its head, and whether each is one of the stair's own landings (shown by its own geometry) rather than
    /// a floor round it.</summary>
    internal sealed record SketchPlan(P2 Origin, P2 U, List<(double S, double Right, double Left, double Z)> Treads, double Back,
                                      double BaseZ, double TopZ, bool FootOnLanding, bool HeadOnLanding);

    /// <summary>A face of a sketched stair's own geometry in shared coordinates: its points, its loops' corners, and its
    /// normal's height (turned).</summary>
    private sealed record OwnFace(bool Planar, double Nz, List<Xyz> Pts, List<List<Xyz>> Loops, bool Straight);

    /// <summary>A stair sketched the old way (<see cref="StairRecord.Sketched"/>): one flight per run of its sketch
    /// (<see cref="SketchFlights"/>), each read by the same flight reading a component run gets. A stair whose sketch
    /// doesn't read exactly (a curved or tapered run, winders, risers that don't agree with Revit's numbers or its own
    /// geometry) is sent as one flight with every field left out and its reason (one repeated up the building stops the
    /// stairs being read: <see cref="Blockers"/>): its
    /// rules need review, never a guess. Either way it is a stair Gordium knows (its footprint stands in its room, never
    /// walked through as floor).</summary>
    private static IEnumerable<JsonObject> SketchedFlights(RevitModel model, StairRecord stair, List<InteriorNote> notes, JsonObject evidence, RailingUse use)
    {
        var raw = stair.Runs.Count == 1 ? stair.Runs[0] : null;
        var name = stair.Name ?? "Stair";
        var ev = new JsonObject { ["sketched"] = true };
        string? why;
        List<(string Id, string Name, RunRecord Run, SketchPlan Plan)>? runs = null;
        if (raw is null)
            why = "a stair sketched the old way, but Revit's layer gave it no run to read";
        else if (stair.MultistoryTopLevel is { } top)
            why = $"a stair sketched the old way and repeated up to {top} (its Multistory Top Level): its copies on the levels between aren't read";
        else
            runs = SketchFlights(model, stair, raw, ev, out why);
        if (runs is null)
        {
            var id = raw?.UniqueId ?? stair.UniqueId;
            ev["revit_layer"] = new JsonArray((raw?.Diagnostics ?? []).Select(d => (JsonNode?)d).ToArray());
            evidence[id] = ev;
            foreach (var f in FlightFields)
                notes.Add(new(id, f, why!));
            return [new JsonObject { ["id"] = id, ["name"] = name }];
        }
        var flights = new List<JsonObject>();
        foreach (var (id, words, run, plan) in runs)
        {
            flights.Add(new Flight(model, stair, run, words, notes, evidence, use, plan).Read());
            if (evidence[id] is JsonObject got)
                got["sketch"] = ev.DeepClone();
        }
        return flights;
    }

    /// <summary>A sketched stair's runs as flights, from its sketch, each checked against Revit's own numbers and the
    /// stair's own geometry, nothing taken on trust; null with why when any of it doesn't hold:
    /// <list type="bullet">
    /// <item>Revit's risers rise from its base to its top: actual risers times actual riser height is the height between
    /// them within 1/16 in (Europa's "existing stair": 21 riser lines of 8.875 in where its levels are 11.8 ft apart).</item>
    /// <item>Every line of its sketch is straight; its riser lines number Revit's actual risers, each square to the one run
    /// line it crosses (the line carried past its ends; of two on one line, the one it lies along); its runs chain from
    /// its foot up, each run's head joined to the next run's foot by its landing's center lines (a run line is drawn from
    /// its foot up: its geometry below shows it).</item>
    /// <item>In each run its riser lines stand Revit's actual tread depth apart, every one across the run at the same
    /// ends (a tapered run isn't read), so each tread is a rectangle square to the run: its nosing on its riser line (a
    /// legacy stair's riser line is the tread's front; the riser's face stands the type's Nosing Length behind it), at
    /// the stair's base plus Revit's riser height for each riser up to it, reaching the riser line's ends. The run's last
    /// riser line is its head: the riser's face behind it meets the stair's top (the floor there is read as for any
    /// run, its edge where it is drawn), or its own landing, whose edge is read from its geometry (on the line, or on
    /// the riser's face).</item>
    /// <item>Its own geometry shows each: a flat top facing up at each tread's height covering the tread from its riser's
    /// face to the next nosing; the tread's front on its riser line (1/16 in) at both its ends, nothing across it ahead of
    /// the line (a rounded nosing by its
    /// points); and each landing a flat top at its height across the run's width where the run before ends and the run
    /// after begins.</item>
    /// </list></summary>
    internal static List<(string Id, string Name, RunRecord Run, SketchPlan Plan)>? SketchFlights(RevitModel model, StairRecord stair, RunRecord raw,
                                                                                                JsonObject ev, out string? why)
    {
        why = null;
        var t = model.InternalToShared;
        if (raw.Faces is null || raw.GeometryFailed)
        {
            why = "a stair sketched the old way whose geometry couldn't be read exactly (a mesh, or Revit refused)";
            return null;
        }
        if (raw.RisersNumber is not { } n || n < 2 || stair.BaseElevation is not { } baseIn || raw.TopElevation is not { } rise
            || stair.ActualRiserHeight is not { } r || r <= 0 || stair.ActualTreadDepth is not { } depth || depth <= 0)
        {
            why = "a stair sketched the old way whose base and top levels, actual number of risers, riser height or tread depth couldn't be read";
            return null;
        }
        if (stair.SketchLines is not { } lines || stair.NosingLength is not { } nosing || nosing < 0)
        {
            why = "a stair sketched the old way whose sketch or nosing length couldn't be read";
            return null;
        }
        ev["risers"] = n;
        ev["riser_in"] = r * 12;
        ev["tread_in"] = depth * 12;
        ev["nosing_in"] = nosing * 12;
        if (Math.Abs(n * r - rise) > Sixteenth)
        {
            why = $"Revit's {n} risers of {ClearStamp.Inches(r)} rise {ClearStamp.Inches(n * r)}, but its base and top levels are " +
                  $"{ClearStamp.Inches(rise)} apart (more or fewer risers sketched than its levels call for)";
            return null;
        }
        if (lines.Any(l => !l.IsLine))
        {
            why = "a stair sketched the old way with a curved line in its sketch (a curved run or boundary), which isn't read";
            return null;
        }
        P2 Plan(Xyz p)
        {
            var s = t.Apply(p);
            return new P2(s.X, s.Y);
        }
        var runLines = lines.Where(l => l.Kind == SketchLine.Run).Select(l => (A: Plan(l.Start), B: Plan(l.End))).ToList();
        var risers = lines.Where(l => l.Kind == SketchLine.Riser).Select(l => (A: Plan(l.Start), B: Plan(l.End))).ToList();
        var landings = lines.Where(l => l.Kind == SketchLine.Landing).Select(l => (A: Plan(l.Start), B: Plan(l.End))).ToList();
        ev["sketch_lines"] = $"{runLines.Count} runs, {risers.Count} risers, {landings.Count} landing center lines";
        if (risers.Count != n)
        {
            why = $"its sketch has {risers.Count} riser lines, but Revit counts {n} risers";
            return null;
        }
        if (runLines.Count == 0 || runLines.Any(l => Length(l.B - l.A) < Sixteenth))
        {
            why = "its sketch has no run line to tell which way it rises";
            return null;
        }
        // each riser line square to the run line it crosses (the line carried on past its ends: Europa's L stair, its top
        // riser a tread past its run line's end); where it crosses two (runs on one line), the one whose own length it
        // lies along
        var byRun = runLines.Select(_ => new List<(double S, double A0, double A1)>()).ToList();
        foreach (var (a, b) in risers)
        {
            var on = new List<(int J, double S, double A0, double A1, bool Along)>();
            for (var j = 0; j < runLines.Count; j++)
            {
                var (o, end) = runLines[j];
                var len = Length(end - o);
                var u = Scale(end - o, 1 / len);
                var v = new P2(-u.Y, u.X);
                double sa = Dot(a - o, u), sb = Dot(b - o, u), aa = Dot(a - o, v), ab = Dot(b - o, v);
                if (Math.Abs(sa - sb) <= Sixteenth && Math.Min(aa, ab) <= Sixteenth && Math.Max(aa, ab) >= -Sixteenth)
                    on.Add((j, (sa + sb) / 2, Math.Min(aa, ab), Math.Max(aa, ab), sa >= -Sixteenth && sa <= len + Sixteenth));
            }
            if (on.Count > 1)
                on = on.Where(x => x.Along).ToList();
            if (on.Count != 1)
            {
                why = on.Count == 0 ? "a riser line of its sketch crosses no run line square to it (winders, or a turning run)"
                    : "a riser line of its sketch crosses more than one run line";
                return null;
            }
            byRun[on[0].J].Add((on[0].S, on[0].A0, on[0].A1));
        }
        // the runs in order from the foot: each run's head joined to the next one's foot, directly or by landing center lines
        int? Next(int j)
        {
            var at = runLines[j].B;
            var used = new HashSet<int>();
            for (var guard = 0; guard <= landings.Count; guard++)
            {
                var k = runLines.FindIndex(l => Length(l.A - at) <= Sixteenth);
                if (k >= 0 && k != j)
                    return k;
                var step = landings.Select((l, i) => (l, i))
                    .Where(x => !used.Contains(x.i) && (Length(x.l.A - at) <= Sixteenth || Length(x.l.B - at) <= Sixteenth)).ToList();
                if (step.Count != 1)
                    return null;
                used.Add(step[0].i);
                at = Length(step[0].l.A - at) <= Sixteenth ? step[0].l.B : step[0].l.A;
            }
            return null;
        }
        var next = Enumerable.Range(0, runLines.Count).Select(Next).ToList();
        var firsts = Enumerable.Range(0, runLines.Count).Where(j => !next.Contains(j)).ToList();
        var order = new List<int>();
        if (firsts.Count == 1)
            for (int? j = firsts[0]; j is { } k && !order.Contains(k); j = next[k])
                order.Add(k);
        if (order.Count != runLines.Count || next[order[^1]] is not null)
        {
            why = "its sketch's runs don't chain from its foot to its head through its landings";
            return null;
        }
        var own = raw.Faces.Select(f => new OwnFace(f.Planar, (f.Normal.X * t.BasisX + f.Normal.Y * t.BasisY + f.Normal.Z * t.BasisZ).Z,
                                                    f.Points.Select(t.Apply).ToList(),
                                                    f.Loops.Select(l => l.Select(c => t.Apply(c.Start)).ToList()).ToList(),
                                                    f.Loops.All(l => l.All(c => c.IsLine))))
            .Where(x => x.Pts.Count > 0).ToList();
        var flights = new List<(string, string, RunRecord, SketchPlan)>();
        var below = 0;
        var name = stair.Name ?? "Stair";
        foreach (var (j, k) in order.Select((j, k) => (j, k)))
        {
            var (o, end) = runLines[j];
            var u = Scale(end - o, 1 / Length(end - o));
            var v = new P2(-u.Y, u.X);
            var at = byRun[j].OrderBy(x => x.S).ToList();
            var m = at.Count;
            if (m < 2)
            {
                why = $"run {k + 1} of its sketch has {m} riser line: no tread to read";
                return null;
            }
            for (var i = 1; i < m; i++)
            {
                if (Math.Abs(at[i].S - at[i - 1].S - depth) > Sixteenth)
                {
                    why = $"in run {k + 1} of its sketch, risers {i} and {i + 1} stand {ClearStamp.Inches(at[i].S - at[i - 1].S)} apart, " +
                          $"but Revit's actual tread depth is {ClearStamp.Inches(depth)}";
                    return null;
                }
                if (Math.Abs(at[i].A0 - at[0].A0) > Sixteenth || Math.Abs(at[i].A1 - at[0].A1) > Sixteenth)
                {
                    why = $"run {k + 1} of its sketch narrows or widens along it (its riser lines' ends don't line up): a tapered run isn't read";
                    return null;
                }
            }
            double Height(int risersUp) => t.Apply(new Xyz(0, 0, baseIn + risersUp * r)).Z;
            var treads = new List<(double S, double Right, double Left, double Z)>();
            // a legacy stair's riser line is its tread's nosing (Europa's basement stair, Revit 2027.4: each tread's front on
            // its riser line, the riser's face the type's nosing length behind it, 1 in)
            for (var i = 0; i < m - 1; i++)
                treads.Add((at[i].S, at[i].A0, at[i].A1, Height(below + i + 1)));
            double baseZ = Height(below), topZ = Height(below + m), back = at[^1].S + nosing;
            P2 Local(Xyz p) => new(Dot(new P2(p.X, p.Y) - o, u), Dot(new P2(p.X, p.Y) - o, v));
            // its own geometry shows each tread, its nosing, and each landing
            for (var i = 0; i < m - 1; i++)
            {
                var (s, right, left, z) = treads[i];
                // its front on its riser line, exactly (a rounded nosing's tip among its curved face's points at the tread's
                // ends: FrontOf); anywhere else, ahead or behind, its nosing isn't where the sketch says
                // (at both ends, and nothing across it ahead of the line: review rounds 2 and 3)
                var (atRight, atLeft, across) = FrontOf(own, Local, z, r, s, s + nosing, right, left);
                var front = new[] { atRight.S, atLeft.S, across is { } c && c < s ? c : s }
                    .OrderByDescending(x => x is null ? double.MaxValue : Math.Abs(x.Value - s)).First();
                if (front is not { } reach || !OnStep(reach, s) || reach - s > Sixteenth)
                {
                    // the trial's record of the faces at its front, in the run's frame from its riser line (inches)
                    ev["faces_at_unread_nosing"] = new JsonArray(own.Where(f => f.Pts.Any(q => q.Z > z - r && q.Z <= z + Sixteenth
                                                                                             && Local(q).X >= s - 0.5 && Local(q).X <= s + nosing + 0.25))
                        .Select(f => f.Pts.Select(Local).ToList() is var l
                            ? (JsonNode)($"{(f.Planar ? "flat" : "curved")} n.z {f.Nz:0.###}: s {(l.Min(q => q.X) - s) * 12:0.###} to {(l.Max(q => q.X) - s) * 12:0.###}, " +
                                         $"a {(l.Min(q => q.Y) - right) * 12:0.###} to {(l.Max(q => q.Y) - right) * 12:0.###}, z {(f.Pts.Min(q => q.Z) - z) * 12:0.###} to {(f.Pts.Max(q => q.Z) - z) * 12:0.###}")
                            : null).Take(40).ToArray());
                    why = $"run {k + 1}: tread {i + 1}'s front is drawn " + (front is { } f ? $"{ClearStamp.Inches(Math.Abs(f - s))} " +
                          (f < s ? "in front of" : "behind") : "nowhere near") + " its riser line (its nosing, in a stair sketched the old way): its nosing isn't read exactly";
                    return null;
                }
                if (!TopCovers(own, Local, z, at[i].S + nosing, at[i + 1].S, right, left))
                {
                    // the trial's record of what tops there are near it, in the run's frame from its riser line (inches)
                    ev["tops_near_unshown_tread"] = new JsonArray(own.Where(f => f.Planar && f.Nz >= 1 - 1e-6 && f.Pts.All(q => Math.Abs(q.Z - z) <= r))
                        .Select(f => f.Pts.Select(Local).ToList() is var l
                            ? (JsonNode)($"{(f.Pts.Average(q => q.Z) - z) * 12:0.###} in up: s {(l.Min(q => q.X) - at[i].S) * 12:0.###} to {(l.Max(q => q.X) - at[i].S) * 12:0.###}, " +
                              $"a {(l.Min(q => q.Y) - right) * 12:0.###} to {(l.Max(q => q.Y) - right) * 12:0.###} (tread {(left - right) * 12:0.###} wide, to the next riser {(at[i + 1].S - at[i].S) * 12:0.###})")
                            : null).Take(40).ToArray());
                    why = $"run {k + 1}: its own geometry has no flat top at tread {i + 1}'s height ({ClearStamp.Inches(z - baseZ)} over its foot) " +
                          "covering the tread from its riser line to the next: its sketch and its geometry don't agree";
                    return null;
                }
            }
            var foot = k > 0;
            var head = k < order.Count - 1;
            if (foot && !TopCovers(own, Local, baseZ, treads[0].S - Strip, treads[0].S, treads[0].Right, treads[0].Left))
            {
                why = $"run {k + 1}: its own landing's top isn't drawn at its foot's height across its width in front of its first riser";
                return null;
            }
            if (head)
            {
                // its landing's edge: on the last riser line (a nosing of its own) or the nosing length behind it (the
                // riser's face), as drawn
                // (both ends alike; on the riser's face only from a flat face: a rounded edge's tip lies between its points,
                // forward of them, review round 2)
                var (edgeRight, edgeLeft, edgeAcross) = FrontOf(own, Local, topZ, r, at[^1].S, at[^1].S + nosing, treads[^1].Right, treads[^1].Left);
                bool On(double? e, double line) => e is { } x && OnStep(x, line) && x - line <= Sixteenth;
                bool NotAhead(double line) => edgeAcross is not { } c || OnStep(c, line);
                if (On(edgeRight.S, at[^1].S) && On(edgeLeft.S, at[^1].S) && NotAhead(at[^1].S))
                    back = at[^1].S;
                else if (nosing > Sixteenth && On(edgeRight.S, at[^1].S + nosing) && On(edgeLeft.S, at[^1].S + nosing) && !edgeRight.Curved && !edgeLeft.Curved
                         && NotAhead(at[^1].S + nosing))
                    back = at[^1].S + nosing;
                else
                {
                    why = $"run {k + 1}: its own landing's edge isn't drawn on its last riser line or the riser's face behind it";
                    return null;
                }
            }
            // its landing's top behind the riser line's nosing length (a rounded nosing of its own in front of it: Linwood's,
            // Revit 2027.4, its flat top 1/2 in behind the line)
            if (head && !TopCovers(own, Local, topZ, at[^1].S + nosing, at[^1].S + nosing + Strip, treads[^1].Right, treads[^1].Left))
            {
                ev["tops_near_landing"] = new JsonArray(own.Where(f => f.Planar && f.Nz >= 1 - 1e-6 && f.Pts.All(q => Math.Abs(q.Z - topZ) <= r))
                    .Select(f => f.Pts.Select(Local).ToList() is var l
                        ? (JsonNode)($"{(f.Pts.Average(q => q.Z) - topZ) * 12:0.###} in up: s {(l.Min(q => q.X) - back) * 12:0.###} to {(l.Max(q => q.X) - back) * 12:0.###}, " +
                                     $"a {(l.Min(q => q.Y) - treads[^1].Right) * 12:0.###} to {(l.Max(q => q.Y) - treads[^1].Right) * 12:0.###} " +
                                     $"(run {(treads[^1].Left - treads[^1].Right) * 12:0.###} wide; its last riser line {(at[^1].S - back) * 12:0.###} from the edge read)")
                        : null).Take(40).ToArray());
                why = $"run {k + 1}: its own landing's top isn't drawn at its head's height across its width past its last riser";
                return null;
            }
            var id = order.Count == 1 ? raw.UniqueId : $"{raw.UniqueId}:run{k + 1}";
            var words = order.Count == 1 ? name : $"{name} (run {k + 1} of {order.Count})";
            var run = raw with
            {
                UniqueId = id, BaseElevation = below * r, TopElevation = (below + m) * r, RisersNumber = m, TreadsNumber = m - 1,
                BeginsWithRiser = true, EndsWithRiser = true,
            };
            flights.Add((id, words, run, new SketchPlan(o, u, treads, back, baseZ, topZ, foot, head)));
            below += m;
        }
        return flights;
    }

    /// <summary>The Revit element a flight's id names: a sketched stair's run's id (<c>{UniqueId}:run{k}</c>, one of
    /// several runs of one element: <see cref="SketchFlights"/>) the stair's own; any other id itself (a Revit UniqueId
    /// holds no colon).</summary>
    public static string ElementOf(string partId)
    {
        var at = partId.LastIndexOf(":run", StringComparison.Ordinal);
        return at > 0 && at + 4 < partId.Length && partId[(at + 4)..].All(char.IsAsciiDigit) ? partId[..at] : partId;
    }

    private static double Dot(P2 a, P2 b) => a.X * b.X + a.Y * b.Y;

    private static double Length(P2 a) => Math.Sqrt(a.X * a.X + a.Y * a.Y);

    private static P2 Scale(P2 a, double k) => new(a.X * k, a.Y * k);

    /// <summary>Whether the stair's own flat tops facing up at <paramref name="z"/> (1/16 in) cover the part of the run's
    /// plan from <paramref name="s0"/> to <paramref name="s1"/> along it and <paramref name="a0"/> to <paramref name="a1"/>
    /// across it, 1/16 in in from each edge (each top's outline less its holes).</summary>
    private static bool TopCovers(List<OwnFace> own, Func<Xyz, P2> local, double z, double s0, double s1, double a0, double a1)
    {
        s0 += Sixteenth;
        s1 -= Sixteenth;
        a0 += Sixteenth;
        a1 -= Sixteenth;
        if (s1 <= s0 || a1 <= a0)
            return false;
        var rect = new List<P2> { new(s0, a0), new(s1, a0), new(s1, a1), new(s0, a1) };
        var area = PlanGeometry.Area(rect);
        List<List<P2>>? rest = [rect];
        foreach (var f in own)
        {
            if (!f.Planar || f.Nz < 1 - 1e-6 || f.Loops.Count == 0 || f.Pts.Any(p => Math.Abs(p.Z - z) > Sixteenth))
                continue;
            var loops = f.Loops.Select(l => l.Select(local).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
            if (PlanGeometry.Over(rect, loops) is not { } pieces)
                return false;
            foreach (var piece in pieces)
                rest = rest is null ? null : PlanGeometry.Subtract(rest, piece);
        }
        return rest is not null && rest.Sum(PlanGeometry.Area) <= area * 1e-9;
    }

    /// <summary>How far toward the foot of the run the tread at <paramref name="z"/> reaches at each of its ends (each
    /// end's least s, and whether that least is a curved face's), and across it between them (review round 3: a lip in
    /// the middle ahead of the line): the least s of the stair's own geometry from half a riser
    /// under the tread's top up to it, from 6 in in front of its nosing back to its riser's face, within an inch of the
    /// end, inside the tread (1/16 in in from the end, so a stringer beside it isn't counted; a curved face's points, at
    /// its ends, up to the nosing length past it: a rounded nosing run across the tread gives its points at the tread's
    /// ends only, its returns past them, Linwood's, Revit 2027.4). Both ends are read (review round 2: the foremost point
    /// alone let a front recessed at one end by), and the least across it (nothing there may reach ahead of the line;
    /// recessed between the ends, a rounded nosing's middle unseen, the ends hold the nosing). A face wholly within a
    /// stringer's reach of one end (<see cref="StringerIn"/>) is set aside: a stringer, never the tread's front. A flat face with straight edges is clipped exactly (where its edges cross the band); any other face
    /// is judged by its points; a corner where two of the band's limits meet inside a face isn't looked at (a face so
    /// placed and ahead of the line stands on the tread below: Flight.SketchedOwn). Each null when nothing of it is there.</summary>
    private static ((double? S, bool Curved) Right, (double? S, bool Curved) Left, double? Across) FrontOf(List<OwnFace> own, Func<Xyz, P2> local,
                                                                                          double z, double riser, double nosingS, double riserS, double a0, double a1)
    {
        double z0 = z - riser / 2, z1 = z + Sixteenth, s0 = nosingS - 0.5, s1 = riserS + Sixteenth;
        var past = riserS - nosingS + Sixteenth;
        // each end's band across the run: flat faces inside it, curved points up to the nosing length past it
        var bands = new[]
        {
            (Flat: (a0 + Sixteenth, a0 + Inch), Round: (a0 - past, a0 + Inch)), (Flat: (a1 - Inch, a1 - Sixteenth), Round: (a1 - Inch, a1 + past)),
            (Flat: (a0 + Sixteenth, a1 - Sixteenth), Round: (a0 + Sixteenth, a1 - Sixteenth)),       // and across it, between
        };
        var least = new (double? S, bool Curved)[3];
        void Take(P2 q, double h, bool round = false)
        {
            if (h <= z0 || h > z1 || q.X < s0 || q.X > s1)
                return;
            for (var k = 0; k < 3; k++)
            {
                var (lo, hi) = round ? bands[k].Round : bands[k].Flat;
                if (q.Y < lo || q.Y > hi)
                    continue;
                if (least[k].S is not { } l || q.X < l - Sixteenth)
                    least[k] = (q.X, round);
                else if (q.X <= l + Sixteenth)
                    least[k] = (Math.Min(l, q.X), least[k].Curved || round);
            }
        }
        var cuts = bands.SelectMany(b => new[] { b.Flat.Item1, b.Flat.Item2 }).ToList();
        foreach (var f in own)
        {
            // a face wholly within a stringer's reach of one end (a stringer housing the treads, Linwood's carriages: its
            // sloped top would read as a front ahead of the line, review round 4), or past it: no tread's front
            var across = f.Pts.Select(p => local(p).Y).ToList();
            if (across.Max() <= a0 + StringerIn + Sixteenth || across.Min() >= a1 - StringerIn - Sixteenth)
                continue;
            if (!f.Planar || !f.Straight)
            {
                foreach (var p in f.Pts)
                    Take(local(p), p.Z, round: true);
                continue;
            }
            foreach (var loop in f.Loops)
                for (var i = 0; i < loop.Count; i++)
                {
                    Xyz p = loop[i], q = loop[(i + 1) % loop.Count];
                    P2 lp = local(p), lq = local(q);
                    Take(lp, p.Z);
                    // where the edge crosses the bands' sides (across the run and in height): its least s there
                    foreach (var (from, to, value) in cuts.Select(c => (lp.Y, lq.Y, c)).Concat([(p.Z, q.Z, z0 + 1e-9), (p.Z, q.Z, z1), (lp.X, lq.X, s0)]))
                        if ((value - from) * (value - to) < 0)
                        {
                            var k = (value - from) / (to - from);
                            Take(new P2(lp.X + k * (lq.X - lp.X), lp.Y + k * (lq.Y - lp.Y)), p.Z + k * (q.Z - p.Z));
                        }
                }
        }
        return (least[0], least[1], least[2].S);
    }

    /// <summary>The railing a part belongs to (the railing's own id, or its top rail's or a handrail's), by id.</summary>
    internal static Dictionary<string, RailingRecord> RailingsByPart(RevitModel model)
    {
        var by = new Dictionary<string, RailingRecord>(StringComparer.Ordinal);
        foreach (var r in model.Interior?.Railings ?? [])
        {
            by.TryAdd(r.UniqueId, r);
            foreach (var p in r.Parts)
                by.TryAdd(p.UniqueId, r);
        }
        return by;
    }

    /// <summary>Whether a railing stands on this stair (it lists it, or hosts it).</summary>
    internal static bool OnStair(StairRecord stair, RailingRecord r) => stair.Railings.Contains(r.UniqueId) || r.Host == stair.UniqueId;

    /// <summary>Every point of every part of the railing, internal; null when a part can't be read exactly (its
    /// geometry refused or a mesh, a curved face, a curved edge: a round handrail's extremes aren't its corners).</summary>
    internal static List<Xyz>? ExactPoints(RailingRecord r)
    {
        var pts = new List<Xyz>();
        foreach (var p in r.Parts)
        {
            if (p.GeometryFailed || p.Solids is null)
                return null;
            foreach (var f in p.Solids.SelectMany(s => s))
            {
                if (!f.Planar || f.Loops.Any(l => l.Any(c => !c.IsLine)))
                    return null;
                pts.AddRange(f.Points);
            }
        }
        return pts;
    }

    // ---- one flight --------------------------------------------------------------------------------------------

    private sealed class Flight(RevitModel model, StairRecord stair, RunRecord run, string name, List<InteriorNote> notes,
                                JsonObject evidence, RailingUse use, SketchPlan? plan = null)
    {
        private readonly Transform3 _t = model.InternalToShared;
        private readonly JsonObject _flight = new() { ["id"] = run.UniqueId, ["name"] = name };
        private readonly JsonObject _ev = new();
        private readonly Dictionary<string, RailingRecord> _railingOf = RailingsByPart(model);

        // the railings of this stair read as a handrail beside a wall on one side of this flight (railing id → side),
        // and those that aren't (each beside it, refused)
        private readonly Dictionary<string, string> _accepted = new(StringComparer.Ordinal);
        private readonly HashSet<string> _refused = new(StringComparer.Ordinal);

        // the railings read as this flight's handrail on a side with no wall (a U stair's inner railing along its
        // well): its handrail, never a railing beside a wall, so never left out of the guards (GuardReader reads the
        // guards only when every railing on a stair is beside a wall)
        private readonly HashSet<string> _open = new(StringComparer.Ordinal);

        // the flight's frame, in shared coordinates: s up the run, a across it to the left looking up
        private P2 _o;
        private P2 _u;
        private P2 _v;

        // the treads read: each front edge's s, its ends (right a, left a) and its height; the top tread's back edge
        private readonly List<(double S, double Right, double Left, double Z)> _treads = [];
        private double _back;
        private double _headZ;
        private double? _bottom;

        /// <summary>1011.3's stretch past the bottom riser (stair_rooms.py, headroom_past_bottom): how far back from the
        /// first nosing the overhead is read (the deepest tread, or where the line of nosings carried down at its first
        /// slope meets the floor at the foot, the farther, and 1/16 in more), and where that line meets the floor; null
        /// when the floor at the foot isn't read or the line doesn't rise (<see cref="FirstSlope"/>: a flight of one tread
        /// takes its slope to the top nosing).</summary>
        private (double Back, double Meets)? PastBottom()
        {
            if (_bottom is not { } floor || FirstSlope() is not { } slope)
                return null;
            if (slope <= 0)
                return null;
            var meets = Math.Max(0, (_treads[0].Z - floor) / slope);
            var ss = _treads.Select(x => x.S).Append(_back).ToList();
            var deepest = ss.Zip(ss.Skip(1), (a, b) => b - a).Max();
            return (Math.Max(deepest, meets) + Sixteenth, meets);
        }

        /// <summary>What headroom is measured from at s: the line of nosings over the flight; before the first nosing,
        /// that line carried down at its first slope, never below the floor at the foot (<see cref="PastBottom"/>).</summary>
        private double Reference(double s)
        {
            if (s >= _treads[0].S || _bottom is not { } floor || FirstSlope() is not { } slope)
                return Line(s);
            return Math.Max(floor, _treads[0].Z - (_treads[0].S - s) * slope);
        }

        /// <summary>The line of nosings' first slope: from the first nosing to the next one sent (the top nosing on a
        /// flight of one tread, as the measuring code's line has it: review round 3); null when it doesn't rise.</summary>
        private double? FirstSlope()
        {
            var (s1, z1) = _treads.Count > 1 ? (_treads[1].S, _treads[1].Z) : (_back, _headZ);
            if (s1 <= _treads[0].S)
                return null;
            var slope = (z1 - _treads[0].Z) / (s1 - _treads[0].S);
            return slope > 0 ? slope : null;
        }

        private void Out(string field, string why) => notes.Add(new(run.UniqueId, field, why));

        private void OutAll(string why, params string[] fields)
        {
            foreach (var f in fields)
                Out(f, why);
        }

        private P2 Plan(Xyz internalPoint)
        {
            var p = _t.Apply(internalPoint);
            return new P2(p.X, p.Y);
        }

        private double S(P2 p) => (p.X - _o.X) * _u.X + (p.Y - _o.Y) * _u.Y;

        private double A(P2 p) => (p.X - _o.X) * _v.X + (p.Y - _o.Y) * _v.Y;

        private P2 Local(P2 p) => new(S(p), A(p));                  // the frame's own plan: (s, a)

        private JsonArray XY(double s, double a) =>
            new(_o.X + s * _u.X + a * _v.X, _o.Y + s * _u.Y + a * _v.Y);

        private Xyz TurnedNormal(Xyz n) => n.X * _t.BasisX + n.Y * _t.BasisY + n.Z * _t.BasisZ;

        private bool InDesign(NearbyElement e) => SiteReader.InDesignChecked(model, e.PhaseDemolished, e.DesignOption);

        private bool Own(NearbyElement e) => e.UniqueId == run.UniqueId;

        /// <summary>The stair element itself: its geometry may be all its runs and supports together. With one run and
        /// nothing else it is this run; else it can't be told apart run by run.</summary>
        private bool OwnStair(NearbyElement e) => e.UniqueId == stair.UniqueId;

        private bool StairIsThisRun => stair.Runs.Count == 1 && stair.Landings.Count == 0 && stair.Supports.Count == 0;

        private bool? _shownByParts;

        /// <summary>The stair element's own geometry is exactly its parts' (this run's faces and each other run's,
        /// landing's and support's, every one found near it and read), face for face: then the stair element is
        /// nothing of its own, and each part is judged as itself (another run, a landing beside or over this flight).
        /// A U stair's runs and landing are each their own element in Revit (<c>GetStairsRuns</c>,
        /// <c>GetStairsLandings</c>); its stair element's geometry is all of them together (the twelve-unit
        /// building, Revit 2027.4: 87 faces, its two runs' 36 and 35 and its landing's 16). Anything else (a part not
        /// found or not read, a face of the stair's own) leaves it the stair's own geometry, which can't be told apart
        /// run by run.</summary>
        private bool ShownByParts(NearbyElement own)
        {
            if (_shownByParts is { } known)
                return known;
            _shownByParts = false;
            if (own.GeometryFailed || own.Faces is null || run.Faces is null)
                return false;
            var near = run.Near!.Where(InDesign).GroupBy(e => e.UniqueId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var parts = new List<IReadOnlyList<SurfaceRecord>> { run.Faces };
            foreach (var id in stair.Runs.Select(r => r.UniqueId).Where(id => id != run.UniqueId).Concat(stair.Landings).Concat(stair.Supports))
            {
                if (!near.TryGetValue(id, out var part) || part.GeometryFailed || part.Faces is null)
                    return false;
                parts.Add(part.Faces);
            }
            var left = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var f in own.Faces)
                left[FaceKey(f)] = left.GetValueOrDefault(FaceKey(f)) + 1;
            foreach (var f in parts.SelectMany(p => p))
            {
                var k = FaceKey(f);
                if (left.GetValueOrDefault(k) == 0)
                    return false;
                left[k]--;
            }
            _shownByParts = left.Values.All(n => n == 0);
            return _shownByParts.Value;
        }

        /// <summary>A face as its points, each to a millionth of a foot, in order: two faces with the same are the same
        /// face.</summary>
        private static string FaceKey(SurfaceRecord f) =>
            (f.Planar ? "p" : "c") + string.Join(";", f.Points.Select(p => string.Create(CultureInfo.InvariantCulture,
                $"{Math.Round(p.X, 6)},{Math.Round(p.Y, 6)},{Math.Round(p.Z, 6)}")).Order(StringComparer.Ordinal));

        /// <summary>The stair element itself when it is no geometry of its own: a stair of this one run, or one whose
        /// geometry is exactly its parts' (<see cref="ShownByParts"/>), each part then read as itself.</summary>
        private bool OwnStairNothingOfItsOwn(NearbyElement e) => OwnStair(e) && (StairIsThisRun || ShownByParts(e));

        /// <summary>The height of the line of nosings at s (level with its ends beyond them).</summary>
        private double Line(double s)
        {
            var pts = _treads.Select(x => (S: x.S, Z: x.Z)).Append((S: _back, Z: _headZ)).ToList();
            if (s <= pts[0].S)
                return pts[0].Z;
            for (var i = 1; i < pts.Count; i++)
                if (s <= pts[i].S)
                    return pts[i - 1].Z + (s - pts[i - 1].S) / (pts[i].S - pts[i - 1].S) * (pts[i].Z - pts[i - 1].Z);
            return pts[^1].Z;
        }

        private static string Named(NearbyElement e) =>
            string.IsNullOrWhiteSpace(e.Name) ? e.BuiltInCategory.Replace("OST_", "") : $"{e.BuiltInCategory.Replace("OST_", "")} \"{e.Name}\"";

        private static string In(double ft) => ClearStamp.Inches(ft);

        public JsonObject Read()
        {
            evidence[run.UniqueId] = _ev;
            _ev["revit_layer"] = new JsonArray(run.Diagnostics.Select(d => (JsonNode?)d).ToArray());
            // whether it is a spiral stairway (R202: "a plan view of closed circular form ... radiating from a
            // minimum-diameter supporting column"), from Revit's own record of the run's shape (StairsRunStyle: Straight,
            // Winder, Spiral, Sketched in the Revit 2027 API) and its drawing: false only for a Straight run whose
            // nosings are sent (its drawn treads read straight and rectangular, square to the run). Never true: Revit's
            // Spiral style is every arc run, any sweep and radius (a curved stair too), and true would make the
            // ordinary R318.7 rules not applicable (review round 1); every other run: left out (needs review)
            _ev["style"] = run.Style;
            string[] all = ["spiral", "bottom_elevation", "nosings", "sides", "handrails", "overhead"];
            if (run.Faces is null || run.GeometryFailed)
            {
                OutAll("the run's geometry couldn't be read exactly (a mesh, or Revit refused)", all);
                return _flight;
            }
            if (plan is not null)
                return Planned(plan, all);
            if (run.Path.Count < 2 || stair.BaseElevation is null || run.BaseElevation is null || run.TopElevation is null)
            {
                OutAll("the run's path or its base and top elevations couldn't be read", all);
                return _flight;
            }
            var path = run.Path.Select(Plan).ToList();
            var d = path[^1] - path[0];
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len < 1e-9)
            {
                OutAll("the run's path has no length", all);
                return _flight;
            }
            _o = path[0];
            _u = new P2(d.X / len, d.Y / len);
            _v = new P2(-_u.Y, _u.X);
            if (run.Style != "Straight" || path.Any(p => Math.Abs(A(p)) > Sixteenth))
            {
                var kind = run.Style == "Straight" ? "bent" : run.Style.ToLowerInvariant();
                Out("spiral", $"a {kind} run: whether it is a spiral stairway as R202 defines one (closed circular form " +
                              "around a supporting column) isn't known (Revit's Spiral style is any arc run)");
                OutAll($"a {kind} run (its treads turn) isn't measured: only straight flights are", all[1..]);
                return _flight;
            }
            var at = run.Path[0];
            var baseZ = _t.Apply(new Xyz(at.X, at.Y, stair.BaseElevation.Value + run.BaseElevation.Value)).Z;
            var topZ = _t.Apply(new Xyz(at.X, at.Y, stair.BaseElevation.Value + run.TopElevation.Value)).Z;
            if (Treads(topZ) is { } bad)
            {
                OutAll(bad, all);
                return _flight;
            }
            return Rest(baseZ, topZ, all);
        }

        /// <summary>A sketched stair's run, its frame and treads read from its sketch (<see cref="SketchFlights"/>), in
        /// place of a component run's path and tread tops; the rest read as any run's.</summary>
        private JsonObject Planned(SketchPlan p, string[] all)
        {
            _o = p.Origin;
            _u = p.U;
            _v = new P2(-_u.Y, _u.X);
            _treads.AddRange(p.Treads);
            _back = p.Back;
            _ev["sketch_plan"] = new JsonObject
            {
                ["origin"] = new JsonArray(p.Origin.X, p.Origin.Y), ["along"] = new JsonArray(p.U.X, p.U.Y),
                ["foot_on_its_landing"] = p.FootOnLanding, ["head_on_its_landing"] = p.HeadOnLanding,
            };
            return Rest(p.BaseZ, p.TopZ, all);
        }

        /// <summary>The flight read from its treads (<see cref="_treads"/>, <see cref="_back"/>) on: its foot and head,
        /// nosings, sides, handrails and overhead.</summary>
        private JsonObject Rest(double baseZ, double topZ, string[] all)
        {
            _headZ = topZ;                                  // until the floor at the head is read: the line's top
            // a sketched stair's own geometry is its stringers too (one element): the reading below sets the run's own
            // faces aside, so each is judged here first (SketchedOwn)
            if (stair.Sketched && SketchedOwn() is { } own)
            {
                OutAll(own, all);
                return _flight;
            }
            // a stringer of its own housing the treads: each tread's end on that side its inner face (review round 4)
            if (_housedRight is not null || _housedLeft is not null)
            {
                _ev["housed_by_its_stringers"] = new JsonArray(_housedRight is { } hr ? $"right {In(hr - _treads.Min(x => x.Right))}" : "right none",
                                                               _housedLeft is { } hl ? $"left {In(_treads.Max(x => x.Left) - hl)}" : "left none");
                for (var i = 0; i < _treads.Count; i++)
                    _treads[i] = _treads[i] with { Right = Math.Max(_treads[i].Right, _housedRight ?? double.NegativeInfinity),
                                                   Left = Math.Min(_treads[i].Left, _housedLeft ?? double.PositiveInfinity) };
                if (_treads.Any(x => x.Right >= x.Left))
                {
                    OutAll("the sketched stair's own stringers leave its treads no width", all);
                    return _flight;
                }
            }
            _ev["run_base"] = baseZ;
            _ev["run_top"] = topZ;
            _ev["typed_riser"] = stair.ActualRiserHeight;
            _ev["typed_tread"] = stair.ActualTreadDepth;
            _ev["treads"] = new JsonArray(_treads.Select(x => (JsonNode)new JsonArray(x.S, x.Right, x.Left, x.Z)).ToArray());
            _ev["back"] = _back;

            // a loaded link reaching the flight: what is in it (a floor, a beam) isn't read yet
            if (model.Interior!.Links.Where(l => l.Loaded && l.Box is not null && Reaches(l.Box!)).Select(l => l.Name).ToList()
                is { Count: > 0 } links)
            {
                OutAll("linked model " + string.Join(", ", links.Select(n => $"\"{n}\"")) +
                       " reaches over this flight, and what is in a link isn't read yet", all);
                return _flight;
            }
            if (run.Near is null)
            {
                OutAll("what is around the run couldn't be looked for", all);
                return _flight;
            }

            var first = _treads[0];
            var last = _treads[^1];
            var foot = Rect(first.S - Strip, first.S, first.Right, first.Left);
            var head = Rect(_back, _back + Strip, last.Right, last.Left);
            // the first riser and the last are measured as drawn, to the floor in front and the floor at the head (R318.7.5.1:
            // "measured vertically between leading edges of the adjacent treads"), not to the run's own base and top: a
            // floor standing off the run (level heights that don't divide evenly, a finish) makes that riser taller or
            // shorter than the run's, and the checker sees it (Ben, 2026-11-20, Q1). Each is read only where it is exact:
            // a floor found whole there, below the first tread or above the last, and at the head nothing of the run's
            // own standing above it (a riser board proud of the floor would be the real top nosing, unread)
            double? bottom = null, headZ = null;
            var landing = Rect(first.S - Landing, first.S, first.Right, first.Left);
            // a sketched stair's run starting or ending on its own landing: that landing's top, shown by its own geometry
            // (SketchFlights), is one of the tops read there with the floors round it (TopAt)
            string? footWhy = null;
            if (TopAt(foot, baseZ, out footWhy, landing: landing, ownLanding: plan is { FootOnLanding: true } ? baseZ : null) is { } fz)
            {
                _ev["foot"] = fz;
                if (fz >= first.Z - Sixteenth)
                    Out("bottom_elevation", footWhy = $"the floor in front of its first riser is {In(fz - first.Z)} from its first tread: no riser there to measure");
                else if (FootProblem(landing, fz) is { } atFoot)
                    Out("bottom_elevation", footWhy = atFoot);
                else
                    bottom = fz;
            }
            else
                Out("bottom_elevation", footWhy!);
            if (bottom is { } b)
                _flight["bottom_elevation"] = b;
            _bottom = bottom;

            string? headWhy = null;
            if (TopAt(head, topZ, out headWhy, ownLanding: plan is { HeadOnLanding: true } ? topZ : null) is { } hz)
            {
                _ev["head"] = hz;
                if (hz <= last.Z + Sixteenth)
                    headWhy = $"the floor at its head is {In(hz - last.Z)} from its top tread: no riser there to measure";
                else if (RunAbove(hz) is { } above)
                    headWhy = above;
                else if (ReachesBack(hz, out var edge) is { } reachesBack)
                    headWhy = reachesBack;
                else
                {
                    if (edge is { } e)
                    {
                        // the top nosing is the floor's front edge reaching back over the last tread: the flight ends
                        // there, and the floor from that edge back past the riser line is the one floor read at the head,
                        // nothing standing on it higher (review round 1 of the first-flights PR: a kerb on the strip the
                        // landing reaches back over was read by nothing)
                        var ez = TopAt(Rect(e, _back + Strip, last.Right, last.Left), topZ, out var edgeWhy);
                        if (ez is not { } z || Math.Abs(z - hz) > Sixteenth)
                            headWhy = "the floor at its head reaches back over the last tread, and from its edge back past the riser line " +
                                      (edgeWhy ?? $"its top is {In(ez!.Value - hz)} from the floor's");
                        else
                        {
                            headZ = hz;
                            _ev["head_nosing"] = e;
                            _ev["head_reaches_back"] = _back - e;
                            _back = e;
                        }
                    }
                    else
                        headZ = hz;
                }
            }
            if (headZ is { } h)
                _headZ = h;
            if (NosingsProblem(bottom, headZ, headWhy, footWhy, baseZ, topZ) is { } nosingsWhy)
                OutAll(nosingsWhy, "nosings", "spiral");     // with no nosings the shape isn't measured: no spiral either
            else
            {
                _flight["spiral"] = false;                  // a Straight run, its treads read straight and rectangular
                var nosings = new JsonArray();
                foreach (var x in _treads)
                    nosings.Add(new JsonArray(Point3(x.S, x.Right, x.Z), Point3(x.S, x.Left, x.Z)));
                nosings.Add(new JsonArray(Point3(_back, last.Right, _headZ), Point3(_back, last.Left, _headZ)));
                _flight["nosings"] = nosings;
            }

            var sides = Sides(out var sidesWhy);
            if (sides is not null)
            {
                _flight["sides"] = sides;
                use.BesideWall.UnionWith(_accepted.Keys);
            }
            else
                Out("sides", sidesWhy!);
            use.Refused.UnionWith(_refused);
            use.Refused.UnionWith(_open);
            if (sides is null)
                use.Refused.UnionWith(_accepted.Keys);              // not read beside a wall after all: never a handrail only
            if (Handrails(sides is not null, out var railsWhy) is { } rails)
                _flight["handrails"] = rails;
            else
                Out("handrails", railsWhy!);
            if (Overhead(out var overWhy) is { } over)
                _flight["overhead"] = over;
            else
                Out("overhead", overWhy!);
            _ev["handrails_beside_walls"] = new JsonArray(_accepted.Select(p => (JsonNode)$"{p.Key} ({p.Value})").ToArray());
            _ev["railings_refused"] = new JsonArray(_refused.Select(x => (JsonNode)x).ToArray());
            return _flight;
        }

        // ---- the railings beside it (step 5) ------------------------------------------------------------------

        /// <summary>Whether a railing element in a side's band is this stair's handrail on that side: a railing on this
        /// stair, every part read exactly, and of it, over the flight's plan on that side (from the other side's tread
        /// ends to the wall face, 1/16 in to spare, or with no wall, to this side's tread ends: <see cref="RailRegion"/>),
        /// every point between the flight's middle and there, none higher over the line of nosings than a handrail may
        /// be (38 in), and something of it there. Then it is inside the width at the handrail and never narrows the
        /// width above it. What of it lies beyond the flight's plan (a railing Revit runs round a U stair's landing and
        /// up the next flight, or along its well past the tread ends) is no part of this flight's width or headroom.
        /// Remembered per railing; a railing not so is refused. With no wall (<paramref name="wallA"/> null) it is the
        /// handrail along an open side (a U stair's inner railing): never a railing beside a wall, so the guards stay
        /// unread while it stands there (<see cref="_open"/>).</summary>
        private bool HandrailBeside(NearbyElement e, string side, int sign, double? wallA, double mid)
        {
            if (!_railingOf.TryGetValue(e.UniqueId, out var r))
                return false;
            if (_accepted.TryGetValue(r.UniqueId, out var was))
                return was == side;
            if (_refused.Contains(r.UniqueId))
                return false;
            var (a0, a1) = RailRegion(sign, wallA);
            var pts = OnStair(stair, r) && ExactPoints(r) is not null ? InPlan(r.Parts, a0, a1) : null;
            var ok = pts is { Count: > 0 } && pts.All(q => sign * (q.Y - mid) >= 0
                                                          && q.Z <= Line(Math.Clamp(q.X, _treads[0].S, _back)) + HandrailHigh + Sixteenth);
            // the trial's record of each railing judged: how high over the nosings and how near the middle it comes
            if (pts is { Count: > 0 })
                (_ev["railings_judged"] ??= new JsonObject())![r.UniqueId] =
                    $"{side}: up to {In(pts.Max(q => q.Z - Line(Math.Clamp(q.X, _treads[0].S, _back))))} over the nosings, " +
                    $"{In(pts.Min(q => sign * (q.Y - mid)))} from the middle toward its side";
            // and nothing of it that isn't sent as a handrail (a top rail marked No, a newel post, a baluster) stands
            // farther toward the middle than the innermost handrail edge sent: the width at the handrail is read from
            // those edges alone (review round 1: a top rail marked No read the width at the handrail 36 in, drawn 32.5).
            // With nothing sent as a handrail, the railing narrows a width nothing says: refused. A top rail whose mark
            // is unset is the exception below: no handrail is sent at all, so no width at the handrail is read
            if (ok)
            {
                var top = Marks.YesNo(r.TypeMarks.TryGetValue(Marks.TopRailIsHandrail.Guid, out var v) ? v : null);
                bool Sent(RailingPart p) => p.Kind == RailingPartKind.Handrail || (p.Kind == RailingPartKind.TopRail && top is true);
                var sent = InPlan(r.Parts.Where(Sent), a0, a1)!.Select(q => q.Y).ToList();
                var rest = InPlan(r.Parts.Where(p => !Sent(p)), a0, a1)!.Select(q => q.Y).ToList();
                // its type's Top rail is handrail not set: the railing is still wholly at or under handrail height over
                // the flight, so never narrows the width above it, and the side is read; which of it is a handrail isn't
                // stated, so the flight's handrails aren't sent (Handrails)
                if (top is null && r.Parts.Any(p => p.Kind == RailingPartKind.TopRail && p.Solids is { Count: > 0 }))
                    ok = true;
                else if (sent.Count == 0)
                    ok = false;
                else
                {
                    var inner = sign > 0 ? sent.Min() : sent.Max();
                    ok = rest.All(a => sign * (a - inner) >= -1e-9);
                }
            }
            if (ok)
            {
                _accepted[r.UniqueId] = side;
                _regions[r.UniqueId] = (a0, a1);
                // on an open side, or with any of it beyond the flight's plan (round a landing whose open edge it may
                // guard, across the stair off the flight): this flight's handrail all the same, but never a railing
                // beside a wall for the guards (review round 1: a landing guard on the stair's railing went unread)
                if (wallA is null || ExactPoints(r)!.Select(_t.Apply).Select(p => Local(new P2(p.X, p.Y)))
                        .Any(q => q.X < _treads[0].S - Sixteenth || q.X > _back + Sixteenth || q.Y < a0 - Sixteenth || q.Y > a1 + Sixteenth))
                    _open.Add(r.UniqueId);
            }
            else
                _refused.Add(r.UniqueId);
            return ok;
        }

        // each railing read as a handrail: the part of the flight's plan across the run its handrail is read over
        private readonly Dictionary<string, (double A0, double A1)> _regions = new(StringComparer.Ordinal);

        /// <summary>Across the run, the part of the flight's plan a railing on one side is judged over: from the other
        /// side's tread ends to this side's wall face (1/16 in to spare), or with no wall to its own tread ends.</summary>
        private (double A0, double A1) RailRegion(int sign, double? wallA)
        {
            double lo = _treads.Min(x => x.Right), hi = _treads.Max(x => x.Left);
            return sign > 0 ? (lo - Sixteenth, (wallA ?? hi) + Sixteenth) : ((wallA ?? lo) - Sixteenth, hi + Sixteenth);
        }

        /// <summary>The parts' points over the flight's plan from its first nosing to its top one and from
        /// <paramref name="a0"/> to <paramref name="a1"/> across it, in the flight's frame (s, a, height): each face
        /// clipped to that plan exactly (a flat face's part there at its corners, its plane's height at each; an upright
        /// face's piece of plan clipped, its outline up the run cut to that piece, the highest and lowest there). Every
        /// face is flat with straight edges (<see cref="ExactPoints"/>). Null when a face can't be clipped.</summary>
        private List<Xyz>? InPlan(IEnumerable<RailingPart> parts, double a0, double a1)
        {
            double s0 = _treads[0].S, s1 = _back;
            var rect = Rect(s0, s1, a0, a1);
            var got = new List<Xyz>();
            foreach (var f in parts.SelectMany(p => p.Solids ?? []).SelectMany(x => x))
            {
                var pts = f.Points.Select(_t.Apply).ToList();
                if (pts.Count == 0 || f.Loops.Count == 0)
                    continue;
                var n = TurnedNormal(f.Normal);
                if (Math.Abs(n.Z) <= 1e-9)
                {
                    var plan = pts.Select(q => Local(new P2(q.X, q.Y))).ToList();
                    var p0 = plan.MinBy(q => q.X * 1e6 + q.Y)!;
                    var far = plan.MaxBy(q => (q.X - p0.X) * (q.X - p0.X) + (q.Y - p0.Y) * (q.Y - p0.Y))!;
                    if (Math.Abs(far.X - p0.X) < 1e-9)
                    {
                        // square across the run: in the plan where its piece is, at every height it has
                        if (p0.X < s0 || p0.X > s1 || Math.Max(p0.Y, far.Y) < a0 || Math.Min(p0.Y, far.Y) > a1)
                            continue;
                        double ya = Math.Clamp(Math.Min(p0.Y, far.Y), a0, a1), yb = Math.Clamp(Math.Max(p0.Y, far.Y), a0, a1);
                        foreach (var z in new[] { pts.Min(q => q.Z), pts.Max(q => q.Z) })
                        {
                            got.Add(new Xyz(p0.X, ya, z));
                            got.Add(new Xyz(p0.X, yb, z));
                        }
                        continue;
                    }
                    if (Clip(p0, far, s0, s1, a0, a1) is not { } seg)
                        continue;
                    double A(double at) => p0.Y + (at - p0.X) / (far.X - p0.X) * (far.Y - p0.Y);
                    var szLoops = f.Loops.Select(l => l.Select(c => _t.Apply(c.Start)).Select(q => new P2(S(new P2(q.X, q.Y)), q.Z)).ToList()).ToList();
                    var sz = Outline(szLoops);
                    double zLo = pts.Min(q => q.Z) - 1, zHi = pts.Max(q => q.Z) + 1;
                    var cut = PlanGeometry.Clean(sz) is { } clean && PlanGeometry.IsSimple(clean)
                        ? PlanGeometry.Overlap(clean, Rect(Math.Min(seg.Sa, seg.Sb), Math.Max(seg.Sa, seg.Sb), zLo, zHi)) : null;
                    if (cut is null || cut.Count == 0)
                    {
                        // a face with no area up the run in that piece, or an outline up the run that isn't simple: its
                        // ends there, at its least and greatest heights anywhere (only ever reaching higher than it does)
                        foreach (var at in new[] { seg.Sa, seg.Sb })
                            foreach (var z in new[] { pts.Min(q => q.Z), pts.Max(q => q.Z) })
                                got.Add(new Xyz(at, A(at), z));
                        continue;
                    }
                    foreach (var q in cut.SelectMany(c => c))
                        got.Add(new Xyz(q.X, A(q.X), q.Y));
                    continue;
                }
                var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                var over = PlanGeometry.Over(rect, loops);          // every region, less its holes
                if (over is null)
                    return null;
                var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                var q0 = Local(new P2(pts[0].X, pts[0].Y));
                foreach (var q in over.SelectMany(c => c))
                    got.Add(new Xyz(q.X, q.Y, pts[0].Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z));
            }
            return got;
        }

        /// <summary>A railing on this stair read exactly whose every point is at or under handrail height (38 in) over the
        /// line of nosings: whatever side it stands on, it is no part of the headroom.</summary>
        private bool LowRailing(RailingRecord r) =>
            OnStair(stair, r) && ExactPoints(r) is { Count: > 0 } pts && pts.Select(_t.Apply).All(p =>
                p.Z <= Line(Math.Clamp(Local(new P2(p.X, p.Y)).X, _treads[0].S, _back)) + HandrailHigh + Sixteenth);

        private void RefuseRailing(NearbyElement e)
        {
            if (_railingOf.TryGetValue(e.UniqueId, out var r))
                _refused.Add(r.UniqueId);
        }

        /// <summary>The flight's handrails: the handrails (and, where the railing's type is marked so, the top rail) of
        /// each railing read as its handrail on a side, each as the plan line of its edge nearest the flight's middle over
        /// the flight's plan, from its first point along the run to its last there. Sent only on the architect's tick that every guard and
        /// handrail is drawn as a railing, and with the flight's sides read; with none, an empty list. Null with why.</summary>
        private JsonArray? Handrails(bool sidesRead, out string? why)
        {
            why = null;
            if (MarkReading.AllGuards(model) is not true)
            {
                why = $"{Marks.AllGuards.Name} is {(MarkReading.AllGuards(model) is false ? "No" : "not set")} on Project " +
                      "Information: until it says Yes, a handrail drawn as something else (a wall sweep) would be missed";
                return null;
            }
            if (model.Interior!.Railings is null)
            {
                why = "the railings couldn't be read";
                return null;
            }
            if (!sidesRead)
            {
                why = "its sides weren't read, so the railings beside it aren't read as its handrails";
                return null;
            }
            var rails = new JsonArray();
            foreach (var (uid, side) in _accepted.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var r = _railingOf[uid];
                var top = Marks.YesNo(r.TypeMarks.TryGetValue(Marks.TopRailIsHandrail.Guid, out var v) ? v : null);
                if (top is null && r.Parts.Any(p => p.Kind == RailingPartKind.TopRail && p.Solids is { Count: > 0 }))
                {
                    why = $"{Marks.TopRailIsHandrail.Name} isn't set on the type of railing \"{r.Name ?? r.UniqueId}\": whether its top rail is a handrail isn't stated";
                    return null;
                }
                var (a0, a1) = _regions[uid];
                foreach (var p in r.Parts.Where(p => p.Kind == RailingPartKind.Handrail || (p.Kind == RailingPartKind.TopRail && top is true)))
                {
                    // its edge over the flight's plan on its side alone (a railing run round the landing and up the next
                    // flight is that flight's handrail there, never this one's)
                    var pts = InPlan([p], a0, a1)!.Select(q => new P2(q.X, q.Y)).ToList();
                    if (pts.Count == 0)
                        continue;
                    var inner = side == "left" ? pts.Min(q => q.Y) : pts.Max(q => q.Y);
                    rails.Add(new JsonObject
                    {
                        ["side"] = side,
                        ["inner_edge"] = new JsonArray(XY(pts.Min(q => q.X), inner), XY(pts.Max(q => q.X), inner)),
                    });
                }
            }
            return rails;
        }

        private JsonArray Point3(double s, double a, double z)
        {
            var xy = XY(s, a);
            return new JsonArray(xy[0]!.GetValue<double>(), xy[1]!.GetValue<double>(), z);
        }

        /// <summary>Why the floor in front of the first riser isn't one landing a landing's depth deep (null when it
        /// is): over <paramref name="landing"/> (36 in in front of the first nosing, the flight's width: Gordium's reading
        /// takes the depth from the nosing, the farther, so a landing just 36 in from the riser may be refused, never
        /// passed short) the floor's flat
        /// tops at <paramref name="fz"/> must cover it all (a drop there, a step down 2 ft out, is a riser the flight
        /// doesn't count), and nothing whatever its category (furniture, casework, specialty equipment, a generic model
        /// drawn as a step) may stand on it from 1/16 in to a foot over it (a step on it is a riser the flight doesn't
        /// count; what is higher is overhead, read as the stretch past the bottom riser's headroom). This stair's own run
        /// and railings (a handrail's extension past the bottom riser, a newel), and doors and windows (a leaf drawn open
        /// over it is no step), don't count; an element whose geometry wasn't read counts by its box, or, with none,
        /// refuses.</summary>
        private string? FootProblem(List<P2> landing, double fz)
        {
            const double Edge = 1.0 / 16 / 12;
            // what stands on it: anything over (s0, s1) x (a0, a1) from 1/16 in over the floor up to a foot, taken 1/16 in
            // in from its sides and from the riser (a wall's face on the side line, the riser's own line)
            double s0 = landing.Min(p => p.X) + Edge, s1 = landing.Max(p => p.X) - Edge;
            double a0 = landing.Min(p => p.Y) + Edge, a1 = landing.Max(p => p.Y) - Edge;
            double z0 = fz + Sixteenth, z1 = fz + InteriorReader.SlabBand;
            var inset = Rect(s0, s1, a0, a1);
            bool Within(double ps0, double ps1, double pa0, double pa1, double pz0, double pz1) =>
                ps0 < s1 && ps1 > s0 && pa0 < a1 && pa1 > a0 && pz0 < z1 && pz1 > z0;
            var tops = new List<List<List<P2>>>();
            foreach (var e in run.Near!)
            {
                if (!InDesign(e) || Own(e) || OwnStairNothingOfItsOwn(e)
                    || e.BuiltInCategory is "OST_Rooms" or "OST_RoomSeparationLines" or "OST_Doors" or "OST_Windows")
                    continue;
                if (_railingOf.TryGetValue(e.UniqueId, out var rail) && OnStair(stair, rail))
                    continue;                                       // this stair's railing: its extension, its newel
                if (e.GeometryFailed || e.Faces is null)
                {
                    if (e.Box is { } box)
                    {
                        var h = Hull(box);
                        if (Within(h.S0, h.S1, h.A0, h.A1, h.Z0, h.Z1))
                            return $"the geometry of {Named(e)} in front of its first riser couldn't be read";
                    }
                    else if (e.GeometryFailed)
                        return $"the geometry of {Named(e)} near its first riser couldn't be read, and where it stands isn't known";
                    continue;
                }
                // a body spanning the band with no face of its own in it (review round 2: a block filling the whole
                // landing, more than a foot high: its top above the band, its bottom on the floor, its sides on the
                // landing's edges): a top over the landing above the band over a bottom under it at or below the floor
                var above = new List<List<List<P2>>>();
                var below = new List<List<List<P2>>>();
                foreach (var f in e.Faces)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0)
                        continue;
                    var loc = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                    // a curved face, or one with a curved edge, by its element's box too (its bulge is among no point)
                    var curved = !f.Planar || f.Loops.Any(l => l.Any(c => !c.IsLine));
                    if (Within(loc.Min(p => p.X), loc.Max(p => p.X), loc.Min(p => p.Y), loc.Max(p => p.Y), pts.Min(p => p.Z), pts.Max(p => p.Z))
                        || (curved && e.Box is { } cb && Hull(cb) is var ch && Within(ch.S0, ch.S1, ch.A0, ch.A1, ch.Z0, ch.Z1)))
                        return $"{Named(e)} stands on the floor in front of its first riser, within a landing's depth (36 in): " +
                               "a step there, or anything standing on it, may be a riser the flight doesn't count";
                    var n = TurnedNormal(f.Normal);
                    if (!curved && Math.Abs(n.Z) > 1e-9 && f.Loops.Count > 0)
                    {
                        var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                        // within the same 1/16 in margins as above (review round 3: a wall face a hair inside the side
                        // line, its top and bottom meeting in a sliver of the landing, isn't on it)
                        var over = PlanGeometry.Over(inset, loops);          // every region, less its holes
                        if (over is null)
                            return $"a face of {Named(e)} in front of its first riser isn't a simple outline";
                        if (over.Count > 0)
                        {
                            var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                            var q0 = Local(new P2(pts[0].X, pts[0].Y));
                            var zs = over.SelectMany(q => q).Select(q => pts[0].Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z).ToList();
                            if (n.Z > 0 && zs.Min() >= z1)
                                above.Add(over);
                            else if (n.Z < 0 && zs.Max() <= z0)
                                below.Add(over);
                        }
                    }
                    // the floor's flat tops at its height (within 1/16 in), for the drop
                    // (review round 4 and its skeptic: a floor's category only, never furniture, casework, a mass or a
                    // part, nor an element divided into parts, whose excluded part leaves a hole its own faces don't show)
                    if (!curved && TurnedNormal(f.Normal).Z > 1 - 1e-9 && f.Loops.Count > 0 && pts.All(p => Math.Abs(p.Z - fz) <= Sixteenth)
                        && LandingFloor.Contains(e.BuiltInCategory) && !e.HasParts)
                        tops.Add(f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList());
                }
                if (above.Any(u => below.Any(d => u.Any(pu => d.Any(pd => PlanGeometry.OverlapArea(pu, pd) is not (null or <= 1e-9))))))
                    return $"{Named(e)} stands on the floor in front of its first riser, within a landing's depth (36 in), from the floor " +
                           "to more than a foot up: a step there may be a riser the flight doesn't count";
            }
            // a sketched stair's own geometry is one element's, never in what is round it: anything of it standing on the
            // floor in front of the first riser, from 1/16 in over it up to a foot, is a step or something on it, as anything
            // round it is (review round 1: a run on a floor too); and for a run starting on its own landing, that landing's
            // flat tops at the foot's height are the floor there
            if (plan is not null)
                foreach (var f in run.Faces!)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0)
                        continue;
                    var loc = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                    if (Within(loc.Min(p => p.X), loc.Max(p => p.X), loc.Min(p => p.Y), loc.Max(p => p.Y), pts.Min(p => p.Z), pts.Max(p => p.Z)))
                        return "the stair's own geometry stands on its landing in front of its first riser, within a landing's depth (36 in): " +
                               "a step there, or anything standing on it, may be a riser the flight doesn't count";
                    if (plan.FootOnLanding && f.Planar && f.Loops.Count > 0 && f.Loops.All(l => l.All(c => c.IsLine)) && TurnedNormal(f.Normal).Z > 1 - 1e-9
                        && pts.All(p => Math.Abs(p.Z - fz) <= Sixteenth))
                        tops.Add(f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList());
                }
            // the floor at its height over the whole landing: whatever of it is left uncovered is a drop, an edge or an opening
            // within the 1/16 in margins (review round 4: a floor stopping at a wall's face a hair inside the side line)
            if (PlanGeometry.Triangulate(inset) is not { } tris)
                return "the landing in front of its first riser couldn't be worked out";
            var left = tris.Select(t => t.ToList()).ToList();
            foreach (var loops in tops)
            {
                if (PlanGeometry.Subtract(left, loops[0]) is not { } next)
                    return "a floor top in front of its first riser isn't a simple outline";
                foreach (var hole in loops.Skip(1))                 // a hole in the top is still open
                    foreach (var piece in left)
                    {
                        if (PlanGeometry.Overlap(piece, hole) is not { } inHole)
                            return "a floor top in front of its first riser isn't a simple outline";
                        next.AddRange(inHole);
                    }
                left = next;
            }
            var open = left.Sum(PlanGeometry.Area);
            if (open > PlanGeometry.Area(inset) * 1e-6)
            {
                var nearest = _treads[0].S - left.SelectMany(q => q).Max(q => q.X);
                return $"the floor in front of its first riser isn't at its height for a landing's depth (36 in): {open * 144:0.#} sq in of it, " +
                       $"from {In(nearest)} out, is lower, an edge or an opening (a drop there is a riser the flight doesn't count)";
            }
            return null;
        }

        /// <summary>The loops (an outer loop, then its holes) cover the whole of <paramref name="strip"/>.</summary>
        private static bool Covers(List<P2> strip, List<List<P2>> loops)
        {
            var area = PlanGeometry.Area(strip);
            return PlanGeometry.OverlapArea(strip, loops[0]) is { } a && a >= area * (1 - 1e-9)
                   && loops.Skip(1).All(hole => PlanGeometry.OverlapArea(strip, hole) is { } ha && ha <= area * 1e-9);
        }

        private List<P2> Rect(double s0, double s1, double a0, double a1) => [new(s0, a0), new(s1, a0), new(s1, a1), new(s0, a1)];

        private bool Reaches(RevitBox box)
        {
            var (s0, s1, a0, a1, _, _) = Hull(box);
            // the landing in front of its first riser too (review round 1 of the foot's landing PR: a linked model
            // over the landing alone, a platform in it, was neither refused nor read)
            return s0 < _back + Strip && s1 > _treads[0].S - Landing && a0 < _treads.Max(x => x.Left) && a1 > _treads.Min(x => x.Right);
        }

        /// <summary>A box's extent in the flight's frame (s, a) and in height, from its 8 corners: only ever bigger
        /// than what it holds.</summary>
        private (double S0, double S1, double A0, double A1, double Z0, double Z1) Hull(RevitBox box)
        {
            var t = box.Transform is { } own ? _t.After(own) : _t;
            var pts = new List<Xyz>();
            foreach (var x in new[] { box.Min.X, box.Max.X })
                foreach (var y in new[] { box.Min.Y, box.Max.Y })
                    foreach (var z in new[] { box.Min.Z, box.Max.Z })
                        pts.Add(t.Apply(new Xyz(x, y, z)));
            var local = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
            return (local.Min(p => p.X), local.Max(p => p.X), local.Min(p => p.Y), local.Max(p => p.Y), pts.Min(p => p.Z), pts.Max(p => p.Z));
        }

        // ---- a sketched stair's own geometry beside its treads ------------------------------------------------

        /// <summary>A sketched stair's own geometry is one element's: its treads and risers, its stringers, its landings
        /// and its other runs (a component run's stringers are supports of their own). The reading below sets the run's
        /// own faces aside, so each is judged here first, where it could matter to this flight:
        /// <list type="bullet">
        /// <item>over the flight's treads (from the first nosing to the riser line at the head, between the tread ends,
        /// 1/16 in in from each), every face lies under the line of nosings (1/16 in): nothing of the stair's own stands in
        /// its width or headroom; and none stands on a tread (<see cref="OverWalked"/>) but within a stringer's 1 1/2 in of
        /// the tread ends (a stringer housing the treads);</item>
        /// <item>over the treads' width in front of the first nosing as far as the headroom past the bottom riser can reach
        /// (<see cref="InFront"/>), nothing stands higher than the first tread (what of it stands on the floor there is
        /// judged with that floor: <see cref="FootProblem"/>); within the head strip past the riser line, nothing higher
        /// than the head;</item>
        /// <item>beside the treads (within 6 in of their ends, along the flight), a face rises at most to a handrail's lowest
        /// (34 in) over the nosings, as a support may (it can't narrow the width above it, and the sides read the walls
        /// beyond it; the measuring code allows a side 1 1/2 in off the tread ends at most); higher, that side isn't read
        /// (<see cref="_ownBesideHigh"/>).</item>
        /// </list>
        /// A flat face with straight edges is judged exactly (<see cref="OverLine"/>). A curved one (a rounded nosing and its
        /// returns, a landing's rounded edge) is let be where none of its points stands over the walking surface under it
        /// (<see cref="Walked"/>: the tread there, the head past the riser line); beside the treads, by its points with an
        /// inch to spare; anywhere else over the treads it refuses. Null when so; else why, and nothing of the flight is
        /// read.</summary>
        private string? SketchedOwn()
        {
            double lo = _treads.Min(x => x.Right), hi = _treads.Max(x => x.Left);
            double first = _treads[0].S;
            foreach (var f in run.Faces!)
            {
                var pts = f.Points.Select(_t.Apply).ToList();
                if (pts.Count == 0)
                    continue;
                var local = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                double s0 = local.Min(p => p.X), s1 = local.Max(p => p.X), a0 = local.Min(p => p.Y), a1 = local.Max(p => p.Y);
                double z1 = pts.Max(p => p.Z);
                var exact = OverLine(f);
                // a curved face no point of which stands over the walking surface under it (the tread there, the head past
                // the riser line): a rounded nosing and its returns, a landing's rounded edge (Linwood's and Auburn's, Revit
                // 2027.4), under the treads' tops and so under the line of nosings and out of the width over them
                if (exact is null && pts.All(q => q.Z <= Walked(Local(new P2(q.X, q.Y)).X) + Sixteenth))
                    continue;
                if (a1 <= lo + Sixteenth || a0 >= hi - Sixteenth)
                {
                    // beside the treads: within the side band along the flight, a stringer judged as a support beside it
                    var near = a0 >= hi - Sixteenth ? a0 < hi + SideReach : a1 > lo - SideReach;
                    if (!near || s1 <= first || s0 >= _back)
                        continue;
                    // a curved one by its points, an inch to spare (its bulge between them: a rounding, never an inch)
                    var beside = exact ?? pts.Max(q => q.Z - Line(Math.Clamp(Local(new P2(q.X, q.Y)).X, first, _back))) + Inch;
                    if (beside > HandrailLow + Sixteenth)
                        _ownBesideHigh.Add(a0 >= hi - Sixteenth ? "left" : "right");
                    continue;
                }
                if (s1 <= first - Sixteenth)
                {
                    // as far in front as the headroom past the bottom riser can reach (review rounds 1 and 2: farther than a
                    // landing's depth; a floor at the foot is read within a foot of the run's base), nothing of it over the
                    // treads' width stands higher than the first tread
                    if (s1 > first - InFront() && z1 > _treads[0].Z + Sixteenth)
                        return "the sketched stair's own geometry stands in front of its first riser higher than its first tread: what it is isn't read";
                    continue;
                }
                if (s0 >= _back + Sixteenth)
                {
                    if (s0 < _back + Strip && z1 > _headZ + Sixteenth)
                        return "the sketched stair's own geometry stands past its last riser higher than its head: what it is isn't read";
                    continue;
                }
                if (exact is not { } over)
                {
                    _ev["own_face_refused"] = $"curved: s {s0 - first:0.####} to {s1 - first:0.####} ft from the first nosing, a {a0 - lo:0.####} to " +
                                              $"{a1 - lo:0.####} from the right tread ends, z {pts.Min(q => q.Z) - _treads[0].Z:0.####} to {z1 - _treads[0].Z:0.####} from the first tread";
                    return "a curved face of the sketched stair's own geometry stands over its treads (not a rounded nosing), which isn't read exactly";
                }
                if (over > Sixteenth)
                    return $"the sketched stair's own geometry rises {In(over)} over its line of nosings over its treads " +
                           "(a stringer or rail sketched with it standing in its width): its width and headroom aren't read";
                // and nothing of it stands on a tread (a block or step sketched with it, a component run's extra tread top:
                // review round 3), but wholly within a stringer's 1 1/2 in of one of the treads' ends (a stringer housing the
                // treads under the line: Linwood's 3/4 in carriages, Revit 2027.4), whose inner face is then that side's tread
                // end (the width at the treads is read to it: review round 4)
                if (OverWalked(f) > Sixteenth)
                {
                    if (a1 <= lo + StringerIn + Sixteenth)
                        _housedRight = Math.Max(_housedRight ?? lo, a1);
                    else if (a0 >= hi - StringerIn - Sixteenth)
                        _housedLeft = Math.Min(_housedLeft ?? hi, a0);
                    else
                        return "the sketched stair's own geometry stands on its treads (a block or step sketched with it): its treads aren't read";
                }
            }
            return null;
        }

        /// <summary>The inner face of a stringer of the stair's own housing the treads on the right and on the left (its
        /// greatest and least a over a tread, <see cref="SketchedOwn"/>), or null: each tread's end on that side is pulled
        /// in to it before anything else is read (the width at the treads is to the stringer, not the sketch's ends).</summary>
        private double? _housedRight;

        /// <inheritdoc cref="_housedRight"/>
        private double? _housedLeft;

        /// <summary>The most a flat, straight-edged face rises over the walking surface under it (<see cref="Walked"/>: a
        /// step 1/16 in ahead of each nosing and of the riser line): at its corners and just before each step where its edges
        /// cross it (between, the surface is flat and the face's height linear): exact.</summary>
        private double OverWalked(SurfaceRecord f)
        {
            // the surface steps up 1/16 in ahead of each nosing and of the riser line (the reader's tolerance, as Walked and
            // FrontOf have it: review round 4), a point exactly there on the lower step (OnStep: review round 5)
            var cuts = _treads.Select(x => x.S - Sixteenth).Append(_back - Sixteenth).ToList();
            var worst = double.NegativeInfinity;
            foreach (var loop in f.Loops)
            {
                var pts = loop.Select(c => _t.Apply(c.Start)).ToList();
                for (var i = 0; i < pts.Count; i++)
                {
                    Xyz p = pts[i], q = pts[(i + 1) % pts.Count];
                    double sp = S(new P2(p.X, p.Y)), sq = S(new P2(q.X, q.Y));
                    // a corner on a step is over the lower tread (verify pass of round 4; OnStep, review round 5)
                    worst = Math.Max(worst, p.Z - Walked(sp));
                    foreach (var cut in cuts)
                        if ((cut - sp) * (cut - sq) < 0)
                            worst = Math.Max(worst, p.Z + (cut - sp) / (sq - sp) * (q.Z - p.Z) - Walked(cut));
                }
            }
            return worst;
        }

        /// <summary>How far in front of the first nosing the stair's own geometry is judged (<see cref="SketchedOwn"/>): the
        /// farthest the headroom past the bottom riser can reach (<see cref="PastBottom"/>: the deepest tread, or where the
        /// line of nosings carried down at its first slope meets a floor at the foot, read within a foot under the run's
        /// base), a landing's depth at least; with the line not rising, or one tread, everywhere.</summary>
        private double InFront()
        {
            // a flight of one tread takes its first slope to the head, not yet read (it may lower it): everywhere (review
            // round 3)
            if (_treads.Count < 2 || FirstSlope() is not { } slope)
                return double.PositiveInfinity;
            var ss = _treads.Select(x => x.S).Append(_back).ToList();
            var deepest = ss.Zip(ss.Skip(1), (a, b) => b - a).Max();
            var rise = (_treads.Count > 1 ? _treads[1].Z : _headZ) - _treads[0].Z;     // a riser, the first slope's
            return Math.Max(Landing, Math.Max(deepest, (rise + InteriorReader.SlabBand) / slope)) + Inch;
        }

        /// <summary>The height of what is walked on at s along the flight: the tread whose nosing is the last at or before
        /// s, the head past the riser line, the first tread's before the first nosing (the highest of what is there); 1/16
        /// in to spare at each nosing and at the riser line, exactly 1/16 in ahead the lower step's (<see cref="OnStep"/>).</summary>
        private double Walked(double s)
        {
            if (OnStep(s, _back))
                return _headZ;
            var at = _treads[0].Z;
            foreach (var x in _treads)
                if (OnStep(s, x.S))                      // a nosing's tip on its line (1/16 in: the reader's tolerance)
                    at = x.Z;
            return at;
        }

        /// <summary>The sides on which a sketched stair's own geometry beside its treads rises higher than a handrail's
        /// lowest over the nosings (<see cref="SketchedOwn"/>): that side isn't read.</summary>
        private readonly HashSet<string> _ownBesideHigh = new(StringComparer.Ordinal);

        /// <summary>The most a flat, straight-edged face rises over the line of nosings (<see cref="Line"/>): at its
        /// corners and where its edges cross a nosing's place or the riser line. The line bends only there and the face
        /// is flat, so between them the difference is linear: exact. Null for any other face.</summary>
        private double? OverLine(SurfaceRecord f)
        {
            if (!f.Planar || f.Loops.Count == 0 || f.Loops.Any(l => l.Count == 0 || l.Any(c => !c.IsLine)))
                return null;
            var cuts = _treads.Select(x => x.S).Append(_back).ToList();
            var worst = double.NegativeInfinity;
            foreach (var loop in f.Loops)
            {
                var pts = loop.Select(c => _t.Apply(c.Start)).ToList();
                for (var i = 0; i < pts.Count; i++)
                {
                    Xyz p = pts[i], q = pts[(i + 1) % pts.Count];
                    double sp = S(new P2(p.X, p.Y)), sq = S(new P2(q.X, q.Y));
                    worst = Math.Max(worst, p.Z - Line(sp));
                    foreach (var cut in cuts)
                        if ((cut - sp) * (cut - sq) < 0)
                            worst = Math.Max(worst, p.Z + (cut - sp) / (sq - sp) * (q.Z - p.Z) - Line(cut));
                }
            }
            return worst;
        }


        // ---- the treads, from the run's own faces -------------------------------------------------------------

        /// <summary>Each tread's top, from the run's own upward flat faces (a face sitting under another of the run's
        /// own, a riser's top under its tread, is inside the run and set aside), grouped by height: its front edge is
        /// its nosing. Null when they read as straight rectangular treads, one per tread the run has; else why.</summary>
        private string? Treads(double topZ)
        {
            var faces = run.Faces!;
            if (faces.Any(f => !f.Planar))
                return "the run has a curved face (a rounded nosing, a curved tread), which isn't read exactly";
            var up = new List<(double Z, List<P2> Loop, List<Xyz> Pts)>();
            var down = new List<(double Z, List<P2> Loop)>();
            foreach (var f in faces)
            {
                var n = TurnedNormal(f.Normal);
                if (Math.Abs(n.Z) < 1 - 1e-6 || f.Loops.Count == 0)
                    continue;                                       // a riser, a side, a sloped soffit
                var pts = f.Points.Select(_t.Apply).ToList();
                if (pts.Count == 0)
                    continue;
                if (pts.Max(p => p.Z) - pts.Min(p => p.Z) > Sixteenth)
                    return "a tread's top slopes";
                var loop = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).First();
                if (n.Z > 0)
                    up.Add((pts.Average(p => p.Z), loop, pts));
                else
                    down.Add((pts.Average(p => p.Z), loop));
            }
            var tops = up.Where(u => !down.Any(dn => Math.Abs(dn.Z - u.Z) <= Sixteenth
                                                     && PlanGeometry.OverlapArea(u.Loop, dn.Loop) is { } o
                                                     && o >= PlanGeometry.Area(u.Loop) * (1 - 1e-9)))
                .OrderBy(u => u.Z).ToList();
            var groups = new List<List<(double Z, List<P2> Loop, List<Xyz> Pts)>>();
            foreach (var top in tops)
            {
                if (groups.Count > 0 && top.Z - groups[^1][0].Z <= Sixteenth)
                    groups[^1].Add(top);
                else
                    groups.Add([top]);
            }
            _ev["tread_faces"] = tops.Count;
            _ev["tread_groups"] = new JsonArray(groups.Select(g =>
            {
                var p = g.SelectMany(x => x.Loop).ToList();
                return (JsonNode)new JsonObject
                {
                    ["z"] = g[0].Z, ["s"] = new JsonArray(p.Min(q => q.X), p.Max(q => q.X)), ["a"] = new JsonArray(p.Min(q => q.Y), p.Max(q => q.Y)),
                    ["faces"] = g.Count,
                };
            }).ToArray());
            if (groups.Count == 0)
                return "no tread top was found in the run's geometry";
            // a run that ends with a riser has that riser board's own top face too (Revit 2027.4, trial step 4 runs 1
            // and 2: 16 tops for 15 treads, house 3 13 for 12; house 2's a sliver 1/2 in deep along the path at 12.5 to
            // 12.5417 ft, just past the last tread, 9.75 ft up: the run's top less the 3 in tread). It is the head's
            // edge, never a tread: its front edge is the last riser's line, the top nosing's place along the run.
            // Only when exactly one top too many, the top one, past the last tread, no deeper than a riser board
            // (RiserBoard), above the last tread and not above the run's top.
            double? headEdge = null;
            if (run.EndsWithRiser && run.TreadsNumber is { } treadCount && groups.Count == treadCount + 1 && groups.Count >= 2
                && groups[^1].SelectMany(x => x.Loop).ToList() is var riserTop
                && riserTop.Max(p => p.X) - riserTop.Min(p => p.X) <= RiserBoard
                && riserTop.Min(p => p.X) >= groups[^2].SelectMany(x => x.Loop).Max(p => p.X) - Sixteenth
                && groups[^1][0].Z > groups[^2][0].Z && groups[^1][0].Z <= topZ + Sixteenth)
            {
                headEdge = groups[^1].SelectMany(x => x.Loop).Min(p => p.X);
                _ev["head_riser_top"] = new JsonObject { ["z"] = groups[^1][0].Z, ["front"] = headEdge };
                groups.RemoveAt(groups.Count - 1);
            }
            if (run.TreadsNumber is not { } count || groups.Count != count)
                return $"its geometry has {groups.Count} tread tops, but the run says it has {run.TreadsNumber?.ToString(CultureInfo.InvariantCulture) ?? "no number of"} treads";
            foreach (var g in groups)
            {
                var pts = g.SelectMany(x => x.Loop).ToList();
                var front = pts.Min(p => p.X);
                var edge = pts.Where(p => p.X <= front + Sixteenth).ToList();
                double right = edge.Min(p => p.Y), left = edge.Max(p => p.Y);
                if (pts.Min(p => p.Y) < right - Sixteenth || pts.Max(p => p.Y) > left + Sixteenth)
                    return $"the tread at {In(g[0].Z - groups[0][0].Z)} over the first isn't a rectangle square to the run (a winder, a flared step)";
                _treads.Add((front, right, left, g.Average(x => x.Z)));
                _back = pts.Max(p => p.X);
            }
            if (headEdge is { } riserLine)
                _back = riserLine;                                  // the last riser's line, from the riser's own top
            for (var i = 1; i < _treads.Count; i++)
                if (_treads[i].S <= _treads[i - 1].S)
                    return "its treads don't move up the run as they rise";
            if (_back <= _treads[^1].S)
                return "its head isn't past its top tread";
            if (_treads.Any(x => x.Right >= x.Left))
                return "a tread has no width across the run";
            return null;
        }

        /// <summary>Why the nosings can't be sent (null when they can): the floor at the foot and at the head must be read,
        /// the run must begin and end with a riser, its counts must be its own, and the run's own risers (its base to its
        /// top through its treads) and every tread must agree with the stair's typed riser height and tread depth within
        /// 1/16 in: the cross-check that its geometry is read right. The risers sent are as drawn, the first from the
        /// floor in front of it and the last to the floor at the head, whatever the run's own base and top.</summary>
        private string? NosingsProblem(double? bottom, double? head, string? headWhy, string? footWhy, double baseZ, double topZ)
        {
            if (bottom is not { } b)
                return "the first riser can't be measured: " + (footWhy ?? "the floor in front of it wasn't read");
            if (head is not { } h)
                return headWhy is null ? "the floor at its head wasn't found"
                    : headWhy.StartsWith("the floor at its head", StringComparison.Ordinal) ? headWhy : "the floor at its head: " + headWhy;
            if (!run.BeginsWithRiser || !run.EndsWithRiser)
                return "a run that doesn't begin and end with a riser isn't read yet";
            if (run.RisersNumber != _treads.Count + 1)
                return $"its geometry has {_treads.Count + 1} risers, but the run says {run.RisersNumber?.ToString(CultureInfo.InvariantCulture) ?? "nothing"}";
            if (stair.ActualRiserHeight is not { } riser || stair.ActualTreadDepth is not { } tread)
                return "the stair's typed riser height or tread depth couldn't be read, so its drawn ones can't be checked";
            List<double> Rises(double lo, double hi)
            {
                var zs = new List<double> { lo };
                zs.AddRange(_treads.Select(x => x.Z));
                zs.Add(hi);
                return zs.Zip(zs.Skip(1), (a, c) => c - a).ToList();
            }
            var own = Rises(baseZ, topZ);                   // the run's own: equal by construction, typed
            var risers = Rises(b, h);                       // as drawn: what is sent
            var ss = _treads.Select(x => x.S).Append(_back).ToList();
            var treads = ss.Zip(ss.Skip(1), (lo, hi) => hi - lo).ToList();
            _ev["run_risers_in"] = new JsonArray(own.Select(r => (JsonNode)(r * 12)).ToArray());
            _ev["drawn_risers_in"] = new JsonArray(risers.Select(r => (JsonNode)(r * 12)).ToArray());
            _ev["drawn_treads_in"] = new JsonArray(treads.Select(r => (JsonNode)(r * 12)).ToArray());
            for (var i = 0; i < own.Count; i++)
                if (Math.Abs(own[i] - riser) > Sixteenth)
                    return $"the run's riser {i + 1} is drawn {In(own[i])}, but the stair's Actual Riser Height is {In(riser)}: they must agree within 1/16 in";
            // a sketched run's last tread reaches from its nosing to the head's edge, which the type's nosing length leaves
            // that much deeper than the rest where the floor's edge stands on the riser line: as drawn, read by the head's
            // own checks (its treads between nosings are its sketch's riser lines, Revit's tread depth apart: SketchFlights)
            for (var i = 0; i < treads.Count - (plan is null ? 0 : 1); i++)
                if (Math.Abs(treads[i] - tread) > Sixteenth)
                    return $"tread {i + 1} is drawn {In(treads[i])} deep (nosing to nosing), but the stair's Actual Tread Depth is {In(tread)}: they must agree within 1/16 in";
            return null;
        }

        // ---- the floor at the foot and at the head ----------------------------------------------------------------

        /// <summary>The top of the one floor or landing covering the whole strip (in the frame's own plan), within a
        /// foot of <paramref name="claimed"/>; null with why when none, several at different heights, a sloped or curved
        /// one, or one covering only part of it. At the foot (given a <paramref name="landing"/>), the ground's top (a
        /// Toposolid, a topography) lying wholly under a slab (another element's flat underside and flat top each covering
        /// the whole strip, the top higher, and its top over the whole <paramref name="landing"/>, a landing's depth in
        /// front of the riser) is under that slab, never a floor anyone stands on: set aside (the twelve-unit
        /// building's Level 1: the Toposolid's top, 6 in down, under the floor slab at the foot of each first flight,
        /// Revit 2027.4). Nothing else is (a step in front of the first riser, on a floor or on the ground, hides
        /// nothing: it covers no landing), and never at the head
        /// (review round 1: a slab under a finish floor there is read with the head's own checks).</summary>
        private double? TopAt(List<P2> strip, double claimed, out string? why, List<P2>? landing = null, double? ownLanding = null)
        {
            var underSlab = landing is not null;
            why = null;
            var area = PlanGeometry.Area(strip);
            // each top over the strip, with its least and greatest height there and what would refuse it; each flat
            // underside covering the whole strip
            var found = new List<(double Z, double Lo, double Hi, List<List<P2>> Loops, string By, string Id, string? Problem)>();
            // a sketched stair's own landing there (its top over the whole strip shown by its own geometry: SketchFlights)
            // is one top among the rest: anything else there at another height (a finish floor laid on it, a step) refuses,
            // as two floors at different heights do (review round 1)
            if (ownLanding is { } own)
                found.Add((own, own, own, [strip], "its own landing", stair.UniqueId, null));
            var undersides = new List<(double Z, string Id)>();
            var ground = run.Near!.Where(e => e.BuiltInCategory is "OST_Toposolid" or "OST_Topography").Select(e => e.UniqueId)
                .ToHashSet(StringComparer.Ordinal);
            bool Whole(List<List<P2>> loops) => Covers(strip, loops);
            foreach (var e in run.Near!)
            {
                if (!InDesign(e) || Own(e) || InteriorReader.NotBuilding.Contains(e.BuiltInCategory) || OwnStairNothingOfItsOwn(e))
                    continue;
                if (e.GeometryFailed || e.Faces is null)
                {
                    if (e.Box is { } box && Hull(box) is var hb && hb.Z1 >= claimed - InteriorReader.SlabBand && hb.Z0 <= claimed + InteriorReader.SlabBand
                        && PlanGeometry.OverlapArea(strip, Rect(hb.S0, hb.S1, hb.A0, hb.A1)) is not (null or <= 0))
                    {
                        why = $"the geometry of {Named(e)} there couldn't be read";
                        return null;
                    }
                    if (e.Box is null && e.GeometryFailed)        // the cautious side (review round 3), as ReachesBack
                    {
                        why = $"the geometry of {Named(e)} near it couldn't be read, and where it stands isn't known";
                        return null;
                    }
                    continue;
                }
                foreach (var f in e.Faces)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0 || pts.Max(p => p.Z) < claimed - InteriorReader.SlabBand || pts.Min(p => p.Z) > claimed + InteriorReader.SlabBand)
                        continue;
                    var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                    if (!f.Planar)
                    {
                        var plan = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                        if (plan.Count > 0 && PlanGeometry.OverlapArea(strip, Rect(plan.Min(p => p.X), plan.Max(p => p.X), plan.Min(p => p.Y), plan.Max(p => p.Y))) is not (null or <= 0))
                            found.Add((0, pts.Min(p => p.Z), pts.Max(p => p.Z), loops, Named(e), e.UniqueId, $"a curved face of {Named(e)} is there"));
                        continue;
                    }
                    var nz = TurnedNormal(f.Normal).Z;
                    if (loops.Count == 0)
                        continue;
                    if (nz <= -(1 - 1e-9))
                    {
                        if (pts.Max(p => p.Z) - pts.Min(p => p.Z) <= Sixteenth && Whole(loops))
                            undersides.Add((pts.Average(p => p.Z), e.UniqueId));
                        continue;
                    }
                    if (nz <= 1e-9)
                        continue;
                    var over = PlanGeometry.Over(strip, loops);       // every region of the face, less its holes
                    if (over is null)
                    {
                        found.Add((0, pts.Min(p => p.Z), pts.Max(p => p.Z), loops, Named(e), e.UniqueId, $"a top face of {Named(e)} there isn't a simple outline"));
                        continue;
                    }
                    if (over.Sum(PlanGeometry.Area) <= area * 1e-9)
                        continue;
                    // its height over the strip: the plane's at the corners of its part there
                    var n = TurnedNormal(f.Normal);
                    var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                    var q0 = Local(new P2(pts[0].X, pts[0].Y));
                    var zs = over.SelectMany(piece => piece).Select(q => pts[0].Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z).ToList();
                    // a sloping face whose part over the strip is wholly more than a foot from the floor (a railing's top
                    // rail rising past the head, over the strip the head's edge re-read takes back over the last tread);
                    // never one with a curved edge, whose bulge beyond its corners may dip into the band (its skeptic)
                    if (f.Loops.All(l => l.All(c => c.IsLine))
                        && (zs.Min() > claimed + InteriorReader.SlabBand || zs.Max() < claimed - InteriorReader.SlabBand))
                        continue;
                    var problem = pts.Max(p => p.Z) - pts.Min(p => p.Z) > Sixteenth ? $"the top of {Named(e)} there slopes"
                        : f.Loops.Any(l => l.Any(c => !c.IsLine)) ? $"the top of {Named(e)} there has a curved edge, which isn't read exactly"
                        : null;
                    found.Add((pts.Average(p => p.Z), zs.Min(), zs.Max(), loops, Named(e), e.UniqueId, problem));
                }
            }
            // a slab over the strip: an element's flat top and flat underside each over all of it, the top the higher;
            // whatever of another element lies at or under that underside is under the slab
            // (skeptic of review round 4: and its top over a landing's depth in front of the riser, so it is the floor
            // there, never a step on the ground in front of the first riser)
            var slabs = !underSlab ? [] : undersides.Where(u => found.Any(x => x.Id == u.Id && x.Problem is null && x.Z > u.Z + Sixteenth
                                                                            && Whole(x.Loops) && Covers(landing!, x.Loops))).ToList();
            // and only the ground's (review round 4: a step or platform in front of the first riser, its top and
            // underside over the 1 in strip, would hide the floor under it, a riser unread)
            var hidden = found.Where(x => ground.Contains(x.Id) && slabs.Any(u => u.Id != x.Id && x.Hi <= u.Z + Sixteenth)).ToList();
            if (hidden.Count > 0)
                _ev["tops_under_a_slab"] = new JsonArray(hidden.Select(x => (JsonNode)$"{x.By} at {In(x.Hi - claimed)} from the run").Distinct().ToArray());
            var tops = found.Except(hidden).ToList();
            if (tops.FirstOrDefault(x => x.Problem is not null) is { Problem: { } refused })
            {
                why = refused;
                return null;
            }
            if (tops.Count == 0)
            {
                why = "no floor or landing top was found there within a foot of the run";
                return null;
            }
            if (tops.Max(x => x.Z) - tops.Min(x => x.Z) > Sixteenth)
            {
                why = "the floor tops there are at different heights (" +
                      string.Join(", ", tops.Select(x => In(x.Z - claimed) + " from the run, " + x.By).Distinct()) + ")";
                return null;
            }
            if (!tops.Any(x => Whole(x.Loops)))
            {
                why = "no one floor top covers the stair's whole width there";
                return null;
            }
            return tops[0].Z;
        }

        /// <summary>The last riser rises to the floor at the head only if nothing of the run's own stands above that floor
        /// (1/16 in to spare): a floor lower than the run's last riser board leaves the board's top proud of it, a lip
        /// that would be the real top nosing, which isn't read. Null when the floor is at or above all of the run; else
        /// why. A sketched stair's own geometry is all its runs and stringers: only what of it stands over this flight's
        /// treads and the head strip past them, between the tread ends (1/16 in in from each), is this run's (a stringer
        /// beside the treads, a run above beside it, is judged by <see cref="SketchedOwn"/>).</summary>
        private string? RunAbove(double headZ)
        {
            var faces = run.Faces!.AsEnumerable();
            if (stair.Sketched)
            {
                double lo = _treads.Min(x => x.Right) + Sixteenth, hi = _treads.Max(x => x.Left) - Sixteenth;
                faces = faces.Where(f => f.Points.Count > 0 && f.Points.Select(_t.Apply).Select(q => Local(new P2(q.X, q.Y))).ToList() is var l
                                         && l.Max(q => q.Y) > lo && l.Min(q => q.Y) < hi && l.Max(q => q.X) > _treads[0].S && l.Min(q => q.X) < _back + Strip);
            }
            var top = faces.SelectMany(f => f.Points).Select(p => _t.Apply(p).Z).DefaultIfEmpty(double.NegativeInfinity).Max();
            _ev["run_highest"] = top;
            return top > headZ + Sixteenth
                ? $"the run itself reaches {In(top - headZ)} above the floor at its head (its last riser board standing proud of the floor): its last riser isn't read exactly"
                : null;
        }

        /// <summary>The top nosing is the floor's edge at the head where that floor stops at the last riser's line. A
        /// top at the head's height reaching back over the last tread (a landing's nosing, a slab edge drawn past the
        /// riser line) makes the last tread shallower than the riser line says (review round 1: 8.5 in read as 10): its
        /// front edge is then the top nosing, the foremost projection of the floor at the head (1011.5.2: "measured
        /// horizontally between the vertical planes of the foremost projection of adjacent treads"), read only where it
        /// is exact: flat tops at the head's height over the whole width of the tread from one straight edge square
        /// across the run back to the riser line, and nothing else at the head's height over the tread but what lies
        /// under them and behind their edge (a sloped riser rising to the nosing's underside); a flat underside at the
        /// head's height is something resting on the floor, and refuses. The caller then reads the floor from that edge
        /// back past the riser line as the one floor at the head. <paramref name="edge"/> is that edge along
        /// the run, null when nothing reaches back. Null when the head can be read; else why. The twelve-unit
        /// building's landings (Revit 2027.4, the run type "3/4 in Nosing"): each landing's top reaches 3/4 in back over
        /// the last tread, where the run's sloped riser meets it, so the top nosing is 11 in from the last tread's, as
        /// every other is.</summary>
        private string? ReachesBack(double headZ, out double? edge)
        {
            edge = null;
            var last = _treads[^1];
            if (_back - Sixteenth <= last.S)
                return null;
            var tops = new List<List<P2>>();
            var under = new List<List<P2>>();
            var underBy = new List<string>();
            string Refused(NearbyElement e) => $"the floor at its head ({Named(e)}) reaches back over the last tread, short of the last riser's line, " +
                                               "so the last tread is shallower than drawn by the riser, and its front edge there isn't read exactly";
            var tread = Rect(last.S, _back - Sixteenth, last.Right, last.Left);
            var area = PlanGeometry.Area(tread);
            bool Over(List<P2> plan) =>
                plan.Count > 0 && PlanGeometry.OverlapArea(tread, Rect(plan.Min(p => p.X), plan.Max(p => p.X), plan.Min(p => p.Y), plan.Max(p => p.Y))) is not (null or <= 0);
            foreach (var e in run.Near!)
            {
                // a railing is no floor: its posts standing at the landing's edge (the twelve-unit building's, 3/8 in
                // over the last tread, Revit 2027.4) are never the floor at the head; past the flight's end, they stand
                // on the landing, beyond what its sides and headroom read
                if (!InDesign(e) || Own(e) || NotPhysical(e) || OwnStairNothingOfItsOwn(e) || Railings.Contains(e.BuiltInCategory))
                    continue;
                // what can't be read (a mesh, a geometry Revit refused) at the head's height over the last tread refuses
                // the nosings, as TopAt does: by its box, or, with none, whatever its extent (review round 2)
                if (e.GeometryFailed || e.Faces is null)
                {
                    if (e.Box is { } box)
                    {
                        var h = Hull(box);
                        if (h.Z1 >= headZ - Sixteenth && h.Z0 <= headZ + Sixteenth && Over([new(h.S0, h.A0), new(h.S1, h.A1)]))
                            return $"the geometry of {Named(e)} at its head, over the last tread, couldn't be read";
                    }
                    else if (e.GeometryFailed)
                        return $"the geometry of {Named(e)} near its head couldn't be read, and where it stands isn't known";
                    if (e.Faces is null)
                        continue;
                }
                foreach (var f in e.Faces)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0 || pts.Max(p => p.Z) < headZ - Sixteenth || pts.Min(p => p.Z) > headZ + Sixteenth)
                        continue;
                    var plan = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                    if (f.Planar && Math.Abs(TurnedNormal(f.Normal).Z) <= 1e-9)
                        continue;                                   // a side: nothing over the tread seen from above
                    if (!f.Planar || f.Loops.Count == 0)            // judged by its points: never skipped (review round 2)
                    {
                        if (Over(plan.Concat(f.Loops.SelectMany(l => l).Select(c => Local(Plan(c.Start)))).ToList()))
                            return $"a face of {Named(e)} at its head's height that isn't read exactly reaches over the last tread";
                        continue;
                    }
                    // the outer loop less its holes (an upper floor's stairwell opening, its edge at the riser line)
                    var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                    var over = PlanGeometry.Over(tread, loops);          // every region, less its holes
                    if (over is null)
                        return Refused(e);
                    if (over.Sum(PlanGeometry.Area) <= area * 1e-9)
                        continue;
                    // a sloped face (a handrail rising up the stair) is at the head's height over the tread only where
                    // its plane is: judged at the corners of its part over the tread, where its height is least and most
                    var n = TurnedNormal(f.Normal);
                    var p0 = pts[0];
                    var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                    var q0 = Local(new P2(p0.X, p0.Y));
                    var zs = over.SelectMany(piece => piece).Select(q => p0.Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z).ToList();
                    if (zs.All(z => z > headZ + Sixteenth) || zs.All(z => z < headZ - Sixteenth))
                        continue;
                    if (n.Z >= 1 - 1e-9 && zs.All(z => Math.Abs(z - headZ) <= Sixteenth))
                        tops.AddRange(over);                        // a top at the head's height: the floor's nosing
                    else if (n.Z <= -(1 - 1e-9))
                        return $"{Named(e)} rests on the floor at its head over the last tread (its underside at the head's height): its last tread isn't read exactly";
                    else if (zs.All(z => z <= headZ + Sixteenth))
                    {
                        under.AddRange(over);                       // under the head's height: under its nosing, or not
                        underBy.Add($"{Named(e)} from {In(over.SelectMany(q => q).Min(q => q.X) - last.S)} past the last nosing");
                    }
                    else
                        return $"{Named(e)} crosses the head's height over the last tread: its last tread isn't read exactly";
                }
            }
            if (underBy.Count > 0)
                _ev["head_under"] = new JsonArray(underBy.Distinct().Select(x => (JsonNode)x).ToArray());
            if (tops.Count == 0)
                return under.Count > 0
                    ? "something at its head's height reaches over the last tread with no floor top over it: its last tread isn't read exactly"
                    : LowAhead(_back, headZ);
            // the top's front edge: straight and square across the run, the tops covering the whole tread behind it to the
            // riser line, and everything under the head's height over the tread behind it too (under the nosing)
            var front = tops.SelectMany(p => p).Min(p => p.X);
            if (front <= last.S + Sixteenth)
                return "the floor at its head reaches back over the whole last tread: its last tread isn't read";
            var behind = Rect(front, _back - Sixteenth, last.Right, last.Left);
            List<List<P2>>? rest = [behind];
            foreach (var piece in tops)
                rest = rest is null ? null : PlanGeometry.Subtract(rest, piece);
            if (rest is null || rest.Sum(PlanGeometry.Area) > PlanGeometry.Area(behind) * 1e-9)
                return "the floor at its head reaches back over the last tread, but not over its whole width from one straight edge: its last tread isn't read exactly";
            if (under.SelectMany(p => p).Any(p => p.X < front - Sixteenth))
                return "something under the floor at its head's height reaches over the last tread ahead of the floor's edge: its last tread isn't read exactly";
            if (LowAhead(front, headZ) is { } low)
                return low;
            edge = front;
            return null;
        }

        /// <summary>Why something between the last tread's top and the head's height over the last tread ahead of the top
        /// nosing (<paramref name="front"/>) refuses the head (null when nothing is): a trim or nosing piece under the
        /// floor's edge projecting ahead of it is the real foremost projection, which isn't read (review round 2 of the
        /// first-flights PR). Flat faces only are judged exactly, at the corners of their part over the tread; a curved
        /// face there, by its points, refuses.</summary>
        private string? LowAhead(double front, double headZ)
        {
            var last = _treads[^1];
            if (front - Sixteenth <= last.S)
                return null;
            var ahead = Rect(last.S, front - Sixteenth, last.Right, last.Left);
            var area = PlanGeometry.Area(ahead);
            foreach (var e in run.Near!)
            {
                if (!InDesign(e) || Own(e) || NotPhysical(e) || OwnStairNothingOfItsOwn(e) || Railings.Contains(e.BuiltInCategory))
                    continue;
                // what can't be read (a mesh, a geometry Revit refused) there refuses, by its box, or with none wherever
                // it is (review round 3: a trim drawn as a mesh)
                if (e.GeometryFailed || e.Faces is null)
                {
                    if (e.Box is { } box)
                    {
                        var h = Hull(box);
                        if (h.Z1 > last.Z + Sixteenth && h.Z0 < headZ - Sixteenth
                            && PlanGeometry.OverlapArea(ahead, Rect(h.S0, h.S1, h.A0, h.A1)) is not (null or <= 0))
                            return $"the geometry of {Named(e)} over the last tread, ahead of the floor at its head, couldn't be read";
                    }
                    else if (e.GeometryFailed)
                        return $"the geometry of {Named(e)} near its head couldn't be read, and where it stands isn't known";
                    continue;
                }
                foreach (var f in e.Faces)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0 || pts.Max(p => p.Z) <= last.Z + Sixteenth || pts.Min(p => p.Z) >= headZ - Sixteenth)
                        continue;
                    var n = TurnedNormal(f.Normal);
                    if (f.Planar && Math.Abs(n.Z) <= 1e-9)
                        continue;                                   // a side: its top or bottom has the area
                    var plan = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                    if (!f.Planar || f.Loops.Count == 0)
                    {
                        if (PlanGeometry.OverlapArea(ahead, Rect(plan.Min(p => p.X), plan.Max(p => p.X), plan.Min(p => p.Y), plan.Max(p => p.Y))) is not (null or <= 0))
                            return $"a face of {Named(e)} between the last tread and the floor at its head, ahead of the floor's edge, isn't read exactly";
                        continue;
                    }
                    var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                    var over = PlanGeometry.Over(ahead, loops);          // every region, less its holes
                    if (over is null)
                        return $"a face of {Named(e)} over the last tread isn't a simple outline";
                    if (over.Sum(PlanGeometry.Area) <= area * 1e-9)
                        continue;
                    var p0 = pts[0];
                    var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                    var q0 = Local(new P2(p0.X, p0.Y));
                    var zs = over.SelectMany(piece => piece).Select(q => p0.Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z).ToList();
                    if (zs.Any(z => z > last.Z + Sixteenth && z < headZ - Sixteenth))
                        return $"{Named(e)} stands over the last tread between its top and the floor at its head, ahead of the floor's edge (a trim or " +
                               "nosing piece projecting past it): the foremost projection there isn't read";
                }
            }
            return null;
        }

        /// <summary>Not a thing at all (a Room, a room separation line): everything else, furniture and fixtures too, is
        /// in a stair's way (R311.7.2's headroom is "in all parts of the stairway"; its width is clear of all).</summary>
        private static bool NotPhysical(NearbyElement e) => e.BuiltInCategory is "OST_Rooms" or "OST_RoomSeparationLines";

        // ---- the sides ----------------------------------------------------------------------------------------

        private JsonObject? Sides(out string? why)
        {
            why = null;
            var sides = new JsonObject();
            double lo = _treads.Min(x => x.Right), hi = _treads.Max(x => x.Left);
            double innerRight = _treads.Max(x => x.Right), innerLeft = _treads.Min(x => x.Left);
            var mid = (innerRight + innerLeft) / 2;
            double s0 = _treads[0].S + Sixteenth, s1 = _back - Sixteenth;
            foreach (var (side, end) in new[] { ("left", hi), ("right", lo) })
            {
                if (_ownBesideHigh.Contains(side))
                {
                    why = $"the sketched stair's own geometry beside its treads on the {side} (a stringer or rail sketched with it) rises more " +
                          $"than {In(HandrailLow)} over its nosings: what of it stands in the width isn't read";
                    return null;
                }
                var sign = side == "left" ? 1 : -1;
                double aIn = mid, aOut = end + sign * SideReach;
                double bandA0 = Math.Min(aIn, aOut), bandA1 = Math.Max(aIn, aOut);
                var inBand = new List<(NearbyElement E, (double S0, double S1, double A0, double A1, double Z0, double Z1) H)>();
                foreach (var e in run.Near!)
                {
                    if (!InDesign(e) || Own(e) || NotPhysical(e))   // furniture and fixtures too: in the way (review round 1)
                        continue;
                    if (Extent(e) is not { } hull)
                        continue;                                   // nothing drawn
                    var cs0 = Math.Max(hull.S0, s0);
                    var cs1 = Math.Min(hull.S1, s1);
                    if (cs0 >= cs1 || hull.A0 >= bandA1 || hull.A1 <= bandA0)
                        continue;
                    if (hull.Z0 > Line(cs1) + SideHeight || hull.Z1 < Line(cs0) - Inch)
                        continue;
                    if (OwnStair(e))
                    {
                        if (OwnStairNothingOfItsOwn(e))
                            continue;
                        why = "the stair's own geometry (its runs, landings and supports together) can't be told apart run by run beside this flight";
                        return null;
                    }
                    if (stair.Supports.Contains(e.UniqueId))
                    {
                        if (SupportBelowHandrail(e, side, end))
                            continue;
                        why = $"the stair's support {Named(e)} stands over its treads or rises 34 in over them on the {side}";
                        return null;
                    }
                    inBand.Add((e, hull));
                }
                // the innermost wall face facing the flight, parallel to the run
                (NearbyElement E, SurfaceRecord F, double A, double S0, double S1)? best = null;
                foreach (var (e, _) in inBand.Where(x => x.E.BuiltInCategory == "OST_Walls"))
                {
                    foreach (var f in e.Faces ?? [])
                    {
                        if (!f.Planar || f.Points.Count == 0)
                            continue;
                        var n = TurnedNormal(f.Normal);
                        if (sign * (n.X * _v.X + n.Y * _v.Y) > -(1 - 1e-6))
                            continue;                               // not facing the flight across the run
                        var local = f.Points.Select(_t.Apply).Select(p => Local(new P2(p.X, p.Y))).ToList();
                        var a = local.Average(p => p.Y);
                        if (a < bandA0 || a > bandA1)
                            continue;
                        if (best is null || sign * (a - best.Value.A) < 0)
                            best = (e, f, a, local.Min(p => p.X), local.Max(p => p.X));
                    }
                }
                if (best is { } w)
                {
                    // the wall faces in that plane facing the flight: one wall a story stacked up the stair (the
                    // twelve-unit building's enclosure walls, Revit 2027.4) runs the band together
                    var plane = WallFacesAt(inBand, sign, w.A, bandA0, bandA1);
                    if (WallCoversBand(plane.Select(x => x.F).ToList()) is { } gap)
                    {
                        why = $"the {side} wall face beside it ({string.Join(", ", plane.Select(x => Named(x.E)).Distinct())}) {gap}";
                        return null;
                    }
                    var walls = plane.Select(x => x.E.UniqueId).ToHashSet(StringComparer.Ordinal);
                    // this stair's railing beside the wall, at or under handrail height: its handrail, not its side
                    // the walls of the plane too, without their faces in it (review round 2: a sweep on a stacked wall, with
                    // no flat face toward the stair, stood into the width unjudged)
                    var inPlane = plane.Select(x => x.F).ToHashSet();
                    NearbyElement Judged(NearbyElement e) => walls.Contains(e.UniqueId) && e.Faces is { } fs
                        ? e with { Faces = fs.Where(f => !inPlane.Contains(f)).ToList() } : e;
                    var others = inBand.Where(x => (walls.Contains(x.E.UniqueId)
                                                    || !(side == "left" ? x.H.A0 >= w.A - Sixteenth : x.H.A1 <= w.A + Sixteenth))
                                                   && InTheWay(Judged(x.E), sign, mid, w.A, s0, s1)
                                                   && !(Railings.Contains(x.E.BuiltInCategory) && HandrailBeside(x.E, side, sign, w.A, mid))).ToList();
                    if (others.Count > 0)
                    {
                        why = BesideWords(others[0].E, side);
                        return null;
                    }
                    sides[side] = new JsonArray(XY(plane.Min(x => x.S0), w.A), XY(plane.Max(x => x.S1), w.A));
                }
                // no wall: this stair's railing at or under handrail height, standing on the flight's half on this side
                // (a U stair's inner railing along its well), is its handrail there, and the side is open (its tread
                // ends); anything else in the way leaves the side out
                else if (inBand.FirstOrDefault(x => InTheWay(x.E, sign, mid, aOut, s0, s1)
                                                    && !(Railings.Contains(x.E.BuiltInCategory) && HandrailBeside(x.E, side, sign, null, mid))) is { E: not null } first)
                {
                    foreach (var x in inBand.Where(x => Railings.Contains(x.E.BuiltInCategory)))
                        RefuseRailing(x.E);                         // on a side with no wall: a guard along a stair
                    why = Railings.Contains(first.E.BuiltInCategory)
                        ? $"a railing ({Named(first.E)}) stands on its {side} side, where there is no wall, and isn't read as its handrail there (it isn't " +
                          "on this stair, rises more than 38 in over the nosings, reaches past the middle, can't be read exactly, or has a part not sent " +
                          "as a handrail standing farther in than its handrail)"
                        : BesideWords(first.E, side);
                    return null;
                }
                else
                    sides[side] = "open";
            }
            return sides;
        }

        /// <summary>Every wall face in the band facing the flight across the run in the plane <paramref name="a"/> (1/16 in
        /// to spare): the walls standing one above another up the stair.</summary>
        private List<(NearbyElement E, SurfaceRecord F, double S0, double S1)> WallFacesAt(
            List<(NearbyElement E, (double S0, double S1, double A0, double A1, double Z0, double Z1) H)> inBand, int sign, double a,
            double bandA0, double bandA1)
        {
            var faces = new List<(NearbyElement, SurfaceRecord, double, double)>();
            foreach (var (e, _) in inBand.Where(x => x.E.BuiltInCategory == "OST_Walls"))
                foreach (var f in e.Faces ?? [])
                {
                    if (!f.Planar || f.Points.Count == 0)
                        continue;
                    var n = TurnedNormal(f.Normal);
                    if (sign * (n.X * _v.X + n.Y * _v.Y) > -(1 - 1e-6))
                        continue;
                    var local = f.Points.Select(_t.Apply).Select(p => Local(new P2(p.X, p.Y))).ToList();
                    var fa = local.Average(p => p.Y);
                    if (fa < bandA0 || fa > bandA1 || Math.Abs(fa - a) > Sixteenth || local.Any(p => Math.Abs(p.Y - a) > Sixteenth))
                        continue;
                    faces.Add((e, f, local.Min(p => p.X), local.Max(p => p.X)));
                }
            return faces;
        }

        /// <summary>Whether any part of the element stands in a side's band between the flight's middle and
        /// <paramref name="limit"/> (the wall face, 1/16 in kept off it; or the band's outer edge), from 1 in under the
        /// line of nosings to 80 in over it. Read face by face where every face is flat with straight edges (an upper
        /// floor around a stairwell opening is in the way only where it really is: its box spans the opening); else by
        /// its box, only ever bigger than what it holds.</summary>
        private bool InTheWay(NearbyElement e, int sign, double mid, double limit, double s0, double s1)
        {
            double a0 = sign > 0 ? mid : limit + Sixteenth, a1 = sign > 0 ? limit - Sixteenth : mid;
            if (a1 <= a0 || s1 <= s0)
                return false;
            bool ZIn(double zLo, double zHi, double sa, double sb) =>
                zHi >= Line(Math.Min(sa, sb)) - Inch && zLo <= Line(Math.Max(sa, sb)) + SideHeight;
            var exact = !e.GeometryFailed && e.Faces is { Count: > 0 } fs && fs.All(f => f.Planar && f.Loops.All(l => l.All(c => c.IsLine)));
            if (!exact)
            {
                if (Extent(e) is not { } h)
                    return false;
                double cs0 = Math.Max(h.S0, s0), cs1 = Math.Min(h.S1, s1);
                return cs0 < cs1 && h.A0 < a1 && h.A1 > a0 && ZIn(h.Z0, h.Z1, cs0, cs1);
            }
            var rect = Rect(s0, s1, a0, a1);
            var breaks = _treads.Select(x => x.S).Append(_back).ToList();
            foreach (var f in e.Faces!)
            {
                var pts = f.Points.Select(_t.Apply).ToList();
                if (pts.Count == 0)
                    continue;
                var n = TurnedNormal(f.Normal);
                if (Math.Abs(n.Z) <= 1e-9)
                {
                    // a side face: its plan is a straight piece; clipped to the band's plan, its heights against the band's
                    var plan = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                    var p0 = plan.MinBy(p => p.X * 1e6 + p.Y)!;
                    var far = plan.MaxBy(p => (p.X - p0.X) * (p.X - p0.X) + (p.Y - p0.Y) * (p.Y - p0.Y))!;
                    if (Clip(p0, far, s0, s1, a0, a1) is not { } seg)
                        continue;
                    if (SideFaceInBand(f, seg.Sa, seg.Sb, breaks))
                        return true;
                    continue;
                }
                var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                if (loops.Count == 0)
                    continue;
                var over = PlanGeometry.Over(rect, loops);          // every region, less its holes
                if (over is null)
                    return true;                                    // not a simple outline: the cautious side
                var q0 = Local(new P2(pts[0].X, pts[0].Y));
                var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));
                double Z(P2 q) => pts[0].Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z;
                foreach (var piece in over)
                {
                    var check = new List<P2>(piece);
                    for (var i = 0; i < piece.Count; i++)
                    {
                        P2 a = piece[i], b = piece[(i + 1) % piece.Count];
                        foreach (var s in breaks.Where(s => (s - a.X) * (s - b.X) < 0))
                            check.Add(new P2(s, a.Y + (s - a.X) / (b.X - a.X) * (b.Y - a.Y)));
                    }
                    var gaps = check.Select(q => Z(q) - Line(q.X)).ToList();
                    if (!gaps.All(g => g < -Inch) && !gaps.All(g => g > SideHeight))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Whether a vertical flat face, over the part of it in a side's band between <paramref name="sa"/> and
        /// <paramref name="sb"/> along the run, reaches between 1 in under the line of nosings and 80 in over it: exact,
        /// the face drawn up the run (s, z) against the band drawn the same way (a sloped roof's side rising more slowly
        /// than the stair is over the band at its foot only where it really is). A face square across the run is
        /// judged at its one place along it.</summary>
        private bool SideFaceInBand(SurfaceRecord f, double sa, double sb, List<double> breaks)
        {
            List<P2> Up(IEnumerable<Xyz> pts) => pts.Select(_t.Apply).Select(p => new P2(S(new P2(p.X, p.Y)), p.Z)).ToList();
            var sz = f.Loops.Count == 0 ? Up(f.Points) : Outline(f.Loops.Select(l => Up(l.Select(c => c.Start))).ToList());
            if (sz.Count == 0)
                return false;
            if (sz.Max(p => p.X) - sz.Min(p => p.X) < 1e-9)
            {
                var s = sz[0].X;
                return sz.Max(p => p.Y) >= Line(s) - Inch && sz.Min(p => p.Y) <= Line(s) + SideHeight;
            }
            if (sb - sa < 1e-9)
                return false;
            var cuts = breaks.Where(s => s > sa && s < sb).Prepend(sa).Append(sb).ToList();
            var band = cuts.Select(s => new P2(s, Line(s) - Inch)).Concat(Enumerable.Reverse(cuts).Select(s => new P2(s, Line(s) + SideHeight))).ToList();
            // the face's outline up the run, or (not a simple outline) its box there: only ever bigger
            var face = PlanGeometry.Clean(sz) is { } clean && PlanGeometry.IsSimple(clean) ? clean
                : [new(sz.Min(p => p.X), sz.Min(p => p.Y)), new(sz.Max(p => p.X), sz.Min(p => p.Y)), new(sz.Max(p => p.X), sz.Max(p => p.Y)), new(sz.Min(p => p.X), sz.Max(p => p.Y))];
            return PlanGeometry.OverlapArea(band, face) is not { } a || a > 1e-12;
        }

        /// <summary>A face's outline up the run (s, z): its outer loop, or, given as several regions (a wall's face cut in
        /// two by a door: the loops sweep), the box round them all, only ever bigger.</summary>
        private static List<P2> Outline(List<List<P2>> loops)
        {
            var clean = loops.Select(l => PlanGeometry.Clean(l)).OfType<List<P2>>().ToList();
            if (clean.Count == 0)                           // square across the run: every loop's points (round 2)
                return loops.SelectMany(l => l).ToList();
            if (PlanGeometry.Regions(clean).Count <= 1)
                return clean.OrderByDescending(PlanGeometry.Area).First();
            var all = loops.SelectMany(l => l).ToList();
            return [new(all.Min(p => p.X), all.Min(p => p.Y)), new(all.Max(p => p.X), all.Min(p => p.Y)),
                    new(all.Max(p => p.X), all.Max(p => p.Y)), new(all.Min(p => p.X), all.Max(p => p.Y))];
        }

        /// <summary>A plan segment clipped to the box s0..s1, a0..a1 (Liang–Barsky): the s range of what is inside, or
        /// null when nothing is.</summary>
        private static (double Sa, double Sb)? Clip(P2 p, P2 q, double s0, double s1, double a0, double a1)
        {
            double t0 = 0, t1 = 1, dx = q.X - p.X, dy = q.Y - p.Y;
            foreach (var (den, num) in new[] { (-dx, p.X - s0), (dx, s1 - p.X), (-dy, p.Y - a0), (dy, a1 - p.Y) })
            {
                if (Math.Abs(den) < 1e-12)
                {
                    if (num < 0)
                        return null;
                    continue;
                }
                var t = num / den;
                if (den < 0)
                    t0 = Math.Max(t0, t);
                else
                    t1 = Math.Min(t1, t);
                if (t0 > t1)
                    return null;
            }
            return (p.X + t0 * dx, p.X + t1 * dx);
        }

        private string BesideWords(NearbyElement e, string side)
        {
            if (!Railings.Contains(e.BuiltInCategory))
                return $"{Named(e)} stands on its {side} side, within the clear width or above it, and isn't read as a side";
            RefuseRailing(e);
            return $"a railing ({Named(e)}) stands on its {side} side and isn't read as its handrail beside the wall (it isn't on " +
                   "this stair, rises more than 38 in over the nosings, reaches past the middle or the wall face, can't be read exactly, " +
                   $"or has a part not sent as a handrail, such as a top rail marked {Marks.TopRailIsHandrail.Name} No, a post " +
                   "or a baluster, standing farther in than its handrail)";
        }

        /// <summary>An element's extent in the frame: from its flat faces' corners when every face is flat (exact: a
        /// box axis-aligned in Revit's own coordinates swells when the flight is turned from them), else from its box
        /// (only ever bigger than what it holds); null when nothing is drawn.</summary>
        private (double S0, double S1, double A0, double A1, double Z0, double Z1)? Extent(NearbyElement e)
        {
            // only lines and points (a railing's path extension lines, a model line), its geometry read: nothing physical,
            // never a side, an obstruction or overhead, whatever its box (Revit 2027.4, trial step 5 run 2). Geometry that
            // failed is still read by its box: the cautious side
            if (e is { GeometryFailed: false, Faces.Count: 0 })
                return null;
            var exact = !e.GeometryFailed && e.Faces is { Count: > 0 } fs && fs.All(f => f.Planar && f.Loops.All(l => l.All(c => c.IsLine)));
            if (!exact && e.Box is { } box)
                return Hull(box);
            var pts = (e.Faces ?? []).SelectMany(f => f.Points).Select(_t.Apply).ToList();
            if (pts.Count == 0)
                return e.GeometryFailed ? (double.MinValue, double.MaxValue, double.MinValue, double.MaxValue, double.MinValue, double.MaxValue) : null;
            var local = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
            return (local.Min(p => p.X), local.Max(p => p.X), local.Min(p => p.Y), local.Max(p => p.Y), pts.Min(p => p.Z), pts.Max(p => p.Z));
        }

        /// <summary>Whether the wall faces in one plane together run the whole band: from the first nosing to the top
        /// one, from 1 in under the line of nosings to 80 in over it (null), else what they miss. Each face's outline is
        /// taken out of the band; an opening in any face over the band is an opening beside the flight.</summary>
        private string? WallCoversBand(List<SurfaceRecord> faces)
        {
            if (faces.Any(f => f.Loops.Any(l => l.Any(c => !c.IsLine))))
                return "has a curved edge";
            double s0 = _treads[0].S, s1 = _back;
            var cuts = _treads.Select(x => x.S).Append(_back).Where(s => s > s0 && s < s1).Prepend(s0).Append(s1).ToList();
            var band = cuts.Select(s => new P2(s, Line(s) - Inch)).Concat(Enumerable.Reverse(cuts).Select(s => new P2(s, Line(s) + SideHeight))).ToList();
            var area = PlanGeometry.Area(band);
            var rest = PlanGeometry.Overlap(band, band);
            foreach (var f in faces)
            {
                var sz = f.Loops.Select(l => l.Select(c => _t.Apply(c.Start)).Select(p => new P2(S(new P2(p.X, p.Y)), p.Z)).ToList())
                    .OrderByDescending(PlanGeometry.Area).ToList();
                if (sz.Skip(1).Any(hole => PlanGeometry.OverlapArea(band, hole) is not { } h || h > area * 1e-9))
                    return "has an opening beside the flight";
                rest = rest is null ? null : PlanGeometry.Subtract(rest, sz[0]);
            }
            if (rest is null || rest.Sum(PlanGeometry.Area) > area * 1e-9)
                return "doesn't run the whole flight from its treads to 80 in over them";
            return null;
        }

        /// <summary>A stair's own support beside its treads that can't narrow the width: every face flat, every point
        /// outside the tread ends (1/16 in to spare) and under the lowest handrail height over the line of nosings.</summary>
        private bool SupportBelowHandrail(NearbyElement e, string side, double end)
        {
            if (e.GeometryFailed || e.Faces is null || e.Faces.Any(f => !f.Planar))
                return false;
            foreach (var p in e.Faces.SelectMany(f => f.Points).Select(_t.Apply))
            {
                var q = Local(new P2(p.X, p.Y));
                var outside = side == "left" ? q.Y >= end - Sixteenth : q.Y <= end + Sixteenth;
                if (!outside || p.Z > Line(q.X) + HandrailLow)
                    return false;
            }
            return true;
        }

        // ---- what is overhead --------------------------------------------------------------------------------

        private JsonArray? Overhead(out string? why)
        {
            why = null;
            double lo = _treads.Min(x => x.Right), hi = _treads.Max(x => x.Left);
            // over the flight, and over 1011.3's stretch one tread depth past its bottom riser (the floor in front of
            // it), each judged against what headroom is measured from there (Reference)
            var past = PastBottom();
            var start = _treads[0].S - (past?.Back ?? 0);
            var plan = Rect(start, _back, lo, hi);
            var planArea = PlanGeometry.Area(plan);
            var nosingS = _treads.Select(x => x.S).Append(_back).ToList();
            if (past is { } pb)
                nosingS.AddRange([_treads[0].S - pb.Meets, start]);
            var pieces = new JsonArray();
            foreach (var e in run.Near!)
            {
                var clear = false;
                if (!InDesign(e) || Own(e) || NotPhysical(e))   // a pendant light, a cabinet: in the headroom too
                    continue;
                if (OwnStair(e))
                {
                    if (OwnStairNothingOfItsOwn(e) || e is { GeometryFailed: false, Faces.Count: 0 })
                        continue;
                    why = "the stair's own geometry (its runs, landings and supports together) can't be told apart run by run over this flight";
                    return null;
                }
                // the ground (a Toposolid) too: its faces are judged as any solid's, so ground over the flight is its
                // headroom and ground across it refuses it (its box reaches over a stair on a lot rising behind it)
                var known = InteriorReader.Building.Contains(e.BuiltInCategory) || InteriorReader.NotBuilding.Contains(e.BuiltInCategory)
                            || e.BuiltInCategory == "OST_Toposolid";
                if (!known && e is { GeometryFailed: false, Faces.Count: 0 })
                    continue;
                if (Extent(e) is not { } hull || hull.S1 <= start + Sixteenth || hull.S0 >= _back - Sixteenth
                    || hull.A1 <= lo + Sixteenth || hull.A0 >= hi - Sixteenth || hull.Z1 <= Reference(Math.Max(hull.S0, start)) + Sixteenth)
                    continue;                                       // nowhere over the flight's plan, or wholly under it
                if (Railings.Contains(e.BuiltInCategory))
                {
                    // this stair's railing read as its handrail (no higher than 38 in over the nosings): inside the
                    // stairway's width at the handrail, never its headroom
                    if (_railingOf.TryGetValue(e.UniqueId, out var r) && (_accepted.ContainsKey(r.UniqueId) || LowRailing(r)))
                        continue;
                    // this stair's own railing, neither: it may stand at the flight's side, not over it (review round 1:
                    // a railing with no balusters over the treads read as a ceiling 34 in up), so it refuses the overhead
                    if (r is null || OnStair(stair, r))
                    {
                        why = $"a railing ({Named(e)}) reaches over it and isn't read as its handrail";
                        return null;
                    }
                    // a railing on another stair (the next stair's, up over this flight) is judged face by face as any
                    // solid is, its undersides over the flight its headroom, only where all of it over the flight is more
                    // than 80 in over the line (review round 2: a wall handrail hosted on a level, 36 in up, would be read
                    // as a ceiling): nearer, it refuses as before
                    known = true;
                    clear = true;
                }
                if (!known)
                {
                    why = $"{Named(e)} is over it, in a category Gordium doesn't read as overhead or as furniture";
                    return null;
                }
                if (e.GeometryFailed || e.Faces is null)
                {
                    why = $"the geometry of {Named(e)} over it couldn't be read";
                    return null;
                }
                bool above = false, under = false, near = false;
                var mine = new List<JsonArray>();
                foreach (var f in e.Faces)
                {
                    var pts = f.Points.Select(_t.Apply).ToList();
                    if (pts.Count == 0)
                        continue;
                    if (!f.Planar)
                    {
                        var local = pts.Select(p => Local(new P2(p.X, p.Y))).ToList();
                        if (PlanGeometry.OverlapArea(plan, Rect(local.Min(p => p.X), local.Max(p => p.X), local.Min(p => p.Y), local.Max(p => p.Y))) is not (null or <= 0)
                            && pts.Max(p => p.Z) > Reference(local.Min(p => p.X)) - Inch)
                        {
                            why = $"a curved face of {Named(e)} is over it, which isn't read exactly";
                            return null;
                        }
                        continue;
                    }
                    var n = TurnedNormal(f.Normal);
                    if (Math.Abs(n.Z) <= 1e-9 || f.Loops.Count == 0)
                        continue;                                   // a side: no area seen from above
                    var loops = f.Loops.Select(l => l.Select(c => Local(Plan(c.Start))).ToList()).OrderByDescending(PlanGeometry.Area).ToList();
                    var over = PlanGeometry.Over(plan, loops);          // every region, less its holes
                    if (over is null)
                    {
                        why = $"an underside of {Named(e)} over it isn't a simple outline";
                        return null;
                    }
                    if (over.Sum(PlanGeometry.Area) <= planArea * 1e-9)
                        continue;
                    if (f.Loops.Any(l => l.Any(c => !c.IsLine)))
                    {
                        why = $"an underside of {Named(e)} over it has a curved edge, which isn't read exactly";
                        return null;
                    }
                    // the face's plane, in the frame: z at (s, a)
                    var p0 = pts[0];
                    var n2 = Local(new P2(_o.X + n.X, _o.Y + n.Y));          // its normal turned into the frame
                    var q0 = Local(new P2(p0.X, p0.Y));
                    double Z(P2 q) => p0.Z - (n2.X * (q.X - q0.X) + n2.Y * (q.Y - q0.Y)) / n.Z;
                    foreach (var piece in over)
                    {
                        // above the line of nosings all over (its least over the piece is at a corner, or where the line
                        // bends on the piece's edge), or under it all over (under the stair); never across it
                        var check = new List<P2>(piece);
                        for (var i = 0; i < piece.Count; i++)
                        {
                            P2 a = piece[i], b = piece[(i + 1) % piece.Count];
                            foreach (var s in nosingS.Where(s => (s - a.X) * (s - b.X) < 0))
                                check.Add(new P2(s, a.Y + (s - a.X) / (b.X - a.X) * (b.Y - a.Y)));
                        }
                        var gaps = check.Select(q => Z(q) - Reference(q.X)).ToList();
                        if (gaps.All(g => g <= Sixteenth))
                            under = true;                           // under the treads, or at them
                        else if (gaps.Any(g => g <= Sixteenth))
                            under = above = true;                   // across the line itself
                        else
                        {
                            above = true;
                            near |= gaps.Any(g => g < SideHeight);
                            if (n.Z < 0)                            // an underside over the flight
                                mine.Add(new JsonArray(piece.Select(q => (JsonNode)Point3(q.X, q.Y, Z(q))).ToArray()));
                        }
                    }
                }
                if (above && under)
                {
                    why = $"{Named(e)} crosses the flight, or the stretch one tread depth past its bottom riser (part of it is under the line of its " +
                          "nosings or the floor there, part over it)";
                    return null;
                }
                if (clear && near)
                {
                    why = $"a railing ({Named(e)}) of another stair reaches within 80 in over its nosings and isn't read as its handrail";
                    return null;
                }
                foreach (var piece in mine)
                    pieces.Add(piece);
            }
            if (pieces.Count == 0)
            {
                why = "nothing was found over it";
                return null;
            }
            return pieces;
        }
    }
}
