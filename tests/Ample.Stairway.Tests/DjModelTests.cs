using Ample.Stairway.Performance;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>The pure numbers of the DJ controls (PF16, PF18, PF19, PF20): curves, beatmatching, cues and loops, the band waveform and its grid.</summary>
public sealed class DjModelTests
{
    [Fact]
    public void The_crossfader_curves_end_closed_and_the_sharp_one_is_open_almost_everywhere()
    {
        foreach (CrossfaderCurve curve in Enum.GetValues<CrossfaderCurve>())
        {
            Assert.Equal((1.0, 0.0), ChannelCurves.Crossfader(0, curve));
            Assert.Equal((0.0, 1.0), ChannelCurves.Crossfader(1, curve));
        }

        (double a, double b) = ChannelCurves.Crossfader(0.5, CrossfaderCurve.Smooth);
        Assert.Equal(1.0, (a * a) + (b * b), 9);   // equal power
        Assert.Equal((1.0, 1.0), ChannelCurves.Crossfader(0.5, CrossfaderCurve.Sharp));
        Assert.Equal((1.0, 1.0), ChannelCurves.Crossfader(0.05, CrossfaderCurve.Sharp));
        Assert.Equal(0.5, ChannelCurves.Crossfader(0.02, CrossfaderCurve.Sharp).B, 9);
    }

    [Fact]
    public void The_up_fader_trim_and_channel_gain()
    {
        Assert.Equal(0.0, ChannelCurves.UpFader(0));
        Assert.Equal(0.25, ChannelCurves.UpFader(0.5), 9);
        Assert.Equal(1.0, ChannelCurves.UpFader(1));
        Assert.Equal(1.0, ChannelCurves.Trim(0));
        Assert.Equal(Math.Pow(10, 12 / 20.0), ChannelCurves.Trim(1), 9);
        Assert.Equal(Math.Pow(10, -12 / 20.0), ChannelCurves.Trim(-1), 9);
        Assert.Equal(0.0, ChannelCurves.ChannelGain('A', 1, 1, CrossfaderCurve.Smooth));
        Assert.Equal(1.0, ChannelCurves.ChannelGain('B', 1, 1, CrossfaderCurve.Smooth));
        Assert.Equal(-60.0, ChannelCurves.Dbfs(0));
        Assert.Equal(-6.02, ChannelCurves.Dbfs(0.5), 2);
    }

    [Fact]
    public void Trim_and_meter_of_a_deck_output_are_before_the_fader()
    {
        DeckOutput deck = new(new Constant(0.25f), null, 2) { Trim = 2f, Fader = 0f };
        float[] buf = new float[960];
        deck.Render(buf, 480);
        deck.Render(buf, 480);
        Assert.Equal(0.5f, deck.TakePeak(), 4);
        Assert.Equal(0f, deck.TakePeak());
        Assert.All(buf, v => Assert.Equal(0f, v));   // the fader is closed: nothing on the master
    }

    [Fact]
    public void Tempo_fader_sync_and_nudge()
    {
        Assert.Equal(1.08, Beatmatch.SpeedOf(1), 9);
        Assert.Equal(0.92, Beatmatch.SpeedOf(-1), 9);
        Assert.Equal(0.5, Beatmatch.FaderOf(1.04), 9);
        Assert.Equal(128 / 124.0, Beatmatch.SyncSpeed(124, 128), 9);
        Assert.Equal(1.0, Beatmatch.SyncSpeed(70, 140), 9);   // half tempo follows at its own speed
        Assert.Equal(1.0, Beatmatch.SyncSpeed(0, 140));
        Assert.Equal(1.04, Beatmatch.Nudged(1, 1), 9);
        Assert.Equal(0.96, Beatmatch.Nudged(1, -1), 9);
    }

    [Theory]
    [InlineData(10.0, 10.0, 0.0)]
    [InlineData(10.0, 10.25, 0.25)]
    [InlineData(10.0, 9.75, -0.25)]
    [InlineData(10.9, 11.1, 0.2)]
    [InlineData(11.1, 10.9, -0.2)]
    [InlineData(3.0, 7.0, 0.0)]
    public void The_phase_meter_shows_how_far_the_beats_are_apart(double a, double b, double phase) =>
        Assert.Equal(phase, Beatmatch.Phase(a, b), 9);

    [Fact]
    public void Bars_can_be_out_while_the_beats_are_in()
    {
        Assert.Equal(0.0, Beatmatch.Phase(0, 1), 9);
        Assert.Equal(0.25, Beatmatch.BarPhase(0, 1, 4), 9);
    }

    [Fact]
    public void Hot_cues_come_from_the_sections_and_are_at_most_eight()
    {
        (string, int)[] sections = [("drop", 17), ("intro", 1), ("build", 9), ("", 25), ("dup", 25)];
        IReadOnlyList<HotCue> cues = DeckCues.FromSections(sections);
        Assert.Equal(["intro", "build", "drop", "Cue 4"], cues.Select(c => c.Name));
        Assert.Equal([1, 9, 17, 25], cues.Select(c => c.Bar));
        Assert.Equal(8, DeckCues.FromSections(Enumerable.Range(1, 20).Select(i => ("s" + i, i * 4))).Count);
    }

    [Fact]
    public void Cues_loops_and_jumps_are_on_the_beat()
    {
        const double Beat = 22050;   // 120 bpm at 44.1 kHz
        Assert.Equal(1000 + 22050, DeckCues.NextOnGrid(1001, 1000, Beat));
        Assert.Equal(1000, DeckCues.NextOnGrid(1000, 1000, Beat));
        Assert.Equal(1000 + 88200, DeckCues.NextOnGrid(30000, 1000, Beat, 4));
        Assert.Equal(1000 + 22050, DeckCues.LastOnGrid(40000, 1000, Beat));
        DeckLoop loop = DeckCues.AutoLoop(40000, 1000, Beat, 4);
        Assert.Equal(new DeckLoop(23050, 23050 + 88200), loop);
        Assert.Equal(23050 + 10, loop.Wrap(23050 + 88200 + 10));
        Assert.Equal(50000, loop.Wrap(50000));
        DeckLoop quarter = DeckCues.AutoLoop(40000, 1000, Beat, 0.25);
        Assert.InRange(quarter.Start, 39587, 39588);   // the 7th quarter beat after bar 1
        Assert.Equal(40000 + (16 * 22050), DeckCues.BeatJump(40000, Beat, 16));
        Assert.Equal(0, DeckCues.BeatJump(40000, Beat, -16));
        Assert.Equal(40000 + 5000, DeckCues.RollReturn(40000, 5000));
    }

    [Fact]
    public void The_band_waveform_puts_a_bass_in_low_and_a_hiss_in_high()
    {
        const int Rate = 44100;
        int[] samples = new int[Rate * 2 * 2];
        uint seed = 1;
        for (int i = 0; i < Rate * 2; i++)
        {
            int v;
            if (i < Rate)
            {
                v = (int)(10000 * Math.Sin(2 * Math.PI * 60 * i / Rate));
            }
            else
            {
                seed = (seed * 1664525) + 1013904223;
                v = (int)((seed >> 16) % 2000) - 1000;
                v = i % 2 == 0 ? v * 10 : -v * 10;   // a hiss with most of its energy at the top
            }

            samples[i * 2] = samples[(i * 2) + 1] = v;
        }

        BandWaveform w = BandWaveform.Of(samples, 2, Rate, 20);
        Assert.True(w.Low[5] > 5 * w.High[5], $"bass: low {w.Low[5]} high {w.High[5]}");
        Assert.True(w.High[15] > 5 * w.Low[15], $"hiss: low {w.Low[15]} high {w.High[15]}");
        Assert.Equal(Rate * 2, w.Frames);
    }

    [Fact]
    public void The_grid_marks_the_downbeats_and_thins_out_when_zoomed_out()
    {
        IReadOnlyList<GridLine> lines = BandWaveform.Grid(0, 100_000, 1000, 10_000, 4);
        Assert.Equal(10, lines.Count);
        Assert.True(lines[0].Downbeat);
        Assert.Equal(1, lines[0].Bar);
        Assert.False(lines[1].Downbeat);
        Assert.True(lines[4].Downbeat);
        Assert.Equal(2, lines[4].Bar);
        IReadOnlyList<GridLine> far = BandWaveform.Grid(0, 100_000_000, 0, 10_000, 4);
        Assert.All(far, l => Assert.True(l.Downbeat));
    }

    private sealed class Constant(float value) : IAudioVoice
    {
        public string Name => "constant";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int i = 0; i < frames * 2; i++) interleaved[i] += value;
            return true;
        }
    }
}
