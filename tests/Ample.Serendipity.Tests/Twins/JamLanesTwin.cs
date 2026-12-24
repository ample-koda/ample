using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The lanes under the Jam roll, twin of web/lib/jam-lane-model.mjs.</summary>
public sealed class JamLanesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "jam-lanes";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["parts"] = a => TwinVectors.List(
            JamLanes.PartsOf(Song(a).Blocks.Single(b => b.Name == a.Word("block"))),
            p => new JsonObject { ["at"] = p.At, ["length"] = p.Length, ["name"] = p.Name }),
        ["after"] = a => TwinVectors.List(JamLanes.BlocksAfter(Song(a), a.Word("block")), b => b.Name),
    };

    private static AmpleDocument Song(JsonObject a) => TwinSong.Parse(a.SongText());
}
