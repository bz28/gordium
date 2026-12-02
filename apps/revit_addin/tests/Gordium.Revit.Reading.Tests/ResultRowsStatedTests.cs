using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The figures a reason states, as the pane picks them out (ResultRows.Stated): a limit the law writes as a
/// fraction ("needs ≥ 1/3", rule_format.figures.law_written) keeps its figures like any number (cold review,
/// 2026-12-02: the pattern wanted digits only after "needs ≥", so the row lost its figure lines).</summary>
public sealed class ResultRowsStatedTests
{
    [Fact]
    public void A_limit_the_law_writes_as_a_fraction_keeps_its_figures()
    {
        Assert.Equal("exit remoteness 0.3, needs ≥ 1/3", ResultRows.Stated("exit remoteness 0.3, needs ≥ 1/3"));
        Assert.Equal("riser height 7.004 in, needs ≤ 7 in", ResultRows.Stated("riser height 7.004 in, needs ≤ 7 in"));
    }
}
