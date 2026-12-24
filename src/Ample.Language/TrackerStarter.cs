namespace Ample.Language;

/// <summary>The music a new tracker starts with: four channels, one pattern of 64 rows with one note, and a voice of the built-in FM chip, so it sounds at once and needs no file.</summary>
public static class TrackerStarter
{
    /// <summary>Gives the text of a new module, a line per item.</summary>
    /// <param name="title">The title; a quote and a backslash in it are left out.</param>
    public static IReadOnlyList<string> Lines(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string clean = title.Replace("\\", string.Empty, StringComparison.Ordinal).Replace("\"", string.Empty, StringComparison.Ordinal);
        return
        [
            "tracker 1", $"title \"{clean}\"", "format it", "speed 6  tempo 125",
            "channel 1 \"Lead\" pan 128", "channel 2 \"Bass\" pan 128", "channel 3 \"Pad\" pan 128", "channel 4 \"Drums\" pan 128",
            "sample 1 \"bell\" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00",
            "pattern 0 rows 64 {", "   0  1 C-5 01 v64", "}",
            "sequence 1 \"Main\" { 0 } restart 0",
        ];
    }
}
