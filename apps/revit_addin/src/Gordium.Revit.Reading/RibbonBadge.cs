using System.Globalization;

namespace Gordium.Revit.Reading;

/// <summary>What the ribbon's Check project button says about the last check shown (the UI design pass, change 13).</summary>
public enum BadgeKind
{
    /// <summary>Nothing checked yet, a check that didn't finish, or one that sent nothing (a fact to set first): the
    /// plain icon, no badge.</summary>
    NotChecked,
    /// <summary>Results that still stand for the model, something failing or open: the badge leads with the fails (GOD-30,
    /// the pane design pass), a red "✕ 2", or with none failing an amber "?"; how many need review is the tooltip's to say,
    /// in words (a bare "99+" read like unread mail).</summary>
    Counts,
    /// <summary>Every result complies or doesn't apply, the checker's overall state is "complies", and at least one
    /// result complies: the plain icon (never green: UI polish change 42), the tooltip saying the counts.</summary>
    Complies,
    /// <summary>No result fails or needs review, yet the checker doesn't say the check complies (every rule set
    /// aside, or no rows): an amber "?", never the pass colour.</summary>
    Unclear,
    /// <summary>The model changed after the check: a clock, never the counts as if they were current.</summary>
    Stale,
}

/// <summary>The badge on Check project and its tooltip: counts of the checker's own rows by rule, each rule once at its
/// worst place (Ben's decision 5 of 2026-12-06), never a figure of the add-in's (the UI design pass, change 13).</summary>
/// <param name="Kind">What is drawn.</param>
/// <param name="Fails">Rules that do not comply in some place (0 unless <see cref="BadgeKind.Counts"/>).</param>
/// <param name="Review">Rules whose worst place needs review, those for architect review or not checked included (0
/// unless <see cref="BadgeKind.Counts"/>): said in the tooltip, never drawn as a number.</param>
/// <param name="ToolTip">The tooltip: the counts in words (the failing places in brackets), or why there are none.</param>
public sealed record BadgeState(BadgeKind Kind, int Fails, int Review, string ToolTip);

/// <summary>
/// The ribbon's status badge (docs/revit/ui_design_pass.md, changes 13 to 15), Revit-free so it is tested: from what
/// the Gordium pane shows, what Check project's 32 px icon carries (a red "✕ N" of the rules that fail, or with none
/// failing an amber "?" while anything needs review (GOD-30: the badge leads with fails; the waiting count is the
/// tooltip's, in words), a clock once the model changed, the plain icon (never green) when nothing fails or needs review
/// and the checker says the project complies) and the tooltip saying it in words ("Last check 21:24: does not comply. 2
/// rules fail; 416 need review."). The add-in swaps the button's LargeImage
/// and ToolTip at runtime (BadgeButton). Every count is of the checker's rows as the pane places them
/// (<see cref="ResultList.Place"/>), said by rule, each rule at its worst place; a stale answer shows only the clock, never its counts as current.
/// </summary>
public static class RibbonBadge
{
    /// <summary>The badge for what the pane shows: <paramref name="model"/> null when nothing was checked (a fact to
    /// set first, <paramref name="missing"/> of them; a check that failed: <paramref name="failed"/>).</summary>
    public static BadgeState Of(ResultModel? model, DateTime checkedAt, int missing = 0, bool failed = false)
    {
        if (failed)
            return new(BadgeKind.NotChecked, 0, 0, "The last check didn't finish. Click to check again.");
        if (model is null)
            return new(BadgeKind.NotChecked, 0, 0, missing > 0
                ? $"Not checked yet: {Count(missing, "thing", "things")} to set first. Click to set {(missing == 1 ? "it" : "them")}."
                : NotCheckedTip);
        var at = checkedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (model.Stale is not null)
            return new(BadgeKind.Stale, 0, 0, PaneWords.StaleBadgeTip(model.StaleKind ?? StaleReason.ModelChanged, at));
        var placed = ResultList.Place(model);
        // counted by rule, each rule once at its worst place (Ben's decision 5 of 2026-12-06; review round 9: the ribbon
        // said "3 fails" over one rule failing at 3 doors while the pane beside it said "1 rule fails (3 places)"). The
        // places sorted as the pane lists them (a row read more cautiously is never counted kinder than its section)
        static int Kind(ListRow r) => r.Section switch
        {
            ListSection.Fails => 0,
            ListSection.Review or ListSection.ByHand => 1,
            // met as stated rests on the architect's word: worse than complies, as the pane ranks it (RuleCounts.Worst;
            // review round 10: a rule complying here and met as stated there is "met", never "complies")
            ListSection.Complies when r.Row.Tone == Tone.Met => 2,
            ListSection.Complies when r.Row.Tone == Tone.Complies => 3,
            _ => 4,
        };
        var worst = placed.GroupBy(r => r.Row.RuleKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Min(Kind), StringComparer.Ordinal);
        int Rules(int kind) => worst.Count(w => w.Value == kind);
        var fails = Rules(0);
        var failPlaces = placed.Count(r => Kind(r) == 0);
        var review = Rules(1);
        int met = Rules(2), complies = Rules(3), aside = Rules(4);
        // the counts the pane's verdict says, where the answer has its views (the calm pane's safety rule 4: one count,
        // RuleWork, for the verdict, the badge and the exports: the Summary and Excel in PR C): every rule of the answer, each once at its worst
        if (model.Views is { Source: not null, Work: { } work })
        {
            int Settled(Gordium.Worker.Verdict v) => work.Settled.FirstOrDefault(t => t.Verdict == v)?.Rules ?? 0;
            (fails, failPlaces, review) = (work.Fails.Count, work.FailPlaces, work.Review);
            (met, complies, aside) = (Settled(Gordium.Worker.Verdict.MetAsStated), Settled(Gordium.Worker.Verdict.Complies),
                                      Settled(Gordium.Worker.Verdict.NotApplicable));
        }
        var said = new List<string>();
        // the first count names rules, the rest follow it ("1 rule fails (3 places), 2 need review")
        string First(int n) => said.Count == 0 ? RuleCounts.RulesWords(n) : n.ToString(CultureInfo.InvariantCulture);
        if (fails > 0)
            said.Add(RuleCounts.FailWords(fails, failPlaces));
        if (review > 0)
            said.Add($"{First(review)} need{(review == 1 ? "s" : "")} review");
        if (complies > 0)
            said.Add($"{First(complies)} compl{(complies == 1 ? "ies" : "y")}");
        if (met > 0)
            said.Add($"{First(met)} met (as you stated)");
        if (aside > 0)
            said.Add($"{First(aside)} not applicable");
        var words = said.Count == 0 ? "no results" : string.Join("; ", said);
        // the verdict word is the pane's own (CalmPane.Verdict), never worked out again here (GOD-30 review round 1: the
        // checker's "does not comply" with no failing row the add-in can show is never softened to "needs review")
        var verdict = CalmPane.Verdict(model, checkedAt).Title;
        // its first letter lowered after the clock ("complies with the rules Gordium checks": its name kept)
        var word = char.ToLowerInvariant(verdict[0]) + verdict[1..];
        // the verdict first, as the pane's verdict line says it (GOD-30: "Last check 21:24: does not comply. 2 rules fail;
        // 416 need review."), the counts in rules (decision 1 of the design pass: the badge, Summary and Excel count rules)
        if (fails > 0 || review > 0)
            return new(BadgeKind.Counts, fails, review,
                       $"{LastCheck(at)}: {word}. {Sentence(words)}. {Again}");
        // part of the code checked (zoning only): the pane says Needs review with how to finish (CalmPane.PartWords), so
        // the badge never says Complies (review round 2 of the calm pane)
        if (model.Views?.Sets is { IsAll: false } sets)
        {
            return new(BadgeKind.Unclear, 0, 0,
                       $"{LastCheck(at)}: {word}. {Sentence(words)}; {CalmPane.PartWords(sets).TrimEnd('.')}{(model.State == Gordium.Worker.Verdict.Complies ? "" : "; the checker says " + ResultText.StateWords(model.State).ToLowerInvariant())}. {Again}");
        }
        // the plain icon only where the pane itself says Complies
        if (model.State == Gordium.Worker.Verdict.Complies && complies > 0 && verdict == CalmPane.ComplyTitle)
            return new(BadgeKind.Complies, 0, 0, $"{LastCheck(at)}: {word}. {Sentence(words)}. {Again}");
        return new(BadgeKind.Unclear, 0, 0,
                   $"{LastCheck(at)}: {word}. {Sentence(words)}; the checker says {ResultText.StateWords(model.State).ToLowerInvariant()}. {Again}");
    }

    private static string LastCheck(string at) => $"Last check {at}";

    private const string Again = "Click to check again.";

    /// <summary>The counts as a sentence: its first letter capital ("2 rules fail …", "No results").</summary>
    private static string Sentence(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];

    /// <summary>Check project's own tooltip, before any check (RibbonPlan's).</summary>
    public static string NotCheckedTip => RibbonPlan.Buttons(false).First(b => b.Id == RibbonPlan.CheckProject).ToolTip;

    private static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    /// <summary>A count as its pill says it: up to 99, then "99+" (the tooltip says the exact count).</summary>
    public static string Pill(int n) => n > 99 ? "99+" : n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The fails' pill: "✕2", "✕99+" (the cross a glyph of the pill's own font, a pixel apart from the count).</summary>
    public static string FailPill(int fails) => "✕" + Pill(fails);

    /// <summary>The status a badge is drawn in at 16 px (one dot: the worst there is), or null for none.</summary>
    public static PanelStatus? Dot(BadgeState badge)
    {
        ArgumentNullException.ThrowIfNull(badge);
        return badge.Kind switch
        {
            BadgeKind.Counts => badge.Fails > 0 ? PanelStatus.Fails : PanelStatus.Review,
            // never green (UI polish change 42): a glance can't say what Gordium didn't check, so "all comply" is the
            // pane's to say, beside it; the tooltip says the counts, the icon stays plain
            BadgeKind.Complies => null,
            BadgeKind.Unclear => PanelStatus.Review,
            BadgeKind.Stale => PanelStatus.Stale,
            _ => null,
        };
    }

    // ---- drawing ------------------------------------------------------------------------------------------------

    // a 5 x 7 pixel font: the digits, "+" and "?" (each row's five pixels, left first)
    private static readonly Dictionary<char, string[]> Font = new()
    {
        ['0'] = [".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###."],
        ['1'] = ["..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###."],
        ['2'] = [".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####"],
        ['3'] = ["####.", "....#", "....#", ".###.", "....#", "....#", "####."],
        ['4'] = ["...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#."],
        ['5'] = ["#####", "#....", "####.", "....#", "....#", "#...#", ".###."],
        ['6'] = ["..##.", ".#...", "#....", "####.", "#...#", "#...#", ".###."],
        ['7'] = ["#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#..."],
        ['8'] = [".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###."],
        ['9'] = [".###.", "#...#", "#...#", ".####", "....#", "...#.", ".##.."],
        ['+'] = [".....", "..#..", "..#..", "#####", "..#..", "..#..", "....."],
        ['?'] = [".###.", "#...#", "....#", "...#.", "..#..", ".....", "..#.."],
        ['✕'] = [".....", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "....."],
    };

    private const int PillHeight = 11;

    /// <summary>Check project's icon with its badge, at <paramref name="size"/> px (16 or 32) in a theme: straight
    /// RGBA, row by row, top first (as <see cref="RibbonIcons.Pixels"/>). At 32 px: one pill at the top right, a red
    /// "✕ N" of the rules that fail, else an amber "?" (something needs review, nothing fails: GOD-30, the count is the
    /// tooltip's), or a clock; at 16 px one dot of the worst. No badge: the plain icon.</summary>
    public static byte[] Pixels(BadgeState badge, int size, PanelTheme theme)
    {
        ArgumentNullException.ThrowIfNull(badge);
        var px = RibbonIcons.Pixels(RibbonIcons.CheckProject, size, theme);
        var colours = PanelTokens.Colours(theme);
        var ring = colours[PanelTokens.BgSurface];
        if (Dot(badge) is not { } worst)
            return px;
        if (size == 16)
        {
            Disc(px, size, 12, 4, 4.5, ring);
            Disc(px, size, 12, 4, 3.5, colours[StatusLook.Colour(worst)]);
            return px;
        }
        if (size != 32)
            throw new ArgumentOutOfRangeException(nameof(size), size, "Revit's ribbon icons are 16 or 32 px");
        switch (badge.Kind)
        {
            case BadgeKind.Counts when badge.Fails > 0:
                // the fails lead, in words a glance reads: "✕ 2" in the fail red (GOD-30; never the review count beside it)
                var fail = FailPill(badge.Fails);
                DrawPill(px, size, size - PillWidth(fail), 0, fail, colours[PanelTokens.StatusFail], ring);
                break;
            case BadgeKind.Counts:
            case BadgeKind.Unclear:
                DrawPill(px, size, size - PillWidth("?"), 0, "?", colours[PanelTokens.StatusReview], ring);
                break;
            case BadgeKind.Stale:
                Disc(px, size, 26, 6, 6.5, ring);
                Disc(px, size, 26, 6, 5.5, colours[PanelTokens.StatusStale]);
                Stroke(px, size, [(26, 2.6), (26, 6), (28.4, 7.6)], 0.8, ring);
                break;
        }
        return px;
    }

    /// <summary>The badge's icon as a PNG file's bytes (as <see cref="RibbonIcons.Png"/>).</summary>
    public static byte[] Png(BadgeState badge, int size, PanelTheme theme) => RibbonIcons.EncodePng(Pixels(badge, size, theme), size);

    /// <summary>A pill's width in pixels: 3 of padding each side of its characters (5 wide, 1 apart), at least round.</summary>
    internal static int PillWidth(string text) => Math.Max(PillHeight, 6 + text.Length * 6 - 1);

    private static void DrawPill(byte[] px, int size, int left, int top, string text, Rgb ink, Rgb paper)
    {
        // the ring (the surface colour, a pixel round it, so the pill reads over the icon's strokes), then the pill
        RoundRect(px, size, left - 1, top - 1, PillWidth(text) + 2, PillHeight + 2, paper);
        RoundRect(px, size, left, top, PillWidth(text), PillHeight, ink);
        var x = left + (PillWidth(text) - (text.Length * 6 - 1)) / 2;
        foreach (var ch in text)
        {
            var rows = Font[ch];
            for (var j = 0; j < 7; j++)
                for (var i = 0; i < 5; i++)
                    if (rows[j][i] == '#')
                        Paint(px, size, x + i, top + 2 + j, paper, 1);
            x += 6;
        }
    }

    // a rectangle with fully round ends (radius half its height), anti-aliased by 8 x 8 samples a pixel
    private static void RoundRect(byte[] px, int size, int left, int top, int width, int height, Rgb ink)
    {
        var r = height / 2.0;
        Fill(px, size, (sx, sy) =>
        {
            var cx = Math.Clamp(sx, left + r, left + width - r);
            var cy = top + r;
            var dx = sx - cx;
            var dy = sy - cy;
            return dx * dx + dy * dy <= r * r;
        }, ink);
    }

    private static void Disc(byte[] px, int size, double cx, double cy, double r, Rgb ink) =>
        Fill(px, size, (sx, sy) => (sx - cx) * (sx - cx) + (sy - cy) * (sy - cy) <= r * r, ink);

    private static void Stroke(byte[] px, int size, (double X, double Y)[] points, double half, Rgb ink) =>
        Fill(px, size, (sx, sy) =>
        {
            for (var k = 0; k + 1 < points.Length; k++)
                if (Distance(sx, sy, points[k], points[k + 1]) <= half)
                    return true;
            return false;
        }, ink);

    private static void Fill(byte[] px, int size, Func<double, double, bool> inside, Rgb ink)
    {
        const int sub = 8;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var hits = 0;
                for (var j = 0; j < sub; j++)
                    for (var i = 0; i < sub; i++)
                        if (inside(x + (i + 0.5) / sub, y + (j + 0.5) / sub))
                            hits++;
                if (hits > 0)
                    Paint(px, size, x, y, ink, hits / (double)(sub * sub));
            }
    }

    private static void Paint(byte[] px, int size, int x, int y, Rgb ink, double a)
    {
        if (x < 0 || y < 0 || x >= size || y >= size)
            return;
        RibbonIcons.Over(px, (y * size + x) * 4, ink, a);
    }

    private static double Distance(double x, double y, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        var t = len2 == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / len2, 0, 1);
        double ex = x - (a.X + t * dx), ey = y - (a.Y + t * dy);
        return Math.Sqrt(ex * ex + ey * ey);
    }
}
