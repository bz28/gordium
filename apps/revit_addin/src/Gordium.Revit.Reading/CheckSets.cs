using System.Text.Json;
using Gordium.Worker;

namespace Gordium.Revit.Reading;

// Check sets and phase presets (docs/decisions/2026-11-29_check_sets.md; the design Ben approved to build on
// 2026-11-29): every rule is in one check set, a topic an architect recognises (rule_format/check_sets.yaml, sent by
// the worker as result.view.check_sets and each row's check_set), and the sets are grouped into phase presets. The
// architect picks a preset or turns single sets on and off; the choice only filters what the pane lists first. The
// checker runs every rule whatever is on (nothing here is sent to it), a fail in a set that is off is always shown,
// the headline always counts what is off, and the questions about the project are always asked (ResultViews.Filtered).
// Revit-free and tested; the Revit layer reads and writes the choice's words on Project Information (Gordium: Check
// sets), so the whole team sees the same view.

/// <summary>One check set: its key (the worker's), its name and what it covers.</summary>
public sealed record CheckSet(string Key, string Name, string Covers);

/// <summary>One phase preset: its key, the worker's name for it, and its sets in order.</summary>
public sealed record PhasePreset(string Key, string Name, IReadOnlyList<string> Sets);

/// <summary>The sets and presets a check's answer sends (<c>result.view.check_sets</c>), in the pane's order.</summary>
public sealed record CheckSetCatalog(IReadOnlyList<CheckSet> Sets, IReadOnlyList<PhasePreset> Presets)
{
    /// <summary>The key of the preset of every set, the permit view (never in <see cref="Presets"/>).</summary>
    public const string All = "all";

    /// <summary>The catalog of an answer, or null when it sends none or one the add-in can't read whole (an older
    /// worker): then nothing is filtered and no picker is drawn. A set key twice, a preset naming an unknown set, or a
    /// set in two presets is refused (null), never read in part.</summary>
    public static CheckSetCatalog? Of(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view)
            || view.ValueKind != JsonValueKind.Object || !view.TryGetProperty("check_sets", out var cs)
            || cs.ValueKind != JsonValueKind.Object)
            return null;
        return OfCatalog(cs);
    }

    /// <summary>The catalog itself (an answer's <c>view.check_sets</c>, or the options answer's <c>check_sets</c>: the same
    /// data), read as <see cref="Of"/> reads it; null when it isn't one.</summary>
    public static CheckSetCatalog? OfCatalog(JsonElement cs)
    {
        if (cs.ValueKind != JsonValueKind.Object)
            return null;
        if (!cs.TryGetProperty("sets", out var sets) || sets.ValueKind != JsonValueKind.Array
            || !cs.TryGetProperty("presets", out var presets) || presets.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<CheckSet>();
        foreach (var s in sets.EnumerateArray())
        {
            if (Text(s, "key") is not { } key || Text(s, "name") is not { } name)
                return null;
            list.Add(new CheckSet(key, name, Text(s, "covers") ?? ""));
        }
        var keys = list.Select(s => s.Key).ToList();
        if (list.Count == 0 || keys.Distinct(StringComparer.Ordinal).Count() != keys.Count || keys.Contains(All))
            return null;
        var out_ = new List<PhasePreset>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in presets.EnumerateArray())
        {
            if (Text(p, "key") is not { } key || Text(p, "name") is not { } name || key == All
                || !p.TryGetProperty("sets", out var ps) || ps.ValueKind != JsonValueKind.Array)
                return null;
            var members = new List<string>();
            foreach (var m in ps.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.String || m.GetString() is not { } k || !keys.Contains(k) || !placed.Add(k))
                    return null;
                members.Add(k);
            }
            out_.Add(new PhasePreset(key, name, members));
        }
        if (out_.Select(p => p.Key).Distinct(StringComparer.Ordinal).Count() != out_.Count)
            return null;
        return new CheckSetCatalog(list, out_);
    }

    /// <summary>A row's check set (<c>check_set</c>), or null for a row of no rule (always shown).</summary>
    public static string? SetOf(JsonElement raw) => Text(raw, "check_set");

    /// <summary>The set with this key, or null.</summary>
    public CheckSet? Set(string key) => Sets.FirstOrDefault(s => s.Key == key);

    /// <summary>The preset with this key, or null.</summary>
    public PhasePreset? Preset(string key) => Presets.FirstOrDefault(p => p.Key == key);

    /// <summary>The preset a set is in, or null.</summary>
    public PhasePreset? PresetOf(string set) => Presets.FirstOrDefault(p => p.Sets.Contains(set));

    internal static string? Text(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } s ? s : null;
}

/// <summary>What the architect chose to see first: a preset (<see cref="Preset"/>: a preset's key, or
/// <see cref="CheckSetCatalog.All"/>), or their own mix (<see cref="Preset"/> null: every set but <see cref="Off"/>), and
/// the names the team gave the presets (<see cref="Names"/>: a firm's own "SD", "Stage 2"). Kept as the words of
/// <c>Gordium: Check sets</c> on Project Information (<see cref="Words"/>, <see cref="Read"/>). Its own mix keeps the
/// sets turned off, never those on, so a set a later rulebook adds is on until someone turns it off.</summary>
public sealed record CheckSetChoice(string? Preset, IReadOnlySet<string> Off, IReadOnlyDictionary<string, string> Names)
{
    /// <summary>The architect's own order of the topics (set keys, first first: docs/decisions/2026-12-04_check_first_topics.md,
    /// PR 3), or empty for the catalog's. Display and question order only: never what is on, never what is checked.
    /// Kept in the words as <c>order=…</c>; picking a phase resets it (<see cref="Pick"/>).</summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>The sets in the order the pane lists and asks them: the architect's order (<see cref="Order"/>: keys the
    /// catalog doesn't have left out, each once), then every set it doesn't name, in the catalog's order. Always every
    /// set of the catalog, each once: an order never hides a set.</summary>
    public IReadOnlyList<string> Ordered(CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var known = catalog.Sets.Select(s => s.Key).ToList();
        var mine = Order.Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
        return [.. mine, .. known.Where(k => !mine.Contains(k))];
    }

    /// <summary>A set moved to <paramref name="index"/> in the order (clamped to the list; a set the catalog doesn't
    /// have changes nothing), what is on and the names kept.</summary>
    public CheckSetChoice Move(string set, int index, CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var order = Ordered(catalog).ToList();
        if (!order.Remove(set))
            return this;
        order.Insert(Math.Clamp(index, 0, order.Count), set);
        return this with { Order = order };
    }
    /// <summary>One code book alone shown (the code menu's pick of a book: Linear GOD-7, "codes meaning which code books
    /// the architect selected in the set up phase, not the type"), by its key (<see cref="CodeBookRun.Key"/>), or null for
    /// every book. Only what the pane lists: never kept on Project Information (<see cref="Words"/> leaves it out), never
    /// sent to the checker, and a fail in another book is still shown (ResultViews.Build).</summary>
    public string? Book { get; init; }

    /// <summary>The book's name as the check named it (<see cref="CodeBookRun.Title"/>), set with <see cref="Book"/>: what
    /// the choice is called (<see cref="Title"/>), never "All sets" for one book (review round 3).</summary>
    public string? BookTitle { get; init; }

    /// <summary>Every set on: the permit view, and what a project with nothing stored shows.</summary>
    public static CheckSetChoice All { get; } = new(CheckSetCatalog.All, new HashSet<string>(StringComparer.Ordinal),
                                                    new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>The longest name a preset may be given (a chip's words).</summary>
    public const int NameMax = 30;

    /// <summary>The sets on, in the catalog's order: a preset's sets, every set for All, else every set not
    /// <see cref="Off"/>. A preset the catalog doesn't have (renamed or removed in a later rulebook) is All: a stored
    /// choice that can't be read never hides anything.</summary>
    public IReadOnlyList<string> On(CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (Preset is { } p && p != CheckSetCatalog.All && catalog.Preset(p) is { } preset)
            return [.. catalog.Sets.Select(s => s.Key).Where(preset.Sets.Contains)];
        if (Preset is not null)
            return [.. catalog.Sets.Select(s => s.Key)];
        return [.. catalog.Sets.Select(s => s.Key).Where(k => !Off.Contains(k))];
    }

    /// <summary>Whether every set is on and every code book shown (only then may a summary say anything complies).</summary>
    public bool IsAll(CheckSetCatalog catalog) => Book is null && On(catalog).Count == catalog.Sets.Count;

    /// <summary>The preset a choice is (its key), else null for the architect's own mix: All when every set is on, a
    /// preset when exactly its sets are.</summary>
    public string? PresetShown(CheckSetCatalog catalog)
    {
        var on = On(catalog).ToHashSet(StringComparer.Ordinal);
        if (on.Count == catalog.Sets.Count)
            return CheckSetCatalog.All;
        return catalog.Presets.FirstOrDefault(p => p.Sets.Count == on.Count && p.Sets.All(on.Contains))?.Key;
    }

    /// <summary>A preset's name as the team named it, else the worker's ("All sets" for All).</summary>
    public string NameOf(string preset, CheckSetCatalog catalog) =>
        Names.TryGetValue(preset, out var n) && n.Length > 0 ? n
        : preset == CheckSetCatalog.All ? "All sets" : catalog.Preset(preset)?.Name ?? preset;

    /// <summary>What the choice is, in words: a preset's name, one set alone ("Zoning only": the code menu's pick of
    /// one set), or "Your own mix (9 of 15 sets)".</summary>
    public string Title(CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (Book is { } book)
            return $"{BookTitle ?? book} only";
        if (PresetShown(catalog) is { } p)
            return NameOf(p, catalog);
        var on = On(catalog);
        return on.Count == 1 && catalog.Sets.Count > 1 ? $"{catalog.Set(on[0])!.Name} only" : $"Your own mix ({on.Count} of {catalog.Sets.Count} sets)";
    }

    /// <summary>One set alone on (the code menu's pick of a set), the names kept; a set the catalog doesn't have is All
    /// (never a choice that hides everything).</summary>
    public CheckSetChoice Only(string set, CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.Set(set) is null)
            return Pick(CheckSetCatalog.All);
        var only = this with { Preset = null, Off = catalog.Sets.Select(s => s.Key).Where(k => k != set).ToHashSet(StringComparer.Ordinal) };
        return only.PresetShown(catalog) is { } p ? only with { Preset = p, Off = new HashSet<string>(StringComparer.Ordinal) } : only;
    }

    /// <summary>A preset picked (or All), the names kept: a phase puts the order back to its own (the catalog's: PR 3,
    /// "picking a phase resets it to that phase's order"); All isn't a phase and keeps the architect's order (review
    /// round 3: the card's All chip dropped an order just dragged, as "Show every topic" did in round 2).</summary>
    public CheckSetChoice Pick(string preset) =>
        this with { Preset = preset, Off = new HashSet<string>(StringComparer.Ordinal), Order = preset == CheckSetCatalog.All ? Order : [] };

    /// <summary>One set turned on or off: the architect's own mix from what is on now (back to a preset's key when
    /// it is exactly a preset's sets, or All), the names kept.</summary>
    public CheckSetChoice Toggle(string set, bool on, CheckSetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var now = On(catalog).ToHashSet(StringComparer.Ordinal);
        if (on)
            now.Add(set);
        else
            now.Remove(set);
        var off = catalog.Sets.Select(s => s.Key).Where(k => !now.Contains(k)).ToHashSet(StringComparer.Ordinal);
        var mix = this with { Preset = null, Off = off };
        return mix.PresetShown(catalog) is { } p ? mix with { Preset = p, Off = new HashSet<string>(StringComparer.Ordinal) } : mix;
    }

    /// <summary>A preset renamed (blank: back to the worker's name). A name is kept to one line of
    /// <see cref="NameMax"/> characters, without the words' own separators (; = , :).</summary>
    public CheckSetChoice Rename(string preset, string? name)
    {
        var names = new Dictionary<string, string>(Names, StringComparer.Ordinal);
        var clean = Clean(name);
        if (clean.Length == 0)
            names.Remove(preset);
        else
            names[preset] = clean;
        return this with { Names = names };
    }

    private static string Clean(string? name)
    {
        var s = new string([.. (name ?? "").Select(c => char.IsControl(c) || c is ';' or '=' or ',' or ':' ? ' ' : c)]);
        s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > NameMax ? s[..NameMax].TrimEnd() : s;
    }

    /// <summary>The words kept on Project Information: <c>preset=schematic_design</c> (or <c>preset=all</c>), or
    /// <c>off=zoning,travel_distance</c> for the architect's own mix; then <c>order=escape_windows,stairs_ramps_and_doors,…</c>
    /// when the architect reordered the topics; then <c>names=schematic_design:SD,…</c> when the team renamed a preset.
    /// Readable and editable by hand; <see cref="Read"/> reads them back.</summary>
    public string Words()
    {
        var parts = new List<string> { Preset is { } p ? $"preset={p}" : "off=" + string.Join(",", Off.Order(StringComparer.Ordinal)) };
        if (Order.Count > 0)
            parts.Add("order=" + string.Join(",", Order));
        if (Names.Count > 0)
            parts.Add("names=" + string.Join(",", Names.OrderBy(n => n.Key, StringComparer.Ordinal).Select(n => $"{n.Key}:{n.Value}")));
        return string.Join("; ", parts);
    }

    /// <summary>The choice kept in <c>Gordium: Check sets</c>'s words. Blank, or words it can't read whole, is
    /// <see cref="All"/> (every set on: a stored choice never hides anything by being misread), keeping any names it
    /// could read.</summary>
    public static CheckSetChoice Read(string? words)
    {
        if (string.IsNullOrWhiteSpace(words))
            return All;
        string? preset = null;
        HashSet<string>? off = null;
        List<string>? order = null;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var ok = true;
        foreach (var part in words.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                ok = false;
                continue;
            }
            var (key, value) = (part[..eq].Trim(), part[(eq + 1)..].Trim());
            switch (key)
            {
                case "preset" when preset is null && off is null && value.Length > 0:
                    preset = value;
                    break;
                case "off" when preset is null && off is null:
                    off = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
                    break;
                case "order" when order is null:
                    // the architect's order: display only (a key the catalog doesn't have is passed over when listed)
                    order = [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                     .Distinct(StringComparer.Ordinal)];
                    break;
                case "names":
                    foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var colon = pair.IndexOf(':');
                        if (colon > 0 && Clean(pair[(colon + 1)..]) is { Length: > 0 } n)
                            names[pair[..colon].Trim()] = n;
                    }
                    break;
                default:
                    ok = false;
                    break;
            }
        }
        // an order alone never makes the words readable whole: what is on is the choice, the order only how it is listed
        if (!ok || (preset is null && off is null))
            return All with { Names = names, Order = order ?? [] };
        return new CheckSetChoice(preset, off ?? new HashSet<string>(StringComparer.Ordinal), names) { Order = order ?? [] };
    }
}

/// <summary>One line of the code menu (the results' filter, at the top of the pane): its words and the choice it makes.</summary>
/// <param name="Words">"All codes", a code book's name, a phase's name, a set's name.</param>
/// <param name="Choice">The check sets it turns on, and the book it shows alone.</param>
/// <param name="Group">What it is: "all", "book", "phase" or "set".</param>
public sealed record CodeMenuItem(string Words, CheckSetChoice Choice, string Group);

/// <summary>One code book a check ran (the worker's <c>view.code_books</c>: design_checker/code_books.py), by name: the
/// books chosen in Setup that ran, as the law names each ("2025 Building Code of New York State (BCNYS)").</summary>
/// <param name="Key">"zoning", or the state law's key ("new_york/new_york_state_building").</param>
/// <param name="Title">Its name as the law names it.</param>
public sealed record CodeBookRun(string Key, string Title)
{
    /// <summary>The books an answer says ran, chosen in Setup, in its order; empty from an older worker (then the menu
    /// lists All codes alone) or when a line can't be read.</summary>
    public static IReadOnlyList<CodeBookRun> Of(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view)
            || view.ValueKind != JsonValueKind.Object || !view.TryGetProperty("code_books", out var books)
            || books.ValueKind != JsonValueKind.Array)
            return [];
        var out_ = new List<CodeBookRun>();
        foreach (var b in books.EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.Object || CheckSetCatalog.Text(b, "key") is not { } key || CheckSetCatalog.Text(b, "title") is not { } title)
                return [];
            if (b.TryGetProperty("chosen", out var c) && c.ValueKind == JsonValueKind.True
                && b.TryGetProperty("ran", out var r) && r.ValueKind == JsonValueKind.True)
                out_.Add(new CodeBookRun(key, title));
        }
        return out_;
    }

    /// <summary>The books the answer says the architect left out (chosen false), in its order; empty from an older worker.</summary>
    public static IReadOnlyList<CodeBookRun> LeftOutOf(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("view", out var view)
            || view.ValueKind != JsonValueKind.Object || !view.TryGetProperty("code_books", out var books)
            || books.ValueKind != JsonValueKind.Array)
            return [];
        var out_ = new List<CodeBookRun>();
        foreach (var b in books.EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.Object || CheckSetCatalog.Text(b, "key") is not { } key || CheckSetCatalog.Text(b, "title") is not { } title)
                return [];
            if (b.TryGetProperty("chosen", out var c) && c.ValueKind == JsonValueKind.False)
                out_.Add(new CodeBookRun(key, title));
        }
        return out_;
    }

    /// <summary>The books whose law didn't run on this check, by key, each with why in a few words: a law's own open line
    /// saying its rules didn't run (<see cref="CheckFirst.LawDown"/>: "…waiting", its <c>waiting</c> words, "no rooms
    /// drawn yet"; "…rules", its rules refused). The results' coverage line says them not checked (GOD-31).</summary>
    public static IReadOnlyDictionary<string, string> DownOf(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var down = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var i in result.Items)
            if (i.Status is Verdict.NeedsReview or Verdict.NotChecked && CheckFirst.LawDown(i)
                && CheckSetCatalog.Text(i.Raw, "law_key") is { } key && !down.ContainsKey(key))
                down[key] = DownWords(i);
        return down;
    }

    /// <summary>Why a law's own line says its rules didn't run, in a few words: its <c>waiting</c> words, else its
    /// <c>down</c> words (being re-validated, restart), else <see cref="RulesNotUsed"/>.</summary>
    public static string DownWords(CheckItem i) =>
        CheckSetCatalog.Text((i ?? throw new ArgumentNullException(nameof(i))).Raw, "waiting")
        ?? CheckSetCatalog.Text(i.Raw, "down") ?? RulesNotUsed;

    /// <summary>Why a law didn't run when its rules were refused (design_checker/egress.py: BAD_RULES, UNPUBLISHED); a law
    /// line's own <c>down</c> words come first where it has them (its rules being re-validated, or Gordium's files
    /// changed after the checker started: what to do, egress.py REVALIDATING_DOWN, PR #653).</summary>
    public const string RulesNotUsed = "its rules couldn't be used";

    /// <summary>The book a result line is of: the worker's <c>code_book</c> (a book not checked), else its law's key
    /// (<c>law_key</c>), else zoning (the place's own law's lines carry neither).</summary>
    public static string BookOf(JsonElement raw) =>
        CheckSetCatalog.Text(raw, "code_book") ?? CheckSetCatalog.Text(raw, "law_key") ?? "zoning";
}

/// <summary>The code menu (Ben, 2026-12-01: every code that applies is checked; a menu at the top filters the results,
/// never a starting choice): All codes, then the phases, then each check set alone, the existing check sets as its
/// options. A pick only filters what the pane lists, with every check-set safety rule (ResultViews.Build): the checker
/// still checks every rule, every fail is shown wherever it is, and the headline counts what is left out.</summary>
public static class CodeMenu
{
    /// <summary>The words of the menu's first line, every set on.</summary>
    public const string AllWords = "All codes";

    /// <summary>The menu's lines: All codes, then each code book the check ran, by name (Linear GOD-7: the books
    /// ticked in Setup, never the type). No phase, and no pick that turns a topic off (Ben 2026-12-07): a book picked
    /// shows its own lines with every topic listed. An older worker that names no books gives All codes only.</summary>
    public static IReadOnlyList<CodeMenuItem> Items(CheckSetsShown sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var all = sets.Choice.Pick(CheckSetCatalog.All) with { Book = null, BookTitle = null };
        var items = new List<CodeMenuItem> { new(AllWords, all, "all") };
        items.AddRange(sets.Books.Select(b => new CodeMenuItem(b.Title, all with { Book = b.Key, BookTitle = b.Title }, "book")));
        return items;
    }

    /// <summary>Whether a choice turns on the same sets as the one shown (picking it changes nothing).</summary>
    public static bool SameSets(CheckSetChoice choice, CheckSetsShown sets)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(sets);
        return choice.Book == sets.Choice.Book
               && choice.On(sets.Catalog).ToHashSet(StringComparer.Ordinal).SetEquals(sets.Choice.On(sets.Catalog));
    }

    /// <summary>The line the choice shown is (the same sets on), or -1 for the architect's own mix (the menu then
    /// says the choice's own title).</summary>
    public static int Selected(IReadOnlyList<CodeMenuItem> items, CheckSetsShown sets)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(sets);
        var on = sets.Choice.On(sets.Catalog).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
            if (items[i].Choice.Book == sets.Choice.Book && items[i].Choice.On(sets.Catalog).ToHashSet(StringComparer.Ordinal).SetEquals(on))
                return i;
        return -1;
    }
}
