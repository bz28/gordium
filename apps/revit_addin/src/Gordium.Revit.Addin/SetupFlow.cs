using System.IO;
using System.Text.Json.Nodes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Setup form's flow (docs/decisions/2026-11-22_setup_form.md): shown by Check project when a fact the check needs
/// is missing (and by Mark facts), it keeps the project's marks as last read, the architect's choices not saved
/// (<see cref="SetupDraft"/>), the openings' sides and the place's options. Every decision is Gordium.Revit.Reading's
/// (<see cref="SetupScreen"/>, <see cref="SetupGate"/>); every Revit call here runs on Revit's thread through the
/// panel's one ExternalEvent (<see cref="ResultsPane.Post"/>), and every write is one transaction named for Gordium
/// (<see cref="SetupWrites"/>), so one Ctrl+Z takes a Save or an accept back and results shown go stale after it.
/// </summary>
internal static class SetupRun
{
    private static Document? _doc;
    private static RevitModel? _model;
    private static List<OpeningSides>? _sides;
    private static PlaceOptions? _options;
    private static string? _optionsAddress;                // the address _options are for (the worker placed it)
    private static string? _optionsPlace;                  // ... and the place a Look up found it in, saved or chosen (none: null)
    private static Task? _asking;
    private static string? _notice;
    private static IReadOnlyList<string>? _noticeFor;     // the facts needed when the notice was made (SetupNotice)
    private static SetupScreen? _shown;
    private static bool _reading;
    private static readonly SetupDraft Draft = new();
    private static readonly HashSet<string> Open = new(StringComparer.Ordinal);

    /// <summary>The chip clicked last and its own answer just before (RoomChips.Capture): a double click's second press
    /// puts it back (SetupView.ChipBack).</summary>
    private static (string List, string Id, ChipBefore Before)? _chipBefore;

    /// <summary>What the architect chose "Check now anyway" for, per project, this session: the form isn't shown
    /// again for the same facts missing (a fact newly missing shows it again).</summary>
    private static readonly Dictionary<string, HashSet<string>> Anyway = new(StringComparer.Ordinal);

    private static string Key(Document doc) => DocKeys.Of(doc);       // identity, never a title or path (a Save As changes them)

    /// <summary>Revit's DocumentClosing (through ResultsPane.OnDocumentClosing): the form's project, its screen, draft
    /// and lookup let go as it closes, or if it closed already (GOD-227: the closed Document kept here made Project
    /// details and Check throw on every other project until Revit restarted). What is kept per project by its key
    /// (Anyway, SentFor) stays, as before.</summary>
    internal static void Forget(Document closing)
    {
        if (!Held.LetGo(_doc, closing))
            return;
        _doc = null;
        _model = null;
        _sides = null;
        _shown = null;
        _lookup = null;
        _notice = null;
        _noticeFor = null;
        _streetWords = null;
        _streetOnLot = null;
        _chipBefore = null;
        Draft.Clear();
        Open.Clear();
    }

    /// <summary>The form's screen for <paramref name="doc"/>, read now (Revit's thread): its marks, and the openings'
    /// sides once per project shown.</summary>
    private static SetupScreen Read(Document doc)
    {
        if (!Held.Is(_doc, doc))
        {
            _doc = doc;
            _sides = null;
            _lookup = null;
            Draft.Clear();
            Open.Clear();
        }
        _model = RevitMarks.Model(doc);
        // what stops the rooms being read that Setup can see without reading the inside (GOD-264): the groups' card asks
        // the rooms' unit marks as the check reads them (GroupsShown.Rooms)
        _roomsStop = (RevitInterior.Worksets(doc), RevitInterior.Links(doc));
        _sides = RevitMarks.Sides(doc);                      // read again each time: a window added since has its rooms
        var kept = Marks.Text(SetupFacts.Value(_model, Marks.StreetEdge));
        _streetWords = EdgeWords.OfMark(kept, RevitRead.LotLines(doc), RevitRead.InternalToShared(doc), doc.Application.VertexTolerance);
        // a kept edge (text Gordium wrote) no property line has any more: the form waits for a new pick, as the check would
        _streetOnLot = kept is not null && StreetEdges.Parse(kept) is not null ? _streetWords is not null : null;
        _spots = GradeMarkers.Count(doc);                    // the Ground row says them (GOD-218)
        return Screen();
    }

    private static string? _streetWords;
    private static bool? _streetOnLot;
    private static SpotCounts _spots = SpotCounts.None;

    private static SetupScreen Screen() => SetupScreen.WithContradiction(Built(), Draft, Contradiction());

    private static SetupScreen Built() => SetupScreen.Build(_model!, _sides,
                                                             SetupFacts.OptionsFor(_options, _optionsAddress, _optionsPlace, AddressNow(), PlaceNow()),
                                                             Draft, _streetWords, _streetOnLot,
                                                             _doc is null ? null : Settled(_doc),
                                                             SetupFacts.LookupShown(_lookup, Draft, PlaceSaved(), AddressNow()),
                                                             _doc is null ? null : OffTopic(_doc),
                                                             _doc is null ? null : CodeEditionMark.Read(_doc),
                                                             _doc is null ? null : CheckedUnder(_doc, out _),
                                                             _doc is not null && CheckedUnder(_doc, out var changed) is not null && changed,
                                                             _doc is null ? null : CheckSetsMark.Read(_doc),
                                                             _doc is not null && CheckSetsMark.AsksFirst(_doc),
                                                             _doc is null ? null : Unread(_doc),
                                                             _doc is not null && Basements.TryGetValue(Key(_doc), out var low) ? low : null,
                                                             _doc is null ? null : SettledRules(_doc),
                                                             // each reading only while the answers it rested on stand (#572 fix)
                                                             // and while the model's state no event marks is as read
                                                             _doc is not null && Readings.TryGetValue(Key(_doc), out var none)
                                                                 ? NoneReadings.Current(none, _model!, Draft,
                                                                       none.Context is null ? null : CheckProjectCommand.ReadingsContext(_doc)) : null)
                                                  with { Spots = _spots };

    // ---- the contradiction card (GOD-264) ----------------------------------------------------------------------------

    private static (IReadOnlyList<WorksetRecord> Worksets, List<InteriorLink> Links)? _roomsStop;   // read with the marks

    private static string? _shownFor;                     // the request the card below answers (GroupsShown.Fingerprint)
    private static GroupsContradiction? _contradiction;   // its answer: null, none
    private static string? _askingShown;                  // the request being asked now
    private static string? _shownFailed;                  // the last request the worker couldn't answer: not asked again

    /// <summary>How long Setup waits for the worker's model_shows answer, off Revit's thread: never holds the form.</summary>
    private static readonly TimeSpan ShownWait = TimeSpan.FromSeconds(20);

    /// <summary>The stated facts that contradict the stated occupancy groups, for the facts the project holds now, as the
    /// worker said (GOD-264), or null: none, or not known yet (then asked, off Revit's thread, and the form drawn again
    /// when the answer comes; until then nothing waits on it).</summary>
    private static GroupsContradiction? Contradiction()
    {
        if (_model is null)
            return null;
        var (facts, interior) = GroupsShown.Request(GroupsShown.SetupModel(_model, _roomsStop?.Worksets, _roomsStop?.Links), Place);
        var key = GroupsShown.Fingerprint(facts, interior);
        if (key == _shownFor)
            return _contradiction;
        if (key != _askingShown && key != _shownFailed)
            AskShown(key, facts, interior);
        return null;
    }

    /// <summary>The worker's model_shows for one request, off Revit's thread; its answer kept for that request only.</summary>
    private static void AskShown(string key, JsonObject facts, JsonObject interior)
    {
        _askingShown = key;
        _ = Task.Run(async () =>
        {
            GroupsContradiction? found = null;
            var known = false;
            try
            {
                var worker = await Trial.WorkerAsync().ConfigureAwait(false);
                var answer = await worker.ModelShowsAsync(interior, facts, ShownWait).ConfigureAwait(false);
                found = answer.Result.TryGetProperty("shown", out var shown) ? GroupsContradiction.Parse(shown) : null;
                known = true;
            }
            catch (Exception e)
            {
                Trial.Log("setup", new Dictionary<string, object?> { ["model_shows"] = $"{e.GetType().Name}: {e.Message}" });
            }
            ResultsPane.Ui(() =>
            {
                if (_askingShown == key)
                    _askingShown = null;
                if (!known)
                    _shownFailed = key;               // not known: nothing waits on it; asked again once a fact changes
                else
                {
                    (_shownFor, _contradiction) = (key, found);
                    Redraw();
                }
                ResumeAfterShown();                   // a Save and check waiting on this answer: checks, or shows the card
            });
        });
    }

    /// <summary>"Check as stated" (GOD-264): the stamp of who (Revit's user name), the day and the checker's key written on
    /// Project Information in one transaction, the mark added first when the project hasn't it; the card asked again,
    /// so it says the confirmation once the checker reads it.</summary>
    private static void ConfirmGroups() => ResultsPane.Post("Confirm the occupancy groups", ui =>
    {
        if (_doc is not { IsValidObject: true } doc || _shown?.Contradiction is not { Confirmable: true } card
            || card.Write(ui.Application.Username, DateTime.Today) is not { } write)
            return;
        var step = MarkSetup.StepFor(Marks.GroupsConfirmed, RevitMarks.Bindings(doc));
        if (step.Action == MarkSetupAction.Conflict || doc.IsReadOnly)
        {
            ResultsPane.Say("The confirmation wasn't saved on Project Information" +
                            (step.Action == MarkSetupAction.Conflict ? ": " + step.Words : ": this model is read-only") + ".");
            return;
        }
        if (step.Action is MarkSetupAction.Add or MarkSetupAction.AddCategories)
            RevitMarks.AddMarks(doc, ui.Application, [step]);
        var (applied, refused, status) = RevitMarks.Write(doc, GroupsContradiction.Transaction, [write]);
        Trial.Log("setup", new Dictionary<string, object?>
        {
            ["document"] = doc.Title, ["transaction"] = GroupsContradiction.Transaction, ["status"] = status,
            ["applied"] = applied, ["refused"] = refused,
        });
        ResultsPane.Say(refused.Count == 0 && status == "Committed"
            ? "Saved: Gordium checks by the groups as stated (Ctrl+Z undoes it)."
            : "The confirmation wasn't saved (" + (refused.Count > 0 ? string.Join("; ", refused) : status) + ").");
        Read(doc);
        Redraw();
    });

    /// <summary>Which code each project's last check said governs it, with the deciding facts it was decided on (the
    /// form says the check's own decision only while those facts are as they were).</summary>
    private static readonly Dictionary<string, (WhichCode? Code, string Basis)> Decided = new(StringComparer.Ordinal);

    private static string DecidingBasis(RevitModel model) =>
        string.Join("|", GoverningCode.StaleFacts.Select(m => Marks.Text(SetupFacts.Value(model, m)) ?? Marks.Count(SetupFacts.Value(model, m))?.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                                                 ?? (Marks.YesNo(SetupFacts.Value(model, m)) is { } y ? y ? "Yes" : "No" : "")));

    private static WhichCode? CheckedUnder(Document doc, out bool changedSince)
    {
        changedSince = false;
        if (!Decided.TryGetValue(Key(doc), out var d) || _model is null)
            return null;
        changedSince = d.Basis != DecidingBasis(_model) || GoverningCode.StaleFacts.Any(Draft.Chose);
        return d.Code;
    }

    /// <summary>Keeps the code a check said governs the project, with the facts it decided on. <paramref name="marks"/>:
    /// the project's marks as read once for the answer shown (CheckProject.Show), its failure this call's own.</summary>
    internal static void CheckedUnder(Document doc, WhichCode? code, Lazy<RevitModel> marks)
    {
        try
        {
            Decided[Key(doc)] = (code, DecidingBasis(marks.Value));
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            Decided.Remove(Key(doc));
        }
    }

    /// <summary>The address lookup of the project shown: none, running, or what it found (kept until another project
    /// is shown or another address is looked up).</summary>
    private static AddressLookupState? _lookup;

    /// <summary>The address and district each project's results were checked with (its request's facts, recorded when
    /// the answer is shown), by document key: what a doubt is judged against (ScreenOne.SentDoubted), never the form.</summary>
    private static readonly Dictionary<string, SentDistrict> SentFor = new(StringComparer.Ordinal);

    /// <summary>Records what <paramref name="doc"/>'s shown results were checked with.</summary>
    internal static void Sent(Document doc, ProjectRequest request) => SentFor[Key(doc)] = SentDistrict.Of(request.Facts);

    /// <summary>Whether this session's lookup of <paramref name="doc"/> doubts the district <paramref name="request"/>
    /// sends (or sent) and the architect hasn't confirmed it: never a check sent on it, never its answer shown as current.</summary>
    internal static bool Doubts(Document doc, ProjectRequest? request) =>
        request is not null && Held.Is(_doc, doc) && ScreenOne.SentDoubted(_lookup, SentDistrict.Of(request.Facts), Draft);

    /// <summary>The facts already filled in by itself from a lookup, by the lookup (a new lookup fills again).</summary>
    private static readonly HashSet<(AddressLookupState Lookup, MarkDefinition Mark)> Filled = [];

    private static bool AutoFill(SetupScreen screen)
    {
        if (_lookup is not { Finding: not null } lookup)
            return false;
        var any = false;
        foreach (var (mark, value, source) in ScreenOne.Fills(screen, Draft))
            if (Filled.Add((lookup, mark)))
            {
                Draft.Choose(mark, value, source);
                any = true;
            }
        return any;
    }

    /// <summary>The building facts each project's last check said can still settle a row (its answer's setup_facts),
    /// by project: the form asks only those, its always-asked facts and what is set. None kept: every fact.</summary>
    private static readonly Dictionary<string, (IReadOnlySet<string>? Facts, string Basis, IReadOnlyDictionary<string, IReadOnlySet<string>>? Sets,
                                                CheckSetCatalog? Catalog, SettleCounts? Rules, IReadOnlySet<string>? Unread, string UnreadBasis)> Settles = new(StringComparer.Ordinal);

    /// <summary>Keeps a check's setup_facts for its project with the facts they rest on (null: every fact asked again),
    /// each fact's topics with the check's catalog of them (null: none folded under the topics that are off), and the
    /// facts it said nothing it would run reads (setup_facts_unread, with the facts the code choice reads: null, every
    /// checklist line shown). <paramref name="marks"/>: the project's marks as read once for the answer shown (CheckProject.Show).</summary>
    internal static void Checked(Document doc, Lazy<RevitModel> marks, IReadOnlySet<string>? settles,
                                 IReadOnlyDictionary<string, IReadOnlySet<string>>? sets = null, CheckSetCatalog? catalog = null,
                                 IReadOnlySet<string>? unread = null, BasementShown? basement = null, bool answered = false,
                                 SettleCounts? rules = null, IReadOnlyDictionary<Guid, string>? readings = null,
                                 string? readingsContext = null)
    {
        // what the model read to show none of (GOD-97), from a check that wasn't stale only: offered until the next check
        // as a reading, taken only by the architect's click, and only while the answers it rested on are as the check
        // read them (NoneReadings.Hold: These are all the stairs set to No since, its stair readings dropped); an answer
        // with none (or a stale one), or marks that can't be read, keeps none
        if (readings is { Count: > 0 })
        {
            try
            {
                Readings[Key(doc)] = NoneReadings.Hold(readings, marks.Value, readingsContext);
            }
            catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
            {
                Readings.Remove(Key(doc));
            }
        }
        else if (answered)
            Readings.Remove(Key(doc));
        // a floor of rooms that may stand below the ground, kept until the next check whatever is typed since (it rests
        // on the drawing, not on Project Information; kept too long, it only keeps "None of the others" off Basements)
        if (basement is not null)
            Basements[Key(doc)] = basement;
        else if (answered)                                // an answer saying none: none kept (no answer: kept as was)
            Basements.Remove(Key(doc));
        try
        {
            Settles[Key(doc)] = (settles, SetupSettles.Basis(marks.Value), sets, catalog, rules, unread, SetupSettles.UnreadBasis(marks.Value));
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            Settles.Remove(Key(doc));                     // the marks not read: every fact asked, the results still shown
            Trial.Log("answers", new Dictionary<string, object?> { ["setup_facts"] = $"{e.GetType().Name}: {e.Message}" });
        }
    }

    /// <summary>The kept list, only while the core facts and the use are as they were when it was made; else none
    /// (every fact shown until the next check).</summary>
    private static IReadOnlySet<string>? Settled(Document doc) =>
        Settles.TryGetValue(Key(doc), out var s) && _model is not null && s.Basis == SetupSettles.Basis(_model) ? s.Facts : null;

    /// <summary>How each fact settles rules as kept (plan A3), on the same terms as <see cref="Settled"/>.</summary>
    private static SettleCounts? SettledRules(Document doc) =>
        Settles.TryGetValue(Key(doc), out var s) && _model is not null && s.Basis == SetupSettles.Basis(_model) ? s.Rules : null;

    /// <summary>The kept facts that settle only results of the topics the project has turned off (its check-set choice on
    /// Project Information, read now: a choice made since the check counts), on the same terms as <see cref="Settled"/>;
    /// empty when not known (nothing folded).</summary>
    private static IReadOnlySet<string>? OffTopic(Document doc) =>
        Settles.TryGetValue(Key(doc), out var s) && _model is not null && s.Basis == SetupSettles.Basis(_model)
            ? SetupSettles.OffTopic(s.Sets, s.Catalog, CheckSetsMark.Read(doc)) : null;

    /// <summary>The floor of rooms each project's last check said may stand below the ground (U2), by project.</summary>
    private static readonly Dictionary<string, BasementShown> Basements = new(StringComparer.Ordinal);

    /// <summary>What each project's last check read the model to show none of (GOD-97), by project.</summary>
    private static readonly Dictionary<string, NoneReadings.Held> Readings = new(StringComparer.Ordinal);

    /// <summary>The kept facts nothing the last check would run reads, only while the core facts and every fact the code
    /// choice reads are as they were when it was made (Follows Building Code, the use, the units changed in Revit since:
    /// none, so every checklist line comes back until the next check).</summary>
    private static IReadOnlySet<string>? Unread(Document doc) =>
        Settles.TryGetValue(Key(doc), out var s) && _model is not null && s.UnreadBasis == SetupSettles.UnreadBasis(_model) ? s.Unread : null;

    /// <summary>The model's own New building beside answers only existing work has, as Save says it
    /// (<see cref="ExistingWorkFacts.SaveWarning"/>, read from the marks alone, no draft), or null: said with every
    /// check's results while the model holds it (the orchestrator's live check of #616: after Check again nothing on
    /// screen said why the passes had gone). Revit's thread; <paramref name="marks"/> as read once for the answer.</summary>
    internal static string? NewButExisting(Lazy<RevitModel> marks)
    {
        try
        {
            var model = marks.Value;
            return ExistingWorkFacts.SaveWarning(SetupScreen.Build(model, null, SetupFacts.OptionsFor(_options, _optionsAddress, _optionsPlace,
                                                                                                    ProjectFacts.Address(model), ProjectFacts.Placed(model))), null);
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            Trial.Log("answers", new Dictionary<string, object?> { ["new_but_existing"] = $"{e.GetType().Name}: {e.Message}" });
            return null;                                // the check's own question row still says it
        }
    }

    /// <summary>The project's facts as the Setup form's fields (Revit's thread, when a check's answer is shown): what
    /// "Answer N questions about the project" asks with in the results (UI polish changes 22, 23), read now from the
    /// marks, with the place's options when known. Nothing is written here. <paramref name="marks"/>: the marks as read
    /// once for the answer shown (CheckProject.Show).</summary>
    internal static IReadOnlyList<SetupField>? Questions(Lazy<RevitModel> marks)
    {
        try
        {
            // every fact (never the last check's settles): the pane's cards name the fields their asks need, and
            // What changed compares every fact before and after
            var model = marks.Value;
            return SetupScreen.Build(model, null, SetupFacts.OptionsFor(_options, _optionsAddress, _optionsPlace,
                                                                        ProjectFacts.Address(model), ProjectFacts.Placed(model))).Fields;
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // the results are shown all the same: the questions card then lists the questions as cards, to set in Setup
            Trial.Log("answers", new Dictionary<string, object?> { ["questions"] = $"{e.GetType().Name}: {e.Message}" });
            return null;
        }
    }

    /// <summary>Check project or the header's Check again pressed while the form shows this project with something not
    /// saved (a fact typed, a box emptied over what the model holds, a room ticked): what to say instead of a check of
    /// what the model holds (the final pass's live run, 2026-12-08: Stories emptied over a held 0, Check again checked
    /// the 0 with the form showing the box blank); null: check as ever.</summary>
    internal static string? Unsaved(Document doc)
    {
        if (!Held.Is(_doc, doc) || _model is null)
            return null;
        // the form not on screen: only code books ticked or unticked and not saved stop the check, since Check
        // project's gate asks with them (zoning unticked: no district asked) while the check reads the books saved
        // (review of #457: the form reopened asking for a district it hid)
        if (!ResultsPane.ShowsSetup())
            // with the tabs the form's draft lives on behind the Results tab (Resume shows it again): a fact typed and not
            // saved stops the check too (review round 2: the check ran on the saved value, the hidden form showing another)
            return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;
        // a fact typed or a box emptied only: what the check reads differs from what the form shows; a room's tick not
        // saved is read blank, its rules in review, never a pass (and Gordium's own pre-ticks count once the tab is seen:
        // review, never a block for looking)
        // a Look up's place not saved too: the check reads the place saved, the Codes tab shows the new one
        return SetupGate.Unsaved(Screen(), Draft) ? PaneWords.CheckUnsaved : null;
    }

    /// <summary>Whether Check opens the form at once, from Project Information alone, before the pane draws any progress
    /// (SetupGate.ShowBeforeRead: only where the full gate would show it too).</summary>
    internal static bool ShowBeforeRead(Document doc)
    {
        var marks = doc.ProjectInformation is { } info ? RevitMarks.Values(info) : new Dictionary<Guid, MarkValue>();
        return SetupGate.ShowBeforeRead(marks, RevitMarks.ReadProjectAddress(doc.ProjectInformation?.Address),
                                        Anyway.TryGetValue(Key(doc), out var a) ? a : null);
    }

    /// <summary>Check's gate (Revit's thread, during the check's read): the form's screen, and what to do
    /// (SetupGate.Decide: show the form, send anyway for what was already checked anyway, or send).</summary>
    internal static (SetupScreen Screen, SetupStep Step) Needs(Document doc)
    {
        var screen = Read(doc);
        return (screen, SetupGate.Decide(screen.Needed, Anyway.TryGetValue(Key(doc), out var a) ? a : null));
    }

    /// <summary>Whether the results shown for <paramref name="doc"/> rest on a district this session's lookup doubts and
    /// the architect hasn't confirmed: the district they were checked with, as recorded (<see cref="Sent"/>).</summary>
    internal static bool ResultsDoubted(Document doc) =>
        Held.Is(_doc, doc) && SentFor.TryGetValue(Key(doc), out var sent) && ScreenOne.SentDoubted(_lookup, sent, Draft);

    /// <summary>The form's screen for <paramref name="doc"/> when the district it holds is one this session's address
    /// lookup isn't sure of and the architect hasn't confirmed or changed (ScreenOne.Doubt): no check is sent then, anyway
    /// or not (the district a request sends is judged on the request itself: Doubts); null otherwise (no lookup of this
    /// project with a doubted district: nothing read).</summary>
    internal static SetupScreen? ZoneDoubted(Document doc)
    {
        if (!Held.Is(_doc, doc) || _lookup is not { Finding: { Found: true, Zone: not null } found } || found.Sure("zone"))
            return null;
        var screen = Read(doc);
        // the form showing the doubted district; the district the request actually sends is judged once it is read
        // (CheckProject: Doubts, before the send)
        return screen.Needed.Contains(SetupScreen.ZoneDoubtKey) ? screen : null;
    }

    /// <summary>Shows the form (Revit's thread): the screen given (Check project's) or read now (Mark facts, the
    /// results' Set up button); <paramref name="notice"/> says why it shows (a check that couldn't be sent).</summary>
    internal static void Show(UIApplication ui, Document doc, SetupScreen? screen = null, string? notice = null)
    {
        screen ??= Read(doc);
        _noticeFor = screen.Needed;                         // a new notice (or none): made for the facts missing now
        // opened afresh: the summary for a project already set up, else step 1 (GOD-21; the screen shown is kept only
        // while the form stays open)
        SetupPages.Show(Open, SetupPages.Opening(screen, notice));
        ShowKept(ui, doc, screen, notice, fresh: true);    // opened afresh: at its top (round 3 of the GOD-7 Setup)
    }

    /// <summary>The pane's Project details tab (GOD-21 idea 3): the form of <paramref name="doc"/> shown again where the
    /// architect left it (its screen, its choices not saved, its notice while it holds), read now; false when it wasn't
    /// left open for this project this session (never shown, or saved and checked since), for the caller to open it
    /// afresh. Nothing is written or checked.</summary>
    internal static bool Resume(UIApplication ui, Document doc)
    {
        if (!Held.Is(_doc, doc) || _shown is null)
            return false;
        ShowKept(ui, doc, Read(doc), _notice);
        return true;
    }

    /// <summary>Shows the form with the notice it had, while the facts it names are still the ones needed
    /// (SetupNotice.Keep: after a Save or an edit that set one, it goes).</summary>
    private static void ShowKept(UIApplication ui, Document doc, SetupScreen screen, string? notice, bool fresh = false)
    {
        screen = SeenRooms(screen, onScreen: true);          // about to be shown
        _notice = SetupNotice.Keep(notice, _noticeFor, screen);
        notice = _notice;
        _shown = screen;
        AskOptions();
        ResultsPane.ShowSetup(ui, doc, screen, Draft, Handlers, notice, Open, fresh);
    }

    /// <summary>The form drawn again from what is kept (the panel's thread, no Revit call): after a choice, or when the
    /// options arrive.</summary>
    private static void Redraw()
    {
        if (_model is null || _doc is null || !_doc.IsValidObject)
            return;
        _shown = SeenRooms(Screen(), ResultsPane.ShowsSetup());
        // what the lookup stands by, filled in by itself once (Ben's walkthrough, 2026-12-19): chosen in the draft with its
        // source's chip, written only on Save; never again for the same lookup once the architect clears or changes it
        if (AutoFill(_shown))
            _shown = SeenRooms(Screen(), ResultsPane.ShowsSetup());
        _notice = SetupNotice.Keep(_notice, _noticeFor, _shown);   // only while the facts it names are still needed
        // results checked on a district the field shows in doubt (the lookup ending, or the field changed back to the one
        // it doubts) are kept no longer, nor shown as current anywhere (merge of #541: the Results tab shows them again)
        if (_doc is not null && ResultsDoubted(_doc))
            ResultsPane.ZoneDoubted(_doc);
        ResultsPane.RedrawSetup(_shown, Draft, Handlers, _notice, Open);
        AskOptions();                                        // an address changed since: its place's options asked for
    }

    /// <summary>A change to <paramref name="doc"/> (Revit's DocumentChanged): its readings of none dropped once it
    /// changes the check (NoneReadings.AfterChange), shown in the form or not.</summary>
    internal static void ModelChanged(Document doc, IReadOnlyCollection<string> transactions, bool committed)
    {
        var key = Key(doc);
        if (Readings.TryGetValue(key, out var held) && NoneReadings.AfterChange(held, transactions, committed) is null)
            Readings.Remove(key);
    }

    /// <summary>Every project's readings of none dropped (a change that couldn't be followed: fail closed).</summary>
    internal static void ForgetReadings() => Readings.Clear();

    /// <summary>The project shown in the form changed (Revit's DocumentChanged: a value set in Properties after Select
    /// them, an undo): its marks read again through the panel's ExternalEvent, once however many changes came, and the
    /// check run by itself when that set the last fact needed.</summary>
    internal static void Changed(Document doc)
    {
        if (!Held.Is(_doc, doc) || _shown is null || !ResultsPane.ShowsSetup() || _reading)
            return;
        _reading = true;
        ResultsPane.Post("Read the facts again", ui =>
        {
            _reading = false;
            if (_doc is { IsValidObject: true } d && ResultsPane.ShowsSetup())
                Refreshed(ui, d, "");
        }, refused: () => _reading = false);
    }

    /// <summary>Every code in force at the place, as the worker listed them (null until known): the results' coverage line.</summary>
    internal static IReadOnlyList<CodeInForce>? Codes => _options?.Codes;

    /// <summary>Whether the place's districts and uses are known (<see cref="Options"/> then returns at once, never
    /// waiting for the checker's start).</summary>
    internal static bool HasOptions => _options is not null;

    /// <summary>The place the options are for: the one the project's address is in, as the worker decided it (Ben's
    /// adjustment 6, "the address decides the codes"), or null until known (then none is assumed: the worker places the address itself).</summary>
    internal static PlaceInfo? Place => _options?.Place is { } p ? p with { Books = CodeBookTicks.Keys(_options.Codes), FactsRead = _options.FactsRead } : null;

    /// <summary>The place mark's text the project holds, or null.</summary>
    private static string? PlaceSaved() =>
        _model is not null && _model.ProjectMarks.TryGetValue(Marks.Place.Guid, out var v) ? Marks.Text(v) : null;

    /// <summary>The address the form holds now: the one chosen and not saved yet, else the project's (ProjectFacts.Address).</summary>
    private static string? AddressNow() => SetupFacts.AddressNow(Draft, _model is null ? null : ProjectFacts.Address(_model));

    /// <summary>The place a Look up found the lot in, for the address the form holds now: the one found and not saved
    /// yet, else the project's saved one (SavedPlace); null when none was found for this address. Ben, 2026-12-08: a
    /// lot is placed where Gordium has zoning only by that place's own parcel map, never by its address's words.</summary>
    private static string? PlaceNow() => SetupFacts.PlaceAt(Draft, PlaceSaved(), AddressNow()) is { Length: > 0 } j ? j : null;

    /// <summary>The place's districts and uses before Check project's gate decides (Revit's thread: the worker being
    /// started is waited for, at most <see cref="OptionsWait"/>), so the gate checks a stated zone or use against them
    /// whether or not the form was opened before. A worker that can't answer is logged; the check then goes on and its
    /// own answer says what is wrong (an unknown zone is refused by the checker, an unknown use needs review).</summary>
    internal static void Options(Task<WorkerClient> worker, Dictionary<string, object?> log, Document doc)
    {
        // the project's saved address decides the place the check is for (a new one since: asked again)
        var model = RevitMarks.Model(doc);
        var address = ProjectFacts.Address(model);
        var placed = ProjectFacts.Placed(model);            // the place a Look up found, saved for this address
        if (_options is not null && _optionsAddress == address && _optionsPlace == placed)
            return;
        try
        {
            var asked = Task.Run(async () => await (await worker.ConfigureAwait(false)).OptionsForAddressAsync(address, placed).ConfigureAwait(false));
            if (asked.Wait(OptionsWait))
                (_options, _optionsAddress, _optionsPlace) = (asked.Result, address, placed);
            else
                log["setup_options"] = $"not known after {OptionsWait.TotalSeconds:0} s: the zone and use are checked by the checker";
        }
        catch (AggregateException e)
        {
            log["setup_options"] = $"{e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
        }
    }

    /// <summary>How long Check project waits for the place's options (the worker's start included).</summary>
    private static readonly TimeSpan OptionsWait = TimeSpan.FromSeconds(30);

    /// <summary>The place's districts and uses, asked of the worker once (off Revit's thread); until they come the
    /// zone and use are typed fields. A worker that can't answer leaves them typed, and says so in the log.</summary>
    private static void AskOptions()
    {
        // asked again when the address the form holds changes (typed and looked up, or saved): it decides the place
        var address = AddressNow();
        var placed = PlaceNow();
        if (_options is not null && _optionsAddress == address && _optionsPlace == placed || _asking is { IsCompleted: false })
            return;
        _asking = Task.Run(async () =>
        {
            try
            {
                var worker = await Trial.WorkerAsync().ConfigureAwait(false);
                var options = await worker.OptionsForAddressAsync(address, placed).ConfigureAwait(false);
                ResultsPane.Ui(() =>
                {
                    (_options, _optionsAddress, _optionsPlace) = (options, address, placed);
                    Redraw();
                });
            }
            catch (Exception e)
            {
                Trial.Log("setup", new Dictionary<string, object?> { ["options"] = $"{e.GetType().Name}: {e.Message}" });
            }
        });
    }


    /// <summary>Save and check: the facts chosen written (one undo), then the check. Start check is offered only with the
    /// five facts (decision 1); "Check zoning only" saves and checks the same way with some left blank, each making its
    /// rules need review, never a pass, and the results shown for Zoning alone (CheckProject.Show).</summary>
    private static void SaveAndCheck() => Write("Save the project facts", SetupWrites.FactsTransaction, () =>
        {
            // the model read now (Revit's thread): a room renamed or drawn since the form last read it is never written
            // under what the tab showed (SleepingRooms.Writes keeps only rooms shown under the names they have now)
            if (_doc is { IsValidObject: true } now)
                _model = RevitMarks.Model(now);
            // New building beside facts only existing work has: said after Save, never a refusal, nothing cleared (GOD-59);
            // worked out before SaveWrites forgets what it writes
            _saveWarning = ExistingWorkFacts.SaveWarning(Screen(), Draft);
            // the facts, the place for the address saved with them, and the Sleeping rooms tab's ticks: one undo
            return SetupFacts.SaveWrites(_model!, Draft, Screen());
        }, checkAfter: true);

    /// <summary>Save and check's warning (<see cref="ExistingWorkFacts.SaveWarning"/>), said with what Save wrote; taken
    /// by the write it was made for.</summary>
    private static string? _saveWarning;

    private static readonly SetupHandlers Handlers = new(
        Choose: (mark, value) =>
        {
            Draft.Choose(mark, value);
            if (mark == Marks.OccupancyGroups && _model is not null)
                GroupsFollowUse.Confirm(Screen(), Draft);        // the use they're ticked under (GOD-64)
            // the rooms are no longer the step after "New building or existing": they are asked in the topics that use
            // them (Ben's decision of 2026-12-06), so the form stays on the five facts
            Redraw();
        },
        // a box typed in: the draft only (no redraw while typing); the address typed forgets a Look up's place, and
        // gets it back once the box shows the address looked up again (a space typed, a letter typed and taken back)
        Type: (mark, value) => SetupFacts.Typed(Draft, mark, value),
        // Save and check: the facts chosen written (one undo), then the check, whatever is still unset (each makes its
        // rules need review, never a pass: UI polish change 7)
        Save: SaveAndCheck,
        // back to the project's facts: the Sleeping rooms tab shown again would take its rooms as seen at once
        Discard: () =>
        {
            Draft.Clear();
            _lookup = null;                                  // its finding went with the place it chose (review round 5)
            if (_model is not null)
                SetupPages.Show(Open, SetupPages.Opening(Screen(), null));
            else
                ShowTab("");
            Redraw();
        },
        Accept: accepted => Write("Accept suggestions", SetupWrites.SuggestionsTransaction,
                                  () => (SetupWrites.Accept(accepted), [])),
        Select: Select,
        PickStreet: PickStreet,
        Anyway: () => ResultsPane.Post("Check now anyway", ui =>
        {
            if (_doc is not { IsValidObject: true } doc)
                return;
            Anyway[Key(doc)] = [.. Screen().Needed];
            if (CheckRun.Start(ui, doc, anyway: true) is { } refused)
                ResultsPane.Say(refused);
        }),
        ProjectInformation: ResultsPane.OpenProjectInformation,
        Redraw: Redraw)
    {
        SelectHere = (uids, done) => Select(uids, say: false, done),
        PlaceSpots = PlaceSpots,
        ShowRoomsHere = ShowRooms,
        // a list page's Accept (GOD-21's list pages): written as Accept writes, and only once written whole (nothing
        // refused) back to step 3, which says what was saved; refused, the page stays and the pane says why
        // its own answers not saved written with it (walkthrough test16), then forgotten from the draft
        AcceptList = (list, accepted, words) => Write("Accept suggestions", SetupWrites.SuggestionsTransaction,
                                                      () => (ListPages.AcceptWrites(Screen(), Draft, list, accepted), []), committed: () =>
                                                      {
                                                          ListPages.Forget(Screen(), Draft, list);
                                                          ListPages.Saved(Open, list, words);
                                                      }),
        // a list page's Save: its share of Save and check's writes, made again from the model read now (a room renamed or
        // drawn since the page was drawn is never written under what it showed), in its own undo step
        SaveList = (list, name) =>
        {
            var words = "";
            Write("Save the list", SetupWrites.ListTransaction, () =>
            {
                if (_doc is { IsValidObject: true } now)
                    _model = RevitMarks.Model(now);
                words = ListPages.SavedNow(Screen(), Draft, list, name);     // counted from the writes made now
                return (ListPages.Writes(Screen(), Draft, list), []);
            }, committed: () =>
            {
                ListPages.Forget(Screen(), Draft, list);     // written: the model holds them now (never kept over a Ctrl+Z)
                ListPages.Saved(Open, list, words);
            });
        },
        // a flat tick list's Save, confirmed: its ticks Yes and its unticked No (FlatTicks.SaveWrites, from the model read
        // now: only the windows and doors the confirmation showed, under the names it showed), in its own undo step
        SavePage = (list, name, seen) =>
        {
            var words = "";
            Write("Save the list", SetupWrites.ListTransaction, () =>
            {
                if (_doc is { IsValidObject: true } now)
                    _model = RevitMarks.Model(now);
                var line = Screen().Lines.FirstOrDefault(l => l.Key == list);
                var writes = line is null ? [] : FlatTicks.SaveWrites(line, Draft, seen);
                words = FlatTicks.SavedWords(writes, name);
                return (writes, []);
            }, committed: () =>
            {
                ListPages.Forget(Screen(), Draft, list);     // written: the model holds them now (never kept over a Ctrl+Z)
                ListPages.Saved(Open, list, words);
            });
        },
        UntickMarks = (mark, boxes) =>
        {
            foreach (var (id, name) in boxes)
                Draft.TickMark(mark, id, name, false);
            Redraw();
        },
        Zoom = Zoom,
        ConfirmGroups = ConfirmGroups,
        Tab = tab =>
        {
            ShowTab(tab);
            Redraw();
        },
        // a screen of the flow (GOD-21): Back, Continue, a progress bar part, the summary's Edit; nothing written
        Page = (page, fromSummary) =>
        {
            SetupPages.Show(Open, page, fromSummary);
            Redraw();
        },
        // Continue on the code books: confirmed with the facts as they are now (the summary's highlight goes, Save wakes)
        ConfirmBooks = (page, fromSummary) =>
        {
            if (_model is not null)
                Open.Add(SetupSummary.ConfirmedKey(Screen(), Draft));
            SetupPages.Show(Open, page, fromSummary);
            Redraw();
        },
        // the five facts' suggestions: chosen in the form only by this click, written on Save (Ben's tweak)
        AcceptFacts = accepted =>
        {
            FactSuggestions.Accept(Draft, accepted);
            if (accepted.Any(g => g.Mark == Marks.OccupancyGroups) && _model is not null)
                GroupsFollowUse.Confirm(Screen(), Draft);        // the use they're accepted under (GOD-64)
            Redraw();
        },
        Edition = words => ResultsPane.Post("Code edition", ui =>
        {
            if (_doc is not { IsValidObject: true } doc)
                return;
            if (CodeEditionMark.Write(doc, ui.Application, words) is { } why)
                ResultsPane.Say(why);
            Refreshed(ui, doc, "");
        }),
        ZoningOnly = SaveAndCheck,
        // a choice not saved taken back: the fact shows what Project Information holds again (GOD-21 part 3: a tap on a
        // Yes / No's chosen side)
        Forget = mark =>
        {
            Draft.Forget(mark);
            Redraw();
        },
        TickRoom = (room, ticked) =>
        {
            Draft.TickRoom(room, ticked);
            Redraw();
        },
        LookUp = LookUpAddress,
        // what the model shows on the building checklist, taken by the architect's click (plan A2)
        UseModel = chosen =>
        {
            // what the button was drawn with, only as the form offers it now: a reading dropped since (the model changed,
            // the form not yet redrawn) isn't stated (review round of GOD-162)
            if (_model is null)
                return;
            foreach (var (mark, value) in ChecklistFromModel.StillOffered(chosen, BuildingChecklist.Items(Screen()), Draft,
                                                                          Open.Contains(SetupView.ChecklistMoreKey)))
                Draft.Choose(mark, value, SetupSources.Model);
            Redraw();
        },
        // the building checklist's statement covers exactly the lines blank on the form now (never one shown later, nor
        // one folded under its closed "N more": Revit eval 2026-12-15)
        NoneOfTheOthers = ticked =>
        {
            if (ticked && _model is not null)
                Draft.StateNoneOfTheOthers(BuildingChecklist.NoneOfTheOthersChoices(
                    BuildingChecklist.OnScreen(BuildingChecklist.Items(Screen()), Open.Contains(SetupView.ChecklistMoreKey)), Draft));
            else if (!ticked)
                Draft.TakeBackNoneOfTheOthers();
            Redraw();
        },
        // a per-room Yes / No box ticked or unticked (GOD-21 idea 2): the draft only, written on Save
        Pick = (mark, id, name, word) =>
        {
            Draft.Pick(mark, id, name, word);
            Redraw();
        },
        // a room's chip pressed (GOD-76): Yes, cleared, or (Mark No) No, from the draft as it is now; a saved Yes clicked
        // stays, the page saying how to change it
        Chip = (list, mark, box, action) =>
        {
            if (RoomChips.Press(Draft, list, mark, box, action) == ChipResult.HeldYes)
                Open.Add(RoomChips.HeldKey(box.Id));
            Redraw();
        },
        // a double click on a chip ends where it began: its first click's answer kept, then put back by the second
        ChipBefore = (list, mark, box) => _chipBefore = (list, box.Id, RoomChips.Capture(Draft, list, mark, box)),
        ChipBack = (list, mark, box) =>
        {
            if (_chipBefore is { } c && c.List == list && c.Id == box.Id)
                RoomChips.Restore(Draft, list, mark, box, c.Before);
            _chipBefore = null;
            Redraw();
        },
        TickMark = (mark, room, name, yes) =>
        {
            Draft.TickMark(mark, room, name, yes);
            Redraw();
        },
        // "The unticked ones are No": exactly the boxes shown not answered, still not answered now (never a folded
        // level's, never a room drawn or renamed since)
        StateNo = (list, ids) =>
        {
            if (_shown is { } shown && TickBoxes.All(shown, Draft).FirstOrDefault(l => l.Key == list) is { } ticks)
            {
                var asked = ids.ToHashSet(StringComparer.Ordinal);
                var covered = ticks.Boxes.Where(b => asked.Contains(b.Id) && b.Answer == TickAnswer.Blank && b.Coverable).ToList();
                if (list == RoomsMarks.SleepingKey)
                {
                    var ids2 = covered.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
                    Draft.StateNotSleeping(SleepingRooms.Uncovered(shown.Rooms, Draft).Where(r => ids2.Contains(r.Id)));
                }
                else
                    Draft.StateMarksNo(ticks.Mark, covered.Select(b => (b.Id, b.Name)));
            }
            Redraw();
        },
        TakeBackNo = list =>
        {
            if (list == RoomsMarks.SleepingKey)
                Draft.TakeBackNotSleeping();
            else if (_shown?.Lines.FirstOrDefault(l => l.Key == list) is { } line)
                Draft.TakeBackMarksNo(line.Mark);
            Redraw();
        },
        // the statement covers exactly the rooms the tab shows unticked now (never one drawn or renamed later)
        OthersNotSleeping = others =>
        {
            if (others && _shown is { } shown)
                Draft.StateNotSleeping(SleepingRooms.Uncovered(shown.Rooms, Draft));
            else if (!others)
                Draft.TakeBackNotSleeping();                 // the whole statement, every room it covered
            Redraw();
        },
        // what the lookup found, chosen only while it is the address the form holds (an address changed since: nothing)
        ChooseAll = chosen =>
        {
            if (SetupFacts.LookupShown(_lookup, Draft, PlaceSaved(), AddressNow()) is { Finding: not null } done
                && SavedPlace.SameAddress(AddressNow(), done.Address))
                foreach (var (mark, value) in chosen)
                    Draft.Choose(mark, value, SetupSources.Found(done.Finding, mark));
            Redraw();
        },
        // the district the lookup isn't sure of, confirmed by the architect's click (ScreenOne.Doubt): chosen with its map's
        // source where the field doesn't show it yet, only while the lookup is for the address the form holds
        ConfirmZone = zone =>
        {
            if (_model is not null)
                ScreenOne.Confirm(Screen(), Draft, zone);
            Redraw();
        },
    };

    /// <summary>Shows a screen of the form by its old tab's key (kept with the folds open): "" step 1, or the rooms or
    /// the code books (<see cref="SetupPages.Show"/>). Showing the rooms notes the rooms drawn in it as shown when it is
    /// drawn (SeenRooms).</summary>
    private static void ShowTab(string tab) =>
        SetupPages.Show(Open, tab == SetupView.RoomsTab ? SetupPage.Rooms : tab == SetupView.CodesTab ? SetupPage.CodeBooks : SetupPage.Project);

    /// <summary>The rooms the Sleeping rooms tab shows now, noted as shown (only they can be written on Save), when it
    /// is the tab drawn; the screen made again after it (its footer counts what Save writes).</summary>
    private static SetupScreen SeenRooms(SetupScreen screen, bool onScreen)
    {
        if (!onScreen || !Open.Contains(SetupView.RoomsTab) || _model is null)
            return screen;                                   // only what the architect has on screen is seen
        Draft.SeeRooms(screen.Rooms);
        return Screen();
    }

    /// <summary>Looks the address up (GOD-6: the address first; site_lookup fills what it can): the architect's click
    /// chooses the address (written on Save), the lookup runs off Revit's thread as its own Python
    /// (AddressLookupRun: never the worker), and the form shows what it found. Nothing it finds is written: each fact
    /// is a suggestion the architect chooses (Use ...), and the zoning district is never taken from it unchosen.</summary>
    private static void LookUpAddress(string address)
    {
        // zoning off (GOD-109, ZoningSwitch): no address lookup at all
        if (!ZoningSwitch.On || _lookup is { Running: true } || AddressLookupRun.Sendable(address) is not { } sent)
            return;
        // what an earlier lookup filled in by itself and the architect left as it was goes with a new lookup: never one
        // address's district kept for another, its chip naming the first map (review of screen 1)
        foreach (var (_, mark) in Filled.ToList())
            if (Draft.SourceOf(mark) is not null)
                Draft.Forget(mark);
        Filled.Clear();
        Draft.ForgetZoneConfirmed();                         // a district confirmed against the last lookup: asked again
        SetupFacts.LookingUp(Draft, _model is null ? null : Marks.Text(SetupFacts.Value(_model, Marks.Address)), sent);
        _lookup = new AddressLookupState(sent, null, null);
        Redraw();
        WorkerOptions python;
        try
        {
            python = Trial.Options(Trial.Clone());
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _lookup = new AddressLookupState(sent, null, AddressFinding.Failed("The lookup can't start: " + e.Message + " Set the facts yourself."));
            Redraw();
            return;
        }
        var doc = _doc;
        Task.Run(() =>
        {
            var found = AddressFinding.Failed("The lookup failed: set the facts yourself.");
            try
            {
                found = AddressFinding.Read(AddressLookupRun.Run(python, sent));
                Log(new() { ["lookup_status"] = found.Status, ["lookup_zone"] = found.Zone, ["lookup_place"] = found.Place });
            }
            catch (Exception e)                              // whatever went wrong, the form says so: never "Looking up…" for ever
            {
                if (e is TimeoutException)
                    found = AddressFinding.Failed($"The maps didn't answer within {AddressLookupRun.Limit.TotalSeconds:0} s. Try again, or set the facts yourself.");
                Log(new() { ["lookup"] = $"{e.GetType().Name}: {e.Message}" });
            }
            finally
            {
                ResultsPane.Ui(() =>
                {
                    if (!ReferenceEquals(doc, _doc) || _lookup?.Address != sent)
                        return;                              // another project, or another address looked up since
                    _lookup = new AddressLookupState(sent, null, found);
                    // the place its parcel map found the lot in, or outside it, for this address (saved on Save with
                    // it); a lookup that failed or doubts the lot changes nothing
                    SetupFacts.LookedUp(Draft, found, sent);
                    Redraw();                                // a doubt of the district on the field greys the results (Redraw)
                });
            }
        });
    }

    /// <summary>The lookup's line in the log, never throwing (a log that can't be written loses only the line).</summary>
    private static void Log(Dictionary<string, object?> fields)
    {
        try
        {
            Trial.Log("setup", fields);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>One write (Revit's thread): the writes made from what is chosen now, in one transaction; then the
    /// form read again, and the check run by itself when nothing needed is left.</summary>
    private static void Write(string what, string transaction, Func<(IReadOnlyList<MarkWrite> Writes, IReadOnlyList<string> Problems)> make,
                              bool checkAfter = false, Action? committed = null)
    {
        // Save and check: the pane busy from the click (the Setup foot greyed, its clicks ignored) until the check begins
        // or the save ends without one, on every path: Revit refusing the request, the write refused or throwing, a fact
        // still missing (GOD-45: the foot was clickable while Revit hadn't taken the first click, so two could be queued)
        if (checkAfter && !ResultsPane.CheckAsked())
            return;
        ResultsPane.Post(what, ui =>
        {
            try
            {
                Written(ui, transaction, make, checkAfter, committed);
            }
            finally
            {
                if (checkAfter)
                    ResultsPane.CheckAskEnded();
            }
        }, refused: checkAfter ? ResultsPane.CheckAskEnded : null);
    }

    /// <summary>Write's work on Revit's thread (see <see cref="Write"/>).</summary>
    private static void Written(UIApplication ui, string transaction, Func<(IReadOnlyList<MarkWrite> Writes, IReadOnlyList<string> Problems)> make,
                                bool checkAfter, Action? committed)
    {
        ResultsPane.Notice(null, null);                 // an earlier Save's warning: never said with this write's words
        if (_doc is not { IsValidObject: true } doc)
        {
            // the form opens before any check too (the GOD-21 first-time screen's Project details): "a check", never "again"
            ResultsPane.Say($"The project is closed: open it and {CheckWords.RunFirst}.");
            return;
        }
        _saveWarning = null;
        var (writes, problems) = make();
        var warning = _saveWarning;
        _saveWarning = null;
        writes = GroupsUseMark.Ready(doc, ui.Application, writes);
        var (applied, refused, status) = RevitMarks.Write(doc, transaction, writes);
        if (transaction == SetupWrites.FactsTransaction && status == "Committed" && refused.Count == 0)
            Draft.ForgetRooms();                         // the room ticks written: kept until then (a refused Save keeps them)
        // written whole: the caller's next screen (a list page back to step 3); never over a write refused or not made
        if (committed is not null && status == "Committed" && refused.Count == 0 && problems.Count == 0)
            committed();
        Trial.Log("setup", new Dictionary<string, object?>
        {
            ["document"] = doc.Title, ["transaction"] = transaction, ["status"] = status,
            ["applied"] = applied, ["refused"] = refused, ["problems"] = problems,
        });
        var told = string.Join(" ", problems.Concat(refused.Select(r => "Not written: " + r))
            // a list page's write: step 3 says what was saved, by its own count (picks); never a second number here
            .Prepend(status == "Committed" ? committed is not null ? "Saved as one undo step (Ctrl+Z undoes it)." : $"Saved {applied.Count} (Ctrl+Z undoes it)." : applied.Count == 0 && writes.Count > 0 ? "Nothing was written." : "")
            .Where(s => s.Length > 0));
        var said = SaveWords.With(told, warning);
        var whole = warning is not null;                // Save's warning: the line's room for it whole, check or none
        // Save and check: checks once every write went in (a write refused or a choice not taken: the form stays,
        // saying why, and nothing is checked on facts the architect didn't get)
        if (checkAfter && problems.Count == 0 && refused.Count == 0 && status is "Committed" or "Nothing")
            CheckSaved(ui, doc, told, said, whole, warning);
        else
            Refreshed(ui, doc, said, warning);
    }

    /// <summary>A Save and check waiting for the groups' answer (GOD-264), for one document: what Save said, and its
    /// warning, said again when the check runs (or the card shows).</summary>
    private static (string Doc, string Told, string Said, bool Whole, string? Warning)? _afterShown;

    /// <summary>Save and check's check, once the facts are written: never before the worker has said whether the facts
    /// saved contradict the groups (live session 19: on a fresh model it checked at once, and the card came only after);
    /// a contradiction shows the card instead (SetupGate.NeverSent), none (or no answer) checks.</summary>
    private static void CheckSaved(UIApplication ui, Document doc, string told, string said, bool whole, string? warning)
    {
        {
            var screen = Read(doc);
            if (GroupsShown.Waiting(ShownRequest(), _shownFor, _shownFailed))
            {
                // the answer asked off Revit's thread (Contradiction, in Read): this check runs when it comes (AskShown)
                _afterShown = (Key(doc), told, said, whole, warning);
                ResultsPane.Say(SaveWords.With(said, GroupsShown.WaitingWords), whole);
                return;
            }
            _shown = null;
            // an earlier edition than Gordium has: never checked, anyway or not (review round 1 of the five facts)
            if (SetupGate.NeverSent(screen.Needed))
            {
                // a district the lookup isn't sure of, unconfirmed: step 1, where its field says so (ScreenOne.Doubt)
                if (screen.Needed.Contains(SetupScreen.ZoneDoubtKey))
                {
                    SetupPages.Show(Open, SetupPage.Project);
                    // what stops the check first, then Save's warning (the orchestrator's round on a37647324: the
                    // warning before it pushed it out of view)
                    said = SaveWords.With(SaveWords.With(told, ScreenOne.ConfirmZoneFirst), warning);
                }
                // the form first, then the line: the form shown anew clears the line under the header, so said before it
                // the words were never seen (the full-PR round on f26c25d)
                ShowKept(ui, doc, screen, null);
                ResultsPane.Say(said, whole);
                return;
            }
            ResultsPane.Say(said, whole);
            if (!screen.Ready)
                Anyway[Key(doc)] = [.. screen.Needed];
            // after Save, the codes in force at the address (GOD-6: "After you click save, it should show all the
            // relevant code books"), left in view under the check's progress until its results come
            ShowTab(SetupView.CodesTab);
            ResultsPane.RedrawSetup(screen, Draft, Handlers, null, Open);
            // Save's warning kept through the check and said with its results (review round 1 of #616: the progress
            // line replaced it at once); a check refused says it with the refusal
            ResultsPane.Notice(warning, Key(doc));
            if (CheckRun.Start(ui, doc, anyway: !screen.Ready) is { } refusedCheck)
            {
                ResultsPane.Notice(null, null);
                ResultsPane.Say(SaveWords.With(refusedCheck, warning), whole);
            }
        }
    }

    /// <summary>The groups' request for the facts the project holds now (its fingerprint), or null with no model read.</summary>
    private static string? ShownRequest()
    {
        if (_model is null)
            return null;
        var (facts, interior) = GroupsShown.Request(GroupsShown.SetupModel(_model, _roomsStop?.Worksets, _roomsStop?.Links), Place);
        return GroupsShown.Fingerprint(facts, interior);
    }

    /// <summary>The Save and check waiting on the groups' answer, run now it came (or failed): on Revit's thread, as the
    /// pane's own check, busy from here until it begins.</summary>
    private static void ResumeAfterShown()
    {
        if (_afterShown is not { } wait)
            return;
        _afterShown = null;
        // a check begun meanwhile (the header's, the ribbon's) runs on the facts saved: this one is dropped, unsaid (review
        // of the live-session fixes: CheckAsked's "Nothing was written" was false, Save had written them)
        if (ResultsPane.CheckRunning() || !ResultsPane.CheckAsked())
            return;
        ResultsPane.Post("Check the project", ui =>
        {
            try
            {
                if (_doc is { IsValidObject: true } doc && Key(doc) == wait.Doc)
                    CheckSaved(ui, doc, wait.Told, wait.Said, wait.Whole, wait.Warning);
            }
            finally
            {
                ResultsPane.CheckAskEnded();
            }
        }, refused: ResultsPane.CheckAskEnded);
    }

    /// <summary>After a write or a pick: the form read again; the check runs by itself when nothing needed is left.
    /// <paramref name="warning"/>: Save's warning, already in <paramref name="said"/>, kept through a check that runs
    /// by itself and said with its results (review round 1 of #616), or with its refusal.</summary>
    private static void Refreshed(UIApplication ui, Document doc, string said, string? warning = null)
    {
        var before = _shown;
        var screen = Read(doc);
        if (before is not null && SetupGate.RunsByItself(before, screen, Draft))     // never over a choice not saved
        {
            _shown = null;
            ResultsPane.Say(said, warning is not null);
            ResultsPane.Notice(warning, Key(doc));
            // the form's own project, never whichever is active now
            if (CheckRun.Start(ui, doc) is { } refused)
            {
                ResultsPane.Notice(null, null);
                ResultsPane.Say(SaveWords.With(refused, warning), warning is not null);
            }
            return;
        }
        ShowKept(ui, doc, screen, _notice);                 // the notice only while it still holds
        ResultsPane.Say(said, warning is not null);
    }

    /// <summary>Selects the elements in Revit (no zoom) so the architect sets them together in Properties, and keeps
    /// the Setup form in view (Europa's recording, 2026-12-02: "Select 23" brought Properties to the front of the dock
    /// the form shares with it, and the architect had to click back to Gordium's tab). Properties is opened only when
    /// it is reported closed (one already open shows the selection by itself); then the Gordium pane is brought to the
    /// front again: where Properties docks apart from it, both show; where they share one dock, Revit shows one tab at
    /// a time (its API can't show two), so the form stays and the line says Properties is the tab beside it. Revit
    /// reported Properties in a tab of the form's own dock as not shown (Europa's live check, 2026-12-07), so it was
    /// put in front, and the pane's own Show does nothing to a pane in a tab: it is hidden and shown again
    /// (BringToFront), and the form came back in front.</summary>
    private static void Select(IReadOnlyList<string> uids) => Select(uids, say: true, done: null);

    /// <summary>Select, said at the pane's top only when <paramref name="say"/> (the rooms step says it under the card,
    /// through <paramref name="done"/>, given the count selected once the selection is made).</summary>
    private static void Select(IReadOnlyList<string> uids, bool say, Action<int>? done) => ResultsPane.Post("Select them", ui =>
    {
        if (_doc is not { IsValidObject: true } doc || ui.ActiveUIDocument is not { } uidoc || !uidoc.Document.Equals(doc))
        {
            ResultsPane.Say("Switch to the project being set up to select its elements.");
            return;
        }
        var ids = uids.Select(u => doc.GetElement(u)?.Id).OfType<ElementId>().ToList();
        uidoc.Selection.SetElementIds(ids);
        var opened = PropertiesShown(ui);
        if (say)
            ResultsPane.Say(SetupSteps.SelectedWords(ids.Count, opened));
        done?.Invoke(ids.Count);
    });

    /// <summary>Properties opened when it is reported closed, and the form kept in front (as <see cref="Select(IReadOnlyList{string})"/>
    /// says why): whether it was opened.</summary>
    private static bool PropertiesShown(UIApplication ui)
    {
        var opened = false;
        try
        {
            var properties = ui.GetDockablePane(DockablePanes.BuiltInDockablePanes.PropertiesPalette);
            if (!properties.IsShown())
            {
                properties.Show();
                opened = true;
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { }       // Properties can't be shown: the selection stands
        if (opened)
            ResultsPane.BringToFront(ui);                                  // Properties shown in front of it: the form back in front
        else
            ResultsPane.Reveal(ui);
        return opened;
    }

    /// <summary>Whether a room is of the plan's phase: null when either phase can't be read (then taken as drawn: the
    /// line never says a phase differs unless it is read to).</summary>
    private static bool? SamePhase(Autodesk.Revit.DB.Architecture.Room room, ViewPlan plan)
    {
        var mine = room.get_Parameter(BuiltInParameter.ROOM_PHASE_ID)?.AsElementId();
        var its = plan.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId();
        return mine is null || its is null || mine == ElementId.InvalidElementId || its == ElementId.InvalidElementId ? null : mine == its;
    }

    /// <summary>How far past the rooms (and their tags) the plan is zoomed to, each way (ft): a bedroom's width, about
    /// 10 ft, so the walls around it are in view, which is where an enclosure's gap is found (a wall off Room Bounding,
    /// a missing separation line) (GOD-236).</summary>
    internal const double RoomsZoomMargin = 10.0;

    /// <summary>The rooms Gordium can't read shown (GOD-236). A room not enclosed or redundant has no outline, so selecting
    /// it highlights nothing (its fill and reference lines are off by default): the plan of the level most of them are
    /// on is opened, they are selected with their room tags in it (a tag shows where its room is), and the plan is
    /// zoomed to a box around their placement points and tags, <see cref="RoomsZoomMargin"/> past them; Properties as
    /// Select. Nothing in the model changes.</summary>
    private static void ShowRooms(IReadOnlyList<string> uids, Action<RoomsShown> done) => ResultsPane.Post("Show them", ui =>
    {
        var press = ++_roomsShown;            // a later press's line is never overwritten by an earlier one's (cold review of #719)
        if (_doc is not { IsValidObject: true } doc || ui.ActiveUIDocument is not { } uidoc || !uidoc.Document.Equals(doc))
        {
            ResultsPane.Say("Switch to the project being set up to select its elements.");
            return;
        }
        var rooms = uids.Select(u => doc.GetElement(u)).OfType<Autodesk.Revit.DB.Architecture.Room>().ToList();
        if (rooms.Count == 0)
        {
            uidoc.Selection.SetElementIds(new List<ElementId>());
            done(new RoomsShown(0, 0, 0, null, false, false, false, true));
            return;
        }
        var level = ShowView.LevelOf(rooms.Select(r => r.LevelId is { } l && l != ElementId.InvalidElementId ? l.Value : (long?)null));
        var here = rooms.Where(r => level is { } lv && r.LevelId?.Value == lv).ToList();
        // a plan draws a room when it is of the room's phase (a room shows only in views of its own phase); read from the
        // phases, never from what the view's elements give back: a room with no outline may be in none (cold review of #719)
        bool Draws(ViewPlan v) => here.Any(r => SamePhase(r, v) != false);
        var plan = level is { } on && here.Count > 0 ? ResultsPane.OpenPlanOf(uidoc, doc, on, Draws) : null;
        var tags = new List<Autodesk.Revit.DB.Architecture.RoomTag>();
        if (plan is not null)
        {
            var mine = here.Select(r => r.Id).ToHashSet();
            tags = [.. new FilteredElementCollector(doc, plan.Id).OfCategory(BuiltInCategory.OST_RoomTags).WhereElementIsNotElementType()
                .OfType<Autodesk.Revit.DB.Architecture.RoomTag>().Where(t => t.TaggedLocalRoomId is { } id && mine.Contains(id))];
        }
        uidoc.Selection.SetElementIds([.. rooms.Select(r => r.Id), .. tags.Select(t => t.Id)]);
        var points = here.Select(r => (r.Location as LocationPoint)?.Point)
            .Concat(tags.Select(t => (t.Location as LocationPoint)?.Point)).OfType<XYZ>().ToList();
        var opened = PropertiesShown(ui);
        var name = level is { } lid && doc.GetElement(new ElementId(lid)) is Level lvl && !string.IsNullOrWhiteSpace(lvl.Name) ? lvl.Name.Trim() : null;
        var drawn = plan is not null && Draws(plan);
        var tagged = here.Count(r => tags.Any(t => t.TaggedLocalRoomId == r.Id));
        void Say(bool zoomed)
        {
            if (press == _roomsShown)
                done(new RoomsShown(rooms.Count, here.Count, tagged, name, plan is not null, zoomed, opened, drawn));
        }
        if (plan is null || points.Count == 0)
        {
            Say(false);
            return;
        }
        var m = RoomsZoomMargin;
        ZoomThenSay(ui, uidoc, plan.Id, new XYZ(points.Min(p => p.X) - m, points.Min(p => p.Y) - m, points[0].Z),
                    new XYZ(points.Max(p => p.X) + m, points.Max(p => p.Y) + m, points[0].Z), Say);
    });

    /// <summary>How many of Revit's idle passes the rooms' zoom is checked over before the line is said: the first zooms
    /// again where the zoom didn't hold, the second reads it (GOD-236).</summary>
    internal const int ZoomPasses = 2;

    /// <summary>The rooms' Show presses so far: only the latest press's line is said.</summary>
    private static int _roomsShown;

    /// <summary>The plan zoomed to the box, and <paramref name="said"/> told whether it holds. A plan opened in the same
    /// call as the zoom takes Revit's own saved zoom after it (live eval of #719, 2026-12-25, session 7: 2 of 2 tries; a
    /// second press zoomed), so the zoom is tried now, then on Revit's next idle pass again where it didn't hold, and the
    /// view's corners read on the pass after (ShowView.ZoomHolds): the line says zoomed only when they hold the box.</summary>
    private static void ZoomThenSay(UIApplication ui, UIDocument uidoc, ElementId planId, XYZ lo, XYZ hi, Action<bool> said)
    {
        UIView? View() => uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == planId);
        // compared along the plan's own axes: a plan turned to true north, or with a turned crop, has its zoom corners
        // diagonal in model X and Y (cold review of #719); the box's four corners and the zoom's two, in the view's frame
        bool Holds()
        {
            if (View()?.GetZoomCorners() is not { Count: >= 2 } c || uidoc.Document.GetElement(planId) is not Autodesk.Revit.DB.View plan)
                return false;
            var (right, up) = (plan.RightDirection, plan.UpDirection);
            XYZ[] box = [lo, new XYZ(hi.X, lo.Y, lo.Z), hi, new XYZ(lo.X, hi.Y, lo.Z)];
            double R(XYZ p) => p.DotProduct(right);
            double U(XYZ p) => p.DotProduct(up);
            return ShowView.ZoomHolds(box.Min(R), box.Min(U), box.Max(R), box.Max(U), R(c[0]), U(c[0]), R(c[1]), U(c[1]));
        }
        void Zoom() => View()?.ZoomAndCenterRectangle(lo, hi);
        try
        {
            Zoom();
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException or ArgumentException)
        {
            // Revit wouldn't zoom now: tried again on the next pass
        }
        var pass = 0;
        void OnIdle(object? sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            bool? zoomed = null;
            try
            {
                pass++;
                if (pass < ZoomPasses)
                {
                    if (!Holds())
                        Zoom();
                    e.SetRaiseWithoutDelay();
                }
                else
                    zoomed = Holds();
            }
            catch (Exception)                 // the view or project closed, or Revit wouldn't read it: never said zoomed, and
            {                                 // the handler always taken off (nothing escapes Revit's Idling event, as App's)
                zoomed = false;
            }
            if (zoomed is { } z)
            {
                ui.Idling -= OnIdle;
                try
                {
                    said(z);
                }
                catch (Exception x)           // never out of Revit's Idling event (as App.OnIdling)
                {
                    Trial.Log("show_rooms_failed", new Dictionary<string, object?> { ["error"] = x.Message });
                }
            }
        }
        ui.Idling += OnIdle;
    }

    /// <summary>A list page's row clicked: the level plan that shows it opened first when the active view doesn't (the
    /// results' own Show: ResultsPane.OpenViewShowing, the design pass, screen 4: "its plan opens, then it is selected and
    /// zoomed to"; the walkthrough of 19 Dec: Revit's own search of the closed views took seconds), then its elements
    /// selected and zoomed to (UIDocument.ShowElements), the form kept in front. Said at the pane's top only when they
    /// can't be shown. The view opened changes nothing in the model.</summary>
    private static void Zoom(IReadOnlyList<string> uids) => ResultsPane.Post("Show them", ui =>
    {
        if (_doc is not { IsValidObject: true } doc || ui.ActiveUIDocument is not { } uidoc || !uidoc.Document.Equals(doc))
        {
            ResultsPane.Say("Switch to the project being set up to select its elements.");
            return;
        }
        var ids = uids.Select(u => doc.GetElement(u)?.Id).OfType<ElementId>().ToList();
        if (ids.Count == 0)
        {
            ResultsPane.Say(RoomsMarks.NoneFound);
            return;
        }
        ResultsPane.OpenViewShowing(uidoc, doc, ids);              // the element's level plan first, as the results' Show
        uidoc.Selection.SetElementIds(ids);
        try
        {
            uidoc.ShowElements(ids);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            ResultsPane.Say("Selected; Revit found no view that shows them.");
        }
        catch (InvalidOperationException)
        {
            ResultsPane.Say("Selected; Revit found no view that shows them.");
        }
        ResultsPane.Reveal(ui);
    });

    /// <summary>The Ground row's Place (GOD-218): Revit's pick of the ground (a Toposolid or an older topography surface,
    /// never a floor: SpotGrades.Ground) until Esc, each click placing a marker of <paramref name="kind"/> at the point Revit gives (its
    /// elevation the ground's: nothing typed), at once, so the architect sees each one. The session is one undo step (a
    /// transaction group assimilated at the end; Ben's call, default chosen: placed at once, a proposed exception to the
    /// Setup flow's decision 2, docs/decisions/2026-12-25_placing_spot_grades.md). Nothing else is written; the form
    /// keeps the architect's choices not saved.</summary>
    private static void PlaceSpots(SpotKind kind) => ResultsPane.Post("Place spot grades", ui =>
    {
        if (_doc is not { IsValidObject: true } doc || ui.ActiveUIDocument is not { } uidoc || !uidoc.Document.Equals(doc))
        {
            ResultsPane.Say(SpotGrades.SwitchToIt);
            return;
        }
        if (!GradeMarkers.AnyGround(doc))
        {
            ResultsPane.Say(SpotGrades.NoSurface);
            return;
        }
        if (DesignOption.GetActiveDesignOptionId(doc) != ElementId.InvalidElementId)
        {
            ResultsPane.Say(SpotGrades.InOption);       // review round 5: markers belong to the main model
            return;
        }
        var log = new Dictionary<string, object?> { ["document"] = doc.Title, ["kind"] = kind.ToString() };
        var placed = 0;
        try
        {
            placed = GradeMarkers.PlaceByPicks(uidoc, kind, log);
        }
        finally
        {
            // recounted however placing ended: a failure keeps the markers already placed (review round 1), and the
            // form, hidden under the picking card while they were placed, never heard of them
            log["placed"] = placed;
            Trial.Log("setup", log);
            if (_doc is { IsValidObject: true } still)
                _spots = GradeMarkers.Count(still);
            Redraw();
        }
        ResultsPane.Say(SpotGrades.Done(kind, placed));
    });

    /// <summary>The street edge picked on the plan: Revit's pick (its words and confirmation, on Revit's thread), in a
    /// view that shows the property line, kept in the form as "not saved yet": nothing is written until Save, which
    /// writes it with the other facts in the one "Gordium: project facts" transaction.</summary>
    private static void PickStreet() => ResultsPane.Post("Pick the street edge", ui =>
    {
        if (_doc is not { IsValidObject: true } doc || ui.ActiveUIDocument is not { } uidoc || !uidoc.Document.Equals(doc))
        {
            ResultsPane.Say(StreetEdges.SwitchToItFromSetup);   // pressed in the form: the next step is that button
            return;
        }
        if (!RevitRead.LotLines(doc).Any(l => l.IsPropertyLine))
        {
            ResultsPane.Say(StreetEdges.NoPropertyLineFromSetup);
            return;
        }
        if (!CheckProjectCommand.ShowsPropertyLine(uidoc))
        {
            ResultsPane.Say(StreetEdges.OpenAPlanFromSetup);     // pressed in the form: the next step is that button
            return;
        }
        var log = new Dictionary<string, object?> { ["document"] = doc.Title };
        var kept = CheckProjectCommand.PickEdges(uidoc, log);
        var text = Draft.Pick(kept);
        if (text is not null)
            Draft.PickedWords = CheckProjectCommand.EdgesInWords(doc, kept);
        log["street_edge_chosen"] = text;
        Trial.Log("setup", log);
        Redraw();
        ResultsPane.Say(text is null ? StreetEdges.NonePickedFromSetup
            : $"Street edge picked: {Draft.PickedWords ?? "kept"}. Save writes it with the other facts.");
    });
}
