using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>
/// Reads the sections of a <c>synth</c> block into a <see cref="SynthPatch"/> (plan instrument-depth ID06). The template says what each option is (its kind, unit, range
/// and default: <c>spec/templates/synth.json</c>, made by tools/gen-synth-sections.mjs), so a value outside its range, a word a choice does not take or a number
/// that is not one is a build error (AMP5351) naming the section and the option. JavaScript twin: <c>readSynthPatch</c> in web/lib/voice-synth-patch.mjs.
/// </summary>
public static partial class SynthPatchReader
{
    /// <summary>The names of the wavetables and samples the patch asks for, so the caller can read them from the project.</summary>
    /// <param name="Tables">The wavetable names that are not built in, by oscillator index.</param>
    /// <param name="Samples">The sample files by oscillator index.</param>
    /// <param name="OperatorSamples">The sample files by operator index. The wavetables of operators are in <paramref name="Tables"/>, from key 100 on.</param>
    public sealed record Files(IReadOnlyDictionary<int, string> Tables, IReadOnlyDictionary<int, string> Samples, IReadOnlyDictionary<int, string>? OperatorSamples = null);

    [GeneratedRegex(@"^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumberPattern();

    /// <summary>The place of a vowel written as its letter: a, e, i, o, u are 0 to 4. Any other text stays as it is.</summary>
    internal static string VowelNumber(string option, string text) =>
        option == "vowel" && text.Length == 1 && "aeiou".IndexOf(char.ToLowerInvariant(text[0]), StringComparison.Ordinal) is >= 0 and int place
            ? place.ToString(CultureInfo.InvariantCulture)
            : text;

    // the voice settings that only a polyphonic mode can use
    private static readonly string[] NoteRuleWords = ["new-note", "duplicate"];

    private sealed class Reader(string block, SectionNode? node, SectionSpec spec, string where)
    {
        private SectionOption Option(string name) => spec.Options?.FirstOrDefault(o => o.Name == name) ?? throw new InvalidOperationException($"{where}: the template has no option {name}");

        public AmpleException Fail(string message) => new("AMP5351", $"{block}: {where}: {message}");

        public bool Written(string name) => node?.Parameters.Any(p => p.Name == name) ?? false;

        public string Text(string name)
        {
            string? raw = node?.Parameters.LastOrDefault(p => p.Name == name)?.Value;
            return (raw ?? Option(name).Default ?? string.Empty).Trim().Trim('"');
        }

        public string Choice(string name)
        {
            string value = Text(name);
            SectionOption o = Option(name);
            return o.Choices is { } words && !words.Contains(value, StringComparer.Ordinal)
                ? throw Fail($"{name} {value} is not one of {string.Join(", ", words)}")
                : value;
        }

        public bool Flag(string name) => Choice(name) == "on";

        public double Num(string name)
        {
            SectionOption o = Option(name);
            string text = VowelNumber(name, UnitValues.Normalize(Text(name), o.Unit).Trim());
            Match m = NumberPattern().Match(text);
            string suffix = m.Success ? m.Groups[2].Value : string.Empty;
            bool unitOk = suffix.Length == 0 || (o.Unit is not null && suffix.Equals(o.Unit, StringComparison.OrdinalIgnoreCase));
            if (!m.Success || !unitOk || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
            {
                throw Fail($"{name} {text} is not a number{(string.IsNullOrEmpty(o.Unit) ? string.Empty : " of " + o.Unit)}");
            }

            if ((o.Min is { } min && v < min) || (o.Max is { } max && v > max))
            {
                string unit = string.IsNullOrEmpty(o.Unit) ? string.Empty : " " + o.Unit;
                throw Fail($"{name} {text} is outside {o.Min?.ToString(CultureInfo.InvariantCulture)} to {o.Max?.ToString(CultureInfo.InvariantCulture)}{unit}");
            }

            return v;
        }
    }

    private static SectionSpec SpecOf(IReadOnlyList<SectionSpec> specs, string kind) => specs.First(s => s.Kind == kind);

    private static SectionNode? One(IReadOnlyList<SectionNode> sections, string kind) => sections.FirstOrDefault(s => s.Kind == kind);

    private static Reader For(string block, IReadOnlyList<SectionSpec> specs, string kind, SectionNode? node, string? at = null) =>
        new(block, node, SpecOf(specs, kind), at ?? (node is null ? kind : node.Label is { } l ? $"{kind} {l}" : kind));

    private static int Index(string block, SectionNode s, int max, string kind)
    {
        if (!int.TryParse(s.Label, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > max)
            throw new AmpleException("AMP5351", $"{block}: {kind} {s.Label}: the number must be from 1 to {max}");
        return n;
    }

    private static string CurveWord(string word) => word switch { "lin" => "linear", "exp" => "exponential", "log" => "logarithmic", "s" => "s-curve", _ => word };

    private static double ReadPercent(Reader r, string name) => r.Num(name) / 100;

    // an oscillator reference: off, or the number of an earlier oscillator (1-based in the song, 0-based in the patch)
    private static int Reference(Reader r, string name, int own)
    {
        string t = r.Text(name);
        if (t.Equals("off", StringComparison.OrdinalIgnoreCase) || t.Length == 0) return -1;
        if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n >= own + 1)
            throw r.Fail($"{name} {t} must be off or the number of an earlier oscillator (1 to {own})");
        return n - 1;
    }

    private static EnvelopeSpec Adsr(Reader r, bool amp = false) => new(
        r.Num("delay"), r.Num("attack"), r.Num("hold"), r.Num("decay"), ReadPercent(r, "sustain"), r.Num("release"),
        r.Choice("attack-curve"), r.Choice("decay-curve"), r.Choice("release-curve"), ReadPercent(r, "tension"), r.Choice("retrigger"),
        ReadPercent(r, "velocity"), ReadPercent(r, "velocity-attack"), ReadPercent(r, "key-scaling"), VelocityCurve: amp ? r.Choice("velocity-curve") : "linear", NoteEnd: amp ? r.Choice("note-end") : "release");

    private static MultiEnvelopeSpec Points(Reader r, string text)
    {
        List<EnvelopePoint> points = [];
        foreach (string token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] part = token.Split(':');
            if (part.Length is < 2 or > 4) throw r.Fail($"the point {token} is time:level[:curve[:tension]]");
            double Number(string t, string what)
            {
                if (what == "time") t = UnitValues.Normalize(t, "ms").Replace(" ", string.Empty, StringComparison.Ordinal);   // 1s is 1000 ms
                string bare = t.EndsWith("ms", StringComparison.OrdinalIgnoreCase) ? t[..^2] : t.EndsWith('%') ? t[..^1] : t;
                if (!double.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) throw r.Fail($"the {what} of the point {token} is not a number");
                return t.EndsWith('%') ? v / 100 : v;
            }

            double ms = Number(part[0], "time"), level = Number(part[1], "level");
            string curve = part.Length > 2 ? CurveWord(part[2]) : "linear";
            if (!EnvelopeSpec.Curves.Contains(curve)) throw r.Fail($"the curve {part[2]} of the point {token} is not one of lin, exp, log, s");
            double tension = part.Length > 3 ? Number(part[3], "tension") : 0.5;
            if (ms < 0 || level is < 0 or > 1 || tension is < 0 or > 1) throw r.Fail($"the point {token} needs a time of 0 or more, a level from 0 to 1 and a tension from 0 to 1");
            points.Add(new EnvelopePoint(ms, level, curve, tension));
        }

        if (points.Count is < 1 or > MultiEnvelopeSpec.MaxPoints) throw r.Fail($"a multi-point envelope has 1 to {MultiEnvelopeSpec.MaxPoints} points (found {points.Count})");
        int loopStart = (int)r.Num("loop-start") - 1, loopEnd = (int)r.Num("loop-end") - 1, sustain = (int)r.Num("sustain-point") - 1;
        if (loopEnd >= points.Count || sustain >= points.Count || loopStart >= points.Count)
            throw r.Fail($"loop-start, loop-end and sustain-point are point numbers from 1 to {points.Count} (0: none)");
        if (loopEnd >= 0 && loopEnd <= loopStart) throw r.Fail("loop-end must come after loop-start");
        return new MultiEnvelopeSpec(points, loopEnd >= 0 ? loopStart : -1, loopEnd, sustain);
    }

    private static LfoSpec Lfo(Reader r)
    {
        string shape = r.Choice("shape"), pointsText = r.Text("points");
        List<(double, double)>? points = null;
        if (shape == "custom")
        {
            points = [];
            foreach (string token in pointsText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] xy = token.Split(':');
                if (xy.Length != 2 || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                    || !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                    || x is < 0 or > 1 || y is < -1 or > 1)
                    throw r.Fail($"the point {token} is x:y with x from 0 to 1 and y from -1 to 1");
                points.Add((x, y));
            }

            if (points.Count < 2) throw r.Fail("a custom shape needs at least two points (x:y)");
        }

        string sync = r.Text("sync");
        if (sync.Length > 0)
        {
            try
            {
                _ = Modulators.SyncedSeconds(sync, 120);
            }
            catch (ArgumentException e)
            {
                throw r.Fail(e.Message);
            }
        }

        return new LfoSpec(
            shape, r.Num("rate"), sync, ReadPercent(r, "width"), r.Num("phase") / 360, r.Num("delay"), r.Num("fade"), r.Choice("retrigger"), r.Choice("output"), points, (ulong)r.Num("seed"));
    }

    // a DX7 algorithm: the connections between operators 1 to 6, the carriers heard (unless the operator says its own output), and a feedback from another operator
    private static void ApplyAlgorithm(Reader a, FmOperator[] ops, bool[] heardWritten, List<FmLink> links)
    {
        double number = a.Num("number");
        if (number != Math.Floor(number)) throw a.Fail("number is a whole number");
        if (ops.Length < DxAlgorithm.Operators) throw a.Fail($"an algorithm connects operators 1 to {DxAlgorithm.Operators}: write op 1 to op {DxAlgorithm.Operators}");
        DxAlgorithm algorithm = DxAlgorithm.All[(int)number - 1];
        double index = a.Num("index");
        foreach ((int from, int to) in algorithm.Links)
        {
            if (ops[to - 1].Wave is "white" or "pink" or "brown") throw a.Fail($"op {to} is noise and takes no phase modulation");
            links.Add(new FmLink(from - 1, to - 1, index));
        }

        foreach (int carrier in algorithm.Carriers)
        {
            if (!heardWritten[carrier - 1]) ops[carrier - 1] = ops[carrier - 1] with { Output = 1 };
        }

        if (algorithm.FeedbackFrom != algorithm.FeedbackTo && ops[algorithm.FeedbackTo - 1].Feedback > 0)
        {
            // the feedback of this algorithm comes from another operator: the operator's own feedback value is the depth of that connection
            links.Add(new FmLink(algorithm.FeedbackFrom - 1, algorithm.FeedbackTo - 1, ops[algorithm.FeedbackTo - 1].Feedback));
            ops[algorithm.FeedbackTo - 1] = ops[algorithm.FeedbackTo - 1] with { Feedback = 0 };
        }
    }

    /// <summary>The most points of a drawn cycle.</summary>
    public const int MaxDrawnPoints = 2048;

    // a drawn cycle: 2 to 2048 values from -100 to 100, as fractions of 1
    private static double[] DrawnCycle(Reader r)
    {
        string[] parts = r.Text("points").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) throw r.Fail("points: a drawn wave needs at least 2 values");
        if (parts.Length > MaxDrawnPoints) throw r.Fail($"points: at most {MaxDrawnPoints} values");
        double[] cycle = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].TrimEnd('%');
            if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || v is < -100 or > 100)
                throw r.Fail($"points: {parts[i]} is not a value from -100 to 100");
            cycle[i] = v / 100;
        }

        return cycle;
    }

    // ratio or coarse and fine (DX7 style), or a fixed frequency, then moved by detune in cents
    private static (double Ratio, double FixedHz) OperatorFrequency(Reader r)
    {
        double ratio = r.Num("ratio"), fixedHz = r.Num("fixed");
        bool coarse = r.Written("coarse");
        if (r.Written("fine") && !coarse) throw r.Fail("fine goes with coarse");
        if (coarse)
        {
            if (r.Written("ratio") || r.Written("fixed")) throw r.Fail("coarse takes the place of ratio and fixed: write one of them");
            double c = r.Num("coarse");
            if (c != Math.Floor(c)) throw r.Fail("coarse is a whole number");
            ratio = (c == 0 ? 0.5 : c) * (1 + (r.Num("fine") / 100));
        }

        double move = r.Num("detune") == 0 ? 1 : EngineMath.Exp2(r.Num("detune") / 1200);
        return (ratio * move, fixedHz * move);
    }

    // the FM operators (op N) and their matrix (link N); null when the block writes neither
    private static FmSpec? ReadFm(
        string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, Dictionary<int, string> tables, Dictionary<int, string> samples, bool centredPulse)
    {
        AmpleException Wrong(string message) => new("AMP5351", $"{block}: {message}");
        List<SectionNode> opNodes = [.. sections.Where(s => s.Kind == "op")], linkNodes = [.. sections.Where(s => s.Kind == "link")];
        if (opNodes.Count == 0 && linkNodes.Count == 0) return null;
        if (opNodes.Count is < FmOperators.MinOperators or > FmOperators.MaxOperators)
            throw Wrong($"FM takes {FmOperators.MinOperators} to {FmOperators.MaxOperators} operators (op 1, op 2, ...), found {opNodes.Count}");
        int maxLinks = FmOperators.MaxOperators * FmOperators.MaxOperators;
        if (linkNodes.Count > maxLinks) throw Wrong($"more than {maxLinks} link sections");
        FmOperator[] ops = new FmOperator[opNodes.Count];
        bool[] heardWritten = new bool[ops.Length];
        foreach (SectionNode s in opNodes)
        {
            int n = Index(block, s, ops.Length, "op");
            if (ops[n - 1] is not null) throw Wrong($"op {n} is written twice");
            Reader r = For(block, specs, "op", s);
            EnvelopeSpec env = new(
                r.Num("delay"), r.Num("attack"), r.Num("hold"), r.Num("decay"), ReadPercent(r, "sustain"), r.Num("release"),
                r.Choice("attack-curve"), r.Choice("decay-curve"), r.Choice("release-curve"), ReadPercent(r, "tension"),
                VelocityAmount: ReadPercent(r, "velocity"), VelocityAttack: ReadPercent(r, "velocity-attack"), KeyScaling: ReadPercent(r, "key-scaling"));
            double output = ReadPercent(r, "output");
            heardWritten[n - 1] = r.Written("output");
            if (output == 0 && r.Written("filter")) throw r.Fail("filter says where an operator is heard: give it an output");
            string wave = r.Choice("wave"), table = r.Text("table"), sample = r.Text("sample");
            double[]? drawn = null;
            if (wave == "drawn")
            {
                drawn = DrawnCycle(r);
                wave = "wavetable";
            }
            else if (r.Written("points"))
            {
                throw r.Fail("points goes with wave drawn");
            }

            if (wave == "wavetable" && table is not ("basic" or "pwm")) tables[n - 1] = table;
            if (wave == "sample")
            {
                if (sample.Length == 0) throw r.Fail("a sample operator needs a sample (a WAV of the project)");
                samples[n - 1] = sample;
            }

            if (wave is "white" or "pink" or "brown")
            {
                foreach (string name in new[] { "ratio", "fixed", "coarse", "fine", "detune", "feedback", "phase", "phase-mode" })
                {
                    if (r.Written(name)) throw r.Fail($"noise has no {name}");
                }
            }

            (double ratio, double fixedHz) = OperatorFrequency(r);
            ops[n - 1] = new FmOperator(
                ratio, fixedHz, ReadPercent(r, "level"), r.Num("feedback"), env, output, r.Choice("filter"), wave, r.Num("pulse-width"), table,
                r.Num("position") / 100, (int)r.Num("root"), r.Choice("quality"), r.Num("phase"), r.Choice("phase-mode"), (int)r.Num("key-break"),
                r.Num("key-low"), r.Num("key-high"), r.Choice("key-low-curve"), r.Choice("key-high-curve"), drawn, centredPulse);
        }

        List<FmLink> links = [];
        if (sections.Where(s => s.Kind == "algorithm").ToList() is { Count: > 0 } algorithms)
        {
            if (algorithms.Count > 1) throw Wrong("there is more than one algorithm section");
            ApplyAlgorithm(For(block, specs, "algorithm", algorithms[0]), ops, heardWritten, links);
        }

        if (ops.All(o => o.Output == 0 || o.Level == 0)) throw Wrong("no operator is heard: give one an output, as in op 1 { output 100 % }");
        foreach (SectionNode s in linkNodes.OrderBy(s => Index(block, s, maxLinks, "link")))
        {
            Reader r = For(block, specs, "link", s);
            int Operator(string name)
            {
                double v = r.Num(name);
                return v == Math.Floor(v) && v >= 1 && v <= ops.Length ? (int)v - 1 : throw r.Fail($"{name} is the number of an operator, 1 to {ops.Length}");
            }

            int from = Operator("from"), to = Operator("to");
            if (from == to) throw r.Fail("from and to are the same operator: use its feedback");
            if (links.Any(l => l.From == from && l.To == to)) throw r.Fail($"the connection from {from + 1} to {to + 1} is written twice");
            string type = r.Choice("type");
            bool depth = type is "ring" or "amplitude";
            if (!depth && ops[to].Wave is "white" or "pink" or "brown") throw r.Fail($"noise has no {type} to modulate: use ring or amplitude");
            if (r.Written(depth ? "index" : "depth")) throw r.Fail($"a {type} connection takes {(depth ? "depth" : "index")}, not {(depth ? "index" : "depth")}");
            links.Add(new FmLink(from, to, depth ? ReadPercent(r, "depth") : r.Num("index"), type, Index(block, s, maxLinks, "link")));
        }

        return new FmSpec(ops, links);
    }

    /// <summary>
    /// The work of one note of a patch: <see cref="Oscillators.NoteWork"/> of the oscillators plus the FM operators (times 4 when an operator has quality
    /// high, as the whole stack then runs at 4 times the rate). More than <see cref="VoiceLimits.MaxProduct"/> is given as <c>MaxProduct + 1</c>.
    /// </summary>
    /// <param name="oscillators">The oscillators of the patch.</param>
    /// <param name="fm">The FM operators, or null.</param>
    /// <returns>The oscillator voices one note runs, capped at MaxProduct + 1.</returns>
    internal static long NoteWork(IReadOnlyList<OscillatorSpec> oscillators, FmSpec? fm)
    {
        long work = Oscillators.NoteWork(oscillators);
        if (fm is not null) work += (long)fm.Operators.Count * (fm.Operators.Any(o => o.Quality == "high") ? 4 : 1);
        return Math.Min(work, VoiceLimits.MaxProduct + 1);
    }

    /// <summary>Reads a patch.</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="rate">The sample rate (the glide time is read in frames).</param>
    /// <param name="gainDb">The level of the block (its <c>gain</c> option).</param>
    /// <param name="files">The wavetables and samples the patch names, for the caller to load.</param>
    /// <param name="allowFollow">Whether the source <c>follow</c> may be used (only when a sound is connected to the key input).</param>
    /// <param name="math">The maths of the block (#2515): the block's own (SampleMath.Of); there is no default (#2707).</param>
    /// <param name="centredPulse">Whether a pulse is heard without its offset (<see cref="Ample.Language.PulseOffset"/>).</param>
    /// <returns>The patch.</returns>
    /// <exception cref="AmpleException">AMP5351 when a section or an option is not usable.</exception>
    public static SynthPatch Read(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, int rate, double gainDb, out Files files, Ample.Audio.Engine.SampleMath math,
        bool allowFollow = false, bool centredPulse = false)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        foreach (string once in new[] { "voice", "accent", "filters", "amp", "shaper" })
        {
            if (sections.Count(s => s.Kind == once) > 1) throw new AmpleException("AMP5351", $"{block}: there is more than one {once} section");
        }

        // voice handling
        Reader v = For(block, specs, "voice", One(sections, "voice"));
        string[] glide = v.Text("glide").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string glideMode = glide.Length > 0 ? glide[0] : "off";
        if (!VoiceSettings.Glides.Contains(glideMode)) throw v.Fail($"glide {v.Text("glide")}: the mode is off, always or legato");
        double glideMs = 0;
        if (glide.Length > 1)
        {
            string time = UnitValues.Normalize(string.Join(' ', glide[1..]), "ms").Trim();
            Match m = NumberPattern().Match(time);
            if (!m.Success || !(m.Groups[2].Value.Length == 0 || m.Groups[2].Value.Equals("ms", StringComparison.OrdinalIgnoreCase))
                || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out glideMs) || glideMs is < 0 or > 10000)
            {
                throw v.Fail($"glide {v.Text("glide")}: the time is 0 to 10000 ms");
            }
        }

        VoiceSettings voice = new(
            (int)v.Num("voices"), v.Choice("mode"), v.Choice("priority"), v.Choice("steal"), glideMode, (long)Math.Round(glideMs * rate / 1000.0), v.Choice("glide-curve"),
            Rules: Rules(block, v, v.Choice("mode")));
        Reader a = For(block, specs, "accent", One(sections, "accent"));
        AccentSpec accent = new((int)a.Num("threshold"), ReadPercent(a, "amount"));

        // oscillators
        List<SectionNode> oscNodes = [.. sections.Where(s => s.Kind == "osc").OrderBy(s => Index(block, s, 64, "osc"))];
        if (oscNodes.Count == 0) oscNodes = [];
        List<OscillatorSpec> oscs = [];
        List<int> oscFilter = [];
        Dictionary<int, string> tables = [], samples = [];
        for (int i = 0; i < oscNodes.Count; i++)
        {
            SectionNode s = oscNodes[i];
            if (Index(block, s, 64, "osc") != i + 1) throw new AmpleException("AMP5351", $"{block}: osc {s.Label}: the oscillators are numbered 1, 2, 3 without gaps (expected osc {i + 1})");
            Reader r = For(block, specs, "osc", s);
            SectionNode? un = s.Sections.FirstOrDefault(c => c.Kind == "unison");
            Reader u = new(block, un, SpecOf(SpecOf(specs, "osc").Sections, "unison"), $"osc {s.Label} unison");
            string wave = r.Choice("wave"), table = r.Text("table"), sample = r.Text("sample");
            if (wave == "wavetable" && table is not ("basic" or "pwm")) tables[i] = table;
            if (wave == "sample")
            {
                if (sample.Length == 0) throw r.Fail("a sample oscillator needs a sample (a WAV of the project)");
                samples[i] = sample;
            }

            string filter = r.Text("filter");
            if (filter is not ("1" or "2")) throw r.Fail($"filter {filter} must be 1 or 2");
            oscFilter.Add(int.Parse(filter, CultureInfo.InvariantCulture));
            UnisonSpec unison = new((int)u.Num("voices"), u.Num("detune"), u.Choice("curve"), u.Num("spread"), u.Num("blend"), u.Num("pitch-spread"), u.Choice("phase"));
            oscs.Add(new OscillatorSpec(
                wave, r.Num("pulse-width"), (int)r.Num("octave"), r.Num("tune"), r.Num("fine"), r.Num("key-tracking"), r.Num("fixed"), r.Num("ratio"), r.Num("level"), r.Num("pan"),
                r.Flag("invert"), r.Num("phase"), r.Choice("phase-mode"), Reference(r, "sync", i), Reference(r, "ring", i), r.Num("ring-mix"), Reference(r, "am", i), r.Num("am-depth"),
                r.Choice("quality"), table, r.Num("position") / 100, (int)r.Num("root"), unison,
                r.Num("right-phase"), r.Num("right-detune"), r.Num("right-random"), r.Choice("am-mode"), r.Flag("mute"), centredPulse));
        }

        Dictionary<int, string> operatorTables = [], operatorSamples = [];
        FmSpec? fm = ReadFm(block, sections, specs, operatorTables, operatorSamples, centredPulse);
        if (oscs.Count == 0 && fm is null)
        {
            oscs.Add(new OscillatorSpec());
            oscFilter.Add(1);
        }

        // the work of the patch: the voices (polyphony) times the work of one note (NoteWork: the unison voices of the oscillators times their
        // oversampling, added up, plus the FM operators)
        if (VoiceLimits.Product(voice.Polyphony, (int)NoteWork(oscs, fm)) < 0)
        {
            string what = "the voices times the oscillator voices of one note (unison and quality high counted)";
            throw new AmpleException("AMP5351", $"{block}: {what} are more than {VoiceLimits.MaxProduct}: lower voices, the unison voices or the quality");
        }

        // filters
        Reader fr = For(block, specs, "filters", One(sections, "filters"));
        string routing = fr.Choice("routing");
        double mix = fr.Num("mix");
        List<FilterDef> filters = [];
        List<SectionNode> filterNodes = [.. sections.Where(s => s.Kind == "filter").OrderBy(s => Index(block, s, 3, "filter"))];
        for (int i = 0; i < filterNodes.Count; i++)
        {
            SectionNode s = filterNodes[i];
            if (Index(block, s, 3, "filter") != i + 1) throw new AmpleException("AMP5351", $"{block}: filter {s.Label}: the filters are numbered 1, 2, 3 without gaps (expected filter {i + 1})");
            Reader r = For(block, specs, "filter", s);
            string type = r.Choice("type"), model = r.Choice("model");
            if (!Filters.Takes(model, type)) throw r.Fail($"a {model} filter has no {type}");
            int env = r.Written("env") ? (int)r.Num("env") : Math.Min(8, i + 1);
            // a curve on the cutoff or the resonance is read over the song; the number of the spec is then not used
            string? Curve(string name) => Automation.Is(r.Text(name)) && !Fades.Is(r.Text(name)) && !ControlBinding.Is(r.Text(name)) ? r.Text(name) : null;
            string? cutoffCurve = Curve("cutoff"), resonanceCurve = Curve("resonance");
            filters.Add(new FilterDef(
                new FilterSpec(
                    type, model, int.Parse(r.Choice("slope"), CultureInfo.InvariantCulture), cutoffCurve is null ? r.Num("cutoff") : 1000,
                    resonanceCurve is null ? r.Num("resonance") : 0, r.Num("drive"), r.Num("gain"), r.Num("key-tracking"),
                    r.Num("velocity"), r.Num("env-amount"), r.Num("vowel"), r.Choice("env-law"))
                { Maths = math }, env, cutoffCurve, resonanceCurve));
        }

        // envelopes and LFOs
        Reader amp = For(block, specs, "amp", One(sections, "amp"));
        EnvelopeSpec ampSpec = Adsr(amp, true);
        double volume = ReadPercent(amp, "volume");
        if (amp.Choice("volume-curve") == "nectar") volume = EnvelopeSpec.NectarVolume(volume);
        EnvDef?[] envs = new EnvDef?[8];
        foreach (SectionNode s in sections.Where(s => s.Kind == "env"))
        {
            int n = Index(block, s, 8, "env");
            if (envs[n - 1] is not null) throw new AmpleException("AMP5351", $"{block}: env {n} is written twice");
            Reader r = For(block, specs, "env", s);
            string points = r.Text("points");
            bool bipolar = r.Choice("output") == "bipolar", invert = r.Flag("invert");
            envs[n - 1] = points.Length > 0 ? new EnvDef(null, Points(r, points), bipolar, invert) : new EnvDef(Adsr(r), null, bipolar, invert);
        }

        LfoSpec?[] lfos = new LfoSpec?[8];
        foreach (SectionNode s in sections.Where(s => s.Kind == "lfo"))
        {
            int n = Index(block, s, 8, "lfo");
            if (lfos[n - 1] is not null) throw new AmpleException("AMP5351", $"{block}: lfo {n} is written twice");
            lfos[n - 1] = Lfo(For(block, specs, "lfo", s));
        }

        // macros and the modulation matrix
        MacroSpec[] macros = new MacroSpec[8];
        for (int i = 0; i < 8; i++) macros[i] = new MacroSpec();
        foreach (SectionNode s in sections.Where(s => s.Kind == "macro"))
        {
            int n = Index(block, s, 8, "macro");
            Reader r = For(block, specs, "macro", s);
            macros[n - 1] = new MacroSpec(r.Text("name"), ReadPercent(r, "value"));
        }

        List<ModSlot> mods = [];
        foreach (SectionNode s in sections.Where(s => s.Kind == "mod").OrderBy(s => Index(block, s, VoiceLimits.Options["mod-slots"].Ceiling, "mod")))
        {
            Reader r = For(block, specs, "mod", s);
            mods.Add(new ModSlot(r.Text("from"), r.Text("to"), ReadPercent(r, "amount"), r.Choice("curve"), r.Text("via"), r.Num("smooth")));
        }

        int envCount = envs.Select((e, i) => e is null ? 0 : i + 1).DefaultIfEmpty(0).Max(), lfoCount = lfos.Select((l, i) => l is null ? 0 : i + 1).DefaultIfEmpty(0).Max();
        if (!allowFollow && mods.Any(m => m.Source == "follow" || m.Via == "follow")) throw new AmpleException("AMP5351",
            $"{block}: the source follow listens to the key input: connect a sound to key (from kick.audio -> key)");
        int highestLink = fm?.Links.Select(l => l.Number).DefaultIfEmpty(0).Max() ?? 0;
        ShaperSpec? shaper = ReadShaper(block, sections, specs);
        IReadOnlyList<string> problems = ModMatrix.Problems(mods, (oscs.Count, filters.Count, envCount, lfoCount), null, fm?.Operators.Count ?? 0, highestLink, shaper is not null);
        if (problems.Count > 0) throw new AmpleException("AMP5351", $"{block}: {problems[0]}");
        foreach ((int i, string name) in operatorTables) tables[100 + i] = name;
        files = new Files(tables, samples, operatorSamples);
        return new SynthPatch(
            voice, accent, oscs, oscFilter, filters, routing, mix, ampSpec, envs, lfos, mods, macros, gainDb, v.Num("follow-attack"), v.Num("follow-release"), fm,
            v.Num("dc-block"), (long)v.Num("start-offset"), v.Choice("start-rounding") == "nearest", volume,
            shaper, v.Text("tuning").Trim('"'), (int)v.Num("tuning-root"));
    }

    // what a new note does to the notes before it (new-note, duplicate, duplicate-action, fade-out of the voice section of synth and sampler)
    private static VoiceRules? Rules(string block, Reader voice, string mode) => VoiceRules.Of(
        block, voice.Choice("new-note"), voice.Choice("duplicate"), voice.Choice("duplicate-action"), voice.Num("fade-out"), mode,
        [.. NoteRuleWords.Where(voice.Written)]);
}
