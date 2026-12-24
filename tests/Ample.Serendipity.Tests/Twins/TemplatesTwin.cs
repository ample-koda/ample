using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The templates of a project, twin of web/lib/template-model.mjs, block-header.mjs and template-suggest.mjs.</summary>
public sealed class TemplatesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "templates";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["blocks"] = a => TwinVectors.List(
            TemplateEdits.Blocks(a.Text("source")), b => new JsonObject { ["type"] = b.Type, ["name"] = b.Name, ["start"] = b.Start, ["end"] = b.End }),
        ["firstBar"] = a => TemplateEdits.FirstBar(a.Word("source")),
        ["settings"] = a => TwinVectors.List(ProjectTemplates.Read(a["template"]!.ToJsonString(), "t.json")!.Settings, s => new JsonObject
        {
            ["name"] = s.Name,
            ["label"] = s.Label,
            ["default"] = s.Default,
            ["off"] = s.Off,
            ["on"] = s.IsSwitch ? s.OnByDefault : null,
        }),
        ["problems"] = a => TwinVectors.List(ProjectTemplates.Problems(a["template"] as JsonObject), p => p),
        ["id"] = a => ProjectTemplates.IdOf(a.Word("name")),
        ["suggestions"] = a => TwinVectors.List(
            TemplatesPanelModel.Suggestions(a.Song()), s => new JsonObject { ["id"] = s.Id, ["title"] = s.Title, ["why"] = s.Why, ["kind"] = s.Kind }),
        ["endpoints"] = a => TwinVectors.List(TemplatesPanelModel.Endpoints(a.Text("source")), n => n),
    };
}
