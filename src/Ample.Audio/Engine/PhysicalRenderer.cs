using System.Globalization;
using Ample.Audio.Stk;
using Ample.Language;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The physical block: physical models of the Synthesis ToolKit (STK, Cook and Scavone) played by notes through STK's Voicer, at the take's
/// rate. The models are in <see cref="PhysicalModels"/>. Each note is noteOn(frequency, velocity / 128) on the next free voice (or the one
/// started longest ago); the end of the note is noteOff with the release option as its velocity, and the voice stops 0.2 s later. The noise
/// of the models is one generator per render (the C library rand() of Windows), seeded by the render, so a render repeats.
/// </summary>
internal sealed class PhysicalRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "physical";

    /// <summary>The most voices.</summary>
    public const int MaxVoices = 16;

    public string BlockType => Type;

    public string Id => "builtin.physical";

    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        if (PlayerOf(r, cancellationToken) is { } take)
        {
            if (FloatTake.Makes(Type, false, r.FloatMode))
            {
                float[] floats = new float[length];
                for (int i = 0; i < length; i++)
                {
                    if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
                    floats[i] = InstrumentFloat.Sample(take.Next(), 1.0);
                }

                return ValueTask.FromResult(InstrumentFloat.Out(floats, null, 32768.0, r.SampleRate));
            }

            for (int i = 0; i < length; i++)
            {
                if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
                left[i] = right[i] = (short)take.NextSample();
            }
        }

        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>
    /// The take of a block as a player, sample by sample (the take and its streaming twin play through the same code), or null when the block is off.
    /// </summary>
    internal static PhysicalPlayer? PlayerOf(RenderRequest r, CancellationToken cancellationToken = default)
    {
        // tuning: the block's own line, else its version (PhysicalTuning: never through the template default, which is the ample 3 word)
        string tuning = PhysicalTuning.IsExact(r.Block, r.AmpleVersion) ? PhysicalTuning.Exact : PhysicalTuning.Legacy;
        string Text(string name) => name == "tuning" ? tuning
            : r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        if (Text("enabled") == "off") return null;
        int length = r.BarCount * r.SamplesPerBar;
        Knobs knobs = Knobs.Of(Text);
        (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
            r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
        cancellationToken.ThrowIfCancellationRequested();
        double[]? pressure = CurveReader.PerSample(Text("pressure"), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 0, 100);
        double gain = DeterministicMath.Exp10(Math.Clamp(Number(Text("gain"), 0), -36, 24) / 20) * 32768;
        return new PhysicalPlayer(knobs, Text, [.. notes.Select(n => new Note(n.Start, n.Held, n.Pitch + (n.Fine / 100.0), n.Velocity))], r.SampleRate, r.Seed,
            length, pressure, gain);
    }

    /// <summary>A note: start and held length in samples of the take, MIDI pitch (with cents), velocity 1-127.</summary>
    internal readonly record struct Note(long Start, long Held, double Pitch, int Velocity);

    /// <summary>The options every model reads (a model reads its own through <see cref="PhysicalModel.Make"/>).</summary>
    internal sealed record Knobs
    {
        /// <summary>Gets the model (a key of <see cref="PhysicalModels.All"/>).</summary>
        public string Model { get; init; } = PhysicalModels.Default;

        public int Voices { get; init; } = 8;

        /// <summary>Gets the velocity of the note-off, 0..1.</summary>
        public double Release { get; init; } = 0.5;

        /// <summary>Gets a fixed breath pressure (models with a breath), 0..1, or null for the pressure of the velocity.</summary>
        public double? Pressure { get; init; }

        /// <summary>Reads the options of a block.</summary>
        public static Knobs Of(Func<string, string> text)
        {
            string pressure = text("pressure");
            string model = text("model");
            return new Knobs
            {
                Model = PhysicalModels.All.ContainsKey(model) ? model : PhysicalModels.Default,
                Voices = (int)Math.Clamp(Number(text("voices"), model == "flute" && PhysicalModels.FlutePresets.ContainsKey(text("preset")) ? 1 : 8), 1, MaxVoices),
                Release = Percent(text, "release", 50),
                Pressure = pressure is "" or "velocity" || Automation.Is(pressure) ? null : Percent(text, "pressure", 85),
            };
        }
    }

    /// <summary>A percent option as 0..<paramref name="max"/>: the written value, or <paramref name="percent"/>.</summary>
    internal static double Percent(Func<string, string> text, string name, double percent, double max = 1.0) =>
        Math.Clamp(Number(text(name), percent) / 100.0, 0.0, max);

    internal static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "dB", "%", "Hz" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal))
            {
                t = t[..^unit.Length].Trim();
                break;
            }
        }

        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;
    }

    /// <summary>The seed of the generator for a render seed (0 is 1).</summary>
    internal static uint SeedOf(ulong seed) => seed == 0 ? 1u : (uint)(seed ^ (seed >> 32));

    /// <summary>
    /// Renders notes into <paramref name="output"/> (mono). <paramref name="pressure"/> is a breath curve in percent per sample: while a note is
    /// held its voice holds that pressure (control 128), for the models with a breath.
    /// </summary>
    internal static void Render(Knobs k, Func<string, string> text, IReadOnlyList<Note> notes, int rate, ulong seed, double[] output,
        double[]? pressure = null, CancellationToken token = default)
    {
        PhysicalPlayer player = new(k, text, notes, rate, seed, output.Length, pressure, 1.0);
        for (int i = 0; i < output.Length; i++)
        {
            if ((i & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            output[i] = player.Next();
        }
    }

    internal static IStkPoly VoicerOf(PhysicalModel model, Func<string, string> text, int rate, StkRandom random, int count) =>
        model.Poly?.Invoke(text, rate, random, count) ?? Voicer(model, text, rate, random, count);

    private static StkVoicer Voicer(PhysicalModel model, Func<string, string> text, int rate, StkRandom random, int count)
    {
        IStkInstrument[] voices = new IStkInstrument[count];
        for (int v = 0; v < voices.Length; v++) voices[v] = model.Make(text, rate, random);
        return new StkVoicer(voices, rate);
    }
}

/// <summary>A model of the physical block.</summary>
/// <param name="Name">The word of the model option.</param>
/// <param name="Make">Makes one voice with the model's own options applied (the options are read through the text of the block).</param>
/// <param name="Frequency">A frequency every note plays at instead of its pitch (shakers pick their sound by it), or null.</param>
/// <param name="VelocityScale">A factor on the velocity of every note, or null for 1.</param>
/// <param name="Poly">Makes the notes of a model that hands them out itself (text, rate, random, voices), instead of a Voicer of <paramref name="Make"/>.</param>
internal sealed record PhysicalModel(
    string Name, Func<Func<string, string>, int, StkRandom, IStkInstrument> Make, Func<Func<string, string>, double>? Frequency = null,
    Func<Func<string, string>, double>? VelocityScale = null, Func<Func<string, string>, int, StkRandom, int, IStkPoly>? Poly = null);

/// <summary>
/// The models of the physical block. The pilot's models are here; a later group adds its own in a file of its own through a partial method
/// (<c>AddGroup1</c>, <c>AddGroup2</c>), so the groups do not edit the same lines.
/// </summary>
internal static partial class PhysicalModels
{
    /// <summary>The model when none is written.</summary>
    public const string Default = "clarinet";

    /// <summary>The instruments of the shakers model, in the order of STK's types (0..22).</summary>
    public static readonly IReadOnlyList<string> ShakerInstruments =
    [
        "maracas", "cabasa", "sekere", "tambourine", "sleigh-bells", "bamboo", "sandpaper", "coke-can", "sticks", "crunch", "big-rocks", "little-rocks",
        "mug", "penny", "nickel", "dime", "quarter", "franc", "peso", "guiro", "wrench", "water", "angklung",
    ];

    /// <summary>Gets the models by name.</summary>
    public static IReadOnlyDictionary<string, PhysicalModel> All { get; } = Make();

    private static double P(Func<string, string> text, string name, double percent, double max = 1.0) => PhysicalRenderer.Percent(text, name, percent, max);

    /// <summary>The exact tuning as a model reads it: the player (PhysicalRenderer.PlayerOf) has put the decided word into <c>tuning</c>.</summary>
    internal static bool ExactOf(Func<string, string> text) => text("tuning") == PhysicalTuning.Exact;

    // the tuning of a made instrument (web: withExact of stk-group1.mjs): on the instrument, or the one inside EachNote; mandolin and guitar pass it to their strings
    internal static T WithExact<T>(T instrument, bool exact)
    {
        if (instrument is IStkTuned tuned) tuned.Exact = exact;
        if (instrument is EachNote { Inner: IStkTuned inner }) inner.Exact = exact;
        return instrument;
    }

    /// <summary>The shaker type of the instrument option (maracas when it is not one).</summary>
    public static int ShakerType(Func<string, string> text) => Math.Max(0, ShakerInstruments.ToList().IndexOf(text("instrument")));

    private static Dictionary<string, PhysicalModel> Make()
    {
        Dictionary<string, PhysicalModel> models = new(StringComparer.Ordinal);
        void Add(PhysicalModel m) => models.Add(m.Name, m);
        Add(new PhysicalModel("clarinet", (text, rate, random) =>
        {
            StkClarinet c = new(rate, random);
            c.ControlChange(2, P(text, "reed", 54) * 128);          // reed slope -0.44 + 0.26 x value
            c.ControlChange(4, P(text, "noise", 50) * 128);         // noise gain 0.4 x value
            c.ControlChange(1, P(text, "vibrato", 20) * 128);       // vibrato gain 0.5 x value
            c.SetVibratoFrequency(Math.Clamp(PhysicalRenderer.Number(text("vibrato-rate"), 5.735), 0, 20));
            return c;
        }));
        Add(new PhysicalModel("stifkarp", (text, rate, random) =>
        {
            StkStifKarp s = new(rate, random) { Exact = ExactOf(text) };
            s.ControlChange(4, P(text, "pickup", 40) * 128);        // pickup position
            s.ControlChange(11, P(text, "sustain", 83.3) * 128);    // base loop gain 0.97 + 0.03 x value
            s.ControlChange(1, P(text, "stiffness", 0) * 128);      // stretch 0.9 + 0.1 x (1 - value)
            return s;
        }));
        Add(new PhysicalModel(
            "shakers",
            (text, rate, random) =>
            {
                StkShakers s = new(rate, random, ShakerType(text));
                s.ControlChange(11, P(text, "decay", 50) * 128);   // system decay; 50 % is the type's own
                s.ControlChange(1, P(text, "tune", 50) * 128);     // resonances x 4^(value - 0.5)
                string objects = text("objects");
                if (objects is not "" and not "auto") s.SetObjects(Math.Clamp(PhysicalRenderer.Number(objects, 25), 1, 2000));
                return s;
            },
            text => StkVoicer.Frequency(StkShakers.TypeNote(ShakerType(text))),
            text => P(text, "energy", 100, 10.0)));
        AddGroup1(models);
        AddGroup2(models);
        return models;
    }

    static partial void AddGroup1(Dictionary<string, PhysicalModel> models);

    static partial void AddGroup2(Dictionary<string, PhysicalModel> models);
}
