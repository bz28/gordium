using System.Diagnostics;
using Xunit;

namespace Gordium.Revit.Reading.Tests;

/// <summary>GOD-6's read in slices (<see cref="SlicedRead"/>, docs/decisions/2026-12-01_read_without_freezing.md):
/// slices run the read's pieces in order until their time is up; the result is the read in one go's; an edit between
/// slices, or a change to what changes without one, begins the read again; after two restarts it runs whole; a throw
/// or a Cancel lets the read go; between slices the memos are set aside and the log's steps paused.</summary>
public sealed class SlicedReadTests
{
    private static readonly long Tick = Stopwatch.Frequency / 10;       // a piece of work takes 0.1 s on the fake clock

    /// <summary>A fake read of <paramref name="pieces"/> pieces: each one moves the clock on by 0.1 s and is written
    /// down; its end (and any throw) is written down too.</summary>
    private sealed class Fake(int pieces)
    {
        public long Now;
        public long Edits;
        public string Settled = "option A";
        public readonly List<string> Done = [];
        public int Begun;
        public int LetGo;
        public int? ThrowAt;
        public Action<int>? During;

        public IEnumerator<string?> Read()
        {
            Begun++;
            try
            {
                for (var i = 1; i <= pieces; i++)
                {
                    if (i == ThrowAt)
                        throw new InvalidOperationException("Revit refused");
                    Done.Add($"piece {i}");
                    During?.Invoke(i);
                    Now += Tick;
                    yield return i % 2 == 0 ? $"piece {i} of {pieces}" : null;
                }
            }
            finally
            {
                LetGo++;
            }
        }

        public SlicedRead Sliced(double seconds = 0.25) =>
            new(Read, () => Edits, () => Settled, TimeSpan.FromSeconds(seconds), () => Now);
    }

    private static List<SliceEnd> RunToEnd(SlicedRead s, Action<int>? between = null)
    {
        var ends = new List<SliceEnd>();
        for (var i = 0; i < 100; i++)
        {
            var end = s.Step();
            ends.Add(end);
            if (end == SliceEnd.Done)
                return ends;
            between?.Invoke(i);
        }
        throw new InvalidOperationException("the read never ended");
    }

    [Fact]
    public void Slices_run_the_pieces_in_order_until_their_time_is_up_and_the_read_is_the_one_in_one_go()
    {
        var whole = new Fake(10);
        using (var all = whole.Sliced(seconds: 1000))
            Assert.Equal([SliceEnd.Done], RunToEnd(all));
        var fake = new Fake(10);
        using var sliced = fake.Sliced(seconds: 0.25);
        var ends = RunToEnd(sliced);
        // three pieces a slice (0.3 s is the first past 0.25 s), the last slice finding the read's end
        Assert.Equal([SliceEnd.More, SliceEnd.More, SliceEnd.More, SliceEnd.Done], ends);
        Assert.Equal(whole.Done, fake.Done);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => $"piece {i}"), fake.Done);
        Assert.Equal(1, fake.Begun);
        Assert.Equal(1, fake.LetGo);
        Assert.Equal(4, sliced.Slices);
        Assert.Equal(3 * Tick, sliced.LongestSliceTicks);
        Assert.Equal("piece 10 of 10", sliced.Progress);
        Assert.Equal(0, sliced.Restarts);
    }

    [Fact]
    public void An_edit_between_slices_throws_the_read_away_and_begins_it_again_from_its_first_piece()
    {
        var fake = new Fake(6);
        using var sliced = fake.Sliced();
        Assert.Equal(SliceEnd.More, sliced.Step());
        fake.Edits++;                                                 // the architect moves a wall between slices
        Assert.Equal(SliceEnd.Restarted, sliced.Step());
        Assert.Equal(1, fake.LetGo);                                 // the first read let go at once
        Assert.Equal("the model was edited while it was read", sliced.RestartedBecause);
        Assert.Null(sliced.Progress);
        fake.Done.Clear();
        var ends = RunToEnd(sliced);
        Assert.Equal(SliceEnd.Done, ends[^1]);
        Assert.Equal(Enumerable.Range(1, 6).Select(i => $"piece {i}"), fake.Done);   // all of it read again
        Assert.Equal(2, fake.Begun);
        Assert.Equal(1, sliced.Restarts);
    }

    [Fact]
    public void An_edit_found_at_the_reads_end_begins_it_again_too()
    {
        var fake = new Fake(2);
        using var sliced = fake.Sliced(seconds: 1000);
        fake.During = i => { if (i == 2 && fake.Begun == 1) fake.Edits++; };   // counted, as one between slices would be
        Assert.Equal(SliceEnd.Restarted, sliced.Step());
        Assert.Equal(SliceEnd.Done, sliced.Step());
        Assert.Equal(2, fake.Begun);
    }

    [Fact]
    public void A_change_made_without_an_edit_begins_the_read_again_at_its_end()
    {
        var fake = new Fake(4);
        using var sliced = fake.Sliced();
        Assert.Equal(SliceEnd.More, sliced.Step());
        fake.Settled = "option B";                                    // the design option being edited switched
        Assert.Equal(SliceEnd.Restarted, sliced.Step());
        Assert.Contains("design option", sliced.RestartedBecause, StringComparison.Ordinal);
        Assert.Equal(SliceEnd.Done, RunToEnd(sliced)[^1]);            // read again, wholly in option B
        Assert.Equal(2, fake.Begun);
    }

    /// <summary>Review round 1: a change made without an edit and undone between two slices (the design option
    /// switched and switched back) is seen at the next slice, not only at the read's end.</summary>
    [Fact]
    public void A_change_made_without_an_edit_and_undone_between_slices_begins_the_read_again()
    {
        var fake = new Fake(6);
        using var sliced = fake.Sliced();
        Assert.Equal(SliceEnd.More, sliced.Step());
        fake.Settled = "option B";
        Assert.Equal(SliceEnd.Restarted, sliced.Step());              // seen at once, before any more is read
        Assert.Equal(1, fake.LetGo);
        fake.Settled = "option A";                                    // switched back: read again, wholly in option A
        Assert.Equal(SliceEnd.Done, RunToEnd(sliced)[^1]);
        Assert.Equal(2, fake.Begun);
    }

    /// <summary>A read run whole (after two restarts) ends even when something is counted during it: nothing can come
    /// between its pieces, so what is counted is the read's own (Revit reporting its rolled-back changes late).</summary>
    [Fact]
    public void A_read_run_whole_ends_even_when_a_change_is_counted_during_it()
    {
        var fake = new Fake(4);
        using var sliced = fake.Sliced(seconds: 0.05);
        for (var restart = 0; restart < SlicedRead.WholeAfter; restart++)
        {
            Assert.Equal(SliceEnd.More, sliced.Step());
            fake.Edits++;
            Assert.Equal(SliceEnd.Restarted, sliced.Step());
        }
        Assert.True(sliced.Whole);
        fake.During = _ => { fake.Edits++; fake.Settled = "counted during the whole read"; };
        Assert.Equal(SliceEnd.Done, sliced.Step());
        Assert.Equal(SlicedRead.WholeAfter, sliced.Restarts);
    }

    [Fact]
    public void After_two_restarts_the_read_runs_whole_in_one_slice_so_a_check_always_ends()
    {
        var fake = new Fake(8);
        using var sliced = fake.Sliced(seconds: 0.05);
        for (var restart = 1; restart <= SlicedRead.WholeAfter; restart++)
        {
            Assert.False(sliced.Whole);
            Assert.Equal(SliceEnd.More, sliced.Step());
            fake.Edits++;
            Assert.Equal(SliceEnd.Restarted, sliced.Step());
        }
        Assert.True(sliced.Whole);
        fake.Done.Clear();
        Assert.Equal(SliceEnd.Done, sliced.Step());                   // one slice, the whole read
        Assert.Equal(8, fake.Done.Count);
        Assert.Equal(3, fake.Begun);
    }

    [Fact]
    public void A_throw_lets_the_read_go_and_ends_it()
    {
        var fake = new Fake(5) { ThrowAt = 4 };
        var sliced = fake.Sliced();
        Assert.Equal(SliceEnd.More, sliced.Step());
        Assert.Throws<InvalidOperationException>(() => sliced.Step());
        Assert.Equal(1, fake.LetGo);
        Assert.False(ReadMemos.Aside);                                // nothing left set aside after it
        Assert.Throws<ObjectDisposedException>(() => sliced.Step());
        sliced.Dispose();
    }

    [Fact]
    public void Cancel_between_slices_lets_the_read_go_and_sets_nothing_aside()
    {
        var fake = new Fake(5);
        var sliced = fake.Sliced();
        Assert.Equal(SliceEnd.More, sliced.Step());
        Assert.True(ReadMemos.Aside);
        sliced.Dispose();                                             // Cancel
        Assert.Equal(1, fake.LetGo);
        Assert.False(ReadMemos.Aside);
        Assert.Throws<ObjectDisposedException>(() => sliced.Step());
    }

    [Fact]
    public void Between_slices_the_memos_are_set_aside_and_inside_a_slice_they_keep_what_the_read_worked_out()
    {
        var memo = new ReadMemo<int, object>();
        object? kept = null;
        var inSlice = new List<bool>();
        SlicedRead? sliced = null;
        long now = 0;
        IEnumerator<string?> Read()
        {
            using (memo.Open())
            {
                kept = memo.Get(1, () => new object());
                inSlice.Add(sliced!.InSlice);
                now += Tick * 10;
                yield return null;                                    // the slice ends here
                Assert.Same(kept, memo.Get(1, () => new object()));   // kept across slices for the read
                inSlice.Add(sliced.InSlice);
                now += Tick * 10;
                yield return null;
            }
        }
        sliced = new SlicedRead(Read, () => 0, () => "", TimeSpan.FromSeconds(0.5), () => now);
        Assert.Equal(SliceEnd.More, sliced.Step());
        // between slices: another command's read gets nothing this read kept, and keeps nothing itself
        Assert.True(ReadMemos.Aside);
        Assert.False(memo.IsOpen);
        Assert.NotSame(kept, memo.Get(1, () => new object()));
        Assert.False(sliced.InSlice);
        Assert.Equal(SliceEnd.More, sliced.Step());
        Assert.Equal(SliceEnd.Done, sliced.Step());
        Assert.False(ReadMemos.Aside);
        Assert.Equal([true, true], inSlice);
        Assert.False(memo.IsOpen);                                    // the read's scope closed at its end
    }

    [Fact]
    public void The_logs_steps_time_the_reads_work_and_not_the_wait_between_slices()
    {
        var steps = new ReadSteps();
        IEnumerator<string?> Read()
        {
            using (ReadSteps.Step("outside"))
            {
                Thread.Sleep(20);
                yield return null;
                Thread.Sleep(20);
            }
        }
        using (ReadSteps.Begin(steps))
        {
            var sliced = new SlicedRead(Read, () => 0, () => "", TimeSpan.Zero, pause: steps.Pause, resume: steps.Resume);
            Assert.Equal(SliceEnd.More, sliced.Step());
            Thread.Sleep(600);                                        // Revit's own work between slices
            Assert.Equal(SliceEnd.Done, sliced.Step());
        }
        var outside = Assert.IsType<Dictionary<string, object>>(Assert.IsType<Dictionary<string, object>>(steps.ToLog()["steps"])["outside"]);
        var seconds = Assert.IsType<double>(outside["seconds"]);
        Assert.InRange(seconds, 0.03, 0.4);                           // the 40 ms of work, never the 600 ms between
    }
}
