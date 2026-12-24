using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What the project says about a file that a pasted text names.</summary>
public enum BlockFileState
{
    /// <summary>The file or folder is there, or is found in an installed pack.</summary>
    There,

    /// <summary>The path stays inside the project and nothing is there.</summary>
    Missing,

    /// <summary>The path leaves the project, also through a link, or goes to its private folder.</summary>
    Refused,
}

/// <summary>
/// The rules for text that does not come from this Studio (a web page, a mail, another program): how much is read, and what it may name. The text is read as text: no file is opened for it,
/// its import lines are not followed, and nothing runs.
/// </summary>
public static partial class BlockPasteOutside
{
    /// <summary>The most characters.</summary>
    public const int MaxLength = 1_000_000;

    /// <summary>The most characters on one line.</summary>
    public const int MaxLine = 100_000;

    /// <summary>The most blocks.</summary>
    public const int MaxBlocks = 500;

    /// <summary>Reads a text from outside as a source to paste.</summary>
    /// <param name="text">What the clipboard holds.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="target">The song that gets the blocks: a block of a component that it has already is read as one.</param>
    /// <param name="files">What the project says about a path, by the path and whether it is a folder of samples.</param>
    /// <returns>The source, or why it is refused.</returns>
    public static (BlockPasteSource? Source, string? Error) Read(string text, SpecData spec, AmpleDocument target, Func<string, bool, BlockFileState> files)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(files);

        // counted before it is parsed
        if (text.Length > MaxLength) return (null, $"The text on the clipboard is too long: {text.Length / 1000} KB, at most {MaxLength / 1000} KB.");
        string plain = SongLineEnds.Plain(text);
        if (plain.Split('\n').Any(l => l.Length > MaxLine)) return (null, $"The text on the clipboard has a line of more than {MaxLine} characters.");
        int blocks = TemplateEdits.Blocks(plain).Count;
        if (blocks > MaxBlocks) return (null, $"The text on the clipboard has {blocks} blocks, at most {MaxBlocks}.");
        AmpleDocument read = Parser.Parse(plain, spec, new ParseOptions { RequireProjectLine = false, Components = [.. target.Components, .. target.ImportedComponents] });
        return (new(read, [.. read.Blocks.Select(b => b.Name).Distinct(StringComparer.Ordinal)]) { Files = files }, null);
    }

    /// <summary>Whether a value names a place outside a project by its text alone: a drive, a share, a step up, or the private folder.</summary>
    /// <param name="value">The value.</param>
    /// <returns>True when it does.</returns>
    public static bool LeavesProject(string value) => Leaves().IsMatch(value ?? string.Empty);

    // C:\x, C:x\y, \\host\x, //host/x, ../x, x/../y, x\.., .ample/x; 0..15 and 1.. are ranges
    [GeneratedRegex(
        @"(?<![\w])[A-Za-z]:[\\/]|(?<![\w:\\/])(?:\\\\|//)[\w.?-]|(?<![^\s""'=:,;({\\/])\.\.(?=[\\/])|[\\/]\.\.(?![\w.])|(?<![\w.-])\.ample(?=[\\/])",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Leaves();
}
