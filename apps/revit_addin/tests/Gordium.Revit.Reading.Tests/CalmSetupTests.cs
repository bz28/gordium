using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The calm Setup (docs/decisions/2026-12-07_calm_pane.md): the code that governs said in one line, "Checks
/// against: … ›", its card (the headline, why, the law) opening under it; never a code said to govern while the edition
/// isn't one Gordium checks.</summary>
public sealed class CalmSetupTests
{
    private static GoverningCode Code(CodeEditionLine? line) => new(line, "why", [], [], true, null, [], null);

    [Fact]
    public void The_code_is_said_in_one_line()
    {
        var bc = Code(new CodeEditionLine("2025 Building Code of New York State (BCNYS)", "2025", "2025-12-31", null));
        Assert.Equal("Checks against: 2025 Building Code of New York State (BCNYS)", bc.ChecksAgainst);
        Assert.Equal("Checks against: decided when it is checked", Code(null).ChecksAgainst);
    }

    [Fact]
    public void An_edition_Gordium_does_not_check_is_never_said_to_govern()
    {
        // through the form's own path (GoverningCode.Of), an earlier edition chosen: nothing is said to be checked
        var earlier = GoverningCode.Of(null, null, false, "multiple_family", null, new EditionChoice("2020"));
        Assert.Equal("Checks against: nothing yet: the 2020 edition isn't one Gordium checks", earlier.ChecksAgainst);
        Assert.DoesNotContain("2025", earlier.ChecksAgainst, StringComparison.Ordinal);
        Assert.DoesNotContain("Building Code", earlier.ChecksAgainst, StringComparison.Ordinal);
        // words Gordium can't read on Project Information: the edition isn't known, nothing checked yet
        var unreadable = GoverningCode.Of(null, null, false, "multiple_family", null, EditionChoice.InForce with { Unreadable = "2020 IRC" });
        Assert.Equal("Checks against: nothing yet: the edition isn't known", unreadable.ChecksAgainst);
        // the edition in force: the code, never "nothing yet"
        Assert.DoesNotContain("nothing yet", GoverningCode.Of(null, null, false, "multiple_family", null, EditionChoice.InForce).ChecksAgainst,
                              StringComparison.Ordinal);
    }

    /// <summary>The client-model eval of 2026-12-07: "5 facts decide which laws apply" over "Save 6 and check" (step 5
    /// holds two facts, and Save writes the address and More facts too). The button says no count; the steps' count is
    /// the only one.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(6)]
    public void The_button_says_no_count_beside_the_steps(int chosen)
    {
        Assert.Equal("Save and check", PaneWords.SaveAndCheck(chosen));
        Assert.DoesNotMatch("[0-9]", PaneWords.SaveAndCheck(chosen));
    }
}
