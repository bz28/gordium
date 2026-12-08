using System.Text;
using Gordium.Revit.Reading;
using Gordium.Worker;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>The place's action test (review round 6 of the place, the coordinator, 2026-12-08): rounds 2 to 5 each found
/// a new order of steps where the place the Setup form showed and the one the check sent parted. This replays thousands
/// of seeded random sequences of the architect's real steps through the functions the pane calls (SetupFlow: Type,
/// LookUpAddress and its late answer, Save and check, Undo changes, Revit's Undo and Redo, a Properties edit, Check
/// again, a check starting by itself, the worker's options answering late or not at all, a code book ticked or
/// unticked) and, after every step, holds the one rule: what the form shows of the place (the Codes tab, the district
/// asked, the lookup's lines) and the books ticked is what a check would send, and a City place is sent only for the address a lookup found it at.</summary>
public sealed class PlaceActionsTests
{
    private const string J = ProjectFacts.Jurisdiction;

    // the addresses typed: the same lot written two ways, two others, and nothing
    private static readonly string[] Addresses =
    [
        "408 Franklin St, Ithaca, NY 14850", "408 FRANKLIN ST,  Ithaca, NY 14850", "10 Main St, Buffalo, NY 14202",
        "953 Danby Rd, Ithaca, NY 14850", "", "  ",
    ];

    private static CodeInForce Book(string title, string? key) =>
        new(title, "New York State", null, "covers", key is null ? "not_yet" : "checks", "Egress", null) { Key = key };

    private static readonly IReadOnlyList<CodeInForce> StateCodes =
    [
        Book("2025 Residential Code of New York State", "new_york/new_york_state_residential"),
        Book("2025 Building Code of New York State", "new_york/new_york_state_building"),
        Book("2025 Existing Building Code of New York State", "new_york/new_york_state_existing_building"),
        Book("2025 Fire Code of New York State", null),
    ];

    /// <summary>The worker's options for a place (SetupFlow asks them for the address and place the form holds): the
    /// City's books with its zoning, else the State's.</summary>
    private static PlaceOptions Options(string? place) =>
        new(["R-1b"], [("one_family_detached", "One-family detached")], new Dictionary<string, IReadOnlyList<UseChoice>>())
        {
            Place = place == J ? PlaceInfo.Ithaca
                : new("regulations/jurisdictions/new_york/new_york_statewide", "New York State", false, null, "Local zoning is not checked", null),
            Codes = place == J ? [Book("City of Ithaca Code, Chapter 325 Zoning", CodeBookTicks.Zoning), .. StateCodes] : StateCodes,
        };

    private sealed class Run
    {
        public readonly Random Rng;
        public readonly StringBuilder Log = new();
        public readonly List<RevitModel> History = [];
        public int At;                                       // the model Revit shows: History[At] (Undo / Redo move it)
        public SetupDraft Draft = new();
        public AddressLookupState? Lookup;                   // the pane's _lookup: its words only
        public readonly HashSet<(string, string)> FoundAt = []; // every (place, address) a lookup found for sure
        public PlaceOptions? Opts;                           // the pane's _options, and what they were asked for
        public string? OptsAddress, OptsPlace;
        public (string? Address, string? Place)? Asking;     // an ask of the worker not answered yet

        public Run(int seed)
        {
            Rng = new Random(seed);
            var marks = new Dictionary<Guid, MarkValue>
            {
                [Marks.Use.Guid] = new(true, Text: "one_family_detached"), [Marks.OccupancyGroups.Guid] = new(true, Text: "R-3"),
                [Marks.StoriesAboveGradePlane.Guid] = new(true, 2), [Marks.SprinklerSystem.Guid] = new(true, Text: "None"),
                [Marks.ProjectWork.Guid] = new(true, Text: "New building"), [Marks.Zone.Guid] = new(true, Text: "R-1b"),
            };
            if (Rng.Next(2) == 0)                            // some projects start saved and placed, as found by a lookup
            {
                var at = Addresses[Rng.Next(4)];
                marks[Marks.Address.Guid] = new(true, Text: at);
                if (Rng.Next(2) == 0)
                {
                    marks[Marks.Place.Guid] = new(true, Text: SavedPlace.Write(J, at));
                    FoundAt.Add((J, Key(at)));
                }
            }
            History.Add(new RevitModel { Document = "p.rvt", ProjectMarks = marks });
        }

        public RevitModel Model => History[At];

        public string? Held => Model.ProjectMarks.TryGetValue(Marks.Place.Guid, out var v) ? Marks.Text(v) : null;

        public string? AddressNow() => SetupFacts.AddressNow(Draft, ProjectFacts.Address(Model));

        public SetupScreen Screen() =>
            SetupScreen.Build(Model, [], SetupFacts.OptionsFor(Opts, OptsAddress, OptsPlace, AddressNow(), Shown(this)), Draft,
                              lookup: SetupFacts.LookupShown(Lookup, Draft, Held, AddressNow()));

        /// <summary>The pane's redraw: the options asked for what the form holds, unless known or being asked.</summary>
        public void Redraw()
        {
            if (Asking is null && !(Opts is not null && OptsAddress == AddressNow() && OptsPlace == Shown(this)))
                Asking = (AddressNow(), Shown(this));
        }

        /// <summary>A Revit transaction: the redo past it dropped, the new model shown.</summary>
        public void Commit(IEnumerable<MarkWrite> writes)
        {
            var marks = new Dictionary<Guid, MarkValue>(Model.ProjectMarks);
            foreach (var w in writes)
                marks[w.Mark.Guid] = w.Value;
            History.RemoveRange(At + 1, History.Count - At - 1);
            History.Add(Model with { ProjectMarks = marks });
            At++;
        }
    }

    private static string Key(string address) => string.Join(' ', (AddressLookupRun.OneLine(address) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    private static AddressFinding Answer(string status, string? place, string address = "suggested") =>
        AddressFinding.Read(System.Text.Json.JsonDocument.Parse(
            "{\"status\": \"" + status + "\", \"message\": \"\", \"facts\": {}, \"details\": {\"address\": {\"status\": \"" + address + "\"}}"
            + (place is null ? "" : ", \"place\": \"" + place + "\"") + "}").RootElement);

    /// <summary>The place the form shows for the address it holds (the Codes tab: PlaceAt), as the check would send
    /// it: a jurisdiction, or null (none, or outside: the worker places the address itself, never in the City).</summary>
    private static string? Shown(Run r)
    {
        var address = SetupFacts.AddressNow(r.Draft, ProjectFacts.Address(r.Model));
        return SetupFacts.PlaceAt(r.Draft, r.Held, address) is { Length: > 0 } j ? j : null;
    }

    /// <summary>The books a check sends now, read by the check's own code (ProjectFacts.Read, with the options the pane
    /// holds as the check passes them, SetupRun.Place): its code_books, else every book at the place it is for (the
    /// worker's, for the place saved).</summary>
    private static IReadOnlySet<string> BooksSent(Run r)
    {
        var known = r.Opts?.Place is { } p ? p with { Books = CodeBookTicks.Keys(r.Opts.Codes), Address = r.OptsAddress } : null;
        if (ProjectFacts.Read(r.Model, known).Facts["code_books"] is System.Text.Json.Nodes.JsonArray chosen)
            return chosen.Select(k => k!.GetValue<string>()).ToHashSet();
        return CodeBookTicks.Keys(Options(ProjectFacts.Placed(r.Model)).Codes)!.ToHashSet();
    }

    /// <summary>Whether a check would be sent at all: never without an address (ProjectFacts.Read's AddressNeeded).</summary>
    private static bool Sends(Run r) => ProjectFacts.Address(r.Model) is not null;

    private static string Books(IEnumerable<string> keys) => string.Join(", ", keys.Order());

    /// <summary>The rule after every step.</summary>
    private static void Holds(Run r, string step)
    {
        var address = SetupFacts.AddressNow(r.Draft, ProjectFacts.Address(r.Model));
        var place = SetupFacts.PlaceAt(r.Draft, r.Held, address);
        // the lookup's words say what THE place says (the lines found, the outside banner)
        if (SetupFacts.LookupShown(r.Lookup, r.Draft, r.Held, address) is { Finding: { } f } shown
            && SavedPlace.SameAddress(shown.Address, address) && SetupFacts.PlaceFound(f, shown.Address) is { } said)
            Fail(r, step, SavedPlace.Found(said, address) == place, $"the lookup's words say {said} while the place is {place ?? "none"}");
        // a check from the header, when allowed, sends what the form shows
        var screen = r.Screen();
        if (!SetupGate.Unsaved(screen, r.Draft))
        {
            Fail(r, step, ProjectFacts.Placed(r.Model) == Shown(r),
                 $"Check again would send {ProjectFacts.Placed(r.Model) ?? "no place"} while the form shows {Shown(r) ?? "none"}");
            if (screen.Codes is not null && Sends(r))
                Fail(r, step, BooksSent(r).SetEquals(CodeBookTicks.Ticked(screen, r.Draft)),
                     $"Check again would send the books {Books(BooksSent(r))} while the form ticks {Books(CodeBookTicks.Ticked(screen, r.Draft))}");
        }
        // a check starting by itself (the form was waiting, nothing needed now), when allowed, sends what it shows
        var waiting = screen with { Needed = ["a fact"] };
        if (SetupGate.RunsByItself(waiting, screen with { Needed = [] }, r.Draft))
        {
            Fail(r, step, ProjectFacts.Placed(r.Model) == Shown(r),
                 $"a check by itself would send {ProjectFacts.Placed(r.Model) ?? "no place"} while the form shows {Shown(r) ?? "none"}");
            if (screen.Codes is not null && Sends(r))
                Fail(r, step, BooksSent(r).SetEquals(CodeBookTicks.Ticked(screen, r.Draft)),
                     $"a check by itself would send the books {Books(BooksSent(r))} while the form ticks {Books(CodeBookTicks.Ticked(screen, r.Draft))}");
        }
        // the Codes tab and the district asked: of THE place, never of options asked for another (round 6)
        if (screen.Place is { } p)
            Fail(r, step, (p.Jurisdiction == J) == (Shown(r) == J), $"the Codes tab is for {p.Name} while the place is {Shown(r) ?? "none"}");
        // (zoning unticked: no district asked, as the check runs none)
        if (Shown(r) == J && !(screen.Codes is not null && !CodeBookTicks.Ticked(screen, r.Draft).Contains(CodeBookTicks.Zoning)))
            Fail(r, step, screen.Fields.Any(f => f.Mark == Marks.Zone), "the City is the place, its zoning ticked, but its district isn't asked");
        // the lookup's lines say "for this address" exactly when what it found applies to the address held (round 6: the
        // view compared exactly, the place case and spaces aside)
        if (screen.Lookup is { Finding: { } lf } lw && SetupFacts.PlaceFound(lf, lw.Address) is { } found)
            Fail(r, step, SetupFacts.LookupFor(lw, address) == (SavedPlace.Found(found, address) is not null),
                 $"the lookup's lines for {lw.Address} say {(SetupFacts.LookupFor(lw, address) ? "this address" : "another address")} while the form holds {address}");
        Sent(r, step);
    }

    /// <summary>A City place is sent only for the address a lookup found it at (the saved address, as saved).</summary>
    private static void Sent(Run r, string step)
    {
        if (ProjectFacts.Placed(r.Model) is { } j && ProjectFacts.Address(r.Model) is { } at)
            Fail(r, step, r.FoundAt.Contains((j, Key(at))), $"{j} would be sent for {at}, where no lookup found it");
    }

    private static void Fail(Run r, string step, bool ok, string what)
    {
        if (!ok)
            Assert.Fail($"{what}\nafter: {step}\nsteps:\n{r.Log}");
    }

    private static string Step(Run r)
    {
        switch (r.Rng.Next(13))
        {
            case 12:
            {
                // a code book ticked or unticked in the Codes tab (shown only with the place's options; refused for the
                // last one ticked)
                var screen = r.Screen();
                var books = CodeBookTicks.Books(screen);
                if (books.Count == 0)
                    return "no books shown to tick";
                var key = books[r.Rng.Next(books.Count)].Key!;
                var on = r.Rng.Next(2) == 0;
                if (CodeBookTicks.Tick(screen, r.Draft, key, on) is not { } text)
                    return $"untick {key} (refused: the last one)";
                r.Draft.Choose(Marks.CodeBooks, text);
                return $"{(on ? "tick" : "untick")} {key}";
            }
            case 10:
            {
                // the worker answers the options asked (late: any steps after the ask)
                if (r.Asking is not { } ask)
                    return "no options asked";
                (r.Opts, r.OptsAddress, r.OptsPlace, r.Asking) = (Options(ask.Place), ask.Address, ask.Place, null);
                return $"options answered for {ask.Place ?? "no place"} at \"{ask.Address}\"";
            }
            case 11:
                // the worker fails: logged, nothing redrawn (the next redraw asks again)
                if (r.Asking is null)
                    return "no options asked";
                r.Asking = null;
                return "options failed";
            case 0:
            case 1:
            {
                var typed = Addresses[r.Rng.Next(Addresses.Length)] + (r.Rng.Next(4) == 0 ? " " : "");
                SetupFacts.Typed(r.Draft, Marks.Address, typed);
                return $"typed \"{typed}\"";
            }
            case 2:
            {
                // Look up (Enter or the button): the box's address, as SetupView sends it; one at a time
                var box = r.Draft.Chosen(Marks.Address) ?? Marks.Text(SetupFacts.Value(r.Model, Marks.Address));
                if (r.Lookup is { Running: true } || AddressLookupRun.Sendable(box) is not { } sent)
                    return "Look up (nothing sent)";
                SetupFacts.LookingUp(r.Draft, Marks.Text(SetupFacts.Value(r.Model, Marks.Address)), sent);
                r.Lookup = new AddressLookupState(sent, null, null);
                return $"Look up \"{sent}\"";
            }
            case 3:
            {
                // the lookup's answer, now or after any other steps (SetupFlow: kept only for the address still looked up)
                if (r.Lookup is not { Running: true } running)
                    return "no lookup running";
                var sent = running.Address;
                var (word, found) = r.Rng.Next(5) switch
                {
                    0 or 1 => ("in the City", Answer("found", J)),
                    2 => ("outside", Answer("outside_city", J)),
                    3 => ("doubtful", Answer("found", J, "needs_review")),
                    _ => ("offline", Answer("offline", null)),
                };
                if (word == "in the City")
                    r.FoundAt.Add((J, Key(sent)));
                r.Lookup = new AddressLookupState(sent, null, found);
                SetupFacts.LookedUp(r.Draft, found, sent);
                // a sure answer for the address the form holds IS the place now (an outside answer takes back a City
                // place saved for it: never ignored)
                var holds = SetupFacts.AddressNow(r.Draft, ProjectFacts.Address(r.Model));
                if (word is "in the City" or "outside" && SavedPlace.SameAddress(holds, sent))
                    Fail(r, $"lookup of \"{sent}\" answered {word}", SetupFacts.PlaceAt(r.Draft, r.Held, holds) == (word == "outside" ? "" : J),
                         $"the lookup answered {word} for the address the form holds, but the place is {SetupFacts.PlaceAt(r.Draft, r.Held, holds) ?? "none"}");
                return $"lookup of \"{sent}\" answered {word}";
            }
            case 4:
            {
                // Save and check: the writes in one undo, then the check sends what the model holds
                var before = Shown(r);
                var screen = r.Screen();
                var ticked = screen.Codes is null ? null : CodeBookTicks.Ticked(screen, r.Draft);
                var (writes, _) = SetupFacts.SaveWrites(r.Model, r.Draft, screen);
                if (writes.Count > 0)
                    r.Commit(writes);
                (r.Opts, r.OptsAddress, r.OptsPlace) = (Options(ProjectFacts.Placed(r.Model)), ProjectFacts.Address(r.Model), ProjectFacts.Placed(r.Model));
                Fail(r, "Save and check", ProjectFacts.Placed(r.Model) == before,
                     $"Save and check sent {ProjectFacts.Placed(r.Model) ?? "no place"} where the form showed {before ?? "none"}");
                if (ticked is not null && Sends(r))
                    Fail(r, "Save and check", BooksSent(r).SetEquals(ticked),
                         $"Save and check sent the books {Books(BooksSent(r))} where the form ticked {Books(ticked)}");
                return $"Save and check ({writes.Count} written)";
            }
            case 5:
                r.Draft.Clear();
                r.Lookup = null;
                return "Undo changes";
            case 6:
                if (r.At == 0)
                    return "Revit Undo (nothing)";
                r.At--;
                return "Revit Undo";
            case 7:
                if (r.At == r.History.Count - 1)
                    return "Revit Redo (nothing)";
                r.At++;
                return "Revit Redo";
            case 8:
            {
                // a Properties edit of the address mark in Revit (its own transaction)
                var at = Addresses[r.Rng.Next(4)];
                r.Commit([new MarkWrite(SetupFacts.ProjectInformation, false, Marks.Address, new MarkValue(true, Text: at), "Project Information")]);
                return $"Properties: Gordium: Address = \"{at}\"";
            }
            default:
            {
                // Check again from the header: refused while the form holds anything unsaved
                if (SetupGate.Unsaved(r.Screen(), r.Draft))
                    return "Check again (refused: unsaved)";
                // the check's own options, for the saved address and place (SetupRun.Options)
                (r.Opts, r.OptsAddress, r.OptsPlace) = (Options(ProjectFacts.Placed(r.Model)), ProjectFacts.Address(r.Model), ProjectFacts.Placed(r.Model));
                Fail(r, "Check again", ProjectFacts.Placed(r.Model) == Shown(r), "Check again sent another place than the form showed");
                return "Check again";
            }
        }
    }

    [Fact]
    public void Whatever_the_steps_the_form_shows_the_place_a_check_sends()
    {
        for (var seed = 1; seed <= 4000; seed++)
        {
            var r = new Run(seed);
            r.Log.AppendLine($"  seed {seed}: saved {Marks.Text(SetupFacts.Value(r.Model, Marks.Address)) ?? "no address"}, place {r.Held ?? "none"}");
            r.Redraw();
            Holds(r, "start");
            for (var i = 0; i < 40; i++)
            {
                var step = Step(r);
                r.Redraw();
                r.Log.AppendLine("  " + step);
                Holds(r, step);
            }
        }
    }
}
