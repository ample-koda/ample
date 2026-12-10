using System.Buffers.Binary;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>Gain and channel control for audio and materialized render recipes.</summary>
internal sealed class VolumeRenderer : IBlockRenderer
{
    public string BlockType => "volume";
    public string Id => "builtin.volume";
    public string Version => "7";   // 6: ample 2 kept float; 7: float only with takes float

    /// <summary>
    /// The Q15 gain per sample of a gain written as a curve (auto, lfo, env, a fade, a control), or null for a plain number: the gains of the points joined by
    /// straight lines, a fade as its amount. One rule for the gain of a volume and of a bus.
    /// </summary>
    internal static int[]? GainsOf(string text, RenderRequest request, int length) =>
        !Automation.Is(text) ? null
            : Fades.Is(text) ? Fades.Amount(Fades.Parse(text), request.SampleRate, request.SamplesPerBar, request.FirstBar, length)
            : Automation.CurveAt(Automation.ParseSamples(text, request.SamplesPerBar, request.SampleRate, 100), request.FirstBar, request.SamplesPerBar, length,
                FixedAudio.GainFromCentiDb);

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        byte[] input = request.Inputs.TryGetValue("in", out byte[]? connected) ? connected : Wav.Encode(new short[request.BarCount * request.SamplesPerBar], request.SampleRate, cancellationToken);
        string Value(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        bool floats = FloatTake.Makes(BlockType, false, request.FloatTakes);
        (float[] floatLeft, float[] floatRight, _, _) = floats ? FloatTake.Decode(input) : default;
        (StereoBuffer channels, int rate) = floats ? (new StereoBuffer(new short[floatLeft.Length], new short[floatLeft.Length]), request.SampleRate) : ChannelAudio.Decode(input);
        if (floats) floatRight = floatRight == floatLeft ? (float[])floatLeft.Clone() : floatRight;
        bool bypass = Value("enabled") == "off";
        // the gain can be automated: auto(bar:dB, ...) gives one gain per sample
        int[]? curve = bypass ? null : GainsOf(Value("gain"), request, channels.Length);
        int gain = bypass || curve is not null ? 32768 : FixedAudio.GainFromCentiDb(Decibels.Hundredths(Value("gain"), 0));
        // the fader (a knob 0..100 %, linear or nectar) times the gain; a fixed fader is multiplied once, a moving one per sample
        Fader? fader = bypass ? null : Fader.Of(Value("fader"), Value("fader-curve"), request.SamplesPerBar, request.SampleRate);
        if (fader?.Fixed is int still)
        {
            if (curve is null) gain = (int)((long)gain * still / 32768);
            else for (int i = 0; i < curve.Length; i++) curve[i] = (int)((long)curve[i] * still / 32768);
            fader = null;
        }

        long origin = (long)(request.FirstBar - 1) * request.SamplesPerBar;
        // the master gain and the channel gain are multiplied once, not per sample
        int leftBase = bypass ? 32768 : FixedAudio.GainFromCentiDb(Decibels.Hundredths(Value("left_gain"), 0));
        int rightBase = bypass ? 32768 : FixedAudio.GainFromCentiDb(Decibels.Hundredths(Value("right_gain"), 0));
        // left_gain and right_gain can be curves too (in dB, per sample)
        double[]? leftCurve = bypass ? null : CurveReader.PerSample(Value("left_gain"), request.SamplesPerBar, request.SampleRate, request.FirstBar, channels.Length, -60, 48);
        double[]? rightCurve = bypass ? null : CurveReader.PerSample(Value("right_gain"), request.SamplesPerBar, request.SampleRate, request.FirstBar, channels.Length, -60, 48);
        long leftGain = (long)gain * leftBase;
        long rightGain = (long)gain * rightBase;
        bool mono = Value("mono") == "on", left = Value("left") != "off", right = Value("right") != "off";
        for (int i = 0; i < channels.Length && !bypass; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            int l = channels.Left[i], r = channels.Right[i];
            if (curve is not null || leftCurve is not null || rightCurve is not null || fader is not null)
            {
                long master = curve is null ? gain : curve[i];
                if (fader is not null) master = master * fader.At(origin + i) / 32768;
                leftGain = master * (leftCurve is null ? leftBase : FixedAudio.GainFromCentiDb((int)Math.Round(leftCurve[i] * 100)));
                rightGain = master * (rightCurve is null ? rightBase : FixedAudio.GainFromCentiDb((int)Math.Round(rightCurve[i] * 100)));
            }

            if (floats)
            {
                // ample 2: the same Q15 gains as one factor, in double, no clip (the master rounds once)
                double fl = floatLeft[i], fr = floatRight[i];
                if (mono) fl = fr = (fl + fr) / 2;
                floatLeft[i] = left ? (float)(fl * leftGain / (32768.0 * 32768.0)) : 0f;
                floatRight[i] = right ? (float)(fr * rightGain / (32768.0 * 32768.0)) : 0f;
                continue;
            }

            if (!bypass && mono) l = r = (l + r) / 2;
            channels.Left[i] = bypass || left ? FixedAudio.Clip((long)l * leftGain / (32768L * 32768)) : (short)0;
            channels.Right[i] = bypass || right ? FixedAudio.Clip((long)r * rightGain / (32768L * 32768)) : (short)0;
        }
        if (floats)
        {
            byte[] floatMixed = FloatTake.Encode(floatLeft, floatRight, rate);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("mixed", floatMixed), new RenderOutput("left", FloatTake.Encode(floatLeft, null, rate)),
                new RenderOutput("right", FloatTake.Encode(floatRight, null, rate)), new RenderOutput("out", floatMixed), new RenderOutput("audio", floatMixed)]);
        }

        byte[] mixed = StereoWav.Encode(channels, rate);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("mixed", mixed), new RenderOutput("left", Wav.Encode(channels.Left, rate, cancellationToken)), new RenderOutput("right", Wav.Encode(channels.Right, rate, cancellationToken)), new RenderOutput("out", mixed), new RenderOutput("audio", mixed)]);
    }
}

internal static class ChannelAudio
{
    internal static bool IsStereo(ReadOnlySpan<byte> audio) => audio.Length >= 44 && BinaryPrimitives.ReadInt16LittleEndian(audio[22..]) == 2;
    internal static (StereoBuffer Buffer, int Rate) Decode(byte[] audio)
    {
        if (IsStereo(audio)) return StereoWav.Decode(audio);
        (short[] samples, int rate) = Wav.Decode(audio);
        return (StereoBuffer.FromMono(samples), rate);
    }

    // the frames Decode gives (the samples Wav.Decode gives, stereo or not), from the header only
    internal static int Frames(byte[] audio) => Wav.Frames(audio);
}
