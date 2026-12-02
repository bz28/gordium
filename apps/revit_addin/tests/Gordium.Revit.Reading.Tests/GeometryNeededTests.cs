using System.Text.Json.Nodes;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6's first speed-up: the Revit layer copies an element's geometry only when the site reader reads it
/// (<see cref="SiteReader.ReadsGeometry"/>). Proved here without Revit: for every conformance scene, and for a scene
/// with every kind of element whose geometry is left out (a model group's, a linked model's whole drawing, a view's,
/// an annotation's, a room's, inside a linked model too), the description and everything sent to the worker's
/// left-out question are exactly the same, character for character, with that geometry left out as with it read.
/// The comparison is shown to notice a dropped geometry that is read (a floor block's, a sub-component's).</summary>
public sealed class GeometryNeededTests
{
    public static TheoryData<string> Scenes()
    {
        var d = new TheoryData<string>();
        foreach (var s in SceneDrawing.All)
            d.Add(s.Name);
        return d;
    }

    /// <summary>The worker's left-out question answered the same way for the same question (no worker needed): each
    /// object left out, touching every other one; and everything asked kept, to compare.</summary>
    private sealed class Recording : ILeftOutAsker
    {
        public readonly List<string> Asked = [];

        public Task<IReadOnlyList<LeftOutDecision>> AskAsync(JsonObject? lot, JsonArray objects, JsonArray buildings,
                                                             JsonObject definitions, CancellationToken cancel)
        {
            Asked.Add(new JsonObject
            {
                ["lot"] = lot?.DeepClone(), ["objects"] = objects.DeepClone(), ["buildings"] = buildings.DeepClone(),
                ["definitions"] = definitions.DeepClone(),
            }.ToJsonString());
            IReadOnlyList<LeftOutDecision> answer = objects.Select((o, i) => new LeftOutDecision(o!["id"]!.GetValue<string>(), true, i % 2 == 0)).ToList();
            return Task.FromResult(answer);
        }
    }

    /// <summary>The description, the phase and options checked, and every question asked of the worker, as text.</summary>
    private static async Task<string> Described(RevitModel model, JsonObject facts)
    {
        var asker = new Recording();
        var read = await SiteReader.DescribeAsync(model, facts.DeepClone().AsObject(), asker);
        return new JsonObject
        {
            ["site"] = read.Site.DeepClone(), ["phase"] = read.PhaseChecked,
            ["options"] = new JsonArray(read.OptionsChecked.Select(o => (JsonNode)o).ToArray()),
            ["asked"] = new JsonArray(asker.Asked.Select(a => (JsonNode)a).ToArray()),
        }.ToJsonString();
    }

    /// <summary>The model as the Revit layer now copies it: every element <paramref name="reads"/> says isn't read
    /// without its geometry (none copied, nothing failed), in linked models too.</summary>
    internal static RevitModel Copied(RevitModel model, Func<RevitElement, bool> reads) => model with
    {
        Elements = model.Elements.Select(e =>
        {
            var kept = e.Link is { Document: { } linked } link ? e with { Link = link with { Document = Copied(linked, reads) } } : e;
            return reads(kept) ? kept : kept with { Geometry = null, CoarserGeometry = null, GeometryFailed = false };
        }).ToList(),
    };

    private static IEnumerable<RevitElement> Every(RevitModel model) =>
        model.Elements.SelectMany(e => e.Link?.Document is { } linked ? Every(linked).Prepend(e) : [e]);

    [Theory]
    [MemberData(nameof(Scenes))]
    public async Task A_scene_reads_the_same_with_the_geometry_it_doesnt_read_left_out(string name)
    {
        var scene = SceneDrawing.Named(name);
        foreach (var step in scene.Steps)
        {
            var model = scene.Model(step);
            Assert.Equal(await Described(model, scene.Facts), await Described(Copied(model, SiteReader.ReadsGeometry), scene.Facts));
        }
    }

    /// <summary>Scene 01's house with every kind of element the Revit layer no longer copies the geometry of, each
    /// holding geometry as Revit gives it (a group the drawing of its members, a link the drawing of its whole model),
    /// a sub-component of a category the reader doesn't look at (never seen in Revit, but its geometry is carried into
    /// its host, so it is copied), and a link holding the same kinds.</summary>
    private static (RevitModel Model, JsonObject Facts) Crowded()
    {
        var scene = SceneDrawing.Named("01_box_house");
        var model = scene.Model(scene.Steps[0]);
        var f = new FakeRevit(model.InternalToShared);
        SolidItem Box(double x, double y, double size, double height) =>
            f.Prism([(x, y), (x + size, y), (x + size, y + size), (x, y + size)], 0, height);
        var shed = Box(2, 2, 4, 8);
        var post = Box(3, 3, 0.5, 9);
        RevitElement Unread(string id, string category, string name, IReadOnlyList<GeometryItem> geometry) =>
            FakeRevit.Part(id, category, name, geometry);
        IEnumerable<RevitElement> NotRead(string at) =>
        [
            Unread(at + "group", "OST_IOSModelGroups", "Model Groups", [shed, post]) with { Kind = ElementKind.Group },
            Unread(at + "detail", "OST_DetailComponents", "Detail Items", [Box(1, 1, 1, 1)]) with { ViewSpecific = true },
            Unread(at + "tag", "OST_DoorTags", "Door Tags", [Box(1, 1, 1, 1)]) with { CategoryType = CategoryType.Annotation },
            Unread(at + "room", "OST_Rooms", "Rooms", [Box(0, 0, 10, 8)]),
            Unread(at + "level", "OST_Levels", "Levels", [new LineworkItem()]),
            Unread(at + "failed", "OST_Grids", "Grids", []) with { Geometry = null, GeometryFailed = true },
        ];
        var inner = new RevitModel
        {
            Document = "inner.rvt",
            Elements = [FakeRevit.Family("inner-shed", [shed]), .. NotRead("inner-")],
        };
        var linked = new RevitModel
        {
            Document = "linked.rvt",
            Elements =
            [
                FakeRevit.Family("linked-shed", [shed]), .. NotRead("linked-"),
                FakeRevit.LinkOf("linked-link", inner) with { Geometry = [new InstanceItem([shed])] },
            ],
        };
        var host = FakeRevit.Family("host", [shed]);
        var sub = FakeRevit.Family("sub", [Box(6.5, 2, 1, 12)], "OST_Lines", "Lines") with { SuperComponent = "host" };
        return (model with
        {
            Elements =
            [
                .. model.Elements, host, sub, .. NotRead("host-"),
                FakeRevit.LinkOf("link", linked) with { Geometry = [new InstanceItem([shed, post])] },
                FakeRevit.LinkOf("unloaded", linked, status: "NotLoaded") with { Geometry = [new InstanceItem([shed])] },
            ],
        }, scene.Facts);
    }

    [Fact]
    public async Task Every_kind_of_element_whose_geometry_isnt_copied_reads_the_same_without_it()
    {
        var (model, facts) = Crowded();
        var copied = Copied(model, SiteReader.ReadsGeometry);
        // not vacuous: each kind is left out, inside the links too, and each held geometry before
        var left = Every(model).Where(e => !SiteReader.ReadsGeometry(e)).Select(e => e.UniqueId).ToHashSet();
        foreach (var at in new[] { "host-", "linked-", "inner-" })
            foreach (var kind in new[] { "group", "detail", "tag", "room", "level", "failed" })
                Assert.Contains(at + kind, left);
        Assert.Contains("link", left);
        Assert.Contains("linked-link", left);
        Assert.Contains("unloaded", left);
        Assert.True(Every(model).Count(e => left.Contains(e.UniqueId) && (e.Geometry is { Count: > 0 } || e.GeometryFailed)) >= 20);
        Assert.All(Every(copied).Where(e => left.Contains(e.UniqueId)), e => Assert.True(e.Geometry is null && !e.GeometryFailed));
        // the sub-component, of a category never looked at, is read: its geometry is carried into its host
        Assert.DoesNotContain("sub", left);
        Assert.Equal(await Described(model, facts), await Described(copied, facts));
    }

    [Fact]
    public async Task The_comparison_notices_a_geometry_the_reader_reads_left_out()
    {
        var (model, facts) = Crowded();
        var full = await Described(model, facts);
        // the sub-component's geometry dropped (as a rule that copied only what is looked at would): its host's box
        // and definition shrink, so the description differs
        Assert.NotEqual(full, await Described(Copied(model, e => e.Kind != ElementKind.LinkInstance && SiteReader.Looked(e)), facts));
        // the house's floor blocks dropped (scene 01's house is drawn as two): the building differs
        Assert.Contains(model.Elements, e => e.Mark == GordiumMark.FloorBlock && e.Geometry is { Count: > 0 });
        Assert.NotEqual(full, await Described(Copied(model, e => SiteReader.ReadsGeometry(e) && e.Mark != GordiumMark.FloorBlock), facts));
    }

    [Fact]
    public void The_Revit_layer_asks_before_it_copies_any_geometry()
    {
        var source = File.ReadAllText(Path.Combine(Env.Repo, "apps", "revit_addin", "src", "Gordium.Revit.Addin", "RevitRead.cs")).Replace("\r\n", "\n");
        var asked = source.IndexOf("if (!SiteReader.ReadsGeometry(bare))", StringComparison.Ordinal);
        Assert.True(asked > 0);
        // every geometry read of an element comes after the question (a grade marker's point is its location, read
        // in the bare record: MarkerPoint)
        var element = source.IndexOf("private static RevitElement Element(", StringComparison.Ordinal);
        var bare = source.IndexOf("private static RevitElement Bare(", StringComparison.Ordinal);
        Assert.True(element > 0 && bare > asked);
        var body = source[element..bare];
        Assert.True(body.IndexOf("get_Geometry", StringComparison.Ordinal) > body.IndexOf("SiteReader.ReadsGeometry", StringComparison.Ordinal));
        Assert.DoesNotContain("get_Geometry(options)", source[bare..source.IndexOf("private static ElementKind Kind(", StringComparison.Ordinal)]);
    }
}
