using System.Globalization;
using Ample.Audio.Mutable;
using Ample.Audio.Mutable.Elements;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The modal block: Mutable Instruments Elements (MIT, Emilie Gillet) played by notes. The module runs at its own 32 kHz in blocks of 16 samples
/// (the gates, notes and knobs move once per block, as in the module) and a windowed-sinc resampler takes it to the take's rate. The note is the
/// module's pitch, the velocity its strength (the accent), the length of the note its gate. Left is the module's left output (with the raw exciter
/// when space is below 10 %), right its right output. The defaults are the patch the module starts with (Part::Init).
/// </summary>
internal sealed class ModalRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "modal";

    private const int MaxVoices = 8;

    /// <summary>Gets the number of samples at 32 kHz a voice must be quiet, after its gate, before it stops being computed (a frozen state that
    /// cannot be heard; it keeps the slowly decaying filters out of the denormal range).</summary>
    internal const int SleepBlocks = 2000;

    public string BlockType => Type;

    public string Id => "builtin.modal";

    public string Version => "3";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (Text("enabled") != "off")
        {
            Knobs knobs = Knobs.Of(Text);
            (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
            float[] l = new float[length], rr = new float[length];
            ulong seed = r.Seed;
            int moduleLength = ModuleLength(length, r.SampleRate);
            float[]? Input(string name)
            {
                if (!r.Inputs.TryGetValue(name, out byte[]? bytes)) return null;
                (StereoBuffer audio, int rate) = ChannelAudio.Decode(bytes);
                bool stereo = ChannelAudio.IsStereo(bytes);
                float[] mono = new float[audio.Left.Length];
                for (int i = 0; i < mono.Length; i++) mono[i] = (stereo ? (audio.Left[i] + audio.Right[i]) * 0.5f : audio.Left[i]) / 32768.0f;
                return ToModuleRate(mono, rate, moduleLength, cancellationToken);
            }

            ModuleInputs inputs = new(Input("blow-in"), Input("strike-in"), Input("fm-in"));
            Render(knobs, [.. notes.Select(n => new Note(n.Start, n.Held, n.Pitch + (n.Fine / 100.0f), n.Velocity))], r.SampleRate, seed, l, rr,
                inputs, cancellationToken);
            double gain = OutputGain(Text);
            if (FloatTake.Makes(Type, false, r.FloatMode)) return ValueTask.FromResult(InstrumentFloat.Out(l, rr, gain, r.SampleRate));
            for (int i = 0; i < length; i++)
            {
                left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                right[i] = FixedAudio.Clip((int)Math.Round(rr[i] * gain, MidpointRounding.AwayFromZero));
            }
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>Takes an input (mono, at <paramref name="rate"/>) to the module's 32 kHz, <paramref name="moduleLength"/> samples long.</summary>
    internal static float[] ToModuleRate(float[] mono, int rate, int moduleLength, CancellationToken token = default)
    {
        float[] module = new float[moduleLength];
        MutableResampler.Resample(mono, rate, module, (int)ElementsPart.SampleRate, token);
        return module;
    }

    /// <summary>A note: start and held length in samples of the take, MIDI pitch (with cents), velocity 1-127.</summary>
    internal readonly record struct Note(long Start, long Held, float Pitch, int Velocity);

    /// <summary>The external inputs at 32 kHz, as long as the module's render, or null when not connected: blow, strike (audio) and FM (a control).</summary>
    internal sealed record ModuleInputs(float[]? Blow, float[]? Strike, float[]? Fm)
    {
        public static ModuleInputs None { get; } = new(null, null, null);
    }

    /// <summary>The knobs of the module, 0..1 (space 0..2), read from the block, and the settings of this port.</summary>
    internal sealed record Knobs
    {
        public ResonatorModel Model { get; init; } = ResonatorModel.Modal;
        public int Voices { get; init; } = 1;
        public bool Legato { get; init; }
        public float Velocity { get; init; } = 1.0f;
        public float Contour { get; init; } = 1.0f;
        public float Bow { get; init; }
        public float BowTimbre { get; init; } = 0.5f;
        public float Blow { get; init; }
        public float Flow { get; init; } = 0.5f;
        public float BlowTimbre { get; init; } = 0.5f;
        public float Strike { get; init; } = 0.8f;
        public float Mallet { get; init; } = 0.5f;
        public float StrikeTimbre { get; init; } = 0.5f;
        public float Geometry { get; init; } = 0.2f;
        public float Brightness { get; init; } = 0.5f;
        public float Damping { get; init; } = 0.25f;
        public float Position { get; init; } = 0.3f;
        public float Space { get; init; } = 0.5f;

        /// <summary>Gets the FM attenuverter, -1..1: how far the fm-in input moves the pitch.</summary>
        public float Fm { get; init; }

        /// <summary>Gets the serial number that scrambles the hidden patch values (Part::Seed); 0 keeps the values the module starts with.</summary>
        public uint Serial { get; init; }

        /// <summary>Gets the bow speak, 0..1 (AMPLE addition): a burst of bow noise at the start of a note so a bowed note speaks sooner.</summary>
        public float BowSpeak { get; init; }

        /// <summary>Gets a value indicating whether the bowed part always dies out (<see cref="Ample.Language.BowLoop"/>).</summary>
        public bool SteadyBow { get; init; } = true;

        /// <summary>Gets the low cut in Hz (AMPLE addition, 0 = off): a 24 dB per octave high-pass on the output.</summary>
        public double LowCut { get; init; }

        /// <summary>The patch the module starts with.</summary>
        public static Knobs Default { get; } = new();

        /// <summary>Reads the knobs of a block (percent), clamped as the module clamps its knobs and CVs.</summary>
        public static Knobs Of(Func<string, string> text)
        {
            float P(string name, float fallback, float max) => (float)Math.Clamp(Number(text(name), fallback * 100.0) / 100.0, 0.0, max);
            return new Knobs
            {
                Model = text("model") switch { "string" => ResonatorModel.String, "strings" => ResonatorModel.Strings, "ominous" => ResonatorModel.Ominous, _ => ResonatorModel.Modal },
                Voices = (int)Math.Clamp(Number(text("voices"), 1), 1, MaxVoices),
                Legato = text("legato") == "on",
                Velocity = P("velocity", 1.0f, 1.0f),
                Contour = P("contour", 1.0f, 1.0f),
                Bow = P("bow", 0.0f, 1.0f),
                BowTimbre = P("bow-timbre", 0.5f, 0.9995f),
                Blow = P("blow", 0.0f, 1.0f),
                Flow = P("flow", 0.5f, 0.9995f),
                BlowTimbre = P("blow-timbre", 0.5f, 0.9995f),
                Strike = P("strike", 0.8f, 1.0f),
                Mallet = P("mallet", 0.5f, 0.9995f),
                StrikeTimbre = P("strike-timbre", 0.5f, 0.995f),
                Geometry = P("geometry", 0.2f, 0.9995f),
                Brightness = P("brightness", 0.5f, 0.9995f),
                Damping = P("damping", 0.25f, 0.9995f),
                Position = P("position", 0.3f, 0.9995f),
                Space = P("space", 0.5f, 2.0f),
                Fm = (float)Math.Clamp(Number(text("fm"), 0) / 100.0, -1.0, 1.0),
                BowSpeak = P("bow-speak", 0.0f, 1.0f),
                SteadyBow = text(Ample.Language.BowLoop.Parameter) != Ample.Language.BowLoop.Legacy,
                LowCut = Math.Clamp(Number(text("low-cut"), 0), 0, 200),
                Serial = (uint)Math.Clamp(Math.Floor(Number(text("serial"), 0)), 0, uint.MaxValue),
            };
        }
    }

    /// <summary>The factor from the module's float output to the take's integers: the gain knob (dB, -36 to 24) times 32768.</summary>
    internal static double OutputGain(Func<string, string> text) => DeterministicMath.Exp10(Math.Clamp(Number(text("gain"), 0), -36, 24) / 20) * 32768;

    private static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "dB", "%", "Hz" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal)) { t = t[..^unit.Length].Trim(); break; }
        }

        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;
    }

    /// <summary>The strength (0..1) of a velocity: 0.5 (the accent's unity gain) moved toward velocity / 127 by the velocity knob.</summary>
    internal static float Strength(int velocity, float amount) => 0.5f + (amount * ((Math.Clamp(velocity, 1, 127) / 127.0f) - 0.5f));

    /// <summary>Renders notes into two float channels at <paramref name="rate"/>: the module at 32 kHz, its output stage, then the resampler.</summary>
    internal static void Render(Knobs k, IReadOnlyList<Note> notes, int rate, ulong seed, float[] outL, float[] outR, ModuleInputs? inputs = null,
        CancellationToken token = default)
    {
        (float[] l32, float[] r32) = RenderModule(k, notes, rate, seed, ModuleLength(outL.Length, rate), inputs, token);
        MutableResampler.Resample(l32, 32000, outL, rate, token);
        MutableResampler.Resample(r32, 32000, outR, rate, token);
        if (k.LowCut > 0)
        {
            foreach (double q in LowCutQ)   // two biquads: a 4-pole Butterworth, 24 dB per octave
            {
                HighPass(outL, k.LowCut, q, rate);
                HighPass(outR, k.LowCut, q, rate);
            }
        }
    }

    /// <summary>The number of 32 kHz samples to render for a take of <paramref name="length"/> samples (with the resampler's look-ahead).</summary>
    internal static int ModuleLength(int length, int rate) =>
        checked((int)(((long)length * 32000 / rate) + MutableResampler.HalfWidth + 2 + ElementsPart.BlockSize));

    /// <summary>Renders the module at 32 kHz: left is its left output (aux), right its right output (main), after the output stage (SoftConvert).</summary>
    internal static (float[] Left, float[] Right) RenderModule(Knobs k, IReadOnlyList<Note> notes, int rate, ulong seed, int length,
        ModuleInputs? inputs = null, CancellationToken token = default)
    {
        ModalModule module = new(k, notes, rate, seed, length, inputs);
        float[] left = new float[length], right = new float[length];
        float[] l = new float[ElementsPart.BlockSize], r = new float[ElementsPart.BlockSize];
        while (!module.Done)
        {
            int start = module.Position;
            if ((start & 0x3FFF) == 0) token.ThrowIfCancellationRequested();
            int count = module.Step(l, r);
            Array.Copy(l, 0, left, start, count);
            Array.Copy(r, 0, right, start, count);
        }

        return (left, right);
    }

    /// <summary>The two quality factors of the low cut's stages: a 4-pole Butterworth, 24 dB per octave.</summary>
    internal static readonly double[] LowCutQ = [0.5411961, 1.3065630];

    /// <summary>The coefficients of one stage of the low cut (b2 is b0), shared with the streaming twin.</summary>
    internal static (double B0, double B1, double A1, double A2) LowCutStage(double hz, double q, int rate)
    {
        double w = 2 * Math.PI * Math.Min(hz, rate * 0.45) / rate, cos = DeterministicMath.Cos(w), alpha = DeterministicMath.Sin(w) / (2 * q);
        double a0 = 1 + alpha;
        return ((1 + cos) / 2 / a0, -(1 + cos) / a0, -2 * cos / a0, (1 - alpha) / a0);
    }

    // one stage of the low cut (AMPLE addition): a 2-pole high-pass (RBJ cookbook), in double, coefficients from DeterministicMath
    private static void HighPass(float[] x, double hz, double q, int rate)
    {
        (double b0, double b1, double a1, double a2) = LowCutStage(hz, q, rate);
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double y = Vanishing.Settled((b0 * x[i]) + (b1 * x1) + (b0 * x2) - (a1 * y1) - (a2 * y2));
            x2 = x1;
            x1 = x[i];
            y2 = y1;
            y1 = y;
            x[i] = (float)y;
        }
    }
}
