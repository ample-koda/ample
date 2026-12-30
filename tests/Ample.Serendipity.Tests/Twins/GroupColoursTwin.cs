using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The colours of the groups, twin of web/lib/group-colours.mjs (GroupColours, TimelineView.FamilyOf).</summary>
public sealed class GroupColoursTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "group-colours";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["at"] = a => Hex(GroupColours.At(a.Whole("index"))),
        ["family"] = a => TimelineView.FamilyOf(a.Word("type")),
        ["blocks"] = a => TwinVectors.List(a.Words("ask"), name => Hex(Colours(a).OfBlock(name))),
        ["groups"] = a => TwinVectors.List(a.Words("ask"), id => Hex(Colours(a).OfGroup(id))),
    };

    private static GroupColours Colours(JsonObject a) =>
        GroupColours.Of(a.Items("groups", g => new BoardGroup(g.Word("id"), g.Word("id"), g.Words("members"))));

    private static JsonValue? Hex(System.Windows.Media.Color? colour) => colour is { } c ? JsonValue.Create(BlockTints.Hex(c)) : null;
}
