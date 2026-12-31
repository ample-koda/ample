using System.Buffers;
using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// One synthesized drum sound of the <c>drum-voice</c> block (plan note-tools NT9): a tone, a noise and a click layer, added up, shaped by the amp envelope,
/// then drive and level. Built from the voice engine only (owner decision): <see cref="Oscillators"/> for the tone and the seeded noise, <see cref="Filters"/>
/// for the noise filter, <see cref="Envelope"/> for every decay. JavaScript twin: <c>renderDrumVoice</c> in web/lib/drum-voice.mjs.
/// </summary>
/// <param name="ToneWave">sine, triangle or square; the "boom" of a kick, the body of a snare or a tom.</param>
/// <param name="ToneLevel">The level of the tone, 0..1 (0: no tone).</param>
/// <param name="PitchStart">The pitch the tone starts at, in Hz.</param>
/// <param name="PitchEnd">The pitch it falls to, in Hz.</param>
/// <param name="PitchDecayMs">How fast it falls (the time to fall about two thirds of the way).</param>
/// <param name="ToneDecayMs">How long the tone lasts.</param>
/// <param name="NoiseColor">white or pink.</param>
/// <param name="NoiseLevel">The level of the noise, 0..1 (0: no noise): the rattle of a snare, a hat, a clap.</param>
/// <param name="NoiseFilter">lowpass, highpass or bandpass.</param>
/// <param name="NoiseCutoff">The cutoff of the noise filter in Hz.</param>
/// <param name="NoiseResonance">Its resonance, 0..100 %.</param>
/// <param name="NoiseDecayMs">How long the noise lasts.</param>
/// <param name="ClickLevel">The level of the click, 0..1 (0: no click): a very short transient for the attack.</param>
/// <param name="ClickMs">How long the click lasts.</param>
/// <param name="AttackMs">The attack of the whole sound.</param>
/// <param name="DecayMs">The decay of the whole sound.</param>
/// <param name="Drive">Saturation of the whole sound, 0..100 %.</param>
/// <param name="LevelDb">The level of the whole sound in dB.</param>
/// <param name="Bursts">How often the noise starts again (a clap: 3 or 4), 1..8.</param>
/// <param name="SpreadMs">The time between the bursts.</param>
/// <param name="NoiseCutoffEnd">The cutoff the noise filter moves to, in Hz, or null (a fixed cutoff): the cutoff falls from <c>NoiseCutoff</c> to this, as the pitch of the tone.</param>
/// <param name="NoiseCutoffDecayMs">How fast the cutoff moves (the time to cover about two thirds of the way).</param>
/// <param name="Modes">More tones at a ratio of the pitch of the tone (up to <see cref="DrumVoice.MaxModes"/>), or null: the parts of a membrane, the bell of a ride.</param>
/// <param name="Metal">A bank of detuned squares through a high-pass and a band-pass (hats and cymbals), or null.</param>
/// <param name="GainDb">A gain in dB on top of the level: the level replaces that of a preset, the gain is added to it.</param>
public sealed record DrumVoiceSpec(
    string ToneWave = "sine",
    double ToneLevel = 1,
    double PitchStart = 55,
    double PitchEnd = 45,
    double PitchDecayMs = 60,
    double ToneDecayMs = 900,
    string NoiseColor = "white",
    double NoiseLevel = 0,
    string NoiseFilter = "bandpass",
    double NoiseCutoff = 5000,
    double NoiseResonance = 0,
    double NoiseDecayMs = 150,
    double ClickLevel = 0,
    double ClickMs = 2,
    double AttackMs = 0,
    double DecayMs = 900,
    double Drive = 0,
    double LevelDb = 0,
    int Bursts = 1,
    double SpreadMs = 10,
    double? NoiseCutoffEnd = null,
    double NoiseCutoffDecayMs = 60,
    IReadOnlyList<DrumMode>? Modes = null,
    DrumMetal? Metal = null,
    double GainDb = 0);

/// <summary>One more tone of a voice: a sine at <see cref="Ratio"/> times the pitch of the tone (it follows the pitch drop), with its own level and decay.</summary>
/// <param name="Ratio">The frequency relative to the tone, 0.1..16.</param>
/// <param name="Level">The level, 0..1.</param>
/// <param name="DecayMs">How long it lasts (0: no decay of its own, the amp decay ends it).</param>
public sealed record DrumMode(double Ratio = 1, double Level = 1, double DecayMs = 300);

/// <summary>
/// The metal layer of a voice: detuned squares at <see cref="BaseHz"/> times each ratio (the classic six of a drum machine by default), added up and sent through a
/// high-pass and a band-pass, with its own attack and decay.
/// </summary>
/// <param name="BaseHz">The frequency the ratios multiply, 20..20000 Hz.</param>
/// <param name="Ratios">The ratios (1 to <see cref="DrumVoice.MaxMetalOscillators"/>), or null for the classic six.</param>
/// <param name="Level">The level, 0..1 (0: no metal).</param>
/// <param name="AttackMs">The attack.</param>
/// <param name="DecayMs">The decay (0: no decay of its own, the amp decay ends it).</param>
/// <param name="HighpassHz">The cutoff of the high-pass, or 0 for none.</param>
/// <param name="HighpassResonance">Its resonance, 0..100 %.</param>
/// <param name="BandpassHz">The centre of the band-pass, or 0 for none.</param>
/// <param name="BandpassResonance">Its resonance, 0..100 % (the width of the band).</param>
/// <param name="Punch">An extra level at the start, 0..5 (1: twice as loud), that falls with <see cref="PunchDecayMs"/>.</param>
/// <param name="PunchDecayMs">How fast the extra level falls.</param>
public sealed record DrumMetal(
    double BaseHz = 350,
    IReadOnlyList<double>? Ratios = null,
    double Level = 1,
    double AttackMs = 0.5,
    double DecayMs = 100,
    double HighpassHz = 7000,
    double HighpassResonance = 30,
    double BandpassHz = 10000,
    double BandpassResonance = 60,
    double Punch = 0,
    double PunchDecayMs = 30);

/// <summary>Renders a drum voice (<see cref="DrumVoiceSpec"/>).</summary>
public static class DrumVoice
{
    /// <summary>The longest a hit sounds, in seconds (a kick that falls for two seconds still fits).</summary>
    public const double MaxSeconds = 4;

    /// <summary>The most modes (more tones) of a voice.</summary>
    public const int MaxModes = 6;

    /// <summary>The most squares of the metal layer.</summary>
    public const int MaxMetalOscillators = 8;

    /// <summary>The classic six ratios of the metal layer (205.3, 304.4, 369.6, 522.7, 540 and 800 Hz of a drum machine, as multiples of the first).</summary>
    public static readonly IReadOnlyList<double> ClassicMetalRatios = [.. new[] { 205.3, 304.4, 369.6, 522.7, 540.0, 800.0 }.Select(f => f / 205.3)];

    /// <summary>The presets (plan note-tools NT9): 808 and 909 kick, snare, clap, closed and open hat, tom, cowbell and rim, three chip drums, two odd ones,
    /// and the acoustic pieces pedal-hat, china, rimshot, cross-stick, ride-bow, ride-bell and crash.
    /// The JavaScript twin has the same table (DRUM_VOICE_PRESETS); the shared corpus renders every preset in both.</summary>
    public static readonly IReadOnlyDictionary<string, DrumVoiceSpec> Presets = new Dictionary<string, DrumVoiceSpec>(StringComparer.Ordinal)
    {
        ["808-kick"] = new(PitchStart: 120, PitchEnd: 48, PitchDecayMs: 40, ToneDecayMs: 900, ClickLevel: 0.15, DecayMs: 900, LevelDb: -1),
        ["808-snare"] = new(ToneWave: "triangle", ToneLevel: 0.5, PitchStart: 330, PitchEnd: 180, PitchDecayMs: 20, ToneDecayMs: 120, NoiseLevel: 0.6,
            NoiseFilter: "highpass", NoiseCutoff: 1500, NoiseDecayMs: 180, DecayMs: 250),
        ["808-clap"] = new(ToneLevel: 0, NoiseLevel: 0.9, NoiseFilter: "bandpass", NoiseCutoff: 1200, NoiseResonance: 30, NoiseDecayMs: 220, Bursts: 4, SpreadMs: 9, DecayMs: 400, LevelDb: 9),
        ["808-hat"] = new(ToneLevel: 0, NoiseLevel: 0.8, NoiseFilter: "highpass", NoiseCutoff: 7000, NoiseDecayMs: 40, DecayMs: 60),
        ["808-open-hat"] = new(ToneLevel: 0, NoiseLevel: 0.8, NoiseFilter: "highpass", NoiseCutoff: 7000, NoiseDecayMs: 350, DecayMs: 400),
        ["808-tom"] = new(PitchStart: 220, PitchEnd: 150, PitchDecayMs: 80, ToneDecayMs: 400, ClickLevel: 0.05, DecayMs: 450),
        ["808-cowbell"] = new(ToneWave: "square", ToneLevel: 0.6, PitchStart: 560, PitchEnd: 540, PitchDecayMs: 10, ToneDecayMs: 300, DecayMs: 300),
        ["808-rim"] = new(ToneWave: "triangle", PitchStart: 1700, PitchEnd: 1600, PitchDecayMs: 5, ToneDecayMs: 25, ClickLevel: 0.3, NoiseLevel: 0.2,
            NoiseFilter: "highpass", NoiseCutoff: 3000, NoiseDecayMs: 20, DecayMs: 40),
        ["909-kick"] = new(PitchStart: 180, PitchEnd: 50, PitchDecayMs: 30, ToneDecayMs: 500, ClickLevel: 0.4, ClickMs: 3, Drive: 30, DecayMs: 500),
        ["909-snare"] = new(ToneWave: "triangle", ToneLevel: 0.6, PitchStart: 220, PitchEnd: 190, PitchDecayMs: 15, ToneDecayMs: 100, NoiseLevel: 0.8,
            NoiseFilter: "highpass", NoiseCutoff: 2500, NoiseDecayMs: 200, DecayMs: 260),
        ["909-clap"] = new(ToneLevel: 0, NoiseLevel: 0.9, NoiseFilter: "bandpass", NoiseCutoff: 1500, NoiseResonance: 30, NoiseDecayMs: 200, Bursts: 3, SpreadMs: 11, DecayMs: 300, LevelDb: 9),
        ["909-hat"] = new(ToneLevel: 0, NoiseLevel: 0.9, NoiseFilter: "highpass", NoiseCutoff: 9000, NoiseResonance: 20, NoiseDecayMs: 50, DecayMs: 70),
        ["909-open-hat"] = new(ToneLevel: 0, NoiseLevel: 0.9, NoiseFilter: "highpass", NoiseCutoff: 9000, NoiseResonance: 20, NoiseDecayMs: 300, DecayMs: 350),
        ["chip-kick"] = new(ToneWave: "square", PitchStart: 200, PitchEnd: 60, PitchDecayMs: 25, ToneDecayMs: 150, DecayMs: 150),
        ["chip-snare"] = new(ToneWave: "square", ToneLevel: 0.3, PitchStart: 400, PitchEnd: 300, PitchDecayMs: 10, ToneDecayMs: 60, NoiseLevel: 0.7,
            NoiseFilter: "lowpass", NoiseCutoff: 6000, NoiseDecayMs: 120, DecayMs: 140),
        ["chip-hat"] = new(ToneLevel: 0, NoiseLevel: 0.6, NoiseFilter: "highpass", NoiseCutoff: 8000, NoiseDecayMs: 30, DecayMs: 40),
        ["long-kick"] = new(PitchStart: 90, PitchEnd: 30, PitchDecayMs: 900, ToneDecayMs: 2000, DecayMs: 2000),
        ["noise-snare"] = new(ToneLevel: 0, NoiseColor: "pink", NoiseLevel: 0.9, NoiseFilter: "bandpass", NoiseCutoff: 2000, NoiseDecayMs: 250, DecayMs: 260, LevelDb: 12),
        // acoustic kit pieces: a foot hat, a china, a rimshot and a cross-stick, and cymbals with their own layers (a ride bow and bell, a crash that blooms)
        ["pedal-hat"] = new(ToneWave: "triangle", ToneLevel: 0.15, PitchStart: 420, PitchEnd: 380, PitchDecayMs: 5, ToneDecayMs: 12, NoiseLevel: 0.5,
            NoiseFilter: "bandpass", NoiseCutoff: 6500, NoiseResonance: 15, NoiseDecayMs: 35, ClickLevel: 0.1, ClickMs: 1, DecayMs: 60, LevelDb: 4,
            Metal: new(BaseHz: 370, Level: 0.6, AttackMs: 0.3, DecayMs: 30, HighpassHz: 5000, HighpassResonance: 30,
                BandpassHz: 8500, BandpassResonance: 40, Punch: 0, PunchDecayMs: 30)),
        ["china"] = new(ToneLevel: 0, NoiseLevel: 0.35, NoiseFilter: "bandpass", NoiseCutoff: 3500, NoiseResonance: 25, NoiseDecayMs: 900,
            DecayMs: 2200, Drive: 35, ClickLevel: 0.2, ClickMs: 1,
            Metal: new(BaseHz: 233, Ratios: [1, 1.483, 1.932, 2.546, 2.63, 3.897, 4.21, 5.33], Level: 1, AttackMs: 0.5,
                DecayMs: 0, HighpassHz: 1800, HighpassResonance: 20, BandpassHz: 3800, BandpassResonance: 30, Punch: 2, PunchDecayMs: 60)),
        ["rimshot"] = new(ToneWave: "triangle", ToneLevel: 0.7, PitchStart: 360, PitchEnd: 240, PitchDecayMs: 12, ToneDecayMs: 110, NoiseLevel: 0.75,
            NoiseFilter: "highpass", NoiseCutoff: 1800, NoiseDecayMs: 170, ClickLevel: 0.7, ClickMs: 1.5, DecayMs: 240, Drive: 25, LevelDb: 0,
            Modes: [new(Ratio: 2.9, Level: 0.45, DecayMs: 50), new(Ratio: 5.6, Level: 0.3, DecayMs: 25)]),
        ["cross-stick"] = new(ToneWave: "triangle", ToneLevel: 0.8, PitchStart: 1250, PitchEnd: 1050, PitchDecayMs: 6, ToneDecayMs: 28,
            NoiseLevel: 0.25, NoiseFilter: "bandpass", NoiseCutoff: 2600, NoiseResonance: 30, NoiseDecayMs: 14, ClickLevel: 0.6, ClickMs: 1,
            DecayMs: 70, Modes: [new(Ratio: 0.38, Level: 0.5, DecayMs: 40), new(Ratio: 1.71, Level: 0.4, DecayMs: 18)]),
        ["ride-bow"] = new(ToneLevel: 0.12, PitchStart: 560, PitchEnd: 560, PitchDecayMs: 10, ToneDecayMs: 900, NoiseLevel: 0.12,
            NoiseFilter: "highpass", NoiseCutoff: 7000, NoiseDecayMs: 1200, ClickLevel: 0.25, ClickMs: 1, DecayMs: 2600, LevelDb: 3,
            Modes: [new(Ratio: 2.71, Level: 0.25, DecayMs: 1500)],
            Metal: new(BaseHz: 410, Level: 0.8, AttackMs: 0.3, DecayMs: 0, HighpassHz: 5500, HighpassResonance: 30,
                BandpassHz: 8200, BandpassResonance: 45, Punch: 1.2, PunchDecayMs: 25)),
        ["ride-bell"] = new(ToneLevel: 0.6, PitchStart: 780, PitchEnd: 780, PitchDecayMs: 10, ToneDecayMs: 1800, ClickLevel: 0.3, ClickMs: 1,
            NoiseLevel: 0.08, NoiseFilter: "highpass", NoiseCutoff: 6000, NoiseDecayMs: 300, DecayMs: 2500, LevelDb: -4,
            Modes: [new(Ratio: 2.15, Level: 0.5, DecayMs: 1400), new(Ratio: 3.42, Level: 0.35, DecayMs: 900), new(Ratio: 4.98, Level: 0.2, DecayMs: 600)],
            Metal: new(BaseHz: 520, Level: 0.35, AttackMs: 0.3, DecayMs: 700, HighpassHz: 4000, HighpassResonance: 30,
                BandpassHz: 6500, BandpassResonance: 40, Punch: 0, PunchDecayMs: 30)),
        ["crash"] = new(ToneLevel: 0, NoiseLevel: 0.3, NoiseFilter: "highpass", NoiseCutoff: 4500, NoiseDecayMs: 80, ClickLevel: 0.15, ClickMs: 1,
            DecayMs: 3500, LevelDb: 6,
            Metal: new(BaseHz: 297.7, Level: 1, AttackMs: 45, DecayMs: 0, HighpassHz: 3800, HighpassResonance: 25,
                BandpassHz: 7500, BandpassResonance: 15, Punch: 0, PunchDecayMs: 30)),
    };

    private static double NoteOf(double hz) => 69 + (12 * EngineMath.Log(Math.Max(hz, 1) / 440) / EngineMath.LogOf2);

    // a decay envelope, made once per hit (the buffer review: it was made again for every sample)
    private static EnvelopeSpec DecayOf(double ms) => new(Attack: 0, Decay: Math.Max(0.1, ms), Sustain: 0, DecayCurve: "exponential");

    /// <summary>One hit, mono, as long as the sound lasts (at most <see cref="MaxSeconds"/>).</summary>
    /// <param name="v">The voice.</param>
    /// <param name="velocity">The velocity, 1..127.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="seed">The seed of the noise (the block's seed and the hit).</param>
    /// <returns>The samples.</returns>
    public static double[] Render(DrumVoiceSpec v, int velocity, int sampleRate, ulong seed) => RenderHit(v, velocity, sampleRate, seed);

    /// <summary>
    /// A pattern to try a voice in (the step row of the drum voice editors, NT9): the hit placed on every step that is on, a step being a sixteenth at the tempo
    /// (or 1 / <paramref name="stepsPerBeat"/> of a beat); hits that overlap are added. JavaScript twin: <c>drumPattern</c> in web/lib/drum-voice.mjs.
    /// </summary>
    /// <param name="hit">One hit of the voice.</param>
    /// <param name="steps">The steps, on or off.</param>
    /// <param name="bpm">The tempo.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="stepsPerBeat">How many steps make a beat.</param>
    /// <returns>The pattern, as long as its steps plus the tail of the last hit.</returns>
    public static double[] Pattern(IReadOnlyList<double> hit, IReadOnlyList<bool> steps, double bpm, int sampleRate, int stepsPerBeat = 4)
    {
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(steps);
        // rounded half up, as Math.round of the JavaScript twin (5512.5 frames at 120 BPM and 44.1 kHz is 5513 in both)
        int step = (int)Math.Max(1, Math.Round(sampleRate * 60.0 / Math.Max(1, bpm) / Math.Max(1, stepsPerBeat), MidpointRounding.AwayFromZero));
        double[] output = new double[(steps.Count * step) + hit.Count];
        for (int s = 0; s < steps.Count; s++)
        {
            if (!steps[s]) continue;
            for (int i = 0; i < hit.Count; i++) output[(s * step) + i] += hit[i];
        }

        return output;
    }

    private static double[] RenderHit(DrumVoiceSpec v, int velocity, int sampleRate, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(v);
        // the counts are checked before any work
        if ((v.Modes?.Count ?? 0) > MaxModes) throw new ArgumentException($"A voice has at most {MaxModes} modes.", nameof(v));
        if (v.Metal is { Ratios: { } r } && (r.Count is < 1 or > MaxMetalOscillators)) throw new ArgumentException($"The metal layer has 1 to {MaxMetalOscillators} ratios.", nameof(v));
        IReadOnlyList<DrumMode> modes = [.. (v.Modes ?? []).Where(m => m.Level > 0)];
        DrumMetal? metal = v.Metal is { Level: > 0 } ? v.Metal : null;
        double tones = v.ToneLevel > 0 ? v.ToneDecayMs : 0, noises = v.NoiseLevel > 0 ? v.NoiseDecayMs + ((Math.Clamp(v.Bursts, 1, 8) - 1) * v.SpreadMs) : 0;
        // a decay of 0 is no decay of its own: the layer lasts as long as the amp envelope lets it
        double modeEnd = modes.Count > 0 ? modes.Max(m => m.DecayMs > 0 ? m.DecayMs : MaxSeconds * 1000) : 0;
        double metalEnd = metal is null ? 0 : metal.DecayMs > 0 ? metal.AttackMs + metal.DecayMs : MaxSeconds * 1000;
        double extras = Math.Max(modeEnd, metalEnd);
        double layers = Math.Max(Math.Max(Math.Max(tones, noises), extras), v.ClickLevel > 0 ? v.ClickMs : 0);
        double longest = Math.Min(v.AttackMs + v.DecayMs, layers + v.AttackMs);   // the amp envelope ends it, or the last layer
        int frames = (int)Math.Min(MaxSeconds * sampleRate, Math.Ceiling(longest * sampleRate / 1000.0) + 1);
        double[] output = new double[frames];
        double pitchFrames = Math.Max(1e-3, v.PitchDecayMs) * sampleRate / 1000.0;
        // the layers are rendered into pooled buffers (the right channel is not used), given back at the end
        List<double[]> rented = [];
        double[] Layer(IReadOnlyList<OscillatorSpec> oscillators, Func<long, double> pitch, ulong layerSeed)
        {
            double[] left = ArrayPool<double>.Shared.Rent(Math.Max(1, frames)), right = ArrayPool<double>.Shared.Rent(Math.Max(1, frames));
            rented.Add(left);
            rented.Add(right);
            Oscillators.RenderInto(oscillators, pitch, frames, sampleRate, layerSeed, left, right);
            return left;
        }

        try
        {
            Func<long, double> tonePitch = f => NoteOf(v.PitchEnd + ((v.PitchStart - v.PitchEnd) * EngineMath.Exp(-f / pitchFrames)));
            double[]? tone = v.ToneLevel > 0 ? Layer([new OscillatorSpec(v.ToneWave)], tonePitch, seed) : null;
            double[][] modeBuffers = [.. modes.Select(m => Layer([new OscillatorSpec("sine", Ratio: Math.Clamp(m.Ratio, 0.1, 16))], tonePitch, seed))];
            EnvelopeSpec[] modeDecays = [.. modes.Select(m => DecayOf(m.DecayMs))];
            double[]? metalBuffer = null;
            Filters? metalHigh = null, metalBand = null;
            EnvelopeSpec metalEnvelope = new();
            double metalPunchFrames = 1;
            if (metal is not null)
            {
                IReadOnlyList<double> ratios = metal.Ratios ?? ClassicMetalRatios;
                double top = 0.45 * sampleRate, baseHz = Math.Clamp(metal.BaseHz, 20, 20000);
                metalBuffer = Layer([.. ratios.Select(ratio => new OscillatorSpec("square", FixedHz: Math.Min(top, baseHz * Math.Clamp(ratio, 0.1, 64))))], _ => 60, seed);
                if (metal.HighpassHz > 0) metalHigh = new Filters(new FilterSpec("highpass", Slope: 24, Cutoff: metal.HighpassHz, Resonance: metal.HighpassResonance), sampleRate);
                if (metal.BandpassHz > 0) metalBand = new Filters(new FilterSpec("bandpass", Cutoff: metal.BandpassHz, Resonance: metal.BandpassResonance), sampleRate);
                metalEnvelope = metal.DecayMs > 0
                    ? new EnvelopeSpec(Attack: metal.AttackMs, Decay: metal.DecayMs, Sustain: 0, DecayCurve: "exponential")
                    : new EnvelopeSpec(Attack: metal.AttackMs, Decay: 0.1, Sustain: 1);
                metalPunchFrames = Math.Max(1e-3, metal.PunchDecayMs) * sampleRate / 1000.0;
            }
            double cutoffFrames = Math.Max(1e-3, v.NoiseCutoffDecayMs) * sampleRate / 1000.0;
            double[]? noise = v.NoiseLevel > 0 ? Layer([new OscillatorSpec(v.NoiseColor)], _ => 60, seed ^ 0x5DEECE66DUL) : null;
            double[]? click = v.ClickLevel > 0 ? Layer([new OscillatorSpec("white")], _ => 60, seed ^ 0xB5297A4DUL) : null;
            EnvelopeSpec toneDecay = DecayOf(v.ToneDecayMs), noiseDecay = DecayOf(v.NoiseDecayMs), burstDecay = DecayOf(Math.Max(1, v.SpreadMs * 0.6)), clickDecay = DecayOf(v.ClickMs);
            Filters? noiseFilter = noise is null ? null : new Filters(new FilterSpec(v.NoiseFilter, Cutoff: v.NoiseCutoff, Resonance: v.NoiseResonance), sampleRate);
            Filters? clickFilter = click is null ? null : new Filters(new FilterSpec("highpass", Cutoff: 3000), sampleRate);
            EnvelopeSpec amp = new(Attack: v.AttackMs, Decay: Math.Max(0.1, v.DecayMs), Sustain: 0, DecayCurve: "exponential");
            int bursts = Math.Clamp(v.Bursts, 1, 8);
            long spread = (long)Math.Round(v.SpreadMs * sampleRate / 1000.0);
            double d = 1 + (Math.Clamp(v.Drive, 0, 100) / 10), gain = EngineMath.Exp10((v.LevelDb + v.GainDb) / 20) * Math.Clamp(velocity, 1, 127) / 127.0;
            for (int i = 0; i < frames; i++)
            {
                double x = 0;
                if (tone is not null) x += tone[i] * v.ToneLevel * Envelope.Level(toneDecay, i, long.MaxValue, sampleRate);
                if (noise is not null)
                {
                    // a clap: the noise starts again every spread, the earlier bursts die within the spread, the last one has the noise decay
                    double level = 0;
                    for (int b = 0; b < bursts; b++)
                    {
                        long at = i - (b * spread);
                        if (at < 0) break;
                        level = Math.Max(level, Envelope.Level(b == bursts - 1 ? noiseDecay : burstDecay, at, long.MaxValue, sampleRate));
                    }

                    double cutoff = v.NoiseCutoffEnd is double end ? end + ((v.NoiseCutoff - end) * EngineMath.Exp(-i / cutoffFrames)) : v.NoiseCutoff;
                    x += noiseFilter!.Process(noise[i], cutoff) * v.NoiseLevel * level;
                }

                if (click is not null) x += clickFilter!.Process(click[i], 3000) * v.ClickLevel * Envelope.Level(clickDecay, i, long.MaxValue, sampleRate);
                for (int m = 0; m < modeBuffers.Length; m++) x += modeBuffers[m][i] * modes[m].Level * (modes[m].DecayMs > 0 ? Envelope.Level(modeDecays[m], i, long.MaxValue, sampleRate) : 1);
                if (metalBuffer is not null)
                {
                    double bank = metalBuffer[i] / (metal!.Ratios ?? ClassicMetalRatios).Count;
                    if (metalHigh is not null) bank = metalHigh.Process(bank, metal.HighpassHz);
                    if (metalBand is not null) bank = metalBand.Process(bank, metal.BandpassHz);
                    x += bank * metal.Level * Envelope.Level(metalEnvelope, i, long.MaxValue, sampleRate) * (1 + (metal.Punch * EngineMath.Exp(-i / metalPunchFrames)));
                }

                x *= Envelope.Level(amp, i, long.MaxValue, sampleRate);
                if (v.Drive > 0) x = EngineMath.Tanh(x * d) / EngineMath.Tanh(d);
                output[i] = x * gain;
            }

            return output;
        }
        finally
        {
            foreach (double[] buffer in rented) ArrayPool<double>.Shared.Return(buffer);
        }
    }
}
