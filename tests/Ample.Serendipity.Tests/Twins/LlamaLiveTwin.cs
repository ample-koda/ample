using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The Delay Llama as a live voice (web: <c>llama-stream.mjs</c>, <c>clientside-delay-llama.mjs</c>).</summary>
public sealed class LlamaLiveTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "llama-live";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["formant"] = a => LlamaStream.Formant(a.Whole("index"), a.Num("vowel")),
        ["settings"] = a =>
        {
            Dictionary<string, string> values = a.Fields("params").ToDictionary(StringComparer.Ordinal);
            return JsonSerializer.SerializeToNode(LlamaSettings.From(values.GetValueOrDefault, a.Whole("version")), JsonSerializerOptions.Web);
        },
        ["play"] = Play,
    };

    private static JsonObject Play(JsonObject a)
    {
        LlamaStream stream = new(a.Whole("rate"));
        float[] left = new float[a.Whole("frames")], right = new float[left.Length];
        stream.Apply(Settings(stream.Settings, a["settings"]));
        int at = 0;
        void Until(int end)
        {
            stream.Render(left.AsSpan(at, end - at), right.AsSpan(at, end - at));
            at = end;
        }

        foreach (JsonNode e in a.Items("played", e => e))
        {
            Until(e.Whole("at"));
            if (e["on"] is not null) stream.NoteOn(e.Whole("on"), e.Whole("velocity"));
            if (e["off"] is not null) stream.NoteOff(e.Whole("off"));
            if (e["bend"] is not null) stream.Bend(e.Num("bend"));
            if (e["settings"] is { } next) stream.Apply(Settings(stream.Settings, next));
        }

        Until(left.Length);
        return new JsonObject { ["left"] = Some(left), ["right"] = Some(right) };
    }

    // the settings that a case changes, over the ones the voice has
    private static LlamaSettings Settings(LlamaSettings now, JsonNode? change)
    {
        JsonObject all = JsonSerializer.SerializeToNode(now, JsonSerializerOptions.Web)!.AsObject();
        foreach ((string name, JsonNode? value) in change!.AsObject()) all[name] = value?.DeepClone();
        return all.Deserialize<LlamaSettings>(JsonSerializerOptions.Web)!;
    }

    private static JsonArray Some(float[] side) => TwinVectors.List(side.Where((_, i) => i % 97 == 0), v => TwinVectors.Of((double)v));
}
