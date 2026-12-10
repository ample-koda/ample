using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The badge of a block card: how serious it is and the text of its hint.</summary>
/// <param name="Severity">The severity of the message behind it (the Error List's).</param>
/// <param name="Text">The hint: the codes and the messages, as the Error List says them.</param>
public sealed record BlockBadge(Severity Severity, string Text);

/// <summary>
/// The badge of a block whose sound goes nowhere follows the severity of the messages the Error List has for it (remark Z17): the unused-output lint L001
/// is information by default, so a card with only that shows a blue "i" and not the amber "!" of a warning; "never reaches the master" (L007) is a warning.
/// A message is the block's when it is on the block's header line (matched by the line, never by the name in its text).
/// </summary>
public static class BlockBadges
{
    /// <summary>The hint when the Error List has no message for the block (the lints are switched off or ignored).</summary>
    public const string NotHeard = "not connected: it is not heard";

    // the messages that say a block is not heard: its output is used by no block, it never reaches the master
    private static readonly HashSet<string> NotHeardCodes = new(StringComparer.Ordinal) { "L001", "L007" };

    /// <summary>The badges of the blocks that are not heard.</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="diagnostics">The messages the Error List shows for the song.</param>
    /// <param name="unconnected">The blocks whose sound goes nowhere.</param>
    public static IReadOnlyDictionary<string, BlockBadge> For(IReadOnlyList<BlockNode> blocks, IReadOnlyList<Diagnostic> diagnostics, IEnumerable<string> unconnected)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(unconnected);
        Dictionary<string, BlockBadge> badges = new(StringComparer.Ordinal);
        foreach (string name in unconnected)
        {
            BlockNode? block = blocks.FirstOrDefault(b => b.Name == name);
            // a block's line is 0-based, a message's 1-based
            List<Diagnostic> said = block is null ? [] : [.. diagnostics.Where(d => NotHeardCodes.Contains(d.Code) && d.Line == block.Line + 1)];
            badges[name] = said.Count == 0
                ? new BlockBadge(Severity.Info, NotHeard)
                : new BlockBadge(said.Min(d => d.Severity), string.Join("  ·  ", said.OrderBy(d => d.Severity).Select(d => $"{d.Code}: {d.Message}")));
        }

        return badges;
    }

    /// <summary>The mark on the badge: "i" for information, "!" for a warning or an error.</summary>
    /// <param name="severity">The severity.</param>
    public static string Mark(Severity severity) => severity is Severity.Error or Severity.Warning ? "!" : "i";
}
