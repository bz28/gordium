using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-227 (live, 2026-12-25): after a checked project was closed, the Setup form kept its Document and Revit's
/// Equals on it threw InvalidObjectException, so Project details and Check failed on every other project until Revit
/// restarted. A held project closed since is never compared, and is let go as any project closes.</summary>
public class HeldDocumentTests
{
    /// <summary>A stand-in for Revit's Document: comparing a closed one throws, as Revit's does.</summary>
    private sealed class Doc(string name)
    {
        public bool Open { get; set; } = true;
        public bool Same(Doc other) => !Open || !other.Open
            ? throw new InvalidOperationException("InvalidObjectException: the referenced object is not valid")
            : ReferenceEquals(this, other);
        public override string ToString() => name;
    }

    private static bool Is(Doc? held, Doc doc) => HeldDocument.Is(held, doc, d => d.Open, (a, b) => a.Same(b));
    private static bool LetGo(Doc? held, Doc doc) => HeldDocument.LetGo(held, doc, d => d.Open, (a, b) => a.Same(b));

    [Fact]
    public void A_project_closed_since_is_never_compared_and_never_the_one_asked_about()
    {
        var a = new Doc("A");
        var b = new Doc("B");
        Assert.True(Is(a, a));
        Assert.False(Is(a, b));
        Assert.False(Is(null, b));
        a.Open = false;                                       // A checked, then closed; B opened
        Assert.False(Is(a, b));                               // never a throw: Project details and Check on B go on
        Assert.False(Is(b, a));                               // nor asked about a closed one
    }

    [Fact]
    public void What_is_held_goes_as_its_project_closes_or_if_it_closed_already()
    {
        var a = new Doc("A");
        var b = new Doc("B");
        Assert.True(LetGo(a, a));                             // A closing: its form, draft and results go
        Assert.False(LetGo(a, b));                            // B closing: A's stay
        Assert.False(LetGo(null, a));
        a.Open = false;
        Assert.True(LetGo(a, b));                             // A closed already (its own closing missed): let go too
    }

    private static string Addin(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The add-in's side, which needs Revit to run: every held Document compared through Held.Is (IsValidObject
    /// first), and the form's project let go as a project closes (behaviour skeptic: the guard alone was pinned, not its
    /// use).</summary>
    [Fact]
    public void The_addin_compares_held_projects_only_while_open_and_lets_go_of_the_closing_one()
    {
        var held = Addin("Held.cs");
        Assert.Contains("HeldDocument.Is(held, doc, d => d.IsValidObject, (a, b) => a.Equals(b))", held, StringComparison.Ordinal);
        Assert.Contains("HeldDocument.LetGo(held, closing, d => d.IsValidObject, (a, b) => a.Equals(b))", held, StringComparison.Ordinal);
        var setup = Addin("SetupFlow.cs");
        var run = Addin("CheckRun.cs");
        var pane = Addin("ResultsPane.cs");
        foreach (var (name, text) in new[] { ("SetupFlow.cs", setup), ("CheckRun.cs", run), ("ResultsPane.cs", pane) })
            foreach (var raw in new[] { "_doc.Equals(", "r.Doc.Equals(", "Equals(_checked)" })
                Assert.False(text.Contains(raw, StringComparison.Ordinal), $"{name} compares a held project with {raw}: it throws once that project closed");
        Assert.Contains("&& Held.Is(r.Doc, doc);", run, StringComparison.Ordinal);
        var closing = pane[pane.IndexOf("    internal static void OnDocumentClosing(", StringComparison.Ordinal)..];
        closing = closing[..closing.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("SetupRun.Forget(e.Document);", closing, StringComparison.Ordinal);
        Assert.Contains("if (!Held.LetGo(_checked, e.Document))", closing, StringComparison.Ordinal);
        // "these results" only with rows on screen: the Setup form, first-time and "Not checked yet" screens hold a
        // placeholder with no model, and Held is set for them too (review round 2)
        Assert.Contains("Failed(CheckFailures.OnClose(checking, results: _view?.HasResults == true));", closing, StringComparison.Ordinal);
        var view = Addin("ResultsView.cs");
        Assert.Contains("internal bool HasResults => _content?.Model is not null && !_failed;", view, StringComparison.Ordinal);
        var forget = setup[setup.IndexOf("    internal static void Forget(Document closing)", StringComparison.Ordinal)..];
        forget = forget[..forget.IndexOf("\n    }\n", StringComparison.Ordinal)];
        foreach (var cleared in new[] { "_doc = null;", "_model = null;", "_shown = null;", "_lookup = null;", "Draft.Clear();" })
            Assert.Contains(cleared, forget, StringComparison.Ordinal);
        Assert.Contains("if (!Held.LetGo(_doc, closing))", forget, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pane_says_before_the_check_finished_only_while_one_ran()
    {
        var running = CheckFailures.OnClose(checking: true, results: true);
        Assert.Equal("The project was closed before the check finished. Open it and run a check.", running.Words);
        Assert.Equal(CheckFailures.NothingChecked, running.Safety);
        var after = CheckFailures.OnClose(checking: false, results: true);
        Assert.Equal("The project was closed", after.Title);
        // its kept answer is cleared as it closes: run again, never a promise of the old results (wording skeptic)
        Assert.Equal("The project these results were for was closed. Open it and run the check again.", after.Words);
        Assert.DoesNotContain("before the check finished", after.Words, StringComparison.Ordinal);
        // its check ran: never "Nothing was checked"
        Assert.Equal(CheckFailures.ClosedResults, after.Safety);
        Assert.DoesNotContain("Nothing was checked", after.Safety, StringComparison.Ordinal);
        Assert.Equal(FailureKind.ProjectClosed, after.Kind);
        Assert.Equal(FailureAction.None, after.Action);
        // the Setup form, the first-time screen or a failed check's card: no results, so never "these results"
        var none = CheckFailures.OnClose(checking: false, results: false);
        Assert.Equal("The project shown here was closed. Open it to carry on.", none.Words);
        Assert.Equal(CheckFailures.ClosedNothing, none.Safety);
        Assert.DoesNotContain("before the check finished", none.Words, StringComparison.Ordinal);
    }
}
