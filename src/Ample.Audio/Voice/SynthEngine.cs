using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>One envelope of the instrument (<c>env N</c>): a DAHDSR or a multi-point envelope, and the form of its output.</summary>
/// <param name="Adsr">The DAHDSR envelope, or null when <paramref name="Multi"/> is used.</param>
/// <param name="Multi">The multi-point envelope, or null.</param>
/// <param name="Bipolar">The output runs -1..1 instead of 0..1.</param>
/// <param name="Invert">The output is turned upside down.</param>
public sealed record EnvDef(EnvelopeSpec? Adsr, MultiEnvelopeSpec? Multi = null, bool Bipolar = false, bool Invert = false);

/// <summary>One filter of the instrument: its options and the envelope that moves its cutoff.</summary>
/// <param name="Spec">The options.</param>
/// <param name="Env">The routed envelope (1-based) whose level the envelope amount takes.</param>
/// <param name="CutoffCurve">The cutoff as written when it is a curve (auto, lfo, env), or null; <see cref="FilterSpec.Cutoff"/> is then not read.</param>
/// <param name="ResonanceCurve">As <paramref name="CutoffCurve"/>, for the resonance.</param>
public sealed record FilterDef(FilterSpec Spec, int Env, string? CutoffCurve = null, string? ResonanceCurve = null);

/// <summary>
/// An instrument of the synth 2.0 (plan instrument-depth ID06), everything the sections of a block say: voice handling, accent, the oscillators with their unison,
/// the filters and their routing, the amplifier envelope, the routed envelopes and LFOs, the macros and the modulation matrix.
/// </summary>
/// <param name="Voice">Voice handling.</param>
/// <param name="Accent">Accent.</param>
/// <param name="Oscillators">1 to 8 oscillators.</param>
/// <param name="OscillatorFilter">Per oscillator, which filter it feeds with the split routing (1 or 2); with the other routings the sound is the sum.</param>
/// <param name="Filters">0 to 3 filters.</param>
/// <param name="FilterRouting">serial, parallel or split.</param>
/// <param name="FilterMix">The wet part of the filters, 0..100 %.</param>
/// <param name="Amp">The amplifier envelope.</param>
/// <param name="Envelopes">The routed envelopes (env 1..8) by index; a null one is not written and gives 0.</param>
/// <param name="Lfos">The LFOs (lfo 1..8) by index; a null one is not written and gives 0.</param>
/// <param name="Mods">The modulation matrix.</param>
/// <param name="Macros">The macros (1..8).</param>
/// <param name="GainDb">The level of the instrument.</param>
/// <param name="FollowAttackMs">The attack of the envelope follower on the sidechain.</param>
/// <param name="FollowReleaseMs">The release of the envelope follower.</param>
/// <param name="Fm">The FM operators, or null; they sound beside the oscillators, each into the filter it names or past the filters.</param>
/// <param name="DcBlockHz">The cutoff of a one-pole high-pass after the oscillators, or 0 for none.</param>
/// <param name="StartOffset">Frames every note starts later.</param>
/// <param name="StartNearest">A note starts at the nearest frame of its time instead of the frame before.</param>
/// <param name="Volume">The gain of the volume (after its curve), 0..1.</param>
/// <param name="Shaper">The waveshaper, or null; it works before or after the filters.</param>
/// <param name="TuningFile">The Scala file of the project that tunes the keys, or "" for equal temperament.</param>
/// <param name="TuningRoot">The key that keeps its pitch in that tuning.</param>
/// <param name="Tuning">The tuning, read from <paramref name="TuningFile"/> by the renderer; null for equal temperament.</param>
public sealed record SynthPatch(
    VoiceSettings Voice,
    AccentSpec Accent,
    IReadOnlyList<OscillatorSpec> Oscillators,
    IReadOnlyList<int> OscillatorFilter,
    IReadOnlyList<FilterDef> Filters,
    string FilterRouting,
    double FilterMix,
    EnvelopeSpec Amp,
    IReadOnlyList<EnvDef?> Envelopes,
    IReadOnlyList<LfoSpec?> Lfos,
    IReadOnlyList<ModSlot> Mods,
    IReadOnlyList<MacroSpec> Macros,
    double GainDb = -6,
    double FollowAttackMs = 5,
    double FollowReleaseMs = 100,
    FmSpec? Fm = null,
    double DcBlockHz = 0,
    long StartOffset = 0,
    bool StartNearest = false,
    double Volume = 1,
    ShaperSpec? Shaper = null,
    string TuningFile = "",
    int TuningRoot = 60,
    VoiceTuning? Tuning = null);

/// <summary>A note for the instrument.</summary>
/// <param name="Start">The first frame, relative to the take.</param>
/// <param name="Held">How many frames the gate is held.</param>
/// <param name="Pitch">The note.</param>
/// <param name="Velocity">1..127.</param>
/// <param name="Pan">-100..100.</param>
/// <param name="Fine">Cents.</param>
/// <param name="ReleaseMs">The release of this note, or -1 for the envelope's own.</param>
/// <param name="Cut">100 leaves the filters as they are, below it closes them (the per-note cut mark): six octaves at 0.</param>
/// <param name="Slide">The pitch path of a slide, (start frame, end frame, pitch), or null.</param>
/// <param name="X">The per-note x, 0..1.</param>
/// <param name="Y">The per-note y, 0..1.</param>
/// <param name="Pressure">The per-note pressure, 0..1.</param>
/// <param name="Timbre">The per-note timbre, -1..1 (the mark 0..100 percent around its middle, 50).</param>
/// <param name="GainDb">The level of this note in dB; 0 leaves it as it is.</param>
/// <param name="Curves">The curves inside the note, or null.</param>
/// <param name="Channel">The MIDI channel, for what a new note does to the one before it on its channel.</param>
public sealed record SynthNoteIn(
    long Start, long Held, int Pitch, int Velocity, int Pan = 0, int Fine = 0, int ReleaseMs = -1, int Cut = 100,
    IReadOnlyList<(int Start, int End, int Pitch)>? Slide = null, double X = 0, double Y = 0, double Pressure = 0, double Timbre = 0, double GainDb = 0,
    ExpressionCurves? Curves = null, int Channel = 0);

/// <summary>The curves inside one note (ID07): points of (micro-beats from the note start, value), per lane; null for a lane without a curve.</summary>
/// <param name="Pitch">Cents.</param>
/// <param name="X">Percent.</param>
/// <param name="Y">Percent.</param>
/// <param name="Pressure">Percent.</param>
/// <param name="Timbre">Percent, 50 in the middle.</param>
public sealed record ExpressionCurves(
    IReadOnlyList<(long Micro, int Value)>? Pitch = null, IReadOnlyList<(long Micro, int Value)>? X = null, IReadOnlyList<(long Micro, int Value)>? Y = null,
    IReadOnlyList<(long Micro, int Value)>? Pressure = null, IReadOnlyList<(long Micro, int Value)>? Timbre = null);

/// <summary>
/// The synth 2.0 (plan instrument-depth ID06): the voice allocator decides which notes sound where, and every voice runs the oscillators with unison (ID02), the
/// filters (ID03), the envelopes and LFOs (ID04) and the modulation matrix (ID05), then the amplifier envelope. Deterministic: closed-form envelopes and LFOs, sines
/// and exponentials from <see cref="EngineMath"/>, noise and random from the song seed. A note that continues a voice (legato, glide) is rendered in one piece, so
/// the wave goes on without a click. What the matrix moves per frame: the oscillator options (<see cref="OscillatorLanes"/>), the cutoff, resonance, drive, gain and
/// vowel of the filters, the filter mix, the level, pan and pitch of the amplifier and the depth of an LFO (from the frame before). What is read once when a note
/// starts: the times and the sustain of the routed envelopes and the rate and pulse width of an LFO. JavaScript twin: <c>renderSynth</c> in web/lib/voice-synth.mjs;
/// shared corpus spec-tests/voice-synth/cases.json.
/// </summary>
public static partial class SynthEngine
{
    internal sealed class Prepared(
        SynthPatch patch, VoiceSettings settings, IReadOnlyList<VoiceSegment> segments, IReadOnlyList<(long EnvelopeStart, long GateOff, double StartLevel)> times,
        IReadOnlyList<SynthNoteIn> notes, int[] noteIndexOf, int rate, ulong seed, double bpm, int beatsPerBar, long songStart, double[] follow, IReadOnlyDictionary<string, Wavetable>? tables,
        IReadOnlyDictionary<int, SampleRecording>? samples,
        IReadOnlyDictionary<int, SampleRecording>? operatorSamples,
        IReadOnlyList<(double[]? Cutoff, double[]? Resonance)>? filterCurves, CcLanes? cc)
    {
        public SynthPatch Patch = patch;
        public CcLanes? Cc = cc;
        public VoiceSettings Settings = settings;
        public IReadOnlyList<VoiceSegment> Segments = segments;
        public IReadOnlyList<(long EnvelopeStart, long GateOff, double StartLevel)> Times = times;
        public IReadOnlyList<SynthNoteIn> Notes = notes;
        public int[] NoteIndexOf = noteIndexOf;
        public int Rate = rate;
        public ulong Seed = seed;
        public double Bpm = bpm;
        public int BeatsPerBar = beatsPerBar;
        public long SongStart = songStart;
        public double[] Follow = follow;
        public IReadOnlyDictionary<string, Wavetable>? Tables = tables;
        public IReadOnlyDictionary<int, SampleRecording>? Samples = samples;
        public IReadOnlyDictionary<int, SampleRecording>? OperatorSamples = operatorSamples;
        public IReadOnlyList<(double[]? Cutoff, double[]? Resonance)>? FilterCurves = filterCurves;
    }

    /// <summary>Renders the notes into stereo doubles.</summary>
    /// <param name="patch">The instrument.</param>
    /// <param name="notes">The notes.</param>
    /// <param name="frames">The length of the take.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="seed">The seed of the block.</param>
    /// <param name="bpm">The tempo (LFO sync).</param>
    /// <param name="beatsPerBar">The beats of a bar (LFO sync).</param>
    /// <param name="songStart">The frame of the song the take starts at (free-running LFOs run on the song clock).</param>
    /// <param name="sidechain">The audio input the envelope follower listens to (mono, -1..1), or null.</param>
    /// <param name="tables">Wavetables of the project by name.</param>
    /// <param name="samples">Samples of sample oscillators by oscillator index.</param>
    /// <param name="operatorSamples">Samples of sample operators by operator index.</param>
    /// <param name="filterCurves">Per filter, the cutoff (Hz) and resonance (%) of the curves of the song at every frame of the take, or null.</param>
    /// <param name="cc">The controllers of the clip per frame of the take (the sources cc0 to cc127; 0 where the clip writes none), or null.</param>
    /// <returns>Left and right.</returns>
    public static (double[] Left, double[] Right) Render(
        SynthPatch patch, IReadOnlyList<SynthNoteIn> notes, int frames, int rate, ulong seed, double bpm = 120, int beatsPerBar = 4, long songStart = 0,
        double[]? sidechain = null, IReadOnlyDictionary<string, Wavetable>? tables = null, IReadOnlyDictionary<int, SampleRecording>? samples = null,
        IReadOnlyDictionary<int, SampleRecording>? operatorSamples = null, IReadOnlyList<(double[]? Cutoff, double[]? Resonance)>? filterCurves = null, CcLanes? cc = null) =>
        Render(patch, notes, frames, rate, seed, bpm, beatsPerBar, songStart, sidechain, tables, samples, operatorSamples, filterCurves, cc, null);

    /// <summary>As the public Render, with every chain given in pieces of the sizes <paramref name="pieces"/> gives (at most <see cref="MaxPiece"/>),
    /// or in one call when it is null: the test that a voice that goes on is the take.</summary>
    internal static (double[] Left, double[] Right) Render(
        SynthPatch patch, IReadOnlyList<SynthNoteIn> notes, int frames, int rate, ulong seed, double bpm, int beatsPerBar, long songStart,
        double[]? sidechain, IReadOnlyDictionary<string, Wavetable>? tables, IReadOnlyDictionary<int, SampleRecording>? samples,
        IReadOnlyDictionary<int, SampleRecording>? operatorSamples, IReadOnlyList<(double[]? Cutoff, double[]? Resonance)>? filterCurves, CcLanes? cc, Func<int>? pieces)
    {
        double[] left = new double[Math.Max(0, frames)], right = new double[Math.Max(0, frames)];
        if (Plan(patch, notes, frames, rate, seed, bpm, beatsPerBar, songStart, sidechain, tables, samples, operatorSamples, filterCurves, cc) is not { } take) return (left, right);
        foreach (ChainPlan c in take.Chains) RenderChain(take.P!, c.Chain, c.Amp, c.From, c.To, c.LastEnd, c.Declick, left, right, pieces, c.FadeAt, c.FadeFrames);
        return (left, right);
    }

    /// <summary>The chains of a take as the build plays them, in the order it adds them (the live twin adds them in the same order, so its sums are the build's).</summary>
    internal static Take? Plan(
        SynthPatch patch, IReadOnlyList<SynthNoteIn> notes, int frames, int rate, ulong seed, double bpm, int beatsPerBar, long songStart,
        double[]? sidechain, IReadOnlyDictionary<string, Wavetable>? tables, IReadOnlyDictionary<int, SampleRecording>? samples,
        IReadOnlyDictionary<int, SampleRecording>? operatorSamples, IReadOnlyList<(double[]? Cutoff, double[]? Resonance)>? filterCurves, CcLanes? cc)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(notes);
        if (frames <= 0) return null;   // a take without notes has no chains: the live twin still plays live notes from its patch
        double releaseMs = Math.Max(0, patch.Amp.Release) + (patch.Amp.NoteEnd == "nectar" ? EnvelopeSpec.NectarTailLengthMs : 0);
        long ampRelease = (long)Math.Ceiling(releaseMs * rate / 1000.0);
        VoiceSettings settings = patch.Voice with
        {
            ReleaseFrames = ampRelease,
            AccentThreshold = patch.Accent.Threshold,
            FadeFrames = (long)Math.Round((patch.Voice.Rules?.FadeOutMs ?? 0) * rate / 1000.0),
        };
        List<VoiceEvent> events = [];
        for (int i = 0; i < notes.Count; i++)
        {
            SynthNoteIn n = notes[i];
            events.Add(new VoiceEvent(n.Start, VoiceEventKind.On, n.Pitch, n.Velocity, n.Channel, i));
            events.Add(new VoiceEvent(n.Start + Math.Max(1, n.Held), VoiceEventKind.Off, n.Pitch, 0, n.Channel, i));
        }

        IReadOnlyList<VoiceSegment> segments = VoiceAllocator.Allocate(events, settings);
        Dictionary<(long, int), int> noteOf = [];
        for (int i = 0; i < notes.Count; i++) noteOf.TryAdd((notes[i].Start, notes[i].Pitch), i);
        int[] noteIndexOf = [.. segments.Select(s => s.Source >= 0 ? s.Source : noteOf.TryGetValue((s.Start, s.Note), out int i) ? i : 0)];
        IReadOnlyList<(long EnvelopeStart, long GateOff, double StartLevel)> times = VoiceEngine.EnvelopeTimes(segments, patch.Amp, rate);
        Prepared p = new(patch, settings, segments, times, notes, noteIndexOf, rate, seed, bpm, beatsPerBar, songStart, Follow(patch, sidechain, frames, rate),
            tables, samples, operatorSamples, filterCurves, cc);
        long declick = Math.Max(1, (long)Math.Round(VoiceEngine.DeclickMs * rate / 1000.0));
        // chains: the stretches of one voice that share an envelope start are one piece of sound (legato notes and glides)
        List<List<int>> chains = [];
        Dictionary<(int, long), int> chainOf = [];
        for (int i = 0; i < segments.Count; i++)
        {
            (int, long) key = (segments[i].Slot, times[i].EnvelopeStart);
            if (!chainOf.TryGetValue(key, out int c))
            {
                c = chains.Count;
                chainOf[key] = c;
                chains.Add([]);
            }

            chains[c].Add(i);
        }

        int[] next = new int[segments.Count];
        Dictionary<int, int> following = [];
        for (int i = segments.Count - 1; i >= 0; i--)
        {
            next[i] = following.TryGetValue(segments[i].Slot, out int nx) ? nx : -1;
            following[segments[i].Slot] = i;
        }

        List<ChainPlan> planned = [];
        foreach (List<int> chain in chains)
        {
            VoiceSegment first = segments[chain[0]], last = segments[chain[^1]];
            SynthNoteIn lead = notes[noteIndexOf[chain[0]]];
            EnvelopeSpec amp = lead.ReleaseMs >= 0 ? patch.Amp with { Release = lead.ReleaseMs } : patch.Amp;
            long release = (long)Math.Ceiling(((Math.Max(0, amp.Release) * 4) + (amp.NoteEnd == "nectar" ? EnvelopeSpec.NectarTailLengthMs : 0)) * rate / 1000.0);
            int after = next[chain[^1]];
            bool fade = last.Cut || (after >= 0 && segments[after].Start == last.End && times[after].EnvelopeStart == segments[after].Start && times[after].StartLevel == 0);
            long cut = fade ? last.End + declick : last.End;
            if (last.FadeAt != long.MaxValue) cut = Math.Min(cut, last.FadeAt + settings.FadeFrames);   // a new note made it fade
            long end = Math.Min(cut, last.GateOff == long.MaxValue ? long.MaxValue : last.GateOff + release);
            long from = Math.Max(0, first.Start), to = Math.Min(end, frames);
            if (to <= from) continue;
            planned.Add(new ChainPlan(chain, amp, from, to, last.End, fade ? declick : 0, last.FadeAt, settings.FadeFrames));
        }

        return new Take(p, planned, frames);
    }

    private static double[] Follow(SynthPatch patch, double[]? sidechain, int frames, int rate)
    {
        if (sidechain is null) return NoFollow;   // read as Follow[Math.Min(f, Length - 1)]: one zero is every frame
        double[] follow = new double[Math.Max(0, frames)];
        EnvelopeFollower f = new(patch.FollowAttackMs, patch.FollowReleaseMs, rate);
        for (int i = 0; i < follow.Length; i++) follow[i] = f.Process(i < sidechain.Length ? sidechain[i] : 0);
        return follow;
    }

    private static readonly double[] NoFollow = [0];

    // the level of a routed envelope (raw, 0..1) and its output form
    internal static double RawEnv(EnvDef? def, long frame, long gateRel, int rate, VoiceSegment seg)
    {
        if (def is null) return 0;
        if (def.Multi is not null) return Modulators.Level(def.Multi, frame, gateRel, rate, 0);
        return def.Adsr is null ? 0 : Envelope.Level(def.Adsr, frame, gateRel, rate, seg.Velocity, seg.Note, 0);
    }

    // the controllers the slots read (as a source or via), each one read from the clip at a frame of the take
    private static void FillCc(double[] values, (int Index, int Number)[] used, CcLanes? cc, long frame)
    {
        foreach ((int index, int number) in used) values[index] = cc?.Value(number, frame, 0) ?? 0;
    }

    private static (int Index, int Number)[] CcUsed(IReadOnlyList<ModSlot> mods) =>
    [
        .. mods.SelectMany(m => new[] { m.Source, m.Via }).Where(s => s is { Length: > 2 } && s.StartsWith("cc", StringComparison.Ordinal) && char.IsAsciiDigit(s[2])).Distinct()
            .Select(s => (ModSources.Index(s), int.Parse(s[2..], System.Globalization.CultureInfo.InvariantCulture))),
    ];

    // the places of the sources in the values array, looked up once (the render loops run per frame)
    private static readonly int SrcVelocity = ModSources.Index("velocity"), SrcReleaseVelocity = ModSources.Index("release-velocity"), SrcKey = ModSources.Index("key"),
        SrcX = ModSources.Index("x"), SrcY = ModSources.Index("y"), SrcPressure = ModSources.Index("pressure"), SrcTimbre = ModSources.Index("timbre"),
        SrcRandom = ModSources.Index("random"), SrcConstant = ModSources.Index("constant"), SrcAccent = ModSources.Index("accent"), SrcAge = ModSources.Index("age"),
        SrcFollow = ModSources.Index("follow");

    // the sources of a note: they change only where the segment changes, so the main pass fills them once per segment
    private static void FillNote(double[] values, SynthPatch patch, VoiceSegment seg, SynthNoteIn note, double random)
    {
        values[SrcVelocity] = seg.Velocity / 127.0;
        values[SrcReleaseVelocity] = seg.Velocity / 127.0;
        values[SrcKey] = ModSources.Key(seg.Note);
        values[SrcX] = note.X;
        values[SrcY] = note.Y;
        values[SrcPressure] = note.Pressure;
        values[SrcTimbre] = note.Timbre;
        values[SrcRandom] = random;
        values[SrcConstant] = 1;
        values[SrcAccent] = patch.Accent.Value(seg.Velocity);
        for (int m = 0; m < 8; m++) values[MacroSource[m]] = m < patch.Macros.Count ? patch.Macros[m].Value : 0;
    }

    // runs at every frame: the names are looked up once here, not built per frame (the voice-engine buffer review)
    private static readonly int[] MacroSource = [.. Enumerable.Range(1, 8).Select(k => ModSources.Index("macro" + k))];
    private static readonly string[] DepthPath = [.. Enumerable.Range(1, 8).Select(k => $"lfo{k}.depth")];

    private static readonly int[] EnvSource = [.. Enumerable.Range(1, 8).Select(k => ModSources.Index("env" + k))];
    private static readonly int[] LfoSource = [.. Enumerable.Range(1, 8).Select(k => ModSources.Index("lfo" + k))];

    private static double? Offset(ModMatrix m, string path) => m.Destinations.Contains(path) ? m.OffsetOf(path) : null;

    // the frame-sized work buffers of a chain come from the shared pool (the voice-engine buffer review): longer than asked and cleared over the frames used,
    // so every reader keeps to the frames of the chain; they go back when the chain is done
    /// <summary>The most frames of a piece in the Render that takes pieces.</summary>
    internal const int MaxPiece = 1024;

    // one chain over all its frames: a voice that goes on, in one call or in pieces
    private static void RenderChain(
        Prepared p, List<int> chain, EnvelopeSpec amp, long from, long to, long lastEnd, long declick, double[] left, double[] right, Func<int>? pieces,
        long fadeAt = long.MaxValue, long fadeFrames = 0)
    {
        int n = checked((int)(to - from));
        using ChainVoice voice = new(p, chain, amp, from, n, lastEnd, declick, pieces is null ? n : MaxPiece) { FadeAt = fadeAt, FadeFrames = fadeFrames };
        if (pieces is null)
        {
            voice.Next(n, left, right, (int)from);
            return;
        }

        for (int done = 0; done < n;)
        {
            int size = Math.Min(n - done, Math.Clamp(pieces(), 1, MaxPiece));
            voice.Next(size, left, right, (int)from + done);
            done += size;
        }
    }
}
