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
        Assert.Equal("Checks against: 2025 Building Code of New York State (BCNYS) ›", bc.ChecksAgainst);
        Assert.Equal("Checks against: decided when it is checked ›", Code(null).ChecksAgainst);
    }

    [Fact]
    public void An_edition_Gordium_does_not_check_is_never_said_to_govern()
    {
        var blocked = Code(new CodeEditionLine("2025 Building Code of New York State (BCNYS)", "2025", null, null)) with
        {
            Code = null, BlockedHeadline = "This building: its 2020 code, which Gordium doesn't check yet",
        };
        Assert.Equal("Checks against: its 2020 code, which Gordium doesn't check yet ›", blocked.ChecksAgainst);
        Assert.DoesNotContain("2025", blocked.ChecksAgainst, StringComparison.Ordinal);
    }
}
