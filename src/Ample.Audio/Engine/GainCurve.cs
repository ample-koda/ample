using Ample.Language;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// A curve (auto, lfo, env) on the <c>gain</c> of an instrument block that applies its gain as a plain number (gm, piano, bass, guitar, sampler, sequencer, midi-render): the renderer
/// runs without the curve (so its gain is the default of the template) and the curve is applied to the audio afterwards, per sample, in dB relative to that default.
/// </summary>
public static class GainCurve
{
    /// <summary>The block types whose gain follows a curve through this post step (the others, such as synth and volume, follow it themselves).</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "gm", "piano", "bass", "guitar", "sampler", "sequencer", "midi-render" };

    /// <summary>Whether the block has a curve on its gain that this step follows.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has.</returns>
    public static bool Has(BlockNode block) =>
        Types.Contains(block.Type) && block.Parameters.FirstOrDefault(p => p.Name == "gain") is { } gain && Automation.Is(gain.Value.Trim().Trim('"'));

    /// <summary>Whether the block has a curve that is followed per frame: not a fade or a control, which <see cref="CurveReader"/> does not read here.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when a live twin can follow it as the build does.</returns>
    public static bool Follows(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Has(block)) return false;
        string text = block.Parameters.First(p => p.Name == "gain").Value.Trim().Trim('"').Trim();
        return !Fades.Is(text) && !ControlBinding.Is(text);
    }

    /// <summary>The lowest and highest gain of a template and the gain the renderer plays without the line, in dB.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The range and the default.</returns>
    internal static (double Min, double Max, double DefaultDb) RangeOf(TemplateSpec template)
    {
        TemplateParameterSpec? spec = template.ParameterSpecs.GetValueOrDefault("gain");
        double defaultDb = Decibels.Hundredths(spec?.Unit is null ? "0" : template.Parameters.GetValueOrDefault("gain") ?? "0", 0) / 100.0;
        return (spec?.Min ?? -60, spec?.Max ?? 48, defaultDb);
    }

    /// <summary>The factor of a gain on a sound that has the default gain in it.</summary>
    /// <param name="db">The gain in dB.</param>
    /// <param name="defaultDb">The default gain in dB.</param>
    /// <returns>The factor.</returns>
    internal static double Factor(double db, double defaultDb) => Math.Abs(db - defaultDb) < 1e-12 ? 1 : DeterministicMath.Exp10((db - defaultDb) / 20);

    /// <summary>
    /// A curve that holds one value over the whole range is that value: the block gets it as a plain number, so the renderer plays exactly the samples of the fixed
    /// value (the post step would scale the default render and round differently). Twin: web/lib/gain-curve.mjs.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <param name="samplesPerBar">Samples in a bar.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="firstBar">The first bar of the range.</param>
    /// <param name="length">The samples of the range.</param>
    /// <returns>The block with the number, or the block itself when its gain is not a flat curve.</returns>
    public static BlockNode Settle(BlockNode block, TemplateSpec template, int samplesPerBar, int rate, int firstBar, int length)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        if (!Has(block)) return block;
        Parameter gain = block.Parameters.First(p => p.Name == "gain");
        TemplateParameterSpec? spec = template.ParameterSpecs.GetValueOrDefault("gain");
        double[]? db = CurveReader.PerSample(gain.Value, samplesPerBar, rate, firstBar, Math.Max(1, length), spec?.Min ?? -60, spec?.Max ?? 48);
        if (db is null || db.Any(v => v != db[0])) return block;
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Select(p => p.Name == "gain" ? p with { Value = db[0].ToString("R", System.Globalization.CultureInfo.InvariantCulture) } : p));
        return copy;
    }

    /// <summary>The block without its gain line, so that the renderer plays at the default of the template.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The copy.</returns>
    public static BlockNode Without(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Where(p => p.Name != "gain"));
        return copy;
    }

    /// <summary>Applies the curve of the gain of <paramref name="original"/> to the audio outputs (the other outputs stay as they are).</summary>
    /// <param name="outputs">What the renderer made without the curve.</param>
    /// <param name="r">The request (its block is the original one).</param>
    /// <param name="original">The block with the curve.</param>
    /// <returns>The outputs.</returns>
    public static IReadOnlyList<RenderOutput> Apply(IReadOnlyList<RenderOutput> outputs, RenderRequest r, BlockNode original)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(original);
        string text = original.Parameters.First(p => p.Name == "gain").Value;
        (double min, double max, double defaultDb) = RangeOf(r.Template);
        HashSet<string> audioRoles = [.. r.Template.Outputs.Where(p => p.Type == "audio").Select(p => p.Name)];
        List<RenderOutput> result = [];
        foreach (RenderOutput output in outputs)
        {
            if (!audioRoles.Contains(output.Role))
            {
                result.Add(output);
                continue;
            }

            bool stereo = ChannelAudio.IsStereo(output.Data);
            (StereoBuffer channels, int rate) = ChannelAudio.Decode(output.Data);
            int length = channels.Left.Length;
            double[]? db = CurveReader.PerSample(text, r.SamplesPerBar, rate, r.FirstBar, length, min, max);
            if (db is null)
            {
                result.Add(output);
                continue;
            }

            if (FloatTake.Is(output.Data))
            {
                // a float take (ample 2) stays float: the same factor, no rounding
                (float[] fl, float[] fr, bool floatStereo, int floatRate) = FloatTake.Decode(output.Data);
                float[] sl = ScaleFloat(fl, db, defaultDb), sr = floatStereo ? ScaleFloat(fr, db, defaultDb) : sl;
                result.Add(output with { Data = FloatTake.Encode(sl, floatStereo ? sr : null, floatRate) });
                continue;
            }

            short[] left = Scale(channels.Left, db, defaultDb), right = stereo ? Scale(channels.Right, db, defaultDb) : left;
            byte[] data = stereo ? StereoWav.Encode(new StereoBuffer(left, right), rate) : Wav.Encode(left, rate);
            result.Add(output with { Data = data });
        }

        return result;
    }

    private static float[] ScaleFloat(float[] samples, double[] db, double defaultDb)
    {
        float[] scaled = new float[samples.Length];
        double lastDb = double.NaN, factor = 1;
        for (int i = 0; i < samples.Length; i++)
        {
            double now = db[Math.Min(i, db.Length - 1)];
            if (now != lastDb)
            {
                lastDb = now;
                factor = Factor(now, defaultDb);
            }

            scaled[i] = (float)(samples[i] * factor);
        }

        return scaled;
    }

    private static short[] Scale(short[] samples, double[] db, double defaultDb)
    {
        short[] scaled = new short[samples.Length];
        double lastDb = double.NaN, factor = 1;
        for (int i = 0; i < samples.Length; i++)
        {
            double now = db[Math.Min(i, db.Length - 1)];
            if (now != lastDb)
            {
                lastDb = now;
                factor = Factor(now, defaultDb);
            }

            scaled[i] = (short)Math.Clamp(Math.Round(samples[i] * factor, MidpointRounding.ToEven), short.MinValue, short.MaxValue);
        }

        return scaled;
    }
}
