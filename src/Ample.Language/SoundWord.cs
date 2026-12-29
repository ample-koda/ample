namespace Ample.Language;

/// <summary>
/// One reading of a block that changed with a version of the language, and the word that keeps the older one. The block's own line decides, else the version of its song. A rule of this
/// shape is written once here: what the migration adds, what a take is named after, what an editor leaves out of a new block.
/// </summary>
/// <param name="Parameter">The parameter that holds the word.</param>
/// <param name="New">The word for the new reading (the default).</param>
/// <param name="Legacy">The word that keeps the older one.</param>
/// <param name="From">The version from which a block that says nothing has the new reading.</param>
/// <param name="Types">The block types that take the parameter.</param>
/// <param name="Differs">Whether the two readings can sound different for this block (its own text decides; a rule that needs the song has <see cref="DiffersInSong"/>).</param>
public sealed record SoundWord(string Parameter, string New, string Legacy, int From, IReadOnlySet<string> Types, Func<BlockNode, bool> Differs)
{
    /// <summary>Gets whether the two readings differ for this block in this song; null when the block alone tells.</summary>
    public Func<BlockNode, SongFacts, bool>? DiffersInSong { get; init; }

    /// <summary>
    /// Gets a value indicating whether the reading changes the samples of the block itself, so a take is named after it where it differs. False for a reading that only changes how many bars
    /// a block has: the bars of the take say that.
    /// </summary>
    public bool NamesTheTake { get; init; } = true;

    /// <summary>Gets the words for other new readings next to <see cref="New"/>: a block has one only when it says so.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    /// <summary>Whether a line of a block is this word. It stays out of the identity of a take, so the word the migration writes into an old song changes no key.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True when it is.</returns>
    public bool IsLine(string type, string name) => name == Parameter && Types.Contains(type);

    /// <summary>Whether the block says the older reading. The build and live play read an older song through the steps, so they ask only this.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    public bool IsLegacy(BlockNode block) => Said(block) == Legacy;

    /// <summary>The word of the reading a block has, as the build reads it (through the steps): the older one, one of <see cref="Others"/>, else the default.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The word.</returns>
    public string Reads(BlockNode block)
    {
        string word = Said(block);
        return word == Legacy || Others.Contains(word) ? word : New;
    }

    /// <summary>Whether the block has the new reading: its own line decides, else its version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True for the new reading.</returns>
    public bool IsNew(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string word = Said(block);
        return word.Length > 0 ? word != Legacy : AmpleVersions.OfBlock(block, songVersion) >= From;
    }

    /// <summary>Whether a song may have such a block (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may be.</returns>
    public bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => Types.Any(type => line.Contains(type, StringComparison.Ordinal)));
    }

    /// <summary>The step from the version before, without the song: a block that may sound different gets the older word.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && Differs(block) ? With(block) : block;
    }

    /// <summary>The step from the version before: a block that sounds different in this song gets the older word.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The block, with the word when it needs it.</returns>
    public BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        return Types.Contains(block.Type) && Differs(block) && DiffersInSong?.Invoke(block, song) != false ? With(block) : block;
    }

    private BlockNode With(BlockNode block) => block.Parameters.Any(p => p.Name == Parameter)
        ? block
        : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);

    private string Said(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value ?? string.Empty).Trim().Trim('"').Trim();
    }
}

/// <summary>Every <see cref="SoundWord"/> of the language, for the places that treat them alike.</summary>
public static class SoundWords
{
    /// <summary>Gets the words, in the order they came.</summary>
    public static IReadOnlyList<SoundWord> All { get; } = [DelayTime.Word, OpenLength.Word, NoteSteps.Word, KeyInput.Word, StepGrid.Word, WidthControl.Word, LongNotes.Word,
        BowLoop.Word, HighNotes.Word, ToneLevel.Word, LastNotes.Word, FreePhase.Word, ClapRender.Word, SfzKeys.Word, PulseOffset.Word];

    /// <summary>Whether a line of a block is one of the words.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLine(string type, string name) => All.Any(w => w.IsLine(type, name));

    /// <summary>
    /// A block that got other values than its song wrote (a variant): the build had already carried the song to the current version, without a word for what the song did not have. The
    /// words the new values need are added here, so the variant sounds as it does once it is written into the song.
    /// </summary>
    /// <param name="block">The block with its new values.</param>
    /// <param name="writtenFor">The version its song is written for.</param>
    /// <returns>The block, with the older words it needs.</returns>
    public static BlockNode Keep(BlockNode block, int writtenFor) =>
        All.Where(w => writtenFor < w.From).Aggregate(block, (b, w) => w.KeepLegacy(b));

    /// <summary>The new readings that are heard in a block: what its take is named after, next to its parameters. An older song, which says the older words, keeps the names of its takes.</summary>
    /// <param name="block">The block, as the build reads it.</param>
    /// <returns>The parameter and the word of each.</returns>
    public static IEnumerable<(string Parameter, string Word)> InTake(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return All.Where(w => w.NamesTheTake && w.Types.Contains(block.Type) && !w.IsLegacy(block) && w.Differs(block)).Select(w => (w.Parameter, w.Reads(block)));
    }
}
