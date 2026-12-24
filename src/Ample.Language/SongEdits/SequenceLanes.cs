using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The lanes of a sequencer block (plan I1): the <c>lanes</c> parameter says which channels each extra output of the block carries (<c>lane1=kick lane2=hat+open</c>).
/// The text of an edit is the value of that parameter, with or without its quotes. <c>all</c> stands for every channel (kept as the word when other edits go through); an
/// edit of one lane writes only that lane out as names.
/// </summary>
public static partial class SequenceLanes
{
    /// <summary>The most lanes a block has.</summary>
    public const int Count = 8;

    private const string NoLane = "There is no such lane: a block has lanes 1 to 8.";

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("lanes.toggle", (text, op, _) => Toggle(text, op.Texts("channels"), op.Whole("lane"), op.Text("channel"))),
        new("lanes.remove", (text, op, _) => Without(text, op.Text("channel"))),
        new("lanes.rename", (text, op, _) => Renamed(text, op.Text("channel"), op.Text("to"))),
    ];

    /// <summary>Reads the lanes; <c>all</c> becomes the names of the channels.</summary>
    /// <param name="text">The parameter value (with or without quotes).</param>
    /// <param name="channels">The channel names of the sequence.</param>
    /// <returns>The channels of each lane (1 to <see cref="Count"/>).</returns>
    public static Dictionary<int, List<string>> Parse(string? text, IReadOnlyList<string> channels)
    {
        Dictionary<int, List<string>> lanes = [];
        foreach (string part in (text ?? string.Empty).Trim().Trim('"').Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            Match m = LanePart().Match(part);
            bool number = int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int lane);
            if (!m.Success || !number || lane < 1 || lane > Count) continue;
            List<string> names = [.. m.Groups[2].Value.Split('+', StringSplitOptions.RemoveEmptyEntries)];
            lanes[lane] = names.Contains("all", StringComparer.Ordinal) ? [.. channels] : names;
        }

        return lanes;
    }

    /// <summary>Reads the lanes as written: <c>all</c> stays the word (a channel added later is still in that lane).</summary>
    /// <param name="text">The parameter value.</param>
    /// <returns>The lanes.</returns>
    public static Dictionary<int, List<string>> ParseRaw(string? text) => Parse(text, ["all"]);

    /// <summary>Switches a channel in or out of one lane: only that lane is written out as names, the others keep what the value says.</summary>
    /// <param name="text">The parameter value now.</param>
    /// <param name="channels">The channel names of the sequence.</param>
    /// <param name="lane">The lane (1 to <see cref="Count"/>).</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The new value (empty: the parameter goes away).</returns>
    public static SongEditResult Toggle(string text, IReadOnlyList<string> channels, int lane, string channel)
    {
        if (lane is < 1 or > Count) return SongEditResult.Refuse(NoLane);
        List<string> current = Parse(text, channels).GetValueOrDefault(lane) ?? [];
        return Written(text, lane, _ => current.Contains(channel, StringComparer.Ordinal) ? [.. current.Where(n => n != channel)] : [.. current, channel]);
    }

    /// <summary>Takes a channel out of every lane.</summary>
    /// <param name="text">The parameter value now.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The new value.</returns>
    public static SongEditResult Without(string text, string channel) => Written(text, null, names => [.. names.Where(n => n != channel)]);

    /// <summary>Renames a channel in every lane.</summary>
    /// <param name="text">The parameter value now.</param>
    /// <param name="channel">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new value.</returns>
    public static SongEditResult Renamed(string text, string channel, string to) =>
        SequenceEdits.IsName(to) ? Written(text, null, names => [.. names.Select(n => n == channel ? to : n)]) : SongEditResult.Refuse("That name is not allowed.");

    // the lanes with one of them changed (or all of them, lane null): every other one keeps its place, its spelling and what stands between them; a lane that is empty now goes
    private static SongEditResult Written(string? text, int? lane, Func<List<string>, List<string>> change)
    {
        string plain = (text ?? string.Empty).Trim().Trim('"');
        List<(string Before, string Part, int Lane)> parts = [.. Parts().Matches(plain).Select(m => (m.Groups[1].Value, m.Groups[2].Value, NumberOf(m.Groups[2].Value)))];
        bool changed = false;
        int own = lane is { } wanted ? parts.FindLastIndex(p => p.Lane == wanted) : -1;   // a lane that is written twice is the last one
        if (lane is { } made && own < 0)
        {
            int next = parts.FindIndex(p => p.Lane > made);
            own = next < 0 ? parts.Count : next;
            parts.Insert(own, (" ", string.Empty, made));
            if (own == 0 && parts.Count > 1) parts[1] = parts[1] with { Before = " " };
        }

        for (int i = parts.Count - 1; i >= 0; i--)
        {
            if (parts[i].Lane == 0 || (lane is not null && i != own)) continue;
            List<string> had = [.. parts[i].Part[(parts[i].Part.IndexOf('=', StringComparison.Ordinal) + 1)..].Split('+', StringSplitOptions.RemoveEmptyEntries)], now = change(had);
            if (now.SequenceEqual(had, StringComparer.Ordinal)) continue;
            changed = true;
            if (now.Count == 0) parts.RemoveAt(i);
            else parts[i] = parts[i] with { Part = $"lane{parts[i].Lane.ToString(CultureInfo.InvariantCulture)}={string.Join('+', now)}" };
        }

        return SongEditResult.Of(changed ? string.Concat(parts.Select((p, i) => (i == 0 ? string.Empty : p.Before) + p.Part)) : text ?? string.Empty);
    }

    // the number of the lane a part writes, or 0 when it is none
    private static int NumberOf(string part) => LanePart().Match(part) is { Success: true } m && m.Groups[1].Value[0] - '0' is >= 1 and <= Count and var lane ? lane : 0;

    [GeneratedRegex(@"([\s,]*)([^\s,]+)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Parts();

    [GeneratedRegex(@"^lane(\d)=(.+)$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LanePart();
}
