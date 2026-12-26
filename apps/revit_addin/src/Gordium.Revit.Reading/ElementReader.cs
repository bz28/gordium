using System.Text.Json.Nodes;

namespace Gordium.Revit.Reading;

/// <summary>A left-out candidate: an element that could be a building and isn't measured, as sent to
/// <c>objects.left_out</c> (<see cref="Sent"/>), and what the description lists of it if it is left out. For a site
/// slab (<see cref="SiteSlabs"/>), <see cref="Slab"/> is the description's <c>left_out[].slab</c> and
/// <see cref="Name"/> the element's name, sent with a slab and with one standing apart (<c>left_out[].name</c>), so the
/// rows can say which. <see cref="CouldBeBuilding"/>: false for an element that can't be a structure (a tree, an
/// entourage person or car, an element marked "Not a structure"; <see cref="SiteReader.NotStructures"/>), so standing
/// apart it keeps no yard waiting. <see cref="Ground"/>: a Toposolid's or an older topography surface's flat faces
/// (shared coordinates, as <see cref="Read.Walk"/> sends them), so <see cref="GroundCover"/> can tell whether it is the
/// lot's ground (then it is no candidate: GOD-242); null for anything else.</summary>
internal sealed record Candidate(string Id, string Layer, bool Context, JsonObject Sent, Box3? Box, string GroundKind, bool Closed,
                                 string? Slab = null, string? Name = null, bool CouldBeBuilding = true,
                                 IReadOnlyList<JsonObject>? Ground = null);

/// <summary>What the reader gathered from one element's geometry (design note, section 2).</summary>
internal sealed class Gathered
{
    public readonly List<JsonObject> Faces = [];
    public readonly List<JsonObject> Problems = [];
    public readonly BoxBuilder Box = new();
    public readonly List<(double X, double Y)> Plan = [];
    public readonly List<Xyz> Points = [];
    public bool HasFaces, Other, MissingPart, AnySolid, AnyMesh, AllClosed = true;

    public void Point(Xyz p)
    {
        if (!p.IsFinite)
            throw new ArgumentException("a point of the model isn't a number");
        Box.Add(p);
        Plan.Add((p.X, p.Y));
        Points.Add(p);
    }

    public void Problem(JsonObject p)
    {
        if (!Problems.Any(q => JsonNode.DeepEquals(q, p)))
            Problems.Add(p);
    }
}

/// <summary>One read of a model: each element sorted into a building, an object that couldn't be sent, a left-out
/// candidate, a grade point, or nothing.</summary>
internal sealed class Read(RevitModel model)
{
    public readonly Transform3 ToShared = model.InternalToShared;
    public readonly List<JsonObject> Buildings = [];
    public readonly List<JsonObject> Unsent = [];
    public readonly List<Box3> BuildingBoxes = [];
    public readonly List<Candidate> Candidates = [];
    public readonly JsonObject Definitions = new();
    /// <summary>The markers placed with "Place spot grades" and "Place finished spot grades": each one's UniqueId and
    /// where it stands (internal coordinates). Only its plan place is ever used: its height is re-taken from the ground
    /// at read time (<see cref="SiteReader"/>'s Grade), never the height it was placed or moved at.</summary>
    public readonly List<(string Id, Xyz At)> SpotGrades = [];
    public readonly List<(string Id, Xyz At)> FinishedGrades = [];

    /// <summary>The floors outside the house (<see cref="SiteSlabs"/>), by UniqueId, with what each is marked.</summary>
    private readonly IReadOnlyDictionary<string, SiteSlab> _slabs = SiteSlabs.Find(model);

    /// <summary>False whenever any user workset is closed (whether or not its elements can still be read: to
    /// check), or a linked model, at any depth, isn't loaded: the reader can't have looked at everything.</summary>
    public bool InventoryComplete = model.UserWorksets.All(w => w.IsOpen);

    /// <summary>A linked model, at any depth, holds a property line: the lot may be in it, not in the host (as Rhino's
    /// <c>lot_block</c>, a block holding anything on the Site layer).</summary>
    public bool LotInLink;

    public void Element(RevitElement e)
    {
        switch (e)
        {
            case { Mark: GordiumMark.SpotGrade or GordiumMark.FinishedGrade }:
                var at = e.Location is { IsFinite: true } p ? p
                    : throw new ReadRefusedException(
                        $"the grade marker {(NotAStairReadings.RevitId(e.UniqueId) is { } n ? $"with element id {n}" : e.UniqueId)} has no " +
                        "location Gordium can read: delete it and place it again");
                (e.Mark == GordiumMark.SpotGrade ? SpotGrades : FinishedGrades).Add((e.UniqueId, at));
                break;
            case { Kind: ElementKind.LinkInstance }:
                Link(e);
                break;
            case { Kind: ElementKind.CoordinationModel }:
                CoordinationModel(e);
                break;
            case { Mark: GordiumMark.Context, Kind: ElementKind.FamilyInstance or ElementKind.CadImport }:
                Family(e, context: true);
                break;
            case { Mark: GordiumMark.Context }:
                Ordinary(e, context: true);
                break;
            case var _ when _slabs.TryGetValue(e.UniqueId, out var slab) && slab.Kind != SlabKind.Building:
                Slab(e, slab);
                break;
            // a floor block, a building category, or marked a porch, deck, landing, ramp, garage, shed or carport: the
            // one predicate Fold and Coarser ask too (review round 2)
            case var _ when SiteReader.IsBuildingPart(e):
                Building(e);
                break;
            case { Kind: ElementKind.FamilyInstance or ElementKind.CadImport }:
                Family(e, context: false);
                break;
            case { Kind: ElementKind.Toposolid }:
                Toposolid(e);
                break;
            default:
                Ordinary(e, context: false);
                break;
        }
    }

    // ---- objects on the lot that aren't the building: what the architect marked them --------------------------------

    /// <summary>What <see cref="Marks.SiteObject"/> says the element is, or null (not marked, a word not in
    /// <see cref="SiteObjectKinds"/>, or a category the mark isn't bound to: never read there).</summary>
    internal static SiteObjectKind? SiteObject(RevitElement e) =>
        Marks.SiteObject.Categories.Contains(e.BuiltInCategory)
        && e.InstanceMarks.TryGetValue(Marks.SiteObject.Guid, out var v) ? SiteObjectKinds.Of(Marks.Text(v)) : null;

    /// <summary>A candidate as its mark and category say (reading design note, section 1, "Objects standing apart"):
    /// marked "Not a structure", or a tree or entourage (<see cref="SiteReader.NotStructures"/>), it can't be a building
    /// (<c>could_be_building: false</c>); otherwise as before. Never a slab (<c>left_out[].slab</c> comes from a Floor
    /// alone, <see cref="SiteSlabs"/>). Never for a context object (the neighbourhood's).</summary>
    private static Candidate Marked(RevitElement e, Candidate c) =>
        !c.Context && (SiteObject(e) is SiteObjectKind.NotAStructure || SiteReader.NotStructures.Contains(e.BuiltInCategory))
            ? c with { CouldBeBuilding = false } : c;

    // ---- buildings ----------------------------------------------------------------------------------------------

    /// <summary>A building part (<see cref="SiteReader.IsBuildingPart"/>: a building-category element, a floor block,
    /// or one marked a porch, deck, landing, ramp, garage, shed or carport with "Gordium: Site object is"): one building, the faces of all its solids (design
    /// note, sections 1 and 2). Never skipped for having nothing to send: then it is an object that couldn't be
    /// sent, so every building measure needs review (Rhino sends an empty solid on the Building layer as a building
    /// with no faces).</summary>
    private void Building(RevitElement e)
    {
        if (e.GeometryFailed)
        {
            Unsend(e, e.Category, RevitBox(e, ToShared));
            return;
        }
        var g = e.Geometry is null ? null : Walk(e.Geometry, ToShared, e);
        if (g is { Other: true })
        {
            Unsend(e, e.Category, Union(g.Box.Box, RevitBox(e, ToShared)));
            return;
        }
        if (g is null || !g.HasFaces)
        {
            if (e.Kind == ElementKind.CurtainWallHost && g is { MissingPart: false })
                return;                  // its panels and mullions are their own elements; it has no faces of its own
            Unsend(e, $"a {e.Category} element with no geometry", RevitBox(e, ToShared));
            return;
        }
        if (g.MissingPart)               // a nested family that gave nothing: the building may be bigger than its faces
            g.Problem(SiteReader.Problem("tool_words",
                ("words", "part of this element (a nested family) has no geometry to read, so it may be bigger than measured")));
        var coarser = CoarserBox(e, g);
        if (coarser is { Bigger: true })  // drawn bigger at Medium or Coarse detail: its faces are Fine's alone
            g.Problem(SiteReader.Problem("tool_words",
                ("words", "part of this element is drawn only at Medium or Coarse detail, so it may be bigger than measured")));
        var b = new JsonObject
        {
            ["id"] = e.UniqueId, ["role"] = "building", ["layer"] = e.Category,
            ["floor"] = e.Mark == GordiumMark.FloorBlock ? FloorHeight(e.FloorMark) : null,
            ["faces"] = new JsonArray(g.Faces.Select(f => (JsonNode)f).ToArray()),
            ["problems"] = new JsonArray(g.Problems.Select(p => (JsonNode)p).ToArray()),
        };
        if (e.Name is { } name)
            b["name"] = name;
        Buildings.Add(b);
        if (Union(Union(g.Box.Box, RevitBox(e, ToShared)), coarser?.Box) is { } box)
            BuildingBoxes.Add(box);
    }

    /// <summary>A building part's geometry at Medium and Coarse detail, against its Fine drawing: its box, and whether
    /// it draws anything Fine doesn't. The cautious test (review round 1): the coarser drawing passes only if it
    /// repeats Fine, every point it has within the model's vertex tolerance of a Fine point and every face it sends
    /// one Fine sends too; anything else (a part inside Fine's box but off its solids, a curved piece, a piece of a
    /// kind the reader doesn't know) may make the building bigger than measured. A coarser drawing that is smaller
    /// or simpler than Fine is flagged too: that only asks for review. Null when there is none.</summary>
    private (Box3? Box, bool Bigger)? CoarserBox(RevitElement e, Gathered fine)
    {
        if (SiteReader.Drawn(e.CoarserGeometry) is not { Count: > 0 } more)
            return null;
        var c = Walk(more, ToShared, e);
        var tol = model.VertexTolerance;
        var near = new PointGrid(fine.Points, tol);       // near-linear, not every point against every point (round 2)
        var newPoint = c.Points.Any(p => !near.Has(p));
        var fineFaces = fine.Faces.Select(FaceKey).ToHashSet();
        var newFace = c.Faces.Any(f => !fineFaces.Contains(FaceKey(f)));
        return (c.Box.Box, newPoint || newFace || c.Other || c.MissingPart || c.Problems.Count > fine.Problems.Count);
    }

    /// <summary>Points in cells a tolerance wide, so whether a point is within the tolerance of any of them is a look
    /// at its own cell and the 26 around it.</summary>
    private sealed class PointGrid
    {
        private readonly Dictionary<(long, long, long), List<Xyz>> cells = [];
        private readonly double size;

        public PointGrid(IEnumerable<Xyz> points, double tolerance)
        {
            size = tolerance > 0 ? tolerance : 1e-9;
            foreach (var p in points)
            {
                var k = Key(p);
                if (!cells.TryGetValue(k, out var list))
                    cells[k] = list = [];
                if (!list.Any(q => q.DistanceTo(p) <= size / 1000))
                    list.Add(p);
            }
        }

        private (long, long, long) Key(Xyz p) =>
            ((long)Math.Floor(p.X / size), (long)Math.Floor(p.Y / size), (long)Math.Floor(p.Z / size));

        public bool Has(Xyz p)
        {
            var (x, y, z) = Key(p);
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    for (var k = -1; k <= 1; k++)
                        if (cells.TryGetValue((x + i, y + j, z + k), out var list) && list.Any(q => q.DistanceTo(p) <= size))
                            return true;
            return false;
        }
    }

    /// <summary>A face as its corners, rounded to a ten-thousandth of a foot and sorted: the same face from any start
    /// and either way round.</summary>
    private static string FaceKey(JsonObject face)
    {
        IEnumerable<string> Corners(JsonNode? ring) => (ring?.AsArray() ?? []).Select(p => string.Join(",",
            p!.AsArray().Select(v => Math.Round(v!.GetValue<double>(), 4).ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        var holes = (face["holes"]?.AsArray() ?? []).Select(h => string.Join(";", Corners(h).Order()));
        return string.Join(";", Corners(face["points"]).Order()) + "|" + string.Join("|", holes.Order());
    }

    /// <summary>A floor block's height as drawn, from its mark "&lt;story&gt;;&lt;height&gt;", or null when it can't be read
    /// (<c>read_3dm._floor_height</c>).</summary>
    internal static double? FloorHeight(string? mark)
    {
        var parts = mark?.Split(';');
        return parts is { Length: >= 2 } && double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var h) && double.IsFinite(h) ? h : null;
    }

    private void Unsend(RevitElement e, string kind, Box3? box)
    {
        if (kind.Length == 0)
            kind = "an element with no category";             // the description never takes an empty kind
        Unsent.Add(new JsonObject
        {
            ["id"] = e.UniqueId, ["layer"] = e.Category, ["kind"] = kind,
            ["problem"] = SiteReader.Problem("not_a_solid", ("kind", kind), ("layer", e.Category.Length > 0 ? e.Category : "no category")),
        });
        if (box is { } b)
            BuildingBoxes.Add(b);         // anything near it may be part of it
    }

    // ---- site slabs ------------------------------------------------------------------------------------------------

    /// <summary>A floor outside the house not marked a porch, deck, landing or ramp (<see cref="SiteSlabs"/>): a
    /// left-out candidate whose <c>slab</c> says what it is marked (unmarked, a patio, parking), never a building and
    /// never measured, so it can't make a row fail or pass; the checker decides its rows. Not a building's box either.
    /// One whose geometry can't be read, or that has no face, is read as a building part is (an object that couldn't
    /// be sent: every building measure needs review), as it was before.</summary>
    private void Slab(RevitElement e, SiteSlab slab)
    {
        var g = e.GeometryFailed || e.Geometry is null ? null : Walk(e.Geometry, ToShared, e);
        if (g is null || g.Other || !g.HasFaces || g.MissingPart)
        {
            Building(e);
            return;
        }
        Candidates.Add(Make(e, g, Union(g.Box.Box, RevitBox(e, ToShared)), null, false, "Brep", g.AllClosed)
                       with { Slab = SlabKinds.Described(slab.Kind), Name = e.Name });
    }

    // ---- everything else that could be a building ----------------------------------------------------------------

    /// <summary>Any other element: left out when it has a solid or a mesh with faces (closed or not), skipped when it
    /// has only lines and points or no geometry at all (nothing that could be a building); an object that couldn't
    /// be sent when reading its geometry failed or it holds geometry of a kind the reader doesn't know.</summary>
    private void Ordinary(RevitElement e, bool context)
    {
        if (e.GeometryFailed)
        {
            Unsend(e, e.Category, RevitBox(e, ToShared));
            return;
        }
        if (e.Geometry is null)
            return;
        var g = Walk(e.Geometry, ToShared, e);
        if (g.Other)
        {
            Unsend(e, e.Category, Union(g.Box.Box, RevitBox(e, ToShared)));
            return;
        }
        if (!g.HasFaces && !g.MissingPart)
            return;                      // lines and points only: nothing that could be a building
        // a nested family that gave nothing: no box covers all of it, so its place can't be told (touching: null)
        var box = g.MissingPart ? null : Union(g.Box.Box, RevitBox(e, ToShared));
        var c = Marked(e, Make(e, g, box, null, context, g.AnyMesh && !g.AnySolid ? "Mesh" : "Brep", g.AllClosed));
        // an older topography surface (one open mesh and nothing else, as Revit gives a TopographySurface) may be the
        // lot's ground, by the Toposolid's own test (SiteReader.IsTheGround, GOD-242); an import in the category holding
        // more (a terrain mesh with a shed beside it) never is: the shed would go with it (review round 2)
        if (e.BuiltInCategory == Topography && e.Geometry is [MeshItem { IsClosed: not true }])
            c = c with { Ground = g.Faces };
        Candidates.Add(c);
    }

    /// <summary>A family instance (loadable or in-place) or a 3D CAD import off the building categories, and not marked a
    /// building with "Gordium: Site object is" (then it is one: <see cref="Building"/>): left out
    /// whatever its geometry, even none (design note, section 1); what it holds, at every depth, sent as its
    /// definition, so a nested family that gives nothing leaves it with no box (touching: null).</summary>
    private void Family(RevitElement e, bool context)
    {
        if (Unreadable(e, out var seen))
        {
            Unsend(e, e.Category, seen);
            return;
        }
        var key = e.UniqueId;
        Definitions[key] = new JsonObject { ["status"] = SiteReader.NotLinked, ["parts"] = Parts(e.Geometry ?? [], ToShared, key, e) };
        var g = e.Geometry is null ? new Gathered() : Walk(e.Geometry, ToShared, e);
        Candidates.Add(Marked(e, Make(e, g, Union(g.Box.Box, RevitBox(e, ToShared)), key, context, "Family", true)));
    }

    /// <summary>A coordination model: Revit gives no geometry for it (it is drawn for show only), so what it holds
    /// can't be told; left out as a linked model whose contents aren't known (as Rhino's linked block: on the lot
    /// and touching wherever it stands), never skipped as an element with no geometry (review round 5).</summary>
    private void CoordinationModel(RevitElement e)
    {
        var key = e.UniqueId;
        Definitions[key] = new JsonObject { ["status"] = SiteReader.CoordinationModelStatus, ["parts"] = new JsonArray() };
        Candidates.Add(Make(e, new Gathered(), RevitBox(e, ToShared), key, e.Mark == GordiumMark.Context, "Family", true));
    }

    /// <summary>The category of an older topography surface (and its subregions).</summary>
    internal const string Topography = "OST_Topography";

    /// <summary>A Toposolid: a left-out candidate carrying its flat faces (<see cref="Candidate.Ground"/>), so that one
    /// covering the lot is read as its ground and sent as no candidate at all (<see cref="SiteReader.IsTheGround"/>,
    /// GOD-242; a subdivision by the same test); any other (a pad, a berm, a planter, a path) stays left out as a closed solid that could be a
    /// building. Never labelled as looking like the ground in the first reader. One whose geometry can't be read is
    /// sent as an object that couldn't be; one with a part missing or no faces has no box (Revit's own box is never
    /// trusted alone), so it is never the ground.</summary>
    private void Toposolid(RevitElement e)
    {
        if (Unreadable(e, out var seen))
        {
            Unsend(e, e.Category, seen);
            return;
        }
        var g = e.Geometry is null ? new Gathered() : Walk(e.Geometry, ToShared, e);
        var box = g.MissingPart || !g.HasFaces ? null : Union(g.Box.Box, RevitBox(e, ToShared));
        Candidates.Add(Make(e, g, box, null, false, "Toposolid", true) with { Ground = g.Faces });
    }

    /// <summary>Whether reading the element's geometry threw, or it holds a piece of a kind the reader doesn't know:
    /// then it is sent as an object that couldn't be (every building measure needs review, lot or no lot), as every
    /// element is (design note, section 2). <paramref name="box"/>: what box it may have (Revit's own, and what was
    /// read), for touching.</summary>
    private bool Unreadable(RevitElement e, out Box3? box)
    {
        var g = e.GeometryFailed || e.Geometry is null ? null : Walk(e.Geometry, ToShared, e);
        box = Union(g?.Box.Box, RevitBox(e, ToShared));
        return e.GeometryFailed || g is { Other: true };
    }

    private static Candidate Make(RevitElement e, Gathered g, Box3? box, string? definition, bool context, string kind, bool closed)
    {
        var sent = new JsonObject { ["id"] = e.UniqueId, ["box"] = box is { } b ? Numbers(b.ToArray()) : null };
        var points = g.Plan.Count is > 0 and <= SiteReader.MaxPlanPoints ? g.Plan
            : box is { } c ? [(c.Min.X, c.Min.Y), (c.Max.X, c.Min.Y), (c.Max.X, c.Max.Y), (c.Min.X, c.Max.Y)]
            : null;
        if (points is not null)
            sent["points"] = new JsonArray(points.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray());
        if (definition is not null)
            sent["definition"] = definition;
        return new Candidate(e.UniqueId, e.Category, context, sent, box, kind, closed, Name: e.Name);
    }

    /// <summary>What a family holds, each piece a part as host_core reads it: a solid or mesh with faces, its box; a
    /// nested family, its own definition (<paramref name="key"/>/n), with a box only when it gives geometry, and left
    /// out when it holds only lines and empty solids (as Walk skips them); a piece of a kind the reader doesn't know,
    /// no box.</summary>
    private JsonArray Parts(IReadOnlyList<GeometryItem> items, Transform3 t, string key, RevitElement e)
    {
        var parts = new JsonArray();
        for (var i = 0; i < items.Count; i++)
        {
            switch (items[i])
            {
                case SolidItem { Faces.Count: > 0 } or MeshItem { Triangles.Count: > 0 }:
                    parts.Add(new JsonObject { ["box"] = Numbers(Walk([items[i]], t, e).Box.Box?.ToArray()) });
                    break;
                case OtherItem or InstanceItem { Items: null }:
                    parts.Add(new JsonObject { ["box"] = null });
                    break;
                case InstanceItem { Items: { } inner }:
                    var g = Walk([items[i]], t, e);   // the instance itself: one that gives nothing is MissingPart
                    if (!g.HasFaces && !g.MissingPart && !g.Other)
                        break;                   // lines and empty solids only: nothing that could be a building (review round 5)
                    var nested = $"{key}/{i}";
                    Definitions[nested] = new JsonObject { ["status"] = SiteReader.NotLinked, ["parts"] = Parts(inner, t, nested, e) };
                    parts.Add(new JsonObject { ["box"] = Numbers(g.Box.Box?.ToArray()), ["definition"] = nested });
                    break;
            }
        }
        return parts;
    }

    // ---- linked models ------------------------------------------------------------------------------------------

    /// <summary>A linked Revit model (proposed, design note, section 1). Not loaded: it can't be looked inside, so the
    /// reader hasn't looked at everything (<c>inventory_complete: false</c>). Loaded and holding any building part (a
    /// building-category element, a floor block, or one marked a porch, deck, landing, ramp, garage, shed or carport
    /// with "Gordium: Site object is": <see cref="SiteReader.IsBuildingPart"/>) at any depth of links inside links, or a closed workset of its own: an object that couldn't be sent
    /// (wherever it is placed), so every building measure needs review (<see cref="UnsendLinks"/>). A loaded link,
    /// either way, is a left-out candidate like a family (listed when objects.left_out says it is on the lot), what
    /// it holds sent as its definition. Inside a link every element counts, whatever its phase or design option: the
    /// link's own phase mapping isn't read (to check), and more is only more cautious.</summary>
    private void Link(RevitElement e)
    {
        if (e.Link is not { Status: "Loaded", Document: { } doc } link)
        {
            InventoryComplete = false;
            return;
        }
        var key = e.UniqueId;
        var inside = new Inside();
        var parts = LookInside(doc, ToShared.After(link.Transform), key, inside);
        var box = Union(inside.Box.Box, RevitBox(e, ToShared));
        if (inside.Unloaded)
            InventoryComplete = false;
        LotInLink |= inside.HoldsLot;
        if (inside.HoldsBuilding || inside.ClosedWorkset)
            UnsendLinks(e);              // and left out under its own id, below (scene 19)
        Definitions[key] = new JsonObject { ["status"] = SiteReader.LinkKnown, ["parts"] = parts };
        var g = new Gathered();
        foreach (var p in inside.Plan)
            g.Plan.Add(p);
        Candidates.Add(Make(e, g, inside.MissingPart ? null : box, key, false, "Link", true));
    }

    /// <summary>A linked model holding a building part (<see cref="SiteReader.IsBuildingPart"/>) at any depth, or a closed workset of its own: an
    /// object that couldn't be sent, so every building measure needs review, wherever it is placed (design note,
    /// section 1). Ids are unique across the description and the link itself is also left out under its
    /// <c>UniqueId</c> (as Rhino lists every block off the Building layer: scene 19), so the unsent entry is named
    /// by its kind: one entry however many such links there are, its layer the first one's (as
    /// <c>read_3dm.read_site</c>'s one "a block"); each link is named by its own left-out entry. Its box is not a
    /// building's: the not_a_solid already makes every building measure need review, and the link must not touch
    /// itself (scene 19: touching false, as Rhino's).</summary>
    private void UnsendLinks(RevitElement e)
    {
        if (Unsent.Any(u => u!["id"]!.GetValue<string>() == SiteReader.LinkedModelKind))
            return;
        Unsent.Add(new JsonObject
        {
            ["id"] = SiteReader.LinkedModelKind, ["layer"] = e.Category, ["kind"] = SiteReader.LinkedModelKind,
            ["problem"] = SiteReader.Problem("not_a_solid", ("kind", SiteReader.LinkedModelKind),
                                             ("layer", e.Category.Length > 0 ? e.Category : "no category")),
        });
    }

    private sealed class Inside
    {
        public bool HoldsBuilding, ClosedWorkset, Unloaded, MissingPart, HoldsLot;
        public readonly BoxBuilder Box = new();
        public readonly List<(double X, double Y)> Plan = [];
    }

    private JsonArray LookInside(RevitModel doc, Transform3 t, string key, Inside inside)
    {
        inside.ClosedWorkset |= doc.UserWorksets.Any(w => !w.IsOpen);
        inside.HoldsLot |= doc.LotLines.Any(l => l.IsPropertyLine);
        var parts = new JsonArray();
        foreach (var el in SiteReader.Fold(doc.Elements).Where(SiteReader.Looked))
        {
            if (el.Kind == ElementKind.LinkInstance)
            {
                if (el.Link is not { Status: "Loaded", Document: { } inner } link)
                {
                    inside.Unloaded = inside.MissingPart = true;
                    parts.Add(new JsonObject { ["box"] = null });
                    continue;
                }
                var nested = $"{key}/{el.UniqueId}";
                var deeper = new Inside();
                var t2 = t.After(link.Transform);
                Definitions[nested] = new JsonObject { ["status"] = SiteReader.LinkKnown, ["parts"] = LookInside(inner, t2, nested, deeper) };
                inside.HoldsBuilding |= deeper.HoldsBuilding;
                inside.ClosedWorkset |= deeper.ClosedWorkset;
                inside.Unloaded |= deeper.Unloaded;
                inside.MissingPart |= deeper.MissingPart;
                inside.HoldsLot |= deeper.HoldsLot;
                var nb = Union(deeper.Box.Box, RevitBox(el, t));
                inside.Box.Add(nb);
                inside.Plan.AddRange(deeper.Plan);
                parts.Add(new JsonObject { ["box"] = Numbers(nb?.ToArray()), ["definition"] = nested });
                continue;
            }
            var buildingPart = SiteReader.IsBuildingPart(el);     // the one predicate (review round 3)
            if (buildingPart)
                inside.HoldsBuilding = true;     // read on for its place too: the link is left out (scene 19), and
                                                 // where it stands is where its building parts stand
            if (el.Mark is GordiumMark.SpotGrade or GordiumMark.FinishedGrade)
                continue;
            var anyGeometry = el.Kind is ElementKind.FamilyInstance or ElementKind.CadImport or ElementKind.Toposolid
                or ElementKind.CoordinationModel;
            if (el.GeometryFailed)
            {
                inside.MissingPart = true;
                parts.Add(new JsonObject { ["box"] = null });
                continue;
            }
            // a building part's Medium and Coarse drawing (Fold and Coarser leave it out of its geometry: a building's
            // faces are Fine's) is walked into its place here too, so a piece drawn only coarser is never dropped from
            // the link's box and plan (review round 3; more is only more cautious)
            IReadOnlyList<GeometryItem>? drawn = el.Geometry;
            if (drawn is not null && buildingPart && SiteReader.Drawn(el.CoarserGeometry) is { Count: > 0 } more)
                drawn = new List<GeometryItem>(drawn) { new InstanceItem(more) };
            var g = drawn is null ? new Gathered() : Walk(drawn, t, el);
            if (!g.HasFaces && !anyGeometry && !g.Other && !g.MissingPart)
                continue;                                        // lines and points only: nothing that could be a building
            var empty = anyGeometry && !g.HasFaces;              // a family with nothing in it: its place can't be told
            var box = g.MissingPart || g.Other || empty ? null : Union(g.Box.Box, RevitBox(el, t));
            inside.MissingPart |= box is null;
            inside.Box.Add(box);
            inside.Plan.AddRange(g.Plan);
            parts.Add(new JsonObject { ["box"] = Numbers(box?.ToArray()) });
        }
        return parts;
    }

    // ---- geometry -----------------------------------------------------------------------------------------------

    /// <summary>The faces of an element's geometry, with what can't be sent exactly reported (design note, section
    /// 2): a flat face whose every edge is a line is sent (each loop inside an even number of its others an outline,
    /// the others holes, <see cref="Regions"/>: a face cut in two by an opening is two faces); a curved face is left out with <c>curved_surface</c>, a flat face with a curved edge with
    /// <c>curved_edge</c> (never triangulated); a solid with an edge on only one face is <c>open_solid</c>; a mesh's
    /// triangles are sent, with <c>open_mesh</c> unless it is known to be closed; an empty solid, curves and points
    /// are skipped; a nested family is read through; any other kind of piece is noted (<see cref="Gathered.Other"/>).
    /// Every point the reader reads goes into the element's box and plan points.</summary>
    internal static Gathered Walk(IReadOnlyList<GeometryItem> items, Transform3 t, RevitElement e, Gathered? into = null)
    {
        var g = into ?? new Gathered();
        foreach (var item in items)
        {
            switch (item)
            {
                case SolidItem { Faces.Count: 0 }:
                    break;                                       // an empty solid: nothing to send
                case SolidItem s:
                    g.HasFaces = g.AnySolid = true;
                    if (s.Edges.Any(x => !x.HasSecondFace))
                    {
                        g.AllClosed = false;
                        g.Problem(SiteReader.Problem("open_solid", ("what", e.Name ?? e.UniqueId)));
                    }
                    foreach (var edge in s.Edges)
                        foreach (var p in edge.Along)
                            g.Point(t.Apply(p));
                    foreach (var f in s.Faces)
                        Face(f, t, g);
                    break;
                case MeshItem { Triangles.Count: 0 }:
                    break;
                case MeshItem m:
                    g.HasFaces = g.AnyMesh = true;
                    if (m.IsClosed != true)
                    {
                        g.AllClosed = false;
                        g.Problem(SiteReader.Problem("open_mesh"));
                    }
                    var v = m.Vertices.Select(t.Apply).ToList();
                    foreach (var p in v)
                        g.Point(p);
                    foreach (var (a, b, c) in m.Triangles)
                    {
                        if (new[] { a, b, c }.Any(k => k < 0 || k >= v.Count))
                            throw new ArgumentException($"a mesh of {e.UniqueId} has a triangle with no such vertex");
                        g.Faces.Add(new JsonObject { ["points"] = Ring([v[a], v[b], v[c]]) });
                    }
                    break;
                case InstanceItem { Items: null or { Count: 0 } }:
                    g.MissingPart = true;        // GetInstanceGeometry gave nothing (null or an empty list)
                    break;
                case InstanceItem { Items: { } inner }:
                    Walk(inner, t, e, g);
                    break;
                case LineworkItem:
                    break;
                default:
                    g.Other = true;
                    break;
            }
        }
        return g;
    }

    private static void Face(FaceRecord f, Transform3 t, Gathered g)
    {
        foreach (var loop in f.Loops)
            foreach (var c in loop)
                g.Point(t.Apply(c.Start));
        foreach (var p in f.Samples)
            g.Point(t.Apply(p));
        if (f.Type != "PlanarFace")
        {
            g.Problem(SiteReader.Problem("curved_surface"));
            return;
        }
        if (f.Loops.Any(l => l.Any(c => !c.IsLine)))
        {
            g.Problem(SiteReader.Problem("curved_edge"));
            return;
        }
        var loops = f.Loops.Select(l => l.Select(c => t.Apply(c.Start)).ToList()).ToList();
        if (loops.Count == 0 || loops.Any(l => l.Count < 3))
        {
            g.Problem(SiteReader.Problem("tool_words", ("words", "a flat face has a loop of fewer than 3 corners")));
            return;
        }
        foreach (var (outer, holes) in Regions(loops))
        {
            var face = new JsonObject { ["points"] = Ring(outer) };
            if (holes.Count > 0)
                face["holes"] = new JsonArray(holes.Select(h => (JsonNode)Ring(h)).ToArray());
            g.Faces.Add(face);
        }
    }

    /// <summary>A flat face's loops as the regions they bound, each an outline with its holes: a loop inside an even
    /// number of the face's other loops is an outline (none: the face's own; inside a hole: an island in it), one
    /// inside an odd number a hole of the smallest loop holding it. Revit gives a face cut in two (a wall's foot cut
    /// by a door's opening) as one face of two outlines, neither inside the other: each is its own face, never one
    /// the other's hole (the twelve-unit test building's walls, PR #311's README finding 9). Worked in the face's
    /// plane, seen along its normal's largest part; loops of a valid face never cross, so one corner of a loop tells
    /// whether it is inside another (the corners on the other's edge aside).</summary>
    internal static List<(List<Xyz> Outer, List<List<Xyz>> Holes)> Regions(List<List<Xyz>> loops)
    {
        var big = loops.OrderByDescending(Area).First();
        var n = Newell(big);
        var drop = Math.Abs(n.X) >= Math.Abs(n.Y) && Math.Abs(n.X) >= Math.Abs(n.Z) ? 0 : Math.Abs(n.Y) >= Math.Abs(n.Z) ? 1 : 2;
        (double, double) Flat(Xyz p) => drop == 0 ? (p.Y, p.Z) : drop == 1 ? (p.X, p.Z) : (p.X, p.Y);
        var flat = loops.Select(l => l.Select(Flat).ToList()).ToList();
        var holders = new List<List<int>>();
        for (var i = 0; i < loops.Count; i++)
            holders.Add(Enumerable.Range(0, loops.Count).Where(j => j != i && LoopInside(flat[i], flat[j])).ToList());
        // the outlines first: every loop inside an even number of the others, and (loops whose nesting doesn't add up,
        // never a valid face's) every one no such outline holds; then each other loop a hole of the smallest outline
        // holding it, one a level shallower first: never a hole left out, whatever the loops' order
        var even = Enumerable.Range(0, loops.Count).Where(i => holders[i].Count % 2 == 0).ToHashSet();
        var outers = Enumerable.Range(0, loops.Count).Where(i => even.Contains(i) || !holders[i].Any(even.Contains)).ToList();
        var regions = outers.ToDictionary(i => i, _ => new List<List<Xyz>>());
        foreach (var i in Enumerable.Range(0, loops.Count).Where(i => !regions.ContainsKey(i)))
        {
            var home = holders[i].Where(regions.ContainsKey).OrderBy(j => holders[j].Count == holders[i].Count - 1 ? 0 : 1)
                .ThenBy(j => Area(loops[j])).First();
            regions[home].Add(loops[i]);
        }
        return outers.OrderByDescending(i => Area(loops[i])).Select(i => (loops[i], regions[i])).ToList();
    }

    /// <summary>Whether loop a lies inside loop b (in the face's plane): no corner of it strictly outside b, and a
    /// corner or, where every corner is on b's edge (a diamond touching a square's sides), an edge's middle strictly
    /// inside (a point on b's edge says nothing).</summary>
    private static bool LoopInside(List<(double X, double Y)> a, List<(double X, double Y)> b)
    {
        var inside = false;
        foreach (var p in a)
        {
            var at = RingSide(p, b);
            if (at < 0)
                return false;
            inside |= at > 0;
        }
        if (inside)
            return true;
        for (var i = 0; i < a.Count; i++)
        {
            var (p, q) = (a[i], a[(i + 1) % a.Count]);
            var at = RingSide(((p.X + q.X) / 2, (p.Y + q.Y) / 2), b);
            if (at != 0)
                return at > 0;
        }
        return false;
    }

    /// <summary>1 strictly inside the ring, 0 on its edge (within 1e-9 ft), -1 outside (even-odd).</summary>
    private static int RingSide((double X, double Y) p, List<(double X, double Y)> ring)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (a, b) = (ring[i], ring[j]);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len > 0)
            {
                var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (len * len), 0, 1);
                var (fx, fy) = (a.X + t * dx - p.X, a.Y + t * dy - p.Y);
                if (Math.Sqrt(fx * fx + fy * fy) <= 1e-9)
                    return 0;
            }
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside ? 1 : -1;
    }

    /// <summary>A flat loop's Newell vector (its normal, twice its area long).</summary>
    private static Xyz Newell(List<Xyz> loop)
    {
        double x = 0, y = 0, z = 0;
        for (var i = 0; i < loop.Count; i++)
        {
            Xyz a = loop[i], b = loop[(i + 1) % loop.Count];
            x += (a.Y - b.Y) * (a.Z + b.Z);
            y += (a.Z - b.Z) * (a.X + b.X);
            z += (a.X - b.X) * (a.Y + b.Y);
        }
        return new(x, y, z);
    }

    /// <summary>A flat loop's area (half its Newell vector's length): the same in any coordinates.</summary>
    internal static double Area(List<Xyz> loop)
    {
        double x = 0, y = 0, z = 0;
        for (var i = 0; i < loop.Count; i++)
        {
            Xyz a = loop[i], b = loop[(i + 1) % loop.Count];
            x += (a.Y - b.Y) * (a.Z + b.Z);
            y += (a.Z - b.Z) * (a.X + b.X);
            z += (a.X - b.X) * (a.Y + b.Y);
        }
        return Math.Sqrt(x * x + y * y + z * z) / 2;
    }

    private static JsonArray Ring(IEnumerable<Xyz> pts) =>
        new(pts.Select(p => (JsonNode)new JsonArray(p.X, p.Y, p.Z)).ToArray());

    /// <summary>Revit's own box for the element, its 8 corners turned by its own transform then by
    /// <paramref name="t"/> (design note, section 3), or null when Revit gives none.</summary>
    internal static Box3? RevitBox(RevitElement e, Transform3 t)
    {
        if (e.BoundingBox is not { } b)
            return null;
        if (!b.Min.IsFinite || !b.Max.IsFinite)
            throw new ArgumentException($"the box of {e.UniqueId} isn't numbers");
        return Box3.Turned(b.Min, b.Max, b.Transform is null ? t : t.After(b.Transform));
    }

    private static Box3? Union(Box3? a, Box3? b) => a is { } x ? (b is { } y ? x.Union(y) : x) : b;

    private static JsonArray? Numbers(double[]? v) => v is null ? null : new JsonArray(v.Select(x => (JsonNode)x).ToArray());
}
