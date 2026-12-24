using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The twelve-unit test building's answer (made, never committed: tools/evals/make_apartment_answer.py
/// twelve_unit) is read by the tests of what only a big building shows (its fails letter, its red issue groups, its
/// blockers, nothing hidden under any filter), and each of them fails where it isn't made, a laptop's run too
/// (MadeAnswers.Need: it says how to make it). On CI (GORDIUM_TWELVE_UNIT_CI=1, ci.yml and windows.yml, where the job
/// makes it) a missing answer also fails here, by name: four of them failed unseen for days until 2026-12-23, as no CI
/// job made the answer.</summary>
public sealed class TwelveUnitAnswerTests
{
    /// <summary>The flag CI sets on its dotnet test steps.</summary>
    public const string CiFlag = "GORDIUM_TWELVE_UNIT_CI";

    internal static readonly string AnswerPath =
        Path.Combine(Env.Repo, "apps", "revit_addin", "tests", "Gordium.Revit.Reading.Tests", "answers", "twelve_unit_apartment_check_answer.json");

    [Fact]
    public void On_ci_the_twelve_unit_answer_is_made_so_its_tests_never_skip()
    {
        if (Environment.GetEnvironmentVariable(CiFlag) != "1")
            return;
        Assert.True(File.Exists(MadeAnswers.Need(AnswerPath)),     // missing, Need throws with the line that makes it
                    $"{CiFlag}=1 but {AnswerPath} isn't made: run python apps/revit_addin/tools/evals/make_apartment_answer.py twelve_unit before dotnet test");
    }
}
