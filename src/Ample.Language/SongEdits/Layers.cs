namespace Ample.Language;

/// <summary>A layer: a second instrument that plays the notes of another one, beside it in the mix.</summary>
public static class Layers
{
    /// <summary>Adds an instrument that reads the notes of a block, plays in the same bars and goes to the mixer.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block whose notes it plays.</param>
    /// <param name="type">The type of the new block.</param>
    /// <returns>The result; the new block is chosen.</returns>
    public static SongEditResult Add(string text, SongEditContext context, string block, string type)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"There is no block {block}.");
        FromLine[] notes = [.. Notes(node)];
        if (notes.Length == 0) return SongEditResult.Refuse($"{block} plays no notes of a clip.");
        if (!PlaysNotes(steps.Spec, type)) return SongEditResult.Refuse($"A {type} plays no notes.");
        string name = LineEdits.FreshName(steps.Doc, block + "-" + type);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, type, name, null, starter: true));
        if (node.Parts.Count > 0) steps.Do(d => Edits.SetParts(d, name, node.Parts));
        foreach (FromLine cable in notes) steps.Do(d => Edits.Connect(d, steps.Spec, cable.Block, cable.RawOutput, name, cable.RawInput));
        SongEditResult result = steps.Result(new SongSelection("block", [name], 0));
        if (!result.Ok) return result;
        SongEditResult routed = RouteEdits.Auto(result.Text!, context, name, optional: true);
        return result with { Text = routed.Text ?? result.Text, Summary = $"{name} plays the notes of {block} too. {routed.Summary}".TrimEnd() };
    }

    /// <summary>Whether a block reads the notes of a clip, so a layer can read them as well.</summary>
    /// <param name="node">The block.</param>
    /// <returns>True when it does.</returns>
    public static bool HasNotes(BlockNode node) => Notes(node).Any();

    /// <summary>Whether blocks of a type play notes and make a sound.</summary>
    /// <param name="spec">The language data.</param>
    /// <param name="type">The type.</param>
    /// <returns>True when they do.</returns>
    public static bool PlaysNotes(SpecData spec, string type)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Templates.TryGetValue(type, out TemplateSpec? kind) && kind.Inputs.Any(i => i.Name == "notes") && kind.Outputs.Any(o => o.Type == "audio");
    }

    private static IEnumerable<FromLine> Notes(BlockNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Froms.Where(f => !f.Disabled && f.Input == "notes");
    }
}
