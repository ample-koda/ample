using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>
/// A small song as the shared vectors write it (<c>{ version, blocks: [{ name, type, params, from, flags, freeze }] }</c>, web:
/// <c>web/lib/test/twin-graph.mjs</c>): as text, and a text back in that form.
/// </summary>
internal static class TwinGraph
{
    /// <summary>The text of the song of a case.</summary>
    /// <param name="a">The arguments of the case.</param>
    /// <returns>The text, with one block after the other.</returns>
    public static string SongText(this JsonNode? a)
    {
        int version = a!["song"].Whole("version", 3);   // 0: a song without the line, which reads as ample 1
        StringBuilder text = new(version == 0 ? "tempo 120\n" : $"ample {version}\ntempo 120\n");
        foreach (JsonNode b in a["song"].Items("blocks", n => n))
        {
            text.Append(b.Word("type")).Append(' ').Append(b.Word("name"));
            foreach (string flag in b.Words("flags")) text.Append(' ').Append(flag);
            if (b.Text("freeze") is { } level) text.Append(" freeze ").Append(level);
            text.Append(" {\n");
            foreach ((string name, string value) in b.Fields("params")) text.Append(CultureInfo.InvariantCulture, $"  {name} {value}\n");
            foreach (string from in b.Words("from")) text.Append("  from ").Append(from).Append('\n');
            text.Append("}\n");
        }

        AmpleDocument doc = TwinSong.Parse(text.ToString());
        List<TextEdit> placed = [];
        foreach (JsonNode b in a["song"].Items("blocks", n => n).Where(b => b["parts"] is not null))
        {
            EditResult r = Edits.SetParts(doc, b.Word("name"), [.. b.Items("parts", p => new Part(p.Whole("at"), p.Whole("length"), p.Text("name") ?? string.Empty))]);
            placed.AddRange(r.Ok ? r.Edits : throw new InvalidOperationException(r.Error));
        }

        return Edits.Apply(doc.Text, placed);
    }

    /// <summary>What an edit gave: the song in the form of the vectors, or the reason it was refused.</summary>
    /// <param name="edit">The new text, or the reason.</param>
    /// <returns><c>{ song }</c> or <c>{ error }</c>.</returns>
    public static JsonObject Result((string? Text, string? Error) edit) => edit.Text is null
        ? new JsonObject { ["error"] = edit.Error }
        : new JsonObject { ["song"] = new JsonObject(TwinSong.Parse(edit.Text).Blocks.Select(b => KeyValuePair.Create(b.Name, (JsonNode?)Block(b)))) };

    private static JsonObject Block(BlockNode b)
    {
        JsonObject block = Plain(b);
        if (b.Parts.Count > 0) block["parts"] = TwinVectors.List(b.Parts, p => new JsonArray(p.At, p.Length));
        if (b.Flags.Count > 0) block["flags"] = TwinVectors.List(b.Flags.Order(StringComparer.Ordinal), f => f);
        if (b.Freeze is not null) block["freeze"] = b.Freeze;
        return block;
    }

    private static JsonObject Plain(BlockNode b) => new()
    {
        ["type"] = b.Type,
        ["params"] = new JsonObject(b.Parameters.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)p.Value.Trim().Trim('"')))),
        ["from"] = TwinVectors.List(b.Froms.Select(f => $"{f.RawBlock}.{f.RawOutput} -> {f.RawInput}{(f.Disabled ? " disabled" : string.Empty)}").Order(StringComparer.Ordinal), f => f),
    };
}
