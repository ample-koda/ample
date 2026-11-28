using System.Numerics;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>Convolution reverb: the sound is convolved with an impulse response (a WAV file of the project), so a real room, plate or street can be put around it.</summary>
internal sealed class ConvolutionRenderer : ExtraEffect
{
    public override string BlockType => "convolution";

    public override string Version => "1";

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        (short[] left, short[] right, int rate, bool stereo) = Input(r);
        ConvolutionImpulse impulse = ConvolutionImpulse.Load(r.ProjectRoot, r.Block, r.AmpleRoot, name => Text(r, name), rate);
        if (impulse.Passes)
        {
            return Out(Encode(left, right, rate, stereo));
        }

        short[] l = ConvolveAndBlend(left, impulse, cancellationToken);
        short[] rr = stereo ? ConvolveAndBlend(right, impulse, cancellationToken) : l;
        return Out(Encode(l, rr, rate, stereo));
    }

    // the wet sound is scratch (as long as the input): it comes from the pool and goes back when the blend is done
    internal static short[] ConvolveAndBlend(short[] dry, ConvolutionImpulse impulse, CancellationToken token)
    {
        double[] wet = ScratchPool.Rent<double>(dry.Length, clear: true);
        try
        {
            Convolve(dry, impulse, wet, token);
            return Blend(dry, wet, dry.Length, impulse);
        }
        finally
        {
            ScratchPool.Return(wet);
        }
    }

    private static short[] Blend(short[] dry, double[] wet, int wetLength, ConvolutionImpulse impulse)
    {
        short[] y = new short[dry.Length];
        for (int i = 0; i < y.Length; i++)
        {
            int w = i - impulse.Predelay;
            bool has = w >= 0 && w < wetLength;
            y[i] = impulse.Blend(dry[i], has, has ? wet[w] : 0);
        }

        return y;
    }

    /// <summary>Overlap-add FFT convolution; the result has the length of the input (the tail is cut at the end of the block).</summary>
    private static void Convolve(short[] x, ConvolutionImpulse impulse, double[] y, CancellationToken token)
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
/// with the same two functions (<see cref="Convolve"/> per block, <see cref="Blend"/> per sample).
/// </summary>
public sealed class ConvolutionImpulse
{
    private ConvolutionImpulse(Complex[]? filter, int block, double mix, double level, int predelay)
    {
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
    /// <returns>The impulse.</returns>
    /// <exception cref="AmpleException">AMP5350 when the response is missing or cannot be read.</exception>
    public static ConvolutionImpulse Load(string? projectRoot, BlockNode block, string? ampleRoot, Func<string, string> text, int rate)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(text);
        double Num(string name, double fallback) => ExtraEffect.NumberOf(text(name), fallback);
        string value = text("file");
        string preset = text("ir");
        string path = ImportAudioRenderer.FileOf(projectRoot, block, ampleRoot)
            ?? throw new AmpleException("AMP5350", preset is { Length: > 0 } and not "file"
                ? $"The impulse response '{preset}' is not installed: run 'node tools/make-impulse-responses.mjs' to make the impulse-responses pack."
                : string.IsNullOrEmpty(value) ? "The convolution block has no impulse response: choose a WAV file of the project, or one of the ready-made ones." : $"The impulse response '{value}' is not in the project.");
        short[] impulse;
        try
        {
            impulse = SampleSet.ReadWav(AudioFile.ReadWav(path), rate);
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The impulse response '{value}' cannot be used: {ex.Message}");
        }

        int maxLength = (int)(Math.Clamp(Num("length", 3), 0.05, 20) * rate);
        double[] ir = Dsp.ToDouble(impulse.Length > maxLength ? impulse[..maxLength] : impulse);
        if (ir.Length == 0)
        {
            return new ConvolutionImpulse(null, 0, 0, 0, 0);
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

        double mix = Math.Clamp(Num("mix", 30), 0, 100) / 100;
        double level = Dsp.DbToLinear(Num("level", 0));
        int pre = (int)(Math.Clamp(Num("predelay", 0), 0, 500) * rate / 1000);
        return Of(ir, mix, level, pre);
    }

    /// <summary>The impulse of a response that is already scaled (Load, and a test that has no file).</summary>
    /// <param name="ir">The response, on a scale of -1 to +1.</param>
    /// <param name="mix">The share of the wet sound.</param>
    /// <param name="level">The gain of the wet sound.</param>
    /// <param name="pre">The pre-delay in frames.</param>
    /// <returns>The impulse.</returns>
    internal static ConvolutionImpulse Of(double[] ir, double mix, double level, int pre)
    {
        if (ir.Length == 0) return new ConvolutionImpulse(null, 0, 0, 0, 0);
        int frames = Dsp.NextPow2(Math.Max(ir.Length, 4096));
        Complex[] filter = new Complex[frames * 2];   // the impulse spectrum is the same for both channels
        for (int i = 0; i < ir.Length; i++)
        {
            filter[i] = ir[i];
        }

        Dsp.Fft(filter, false);
        return new ConvolutionImpulse(filter, frames, mix, level, pre);
    }

    /// <summary>
    /// The response in time, one block long, read back from the spectrum (Z98: the partitioned live convolution cuts it into short pieces). Made off the
    /// audio thread, once per live block.
    /// </summary>
    /// <returns>The response (its first <see cref="Block"/> samples; the rest of the spectrum's length is zero).</returns>
    internal double[] Response()
    {
        Complex[] copy = [.. Filter!];
        Dsp.Fft(copy, true);
        double[] ir = new double[Block];
        for (int i = 0; i < ir.Length; i++) ir[i] = copy[i].Real;
        return ir;
    }

    /// <summary>Convolves one block in place: its samples in the first half (the rest zero) become its response, twice the block long.</summary>
    /// <param name="buffer">The block, twice the block long.</param>
    internal void Convolve(Complex[] buffer)
    {
        Complex[] filter = Filter!;
        Dsp.Fft(buffer, false);
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] *= filter[i];
        }

        Dsp.Fft(buffer, true);
    }

    /// <summary>One sample out: the dry sample and the wet one (the overlapping block responses at the pre-delayed frame) blended and rounded.</summary>
    /// <param name="dry">The dry sample.</param>
    /// <param name="hasWet">Whether there is a wet sample at the pre-delayed frame (before the pre-delay there is none).</param>
    /// <param name="wet">The wet sample.</param>
    /// <returns>The sample.</returns>
    internal short Blend(int dry, bool hasWet, double wet)
    {
        double wetSample = hasWet ? wet * Level : 0;
        return FixedAudio.Clip((long)Math.Round((dry * (1 - Mix)) + (wetSample * Mix)));
    }
}
