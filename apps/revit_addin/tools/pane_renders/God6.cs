using System.IO;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

/// <summary>What the GOD-6 Setup renders draw from, made once: the place's options from the real worker (its codes in
/// force included: design_checker codes_in_force), and two real address lookups (design_checker.lookup_box) over
/// site_lookup's recorded map answers (no live call): 106 Ithaca Rd, and 953 Danby Rd in the Town of Ithaca. Each
/// missing is said (and a failed check on CI), never drawn from a stand-in.</summary>
internal sealed record God6(PlaceOptions? Options, AddressFinding? House, AddressFinding? Outside, string? Problem)
{
    internal static readonly Lazy<God6> Made = new(Make);

    private static God6 Make()
    {
        var repo = Repo();
        var python = new WorkerOptions
        {
            PythonPath = Environment.GetEnvironmentVariable("GORDIUM_PYTHON") is { Length: > 0 } p ? p : "python",
            WorkingDirectory = repo,
        };
        var problems = new List<string>();
        PlaceOptions? options = null;
        try
        {
            using var worker = WorkerClient.StartAsync(python).GetAwaiter().GetResult();
            options = worker.OptionsAsync("regulations/jurisdictions/new_york/ithaca_city").GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            problems.Add($"the worker's options: {e.GetType().Name}: {e.Message}");
        }
        AddressFinding? Look(string address, string fixture)
        {
            try
            {
                return AddressFinding.Read(AddressLookupRun.Run(python, address, fixture));
            }
            catch (Exception e)
            {
                problems.Add($"the lookup of {address}: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }
        var house = Look("106 Ithaca Rd", "106_ithaca_rd");
        var outside = Look("953 Danby Rd", "953_danby_rd_town");
        Program.Check(problems.Count == 0, "GOD-6 renders: the real worker and lookups answered" + (problems.Count == 0 ? "" : ": " + string.Join("; ", problems)));
        Program.Check(house is { Found: true, Zone: "R-1b" }, $"GOD-6 renders: 106 Ithaca Rd found in R-1b ({house?.Status} {house?.Zone})");
        Program.Check(outside is { OutsidePlace: true }, $"GOD-6 renders: 953 Danby Rd outside the City ({outside?.Status})");
        return new God6(options, house, outside, problems.Count == 0 ? null : string.Join("; ", problems));
    }

    private static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "pyproject.toml")) && Directory.Exists(Path.Combine(d.FullName, "regulations")))
                return d.FullName;
        throw new InvalidOperationException("no Gordium repository above " + AppContext.BaseDirectory);
    }
}

/// <summary>A two-storey house's rooms for the Sleeping rooms tab: named bedrooms (Bedroom, BR, Nursery), a bedroom's
/// closet, a den with a bunk bed drawn in it, an office its architect marked not a sleeping room, and the rest.</summary>
internal static class God6Data
{
    internal static RevitModel RoomsModel()
    {
        static MarkedElement Room(string id, string name, string number, string level, bool? sleeping = null, double? area = null) => new()
        {
            UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = number, LevelName = level, Placement = RoomPlacement.Placed, Area = area,
            Instance = sleeping is { } s ? new Dictionary<Guid, MarkValue> { [Marks.SleepingRoom.Guid] = new(true, s ? 1 : 0) } : new Dictionary<Guid, MarkValue>(),
        };
        return new RevitModel
        {
            Document = "two-storey house",
            Marked =
            [
                Room("living", "Living", "101", "Level 1", area: 240.4), Room("kitchen", "Kitchen", "102", "Level 1", area: 110.2),
                Room("den", "Den", "103", "Level 1", area: 96.5), Room("office", "Office", "104", "Level 1", sleeping: false, area: 88),
                Room("bed1", "Bedroom 1", "201", "Level 2", area: 132.3), Room("bed2", "BR 2", "202", "Level 2", area: 118),
                Room("closet", "Bedroom 1 closet", "203", "Level 2", area: 18.6), Room("nursery", "Nursery", "204", "Level 2", area: 101),
                Room("bath", "Bath", "205", "Level 2", area: 52),
            ],
            Beds = [new BedInRoom("den", "Bunk Bed", "Twin")],
            ProjectMarks = new Dictionary<Guid, MarkValue>(),
            ProjectAddress = "106 Ithaca Rd, Ithaca, NY 14850",          // never a place assumed (Ben, 2026-12-08)
        };
    }

    /// <summary>The four flats with a second bedroom in apartment 103 that Revit links no window or door to (GOD-72: its
    /// window in another phase, or its boundary short of the window's wall).</summary>
    internal static (RevitModel Model, List<OpeningSides> Sides) FlatsModelUnlinked()
    {
        var (model, sides) = FlatsModel();
        var bedroom = model.Marked.Single(e => e.UniqueId == "103-1") with { UniqueId = "103-3", Name = "Bedroom 2", Number = "103-3" };
        return (model with { Marked = [.. model.Marked, bedroom] }, sides);
    }

    /// <summary><see cref="FlatsModelUnlinked"/>, with a window beside Bedroom 2 of Apartment 103 whose room isn't known
    /// (GOD-220: Revit gives it Bedroom 2, but a partition meets its wall within its width, so it may be the living room's):
    /// the bedroom is still named with no escape window linked, and its words say the window may be its.</summary>
    internal static (RevitModel Model, List<OpeningSides> Sides) FlatsModelUnlinkedUnsure()
    {
        var (model, sides) = FlatsModelUnlinked();
        var window = model.Marked.Single(e => e.UniqueId == "wn01") with { UniqueId = "wn10", Number = "WN10" };
        return (model with { Marked = [.. model.Marked, window] },
                [.. sides, new("wn10", "103-3", null, "l1", "Level 1", 0)
                {
                    RoomUnsure = "Bedroom 2 or Living, Apt 103", MayBeIn = ["103-3", "103-2"],
                }]);
    }

    /// <summary>A small apartment building as the step 3 redesign draws it (Ben, 2026-12-19): four apartments numbered as
    /// drawn sets number them ("101-1": apartment 101's room 1), each bedroom with its windows. Apartment 101's windows
    /// blank (Gordium picks the largest that opens); 102's marked in the model; 103's bedroom has only a fixed window
    /// (needs you); 104's bedroom has two windows both marked Yes (shown "+1"). A corridor, asked Pass through like any room.</summary>
    internal static (RevitModel Model, List<OpeningSides> Sides) FlatsModel()
    {
        static Dictionary<Guid, MarkValue> M(params (MarkDefinition Mark, MarkValue Value)[] marks) => marks.ToDictionary(m => m.Mark.Guid, m => m.Value);
        static MarkedElement Room(string id, string name, string number, bool? sleeping = null, string? use = null) => new()
        {
            UniqueId = id, BuiltInCategory = Marks.Rooms, Name = name, Number = number, LevelName = "Level 1", Placement = RoomPlacement.Placed, Area = 120,
            Instance = M([.. sleeping is { } s ? new[] { (Marks.SleepingRoom, new MarkValue(true, s ? 1 : 0)) } : [],
                          .. use is not null ? new[] { (Marks.Use, new MarkValue(true, Text: use)) } : []]),
        };
        static MarkedElement Window(string id, string tag, double w, double h, string operation, bool? escape = null) => new()
        {
            UniqueId = id, BuiltInCategory = Marks.Windows, Name = $"{operation} {w * 12:0}\" x {h * 12:0}\"", Family = $"Window-{operation}", Number = tag,
            LevelName = "Level 1", TypeUniqueId = $"type-{operation}-{w}-{h}", TypeWidth = w, TypeHeight = h,
            Type = M((Marks.Operation, new MarkValue(true, Text: operation))),
            Instance = escape is { } e ? M((Marks.EscapeOpening, new MarkValue(true, e ? 1 : 0))) : [],
        };
        static MarkedElement Door(string id, string tag) => new()
        {
            UniqueId = id, BuiltInCategory = Marks.Doors, Name = "Single-Flush 36\" x 84\"", Family = "Single-Flush", Number = tag, LevelName = "Level 1",
            TypeUniqueId = "type-door", TypeWidth = 3, TypeHeight = 7,
        };
        var marked = new List<MarkedElement>
        {
            Room("101-1", "Bedroom 1", "101-1", true), Room("101-2", "Bedroom 2", "101-2", true), Room("101-3", "Living", "101-3", false),
            Room("102-1", "Bedroom 1", "102-1", true), Room("102-2", "Bedroom 2", "102-2", true), Room("102-3", "Living", "102-3", false),
            Room("103-1", "Bedroom", "103-1", true), Room("103-2", "Living", "103-2", false),
            Room("104-1", "Bedroom", "104-1", true), Room("104-2", "Living", "104-2", false),
            Room("c1", "Corridor", "C1", false, use: "Corridor"),
            Window("wn01", "WN01", 3, 5, "Casement"), Window("wn02", "WN02", 3, 5, "Casement"), Window("wn03", "WN03", 2, 3, "Awning"),
            Window("wn04", "WN04", 3, 5, "Casement", true), Window("wn05", "WN05", 3, 5, "Casement", true),
            Window("wn06", "WN06", 4, 4, "Fixed"),
            Window("wn07", "WN07", 3, 5, "Casement", true), Window("wn08", "WN08", 3, 5, "Double hung", true),
            Window("wn09", "WN09", 4, 5, "Fixed"),
            Door("d101", "D101"), Door("d102", "D102"), Door("d103", "D103"), Door("d104", "D104"), Door("d1", "D1"),
            Door("d101x", "D101X"), Door("d104a", "D104A"), Door("d104b", "D104B"),
        };
        var sides = new List<OpeningSides>
        {
            new("wn01", "101-1", null, "l1", "Level 1", 0), new("wn02", "101-2", null, "l1", "Level 1", 0), new("wn03", "101-2", null, "l1", "Level 1", 0),
            new("wn04", "102-1", null, "l1", "Level 1", 0), new("wn05", "102-2", null, "l1", "Level 1", 0),
            new("wn06", "103-1", null, "l1", "Level 1", 0),
            new("wn07", "104-1", null, "l1", "Level 1", 0), new("wn08", "104-1", null, "l1", "Level 1", 0),
            new("wn09", "101-3", null, "l1", "Level 1", 0),
            new("d101", "101-3", null, "l1", "Level 1", 0), new("d102", "102-3", "c1", "l1", "Level 1", 0),
            new("d103", "103-2", "c1", "l1", "Level 1", 0), new("d104", "104-2", null, "l1", "Level 1", 0),
            new("d1", "c1", null, "l1", "Level 1", 0),
            new("d101x", "101-3", null, "l1", "Level 1", 0), new("d104a", "104-2", null, "l1", "Level 1", 0), new("d104b", "104-1", null, "l1", "Level 1", 0),
        };
        return (new RevitModel { Document = "four flats", Marked = marked, ProjectMarks = new Dictionary<Guid, MarkValue>(),
                                 ProjectAddress = "106 Ithaca Rd, Ithaca, NY 14850" }, sides);
    }
}
