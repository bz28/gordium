using System.Diagnostics;

namespace Gordium.Revit.Reading;

/// <summary>What one slice of a <see cref="SlicedRead"/> ended with.</summary>
public enum SliceEnd
{
    /// <summary>The read goes on: run the next slice once Revit has done what it has waiting.</summary>
    More,

    /// <summary>The read is whole and the model is as it was when the read began: its result can be used.</summary>
    Done,

    /// <summary>The model changed since the read began (an edit between slices, or a change Revit makes without one:
    /// the design option being edited, the phases, the worksets open, a linked model): what was read is thrown away
    /// and the read begins again at the next slice.</summary>
    Restarted,
}

/// <summary>
/// A read of the model in short slices, so Revit stays usable while it runs (docs/decisions/2026-12-01_read_without_freezing.md,
/// decisions 2 and 3). The read is an iterator that yields after each piece of work (a progress line, or null for none);
/// <see cref="Step"/> runs pieces until the slice's time is up, on Revit's own thread, and the caller queues the next
/// slice behind Revit's own work (a redraw, a click on Cancel). A read never mixes two versions of the model:
/// <list type="bullet">
/// <item>an edit counted between two slices (<c>edits</c>: the check's count of committed changes to the document, the
/// read's own transactions left out, since they happen inside a slice) throws the read away and begins it again;</item>
/// <item>what changes without an edit (<c>settled</c>: the design option being edited, the phases, the worksets open,
/// each linked model) is compared with the read's start at every slice and at the read's end (a read run whole: at its
/// start only, since nothing can come between its pieces), and a difference begins it again too (one made and undone
/// between two slices included: review round 1);</item>
/// <item>after <see cref="WholeAfter"/> restarts the read runs in one slice (no edit can come between its pieces), so a
/// check always ends;</item>
/// <item>between slices every <see cref="ReadMemo{TKey, TValue}"/> is set aside (<see cref="ReadMemos"/>), so another
/// command's read never gets this read's kept geometry; and <c>pause</c> is called (the add-in pauses the log's
/// steps there, and <c>resume</c> at the next slice), so they time the read's work, not Revit's.</item>
/// </list>
/// Without Revit: the read, the counts and the clock are given, so every rule above is tested (SlicedReadTests).
/// </summary>
public sealed class SlicedRead(Func<IEnumerator<string?>> read, Func<long> edits, Func<string> settled, TimeSpan budget,
                               Func<long>? clock = null, Action? pause = null, Action? resume = null) : IDisposable
{
    /// <summary>How many restarts before the read runs whole, in one slice.</summary>
    public const int WholeAfter = 2;

    private readonly Func<long> _clock = clock ?? Stopwatch.GetTimestamp;
    private IEnumerator<string?>? _read;
    private long _edits;
    private string _settled = "";
    private IDisposable? _aside;
    private bool _ended;

    /// <summary>How many times the read began again.</summary>
    public int Restarts { get; private set; }

    /// <summary>Why it last began again, for the panel and the log.</summary>
    public string? RestartedBecause { get; private set; }

    /// <summary>Whether the read now runs in one slice.</summary>
    public bool Whole => Restarts >= WholeAfter;

    /// <summary>The last progress line the read gave.</summary>
    public string? Progress { get; private set; }

    /// <summary>Whether a slice is running now (Revit's DocumentChanged raised now is the read's own transaction).</summary>
    public bool InSlice { get; private set; }

    /// <summary>How many slices ran, and the longest one's ticks (the log's read_slices).</summary>
    public int Slices { get; private set; }

    public long LongestSliceTicks { get; private set; }

    public long BusyTicks { get; private set; }

    /// <summary>Runs the read until the slice's time is up, it ends, or the model is found changed. Throws what the
    /// read throws (the read is let go first).</summary>
    public SliceEnd Step()
    {
        ObjectDisposedException.ThrowIf(_ended, this);
        var started = _clock();
        _aside?.Dispose();
        _aside = null;
        resume?.Invoke();
        InSlice = true;
        try
        {
            if (_read is null)
                Begin();
            else if (edits() != _edits)
                return Restart("the model was edited while it was read");
            else if (settled() != _settled)
                return Restart(Unsettled);
            var until = started + (long)(budget.TotalSeconds * Stopwatch.Frequency);
            while (true)
            {
                if (!_read!.MoveNext())
                {
                    // read whole, in this one slice, nothing could come between its pieces: what is counted meanwhile is
                    // the read's own, and starting it again would never end
                    if (!Whole && edits() != _edits)
                        return Restart("the model was edited while it was read");
                    if (!Whole && settled() != _settled)
                        return Restart(Unsettled);
                    LetGo();
                    _ended = true;
                    return SliceEnd.Done;
                }
                if (_read.Current is { } said)
                    Progress = said;
                if (!Whole && _clock() >= until)
                    return SliceEnd.More;
            }
        }
        catch
        {
            LetGo();
            _ended = true;
            throw;
        }
        finally
        {
            InSlice = false;
            var took = _clock() - started;
            Slices++;
            BusyTicks += took;
            LongestSliceTicks = Math.Max(LongestSliceTicks, took);
            if (!_ended)
            {
                pause?.Invoke();
                _aside = ReadMemos.SetAside();
            }
        }
    }

    private const string Unsettled = "the design option, phases, worksets or linked models changed while it was read";

    private void Begin()
    {
        _edits = edits();
        _settled = settled();
        _read = read();
    }

    private SliceEnd Restart(string why)
    {
        LetGo();
        Restarts++;
        RestartedBecause = why;
        Progress = null;
        return SliceEnd.Restarted;
    }

    /// <summary>The read let go (its scopes closed, what it kept dropped).</summary>
    private void LetGo()
    {
        var read = _read;
        _read = null;
        read?.Dispose();
    }

    /// <summary>Stops the read (Cancel, or the check ending another way): let go, and nothing set aside any more.</summary>
    public void Dispose()
    {
        _ended = true;
        LetGo();
        _aside?.Dispose();
        _aside = null;
        resume?.Invoke();
    }
}
