using System.Globalization;
using Ample.Audio.Voice;

namespace Ample.Audio.Engine.Sfz;

/// <summary>
/// What a region of an SFZ file says about its own sound, on the voice of the sampler 2.0 (plan instrument-depth ID11): the filter (<c>fil_type</c>, <c>cutoff</c>,
/// <c>resonance</c>, <c>fil_keytrack</c>, <c>fil_keycenter</c>, <c>fil_veltrack</c>, <c>fil_gain</c>, <c>fileg_*</c>), the amplifier envelope (<c>ampeg_*</c>), the pitch
/// envelope (<c>pitcheg_*</c>), the LFOs (<c>pitchlfo_*</c>, <c>amplfo_*</c>, <c>fillfo_*</c>) and the velocity response (<c>amp_veltrack</c>, <c>amp_velcurve_N</c>).
/// A region that writes none of them has none of these and plays with the sections of the block. JavaScript twin: <c>sfzVoice</c> in web/lib/sfz-twin.mjs.
/// </summary>
/// <param name="Voice">The filter, envelopes, LFOs and routes, or null when the region has no filter, pitch envelope or LFO.</param>
/// <param name="Amp">The amplifier envelope, or null for the one of the block.</param>
/// <param name="VelGain">The level of a note by velocity 0..127 (Q15), or null for the linear response.</param>
/// <param name="EnvMoves">The controllers that move a time, a sustain or a level of an envelope when a note starts, or null.</param>
/// <param name="CcDefaults">The value of a controller (0..1) where the clip writes none (set_ccN), or null.</param>
public sealed record SfzVoice(SamplerVoiceSpec? Voice, EnvelopeSpec? Amp, int[]? VelGain, IReadOnlyList<EnvMove>? EnvMoves = null, IReadOnlyDictionary<int, double>? CcDefaults = null)
{
    // the slots of the voice a region fills: env1 moves the filter, env2 the pitch; lfo1 is the pitch LFO, lfo2 the level LFO, lfo3 the filter LFO
    /// <summary>What an offset of 1 is on the destinations <c>sfz.filterN.freq</c> (Hz), <c>sfz.filterN.resonance</c> (dB) and <c>sfz.filterN.bw</c> (octaves) of a region.</summary>
    internal const double SpanFrequencyHz = 10000, SpanResonanceDb = 40, SpanBandwidthOctaves = 4;
    private const double SpanLevelDb = 48, SpanPitchSemitones = 48, SpanCutoffOctaves = 8;

    /// <summary>The span of sfz.amp.volume: the dB a volume opcode or its controllers add, summed before the level is applied once (SFZ volume reaches -144 dB).</summary>
    public const double SpanVolumeDb = 144;

    private const int MaxEgPoints = 32;

    /// <summary>Whether an opcode is one of the controller opcodes the voice reads (name_onccN, name_ccN, nameccN, name_curveccN, name_smoothccN, name_stepccN, set_ccN, set_hdccN).</summary>
    /// <param name="opcode">The opcode name, lower case.</param>
    /// <returns>True when the voice reads it.</returns>
    internal static bool ReadsController(string opcode)
    {
        if (opcode.StartsWith("set_cc", StringComparison.Ordinal) || opcode.StartsWith("set_hdcc", StringComparison.Ordinal)) return true;
        foreach (string marker in new[] { "_oncc", "_curvecc", "_smoothcc", "_stepcc", "_cc", "cc" })
        {
            int at = opcode.LastIndexOf(marker, StringComparison.Ordinal);
            if (at > 0 && at + marker.Length < opcode.Length && opcode[(at + marker.Length)..].All(char.IsAsciiDigit)) return true;
        }

        return false;
    }

    /// <summary>The curve of an SFZ curve index as 128 points: a <c>&lt;curve&gt;</c> block of the file, else one of the built-in curves 0 (linear 0 to 1), 1 (bipolar -1 to 1), 2 (inverted 1 to 0),
    /// 3 (inverted bipolar), 4 (squared), 5 (square root)
    /// and 6 (square root of the rest, the power curve that fades out); another index warns and is read as linear. Index 0 is null (the source as it is).</summary>
    internal static double[]? CurveOf(int index, IReadOnlyDictionary<int, double[]>? curves, List<string> warnings, string opcode)
    {
        if (curves is not null && curves.TryGetValue(index, out double[]? own)) return own;
        double[] points = new double[128];
        for (int v = 0; v < 128; v++)
        {
            double x = v / 127.0;
            switch (index)
            {
                case 0: return null;
                case 1: points[v] = (2 * x) - 1; break;
                case 2: points[v] = 1 - x; break;
                case 3: points[v] = 1 - (2 * x); break;
                case 4: points[v] = x * x; break;
                case 5: points[v] = Math.Sqrt(x); break;
                case 6: points[v] = Math.Sqrt(1 - x); break;
                default:
                    warnings.Add($"{opcode}: the curve {index} is not in the file and not built in; the controller is used as it is.");
                    return null;
            }
        }

        return points;
    }

    private static readonly string[] TargetNames =
    [
        "pitch", "cutoff", "cutoff2", "resonance", "resonance2", "volume", "pan", "amplitude", "eq1freq", "eq1bw", "eq1gain", "eq2freq", "eq2bw", "eq2gain", "eq3freq", "eq3bw", "eq3gain",
    ];

    // the numbers N of the opcodes head + N + tail (lfo01_freq: "lfo", "_freq"), ascending; a number that fits no int is no such opcode (finding 216)
    private static IEnumerable<int> Numbered(IEnumerable<string> keys, string head, string tail) => keys
        .Where(k => k.Length > head.Length + tail.Length && k.StartsWith(head, StringComparison.Ordinal) && k.EndsWith(tail, StringComparison.Ordinal)
            && k[head.Length..^tail.Length].All(char.IsAsciiDigit))
        .Select(k => int.TryParse(k[head.Length..^tail.Length], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1)
        .Where(n => n >= 0).Distinct().Order();

    /// <summary>The voice of a region, or null when it writes nothing of the above.</summary>
    /// <param name="opcodes">The opcodes of the region (with its group, master and global ones).</param>
    /// <param name="velCurve">The 128 levels of <c>amp_velcurve_N</c> (Q15), or null.</param>
    /// <param name="warnings">The warnings: what cannot be mapped.</param>
    /// <param name="curves">The <c>&lt;curve&gt;</c> blocks of the file: 128 points by <c>curve_index</c>, or null.</param>
    /// <returns>The voice, or null.</returns>
    public static SfzVoice? Of(IReadOnlyDictionary<string, string> opcodes, int[]? velCurve, List<string> warnings, IReadOnlyDictionary<int, double[]>? curves = null)
    {
        ArgumentNullException.ThrowIfNull(opcodes);
        ArgumentNullException.ThrowIfNull(warnings);
        double? Number(string name) => opcodes.TryGetValue(name, out string? text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
        bool Any(string prefix) => opcodes.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
        // the controllers a name is moved by: name_onccN (or the older name_ccN, and nameccN for the depth of an LFO)
        IEnumerable<int> CcsOf(string name) => Numbered(opcodes.Keys, name + "_oncc", string.Empty).Concat(Numbered(opcodes.Keys, name + "_cc", string.Empty))
            .Concat(Numbered(opcodes.Keys, name + "cc", string.Empty)).Distinct().Order();
        double Cc(string name, int n) => Number($"{name}_oncc{n}") ?? Number($"{name}_cc{n}") ?? Number($"{name}cc{n}") ?? 0;

        EnvelopeSpec? Envelope(string prefix)
        {
            if (!Any(prefix)) return null;
            double Ms(string name, double fallback) => Math.Clamp(Number(prefix + name) ?? fallback, 0, 100) * 1000;
            return new EnvelopeSpec(
                Delay: Ms("delay", 0), Attack: Ms("attack", 0), Hold: Ms("hold", 0), Decay: Ms("decay", 0), Sustain: Math.Clamp(Number(prefix + "sustain") ?? 100, 0, 100) / 100,
                Release: Math.Max(1, Ms("release", 0.001)), AttackCurve: "linear", DecayCurve: "linear", ReleaseCurve: "linear",
                Start: Math.Clamp(Number(prefix + "start") ?? 0, 0, 100) / 100);
        }

        EnvelopeSpec? amp = Envelope("ampeg_");
        EnvelopeSpec? filterEnvelope = Envelope("fileg_");
        EnvelopeSpec? pitchEnvelope = Envelope("pitcheg_");
        // the filters of the voice, in this order: fil (filter 1 of the region), fil2, then the bands eq1 to eq3 that have a gain
        List<FilterDef> filters = [];
        if (SfzFilter.SpecOf(opcodes, warnings) is { } filter) filters.Add(new FilterDef(filter, filterEnvelope is null ? 0 : 1));
        int filA = filters.Count;   // 1 when the region has a first filter, else 0
        if (SfzFilter.SpecOf(opcodes, warnings, 2) is { } filter2) filters.Add(new FilterDef(filter2, 0));
        int filB = filters.Count - filA > 0 ? filters.Count : 0;
        int[] eqAt = new int[4];   // the filter (1-based) of each band that exists, else 0
        for (int band = 1; band <= 3; band++)
        {
            bool moved = opcodes.Keys.Any(k => k.Contains($"_eq{band}", StringComparison.Ordinal) && (Number(k) ?? 0) != 0) || (Number($"eq{band}_vel2gain") ?? 0) != 0
                || opcodes.Keys.Any(k => k.StartsWith($"eq{band}", StringComparison.Ordinal) && !k.StartsWith($"eq{band}_", StringComparison.Ordinal)
                    && k.Contains("cc", StringComparison.Ordinal) && (Number(k) ?? 0) != 0);
            if (SfzFilter.EqOf(opcodes, band, warnings, moved) is { } eq)
            {
                filters.Add(new FilterDef(eq, 0));
                eqAt[band] = filters.Count;
            }
        }

        EnvDef?[] envs = new EnvDef?[8];
        // the controllers that move a time, a sustain or a level of an envelope (ampeg_attack_oncc5): read once when a note starts (EnvMove)
        List<EnvMove> envMoves = [];
        void MovesOf(int slot, string prefix, string field, double unit)
        {
            foreach (int n in CcsOf(prefix + field))
            {
                double amount = Cc(prefix + field, n) * unit;
                if (amount == 0) continue;
                int step = (int)Math.Clamp(Number($"{prefix}{field}_stepcc{n}") ?? 0, 0, 127);
                double[]? table = CurveOf((int)(Number($"{prefix}{field}_curvecc{n}") ?? 0), curves, warnings, $"{prefix}{field}_curvecc{n}");
                envMoves.Add(new EnvMove(slot, field, new ModSlot($"cc{n}", string.Empty, amount, SmoothMs: Math.Max(0, Number($"{prefix}{field}_smoothcc{n}") ?? 0), Table: table, StepCc: step)));
            }
        }

        void AdsrMoves(int slot, string prefix)
        {
            foreach (string field in EnvMove.AdsrFields) MovesOf(slot, prefix, field, field is "sustain" or "start" ? 0.01 : 1000);
            // ampeg_vel2attack and the like: what the envelope gains at full velocity (seconds for a time, percent for the sustain)
            foreach (string field in EnvMove.AdsrFields.Where(f => f != "start"))
            {
                double byVelocity = (Number($"{prefix}vel2{field}") ?? 0) * (field == "sustain" ? 0.01 : 1000);
                if (byVelocity != 0) envMoves.Add(new EnvMove(slot, field, new ModSlot($"cc{EnvMove.VelocityController}", string.Empty, byVelocity)));
            }
        }

        if (amp is not null) AdsrMoves(0, "ampeg_");
        if (filterEnvelope is not null && filA > 0)
        {
            envs[0] = new EnvDef(filterEnvelope);
            AdsrMoves(1, "fileg_");
        }

        List<ModSlot> mods = [];
        double pitchDepth = Number("pitcheg_depth") ?? 0;
        int[] pitchDepthCc = [.. CcsOf("pitcheg_depth")];
        if (pitchEnvelope is not null && (pitchDepth != 0 || pitchDepthCc.Length > 0))
        {
            envs[1] = new EnvDef(pitchEnvelope);
            AdsrMoves(2, "pitcheg_");
            if (pitchDepth != 0) mods.Add(new ModSlot("env2", "amp.pitch", Math.Clamp(pitchDepth / 100 / SpanPitchSemitones, -1, 1)));
            foreach (int n in pitchDepthCc) mods.Add(new ModSlot("env2", "amp.pitch", Math.Clamp(Cc("pitcheg_depth", n) / 100 / SpanPitchSemitones, -1, 1), Via: $"cc{n}"));
        }

        if (filterEnvelope is not null && filA > 0)
        {
            foreach (int n in CcsOf("fileg_depth")) mods.Add(new ModSlot("env1", $"filter{filA}.cutoff", Math.Clamp(Cc("fileg_depth", n) / 1200 / SpanCutoffOctaves, -1, 1), Via: $"cc{n}"));
        }

        // eqN_vel2freq (Hz at full velocity) and eqN_vel2gain (dB at full velocity): the velocity moves the band; the frequency follows in octaves,
        // so between 0 and full velocity it is an approximation
        for (int band = 1; band <= 3; band++)
        {
            if (eqAt[band] == 0) continue;
            double vel2gain = Number($"eq{band}_vel2gain") ?? 0, vel2freq = Number($"eq{band}_vel2freq") ?? 0;
            if (vel2gain != 0) mods.Add(new ModSlot("velocity", $"filter{eqAt[band]}.gain", Math.Clamp(vel2gain / 24, -1, 1)));
            if (vel2freq != 0) mods.Add(new ModSlot("velocity", $"sfz.filter{eqAt[band]}.freq", Math.Clamp(vel2freq / SpanFrequencyHz, -1, 1)));
        }

        // the targets of an LFO or an envelope of SFZ 2: pitch (cents), cutoff and cutoff2 (cents; need that filter), resonance and resonance2 (dB), volume (dB), amplitude (percent),
        // pan (percent) and the bands eqNfreq (Hz), eqNbw (octaves) and eqNgain (dB). A target that the voice follows linearly in another unit (resonance, amplitude, eqNfreq, eqNbw) is
        // exact at the top of the source and an approximation in between.
        void Targets(string source, string p, string what, string via = "", Func<string, double>? read = null, (double SmoothMs, int StepCc, IReadOnlyList<double>? Table)? shape = null)
        {
            double Value(string name) => read is null ? Number(p + name) ?? 0 : read(name);
            void Route(string destination, double amount) =>
                mods.Add(new ModSlot(source, destination, Math.Clamp(amount, -1, 1), Via: via, SmoothMs: shape?.SmoothMs ?? 0, Table: shape?.Table, StepCc: shape?.StepCc ?? 0));
            void Resonance(int filter, string name, string opcode)
            {
                if (Value(name) == 0) return;
                if (filter == 0)
                {
                    warnings.Add($"{p}{name} needs {(name == "resonance" ? "a filter (cutoff)" : "a second filter (cutoff2)")}; that target of the {what} is left out.");
                    return;
                }

                Route($"sfz.filter{filter}.resonance", Value(name) / SpanResonanceDb);
            }

            Resonance(filA, "resonance", "resonance");
            Resonance(filB, "resonance2", "resonance2");
            if (Value("amplitude") != 0) Route("sfz.amp.amplitude", Value("amplitude") / 100);
            for (int band = 1; band <= 3; band++)
            {
                double freq = Value($"eq{band}freq"), bw = Value($"eq{band}bw"), gain = Value($"eq{band}gain");
                if (freq == 0 && bw == 0 && gain == 0) continue;
                if (eqAt[band] == 0)
                {
                    warnings.Add($"{p}eq{band}* needs the band eq{band}; that target of the {what} is left out.");
                    continue;
                }

                if (freq != 0) Route($"sfz.filter{eqAt[band]}.freq", freq / SpanFrequencyHz);
                if (bw != 0) Route($"sfz.filter{eqAt[band]}.bw", bw / SpanBandwidthOctaves);
                if (gain != 0) Route($"filter{eqAt[band]}.gain", gain / 24);
            }

            double pitch = Value("pitch"), cutoff = Value("cutoff"), cutoff2 = Value("cutoff2"), volume = Value("volume"), pan = Value("pan");
            if (cutoff != 0 && filA == 0)
            {
                warnings.Add($"{p}cutoff needs a filter (cutoff); that target of the {what} is left out.");
                cutoff = 0;
            }

            if (cutoff2 != 0 && filB == 0)
            {
                warnings.Add($"{p}cutoff2 needs a second filter (cutoff2); that target of the {what} is left out.");
                cutoff2 = 0;
            }

            if (pitch != 0) Route("amp.pitch", pitch / 100 / SpanPitchSemitones);
            if (cutoff != 0) Route($"filter{filA}.cutoff", cutoff / 1200 / SpanCutoffOctaves);
            if (cutoff2 != 0) Route($"filter{filB}.cutoff", cutoff2 / 1200 / SpanCutoffOctaves);
            if (volume != 0) Route("sfz.amp.volume", volume / SpanVolumeDb);
            if (pan != 0) Route("amp.pan", pan / 100);
        }

        bool HasTarget(string p) => TargetNames.Any(t => (Number(p + t) ?? 0) != 0 || CcsOf(p + t).Any(n => Cc(p + t, n) != 0));

        // the controllers that move the depth of a target of an LFO or an envelope: the slot is scaled by the controller (via)
        void TargetsByCc(string source, string p, string what)
        {
            foreach (int n in TargetNames.SelectMany(t => CcsOf(p + t)).Distinct().Order()) Targets(source, p, what, $"cc{n}", name => Cc(p + name, n));
        }

        LfoSpec?[] lfos = new LfoSpec?[8];
        void Lfo(int slot, string prefix, string destination, double span, double unit)
        {
            double depth = Number(prefix + "depth") ?? 0, freq = Number(prefix + "freq") ?? 0;
            int[] depthCc = [.. CcsOf(prefix + "depth")];
            if ((depth == 0 && depthCc.Length == 0) || freq <= 0) return;
            if (destination.StartsWith("filter", StringComparison.Ordinal) && filA == 0)
            {
                warnings.Add($"{prefix}depth needs a filter (cutoff); the LFO is left out.");
                return;
            }

            lfos[slot - 1] = new LfoSpec("triangle", freq, DelayMs: Math.Max(0, Number(prefix + "delay") ?? 0) * 1000, FadeInMs: Math.Max(0, Number(prefix + "fade") ?? 0) * 1000);
            string target = destination == "filter.cutoff" ? $"filter{filA}.cutoff" : destination;
            if (depth != 0) mods.Add(new ModSlot($"lfo{slot}", target, Math.Clamp(depth / unit / span, -1, 1)));
            foreach (int n in depthCc) mods.Add(new ModSlot($"lfo{slot}", target, Math.Clamp(Cc(prefix + "depth", n) / unit / span, -1, 1), Via: $"cc{n}"));
        }

        Lfo(1, "pitchlfo_", "amp.pitch", SpanPitchSemitones, 100);
        Lfo(2, "amplfo_", "amp.level", SpanLevelDb, 1);
        Lfo(3, "fillfo_", "filter.cutoff", SpanCutoffOctaves, 1200);

        // the LFOs of SFZ 2 (lfoNN_*): the next free LFO slots (4 to 8); wave 0 triangle, 1 sine, 2 pulse 75 %, 3 square, 4 pulse 25 %, 5 pulse 12.5 %, 6 saw up, 7 saw down;
        // phase is a part of the cycle
        int next = 4;
        foreach (int n in Numbered(opcodes.Keys, "lfo", "_freq"))
        {
            string p = $"lfo{n:D2}_";
            double freq = Number(p + "freq") ?? 0;
            if (freq <= 0 || !HasTarget(p)) continue;
            if (next > 8)
            {
                warnings.Add($"{p}freq: a region has at most 8 LFOs; the LFO is left out.");
                continue;
            }

            (string shape, double width) = (int)(Number(p + "wave") ?? 0) switch
            {
                1 => ("sine", 0.5),
                2 => ("pulse", 0.75),
                3 => ("square", 0.5),
                4 => ("pulse", 0.25),
                5 => ("pulse", 0.125),
                6 => ("saw-up", 0.5),
                7 => ("saw-down", 0.5),
                _ => ("triangle", 0.5),
            };
            lfos[next - 1] = new LfoSpec(
                shape, freq, Width: width, Phase: Math.Clamp(Number(p + "phase") ?? 0, 0, 1),
                DelayMs: Math.Max(0, Number(p + "delay") ?? 0) * 1000, FadeInMs: Math.Max(0, Number(p + "fade") ?? 0) * 1000);
            Targets($"lfo{next}", p, "LFO");
            TargetsByCc($"lfo{next}", p, "LFO");
            next++;
        }

        // the envelopes of SFZ 2 (egNN_*): the next free envelope slots (3 to 8). Point M is egNN_timeM (seconds the segment to it takes) and egNN_levelM (-1 to 1; point 0
        // is where it starts); egNN_sustain is the point it holds while the key is down. Levels below 0 make the envelope bipolar.
        int nextEnv = 3;
        foreach (int n in Numbered(opcodes.Keys, "eg", "_time0").Concat(Numbered(opcodes.Keys, "eg", "_time1")).Concat(Numbered(opcodes.Keys, "eg", "_level1")).Distinct().Order())
        {
            string p = $"eg{n:D2}_";
            if (!HasTarget(p)) continue;
            if (nextEnv > 8)
            {
                warnings.Add($"{p}time1: a region has at most 8 envelopes; the envelope is left out.");
                continue;
            }

            int last = 0;
            for (int m = 0; m < MaxEgPoints; m++)
            {
                if (opcodes.ContainsKey($"{p}time{m}") || opcodes.ContainsKey($"{p}level{m}") || Any($"{p}time{m}_") || Any($"{p}level{m}_")) last = m;
            }

            double[] levels = [.. Enumerable.Range(0, last + 1).Select(m => Math.Clamp(Number($"{p}level{m}") ?? 0, -1, 1))];
            bool bipolar = levels.Any(v => v < 0);
            List<EnvelopePoint> points =
            [
                .. Enumerable.Range(0, last + 1)
                    .Select(m => new EnvelopePoint(Math.Clamp(Number($"{p}time{m}") ?? 0, 0, 100) * 1000, bipolar ? (levels[m] + 1) / 2 : levels[m])),
            ];
            int sustain = Number(p + "sustain") is { } held && held >= 0 && held <= last ? (int)held : -1;
            int loop = Number(p + "loop") is { } start && start >= 0 && start < last ? (int)start : -1;
            if (loop >= 0 && sustain <= loop)
            {
                warnings.Add($"{p}loop needs {p}sustain after it; the loop is left out.");
                loop = -1;
            }

            int loopCount = loop >= 0 && Number(p + "loop_count") is { } times && times >= 1 ? (int)Math.Min(times, 1000000) : 0;
            envs[nextEnv - 1] = new EnvDef(null, new MultiEnvelopeSpec(points, loop, loop >= 0 ? sustain : -1, sustain, loopCount), Bipolar: bipolar);
            for (int m = 0; m <= last; m++)
            {
                MovesOf(nextEnv, p, $"time{m}", 1000);
                MovesOf(nextEnv, p, $"level{m}", 1);
            }

            Targets($"env{nextEnv}", p, "envelope");
            TargetsByCc($"env{nextEnv}", p, "envelope");
            nextEnv++;
        }

        // a controller that moves a target of the region itself (cutoff_oncc74=1200): the amount is at controller 127, in the unit of the target; _curvecc picks a
        // <curve> (0 to 5 are built in), _smoothcc is a smoothing in ms and _stepcc a step in controller values
        (string Opcode, string Target)[] direct =
        [
            .. TargetNames.Select(t => (t, t)), ("tune", "pitch"), ("gain", "volume"),
        ];
        foreach ((string opcode, string target) in direct)
        {
            foreach (int n in CcsOf(opcode))
            {
                double amount = Cc(opcode, n);
                if (amount == 0) continue;
                int curveIndex = (int)(Number($"{opcode}_curvecc{n}") ?? 0);
                double[]? table = CurveOf(curveIndex, curves, warnings, $"{opcode}_curvecc{n}");
                double smooth = Math.Clamp(Number($"{opcode}_smoothcc{n}") ?? 0, 0, 10000);
                int step = (int)Math.Clamp(Number($"{opcode}_stepcc{n}") ?? 0, 0, 127);
                Targets($"cc{n}", string.Empty, $"controller {n}", string.Empty, name => name == target ? amount : 0, (smooth, step, table));
            }
        }

        Dictionary<int, double> ccDefaults = [];
        foreach (int n in Numbered(opcodes.Keys, "set_cc", string.Empty)) ccDefaults[n] = Math.Clamp((Number($"set_cc{n}") ?? 0) / 127, 0, 1);
        foreach (int n in Numbered(opcodes.Keys, "set_hdcc", string.Empty)) ccDefaults[n] = Math.Clamp(Number($"set_hdcc{n}") ?? 0, 0, 1);
        int[]? velGain = null;
        if (velCurve is not null || Number("amp_veltrack") is not null)
        {
            double track = Math.Clamp((Number("amp_veltrack") ?? 100) / 100, -1, 1);
            velGain = new int[128];
            for (int v = 0; v < 128; v++)
            {
                double curve = velCurve is null ? v / 127.0 : velCurve[v] / 32768.0;
                velGain[v] = (int)Math.Round(Math.Clamp((track >= 0 ? 1 - track + (track * curve) : -track * (1 - curve) + (1 + track)), 0, 1) * 32768, MidpointRounding.AwayFromZero);
            }
        }

        // a region whose volume a controller moves keeps its static volume in the voice, so the sum is made in dB and applied once
        double? volumeBase = mods.Any(m => m.Destination == "sfz.amp.volume") ? Math.Clamp(Number("volume") ?? Number("gain") ?? 0, -144, 6) : null;
        SamplerVoiceSpec? voice = filters.Count > 0 || mods.Count > 0
            ? new SamplerVoiceSpec(filters, envs, lfos, mods, ccDefaults.Count > 0 ? ccDefaults : null, volumeBase)
            : null;
        if (voice is null && amp is null && velGain is null && envMoves.Count == 0) return null;
        return new SfzVoice(voice, amp, velGain, envMoves.Count > 0 ? envMoves : null, ccDefaults.Count > 0 ? ccDefaults : null);
    }
}
