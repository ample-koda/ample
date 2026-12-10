namespace Ample.Audio.Engine;

/// <summary>
/// The fader of the volume block: <c>fader</c> is a knob from 0 to 100 % (in hundredths of a percent, 0 to 10000). <c>fader-curve linear</c> takes the knob as
/// the amplitude; <c>fader-curve nectar</c> as (11^x - 1) / 10, x = knob 0..1 (100 % is 0 dB, 37.5 % is -16.73 dB). An automated fader (auto, lfo, env, a
/// control) moves in a straight line between its points in knob space, per sample, and the curve is applied after; a fade is refused (it is not a knob).
/// The build (<see cref="VolumeRenderer"/>) and the live chain read it through this one class; the twin is <c>faderGain</c> in <c>web/lib/volume-auto.mjs</c>.
/// </summary>
internal sealed class Fader
{
    /// <summary>The knob at 100 %.</summary>
    internal const int Full = 10000;

    private static readonly Lazy<int[]> NectarTable = new(() =>
    {
        int[] table = new int[Full + 1];
        double ln11 = EngineMath.Log(11);
        for (int k = 0; k <= Full; k++) table[k] = (int)Math.Round(32768 * (EngineMath.Exp(ln11 * k / Full) - 1) / 10, MidpointRounding.AwayFromZero);
        return table;
    });

    private readonly long[] samples;
    private readonly int[] knobs;
    private readonly bool nectar;
    private int segment;

    private Fader(long[] samples, int[] knobs, bool nectar)
    {
        this.samples = samples;
        this.knobs = knobs;
        this.nectar = nectar;
    }

    /// <summary>Gets the Q15 gain of a fixed fader, or null when it moves.</summary>
    internal int? Fixed => knobs.Length == 1 ? Gain(knobs[0], nectar) : null;

    /// <summary>The Q15 gain of a knob (hundredths of a percent).</summary>
    /// <param name="knob">The knob, 0 to 10000.</param>
    /// <param name="nectar">The nectar curve, else linear.</param>
    /// <returns>The gain, 32768 at 100 %.</returns>
    internal static int Gain(int knob, bool nectar)
    {
        int k = Math.Clamp(knob, 0, Full);
        return nectar ? NectarTable.Value[k] : (int)(((long)k * 32768 + (Full / 2)) / Full);
    }

    /// <summary>The fader of a block, or null when it is not written or sits at 100 % (the sound is as without it).</summary>
    /// <param name="text">The fader text: a percent or an automation.</param>
    /// <param name="curve">linear or nectar.</param>
    /// <param name="samplesPerBar">Samples per bar of the song.</param>
    /// <param name="sampleRate">The song's rate.</param>
    /// <returns>The fader, or null.</returns>
    internal static Fader? Of(string text, string curve, int samplesPerBar, int sampleRate)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        if (t.Length == 0) return null;
        bool nectar = curve.Trim() == "nectar";
        if (Fades.Is(t))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The fader '{t}' is a knob: write a percent or auto(bar:percent, ...), not a fade.");
        }

        if (!Automation.Is(t))
        {
            int knob = Math.Clamp(Ample.Language.Decibels.Hundredths(t, Full), 0, Full);
            return knob == Full ? null : new Fader([0], [knob], nectar);
        }

        IReadOnlyList<(long Sample, int Value)> points = Automation.ParseSamples(t.Replace("%", string.Empty, StringComparison.Ordinal), samplesPerBar, sampleRate, 100);
        return new Fader([.. points.Select(p => p.Sample)], [.. points.Select(p => Math.Clamp(p.Value, 0, Full))], nectar);
    }

    /// <summary>The Q15 gain at a sample of the song (from bar 1); cheap when called in order.</summary>
    /// <param name="absolute">The song sample.</param>
    /// <returns>The gain.</returns>
    internal int At(long absolute)
    {
        if (segment > 0 && absolute < samples[segment]) segment = 0;   // a seek back
        while (segment + 1 < samples.Length && absolute >= samples[segment + 1]) segment++;
        if (absolute < samples[0] || segment + 1 >= samples.Length) return Gain(absolute < samples[0] ? knobs[0] : knobs[^1], nectar);
        long from = samples[segment], to = samples[segment + 1];
        long knob = knobs[segment] + ((knobs[segment + 1] - (long)knobs[segment]) * (absolute - from) / Math.Max(1, to - from));
        return Gain((int)knob, nectar);
    }
}
