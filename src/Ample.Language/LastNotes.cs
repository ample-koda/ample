namespace Ample.Language;

/// <summary>
/// The last notes of a song whose master has its tail. Up to ample 3 an instrument had no sound after the last bar of its notes, so a song that ends on a held chord stopped dead on the bar
/// line, also with <c>tail on</c>. From ample 4 on an instrument that plays to the end of the song sounds on into the tail with its release (<c>last-notes ring</c> of the master, the
/// default); <c>last-notes ample-legacy-v0.3.2</c> keeps the stop. How many bars that takes is worked out in the engine. The browser has no twin: it plays one block over the bars it is given.
/// </summary>
public static class LastNotes
{
    /// <summary>The parameter of the master.</summary>
    public const string Parameter = "last-notes";

    /// <summary>The word for notes that sound on (the default from ample 4 on).</summary>
    public const string Ring = "ring";

    /// <summary>The word that keeps the stop of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a master that says nothing lets the last notes sound on.</summary>
    public const int RingsFrom = 4;

    /// <summary>The time an instrument gets for its release, in seconds.</summary>
    public const double Seconds = 6;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Ring, Legacy, RingsFrom, new HashSet<string>(StringComparer.Ordinal) { "master" }, HasTail)
    {
        DiffersInSong = (_, song) => song.Blocks.Any(b => MayRing(b, song.Blocks)),
        NamesTheTake = false,
    };

    // what plays the notes it is given and nothing after them (a drum pattern, a sequence or a module would go on with its own bars)
    private static readonly HashSet<string> Instruments = new(StringComparer.Ordinal)
    {
        "bass", "delay-llama", "drum-voice", "gm", "guitar", "macro", "mda-dx10", "mda-epiano", "mda-piano", "miauw", "midi-render", "modal", "opl", "physical", "piano",
        "plugin-instrument", "sampler", "synth",
    };

    /// <summary>Whether a block can sound on after its notes: an instrument without a placement or a length of its own, whose readers can all take a longer sound.</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>True when it can.</returns>
    public static bool MayRing(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        return !block.Skipped && Instruments.Contains(block.Type) && EchoRing.HasNoLength(block)
            && block.Froms.FirstOrDefault(f => !f.Disabled)?.Input == "notes" && EchoRing.MayGrow(block, blocks, []);
    }

    /// <summary>Whether a block of this song sounds on when it plays to the end: the master has its tail and the new reading.</summary>
    /// <param name="block">The block.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it does.</returns>
    public static bool Rings(BlockNode block, IReadOnlyList<BlockNode> blocks, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        return Instruments.Contains(block.Type) && blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped) is { } master
            && HasTail(master) && Word.IsNew(master, songVersion) && MayRing(block, blocks);
    }

    private static bool HasTail(BlockNode master)
    {
        string? Text(string name) => master.Parameters.FirstOrDefault(p => p.Name == name)?.Value is { } value
            ? Comments.WithoutTrailing(value).Trim().Trim('"') : null;
        return (Text("tail") ?? "on") == "on" && string.IsNullOrEmpty(Text("slice_from")) && string.IsNullOrEmpty(Text("slice_to"));
    }
}
