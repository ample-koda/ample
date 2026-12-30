using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Plays a block live and builds it, for the tests that compare the two. The twin is made in the order the Studio makes it (<c>FuseChainHost.MakeEffect</c>):
/// a block that is measured first gets its measurement, then the exact twin, then an approximation.
/// </summary>
internal static class LiveTwinRig
{
    public const int Rate = 44100;

    /// <summary>A sound and, for a block that listens to a second one, that other sound.</summary>
    internal sealed record Sound(float[] Left, float[] Right, float[]? KeyLeft = null, float[]? KeyRight = null)
    {
        public int Frames => Left.Length;
    }

    /// <summary>Where a block sits: the song's version, its take mode and its bars.</summary>
    internal sealed record Place(int Version, bool Floats, int Bar, int Bars, int FirstBar = 1)
    {
        public StreamTiming Timing => new(FirstBar, Bar, Rate, Rate, 4, Version, Floats, Floats);
    }

    /// <summary>The values as the readers of the program give them (FuseParameters, StreamingBlockFacts).</summary>
    public static Func<string, string> Reader(BlockNode block, int version) => name =>
        name == "curves" && RoomCurves.Types.Contains(block.Type) ? RoomCurves.WordOf(block, version)
        : name == "oversample" && block.Type == "distortion" ? DistortionVersions.OversampleOf(block, version)
        : name == "model" && block.Type == "filter" ? FilterVersions.ModelOf(block)
        : name == "math" ? MathReading.WordOf(block, version)
        : CompressorKnee.NotWritten(block, name) ? string.Empty
        : block.Parameters.LastOrDefault(p => p.Name == name) is { } own ? UnitValues.Of(block.Type, name, own.Value.Trim().Trim('"'))
        : StreamingEffects.PresetText(block, name) ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    /// <summary>The block as the build renders it.</summary>
    public static async Task<(float[] Left, float[] Right)> BuildAsync(BlockNode block, Place at, Sound sound)
    {
        TemplateSpec spec = EngineRig.Spec.Templates[block.Type];
        string? second = sound.KeyLeft is null ? null : StreamingEffects.SecondInput(block.Type);
        string first = spec.Inputs.First(p => p.Type == "audio" && p.Name != second).Name;
        Dictionary<string, byte[]> inputs = new() { [first] = Take(sound.Left, sound.Right, at.Floats) };
        if (second is not null) inputs[second] = Take(sound.KeyLeft!, sound.KeyRight!, at.Floats);
        RenderRequest request = new(block, spec, Rate, at.Bar, at.FirstBar, at.Bars, new HashSet<int>(Enumerable.Range(at.FirstBar, at.Bars)), inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = at.Version,
            FloatTakes = at.Floats,
            FloatAll = at.Floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        (float[] left, float[] right, _, _) = FloatTake.Decode((outputs.FirstOrDefault(o => o.Role is "audio" or "out" or "master") ?? outputs[0]).Data);
        return (left, right);
    }

    /// <summary>The live form of the block, or null when it plays its take.</summary>
    public static IStreamingEffect? Twin(BlockNode block, Place at, Sound sound)
    {
        Func<string, string> text = Reader(block, at.Version);
        bool keyed = sound.KeyLeft is not null && StreamingEffects.SecondInput(block.Type) is not null;
        if (StreamingEffects.Measured(block.Type))
        {
            return StreamingEffects.MeasuredReason(block.Type, text, keyed, Rate) is null ? Measured(block, text, at, sound) : null;
        }

        EffectSections? sections = block.Sections.Count == 0 ? null : new EffectSections(block.Sections, EngineRig.Spec.Templates[block.Type].Sections);
        return StreamingEffects.Create(block.Type, text, Rate, 2, timing: at.Timing, keyed: keyed, sections: sections)
            ?? StreamingEffects.Create(block.Type, text, Rate, 2, timing: at.Timing, keyed: keyed, approximate: true, sections: sections)
            ?? StreamingEffects.PulseApproximation(block.Type, text, Rate, 2, at.Timing);
    }

    private static IStreamingEffect? Measured(BlockNode block, Func<string, string> text, Place at, Sound sound)
    {
        float[][] input = [sound.Left, sound.Right];
        switch (block.Type)
        {
            case "normalize":
                SampleMath math = SampleMath.Of(text);
                return StreamingEffects.Normalize(
                    text, at.Floats ? StreamingEffects.Analyse(input, Rate, math, text) : StreamingEffects.Analyse(Steps(input), Rate, math, text), 2, at.Timing);
            case "denoise":
                return StreamingEffects.Denoise(text, at.Floats ? new DenoiseInput(input, Rate) : new DenoiseInput(Steps(input), Rate), 2, at.Timing);
            case "vocoder":
                float[][] voice = [sound.KeyLeft!, sound.KeyRight!];
                VocoderInput measured = at.Floats
                    ? VocoderInput.Measure(voice, input, Rate, text, 0, at.Timing)
                    : VocoderInput.Measure(Steps(voice), Steps(input), Rate, text, 0, at.Timing);
                return StreamingEffects.Vocoder(text, measured, 2, at.Timing);
            case "convolution":
                ConvolutionImpulse impulse = ConvolutionImpulse.Load(FloatEveryEffectTests.ProjectFolder.Value, block, null, text, Rate, SampleMath.Of(text));
                return StreamingEffects.Convolution(text, impulse, 2, at.Timing, worker: false);
            default:
                throw new InvalidOperationException(block.Type + " is measured by the host and this rig does not know how: add it here");
        }
    }

    /// <summary>
    /// Plays the frames from..to of the sound in buffers of the given sizes in turn. The answer of the twin for frame i lies at i + its look-ahead; what falls past
    /// the arrays is dropped, and the sound is silent behind its end.
    /// </summary>
    public static void Play(IStreamingEffect twin, bool floats, Sound sound, long from, long to, int[] sizes, float[] outLeft, float[] outRight)
    {
        if (twin is IKeyedStreamingEffect listens && sound.KeyLeft is not null) listens.KeyFrames = sound.Frames;
        bool asFloat = floats && twin is IFloatStreamingEffect f && f.TakesFloat(true);
        int turn = 0;
        for (long at = from; at < to;)
        {
            int n = (int)Math.Min(sizes[turn++ % sizes.Length], to - at);
            float[] main = Stereo(sound.Left, sound.Right, at, n);
            float[]? key = sound.KeyLeft is null || twin is not IKeyedStreamingEffect ? null : Stereo(sound.KeyLeft, sound.KeyRight!, at, n);
            if (asFloat)
            {
                if (key is null) ((IFloatStreamingEffect)twin).ProcessFloat(main, n, at);
                else ((IFloatKeyedStreamingEffect)twin).ProcessFloat(main, key, n, at);
            }
            else
            {
                int[] steps = Whole(main);
                if (key is null) twin.Process(steps, n, at);
                else ((IKeyedStreamingEffect)twin).Process(steps, Whole(key), n, at);
                main = [.. steps.Select(v => Math.Clamp(v, short.MinValue, short.MaxValue) / 32768f)];
            }

            for (int i = 0; i < n && at + i < outLeft.Length; i++) (outLeft[at + i], outRight[at + i]) = (main[2 * i], main[(2 * i) + 1]);
            at += n;
        }
    }

    /// <summary>The first frame from <paramref name="from"/> on where the live sound is not the build, bit for bit, or null.</summary>
    public static string? Differs((float[] Left, float[] Right) built, float[] left, float[] right, long from, int late)
    {
        for (long i = from; i + late < left.Length && i < built.Left.Length; i++)
        {
            if (Same(built.Left[i], left[i + late]) && Same(built.Right[i], right[i + late])) continue;
            return FormattableString.Invariant($"frame {i}: build {built.Left[i]:R} {built.Right[i]:R}, live {left[i + late]:R} {right[i + late]:R}");
        }

        return null;
    }

    /// <summary>The largest distance between the build and the live sound from a frame on.</summary>
    public static double Worst((float[] Left, float[] Right) built, float[] left, float[] right, long from, int late)
    {
        double worst = 0;
        for (long i = from; i + late < left.Length && i < built.Left.Length; i++)
        {
            worst = Math.Max(worst, Math.Max(Math.Abs((double)built.Left[i] - left[i + late]), Math.Abs((double)built.Right[i] - right[i + late])));
        }

        return worst;
    }

    private static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static float[] Stereo(float[] left, float[] right, long at, int frames)
    {
        float[] both = new float[frames * 2];
        for (int i = 0; i < frames && at + i < left.Length; i++) (both[2 * i], both[(2 * i) + 1]) = (left[at + i], right[at + i]);
        return both;
    }

    private static int[] Whole(float[] sound) => [.. sound.Select(v => (int)Math.Clamp(Math.Round(v * 32768.0), short.MinValue, short.MaxValue))];

    private static short[][] Steps(float[][] sound) => [.. sound.Select(c => Whole(c).Select(v => (short)v).ToArray())];

    private static byte[] Take(float[] left, float[] right, bool floats)
    {
        if (floats) return FloatTake.Encode(left, right, Rate);
        short[][] steps = Steps([left, right]);
        return StereoWav.Encode(new StereoBuffer(steps[0], steps[1]), Rate);
    }
}
