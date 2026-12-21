using System.Text.RegularExpressions;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The made answers (four-unit and twelve-unit, never committed): a test reading one that is missing fails and
/// says how to make it, never skips. The twelve-unit's tests once returned early on CI, which made only the four-unit's,
/// and four of them went stale unseen (2026-12-21).</summary>
public sealed class MadeAnswersTests
{
    [Fact]
    public void A_made_answer_missing_fails_and_says_how_to_make_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gordium_made_" + Guid.NewGuid().ToString("N"));
        foreach (var (file, building) in MadeAnswers.Made)
        {
            var e = Assert.Throws<InvalidOperationException>(() => MadeAnswers.Need(Path.Combine(folder, file)));
            Assert.EndsWith($"make_apartment_answer.py {building}", e.Message, StringComparison.Ordinal);
        }
        // a committed answer is the test's own to find: never held here
        var other = Path.Combine(folder, "ithaca_106_house_check_answer.json");
        Assert.Equal(other, MadeAnswers.Need(other));
        Assert.Equal(Path.Combine(MadeAnswers.Folder, "x.json"), MadeAnswers.Need("x.json"));
    }

    /// <summary>A test may leave out an answer the pane doesn't draw, never a made one (review round 3).</summary>
    [Fact]
    public void A_made_answer_is_never_left_out()
    {
        foreach (var file in MadeAnswers.Made.Keys)
        {
            Assert.Throws<InvalidOperationException>(() => MadeAnswers.NotLeftOut(file, "x"));
            Assert.Throws<InvalidOperationException>(() => MadeAnswers.NotLeftOut(Path.GetFileNameWithoutExtension(file), "x"));
        }
        MadeAnswers.NotLeftOut("children_odyssey_check_answer.json", "x");          // a committed answer: the test's own
    }

    /// <summary>No test reads a made answer and returns or skips quietly when it is missing: each goes through
    /// <see cref="MadeAnswers.Need"/>.</summary>
    [Fact]
    public void No_test_skips_quietly_without_a_made_answer()
    {
        var here = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests");
        // a Load of a made answer tested for a miss ("is not { } m) return;", "is { } m) { ... }") reads as a skip
        var quiet = new Regex(@"Load\(""(four|twelve)_unit_apartment_check_answer\.json""\)\s+is\s");
        // in a file that names a made answer, every File.Exists is of a path held by MadeAnswers.Need
        var bare = new Regex(@"File\.Exists\((?!MadeAnswers\.Need\()");
        foreach (var file in Directory.GetFiles(here, "*.cs"))
        {
            if (Path.GetFileName(file) is "MadeAnswersTests.cs" or "Support.cs")
                continue;
            var text = File.ReadAllText(file);
            Assert.False(quiet.IsMatch(text), $"{Path.GetFileName(file)} tests a made answer's Load for a miss: it may skip quietly");
            if (Regex.IsMatch(text, @"(four|twelve)_unit_apartment_check_answer\.json"))
                Assert.False(bare.IsMatch(text), $"{Path.GetFileName(file)}: a File.Exists not through MadeAnswers.Need");
        }
    }
}
