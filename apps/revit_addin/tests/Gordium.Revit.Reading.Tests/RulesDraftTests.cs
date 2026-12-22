using System.Net;
using System.Text;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>Decision 3 of the pane design pass (GOD-30): the rules are drafts, said in one line, the same words in About,
/// under Details and on the Summary's first page (GOD-30 review round 2: none of the three was pinned).</summary>
public sealed class RulesDraftTests
{
    [Fact]
    public void The_drafts_line_is_said_in_About_under_Details_and_on_the_Summary()
    {
        Assert.Equal("Rules drafted from the code's text and verified by code; not yet reviewed by an architect.", RulesDraft.Line);
        // About: the line first, then the build
        var about = RulesDraft.About("2027", "b1", "net10", "C:/log.txt");
        Assert.StartsWith(RulesDraft.Line + "\n\n", about, StringComparison.Ordinal);
        Assert.Contains("Revit: 2027", about, StringComparison.Ordinal);
        // GOD-123: About says the one Revit the add-in is built for, the same the add-in's csproj builds against, and
        // the install refuses any other
        Assert.Contains("\n\nBuilt for Revit 2027\nRevit: 2027\n", about, StringComparison.Ordinal);
        var csproj = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "Gordium.Revit.Addin.csproj"), Encoding.UTF8);
        Assert.Contains("<TargetFramework>net10.0-windows</TargetFramework>", csproj, StringComparison.Ordinal);
        Assert.Contains("<RevitVersion>2027</RevitVersion>", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("net8.0-windows</", csproj, StringComparison.Ordinal);
        var install = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "install_trial_addin.ps1"), Encoding.UTF8);
        Assert.Contains("if ($Revit -ne \"2027\") { throw \"Gordium requires Revit 2027", install, StringComparison.Ordinal);
        Assert.Contains("throw \"Gordium requires Revit 2027: no Revit 2027 (its RevitAPI.dll) under $autodesk, $what.", install, StringComparison.Ordinal);
        var commands = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "Commands.cs"), Encoding.UTF8);
        Assert.Contains("RulesDraft.About(revit, Trial.Build(), Trial.Runtime(), Trial.LogPath())", commands, StringComparison.Ordinal);
        // the Summary's first page
        var at = new DateTime(2026, 12, 20, 9, 0, 0);
        var html = ComplianceSummary.Html(UxAnswers.Model(UxAnswers.Answer("complies", UxAnswers.Item("a", "complies"))), "House", at, at);
        Assert.Contains("<p class=\"muted\" id=\"rules-draft\">" + WebUtility.HtmlEncode(RulesDraft.Line) + "</p>", html, StringComparison.Ordinal);
        // under Details in the pane
        var view = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "ResultsView.cs"), Encoding.UTF8);
        Assert.Contains("var draft = Small(RulesDraft.Line, top: 4);", view, StringComparison.Ordinal);
        Assert.Contains("draft.Tag = RulesDraftTag;", view, StringComparison.Ordinal);
        // on Project details' Summary step (GOD-29 review round 7: a second copy of the sentence had crept in there)
        var setup = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "SetupFrame.cs"), Encoding.UTF8);
        Assert.Contains("Muted(RulesDraft.Line,", setup, StringComparison.Ordinal);
        Assert.Null(typeof(PaneWords).GetField("RulesAreDrafts"));
    }
}
