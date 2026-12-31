namespace Ample.Language;

/// <summary>
/// Where the sounds that go into a block lie. Up to ample 3 the build laid every sound that goes into a <c>send</c> on its first frame and began the block at bar 1, so an
/// instrument that begins at bar 5 was heard from bar 1 behind it. From ample 4 on (<c>input-place song</c>, the default) the block begins at the bar of its earliest sound and each sound
/// lies on its own bar from there.
/// A <c>crossfade</c> follows the same rule for its a and b, and a <c>vocoder</c> begins with its carrier.
/// A key (<see cref="Keys"/>) was laid on the first frame of the block too, and is read at the bars of the song from ample 4 on;
/// <c>input-place ample-legacy-v0.3.2</c> keeps the older way for one block. A block with a placement has always read an instrument in its own bars
/// (<c>BuildEngine.InputShift</c>), and a mixer, a bus and the master have always placed them. The browser hears it from the server (<c>placesSounds</c> of a block of the
/// document) and follows it in <c>web/lib/range-take.mjs</c>.
/// </summary>
public static class InputPlaces
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "input-place";

    /// <summary>The word for sounds on their own bars of the song (the default from ample 4 on).</summary>
    public const string Song = "song";

    /// <summary>The word that lays every sound on the first frame, as ample 3 did.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing places its sounds.</summary>
    public const int SongFrom = 4;

    /// <summary>
    /// The sounds that a block listens to beside what it plays or works on, by block type: a key, the voice of a talkbox, the inputs of a module. Not those of a <c>join</c> (one after
    /// the other on purpose) and not the scratch sound of a rewind (a sample, not a sound of the song).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Keys = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["compressor"] = ["key"],
        ["gate"] = ["key"],
        ["limiter"] = ["key"],
        ["plugin-effect"] = ["key"],
        ["synth"] = ["key"],
        ["talkbox"] = ["modulator"],
        ["vocoder"] = ["modulator"],
        ["modal"] = ["blow-in", "strike-in", "fm-in"],
        ["macro"] = ["engine-in", "fm-in", "harmonics-in", "timbre-in", "morph-in", "trigger-in", "level-in"],
    };

    /// <summary>The sounds of a block that has no <c>in</c>, by block type: without a placement it begins with the earliest of them. The voice of a vocoder is a key (<see cref="Keys"/>).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Sums = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["send"] = ["in1", "in2", "in3", "in4"],
        ["crossfade"] = ["a", "b"],
        ["vocoder"] = ["carrier"],
    };

    /// <summary>The blocks that follow the rule: the one list.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(Keys.Keys.Concat(Sums.Keys), StringComparer.Ordinal);

    /// <summary>The rule. The bars that a sound is moved are in the plan of the take, so no take is named after the word.</summary>
    public static readonly SoundWord Word = new(
        Parameter, Song, Legacy, SongFrom, Types, block => block.Type == "send" ? block.Parts.Count == 0 : block.Froms.Any(f => IsKey(block, f) || IsSound(block, f)))
    {
        NamesTheTake = false,
        DiffersInSong = (block, song) => Moves(block, song.Blocks),
    };

    /// <summary>Whether a wire brings a sound that the block listens to beside its own (<see cref="Keys"/>).</summary>
    /// <param name="block">The block the wire goes into.</param>
    /// <param name="from">The wire.</param>
    /// <returns>True for one that is on.</returns>
    public static bool IsKey(BlockNode block, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(from);
        return !from.Disabled && Keys.TryGetValue(block.Type, out IReadOnlyList<string>? inputs) && inputs.Contains(from.Input);
    }

    /// <summary>
    /// Whether this rule says where a sound lies in a block; no: it lies where it did in every version.
    /// The rule is for the sounds of a send, a crossfade or a vocoder without a placement, for a key of a block
    /// without one, and for a key on the time of the song (behind a mixer or a bus) of a block that is placed itself. Any other key of a placed block was read at its bars already.
    /// </summary>
    /// <param name="block">The block the wire goes into.</param>
    /// <param name="from">The wire.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="songVersion">The version the blocks are in.</param>
    /// <returns>True when the sound is read at its own bars of the song by this rule.</returns>
    public static bool PlacesInput(BlockNode block, FromLine from, IReadOnlyList<BlockNode> blocks, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(from);
        return Types.Contains(block.Type) && Word.IsNew(block, songVersion) && InRule(block, from, blocks);
    }

    // the wires that the rule is about, whatever the block says
    private static bool InRule(BlockNode block, FromLine from, IReadOnlyList<BlockNode> blocks)
    {
        if (Sums.ContainsKey(block.Type) && block.Parts.Count == 0) return IsSound(block, from) || IsKey(block, from);
        if (!IsKey(block, from) && !(block.Type != "send" && IsSound(block, from))) return false;
        return block.Parts.Count == 0
            || (!EffectWindow.IsArranged(block, blocks, []) && blocks.FirstOrDefault(b => b.Name == from.Block) is { } key && OnSongTime(key, blocks));
    }

    // whether a sound is on the time of the song: behind a mixer or a bus, and not cut to bars of its own on the way (EffectWindow)
    private static bool OnSongTime(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (BlockNode? at = block; at is not null && seen.Add(at.Name);)
        {
            if (EffectWindow.IsTimeline(at)) return true;
            if (EffectWindow.Of(at, blocks, SongFrom) is not null) return false;
            FromLine? input = at.Froms.FirstOrDefault(f => !f.Disabled && f.Input is "in" or "render_in");
            at = blocks.FirstOrDefault(b => b.Name == input?.Block);
        }

        return false;
    }

    // the bar where the first frame of a block's take lies
    private static int Starts(BlockNode block, IReadOnlyList<BlockNode> blocks, int songVersion) =>
        OnSongTime(block, blocks) ? 1 : BlockOrigin.Of(block, blocks, songVersion);

    /// <summary>Whether a block has no main sound and puts its sounds on their own bars: a send, a crossfade or a vocoder without a placement.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version the blocks are in (<see cref="AmpleVersions.Of(AmpleDocument)"/>).</param>
    /// <returns>True when it does; false for a block with a placement and for a type that has no such rule.</returns>
    public static bool Places(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Sums.ContainsKey(block.Type) && block.Parts.Count == 0 && Word.IsNew(block, songVersion);
    }

    /// <summary>Whether a block begins at the bar of the earliest of its sounds.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version the blocks are in.</param>
    /// <returns>True when it does.</returns>
    internal static bool BeginsWithEarliest(BlockNode block, int songVersion) => Places(block, songVersion);

    /// <summary>Whether a wire brings one of the sounds that lie on their own bars; a control that steers a level does not say where the block begins.</summary>
    /// <param name="block">The block the wire goes into.</param>
    /// <param name="from">The wire.</param>
    /// <returns>True for a sound that is on.</returns>
    public static bool IsSound(BlockNode block, FromLine from) => !from.Disabled && Sums.TryGetValue(block.Type, out IReadOnlyList<string>? inputs) && inputs.Contains(from.Input);

    // Whether a sound of the block begins at another bar than the block, in the older reading or in the new one: only then is there a difference to hear. Both, because a send above it may
    // keep the older one: it begins at bar 1 then, and a key that comes from it lies there.
    private static bool Moves(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        // a gate or a limiter without sections did not hear its key at all in ample 3 (KeyInput); one with sections did
        if (KeyInput.Word.Types.Contains(block.Type) && KeyInput.Word.IsLegacy(block)) return false;
        int was = Starts(block, blocks, SongFrom - 1), now = Sums.ContainsKey(block.Type) ? was : Starts(block, blocks, SongFrom);
        return block.Froms.Any(f => InRule(block, f, blocks) && blocks.FirstOrDefault(b => b.Name == f.Block) is { } sound
            && (Starts(sound, blocks, SongFrom - 1) != was || Starts(sound, blocks, SongFrom) != now));
    }
}
