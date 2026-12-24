using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The log of a song, twin of web/lib/log-view.mjs.</summary>
public sealed class SongLogTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "song-log";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["rows"] = a => TwinVectors.List(SongLogModel.Rows(a.Items("events", Event), a.Words("shown").ToHashSet(StringComparer.Ordinal)), Row),
        ["counts"] = a => new JsonObject(SongLogModel.Counts(a.Items("events", Event)).Where(c => c.Key != "error").Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))),
    };

    private static LogEvent Event(JsonNode e) => new(
        e.Whole("seq"),
        e.Word("level") switch { "warning" => EventLevel.Warning, "info" => EventLevel.Info, "debug" => EventLevel.Debug, _ => EventLevel.Trace },
        "site",
        e["line"] is null ? null : new SourceSite(e.Text("origin") ?? "song", e.Whole("line"), e.Whole("col"), e.Whole("col")),
        e.Text("code"),
        e.Word("message"),
        null,
        e["context"]?.ToJsonString(),
        []);

    private static JsonObject Row(SongLogRow r) => r.Budget
        ? new() { ["budget"] = true, ["level"] = r.Level, ["text"] = r.Text }
        : new() { ["level"] = r.Level, ["where"] = r.Where, ["text"] = r.Text, ["count"] = r.Count, ["line"] = r.Line };
}
