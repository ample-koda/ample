using System.Text.Json.Nodes;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What plays live and what plays from its take (web: <c>live-chain-model.mjs</c>).</summary>
public sealed class LiveChainTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "live-chain";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["plays"] = a => FuseCapabilities.Of(TwinSong.Spec, a.Word("type")).Kind switch
        {
            "notes or data" or "deprecated" => "no sound of its own",
            "take" => "take",
            _ => "live",
        },
        ["chain"] = a =>
        {
            FusePlan plan = FusePlan.For(TwinSong.Parse(a.SongText()), TwinSong.Spec, a.Word("block"))!;
            return new JsonObject { ["live"] = TwinVectors.List(plan.Live, b => b), ["source"] = plan.Source };
        },
        ["windowTypes"] = _ => TwinVectors.List(EffectWindow.Types.Order(StringComparer.Ordinal), t => t),
        ["window"] = a =>
        {
            AmpleDocument doc = TwinSong.Parse(a.SongText());
            return EffectWindow.Of(doc.Blocks.First(b => b.Name == a.Word("block")), doc.Blocks, a.Whole("version")) is { } w
                ? new JsonObject { ["first"] = w.At, ["end"] = w.At + w.Bars }
                : null;
        },
        ["compressorLaw"] = a => StreamingEffects.TakeReason("compressor", n => a.Fields("params").GetValueOrDefault(n, string.Empty)) is not null,
    };
}
