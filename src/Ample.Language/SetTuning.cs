namespace Ample.Language;

/// <summary>
/// The pitch of a sample set that names its notes an octave off the sound (one rule for the build, Pulse and the migration). <c>tuning exact</c> (ample 3) reads
/// the note names of such a set as the pitch that sounds (growlybass: a2.wav is A1, so it is the root A1); <c>tuning ample-legacy-v0.2.2</c> reads the names as
/// written, as ample 1 and 2 did (the set sounds one octave low). A block that says nothing plays the reading of its version.
/// Each measured set has the version from which its shift holds: a released version never changes its sound (owner, 2026-12-19), so a set measured later
/// (vsco-2-ce/violin-pizzicato, issue 2576) is shifted from the next version on, and <c>tuning ample-legacy-v0.3.0</c> keeps the table of ample 3.
/// </summary>
public static class SetTuning
{
    /// <summary>The word of the exact tuning (the default from ample 3 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word of the reading of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The word that reads the sets as ample 3 did: the shifts of the table of 0.3.0, not the ones measured after it.</summary>
    public const string Legacy030 = "ample-legacy-v0.3.0";

    /// <summary>The version from which a block without a tuning line plays <see cref="Exact"/>.</summary>
    public const int ExactSince = 3;

    /// <summary>The block types the tuning belongs to (the ones that play a pitched <c>set</c>).</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "bass", "piano", "guitar" };

    /// <summary>
    /// The sets whose names are off the sound, with the semitones the sound is from the name and the version from which the shift holds (measured, issue 2484:
    /// growlybass, black-and-blue-basses, black-and-green-guitars 12 under their names; osiris-piano/upright 12 above; issue 2576: vsco-2-ce/violin-pizzicato,
    /// all 11 files one octave above their names, G3 to D6, from <see cref="AmpleVersions.PizzicatoOctaveFrom"/>; PackPitchAuditTests). The other packs are named right.
    /// </summary>
    private static readonly Dictionary<string, (int Semitones, int From)> Shifts = new Dictionary<string, (int Semitones, int From)>(StringComparer.Ordinal)
    {
        ["pack:free/growlybass/sustain"] = (-12, ExactSince),
        ["pack:free/black-and-blue-basses/babyblue"] = (-12, ExactSince),
        ["pack:free/black-and-blue-basses/darkblack"] = (-12, ExactSince),
        ["pack:free/black-and-green-guitars/green-electric"] = (-12, ExactSince),
        ["pack:free/osiris-piano/upright"] = (12, ExactSince),
        ["pack:free/vsco-2-ce/violin-pizzicato"] = (12, AmpleVersions.PizzicatoOctaveFrom),
    };

    /// <summary>
    /// The same sets as a copy in a project folder, known by their content: the SHA-256 of the sorted lines <c>name:sha256:&lt;hash of the wav&gt;</c> of the set
    /// (<see cref="Fingerprint"/>). A folder with one wav changed, added or left out is not one of them.
    /// </summary>
    private static readonly Dictionary<string, (int Semitones, int From)> Prints = new Dictionary<string, (int Semitones, int From)>(StringComparer.Ordinal)
    {
        ["ccce50d96dea7da254125232ccf0b3842d6106900eb821312e8be0f9a74113d4"] = (-12, ExactSince),   // growlybass/sustain
        ["713efacd75a2611b97f907a3861faf18ec8c35025a5cb170d88c9802eb2c9266"] = (-12, ExactSince),   // black-and-blue-basses/babyblue
        ["ce5ff7056b672115408df7cd0fe50b23b00819f63fd1d5eae539a6c1b66f602b"] = (-12, ExactSince),   // black-and-blue-basses/darkblack
        ["babe0721f6b5a1f627afcff7b592a7d668359cb33b1fd2223047e35e31eeb586"] = (-12, ExactSince),   // black-and-green-guitars/green-electric
        ["f2e07fa6bde583355ea7d152ee71eb91b7f9d1f7ecf02a578d2c208b135ba0e4"] = (12, ExactSince),    // osiris-piano/upright
        ["443f7664ca4da88ee3c6b38847a988c802817f6885702233feac9e6165cc63aa"] = (12, AmpleVersions.PizzicatoOctaveFrom),   // vsco-2-ce/violin-pizzicato
    };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Learned = new(StringComparer.Ordinal);

    /// <summary>Makes a fingerprint count as a shifted set until the result is disposed. For tests, which have no copy of a real pack; they run in a collection of their own.</summary>
    /// <param name="fingerprint">The <see cref="Fingerprint"/> of a folder.</param>
    /// <param name="semitones">The shift of that folder.</param>
    internal static IDisposable Learn(string fingerprint, int semitones)
    {
        Learned[fingerprint] = semitones;
        return new Forget(fingerprint);
    }

    private sealed class Forget(string fingerprint) : IDisposable
    {
        public void Dispose() => Learned.TryRemove(fingerprint, out _);
    }

    // the value of a set line as the loader reads it: no comment, no quotes, forward slashes (Windows spelling), no case, no trailing slash
    private static string Normal(string? set) =>
        Comments.WithoutTrailing(set ?? string.Empty).Trim().Trim('"').Trim().Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

    private static bool IsPack(string name) => name.StartsWith("pack:", StringComparison.Ordinal);

    /// <summary>
    /// The fingerprint of a folder of wav files: the SHA-256 (hex) of the sorted lines <c>name:hash</c>, the name in lower case without extension,
    /// the hash as <c>sha256:&lt;hex&gt;</c>.
    /// </summary>
    /// <param name="files">The name and the hash of every wav of the folder.</param>
    public static string Fingerprint(IEnumerable<(string Name, string Hash)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        string text = string.Join('\n', files.Select(f => f.Name.ToLowerInvariant() + ":" + f.Hash).Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// The semitones the sound of a set is from its note names in the table of <paramref name="version"/> (0 for a set that is named right, or whose shift
    /// holds only from a later version): the one rule for a <c>pack:</c> value (any spelling the loader reads: case, backslashes), a folder copy of such a set
    /// (known by its content) and a sequencer channel.
    /// </summary>
    /// <param name="set">The value of the block's set line, or a folder.</param>
    /// <param name="version">The version whose table is read (<see cref="TableVersion"/>); never a default, so a new version cannot move an old song.</param>
    /// <param name="fingerprint">Gives the <see cref="Fingerprint"/> of the folder when the set is a project folder (not called for a pack or when it is null).</param>
    public static int ShiftOf(string? set, int version, Func<string>? fingerprint = null)
    {
        string name = Normal(set);
        if (Shifts.TryGetValue(name, out (int Semitones, int From) shift)) return shift.From <= version ? shift.Semitones : 0;
        if (IsPack(name) || fingerprint is null) return 0;
        string print = fingerprint();
        if (Prints.TryGetValue(print, out (int Semitones, int From) copy)) return copy.From <= version ? copy.Semitones : 0;
        return Learned.GetValueOrDefault(print);
    }

    /// <summary>
    /// The version whose table of shifts a tuning word reads in a block of <paramref name="blockVersion"/>: 0 (no shift) for <see cref="Legacy"/> and for a block
    /// before <see cref="ExactSince"/> that says nothing; ample 3 for <see cref="Legacy030"/>; else the block's version (at least <see cref="ExactSince"/>
    /// when <see cref="Exact"/> is written).
    /// </summary>
    /// <param name="written">The value of the tuning line or channel key as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static int TableVersion(string? written, int blockVersion)
    {
        string word = CleanSet(written);
        if (word.Length == 0) return blockVersion >= ExactSince ? blockVersion : 0;
        if (word.Equals(Legacy, StringComparison.OrdinalIgnoreCase)) return 0;
        if (word.Equals(Legacy030, StringComparison.OrdinalIgnoreCase)) return ExactSince;
        return Math.Max(ExactSince, blockVersion);
    }

    /// <summary>
    /// The table a sequencer channel reads: its own word decides (its sequence file is not migrated), so a channel without one keeps the names as written;
    /// <see cref="Exact"/> reads the table of the song's version.
    /// </summary>
    /// <param name="written">The channel's tuning key, or null.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static int ChannelTableVersion(string? written, int songVersion) => CleanSet(written).Length == 0 ? 0 : TableVersion(written, songVersion);

    /// <summary>
    /// Whether a set line may name a set shifted in ample 3 (the step from ample 2 asks this): one of those packs, or a folder of the project (a copy cannot
    /// be told from the text, only from its files).
    /// </summary>
    /// <param name="set">The value of the block's set line.</param>
    public static bool MayShift(string? set) => MayShift(set, ExactSince);

    /// <summary>Whether a set line may name a set that is shifted in the table of <paramref name="version"/> (a pack of that table, or a project folder).</summary>
    /// <param name="set">The value of the block's set line.</param>
    /// <param name="version">The version whose table counts.</param>
    public static bool MayShift(string? set, int version)
    {
        string name = Normal(set);
        return (Shifts.TryGetValue(name, out (int Semitones, int From) shift) && shift.From <= version)
            || (!IsPack(name) && name.Contains('/', StringComparison.Ordinal) && !name.EndsWith(".sfz", StringComparison.Ordinal));
    }

    /// <summary>The packs whose shift starts at <paramref name="version"/> (a step to that version may change their sound): for the migration and its notes.</summary>
    /// <param name="version">The version a step goes to.</param>
    public static IReadOnlyList<string> PacksShiftedFrom(int version) => [.. Shifts.Where(s => s.Value.From == version).Select(s => s.Key).Order(StringComparer.Ordinal)];

    private static string? SetOf(BlockNode block) => block.Parameters.LastOrDefault(p => p.Name == "set")?.Value;

    /// <summary>Whether a block plays the exact tuning: its own <c>tuning</c> line decides, else its version. Read from the block's own parameters.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsExact(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return IsExactWord(block.Parameters.LastOrDefault(p => p.Name == "tuning")?.Value, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether a tuning word (null or empty when not written) plays the exact tuning in a block of <paramref name="blockVersion"/>: the one reader of the word.</summary>
    /// <param name="written">The value of the tuning line or channel key as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool IsExactWord(string? written, int blockVersion) => TableVersion(written, blockVersion) >= ExactSince;

    /// <summary>Whether a tuning word is one this AMPLE knows (empty, <see cref="Exact"/> or <see cref="Legacy"/>, quotes and a comment ignored, case ignored).</summary>
    /// <param name="written">The value as written, or null.</param>
    public static bool IsKnownWord(string? written)
    {
        string word = CleanSet(written);
        return word.Length == 0 || word.Equals(Exact, StringComparison.OrdinalIgnoreCase) || word.Equals(Legacy, StringComparison.OrdinalIgnoreCase)
            || word.Equals(Legacy030, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The semitones to move the note names of the set of a block: <see cref="ShiftOf"/> when the block plays the exact tuning, else 0.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="folder">The set the block plays.</param>
    /// <param name="fingerprint">Gives the fingerprint of the folder (a copy of a pack in the project).</param>
    public static int RootShift(BlockNode block, int songVersion, string folder, Func<string>? fingerprint = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type)) return 0;
        int table = TableVersion(block.Parameters.LastOrDefault(p => p.Name == "tuning")?.Value, AmpleVersions.OfBlock(block, songVersion));
        return table >= ExactSince ? ShiftOf(folder, table, fingerprint) : 0;
    }

    /// <summary>Whether a block plays a project folder (not a pack) that may be a copy, and says no tuning: the one kind of block a host that knows the files can leave alone.</summary>
    /// <param name="block">The block.</param>
    public static bool FolderOnly(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? set = SetOf(block);
        return Types.Contains(block.Type) && !block.Parameters.Any(p => p.Name == "tuning") && MayShift(set) && !IsPack(Normal(set));
    }

    /// <summary>The step from ample 2 without facts: a block that may play a set with a shift and says no tuning gets the legacy word written.</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block) => KeepLegacy(block, null);

    /// <summary>
    /// The step from ample 2 with the facts of the song. A host that knows the project (<see cref="SongFacts.SetShift"/>) gets the word only where the set is shifted;
    /// without one every project folder gets it (the old reading is the same sound for a folder that is not a copy).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="facts">The facts of the song, or null.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts? facts)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "tuning")) return block;
        string? set = SetOf(block);
        bool write = facts?.SetShift is { } resolve ? resolve(set ?? string.Empty, ExactSince) != 0 : MayShift(set) && !(facts?.QuietFolders == true && FolderOnly(block));
        return write ? AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("tuning", Legacy, block.Line)]) : block;
    }

    /// <summary>
    /// The step from ample 3 (a sound choice): a block that may play a set whose shift starts at ample 4 (<see cref="PacksShiftedFrom"/>, or a project folder that
    /// may be a copy of one) and says no tuning gets <see cref="Legacy030"/>, which reads ample 3's table. A host that knows the files (<see cref="SongFacts.SetShift"/>)
    /// gets it only where the shift of ample 4 differs from ample 3's; without one a folder is left alone when the facts say so (<see cref="SongFacts.QuietFolders"/>).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="facts">The facts of the song, or null.</param>
    public static BlockNode KeepLegacy030(BlockNode block, SongFacts? facts)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "tuning")) return block;
        string? set = SetOf(block);
        string name = Normal(set);
        const int Next = ExactSince + 1;
        bool write = facts?.SetShift is { } resolve
            ? resolve(set ?? string.Empty, Next) != resolve(set ?? string.Empty, ExactSince)
            : PacksShiftedFrom(Next).Contains(name, StringComparer.Ordinal)
                || (!IsPack(name) && name.Contains('/', StringComparison.Ordinal) && !name.EndsWith(".sfz", StringComparison.Ordinal) && facts?.QuietFolders != true);
        return write ? AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("tuning", Legacy030, block.Line)]) : block;
    }

    /// <summary>The value of a set line without comment and quotes, as the loader is given it.</summary>
    /// <param name="set">The value as written.</param>
    public static string CleanSet(string? set) => Comments.WithoutTrailing(set ?? string.Empty).Trim().Trim('"').Trim();
}
