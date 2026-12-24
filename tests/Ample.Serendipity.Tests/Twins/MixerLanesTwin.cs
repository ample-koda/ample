using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The lanes of a mixer: the effects and the sends of an input, and what can drive a sidechain (web: <c>mixer-lanes.mjs</c>).</summary>
public sealed class MixerLanesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "mixer-lanes";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["lane"] = a => MixerLane.Of(Doc(a), TwinSong.Spec, a.Word("mixer"), a.Whole("index")) is not { } lane ? null : new JsonObject
        {
            ["source"] = lane.Source,
            ["effects"] = TwinVectors.List(lane.Effects, e => e),
            ["sends"] = TwinVectors.List(lane.Sends, s => s),
            ["into"] = $"{lane.Into}.{lane.IntoInput}",
            ["straight"] = lane.Straight,
        },
        ["send"] = a => SendEdits.Of(Doc(a), Lane(a), a.Word("kind")) is { } send ? new JsonObject { ["send"] = send.Send, ["level"] = send.Level } : null,
        ["keySources"] = a => TwinVectors.List(KeyEdits.Candidates(Doc(a), TwinSong.Spec, a.Word("block")), c => c.Block),
    };

    private static AmpleDocument Doc(JsonNode a) => TwinSong.Parse(a.SongText());

    private static MixerLane Lane(JsonNode a) => MixerLane.Of(Doc(a), TwinSong.Spec, a.Word("mixer"), a.Whole("index"))!;
}
