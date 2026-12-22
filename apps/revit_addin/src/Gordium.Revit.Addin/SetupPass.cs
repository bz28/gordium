using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.Addin;

/// <summary>
/// The Setup form's "what the model shows" pass (GOD-124, docs/decisions/2026-12-21_setup_sees_what_the_model_shows.md):
/// as the form opens, the inside of the model is read in slices, as Check's read is (<see cref="SlicedRead"/>, through the
/// pane's queue, so Revit never freezes), the request is made off Revit's thread
/// (<see cref="ProjectCheck.ModelShowsRequest"/>), and the session's worker answers <c>model_shows</c> (no routes, no
/// rules, no AI). Held per project for the model as it was read: an edit since (Revit's DocumentChanged, the check's own
/// transactions aside) reads it again the next time the form is read. Until it answers, or when it can't (an older
/// worker, a failure), "None of the others" covers no line (<see cref="ModelPass.NoneWaitsWords"/>).
/// </summary>
internal static class SetupPass
{
    private static readonly Dictionary<string, (long Edits, ModelPass Pass)> Held = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, long> Edits = new(StringComparer.Ordinal);
    private static Run? _running;

    /// <summary>Whether a slice of the pass's read is running now: a change Revit reports then is the read's own.</summary>
    internal static bool InSlice => _running?.Sliced.InSlice == true;

    /// <summary>An edit of <paramref name="doc"/> (DocumentChanged, the check's own transactions aside): what the pass
    /// held is of the model before it.</summary>
    internal static void Edited(Document doc)
    {
        if (InSlice)
            return;
        var key = DocKeys.Of(doc);
        Edits[key] = Edits.GetValueOrDefault(key) + 1;
    }

    /// <summary>The pass for <paramref name="doc"/> as held now (the pane's thread, no Revit call): its answer for the
    /// model as it is, else reading (begun by <see cref="Begin"/>).</summary>
    internal static ModelPass Of(Document doc)
    {
        var key = DocKeys.Of(doc);
        return Held.TryGetValue(key, out var h) && h.Edits == Edits.GetValueOrDefault(key) ? h.Pass : ModelPass.Started;
    }

    /// <summary>Begins the pass for <paramref name="doc"/> unless its answer for the model as it is now is held or being
    /// read (Revit's thread: the Setup form's read).</summary>
    internal static void Begin(Document doc)
    {
        var key = DocKeys.Of(doc);
        var edits = Edits.GetValueOrDefault(key);
        if (Held.TryGetValue(key, out var h) && h.Edits == edits)
            return;
        if (_running is { } r && r.Key == key && r.EditsAt == edits)
            return;
        _running?.Stop();
        var run = new Run(doc, key, edits);
        _running = run;
        run.Next();
    }

    private static void Answered(Run run, ModelPass pass)
    {
        if (!ReferenceEquals(_running, run))
            return;                                    // another began since: this one is let go
        _running = null;
        // an edit while it read: the answer is of the model before it, so it isn't held (the next read begins again)
        if (Edits.GetValueOrDefault(run.Key) == run.EditsAt)
            Held[run.Key] = (run.EditsAt, pass);
        Trial.Log("setup_pass", new Dictionary<string, object?>
        {
            ["state"] = pass.State.ToString(), ["why"] = pass.Why, ["seconds"] = Stopwatch.GetElapsedTime(run.Began).TotalSeconds,
            ["read_s"] = Math.Round((double)run.Sliced.BusyTicks / Stopwatch.Frequency, 3), ["slices"] = run.Sliced.Slices,
            ["features"] = pass.Shown?.Features.Count,
        });
        SetupRun.PassAnswered(run.Key);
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

        internal void Next() => ResultsPane.AfterInput(() => ResultsPane.Post("Read what the model shows", Slice,
            refused: () => Answered(this, new ModelPass(ModelPassState.Unread, Why: "Revit didn't take the read"))));

        private void Slice(UIApplication ui)
        {
            if (!ReferenceEquals(_running, this))
                return;
            if (!_doc.IsValidObject)
            {
                Stop();
                Answered(this, new ModelPass(ModelPassState.Unread, Why: "the project was closed"));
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
                Answered(this, new ModelPass(ModelPassState.Unread, Why: $"the model's read failed: {e.Message}"));
                return;
            }
            if (end is SliceEnd.More or SliceEnd.Restarted)
            {
                Next();
                return;
            }
            Stop();
            var inside = _inside!;
            var place = SetupRun.Place;
            Task.Run(async () =>
                {
                    var (interior, facts) = ProjectCheck.ModelShowsRequest(inside, place);
                    var worker = await CheckRun.Started(Trial.WorkerAsync()).ConfigureAwait(false);
                    var answer = await worker.ModelShowsAsync(interior, facts).ConfigureAwait(false);
                    return ModelShown.Read(answer.Result);
                })
                .ContinueWith(made => ResultsPane.Ui(() => Answered(this,
                    made.Status == TaskStatus.RanToCompletion && made.Result is { } shown
                        ? new ModelPass(ModelPassState.Read, shown)
                        : new ModelPass(ModelPassState.Unread, Why: made.Exception is { } failed
                            ? Unwrapped(failed) : "the checker's answer couldn't be read"))),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private static string Unwrapped(AggregateException e) =>
            CheckFailures.Unwrap(e) is WorkerException w && w.Message.Contains("model_shows", StringComparison.Ordinal)
                ? "the checker is older than this add-in"
                : CheckFailures.Unwrap(e).Message;
    }
}
