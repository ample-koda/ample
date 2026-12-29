using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ample.Docs;

/// <summary>
/// The marker file <c>spec/ample-spec.json</c>: the format version, the version of the language definition it belongs to, the number of templates and the
/// SHA-256 of every other file under <c>spec/</c> (line ends read as LF, so a checkout with CRLF hashes the same). A folder is a spec when the marker
/// is there, matches the files and fits this program. <c>tools/spec-marker.mjs</c> writes it.
/// </summary>
public static class SpecMarker
{
    /// <summary>The name of the marker file inside the spec folder.</summary>
    public const string FileName = "ample-spec.json";

    /// <summary>The version of the marker format.</summary>
    public const int FormatVersion = 1;

    /// <summary>Counts the additions to the language definition since its `ample N`; back to 0 with a new N.</summary>
    public const int SpecAdditions = 0;

    /// <summary>
    /// The language definition version (spec/version.json) this program is built for: the `ample N` it writes, and the additions since. A test keeps it equal to the committed file.
    /// </summary>
    public static string ExpectedSpecVersion { get; } = string.Create(
        System.Globalization.CultureInfo.InvariantCulture, $"{Ample.Language.AmpleVersions.Current}.{SpecAdditions}");

    /// <summary>The hex SHA-256 of a file with CRLF read as LF.</summary>
    public static string HashOf(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        using MemoryStream normal = new(bytes.Length);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n') continue;
            normal.WriteByte(bytes[i]);
        }

        return Convert.ToHexString(SHA256.HashData(normal.ToArray())).ToLowerInvariant();
    }

    /// <summary>
    /// The files under the spec folder that never go public: the lines <c>!spec/...</c> of <c>release-paths.txt</c> next to the spec folder (a file, or a folder when
    /// the line ends with /). Only the repository has that list; a public or installed spec has none, so nothing is excused there. The marker leaves these files
    /// out, so the marker of the private tree and of the public tree are the same text and the public one never names a private file.
    /// </summary>
    public static IReadOnlyList<string> PrivateFiles(string specFolder)
    {
        string list = Path.Combine(Path.GetFullPath(specFolder), "..", "release-paths.txt");
        if (!File.Exists(list)) return [];
        return [.. File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.StartsWith("!spec/", StringComparison.Ordinal)).Select(l => l[6..])];
    }

    private static bool IsPrivate(string file, IReadOnlyList<string> privateFiles) =>
        privateFiles.Any(p => p.EndsWith('/') ? file.StartsWith(p, StringComparison.Ordinal) : file == p);

    /// <summary>Lists the files under the spec folder (relative, with /), without the marker and without the files that never go public, in ordinal order.</summary>
    public static IReadOnlyList<string> Files(string specFolder)
    {
        string root = Path.GetFullPath(specFolder);
        IReadOnlyList<string> privateFiles = PrivateFiles(specFolder);
        return [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => f != FileName && !IsPrivate(f, privateFiles))
            .Order(StringComparer.Ordinal)];
    }

    private static int TemplateCount(string specFolder)
    {
        IReadOnlyList<string> privateFiles = PrivateFiles(specFolder);
        return Directory.GetFiles(Path.Combine(specFolder, "templates"), "*.json").Count(f => !IsPrivate("templates/" + Path.GetFileName(f), privateFiles));
    }

    /// <summary>Makes the text of the marker for a spec folder.</summary>
    public static string Build(string specFolder)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("format", FormatVersion);
            w.WriteString("specVersion", SpecVersionOf(specFolder));
            w.WriteNumber("templates", TemplateCount(specFolder));
            w.WriteStartObject("files");
            foreach (string f in Files(specFolder)) w.WriteString(f, HashOf(Path.Combine(specFolder, f)));
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>Checks the marker of a spec folder: null when it is valid, else what is wrong (a version mismatch names both versions).</summary>
    public static string? Verify(string specFolder)
    {
        string marker = Path.Combine(specFolder, FileName);
        if (!File.Exists(marker)) return $"There is no {FileName} in '{specFolder}'.";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(marker));
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.Number || format.GetInt32() != FormatVersion)
            {
                return $"{FileName} has an unknown format (this program reads format {FormatVersion}).";
            }

            string version = root.TryGetProperty("specVersion", out JsonElement sv) && sv.ValueKind == JsonValueKind.String ? sv.GetString()! : string.Empty;
            if (version != ExpectedSpecVersion) return $"The spec in '{specFolder}' is for language definition {version}; this program reads {ExpectedSpecVersion}.";
            if (!root.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Object) return $"{FileName} lists no files.";
            Dictionary<string, string> listed = files.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
            IReadOnlyList<string> actual = Files(specFolder);
            string[] extra = [.. actual.Where(f => !listed.ContainsKey(f))];
            if (extra.Length > 0) return $"'{extra[0]}' is in the spec folder but not in {FileName}.";
            string[] missing = [.. listed.Keys.Where(f => !actual.Contains(f, StringComparer.Ordinal))];
            if (missing.Length > 0) return $"'{missing[0]}' is listed in {FileName} but missing.";
            foreach (string f in actual)
            {
                if (HashOf(Path.Combine(specFolder, f)) != listed[f]) return $"'{f}' differs from {FileName} (the spec was changed).";
            }

            int templates = TemplateCount(specFolder);
            if (!root.TryGetProperty("templates", out JsonElement count) || count.GetInt32() != templates) return $"{FileName} says a different number of templates than the folder has ({templates}).";
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or DirectoryNotFoundException)
        {
            return $"{FileName} cannot be read: {ex.Message}";
        }
    }

    private static string SpecVersionOf(string specFolder)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(specFolder, "version.json")));
        return doc.RootElement.GetProperty("specVersion").GetString() ?? string.Empty;
    }
}
