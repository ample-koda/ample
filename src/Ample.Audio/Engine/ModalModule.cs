using Ample.Audio.Mutable.Elements;
using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Engine;

/// <summary>
/// The modal block's module as a stepper: one block of 16 samples at 32 kHz per <see cref="Step"/>, with the note events on the module's block grid, the
/// voice cycling, the gates of the audio inputs and the sleep of quiet voices. <see cref="ModalRenderer.RenderModule"/> runs it from the first block to the
/// last, the streaming twin (Ample.Audio.Streaming.ModalStream, plan/pulse-live P3) a block at a time as the take plays: one rule, so the two give the same
/// samples. A knob can be turned between two blocks (<see cref="Retune"/>), and a live note joins at the next block.
/// </summary>
internal sealed class ModalModule
{
    private const int Block = ElementsPart.BlockSize;

    private readonly ModalRenderer.Note[] notes;
    private readonly ModalRenderer.ModuleInputs inputs;
    private readonly ElementsPart part;
    private readonly List<(long Block, bool On, int Note)> events = [];
    private readonly int voices;
    private readonly bool[] gates, retriggers, asleep;
    private readonly float[] pitches, strengths;
    private readonly int[] playing, quiet;
    private readonly float[] main = new float[Block], aux = new float[Block], blowIn = new float[Block], strikeIn = new float[Block];
    private ModalRenderer.Knobs k;
    private float fmAmount;
    private float modulation, blowLevel, strikeLevel;
    private int active, e;

    // live notes (W36): pitch and velocity, or a velocity of 0 for a note-off; taken at the next block
    private readonly (int Pitch, int Velocity)[] live = new (int, int)[64];
    private int liveCount;

    /// <summary>Makes the module of a take with its notes (start and length in samples of the take at <paramref name="rate"/>).</summary>
    /// <param name="knobs">The knobs.</param>
    /// <param name="notes">The notes.</param>
    /// <param name="rate">The take's rate.</param>
    /// <param name="seed">The block's seed.</param>
    /// <param name="length">The 32 kHz samples to render (<see cref="ModalRenderer.ModuleLength"/>).</param>
    /// <param name="inputs">The external inputs, or null.</param>
    public ModalModule(ModalRenderer.Knobs knobs, IReadOnlyList<ModalRenderer.Note> notes, int rate, ulong seed, int length, ModalRenderer.ModuleInputs? inputs = null)
    {
        k = knobs;
        this.notes = [.. notes];
        this.inputs = inputs ?? ModalRenderer.ModuleInputs.None;
        Length = length;
        StmRandom random = new();
        random.Seed(seed == 0 ? 0x21u : (uint)(seed ^ (seed >> 32)));
        part = new ElementsPart(k.Voices, random, k.SteadyBow);
        part.Init(k.Model);
        if (k.Serial != 0) part.Seed([k.Serial]);
        SetPatch();

        // note events on the module's block grid: at the same block a note-off comes before a note-on
        for (int n = 0; n < this.notes.Length; n++)
        {
            ModalRenderer.Note note = this.notes[n];
            long start = Math.Max(0, note.Start) * 32000 / rate / Block;
            long end = Math.Max(start + 1, (Math.Max(0, note.Start) + Math.Max(1, note.Held)) * 32000 / rate / Block);
            if (start * Block >= length) continue;
            events.Add((start, true, n));
            events.Add((end, false, n));
        }

        events.Sort((a, b) => a.Block != b.Block ? a.Block.CompareTo(b.Block) : a.On.CompareTo(b.On) != 0 ? a.On.CompareTo(b.On) : a.Note.CompareTo(b.Note));
        voices = k.Voices;
        gates = new bool[voices];
        retriggers = new bool[voices];
        asleep = new bool[voices];
        pitches = new float[voices];
        strengths = new float[voices];
        playing = new int[voices];
        quiet = new int[voices];
        Array.Fill(playing, -1);
        Array.Fill(pitches, 69.0f);
    }

    /// <summary>Gets the 32 kHz samples the module renders.</summary>
    public int Length { get; }

    /// <summary>Gets the first 32 kHz sample of the next block.</summary>
    public int Position { get; private set; }

    /// <summary>Gets whether every block is rendered.</summary>
    public bool Done => Position >= Length;

    /// <summary>Gets the knobs the module plays with now.</summary>
    public ModalRenderer.Knobs Knobs => k;

    /// <summary>Whether <paramref name="other"/> can be played by this module without a new one: the model, the voices, legato and the serial are the same.</summary>
    /// <param name="other">The knobs of another text.</param>
    /// <returns>True when <see cref="Retune"/> takes them.</returns>
    public bool SameShape(ModalRenderer.Knobs other) =>
        other.Model == k.Model && other.Voices == k.Voices && other.Legato == k.Legato && other.Serial == k.Serial;

    /// <summary>Takes new knobs of the same shape (<see cref="SameShape"/>) from the next block on: the sounding voices hear them at once, as the module does.</summary>
    /// <param name="knobs">The knobs.</param>
    public void Retune(ModalRenderer.Knobs knobs)
    {
        if (!SameShape(knobs)) throw new ArgumentException("another model, voice count, legato or serial needs a new module", nameof(knobs));
        k = knobs;
        SetPatch();
    }

    /// <summary>
    /// Starts a module that has not run at the block of 32 kHz sample <paramref name="start"/> instead of at 0: the blocks before it are not computed and
    /// the notes that began before it are not struck (an approximate start of the streaming twin; Build never does this).
    /// </summary>
    /// <param name="start">The 32 kHz sample.</param>
    public void StartAt(int start)
    {
        if (Position != 0) throw new InvalidOperationException("the module already ran");
        int block = Math.Clamp(start, 0, Length) / Block;
        while (e < events.Count && events[e].Block < block) e++;
        Position = block * Block;
    }

    /// <summary>Plays a live note from the next block on (audio thread; no allocation). False when too many wait.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127, or 0 to let go of the pitch.</param>
    /// <returns>Whether it was taken.</returns>
    public bool Live(int pitch, int velocity)
    {
        if (liveCount >= live.Length) return false;
        live[liveCount++] = (pitch, velocity);
        return true;
    }

    /// <summary>Renders the next block: <paramref name="left"/> and <paramref name="right"/> get the outputs after the output stage (SoftLimit).</summary>
    /// <param name="left">At least 16 samples: the module's left output (aux).</param>
    /// <param name="right">At least 16 samples: the module's right output (main).</param>
    /// <returns>How many samples of the block belong to the render (16, fewer for the last block).</returns>
    public int Step(Span<float> left, Span<float> right)
    {
        int start = Position;
        long b = start / Block;
        Array.Clear(retriggers);
        while (e < events.Count && events[e].Block == b)
        {
            (_, bool on, int id) = events[e++];
            if (!on)
            {
                Release(id);
                continue;
            }

            Strike(id, notes[id].Pitch, notes[id].Velocity);
        }

        for (int n = 0; n < liveCount; n++)
        {
            (int pitch, int velocity) = live[n];
            int id = -2 - pitch;   // a live note is known by its pitch
            if (velocity == 0) Release(id);
            else Strike(id, pitch, velocity);
        }

        liveCount = 0;
        Gate(inputs.Blow, start, blowIn, ref blowLevel);
        Gate(inputs.Strike, start, strikeIn, ref strikeLevel);
        if (inputs.Fm is { } fm)
        {
            // the module reads its FM CV once per block and smooths it
            modulation += 0.5f * ((fmAmount * (start < fm.Length ? fm[start] : 0.0f)) - modulation);
        }

        part.Process(gates, pitches, strengths, retriggers, asleep, Math.Clamp(modulation, -60.0f, 60.0f), active, blowIn, strikeIn, main, aux);
        for (int v = 0; v < voices; v++)
        {
            if (gates[v] || asleep[v]) continue;
            quiet[v] = part.IsQuiet(v) ? quiet[v] + 1 : 0;
            if (quiet[v] >= ModalRenderer.SleepBlocks) asleep[v] = true;
        }

        int count = Math.Min(Block, Length - start);
        for (int i = 0; i < count; i++)
        {
            left[i] = StmDsp.SoftLimit(aux[i] * 0.5f);
            right[i] = StmDsp.SoftLimit(main[i] * 0.5f);
        }

        Position = start + Block;
        return count;
    }

    private void Release(int id)
    {
        int v = Array.IndexOf(playing, id);
        if (v < 0) return;
        playing[v] = -1;
        gates[v] = false;

        // The Ominous voice adds a strength above 0.5 to its level as a held pressure: the pressure ends with the note, or the voice would never fall silent.
        if (k.Model == ResonatorModel.Ominous) strengths[v] = 0.5f;
    }

    private void Strike(int id, float pitch, int velocity)
    {
        // When a new note is played, cycle to the next voice (Part::Process).
        active = (active + 1) % voices;
        retriggers[active] = !k.Legato || !gates[active];
        playing[active] = id;
        gates[active] = true;
        asleep[active] = false;
        quiet[active] = 0;
        pitches[active] = pitch;
        strengths[active] = ModalRenderer.Strength(velocity, k.Velocity);
    }

    private void SetPatch()
    {
        ElementsPatch p = part.Patch;
        p.ExciterEnvelopeShape = k.Contour;
        p.ExciterBowLevel = k.Bow;
        p.ExciterBowTimbre = k.BowTimbre;
        p.ExciterBlowLevel = k.Blow;
        p.ExciterBlowMeta = k.Flow;
        p.ExciterBlowTimbre = k.BlowTimbre;
        p.ExciterStrikeLevel = k.Strike;
        p.ExciterStrikeMeta = k.Mallet;
        p.ExciterStrikeTimbre = k.StrikeTimbre;
        p.ResonatorGeometry = k.Geometry;
        p.ResonatorBrightness = k.Brightness;
        p.ResonatorDamping = k.Damping;
        p.ResonatorPosition = k.Position;
        p.Space = k.Space;
        p.BowSpeak = k.BowSpeak;

        // the FM attenuverter of the module: a quartic bipolar law up to 3.3, times 49.5 semitones
        fmAmount = k.Fm * k.Fm * k.Fm * k.Fm * 3.3f * (k.Fm < 0 ? -1.0f : 1.0f) * 49.5f;
    }

    // the noise gate of the module's audio inputs: a level follower (fast up, slow down); below -80 dB the gain falls with the level
    private static void Gate(float[]? input, int start, float[] block, ref float level)
    {
        const float threshold = 0.0001f;
        if (input is null) return;
        for (int i = 0; i < block.Length; i++)
        {
            float sample = start + i < input.Length ? input[start + i] : 0.0f;
            float error = (sample * sample) - level;
            level += error * (error > 0.0f ? 0.1f : 0.0001f);
            float gain = level <= threshold ? (1.0f / threshold) * level : 1.0f;
            block[i] = gain * sample;
        }
    }
}
