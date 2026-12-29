using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a block that gets the notes of a clip does with the <c>volume</c> and <c>expression</c> of that clip.</summary>
public enum ClipLevelReader
{
    /// <summary>It passes the notes on with the levels (transpose, chord, ...).</summary>
    PassesOn,

    /// <summary>It plays them as controllers 7 and 11 (gm, midi-render): the reading that skipped a decimal before ample 4.</summary>
    Controllers,

    /// <summary>The build turns the sound of the block down: decimals count in every version.</summary>
    Sound,

    /// <summary>The sound follows the level, and a section reads the controller too (<c>mod 1 { from cc7 ... }</c>): only that second reading skipped a decimal.</summary>
    SoundAndSource,

    /// <summary>It plays the notes and no level of the clip (a tracker module): a decimal changes nothing.</summary>
    None,

    /// <summary>A block that is not known here (a component, a module).</summary>
    Unknown,
}

/// <summary>One level of a clip that a block does not hear.</summary>
/// <param name="Parameter">The level: <c>volume</c> or <c>expression</c>.</param>
/// <param name="Reader">The block that gets the notes.</param>
/// <param name="Kind">What that block does with levels.</param>
public sealed record UnheardLevel(Parameter Parameter, BlockNode Reader, ClipLevelReader Kind);

/// <summary>
/// The decimals in the <c>volume</c> and <c>expression</c> of a midi-clip (<c>volume -3.5</c>): one rule for the build, the live twins, the checks and the migration.
/// Up to 0.3.1 a gm and a midi-render read these levels as whole numbers only: a decimal number was skipped, so the clip played at 0 dB without a message (issue
/// 3136), and a curve with decimals stopped the build. Every other instrument followed them. From ample 4 a decimal counts everywhere. A clip of ample 3 or older
/// keeps the old reading; <c>level-decimals ample-legacy-v0.3.1</c> keeps it in a clip of ample 4, <c>level-decimals exact</c> takes the right one in an older song.
/// </summary>
public static partial class ClipLevels
{
    /// <summary>The name of the line.</summary>
    public const string Parameter = "level-decimals";

    /// <summary>The word of the right reading (the default from ample 4 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word of the old reading (0.3.1 is the last release that had it).</summary>
    public const string Legacy = "ample-legacy-v0.3.1";

    /// <summary>The first version whose clips read the decimals when they say nothing.</summary>
    public const int ExactFrom = 4;

    /// <summary>The name of the line that says which blocks follow a <c>random(...)</c> or <c>walk(...)</c> in a level.</summary>
    public const string DrawnParameter = "level-curves";

    /// <summary>The word of the old reading of random and walk: only a gm and a midi-render follow them (0.3.1 is the last release that had it).</summary>
    public const string DrawnLegacy = "ample-legacy-v0.3.1";

    /// <summary>
    /// The first version whose random and walk levels move every instrument, with the values a gm gets, and that refuses a call that is no curve (<c>volume wobble(2)</c>)
    /// in any controller; before it, both did nothing without a message.
    /// </summary>
    public const int DrawnFrom = 4;

    /// <summary>The block type the line belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi-clip" };

    /// <summary>The blocks that pass the notes of a clip on with its levels.</summary>
    public static readonly IReadOnlySet<string> NoteBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "arpeggiator", "chord", "marbles", "midi-humanize", "quantize", "strum", "transpose",
    };

    /// <summary>The blocks whose sound the build turns down by the levels of the clip (a test holds this list against the templates).</summary>
    public static readonly IReadOnlySet<string> SoundBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "ace-music", "ai-voice", "autotune", "bass", "delay-llama", "drum-voice", "drums", "guitar", "macro", "mda-dx10", "mda-epiano", "mda-piano", "miauw",
        "modal", "opl", "physical", "piano", "plugin-instrument", "ringmod", "sampler", "speech", "synth",
    };

    /// <summary>Whether a clip has the old reading.</summary>
    /// <param name="block">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsLegacy(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Said(block) switch
        {
            Legacy => true,
            Exact => false,
            _ => AmpleVersions.OfBlock(block, songVersion) < ExactFrom,
        };
    }

    /// <summary>Whether a value is a level with decimals: a number with a decimal point (<c>-3.5</c>, also <c>-3.0</c>), or a curve with one in a value (not in a bar).</summary>
    /// <param name="value">The value as written.</param>
    public static bool HasDecimals(string value) => Constant(value) is not null || CurveHasDecimals(Text(value));

    /// <summary>
    /// The lines of a clip as the identity of its take has them: <c>level-decimals exact</c> for a clip whose decimals count, nothing for any other clip, so the takes of
    /// older songs and of clips with whole numbers are found again.
    /// </summary>
    /// <param name="block">The block, as it is built.</param>
    /// <param name="lines">Its lines.</param>
    public static IEnumerable<Parameter> Identity(BlockNode block, IEnumerable<Parameter> lines)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(lines);
        if (!Types.Contains(block.Type)) return lines;
        IEnumerable<Parameter> rest = lines.Where(p => !IsLine(p.Name));
        if (!IsLegacy(block, AmpleVersions.Current) && Levels(block).Any(p => HasDecimals(p.Value))) rest = rest.Append(new Parameter(Parameter, Exact, block.Line));
        bool drawn = !IsDrawnLegacy(block, AmpleVersions.Current) && Controllers(block).Any(c => IsDrawnSound(c.Unit, c.Value));
        return drawn ? rest.Append(new Parameter(DrawnParameter, Exact, block.Line)) : rest;
    }

    /// <summary>
    /// The step from ample 3 for a build: a clip with decimals in a level that says nothing gets the word of the old reading; any other block is left as it is.
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || Said(block).Length > 0 || !Levels(block).Any(p => HasDecimals(p.Value))
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    /// <summary>
    /// The step from ample 3 with the song known. In a text (<see cref="SongFacts.WritesText"/>) a level that was not heard is written as it sounded, <c>0</c>, when
    /// nothing else follows it; when another block does follow it, the clip gets the word of the old reading, so both keep their sound. A clip whose levels were all
    /// heard is left as it is, and so is a curve with decimals: it stopped the build of a gm, so there is no sound to keep.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (!song.WritesText) return KeepLegacy(block);
        IReadOnlyList<UnheardLevel> unheard = Skipped(block, song);
        if (unheard.Count == 0) return block;
        if (Readers(block, song).Any(r => r.Kind is not (ClipLevelReader.Controllers or ClipLevelReader.None)))
        {
            return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
        }

        HashSet<string> names = [.. unheard.Select(u => u.Parameter.Name)];
        return AmpleVersions.WithValues(block, p => names.Contains(p.Name) ? "0" + p.Value[Comments.WithoutTrailing(p.Value).TrimEnd().Length..] : p.Value);
    }

    /// <summary>The numbers with decimals of a clip that a block of the song skips in the old reading (none for a clip that says which reading it has).</summary>
    /// <param name="clip">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static IReadOnlyList<UnheardLevel> Skipped(BlockNode clip, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(song);
        if (!Types.Contains(clip.Type) || Said(clip).Length > 0) return [];
        List<Parameter> levels = [.. Levels(clip).Where(p => Constant(p.Value) is < 0)];   // 0.0 is 0 dB in both readings
        if (levels.Count == 0) return [];
        return
        [
            .. from reader in Readers(clip, song)
               from level in levels
               where reader.Kind is ClipLevelReader.Controllers or ClipLevelReader.Unknown
                   || (reader.Kind == ClipLevelReader.SoundAndSource && IsSource(reader.Block, level.Name))
               select new UnheardLevel(level, reader.Block, reader.Kind),
        ];
    }

    /// <summary>What the two readings of a clip sound like, for the question of a migration: the level, its line, the block that skipped it and both levels in dB.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The sentence, or an empty text when nothing changes.</returns>
    public static string Question(BlockNode clip, SongFacts song)
    {
        List<string> parts = [];
        foreach (IGrouping<string, UnheardLevel> reader in Skipped(clip, song).GroupBy(u => u.Reader.Name, StringComparer.Ordinal))
        {
            ClipLevelReader kind = reader.First().Kind;
            string levels = string.Join(" and ", reader.Select(u => $"{u.Parameter.Name} {Text(u.Parameter.Value)} (line {(u.Parameter.Line + 1).ToString(CultureInfo.InvariantCulture)})"));
            decimal total = Math.Max(-96m, reader.Sum(u => Constant(u.Parameter.Value) ?? 0m));
            string db = total.ToString("0.###", CultureInfo.InvariantCulture), softer = (-total).ToString("0.###", CultureInfo.InvariantCulture);
            string name = $"\"{reader.Key}\" ({reader.First().Reader.Type})";
            parts.Add(kind switch
            {
                ClipLevelReader.Controllers => $"{name} skipped {levels}: 0 dB in ample 3, {db} dB as written, so {softer} dB softer.",
                ClipLevelReader.SoundAndSource => $"{name} is {db} dB in both, but its controller source skipped {levels} and moves with it as written.",
                _ => $"{name} may have skipped {levels}: 0 dB in ample 3, {db} dB as written, so up to {softer} dB softer.",
            });
        }

        return string.Join(' ', parts);
    }

    /// <summary>
    /// The levels of a clip that play at 0 dB for a block of the song, each as a sentence (AMP1157, a note: no sound changes): a number with decimals in the old
    /// reading, and in every version a curve the block does not follow (random and walk move a gm and a midi-render only) or a call that is no curve.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="song">The facts of the song.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> NotHeard(BlockNode clip, SongFacts song, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(song);
        if (!Types.Contains(clip.Type)) yield break;
        // a tracker plays the notes and no level, in every version
        ClipController[] controls = [.. Controllers(clip).Where(x => x.Unit is "db" or "pan")];
        foreach ((BlockNode reader, _) in controls.Length == 0 ? [] : Readers(clip, song).Where(r => r.Kind == ClipLevelReader.None))
        {
            foreach (ClipController level in controls)
            {
                string set = level.Unit == "pan" ? "pan of its channels" : "gain of the " + reader.Type;
                yield return (level.Parameter, $"\"{reader.Name}\" ({reader.Type}) does not play the {level.Parameter.Name} of \"{clip.Name}\".", $"Set the {set} instead.");
            }
        }

        if (Said(clip).Length == 0 && IsLegacy(clip, songVersion))
        {
            string hint = $"Write a whole number, or add {Parameter} {Exact} to the clip. In ample {ExactFrom.ToString(CultureInfo.InvariantCulture)} the decimals count.";
            foreach (UnheardLevel level in Skipped(clip, song).Where(u => u.Kind == ClipLevelReader.Controllers))
            {
                yield return (level.Parameter, $"\"{level.Reader.Name}\" ({level.Reader.Type}) skips {level.Parameter.Name} {Text(level.Parameter.Value)} of \"{clip.Name}\": it plays at 0 dB.", hint);
            }
        }

        if (Said(clip, DrawnParameter).Length > 0 || !IsDrawnLegacy(clip, songVersion)) yield break;
        string from = DrawnFrom.ToString(CultureInfo.InvariantCulture);
        foreach (UnheardLevel level in Deaf(clip, song).Where(u => u.Kind != ClipLevelReader.Unknown))
        {
            string where = level.Parameter.Name == "pan" ? "it plays in the centre" : "it plays at 0 dB";
            string what = $"\"{level.Reader.Name}\" ({level.Reader.Type}) does not follow {CallName(level.Parameter)}(...) in {level.Parameter.Name} of \"{clip.Name}\"";
            yield return (level.Parameter, $"{what}: {where}.", $"Write auto(1:0, 2:-12), or add {DrawnParameter} {Exact} to the clip. In ample {from} it is followed.");
        }

        foreach (ClipController c in Unusable(clip, song))
        {
            string does = c.Unit == "db" ? "it plays at 0 dB" : c.Unit == "pan" ? "it plays in the centre" : "it does nothing";
            yield return (c.Parameter, $"{c.Written} of \"{clip.Name}\" is no curve: {does}.", $"Write a number, or a curve such as auto(1:0, 2:-12). In ample {from} this is an error.");
        }
    }

    /// <summary>The blocks that play the notes of a clip, directly or through blocks that pass notes on, each once.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="song">The facts of the song.</param>
    public static IReadOnlyList<(BlockNode Block, ClipLevelReader Kind)> Readers(BlockNode clip, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(song);
        List<(BlockNode Block, ClipLevelReader Kind)> found = [];
        HashSet<string> seen = new(StringComparer.Ordinal) { clip.Name };
        Queue<string> todo = new([clip.Name]);
        while (todo.TryDequeue(out string? from))
        {
            EvaluationAllowance.Read(1 + (song.Blocks.Count / 64));
            if (song.ReadByUses.TryGetValue(from, out string? use) && seen.Add("use " + use))
            {
                found.Add((new BlockNode { Type = "use", Name = use, RawName = use, Version = string.Empty, Class = string.Empty }, ClipLevelReader.Unknown));
            }

            foreach (BlockNode block in song.Blocks)
            {
                if (!block.Froms.Any(f => !f.Disabled && f.Block == from) || !seen.Add(block.Name)) continue;
                ClipLevelReader kind = KindOf(block);
                if (kind == ClipLevelReader.PassesOn) todo.Enqueue(block.Name);
                else found.Add((block, kind));
            }
        }

        return found;
    }

    /// <summary>What a block does with the levels of a clip.</summary>
    /// <param name="block">The block.</param>
    public static ClipLevelReader KindOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (ClipControlSyntax.PlaysAll.Contains(block.Type)) return ClipLevelReader.Controllers;
        if (NoteBlocks.Contains(block.Type)) return ClipLevelReader.PassesOn;
        if (block.Type == "tracker") return ClipLevelReader.None;   // ClipControls.Apply leaves it out, and its notes input reads no controls
        if (!SoundBlocks.Contains(block.Type)) return ClipLevelReader.Unknown;
        return IsSource(block, "volume") || IsSource(block, "expression") || IsSource(block, "pan") ? ClipLevelReader.SoundAndSource : ClipLevelReader.Sound;
    }

    // a synth or sampler with sections has the controllers as sources: cc7 is the volume, cc11 the expression; an .sfz file can name any controller
    private static bool IsSource(BlockNode block, string level)
    {
        if (block.Type is not ("synth" or "sampler") || block.Sections.Count == 0) return false;
        IEnumerable<string> values = block.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters).Concat(block.Parameters).Select(p => p.Value);
        Regex source = level switch { "volume" => VolumeSource(), "expression" => ExpressionSource(), _ => PanSource() };
        return values.Any(v => v.Contains(".sfz", StringComparison.OrdinalIgnoreCase) || source.IsMatch(v));
    }

    /// <summary>Whether a line of the song may be a level with decimals (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    public static bool MayHaveDecimals(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => LevelLine().IsMatch(line));
    }

    private static IEnumerable<Parameter> Levels(BlockNode block) => block.Parameters.Where(p => p.Name is "volume" or "expression");

    private static string Said(BlockNode block) => Said(block, Parameter);

    private static string CallName(Parameter p) => Text(p.Value).Split('(')[0];

    private static string Said(BlockNode block, string line) => block.Parameters.LastOrDefault(p => p.Name == line) is { } p ? CurveCalls.Word(p.Value) : string.Empty;

    // a number the old reading skipped (it took whole numbers only), or null: a whole number, a curve, or a value the clip refuses
    private static decimal? Constant(string value)
    {
        string text = Text(value);
        if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) return null;
        return ClipControlSyntax.Valid(text, "db")
            && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal level) ? level : null;
    }

    private static bool CurveHasDecimals(string text)
    {
        if (AutoPoints.TrySplit(text, true, out List<(string Position, string Value)> points))
        {
            return points.Any(p =>
            {
                AutomationShapeHelp.Split(p.Value, out string value, out _);
                return value.Contains('.', StringComparison.Ordinal);
            });
        }

        // the numbers of an lfo and an env that count bars are whole, so a point is in a level
        return (text.StartsWith("lfo(", StringComparison.Ordinal) || text.StartsWith("env(", StringComparison.Ordinal)) && text.Contains('.', StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\b(?:volume|expression)\s[^#]*\.", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LevelLine();

    [GeneratedRegex(@"\bcc7\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VolumeSource();

    [GeneratedRegex(@"\bcc10\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PanSource();

    [GeneratedRegex(@"\bcc11\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ExpressionSource();
}
