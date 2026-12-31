using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Where the voices of a kit made of voices come from: a built-in kit (<c>808</c>), a <c>.ampledrum</c> file (<c>drums/mine.ampledrum</c> or <c>synth:drums/mine.ampledrum</c>) or
/// a <c>drum-voice</c> block of the song (<c>synth:bell</c>). A <c>drum-voice</c> block can start from such a kit (<c>kit 808</c>) and override some voices with its own sections.
/// A chain of blocks that start from each other is followed at most <see cref="MaxDepth"/> deep, counted before the work, and a loop is refused.
/// </summary>
public static class DrumKitSources
{
    /// <summary>The prefix that names a block or a file of voices as a kit source.</summary>
    public const string SynthPrefix = "synth:";

    /// <summary>The longest chain of drum-voice blocks that start from each other.</summary>
    public const int MaxDepth = 8;

    /// <summary>Gets the code of a chain that loops (the check of the editors says AMP1130).</summary>
    public const string CycleCode = "AMP5353";

    /// <summary>Gets the code of a chain that is longer than <see cref="MaxDepth"/>.</summary>
    public const string DepthCode = "AMP5354";

    /// <summary>Whether a kit value names its voices with the <c>synth:</c> prefix.</summary>
    /// <param name="value">The kit value.</param>
    /// <returns>True for synth:...</returns>
    public static bool IsSynth(string value) => value.StartsWith(SynthPrefix, StringComparison.Ordinal);

    /// <summary>The source without its prefix.</summary>
    /// <param name="value">The kit value.</param>
    /// <returns>The block name or file path.</returns>
    public static string Bare(string value) => IsSynth(value) ? value[SynthPrefix.Length..].Trim() : value.Trim();

    /// <summary>Whether a source value is a file of voices (with or without the prefix).</summary>
    /// <param name="value">The kit value.</param>
    /// <returns>True for a .ampledrum path.</returns>
    public static bool IsFile(string value) => DrumVoiceFile.IsPath(Bare(value));

    /// <summary>Whether a value can name voices (a built-in voice kit, a file of voices or a synth: source).</summary>
    /// <param name="value">The kit value.</param>
    /// <returns>True when its voices can be made.</returns>
    public static bool IsVoiceSource(string value) => IsSynth(value) || DrumKits.IsVoiceKit(value) || IsFile(value);

    /// <summary>The drum-voice blocks of a song by name.</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>The lookup.</returns>
    public static IReadOnlyDictionary<string, BlockNode> VoiceBlocks(IEnumerable<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        Dictionary<string, BlockNode> found = new(StringComparer.Ordinal);
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "drum-voice")) found.TryAdd(block.Name, block);
        return found;
    }

    /// <summary>The kit value of a block (drums or drum-voice), or empty.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The value without quotes.</returns>
    public static string KitOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
    }

    /// <summary>The kit value of a block as its song wrote it, before a step wrote out the name an older song played (<see cref="KitDefaults"/>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The value without quotes.</returns>
    public static string WrittenKitOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Unquoted(block.Parameters.LastOrDefault(p => p.Name == "kit")?.Identity ?? string.Empty);
    }

    /// <summary>Whether the source of voices can be found: a built-in kit, a file that is there, or a drum-voice block of the song.</summary>
    /// <param name="value">The kit value.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <returns>True when there is something to read.</returns>
    public static bool Exists(string value, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks)
    {
        if (DrumKits.IsVoiceKit(value)) return true;
        if (IsFile(value)) return DrumKits.VoiceFileExists(projectRoot, Bare(value));
        return IsSynth(value) && blocks is not null && blocks.ContainsKey(Bare(value));
    }

    /// <summary>The voices of a kit source.</summary>
    /// <param name="value">The source (a built-in kit, a file or synth:name).</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <param name="owner">The name of the block that asks (the chain starts there).</param>
    /// <returns>The voices by name, and the warnings.</returns>
    /// <exception cref="AmpleException">AMP5353 for a loop, AMP5354 for a chain that is too long, AMP5351 for a file that cannot be read.</exception>
    public static (IReadOnlyDictionary<string, DrumVoiceSpec> Voices, IReadOnlyList<string> Warnings) VoicesOf(
        string value, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks, string owner)
    {
        List<string> warnings = [];
        return (Resolve(value, projectRoot, blocks, [owner], warnings), warnings);
    }

    /// <summary>
    /// The gain of the built-in kit a source starts from, in dB: the kit itself, or the first built-in kit at the end of the chain of drum-voice blocks that start from each other
    /// (0 for a file, a block without a kit or a chain that cannot be followed). A block that starts from a kit and changes nothing plays as loud as that kit.
    /// </summary>
    /// <param name="value">The source (a built-in kit, a file or synth:name).</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <returns>The gain.</returns>
    public static double GainDbOf(string value, IReadOnlyDictionary<string, BlockNode>? blocks)
    {
        string current = value;
        for (int depth = 0; depth <= MaxDepth; depth++)
        {
            if (DrumKits.IsVoiceKit(current)) return DrumKits.GainOf(current);
            if (blocks is null || !blocks.TryGetValue(Bare(current), out BlockNode? other)) return 0;
            current = KitOf(other);
            if (current.Length == 0) return 0;
        }

        return 0;
    }

    /// <summary>The voices of a drum-voice block: those of its kit, then of its file, then its own sections (a later one wins).</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <returns>The voices by name, and the warnings.</returns>
    public static (IReadOnlyDictionary<string, DrumVoiceSpec> Voices, IReadOnlyList<string> Warnings) VoicesOfBlock(
        BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        List<string> warnings = [];
        return (OfBlock(block, projectRoot, blocks, [block.Name], warnings), warnings);
    }

    private static Dictionary<string, DrumVoiceSpec> OfBlock(BlockNode block, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks, List<string> chain, List<string> warnings)
    {
        Dictionary<string, DrumVoiceSpec> voices = new(StringComparer.Ordinal);
        string kit = KitOf(block);
        if (kit.Length > 0)
        {
            if (!IsVoiceSource(kit)) throw new AmpleException("AMP5351", $"{block.Name}: the kit {kit} is not made of voices (use a built-in kit, a .ampledrum file or synth:<drum-voice block>).");
            foreach ((string name, DrumVoiceSpec spec) in Resolve(kit, projectRoot, blocks, chain, warnings)) voices[name] = spec;
        }

        foreach ((string name, DrumVoiceSpec spec) in DrumVoiceRenderer.OwnVoices(block, projectRoot)) voices[name] = spec;
        return voices;
    }

    private static Dictionary<string, DrumVoiceSpec> Resolve(string value, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks, List<string> chain, List<string> warnings)
    {
        // the length of the chain is counted before anything is read
        if (chain.Count > MaxDepth) throw new AmpleException(DepthCode, $"{chain[0]}: the kits start from each other more than {MaxDepth} deep ({string.Join(" -> ", chain.Take(MaxDepth + 1))} ...).");
        if (DrumKits.IsVoiceKit(value)) return new Dictionary<string, DrumVoiceSpec>(DrumKits.VoicesOf(value), StringComparer.Ordinal);
        string bare = Bare(value);
        if (DrumVoiceFile.IsPath(bare))
        {
            if (!DrumKits.VoiceFileExists(projectRoot, bare))
            {
                warnings.Add($"AMP1129: the kit '{value}' is not found; its voices are left out.");
                return [];
            }

            return DrumVoiceRenderer.FileVoicesOf(chain[0], bare, projectRoot!);
        }

        if (blocks is null || !blocks.TryGetValue(bare, out BlockNode? other))
        {
            warnings.Add($"AMP1129: the kit '{value}' is not found; its voices are left out.");
            return [];
        }

        if (chain.Contains(bare, StringComparer.Ordinal)) throw new AmpleException(CycleCode, $"{chain[0]}: the kits start from each other in a loop ({string.Join(" -> ", chain)} -> {bare}).");
        return OfBlock(other, projectRoot, blocks, [.. chain, bare], warnings);
    }

    /// <summary>A short fingerprint of everything the voices of a kit source depend on, for the plan of a block: the text of the voices of each block and file in the chain.</summary>
    /// <param name="value">The source (or the kit of a block).</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="blocks">The drum-voice blocks of the song, or null.</param>
    /// <param name="written">The value as the song wrote it (<see cref="Parameter.Identity"/>), or null when it is the same: a built-in kit is labelled with it.</param>
    /// <returns>Pairs of a label and a text hash; empty when nothing but built-in kits is involved.</returns>
    public static IReadOnlyList<(string Label, string Hash)> PlanOf(string value, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks, string? written = null)
    {
        List<(string, string)> found = [];
        Walk(value, written ?? value, projectRoot, blocks, [], found);
        return found;
    }

    /// <summary>What the voice sections of a drums block pull in: the voices, files and synth blocks their sources name, for the plan of the block.</summary>
    /// <param name="block">The drums block.</param>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="all">Every block of the song.</param>
    /// <returns>Pairs of a label and a text hash.</returns>
    public static IReadOnlyList<(string Label, string Hash)> PlanOfSections(BlockNode block, string? projectRoot, IEnumerable<BlockNode> all)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(all);
        List<BlockNode> blocks = [.. all];
        IReadOnlyDictionary<string, BlockNode> voiceBlocks = VoiceBlocks(blocks);
        List<(string, string)> found = [];
        HashSet<string> seen = [];
        foreach (Parameter named in SourceLines(block))
        {
            string source = Unquoted(named.Value), written = Unquoted(named.Identity), bare = Bare(source);
            BlockNode? synth = IsSynth(source) ? blocks.FirstOrDefault(b => !b.Skipped && b.Type == "synth" && b.Name == bare) : null;
            if (synth is not null)
            {
                if (seen.Add("synth:" + bare)) found.Add(("synth:" + bare, Hash(Canonical(synth, all: true))));
                continue;
            }

            if (DrumKitCatalog.VoiceOf(source) is { } one)
            {
                Walk(one.Kit, DrumKitCatalog.VoiceOf(written)?.Kit ?? one.Kit, projectRoot, voiceBlocks, seen, found);
                continue;
            }

            int dot = source.LastIndexOf('.'), writtenDot = written.LastIndexOf('.');
            Walk(source, written, projectRoot, voiceBlocks, seen, found);
            if (dot > 0) Walk(source[..dot], writtenDot > 0 ? written[..writtenDot] : written, projectRoot, voiceBlocks, seen, found);
        }

        return found;
    }

    /// <summary>The sources the voice sections of a drums block name (<c>voice cowbell { source synth:bell }</c>), as written.</summary>
    /// <param name="block">The drums block.</param>
    /// <returns>The values, without quotes.</returns>
    public static IEnumerable<string> SectionSources(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return SourceLines(block).Select(p => Unquoted(p.Value));
    }

    private static IEnumerable<Parameter> SourceLines(BlockNode block) =>
        block.Sections.Where(s => s.Kind == "voice").Select(s => s.Parameters.LastOrDefault(p => p.Name == "source")).OfType<Parameter>().Where(p => Unquoted(p.Value).Length > 0);

    private static string Unquoted(string value) => value.Trim().Trim('"').Trim();

    // written is the value as the song wrote it (Parameter.Identity): a kit is labelled with that, its hash says which voices it has.
    // depth is the length of the chain followed so far (a block that starts from a kit or names a file); seen keeps each source once and stops a loop
    private static void Walk(string value, string written, string? projectRoot, IReadOnlyDictionary<string, BlockNode>? blocks, HashSet<string> seen, List<(string, string)> found, int depth = 0)
    {
        if (value.Length == 0 || depth > MaxDepth + 1) return;
        if (DrumKits.IsVoiceKit(value))
        {
            if (seen.Add("kit:" + written + "=" + value)) found.Add(("kit:" + written, DrumKits.Fingerprint(value)));
            return;
        }

        string bare = Bare(value);
        if (DrumVoiceFile.IsPath(bare))
        {
            if (projectRoot is not null && seen.Add("file:" + bare) && FileText(projectRoot, bare) is { } text) found.Add(("file:" + bare, Hash(text)));
            return;
        }

        if (blocks is null || !blocks.TryGetValue(bare, out BlockNode? other) || !seen.Add("block:" + bare)) return;
        found.Add(("block:" + bare, Hash(Canonical(other))));
        Walk(KitOf(other), WrittenKitOf(other), projectRoot, blocks, seen, found, depth + 1);
        string file = other.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        if (file.Length > 0) Walk(file, file, projectRoot, blocks, seen, found, depth + 1);
    }

    private static string? FileText(string projectRoot, string path)
    {
        try
        {
            string full = EngineFiles.Resolve(projectRoot, path);
            return File.Exists(full) ? File.ReadAllText(full) : null;
        }
        catch (AmpleException)
        {
            return null;   // the renderer says why the file cannot be read
        }
    }

    /// <summary>The text of the voices of a block in one form, whatever its layout: the kit, the file and every voice section with its options.</summary>
    /// <param name="block">The block.</param>
    /// <param name="all">True for every parameter and section of the block, not only the voices.</param>
    /// <returns>The text.</returns>
    public static string Canonical(BlockNode block, bool all = false)
    {
        ArgumentNullException.ThrowIfNull(block);
        StringBuilder text = new();
        foreach (Parameter p in block.Parameters.Where(p => all || p.Name is "kit" or "file")) text.Append(p.Name).Append(' ').Append(p.Identity.Trim()).Append('\n');
        foreach (SectionNode s in block.Sections.Where(s => all || s.Kind == "voice")) Append(text, s);
        return text.ToString();
    }

    private static void Append(StringBuilder text, SectionNode section)
    {
        text.Append(section.Kind).Append(' ').Append(section.Label).Append(" {");
        foreach (Parameter p in section.Parameters) text.Append(' ').Append(p.Name).Append(' ').Append(p.Identity.Trim()).Append(';');
        foreach (SectionNode inner in section.Sections) Append(text, inner);
        text.Append("}\n");
    }

    private static string Hash(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
