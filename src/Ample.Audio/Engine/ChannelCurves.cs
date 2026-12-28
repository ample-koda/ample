using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The inputs of a mixer or bus whose level or pan follows a curve (<see cref="MixChannels"/>): one Q15 gain and one Q15 scale for each side per sample of the song. The points are gains, joined by
/// straight lines in whole numbers, as a volume and a pan block do (<see cref="Automation.CurveFrom"/>). The build, the segments of Pulse and the browser (<c>web/lib/mix-channels.mjs</c>) read them
/// through this rule. An instance is for one reader, in order: a place behind the last one starts the search again.
/// </summary>
public sealed class ChannelCurves
{
    private readonly Curve?[] gains;
    private readonly Curve?[] lefts;
    private readonly Curve?[] rights;

    // the arrays are as long as the inputs that are looked at (a mixer of 4 does not hold 512 places)
    private ChannelCurves(int top)
    {
        gains = new Curve?[top + 1];
        lefts = new Curve?[top + 1];
        rights = new Curve?[top + 1];
    }

    /// <summary>Gets a value indicating whether a pan moves: then the mix is stereo.</summary>
    public bool Placed { get; private init; }

    /// <summary>Whether a text is a curve and no plain value.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for a curve.</returns>
    public static bool IsCurve(string? text) => Automation.Is((text ?? string.Empty).Trim().Trim('"').Trim());

    /// <summary>Whether an input of a block follows a curve.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="top">The highest input to look at, 1 for audio1; every input a mixer can have by default.</param>
    /// <returns>True when one does.</returns>
    public static bool Any(Func<string, string?> value, int top = MixChannels.Most) =>
        Enumerable.Range(1, Math.Min(top, MixChannels.Most)).Any(k => IsCurve(MixChannels.Own(value, "gain", k)) || IsCurve(MixChannels.Own(value, "pan", k)));

    /// <summary>Reads the curves of a block; null when no input follows one.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="samplesPerBar">The samples of a bar of the song.</param>
    /// <param name="sampleRate">The rate of the song.</param>
    /// <param name="silent">Whether an input is silent (a mute, or a solo elsewhere): its level curve is left out, so its gain stays 0.</param>
    /// <param name="top">The highest input to look at (<see cref="MixChannels.Top(BlockNode)"/> of the block); every input a mixer can have by default.</param>
    /// <returns>The curves.</returns>
    public static ChannelCurves? Of(Func<string, string?> value, int samplesPerBar, int sampleRate, Func<int, bool>? silent = null, int top = MixChannels.Most)
    {
        top = Math.Min(top, MixChannels.Most);
        if (!Any(value, top)) return null;
        ChannelCurves made = new(top) { Placed = Enumerable.Range(1, top).Any(k => IsCurve(MixChannels.Own(value, "pan", k))) };
        for (int k = 1; k <= top; k++)
        {
            if (Read(value, "gain", k, samplesPerBar, sampleRate) is { } levels && silent?.Invoke(k) != true) made.gains[k] = new Curve(levels, FixedAudio.GainFromCentiDb);
            if (Read(value, "pan", k, samplesPerBar, sampleRate) is not { } places) continue;
            made.lefts[k] = new Curve(places, pan => Scales(pan).Left);
            made.rights[k] = new Curve(places, pan => Scales(pan).Right);
        }

        return made;
    }

    /// <summary>Reads the level curves of a send (level1 to level4); null when no input follows one. -60 dB and lower sends nothing, 12 dB is the most, as the send reads its list.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="samplesPerBar">The samples of a bar of the song.</param>
    /// <param name="sampleRate">The rate of the song.</param>
    /// <returns>The curves.</returns>
    public static ChannelCurves? OfSend(Func<string, string?> value, int samplesPerBar, int sampleRate)
    {
        if (!AnySend(value)) return null;
        ChannelCurves made = new(SendInputs);
        for (int k = 1; k <= SendInputs; k++)
        {
            if (Read(value, "level", k, samplesPerBar, sampleRate) is { } levels) made.gains[k] = new Curve(levels, SendLevel);
        }

        return made;
    }

    /// <summary>The inputs of a send.</summary>
    public const int SendInputs = 4;

    /// <summary>Whether an input of a send follows a curve.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <returns>True when one does.</returns>
    public static bool AnySend(Func<string, string?> value) => Enumerable.Range(1, SendInputs).Any(k => IsCurve(MixChannels.Own(value, "level", k)));

    /// <summary>The Q15 level of a send for hundredths of a decibel.</summary>
    /// <param name="centiDb">The level.</param>
    /// <returns>The level, 0 at -60 dB and lower.</returns>
    public static int SendLevel(int centiDb) => centiDb <= -6000 ? 0 : FixedAudio.GainFromCentiDb(Math.Min(centiDb, 1200));

    /// <summary>The Q15 level of an input of a send that does not move: its own <c>level2</c>, else its item of <c>levels</c>, else -12 dB. One that follows a curve gives 0.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="items">The items of <c>levels</c>.</param>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>The level.</returns>
    public static int StillSend(Func<string, string?> value, IReadOnlyList<string> items, int input)
    {
        ArgumentNullException.ThrowIfNull(items);
        string? own = MixChannels.Own(value, "level", input);
        return IsCurve(own) ? 0 : SendLevel(Decibels.Hundredths(own ?? (items.Count >= input ? items[input - 1] : null), -1200));
    }

    /// <summary>Whether the level of an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool LevelMoves(int input) => input < gains.Length && gains[input] is not null;

    /// <summary>Whether the pan of an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool PanMoves(int input) => input < lefts.Length && lefts[input] is not null;

    /// <summary>Whether an input follows a curve.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>True when it does.</returns>
    public bool Moves(int input) => input < gains.Length && (gains[input] is not null || lefts[input] is not null);

    /// <summary>The Q15 gain of an input at a sample of the song.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="absolute">The sample, counted from bar 1.</param>
    /// <param name="still">The gain of an input whose level does not move.</param>
    /// <returns>The gain.</returns>
    public int Gain(int input, long absolute, int still) => (input < gains.Length ? gains[input]?.At(absolute) : null) ?? still;

    /// <summary>The Q15 scale of the left side of an input at a sample of the song.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="absolute">The sample, counted from bar 1.</param>
    /// <param name="still">The scale of an input whose pan does not move.</param>
    /// <returns>The scale.</returns>
    public int Left(int input, long absolute, int still) => (input < lefts.Length ? lefts[input]?.At(absolute) : null) ?? still;

    /// <summary>The Q15 scale of the right side, see <see cref="Left"/>.</summary>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <param name="absolute">The sample, counted from bar 1.</param>
    /// <param name="still">The scale of an input whose pan does not move.</param>
    /// <returns>The scale.</returns>
    public int Right(int input, long absolute, int still) => (input < rights.Length ? rights[input]?.At(absolute) : null) ?? still;

    /// <summary>The level of an input that does not move, in hundredths of a decibel; an input that follows a curve gives 0 dB here.</summary>
    /// <param name="value">Gives a parameter of the block as written, or null.</param>
    /// <param name="input">The input, 1 for audio1.</param>
    /// <returns>The level.</returns>
    public static int StillLevel(Func<string, string?> value, int input) => MixChannels.Own(value, "gain", input) is { } own && !IsCurve(own) ? Decibels.Hundredths(own, 0) : 0;

    /// <summary>The scales of the two sides of an input at a pan in hundredths (-3200 to 3200), as a mixer has them: the far side quieter, the near side left alone.</summary>
    /// <param name="pan">The pan.</param>
    /// <returns>The scales in Q15.</returns>
    public static (int Left, int Right) Scales(int pan)
    {
        int at = Math.Clamp(pan, -PanTable.Range * 100, PanTable.Range * 100);
        return at == 0 ? (32768, 32768)
            : ((int)Math.Min(32768, (long)PanTable.LeftGainCenti(at) * 32768 / PanTable.LeftGain(0)), (int)Math.Min(32768, (long)PanTable.RightGainCenti(at) * 32768 / PanTable.RightGain(0)));
    }

    private static IReadOnlyList<(long Sample, int Value)>? Read(Func<string, string?> value, string kind, int input, int samplesPerBar, int sampleRate)
    {
        if (MixChannels.Own(value, kind, input) is not { } text || !Automation.Is(text)) return null;
        if (Fades.Is(text)) throw new AmpleException("AMP5371", $"{MixChannels.Name(kind, input)} '{text}' is a level of one input: write auto(bar:value, ...), not a fade.");
        return Automation.ParseSamples(text, samplesPerBar, sampleRate, 100);
    }

    private sealed class Curve
    {
        private readonly long[] samples;
        private readonly int[] values;
        private int segment;

        public Curve(IReadOnlyList<(long Sample, int Value)> points, Func<int, int> valueOf)
        {
            samples = [.. points.Select(p => p.Sample)];
            values = [.. points.Select(p => valueOf(p.Value))];
        }

        public int At(long absolute)
        {
            if (segment > 0 && absolute < samples[segment]) segment = 0;   // a place before: from the start again
            while (segment + 1 < samples.Length && absolute >= samples[segment + 1]) segment++;
            if (absolute < samples[0]) return values[0];
            if (segment + 1 >= samples.Length) return values[^1];
            long from = samples[segment], to = samples[segment + 1];
            return (int)(values[segment] + ((values[segment + 1] - (long)values[segment]) * (absolute - from) / Math.Max(1, to - from)));
        }
    }
}
