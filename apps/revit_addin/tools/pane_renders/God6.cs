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
}
