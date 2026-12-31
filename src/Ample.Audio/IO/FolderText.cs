using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Ample.Audio.IO;

/// <summary>
/// A name in place of a folder in what is shown: the user folder reads as <c>~</c>, what lies below it stays. Whole folder names are compared, so a folder beside it that begins
/// with the same name is not touched. Pure text: nothing on the disk is asked. The one rule for the Studio (<c>UserFolderText</c>), what Koda sends and the messages of the server.
/// </summary>
public static class FolderText
{
    /// <summary>The values of the choice how the user folder is shown: as a text of the person, or as it is (any other value: ~).</summary>
    public const string ShowOwn = "own", ShowFull = "full";

    /// <summary>The longest own text.</summary>
    public const int MaxName = 30;

    private static readonly char[] Separators = ['\\', '/'];
    private static readonly ConcurrentDictionary<(string Folder, bool AnyCase), Regex> Made = new();

    /// <summary>Why a text cannot stand for a folder.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The reason, or null when it can.</returns>
    public static string? NameProblem(string? text)
    {
        string plain = text?.Trim() ?? string.Empty;
        if (plain.Length == 0) return "the text is empty.";
        if (plain.Length > MaxName) return $"use at most {MaxName} characters.";
        if (plain.IndexOfAny(Separators) >= 0) return "a slash separates folders. Use a name without one.";
        if (plain.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0 || plain.Any(char.IsControl)) return "a folder name cannot have : * ? \" < > or |.";
        return plain.All(c => c == '.') ? "a name of dots means another folder." : null;
    }

    /// <summary>What of a path lies in a folder.</summary>
    /// <param name="path">The path.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="anyCase">Whether upper and lower case are the same (Windows).</param>
    /// <returns>The rest with its separator in front, empty when the path is the folder itself, or null when it is not in the folder.</returns>
    public static string? Rest(string path, string folder, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Bare(folder) is not { } whole) return null;
        int skip = path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? 4 : 0;
        if (path.Length - skip < whole.Length) return null;
        for (int i = 0; i < whole.Length; i++)
        {
            char a = path[i + skip], b = whole[i];
            bool same = a == b || (IsSeparator(a) && IsSeparator(b)) || (anyCase && char.ToUpperInvariant(a) == char.ToUpperInvariant(b));
            if (!same) return null;
        }

        string rest = path[(skip + whole.Length)..];
        if (rest.Length > 0 && !IsSeparator(rest[0])) return null;
        return rest.Split(Separators).Contains("..") ? null : rest;   // it climbs out again
    }

    /// <summary>Puts a name in place of a folder, wherever the folder stands in a text (a message, a line of a log).</summary>
    /// <param name="text">The text.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="anyCase">Whether upper and lower case are the same (Windows).</param>
    /// <returns>The text. In a text a space ends a folder name, because words follow a path there.</returns>
    public static string Replace(string text, string folder, string name, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(name);
        if (text.Length == 0 || Bare(folder) is not { } whole) return text;
        return Made.GetOrAdd((whole, anyCase), f => Pattern(f.Folder, f.AnyCase)).Replace(text, _ => name);
    }

    // one or two separators between the names: a path in JSON has two. The name ends unless a letter, a digit, _, - or ~ follows, or a dot with one of those after it: anything else is
    // words around the path, and a folder left unreplaced would show the name it is here to hide
    private static Regex Pattern(string folder, bool anyCase)
    {
        string start = folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal) ? @"[\\/]{2,4}" : IsSeparator(folder[0]) ? @"[\\/]" : string.Empty;
        string names = string.Join(@"[\\/]{1,2}", folder.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        return new Regex(
            @"(?:\\\\\?\\)?" + (start.Length > 0 ? @"(?<![\p{L}\p{Nd}_~.-])" + start : string.Empty) + names + @"(?![\p{L}\p{M}\p{N}_~-]|\.[\p{L}\p{M}\p{N}_~-])",
            RegexOptions.CultureInvariant | (anyCase ? RegexOptions.IgnoreCase : RegexOptions.None));
    }

    // without a separator at the end; null for a text that is not a folder below a root (a drive or / would match everything)
    private static string? Bare(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string whole = folder.TrimEnd(Separators);
        return whole.LastIndexOfAny(Separators) >= 0 && whole.Length > 3 ? whole : null;
    }

    private static bool IsSeparator(char c) => c is '\\' or '/';
}
