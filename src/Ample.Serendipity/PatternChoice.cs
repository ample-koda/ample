using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Which pattern PAT plays (issues 13, 62): the block that is chosen, else the one that was chosen last, else the first with a pattern in the song, so a new Beat plays at once. And how many bars its
/// pattern has. Pure; the web has the same in <c>web/lib/pattern-choice.mjs</c>, the shared cases are spec-tests/nectar/pattern-choice.json.
/// </summary>
public static class PatternChoice
{
    /// <summary>What PAT plays: the text of a draft of the song, the block in it, and the bars that go round.</summary>
    /// <param name="Block">The block.</param>
    /// <param name="Text">The text its sound is made from: the song, with that pattern alone in a sequencer.</param>
    /// <param name="Bars">The bars of the pattern.</param>
    /// <param name="Pattern">The name of the pattern of a sequencer, else empty.</param>
    public sealed record Draft(string Block, string Text, int Bars, string Pattern);

    /// <summary>Whether a block has a pattern.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for drums, a guitar and a sequencer that are on.</returns>
    public static bool Has(BlockNode? block) => block is { Type: "drums" or "guitar" or "sequencer", Skipped: false }
        && block.Parameters.LastOrDefault(p => p.Name == "enabled")?.Value.Trim().Trim('"') != "off";

    /// <summary>The block PAT plays, or null when the song has none.</summary>
    /// <param name="blocks">The blocks in the order of the song.</param>
    /// <param name="chosen">The block that is chosen, or null.</param>
    /// <param name="last">The block with a pattern that was chosen last, or null.</param>
    /// <returns>Its name.</returns>
    public static string? Block(IEnumerable<BlockNode> blocks, string? chosen, string? last)
    {
        List<BlockNode> able = [.. blocks.Where(Has)];
        string? Named(string? name) => able.FirstOrDefault(b => b.Name == name)?.Name;
        return Named(chosen) ?? Named(last) ?? able.FirstOrDefault(b => b.Type != "guitar")?.Name ?? able.FirstOrDefault()?.Name;
    }

    /// <summary>The bars of the pattern of a block of steps: a drum pattern is one bar; a strum has as many as it writes, separated by | or spaces.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bars.</returns>
    public static int Bars(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "guitar") return 1;
        string strum = block.Parameters.LastOrDefault(p => p.Name == "strum")?.Value.Trim().Trim('"') ?? string.Empty;
        return Math.Max(1, strum.Split([' ', '|', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>
    /// The <c>song</c> line that plays one pattern of a drums or guitar block and no other; null when the block plays that pattern already: it has no song line and the plain pattern is the open one.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="shown">The pattern that is open; <c>pattern</c> or null is the plain one.</param>
    /// <param name="bars">Its bars.</param>
    /// <returns>The value of the line.</returns>
    public static string? Song(BlockNode block, string? shown, int bars)
    {
        ArgumentNullException.ThrowIfNull(block);
        string name = shown ?? DrumPatternSet.Main;
        bool ordered = block.Parameters.LastOrDefault(p => p.Name == "song")?.Value.Trim().Trim('"').Trim().Length > 0;
        return !ordered && name == DrumPatternSet.Main ? null : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\"{name}{(bars > 1 ? "*" + bars : string.Empty)}\"");
    }

    /// <summary>What has to be made to hear the pattern of a block alone.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="sequence">The text of the sequence of a sequencer block (kept in the song or in its file), else null.</param>
    /// <param name="shown">The pattern that is open in the rack or the sequencer, or null for the first.</param>
    /// <param name="bars">The bars that pattern has, when the rack says so; null to count them here.</param>
    /// <returns>The draft, or why there is none.</returns>
    public static (Draft? Made, string? Why) Of(string text, Func<string, AmpleDocument> parse, string block, string? sequence, string? shown, int? bars = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        if (parse(text).Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"There is no block {block} any more.");
        if (node.Type != "sequencer")
        {
            int length = Math.Max(1, bars ?? Bars(node));
            if (Song(node, shown, length) is not { } song) return (new Draft(block, text, length, string.Empty), null);
            (string? made, string? error) = Edits.WithParameters(parse(text), text, block, [("song", song)], parse);
            return made is null ? (null, error) : (new Draft(block, made, length, shown == DrumPatternSet.Main ? string.Empty : shown!), null);
        }

        SequenceFile seq = SequenceFile.Parse(sequence ?? string.Empty);
        if (seq.Patterns.Count == 0) return (null, $"{block} has no pattern yet: make one in the rack.");
        SeqPattern pattern = seq.Patterns.FirstOrDefault(p => p.Name == shown) ?? seq.Patterns[0];
        SongEditResult alone = SequenceEdits.IsolatePattern(sequence!, pattern.Name);
        if (!alone.Ok) return (null, alone.Error);
        SongEditResult draft = EmbeddedSequence.Read(text, node.Line) is null ? EmbeddedSequence.Embed(text, parse, block, alone.Text!) : EmbeddedSequence.Write(text, parse, block, alone.Text!);
        return draft.Ok ? (new Draft(block, draft.Text!, pattern.Bars, pattern.Name), null) : (null, draft.Error);
    }
}
