using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The built-in drum kits of the drums block (<c>kit ample-circuit</c>): each kit is a table of voices written as the options of a <c>voice</c> section of drum-voice,
/// so a kit sounds exactly like the same voices in a drum-voice block. ample-legacy-v0.1.32 is the sound of the drums block before kits (rendered by the old code, not by a table).
/// A voice of a kit is one entry of its table: swapping a voice is one edit.
/// </summary>
public static partial class DrumKits
{
    /// <summary>The kit a drums block without <c>kit</c> plays.</summary>
    public const string Circuit = DrumKitCatalog.Circuit;

    /// <summary>The built-in sound of AMPLE 0.1.32 and before, byte for byte.</summary>
    public const string Legacy = DrumKitCatalog.Legacy;

    /// <summary>The Big Rusty samples (CC0, Karoryfer) as a kit: an alias of a folder of the installed packs.</summary>
    public const string Rusty = DrumKitCatalog.Rusty;

    /// <summary>The gain a folder of the installed packs gets when its set.json names none, in hundredths of a dB (0 for every folder but the Big Rusty kit).</summary>
    /// <param name="folder">The folder as the block names it.</param>
    /// <returns>Hundredths of a dB.</returns>
    public static int PackGainCentiDb(string folder) => folder is RustyFolder ? (int)Math.Round(RustyGainDb * 100) : 0;

    /// <summary>The kits with a one-line description each (the picker of Serendipity, the hover and the completion list them in this order).</summary>
    public static IReadOnlyList<(string Name, string Description)> All => DrumKitCatalog.All;

    private static readonly Dictionary<string, IReadOnlyDictionary<string, DrumVoiceSpec>> Cache = new(StringComparer.Ordinal);

    /// <summary>Whether a value names a kit made of voices: a kit of the table, with or without a name and version (<c>808 classic</c>, <c>808 modern { version 2 }</c>).</summary>
    /// <param name="value">The value without quotes.</param>
    /// <returns>True for such a kit.</returns>
    public static bool IsVoiceKit(string? value) => DrumKitCatalog.IsTableKit(value);

    /// <summary>The kit of the table a value names (<c>808</c> for <c>808 classic</c>), or null.</summary>
    /// <param name="value">The value without quotes.</param>
    /// <returns>The kit.</returns>
    public static string? TableKitOf(string? value) => DrumKitCatalog.KitOf(value);

    private static KitReference ReferenceOf(string value) =>
        DrumKitCatalog.Reference(value) ?? throw new AmpleException("AMP5351", $"There is no built-in drum kit \"{value}\".");

    // the voices of the kit in table order: each from the name and version the voice plays (its own, else the kit's), or the kit's own text when that
    // version does not replace it
    private static IEnumerable<KeyValuePair<string, string>> TableOf(string value)
    {
        KitReference reference = ReferenceOf(value);
        Dictionary<string, Dictionary<string, string>> named = NameVoices[reference.Kit];
        foreach ((string voice, string text) in Tables[reference.Kit])
        {
            KitChoice choice = reference.Choice;
            foreach ((string own, KitChoice ownChoice) in reference.Voices)
            {
                if (own == voice) choice = ownChoice;
            }

            yield return new(voice, named[choice.Name + " " + choice.Version].TryGetValue(voice, out string? replaced) ? replaced : text);
        }
    }

    private static string SectionsOf(string kit) =>
        string.Join('\n', TableOf(kit).Select(v => $"voice {v.Key} {{\n{v.Value}\n}}"));

    /// <summary>The voices of a kit made of voices, as drum-voice reads them.</summary>
    /// <param name="kit">A kit of <see cref="VoiceKits"/>, with or without a name and version.</param>
    /// <returns>The voices by name.</returns>
    public static IReadOnlyDictionary<string, DrumVoiceSpec> VoicesOf(string kit)
    {
        lock (Cache)
        {
            string key = ReferenceOf(kit).Key;
            if (Cache.TryGetValue(key, out IReadOnlyDictionary<string, DrumVoiceSpec>? known)) return known;
            (IReadOnlyList<SectionNode> read, IReadOnlyList<string> problems) = DrumVoiceFile.Read(SectionsOf(kit));
            if (problems.Count > 0) throw new AmpleException("AMP5351", $"The built-in drum kit {kit}: {problems[0]}.");
            return Cache[key] = read.ToDictionary(s => s.Label!.ToLowerInvariant(), DrumVoiceRenderer.Of, StringComparer.Ordinal);
        }
    }

    /// <summary>A short fingerprint of the table of a kit, part of the plan of a block: a changed voice makes a new take.</summary>
    /// <param name="kit">The kit.</param>
    /// <returns>Sixteen hex digits.</returns>
    public static string Fingerprint(string kit) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(SectionsOf(kit) + "|gain " + GainText(kit))))[..16];

    private static string GainText(string kit) => GainOf(kit).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The gain of a table kit in dB.</summary>
    /// <param name="kit">The kit.</param>
    /// <returns>The gain.</returns>
    public static double GainOf(string kit) => TableKitOf(kit) is { } table && KitGainDb.TryGetValue(table, out double db) ? db : 0;

    /// <summary>
    /// The kit a drums block plays when it is not a folder or a file: no <c>kit</c> is <see cref="Circuit"/>; a kit name is that kit;
    /// any other word (builtin, kit/tape) is the old built-in sound.
    /// </summary>
    /// <param name="block">The drums block.</param>
    /// <returns>The kit name, or null for a .ampledrum file, a sample folder or <see cref="Rusty"/> (they are found by the folder rules).</returns>
    public static string? NameOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string value = block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        if (value.Length == 0) return Circuit;
        if (IsVoiceKit(value) || value == Legacy) return value;
        if (value == Rusty || value.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase) || DrumKitSources.IsSynth(value)) return null;
        return Legacy;   // builtin, kit/tape and every other word that is not a folder: the sound before kits
    }

    /// <summary>The spellings that mean the old built-in sound on purpose (besides <see cref="Legacy"/>).</summary>
    public static readonly IReadOnlyList<string> LegacySpellings = DrumKitCatalog.LegacySpellings;

    /// <summary>
    /// The kit a drums block names that cannot be found (a sample folder that is not there, a pack that is not installed, a word that is no kit), or null when the block
    /// names nothing of that kind. Such a kit plays silence and is reported (AMP1129), never the built-in sound.
    /// </summary>
    /// <param name="block">The drums block.</param>
    /// <param name="projectRoot">The project folder, or null when there is none.</param>
    /// <param name="ampleRoot">The AMPLE folder.</param>
    /// <param name="blocks">The drum-voice blocks of the song (for a synth: kit), or null.</param>
    /// <returns>The kit as written, or null.</returns>
    public static string? MissingKit(BlockNode block, string? projectRoot, string? ampleRoot, IReadOnlyDictionary<string, BlockNode>? blocks = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        string value = block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        if (value.Length == 0 || IsVoiceKit(value) || value == Legacy || LegacySpellings.Contains(value, StringComparer.Ordinal)) return null;
        if (DrumKitSources.IsSynth(value)) return DrumKitSources.Exists(value, projectRoot, blocks) ? null : value;
        if (value.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase)) return VoiceFileMissing(projectRoot, value) ? value : null;
        return SampleSet.FolderOf(projectRoot, ampleRoot, block) is null ? value : null;
    }

    /// <summary>Whether a .ampledrum file of the project is there (a path that leaves the project counts as there: the renderer refuses it with its own error).</summary>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <param name="path">The project path.</param>
    /// <returns>True when it exists or cannot be judged.</returns>
    internal static bool VoiceFileExists(string? projectRoot, string path) => !VoiceFileMissing(projectRoot, path);

    // a .ampledrum file that is not there; a path that leaves the project, or a file that is there but unusable, is the renderer's error
    private static bool VoiceFileMissing(string? projectRoot, string path)
    {
        if (projectRoot is null) return true;
        try
        {
            return !File.Exists(EngineFiles.Resolve(projectRoot, path));
        }
        catch (AmpleException)
        {
            return false;
        }
    }

    /// <summary>Whether a drums block plays the old built-in sound when no folder is found (the browser plays that sound too).</summary>
    /// <param name="block">The drums block.</param>
    /// <returns>True for ample-legacy-v0.1.32, builtin and kit/tape.</returns>
    public static bool IsLegacy(BlockNode block) => NameOf(block) == Legacy;

    /// <summary>
    /// The voice a lane name means in a kit: the same words the old built-in sound understood (kick, bd, snare, sd, toms, clap, rim, open, oh,
    /// ride, crash, cymbal); any other lane is a closed hat.
    /// </summary>
    /// <param name="lane">The lane name, lower case.</param>
    /// <returns>The voice name of the kit.</returns>
    public static string Classify(string lane)
    {
        ArgumentNullException.ThrowIfNull(lane);
        if (lane.StartsWith("kick", StringComparison.Ordinal) || lane == "bd") return "kick";
        if (lane.StartsWith("snare", StringComparison.Ordinal) || lane == "sd") return "snare";
        if (lane.Contains("tom", StringComparison.Ordinal)) return lane.Contains("low", StringComparison.Ordinal) ? "lowtom" : lane.Contains("hi", StringComparison.Ordinal) ? "hightom" : "tom";
        if (lane.Contains("clap", StringComparison.Ordinal)) return "clap";
        if (lane.Contains("rim", StringComparison.Ordinal)) return "rim";
        if (lane.Contains("open", StringComparison.Ordinal) || lane == "oh") return "open";
        if (lane.Contains("ride", StringComparison.Ordinal)) return "ride";
        if (lane.Contains("crash", StringComparison.Ordinal) || lane.Contains("cymbal", StringComparison.Ordinal)) return "crash";
        return "hat";
    }
}
