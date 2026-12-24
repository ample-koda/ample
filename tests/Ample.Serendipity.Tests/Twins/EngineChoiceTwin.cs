using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The engine field of the ACE blocks, twin of web/lib/engine-choice.mjs.</summary>
public sealed class EngineChoiceTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "engine-choice";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["parse"] = a => EngineChoice.Parse(a.Text("text")) is var (route, model) ? new JsonObject { ["route"] = route, ["model"] = model } : null,

        // the caller of the web writes the quotes
        ["format"] = a => EngineChoice.Format(a.Text("route"), a.Text("model")).Trim('"'),
        ["problem"] = a => EngineChoice.Problem(a.Word("route"), a.Word("model"), Servers(a["servers"]!)),
    };

    private static EngineServers Servers(JsonNode s) =>
        new(s.Flag("configured"), s.Flag("connected"), s.Items("models", m => (m.Word("file"), m.Flag("local"), m.Flag("faer"))));
}
