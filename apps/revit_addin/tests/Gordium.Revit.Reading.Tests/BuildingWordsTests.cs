using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>A building is never called a house (Linear GOD-164, Option A): the "has none" ticks keep the name Revit shows
/// ("Gordium: This house has no ramps", bound once), and every Gordium word that names one quotes it as that name, so
/// "house" is never said of the building checked. The house-or-building noun, and a has-none claim said of the building,
/// are the same in C# and in the checker's Python: both read test_data/building_words_cases.json.</summary>
public sealed class BuildingWordsTests
{
    private static readonly Regex House = new(@"\bhouse\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The words outside double quotes: what is said of the building, not a name quoted.</summary>
    private static string OutsideQuotes(string words) => string.Join(" ", words.Split('"').Where((_, i) => i % 2 == 0));

    [Fact]
    public void The_shared_cases_hold_for_the_add_in_s_noun_and_in_building_words()
    {
        using var cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(Env.Repo, "test_data", "building_words_cases.json")));
        var all = cases.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.True(all.Count >= 8);
        foreach (var c in all)
            Assert.Equal(c.GetProperty("expected").GetString(),
                         SetupWords.InBuildingWords(c.GetProperty("words").GetString()!, c.GetProperty("noun").GetString()!));
        using var nouns = JsonDocument.Parse(File.ReadAllText(Path.Combine(Env.Repo, "test_data", "building_words_cases.json")));
        foreach (var n in nouns.RootElement.GetProperty("nouns").EnumerateArray())
            Assert.Equal(n.GetProperty("expected").GetString(),
                         SetupWords.Noun(n.GetProperty("use").ValueKind == JsonValueKind.Null ? null : n.GetProperty("use").GetString()));
    }

    [Fact]
    public void A_has_none_tick_is_said_in_quotes_as_revit_names_it_and_every_other_mark_as_it_is()
    {
        Assert.Equal("Gordium: This house has no ", Marks.NoneTickPrefix);
        foreach (var k in HasNone.All)
        {
            Assert.StartsWith(Marks.NoneTickPrefix, k.Mark.Name, StringComparison.Ordinal);
            Assert.Equal($"\"{k.Mark.Name}\"", Marks.Said(k.Mark));
        }
        Assert.Equal("Gordium: Use", Marks.Said(Marks.Use));
        Assert.Equal("Gordium: Stories", Marks.Said(Marks.Stories));
    }

    [Fact]
    public void What_a_tick_s_reading_says_never_calls_the_building_a_house_outside_the_tick_s_quoted_name()
    {
        var conflicts = new[] { "stair 1 is drawn" };
        // every branch of the tick's line: not yet checked (null), and read against an inside (review round 2)
        var read = new InteriorReadResult(new System.Text.Json.Nodes.JsonObject(), [], [], [], new System.Text.Json.Nodes.JsonObject());
        foreach (var k in HasNone.All)
            foreach (var t in new[]
                     {
                         new NoneTick(k, true, conflicts, [], null), new NoneTick(k, true, [], ["a closed workset"], null),
                         new NoneTick(k, false, [], [], null), new NoneTick(k, null, [], [], "no Ramp elements in the model"),
                         new NoneTick(k, true, [], [], null), new NoneTick(k, null, [], [], null),
                     })
            {
                foreach (var w in t.WhyNot.Append(MarkingList.TickLine(t, null)).Append(MarkingList.TickLine(t, read)))
                {
                    Assert.DoesNotMatch(House, OutsideQuotes(w));
                    Assert.Contains($"\"{k.Mark.Name}\"", w, StringComparison.Ordinal);
                }
            }
        // the reader's own notes where nothing of a kind is drawn
        Assert.DoesNotMatch(House, InteriorReader.NoRoomsRead);
        Assert.DoesNotContain("as a house", File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "InteriorReader.cs")),
                              StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_names_a_has_none_tick_in_quotes()
    {
        var src = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Reading", "CauseCards.cs"));
        Assert.Equal(2, Regex.Matches(src, Regex.Escape("marks.Select(Marks.Said)")).Count);
        Assert.DoesNotContain("marks.Select(m => m.Name)", src, StringComparison.Ordinal);
    }

    /// <summary>A Project Information fix that groups a has-none tick with another fact names the tick in quotes, in
    /// its title and its note, never "this house has no ramps" said of an apartment (review round 2).</summary>
    [Fact]
    public void A_grouped_project_information_fix_quotes_a_has_none_tick()
    {
        var ramps = Marks.All.First(m => m.Name == "Gordium: This house has no ramps");
        var cards = new[]
        {
            new CauseCard("clash:building_has_ramps", CauseKind.Mark, $"Correct {Marks.Said(ramps)} or the model: they disagree", [], ["r1"], null, "review")
                { Fields = ["has_none: ramp"] },                  // the worker's own field for the tick
            new CauseCard("unread:stories", CauseKind.Mark, $"Set {Marks.Stories.Name} on Project Information", [], ["r2"], null, "review"),
        };
        var fix = Assert.Single(Fixes.Of(cards, null), f => f.Key == "pi");
        Assert.Contains("\"Gordium: This house has no ramps\"", fix.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("house", OutsideQuotes(fix.Title), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("house", OutsideQuotes(Fixes.Note(fix)), StringComparison.OrdinalIgnoreCase);
    }
}
