using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The controls that can steer a parameter and the range of a lane, twin of web/lib/control-choices.mjs.</summary>
public sealed class ControlChoicesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "control-choices";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["controls"] = a => TwinVectors.List(
            ControlSteering.Controls(TwinSong.Parse(a.SongText()), TwinSong.Spec, a.Text("except")),
            c => new JsonObject { ["block"] = c.Block, ["output"] = c.Output, ["type"] = c.Type, ["label"] = c.Label }),
        ["steeredBy"] = a => ControlSteering.Current(TwinSong.Parse(a.SongText()), a.Word("block"), a.Word("parameter")) is { } c
            ? new JsonObject { ["block"] = c.Block, ["output"] = c.Output }
            : null,
        ["range"] = a => new ControlLine(1, a.Text("unit"), [.. a.Items("values", v => (int)TwinVectors.Number(v))], 100).Range() is var (low, high)
            ? new JsonObject { ["low"] = low, ["high"] = high }
            : null,
    };
}
