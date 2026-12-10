using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The chain edits of the Playlist (plan/playlist-view PV05, plan/native-studio-gaps.md L1): an effect in after a block, out of the chain (what read it reads what it read),
/// one step up or down, and a placement for a block that has none. Each is one change of the text; the language's own edits do the work where they exist
/// (<see cref="Edits.InsertEffectAfter"/>, <see cref="Edits.BypassEffect"/>, <see cref="Edits.SetParts"/>). Switching an effect off is the board's power switch.
/// </summary>
public static class PlaylistChainEdits
{
    /// <summary>Gives the effect types that can go into a chain: templates with an audio input and an audio output that are not a bus, a master or a group.</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>The types, sorted.</returns>
    public static IReadOnlyList<string> EffectTypes(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. spec.Templates.Values
            .Where(t => !t.Component && PlaylistModel.KindOf(t.Id, t) == PlaylistKind.Chain && t.Id is not ("group" or "variants")
                && t.Inputs.Any(p => p.Type == "audio" && p.Name != "key") && t.Outputs.Any(p => p.Type == "audio"))
            .Select(t => t.Id).Order(StringComparer.Ordinal)];
    }

    /// <summary>Puts a new effect after a block: the effect reads it, and what read it reads the effect.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="after">The block the effect goes after.</param>
    /// <param name="type">The effect type.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) Insert(string text, SpecData spec, string after, string type)
    {
        string? next = Edits.InsertEffectAfter(text, spec, after, type, after + "-" + type, [], out string? error);
        return (next, next is null ? error ?? "The effect could not be put in." : null);
    }

    /// <summary>Takes an effect out of its chain: what read it reads what it read, and the block goes.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="block">The effect.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) Remove(string text, SpecData spec, string block)
    {
        string? next = Edits.BypassEffect(text, spec, block, out string? error);
        return (next, next is null ? error ?? "The effect could not be taken out." : null);
    }

    /// <summary>
    /// Moves a step of a chain one place towards the source (up) or towards the bus (down): it swaps places with its neighbour, rewriting three <c>from</c> lines in place
    /// (the neighbour's parameters, names and comments stay). Only two plain steps swap: a merge, a step with a second main input or the source refuses.
    /// </summary>
    /// <param name="doc">The song as parsed from <paramref name="text"/>.</param>
    /// <param name="text">The song text.</param>
    /// <param name="line">The line of the block.</param>
    /// <param name="block">The block.</param>
    /// <param name="up">True to move it towards the source.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) Move(AmpleDocument doc, string text, PlaylistLine line, string block, bool up)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(line);
        int i = line.Chain.IndexOf(block);
        if (i < 0) return (null, $"{block} is not a step of the chain of {line.Name}.");
        int j = up ? i - 1 : i + 1;
        if (j < 0 || j >= line.Chain.Count) return (null, up ? $"{block} is the first step of its chain." : $"{block} is the last step of its chain.");
        (string first, string second) = up ? (line.Chain[j], block) : (block, line.Chain[j]);   // first feeds second; afterwards second feeds first
        return Swap(doc, text, first, second);
    }

    // first -> second becomes second -> first: second reads what first read, first reads second, and what read second reads first
    private static (string? Text, string? Error) Swap(AmpleDocument doc, string text, string first, string second)
    {
        BlockNode? a = doc.Blocks.FirstOrDefault(b => b.Name == first), b = doc.Blocks.FirstOrDefault(x => x.Name == second);
        if (a is null || b is null) return (null, "The blocks were not found.");
        if (a.Type is "bus" or "mixer" or "send" or "join" || b.Type is "bus" or "mixer" or "send" or "join") return (null, "A bus is not moved inside a chain.");
        List<FromLine> aIns = [.. MainIns(a)], bIns = [.. MainIns(b)];
        if (aIns.Count != 1 || bIns.Count != 1 || bIns[0].Block != first) return (null, $"{first} and {second} are not two plain steps of one chain.");
        FromLine intoA = aIns[0], intoB = bIns[0];
        List<(BlockNode Reader, FromLine From)> readersOfB = [.. doc.Blocks.SelectMany(x => x.Froms.Where(f => f.Block == second && !f.Disabled).Select(f => (x, f)))];
        if (readersOfB.Count == 0) return (null, $"Nothing reads {second}.");
        // Z49: a step that feeds something besides the next step (a sidechain key, a tap into another line) would make that branch hear another signal,
        // and readers of different outputs of the second step would all get one; such a swap is refused, the person decides where the branch goes
        string[] alsoA = [.. doc.Blocks.SelectMany(x => x.Froms.Where(f => f.Block == first && !f.Disabled && !(x.Name == second && f == intoB)).Select(_ => x.Name)).Distinct()];
        if (alsoA.Length > 0) return (null, $"{first} also feeds {string.Join(", ", alsoA)}: moving it would change what they hear. Move that branch first.");
        if (readersOfB.Select(r => r.From.Output).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            return (null, $"{second} gives more than one output to the blocks after it: moving {first} past it is ambiguous.");
        }

        string outB = readersOfB[0].From.RawOutput;
        List<TextEdit> edits =
        [
            Rewrite(doc, intoB, intoA.RawBlock, intoA.RawOutput),   // second reads what first read
            Rewrite(doc, intoA, b.RawName.Length > 0 ? b.RawName : second, outB),   // first reads second
        ];
        string outA = intoB.RawOutput;
        foreach ((_, FromLine f) in readersOfB) edits.Add(Rewrite(doc, f, a.RawName.Length > 0 ? a.RawName : first, outA));   // what read second reads first
        return (Edits.Apply(text, edits), null);
    }

    private static IEnumerable<FromLine> MainIns(BlockNode block) => block.Froms.Where(f => !f.Disabled && f.Input != "key" && !f.Input.StartsWith('~'));

    // a from line with another source, written in place: what follows the arrow stays
    private static TextEdit Rewrite(AmpleDocument doc, FromLine f, string rawBlock, string rawOutput)
    {
        string raw = doc.Lines[f.Line].TrimEnd('\r');
        int from = raw.IndexOf("from", StringComparison.Ordinal);
        int arrow = raw.IndexOf("->", from, StringComparison.Ordinal);
        string rewritten = raw[..(from + 4)] + " " + rawBlock + "." + rawOutput + " " + raw[arrow..];
        return new TextEdit(f.Line + 1, 1, f.Line + 1, raw.Length + 1, rewritten);
    }

    /// <summary>Gives a block that has no placement one: it then plays only in these bars (the clip can be dragged from then on).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="length">The bars.</param>
    /// <returns>The new text, or why not.</returns>
    public static (string? Text, string? Error) Place(AmpleDocument doc, string text, string block, int at, int length)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"There is no block named \"{block}\".");
        if (node.Parts.Count > 0) return (null, $"{block} already has a placement.");
        if (at < 1 || length < 1 || (long)at + length - 1 > TimelineEdits.MaxBar) return (null, $"A placement starts at bar 1 or later and ends by bar {TimelineEdits.MaxBar}.");
        EditResult r = Edits.SetParts(doc, block, [new Part(at, length, string.Empty)]);
        return r.Ok ? (Edits.Apply(text, r.Edits), null) : (null, r.Error);
    }
}
