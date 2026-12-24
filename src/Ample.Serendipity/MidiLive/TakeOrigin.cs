using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// An instrument that Keep brought into a song: the next take on it goes into the same block, also when a person changed it since, for it is the instrument of that song now. It is kept with
/// the project and not in the song, so the song and its takes stay as they are.
/// </summary>
/// <param name="From">The song it came from.</param>
/// <param name="Block">Its name there.</param>
/// <param name="Into">The song it is in.</param>
/// <param name="Name">Its name here.</param>
/// <param name="Type">Its type.</param>
internal sealed record BroughtBlock(string From, string Block, string Into, string Name, string Type);

/// <summary>
/// The song a take was played in, as it was then: from here Keep brings the instrument that sounded into another song, with its settings, its curves, its effects and its place in the mix, and
/// without its clip. The song itself may be changed or closed since.
/// </summary>
/// <param name="Song">The full path of the song.</param>
/// <param name="Text">Its text.</param>
/// <param name="Parse">Reads a text the way its project does.</param>
internal sealed record TakeOrigin(string Song, string Text, Func<string, AmpleDocument> Parse)
{
    private static readonly BlockPasteChoices Choices = BlockPasteChoices.OtherSong with { Notes = false, SharedEffects = true };

    private AmpleDocument? document;
    private (string Into, string Block, BlockPasteResult Result)? last;

    /// <summary>Gets the name of the song for a sentence.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Song);

    /// <summary>Gets the song.</summary>
    public AmpleDocument Document => document ??= Parse(Text);

    /// <summary>Gets a block of the song, or null.</summary>
    /// <param name="block">Its name.</param>
    /// <returns>The block.</returns>
    public BlockNode? Find(string block) => Document.Blocks.FirstOrDefault(b => b.Name == block && !b.Skipped);

    /// <summary>What comes of a block in another song; nothing is written.</summary>
    /// <param name="into">The song that gets it.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="block">The instrument.</param>
    /// <returns>The paste, or why it cannot come along.</returns>
    public BlockPasteResult Bring(string into, SongEditContext context, string block)
    {
        if (last is { } made && made.Block == block && made.Into == into) return made.Result;
        BlockPasteResult result = Made(into, context, block);
        last = (into, block, result);
        return result;
    }

    /// <summary>What does not come along with a block, or changes: a line each.</summary>
    /// <param name="plan">The paste.</param>
    /// <param name="block">The instrument.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lines(BlockPastePlan plan, string block) =>
        [.. plan.Notes.Where(n => !(n.Kind == "link" && n.Block == block) && n.Kind is not ("name" or "tempo" or "meter")).Select(n => n.Text).Distinct()];

    private BlockPasteResult Made(string into, SongEditContext context, string block)
    {
        if (Find(block) is not { } node) return BlockPasteResult.Refuse($"{block} is not in {Name}.");
        SpecData spec = Document.Spec ?? context.Spec;
        bool plays = node.Type == "drums" || (BlockTemplates.Of(Document, node, spec) ?? spec.Templates.GetValueOrDefault(node.Type))?.Inputs.Any(i => i.Type == "midi") == true;
        if (!plays) return BlockPasteResult.Refuse($"{block} ({node.Type}) plays no clip.");
        SongEditResult ready = TakeHome.WithMaster(into, context);
        if (ready.Text is not { } text) return BlockPasteResult.Refuse(ready.Error);
        BlockPasteResult result = new BlockPasteWork(text, context, new BlockPasteSource(Document, [block]), BlockPasteSort.OtherSong, null).Plan(Choices);
        return result.Plan.Ok ? result : BlockPasteResult.Refuse($"{block} of {Name} cannot come along: {result.Plan.Error}");
    }
}
