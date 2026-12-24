namespace Ample.Language;

/// <summary>What was copied: a song as it was then, and the blocks that were chosen in it.</summary>
/// <param name="Document">The song, or text from outside read as a song.</param>
/// <param name="Blocks">The chosen blocks.</param>
public sealed record BlockPasteSource(AmpleDocument Document, IReadOnlyList<string> Blocks)
{
    /// <summary>Gets where the blocks were on the board; a block that is not here has the place of its layout line.</summary>
    public IReadOnlyDictionary<string, (double X, double Y)> Places { get; init; } = new Dictionary<string, (double X, double Y)>();

    /// <summary>Gets the song as it was right after the blocks were cut from it, or null for a copy. Pasted there, the cut gives the song back as it was before.</summary>
    public string? AfterCut { get; init; }

    /// <summary>
    /// Gets what the project says about a path, by the path and whether it is a folder of samples; set for text from outside only (<see cref="BlockPasteOutside"/>), whose rules then hold.
    /// </summary>
    public Func<string, bool, BlockFileState>? Files { get; init; }
}

/// <summary>What goes along with the chosen blocks.</summary>
public sealed record BlockPasteChoices
{
    /// <summary>Gets the choices for a paste in the song of the copy: the copy stays connected to what was not copied and gets an input of its own in the
    /// mixer; an effect without its instrument gets none.</summary>
    public static BlockPasteChoices SameSong { get; } = new() { Stays = true, Lane = true };

    /// <summary>Gets the choices for a paste in another song: what the blocks need to sound the same.</summary>
    public static BlockPasteChoices OtherSong { get; } = new() { Notes = true, Controls = true, Effects = true, Sends = true, Lane = true };

    /// <summary>Gets a value indicating whether the target is the song of the copy: a link to a block that is not copied stays.</summary>
    public bool Stays { get; init; }

    /// <summary>Gets a value indicating whether the notes come along.</summary>
    public bool Notes { get; init; }

    /// <summary>Gets a value indicating whether the curves and controls come along.</summary>
    public bool Controls { get; init; }

    /// <summary>Gets a value indicating whether the effects that nothing else uses come along.</summary>
    public bool Effects { get; init; }

    /// <summary>Gets a value indicating whether effects that other blocks use too come along with the others, up to the first mixer or shared bus: the sound as it was heard.</summary>
    public bool SharedEffects { get; init; }

    /// <summary>Gets a value indicating whether the sends come along.</summary>
    public bool Sends { get; init; }

    /// <summary>Gets a value indicating whether the copy is connected to a mixer, with the level and the place it had.</summary>
    public bool Lane { get; init; }

    /// <summary>Gets the needs that are chosen one by one, by block: these go before the choice of their kind.</summary>
    public IReadOnlyDictionary<string, bool> Blocks { get; init; } = new Dictionary<string, bool>();

    /// <summary>Gets the blocks that take the new sound when they come from an older version and can choose (<see cref="BlockPastePlan.SoundChoices"/>); the others keep their sound.</summary>
    public IReadOnlySet<string> NewSound { get; init; } = new HashSet<string>();

    /// <summary>Gets the bar where the first part comes, or null for the bars it has.</summary>
    public int? At { get; init; }

    /// <summary>Whether a need comes along.</summary>
    /// <param name="need">The need.</param>
    /// <returns>True when it does.</returns>
    public bool Takes(BlockNeed need)
    {
        ArgumentNullException.ThrowIfNull(need);
        if (Blocks.TryGetValue(need.Block, out bool chosen)) return chosen;
        return need.Kind switch
        {
            BlockNeedKind.Voice => !Stays,   // a kit without its voices is another kit
            BlockNeedKind.Notes => Notes,
            BlockNeedKind.Control => Controls,
            BlockNeedKind.Effect => Effects && (need.Own || SharedEffects),
            BlockNeedKind.Send => Sends && (need.Own || SharedEffects),
            _ => false,
        };
    }
}

/// <summary>Something that a paste changes or leaves behind, said with the paste.</summary>
/// <param name="Kind">link, value, effect, lane, send, master, name, tempo, meter, version, file, state or type.</param>
/// <param name="Block">The block it is about, as it is called in the copy; empty for the whole paste.</param>
/// <param name="Text">What it is, in one sentence.</param>
public sealed record BlockPasteNote(string Kind, string Block, string Text);

/// <summary>What a paste gives: the whole new text, or why there is none.</summary>
/// <param name="Text">The song with the blocks, or null.</param>
/// <param name="Error">Why nothing is pasted, or null.</param>
/// <param name="Names">Each pasted block: its name in the copy and its new name, in the order of the copy.</param>
/// <param name="Notes">What changes or stays behind.</param>
public sealed record BlockPastePlan(string? Text, string? Error, IReadOnlyList<(string From, string To)> Names, IReadOnlyList<BlockPasteNote> Notes)
{
    /// <summary>Gets the pasted blocks, as they are called in the copy, that would sound different in the version of this song and can keep their sound or take the new one.</summary>
    public IReadOnlyList<string> SoundChoices { get; init; } = [];

    /// <summary>Gets the code that a text from outside brings: helpers, components and modules. It is shown to the person before it is written.</summary>
    public IReadOnlyList<string> Code { get; init; } = [];

    /// <summary>Gets a value indicating whether there is something to write.</summary>
    public bool Ok => Text is not null;
}
