using Ample.Audio.Voice;
using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>The filters, envelopes, LFOs and modulation matrix of a sampler 2.0 note.</summary>
/// <param name="Filters">The filters, one after the other.</param>
/// <param name="Envs">The envelopes env1 to env8 (null where not written).</param>
/// <param name="Lfos">The LFOs lfo1 to lfo8 (null where not written).</param>
/// <param name="Mods">The slots of the matrix.</param>
/// <param name="VolumeBaseDb">The static volume in dB of an SFZ region whose volume a controller moves: the voice applies it together with the
/// controllers, so the region gain stays at unity, or null.</param>
/// <param name="CcDefaults">The value 0..1 of a controller (cc0 to cc127) when the clip does not write it (set_ccN of an SFZ region), or null.</param>
/// <param name="Shaper">The waveshaper, or null; before or after the filters.</param>
public sealed record SamplerVoiceSpec(IReadOnlyList<FilterDef> Filters, EnvDef?[] Envs, LfoSpec?[] Lfos, IReadOnlyList<ModSlot> Mods,
    IReadOnlyDictionary<int, double>? CcDefaults = null, double? VolumeBaseDb = null, ShaperSpec? Shaper = null)
{
    /// <summary>The spec of a sampler without filters or routes.</summary>
    public static SamplerVoiceSpec Empty { get; } = new([], new EnvDef?[8], new LfoSpec?[8], []);

    /// <summary>Gets a value indicating whether the spec changes the sound at all.</summary>
    public bool Active => Filters.Count > 0 || Mods.Count > 0 || Shaper is { Active: true };
}

/// <summary>Runs a pitched note of a sampler through the filters and the matrix, one sample at a time.</summary>
internal static class SamplerVoice
{
    private static readonly (int, int, int, int) Counts = (0, 8, 8, 8);

    /// <summary>
    /// The voice a note plays with: the one of an SFZ region with its own sound, else the one of the block. The region replaces the filters, envelopes, LFOs
    /// and routes of the block; SFZ has no waveshaper, so the shaper of the block stays. JavaScript twin: samplerVoiceOf.
    /// </summary>
    /// <param name="region">The voice of the SFZ region, or null.</param>
    /// <param name="block">The voice of the block, or null.</param>
    /// <returns>The voice, or null.</returns>
    internal static SamplerVoiceSpec? Of(SamplerVoiceSpec? region, SamplerVoiceSpec? block) =>
        region is null ? block : region.Shaper is not null || block?.Shaper is null ? region : region with { Shaper = block.Shaper };

    /// <summary>
    /// The destinations a sampler has: the cutoff and resonance of its filters, the depth of its LFOs, the level, the pan and the pitch, and with a shaper section its
    /// drive, bias and mix.
    /// </summary>
    /// <param name="path">The destination.</param>
    /// <param name="filters">How many filters the sampler has.</param>
    /// <param name="shaper">Whether the sampler has a shaper section.</param>
    /// <returns>True when the sampler has it.</returns>
    public static bool Has(string path, int filters, bool shaper = false)
    {
        if (ModDestinations.Find(path, (0, filters, 8, 8), 0, 0, shaper) is null) return false;
        if (path.StartsWith("shaper.", StringComparison.Ordinal)) return true;
        bool filterOption = path.StartsWith("filter", StringComparison.Ordinal) && (path.EndsWith(".cutoff", StringComparison.Ordinal) || path.EndsWith(".resonance", StringComparison.Ordinal));
        bool lfoDepth = path.StartsWith("lfo", StringComparison.Ordinal) && path.EndsWith(".depth", StringComparison.Ordinal);
        return path is "amp.level" or "amp.pitch" or "amp.pan" || filterOption || lfoDepth;
    }

    /// <summary>The gain of one output side at a place in the image: equal power for a mono file, a balance for a stereo file.</summary>
    /// <param name="side">1 left, 2 right.</param>
    /// <param name="place">-1 left to 1 right.</param>
    /// <param name="stereoSource">Whether the file is stereo.</param>
    /// <returns>The gain.</returns>
    public static double PanGain(int side, double place, bool stereoSource)
    {
        if (stereoSource) return side == 1 ? Math.Min(1, 1 - place) : Math.Min(1, 1 + place);
        double angle = (place + 1) * Math.PI / 4;
        return side == 1 ? EngineMath.Cos(angle) : EngineMath.Sin(angle);
    }

    /// <summary>The longest a bent note may last, as a multiple of its sample (a bend of two octaves down reads at a quarter of the speed).</summary>
    public const int MaxBendStretch = 8;

    /// <summary>The most frames the shaped and looped notes of one sampler block may take together (2^28, 512 MiB of 16-bit samples), counted before they are made.</summary>
    public const long MaxShapedFrames = 1L << 28;

    /// <summary>Whether the voice settings or the curves can bend a note, so that its array may grow past the length of the sample.</summary>
    /// <param name="spec">The voice settings.</param>
    /// <param name="curves">The curves inside the note, or null.</param>
    /// <returns>True when the note is read at a speed other than 1.</returns>
    public static bool Bends(SamplerVoiceSpec? spec, ExpressionCurves? curves) => curves?.Pitch is not null || spec?.Mods.Any(m => m.Destination == "amp.pitch") == true;

    /// <summary>The most frames a shaped note can take, known before it is made: the sample, or the sample at the slowest bend.</summary>
    /// <param name="frames">The frames of the sample.</param>
    /// <param name="bends">Whether the note can bend.</param>
    /// <returns>The frames.</returns>
    public static long WorstLength(long frames, bool bends) => bends ? (frames * MaxBendStretch) + 16 : frames;

    /// <summary>The fastest a note reads its sample: 2 to the power of <see cref="MaxBendUp"/>/12 (two octaves up).</summary>
    public const int MaxReadSpeed = 4;

    /// <summary>
    /// The part of the sample of a held note that can reach its hit (#2443). The hit ends <c>gate + 4 x release</c> after its start
    /// (<see cref="EnvelopeSamplerHit"/>), <see cref="Shape"/> reads the sample at most <see cref="MaxReadSpeed"/> times faster and only
    /// ahead (every frame depends on the frames before it), so the frames after that, plus two for the interpolation, are never heard. A note
    /// costed and shaped at this length gives the same samples as at the whole sample; a 16 s sample no longer costs its whole length per note.
    /// </summary>
    /// <param name="pitched">The note at its pitch (the sample, or its loop made long).</param>
    /// <param name="gate">The sample the note is let go at, or long.MaxValue for a note that plays its whole sample.</param>
    /// <param name="amp">The amp envelope of the hit, or null.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The sample, or its first part.</returns>
    public static short[] Heard(short[] pitched, long gate, EnvelopeSpec? amp, int rate)
    {
        ArgumentNullException.ThrowIfNull(pitched);
        if (gate == long.MaxValue || amp is null) return pitched;
        long hit = gate + (long)Math.Ceiling(amp.Release * 4 * rate / 1000.0);
        long needed = (hit * MaxReadSpeed) + 2;
        return needed >= pitched.Length ? pitched : pitched[..(int)needed];
    }

    /// <summary>Adds the frames of a note that is about to be made to the frames of the block and refuses it when the block would pass its budget.</summary>
    /// <param name="used">The frames reserved so far.</param>
    /// <param name="frames">The frames the note can take at most.</param>
    /// <returns>The new total.</returns>
    /// <exception cref="AmpleException">AMP5531 when the total passes <see cref="MaxShapedFrames"/>.</exception>
    public static long Reserve(long used, long frames)
    {
        long total = used + frames;
        if (total > MaxShapedFrames)
            throw new AmpleException(
                "AMP5531", "The sampler notes with a bend or a pitch modulation would take more than " + MaxShapedFrames + " samples. Use a shorter sample, fewer notes or no bend.");
        return total;
    }

    /// <summary>The most the pitch curve and amp.pitch may bend a note down together, in semitones: 2 to the power of 36/12 is <see cref="MaxBendStretch"/>.</summary>
    public const double MaxBendDown = 36;

    /// <summary>The most the pitch curve and amp.pitch may bend a note up together, in semitones: the factor a held loop is made longer by (4) is 2 to the power of 24/12.</summary>
    public const double MaxBendUp = 24;

    /// <summary>
    /// How many times faster than the recorded pitch a note may read its sample: 1 without a bend, else 2 to the power of the highest bend of its curve (a bend of the matrix: up to two octaves),
    /// at most 4. A held loop is made this many times longer so it goes on in the bent domain.
    /// </summary>
    /// <param name="spec">The voice settings.</param>
    /// <param name="curves">The curves inside the note, or null.</param>
    /// <returns>The factor, 1 to 4.</returns>
    public static double BendFactor(SamplerVoiceSpec? spec, ExpressionCurves? curves)
    {
        double cents = curves?.Pitch is { Count: > 0 } pitch ? Math.Max(0, pitch.Max(p => p.Value)) : 0;
        if (spec?.Mods.Any(m => m.Destination == "amp.pitch") == true) cents = 2400;
        return Math.Clamp(EngineMath.Exp2(cents / 1200.0), 1, 4);
    }

    /// <summary>The note after the filters and the matrix.</summary>
    /// <param name="pitched">The note at its pitch.</param>
    /// <param name="spec">The voice settings.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="note">The MIDI note.</param>
    /// <param name="velocity">The velocity.</param>
    /// <param name="gate">The sample the note is let go at, or long.MaxValue.</param>
    /// <param name="songFrame">The frame of the take the note starts at (free LFOs run on it).</param>
    /// <param name="bpm">The tempo.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="panSide">0 for no pan, 1 for the left output, 2 for the right.</param>
    /// <param name="stereoSource">Whether the file is stereo (the pan is then a balance).</param>
    /// <param name="pan">The static pan, -1 to 1.</param>
    /// <param name="noteX">The expression x of the note, 0 to 1.</param>
    /// <param name="noteY">The expression y of the note, 0 to 1.</param>
    /// <param name="notePressure">The pressure of the note, 0 to 1.</param>
    /// <param name="noteTimbre">The timbre of the note, -1 to 1.</param>
    /// <param name="curves">The curves inside the note, or null.</param>
    /// <param name="cc">The controllers of the clip, per frame of the take (the sources cc0 to cc127), or null.</param>
    /// <param name="clockStart">The frame of the song the take starts at: a free LFO runs on it (<see cref="RenderRequest.FreeStart"/>).</param>
    /// <returns>The samples.</returns>
    public static short[] Shape(
        short[] pitched, SamplerVoiceSpec spec, int rate, int note, int velocity, long gate, long songFrame, double bpm, int beatsPerBar, int panSide = 0, bool stereoSource = false,
        double pan = 0, double noteX = 0, double noteY = 0, double notePressure = 0, double noteTimbre = 0,
        ExpressionCurves? curves = null, CcLanes? cc = null, long clockStart = 0)
    {
        ArgumentNullException.ThrowIfNull(pitched);
        ArgumentNullException.ThrowIfNull(spec);
        int n = pitched.Length;
        if (Bends(spec, curves)) Reserve(0, WorstLength(n, true));
        ModMatrix matrix = new(spec.Mods, rate);
        double[] values = new double[ModSources.All.Count];
        values[ModSources.Index("velocity")] = velocity / 127.0;
        values[ModSources.Index("release-velocity")] = velocity / 127.0;
        values[ModSources.Index("key")] = ModSources.Key(note);
        values[ModSources.Index("constant")] = 1;
        // the controllers the slots read (as a source or via): each one is read from the clip at the frame of the take
        (int Index, int Number)[] ccUsed =
        [
            .. spec.Mods.SelectMany(m => new[] { m.Source, m.Via }).Where(s => s is { Length: > 2 } && s.StartsWith("cc", StringComparison.Ordinal) && char.IsAsciiDigit(s[2])).Distinct()
                .Select(s => (ModSources.Index(s), int.Parse(s[2..], System.Globalization.CultureInfo.InvariantCulture))),
        ];
        values[ModSources.Index("x")] = noteX;
        values[ModSources.Index("y")] = noteY;
        values[ModSources.Index("pressure")] = notePressure;
        values[ModSources.Index("timbre")] = noteTimbre;
        Modulators.PreparedLfo?[] lfos = [.. spec.Lfos.Select(l => l is null ? null : new Modulators.PreparedLfo(l, rate, bpm, beatsPerBar))];
        VoiceSegment seg = new(0, 0, long.MaxValue, gate, note, velocity, false, 0, false);
        Filters[] filters = [.. spec.Filters.Select(f => new Filters(f.Spec, rate))];
        // the shaper, and its drive, bias and mix as the matrix moves them (a shaper written at mix 0 runs when a slot opens it), as in the synth 2.0
        bool shapeDriveMoves = matrix.Destinations.Contains("shaper.drive"), shapeBiasMoves = matrix.Destinations.Contains("shaper.bias");
        bool shapeMixMoves = matrix.Destinations.Contains("shaper.mix"), shapeMoves = shapeDriveMoves || shapeBiasMoves || shapeMixMoves;
        Waveshaper? shaper = spec.Shaper is { } sp && (sp.Active || shapeMixMoves) ? new Waveshaper(sp) : null;
        bool shapeAfter = spec.Shaper?.After ?? false;
        ModDestination shapeDriveDest = ModDestinations.Find("shaper.drive", Counts, 0, 0, true)!, shapeBiasDest = ModDestinations.Find("shaper.bias", Counts, 0, 0, true)!;
        ModDestination shapeMixDest = ModDestinations.Find("shaper.mix", Counts, 0, 0, true)!;
        double ShapeOne(Waveshaper w, double x) => !shapeMoves ? w.Process(x) : w.Process(
            x,
            shapeDriveMoves ? ModDestinations.Apply(shapeDriveDest, spec.Shaper!.DriveDb, matrix.OffsetOf("shaper.drive")) : spec.Shaper!.DriveDb,
            shapeBiasMoves ? ModDestinations.Apply(shapeBiasDest, spec.Shaper.Bias, matrix.OffsetOf("shaper.bias")) : spec.Shaper.Bias,
            shapeMixMoves ? ModDestinations.Apply(shapeMixDest, spec.Shaper.Mix, matrix.OffsetOf("shaper.mix")) : spec.Shaper.Mix);
        ModDestination[] cutoffDest = [.. spec.Filters.Select((_, k) => ModDestinations.Find($"filter{k + 1}.cutoff", Counts)!)];
        ModDestination[] gainDest = [.. spec.Filters.Select((_, k) => ModDestinations.Find($"filter{k + 1}.gain", Counts)!)];
        ModDestination[] resonanceDest = [.. spec.Filters.Select((_, k) => ModDestinations.Find($"filter{k + 1}.resonance", Counts)!)];
        ModDestination pitchDest = ModDestinations.Find("amp.pitch", Counts)!, levelDest = ModDestinations.Find("amp.level", Counts)!;
        ModDestination panDest = ModDestinations.Find("amp.pan", Counts)!;
        bool panMoves = matrix.Destinations.Contains("amp.pan");
        // the destinations of an SFZ region, in the unit of the opcode (see Sfz.SfzVoice): the offset is added in that unit first, then converted
        string[] sfzFreq = [.. spec.Filters.Select((_, k) => $"sfz.filter{k + 1}.freq")];
        string[] sfzRes = [.. spec.Filters.Select((_, k) => $"sfz.filter{k + 1}.resonance")];
        string[] sfzBand = [.. spec.Filters.Select((_, k) => $"sfz.filter{k + 1}.bw")];
        bool[] freqMoves = [.. sfzFreq.Select(matrix.Destinations.Contains)];
        bool[] resMoves = [.. sfzRes.Select(matrix.Destinations.Contains)];
        bool[] bandMoves = [.. sfzBand.Select(matrix.Destinations.Contains)];
        bool amplitudeMoves = matrix.Destinations.Contains("sfz.amp.amplitude");
        bool volumeMoves = matrix.Destinations.Contains("sfz.amp.volume");
        bool pitchMoves = matrix.Destinations.Contains("amp.pitch"), levelMoves = matrix.Destinations.Contains("amp.level");
        bool bends = pitchMoves || curves?.Pitch is not null;
        // what the loop asks for every frame, found once: the sources, the destinations and their names (no text is made per frame)
        int[] envIndex = new int[8], lfoIndex = new int[8];
        string[] depthName = new string[8];
        ModDestination?[] depthDest = new ModDestination?[8];
        for (int k = 0; k < 8; k++)
        {
            envIndex[k] = ModSources.Index("env" + (k + 1));
            lfoIndex[k] = ModSources.Index("lfo" + (k + 1));
            depthName[k] = $"lfo{k + 1}.depth";
            depthDest[k] = matrix.Destinations.Contains(depthName[k]) ? ModDestinations.Find(depthName[k], Counts) : null;
        }

        string[] cutoffName = [.. spec.Filters.Select((_, k) => $"filter{k + 1}.cutoff")];
        string[] resonanceName = [.. spec.Filters.Select((_, k) => $"filter{k + 1}.resonance")];
        string[] gainName = [.. spec.Filters.Select((_, k) => $"filter{k + 1}.gain")];
        bool[] cutoffMoves = [.. cutoffName.Select(matrix.Destinations.Contains)];
        bool[] resonanceMoves = [.. resonanceName.Select(matrix.Destinations.Contains)];
        bool[] gainMoves = [.. gainName.Select(matrix.Destinations.Contains)];
        int ageIndex = ModSources.Index("age");
        // the depth of each LFO comes from the matrix of the frame before (as in the synth 2.0): the matrix runs once per frame, so its smoothing advances once
        double[] depth = new double[8];
        Array.Fill(depth, 1.0);
        double[] raw = new double[8];
        // a bend moves the read position, not the end of the note: the note lasts until the sample is read to its end (earlier when bent up, later with its whole tail when bent down)
        long cap = bends ? Math.Min(int.MaxValue / 2, ((long)n * MaxBendStretch) + 16) : n;
        short[] result = new short[n];
        int count = 0;
        double position = 0;
        for (int i = 0; i < cap; i++)
        {
            if (bends && position >= n) break;
            if (i >= result.Length) Array.Resize(ref result, (int)Math.Min(cap, (long)result.Length * 2));
            for (int k = 0; k < 8; k++)
            {
                EnvDef? e = spec.Envs[k];
                raw[k] = SynthEngine.RawEnv(e, i, gate, rate, seg);
                values[envIndex[k]] = Modulators.Output(raw[k], e?.Bipolar ?? false, e?.Invert ?? false);
                values[lfoIndex[k]] = lfos[k] is { } l ? l.Value(i, clockStart + songFrame + i) * depth[k] : 0;
            }

            values[ageIndex] = ModSources.Age(i / (double)rate);
            foreach ((int index, int number) in ccUsed)
            {
                double fallback = spec.CcDefaults is { } defaults && defaults.TryGetValue(number, out double d) ? d : 0;
                values[index] = cc?.Value(number, songFrame + i, fallback) ?? fallback;
            }
            double curveCents = 0;
            if (curves is not null)
            {
                // a curve inside the note replaces the value of the mark from the note start on (positions are beats from there)
                double micro = i * 1_000_000.0 * bpm / (60.0 * rate);
                if (curves.X is { } cx) values[ModSources.Index("x")] = NoteCurve.At(cx, micro) / 100.0;
                if (curves.Y is { } cy) values[ModSources.Index("y")] = NoteCurve.At(cy, micro) / 100.0;
                if (curves.Pressure is { } cp) values[ModSources.Index("pressure")] = NoteCurve.At(cp, micro) / 100.0;
                if (curves.Timbre is { } ct) values[ModSources.Index("timbre")] = (NoteCurve.At(ct, micro) - 50) / 50.0;
                if (curves.Pitch is { } cpi) curveCents = NoteCurve.At(cpi, micro);
            }

            matrix.Evaluate(values);
            for (int k = 0; k < 8; k++) depth[k] = depthDest[k] is { } dd ? ModDestinations.Apply(dd, 1, matrix.OffsetOf(depthName[k])) : 1;

            double x;
            if (bends)
            {
                int at = (int)Math.Floor(position);
                double frac = position - at;
                x = at + 1 < n ? (pitched[at] * (1 - frac)) + (pitched[at + 1] * frac) : at < n ? pitched[at] * (1 - frac) : 0;
                double bendSemitones = (pitchMoves ? ModDestinations.Apply(pitchDest, 0, matrix.OffsetOf("amp.pitch")) : 0) + (curveCents / 100.0);
                position += EngineMath.Exp2(Math.Clamp(bendSemitones, -MaxBendDown, MaxBendUp) / 12);
            }
            else
            {
                x = pitched[i];
            }

            if (shaper is not null && !shapeAfter) x = ShapeOne(shaper, x / 32768.0) * 32768.0;
            for (int k = 0; k < filters.Length; k++)
            {
                FilterDef def = spec.Filters[k];
                double envelope = def.Env >= 1 && def.Env <= 8 ? raw[def.Env - 1] : 0;
                double cutoff = Filters.CutoffFor(def.Spec, note, velocity, envelope, rate);
                double resonance = def.Spec.Resonance;
                if (cutoffMoves[k]) cutoff = ModDestinations.Apply(cutoffDest[k], cutoff, matrix.OffsetOf(cutoffName[k]));
                if (resonanceMoves[k]) resonance = ModDestinations.Apply(resonanceDest[k], resonance, matrix.OffsetOf(resonanceName[k]));
                if (freqMoves[k]) cutoff = Math.Clamp(cutoff + (matrix.OffsetOf(sfzFreq[k]) * Sfz.SfzVoice.SpanFrequencyHz), 20, 20000);
                if (resMoves[k]) resonance = Sfz.SfzFilter.PeakResonance(Sfz.SfzFilter.ResonanceDb(resonance) + (matrix.OffsetOf(sfzRes[k]) * Sfz.SfzVoice.SpanResonanceDb));
                if (bandMoves[k]) resonance = Sfz.SfzFilter.BandResonance(Sfz.SfzFilter.ResonanceBandwidth(resonance) + (matrix.OffsetOf(sfzBand[k]) * Sfz.SfzVoice.SpanBandwidthOctaves));
                if (gainMoves[k]) filters[k].Set(def.Spec.Drive, ModDestinations.Apply(gainDest[k], def.Spec.GainDb, matrix.OffsetOf(gainName[k])), def.Spec.Vowel);
                x = filters[k].Process(x, cutoff, resonance);
            }

            if (shaper is not null && shapeAfter) x = ShapeOne(shaper, x / 32768.0) * 32768.0;
            if (amplitudeMoves) x *= Math.Max(0, 1 + matrix.OffsetOf("sfz.amp.amplitude"));
            if (volumeMoves) x *= EngineMath.Exp10(Math.Clamp((spec.VolumeBaseDb ?? 0) + (matrix.OffsetOf("sfz.amp.volume") * Sfz.SfzVoice.SpanVolumeDb), -144, 48) / 20);
            if (levelMoves) x *= EngineMath.Exp10(ModDestinations.Apply(levelDest, 0, matrix.OffsetOf("amp.level")) / 20);
            if (panSide != 0)
            {
                double place = Math.Clamp((panMoves ? ModDestinations.Apply(panDest, pan * 100, matrix.OffsetOf("amp.pan")) : pan * 100) / 100, -1, 1);
                x *= PanGain(panSide, place, stereoSource);
            }

            result[i] = FixedAudio.Clip((int)Math.Round(x));
            count = i + 1;
        }

        if (count != result.Length) Array.Resize(ref result, count);
        return result;
    }
}
