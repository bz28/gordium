using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>What Check does in each state (Ben, 2026-12-19): never set up, the first-time screen; set up and never
/// checked, a check; checked and nothing changed since, the last results again with no new run; checked and changed, a
/// check; the pane closed, reopened first. Above all: a changed model, a changed fact, a changed checker or build, a
/// greyed pane, another document or design option never shows the kept results (a false pass).</summary>
public sealed class KeptCheckTests
{
    private const string Doc = "doc:1";
    private const string Option = "option:-1";
    private static readonly DateTime At = new(2026, 12, 19, 14, 32, 0);

    private static KeptChecker Checker(string fingerprint = "code-sha", string rules = "ithaca-sha", string build = "addin-a") =>
        new("1.2", "gordium.site/1", fingerprint, new Dictionary<string, string> { ["ithaca_city"] = rules, ["new_york_state"] = "ny-sha" }, build);

    private static KeptAnswer Answer(string key = Doc, string context = Option) => new(key, At, Checker(), context);

    /// <summary>The pane holding the kept results fresh.</summary>
    private static PaneHolds Fresh(string key = Doc) => new(key, At, HasRows: true, Stale: false, SentWithout: 0, FollowedStale: false);

    private static KeptCheck Kept(bool fresh = true)
    {
        var kept = new KeptCheck();
        kept.Answered(Answer(), fresh);
        return kept;
    }

    [Fact]
    public void Never_set_up_gets_the_first_time_screen()
    {
        Assert.Equal(CheckStart.FirstTime, new KeptCheck().Decide(Doc, Option, running: false, neverSetUp: true, pane: null));
        // even with results kept (a project whose facts were emptied since): never the kept results
        Assert.Equal(CheckStart.FirstTime, Kept().Decide(Doc, Option, running: false, neverSetUp: true, Fresh()));
    }

    [Fact]
    public void Set_up_and_never_checked_runs_the_check()
    {
        Assert.Equal(CheckStart.Run, new KeptCheck().Decide(Doc, Option, running: false, neverSetUp: false, pane: null));
        Assert.Equal(CheckStart.Run, new KeptCheck().Decide(Doc, Option, running: false, neverSetUp: false, Fresh()));
    }

    [Fact]
    public void Checked_and_nothing_changed_shows_the_last_results()
    {
        var kept = Kept();
        Assert.Equal(CheckStart.ShowKept, kept.Decide(Doc, Option, running: false, neverSetUp: false, Fresh()));
        var seen = kept.MayStand(Doc, Option, Fresh());
        Assert.NotNull(seen);
        Assert.True(kept.StillStands(seen!, Checker(), Doc, Option, Fresh()));
    }

    [Fact]
    public void A_changed_model_or_fact_never_shows_the_kept_results()
    {
        // any change to its document (an edit, a fact or mark written, an undo): forgotten
        var kept = Kept();
        kept.Changed(Doc);
        Assert.Null(kept.Kept);
        Assert.Equal(CheckStart.Run, kept.Decide(Doc, Option, false, false, Fresh()));
        // a change whose document can't be told: forgotten too
        kept = Kept();
        kept.Changed(null);
        Assert.Equal(CheckStart.Run, kept.Decide(Doc, Option, false, false, Fresh()));
        // another document's change leaves it
        kept = Kept();
        kept.Changed("doc:2");
        Assert.Equal(CheckStart.ShowKept, kept.Decide(Doc, Option, false, false, Fresh()));
        // a change while the worker was asked: the answer seen no longer stands
        var seen = kept.MayStand(Doc, Option, Fresh())!;
        kept.Changed(Doc);
        Assert.False(kept.StillStands(seen, Checker(), Doc, Option, Fresh()));
        // a check that failed or was cancelled, or a new one begun: forgotten
        kept = Kept();
        kept.Forget();
        Assert.Equal(CheckStart.Run, kept.Decide(Doc, Option, false, false, Fresh()));
        // an answer shown stale, sent without facts or with none to show: never kept, and the earlier one forgotten
        kept = Kept();
        kept.Answered(Answer(), fresh: false);
        Assert.Null(kept.Kept);
    }

    [Fact]
    public void The_pane_must_still_hold_the_results_fresh()
    {
        var kept = Kept();
        foreach (var pane in new PaneHolds?[]
        {
            null,                                                          // no pane yet
            Fresh() with { Stale = true },                                 // greyed: the model changed, a check cancelled
            Fresh() with { FollowedStale = true },                         // the badge's own follow says stale
            Fresh() with { HasRows = false },                              // facts to fill in, no rows
            Fresh() with { SentWithout = 1 },                              // sent without a fact ("Check now anyway")
            Fresh() with { Key = "doc:2" },                                // another project's results
            Fresh() with { Key = null },                                   // results of a project not known
            Fresh() with { When = At.AddMinutes(1) },                      // another check's results
        })
            Assert.Equal(CheckStart.Run, kept.Decide(Doc, Option, false, false, pane));
    }

    [Fact]
    public void Another_document_or_design_option_runs_the_check()
    {
        var kept = Kept();
        Assert.Equal(CheckStart.Run, kept.Decide("doc:2", Option, false, false, Fresh("doc:2")));
        Assert.Equal(CheckStart.Run, kept.Decide(null, Option, false, false, Fresh()));
        Assert.Equal(CheckStart.Run, kept.Decide(Doc, "option:42", false, false, Fresh()));
        Assert.Equal(CheckStart.Run, kept.Decide(Doc, null, false, false, Fresh()));     // a workshared project: never kept
        // an answer kept with no document or context is never kept at all
        var none = new KeptCheck();
        none.Answered(Answer(context: ""), fresh: true);
        Assert.Null(none.Kept);
        none.Answered(Answer(key: ""), fresh: true);
        Assert.Null(none.Kept);
    }

    [Fact]
    public void A_changed_checker_or_build_never_shows_the_kept_results()
    {
        var kept = Kept();
        var seen = kept.MayStand(Doc, Option, Fresh())!;
        Assert.False(kept.StillStands(seen, null, Doc, Option, Fresh()));                         // couldn't be read
        Assert.False(kept.StillStands(seen, Checker(fingerprint: "code-sha-2"), Doc, Option, Fresh()));   // the checker's code
        Assert.False(kept.StillStands(seen, Checker(rules: "ithaca-sha-2"), Doc, Option, Fresh()));       // a rulebook
        Assert.False(kept.StillStands(seen, Checker(build: "addin-b"), Doc, Option, Fresh()));            // the add-in's build
        Assert.False(kept.StillStands(seen, Checker() with { Protocol = "1.3" }, Doc, Option, Fresh()));
        Assert.False(kept.StillStands(seen, Checker() with { SiteSchema = "gordium.site/2" }, Doc, Option, Fresh()));
        // a place's rulebook added or gone
        var more = new Dictionary<string, string>(Checker().Rulebook) { ["buffalo"] = "b-sha" };
        Assert.False(kept.StillStands(seen, Checker() with { Rulebook = more }, Doc, Option, Fresh()));
        Assert.False(kept.StillStands(seen, Checker() with { Rulebook = new Dictionary<string, string> { ["ithaca_city"] = "ithaca-sha" } },
                                      Doc, Option, Fresh()));
        // a blank part is never "the same", even blank on both sides
        Assert.False(Checker(fingerprint: "").Same(Checker(fingerprint: "")));
        Assert.True(Checker().Same(Checker()));
    }

    [Fact]
    public void A_check_running_is_never_answered_from_the_kept_results()
    {
        Assert.Equal(CheckStart.Run, Kept().Decide(Doc, Option, running: true, neverSetUp: false, Fresh()));
        Assert.Equal(CheckStart.Run, Kept().Decide(Doc, Option, running: true, neverSetUp: true, Fresh()));
    }

    /// <summary>The add-in's wiring, read from its code (Revit-only, not built here): the answer is kept only fresh; any
    /// change Revit reports, a closing or a new check forgets it, a change that can't be read too; the pane's Check again
    /// always runs; and the pane is brought up on every path (a pane closed with its X reopens first).</summary>
    [Fact]
    public void The_add_in_forgets_on_every_change_and_reopens_the_pane()
    {
        string Read(string file) => File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file));
        var project = Read("CheckProject.cs");
        Assert.Contains("fresh: !stale && !doubted && model?.Stale is null && run.Prepared.Missing.Count == 0 && run.Prepared.NotStated.Count == 0", project, StringComparison.Ordinal);
        Assert.Contains("again ? null : ResultsPane.Holds()", project, StringComparison.Ordinal);
        Assert.Contains("ResultsPane.Reveal(ui);", project[project.IndexOf("private static void ShowKeptIfStands(", StringComparison.Ordinal)..], StringComparison.Ordinal);
        // skeptic round 1: never kept for a workshared project or one with links (reloaded with no change event); the
        // context is what the read settles (design option, phases), the bindings and the phase checked; and the answer
        // is kept only under the context its model was read in (an option switched while the checker worked)
        Assert.Contains("doc.IsWorkshared || CheckRead.HasLinks(doc) ? null", project, StringComparison.Ordinal);
        Assert.Contains("$\"{CheckRead.Settled(doc)}|{CheckRead.Bindings(doc)}|checked {RevitPhases.Checked(doc).Id}\"", project, StringComparison.Ordinal);
        Assert.Contains("KeptContext(doc) is { } context && context == readContext", project, StringComparison.Ordinal);
        Assert.Contains("readContext: check.ReadContext", project, StringComparison.Ordinal);
        // skeptic round 2: the context taken beside the copy's end on Revit's thread, never later (an option switched while
        // the request is made off Revit's thread raises no change)
        var read = Read("CheckRead.cs");
        Assert.True(read.IndexOf("CheckRun.Flow.Copied(_check.Ticket);", StringComparison.Ordinal) is var copied and > 0
                    && read.IndexOf("_check.ReadContext = CheckProjectCommand.KeptContext(_doc);", StringComparison.Ordinal) is var taken
                    && taken > copied && taken < read.IndexOf("Task.Run(", copied, StringComparison.Ordinal));
        Assert.DoesNotContain("ReadContext = ", Read("CheckRun.cs"), StringComparison.Ordinal);
        // the first-time screen takes another project's results down (skeptic round 2)
        var view = Read("ResultsView.cs");
        var firstTime = view[view.IndexOf("internal void FirstTime(string project, string key, Action fill)", StringComparison.Ordinal)..];
        Assert.Contains("_content = new PanelContent(project, DateTime.Now, null, [], 0, new Dictionary<string, string>(), \"\", \"\", Key: key);",
                        firstTime[..firstTime.IndexOf("_missing.Children.Clear();", StringComparison.Ordinal)], StringComparison.Ordinal);
        // review round 3: the last project's status line cleared; and kept results that didn't stand meet Check's gates
        // again (a form edited meanwhile is never checked under), never a bare check
        Assert.Contains("Say(_checkAgainState.Status(\"\"), announce: true, ifChanged: true);",
                        firstTime[..firstTime.IndexOf("_missing.Children.Clear();", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Contains("if (!stands)\n                AfterKept(app, doc);", project.Replace("\r\n", "\n"), StringComparison.Ordinal);
        var after = project[project.IndexOf("private static void AfterKept(", StringComparison.Ordinal)..];
        Assert.True(after.IndexOf("SetupRun.Unsaved(doc)", StringComparison.Ordinal) is var unsaved and > 0
                    && unsaved < after.IndexOf("Run(ui, doc);", StringComparison.Ordinal));
        var run = Read("CheckRun.cs");
        Assert.Contains("CheckProjectCommand.Kept.Forget();", run, StringComparison.Ordinal);
        var pane = Read("ResultsPane.cs");
        Assert.Contains("CheckProjectCommand.Kept.Changed(e.GetDocument() is { } changed ? DocKeys.Of(changed) : null);", pane, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Kept.Changed(DocKeys.Of(e.Document));", pane, StringComparison.Ordinal);
        Assert.Contains("CheckProjectCommand.Check(ui, again: true);", pane, StringComparison.Ordinal);
        // the change handler forgets first, in its own try, and forgets when the event can't be read
        var changed = pane[pane.IndexOf("internal static void OnDocumentChanged(", StringComparison.Ordinal)..];
        changed = changed[..changed.IndexOf("internal static void OnDocumentClosing(", StringComparison.Ordinal)];
        Assert.True(changed.IndexOf("Kept.Changed(", StringComparison.Ordinal) < changed.IndexOf("var doc = e.GetDocument();", StringComparison.Ordinal));
        Assert.Contains("CheckProjectCommand.Kept.Forget();", changed, StringComparison.Ordinal);
    }
}
