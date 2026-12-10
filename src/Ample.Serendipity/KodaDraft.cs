using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A block a draft of Koda would add: its type, name and the blocks it reads from (the web's <c>addedBlocks</c>).</summary>
/// <param name="Type">The block type.</param>
/// <param name="Name">The name.</param>
/// <param name="From">The blocks it reads from.</param>
public sealed record KodaGhost(string Type, string Name, IReadOnlyList<string> From);

/// <summary>Where a ghost card is drawn on the board, and the block its dashed line comes from (or null).</summary>
/// <param name="Ghost">The ghost.</param>
/// <param name="X">The board x.</param>
/// <param name="Y">The board y.</param>
/// <param name="Anchor">The block it hangs on.</param>
public sealed record KodaGhostSpot(KodaGhost Ghost, double X, double Y, string? Anchor);

/// <summary>
/// The draft of Koda (R3 leftovers, the web's <c>lib/koda-draft.mjs</c> and <c>app/koda-ghosts.js</c>): which blocks it would add (ghosts on the board, drawn
/// dashed next to the block they read from), how many lines change (the inline bar of the source), and the choice bubble of a question with numbered options.
/// Pure: the board, the source and the bubble draw what this says.
/// </summary>
public static partial class KodaDraft
{
    /// <summary>The most ghosts shown.</summary>
    public const int MaxGhosts = 12;

    /// <summary>The most options of a choice.</summary>
    public const int MaxOptions = 6;

    /// <summary>The blocks the proposed song has that the song now does not, with what they read from.</summary>
    /// <param name="now">The song as it is.</param>
    /// <param name="proposed">The song as the draft makes it.</param>
    /// <returns>The ghosts (at most <see cref="MaxGhosts"/>).</returns>
    public static IReadOnlyList<KodaGhost> AddedBlocks(AmpleDocument? now, AmpleDocument proposed)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        HashSet<string> there = [.. (now?.Blocks ?? []).Select(b => b.Name)];
        return [.. proposed.Blocks.Where(b => !there.Contains(b.Name)).Take(MaxGhosts)
            .Select(b => new KodaGhost(b.Type, b.Name, [.. b.Froms.Select(f => f.Block).Distinct(StringComparer.Ordinal)]))];
    }

    /// <summary>
    /// Where each ghost goes: to the right of the first block it reads from that is on the board (stacked when several hang on one block), otherwise in a row to the
    /// right of everything.
    /// </summary>
    /// <param name="ghosts">The ghosts.</param>
    /// <param name="cards">The cards on the board (name and rectangle in board coordinates).</param>
    /// <param name="width">The width of a card.</param>
    /// <returns>The spots.</returns>
    public static IReadOnlyList<KodaGhostSpot> Spots(IReadOnlyList<KodaGhost> ghosts, IReadOnlyDictionary<string, System.Windows.Rect> cards, double width)
    {
        ArgumentNullException.ThrowIfNull(ghosts);
        ArgumentNullException.ThrowIfNull(cards);
        double right = cards.Count == 0 ? 0 : cards.Values.Max(r => r.Right);
        double top = cards.Count == 0 ? 0 : cards.Values.Min(r => r.Top);
        Dictionary<string, int> stacked = new(StringComparer.Ordinal);
        List<KodaGhostSpot> spots = [];
        int free = 0;
        foreach (KodaGhost ghost in ghosts)
        {
            string? anchor = ghost.From.FirstOrDefault(cards.ContainsKey);
            if (anchor is not null)
            {
                int n = stacked.GetValueOrDefault(anchor);
                stacked[anchor] = n + 1;
                System.Windows.Rect a = cards[anchor];
                spots.Add(new KodaGhostSpot(ghost, a.Right + 60, a.Top + (n * 80), anchor));
            }
            else
            {
                spots.Add(new KodaGhostSpot(ghost, right + 60 + (free * (width + 30)), top, null));
                free++;
            }
        }

        return spots;
    }

    /// <summary>
    /// A question of Koda with numbered options ("1. Slower", "2) Louder"): the text before the options and the options (2 to <see cref="MaxOptions"/>), or null
    /// when the answer is not such a question. Each option is plain text of at most 120 characters.
    /// </summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The question and the options, or null.</returns>
    public static (string Question, IReadOnlyList<string> Options)? Choices(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return null;
        string[] lines = answer.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<string> options = [];
        List<string> before = [];
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            Match m = SafeRegex.Match(Option(), line);
            if (m.Success && int.TryParse(m.Groups[1].Value, out int n) && n == options.Count + 1)
            {
                string text = m.Groups[2].Value.Trim().Trim('*').Trim();
                options.Add(text.Length > 120 ? text[..120] : text);
            }
            else if (options.Count == 0 && line.Length > 0)
            {
                before.Add(line);
            }
            else if (options.Count > 0 && line.Length > 0)
            {
                break;   // the options end where other text starts
            }
        }

        if (options.Count is < 2 or > MaxOptions) return null;
        string question = string.Join(' ', before);
        return question.Contains('?', StringComparison.Ordinal) ? (question, options) : null;
    }

    /// <summary>What the inline bar of the source says about a draft of this song.</summary>
    /// <param name="now">The text now.</param>
    /// <param name="proposed">The text of the draft.</param>
    /// <param name="ghosts">How many blocks it adds.</param>
    /// <returns>The sentence.</returns>
    public static string InlineSummary(string now, string proposed, int ghosts)
    {
        int lines = ChangedLines(now, proposed);
        string blocks = ghosts == 0 ? string.Empty : $", {Counted(ghosts, "new block")}";
        return $"Koda suggests {Counted(lines, "line")} changed{blocks}.";
    }

    // how many lines differ between two texts: the lines of each that the other does not have, counted with their repeats (an estimate, not a diff)
    private static int ChangedLines(string before, string after)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (string line in (before ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')) counts[line] = counts.GetValueOrDefault(line) + 1;
        foreach (string line in (after ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')) counts[line] = counts.GetValueOrDefault(line) - 1;
        int added = counts.Values.Where(c => c < 0).Sum(c => -c), removed = counts.Values.Where(c => c > 0).Sum();
        return Math.Max(added, removed);
    }

    private static string Counted(int n, string word) => n.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + word + (n == 1 ? string.Empty : "s");

    [GeneratedRegex(@"^(\d{1,2})[.)]\s+(.+)\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Option();
}
