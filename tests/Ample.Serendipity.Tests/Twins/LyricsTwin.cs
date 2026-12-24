using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The lyrics editor, twin of web/app/lyrics-model.js.</summary>
public sealed class LyricsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "lyrics";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["tags"] = _ => TwinVectors.List(LyricsModel.Tags, t => t),
        ["parse"] = a => LyricsModel.Parse(a.Text("text")) is var (rows, bad) ? new JsonObject { ["rows"] = Rows(rows), ["bad"] = TwinVectors.List(bad, b => b) } : null,
        ["format"] = a => LyricsModel.Format(Read(a)),
        ["isSorted"] = a => LyricsModel.IsSorted(Read(a)),
        ["sortByTime"] = a => Rows(LyricsModel.SortByTime(Read(a))),
        ["checks"] = a => TwinVectors.List(
            LyricsModel.Checks(Read(a), a.Num("start"), a.Num("end"), a.Num("tempo"), a.Num("beatsPerBar"), a.Flag("first5s")),
            c => new JsonObject { ["row"] = c.Row, ["severity"] = c.Severity, ["message"] = c.Message }),
        ["currentRow"] = a => LyricsModel.CurrentRow(Read(a), a.Num("bar")),
        ["nextBar"] = a => TwinVectors.Of(LyricsModel.NextBar(Read(a), a.Num("start"))),
        ["import"] = a => Rows(LyricsModel.Import(a.Text("text"), a.Num("tempo"), a.Num("beatsPerBar"))),
        ["export"] = a => LyricsModel.ExportLrc(Read(a), a.Num("tempo"), a.Num("beatsPerBar")),
        ["lrcTime"] = a => LyricsModel.LrcTime(a.Num("seconds")),
    };

    private static List<LyricRow> Read(JsonObject a) => a.Items("rows", r => new LyricRow(r.Num("bar"), r.Word("text"), r.Flag("tag")));

    private static JsonArray Rows(IReadOnlyList<LyricRow> rows) =>
        TwinVectors.List(rows, r => new JsonObject { ["bar"] = r.Tag ? null : r.Bar, ["text"] = r.Text, ["tag"] = r.Tag });
}
