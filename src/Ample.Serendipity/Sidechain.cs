using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sidechain of a block with a key input (a compressor), as the web's chooser (web/app/panels.js sidechainRow, spec <c>sidechain</c>; plan/native-studio-gaps.md F2):
/// the blocks whose sound can drive it, the one that does now, and the edit that writes the connection to the key input or takes it away.
/// </summary>
public static class Sidechain
{
    /// <summary>The name of the input that takes the key.</summary>
    public const string KeyInput = "key";

    /// <summary>True when a template has an audio key input.</summary>
    /// <param name="template">The template of the block.</param>
    public static bool Has(TemplateSpec? template) =>
        template?.Inputs.Any(i => i.Name == KeyInput && i.Type == "audio") == true;

    /// <summary>The block that drives the key now, or null.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block with the key input.</param>
    public static string? Current(AmpleDocument document, string block) =>
        document?.Blocks.FirstOrDefault(b => b.Name == block)?.Froms.LastOrDefault(f => f.Input == KeyInput)?.Block;

    /// <summary>The blocks that can drive the key: every other block (not skipped) with an audio output, with that output, in the order of the song.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block with the key input.</param>
    public static IReadOnlyList<(string Block, string Output)> Candidates(AmpleDocument document, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<(string, string)> found = [];
        foreach (BlockNode node in document.Blocks)
        {
            if (node.Name == block || node.Skipped) continue;
            if (ComponentTemplates.For(document, node, spec) is not { } template) continue;
            if (template.Outputs.FirstOrDefault(o => o.Type == "audio") is { } output) found.Add((node.Name, output.Name));
        }

        return found;
    }

    /// <summary>
    /// The song text with the key driven by another block, or by none (null); the old connection goes only when the new one is accepted (one change that Undo takes back).
    /// </summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block with the key input.</param>
    /// <param name="from">The block that drives it, or null for none.</param>
    /// <param name="parse">Parses a song text.</param>
    public static (string? Text, string? Error) Choose(AmpleDocument document, SpecData spec, string text, string block, string? from, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(parse);
        string? current = Current(document, block);
        if (current == from) return (text, null);
        string next = text;
        AmpleDocument model = document;
        if (current is not null)
        {
            EditResult off = Edits.Disconnect(model, block, KeyInput);
            if (!off.Ok) return (null, off.Error);
            next = Edits.Apply(next, off.Edits);
            model = parse(next);
        }

        if (from is null) return (next, null);
        if (Candidates(model, spec, block).FirstOrDefault(c => c.Block == from) is not { Block: not null } source)
        {
            return (null, $"{from} has no sound that can drive {block}.");
        }

        EditResult on = Edits.Connect(model, spec, source.Block, source.Output, block, KeyInput);
        return on.Ok ? (Edits.Apply(next, on.Edits), null) : (null, on.Error);
    }
}
