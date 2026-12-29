using System.Globalization;

namespace Ample.Language;

/// <summary>A clip, or every clip of a block, on a track of the Playlist: <c>on 2 bass 5</c>, <c>on 2 bass</c>.</summary>
/// <param name="Track">The track, from 1.</param>
/// <param name="Block">The block.</param>
/// <param name="At">The bar the clip starts at, or null for the clips of the block that have no line of their own.</param>
public sealed record ViewPlace(int Track, string Block, double? At);

/// <summary>
/// The free tracks of the Playlist and the colours of the voices of a drums block, as the view block of a song keeps them: <c>track 2 "Ideas"</c>, <c>on 2 bass 5</c>,
/// <c>color beat kick lightcoral</c>. They change no sound. The web reads the same lines in web/lib/view-lines.mjs.
/// </summary>
public static class ViewTracks
{
    /// <summary>The last track there can be.</summary>
    public const int Last = 500;

    /// <summary>The track a clip lies on by the lines of the song: its own line first, else that of its block; the last line counts.</summary>
    /// <param name="places">The lines.</param>
    /// <param name="block">The block of the clip.</param>
    /// <param name="at">The bar the clip starts at.</param>
    /// <returns>The track, or null when the song does not say.</returns>
    public static int? TrackOf(IReadOnlyList<ViewPlace> places, string block, double at)
    {
        ArgumentNullException.ThrowIfNull(places);
        return (places.LastOrDefault(p => p.Block == block && p.At is { } own && Same(own, at)) ?? places.LastOrDefault(p => p.Block == block && p.At is null))?.Track;
    }

    /// <summary>Whether a word is a colour that a line of the view can have.</summary>
    /// <param name="colour">The word.</param>
    /// <returns>True when it is.</returns>
    internal static bool IsColour(string colour) => Parser.IsTint(colour);

    // the number of a track as it is written, or null
    internal static int? TrackNumber(string word) =>
        int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int track) && track is >= 1 and <= Last ? track : null;

    // the bar of a clip as it is written, or null
    internal static double? BarOf(string word) =>
        double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double at) && at is >= 1 and <= 100_000 ? at : null;

    internal static string? SetVoiceColour(List<string> lines, string block, string voice, string? colour)
    {
        if (colour is not null && !IsColour(colour)) return $"\"{colour}\" is no colour.";
        ViewBlockLines.Replace(
            lines,
            [.. ViewBlockLines.Rows(lines, "color").Where(r => r.Words.Count == 4 && r.Words[1] == block && r.Words[2] == voice).Select(r => r.Index)],
            colour is null ? null : $"  color {ViewLines.Word(block)} {ViewLines.Word(voice)} {ViewLines.Word(colour)}");
        return null;
    }

    internal static string? SetTrackName(List<string> lines, int track, string? name)
    {
        name = name?.Trim();
        if (track is < 1 or > Last) return $"A track has a number from 1 to {Last}.";
        if (name is { Length: > PlaylistViewLines.MaxName }) return $"A track name has at most {PlaylistViewLines.MaxName} characters.";
        if (name is not null && name.Any(char.IsControl)) return "A track name is one line of text.";
        ViewBlockLines.Replace(
            lines,
            [.. ViewBlockLines.Rows(lines, "track").Where(r => r.Words.Count == 3 && TrackNumber(r.Words[1]) == track).Select(r => r.Index)],
            string.IsNullOrEmpty(name) ? null : $"  track {track.ToString(CultureInfo.InvariantCulture)} {ViewLines.JsString(name)}");
        return null;
    }

    // a clip (or, without a bar, a block) goes to a track; null lets it follow its block, or its sound. A line that says what the block says already is not written.
    internal static string? Put(List<string> lines, int? track, string block, double? at)
    {
        if (track is < 1 or > Last) return $"A track has a number from 1 to {Last}.";
        List<(int Index, ViewPlace Place)> now = Places(lines);
        int? ofBlock = now.LastOrDefault(p => p.Place.Block == block && p.Place.At is null).Place?.Track;
        ViewBlockLines.Replace(
            lines,
            [.. now.Where(p => p.Place.Block == block && (at is { } a ? p.Place.At is { } own && Same(own, a) : p.Place.At is null)).Select(p => p.Index)],
            track is not { } to || (at is not null && ofBlock == to) ? null : Written(new ViewPlace(to, block, at)));
        return null;
    }

    // the track of every clip at once: a line for each block with the track most of its clips lie on, and one for each clip that lies elsewhere. Lines of blocks
    // and clips that are not named go
    internal static string? SetPlaces(List<string> lines, IReadOnlyList<ViewPlace> clips)
    {
        if (clips.Any(c => c.Track is < 1 or > Last)) return $"A track has a number from 1 to {Last}.";
        List<string> written = [];
        foreach (IGrouping<string, ViewPlace> block in clips.GroupBy(c => c.Block, StringComparer.Ordinal))
        {
            int most = block.GroupBy(c => c.Track).MaxBy(g => g.Count())!.Key;
            written.Add(Written(new ViewPlace(most, block.Key, null)));
            written.AddRange(block.Where(c => c.Track != most && c.At is not null).OrderBy(c => c.At).Select(Written));
        }

        Rewrite(lines, [.. Places(lines).Select(p => p.Index)], written);
        return null;
    }

    // the names of the tracks at once
    internal static string? SetTrackNames(List<string> lines, IReadOnlyDictionary<int, string> names)
    {
        if (names.Keys.Any(t => t is < 1 or > Last)) return $"A track has a number from 1 to {Last}.";
        List<int> old = [.. ViewBlockLines.Rows(lines, "track").Where(r => r.Words.Count == 3 && TrackNumber(r.Words[1]) is not null).Select(r => r.Index)];
        Rewrite(lines, old, [.. names.OrderBy(n => n.Key).Select(n => $"  track {n.Key.ToString(CultureInfo.InvariantCulture)} {ViewLines.JsString(n.Value)}")]);
        return null;
    }

    // other lines in the place of the old ones
    private static void Rewrite(List<string> lines, List<int> old, List<string> written)
    {
        if (old.Count == 0)
        {
            if (written.Count > 0) ViewBlockLines.Add(lines, written);
            return;
        }

        foreach (int index in old.OrderDescending()) lines.RemoveAt(index);
        lines.InsertRange(old.Min(), written);
    }

    private static List<(int Index, ViewPlace Place)> Places(List<string> lines) =>
        [.. ViewBlockLines.Rows(lines, "on").Select(r => (r.Index, Place: PlaceOf(r.Words))).Where(r => r.Place is not null).Select(r => (r.Index, r.Place!))];

    internal static ViewPlace? PlaceOf(IReadOnlyList<string> words)
    {
        if (words.Count is not (3 or 4) || TrackNumber(words[1]) is not { } track) return null;
        if (words.Count == 3) return new ViewPlace(track, words[2], null);
        return BarOf(words[3]) is { } at ? new ViewPlace(track, words[2], at) : null;
    }

    private static string Written(ViewPlace place) => $"  on {place.Track.ToString(CultureInfo.InvariantCulture)} {ViewLines.Word(place.Block)}"
        + (place.At is { } at ? " " + ViewLines.NumberText(at) : string.Empty);

    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-6;
}
