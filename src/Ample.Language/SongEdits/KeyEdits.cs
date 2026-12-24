namespace Ample.Language;

/// <summary>The sidechain of a block with a key input (a compressor): the block whose sound drives it, the ones that can, and the edit that chooses one or none.</summary>
public static class KeyEdits
{
    /// <summary>The name of the input that takes the key.</summary>
    public const string KeyInput = "key";

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("key.set", (text, op, ctx) => Set(text, ctx, op.Text("block"), op.TextOrNull("from"))),
    ];

    /// <summary>Whether a block has an audio key input.</summary>
    /// <param name="template">The template of the block.</param>
    /// <returns>True when it has.</returns>
    public static bool Has(TemplateSpec? template) => template?.Inputs.Any(i => i.Name == KeyInput && i.Type == "audio") == true;

    /// <summary>The block that drives the key now.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block with the key input.</param>
    /// <returns>The block, or null.</returns>
    public static string? Current(AmpleDocument document, string block) =>
        document?.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.LastOrDefault(f => f.Input == KeyInput)?.Block;

    /// <summary>The blocks that can drive the key: every other block that is not skipped and gives sound, with that output, in the order of the song.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block with the key input.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<(string Block, string Output)> Candidates(AmpleDocument document, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<(string, string)> found = [];
        foreach (BlockNode node in document.Blocks)
        {
            if (node.Name == block || node.Skipped || BlockTemplates.Of(document, node, spec) is not { } template) continue;
            if (EffectBlocks.AudioOut(template) is { } output) found.Add((node.Name, output.Name));
        }

        return found;
    }

    /// <summary>Lets another block drive the key, or none. The old cable goes only when the new one is accepted.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block with the key input.</param>
    /// <param name="from">The block that drives it, or null for none.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Set(string text, SongEditContext context, string block, string? from)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.All(b => b.Name != block)) return SongEditResult.Refuse($"There is no block named \"{block}\".");
        string? current = Current(steps.Doc, block);
        if (current == from) return SongEditResult.Of(text);
        if (current is not null) steps.Do(d => Edits.Disconnect(d, block, KeyInput));
        if (from is null || steps.Error is not null) return steps.Result();
        (string Block, string Output) source = Candidates(steps.Doc, steps.Spec, block).FirstOrDefault(c => c.Block == from);
        if (source.Block is null) return SongEditResult.Refuse($"{from} has no sound that can drive {block}.");
        steps.Do(d => Edits.Connect(d, steps.Spec, source.Block, source.Output, block, KeyInput));
        return steps.Result();
    }
}
