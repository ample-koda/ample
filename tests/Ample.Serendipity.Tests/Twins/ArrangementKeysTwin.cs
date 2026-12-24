using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The arrow keys of the arrangement, twin of web/lib/arrangement-keys.mjs.</summary>
public sealed class ArrangementKeysTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "arrangement-keys";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["moved"] = a => Clip(ArrangementKeys.Moved(a.Whole("at"), a.Whole("length"), a.Whole("delta"))),
        ["resized"] = a => Clip(ArrangementKeys.Resized(a.Whole("at"), a.Whole("length"), a.Whole("delta"))),
        ["ruler"] = a => Range(ArrangementKeys.RulerStep(Chosen(a!["range"]), a.Whole("step"), a.Flag("shift"), a.Whole("lastBar"))),
    };

    private static JsonObject Clip((int At, int Length) clip) => new() { ["at"] = clip.At, ["length"] = clip.Length };

    private static LoopRange? Chosen(JsonNode? range) =>
        range is null ? null : LoopRange.Of(range.Whole("firstBar"), range.Whole("firstBar") + range.Whole("bars") - 1);

    private static JsonObject Range(LoopRange range) => new() { ["firstBar"] = range.Start, ["bars"] = range.End - range.Start + 1 };
}
