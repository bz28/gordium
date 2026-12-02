using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6 PR 3's Revit layer, pinned in its source (it builds only on Windows with Revit): the read again
/// keeps an element, a room or an opening only through <see cref="ReadReuse"/>'s tested rules; whatever the reuse can't
/// follow makes the read whole; every change Revit reports is kept, the read's own aside; a change that can't be
/// followed lets every kept read go and never stops the stale marking that follows it.</summary>
public sealed class ReadCacheTests
{
    private static string Addin(string file) =>
        File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", file)).Replace("\r\n", "\n");

    private static string Between(string text, string from, string to)
    {
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, $"not found: {from}");
        var b = text.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        return text[a..(b < 0 ? text.Length : b)];
    }

    [Fact]
    public void What_is_kept_is_kept_only_by_the_tested_rules()
    {
        var copy = Between(Addin("CheckRead.cs"), "    private IEnumerable<string?> Copy()", "\n    }\n");
        Assert.Contains("ReadReuse.KeepElement(id, inLast: true, touched)", copy);
        var reuse = Addin("ReadCache.cs");
        Assert.Contains("ReadReuse.KeepRoom(id, r.Reach, touched, touchedBoxes)", reuse);
        Assert.Contains("ReadReuse.KeepOpening(id, o.Record, o.Reach, touched, touchedIds, touchedBoxes)", reuse);
        Assert.Contains("reuse?.Room(id, room, ReadReuse.RoomReach(room));", Addin("RevitInterior.cs"));
        Assert.Contains("return ReadReuse.OpeningReach(Box3.Turned(", Addin("RevitInterior.cs"));
    }

    [Fact]
    public void Whatever_the_reuse_cant_follow_makes_the_read_whole()
    {
        var copy = Between(Addin("CheckRead.cs"), "    private IEnumerable<string?> Copy()", "\n    }\n");
        foreach (var why in new[] { "no earlier read of this project is kept", "a workshared project", "a reload isn't reported",
                                    "last.Changes.Whole ? last.Changes.WholeBecause", "last.Settled != settled", "_before.MarksAdded > 0" })
            Assert.Contains(why, copy);
        Assert.Contains("var kept = whole is null ? last : null;", copy);
        var unfollowed = Between(Addin("ReadCache.cs"), "    private static string? Unfollowed(Element? e) => e switch", "\n    };\n");
        foreach (var kind in new[] { "null =>", "ElementType", "Family", "Level", "Phase", "DesignOption", "RevitLinkInstance or RevitLinkType",
                                     "ImportInstance or CADLinkType", "ParameterElement" })
            Assert.Contains(kind, unfollowed);
    }

    [Fact]
    public void Every_change_is_kept_the_reads_own_aside_and_one_that_cant_be_followed_lets_every_kept_read_go()
    {
        var cache = Addin("ReadCache.cs");
        var changed = Between(cache, "    internal static void Changed(DocumentChangedEventArgs e)", "\n    }\n");
        Assert.Contains("Follow(e);", changed);
        Assert.Contains("Kept.Clear();", changed);
        Assert.Contains("if (CheckRead.InSlice)\n            return;", Between(cache, "    private static void Follow(", "\n    }\n"));
        // run first and on its own, before the stale marking's try: it can't keep that from running
        var pane = Between(Addin("ResultsPane.cs"), "    internal static void OnDocumentChanged(", "\n    }\n");
        var follow = pane.IndexOf("ReadCache.Changed(e);", StringComparison.Ordinal);
        Assert.True(follow >= 0 && follow < pane.IndexOf("\n        try\n", StringComparison.Ordinal));
        Assert.Contains("ReadCache.Forget(e.Document);", Addin("ResultsPane.cs"));
        // kept only once the read is whole and as the model is now
        var slice = Between(Addin("CheckRead.cs"), "    private void Slice(UIApplication ui)", "\n    }\n");
        Assert.True(slice.IndexOf("ReadCache.Keep(_next);", StringComparison.Ordinal) > slice.IndexOf("if (end == SliceEnd.Restarted)", StringComparison.Ordinal));
    }
}
