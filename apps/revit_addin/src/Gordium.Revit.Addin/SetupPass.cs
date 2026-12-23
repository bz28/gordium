using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Setup form's "what the model shows" pass (GOD-124, docs/decisions/2026-12-21_setup_sees_what_the_model_shows.md):
/// as the form opens, the inside of the model is read in slices, as Check's read is (<see cref="SlicedRead"/>, through the
/// pane's queue, so Revit never freezes), and the session's worker answers <c>model_shows</c> off Revit's thread (no
/// routes, no rules, no AI), for the facts as the form holds them (<see cref="DraftFacts"/>: a choice not saved too).
/// Held per project for the model as it was read: an edit since (Revit's DocumentChanged, the check's own transactions
/// aside) reads it again; a choice changed since asks the worker again over the same read. Until it answers, or when it
/// can't (an older worker, a failure), "None of the others" covers no line (<see cref="ModelPass.NoneWaitsWords"/>).
/// One read at a time: Check's read stops it, and it never begins while Check reads (the read's caches are one stack,
/// ReadMemo).
/// </summary>
internal static class SetupPass
{
    private sealed record Kept(long Edits, string Facts, ModelPass Pass);

    private static readonly Dictionary<string, Kept> Held = new(StringComparer.Ordinal);
    /// <summary>A read that couldn't be made, for the model as it was (said with why, whatever the form's choices).</summary>
    private static readonly Dictionary<string, (long Edits, ModelPass Pass)> Failed = new(StringComparer.Ordinal);
    /// <summary>The model as each pass read it, with its readings' context then (CheckProjectCommand.ReadingsContext).</summary>
    private static readonly Dictionary<string, (long Edits, RevitModel Inside, string? Context)> Read = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, long> Edits = new(StringComparer.Ordinal);
    /// <summary>What was settled (CheckRead.SettledWhole) when the pass last looked at each project.</summary>
    private static readonly Dictionary<string, string> SettledAt = new(StringComparer.Ordinal);
    private static Run? _running;
    private static (string Key, long Edits, string Facts)? _asking;

    /// <summary>Whether a slice of the pass's read is running now: a change Revit reports then is the read's own.</summary>
    internal static bool InSlice => _running?.Sliced.InSlice == true;

    /// <summary>An edit of <paramref name="doc"/> (DocumentChanged, the check's own transactions aside): what the pass
    /// held is of the model before it; read again at once while the form shows that project.</summary>
    internal static void Edited(Document doc)
    {
        if (InSlice)
            return;
        var key = DocKeys.Of(doc);
        Edits[key] = Edits.GetValueOrDefault(key) + 1;
        if (SetupRun.ShowsFor(doc))
            ResultsPane.AfterInput(() => ResultsPane.Post("Read what the model shows", _ => Begin(doc), quiet: true));
    }

    /// <summary>A change Revit makes with no DocumentChanged (#607 review: the design option, phases, worksets, a link
    /// unloaded), or the form opening on a project whose changes aren't all reported (links, workshared), counted as an
    /// edit (Revit's thread: the form's read, and Save): what the pass held is then of the model before it, so it is read
    /// again and "None of the others" waits meanwhile (<see cref="PassKept.ReadAgain"/>). True when it was.</summary>
    internal static bool Settle(Document doc, bool opening)
    {
        var key = DocKeys.Of(doc);
        var now = CheckRead.SettledWhole(doc);
        var again = PassKept.ReadAgain(SettledAt.GetValueOrDefault(key), now, opening && (doc.IsWorkshared || CheckRead.HasLinks(doc)));
        SettledAt[key] = now;
        if (again)
            Edits[key] = Edits.GetValueOrDefault(key) + 1;
        return again;
    }

    /// <summary>Stops the pass's read (Check's read begins: one read at a time); begun again by the form's next read.</summary>
    internal static void StopRunning()
    {
        _running?.Stop();
        _running = null;
    }

    /// <summary>The pass for <paramref name="doc"/> as held now, for the form's choices <paramref name="chosen"/> (the
    /// pane's thread, no Revit call): its answer for the model as it is and those choices; else reading (a choice
    /// changed over a read held: the worker asked again, off Revit's thread).</summary>
    internal static ModelPass Of(Document doc, IReadOnlyDictionary<Guid, string>? chosen)
    {
        var key = DocKeys.Of(doc);
        var edits = Edits.GetValueOrDefault(key);
        var facts = DraftFacts.Key(chosen);
        if (Held.TryGetValue(key, out var h) && h.Edits == edits && h.Facts == facts)
            return h.Pass;
        if (Failed.TryGetValue(key, out var f) && f.Edits == edits)
            return f.Pass;                             // said with why (2b review round 2), read again on reopening
        if (Read.TryGetValue(key, out var r) && r.Edits == edits)
        {
            if (_asking != (key, edits, facts))
                Ask(key, edits, facts, r.Inside, DraftFacts.Over(r.Inside, chosen is null ? null : new Dictionary<Guid, string>(chosen)), r.Context);
        }
        else if (_running is null && !CheckRead.Running)
            Begin(doc);                                // nothing read for the model as it is: read (no Revit call here)
        return ModelPass.Started;
    }

    /// <summary>Begins the pass's read of <paramref name="doc"/> unless its read for the model as it is now is held or
    /// running, or Check reads (Revit's thread: the Setup form's read).</summary>
    internal static void Begin(Document doc)
    {
        var key = DocKeys.Of(doc);
        var edits = Edits.GetValueOrDefault(key);
        Failed.Remove(key);                            // the form read again: a read that couldn't be made is tried again
        if (Held.TryGetValue(key, out var held) && held.Pass.State == ModelPassState.Unread)
            Held.Remove(key);                          // and a worker that couldn't answer is asked again
        if (Read.TryGetValue(key, out var r) && r.Edits == edits)
            return;                                    // read: the worker is asked by Of, for the choices then
        if (_running is { } running && running.Key == key && running.EditsAt == edits || CheckRead.Running)
            return;
        _running?.Stop();
        var run = new Run(doc, key, edits);
        _running = run;
        run.Next();
    }

    private static void Ask(string key, long edits, string facts, RevitModel readFrom, RevitModel inside, string? context)
    {
        _asking = (key, edits, facts);
        var place = SetupRun.Place;
        var began = Stopwatch.GetTimestamp();
        Task.Run(async () =>
            {
                var (interior, sent) = ProjectCheck.ModelShowsRequest(inside, place);
                var worker = await CheckRun.Started(Trial.WorkerAsync()).ConfigureAwait(false);
                var answer = await worker.ModelShowsAsync(interior, sent).ConfigureAwait(false);
                return ModelShown.Read(answer.Result);
            })
            .ContinueWith(made => ResultsPane.Ui(() =>
            {
                if (_asking == (key, edits, facts))
                    _asking = null;
                var pass = made.Status == TaskStatus.RanToCompletion && made.Result is { } shown
                    ? ModelPass.Answered(shown, readFrom, context)   // its readings held as a check's (NoneReadings.Hold)
                    : new ModelPass(ModelPassState.Unread, Why: made.Exception is { } failed ? Unwrapped(failed) : "the checker's answer couldn't be read");
                if (Edits.GetValueOrDefault(key) == edits)            // an edit since: of the model before it, not kept
                    Held[key] = new(edits, facts, pass);
                Trial.Log("setup_pass", new Dictionary<string, object?>
                {
                    ["state"] = pass.State.ToString(), ["why"] = pass.Why, ["ask_s"] = Stopwatch.GetElapsedTime(began).TotalSeconds,
                    ["features"] = pass.Shown?.Features.Count,
                });
                SetupRun.PassAnswered(key);
            }), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private static string Unwrapped(AggregateException e) =>
        CheckFailures.Unwrap(e) is WorkerException w && w.Message.Contains("model_shows", StringComparison.Ordinal)
            ? "the checker is older than this add-in"
            : CheckFailures.Unwrap(e).Message;

    private static void Ended(Run run, RevitModel? inside, string? why, string? context = null)
    {
        if (!ReferenceEquals(_running, run))
            return;                                    // another began since, or Check stopped it: let go
        _running = null;
        Trial.Log("setup_pass_read", new Dictionary<string, object?>
        {
            ["read"] = inside is not null, ["why"] = why, ["seconds"] = Stopwatch.GetElapsedTime(run.Began).TotalSeconds,
            ["read_s"] = Math.Round((double)run.Sliced.BusyTicks / Stopwatch.Frequency, 3), ["slices"] = run.Sliced.Slices,
        });
        if (Edits.GetValueOrDefault(run.Key) != run.EditsAt)
        {
            SetupRun.PassAnswered(run.Key);            // an edit while it read: drawn again, which reads again (Of)
            return;
        }
        if (inside is not null)
            Read[run.Key] = (run.EditsAt, inside, context);
        else
            Failed[run.Key] = (run.EditsAt, new ModelPass(ModelPassState.Unread, Why: why));
        SetupRun.PassAnswered(run.Key);                // drawn again: Of asks the worker for the choices now
    }

    private sealed class Run
    {
        internal readonly string Key;
        internal readonly long EditsAt;
        internal readonly long Began = Stopwatch.GetTimestamp();
        internal readonly SlicedRead Sliced;
        private readonly Document _doc;
        private RevitModel? _inside;

        internal Run(Document doc, string key, long edits)
        {
            _doc = doc;
            Key = key;
            EditsAt = edits;
            Sliced = new SlicedRead(() => Copy().GetEnumerator(), () => Edits.GetValueOrDefault(Key), () => CheckRead.Settled(doc),
                                    CheckRead.Budget);
        }

        private IEnumerable<string?> Copy()
        {
            _inside = null;
            RevitModel? inside = null;
            foreach (var said in RevitInterior.Slices(_doc, m => inside = m))
                yield return said;
            _inside = inside;
        }

        internal void Stop() => Sliced.Dispose();

        // the hop only posts to the ExternalEvent (CheckFlowTests: never work in the hop); refused, it is read again by
        // the form's next read (said with why until then)
        internal void Next() => ResultsPane.AfterInput(() => ResultsPane.Post("Read what the model shows", Slice, Refused, quiet: true));

        private void Refused()
        {
            Stop();
            Ended(this, null, "Revit was busy: open Project details again to read it");
        }

        private void Slice(UIApplication ui)
        {
            if (!ReferenceEquals(_running, this))
                return;
            if (!_doc.IsValidObject)
            {
                Stop();
                Ended(this, null, "the project was closed");
                return;
            }
            SliceEnd end;
            try
            {
                end = Sliced.Step();
            }
            catch (Exception e)
            {
                Stop();
                Ended(this, null, $"the model's read failed: {e.Message}");
                return;
            }
            if (end is SliceEnd.More or SliceEnd.Restarted)
            {
                Next();
                return;
            }
            Stop();
            // the readings' context as the read ends (Revit's thread): null for a workshared project or one with links,
            // whose readings are never offered (NoneReadings.Current, as a check's)
            Ended(this, _inside, null, CheckProjectCommand.ReadingsContext(_doc));
        }
    }
}
