using System.Text.Json.Nodes;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The tone of a note that no instrument plays, twin of web/lib/preview-tone.mjs.</summary>
public sealed class PreviewToneTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "preview-tone";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["tone"] = a =>
        {
            ISampleProvider tone = NotePreview.ToneOf(WaveFormat.CreateIeeeFloatWaveFormat(a.Whole("rate"), 1), a.Whole("pitch"), a.Whole("velocity"), a.Num("seconds"));
            float[] all = new float[(a.Whole("rate") * 31) + 1];
            int frames = tone.Read(all, 0, all.Length);
            return new JsonObject { ["frames"] = frames, ["samples"] = TwinVectors.List(all.Take(frames).Skip(a.Whole("from")).Take(48), s => TwinVectors.Of(s)) };
        },
    };
}
