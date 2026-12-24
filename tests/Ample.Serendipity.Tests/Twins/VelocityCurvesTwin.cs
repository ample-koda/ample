using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What a velocity becomes under the touch of a device, twin of velocityTable in web/lib/midi-devices.mjs.</summary>
public sealed class VelocityCurvesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "velocity-curves";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["table"] = a =>
        {
            byte[] table = VelocityCurves.Table(a.Word("curve"));
            return TwinVectors.List(a["at"]!.AsArray(), v => JsonValue.Create((int)table[v!.GetValue<int>()]));
        },
    };
}
