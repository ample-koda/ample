using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a call in a level of a clip is (<c>volume random(...)</c>).</summary>
public enum LevelCall
{
    /// <summary>No call: a number, or a value the clip refuses.</summary>
    None,

    /// <summary>auto, lfo or env, which every instrument follows, or a fade, which the build refuses.</summary>
    Curve,

    /// <summary>A random(...) or walk(...) that is written well.</summary>
    Drawn,

    /// <summary>A random(...) or walk(...) that is malformed: a gm refused it (AMP5371), a piano played 0 dB.</summary>
    Malformed,

    /// <summary>A call the language has no curve for (<c>wobble(2)</c>): it played at 0 dB everywhere.</summary>
    Unknown,
}

/// <summary>One controller a clip writes: a parameter of its own, or an entry of its <c>cc</c> list.</summary>
/// <param name="Parameter">The parameter.</param>
/// <param name="Number">The controller number.</param>
/// <param name="Unit">The unit of the value (db, pan, percent, onoff, raw).</param>
/// <param name="Value">The value as written.</param>
public sealed record ClipController(Parameter Parameter, int Number, string Unit, string Value)
{
    /// <summary>Gets the controller as it stands in the clip: <c>pan random(...)</c>, <c>cc 74=wobble(2)</c>.</summary>
    public string Written => Parameter.Name + " " + (Unit == "raw" ? Number.ToString(CultureInfo.InvariantCulture) + "=" : string.Empty) + ClipLevels.Text(Value);
}

/// <content>
/// random(...) and walk(...) in a controller of a clip, and calls that are no curve. Who reads what:
/// <list type="bullet">
/// <item>volume, expression and pan: a gm and a midi-render play them as controllers; for every other instrument the build applies them to the sound; a tracker plays none.</item>
/// <item>modwheel, sustain, the sends and <c>cc</c>: a gm and a midi-render, the sources cc0 to cc127 of a synth or sampler with sections, and a plugin. The others play none,
/// and L012 names them.</item>
/// </list>
/// Up to 0.3.1 the controllers followed a random curve, but the sound of the other instruments did not: volume and expression stayed at 0 dB and the pan in the centre. A call
/// that is no curve did nothing anywhere. All of it without a message. From ample 4 every instrument follows the curve and such a call is refused. An older clip keeps the
/// old reading; <c>level-curves ample-legacy-v0.3.1</c> keeps it in a clip of ample 4 and <c>level-curves exact</c> takes the new one in an older song.
/// </content>
public static partial class ClipLevels
{
    /// <summary>Whether a line of a clip only says how its levels are read: it is no value of its own in the identity of a take.</summary>
    /// <param name="name">The name of the line.</param>
    public static bool IsLine(string name) => name is Parameter or DrawnParameter;

    /// <summary>Whether a clip has the old reading of random and walk.</summary>
    /// <param name="block">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsDrawnLegacy(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Said(block, DrawnParameter) switch
        {
            DrawnLegacy => true,
            Exact => false,
            _ => AmpleVersions.OfBlock(block, songVersion) < DrawnFrom,
        };
    }

    /// <summary>What the call in a controller is.</summary>
    /// <param name="value">The value as written.</param>
    public static LevelCall CallOf(string value)
    {
        string text = Text(value);
        if (!ClipControlSyntax.IsCurve(text)) return LevelCall.None;
        string call = text.Split('(')[0];
        if (NoteCatalog.CurveFunctions.Contains(call) || NoteCatalog.FadeFunctions.Contains(call)) return LevelCall.Curve;
        if (!RandomCurveText.Is(text)) return LevelCall.Unknown;
        return RandomCurveText.Read(text) is null ? LevelCall.Malformed : LevelCall.Drawn;
    }

    /// <summary>Whether a value is a random curve that the build applies to the sound of a block (volume, expression, pan): the mark <c>drawn</c> in the notes.</summary>
    /// <param name="unit">The unit of the controller.</param>
    /// <param name="value">The value as written.</param>
    public static bool IsDrawnSound(string unit, string value) => unit is "db" or "pan" && CallOf(value) == LevelCall.Drawn;

    /// <summary>What is wrong with a call in a controller for a clip with the new reading (AMP5506), or null: the sentence of the build and of the checks.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="name">The parameter.</param>
    public static string? CallProblem(BlockNode clip, int songVersion, string name)
    {
        if (IsDrawnLegacy(clip, songVersion)) return null;
        foreach (ClipController c in Controllers(clip).Where(c => c.Parameter.Name == name))
        {
            (int low, int high) = c.Unit switch { "db" => (-12, 0), "pan" => (-50, 50), "raw" => (0, 127), _ => (0, 100) };
            string lead = c.Unit == "raw" ? c.Number.ToString(CultureInfo.InvariantCulture) + "=" : name + " ";
            string what = $"The {name} of the clip is not a value it can play: '{(c.Unit == "raw" ? lead : string.Empty)}{Text(c.Value)}'. ";
            switch (CallOf(c.Value))
            {
                case LevelCall.Unknown:
                    return what + $"The curves are auto, lfo, env, random and walk: write one, such as {lead}auto(1:{low}, 2:{high}), or a number.";
                case LevelCall.Malformed:
                    return what + $"Write {lead}random(0.5, {low}, {high}, seed=7) or {lead}walk(0.5, {low}, {high}, 3, seed=7): a rate in bars (or seconds like 0.5s), "
                        + "a low, a high, for a walk the biggest step, and a seed.";
                default:
                    break;
            }
        }

        return null;
    }

    /// <summary>The step from ample 3 for a build: a clip that the old reading plays in another way gets the word of that reading when it says nothing.</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepDrawnLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || Said(block, DrawnParameter).Length > 0
            || !Controllers(block).Any(c => IsDrawnSound(c.Unit, c.Value) || CallOf(c.Value) is LevelCall.Malformed or LevelCall.Unknown)
            ? block
            : WithLegacy(block);
    }

    /// <summary>
    /// The step from ample 3 with the song known. In a text, a random level that nobody followed is written as it sounded, <c>0</c>; when one block followed it and another
    /// did not, the clip gets the word of the old reading. A call that is no curve is written as what it did too.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode KeepDrawnLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (!song.WritesText) return KeepDrawnLegacy(block);
        IReadOnlyList<UnheardLevel> deaf = Deaf(block, song);
        List<ClipController> unusable = Unusable(block, song);
        if (deaf.Count == 0 && unusable.Count == 0) return block;
        bool shared = deaf.Count > 0 && Readers(block, song).Any(r => r.Kind is not (ClipLevelReader.Sound or ClipLevelReader.None));
        // what no text can say needs the word, and then the old reading takes the other calls as they are
        if (shared || unusable.Any(c => Did(block, song, c) is null)) return WithLegacy(block);
        HashSet<string> names = [.. deaf.Select(u => u.Parameter.Name)];
        BlockNode usable = Rewritten(block, song, unusable);
        return AmpleVersions.WithValues(usable, p => names.Contains(p.Name) && CallOf(p.Value) == LevelCall.Drawn ? "0" + After(p) : p.Value);
    }

    /// <summary>
    /// The clip without its calls that are no curve: ample 4 refuses them, so a migration writes what they did whatever the author answers. A malformed random that a block
    /// refused stays as it is: that song did not build, and its message still says what to repair.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static BlockNode WithoutUnusable(BlockNode block, SongFacts song) => Rewritten(block, song, Unusable(block, song));

    /// <summary>The random curves in the volume, expression and pan that a block of the song does not follow in the old reading (none for a clip that says which it has).</summary>
    /// <param name="clip">The block.</param>
    /// <param name="song">The facts of the song.</param>
    public static IReadOnlyList<UnheardLevel> Deaf(BlockNode clip, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(song);
        // in a song with later tempos the build writes a random curve as points, which every instrument follows in every version
        if (!Types.Contains(clip.Type) || Said(clip, DrawnParameter).Length > 0 || !song.OneTempo) return [];
        List<ClipController> drawn = [.. Controllers(clip).Where(c => IsDrawnSound(c.Unit, c.Value) && !TooMany(clip, c, song))];
        if (drawn.Count == 0) return [];
        return
        [
            .. from reader in Readers(clip, song)
               from level in drawn
               where reader.Kind is ClipLevelReader.Sound or ClipLevelReader.SoundAndSource or ClipLevelReader.Unknown
               select new UnheardLevel(level.Parameter, reader.Block, reader.Kind),
        ];
    }

    /// <summary>What the two readings sound like, for the question of a migration: what is written, its line, the block and the range it gets.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The sentences, or an empty text when nothing changes.</returns>
    public static string DrawnQuestion(BlockNode clip, SongFacts song)
    {
        List<string> parts = [];
        foreach (IGrouping<string, UnheardLevel> reader in Deaf(clip, song).GroupBy(u => u.Reader.Name, StringComparer.Ordinal))
        {
            string block = $"\"{reader.Key}\" ({reader.First().Reader.Type}) ";
            string may = reader.First().Kind == ClipLevelReader.Unknown ? "may not have followed" : "did not follow";
            List<UnheardLevel> levels = [.. reader.Where(u => u.Parameter.Name != "pan")];
            if (levels.Count > 0)
            {
                List<RandomCurveText> curves = [.. levels.Select(u => RandomCurveText.Read(Text(u.Parameter.Value))!)];
                int low = Math.Max(-96, curves.Sum(c => Math.Clamp(c.Low, -96, 0))), high = Math.Max(-96, curves.Sum(c => Math.Clamp(c.High, -96, 0)));
                parts.Add(block + string.Create(CultureInfo.InvariantCulture, $"{may} {Listed(levels)}: 0 dB in ample 3, between {low} and {high} dB as written."));
            }

            List<UnheardLevel> pans = [.. reader.Where(u => u.Parameter.Name == "pan")];
            if (pans.Count > 0)
            {
                RandomCurveText pan = RandomCurveText.Read(Text(pans[0].Parameter.Value))!;
                int left = Math.Clamp(pan.Low, -100, 100), right = Math.Clamp(pan.High, -100, 100);
                parts.Add(block + string.Create(CultureInfo.InvariantCulture, $"{may} {Listed(pans)}: the centre in ample 3, between {left} and {right} as written."));
            }
        }

        foreach (ClipController c in Unusable(clip, song))
        {
            string? did = Did(clip, song, c);
            string answers = c.Unit == "raw" ? "both answers leave it out"
                : did is null ? "the old sound keeps it, the new sound writes 0"
                : "both answers write " + (did.Length == 0 ? "\"\"" : did);
            parts.Add($"{c.Written} ({LineOf(c.Parameter)}) is no curve and {Silence(c)}: {answers}.");
        }

        return string.Join(' ', parts);
    }

    /// <summary>Whether a line of the song may be a controller with a random curve or a call that is no curve (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    public static bool MayHaveDrawn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => CallLine().IsMatch(line));
    }

    /// <summary>The controllers a clip writes, in the order of the build: the named ones, then the entries of <c>cc</c>. An empty value is none.</summary>
    /// <param name="clip">The clip.</param>
    public static IReadOnlyList<ClipController> Controllers(BlockNode clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        List<ClipController> found = [];
        foreach ((string name, int number, string unit) in ClipControlSyntax.Named)
        {
            if (clip.Parameters.FirstOrDefault(p => p.Name == name) is { } p && Text(p.Value).Length > 0) found.Add(new ClipController(p, number, unit, p.Value));
        }

        if (clip.Parameters.FirstOrDefault(p => p.Name == "cc") is { } list && ClipControlSyntax.ParseCc(Comments.WithoutTrailing(list.Value)) is { } entries)
        {
            found.AddRange(entries.Select(e => new ClipController(list, e.Number, "raw", e.Value)));
        }

        return found;
    }

    internal static string Text(string value) => ClipControlSyntax.Plain(Comments.WithoutTrailing(value)).Trim();

    // what a controller that did nothing sounded like
    private static string Silence(ClipController c) => c.Unit switch { "db" => "played at 0 dB", "pan" => "left the pan in the centre", _ => "did nothing" };

    private static string Listed(List<UnheardLevel> levels) =>
        string.Join(" and ", levels.Select(u => $"{u.Parameter.Name} {Text(u.Parameter.Value)} ({LineOf(u.Parameter)})"));

    private static BlockNode WithLegacy(BlockNode block) =>
        AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(DrawnParameter, DrawnLegacy, block.Line)]);

    // the controllers that did nothing and that ample 4 refuses
    private static List<ClipController> Unusable(BlockNode clip, SongFacts song)
    {
        if (!Types.Contains(clip.Type) || Said(clip, DrawnParameter).Length > 0) return [];
        List<ClipController> calls = [.. Controllers(clip).Where(c => CallOf(c.Value) is LevelCall.Malformed or LevelCall.Unknown || TooMany(clip, c, song))];
        if (calls.Count == 0) return [];
        // a gm, a midi-render, a plugin and a synth or sampler with sections read every controller, so they refused a malformed random
        bool refused = Readers(clip, song).Any(r => r.Kind == ClipLevelReader.Controllers || r.Block.Type == PluginSchema.BlockType
            || (r.Block.Type is "synth" or "sampler" && r.Block.Sections.Count > 0));
        return [.. calls.Where(c => !refused || CallOf(c.Value) == LevelCall.Unknown)];
    }

    // the value that does what a call that is no curve did: 0, an empty value (the controller is not sent), or null when no single value does it for every block
    private static string? Did(BlockNode clip, SongFacts song, ClipController c)
    {
        if (c.Unit is not ("db" or "pan")) return string.Empty;
        IReadOnlyList<(BlockNode Block, ClipLevelReader Kind)> readers = Readers(clip, song);
        bool source = readers.Any(r => r.Kind == ClipLevelReader.SoundAndSource && IsSource(r.Block, c.Parameter.Name));
        if (c.Unit == "db") return source ? string.Empty : "0";   // at 0 dB the sound is the same bytes; a source got no controller
        // a pan in the centre makes a mono sound stereo, and a gm that gets a pan plays in stereo: it got none
        bool unsent = source || readers.Any(r => r.Kind is ClipLevelReader.Controllers or ClipLevelReader.Unknown);
        bool sound = readers.Any(r => r.Kind is ClipLevelReader.Sound or ClipLevelReader.SoundAndSource or ClipLevelReader.Unknown);
        return !unsent ? "0" : sound ? null : string.Empty;
    }

    private static BlockNode Rewritten(BlockNode block, SongFacts song, List<ClipController> unusable)
    {
        if (unusable.Count == 0) return block;
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (ClipController c in unusable.Where(c => c.Unit != "raw")) values[c.Parameter.Name] = Did(block, song, c) is { } did ? (did.Length == 0 ? Quoted(c.Parameter, did) : did) : "0";
        if (unusable.Any(c => c.Unit == "raw"))
        {
            string[] kept = [.. Controllers(block).Where(c => c.Unit == "raw" && !unusable.Contains(c)).Select(c => c.Number.ToString(CultureInfo.InvariantCulture) + "=" + c.Value)];
            values["cc"] = Quoted(unusable.First(c => c.Unit == "raw").Parameter, string.Join(' ', kept));
        }

        return AmpleVersions.WithValues(block, p => values.TryGetValue(p.Name, out string? value) ? value + After(p) : p.Value);
    }

    // more values than a random curve may have, or so close to it that a sample rate decides: the build refuses it where it is followed. Counted as the build does, on the
    // clock of the song from the bar where the clip starts (#3229)
    private static bool TooMany(BlockNode clip, ClipController c, SongFacts song) =>
        CallOf(c.Value) == LevelCall.Drawn && RandomCurveText.Read(Text(c.Value)) is { } curve
        && curve.ValuesOn(song.Clock.From(clip.Parts.Count > 0 ? Math.Max(1, clip.Parts.Min(p => p.At)) : 1)) >= RandomCurveText.MaxValues - 2;

    // a text for a value that needs quotes: they stand in the song already when the parser took them off
    private static string Quoted(Parameter p, string text) => p.Written is null ? "\"" + text + "\"" : text;

    // the comment after a value
    private static string After(Parameter p) => p.Value[Comments.WithoutTrailing(p.Value).TrimEnd().Length..];

    private static string LineOf(Parameter p) => "line " + (p.Line + 1).ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(
        @"\b(?:(?:volume|expression|pan|modwheel|sustain|reverb_send|chorus_send)\s+""?|cc\s.*=)\s*(?!(?:auto|lfo|env|fadein|fadeout)\()[a-z][a-z-]*\(",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex CallLine();
}
