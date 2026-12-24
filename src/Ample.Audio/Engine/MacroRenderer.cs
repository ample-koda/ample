using System.Globalization;
using Ample.Audio.Mutable;
using Ample.Audio.Mutable.Plaits;
using Ample.Audio.Mutable.Stmlib;
using Ample.Speech;
using PlaitsVoice = Ample.Audio.Mutable.Plaits.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The macro block: Mutable Instruments Plaits (MIT, Emilie Gillet) played by notes. Each voice is a whole Plaits voice running at 48 kHz in
/// blocks of 12 samples (knobs, trigger and level move once per block, as in the module); a windowed-sinc resampler takes the mix to the
/// take's rate. The note is the pitch, the note's length the trigger (or the level, by mode), the velocity the loudness. The trigger delay of
/// the module (4 blocks, 1 ms: the delay line is read after its write) is rendered ahead, so a note sounds at its own time.
/// </summary>
internal sealed class MacroRenderer : IBlockRenderer
{
    /// <summary>The block type, in one place.</summary>
    public const string Type = "macro";

    /// <summary>The rate the module runs at.</summary>
    public const int ModuleRate = 48000;

    private const int MaxVoices = 8;

    /// <summary>The engine names, by Plaits engine index (the order of the module: the green bank of Plaits 1.2, then the red and the orange).</summary>
    internal static readonly string[] EngineNames =
    [
        "analog-filter", "phase-distortion", "six-op-1", "six-op-2", "six-op-3", "wave-terrain", "string-machine", "chiptune",
        "analog", "waveshaping", "fm", "grain", "additive", "wavetable", "chords", "speech",
        "swarm", "noise", "particles", "string", "modal", "bass-drum", "snare", "hi-hat",
    ];

    public string BlockType => Type;

    public string Id => "builtin.macro";

    public string Version => "1";

    /// <summary>How notes drive the module.</summary>
    internal enum Mode
    {
        /// <summary>TRIG patched: a note triggers the internal envelope and pings the low pass gate.</summary>
        Ping,

        /// <summary>TRIG and LEVEL patched: the low pass gate follows the note's velocity while it is held.</summary>
        Gate,

        /// <summary>LEVEL patched only: the engines run free (no trigger), the low pass gate follows the note.</summary>
        Drone,

        /// <summary>Nothing patched: the engines run free and the output never closes; notes only set the pitch.</summary>
        Free,
    }

    /// <summary>Which outputs of the module make the left and right channel.</summary>
    internal enum OutputChoice
    {
        /// <summary>OUT on both channels.</summary>
        Main,

        /// <summary>AUX on both channels.</summary>
        Aux,

        /// <summary>The sum of OUT and AUX, halved, on both channels.</summary>
        Mix,

        /// <summary>OUT on the left, AUX on the right.</summary>
        Stereo,
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int length = r.BarCount * r.SamplesPerBar;
        short[] left = new short[length], right = new short[length];
        bool floats = FloatTake.Makes(Type, false, r.FloatMode);   // ample 3: the module's samples times the gain as floats, nothing clipped or rounded
        float[] floatLeft = floats ? new float[length] : [], floatRight = floats ? new float[length] : [];
        if (Text("enabled") != "off")
        {
            Knobs knobs = Knobs.Of(Text);

            // harmonics, timbre and morph can follow a curve (auto, lfo, env) through the song: a chord progression on one block
            float[]? Curve(string name) => CurveReader.PerSample(Text(name), r.SamplesPerBar, r.SampleRate, r.FirstBar, length, 0, 100) is { } c
                ? [.. c.Select(v => (float)(v / 100.0))]
                : null;
            knobs = knobs with { HarmonicsCurve = Curve("harmonics"), TimbreCurve = Curve("timbre"), MorphCurve = Curve("morph") };
            (List<SynthRenderer.SynthNote> notes, _) = SynthRenderer.VoicesOf(
                r.Inputs.GetValueOrDefault("notes"), r.FirstBar, r.BarCount, r.SamplesPerBar, r.BeatsPerBarDecimal, r.SampleRate, TieJoin.FramesOf(r));
            float[] l = new float[length], rr = new float[length];
            int moduleLength = MutableResampler.SourceLength(length, ModuleRate, r.SampleRate);
            float[]? Input(string name)
            {
                if (!r.Inputs.TryGetValue(name, out byte[]? bytes)) return null;
                (StereoBuffer audio, int rate) = ChannelAudio.Decode(bytes);
                bool stereo = ChannelAudio.IsStereo(bytes);
                float[] mono = new float[audio.Left.Length];
                for (int i = 0; i < mono.Length; i++) mono[i] = (stereo ? (audio.Left[i] + audio.Right[i]) * 0.5f : audio.Left[i]) / 32768.0f;
                float[] module = new float[moduleLength];
                MutableResampler.Resample(mono, rate, module, ModuleRate, cancellationToken);
                return module;
            }

            byte[]? Data(string option, MacroUserData.Kind kind) => MacroUserData.Read(r.ProjectRoot, r.Block.Name, option, Text(option), kind);
            CvInputs cv = new(
                Input("engine-in"), Input("fm-in"), Input("harmonics-in"), Input("timbre-in"), Input("morph-in"), Input("trigger-in"), Input("level-in"));
            Func<int, byte[]?> userData = UserData(knobs, Data("wavetable-bank", MacroUserData.Kind.WavetableBank),
                Data("terrain", MacroUserData.Kind.Terrain), Data("six-op-bank", MacroUserData.Kind.SixOpBank));
            Render(knobs, [.. notes.Select(n => new Note(n.Start, n.Held, n.Pitch + (n.Fine / 100.0f), n.Velocity))], r.SampleRate, r.Seed, l, rr,
                cv, userData, cancellationToken);
            double gain = DeterministicMath.Exp10(Math.Clamp(Number(Text("gain"), 0), -36, 24) / 20) * 32768;
            for (int i = 0; i < length; i++)
            {
                if (floats)
                {
                    floatLeft[i] = FloatSample(l[i], gain);
                    floatRight[i] = FloatSample(rr[i], gain);
                    continue;
                }

                left[i] = FixedAudio.Clip((int)Math.Round(l[i] * gain, MidpointRounding.AwayFromZero));
                right[i] = FixedAudio.Clip((int)Math.Round(rr[i] * gain, MidpointRounding.AwayFromZero));
            }
        }

        if (floats) return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", FloatTake.Encode(floatLeft, floatRight, r.SampleRate))]);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", StereoWav.Encode(new StereoBuffer(left, right), r.SampleRate))]);
    }

    /// <summary>
    /// One sample of the float take: <c>(float)(x * gain / 32768.0)</c> (gain includes the 32768 of the 16-bit scale). The module works at 16 bits inside
    /// (its own sound); this stage clips and rounds nothing. Twin: <c>instrumentFloatSample</c>.
    /// </summary>
    /// <param name="x">The sample of the resampled module (-1..1).</param>
    /// <param name="gain">The output gain times 32768.</param>
    /// <returns>The float sample.</returns>
    internal static float FloatSample(float x, double gain) => InstrumentFloat.Sample(x, gain);

    /// <summary>
    /// The CV inputs of the module at 48 kHz (as long as the module's render), or null when not connected. Each is read once per block of 12
    /// samples (the mean of the block, as the module reads its ADC once per block) and scaled as the module scales its CV (full scale = 5 V):
    /// engine x 1.03, FM x 60 semitones, harmonics x 1, timbre and morph x 1.6, trigger and level x 0.6.
    /// </summary>
    internal sealed record CvInputs(float[]? Engine, float[]? Fm, float[]? Harmonics, float[]? Timbre, float[]? Morph, float[]? Trigger, float[]? Level)
    {
        /// <summary>Nothing connected.</summary>
        public static CvInputs None { get; } = new(null, null, null, null, null, null, null);

        /// <summary>The scaled mean of an input over the samples of a block, 0 outside the input.</summary>
        internal static float At(float[]? input, long start, int count, float scale)
        {
            if (input is null || count <= 0) return 0.0f;
            long from = Math.Max(0, start), to = Math.Min(input.Length, start + count);
            if (to <= from) return 0.0f;
            float sum = 0.0f;
            for (long i = from; i < to; i++) sum += input[i];
            return sum / (to - from) * scale;
        }
    }

    /// <summary>
    /// The user data of each engine slot, as the module keeps it (the page with its mark): the wavetable bank for wavetable, the terrain for
    /// wave-terrain, the six-op bank for the six-op engine chosen by <c>engine</c> (the module keeps one page, for one slot).
    /// </summary>
    internal static Func<int, byte[]?> UserData(Knobs k, byte[]? wavetableBank, byte[]? terrain, byte[]? sixOpBank)
    {
        byte[]?[] slots = new byte[]?[EngineNames.Length];
        if (wavetableBank is not null) slots[13] = MacroUserData.AsStored(wavetableBank, 13);
        if (terrain is not null) slots[5] = MacroUserData.AsStored(terrain, 5);
        if (sixOpBank is not null && k.Engine is >= 2 and <= 4) slots[k.Engine] = MacroUserData.AsStored(sixOpBank, k.Engine);
        return slot => slot >= 0 && slot < slots.Length ? slots[slot] : null;
    }

    /// <summary>A note: start and held length in samples of the take, MIDI pitch (with cents), velocity 1-127.</summary>
    internal readonly record struct Note(long Start, long Held, float Pitch, int Velocity);

    /// <summary>The knobs of the module (0..1, attenuverters -1..1) and the settings of this port, read from the block.</summary>
    internal sealed record Knobs
    {
        public int Engine { get; init; } = 8;
        public float Harmonics { get; init; } = 0.5f;
        public float Timbre { get; init; } = 0.5f;
        public float Morph { get; init; } = 0.5f;
        public float Decay { get; init; } = 0.5f;
        public float Colour { get; init; } = 0.5f;
        public float PitchEnv { get; init; }
        public float TimbreEnv { get; init; }
        public float MorphEnv { get; init; }
        public Mode Mode { get; init; } = Mode.Ping;
        public OutputChoice Output { get; init; } = OutputChoice.Main;
        public int Voices { get; init; } = 1;
        public float Velocity { get; init; } = 1.0f;
        public float Tune { get; init; }
        public int Octave { get; init; }
        public bool ExtendedChords { get; init; }

        /// <summary>HARMONICS written as a curve: 0..1 per sample of the take (read once per block of the module), or null for the fixed value.</summary>
        public float[]? HarmonicsCurve { get; init; }

        /// <summary>TIMBRE written as a curve, as <see cref="HarmonicsCurve"/>.</summary>
        public float[]? TimbreCurve { get; init; }

        /// <summary>MORPH written as a curve, as <see cref="HarmonicsCurve"/>.</summary>
        public float[]? MorphCurve { get; init; }

        /// <summary>The settings when nothing is written.</summary>
        public static Knobs Default { get; } = new();

        /// <summary>Reads the knobs of a block (percent, cents), clamped as the module clamps its knobs.</summary>
        public static Knobs Of(Func<string, string> text)
        {
            float P(string name, float fallback) => (float)Math.Clamp(Number(text(name), fallback * 100.0) / 100.0, 0.0, 1.0);
            float A(string name) => (float)Math.Clamp(Number(text(name), 0) / 100.0, -1.0, 1.0);
            int engine = Array.IndexOf(EngineNames, text("engine"));
            return new Knobs
            {
                Engine = engine >= 0 && PlaitsVoice.IsPorted(engine) ? engine : 8,
                Harmonics = P("harmonics", 0.5f),
                Timbre = P("timbre", 0.5f),
                Morph = P("morph", 0.5f),
                Decay = P("decay", 0.5f),
                Colour = P("colour", 0.5f),
                PitchEnv = A("pitch-env"),
                TimbreEnv = A("timbre-env"),
                MorphEnv = A("morph-env"),
                Mode = text("mode") switch { "gate" => Mode.Gate, "drone" => Mode.Drone, "free" => Mode.Free, _ => Mode.Ping },
                Output = text("output") switch
                {
                    "aux" => OutputChoice.Aux,
                    "mix" => OutputChoice.Mix,
                    "stereo" => OutputChoice.Stereo,
                    _ => OutputChoice.Main,
                },
                Voices = (int)Math.Clamp(Number(text("voices"), 1), 1, MaxVoices),
                Velocity = P("velocity", 1.0f),
                Tune = (float)Math.Clamp(Number(text("tune"), 0), -100, 100),
                Octave = (int)Math.Clamp(Number(text("octave"), 0), -9, 4),
                ExtendedChords = text("chord-set") == "extended",
            };
        }
    }

    private static double Number(string text, double fallback)
    {
        string t = text.Trim();
        foreach (string unit in new[] { "dB", "%", "cents", "ct" })
        {
            if (t.EndsWith(unit, StringComparison.Ordinal))
            {
                t = t[..^unit.Length].Trim();
                break;
            }
        }

        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : fallback;
    }

    /// <summary>The loudness (0..1) of a velocity: 1 moved toward velocity / 127 by the velocity knob.</summary>
    internal static float Loudness(int velocity, float amount) => 1.0f - amount + (amount * (Math.Clamp(velocity, 1, 127) / 127.0f));

    /// <summary>Renders notes into two float channels at <paramref name="rate"/>: the module at 48 kHz, then the resampler.</summary>
    internal static void Render(
        Knobs k, IReadOnlyList<Note> notes, int rate, ulong seed, float[] outL, float[] outR, CvInputs? cv = null, Func<int, byte[]?>? userData = null,
        CancellationToken token = default)
    {
        int moduleLength = MutableResampler.SourceLength(outL.Length, ModuleRate, rate);
        (float[] l48, float[] r48) = RenderModule(k, notes, rate, seed, moduleLength, cv, userData, token);
        // the two channels apart: each is resampled alone, so side by side gives the same samples
        Parallel.Invoke(
            new ParallelOptions { CancellationToken = token },
            () => MutableResampler.Resample(l48, ModuleRate, outL, rate, token),
            () => MutableResampler.Resample(r48, ModuleRate, outR, rate, token));
    }

    /// <summary>One note given to a voice, in samples of the module (48 kHz): the trigger and the level from <c>On</c> to <c>Off</c>. The
    /// trigger goes into the voice the heard trigger delay ahead, so the engine gets it at <c>On</c>.</summary>
    internal sealed record Slot(int Voice, long On, long Off, float Pitch, float Loudness);

    /// <summary>The voices the module is played with: one with an external trigger, else the setting.</summary>
    internal static int VoicesOf(Knobs k, CvInputs cv) => cv.Trigger is not null ? 1 : k.Voices;

    /// <summary>The notes given to the voices in turn, in samples of the module: what each voice plays and when its trigger and level go in and out.</summary>
    internal static List<Slot>[] Plan(Knobs k, IReadOnlyList<Note> notes, int rate, int length, int voices)
    {
        const int block = PlaitsDsp.BlockSize;

        // the notes in samples of the module, each given to the next voice in turn (the oldest note is the one replaced)
        List<Note> sorted = [.. notes.Where(n => n.Start >= 0 || n.Start + n.Held > 0)];
        sorted.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Pitch.CompareTo(b.Pitch));
        List<Slot>[] plan = new List<Slot>[voices];
        for (int v = 0; v < voices; v++) plan[v] = [];
        int next = 0;
        foreach (Note n in sorted)
        {
            long on = ModuleSample(Math.Max(0, n.Start), rate);
            long off = Math.Max(on + block, ModuleSample(Math.Max(0, n.Start) + Math.Max(1, n.Held), rate));
            if (on >= length) continue;
            int v = next;
            next = (next + 1) % voices;
            List<Slot> slots = plan[v];
            if (slots.Count > 0)
            {
                // the trigger must fall for one block before it rises again; two notes less than a block apart keep the later one
                Slot last = slots[^1];
                if (last.On > on - block) slots.RemoveAt(slots.Count - 1);
                else if (last.Off > on - block) slots[^1] = last with { Off = on - block };
            }

            slots.Add(new Slot(v, on, off, n.Pitch, Loudness(n.Velocity, k.Velocity)));
        }

        return plan;
    }

    /// <summary>Whether the voice <paramref name="v"/> of a plan makes sound at all: it has notes, or the module runs free (voice 0 only).</summary>
    internal static bool Plays(Knobs k, CvInputs cv, List<Slot> slots, int v)
    {
        bool freeRunning = k.Mode == Mode.Free || cv.Trigger is not null || cv.Level is not null;
        return slots.Count > 0 || (freeRunning && v == 0);
    }

    /// <summary>
    /// One voice of the module, played block by block: <see cref="Step"/> renders the next block (at most 12 samples, shorter where a note's trigger or level
    /// changes) and says where it sits. The build runs it to the end of the take; the streaming twin runs it as far as the output needs, and keeps it.
    /// </summary>
    internal sealed class VoiceRun
    {
        private const int Block = PlaitsDsp.BlockSize;
        private const long Ahead = PlaitsVoice.HeardTriggerDelay * (long)Block;   // 4 blocks: with 5 every note sounded one block (12 samples) early

        private readonly Knobs k;
        private readonly CvInputs cv;
        private readonly List<Slot> slots;
        private readonly PlaitsVoice voice;
        private Patch patch;   // structs: filled in each block
        private Modulations m;
        private readonly long[] edges;
        private readonly int rate;
        private readonly bool externalTrigger;
        private readonly short[] outBlock = new short[Block], auxBlock = new short[Block];
        private int edge, slot, iterations;
        private float loudness;

        // a voice that a keyboard plays (plan M25): what the key says, instead of slots
        private readonly bool byHand;
        private bool handDown, handStruck, handHigh;
        private float handPitch, handLoudness, nextPitch, nextLoudness;
        private float handOpen;   // a module that runs free has no gate: the key opens and closes it

        /// <summary>Initializes the voice <paramref name="v"/> of a plan.</summary>
        public VoiceRun(Knobs k, CvInputs cv, List<Slot> slots, int v, int rate, ulong seed, Func<int, byte[]?>? userData, bool byHand = false)
        {
            this.byHand = byHand;
            handPitch = nextPitch = 60.0f;
            this.k = k;
            this.cv = cv;
            this.slots = slots;
            this.rate = rate;
            externalTrigger = cv.Trigger is not null;
            StmRandom random = new();
            ulong s = seed ^ ((ulong)(v + 1) * 0x9E3779B97F4A7C15UL);
            random.Seed(seed == 0 && v == 0 ? StmRandom.DefaultSeed : (uint)(s ^ (s >> 32)));
            voice = new PlaitsVoice(random) { ExtendedChords = k.ExtendedChords, UserData = userData };
            patch = new Patch
            {
                Engine = k.Engine,
                Note = slots.Count > 0 ? slots[0].Pitch : 60.0f,
                Harmonics = k.Harmonics,
                Timbre = k.Timbre,
                Morph = k.Morph,
                Decay = k.Decay,
                LpgColour = k.Colour,
                FrequencyModulationAmount = k.PitchEnv,
                TimbreModulationAmount = k.TimbreEnv,
                MorphModulationAmount = k.MorphEnv,
            };
            m.TriggerPatched = externalTrigger || k.Mode is Mode.Ping or Mode.Gate;
            m.LevelPatched = cv.Level is not null || k.Mode is Mode.Gate or Mode.Drone;
            m.FrequencyPatched = cv.Fm is not null;
            m.TimbrePatched = cv.Timbre is not null;
            m.MorphPatched = cv.Morph is not null;

            // where a block must end: a trigger going in or out (the delay ahead of the note) and a level starting or stopping
            edges = [.. slots.SelectMany(x => new[] { x.On - Ahead, x.Off - Ahead, x.On, x.Off }).Distinct().Order()];
            loudness = slots.Count > 0 ? slots[0].Loudness : 1.0f;
            Pos = -Ahead;   // the voice starts the delay ahead, so the trigger that goes in at sample p reaches the engine at p + Ahead
        }

        /// <summary>Gets the sample of the module the next block starts at.</summary>
        public long Pos { get; private set; }

        /// <summary>Gets the samples of the last block (left and right as the output setting chooses), -1..1 scaled by the loudness.</summary>
        public float[] Left { get; } = new float[Block];

        /// <summary>Gets the right samples of the last block.</summary>
        public float[] Right { get; } = new float[Block];

        /// <summary>Gets the sample the last block started at.</summary>
        public long Start { get; private set; }

        /// <summary>Gets the samples of the last block.</summary>
        public int Count { get; private set; }

        /// <summary>Gets the key this voice plays by hand, or -1.</summary>
        public int Key { get; private set; } = -1;

        /// <summary>A key goes down: the voice is struck at the next block; one that is still held falls for a block first, as between two notes of a take.</summary>
        /// <param name="key">The key.</param>
        /// <param name="velocity">The velocity.</param>
        public void Down(int key, int velocity)
        {
            Key = key;
            nextPitch = key;
            nextLoudness = Loudness(velocity, k.Velocity);
            handDown = handStruck = true;
        }

        /// <summary>The key goes up.</summary>
        public void Up()
        {
            Key = -1;
            handDown = false;
        }

        /// <summary>Passes a block without playing it (a voice that has rung out).</summary>
        public void Rest()
        {
            Start = Pos;
            Count = Block;
            Pos += Block;
            Array.Clear(Left);
            Array.Clear(Right);
        }

        // the trigger of this block, from the key
        private bool Hand()
        {
            bool high = handDown && !(handStruck && handHigh);
            if (high && handStruck)
            {
                handStruck = false;
                (handPitch, handLoudness) = (nextPitch, nextLoudness);
                loudness = handLoudness;
            }

            handHigh = high;
            patch.Note = handPitch + (k.Tune / 100.0f) + (12.0f * k.Octave);
            return high;
        }

        /// <summary>Renders the next block into <see cref="Left"/> and <see cref="Right"/>.</summary>
        /// <param name="token">Stops a long render.</param>
        public void Step(CancellationToken token = default)
        {
            long pos = Pos;
            if ((++iterations & 0x3FF) == 0) token.ThrowIfCancellationRequested();
            while (edge < edges.Length && edges[edge] <= pos) edge++;
            int count = (int)Math.Min(Block, edge < edges.Length ? edges[edge] - pos : Block);
            while (slot + 1 < slots.Count && slots[slot + 1].On - Ahead <= pos) slot++;
            Slot? current = slots.Count > 0 && slots[slot].On - Ahead <= pos ? slots[slot] : null;
            if (current is not null)
            {
                patch.Note = current.Pitch + (k.Tune / 100.0f) + (12.0f * k.Octave);
                if (k.Mode != Mode.Ping || pos == current.On - Ahead) loudness = current.Loudness;
            }
            else
            {
                patch.Note = (slots.Count > 0 ? slots[0].Pitch : 60.0f) + (k.Tune / 100.0f) + (12.0f * k.Octave);
            }

            bool triggerHigh = byHand ? Hand() : current is not null && pos < current.Off - Ahead;

            // trigger-in is read the delay ahead, like the notes, so its edges sound at their own time; the other inputs are not delayed
            m.Trigger = externalTrigger ? CvInputs.At(cv.Trigger, pos + Ahead, count, 0.6f) : triggerHigh ? 1.0f : 0.0f;
            m.Engine = CvInputs.At(cv.Engine, pos, count, 1.03f);
            m.Frequency = CvInputs.At(cv.Fm, pos, count, 60.0f);
            m.Harmonics = CvInputs.At(cv.Harmonics, pos, count, 1.0f);
            m.Timbre = CvInputs.At(cv.Timbre, pos, count, 1.6f);
            m.Morph = CvInputs.At(cv.Morph, pos, count, 1.6f);

            // the level is not delayed in the module: it follows the note at its own time
            Slot? heard = null;
            for (int i = slot; i >= 0 && i >= slot - 1 && slots.Count > 0; i--)
            {
                if (slots[i].On <= pos && pos < slots[i].Off)
                {
                    heard = slots[i];
                    break;
                }
            }

            m.Level = cv.Level is not null ? CvInputs.At(cv.Level, pos, count, 0.6f) : heard is not null ? heard.Loudness : handDown ? handLoudness : 0.0f;
            patch.Harmonics = Follow(k.HarmonicsCurve, pos, rate, k.Harmonics);
            patch.Timbre = Follow(k.TimbreCurve, pos, rate, k.Timbre);
            patch.Morph = Follow(k.MorphCurve, pos, rate, k.Morph);
            voice.Render(patch, m, outBlock.AsSpan(0, count), auxBlock.AsSpan(0, count));
            float scale = (k.Mode == Mode.Ping || k.Mode == Mode.Free) && cv.Level is null ? loudness / 32768.0f : 1.0f / 32768.0f;
            if (byHand && k.Mode == Mode.Free)
            {
                handOpen += ((handDown ? 1.0f : 0.0f) - handOpen) * 0.2f;
                scale *= handOpen;
            }

            for (int i = 0; i < count; i++)
            {
                // the module's output stage inverts (the samples are written with a gain of -32767)
                float o = -outBlock[i] * scale, a = -auxBlock[i] * scale;
                (Left[i], Right[i]) = k.Output switch
                {
                    OutputChoice.Aux => (a, a),
                    OutputChoice.Mix => ((o + a) * 0.5f, (o + a) * 0.5f),
                    OutputChoice.Stereo => (o, a),
                    _ => (o, o),
                };
            }

            Start = pos;
            Count = count;
            Pos = pos + count;
        }
    }

    /// <summary>Renders the module at 48 kHz: left and right as chosen by the output setting, -1..1.</summary>
    /// <remarks>
    /// The voice runs in blocks of 12 samples. A block ends early only where a note's trigger goes in or out, or its level starts or stops, so a
    /// note sounds on its own sample and not on the next block edge; notes on the block grid render as the module does.
    /// </remarks>
    internal static (float[] Left, float[] Right) RenderModule(Knobs k, IReadOnlyList<Note> notes, int rate, ulong seed, int length,
        CvInputs? cv = null, Func<int, byte[]?>? userData = null, CancellationToken token = default) =>
        RenderModule(k, notes, rate, seed, length, cv, userData, VoicesSideBySide, token);

    /// <summary>Gets the length of the stretch the voices render side by side before it is summed (module samples): about two seconds.</summary>
    internal const int SideBySideStretch = 96000;

    // the voices of a module side by side when there is more than one (each voice is a state of its own: they meet only in the sum)
    private const bool VoicesSideBySide = true;

    /// <summary>The same; with <paramref name="sideBySide"/> the voices render on threads of their own, a stretch at a time, and every sample is summed in the
    /// order of the voices as one after the other sums it (the same samples: a float sum depends on its order, and that order is kept).</summary>
    internal static (float[] Left, float[] Right) RenderModule(Knobs k, IReadOnlyList<Note> notes, int rate, ulong seed, int length,
        CvInputs? cv, Func<int, byte[]?>? userData, bool sideBySide, CancellationToken token = default)
    {
        cv ??= CvInputs.None;

        // with trigger-in the module is played as one voice: the notes set the pitch, the input the trigger
        int voices = VoicesOf(k, cv);
        List<Slot>[] plan = Plan(k, notes, rate, length, voices);
        float[] left = new float[length], right = new float[length];
        int[] playing = [.. Enumerable.Range(0, voices).Where(v => Plays(k, cv, plan[v], v))];
        if (sideBySide && playing.Length > 1)
        {
            SideBySide([.. playing.Select(v => new VoiceRun(k, cv, plan[v], v, rate, seed, userData))], left, right, length, token);
            return (left, right);
        }

        for (int v = 0; v < voices; v++)
        {
            if (!Plays(k, cv, plan[v], v)) continue;
            VoiceRun run = new(k, cv, plan[v], v, rate, seed, userData);
            while (run.Pos < length)
            {
                run.Step(token);
                for (int i = 0; i < run.Count; i++)
                {
                    long at = run.Start + i;
                    if (at < 0 || at >= length) continue;
                    left[at] += run.Left[i];
                    right[at] += run.Right[i];
                }
            }
        }

        return (left, right);
    }

    // each voice renders a stretch into its own buffer (a step can run a block past the stretch: what lies past it is kept for the next one), then each sample
    // of the stretch is summed voice by voice in the order of the plan, as the loop of RenderModule adds them
    private static void SideBySide(VoiceRun[] runs, float[] left, float[] right, int length, CancellationToken token)
    {
        const int Room = SideBySideStretch + (4 * PlaitsDsp.BlockSize);
        float[][] bl = [.. runs.Select(_ => new float[Room])], br = [.. runs.Select(_ => new float[Room])];
        ParallelOptions options = new() { CancellationToken = token };
        for (long from = 0; from < length; from += SideBySideStretch)
        {
            long to = Math.Min(length, from + SideBySideStretch), start = from;
            Parallel.For(0, runs.Length, options, v =>
            {
                VoiceRun run = runs[v];
                while (run.Pos < to)
                {
                    run.Step(token);
                    for (int i = 0; i < run.Count; i++)
                    {
                        long at = run.Start + i;
                        if (at < start || at >= length) continue;   // before the stretch: only before the take (a trigger ahead), never summed
                        bl[v][at - start] = run.Left[i];
                        br[v][at - start] = run.Right[i];
                    }
                }
            });
            int n = (int)(to - from);
            for (int v = 0; v < runs.Length; v++)
            {
                float[] l = bl[v], r = br[v];
                for (int i = 0; i < n; i++)
                {
                    left[from + i] += l[i];
                    right[from + i] += r[i];
                }

                // what the last step made past the stretch starts the next one; the rest is cleared (a voice writes every sample it reaches)
                Array.Copy(l, n, l, 0, Room - n);
                Array.Copy(r, n, r, 0, Room - n);
                Array.Clear(l, Room - n, n);
                Array.Clear(r, Room - n, n);
            }
        }
    }

    /// <summary>The value of a knob at a block of the module: the curve at that sample of the take, or the fixed value.</summary>
    internal static float Follow(float[]? curve, long pos, int rate, float value) =>
        curve is null || curve.Length == 0 ? value : curve[Math.Clamp(Math.Max(0, pos) * rate / ModuleRate, 0, curve.Length - 1)];

    /// <summary>A sample of the take as a sample of the module (48 kHz), rounded up: a note never sounds before its own sample.</summary>
    internal static long ModuleSample(long sample, int rate) => ((sample * ModuleRate) + rate - 1) / rate;
}
