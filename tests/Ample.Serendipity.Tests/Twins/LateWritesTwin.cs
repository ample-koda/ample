using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The write a knob owes when a take ends while it moves, twin of web/lib/late-writes.mjs.</summary>
public sealed class LateWritesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "late-writes";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["run"] = Run,
    };

    private static JsonArray Run(JsonObject a)
    {
        LateWrites late = new();
        JsonArray answers = [];
        foreach (JsonNode? step in a["steps"]!.AsArray())
        {
            if (step!["ended"] is JsonArray ended) late.Ended(ended.Select(k => new KeyValuePair<string, string>(k!.Word("knob"), k!.Word("value"))));
            if (step["moved"] is { } moved) late.Moved(moved.GetValue<string>());
            if (step["clear"] is not null) late.Clear();
            if (step["drops"] is { } drops) answers.Add(late.Drops(drops.Word("knob"), drops.Word("value")));
        }

        return answers;
    }
}
