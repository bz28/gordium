using GordiumDocs;

// each room is a box on the plan; the stretch asked about is A's right side, x = 10, at y = 5, with a 0.5 ft wall past it
static PlanRoom Box(string id, string level, double floor, double top, double x0, double x1, double y0 = 0, double y1 = 10) =>
    new(id, level, floor, top, [[(x0, y0), (x1, y0), (x1, y1), (x0, y1)]]);
static string Beside(PlanRoom r, PlanRoom[] all, double? slabFrom = null, double slab = 0, bool stacked = false) =>
    string.Join(" ", SideBySide.Of(r, (9.75, 5), [.. new[] { 0.1, 0.5, 1.5, 3.0 }.Select(far => (10.5 + far, 5.0))], [r, .. all],
        (p, low) => slabFrom is { } x && p.X >= x && slab >= low ? slab : null, (_, _) => stacked).Select(o => o.Id).Order());

var failed = 0;
void Check(string what, string got, string want)
{
    Console.WriteLine($"{(got == want ? "ok  " : "FAIL")} {what}{(got == want ? "" : $": \"{got}\", not \"{want}\"")}");
    failed += got == want ? 0 : 1;
}

var a = Box("A", "1", 0, 10, 0, 10);
var b = Box("B", "1", 0, 10, 10.5, 20);
var under = Box("Under", "0", -7.375, 2.625, -5, 30);      // Europa's basement: Revit's default 10 ft, under a floor 7.4 ft up
Check("a room of the same level", Beside(a, [b]), "B");
Check("never the basement under both, with the floor modeled", Beside(a, [under, b], -5, 0), "B");
Check("nor with no floor modeled", Beside(a, [under, b]), "B");
Check("a basement reaching past an outside wall, under its floor, is not beside", Beside(a, [under], -5, 0), "");
Check("with no floor over it it is said, not dropped", Beside(a, [under]), "Under");
Check("nor where it is known to be under the room", Beside(a, [under], stacked: true), "");
Check("a room two stories high, partly under the one it is beside", Beside(a, [Box("Tall", "0", -10, 9, 5, 30)], stacked: true), "Tall");
Check("a basement under the wall doesn't hide the room past a thick one", Beside(a, [under, Box("Far", "1", 0, 10, 12.5, 20)], -5, 0), "Far");
Check("a split level", Beside(a, [Box("Up4", "1.5", 4, 14, 10.5, 20)]), "Up4");
Check("a split level lower, its height typed too low", Beside(a, [Box("Down4", "0.5", -4, -3, 10.5, 20)]), "Down4");
Check("a room two stories high beside one upstairs and one down", Beside(Box("A", "1", 0, 20, 0, 10), [b, Box("Upstairs", "2", 10, 20, 10.5, 20)], 10.5, 10), "B Upstairs");
Check("a stage in a room isn't the floor above it", Beside(a, [Box("Up4", "1.5", 4, 14, 10.5, 20)], -5, 3), "Up4");
Check("a room of the same level whatever its height", Beside(a, [Box("Low", "1", -3, -2, 10.5, 20)]), "Low");
Check("the end of a wall inside the room", Beside(Box("A", "1", 0, 10, 0, 13), [Box("B", "1", 0, 10, 13.2, 20)]), "");
Check("a shaft cut out of a room isn't in it", new PlanRoom("C", "1", 0, 10, [[(0, 0), (9, 0), (9, 9), (0, 9)], [(3, 3), (6, 3), (6, 6), (3, 6)]]).Holds((4, 4)) ? "in" : "out", "out");
return failed == 0 ? 0 : 1;
