using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The rules of a block made from a dropped file (todo B7) and from an imported MIDI track: a unique, valid block name after the file or track, the length of a
/// sound in bars, and the folders a file from outside may be copied into (the person chooses one). Pure: no file is read here.
/// </summary>
public static class FileBlocks
{
    /// <summary>The longest block name that is made.</summary>
    public const int MaxName = 48;

    /// <summary>
    /// A block name from a file name or a track name: letters, digits, '_' and '-' (every other character becomes '-', as the web's drop does), starting with a
    /// letter (else the fallback word goes in front), at most <see cref="MaxName"/> characters, and -2, -3 ... when the name is taken. The text from the file is
    /// only ever a name, never a path.
    /// </summary>
    /// <param name="text">The track name, or the stem of a file (<see cref="BlockNameForFile"/>).</param>
    /// <param name="fallback">The word used when nothing is left, or in front of a name that does not start with a letter ("audio", "midi").</param>
    /// <param name="taken">The names of the song's blocks.</param>
    /// <returns>The name.</returns>
    public static string BlockName(string? text, string fallback, ICollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        string clean = new([.. (text ?? string.Empty).Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]);
        while (clean.Contains("--", StringComparison.Ordinal)) clean = clean.Replace("--", "-", StringComparison.Ordinal);
        clean = clean.Trim('-');
        string safeFallback = string.IsNullOrEmpty(fallback) || !char.IsAsciiLetter(fallback[0]) ? "block" : fallback;
        if (clean.Length == 0) clean = safeFallback;
        else if (!char.IsAsciiLetter(clean[0])) clean = safeFallback + "-" + clean;
        if (clean.Length > MaxName) clean = clean[..MaxName].TrimEnd('-');
        string name = clean;
        for (int n = 2; taken.Contains(name); n++)
        {
            string suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
            name = (clean.Length + suffix.Length > MaxName ? clean[..(MaxName - suffix.Length)] : clean) + suffix;
        }

        return name;
    }

    /// <summary>A block name after a file: its name without the folders and the extension, made valid and free by <see cref="BlockName"/>.</summary>
    /// <param name="fileName">The file name or path.</param>
    /// <param name="fallback">The word for a name that is empty or does not start with a letter.</param>
    /// <param name="taken">The names of the song's blocks.</param>
    /// <returns>The name.</returns>
    public static string BlockNameForFile(string? fileName, string fallback, ICollection<string> taken) =>
        BlockName(System.IO.Path.GetFileNameWithoutExtension(System.IO.Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/'))), fallback, taken);

    /// <summary>How many whole bars a sound of a length fills at a tempo (at least 1, at most the last bar of a timeline).</summary>
    /// <param name="seconds">The length of the sound.</param>
    /// <param name="tempo">The tempo in beats per minute.</param>
    /// <param name="beatsPerBar">The beats of a bar (4 in 4/4).</param>
    /// <returns>The bars.</returns>
    public static int BarsOf(double seconds, double tempo, double beatsPerBar)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || !double.IsFinite(tempo) || tempo <= 0 || !double.IsFinite(beatsPerBar) || beatsPerBar <= 0) return 1;
        double bars = seconds * tempo / 60.0 / beatsPerBar;
        return (int)Math.Clamp(Math.Ceiling(bars - 1e-9), 1, TimelineEdits.MaxBar);
    }

    /// <summary>
    /// The folders a file from outside may be copied into, the default first: the folder of its kind, the folder of the song, the project folder (each once).
    /// A folder the person picks in the system dialog comes on top of these and is checked to be inside the project by the caller.
    /// </summary>
    /// <param name="kind">The kind of the file.</param>
    /// <param name="songFolder">The project path of the song's folder ("" for the project folder).</param>
    /// <returns>The project paths of the folders ("" is the project folder).</returns>
    public static IReadOnlyList<string> CopyFolders(FileKindInfo kind, string songFolder)
    {
        ArgumentNullException.ThrowIfNull(kind);
        List<string> folders = [];
        foreach (string folder in new[] { FileKinds.UploadFolder(kind), (songFolder ?? string.Empty).Trim('/'), string.Empty })
        {
            if (!folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
        }

        return folders;
    }

    /// <summary>How a folder is named in the question ("assets/audio", "the project folder").</summary>
    /// <param name="folder">The project path of the folder.</param>
    /// <returns>The text.</returns>
    public static string FolderLabel(string folder) => string.IsNullOrEmpty(folder) ? "the project folder" : folder;
}
