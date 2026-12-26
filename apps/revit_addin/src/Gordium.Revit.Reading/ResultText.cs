using System.Globalization;
using System.Text;
using System.Text.Json;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

/// <summary>The words "Check my project" shows: a headline, what was checked, the rows that matter.</summary>
/// <param name="Headline">The worker's overall state and its summary line (never a count of the add-in's own).</param>
/// <param name="Checked">The phase and design options checked.</param>
/// <param name="Main">The groups, in the worker's order, every failure and every row that needs review in full.</param>
/// <param name="Inside">What the inside reader left out, list by list.</param>
/// <param name="Outline">The dialog's first view: each group's heading with its count, and every failure in full (the
/// rest is <see cref="Main"/>, under "Show details").</param>
public sealed record ResultWords(string Headline, string Checked, string Main, string Inside, string Outline = "")
{
    /// <summary>The check's counts as the pane says them (ResultModel.CountsSaid), said under the worker's line in the
    /// log with what each counts, so "822 to review" there is never read against "1,837 results" in the pane as two
    /// answers to one question (Europa's recording, 2026-12-02); "" for none.</summary>
    public string Counts { get; init; } = "";

    /// <summary>All of it, as one text (the log's copy).</summary>
    public override string ToString() => Headline
        + (Counts.Length > 0 ? $"\n{PaneWords.WholeCheck}{Counts}. {PaneWords.CountsMean}" : "")
        + $"\n{Checked}\n\n{Main}" + (Inside.Length > 0 ? $"\n\n{Inside}" : "");
}

/// <summary>
/// A check_site answer as the Revit dialog's words (reading design note, section 9). Nothing is ever shown kinder than
/// the worker said: the headline is the worker's own state and summary; each row carries its own verdict as the
/// add-in reads it (a status word it doesn't know is needs review, its word kept); the groups are the worker's, in its
/// order, with its counts. A row that fails, needs review or isn't checked is never cut; only rows that comply or don't
/// apply are, past <c>maxOtherRows</c>, with "N more (in the log)".
/// </summary>
public static class ResultText
{
    /// <summary>The words for the overall state.</summary>
    public static string StateWords(Verdict state) => state switch
    {
        Verdict.Complies => "Complies",
        Verdict.DoesNotComply => "Does not comply",
        Verdict.NotChecked => "Not checked",
        _ => "Needs review",
    };

    /// <summary>A row's verdict as shown beside it; a word the add-in doesn't know is shown as needs review, with the
    /// worker's word.</summary>
    public static string RowWords(CheckItem row) => !Verdicts.IsKnown(row.StatusWord)
        ? $"needs review (the checker said \"{row.StatusWord}\")"
        : row.Status switch
        {
            Verdict.Complies => "complies",
            Verdict.DoesNotComply => "DOES NOT COMPLY",
            Verdict.NotChecked => "not checked",
            Verdict.NotApplicable => "not applicable",
            Verdict.MetAsStated => "met (as you stated)",
            _ => "needs review",
        };

    /// <summary>Whether a row may be cut from the dialog: only one that complies or doesn't apply (with its reason).</summary>
    public static bool MayCut(CheckItem row) => Verdicts.IsKnown(row.StatusWord) && row.Status is Verdict.Complies or Verdict.NotApplicable;

    /// <param name="result">The worker's answer.</param>
    /// <param name="phase">The phase checked (its name), or null for a model with no phases.</param>
    /// <param name="options">The design options checked ("set: option").</param>
    /// <param name="inside">The interior read, for its not-read lists; null when none.</param>
    /// <param name="element">A Revit UniqueId as the architect finds it (Revit's element id); null keeps the UniqueId.</param>
    /// <param name="maxOtherRows">How many rows that comply or don't apply are shown in all before the rest are cut.</param>
    /// <param name="street">The street line the check was sent with, in words (ProjectPrepared.Street): named in
    /// <see cref="ResultWords.Checked"/>, so a wrong edge picked is seen.</param>
    /// <param name="phaseWhy">Why the phase checked is the one it is (ProjectPrepared.PhaseWhy), or null.</param>
    /// <param name="ground">The ground read from a Toposolid, in words (ResultText.GroundWords, from ProjectPrepared.Ground), or null.</param>
    public static ResultWords Format(CheckResult result, string? phase, IReadOnlyList<string> options, InteriorReadResult? inside,
                                     Func<string, string?>? element = null, int maxOtherRows = 30, string? street = null,
                                     string? phaseWhy = null, string? ground = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(options);
        var headline = Headline(result);
        var checkedWords = CheckedWords(phase, options, street, phaseWhy, result.AfterRestart, ground);
        var rows = result.Items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var budget = maxOtherRows;
        var main = new StringBuilder();
        var outline = new StringBuilder();
        foreach (var g in result.Groups)
        {
            if (main.Length > 0)
                main.Append('\n');
            main.Append($"{g.Title} ({g.Count})\n");
            outline.Append($"{g.Title} ({g.Count})\n");
            foreach (var id in g.Items.Where(id => rows[id].Status == Verdict.DoesNotComply))
                outline.Append("  - ").Append(Row(rows[id], element)).Append('\n');
            if (g.Lines.Count == 0)
                List(main, g.Items.Select(id => rows[id]), "  ", ref budget, element);
            else
                foreach (var line in g.Lines)
                {
                    main.Append($"  {line.Title}\n");
                    List(main, line.Items.Select(id => rows[id]), "    ", ref budget, element);
                }
        }
        return new ResultWords(headline, checkedWords, main.ToString().TrimEnd('\n'), InsideWords(inside), outline.ToString().TrimEnd('\n'));
    }

    /// <summary>The worker's state and its summary line: "Does not comply: 4 do not comply · ...".</summary>
    public static string Headline(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return $"{StateWords(result.State)}: {result.Summary}";
    }

    /// <summary>A phase by its name: "the New Construction phase"; a name that says phase itself, as it is, quoted
    /// ("\"Phase 2\"", never "the Phase 2 phase").</summary>
    public static string PhaseWords(string phase) =>
        System.Text.RegularExpressions.Regex.IsMatch(phase, @"\bphase", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            ? $"\"{phase}\"" : $"the {phase} phase";

    /// <summary>What was checked: the phase (with why it is that one: PhaseChecked), the design options and the street
    /// line; and, for an answer from a checker restarted for this check (<paramref name="restarted"/>: Gordium's files
    /// changed on disk, GOD-189), <see cref="CheckerRestart.Done"/>.</summary>
    public static string CheckedWords(string? phase, IReadOnlyList<string> options, string? street, string? phaseWhy = null,
                                      bool restarted = false, string? ground = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return CheckedLine(phase, options, street, phaseWhy, restarted) + (ground is null ? "" : "\n" + ground);
    }

    /// <summary>Details' line for a Toposolid (or older topography surface) read as the lot's ground and so not counted
    /// as a possible building (<see cref="ReadResult.Ground"/>; GOD-244), as Gordium's reading for the architect to
    /// confirm, with how to have a part measured, and only that: walls, and floors under a wall or a roof (their boxes
    /// overlapping; a floor only against the house's face is a site slab, SiteSlabs: review round 2),
    /// are building parts (SiteReader.IsBuildingPart, SiteSlabs); a mass, or a floor apart from the house, is left out,
    /// never measured, and only holds the rules it could change for review (review round 1: "a floor or a mass" promised
    /// a measurement Gordium never makes). Said as what was done, "not counted as a possible building", never "taken as
    /// the ground": zoning's grade still comes from the spot grades or the flat ground stated, never from the Toposolid.
    /// Named by its type (Revit giving a Toposolid no name of its own) and Revit's id, which Select by ID finds (review
    /// round 2: a type alone names no one element); no "Ground:" label, which read as the grade's source (review round 2).
    /// Short, to be taken in at a glance (the orchestrator, 2026-12-25): what shaped into it isn't checked, and the one
    /// way to have it measured; what drawn on its own is left out, the pane already says elsewhere. "As part of the
    /// building", not "for zoning": shown with zoning off too (shipped builds, ZoningSwitch), and Table 504.3's height
    /// reads the same buildings (building_height._top); egress still reads the Toposolid as the finished ground near
    /// windows and doors (GroundReader), never said to ignore it (the wording skeptic, 2026-12-25).</summary>
    public static string GroundWords(bool toposolid, string? type, long? id)
    {
        var said = string.Join(", ", new[] { type is { Length: > 0 } t ? $"type {t}" : null,
                                             id is { } n ? $"id {n.ToString(CultureInfo.InvariantCulture)}" : null }
                                         .Where(x => x is not null));
        return $"The {(toposolid ? "Toposolid" : "topography surface")}{(said.Length > 0 ? $" ({said})" : "")} covers the " +
               "lot, so Gordium doesn't count it as a building. To confirm: anything shaped into it, such as a podium or " +
               "plinth, isn't measured as part of the building. Model that with walls, or with floors under the house's walls or roof, so " +
               "it's measured with the building.";
    }

    private static string CheckedLine(string? phase, IReadOnlyList<string> options, string? street, string? phaseWhy, bool restarted)
    {
        return "Checked: " + (phase is null ? "the model (it has no phases)"
                              : PhaseWords(phase) + (phaseWhy is null ? "" : $" ({phaseWhy})")) + "; design options: " +
               (options.Count == 0 ? "the main model (no design options)" : "the main model and " + string.Join(", ", options)) +
               (street is null ? "" : $"; street line: {street}") + "." + (restarted ? " " + CheckerRestart.Done : "");
    }

    private static void List(StringBuilder s, IEnumerable<CheckItem> items, string indent, ref int budget, Func<string, string?>? element)
    {
        var cut = 0;
        foreach (var row in items)
        {
            if (MayCut(row))
            {
                if (budget <= 0)
                {
                    cut++;
                    continue;
                }
                budget--;
            }
            s.Append(indent).Append("- ").Append(Row(row, element)).Append('\n');
        }
        if (cut > 0)
            s.Append(indent).Append($"{cut} more (in the log)\n");
    }

    /// <summary>One row: its verdict, its name, measured against allowed and how far off (or the checker's reason),
    /// and the Revit elements it is about; the words the results panel shows too (<see cref="ResultRows.Row"/>).</summary>
    public static string Row(CheckItem row, Func<string, string?>? element = null) => ResultRows.Row(row).Line(element);

    /// <summary>A reason whose "; "-separated parts repeat (one per building: "a building has a curved edge (not
    /// measured yet)" twelve times) said once each, in the order first said, with how many times ("(x12)"). Nothing
    /// is dropped: every distinct part stays, and the count says how many there were.</summary>
    public static string? Once(string? reason)
    {
        if (reason is null)
            return null;
        var parts = reason.Split("; ");
        if (parts.Length == parts.Distinct(StringComparer.Ordinal).Count())
            return reason;
        var counts = parts.GroupBy(p => p, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return string.Join("; ", parts.Distinct(StringComparer.Ordinal).Select(p => counts[p] > 1 ? $"{p} (x{counts[p]})" : p));
    }

    /// <summary>The Revit elements a row is about: a zoning row's <c>objects</c> (the lot and the buildings), an
    /// egress row's <c>part.id</c> as the element's own UniqueId (<see cref="ElementFacts.UidOf"/>: the checker names a
    /// window's part "&lt;uid&gt; (window)", an escape opening's "&lt;uid&gt; (escape opening)", a sleeping room's
    /// "&lt;uid&gt; (sleeping room)", a corridor's further dead end "&lt;uid&gt; (dead end 2)", a sketched stair's run
    /// "&lt;uid&gt;:run2"; GOD-230: none of those is a UniqueId, so
    /// Show, Select and the selection strip found nothing for them).</summary>
    public static IReadOnlyList<string> Elements(JsonElement raw)
    {
        var ids = new List<string>();
        if (raw.TryGetProperty("objects", out var o) && o.ValueKind == JsonValueKind.Array)
            ids.AddRange(o.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
        // a part that names no element of the model (the escape openings the model may leave out: its "no_element"):
        // nothing to show, so no "Show in model" on its row (live eval of GOD-214: it said its elements aren't there)
        if (raw.TryGetProperty("part", out var p) && p.ValueKind == JsonValueKind.Object
            && !(p.TryGetProperty("no_element", out var none) && none.ValueKind == JsonValueKind.True)
            && p.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            && ElementFacts.UidOf(id.GetString()!) is var element && !ids.Contains(element))
            ids.Add(element);           // a window, escape opening, sleeping room or stair run: its own element
        return ids;
    }

    /// <summary>The inside's not-read lists, each reason in full, and how many values were left out.</summary>
    public static string InsideWords(InteriorReadResult? inside)
    {
        if (inside is null)
            return "";
        var s = new StringBuilder();
        foreach (var (what, why) in new[]
                 {
                     ("Rooms", inside.RoomsNotRead), ("Windows and doors", inside.OpeningsNotRead), ("Stairs", inside.StairsNotRead),
                     ("Doors", inside.DoorsNotRead), ("Guards", inside.GuardsNotRead),
                 })
        {
            if (why.Count == 0)
                continue;
            // the stairs found are read flight by flight, never as all the stairs: said so, then why they may not be all
            s.Append(what == "Stairs" && inside.StairsFound > 0
                ? $"Stairs: {inside.StairsFound} {(inside.StairsFound == 1 ? "flight" : "flights")} found and read, but not " +
                  "known to be every stair (each stair rule needs review for the rest):\n"
                : $"{what} not read from the model:\n");
            foreach (var w in why)
                s.Append($"  - {w}\n");
        }
        // each "has none" tick set Yes but not used (has_none_held, GOD-223; Revit eval of #695): the lists' say theirs
        // above, in their own lines; a claim's is here, every reason in full
        foreach (var t in inside.Ticks.Where(t => !t.Kind.IsList && HasNone.HeldWhy(t) is not null))
        {
            s.Append($"\"{t.Kind.Mark.Name}\" is Yes, but isn't used:\n");
            foreach (var w in t.Conflicts.Concat(t.Blockers))
                s.Append($"  - {w}\n");
        }
        if (inside.Notes.Count > 0)
            s.Append($"{inside.Notes.Count} values left out of what was read (each in the log).\n");
        return s.ToString().TrimEnd('\n');
    }
}
