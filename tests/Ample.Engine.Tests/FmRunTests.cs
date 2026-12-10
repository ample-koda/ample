using Ample.Audio.Voice;

namespace Ample.Core.Tests;

/// <summary>
/// The FM operators of a voice as a run that goes on (plan instrument-depth ID15): any split of the voice into calls gives the samples of one call over the whole
/// voice, bit for bit, at the normal rate and at quality high (the decimation filter reads fast samples on both sides of a frame), with feedback, every link type,
/// noise, a free phase, the three outputs and lanes of the matrix.
/// </summary>
public sealed class FmRunTests
{
    private const int Rate = 44100;
    private const int Frames = 6000;

    private static readonly EnvelopeSpec Env = new(Delay: 0, Attack: 5, Hold: 0, Decay: 80, Sustain: 0.6, Release: 40);

    private static FmSpec Spec(string quality) => new(
        [
            new FmOperator(1, 0, 0.9, 0.4, Env, 1, Quality: quality),
            new FmOperator(2.01, 0, 0.7, 0, Env, 0.3, Filter: "2", Wave: "saw", Quality: quality, PhaseMode: "free"),
            new FmOperator(3, 0, 0.5, 0.2, Env, 0.2, Filter: "off", Wave: "triangle", Quality: quality),
            new FmOperator(0.5, 0, 0.3, 0, Env, 0, Wave: "pink", PhaseMode: "random"),
        ],
        [
            new FmLink(1, 0, 1.5, Number: 1),
            new FmLink(2, 0, 0.3, "frequency"),
            new FmLink(3, 1, 0.4, "ring"),
            new FmLink(0, 2, 0.5, "amplitude"),
        ]);

    private static readonly Dictionary<string, double[]> Moves = new()
    {
        ["op1.level"] = [.. Enumerable.Range(0, Frames).Select(f => Math.Sin(f / 700.0) * 0.4)],
        ["link1.index"] = [.. Enumerable.Range(0, Frames).Select(f => f % 1500 / 1500.0)],
    };

    // the gate closes inside the voice, so the release is cut into pieces too
    private static FmFrame At(long i) => new(57 + (2 * Math.Sin(i / 1300.0)), i, 4000, 100, 57);

    [Theory]
    [InlineData("normal", 1)]
    [InlineData("normal", 0)]
    [InlineData("high", 1)]
    [InlineData("high", 13)]
    [InlineData("high", 0)]   // 0: sizes from a seeded generator
    public void A_voice_given_in_pieces_is_the_voice_given_at_once(string quality, int piece)
    {
        FmSpec fm = Spec(quality);
        double[][] whole = [.. Enumerable.Range(0, 6).Select(_ => new double[Frames])];
        FmOperators.AddInto(fm, i => At(i), Frames, Rate, whole[0], whole[1], whole[2], whole[3], whole[4], whole[5], seed: 9, startFrame: 31_000, moves: Moves);

        double[][] pieces = [.. Enumerable.Range(0, 6).Select(_ => new double[Frames])];
        double[][] buffers = [.. Enumerable.Range(0, 6).Select(_ => new double[500])];
        System.Random sizes = new(3);
        using (FmOperators.Run run = new(fm, Frames, Rate, 9, 31_000, null, null, Moves, 500, true, true))
        {
            for (long from = 0; from < Frames;)
            {
                int n = (int)Math.Min(Frames - from, piece > 0 ? piece : sizes.Next(1, 500));
                foreach (double[] b in buffers) Array.Clear(b);
                run.Next(from, n, At, 0, buffers[0], buffers[1], buffers[2], buffers[3], buffers[4], buffers[5]);
                for (int c = 0; c < 6; c++) Array.Copy(buffers[c], 0, pieces[c], from, n);
                from += n;
            }
        }

        for (int c = 0; c < 6; c++) Assert.Equal(whole[c], pieces[c]);
        Assert.Contains(whole[2], x => x != 0);
        Assert.Contains(whole[4], x => x != 0);
    }
}
