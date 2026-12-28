using System.Numerics;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>Convolution reverb: the sound is convolved with an impulse response (a WAV file of the project), so a real room, plate or street can be put around it.</summary>
internal sealed class ConvolutionRenderer : ExtraEffect
{
    public override string BlockType => "convolution";

    public override string Version => "2";

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        ConvolutionImpulse impulse = ConvolutionImpulse.Load(r.ProjectRoot, r.Block, r.AmpleRoot, name => Text(r, name), rate, SampleMath.Of(r), ProjectFileWhere.Of(r), cancellationToken);
        if (impulse.Passes)
        {
            return Out(Encode(left, right, rate, stereo));
        }

        // a curve on mix (percent) or level (dB) blends per sample; the impulse stays the one made from the block
        double[]? mixCurve = CurveReader.PerSample(Text(r, "mix"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0, 100);
        double[]? levelCurve = CurveReader.PerSample(Text(r, "level"), r.SamplesPerBar, rate, r.FirstBar, left.Length, -24, 12);
        short[] l = ConvolveAndBlend(left, impulse, cancellationToken, mixCurve, levelCurve);
        short[] rr = stereo ? ConvolveAndBlend(right, impulse, cancellationToken, mixCurve, levelCurve) : l;
        return Out(Encode(l, rr, rate, stereo));
    }

    protected override bool HasFloatPath => true;

    /// <inheritdoc />
    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        (double[] left, double[] right, int rate, bool stereo) = ScaledInput(r);
        ConvolutionImpulse impulse = ConvolutionImpulse.Load(r.ProjectRoot, r.Block, r.AmpleRoot, name => Text(r, name), rate, SampleMath.Of(r), ProjectFileWhere.Of(r), cancellationToken);
        if (impulse.Passes)
        {
            return Out(EncodeScaled(left, right, rate, stereo));
        }

        double[]? mixCurve = CurveReader.PerSample(Text(r, "mix"), r.SamplesPerBar, rate, r.FirstBar, left.Length, 0, 100);
        double[]? levelCurve = CurveReader.PerSample(Text(r, "level"), r.SamplesPerBar, rate, r.FirstBar, left.Length, -24, 12);
        double[] l = ConvolveAndBlendFloat(left, impulse, mixCurve, levelCurve, cancellationToken);
        double[] rr = stereo ? ConvolveAndBlendFloat(right, impulse, mixCurve, levelCurve, cancellationToken) : l;
        return Out(EncodeScaled(l, rr, rate, stereo));
    }

    // the same convolution and blend in double at the 16-bit scale: nothing is rounded or clipped; the blend is written over the dry input, which is
    // read only at the same position before
    private static double[] ConvolveAndBlendFloat(double[] dry, ConvolutionImpulse impulse, double[]? mixCurve, double[]? levelCurve, CancellationToken token)
    {
        double[] wet = ScratchPool.Rent<double>(dry.Length, clear: true);
        try
        {
            Convolve(dry, impulse, wet, token);
            double[] y = dry;
            for (int i = 0; i < y.Length; i++)
            {
                int w = i - impulse.Predelay;
                bool has = w >= 0 && w < dry.Length;
                double mix = mixCurve is null ? impulse.Mix : mixCurve[i] / 100;
                double level = levelCurve is null ? impulse.Level : Dsp.DbToLinear(levelCurve[i], impulse.Maths);
                y[i] = ConvolutionImpulse.BlendD(dry[i], has, has ? wet[w] : 0, mix, level);
            }

            return y;
        }
        finally
        {
            ScratchPool.Return(wet);
        }
    }

    // the wet sound is scratch (as long as the input): it comes from the pool and goes back when the blend is done
    internal static short[] ConvolveAndBlend(short[] dry, ConvolutionImpulse impulse, CancellationToken token, double[]? mixCurve = null, double[]? levelCurve = null)
    {
        double[] wet = ScratchPool.Rent<double>(dry.Length, clear: true);
        try
        {
            Convolve(dry, impulse, wet, token);
            return Blend(dry, wet, dry.Length, impulse, mixCurve, levelCurve);
        }
        finally
        {
            ScratchPool.Return(wet);
        }
    }

    private static short[] Blend(short[] dry, double[] wet, int wetLength, ConvolutionImpulse impulse, double[]? mixCurve, double[]? levelCurve)
    {
        short[] y = new short[dry.Length];
        for (int i = 0; i < y.Length; i++)
        {
            int w = i - impulse.Predelay;
            bool has = w >= 0 && w < wetLength;
            y[i] = mixCurve is null && levelCurve is null
                ? impulse.Blend(dry[i], has, has ? wet[w] : 0)
                : ConvolutionImpulse.Blend(
                    dry[i], has, has ? wet[w] : 0, mixCurve is null ? impulse.Mix : mixCurve[i] / 100,
                    levelCurve is null ? impulse.Level : Dsp.DbToLinear(levelCurve[i], impulse.Maths));
        }

        return y;
    }

    /// <summary>Overlap-add FFT convolution; the result has the length of the input (the tail is cut at the end of the block).</summary>
    private static void Convolve(short[] x, ConvolutionImpulse impulse, double[] y, CancellationToken token) =>
        Convolve([.. x.Select(v => (double)v)], impulse, y, token);

    private static void Convolve(double[] x, ConvolutionImpulse impulse, double[] y, CancellationToken token)
    {
        int block = impulse.Block, size = block * 2;
        Complex[] buffer = new Complex[size];
        for (int start = 0; start < x.Length; start += block)
        {
            token.ThrowIfCancellationRequested();
            Array.Clear(buffer);
            int count = Math.Min(block, x.Length - start);
            for (int i = 0; i < count; i++)
            {
                buffer[i] = x[start + i];
            }

            impulse.Convolve(buffer);
            for (int i = 0; i < size && start + i < x.Length; i++)
            {
                y[start + i] += buffer[i].Real;
            }
        }
    }
}

/// <summary>
/// The impulse response of a convolution block as the engine uses it (W28): read once, cut to its length, scaled and turned into a spectrum, with the
/// block's mix, level and pre-delay. Build convolves its whole input block by block with it and the live twin convolves the same blocks as they arrive,
/// with the same two functions (<see cref="Convolve"/> per block, <see cref="Blend(int, bool, double)"/> per sample).
/// </summary>
public sealed class ConvolutionImpulse
{
    private ConvolutionImpulse(Complex[]? filter, int block, double mix, double level, int predelay, SampleMath math)
    {
        Maths = math;
        Filter = filter;
        Block = block;
        Mix = mix;
        Level = level;
        Predelay = predelay;
    }

    /// <summary>Gets the frames of one block of the overlap-add (a power of two, at least 4096; 0 for an empty response).</summary>
    public int Block { get; }

    /// <summary>Gets the share of the wet sound (0 to 1).</summary>
    public double Mix { get; }

    /// <summary>Gets the gain of the wet sound.</summary>
    public double Level { get; }

    /// <summary>Gets the frames the wet sound comes later.</summary>
    public int Predelay { get; }

    /// <summary>Gets the maths of the block (#2707): the FFTs of the response and of every block, and a level curve, follow it.</summary>
    public SampleMath Maths { get; }

    /// <summary>Gets whether the input passes unchanged (an empty response).</summary>
    public bool Passes => Filter is null;

    // the spectrum of the response (twice the block long), or null for an empty response
    private Complex[]? Filter { get; }

    /// <summary>Reads the impulse response of a block (a WAV of the project or of an installed pack) as the engine reads it.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block.</param>
    /// <param name="ampleRoot">The AMPLE folder (the installed packs).</param>
    /// <param name="text">The block's parameters as the engine reads them (the block's value, else the template default).</param>
    /// <param name="rate">The rate of the input.</param>
    /// <param name="math">The maths of the block (#2707): its level and the FFTs of the response and of every block.</param>
    /// <param name="where">Whether the AMP5350 text may name folders, and the song's folder.</param>
    /// <param name="token">Ends the decoder of a file that is no WAV.</param>
    /// <returns>The impulse.</returns>
    /// <exception cref="AmpleException">AMP5350 when the response is missing or cannot be read.</exception>
    public static ConvolutionImpulse Load(string? projectRoot, BlockNode block, string? ampleRoot, Func<string, string> text, int rate, SampleMath math, ProjectFileWhere? where = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(text);
        double Num(string name, double fallback) => ExtraEffect.NumberOf(text(name), fallback);
        string value = text("file");
        string preset = text("ir");
        string path = ImportAudioRenderer.FileOf(projectRoot, block, ampleRoot)
            ?? throw (preset is { Length: > 0 } and not "file"
                ? new AmpleException("AMP5350", $"The impulse response '{preset}' is not installed: run 'node tools/make-impulse-responses.mjs' to make the impulse-responses pack.")
                : string.IsNullOrEmpty(value)
                    ? new AmpleException("AMP5350", "The convolution block has no impulse response: choose a WAV file of the project, or one of the ready-made ones.")
                    : ProjectFileMessages.NotInProject($"The impulse response '{value}'", value, projectRoot, where));
        // the response is read and made unit energy at the build's rate; at another rate (a preview build, a live device) it is then resampled band-limited
        // and scaled, so the wet level is the build's (an impulse decimated without a filter folds its highs onto the band and gave another level per frequency)
        int readRate = rate == BuildRate ? rate : BuildRate;
        short[] impulse;
        try
        {
            impulse = SampleSet.ReadWav(AudioFile.ReadWav(path, token), readRate);
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The impulse response '{value}' cannot be used: {ex.Message}");
        }

        int maxLength = (int)(Math.Clamp(Num("length", 3), 0.05, 20) * readRate);
        double[] ir = Dsp.ToDouble(impulse.Length > maxLength ? impulse[..maxLength] : impulse);
        if (ir.Length == 0)
        {
            return new ConvolutionImpulse(null, 0, 0, 0, 0, math);
        }

        for (int i = 0; i < ir.Length; i++)
        {
            ir[i] /= 32768;   // the response on a scale of -1 to +1
        }

        if (text("normalize") != "off")
        {
            double energy = Math.Sqrt(ir.Sum(v => v * v));
            if (energy > 0)
            {
                for (int i = 0; i < ir.Length; i++)
                {
                    ir[i] /= energy;   // unit energy: a response of any size or length gives about the same wet level
                }
            }
        }

        if (readRate != rate)
        {
            ir = AtRate(ir, readRate, rate);
        }

        double mix = Math.Clamp(Num("mix", 30), 0, 100) / 100;
        double level = Dsp.DbToLinear(Num("level", 0), math);
        int pre = (int)(Math.Clamp(Num("predelay", 0), 0, 500) * rate / 1000);
        return Of(ir, mix, level, pre, math);
    }

    /// <summary>The rate the build makes every take at (BuildEngine.Clock); the response is made unit energy at this rate.</summary>
    internal const int BuildRate = 44100;

    /// <summary>
    /// A response made at <paramref name="from"/> as a response at <paramref name="to"/> with the same gain at every frequency both rates hold: a
    /// Blackman-windowed sinc (32 zero crossings each side of the lower rate), scaled by from / to because a filter's gain is a sum over its samples.
    /// </summary>
    /// <param name="ir">The response at <paramref name="from"/>.</param>
    /// <param name="from">Its rate.</param>
    /// <param name="to">The rate it is wanted at.</param>
    /// <returns>The response at <paramref name="to"/>.</returns>
    /// <remarks>
    /// Polyphase: with from / to reduced to down / up, output sample i sits at phase (i * down) mod up between two input samples, so there are only up
    /// different sets of taps. They are made once (one set for 44100 to 22050, 160 for 44100 to 48000), and each output sample is then a plain dot product.
    /// A ratio with more than <see cref="MostPhases"/> phases uses <see cref="AtRateDirect"/>, which works the taps out per sample.
    /// </remarks>
    internal static double[] AtRate(double[] ir, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(ir);
        int common = (int)System.Numerics.BigInteger.GreatestCommonDivisor(from, to);
        int up = to / common, down = from / common;
        if (up > MostPhases)
        {
            return AtRateDirect(ir, from, to);
        }

        double cutoff = Math.Min(1.0, (double)to / from), reach = Crossings / cutoff, gain = (double)from / to;
        int[] first = new int[up];
        double[][] taps = new double[up][];
        for (int phase = 0; phase < up; phase++)
        {
            double fraction = (double)phase / up;
            int low = (int)Math.Ceiling(fraction - reach), high = (int)Math.Floor(fraction + reach);
            first[phase] = low;
            taps[phase] = new double[high - low + 1];
            for (int j = low; j <= high; j++)
            {
                taps[phase][j - low] = Tap(j - fraction, cutoff, reach) * gain;
            }
        }

        double[] output = new double[Math.Max(1, (int)((long)ir.Length * to / from))];
        for (int i = 0; i < output.Length; i++)
        {
            long position = (long)i * down;
            int centre = (int)(position / up), phase = (int)(position % up);
            double[] weights = taps[phase];
            int start = centre + first[phase];
            int low = Math.Max(0, start), high = Math.Min(ir.Length - 1, start + weights.Length - 1);
            double sum = 0;
            for (int k = low; k <= high; k++)
            {
                sum += ir[k] * weights[k - start];
            }

            output[i] = sum;
        }

        return output;
    }

    /// <summary>The most phases <see cref="AtRate"/> makes a table for.</summary>
    internal const int MostPhases = 4096;

    private const int Crossings = 32;

    // one tap of the Blackman-windowed sinc, t samples of the input from the output sample
    private static double Tap(double t, double cutoff, double reach)
    {
        double u = Math.PI * cutoff * t, w = Math.PI * t / reach;
        double sinc = t == 0 ? 1 : EngineMath.Sin(u) / u;
        double window = 0.42 + (0.5 * EngineMath.Cos(w)) + (0.08 * EngineMath.Cos(2 * w));
        return cutoff * sinc * window;
    }

    /// <summary>The same resampling as <see cref="AtRate"/>, with the taps worked out per output sample (a ratio with very many phases, and the tests).</summary>
    /// <param name="ir">The response at <paramref name="from"/>.</param>
    /// <param name="from">Its rate.</param>
    /// <param name="to">The rate it is wanted at.</param>
    /// <returns>The response at <paramref name="to"/>.</returns>
    internal static double[] AtRateDirect(double[] ir, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(ir);
        double step = (double)from / to, cutoff = Math.Min(1.0, (double)to / from), reach = Crossings / cutoff, gain = (double)from / to;
        double[] output = new double[Math.Max(1, (int)((long)ir.Length * to / from))];
        for (int i = 0; i < output.Length; i++)
        {
            double centre = i * step, sum = 0;
            int low = Math.Max(0, (int)Math.Ceiling(centre - reach)), high = Math.Min(ir.Length - 1, (int)Math.Floor(centre + reach));
            for (int k = low; k <= high; k++)
            {
                sum += ir[k] * Tap(k - centre, cutoff, reach);
            }

            output[i] = sum * gain;
        }

        return output;
    }

    /// <summary>The impulse of a response that is already scaled (Load, and a test that has no file).</summary>
    /// <param name="ir">The response, on a scale of -1 to +1.</param>
    /// <param name="mix">The share of the wet sound.</param>
    /// <param name="level">The gain of the wet sound.</param>
    /// <param name="pre">The pre-delay in frames.</param>
    /// <param name="math">The maths of the block (#2707).</param>
    /// <returns>The impulse.</returns>
    internal static ConvolutionImpulse Of(double[] ir, double mix, double level, int pre, SampleMath math)
    {
        if (ir.Length == 0) return new ConvolutionImpulse(null, 0, 0, 0, 0, math);
        int frames = Dsp.NextPow2(Math.Max(ir.Length, 4096));
        Complex[] filter = new Complex[frames * 2];   // the impulse spectrum is the same for both channels
        for (int i = 0; i < ir.Length; i++)
        {
            filter[i] = ir[i];
        }

        Dsp.Fft(filter, false, math);
        return new ConvolutionImpulse(filter, frames, mix, level, pre, math);
    }

    /// <summary>
    /// The response in time, one block long, read back from the spectrum (Z98: the partitioned live convolution cuts it into short pieces). Made off the
    /// audio thread, once per live block.
    /// </summary>
    /// <returns>The response (its first <see cref="Block"/> samples; the rest of the spectrum's length is zero).</returns>
    internal double[] Response()
    {
        Complex[] copy = [.. Filter!];
        Dsp.Fft(copy, true, Maths);
        double[] ir = new double[Block];
        for (int i = 0; i < ir.Length; i++) ir[i] = copy[i].Real;
        return ir;
    }

    /// <summary>Convolves one block in place: its samples in the first half (the rest zero) become its response, twice the block long.</summary>
    /// <param name="buffer">The block, twice the block long.</param>
    internal void Convolve(Complex[] buffer)
    {
        Complex[] filter = Filter!;
        Dsp.Fft(buffer, false, Maths);
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] *= filter[i];
        }

        Dsp.Fft(buffer, true, Maths);
    }

    /// <summary>One sample out: the dry sample and the wet one (the overlapping block responses at the pre-delayed frame) blended and rounded.</summary>
    /// <param name="dry">The dry sample.</param>
    /// <param name="hasWet">Whether there is a wet sample at the pre-delayed frame (before the pre-delay there is none).</param>
    /// <param name="wet">The wet sample.</param>
    /// <returns>The sample.</returns>
    internal short Blend(int dry, bool hasWet, double wet) => Blend(dry, hasWet, wet, Mix, Level);

    /// <summary>The same with the mix (0 to 1) and the level (linear) of this sample, for a curve on them.</summary>
    /// <param name="dry">The dry sample.</param>
    /// <param name="hasWet">Whether there is a wet sample.</param>
    /// <param name="wet">The wet sample.</param>
    /// <param name="mix">The share of the wet sound.</param>
    /// <param name="level">The gain of the wet sound.</param>
    /// <returns>The sample.</returns>
    internal static double BlendD(double dry, bool hasWet, double wet, double mix, double level) => (dry * (1 - mix)) + ((hasWet ? wet * level : 0) * mix);

    internal static short Blend(int dry, bool hasWet, double wet, double mix, double level)
    {
        double wetSample = hasWet ? wet * level : 0;
        return FixedAudio.Clip((long)Math.Round((dry * (1 - mix)) + (wetSample * mix)));
    }
}
