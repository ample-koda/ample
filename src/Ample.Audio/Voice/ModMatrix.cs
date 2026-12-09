using System.Globalization;
using System.Numerics;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>One slot of the modulation matrix (plan instrument-depth M6): a source moves a destination.</summary>
/// <param name="Source">The source (<see cref="ModSources"/>), for example env2, lfo1, velocity, macro3, cc74.</param>
/// <param name="Destination">The destination path (<see cref="ModDestinations"/>), for example filter1.cutoff, osc2.pitch, amp.level.</param>
/// <param name="Amount">How far the source moves the destination, -1..1 (bipolar); 1 is the full span of the destination.</param>
/// <param name="Curve">linear, exponential, logarithmic or s-curve, applied to the source before the amount (symmetric around 0).</param>
/// <param name="Via">A second source that scales this slot (a mod wheel that scales an LFO), or empty.</param>
/// <param name="SmoothMs">How slowly the destination follows (a one-pole smoothing), 0 for none.</param>
/// <param name="Table">A curve of 128 points over the source 0..1 (linear between the points, values -1..1) that replaces <paramref name="Curve"/>, or null.</param>
/// <param name="StepCc">The source is rounded down to a multiple of this many controller steps (of 127) first; 0 for none.</param>
public sealed record ModSlot(
    string Source, string Destination, double Amount = 1, string Curve = "linear", string Via = "", double SmoothMs = 0, IReadOnlyList<double>? Table = null, int StepCc = 0)
{
    /// <summary>The curves of a slot.</summary>
    public static readonly IReadOnlyList<string> Curves = ["linear", "exponential", "logarithmic", "s-curve"];
}

/// <summary>A macro (plan instrument-depth M6, macros 1-8): one named knob that slots can use as the source <c>macroN</c>.</summary>
/// <param name="Name">The name shown in the editor.</param>
/// <param name="Value">The position, 0..1.</param>
public sealed record MacroSpec(string Name = "", double Value = 0);

/// <summary>Accent of a voice (plan instrument-depth M9, TS404/303): a note at or above the threshold is accented, and the source <c>accent</c> then has the amount.</summary>
/// <param name="Threshold">The velocity from which a note is accented, 1..127 (128: never).</param>
/// <param name="Amount">The value of the source for an accented note, 0..1.</param>
public sealed record AccentSpec(int Threshold = 128, double Amount = 1)
{
    /// <summary>The value of the source <c>accent</c> for a note.</summary>
    /// <param name="velocity">The velocity.</param>
    /// <returns>The amount for an accented note, else 0.</returns>
    public double Value(int velocity) => velocity >= Threshold ? Amount : 0;
}

/// <summary>The sources of the modulation matrix: a fixed list, every one a number per frame.</summary>
public static class ModSources
{
    /// <summary>The most envelopes and LFOs and the number of macros.</summary>
    public const int Count8 = 8;

    /// <summary>The fixed (not numbered) sources.</summary>
    public static readonly IReadOnlyList<string> Fixed =
    [
        "velocity", "release-velocity", "key", "aftertouch", "poly-aftertouch", "modwheel", "pitchbend", "x", "y", "pressure", "age", "random", "follow", "constant", "accent",
    ];

    /// <summary>Every source name, in the order of the value array: env1..8, lfo1..8, macro1..8, the fixed ones, then cc0..cc127.</summary>
    public static readonly IReadOnlyList<string> All = Build();

    private static readonly Dictionary<string, int> Indexes = All.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => p.i, StringComparer.Ordinal);

    private static List<string> Build()
    {
        List<string> all = [];
        for (int i = 1; i <= Count8; i++) all.Add("env" + i.ToString(CultureInfo.InvariantCulture));
        for (int i = 1; i <= Count8; i++) all.Add("lfo" + i.ToString(CultureInfo.InvariantCulture));
        for (int i = 1; i <= Count8; i++) all.Add("macro" + i.ToString(CultureInfo.InvariantCulture));
        all.AddRange(Fixed);
        for (int i = 0; i < 128; i++) all.Add("cc" + i.ToString(CultureInfo.InvariantCulture));
        all.Add("timbre");   // last, so that no older source changes its place
        return all;
    }

    /// <summary>The place of a source in the value array, or -1.</summary>
    /// <param name="name">The source.</param>
    /// <returns>The index.</returns>
    public static int Index(string name) => name is not null && Indexes.TryGetValue(name, out int i) ? i : -1;

    /// <summary>The value of the source <c>key</c> for a note: -1..1 over five octaves each side of middle C.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The value.</returns>
    public static double Key(double note) => Math.Max(-1, Math.Min(1, (note - 60) / 60.0));

    /// <summary>The value of the source <c>age</c>: 0 at the note start, 1 after 10 seconds.</summary>
    /// <param name="seconds">The seconds since the note started.</param>
    /// <returns>The value.</returns>
    public static double Age(double seconds) => Math.Max(0, Math.Min(1, seconds / 10.0));

    /// <summary>The value of the source <c>random</c> for a note: 0..1, from the song seed and the number of the note (the step generator of the random curves).</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="noteIndex">The number of the note.</param>
    /// <returns>The value.</returns>
    public static double Random(ulong seed, long noteIndex)
    {
        const long steps = 1 << 24;
        return NoteRandom.Step(NoteRandom.Explicit(new BigInteger(seed)), "mod.random", noteIndex, steps) / (double)(steps - 1);
    }
}

/// <summary>How a destination takes the matrix offset (the sum of its slots, 1 is the full span).</summary>
public enum ModMode
{
    /// <summary>The base plus the offset times the span.</summary>
    Add,

    /// <summary>The base times 2 to the power of the offset times the span (octaves of a cutoff, a rate or a time).</summary>
    Octaves,
}

/// <summary>A destination: how the offset applies and the range the result stays in.</summary>
/// <param name="Mode">How the offset applies.</param>
/// <param name="Span">What an offset of 1 means: in the unit of the option (semitones, dB, %) or in octaves.</param>
/// <param name="Min">The lowest result.</param>
/// <param name="Max">The highest result.</param>
/// <param name="Unit">The unit shown to the person.</param>
public sealed record ModDestination(ModMode Mode, double Span, double Min, double Max, string Unit);

/// <summary>
/// The destinations of the modulation matrix (plan instrument-depth M6): every numeric option of the oscillators, unison, filters, envelopes, LFOs and the voice
/// output. A path is <c>osc2.pitch</c>, <c>osc1.unison.detune</c>, <c>filter3.cutoff</c>, <c>env4.release</c>, <c>lfo1.rate</c>, <c>amp.level</c>.
/// </summary>
public static class ModDestinations
{
    private static readonly Dictionary<string, (string Kind, ModDestination Dest)> Table = new(StringComparer.Ordinal)
    {
        ["osc.pitch"] = ("osc", new(ModMode.Add, 48, -96, 96, "semitones")),
        ["osc.fine"] = ("osc", new(ModMode.Add, 100, -100, 100, "cents")),
        ["osc.level"] = ("osc", new(ModMode.Add, 48, -96, 12, "dB")),
        ["osc.pan"] = ("osc", new(ModMode.Add, 100, -100, 100, "%")),
        ["osc.width"] = ("osc", new(ModMode.Add, 49, 1, 99, "%")),
        ["osc.position"] = ("osc", new(ModMode.Add, 1, 0, 1, "")),
        ["osc.phase"] = ("osc", new(ModMode.Add, 360, 0, 360, "degrees")),
        ["osc.ring"] = ("osc", new(ModMode.Add, 100, 0, 100, "%")),
        ["osc.am"] = ("osc", new(ModMode.Add, 100, 0, 100, "%")),
        ["osc.unison.detune"] = ("osc", new(ModMode.Add, 100, 0, 1200, "cents")),
        ["osc.unison.spread"] = ("osc", new(ModMode.Add, 100, 0, 100, "%")),
        ["osc.unison.blend"] = ("osc", new(ModMode.Add, 100, 0, 100, "%")),
        ["osc.unison.pitch-spread"] = ("osc", new(ModMode.Add, 1, 0, 4, "octaves")),
        ["filter.cutoff"] = ("filter", new(ModMode.Octaves, 8, 20, 20000, "Hz")),
        ["filter.resonance"] = ("filter", new(ModMode.Add, 100, 0, 100, "%")),
        ["filter.drive"] = ("filter", new(ModMode.Add, 100, 0, 100, "%")),
        ["filter.gain"] = ("filter", new(ModMode.Add, 24, -24, 24, "dB")),
        ["filter.vowel"] = ("filter", new(ModMode.Add, 4, 0, 4, "")),
        ["filters.mix"] = ("filters", new(ModMode.Add, 100, 0, 100, "%")),
        ["env.delay"] = ("env", new(ModMode.Octaves, 4, 0, 60000, "ms")),
        ["env.attack"] = ("env", new(ModMode.Octaves, 4, 0, 60000, "ms")),
        ["env.hold"] = ("env", new(ModMode.Octaves, 4, 0, 60000, "ms")),
        ["env.decay"] = ("env", new(ModMode.Octaves, 4, 0, 60000, "ms")),
        ["env.sustain"] = ("env", new(ModMode.Add, 1, 0, 1, "")),
        ["env.release"] = ("env", new(ModMode.Octaves, 4, 0, 60000, "ms")),
        ["lfo.rate"] = ("lfo", new(ModMode.Octaves, 4, 0.001, 200, "Hz")),
        ["lfo.depth"] = ("lfo", new(ModMode.Add, 1, 0, 2, "")),
        ["lfo.width"] = ("lfo", new(ModMode.Add, 1, 0, 1, "")),
        ["op.level"] = ("op", new(ModMode.Add, 1, 0, 1, "")),
        ["op.output"] = ("op", new(ModMode.Add, 1, 0, 1, "")),
        ["op.ratio"] = ("op", new(ModMode.Octaves, 4, 0, 64, "")),
        ["op.feedback"] = ("op", new(ModMode.Add, 8, 0, 8, "")),
        ["op.detune"] = ("op", new(ModMode.Add, 1200, -1200, 1200, "cents")),
        ["link.index"] = ("link", new(ModMode.Add, 10, 0, 100, "")),
        ["link.depth"] = ("link", new(ModMode.Add, 1, 0, 1, "")),
        ["amp.level"] = ("amp", new(ModMode.Add, 48, -96, 12, "dB")),
        ["amp.pan"] = ("amp", new(ModMode.Add, 100, -100, 100, "%")),
        ["amp.pitch"] = ("amp", new(ModMode.Add, 48, -96, 96, "semitones")),
        ["shaper.drive"] = ("shaper", new(ModMode.Add, 48, 0, 48, "dB")),
        ["shaper.bias"] = ("shaper", new(ModMode.Add, 100, -100, 100, "%")),
        ["shaper.mix"] = ("shaper", new(ModMode.Add, 100, 0, 100, "%")),
    };

    /// <summary>The names of every destination with its number written as n (osc.pitch is written osc1.pitch).</summary>
    public static IReadOnlyList<string> Kinds => [.. Table.Keys];

    /// <summary>Finds a destination by its path.</summary>
    /// <param name="path">The path, for example filter2.cutoff or osc1.unison.detune.</param>
    /// <param name="counts">How many of each kind exist: oscillators, filters, envelopes, LFOs (the number in the path must be one of them).</param>
    /// <returns>The destination, or null when the path is not one.</returns>
    /// <param name="operators">How many FM operators exist (op1 to opN), or 0.</param>
    /// <param name="links">The highest number of an FM link section (link1 to linkN), or 0.</param>
    /// <param name="shaper">Whether the instrument has a shaper section (shaper.drive, bias and mix).</param>
    public static ModDestination? Find(string path, (int Oscillators, int Filters, int Envelopes, int Lfos) counts, int operators = 0, int links = 0, bool shaper = false)
    {
        if (string.IsNullOrEmpty(path)) return null;
        int dot = path.IndexOf('.', StringComparison.Ordinal);
        if (dot < 1) return null;
        string head = path[..dot], rest = path[(dot + 1)..];
        int cut = head.Length;
        while (cut > 0 && char.IsAsciiDigit(head[cut - 1])) cut--;
        string kind = head[..cut], digits = head[cut..];
        if (digits.Length == 0)
        {
            bool unnumbered = head is "amp" or "filters" || (shaper && head == "shaper");
            return Table.TryGetValue(head + "." + rest, out (string Kind, ModDestination Dest) one) && one.Kind == head && unnumbered ? one.Dest : null;
        }

        if (digits.Length > 2 || digits[0] == '0' || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return null;
        int max = kind switch { "osc" => counts.Oscillators, "filter" => counts.Filters, "env" => counts.Envelopes, "lfo" => counts.Lfos, "op" => operators, "link" => links, _ => 0 };
        if (n < 1 || n > max) return null;
        return Table.TryGetValue(kind + "." + rest, out (string Kind, ModDestination Dest) hit) && hit.Kind == kind ? hit.Dest : null;
    }

    /// <summary>Applies an offset to a base value.</summary>
    /// <param name="d">The destination.</param>
    /// <param name="baseValue">The option's own value.</param>
    /// <param name="offset">The sum of the slots, 1 is the full span.</param>
    /// <returns>The value to use, kept inside the range of the destination.</returns>
    public static double Apply(ModDestination d, double baseValue, double offset)
    {
        ArgumentNullException.ThrowIfNull(d);
        double v = d.Mode == ModMode.Add ? baseValue + (offset * d.Span) : baseValue * EngineMath.Exp2(offset * d.Span);
        return Math.Max(d.Min, Math.Min(d.Max, v));
    }
}

/// <summary>
/// The modulation matrix of a voice (plan instrument-depth M6): up to 32 slots, each with a source, a destination, a bipolar amount, a curve, a "via" source that
/// scales it and a smoothing. Per frame the caller fills the source values (<see cref="ModSources.Index"/>) and asks for the offset of each destination; the
/// only state is the smoothing, which starts at every note (so a range build gives the frames of the full build). Sines and exponentials come from
/// <see cref="EngineMath"/>. JavaScript twin: createModMatrix in web/lib/voice-modmatrix.mjs; shared corpus spec-tests/voice-modmatrix/cases.json.
/// </summary>
public sealed class ModMatrix
{
    /// <summary>The most slots a matrix may have, whatever the project says (the hard ceiling of the option).</summary>
    public static int MaxSlots => VoiceLimits.Options["mod-slots"].Ceiling;

    private readonly ModSlot[] slots;
    private readonly int[] source;
    private readonly int[] via;
    private readonly int[] target;
    private readonly double[] pole;
    private readonly double[] smoothed;
    private readonly string[] names;

    /// <summary>Makes a matrix for a voice.</summary>
    /// <param name="specs">The slots; every source, via and curve must be known and every destination must exist (see <see cref="Problems"/>).</param>
    /// <param name="sampleRate">The sample rate.</param>
    public ModMatrix(IReadOnlyList<ModSlot> specs, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(specs);
        if (specs.Count > MaxSlots) throw new ArgumentException($"A matrix has at most {MaxSlots} slots.", nameof(specs));
        slots = [.. specs];
        source = new int[slots.Length];
        via = new int[slots.Length];
        target = new int[slots.Length];
        pole = new double[slots.Length];
        smoothed = new double[slots.Length];
        List<string> distinct = [];
        for (int i = 0; i < slots.Length; i++)
        {
            source[i] = ModSources.Index(slots[i].Source);
            via[i] = string.IsNullOrEmpty(slots[i].Via) ? -1 : ModSources.Index(slots[i].Via);
            if (source[i] < 0) throw new ArgumentException($"\"{slots[i].Source}\" is not a modulation source.", nameof(specs));
            if (!string.IsNullOrEmpty(slots[i].Via) && via[i] < 0) throw new ArgumentException($"\"{slots[i].Via}\" is not a modulation source.", nameof(specs));
            int at = distinct.IndexOf(slots[i].Destination);
            if (at < 0) { distinct.Add(slots[i].Destination); at = distinct.Count - 1; }
            target[i] = at;
            double ms = Math.Max(0, slots[i].SmoothMs);
            pole[i] = ms <= 0 ? 0 : EngineMath.Exp(-1000.0 / (ms * sampleRate));
        }

        names = [.. distinct];
        Offsets = new double[names.Length];
    }

    /// <summary>The destinations the slots use, each once, in the order of <see cref="Offsets"/>.</summary>
    public IReadOnlyList<string> Destinations => names;

    /// <summary>The offset of each destination after <see cref="Evaluate"/>.</summary>
    public double[] Offsets { get; }

    /// <summary>The problems of a list of slots (an unknown source, curve or destination, too many slots), one sentence each.</summary>
    /// <param name="specs">The slots.</param>
    /// <param name="counts">How many oscillators, filters, envelopes and LFOs exist.</param>
    /// <param name="project">The <c>limits</c> of the project settings, or null.</param>
    /// <param name="operators">How many FM operators exist.</param>
    /// <param name="links">The highest number of an FM link section.</param>
    /// <param name="shaper">Whether the instrument has a shaper section.</param>
    /// <returns>The problems.</returns>
    public static IReadOnlyList<string> Problems(
        IReadOnlyList<ModSlot> specs, (int Oscillators, int Filters, int Envelopes, int Lfos) counts, IReadOnlyDictionary<string, string>? project, int operators = 0,
        int links = 0, bool shaper = false)
    {
        ArgumentNullException.ThrowIfNull(specs);
        List<string> problems = [];
        string? over = VoiceLimits.Over("mod-slots", specs.Count, project, "the matrix");
        if (over is not null) problems.Add(over);
        for (int i = 0; i < specs.Count; i++)
        {
            ModSlot s = specs[i];
            string at = $"mod {i + 1}";
            if (ModSources.Index(s.Source) < 0) problems.Add($"{at}: \"{s.Source}\" is not a modulation source");
            if (!string.IsNullOrEmpty(s.Via) && ModSources.Index(s.Via) < 0) problems.Add($"{at}: \"{s.Via}\" is not a modulation source (via)");
            if (ModDestinations.Find(s.Destination, counts, operators, links, shaper) is null) problems.Add($"{at}: \"{s.Destination}\" is not a destination of this instrument");
            if (!ModSlot.Curves.Contains(s.Curve)) problems.Add($"{at}: the curve \"{s.Curve}\" is not one of {string.Join(", ", ModSlot.Curves)}");
            if (!(s.Amount >= -1 && s.Amount <= 1)) problems.Add($"{at}: the amount must be from -100 % to 100 %");
            if (!(s.SmoothMs >= 0 && s.SmoothMs <= 10000)) problems.Add($"{at}: the smoothing must be from 0 to 10000 ms");
        }

        return problems;
    }

    /// <summary>A source value shaped by a curve, symmetric around 0.</summary>
    /// <param name="curve">linear, exponential, logarithmic or s-curve.</param>
    /// <param name="v">The value, -1..1 (sources of 0..1 stay inside it).</param>
    /// <returns>The shaped value.</returns>
    public static double Shape(string curve, double v)
    {
        double a = Math.Min(1, Math.Abs(v));
        double y = curve switch
        {
            "exponential" => a * a,
            "logarithmic" => Math.Sqrt(a),
            "s-curve" => a * a * (3 - (2 * a)),
            _ => a,
        };
        return v < 0 ? -y : y;
    }

    /// <summary>The value of a 128-point curve at a source value: the source 0..1 is placed on the points and read linearly between two of them.</summary>
    /// <param name="table">The 128 points.</param>
    /// <param name="v">The source value (clamped to 0..1).</param>
    /// <returns>The curve value.</returns>
    public static double TableAt(IReadOnlyList<double> table, double v)
    {
        ArgumentNullException.ThrowIfNull(table);
        double at = Math.Clamp(v, 0, 1) * (table.Count - 1);
        int i = Math.Min((int)Math.Floor(at), table.Count - 2);
        return table[i] + ((table[i + 1] - table[i]) * (at - i));
    }

    /// <summary>The source of a slot after its step and curve (before the amount).</summary>
    /// <summary>The value of a controller after the step and the curve or table of a slot (before its amount).</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="v">The value, 0..1.</param>
    /// <returns>The shaped value.</returns>
    internal static double ShapedValue(ModSlot slot, double v) => Shaped(slot, v);

    private static double Shaped(ModSlot slot, double v)
    {
        if (slot.StepCc > 0) v = Math.Floor(Math.Round(v * 127, MidpointRounding.AwayFromZero) / slot.StepCc) * slot.StepCc / 127;
        return slot.Table is { Count: >= 2 } table ? TableAt(table, v) : Shape(slot.Curve, v);
    }

    /// <summary>Starts again at a note: the smoothing begins at 0.</summary>
    public void Reset() { Array.Clear(smoothed); }

    /// <summary>Works out the offset of every destination for one frame.</summary>
    /// <param name="values">The value of every source (<see cref="ModSources.All"/>), one frame.</param>
    public void Evaluate(ReadOnlySpan<double> values)
    {
        Array.Clear(Offsets);
        for (int i = 0; i < slots.Length; i++)
        {
            double v = Shaped(slots[i], values[source[i]]) * slots[i].Amount;
            if (via[i] >= 0) v *= values[via[i]];
            if (pole[i] > 0) { smoothed[i] = (pole[i] * smoothed[i]) + ((1 - pole[i]) * v); v = smoothed[i]; }
            Offsets[target[i]] += v;
        }
    }

    /// <summary>The offset of a destination after <see cref="Evaluate"/>, or 0 when no slot uses it.</summary>
    /// <param name="destination">The path.</param>
    /// <returns>The offset.</returns>
    public double OffsetOf(string destination)
    {
        for (int i = 0; i < names.Length; i++)
            if (names[i] == destination) return Offsets[i];
        return 0;
    }
}

/// <summary>The envelope follower (the source <c>follow</c>): the level of an audio input (a sidechain) with an attack and a release, per sample.</summary>
public sealed class EnvelopeFollower
{
    private readonly double attack;
    private readonly double release;
    private double level;

    /// <summary>Makes a follower.</summary>
    /// <param name="attackMs">How fast it rises, in ms.</param>
    /// <param name="releaseMs">How fast it falls, in ms.</param>
    /// <param name="sampleRate">The sample rate.</param>
    public EnvelopeFollower(double attackMs, double releaseMs, int sampleRate)
    {
        attack = attackMs <= 0 ? 0 : EngineMath.Exp(-1000.0 / (attackMs * sampleRate));
        release = releaseMs <= 0 ? 0 : EngineMath.Exp(-1000.0 / (releaseMs * sampleRate));
    }

    /// <summary>Takes one sample.</summary>
    /// <param name="x">The input sample.</param>
    /// <returns>The level, 0..1 for an input of -1..1.</returns>
    public double Process(double x)
    {
        double a = Math.Abs(x);
        double pole = a > level ? attack : release;
        level = (pole * level) + ((1 - pole) * a);
        return level;
    }
}
