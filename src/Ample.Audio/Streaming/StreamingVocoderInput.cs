using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The scales of a vocoder (W29): the level Build gives the vocoded sound so it is as loud as the carrier, measured on the whole takes of the voice and the carrier.
/// </summary>
public sealed class VocoderInput
{
    private VocoderInput(VocoderValues values, ulong seed, double[] units, int rate) => (Values, Seed, Units, Rate) = (values, seed, units, rate);

    /// <summary>Gets the settings the scales were measured with (without their curves).</summary>
    public Vocoder.Settings Settings => Values.Settings;

    /// <summary>Gets the block's seed (the noise of the consonants).</summary>
    public ulong Seed { get; }

    /// <summary>Gets the scale of each carrier channel with the gain of the settings on it.</summary>
    public IReadOnlyList<double> Scales => [.. Units.Select(u => u * Vocoder.GainOf(Settings.GainDb, Settings))];

    /// <summary>Gets the rate of the takes.</summary>
    public int Rate { get; }

    /// <summary>Gets what measures the scales again for other values while the song plays, or null.</summary>
    public VocoderAgain? Again { get; init; }

    internal VocoderValues Values { get; }

    // the scale of each carrier channel at 0 dB: the mix and the gain do not change it
    internal double[] Units { get; }

    /// <summary>
    /// The input of a vocoder whose takes are not built yet (Pulse's stand-in, #2564): scales of 0, so it plays the dry part of its mix until the measured
    /// input lands through the analysis's <see cref="NormalizeAnalysis.Later"/> (as <see cref="NormalizeAnalysis.Vocoder"/>) and its scales move in on the next bar line.
    /// </summary>
    /// <param name="text">The block's parameters.</param>
    /// <param name="seed">The block's seed.</param>
    /// <param name="rate">The rate of the takes (the song's rate).</param>
    /// <returns>The provisional input.</returns>
    public static VocoderInput Provisional(Func<string, string> text, ulong seed, int rate) => new(VocoderValues.Of(text), seed, [0, 0], rate);

    /// <summary>Measures the scales on float takes (ample 3): the samples at the 16-bit scale in double, as the float vocoder reads them.</summary>
    /// <param name="voice">The channels of the modulator's take.</param>
    /// <param name="carrier">The channels of the carrier's take.</param>
    /// <param name="rate">The rate of the takes.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="seed">The block's seed.</param>
    /// <param name="timing">Where the take sits at the rate of the takes: values that move are read there. Null when nothing moves.</param>
    /// <param name="again">What measures again for other values, or null.</param>
    /// <returns>The measured input.</returns>
    public static VocoderInput Measure(
        float[][] voice, float[][] carrier, int rate, Func<string, string> text, ulong seed, StreamTiming? timing = null, VocoderAgain? again = null)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(carrier);
        bool stereo = voice.Length > 1;
        double[] mono = new double[voice[0].Length];
        for (int i = 0; i < mono.Length; i++) mono[i] = VocoderRenderer.VoiceOf(voice[0][i] * 32768.0, voice[^1][i] * 32768.0, stereo);
        return Measured(mono, [.. carrier.Select(c => c.Select(v => v * 32768.0).ToArray())], rate, text, seed, timing, again);
    }

    /// <summary>Measures the scales on the takes of both inputs (a pass of the whole bank: call it off the UI thread).</summary>
    /// <param name="voice">The channels of the modulator's take (one for a mono take).</param>
    /// <param name="carrier">The channels of the carrier's take.</param>
    /// <param name="rate">The rate of the takes.</param>
    /// <param name="text">The block's parameters.</param>
    /// <param name="seed">The block's seed.</param>
    /// <param name="timing">Where the take sits at the rate of the takes: values that move are read there. Null when nothing moves.</param>
    /// <param name="again">What measures again for other values, or null.</param>
    /// <returns>The measured input.</returns>
    public static VocoderInput Measure(
        short[][] voice, short[][] carrier, int rate, Func<string, string> text, ulong seed, StreamTiming? timing = null, VocoderAgain? again = null)
    {
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(carrier);
        bool stereo = voice.Length > 1;
        double[] mono = new double[voice[0].Length];
        for (int i = 0; i < mono.Length; i++) mono[i] = VocoderRenderer.VoiceOf(voice[0][i], voice[^1][i], stereo);
        return Measured(mono, [.. carrier.Select(c => c.Select(v => (double)v).ToArray())], rate, text, seed, timing, again);
    }

    private static VocoderInput Measured(
        double[] voice, double[][] carrier, int rate, Func<string, string> text, ulong seed, StreamTiming? timing, VocoderAgain? again)
    {
        VocoderValues values = VocoderValues.Of(text);
        Vocoder.VocoderCurves? curves = null;
        if (values.Moves && timing is not null)
        {
            int bar = timing.Clocked(string.Empty).Bar;
            curves = Vocoder.VocoderCurves.Of(name => timing.Clocked(text(name)).Text, bar, rate, timing.FirstBar, Math.Max(voice.Length, carrier.Max(c => c.Length)));
        }

        // at 0 dB: the product with the gain is that of the build
        double[] units = Vocoder.Scales(voice, carrier, rate, values.Settings with { Curves = curves, GainDb = 0 }, seed);
        return new VocoderInput(values, seed, units, rate) { Again = again };
    }
}

/// <summary>The values of a vocoder, taken from its reader once: its settings, and what of them its scales depend on.</summary>
internal sealed class VocoderValues
{
    private static readonly string[] Names =
        ["bands", "low", "high", "attack", "release", "width", "sibilance", "shift", "mix", "gain", "math"];

    private readonly Dictionary<string, string> texts;

    private VocoderValues(Dictionary<string, string> texts)
    {
        this.texts = texts;
        Settings = Vocoder.Settings.Of(Text);
        string[] moving = [.. Vocoder.VocoderCurves.Ranges.Select(p => p.Name).Where(n => !StreamingEffects.Still(Text(n).Trim().Trim('"').Trim()))];
        Moves = moving.Length > 0;
        // the mix and the gain are put on the measured scale: they do not change it
        Key = string.Create(CultureInfo.InvariantCulture, $"{Settings with { Mix = 1, GainDb = 0 }}")
            + string.Concat(moving.Where(n => n is not ("mix" or "gain")).Select(n => "|" + n + "=" + Text(n)));
    }

    public Vocoder.Settings Settings { get; }

    public bool Moves { get; }

    public string Key { get; }

    public static VocoderValues Of(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new VocoderValues(Names.ToDictionary(n => n, n => text(n) ?? string.Empty, StringComparer.Ordinal));
    }

    public string Text(string name) => texts.GetValueOrDefault(name) ?? string.Empty;
}

/// <summary>
/// Measures the scales of a vocoder again for other values while it plays, one at a time next to the sound: of the values asked for during a measurement only the
/// newest are measured (a knob that is turned asks at every step). What was measured is kept.
/// </summary>
/// <param name="measure">Measures the scales for a reader of values (a pass over the whole takes).</param>
public sealed class VocoderAgain(Func<Func<string, string>, VocoderInput> measure)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, double[]> known = new(StringComparer.Ordinal);
    private (VocoderValues Values, List<Action<IReadOnlyList<double>>> Land)? next;
    private bool running;

    internal bool TryKnown(string key, out double[] units)
    {
        lock (gate)
        {
            bool there = known.TryGetValue(key, out double[]? made);
            units = made ?? [0, 0];
            return there;
        }
    }

    internal void Ask(VocoderValues values, Action<IReadOnlyList<double>> land)
    {
        double[]? made;
        lock (gate)
        {
            if (!known.TryGetValue(values.Key, out made))
            {
                if (next is { } waiting && waiting.Values.Key == values.Key) waiting.Land.Add(land);
                else next = (values, [land]);
                if (running) return;
                running = true;
            }
        }

        if (made is not null) land(made);
        else _ = Task.Run(Work);   // fire-and-forget-ok: a measurement that fails leaves the vocoder on the scales it has (Work)
    }

    private void Work()
    {
        while (true)
        {
            (VocoderValues Values, List<Action<IReadOnlyList<double>>> Land) asked;
            lock (gate)
            {
                if (next is not { } waiting)
                {
                    running = false;
                    return;
                }

                (asked, next) = (waiting, null);
            }

            try
            {
                double[] units = measure(asked.Values.Text).Units;
                lock (gate) known[asked.Values.Key] = units;
                foreach (Action<IReadOnlyList<double>> land in asked.Land) land(units);
            }
            catch (Exception e) when (e is System.IO.IOException or ObjectDisposedException or Ample.Core.Abstractions.AmpleException)
            {
                // the takes are gone (the tree is made again): the twins keep the scales they have and stay marked as not exact
            }
#pragma warning disable CA1031 // whatever it is, the next values are still measured: without this no turn of the vocoder was measured again
            catch (Exception e)
#pragma warning restore CA1031
            {
                LiveFault.Tell("A vocoder keeps the levels of the values before", e);
            }
        }
    }
}

/// <summary>The values of a vocoder that move, asked one sample at a time.</summary>
internal sealed record VocoderMotion(
    LiveCurve? Low, LiveCurve? High, LiveCurve? Width, LiveCurve? Sibilance, LiveCurve? Shift, LiveCurve? Mix, LiveCurve? Gain)
{
    public bool Retunes => Low is not null || High is not null || Width is not null || Shift is not null;

    /// <summary>The moving values of a vocoder, or null when nothing moves.</summary>
    /// <param name="text">The parameters.</param>
    /// <param name="timing">Where the take sits, or null.</param>
    /// <param name="refused">Whether a value moves in a way that is not read live: the take plays.</param>
    /// <returns>The curves, or null.</returns>
    public static VocoderMotion? Of(Func<string, string> text, StreamTiming? timing, out bool refused)
    {
        LiveCurve?[] c = new LiveCurve?[Vocoder.VocoderCurves.Ranges.Length];
        refused = false;
        for (int i = 0; i < c.Length; i++)
        {
            (string name, double min, double max) = Vocoder.VocoderCurves.Ranges[i];
            if (!StreamingEffects.Following(text(name) ?? string.Empty, timing, min, max, out c[i])) refused = true;
        }

        return refused || c.All(v => v is null) ? null : new VocoderMotion(c[0], c[1], c[2], c[3], c[4], c[5], c[6]);
    }
}
