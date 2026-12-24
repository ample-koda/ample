using System.Text.Json.Nodes;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The parts of a take that are heard, twin of web/lib/listen-segments.mjs.</summary>
public sealed class ListenSegmentsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "listen-segments";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["silentWindows"] = a => ListenSegments.SilentWindows(
            [.. a.Items("channels", Samples)], a.Whole("rate"), a.Num("windowMs", 10), a.Num("thresholdDb", -60)) is var (silent, window)
            ? new JsonObject { ["flags"] = TwinVectors.List(silent, s => s ? 1 : 0), ["windowSec"] = window } : null,
        ["playSegments"] = a => Play(a),
        ["takeTimeAt"] = a => TwinVectors.Of(ListenSegments.TakeTimeAt(a.Items("segments", s => (s.Num("from"), s.Num("to"))), a.Num("time"))),
    };

    // a channel is written as runs: [frames, level] with the sign of the level turning every frame
    private static float[] Samples(JsonNode channel) =>
        [.. channel.AsArray().SelectMany(r => Enumerable.Range(0, (int)r![0]!.GetValue<double>()).Select(i => (float)(i % 2 == 0 ? r[1]!.GetValue<double>() : -r[1]!.GetValue<double>())))];

    private static JsonObject Play(JsonObject a)
    {
        ListenSilence mode = a.Text("mode") switch { "edges" => ListenSilence.Edges, "gaps" => ListenSilence.Gaps, _ => ListenSilence.Original };
        (IReadOnlyList<(double From, double To)> segments, bool silent, double skipped) = ListenSegments.Play(
            ([.. a.Items("flags", f => f.GetValue<int>() != 0)], a.Num("windowSec")), (a.Num("start"), a.Num("end")), mode,
            a.Num("barSec", 2), a.Num("minGapSec", 2), a.Num("minGapBars", 1), a.Num("padSec", 0.15));
        return new()
        {
            ["segments"] = TwinVectors.List(segments, s => new JsonObject { ["from"] = s.From, ["to"] = s.To }),
            ["silent"] = silent,
            ["skipped"] = skipped,
        };
    }
}
