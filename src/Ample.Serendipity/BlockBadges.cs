using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The badge of a block card: how serious it is, the text of its hint, and how many errors and warnings the block has.</summary>
/// <param name="Severity">The worst severity of the messages behind it (the Error List's).</param>
/// <param name="Text">The hint: the counts ("2 errors"), then the codes and the messages, as the Error List says them, one per line.</param>
/// <param name="Errors">The errors of the Error List on the lines of the block.</param>
/// <param name="Warnings">The warnings of the Error List on the lines of the block.</param>
public sealed record BlockBadge(Severity Severity, string Text, int Errors = 0, int Warnings = 0)
{
    /// <summary>Gets the count the card says: "2 errors", "1 warning", "1 error, 3 warnings"; empty when the block has neither.</summary>
    public string Summary =>
        Errors == 0 && Warnings == 0 ? string.Empty
        : Warnings == 0 ? Count(Errors, "error")
        : Errors == 0 ? Count(Warnings, "warning")
        : Count(Errors, "error") + ", " + Count(Warnings, "warning");

    /// <summary>Gets the messages alone, one per line, without the counts (what a group card's hint repeats).</summary>
    public string Messages { get; init; } = string.Empty;

    private static string Count(int n, string word) => n.ToString(CultureInfo.InvariantCulture) + " " + word + (n == 1 ? string.Empty : "s");
}

/// <summary>
/// The badge of a block card. A card gets one when the Error List has an error or a warning on the lines of its block (from its header line to its closing
/// brace), or when its sound goes nowhere. The badge of a block that is not heard follows the severity of the messages the Error List has for it (remark Z17):
/// the unused-output lint L001 is information by default, so a card with only that shows a blue "i" and not the amber mark of a warning.
/// A message is the block's by its line (<see cref="Owner"/>), never by the name in its text.
/// </summary>
public static class BlockBadges
{
    /// <summary>The hint when the Error List has no message for the block (the lints are switched off or ignored).</summary>
    public const string NotHeard = "not connected: it is not heard";

    // the marks of one to nine problems
    private static readonly string[] Digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];

    // the messages that say a block is not heard: its output is used by no block, it never reaches the master
    private static readonly HashSet<string> NotHeardCodes = new(StringComparer.Ordinal) { "L001", "L007" };

    /// <summary>The badges of the blocks with an error or a warning, and of the blocks that are not heard. Made once per check, never while drawing.</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="diagnostics">The messages the Error List shows for the song.</param>
    /// <param name="unconnected">The blocks whose sound goes nowhere.</param>
    public static IReadOnlyDictionary<string, BlockBadge> For(IReadOnlyList<BlockNode> blocks, IReadOnlyList<Diagnostic> diagnostics, IEnumerable<string> unconnected)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(unconnected);
        HashSet<string> unheard = new(unconnected, StringComparer.Ordinal);
        BlockNode[] byLine = [.. blocks.OrderBy(b => b.Line)];
        Dictionary<BlockNode, List<Diagnostic>> said = new(ReferenceEqualityComparer.Instance);
        foreach (Diagnostic d in diagnostics)
        {
            if (Owner(byLine, d.Line) is not { } block) continue;
            bool counts = d.Severity is Severity.Error or Severity.Warning;
            bool notHeard = NotHeardCodes.Contains(d.Code) && d.Line == block.Line + 1 && unheard.Contains(block.Name);
            if (!counts && !notHeard) continue;
            if (!said.TryGetValue(block, out List<Diagnostic>? list)) said[block] = list = [];
            list.Add(d);
        }

        Dictionary<string, BlockBadge> badges = new(StringComparer.Ordinal);
        foreach (BlockNode block in byLine)
        {
            if (said.TryGetValue(block, out List<Diagnostic>? list))
            {
                int errors = list.Count(d => d.Severity == Severity.Error), warnings = list.Count(d => d.Severity == Severity.Warning);
                string messages = string.Join("\n", list.OrderBy(d => d.Severity).ThenBy(d => d.Line).Select(d => $"{d.Code}: {d.Message}"));
                BlockBadge badge = new(list.Min(d => d.Severity), messages, errors, warnings) { Messages = messages };
                badges[block.Name] = badge.Summary.Length == 0 ? badge : badge with { Text = badge.Summary + "\n" + messages };
            }
            else if (unheard.Contains(block.Name))
            {
                badges[block.Name] = new BlockBadge(Severity.Info, NotHeard) { Messages = NotHeard };
            }
        }

        foreach (string name in unheard)
        {
            badges.TryAdd(name, new BlockBadge(Severity.Info, NotHeard) { Messages = NotHeard });   // a card without a block of the song (none today): the plain hint
        }

        return badges;
    }

    /// <summary>The most lines the hint of a group card holds; past it the last line is an ellipsis.</summary>
    public const int GroupHintLines = 12;

    /// <summary>
    /// The badge of a closed group card: the errors and warnings of its blocks added up, the worst severity of their badges, and a hint that names the
    /// blocks with their counts ("s: 1 error"), then their messages, at most <see cref="GroupHintLines"/> lines. Null when no block of the group has a badge.
    /// Made with the badges, once per check.
    /// </summary>
    /// <param name="members">The blocks of the group, in their order on the card.</param>
    /// <param name="badges">The badges of the blocks.</param>
    public static BlockBadge? ForGroup(IEnumerable<string> members, IReadOnlyDictionary<string, BlockBadge> badges)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(badges);
        List<(string Name, BlockBadge Badge)> said = [];
        foreach (string m in members)
        {
            if (badges.TryGetValue(m, out BlockBadge? b)) said.Add((m, b));
        }

        if (said.Count == 0) return null;
        int errors = said.Sum(e => e.Badge.Errors), warnings = said.Sum(e => e.Badge.Warnings);
        bool counted = errors + warnings > 0;
        List<string> names = [], messages = [];
        foreach ((string name, BlockBadge b) in said)
        {
            if (counted && b.Summary.Length == 0) continue;   // with errors or warnings in the group, a block that is only not heard is left out
            names.Add(name + ": " + (b.Summary.Length > 0 ? b.Summary : b.Messages));
            if (b.Summary.Length > 0) messages.Add(b.Messages);
        }

        BlockBadge group = new(said.Min(e => e.Badge.Severity), string.Empty, errors, warnings);
        List<string> lines = [.. (counted ? [group.Summary] : Array.Empty<string>()), .. names, .. messages.SelectMany(m => m.Split('\n'))];
        if (lines.Count > GroupHintLines) lines = [.. lines.Take(GroupHintLines - 1), "…"];
        return group with { Text = string.Join("\n", lines), Messages = string.Join("\n", messages) };
    }

    /// <summary>
    /// The block a message belongs to: the last block whose header is on or above the message's line, when the line is not past its closing brace
    /// (a block that is not closed runs to the next header). A message between two blocks, or above the first, belongs to none.
    /// </summary>
    /// <param name="byLine">The blocks of the song, ordered by their header line.</param>
    /// <param name="line">The 1-based line of the message (as the Error List shows it).</param>
    /// <returns>The block, or null.</returns>
    public static BlockNode? Owner(IReadOnlyList<BlockNode> byLine, int line)
    {
        ArgumentNullException.ThrowIfNull(byLine);
        int at = line - 1;   // a block's lines are 0-based, a message's 1-based
        int lo = 0, hi = byLine.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (byLine[mid].Line <= at)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (found < 0) return null;
        BlockNode block = byLine[found];
        return block.CloseLine < 0 || at <= block.CloseLine ? block : null;
    }

    /// <summary>The mark on the badge: the number of errors, else of warnings ("9+" above nine), else "i" for information.</summary>
    /// <param name="badge">The badge.</param>
    public static string Mark(BlockBadge badge)
    {
        ArgumentNullException.ThrowIfNull(badge);
        int n = badge.Errors > 0 ? badge.Errors : badge.Warnings;
        if (n > 9) return "9+";
        if (n > 0) return Digits[n];   // no text made while drawing
        return badge.Severity is Severity.Error or Severity.Warning ? "!" : "i";
    }
}
