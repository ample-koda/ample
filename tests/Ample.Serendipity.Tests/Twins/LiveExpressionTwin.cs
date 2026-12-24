using System.Text.Json.Nodes;
using Ample.Audio.Live;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What the modulation wheel and pressure do to a live sound, twin of web/lib/live-expression.mjs.</summary>
public sealed class LiveExpressionTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "live-expression";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["vibratoDepth"] = a => LiveExpression.VibratoDepth(a.Whole("value")),
        ["vibrato"] = a => LiveExpression.Vibrato(a.Num("depth"), a.Num("phase")),
        ["pressureGain"] = a => LiveExpression.PressureGain(a.Whole("value")),
        ["pressureBend"] = a => LiveExpression.PressureBend(a.Whole("value")),
        ["pressureBrightness"] = a => LiveExpression.PressureBrightness(a.Whole("value")),
        ["pressureLowPass"] = a => LiveExpression.PressureLowPass(a.Whole("value")),
        ["ratio"] = a => LiveExpression.Ratio(a.Num("semitones")),
        ["bend"] = a => LiveExpression.Bend(a.Num("semitones")),
    };
}
