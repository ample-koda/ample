namespace Ample.Language;

/// <summary>What the <c>note_offset</c> and <c>octave_offset</c> of an SFZ file do with its keys (<see cref="SfzKeys"/>).</summary>
public enum SfzKeyReading
{
    /// <summary>Nothing: the keys are those that are written (ample 3).</summary>
    Written,

    /// <summary>They move the keys. An offset holds until a later <c>&lt;control&gt;</c> writes another value for it.</summary>
    Control,

    /// <summary>They move the keys. A new <c>&lt;control&gt;</c> begins without the offsets of the one before it.</summary>
    LinuxSampler,
}

/// <summary>
/// The <c>note_offset</c> and <c>octave_offset</c> in the <c>&lt;control&gt;</c> of an SFZ file. The format has them move the keys of the regions below it. Up to ample 3 AMPLE left the keys where
/// they are written and said so (AMP5394). From ample 4 on they move (<c>sfz-keys control</c>, the default); <c>sfz-keys ample-legacy-v0.3.2</c> keeps the written keys for one block.
/// Players differ on a file with more than one <c>&lt;control&gt;</c>. In sfizz, and in ARIA as sfzformat.com describes it, a new one clears only the <c>default_path</c>: that is <c>control</c>.
/// In LinuxSampler it clears the offsets too: <c>sfz-keys linuxsampler</c>. The browser twin is <c>sfzKeyReading</c> in <c>web/lib/sound-words.mjs</c>.
/// </summary>
public static class SfzKeys
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "sfz-keys";

    /// <summary>The word for keys that follow the <c>&lt;control&gt;</c> (the default from ample 4 on).</summary>
    public const string Control = "control";

    /// <summary>The word for keys that follow the <c>&lt;control&gt;</c> as in LinuxSampler: a new one begins without offsets.</summary>
    public const string LinuxSampler = "linuxsampler";

    /// <summary>The word that keeps the keys of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has its keys moved.</summary>
    public const int ControlFrom = 4;

    private const string Extension = ".sfz";

    /// <summary>The rule: a block that names an SFZ file. A host that knows the project says whether that file moves a key (<see cref="SongFacts.SfzOffsets"/>).</summary>
    public static readonly SoundWord Word = new(
        Parameter, Control, Legacy, ControlFrom, new HashSet<string>(StringComparer.Ordinal) { "sampler", "drums", "bass", "piano", "guitar", "sequencer" }, NamesSfz)
    {
        DiffersInSong = (block, song) => song.SfzOffsets is { } ask ? ask(block) != false : !song.QuietFolders,
        Others = [LinuxSampler],
    };

    /// <summary>What the offsets of an SFZ file do for a block, as the build reads it (through the steps). A word that is none of the three is the default (the check refuses it).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The reading.</returns>
    public static SfzKeyReading ReadingOf(BlockNode block) =>
        Word.IsLegacy(block) ? SfzKeyReading.Written : Word.Reads(block) == LinuxSampler ? SfzKeyReading.LinuxSampler : SfzKeyReading.Control;

    /// <summary>Whether a block may play an SFZ file: one of its values names one, or its sequence is in a file.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it may.</returns>
    public static bool NamesSfz(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Word.Types.Contains(block.Type)) return false;
        return (block.Type == "sequencer" && string.IsNullOrWhiteSpace(block.Parameters.LastOrDefault(p => p.Name == "sequence")?.Value))
            || Values(block).Any(p => p.Value.Contains(Extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether a song may have such a block (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may be.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(l => l.Contains(Extension, StringComparison.OrdinalIgnoreCase) || l.Contains("sequencer", StringComparison.Ordinal));
    }

    /// <summary>The SFZ files the values of a block name, as they are written; the ones in the text of a sequence are not among them.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> Files(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        // map: voice:folder/sample;voice:folder/sample. The source of a voice: folder or folder.sample. Every other value is the file
        return
        [
            .. Values(block).Where(p => p.Name is not ("sequence" or Parameter))
                .SelectMany(p => p.Name == "map" ? p.Value.Split(';').Select(rule => rule[(rule.IndexOf(':', StringComparison.Ordinal) + 1)..]) : [Comments.WithoutTrailing(p.Value)])
                .Select(FileIn).Where(f => f.Length > 0).Distinct(StringComparer.Ordinal),
        ];
    }

    // the text up to and with the last .sfz, or empty
    private static string FileIn(string value)
    {
        int at = value.LastIndexOf(Extension, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? string.Empty : value[..(at + Extension.Length)].Trim().Trim('"').Trim();
    }

    private static IEnumerable<Parameter> Values(BlockNode block) => block.Parameters.Concat(block.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters));
}
