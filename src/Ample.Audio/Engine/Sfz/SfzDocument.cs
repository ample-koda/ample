using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine.Sfz;

/// <summary>
/// Parses the text of an SFZ instrument into a flat list of regions, each already carrying the effective
/// opcode value of every opcode set on it or on an enclosing <c>&lt;global&gt;</c>/<c>&lt;master&gt;</c>/<c>&lt;group&gt;</c>
/// header (inheritance resolved here, once, so later readers only ever see "the opcodes of this region").
/// No opcode gets semantic meaning in this type: that is <c>SfzReader</c>'s job.
/// </summary>
public static class SfzDocument
{
    /// <summary>One resolved region: its effective opcodes, lower-cased names, last value of a name at the same scope wins.</summary>
    public sealed record SfzRegion(IReadOnlyDictionary<string, string> Opcodes, IReadOnlyDictionary<int, double[]>? Curves = null)
    {
        /// <summary>Gets the <c>default_path</c> of the last <c>&lt;control&gt;</c> above the region, or empty. It is no opcode of the region (<see cref="SamplePaths"/>).</summary>
        public string ControlPath { get; init; } = string.Empty;

        /// <summary>Gets the opcodes of that <c>&lt;control&gt;</c> that are not read, sorted. The regions under one <c>&lt;control&gt;</c> share one list.</summary>
        public IReadOnlyList<string> ControlSkipped { get; init; } = [];

        /// <summary>Gets what the <c>note_offset</c> and <c>octave_offset</c> of that <c>&lt;control&gt;</c> alone do (<see cref="SfzKeyReading.LinuxSampler"/>).</summary>
        public KeyShift OwnShift { get; init; } = KeyShift.None;

        /// <summary>Gets what the last value of each of the two above the region does, in whichever <c>&lt;control&gt;</c> it stands (<see cref="SfzKeyReading.Control"/>).</summary>
        public KeyShift KeptShift { get; init; } = KeyShift.None;

        /// <summary>What the two do with the keys of the region in a reading.</summary>
        /// <param name="reading">The reading of the block.</param>
        /// <returns>The shift; none in the reading of ample 3.</returns>
        public KeyShift ShiftIn(SfzKeyReading reading) => reading switch
        {
            SfzKeyReading.Control => KeptShift,
            SfzKeyReading.LinuxSampler => OwnShift,
            _ => KeyShift.None,
        };
    }

    /// <summary>What a <c>note_offset</c> and an <c>octave_offset</c> do together.</summary>
    /// <param name="Semitones">The semitones they add to every key a region writes.</param>
    /// <param name="Bad">Which of the two hold no whole number and so move nothing.</param>
    public sealed record KeyShift(int Semitones, IReadOnlyList<string> Bad)
    {
        /// <summary>Gets the shift of a file without the two.</summary>
        public static KeyShift None { get; } = new(0, []);

        // the texts of the two in a <control>, or the ones that hold
        internal static KeyShift Of(Dictionary<string, string> said)
        {
            int moved = 0;
            List<string> bad = [];
            foreach ((string name, int most, int semitones) in KeyOffsets)
            {
                if (!said.TryGetValue(name, out string? text)) continue;
                if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) moved += Math.Clamp(value, -most, most) * semitones;
                else bad.Add(name);
            }

            return moved == 0 && bad.Count == 0 ? None : new(moved, bad);
        }
    }

    // note_offset is -127 to 127 semitones, octave_offset -10 to 10 octaves
    private static readonly (string Name, int Most, int Semitones)[] KeyOffsets = [("note_offset", 127, 1), ("octave_offset", 10, 12)];

    // what a <control> says for the regions below it. They share one: a file can hold many regions
    private sealed record ControlFacts(string Path, IReadOnlyList<string> Skipped, KeyShift Own, KeyShift Kept)
    {
        public static ControlFacts Of(Dictionary<string, string> control, Dictionary<string, string> offsets) => new(
            control.GetValueOrDefault("default_path", string.Empty),
            [.. control.Keys.Where(k => k != "default_path").Order(StringComparer.Ordinal)],
            KeyShift.Of(control),
            KeyShift.Of(Holding(control, offsets)));

        // the offsets that hold after a <control>: its own, and for one it does not write the value from before
        public static Dictionary<string, string> Holding(Dictionary<string, string> control, Dictionary<string, string> offsets)
        {
            Dictionary<string, string> holding = new(offsets, StringComparer.Ordinal);
            foreach ((string name, _, _) in KeyOffsets)
            {
                if (control.TryGetValue(name, out string? text)) holding[name] = text;
            }

            return holding;
        }
    }

    /// <summary>
    /// Whether a sample that plays from its place without the <c>default_path</c> of a <c>&lt;control&gt;</c> (<see cref="SamplePaths"/>) is there with it too: another player takes that one.
    /// </summary>
    /// <param name="regions">The regions of the file.</param>
    /// <param name="exists">Whether a path, as written in the file, is there and may be read.</param>
    /// <returns>The path of the first one that does not play, or null.</returns>
    public static string? HiddenByOldPlace(IReadOnlyList<SfzRegion> regions, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(regions);
        ArgumentNullException.ThrowIfNull(exists);
        if (!PlaysAsBefore(regions, exists)) return null;
        // the pair is compared, not the joined text: that can be far larger than the file
        return regions.Where(Controlled).Select(r => (r.ControlPath, Sample: Sample(r))).Distinct()
            .Where(x => (long)x.ControlPath.Length + x.Sample.Length <= MaxPathChars).Select(x => x.ControlPath + x.Sample).FirstOrDefault(exists);
    }

    private static string Sample(SfzRegion r) => r.Opcodes.GetValueOrDefault("sample", string.Empty);

    private static bool Controlled(SfzRegion r) => r.ControlPath.Length > 0 && Sample(r).Length > 0 && !r.Opcodes.ContainsKey("default_path");

    private static bool PlaysAsBefore(IReadOnlyList<SfzRegion> regions, Func<string, bool> exists) =>
        regions.Where(Controlled).Select(Sample).Distinct(StringComparer.Ordinal).All(exists);

    /// <summary>
    /// The path of the sample of every region, as the file means it: the one rule for whoever looks for the samples. A <c>default_path</c> of the region or a header it inherits
    /// from is a folder. That of a <c>&lt;control&gt;</c> is text put before the name, as the format has it. AMPLE did not read the one of a <c>&lt;control&gt;</c> before, so a
    /// file whose samples are all found without it keeps them: a song that played does not change.
    /// </summary>
    /// <param name="regions">The regions of the file.</param>
    /// <param name="exists">Whether a path, as written in the file, is there and may be read.</param>
    /// <returns>A path per region, null for a region without a sample. Each is made when it is asked for: together they can be far larger than the file.</returns>
    /// <exception cref="AmpleException">AMP5395 at a path of more than <see cref="MaxPathChars"/> characters.</exception>
    public static IEnumerable<string?> SamplePaths(IReadOnlyList<SfzRegion> regions, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(regions);
        ArgumentNullException.ThrowIfNull(exists);
        bool asBefore = PlaysAsBefore(regions, exists);
        return regions.Select(r =>
        {
            string sample = Sample(r), before = Controlled(r) ? (asBefore ? string.Empty : r.ControlPath) : r.Opcodes.GetValueOrDefault("default_path", string.Empty);
            if (sample.Length == 0) return null;
            if ((long)before.Length + sample.Length > MaxPathChars) throw new AmpleException("AMP5395", $"The path of a sample in the SFZ file is longer than {MaxPathChars} characters.");
            return before.Length == 0 || Controlled(r) ? before + sample : before.TrimEnd('/', '\\') + "/" + sample;
        });
    }

    /// <summary>The longest path of a sample, with its <c>default_path</c>: what a path may be on Linux. Many regions share one <c>default_path</c>, so it multiplies (security finding 271).</summary>
    internal const int MaxPathChars = 4096;

    /// <summary>
    /// Parses <paramref name="text"/>. <paramref name="resolveInclude"/> turns an <c>#include</c> path (as written in the
    /// source, not yet resolved) into the included text; it is called once per <c>#include</c>, depth first, so nested
    /// includes (an included file including another) work without this type knowing anything about the file system.
    /// </summary>
    public static IReadOnlyList<SfzRegion> Parse(string text, Func<string, string> resolveInclude)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(resolveInclude);
        Dictionary<string, string> defines = [];
        string expanded = ExpandIncludesAndDefines(text, resolveInclude, defines, 0, new ExpansionBudget());
        List<SfzRegion> regions = ParseExpanded(expanded, out Dictionary<int, double[]> curves);
        return curves.Count == 0 ? regions : [.. regions.Select(r => r with { Curves = curves })];
    }

    private const int MaxIncludeDepth = 32;

    /// <summary>The most #include lines one SFZ file may expand in total (a file that includes the next one twice made 2^depth expansions).</summary>
    internal const int MaxIncludes = 256;

    /// <summary>The most text (characters) the expansion of includes and defines may make (a #define that names the one before it twice doubled the text for every define).</summary>
    internal const int MaxExpandedChars = 4 * 1024 * 1024;

    /// <summary>The most #define lines one SFZ file may have.</summary>
    internal const int MaxDefines = 2000;

    /// <summary>
    /// The most opcodes the regions of one SFZ file may hold together, with what they take over from their headers: 20,000 regions of 200 opcodes. A region of a real instrument
    /// has 10 to 60, and the largest have some thousands of regions.
    /// </summary>
    internal const long MaxHeldOpcodes = 4_000_000;

    /// <summary>What one parse of an SFZ file has used up of the include limit; it is shared by the file and everything it includes.</summary>
    private sealed class ExpansionBudget
    {
        public int Includes { get; set; }
    }

    private static AmpleException TooLarge() =>
        new("AMP5395", $"The SFZ file expands to more than {MaxExpandedChars / (1024 * 1024)} MB of text (#define or #include).");

    private static string ExpandIncludesAndDefines(string text, Func<string, string> resolveInclude, Dictionary<string, string> defines, int depth, ExpansionBudget budget)
    {
        if (depth > MaxIncludeDepth)
        {
            throw new AmpleException("AMP5395", "The SFZ file includes itself (or nests #include too deeply).");
        }

        System.Text.StringBuilder result = new();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is '\r')
            {
                i++;
                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                int end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end;
                continue;
            }

            if (c == '#' && Matches(text, i, "#define"))
            {
                int end = text.IndexOf('\n', i);
                string line = (end < 0 ? text[i..] : text[i..end]).Trim();
                i = end < 0 ? text.Length : end;
                string[] parts = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && parts[1].StartsWith('$'))
                {
                    defines[parts[1]] = parts[2].Trim();
                    if (defines.Count > MaxDefines)
                    {
                        throw new AmpleException("AMP5395", $"The SFZ file has more than {MaxDefines} #define lines.");
                    }
                }

                continue;
            }

            if (c == '#' && Matches(text, i, "#include"))
            {
                int end = text.IndexOf('\n', i);
                string line = (end < 0 ? text[i..] : text[i..end]).Trim();
                i = end < 0 ? text.Length : end;
                int q1 = line.IndexOf('"');
                int q2 = q1 < 0 ? -1 : line.IndexOf('"', q1 + 1);
                if (q1 < 0 || q2 < 0)
                {
                    throw new AmpleException("AMP5395", "A #include line must name a quoted path: #include \"path.sfz\".");
                }

                string path = line[(q1 + 1)..q2];
                if (++budget.Includes > MaxIncludes)
                {
                    throw new AmpleException("AMP5395", $"The SFZ file expands more than {MaxIncludes} #include lines (in total).");
                }

                string included = resolveInclude(path);
                result.Append(ExpandIncludesAndDefines(included, p => resolveInclude(ResolveIncludeRelative(path, p)), defines, depth + 1, budget));
                result.Append('\n');
                if (result.Length > MaxExpandedChars)
                {
                    throw TooLarge();
                }
                continue;
            }

            result.Append(c);
            i++;
        }

        if (result.Length > MaxExpandedChars)
        {
            throw TooLarge();
        }

        return ApplyDefines(result.ToString(), defines);
    }

    /// <summary>An <c>#include</c> found inside an included file is resolved relative to the including file's own folder.</summary>
    private static string ResolveIncludeRelative(string parentPath, string childPath)
    {
        if (childPath.Contains('/') || childPath.Contains('\\'))
        {
            return childPath;
        }

        int slash = parentPath.LastIndexOfAny(['/', '\\']);
        return slash < 0 ? childPath : parentPath[..(slash + 1)] + childPath;
    }

    private static bool Matches(string text, int at, string token) => at + token.Length <= text.Length && string.CompareOrdinal(text, at, token, 0, token.Length) == 0 && (at + token.Length == text.Length || char.IsWhiteSpace(text[at + token.Length]));

    private static string ApplyDefines(string text, Dictionary<string, string> defines)
    {
        if (defines.Count == 0)
        {
            return text;
        }

        // Longest name first, so "$NOTE2" is not partially replaced by a rule for "$NOTE".
        foreach ((string name, string value) in defines.OrderByDescending(d => d.Key.Length))
        {
            text = text.Replace(name, value, StringComparison.Ordinal);
            if (text.Length > MaxExpandedChars)
            {
                throw TooLarge();   // after every define: one define can at most double the text, so the peak stays near twice the limit
            }
        }

        return text;
    }

    private static readonly string[] Headers = ["<global>", "<master>", "<group>", "<region>", "<control>", "<curve>", "<effect>"];

    private static List<SfzRegion> ParseExpanded(string text, out Dictionary<int, double[]> curves)
    {
        List<SfzRegion> regions = [];
        curves = [];
        List<Dictionary<string, string>> curveBlocks = [];
        Dictionary<string, string> global = [];
        Dictionary<string, string> master = [];
        Dictionary<string, string> group = [];
        Dictionary<string, string>? current = null;
        Dictionary<string, string> control = [], offsets = [];   // offsets: the note_offset and octave_offset that hold from the <control>s before this one
        ControlFacts? facts = null;   // of this <control>, made at its first region
        string? currentHeader = null;
        int i = 0;
        long held = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            if (text[i] == '<')
            {
                int close = text.IndexOf('>', i);
                if (close < 0)
                {
                    throw new AmpleException("AMP5395", "An SFZ header '<' is not closed with '>'.");
                }

                string header = text[i..(close + 1)].ToLowerInvariant();
                i = close + 1;
                FlushPending(regions, currentHeader, current, global, master, group, control, offsets, ref facts, ref held);
                if (currentHeader == "<curve>" && current is not null) curveBlocks.Add(current);
                switch (header)
                {
                    case "<global>":
                        global = [];
                        current = global;
                        currentHeader = header;
                        break;
                    case "<master>":
                        master = [];
                        current = master;
                        currentHeader = header;
                        break;
                    case "<group>":
                        group = [];
                        current = group;
                        currentHeader = header;
                        break;
                    case "<region>":
                        current = [];
                        currentHeader = header;
                        break;
                    case "<curve>":
                        current = [];
                        currentHeader = header;
                        break;
                    case "<control>":
                        // a new <control> starts without what the one before it said, but for its offsets in the reading that keeps them
                        offsets = ControlFacts.Holding(control, offsets);
                        control = [];
                        facts = null;
                        current = control;
                        currentHeader = header;
                        break;
                    default:
                        // <effect> and anything not yet recognised: skip its opcodes, they do not
                        // become a region and are not inherited (keeping this reader to the instrument-building subset).
                        current = [];
                        currentHeader = null;
                        break;
                }

                continue;
            }

            // An opcode token: name=value, value runs up to the next recognised header or opcode token (SFZ has no
            // quoting), so scan ahead for the next "<" or the next "word=" at the start of a token.
            int start = i;
            int eq = FindOpcodeEquals(text, i);
            if (eq < 0)
            {
                break;
            }

            string name = text[start..eq].Trim().ToLowerInvariant();
            int valueStart = eq + 1;
            int valueEnd = FindValueEnd(text, valueStart);
            string value = text[valueStart..valueEnd].Trim();
            i = valueEnd;
            if (current is not null && name.Length > 0)
            {
                current[name] = value;
            }
        }

        FlushPending(regions, currentHeader, current, global, master, group, control, offsets, ref facts, ref held);
        if (currentHeader == "<curve>" && current is not null) curveBlocks.Add(current);
        foreach (Dictionary<string, string> block in curveBlocks)
        {
            if (CurveOf(block) is { } curve && int.TryParse(block.GetValueOrDefault("curve_index"), NumberStyles.None, CultureInfo.InvariantCulture, out int index)) curves[index] = curve;
        }

        return regions;
    }

    // the 128 points of a <curve> block: the points it gives (v000 to v127), between two of them linear, before the first and after the last the nearest one
    private static double[]? CurveOf(Dictionary<string, string> block)
    {
        SortedDictionary<int, double> given = [];
        foreach ((string key, string value) in block)
        {
            if (key.Length == 4 && key[0] == 'v' && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int at) && at <= 127
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) given[at] = Math.Clamp(v, -1, 1);
        }

        if (given.Count == 0) return null;
        int[] at2 = [.. given.Keys];
        double[] points = new double[128];
        for (int i = 0; i < 128; i++)
        {
            int after = Array.FindIndex(at2, k => k >= i);
            if (after < 0) points[i] = given[at2[^1]];
            else if (at2[after] == i || after == 0) points[i] = given[at2[after]];
            else points[i] = given[at2[after - 1]] + ((given[at2[after]] - given[at2[after - 1]]) * (i - at2[after - 1]) / (at2[after] - at2[after - 1]));
        }

        return points;
    }

    private static void FlushPending(
        List<SfzRegion> regions, string? header, Dictionary<string, string>? current, Dictionary<string, string> global, Dictionary<string, string> master,
        Dictionary<string, string> group, Dictionary<string, string> control, Dictionary<string, string> offsets, ref ControlFacts? facts, ref long held)
    {
        if (header != "<region>" || current is null)
        {
            return;
        }

        Dictionary<string, string> effective = new(global, StringComparer.Ordinal);
        foreach ((string k, string v) in master)
        {
            effective[k] = v;
        }

        foreach ((string k, string v) in group)
        {
            effective[k] = v;
        }

        foreach ((string k, string v) in current)
        {
            effective[k] = v;
        }

        // every region holds the opcodes of its headers too, so a long <global> and many regions multiply (security finding 206)
        if ((held += effective.Count) > MaxHeldOpcodes)
        {
            throw new AmpleException("AMP5395", $"The regions of the SFZ file hold more than {MaxHeldOpcodes} opcodes together (every region also has those of its headers).");
        }

        facts ??= ControlFacts.Of(control, offsets);
        regions.Add(new SfzRegion(effective) { ControlPath = facts.Path, ControlSkipped = facts.Skipped, OwnShift = facts.Own, KeptShift = facts.Kept });
    }

    /// <summary>Finds the '=' of the opcode token starting at or after <paramref name="from"/> (skipping whitespace first).</summary>
    private static int FindOpcodeEquals(string text, int from)
    {
        int i = from;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        int eq = text.IndexOf('=', i);
        return eq;
    }

    /// <summary>
    /// A value runs until whitespace that is immediately followed by another opcode token (next non-space run contains
    /// an unescaped <c>=</c> before the next whitespace or <c>&lt;</c>) or by a header (<c>&lt;</c>). This lets values
    /// contain spaces (<c>sample=Kick In.wav</c>) while still splitting <c>a=1 b=2</c> into two opcodes.
    /// </summary>
    private static int FindValueEnd(string text, int from)
    {
        int i = from;
        int lastNonSpace = from;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                int j = i;
                while (j < text.Length && char.IsWhiteSpace(text[j]))
                {
                    j++;
                }

                if (j >= text.Length || text[j] == '<' || StartsNextOpcode(text, j))
                {
                    return lastNonSpace + 1;
                }

                i = j;
                continue;
            }

            lastNonSpace = i;
            i++;
        }

        // When `from` is already at (or the text ends exactly at) the opcode's '=', lastNonSpace stays at `from`
        // itself (never advanced by the loop above), which can equal text.Length for a truncated "name=" at the
        // very end of the file - without the clamp this returns text.Length + 1, an out-of-range Substring length.
        return Math.Min(lastNonSpace + 1, text.Length);
    }

    /// <summary>A word at <paramref name="at"/> is the start of the next opcode token when it is <c>name=...</c> with no spaces in <c>name</c>.</summary>
    private static bool StartsNextOpcode(string text, int at)
    {
        int i = at;
        while (i < text.Length && text[i] != '=' && !char.IsWhiteSpace(text[i]) && text[i] != '<')
        {
            i++;
        }

        return i < text.Length && text[i] == '=' && i > at;
    }
}
