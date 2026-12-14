namespace Ample.Language;

/// <summary>
/// The pitch of a sample set that names its notes an octave off the sound (one rule for the build, Pulse and the migration). <c>tuning exact</c> (ample 3) reads
/// the note names of such a set as the pitch that sounds (growlybass: a2.wav is A1, so it is the root A1); <c>tuning ample-legacy-v0.2.2</c> reads the names as
/// written, as ample 1 and 2 did (the set sounds one octave low). A block that says nothing plays the reading of its version.
/// </summary>
public static class SetTuning
{
    /// <summary>The word of the exact tuning (the default from ample 3 on).</summary>
    public const string Exact = "exact";

    /// <summary>The word of the reading of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a block without a tuning line plays <see cref="Exact"/>.</summary>
    public const int ExactSince = 3;

    /// <summary>The block types the tuning belongs to (the ones that play a pitched <c>set</c>).</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "bass", "piano", "guitar" };

    /// <summary>
    /// The sets whose names are off the sound, with the semitones the sound is from the name (measured, issue 2484: growlybass, black-and-blue-basses,
    /// black-and-green-guitars 12 under their names; osiris-piano/upright 12 above, PackPitchAuditTests). The other packs are named right.
    /// </summary>
    private static readonly Dictionary<string, int> Shifts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["pack:free/growlybass/sustain"] = -12,
        ["pack:free/black-and-blue-basses/babyblue"] = -12,
        ["pack:free/black-and-blue-basses/darkblack"] = -12,
        ["pack:free/black-and-green-guitars/green-electric"] = -12,
        ["pack:free/osiris-piano/upright"] = 12,
    };

    /// <summary>
    /// The same sets as a copy in a project folder, known by their content: the SHA-256 of the sorted lines <c>name:sha256:&lt;hash of the wav&gt;</c> of the set
    /// (<see cref="Fingerprint"/>). A folder with one wav changed, added or left out is not one of them.
    /// </summary>
    private static readonly Dictionary<string, int> Prints = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["ccce50d96dea7da254125232ccf0b3842d6106900eb821312e8be0f9a74113d4"] = -12,   // growlybass/sustain
        ["713efacd75a2611b97f907a3861faf18ec8c35025a5cb170d88c9802eb2c9266"] = -12,   // black-and-blue-basses/babyblue
        ["ce5ff7056b672115408df7cd0fe50b23b00819f63fd1d5eae539a6c1b66f602b"] = -12,   // black-and-blue-basses/darkblack
        ["babe0721f6b5a1f627afcff7b592a7d668359cb33b1fd2223047e35e31eeb586"] = -12,   // black-and-green-guitars/green-electric
        ["f2e07fa6bde583355ea7d152ee71eb91b7f9d1f7ecf02a578d2c208b135ba0e4"] = 12,    // osiris-piano/upright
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
    /// The semitones the sound of a set is from its note names (0 for a set that is named right): the one rule for a <c>pack:</c> value (any spelling the loader
    /// reads: case, backslashes), a folder copy of such a set (known by its content) and a sequencer channel.
    /// </summary>
    /// <param name="set">The value of the block's set line, or a folder.</param>
    /// <param name="fingerprint">Gives the <see cref="Fingerprint"/> of the folder when the set is a project folder (not called for a pack or when it is null).</param>
    public static int ShiftOf(string? set, Func<string>? fingerprint = null)
    {
        string name = Normal(set);
        if (Shifts.TryGetValue(name, out int shift)) return shift;
        if (IsPack(name) || fingerprint is null) return 0;
        string print = fingerprint();
        return Prints.TryGetValue(print, out int copy) ? copy : Learned.GetValueOrDefault(print);
    }

    /// <summary>Whether a set line may name a shifted set: one of the packs, or a folder of the project (a copy cannot be told from the text, only from its files).</summary>
    /// <param name="set">The value of the block's set line.</param>
    public static bool MayShift(string? set)
    {
        string name = Normal(set);
        return Shifts.ContainsKey(name) || (!IsPack(name) && name.Contains('/', StringComparison.Ordinal) && !name.EndsWith(".sfz", StringComparison.Ordinal));
    }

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
    public static bool IsExactWord(string? written, int blockVersion)
    {
        string word = CleanSet(written);
        return word.Length > 0 ? !word.Equals(Legacy, StringComparison.OrdinalIgnoreCase) : blockVersion >= ExactSince;
    }

    /// <summary>Whether a tuning word is one this AMPLE knows (empty, <see cref="Exact"/> or <see cref="Legacy"/>, quotes and a comment ignored, case ignored).</summary>
    /// <param name="written">The value as written, or null.</param>
    public static bool IsKnownWord(string? written)
    {
        string word = CleanSet(written);
        return word.Length == 0 || word.Equals(Exact, StringComparison.OrdinalIgnoreCase) || word.Equals(Legacy, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The semitones to move the note names of the set of a block: <see cref="ShiftOf"/> when the block plays the exact tuning, else 0.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <param name="folder">The set the block plays.</param>
    /// <param name="fingerprint">Gives the fingerprint of the folder (a copy of a pack in the project).</param>
    public static int RootShift(BlockNode block, int songVersion, string folder, Func<string>? fingerprint = null) =>
        Types.Contains(block.Type) && IsExact(block, songVersion) ? ShiftOf(folder, fingerprint) : 0;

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
        bool write = facts?.SetShift is { } resolve ? resolve(set ?? string.Empty) != 0 : MayShift(set) && !(facts?.QuietFolders == true && FolderOnly(block));
        return write ? AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("tuning", Legacy, block.Line)]) : block;
    }

    /// <summary>The value of a set line without comment and quotes, as the loader is given it.</summary>
    /// <param name="set">The value as written.</param>
    public static string CleanSet(string? set) => Comments.WithoutTrailing(set ?? string.Empty).Trim().Trim('"').Trim();
}
