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

    /// <summary>No test reads a made answer and returns or skips quietly when it is missing: each goes through
    /// <see cref="MadeAnswers.Need"/>.</summary>
    [Fact]
    public void No_test_skips_quietly_without_a_made_answer()
    {
        var here = Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests");
        var quiet = new Regex(@"Load\(""(four|twelve)_unit_apartment_check_answer\.json""\)\s+is\s+not\s+\{\s*\}\s+\w+\)\s*(return|continue)");
        foreach (var file in Directory.GetFiles(here, "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.False(quiet.IsMatch(text), $"{Path.GetFileName(file)} returns quietly without a made answer");
            // every reader of a made answer's file goes through MadeAnswers.Need (its Load, or its own path)
            if (Path.GetFileName(file) is not ("MadeAnswersTests.cs" or "Support.cs")
                && Regex.IsMatch(text, @"(four|twelve)_unit_apartment_check_answer\.json") && Regex.IsMatch(text, @"File\.Exists\("))
                Assert.Contains("MadeAnswers.Need(", text, StringComparison.Ordinal);
        }
    }
}
