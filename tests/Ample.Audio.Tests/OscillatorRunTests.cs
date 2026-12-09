using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// The oscillators of a note as a run that goes on (plan instrument-depth ID15, the live twin of the synth 2.0): any split of the note into calls gives the samples
/// of one call over the whole note, bit for bit, also with the read-ahead of the high quality, sync between oscillators of another quality, ring and AM, noise, the
/// nectar quality, a right channel of its own and lanes that move every frame.
/// </summary>
public sealed class OscillatorRunTests
{
    private static readonly OscillatorSpec[] Patch =
    [
        new("saw", Unison: new UnisonSpec(5, 20, "supersaw", 80, 60)),
        new("square", Semitones: 7, Quality: "high", SyncTo: 0, RingWith: 0, RingMix: 40),
        new("triangle", Octave: -1, SyncTo: 1, AmWith: 1, AmDepth: 50, Quality: "nectar", RightDetune: 7),
        new("pink", LevelDb: -18),
        new("pulse", PulseWidth: 30, Quality: "high", PhaseMode: "free", RightPhase: 90, Unison: new UnisonSpec(3, 12)),
        new("wavetable", Table: "basic", TablePosition: 0.4, AmWith: 0, AmMode: "bipolar", AmDepth: 30),
    ];

    private static double Pitch(long f) => 48 + (3 * Math.Sin(f / 900.0));

    private static OscillatorLanes Lanes(int frames)
    {
        OscillatorLanes lanes = new(Patch.Length);
        double[] Lane(Func<int, double> at) => [.. Enumerable.Range(0, frames + Oscillators.RunAhead).Select(at)];
        lanes.Pitch[1] = Lane(f => 7 + (f % 3000 / 1000.0));
        lanes.Detune[0] = Lane(f => 20 + (f % 1700 / 100.0));
        lanes.Pan[0] = Lane(f => -50 + (f % 2000 / 20.0));
        lanes.Width[4] = Lane(f => 30 + (f % 900 / 30.0));
        lanes.Position[5] = Lane(f => f % 4000 / 4000.0);
        lanes.LevelDb[3] = Lane(f => -18 - (f % 500 / 100.0));
        lanes.Blend[4] = Lane(f => f % 1000 / 10.0);
        return lanes;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(480)]
    [InlineData(0)]   // sizes from a seeded generator
    public void A_note_given_in_pieces_is_the_note_given_at_once(int piece)
    {
        const int frames = 9000;
        int[] groups = [0, 1, 0, 1, 0, 0];
        double[] l = new double[frames], r = new double[frames], l2 = new double[frames], r2 = new double[frames];
        Oscillators.RenderInto(Patch, Pitch, frames, 44100, 11, l, r, 70_000, null, null, Lanes(frames), groups, l2, r2);

        double[] cl = new double[frames], cr = new double[frames], cl2 = new double[frames], cr2 = new double[frames];
        System.Random sizes = new(5);
        using (Oscillators.Run run = new(Patch, frames, 44100, 11, 70_000, null, null, groups, 600))
        {
            OscillatorLanes lanes = Lanes(frames);
            double[] bl = new double[600], br = new double[600], bl2 = new double[600], br2 = new double[600];
            for (long from = 0; from < frames;)
            {
                int n = (int)Math.Min(frames - from, piece > 0 ? piece : sizes.Next(1, 600));
                run.Next(from, n, Pitch, lanes, bl, br, bl2, br2);
                Array.Copy(bl, 0, cl, from, n);
                Array.Copy(br, 0, cr, from, n);
                Array.Copy(bl2, 0, cl2, from, n);
                Array.Copy(br2, 0, cr2, from, n);
                from += n;
            }
        }

        Assert.Equal(l, cl);
        Assert.Equal(r, cr);
        Assert.Equal(l2, cl2);
        Assert.Equal(r2, cr2);
        Assert.Contains(l, x => x != 0);
        Assert.Contains(l2, x => x != 0);
    }

    [Fact]
    public void A_run_goes_on_only_from_the_frame_after_the_last_call()
    {
        using Oscillators.Run run = new(Patch, 1000, 44100, 1, 0, null, null, null, 100);
        double[] l = new double[100], r = new double[100];
        run.Next(0, 100, Pitch, null, l, r, null, null);
        Assert.Throws<ArgumentException>(() => run.Next(150, 10, Pitch, null, l, r, null, null));
        Assert.Throws<ArgumentException>(() => run.Next(100, 101, Pitch, null, l, r, null, null));
    }
}
