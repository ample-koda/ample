using System.Globalization;

namespace Ample.Language;

/// <summary>A named bar of the song: <c>marker "Drop" at 33</c> in the view block.</summary>
/// <param name="Name">The name.</param>
/// <param name="At">The bar, from 1.</param>
public sealed record SongMarker(string Name, int At);

/// <summary>
/// The markers of a song: names of bars on the ruler of the Playlist, next to the sections (<see cref="SongSections"/>), which are stretches. They live in the view block, so they
/// change no sound. An edit writes only the line of its own marker. @ample:view-markers
/// </summary>
public static class SongMarkers
{
    /// <summary>The last bar a marker may stand on.</summary>
    public const int LastBar = 99_999;

    /// <summary>The longest name.</summary>
    public const int MaxName = SongSections.MaxName;

    /// <summary>Reads the markers of a song text, in the order they are written.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>The markers.</returns>
    public static List<SongMarker> Read(IReadOnlyList<string> lines) => [.. Rows(lines).Select(r => r.Marker)];

    /// <summary>Gives a name no marker has yet: Marker 1, Marker 2, ...</summary>
    /// <param name="list">The markers.</param>
    /// <returns>The name.</returns>
    public static string FreshName(IReadOnlyList<SongMarker> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        HashSet<string> names = [.. list.Select(m => m.Name)];
        for (int n = list.Count + 1; ; n++)
        {
            string name = "Marker " + n.ToString(CultureInfo.InvariantCulture);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>The nearest marker before or after a bar.</summary>
    /// <param name="list">The markers.</param>
    /// <param name="bar">The bar with its fraction, from 1.</param>
    /// <param name="after">True for the next one, false for the one before.</param>
    /// <returns>The marker, or null.</returns>
    public static SongMarker? Next(IReadOnlyList<SongMarker> list, double bar, bool after)
    {
        ArgumentNullException.ThrowIfNull(list);
        return after ? list.Where(m => m.At > bar + 1e-6).MinBy(m => m.At) : list.Where(m => m.At < bar - 1e-6).MaxBy(m => m.At);
    }

    // the bar of a marker line, or null: a whole bar from 1 to the last one, in digits
    internal static int? BarOf(string word) =>
        word.Length <= 5 && word.All(char.IsAsciiDigit) && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int bar) && bar >= 1 ? bar : null;

    // a new marker comes after the last one that is written and stands before it, else above the first (and above the comment lines that stand on that one)
    internal static string? Add(List<string> lines, SongMarker marker)
    {
        List<(int Index, SongMarker Marker)> rows = Rows(lines);
        if (Problem([.. rows.Select(r => r.Marker)], marker) is { } problem) return problem;
        if (rows.Count == 0)
        {
            ViewBlockLines.Add(lines, [Line(marker)]);
            return null;
        }

        int before = rows.FindLastIndex(r => r.Marker.At <= marker.At), at = before >= 0 ? rows[before].Index + 1 : rows[0].Index;
        while (before < 0 && lines[at - 1].Trim().StartsWith('#')) at--;
        lines.Insert(at, Line(marker));
        return null;
    }

    // the line of a marker gets its new text at the place it has (null: the line goes)
    internal static string? Change(List<string> lines, int index, Func<SongMarker, SongMarker?> change)
    {
        List<(int Index, SongMarker Marker)> rows = Rows(lines);
        if (index < 0 || index >= rows.Count) return "That marker no longer exists.";
        if (change(rows[index].Marker) is not { } next)
        {
            lines.RemoveAt(rows[index].Index);
            return null;
        }

        if (Problem([.. rows.Where((_, i) => i != index).Select(r => r.Marker)], next) is { } problem) return problem;
        lines[rows[index].Index] = Line(next);
        return null;
    }

    private static string? Problem(IReadOnlyList<SongMarker> others, SongMarker marker) =>
        string.IsNullOrWhiteSpace(marker.Name) ? "A marker needs a name."
        : marker.Name.Length > MaxName || marker.Name.Any(char.IsControl) ? $"The name of a marker is one line of at most {MaxName} characters."
        : marker.At is < 1 or > LastBar ? $"A marker stands on a bar from 1 to {LastBar}."
        : others.FirstOrDefault(m => m.At == marker.At) is { } there ? $"The marker \"{there.Name}\" is already at bar {marker.At}." : null;

    private static string Line(SongMarker m) => string.Create(CultureInfo.InvariantCulture, $"  marker {ViewLines.JsString(m.Name)} at {m.At}");

    private static List<(int Index, SongMarker Marker)> Rows(IReadOnlyList<string> lines) =>
        [.. ViewBlockLines.Rows(lines, "marker").Where(r => r.Words is [_, _, "at", var bar] && BarOf(bar) is not null)
            .Select(r => (r.Index, new SongMarker(r.Words[1], BarOf(r.Words[3])!.Value)))];
}
