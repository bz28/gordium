using System.Text.RegularExpressions;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// A result's detail as the UI polish lays it out (changes 28 to 32; Ben approved 2026-11-23): a one-line headline of
// what is needed with the action beside it, the checker's own words behind "Why?", one cite under the title, the first
// quote of the law shown with the rest folded, and "Measured against the limit" only when something was measured.
// GOD-12 items 3 and 2a (2026-12-16): no "What to do" box: a page with several asks lists them inside the headline box
// (so no ask is lost), with the checker's hint; a page to check by hand has the saved "Done, I checked it" tick in the
// headline box (it never makes the rule pass); the in-memory "Mark as looked at" and the general "Check again" step are
// gone (the header's button checks again, and a stale page says to first). Revit-free and tested; DetailView only draws
// it. The rules: every word here is the checker's (its asks' headlines, its hint, its reason, its quotes and links) or a
// fixed sentence of the pane's; nothing ever says a result will pass; nothing measured is never shown as measured.

/// <summary>What the callout's one button does.</summary>
public enum CalloutAction
{
    /// <summary>No button (a judgment, a hand check: the words are the action).</summary>
    None,

    /// <summary>The result's questions answered on the page itself (design pass section 12, Decision 6, Ben 2026-12-20):
    /// each its own control under the headline, saved by the pane foot's one Save. No button: never sent elsewhere.</summary>
    Answer,

    /// <summary>Show the result's elements in the model.</summary>
    Show,
}

/// <summary>The detail page's parts, in its order.</summary>
/// <param name="Cite">The one cite under the title: the element and the section ("APARTMENT SOUTH L1 (1) · BCNYS
/// 1006.2.1"), or "" when the result names neither.</param>
/// <param name="Headline">The callout's one line of what is needed (the checker's ask's headline when it asks one
/// thing), or null for a result that is settled (no callout).</param>
/// <param name="Action">The callout's button.</param>
/// <param name="ActionWords">Its words ("Answer 2 questions", "Show in model"), or null.</param>
/// <param name="Asks">What the headline box lists under its headline (GOD-12 item 3): each of the checker's asks when it
/// asks more than one ("Start with these N things": exactly N), else none; the checker's hint is <see cref="DetailPage.Hint"/>,
/// a plain line apart, never one of the N (review round 1).</param>
/// <param name="ShowMeasured">Whether "Measured against the limit" is shown: only when a figure was measured.</param>
/// <param name="FirstQuote">The law's first quote, shown, or null when none was sent.</param>
/// <param name="MoreQuotes">The rest, folded.</param>
/// <param name="MoreWords">The fold's words ("2 more quotes"), or null when there are none.</param>
/// <param name="Open">The link "Open the code" opens (the checker's first), or null.</param>
/// <param name="OpenWords">"Open the code at p.315".</param>
/// <param name="OtherLinks">The checker's other links, in the fold.</param>
/// <param name="NoLink">What the page says when the checker sent no link, or null.</param>
public sealed record DetailPage(string Cite, string? Headline, CalloutAction Action, string? ActionWords,
                                IReadOnlyList<string> Asks, bool ShowMeasured, LawQuote? FirstQuote,
                                IReadOnlyList<LawQuote> MoreQuotes, string? MoreWords, LawLink? Open, string? OpenWords,
                                IReadOnlyList<LawLink> OtherLinks, string? NoLink)
{
    /// <summary>The saved "Done, I checked it" tick in the headline box (GOD-12 item 2a: the same tick as the row's in the
    /// tree, kept in the project), whether it is ticked; null when the result doesn't offer it (HandChecks.Offered). It
    /// never makes the rule pass.</summary>
    public bool? Done { get; init; }

    /// <summary>The checker's hint for the result, a plain line in the headline box before the asks (never a bullet, so
    /// the bullets are exactly the N things the headline counts: review round 1 of GOD-12 PR 4), or null.</summary>
    public string? Hint { get; init; }

    /// <summary>The headline box's lines after the headline, as plain text: the hint, each ask "• …", then the tick.</summary>
    public IReadOnlyList<string> BoxLines() =>
        [.. Hint is { } hint ? new[] { hint } : [], .. Asks.Select(a => "• " + a), .. Done is { } done ? new[] { $"[{(done ? "x" : " ")}] {HandChecks.TickWords}" } : []];

    /// <summary>The page as plain text, top to bottom (what the tests read).</summary>
    public string Text()
    {
        var s = new List<string> { "CITE: " + Cite };
        if (Headline is not null)
        {
            s.Add("HEADLINE: " + Headline + (ActionWords is null ? "" : $" [{ActionWords}]"));
            s.AddRange(BoxLines().Select(x => "  " + x));
        }
        s.Add("MEASURED: " + (ShowMeasured ? "shown" : "not shown"));
        if (FirstQuote is not null)
            s.Add($"QUOTE: \"{FirstQuote.Text}\"" + (FirstQuote.Where is null ? "" : $" ({FirstQuote.Where})"));
        if (MoreWords is not null)
            s.Add("FOLDED: " + MoreWords);
        if (OpenWords is not null)
            s.Add("OPEN: " + OpenWords);
        if (NoLink is not null)
            s.Add(NoLink);
        return string.Join("\n", s);
    }
}

public static class DetailPages
{
    /// <summary>Over the questions a result's page answers in place (design pass section 12).</summary>
    public const string NeedsWords = "To decide this, Gordium needs";

    /// <summary>A question on a page whose results are out of date: no answer is chosen against an old check.</summary>
    public const string StaleAnswerWords = "Out of date: run the check again, then answer it here.";

    /// <summary>A question whose answer is typed or ticked from a list: answered on its question card.</summary>
    public const string AnswerInListWords = "Typed or ticked from a list: answer it on its question card under Needs input.";

    /// <summary>The callout's headline when the checker asks more than one thing for a result: what to do first, never
    /// that doing it decides the result (the checker's reason may name more: it is behind "Why?"). Then what to do, by
    /// what is asked (review round 4 of GOD-12 PR 5): every ask a question, the questions card's Save (which checks
    /// again itself); else CheckWords.RunAgain, never the header button's name (review round 5).</summary>
    public static string Several(int n, bool questionsOnly) =>
        $"Gordium can't decide this result yet. Start with these {n} things, then " +
        (questionsOnly ? "save your answers." : $"{CheckWords.RunAgain}.");

    /// <summary>The callout's headline when every one of several asks is for a person to look at: never "then check
    /// again", which by itself changes nothing for these (egress UI audit, finding 2); "yet", as a later check may decide
    /// it (review round 1).</summary>
    public static string SeveralByHand(int n) => $"Gordium can't decide this result yet. Look at these {n} things yourself.";

    /// <summary>Whether an ask is for a person to look at (to measure, to decide, the code's words to check, an open
    /// question about the law): a
    /// check again with nothing changed doesn't decide it (some a later check can, once the design or a fact Gordium
    /// reads changes).</summary>
    public static bool ByHand(FixKind kind) => kind is FixKind.Measure or FixKind.Decide or FixKind.Confirm or FixKind.OpenQuestion;

    /// <summary>The section "Why?" opens on.</summary>
    public const string WhyHeading = "In the checker's words";

    /// <summary>The page of <paramref name="d"/> (the detail as Details.Of makes it), the row <paramref name="row"/>,
    /// and <paramref name="cards"/>: the What to fix cards that list the row (the checker's asks for it,
    /// <see cref="ResultViews.CardsOf"/>), in their order; <paramref name="done"/>: the row's saved "Done, I checked it"
    /// tick where the tree offers it (TreeMark.Done), drawn in the headline box, or null.</summary>
    public static DetailPage Of(ResultDetail d, ListRow row, IReadOnlyList<FixCard> cards, bool? done = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cards);
        var r = row.Row;
        var asks = cards.Where(c => c.Kind is not (FixKind.Fails or FixKind.NotChecked or FixKind.Done)).ToList();
        var inModel = d.Elements.Where(e => e.InModel).ToList();
        string? headline;
        var action = CalloutAction.None;
        string? actionWords = null;
        var list = new List<string>();
        // a result only a person can settle: every ask a check by hand, or none (never one that fails)
        var byHand = row.Section != ListSection.Fails && asks.All(a => ByHand(a.Kind));
        switch (row.Section)
        {
            case ListSection.Complies:
                headline = null;                                  // settled: no callout, nothing to do
                break;
            case ListSection.Fails:
                // the callout says what to change, once (2026-12-02); nothing listed under it (GOD-12 item 3: the
                // "Or change the design another way" step went with the What to do box)
                headline = Sentence(r.Hint ?? "Change the design so it meets the limit");
                break;
            default:
                if (asks.Count > 0)
                {
                    headline = asks.Count == 1 ? Sentence(AskWords(asks[0])) : byHand ? SeveralByHand(asks.Count)
                        : Several(asks.Count, questionsOnly: asks.All(a => a.Kind == FixKind.Answer));
                    // in the headline box: the hint (a line apart), then every ask when there are several (their headline
                    // says how many: none of them is lost with the What to do box, GOD-12 item 3); one ask is the headline
                    if (asks.Count > 1)
                        list.AddRange(asks.Select(a => Sentence(AskWords(a))));
                    var questions = asks.Count(a => a.Kind == FixKind.Answer);
                    if (questions > 0)
                        (action, actionWords) = (CalloutAction.Answer, null);   // answered on the page (section 12)
                }
                else
                {
                    var notChecked = r.Verdict == Verdict.NotChecked;
                    headline = notChecked ? "Not checked by Gordium yet. Check it by hand against the code's words below."
                        : row.Section == ListSection.ByHand ? "Check it by hand against the code's words below: Gordium doesn't decide this one yet."
                        : "Decide it by hand against the code's words below.";
                }
                break;
        }
        // the one button: answering is in the questions card; else the elements to fix or look at, when the model has them
        if (headline is not null && action == CalloutAction.None && inModel.Count > 0)
            (action, actionWords) = (CalloutAction.Show, "Show in model");
        var measured = d.Bar is not null || d.HowFar is not null || d.Figures.Any(f => f.Measured is not null);
        var more = d.Quotes.Skip(1).ToList();
        var link = d.Links.Count > 0 ? d.Links[0] : null;
        return new DetailPage(Cite(d, inModel), headline, action, actionWords, list, measured,
                              d.Quotes.Count > 0 ? d.Quotes[0] : null, more,
                              more.Count == 0 && d.Links.Count < 2 ? null : MoreWords(more.Count, d.Links.Count - 1),
                              link, link is null ? null : OpenWords(link), [.. d.Links.Skip(1)],
                              link is null ? NoLinkWords(d.Section, d.Quotes.FirstOrDefault()) : null)
               {
                   Done = headline is null ? null : done,                   // the saved tick, in the headline box (GOD-12 item 2a)
                   // the hint where something is left to do, a line apart from the counted asks (a failing result's
                   // hint is its headline already)
                   Hint = headline is null || row.Section == ListSection.Fails || r.Hint is null ? null : Sentence(r.Hint),
               };
    }

    /// <summary>The one cite under the title (change 32): the element when the result is about one, and the first of
    /// the result's sections ("§325-28C, p.72; §325-8 …" → "§325-28C, p.72"); every cite stays in What the code says.</summary>
    private static string Cite(ResultDetail d, IReadOnlyList<DetailElement> inModel)
    {
        var parts = new List<string>();
        if (inModel.Count == 1)
            parts.Add(inModel[0].Name);
        if (d.Section is { } s && s.Split(';')[0].Trim() is { Length: > 0 } first)
            parts.Add(first);
        return string.Join(" · ", parts);
    }

    private static readonly Regex PageOf = new(@"\bp\.\s*(?<p>\d+)\b", RegexOptions.CultureInvariant);

    /// <summary>"Open the code at p.315" (the page the checker's link names), else "Open the code at {citation}".</summary>
    public static string OpenWords(LawLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return PageOf.Match(link.Citation) is { Success: true } m ? $"Open the code at p.{m.Groups["p"].Value}" : $"Open the code at {link.Citation}";
    }

    /// <summary>Where the code's words are when the checker sent no link: "Source: BCNYS 1010.1.1, page 322 of the PDF"
    /// when the first quote says its book and page, else "Section 1010.1.1 (no online link)" (2026-12-02: "No link for
    /// this one: find it at 1010.1.1." read as a fault). The section is the result's first cite.</summary>
    public static string NoLinkWords(string? section, LawQuote? quote)
    {
        var first = section?.Split(';')[0].Trim() is { Length: > 0 } f ? f : null;
        if (first is not null && quote?.Where is { } where && BookPage.Match(where) is { Success: true } m)
            return $"Source: {m.Groups["book"].Value} {first}, page {m.Groups["p"].Value} of the PDF";
        if (first is null)
            return "No online link";
        return (first.StartsWith('§') || first.StartsWith("Section", StringComparison.Ordinal) ? first : "Section " + first) + " (no online link)";
    }

    /// <summary>A quote's book and PDF page as the checker writes them: "1010.1.1, 2025 Building Code of New York State
    /// (BCNYS), PDF p.322".</summary>
    private static readonly Regex BookPage = new(@"\((?<book>[A-Z][A-Z0-9]+)\), PDF p\.\s*(?<p>\d+)\s*$", RegexOptions.CultureInvariant);

    private static string MoreWords(int quotes, int links)
    {
        var parts = new List<string>();
        if (quotes > 0)
            parts.Add(quotes == 1 ? "1 more quote" : $"{quotes} more quotes");
        if (links > 0)
            parts.Add(links == 1 ? "1 more link" : $"{links} more links");
        return string.Join(" and ", parts);
    }

    /// <summary>A headline or step as a sentence: a capital first letter and a full stop (unless it ends in one).</summary>
    /// <summary>What an ask says on the page: its headline, or the checker's words whole where the headline is only their
    /// head, a name ("The interior drawing" of "The interior drawing: the stairs weren't read: the model doesn't say
    /// these are all the stairs (or that there are none)"). The Revit spot-check of GOD-12 saw the box say only "The
    /// interior drawing." with the problem behind Why?, as main's page did (its What to do repeated the name).</summary>
    public static string AskWords(FixCard ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        return ask.Why is { } why && why.Length > ask.Headline.Length + 1 && why.StartsWith(ask.Headline + ":", StringComparison.Ordinal)
            ? why : ask.Headline;
    }

    /// <summary>Whether the page's box already says the checker's words (<see cref="AskWords"/>): then "Why?" would only
    /// say them again, so the page offers none.</summary>
    public static bool SaysWhy(DetailPage page, string? why)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(why))
            return false;
        var said = Sentence(why);
        return page.Headline == said || page.Asks.Contains(said);
    }

    public static string Sentence(string words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var w = PaneWords.Capital(words.Trim());
        if (w.Length == 0 || w[^1] is '.' or '?' or '!')
            return w;
        // a question with its section after it ("Is a home business planned? (§325-3B)") is already a sentence
        var open = w.LastIndexOf(" (", StringComparison.Ordinal);
        if (w[^1] == ')' && open > 0 && w[open - 1] is '.' or '?' or '!')
            return w;
        return w + ".";
    }
}
