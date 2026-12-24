using System.Text.Json;

namespace Ample.Testing;

/// <summary>One shared case of spec-tests/song-edits: an edit on a text, and what comes back (docs/song-edits.md).</summary>
/// <param name="File">The file of the case.</param>
/// <param name="Name">The name of the case.</param>
/// <param name="Op">The edit.</param>
/// <param name="Text">The text before.</param>
/// <param name="Expected">The new text, or null when the edit is refused.</param>
/// <param name="Selection">The selection after it as JSON, or null when it stays.</param>
/// <param name="Error">The refusal, or null.</param>
public sealed record SongEditVector(string File, string Name, JsonElement Op, string Text, string? Expected, JsonElement? Selection, string? Error)
{
    /// <summary>Every case of every file, in order.</summary>
    /// <returns>The cases.</returns>
    public static IReadOnlyList<SongEditVector> All()
    {
        List<SongEditVector> all = [];
        foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot.Folder, "spec-tests", "song-edits"), "*.json").Order(StringComparer.Ordinal))
        {
            using JsonDocument read = JsonDocument.Parse(System.IO.File.ReadAllText(file));
            foreach (JsonElement c in read.RootElement.GetProperty("cases").EnumerateArray()) all.Add(Read(Path.GetFileName(file), c.Clone()));
        }

        return all;
    }

    /// <summary>Compares a result with the case.</summary>
    /// <param name="text">The new text, or null.</param>
    /// <param name="selection">The selection as (kind, names, index), or null.</param>
    /// <param name="error">The refusal, or null.</param>
    /// <returns>What is wrong, or null when it is as the case says.</returns>
    public string? Wrong(string? text, (string Kind, IReadOnlyList<string> Names, int Index)? selection, string? error)
    {
        if (error != Error) return $"{File}: {Name}: error {error ?? "none"}, wanted {Error ?? "none"}";
        if (text != Expected) return $"{File}: {Name}: text\n{text}\nwanted\n{Expected}";
        string got = selection is { } s ? Say(s.Kind, s.Names, s.Index) : "stays";
        string wanted = Selection is not { } w ? "stays" : Say(
            w.GetProperty("kind").GetString()!,
            [.. w.GetProperty("names").EnumerateArray().Select(n => n.GetString()!)],
            w.TryGetProperty("index", out JsonElement i) ? i.GetInt32() : -1);
        return got == wanted ? null : $"{File}: {Name}: selection {got}, wanted {wanted}";
    }

    private static string Say(string kind, IReadOnlyList<string> names, int index) => JsonSerializer.Serialize(new { kind, names, index });

    // a text is a string, or a list of its lines
    private static string TextOf(JsonElement v) =>
        v.ValueKind == JsonValueKind.Array ? string.Join('\n', v.EnumerateArray().Select(l => l.GetString())) : v.GetString()!;

    private static SongEditVector Read(string file, JsonElement c)
    {
        string name = c.GetProperty("name").GetString()!, text = TextOf(c.GetProperty("text"));
        JsonElement r = c.GetProperty("result");
        string? error = r.TryGetProperty("error", out JsonElement e) ? e.GetString() : null;
        string? expected = error is not null ? null : r.TryGetProperty("same", out _) ? text : TextOf(r.GetProperty("text"));
        return new SongEditVector(file, name, c.GetProperty("op"), text, expected, r.TryGetProperty("selection", out JsonElement s) ? s : null, error);
    }
}
