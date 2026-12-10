using System.Diagnostics;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

public sealed class AudioLoadTests
{
    private const int Frames = 441, Rate = 44100;
    private static readonly long Budget = Frames * Stopwatch.Frequency / Rate;
    private long stamp = 1_000_000;

    // one fill that took the given share of its buffer's time
    private void Fill(AudioLoad load, double share)
    {
        long render = (long)(Budget * share);
        stamp += Budget;
        load.Record(stamp - render, stamp, Frames, Rate);
    }

    private static double Share(double share) => (double)(long)(Budget * share) / Budget;

    [Fact]
    public void A_fill_between_the_switch_and_the_read_counts_whole_in_the_next_window()
    {
        AudioLoad load = new();
        load.Reset(1000);
        Fill(load, 0.2);
        bool once = false;
        load.AfterSwitchForTests = () =>
        {
            if (once) return;
            once = true;
            Fill(load, 0.6);
        };

        AudioLoadReading first = load.Read(), second = load.Read();
        Assert.Equal(Share(0.2), first.Load, 3);
        Assert.Equal(0.2, first.Peak, 2);
        Assert.Equal(Share(0.6), second.Load, 3);
        Assert.Equal(0.6, second.Peak, 2);
        Assert.Equal(0, load.Read().Load);
    }

    [Fact]
    public async Task A_fill_stopped_halfway_neither_holds_up_the_reading_nor_splits_across_two()
    {
        AudioLoad load = new();
        load.Reset(1000);
        Fill(load, 0.4);
        Assert.Equal(Share(0.4), load.Read().Load, 3);

        // the audio thread stops between the render time and the budget of a 20 % fill, and stays there until released
        using ManualResetEventSlim inside = new(), release = new();
        load.BetweenAddsForTests = () =>
        {
            load.BetweenAddsForTests = null;
            inside.Set();
            release.Wait(TimeSpan.FromSeconds(60));
        };
        Thread audio = new(() => Fill(load, 0.2));
        audio.Start();
        Assert.True(inside.Wait(TimeSpan.FromSeconds(30)), "the fill never started");

        try
        {
            // the reading comes back at once with the last one, not a reading of the render time without its budget
            AudioLoadReading held = await Task.Run(load.Read).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Share(0.4), held.Load, 3);
            Assert.Equal(0.4, held.Peak, 2);
        }
        finally
        {
            release.Set();
            audio.Join();
        }

        AudioLoadReading whole = load.Read();   // the next tick reads the slot of the stopped fill, whole
        Assert.Equal(Share(0.2), whole.Load, 3);
        Assert.Equal(0.2, whole.Peak, 2);
        Assert.Equal(0, load.Read().Load);
    }

    [Fact]
    public void Two_equal_fills_give_equal_readings_however_the_reads_fall_between_them()
    {
        AudioLoad load = new();
        load.Reset(1000);
        using Barrier start = new(2);
        const int Rounds = 20_000;
        Thread writer = new(() =>
        {
            start.SignalAndWait();
            for (int i = 0; i < Rounds; i++) Fill(load, 0.2);
        });
        writer.Start();
        start.SignalAndWait();
        List<AudioLoadReading> seen = [];
        while (writer.IsAlive) seen.Add(load.Read());
        writer.Join();
        seen.Add(load.Read());
        foreach (AudioLoadReading r in seen.Where(r => r.Load > 0 || r.Peak > 0))
        {
            Assert.Equal(Share(0.2), r.Load, 3);
            Assert.Equal(0.2, r.Peak, 2);
        }
    }

    [Fact]
    public void Readings_do_not_reset_the_dropouts()
    {
        AudioLoad load = new();
        load.Reset(10);
        Fill(load, 0.1);
        stamp += Stopwatch.Frequency;   // a second without a fill: the device ran dry
        Fill(load, 0.1);
        Assert.Equal(1, load.Read().Dropouts);
        Assert.Equal(1, load.Read().Dropouts);
    }
}
