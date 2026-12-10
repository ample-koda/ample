using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>
/// Edits of the clip lines of a sequence text (the playlist part of an <c>.ampleseq</c> or of a sequence kept in the song), as the web Playlist does
/// (web/lib/sequencer-lanes.mjs): a clip is found by its place among the clip lines, which is the order of <c>SequenceFile.Clips</c>. Only the words
/// that change are rewritten; the rest of a line (its track, notes after it) stays as written. Every edit gives null when it cannot be made.
/// </summary>
public static partial class SequenceClipEdits
{
    [GeneratedRegex(@"\bat=\d+")]
    private static partial Regex AtWord();

    [GeneratedRegex(@"\bfor=\d+")]
    private static partial Regex ForWord();

    [GeneratedRegex(@"^(\s*clip\s+)\S+")]
    private static partial Regex PatternWord();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_-]*$")]
    private static partial Regex Name();

    private static string[] Lines(string text) => text.Split('\n');

    private static string Word(string line) => line.TrimStart().Split(' ', '\t')[0].TrimEnd('\r');

    // the lines that hold a clip, in file order
    private static List<int> ClipLines(string[] lines)
    {
        List<int> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            if (Word(lines[i]) == "clip") found.Add(i);
        }

        return found;
    }

    /// <summary>Gives the text with a clip at a new place and length.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The clip (its place among the clips).</param>
    /// <param name="at">The first bar inside the sequence (1-based).</param>
    /// <param name="bars">The length in bars.</param>
    /// <returns>The new text, or null.</returns>
    public static string? Move(string text, int index, int at, int bars)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = Lines(text);
        List<int> clips = ClipLines(lines);
        if (index < 0 || index >= clips.Count || at < 1 || bars < 1) return null;
        string line = lines[clips[index]];
        if (!AtWord().IsMatch(line) || !ForWord().IsMatch(line)) return null;
        line = AtWord().Replace(line, "at=" + at.ToString(CultureInfo.InvariantCulture), 1);
        lines[clips[index]] = ForWord().Replace(line, "for=" + bars.ToString(CultureInfo.InvariantCulture), 1);
        return string.Join('\n', lines);
    }

    /// <summary>Gives the text with a clip playing another pattern.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <param name="pattern">The pattern name.</param>
    /// <returns>The new text, or null.</returns>
    public static string? SetPattern(string text, int index, string pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);
        string[] lines = Lines(text);
        List<int> clips = ClipLines(lines);
        if (index < 0 || index >= clips.Count || !Name().IsMatch(pattern)) return null;
        lines[clips[index]] = PatternWord().Replace(lines[clips[index]], m => m.Groups[1].Value + pattern, 1);
        return string.Join('\n', lines);
    }

    /// <summary>Gives the text without a clip.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <returns>The new text, or null.</returns>
    public static string? Remove(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> lines = [.. Lines(text)];
        List<int> clips = ClipLines([.. lines]);
        if (index < 0 || index >= clips.Count) return null;
        lines.RemoveAt(clips[index]);
        return string.Join('\n', lines);
    }

    /// <summary>Gives the text with a new clip after the last clip (or right under the playlist line).</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern name.</param>
    /// <param name="track">The track.</param>
    /// <param name="at">The first bar inside the sequence (1-based).</param>
    /// <param name="bars">The length in bars.</param>
    /// <returns>The new text, or null when it has no playlist part.</returns>
    public static string? Add(string text, string pattern, int track, int at, int bars)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);
        if (!Name().IsMatch(pattern) || track < 1 || at < 1 || bars < 1) return null;
        List<string> lines = [.. Lines(text)];
        List<int> clips = ClipLines([.. lines]);
        int playlist = lines.FindIndex(l => l.Trim() == "playlist");
        if (clips.Count == 0 && playlist < 0) return null;
        int after = clips.Count > 0 ? clips[^1] : playlist;
        string lead = lines[after][..(lines[after].Length - lines[after].TrimStart().Length)];
        string indent = clips.Count > 0 ? lead : lead + "  ";
        string end = lines[after].EndsWith('\r') ? "\r" : string.Empty;
        lines.Insert(after + 1, string.Create(CultureInfo.InvariantCulture, $"{indent}clip {pattern} track={track} at={at} for={bars}{end}"));
        return string.Join('\n', lines);
    }
}
