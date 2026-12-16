using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// Binary data a song carries itself, such as the state of a plugin: a block <c>blob "sha256:&lt;64 hex&gt;" { ... }</c> at the end of the song, with the bytes
/// as base64url (A-Z a-z 0-9 - _, no padding) in lines of <see cref="LineChars"/> characters. The id is the SHA-256 of the bytes; a block names a blob with
/// <c>state "sha256:..."</c>. The parser reads a blob as one run of characters, without tokenizing it; the editor folds it.
/// </summary>
public static partial class PluginBlobs
{
    /// <summary>The largest blob of a song, in bytes.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>The most bytes all the blobs of one song hold together.</summary>
    public const int MaxTotalBytes = 16 * 1024 * 1024;

    /// <summary>The characters in a line of a blob.</summary>
    public const int LineChars = 100;

    private static readonly SearchValues<char> Alphabet = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    [GeneratedRegex("^blob\\s+\"([^\"]*)\"\\s*\\{$")]
    private static partial Regex HeaderPattern();

    [GeneratedRegex("\\A(?:sha256:)?([0-9a-f]{64})\\z")]
    private static partial Regex IdShape();

    [GeneratedRegex("^\\s*state\\s+\"?(?:sha256:)?([0-9a-f]{64})\"?\\s*$")]
    private static partial Regex StateLine();

    /// <summary>The characters a blob line may hold.</summary>
    /// <param name="text">A line.</param>
    /// <returns>True when every character is in the base64url alphabet.</returns>
    public static bool IsBody(ReadOnlySpan<char> text) => text.IndexOfAnyExcept(Alphabet) < 0;

    /// <summary>Gets the 64 hex characters of an id (with or without <c>sha256:</c>), or null when the text is not one.</summary>
    /// <param name="text">What was written.</param>
    /// <returns>The hex.</returns>
    public static string? HexOf(string text) => IdShape().Match(text.Trim().Trim('"')) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Gets the id of bytes.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>sha256: and the hash in lower case hex.</returns>
    public static string IdOf(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Reads the header of a blob block.</summary>
    /// <param name="line">The line, trimmed.</param>
    /// <param name="id">The text between the quotes.</param>
    /// <returns>True when the line is a blob header.</returns>
    public static bool TryHeader(string line, out string id)
    {
        id = string.Empty;
        if (!line.StartsWith("blob", StringComparison.Ordinal) || !line.EndsWith('{')) return false;
        Match m = HeaderPattern().Match(line);
        if (m.Success) id = m.Groups[1].Value;
        return m.Success;
    }

    /// <summary>Turns the characters of a blob into bytes.</summary>
    /// <param name="characters">The lines joined.</param>
    /// <returns>The bytes, or null when the characters are not base64url.</returns>
    public static byte[]? Decode(string characters)
    {
        try
        {
            return Base64Url.DecodeFromChars(characters);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Makes the block of a blob.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The block text: header, lines and the closing brace, each line ending with a line feed.</returns>
    public static string Block(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string chars = Base64Url.EncodeToString(bytes);
        StringBuilder text = new(chars.Length + chars.Length / LineChars * 3 + 100);
        text.Append("blob \"").Append(IdOf(bytes)).Append("\" {\n");
        for (int at = 0; at < chars.Length; at += LineChars) text.Append("  ").Append(chars, at, Math.Min(LineChars, chars.Length - at)).Append('\n');
        return text.Append("}\n").ToString();
    }

    /// <summary>Puts the blob of some bytes at the end of a song, unless the song has it; blobs that no <c>state</c> line names are taken out.</summary>
    /// <param name="song">The song text.</param>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The new text.</returns>
    public static string Put(string song, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(bytes);
        string hex = HexOf(IdOf(bytes))!;
        if (!Ranges(song).Any(r => r.Id == hex)) song = (song.EndsWith('\n') ? song : song + "\n") + "\n" + Block(bytes);
        return Prune(song);
    }

    /// <summary>Takes one blob out of a song, used or not.</summary>
    /// <param name="song">The song text.</param>
    /// <param name="hex">The 64 hex characters of its id.</param>
    /// <returns>The text without it.</returns>
    public static string Remove(string song, string hex)
    {
        ArgumentNullException.ThrowIfNull(song);
        string[] lines = song.Split('\n');
        HashSet<int> drop = [];
        foreach ((int start, int end, string id) in Ranges(lines).Where(r => r.Id == hex))
        {
            for (int i = start; i <= end; i++) drop.Add(i);
            if (start > 0 && lines[start - 1].Trim().Length == 0) drop.Add(start - 1);
        }

        return drop.Count == 0 ? song : string.Join('\n', lines.Where((_, i) => !drop.Contains(i)));
    }

    /// <summary>Takes out the blobs that no <c>state</c> line of the song names.</summary>
    /// <param name="song">The song text.</param>
    /// <returns>The text without them.</returns>
    public static string Prune(string song)
    {
        ArgumentNullException.ThrowIfNull(song);
        string[] lines = song.Split('\n');
        HashSet<string> used = [];
        List<(int Start, int End, string Id)> blobs = [.. Ranges(lines)];
        for (int i = 0; i < lines.Length; i++)
        {
            if (blobs.Any(b => i >= b.Start && i <= b.End)) continue;
            if (StateLine().Match(lines[i].TrimEnd('\r')) is { Success: true } m) used.Add(m.Groups[1].Value);
        }

        HashSet<int> drop = [];
        foreach ((int start, int end, string id) in blobs)
        {
            if (used.Contains(id)) continue;
            for (int i = start; i <= end; i++) drop.Add(i);
            // the blank line before the block goes with it
            if (start > 0 && lines[start - 1].Trim().Length == 0) drop.Add(start - 1);
        }

        return drop.Count == 0 ? song : string.Join('\n', lines.Where((_, i) => !drop.Contains(i)));
    }

    /// <summary>Gets where each blob block lies in the text: its first line, its closing line and the hex of its id.</summary>
    /// <param name="song">The song text.</param>
    /// <returns>The blocks that are closed.</returns>
    public static IEnumerable<(int Start, int End, string Id)> Ranges(string song) => Ranges(song.Split('\n'));

    private static IEnumerable<(int Start, int End, string Id)> Ranges(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (!TryHeader(lines[i].Trim(), out string id)) continue;
            int end = i + 1;
            while (end < lines.Length && lines[end].Trim() != "}") end++;
            if (end >= lines.Length) yield break;
            yield return (i, end, HexOf(id) ?? id);
            i = end;
        }
    }
}
