namespace Ample.Audio.Engine;

/// <summary>What a block reads and writes between blocks: 16-bit samples or 32-bit float.</summary>
public enum TakeFormat
{
    /// <summary>16-bit PCM: a float take is rounded to the nearest step on the way in, and a value above full scale is cut.</summary>
    Pcm16,

    /// <summary>32-bit float, 1.0 is full scale; nothing is rounded or cut.</summary>
    FloatingPoint,
}

/// <summary>The take mode of a song, from its composition line (<c>ProjectInfo</c>).</summary>
public enum FloatMode
{
    /// <summary>Every take is 16-bit (nothing written before ample 3, or <c>takes 16</c>).</summary>
    None,

    /// <summary>The four float blocks of ample 2 (mixer, bus, volume, synth with sections): <c>takes float</c>, or <c>takes float ample-legacy-v0.2.2</c> in ample 3.</summary>
    Legacy,

    /// <summary>Every block that has a float path keeps float (ample 3 without <c>takes 16</c>).</summary>
    All,
}

/// <summary>
/// The one table of the take format of every block type: what a block reads, what it writes, and whether it has a float path at all. A block without
/// a float path reads float takes rounded to 16 bits and writes 16 bits, so a float chain that passes it loses its precision there (lint AMP1153).
/// <c>web/lib/take-precision.mjs</c> holds the same table; <c>TakePrecisionTests</c> and <c>take-precision.test.mjs</c> compare both with the block types of the spec.
/// A step 3 to 7 of plan/float-ample4 gives a block a float path by changing its entry here (and in the twin), nothing else decides.
/// </summary>
public static class TakePrecision
{
    /// <summary>One block type.</summary>
    /// <param name="Reads">What the block reads from its inputs.</param>
    /// <param name="Writes">What the block writes as its take.</param>
    /// <param name="NeedsSections">Whether the float take is made only when the block has sections (the synth of ample 2).</param>
    /// <param name="InLegacy">Whether the block is one of the four of <see cref="FloatMode.Legacy"/>.</param>
    /// <param name="AllIgnoresSections">Whether ample 3 (<see cref="FloatMode.All"/>) makes the float take also without sections (the synth).</param>
    public sealed record Entry(TakeFormat Reads, TakeFormat Writes, bool NeedsSections = false, bool InLegacy = false, bool AllIgnoresSections = false)
    {
        /// <summary>Gets a value indicating whether the block has a float path.</summary>
        public bool HasFloatPath => Writes == TakeFormat.FloatingPoint;
    }

    private static readonly Entry Sixteen = new(TakeFormat.Pcm16, TakeFormat.Pcm16);
    private static readonly Entry FloatBlock = new(TakeFormat.FloatingPoint, TakeFormat.FloatingPoint, InLegacy: true);
    private static readonly Entry FloatAmple4 = new(TakeFormat.FloatingPoint, TakeFormat.FloatingPoint);

    /// <summary>The block types with a float path from ample 3 on (not in the legacy four).</summary>
    private static readonly string[] FloatFromFour = ["cut", "join", "reverse", "fade", "crossfade", "send", "splitter", "silence", "shift", "trim"];

    /// <summary>The instruments with a float output stage in ample 3 (<see cref="InstrumentFloat"/>; the synth is the entry with sections below).</summary>
    private static readonly string[] FloatInstruments = ["mda-dx10", "opl", "mda-epiano", "mda-piano", "modal", "physical", "import-audio", "import-amplet"];

    /// <summary>
    /// The block types that read and write 16 bits, and why (plan/float-ample4): blocks that only carry notes, curves or text (they make no audio take),
    /// models that arrive as 16-bit files from their service (ace-music, ai-voice, voice-clone, choir), meter (it reads, it makes no sound), and the
    /// containers (group, macro, variants) whose inner blocks have their own entries. The types with a float path are in the lists below and not here.
    /// </summary>
    private static readonly string[] SixteenBit =
    [
        "ace-music", "ai-voice", "arpeggiator", "choir", "chord",
        "curve",
        "fire", "follow", "group", "lyrics",
        "map", "marbles", "meter", "midi-clip",
        "midi-humanize", "mood-scene",
        "quantize", "scorer",
        "strum", "transpose", "variants", "voice-clone",
    ];

    /// <summary>The effects whose 2.0 (sections) path computes in double and writes a float take in ample 3 (no bridge); the 1.x path of these types stays as the table says.</summary>
    internal static readonly string[] SectionFloat = [];

    /// <summary>The effects with a float path of their own for every form of the block (no sections needed).</summary>
    internal static readonly string[] FloatNative =
    [
        "duck", "pan", "rewind", "normalize", "tape", "deesser", "gate", "limiter",
        "compressor", "eq", "bitcrusher", "distortion", "denoise", "filter", "peq", "delay",
        "flanger", "phaser", "chorus", "convolution",
        "granular",
        "galactic",
        "mda-leslie",
        "talkbox", "vocoder",
        "delay-llama",
        "autotune",
        "pitch", "stretch",
        "reverb",
        "width", "tremolo", "ringmod", "mda-loudness", "chop",
        "mda-subsynth",
        "sampler", "drums", "drum-voice", "bass", "piano", "guitar", "gm", "midi", "midi-render", "sequencer", "tracker",
        "miauw", "speech", "click", "ambience", "basskit", "orbitkick", "master", "scratch", "plugin-instrument", "plugin-effect",
        "macro", "region-merge",
    ];

    internal static readonly string[] SectionNative = ["delay", "eq", "chorus", "reverb", "width"];

    private static readonly Dictionary<string, Entry> Table = Build();

    private static Dictionary<string, Entry> Build()
    {
        Dictionary<string, Entry> table = new(StringComparer.Ordinal);
        foreach (string type in SixteenBit) table[type] = Sixteen;
        foreach (string type in FloatFromFour) table[type] = FloatAmple4;
        foreach (string type in FloatInstruments) table[type] = FloatAmple4;
        table["mixer"] = FloatBlock;
        table["bus"] = FloatBlock;
        table["volume"] = FloatBlock;
        table["synth"] = new Entry(TakeFormat.Pcm16, TakeFormat.FloatingPoint, NeedsSections: true, InLegacy: true, AllIgnoresSections: true);
        foreach (string type in FloatNative) table[type] = FloatAmple4;
        foreach (string type in SectionFloat) table[type] = new Entry(TakeFormat.FloatingPoint, TakeFormat.FloatingPoint, NeedsSections: true);
        return table;
    }

    /// <summary>Whether a block keeps a float take in its song: its type is float in the song mode and its own <c>takes</c> word does not say 16.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The mode of the song.</param>
    /// <returns>True when the block writes a float take.</returns>
    public static bool MakesFloat(Ample.Language.BlockNode block, FloatMode song) =>
        Makes(block.Type, block.Sections.Count > 0, BlockMode(song, block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value));

    /// <summary>Gets every block type of the table.</summary>
    public static IReadOnlyCollection<string> Types => Table.Keys;

    /// <summary>Gets the entry of a block type, or null for a type the table does not know (a plugin or a component the build resolves to another type).</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The entry, or null.</returns>
    public static Entry? Of(string type) => Table.GetValueOrDefault(type);

    /// <summary>Whether a block gives a float take in a song of the given mode: the one answer every renderer, twin and plan asks.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="sections">Whether the block has sections.</param>
    /// <param name="mode">The take mode of the song.</param>
    /// <returns>True for a float take.</returns>
    public static bool Makes(string type, bool sections, FloatMode mode)
    {
        if (mode == FloatMode.None || !Table.TryGetValue(type, out Entry? entry)) return false;
        if (mode == FloatMode.Legacy && !entry.InLegacy) return false;
        return entry.HasFloatPath && (!entry.NeedsSections || sections || (mode == FloatMode.All && entry.AllIgnoresSections));
    }

    /// <summary>
    /// The effects that in ample 3 (before <see cref="Ample.Language.AmpleVersions.FloatByTypeFrom"/>) make a float take only from a float input; from ample 4
    /// they are float by type. A filter is one of them only when it moves (<see cref="AudioEffects.FilterMoves"/>): a plain filter is float by type in v0.3.0 already.
    /// </summary>
    internal static readonly string[] FloatByInput = ["eq", "bitcrusher", "filter", "deesser", "width", "duck"];

    /// <summary>
    /// Whether a block type may keep the input guard of v0.3.0 in a song of this version: float only after a float take (a filter: see
    /// <see cref="NeedsFloatInput(Ample.Language.BlockNode, int)"/>).
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <param name="ampleVersion">The AMPLE version of the song.</param>
    /// <returns>True when the take is float only after a float input.</returns>
    public static bool NeedsFloatInput(string type, int ampleVersion) =>
        ampleVersion < Ample.Language.AmpleVersions.FloatByTypeFrom && Array.IndexOf(FloatByInput, type) >= 0;

    /// <summary>
    /// Whether Build makes this block's take float only after a float input (v0.3.0): the type is one of <see cref="FloatByInput"/>, it has no sections, and a filter moves.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="ampleVersion">The AMPLE version of the song.</param>
    /// <returns>True when a 16-bit input gives a 16-bit take.</returns>
    public static bool NeedsFloatInput(Ample.Language.BlockNode block, int ampleVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        // the block's own takes ample-legacy-v0.3.0 keeps the rule of ample 3 in a later song (AmpleVersions.FloatRuleVersion)
        if (block.Sections.Count > 0 || !NeedsFloatInput(block.Type, Ample.Language.AmpleVersions.FloatRuleVersion(block, ampleVersion))) return false;
        return block.Type != "filter" || Ample.Language.FilterVersions.IsTwo(block)
            || AudioEffects.FilterMoves(name => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty);
    }

    /// <summary>
    /// <see cref="Makes"/> for a block whose input is known: in a song below <see cref="Ample.Language.AmpleVersions.FloatByTypeFrom"/> the types of
    /// <see cref="FloatByInput"/> are float only after a float input, as v0.3.0 made them; otherwise float by type.
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <param name="sections">Whether the block has sections.</param>
    /// <param name="mode">The take mode of the block.</param>
    /// <param name="inputFloat">Whether the input is a float take.</param>
    /// <param name="ampleVersion">The AMPLE version of the song.</param>
    /// <returns>True for a float take.</returns>
    public static bool MakesFrom(string type, bool sections, FloatMode mode, bool inputFloat, int ampleVersion) =>
        Makes(type, sections, mode) && (inputFloat || !NeedsFloatInput(type, ampleVersion));

    /// <summary>The mode of one block: its own <c>takes 16</c> or <c>takes float</c> (ample 3) replaces the mode of the song for that block only.</summary>
    /// <param name="song">The take mode of the song.</param>
    /// <param name="blockTakes">The takes word of the block, or null.</param>
    /// <returns>The mode for the block.</returns>
    public static FloatMode BlockMode(FloatMode song, string? blockTakes) =>
        blockTakes?.Trim().Trim('"') switch { "16" => FloatMode.None, "float" => FloatMode.All, _ => song };

    /// <summary>The mode of a song from the two flags of its composition line.</summary>
    /// <param name="floatTakes">The song keeps float takes (<c>takes float</c>, or ample 3 without <c>takes 16</c>).</param>
    /// <param name="floatAll">Every block with a float path keeps float (ample 3 without <c>takes 16</c> and without the legacy word).</param>
    /// <returns>The mode.</returns>
    public static FloatMode ModeOf(bool floatTakes, bool floatAll) => floatAll ? FloatMode.All : floatTakes ? FloatMode.Legacy : FloatMode.None;

    /// <summary>
    /// The first block of a chain that reads float but has no float path: the place where a float chain rounds to 16 bit (lint AMP1153). Null when the chain is
    /// float all the way or has no float block before it.
    /// </summary>
    /// <param name="chain">The block types in the order the sound passes them.</param>
    /// <param name="mode">The take mode of the song.</param>
    /// <returns>The type that rounds, or null.</returns>
    public static string? FirstRounding(IEnumerable<string> chain, FloatMode mode)
    {
        ArgumentNullException.ThrowIfNull(chain);
        bool floating = false;
        foreach (string type in chain)
        {
            bool makes = Makes(type, true, mode);
            if (floating && !makes && Table.TryGetValue(type, out Entry? entry) && entry.Reads == TakeFormat.Pcm16) return type;
            floating = makes;
        }

        return null;
    }
}
