using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// The lanes of a sequencer block (plan I1): the <c>lanes</c> parameter says which channels each extra output of the block carries (<c>lane1=kick lane2=hat+open</c>).
/// The same rules as the web seq-model: <c>all</c> stands for every channel (kept as the word when other edits go through), an edit of one lane writes only that lane out as names.
/// </summary>
public static partial class SequenceLanes
{
    /// <summary>The most lanes a block has.</summary>
    public const int Count = 8;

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

    /// <summary>The lanes after a channel is switched in or out of one lane: only that lane is written out as names, the others keep what the source says.</summary>
    /// <param name="text">The parameter value now.</param>
    /// <param name="channels">The channel names of the sequence.</param>
    /// <param name="lane">The lane (1 to <see cref="Count"/>).</param>
    /// <param name="name">The channel.</param>
    /// <returns>The lanes.</returns>
    public static Dictionary<int, List<string>> Toggle(string? text, IReadOnlyList<string> channels, int lane, string name)
    {
        List<string> current = Parse(text, channels).GetValueOrDefault(lane) ?? [];
        Dictionary<int, List<string>> raw = ParseRaw(text);
        raw[lane] = current.Contains(name, StringComparer.Ordinal) ? [.. current.Where(n => n != name)] : [.. current, name];
        return raw;
    }

    /// <summary>The value to write: lanes in order, empty lanes left out; empty text means the parameter goes away.</summary>
    /// <param name="lanes">The lanes.</param>
    /// <returns>The text.</returns>
    public static string Format(IReadOnlyDictionary<int, List<string>> lanes) =>
        string.Join(' ', lanes.Where(p => p.Value.Count > 0).OrderBy(p => p.Key).Select(p => $"lane{p.Key.ToString(CultureInfo.InvariantCulture)}={string.Join('+', p.Value)}"));

    /// <summary>The lanes with a channel taken out of every lane.</summary>
    /// <param name="lanes">The lanes.</param>
    /// <param name="name">The channel.</param>
    /// <returns>The lanes.</returns>
    public static Dictionary<int, List<string>> Without(IReadOnlyDictionary<int, List<string>> lanes, string name) =>
        lanes.ToDictionary(p => p.Key, p => p.Value.Where(n => n != name).ToList());

    /// <summary>The lanes with a channel renamed in every lane.</summary>
    /// <param name="lanes">The lanes.</param>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The lanes.</returns>
    public static Dictionary<int, List<string>> Renamed(IReadOnlyDictionary<int, List<string>> lanes, string from, string to) =>
        lanes.ToDictionary(p => p.Key, p => p.Value.Select(n => n == from ? to : n).ToList());

    [GeneratedRegex(@"^lane(\d)=(.+)$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LanePart();
}
