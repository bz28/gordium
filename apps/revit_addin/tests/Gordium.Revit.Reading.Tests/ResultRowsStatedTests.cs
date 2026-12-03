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
        // the worker's own words for 1007.1.1's remoteness (each_part, the measure's words in brackets)
        const string remoteness = "exit remoteness (the exits' distance apart over the diagonal) 0.3, needs ≥ 1/3";
        Assert.Equal(remoteness, ResultRows.Stated(remoteness));
        Assert.Equal("exit remoteness 0.3, needs ≥ 1/3", ResultRows.Stated("exit remoteness 0.3, needs ≥ 1/3"));
        Assert.Null(ResultRows.Stated("C1: Dead ends, every group but I-4 (BCNYS 1020.5)"));
        Assert.Equal("riser height 7.004 in, needs ≤ 7 in", ResultRows.Stated("riser height 7.004 in, needs ≤ 7 in"));
    }
}
