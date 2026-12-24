using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The joins of a loop, twin of web/lib/seam-windows.mjs and region-chain.mjs.</summary>
public sealed class SeamsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "seams";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["windows"] = a => TwinVectors.List(
            SeamPreview.Find([.. a.Items("channels", Runs)], a.Whole("rate")),
            w => new JsonObject { ["from"] = w.From, ["to"] = w.To }),
        ["sum"] = a => TwinVectors.List(
            SeamPreview.Sum([.. a.Items("a", Samples)], [.. a.Items("b", Samples)]),
            c => TwinVectors.List(c, v => (double)v)),
        ["source"] = a => SeamPreview.RegionSource(TwinSong.Parse(SongText(a)), a.Word("block")) ?? string.Empty,
    };

    // a channel as runs of one value: [[count, value], ...]
    private static float[] Runs(JsonNode channel) =>
        [.. channel.AsArray().SelectMany(run => Enumerable.Repeat((float)TwinVectors.Number(run![1]!), (int)TwinVectors.Number(run[0]!)))];

    private static float[] Samples(JsonNode channel) => [.. channel.AsArray().Select(v => (float)TwinVectors.Number(v!))];

    private static string SongText(JsonObject a)
    {
        StringBuilder text = new("ample 3\n");
        foreach (JsonNode b in a.Items("blocks", n => n))
        {
            text.Append(b.Word("type")).Append(' ').Append(b.Word("name")).Append(" {\n");
            foreach (JsonNode f in b.Items("froms", n => n))
            {
                text.Append(CultureInfo.InvariantCulture, $"  from {f.Word("block")}.{f.Word("output")} -> {f.Word("input")}{(f.Flag("disabled") ? " disabled" : string.Empty)}\n");
            }

            text.Append("}\n");
        }

        return text.ToString();
    }
}
