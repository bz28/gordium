using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;

namespace Gordium.Revit.Addin;

/// <summary>
/// "Check my project"'s read without freezing Revit (GOD-6, docs/decisions/2026-12-01_read_without_freezing.md):
/// <list type="number">
/// <item>the model's copy (<see cref="RevitRead.Slices"/>, then <see cref="RevitInterior.Slices"/>) read in slices of
/// about <see cref="Budget"/> through the pane's ExternalEvent queue, each queued behind Revit's own work (a redraw, a
/// click on Cancel), with the slice's words under the pane's "Read the model" step; an edit between slices, or a
/// change Revit makes without one, begins it again, and after two restarts it is read in one slice
/// (<see cref="SlicedRead"/>, tested without Revit);</item>
/// <item>the edit count kept when the copy ends (<see cref="CheckFlow.Copied"/>): an edit from then on makes the answer
/// stale;</item>
/// <item>the request made from the copy on a pool thread (<see cref="CheckProjectCommand.Prepare"/>: nothing in it calls
/// Revit), Revit free meanwhile;</item>
/// <item>then back on Revit's thread, what always followed the read (<see cref="CheckProjectCommand.AfterRead"/>).</item>
/// </list>
/// Cancel stops the copy at once (<see cref="Stop"/>); nothing of a cancelled, failed or thrown-away read is sent.
/// </summary>
internal sealed class CheckRead
{
    /// <summary>What the check had worked out before its read, for what follows it.</summary>
    internal sealed record Before(int MarksAdded, string Clear, bool View, StreetAsk Ask, bool Anyway, bool Again);

    /// <summary>The words under the read's step while the checker is being started (Revit free meanwhile).</summary>
    internal const string StartingChecker = "Starting Gordium's checker...";

    /// <summary>The words while the request is made from the copy, off Revit's thread.</summary>
    internal const string Working = "Working out the rooms, the routes and the site from what was read";

    /// <summary>How long a slice runs before Revit's own work goes next.</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(0.2);

    /// <summary>The read being copied now, if any (one check at a time: CheckFlow).</summary>
    private static CheckRead? _running;

    /// <summary>Whether a slice of the read is running now: a change Revit reports then is the read's own (a plan view,
    /// a Room placed for a moment, rolled back), never the architect's (ResultsPane.OnDocumentChanged).</summary>
    internal static bool InSlice => _running?._sliced.InSlice == true;

    private readonly Document _doc;
    private readonly CheckRun _check;
    private readonly Before _before;
    private readonly ReadSteps _steps = new();
    private readonly SlicedRead _sliced;
    private readonly long _began = Stopwatch.GetTimestamp();
    private readonly string _version;
    private readonly double _tolerance;
    private RevitModel? _outside, _inside;
    private LastRead? _next;                                   // this read, kept for the next once it is whole (PR 3)
    private Dictionary<string, object?> _reuse = [];

    private CheckRead(Document doc, CheckRun check, Before before)
    {
        _doc = doc;
        _check = check;
        _before = before;
        _version = doc.Application.VersionNumber;
        _tolerance = doc.Application.VertexTolerance;
        _sliced = new SlicedRead(() => Copy().GetEnumerator(), () => CheckRun.Flow.Edits, () => Settled(doc), Budget,
                                 pause: _steps.Pause, resume: _steps.Resume);
    }

    /// <summary>Begins the read of <paramref name="doc"/> for <paramref name="check"/> (Revit's thread): its first slice
    /// queued behind Revit's own work.</summary>
    internal static void Begin(Document doc, CheckRun check, Before before)
    {
        SetupPass.StopRunning();                       // one read at a time (the read's caches are one stack: ReadMemo)
        _running?.Stop();
        var read = new CheckRead(doc, check, before);
        _running = read;
        read.Next();
    }

    /// <summary>Whether Check's read is being copied now (the Setup pass waits for it: one read at a time).</summary>
    internal static bool Running => _running is not null;

    /// <summary>Stops the read being copied (Cancel, on Revit's thread): let go at once, nothing sent.</summary>
    internal static void StopRunning() => _running?.Stop();

    private void Stop()
    {
        _sliced.Dispose();
        if (ReferenceEquals(_running, this))
            _running = null;
    }

    private void Next() => ResultsPane.AfterInput(() => ResultsPane.Post("Read the model", Slice, refused: () =>
    {
        Stop();
        _check.Refused("the model's read");
    }));

    /// <summary>Both models copied, in pieces: the outside, then the inside, of the same document. GOD-6 PR 3: what
    /// hasn't changed since the project's last read is taken from it (ReadCache, ReadReuse); unless the reuse can't
    /// follow what changed, then all of it is read.</summary>
    private IEnumerable<string?> Copy()
    {
        _outside = _inside = null;
        _next = null;
        RevitModel? outside = null, inside = null;
        // the phase checked too: an edit anywhere can move it (a wall built in an empty last phase), and what is kept
        // from the last read (each door's rooms on its sides) was read in the phase checked then
        var settled = SettledWhole(_doc);
        var last = ReadCache.For(_doc);
        var whole = last is null ? "no earlier read of this project is kept"
            // a teammate's changes come in by Reload Latest and Synchronize, which Gordium doesn't follow element by element
            : _doc.IsWorkshared ? "a workshared project: changes made by others aren't followed"
            // a linked model or CAD file reloaded from the same path is reported by no change Gordium can rely on
            // (review round 1): what it holds, and the rooms it bounds, are read again every time
            : HasLinks(_doc) ? "the project links other models or CAD files: a reload isn't reported"
            : last.Changes.Whole ? last.Changes.WholeBecause
            : last.Settled != settled ? "the design option, phases, worksets, linked models or bound parameters changed"
            : _before.MarksAdded > 0 ? "Gordium's marks were added to the project"
            : null;
        var kept = whole is null ? last : null;
        var (touched, touchedIds, touchedBoxes) = kept is null
            ? (new HashSet<long>(), new HashSet<string>(), (IReadOnlyList<Box3?>)[]) : ReadCache.Touched(_doc, kept);
        var outsideRead = new Dictionary<long, RevitElement>();
        var insideReuse = new InsideReuse(kept, touched, touchedIds, touchedBoxes);
        Func<long, RevitElement?>? reuse = kept is null ? null
            : id => kept.Outside.TryGetValue(id, out var r) && ReadReuse.KeepElement(id, inLast: true, touched) ? r : null;
        using (ReadSteps.Step("outside"))
            foreach (var said in RevitRead.Slices(_doc, _version, _tolerance, 0, m => outside = m, reuse, (id, r) => outsideRead[id] = r))
                yield return said;
        using (ReadSteps.Step("inside"))
            foreach (var said in RevitInterior.Slices(_doc, m => inside = m, insideReuse))
                yield return said;
        (_outside, _inside) = (outside, inside);
        _next = new LastRead
        {
            Doc = _doc, Outside = outsideRead, Rooms = insideReuse.Rooms, Openings = insideReuse.Openings,
            AnyGround = insideReuse.AnyGround, Settled = settled,
        };
        _reuse = new Dictionary<string, object?>
        {
            ["whole_because"] = whole,
            ["touched"] = touched.Count,
            ["outside_kept"] = kept is null ? 0 : outsideRead.Count(p => ReferenceEquals(p.Value, kept.Outside.GetValueOrDefault(p.Key))),
            ["outside"] = outsideRead.Count,
            ["rooms_kept"] = kept is null ? 0 : insideReuse.Rooms.Count(p => kept.Rooms.TryGetValue(p.Key, out var r) && ReferenceEquals(r.Record, p.Value.Record)),
            ["rooms"] = insideReuse.Rooms.Count,
            ["openings_kept"] = kept is null ? 0 : insideReuse.Openings.Count(p => kept.Openings.TryGetValue(p.Key, out var o) && ReferenceEquals(o.Record, p.Value.Record)),
            ["openings"] = insideReuse.Openings.Count,
        };
    }

    /// <summary>What a read compares to know the model is as it was besides its edits: what is settled without a
    /// transaction, the bound parameters, and the phase checked (the Setup pass compares it too: SetupPass.Settle).</summary>
    internal static string SettledWhole(Document doc) =>
        Settled(doc) + "|bindings " + Bindings(doc) + "|phase checked " + RevitPhases.Checked(doc).Id;

    /// <summary>Whether the project links any other Revit model or CAD file (review round 1: such a project is read
    /// whole, a reload of the same file being reported by no change to rely on).</summary>
    internal static bool HasLinks(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Any()
        || new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>().Any(i => i.IsLinked);

    /// <summary>The project's bound parameters (each one's name, how it is bound and to how many categories): a binding
    /// changes no element Revit reports, so it is compared as part of what is settled (PR 3).</summary>
    internal static string Bindings(Document doc)
    {
        var parts = new List<string>();
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
            if (it.Key is { } def && it.Current is ElementBinding binding)
                parts.Add($"{def.Name}:{binding.GetType().Name}:{binding.Categories.Size}");
        parts.Sort(StringComparer.Ordinal);
        return string.Join(",", parts);
    }

    /// <summary>What changes without a transaction (so with no DocumentChanged), compared at every slice and at the read's end:
    /// the design option being edited, the phases, which worksets are open, each linked model's status.</summary>
    internal static string Settled(Document doc)
    {
        var parts = new List<string>
        {
            "option " + DesignOption.GetActiveDesignOptionId(doc).Value,
            "phases " + string.Join(",", doc.Phases.Cast<Phase>().Select(p => p.Id.Value)),
        };
        if (doc.IsWorkshared)
            parts.Add("worksets " + string.Join(",", new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset)
                .Select(w => $"{w.Id.IntegerValue}:{w.IsOpen}")));
        foreach (var link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
        {
            var status = (doc.GetElement(link.GetTypeId()) as RevitLinkType)?.GetLinkedFileStatus().ToString() ?? "Unknown";
            parts.Add($"link {link.Id.Value}:{status}:{link.GetLinkDocument()?.PathName}");
        }
        return string.Join("|", parts);
    }

    /// <summary>One slice (Revit's thread, through the pane's queue).</summary>
    private void Slice(UIApplication ui)
    {
        if (!CheckRun.Flow.IsCurrent(_check.Ticket) || !_doc.IsValidObject)
        {
            Stop();
            _check.End("cancelled");                              // cancelled, or the project closed: nothing sent
            return;
        }
        var started = Stopwatch.GetTimestamp();
        SliceEnd end;
        try
        {
            using (ReadSteps.Begin(_steps))
                end = _sliced.Step();
        }
        catch (Exception e)
        {
            _check.Clock.Blocked("read", Stopwatch.GetElapsedTime(started).TotalSeconds);
            Stop();
            _check.Log["read_steps"] = _steps.ToLog();
            _check.Log["read_slices"] = Slices();
            CheckProjectCommand.ReadFailed(ui, _check, e, _before.Clear, _before.MarksAdded);
            return;
        }
        _check.Clock.Blocked("read", Stopwatch.GetElapsedTime(started).TotalSeconds);
        if (end == SliceEnd.More)
        {
            if (_sliced.Progress is { } said)
                ResultsPane.Step("Reading " + said);
            Next();
            return;
        }
        if (end == SliceEnd.Restarted)
        {
            ResultsPane.Step($"Reading the model again: {_sliced.RestartedBecause}");
            Next();
            return;
        }
        // copied whole, as the model is now: an edit from here on makes the answer stale; the request made off
        // Revit's thread, then what follows the read back on it
        Stop();
        // this read kept for the next (PR 3): whole, and as the model is now (the edit count unchanged since it began)
        if (_next is not null)
            ReadCache.Keep(_next);
        _check.Log["read_reuse"] = _reuse;
        CheckRun.Flow.Copied(_check.Ticket);
        _check.ReadContext = CheckProjectCommand.KeptContext(_doc);   // the context the copy is of (KeptCheck)
        ResultsPane.Step(Working);
        var (outside, inside, steps, worker, anyway) = (_outside!, _inside!, _steps, _check.Worker, _before.Anyway);
        Task.Run(() =>
            {
                var took = Stopwatch.StartNew();
                using (ReadSteps.Begin(steps))
                    return (Prepared: CheckProjectCommand.Prepare(outside, inside, worker, anyway), Seconds: took.Elapsed.TotalSeconds);
            })
            // (back on the pane's thread, then Revit's own queue: its ExternalEvent, raised once Revit is idle, after its queued input)
            .ContinueWith(made => ResultsPane.Ui(() => ResultsPane.AfterInput(() => ResultsPane.Post("Read the model",
                              app => Made(app, outside, made), refused: () => _check.Refused("the model's read")))),
                          CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>The request made (or its failure), back on Revit's thread: logged as the read in one go logs it, then
    /// what follows the read.</summary>
    private void Made(UIApplication ui, RevitModel outside, Task<(ProjectPrepared Prepared, double Seconds)> made)
    {
        _check.Log["read_slices"] = Slices();
        if (made.Status != TaskStatus.RanToCompletion)
        {
            _check.Log["read_steps"] = _steps.ToLog();
            var e = made.Exception is { } failed ? CheckFailures.Unwrap(failed) : new OperationCanceledException("the read was cancelled");
            CheckProjectCommand.ReadFailed(ui, _check, e, _before.Clear, _before.MarksAdded);
            return;
        }
        // the read's seconds: the slices' and the request's work (never Revit's own between slices)
        var (prepared, seconds) = made.Result;
        using (ReadSteps.Begin(_steps))
            CheckProjectCommand.Logged(_check.Log, outside, prepared, _steps, Seconds(_sliced.BusyTicks) + seconds);
        _check.Log["read_wall_s"] = Stopwatch.GetElapsedTime(_began).TotalSeconds;
        CheckProjectCommand.AfterRead(ui, _doc, _check, _before, prepared);
    }

    private static double Seconds(long ticks) => Math.Round((double)ticks / Stopwatch.Frequency, 3);

    /// <summary>The log's read_slices: how many slices, the longest (how long Revit was held at once), their sum,
    /// how many times the read began again and why, and whether it was read whole.</summary>
    private Dictionary<string, object?> Slices() => new()
    {
        ["slices"] = _sliced.Slices,
        ["longest_s"] = Seconds(_sliced.LongestSliceTicks),
        ["busy_s"] = Seconds(_sliced.BusyTicks),
        ["restarts"] = _sliced.Restarts,
        ["restarted_because"] = _sliced.RestartedBecause,
        ["whole"] = _sliced.Whole,
    };
}
