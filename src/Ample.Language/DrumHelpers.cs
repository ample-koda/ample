using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>
/// Drum helpers (plan note-tools NT12): a voice line of a <c>drums</c> block, <c>hat = every(1/8) | accent(every 4) | chance(85%)</c>, is an expression that is evaluated
/// into the grid of NT11 when the song is checked and when it is built, so a programmed pattern and a written one are the same thing after evaluation. The helpers are
/// listed in <c>spec/note-ops.json</c> under <c>drumOps</c>; JavaScript twin: <c>web/lib/drum-helpers.mjs</c>, shared corpus <c>spec-tests/drum-helpers/cases.json</c>.
/// Everything is deterministic: a helper that draws (density, mutate, humanize, choose, variation) takes <c>seed=</c>; <c>chance(p)</c> writes <c>?p</c> on the hits, so it is
/// decided by the build with the block's <c>seed</c>, exactly as a written <c>x?</c>.
/// </summary>
public static class DrumHelpers
{
    /// <summary>The most steps one voice line may make.</summary>
    public const int MaxSteps = 4096;

    /// <summary>The longest expression.</summary>
    public const int MaxText = 4000;

    /// <summary>The deepest nesting.</summary>
    public const int MaxDepth = 32;

    /// <summary>The work one block may do (steps touched by all helpers together).</summary>
    public const long MaxFuel = 2_000_000;

    /// <summary>The helpers by name (the same list as <c>drumOps</c> in spec/note-ops.json; a test compares them).</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "grid", "euclid", "every", "on", "off", "roll", "rotate", "shift", "reverse", "invert", "density", "mutate", "humanize", "accent", "strength",
        "crescendo", "decrescendo", "swing", "chance", "ratchet", "flam", "choose", "variation",
    ];

    /// <summary>The named patterns of the engine as grids (the same text as the engine and the step editors).</summary>
    public static readonly IReadOnlyDictionary<string, string> Named = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["beat-A"] = "kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
        ["beat-B"] = "kick:x.....x.x.....x. snare:....x.......x... hat:x.x.x.x.x.x.x.x.",
    };

    /// <summary>Whether a parameter of a drums block is a voice line (its value starts with <c>=</c>).</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>True for a voice line.</returns>
    public static bool IsVoiceLine(string value) => (value ?? string.Empty).TrimStart().StartsWith('=');

    /// <summary>The voice lines of a drums block, in order: the voice and its expression (without the <c>=</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<(string Voice, string Expression, int Line)> LinesOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return [.. block.Parameters.Where(p => IsVoiceLine(p.Value)).Select(p => (p.Name.ToLowerInvariant(), p.Value.TrimStart()[1..].Trim(), p.Line))];
    }

    /// <summary>
    /// The pattern the build plays: the block's <c>pattern</c> with every voice line evaluated into a grid (a line replaces the voice of the same name, a new voice
    /// is added at the end). Without voice lines it is the pattern text unchanged, so the takes of older songs stay the same. A voice the pattern writes more than
    /// once (two lanes, both played) is replaced as a whole: the grid takes the place and the options of its first lane and the other lanes go; a line cannot follow
    /// such a voice (an error, AMP2102), because it has no single grid.
    /// </summary>
    /// <param name="pattern">The pattern parameter.</param>
    /// <param name="lines">The voice lines.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="errors">The voice lines that could not be evaluated and why.</param>
    /// <param name="version">The AMPLE version the grids are written for (an ample 1 song reads x7 as two steps; issue 1837). The build reads the blocks of
    /// AmpleVersions.ForBuild, which are written for the current version.</param>
    /// <returns>The pattern.</returns>
    public static string Effective(
        string pattern, IReadOnlyList<(string Voice, string Expression, int Line)> lines, int stepsPerBar, double beatsPerBar, out List<(string Voice, int Line, string Error)> errors,
        int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(lines);
        errors = [];
        if (lines.Count == 0) return pattern;
        List<(string Voice, string Steps, string Options)> voices = WrittenVoices(pattern);
        Evaluator ev = Over(voices, lines, stepsPerBar, beatsPerBar, version);
        Dictionary<string, (string Grid, int Swing)> made = new(StringComparer.Ordinal);
        foreach ((string voice, _, int line) in lines)
        {
            if (made.ContainsKey(voice)) continue;
            (Pattern? result, string? error) = ev.Line(voice);
            if (result is null) { errors.Add((voice, line, error ?? "it cannot be evaluated")); continue; }
            made[voice] = (Write(result.Steps, version), result.Swing);
        }

        List<string> parts = [];
        HashSet<string> replaced = new(StringComparer.Ordinal);
        foreach ((string voice, string steps, string options) in voices)
        {
            if (replaced.Contains(voice)) continue;   // a later lane of a voice that a line replaced
            if (made.Remove(voice, out (string Grid, int Swing) line))
            {
                replaced.Add(voice);
                parts.Add(Part(voice, line.Grid, WithSwing(options, line.Swing)));
            }
            else
            {
                parts.Add(Part(voice, steps, options));
            }
        }

        foreach ((string voice, _, _) in lines)
        {
            if (made.Remove(voice, out (string Grid, int Swing) line)) parts.Add(Part(voice, line.Grid, WithSwing(string.Empty, line.Swing)));
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// What each voice line makes, in the order of the lines, evaluated together as the build does (<see cref="Effective"/>): a line may follow the written voices
    /// and the voices other lines make. The step editors show these.
    /// </summary>
    /// <param name="pattern">The pattern parameter.</param>
    /// <param name="lines">The voice lines.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="version">The AMPLE version the grids are written for.</param>
    /// <returns>Per line the grid and the swing it sets (-1 when none), or the error.</returns>
    public static IReadOnlyList<(string Voice, string? Grid, int Swing, string? Error)> EvaluateLines(
        string pattern, IReadOnlyList<(string Voice, string Expression, int Line)> lines, int stepsPerBar, double beatsPerBar, int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0) return [];
        Evaluator ev = Over(WrittenVoices(pattern), lines, stepsPerBar, beatsPerBar, version);
        List<(string Voice, string? Grid, int Swing, string? Error)> shown = [];
        foreach ((string voice, _, _) in lines)
        {
            (Pattern? result, string? error) = ev.Line(voice);
            shown.Add(result is null ? (voice, null, -1, error ?? "it cannot be evaluated") : (voice, Write(result.Steps, version), result.Swing, null));
        }

        return shown;
    }

    // the lanes of a pattern text (a named pattern is its grid): the lower-case voice, its steps and its options, in order; a voice may come more than once
    private static List<(string Voice, string Steps, string Options)> WrittenVoices(string pattern)
    {
        string text = (pattern ?? string.Empty).Trim().Trim('"');
        if (Named.TryGetValue(text, out string? named)) text = named;
        List<(string Voice, string Steps, string Options)> voices = [];
        foreach (string part in text.Split([' ', '|', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;
            string rest = part[(colon + 1)..];
            int at = rest.IndexOf('@', StringComparison.Ordinal);
            voices.Add((part[..colon].ToLowerInvariant(), at < 0 ? rest : rest[..at], at < 0 ? string.Empty : rest[(at + 1)..]));
        }

        return voices;
    }

    // the evaluator over the written lanes: a voice written once can be followed; one written more than once cannot (it has no single grid)
    private static Evaluator Over(
        List<(string Voice, string Steps, string Options)> voices, IReadOnlyList<(string Voice, string Expression, int Line)> lines, int stepsPerBar, double beatsPerBar,
        int version)
    {
        Dictionary<string, string> written = new(StringComparer.Ordinal);
        Dictionary<string, int> lanes = new(StringComparer.Ordinal);
        foreach ((string voice, string steps, _) in voices)
        {
            written.TryAdd(voice, steps);
            lanes[voice] = lanes.GetValueOrDefault(voice) + 1;
        }

        return new Evaluator(stepsPerBar, beatsPerBar, written, lines, version) { Doubled = lanes.Where(l => l.Value > 1).ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal) };
    }

    /// <summary>The pattern the build plays for a block (see <see cref="Effective"/>); a voice line that cannot be evaluated is left out (the check reports it, AMP2102).</summary>
    /// <param name="block">The drums block.</param>
    /// <param name="written">Its pattern parameter.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="version">The AMPLE version the grids are written for (the current one for a block of AmpleVersions.ForBuild).</param>
    /// <returns>The pattern.</returns>
    public static string PatternOf(BlockNode block, string written, int stepsPerBar, double beatsPerBar, int version = AmpleVersions.Current) =>
        Effective(written, LinesOf(block), stepsPerBar, beatsPerBar, out _, version);

    /// <summary>Evaluates one expression on its own (the shared corpus and the editors' preview): the grid text and the swing it sets, or the error.</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="stepsPerBar">The steps of a bar.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="voices">The written voices it may name.</param>
    /// <param name="version">The AMPLE version the grids are written for.</param>
    /// <returns>The grid, the swing (-1 when none) and the error.</returns>
    public static (string? Grid, int Swing, string? Error) Evaluate(
        string expression, int stepsPerBar, double beatsPerBar, IReadOnlyDictionary<string, string>? voices = null, int version = AmpleVersions.Current)
    {
        Evaluator ev = new(stepsPerBar, beatsPerBar, voices ?? new Dictionary<string, string>(), [("_", expression, 0)], version);
        (Pattern? p, string? error) = ev.Line("_");
        return p is null ? (null, -1, error) : (Write(p.Steps, version), p.Swing, null);
    }

    private static string Part(string voice, string steps, string options) => voice + ":" + steps + (options.Length > 0 ? "@" + options : string.Empty);

    private static string WithSwing(string options, int swing)
    {
        if (swing < 0) return options;
        IEnumerable<string> kept = options.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(o => !o.StartsWith('s'));
        return string.Join(',', kept.Append("s" + swing.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The text of a list of steps.</summary>
    /// <param name="steps">The steps.</param>
    /// <returns>The grid.</returns>
    /// <param name="version">The AMPLE version the grid is written for.</param>
    public static string Write(IReadOnlyList<DrumStep> steps, int version = AmpleVersions.Current) => string.Concat((steps ?? []).Select(s => WriteStep(s, version)));

    /// <summary>The text of one step from its fields (the inverse of <see cref="DrumGrid.Parse"/> for every step it can read).</summary>
    /// <param name="s">The step.</param>
    /// <param name="version">The AMPLE version the grid is written for: before version 2 a digit is a step of its own (x at that level), so x with a strength
    /// is written as the digit and o or f lose the strength they cannot have there.</param>
    /// <returns>The text.</returns>
    public static string WriteStep(DrumStep s, int version = AmpleVersions.Current)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.IsRest) return ".";
        StringBuilder sb = new();
        if (s.Roll > 1)
        {
            sb.Append('r').Append(s.Roll.ToString(CultureInfo.InvariantCulture));
            if (s.RollStep != 0) sb.Append(s.RollStep > 0 ? "+" : string.Empty).Append(s.RollStep.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            bool digits = version >= DrumGrid.StrengthSince;
            if (!digits && s.Strength >= 1 && s.Base == 'x') sb.Append((char)('0' + s.Strength));
            else sb.Append(s.Base);
            if (digits && s.Strength >= 0 && s.Base is 'x' or 'X' or 'o' or 'f') sb.Append((char)('0' + s.Strength));
        }

        if (s.Nudge != 0) sb.Append(s.Nudge < 0 ? '<' : '>', Math.Abs(s.Nudge));
        if (s.Chance > 0) sb.Append('?').Append(s.Chance == 50 ? string.Empty : s.Chance.ToString(CultureInfo.InvariantCulture) + "%");
        sb.Append('_', s.Extra);
        return sb.ToString();
    }

    private static readonly DrumStep Rest = new(".", '.');
    private static readonly DrumStep Hit = new("x", 'x');

    private sealed record Pattern(List<DrumStep> Steps, int Swing = -1);

    private abstract record Node(int At);

    private sealed record NumNode(int At, double Value, string? Unit, bool Percent) : Node(At);

    private sealed record FracNode(int At, int Num, int Den) : Node(At);

    private sealed record StrNode(int At, string Value) : Node(At);

    private sealed record NameNode(int At, string Name) : Node(At);

    private sealed record EveryNode(int At, int N) : Node(At);

    private sealed record CallNode(int At, string Name, List<Node> Args, Dictionary<string, Node> Named) : Node(At);

    private sealed record PipeNode(int At, Node Left, CallNode Step) : Node(At);

    private sealed record BinNode(int At, string Op, Node Left, Node Right) : Node(At);

    private sealed class Failure(string message) : Exception(message);

    private sealed class Evaluator(
        int stepsPerBar, double beatsPerBar, Dictionary<string, string> written, IReadOnlyList<(string Voice, string Expression, int Line)> lines, int version)
    {
        private readonly Dictionary<string, Pattern> done = new(StringComparer.Ordinal);
        private readonly HashSet<string> busy = new(StringComparer.Ordinal);
        private long fuel = MaxFuel;

        // the voices the pattern writes more than once, and how often
        public Dictionary<string, int> Doubled { get; init; } = new(StringComparer.Ordinal);

        public Evaluator(
            int stepsPerBar, double beatsPerBar, IReadOnlyDictionary<string, string> written, IReadOnlyList<(string Voice, string Expression, int Line)> lines, int version)
            : this(stepsPerBar, beatsPerBar, new Dictionary<string, string>(written, StringComparer.Ordinal), lines, version)
        {
        }

        private int Bar => Math.Clamp(stepsPerBar, 1, 256);

        public (Pattern? Result, string? Error) Line(string voice)
        {
            try
            {
                return (Voice(voice, 0), null);
            }
            catch (Failure f)
            {
                return (null, f.Message);
            }
        }

        private Pattern Voice(string voice, int depth)
        {
            if (done.TryGetValue(voice, out Pattern? known)) return known;

            // a line that names its own voice (snare = snare | swing(20%)) means the written grid of that voice
            (string Voice, string Expression, int Line) line = busy.Contains(voice) && written.ContainsKey(voice) ? default : lines.FirstOrDefault(l => l.Voice == voice);
            if (line.Voice is null)
            {
                if (!written.TryGetValue(voice, out string? grid)) throw new Failure($"there is no voice \"{voice}\" to follow");
                if (Doubled.TryGetValue(voice, out int count)) throw new Failure($"the pattern writes the voice \"{voice}\" {count} times: a line cannot follow it");
                IReadOnlyList<DrumStep>? steps = DrumGrid.Parse(grid, out string? error, version) ?? throw new Failure($"the grid of {voice} cannot be read: {error}");
                Pattern own = new([.. steps]);
                if (!busy.Contains(voice)) done[voice] = own;
                return own;
            }

            if (!busy.Add(voice)) throw new Failure($"the voice lines follow each other in a circle ({voice})");
            if (line.Expression.Length > MaxText) throw new Failure($"the expression is longer than {MaxText} characters");
            Node node = new Reader(line.Expression).Read();
            Pattern result = Grid(node, depth + 1);
            busy.Remove(voice);
            return done[voice] = result;
        }

        private void Spend(long steps)
        {
            fuel -= Math.Max(1, steps);
            if (EvaluationAllowance.Current is { } allowance && !allowance.Take(Math.Max(1, steps))) throw new Failure("the check used " + allowance.Spent);
            if (fuel < 0) throw new Failure("the drum helpers of this block do too much work (a fuel limit)");
        }

        private static Pattern Check(Pattern p) =>
            p.Steps.Count is 0 or > MaxSteps ? throw new Failure(p.Steps.Count == 0 ? "the pattern has no steps" : $"the pattern has more than {MaxSteps} steps") : p;

        private Pattern Grid(Node node, int depth)
        {
            if (depth > MaxDepth) throw new Failure($"the expression is nested more than {MaxDepth} deep");
            switch (node)
            {
                case NameNode n:
                    return Voice(n.Name.ToLowerInvariant(), depth);
                case StrNode s:
                    return Check(new Pattern([.. DrumGrid.Parse(s.Value, out string? error, version) ?? throw new Failure($"\"{s.Value}\" is not a grid: {error}")]));
                case BinNode b:
                    {
                        Pattern l = Grid(b.Left, depth + 1), r = Grid(b.Right, depth + 1);
                        if (b.Op == "then") return Check(new Pattern([.. l.Steps, .. r.Steps], l.Swing >= 0 ? l.Swing : r.Swing));
                        int length = Lcm(l.Steps.Count, r.Steps.Count);
                        Spend(length);
                        List<DrumStep> sum = [];
                        for (int i = 0; i < length; i++)
                        {
                            DrumStep a = l.Steps[i % l.Steps.Count];
                            sum.Add(a.IsRest ? r.Steps[i % r.Steps.Count] : a);
                        }

                        return Check(new Pattern(sum, l.Swing >= 0 ? l.Swing : r.Swing));
                    }

                case PipeNode p:
                    return Step(Grid(p.Left, depth + 1), p.Step, depth);
                case CallNode c:
                    return Make(c, depth);
                default:
                    throw new Failure("a pattern is expected here (a helper like euclid(5, 16), a grid(\"x...\") or a voice)");
            }
        }

        private Pattern Make(CallNode c, int depth)
        {
            switch (c.Name)
            {
                case "grid":
                    {
                        Args(c, 1, 1);
                        if (c.Args[0] is not StrNode s) throw new Failure("grid takes a text in quotes, like grid(\"x...x...\")");
                        return Grid(s, depth);
                    }

                case "euclid":
                    {
                        Args(c, 2, 2, "rotate");
                        int hits = Int(c.Args[0], "hits", 0, 256), steps = Int(c.Args[1], "steps", 1, 256);
                        if (hits > steps) throw new Failure("hits cannot be more than steps");
                        int rotate = c.Named.TryGetValue("rotate", out Node? rn) ? Int(rn, "rotate", -256, 256) : 0;
                        Spend(steps);
                        List<DrumStep> list = [];
                        for (int i = 0; i < steps; i++)
                        {
                            int j = (((i + rotate) % steps) + steps) % steps;
                            list.Add((j * hits) % steps < hits ? Hit : Rest);   // the same rule as euclid(...) of the note pipelines
                        }

                        return new Pattern(list);
                    }

                case "every":
                    {
                        Args(c, 1, 1);
                        int length = Length(c.Args[0]);
                        Spend(Bar);
                        return new Pattern([.. Enumerable.Range(0, Bar).Select(i => i % length == 0 ? Hit : Rest)]);
                    }

                case "on":
                    {
                        if (c.Args.Count == 0) throw new Failure("on takes the beats, like on(1, 3)");
                        int perBeat = PerBeat();
                        HashSet<int> beats = [.. c.Args.Select(a => Int(a, "beat", 1, 64))];
                        Spend(Bar);
                        return new Pattern([.. Enumerable.Range(0, Bar).Select(i => i % perBeat == 0 && beats.Contains((i / perBeat) + 1) ? Hit : Rest)]);
                    }

                case "off":
                    {
                        Args(c, 0, 0);
                        int perBeat = PerBeat();
                        if (perBeat % 2 != 0) throw new Failure("off-beats need an even number of steps per beat");
                        Spend(Bar);
                        return new Pattern([.. Enumerable.Range(0, Bar).Select(i => i % perBeat == perBeat / 2 ? Hit : Rest)]);
                    }

                case "roll":
                    {
                        Args(c, 2, 2);
                        Pattern source = Grid(c.Args[0], depth + 1);
                        int count = RollCount(c.Args[1]);
                        Spend(source.Steps.Count);
                        return new Pattern([.. source.Steps.Select(s => s.IsRest ? s : s with { Base = 'x', Strength = -1, Roll = count })], source.Swing);
                    }

                case "choose":
                    {
                        if (c.Args.Count < 1) throw new Failure("choose takes the patterns to choose from and a seed, like choose(a, b, seed=3)");
                        ulong key = Seed(c, "choose");
                        int pick = (int)(NoteRandom.Draw(key, "drums.choose", "pick") % (ulong)c.Args.Count);
                        return Grid(c.Args[pick], depth + 1);
                    }

                default:
                    throw new Failure(Names.Contains(c.Name)
                        ? $"{c.Name}(...) changes a pattern: put it after one with |, like kick | {c.Name}(...)"
                        : $"there is no drum helper \"{c.Name}\" (helpers: {string.Join(", ", Names)})");
            }
        }

        private Pattern Step(Pattern p, CallNode c, int depth)
        {
            List<DrumStep> s = p.Steps;
            int n = s.Count;
            Spend(n);
            switch (c.Name)
            {
                case "rotate":
                    {
                        Args(c, 1, 1);
                        int by = Int(c.Args[0], "steps", -MaxSteps, MaxSteps);
                        return new Pattern([.. Enumerable.Range(0, n).Select(i => s[(((i - by) % n) + n) % n])], p.Swing);
                    }

                case "shift":
                    {
                        Args(c, 1, 1);
                        int by = Length(c.Args[0], allowNegative: true);
                        return new Pattern([.. Enumerable.Range(0, n).Select(i => s[(((i - by) % n) + n) % n])], p.Swing);
                    }

                case "reverse":
                    Args(c, 0, 0);
                    return new Pattern([.. Enumerable.Reverse(s)], p.Swing);
                case "invert":
                    Args(c, 0, 0);
                    return new Pattern([.. s.Select(x => x.IsRest ? Hit : Rest)], p.Swing);
                case "density":
                    {
                        Args(c, 1, 1, "seed");
                        (int num, int den) = Chance(c.Args[0]);
                        ulong key = Seed(c, "density");
                        return new Pattern([.. s.Select((x, i) => x.IsRest || NoteRandom.ChanceHit(key, "drums.density", "step:" + I(i), num, den) ? x : Rest)], p.Swing);
                    }

                case "mutate":
                    {
                        Args(c, 1, 1, "seed");
                        (int num, int den) = Chance(c.Args[0]);
                        return new Pattern(Mutate(s, num, den, Seed(c, "mutate"), "drums.mutate"), p.Swing);
                    }

                case "humanize":
                    {
                        Args(c, 1, 1, "seed");
                        (int num, int den) = Chance(c.Args[0]);
                        ulong key = Seed(c, "humanize");
                        return new Pattern([.. s.Select((x, i) => x.IsRest || x.Nudge != 0 || !NoteRandom.ChanceHit(key, "drums.humanize", "step:" + I(i), num, den)
                            ? x
                            : x with { Nudge = NoteRandom.Draw(key, "drums.humanize.side", "step:" + I(i)) % 2 == 0 ? -1 : 1 })], p.Swing);
                    }

                case "accent":
                    return new Pattern(Pick(s, c, x => x with { Base = x.Roll > 1 ? 'r' : x.Base is 'f' ? 'f' : 'X', Strength = -1 }), p.Swing);
                case "flam":
                    return new Pattern(Pick(s, c, x => x with { Base = 'f', Roll = 0, Strength = x.Base is >= '1' and <= '9' ? x.Base - '0' : x.Strength }), p.Swing);
                case "ratchet":
                    {
                        if (c.Args.Count < 1) throw new Failure("ratchet takes the hits of a roll, like ratchet(3)");
                        int count = Int(c.Args[0], "n", 2, DrumGrid.MaxRoll);
                        int velocity = c.Named.TryGetValue("velocity", out Node? vn) ? Int(vn, "velocity", -100, 100) : 0;
                        CallNode rest = c with { Args = [.. c.Args.Skip(1)], Named = c.Named.Where(k => k.Key != "velocity").ToDictionary(k => k.Key, k => k.Value) };
                        return new Pattern(Pick(s, rest, x => x with { Base = 'r', Strength = -1, Roll = count, RollStep = velocity }, named: "where"), p.Swing);
                    }

                case "strength":
                    {
                        Args(c, 1, 1);
                        int v = Int(c.Args[0], "strength", 0, 9);
                        return new Pattern([.. s.Select(x => x.IsRest || x.Roll > 1 ? x : Strong(x, v))], p.Swing);
                    }

                case "crescendo" or "decrescendo":
                    {
                        Args(c, 0, 0);
                        int[] hits = [.. Enumerable.Range(0, n).Where(i => !s[i].IsRest)];
                        List<DrumStep> list = [.. s];
                        for (int k = 0; k < hits.Length; k++)
                        {
                            int rise = hits.Length == 1 ? 9 : 3 + (6 * k / (hits.Length - 1));
                            int v = c.Name == "crescendo" ? rise : 12 - rise;
                            if (list[hits[k]].Roll <= 1) list[hits[k]] = Strong(list[hits[k]], v);
                        }

                        return new Pattern(list, p.Swing);
                    }

                case "swing":
                    {
                        Args(c, 1, 1);
                        if (c.Args[0] is not NumNode { Value: >= 0 and <= 60 } a || a.Value != Math.Floor(a.Value)) throw new Failure("swing takes a whole percent from 0 to 60, like swing(30%)");
                        return new Pattern(s, (int)a.Value);
                    }

                case "chance":
                    {
                        Args(c, 1, 1);
                        if (c.Args[0] is not NumNode { Percent: true } a || a.Value != Math.Floor(a.Value) || a.Value < 1 || a.Value > 100)
                        {
                            throw new Failure("chance takes a whole percent from 1 to 100, like chance(85%); the block's seed decides, as for x?");
                        }

                        // two chances multiply (50 % then 50 % is 25 %), as for notes; a hit that would drop below 1 % keeps 1 %
                        return new Pattern([.. s.Select(x => x.IsRest ? x : x with { Chance = Chained(x.Chance, (int)a.Value) })], p.Swing);
                    }

                case "every":
                    {
                        Args(c, 2, 2);
                        if (c.Args[0] is not NumNode { Unit: "bar" or "bars" } bars || bars.Value != Math.Floor(bars.Value) || bars.Value < 1 || bars.Value > 64)
                        {
                            throw new Failure("every takes a number of bars and a fill, like every(4 bars, fill)");
                        }

                        Pattern fill = Grid(c.Args[1], depth + 1);
                        int count = (int)bars.Value;
                        List<DrumStep> list = [];
                        for (int i = 0; i < (count - 1) * Bar; i++) list.Add(s[i % n]);
                        for (int i = 0; i < Bar; i++) list.Add(fill.Steps[i % fill.Steps.Count]);
                        Spend(list.Count);
                        return Check(new Pattern(list, p.Swing));
                    }

                case "variation":
                    {
                        Args(c, 1, 1, "seed");
                        int count = Int(c.Args[0], "n", 1, 64);
                        ulong key = Seed(c, "variation");
                        List<DrumStep> bar = [.. Enumerable.Range(0, Math.Max(n, Bar)).Select(i => s[i % n])];
                        List<DrumStep> list = [.. bar];
                        for (int k = 1; k < count; k++) list.AddRange(Mutate(bar, 15, 100, NoteRandom.Fork(key, "#" + I(k)), "drums.variation"));
                        Spend(list.Count);
                        return Check(new Pattern(list, p.Swing));
                    }

                default:
                    throw new Failure(Names.Contains(c.Name)
                        ? $"{c.Name}(...) makes a pattern: start a line with it, not after |"
                        : $"there is no drum helper \"{c.Name}\" (helpers: {string.Join(", ", Names)})");
            }
        }

        /// <summary>A chance after a chance: the product in whole percent (rounded half up, at least 1); a hit without a chance plays always (100).</summary>
        internal static int Chained(int before, int percent) => Math.Clamp(((before == 0 ? 100 : before) * percent + 50) / 100, 1, 100);

        private static DrumStep Strong(DrumStep x, int v) => x with { Base = x.Base is >= '1' and <= '9' ? 'x' : x.Base, Strength = v };

        private static List<DrumStep> Mutate(List<DrumStep> s, int num, int den, ulong key, string purpose)
        {
            List<DrumStep> list = [.. s];
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].IsRest || !NoteRandom.ChanceHit(key, purpose, "step:" + I(i), num, den)) continue;
                int to = NoteRandom.Draw(key, purpose + ".side", "step:" + I(i)) % 2 == 0 ? i - 1 : i + 1;
                to = ((to % list.Count) + list.Count) % list.Count;
                if (!list[to].IsRest) continue;
                list[to] = list[i];
                list[i] = Rest;
            }

            return list;
        }

        // where: every n-th hit (a number, or "every n"), or a pattern of x and . that cycles over the hits; all hits when it is left out
        private static List<DrumStep> Pick(List<DrumStep> s, CallNode c, Func<DrumStep, DrumStep> change, string? named = null)
        {
            Node? where = c.Args.Count > 0 ? c.Args[0] : named is not null && c.Named.TryGetValue(named, out Node? w) ? w : null;
            if (c.Args.Count > 1 || c.Named.Keys.Any(k => k != named)) throw new Failure($"{c.Name} takes where the change goes: a number (every n-th hit) or a pattern like \"x.\"");
            List<DrumStep> list = [.. s];
            int rank = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].IsRest) continue;
                bool picked = where switch
                {
                    null => true,
                    EveryNode e => rank % e.N == 0,
                    NumNode num when num.Unit is null && !num.Percent && num.Value == Math.Floor(num.Value) && num.Value >= 1 => rank % (int)num.Value == 0,
                    StrNode str when str.Value.Length > 0 && str.Value.All(ch => ch is 'x' or 'X' or '.') => str.Value[rank % str.Value.Length] is 'x' or 'X',
                    _ => throw new Failure($"{c.Name} takes where the change goes: a number (every n-th hit) or a pattern like \"x.\""),
                };
                if (picked) list[i] = change(list[i]);
                rank++;
            }

            return list;
        }

        private static ulong Seed(CallNode c, string what)
        {
            if (!c.Named.TryGetValue("seed", out Node? sn) || sn is not NumNode { Unit: null, Percent: false } n || n.Value != Math.Floor(n.Value) || Math.Abs(n.Value) > 1e15)
            {
                throw new Failure($"{what} needs a whole-number seed, like seed=7: the result must be the same every time");
            }

            return NoteRandom.Explicit(new System.Numerics.BigInteger(n.Value));
        }

        private static (int Num, int Den) Chance(Node node)
        {
            if (node is NumNode { Unit: null } n && n.Value >= 0 && (n.Percent ? n.Value <= 100 : n.Value <= 1))
            {
                double percent = n.Percent ? n.Value : n.Value * 100;
                if (Math.Abs((percent * 100) - Math.Round(percent * 100)) < 1e-9) return ((int)Math.Round(percent * 100), 10000);
            }

            throw new Failure("a chance is from 0 to 1 or 0% to 100% (to a hundredth of a percent)");
        }

        private int PerBeat()
        {
            double perBeat = Bar / beatsPerBar;
            if (perBeat < 1 || perBeat != Math.Floor(perBeat)) throw new Failure("the steps of a bar do not divide into beats");
            return (int)perBeat;
        }

        private int RollCount(Node node)
        {
            if (node is FracNode f)
            {
                // a step is 1/(4 * steps per beat) of a whole note: the hits are a step divided by the note value
                int perWhole = 4 * PerBeat() * f.Num;
                if (f.Den % perWhole != 0 || f.Den / perWhole < 2 || f.Den / perWhole > DrumGrid.MaxRoll)
                    throw new Failure($"roll takes a note value that divides a step into 2 to {DrumGrid.MaxRoll} hits, like roll(snare, 1/32)");
                return f.Den / perWhole;
            }

            return Int(node, "hits", 2, DrumGrid.MaxRoll);
        }

        private int Length(Node node, bool allowNegative = false)
        {
            int steps = node switch
            {
                FracNode f when (4 * PerBeat() * f.Num) % f.Den == 0 => 4 * PerBeat() * f.Num / f.Den,
                FracNode => throw new Failure("this note value is not a whole number of steps"),
                NumNode { Percent: false } n when n.Value == Math.Floor(n.Value) => n.Unit switch
                {
                    null or "step" or "steps" => (int)n.Value,
                    "beat" or "beats" => (int)n.Value * PerBeat(),
                    "bar" or "bars" => (int)n.Value * Bar,
                    _ => throw new Failure($"\"{n.Unit}\" is not a length (steps, beats, bars or a note value like 1/8)"),
                },
                _ => throw new Failure("a length is expected (steps, beats, bars or a note value like 1/8)"),
            };
            if (Math.Abs(steps) > MaxSteps || (!allowNegative && steps < 1)) throw new Failure("the length must be at least one step");
            return steps;
        }

        private static int Int(Node node, string what, int min, int max)
        {
            if (node is NumNode { Unit: null, Percent: false } n && n.Value == Math.Floor(n.Value) && n.Value >= min && n.Value <= max) return (int)n.Value;
            throw new Failure($"{what} must be a whole number from {min} to {max}");
        }

        private static void Args(CallNode c, int min, int max, params string[] named)
        {
            if (c.Args.Count < min || c.Args.Count > max) throw new Failure($"{c.Name} takes {(min == max ? I(min) : I(min) + " to " + I(max))} argument{(max == 1 ? string.Empty : "s")}");
            foreach (string key in c.Named.Keys)
            {
                if (!named.Contains(key)) throw new Failure($"{c.Name} has no argument \"{key}\"");
            }
        }

        private static int Lcm(int a, int b)
        {
            long l = (long)a / Gcd(a, b) * b;
            return l > MaxSteps ? throw new Failure($"the layered patterns would be longer than {MaxSteps} steps") : (int)l;
        }

        private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
    }

    private static string I(int n) => n.ToString(CultureInfo.InvariantCulture);

    // the reader of an expression: chain (('+' | 'then') chain)*, chain = atom ('|' call)*, atom = call | name | "grid" | ( expr )
    private sealed class Reader(string text)
    {
        private int i;
        private int depth;

        public Node Read()
        {
            Node n = Expr();
            Space();
            return i < text.Length ? throw new Failure($"unexpected \"{text[i]}\" at {I(i + 1)}") : n;
        }

        private void Space()
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        }

        private bool Eat(string s)
        {
            Space();
            if (string.CompareOrdinal(text, i, s, 0, s.Length) != 0) return false;
            if (char.IsLetter(s[0]) && i + s.Length < text.Length && (char.IsLetterOrDigit(text[i + s.Length]) || text[i + s.Length] is '-' or '_')) return false;
            i += s.Length;
            return true;
        }

        private Node Expr()
        {
            if (++depth > MaxDepth) throw new Failure($"the expression is nested more than {MaxDepth} deep");
            Node left = Chain();
            while (true)
            {
                int at = i;
                if (Eat("+")) left = new BinNode(at, "+", left, Chain());
                else if (Eat("then")) left = new BinNode(at, "then", left, Chain());
                else break;
            }

            depth--;
            return left;
        }

        private Node Chain()
        {
            Node left = Atom();
            while (Eat("|"))
            {
                Space();
                int at = i;
                string name = Word() ?? throw new Failure($"a helper is expected after | at {I(at + 1)}");
                left = new PipeNode(at, left, Call(at, name, Peek('(')));
            }

            return left;
        }

        private bool Peek(char c)
        {
            Space();
            return i < text.Length && text[i] == c;
        }

        private Node Atom()
        {
            Space();
            int at = i;
            if (Eat("("))
            {
                Node inner = Expr();
                return Eat(")") ? inner : throw new Failure($"a ) is missing at {I(i + 1)}");
            }

            if (i < text.Length && text[i] == '"') return Str();
            string name = Word() ?? throw new Failure(i < text.Length ? $"unexpected \"{text[i]}\" at {I(i + 1)}" : "the expression ends too early");
            return Peek('(') ? Call(at, name, true) : new NameNode(at, name);
        }

        private CallNode Call(int at, string name, bool withArgs)
        {
            List<Node> args = [];
            Dictionary<string, Node> named = new(StringComparer.Ordinal);
            if (withArgs && Eat("("))
            {
                if (!Eat(")"))
                {
                    do
                    {
                        Space();
                        int mark = i;
                        string? key = Word();
                        if (key is not null && Eat("="))
                        {
                            if (!named.TryAdd(key, Value())) throw new Failure($"\"{key}\" is given twice");
                            continue;
                        }

                        i = mark;
                        args.Add(Value());
                    }
                    while (Eat(","));
                    if (!Eat(")")) throw new Failure($"a ) is missing at {I(i + 1)}");
                }
            }

            return new CallNode(at, name.ToLowerInvariant(), args, named);
        }

        private Node Value()
        {
            Space();
            int at = i;
            if (Eat("every"))
            {
                Space();
                if (i < text.Length && char.IsAsciiDigit(text[i])) return new EveryNode(at, Math.Max(1, (int)Number()));
                i = at;
            }

            if (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] is '-' or '.'))
            {
                double n = Number();
                Space();
                if (i < text.Length && text[i] == '/')
                {
                    i++;
                    Space();
                    double d = Number();
                    if (n != Math.Floor(n) || d != Math.Floor(d) || n < 1 || d < 1 || d > 1024) throw new Failure("a note value is a fraction of whole numbers, like 1/8");
                    return new FracNode(at, (int)n, (int)d);
                }

                if (i < text.Length && text[i] == '%') { i++; return new NumNode(at, n, null, true); }
                int mark = i;
                string? unit = Word();
                if (unit is "step" or "steps" or "beat" or "beats" or "bar" or "bars") return new NumNode(at, n, unit, false);
                i = mark;
                return new NumNode(at, n, null, false);
            }

            return Expr();
        }

        private double Number()
        {
            int start = i;
            if (i < text.Length && text[i] == '-') i++;
            while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.')) i++;
            return double.TryParse(text.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(v) < 1e15
                ? v
                : throw new Failure($"\"{text[start..i]}\" is not a number");
        }

        private StrNode Str()
        {
            int at = i++;
            // quotes-ok: a voice line of a drums block has no escape: a text ends at the next quote
            int close = text.IndexOf('"', i);
            if (close < 0) throw new Failure("a text in quotes is not closed");
            string value = text[i..close];
            i = close + 1;
            return new StrNode(at, value);
        }

        private string? Word()
        {
            Space();
            int start = i;
            if (i >= text.Length || !char.IsAsciiLetter(text[i])) return null;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '-' or '_')) i++;
            return text[start..i];
        }
    }
}
