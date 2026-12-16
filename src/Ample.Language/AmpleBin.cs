using System.Text;

namespace Ample.Language;

/// <summary>What an <c>.amplebin</c> file holds: its kind, its id, its bytes and the other header fields.</summary>
/// <param name="Kind">What sort of bytes: <c>plugin-state</c> for the state of a plugin.</param>
/// <param name="Id">sha256: and the hash of the bytes.</param>
/// <param name="Bytes">The bytes.</param>
/// <param name="Fields">The other header lines (key to text), such as the plugin the bytes belong to.</param>
public sealed record AmpleBinFile(string Kind, string Id, byte[] Bytes, IReadOnlyDictionary<string, string> Fields);

/// <summary>
/// The file form of a blob (<see cref="PluginBlobs"/>): <c>AMPLEBIN 1</c>, header lines <c>key value</c> (<c>kind</c>, <c>id</c>, <c>size</c>, more optional),
/// an empty line, then exactly <c>size</c> bytes. A song names the bytes with <c>state "sha256:..."</c> and finds them in the song itself or here, in
/// <c>bin/&lt;64 hex&gt;.amplebin</c> of the project, so the bytes can move between the two without the song changing.
/// </summary>
public static class AmpleBin
{
    /// <summary>The first line of the file.</summary>
    public const string Magic = "AMPLEBIN 1";

    /// <summary>The largest header, in bytes.</summary>
    public const int MaxHeader = 4096;

    /// <summary>The largest content, in bytes.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>The kind of the state of a plugin.</summary>
    public const string PluginState = "plugin-state";

    /// <summary>The path of the file for bytes, in the project.</summary>
    /// <param name="hex">The 64 hex characters of the id.</param>
    /// <returns>A relative path with forward slashes.</returns>
    public static string PathOf(string hex) => "bin/" + hex + ".amplebin";

    /// <summary>Makes the content of a file.</summary>
    /// <param name="kind">The kind (letters, digits and dashes).</param>
    /// <param name="bytes">The bytes.</param>
    /// <param name="fields">More header lines, or null (a key of letters and dashes, a value on one line).</param>
    /// <returns>The file bytes.</returns>
    public static byte[] Write(string kind, byte[] bytes, IReadOnlyDictionary<string, string>? fields = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (!IsWord(kind)) throw new ArgumentException("The kind is letters, digits and dashes.", nameof(kind));
        if (bytes.Length > MaxBytes) throw new ArgumentException("The content is too big.", nameof(bytes));
        StringBuilder head = new();
        head.Append(Magic).Append('\n').Append("kind ").Append(kind).Append('\n').Append("id ").Append(PluginBlobs.IdOf(bytes)).Append('\n');
        head.Append("size ").Append(bytes.Length).Append('\n');
        foreach ((string key, string value) in fields ?? new Dictionary<string, string>())
        {
            if (!IsWord(key) || key is "kind" or "id" or "size" || value.Contains('\n', StringComparison.Ordinal)) throw new ArgumentException("A header line is not allowed: " + key, nameof(fields));
            head.Append(key).Append(' ').Append(value).Append('\n');
        }

        byte[] header = Encoding.UTF8.GetBytes(head.Append('\n').ToString());
        if (header.Length > MaxHeader) throw new ArgumentException("The header is too big.", nameof(fields));
        byte[] file = new byte[header.Length + bytes.Length];
        header.CopyTo(file, 0);
        bytes.CopyTo(file, header.Length);
        return file;
    }

    /// <summary>Reads the content of a file and checks it.</summary>
    /// <param name="file">The file bytes.</param>
    /// <param name="result">What the file holds.</param>
    /// <param name="problem">Why it could not be read, or null.</param>
    /// <returns>True when the file is whole: the magic, the header, the size and the hash all agree.</returns>
    public static bool TryRead(ReadOnlySpan<byte> file, out AmpleBinFile? result, out string? problem)
    {
        result = null;
        int end = file.Length > MaxHeader + 1 ? MaxHeader + 1 : file.Length;
        int stop = file[..end].IndexOf("\n\n"u8);
        if (stop < 0)
        {
            problem = "no header (a file starts with AMPLEBIN 1 and an empty line ends its header).";
            return false;
        }

        string[] lines = Encoding.UTF8.GetString(file[..stop]).Split('\n');
        if (lines[0].TrimEnd('\r') != Magic)
        {
            problem = "not an AMPLEBIN 1 file.";
            return false;
        }

        Dictionary<string, string> fields = [];
        foreach (string line in lines.Skip(1))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            string key = space < 0 ? line : line[..space];
            if (!IsWord(key) || !fields.TryAdd(key, space < 0 ? string.Empty : line[(space + 1)..]))
            {
                problem = "a header line is not understood: " + line;
                return false;
            }
        }

        if (!fields.TryGetValue("kind", out string? kind) || !fields.TryGetValue("id", out string? id) || !fields.TryGetValue("size", out string? sizeText)
            || !int.TryParse(sizeText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int size) || size > MaxBytes)
        {
            problem = "the header needs kind, id and size.";
            return false;
        }

        ReadOnlySpan<byte> content = file[(stop + 2)..];
        if (content.Length != size)
        {
            problem = $"the header says {size} bytes, the file has {content.Length}.";
            return false;
        }

        byte[] bytes = content.ToArray();
        if (PluginBlobs.IdOf(bytes) != id || PluginBlobs.HexOf(id) is null)
        {
            problem = "the bytes are not what the id says.";
            return false;
        }

        foreach (string known in new[] { "kind", "id", "size" }) fields.Remove(known);
        result = new AmpleBinFile(kind, id, bytes, fields);
        problem = null;
        return true;
    }

    private static bool IsWord(string text) => text.Length is > 0 and <= 40 && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
