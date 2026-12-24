using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What kind of file a path is and who takes it, twin of web/lib/file-kinds.mjs.</summary>
public sealed class FileKindsTwin : TwinAdapter
{
    private static readonly System.Text.Json.JsonSerializerOptions AnyCase = new() { PropertyNameCaseInsensitive = true };

    /// <inheritdoc/>
    public override string Topic => "file-kinds";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["kinds"] = _ => TwinVectors.List(FileKinds.All, k => new JsonObject
        {
            ["id"] = k.Id,
            ["label"] = k.Label,
            ["ext"] = TwinVectors.List(k.Extensions, e => e),
            ["block"] = k.Block,
            ["param"] = k.Param,
        }),
        ["kindOf"] = a => FileKinds.KindOf(a.Word("path"), a.Flag("folder"))?.Id,
        ["accepts"] = a => FileKinds.Accepts(Parameter(a["param"]!), FileKinds.All.FirstOrDefault(k => k.Id == a.Text("kind"))),
        ["formatValue"] = a => FileKinds.FormatValue(a.Word("path")),
    };

    private static TemplateParameterSpec Parameter(JsonNode p) =>
        System.Text.Json.JsonSerializer.Deserialize<TemplateParameterSpec>(p.ToJsonString(), AnyCase)!;
}
