using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The lines of the Playlist from the blocks of a song (web: <c>playlist-model.mjs</c>).</summary>
public sealed class PlaylistTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "playlist";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["kind"] = a => JsonNamingPolicy.CamelCase.ConvertName(PlaylistModel.KindOf(a.Word("type"), TwinSong.Spec.Templates[a.Word("type")]).ToString()),
        ["lines"] = a => Layout(PlaylistModel.Derive(
            TwinSong.Parse(a.SongText()),
            TwinSong.Spec,
            a.Items("groups", g => new BoardGroup(g.Word("id"), g.Text("title") ?? string.Empty, g.Words("members"))),
            new PlaylistViewLines(a.Fields("names").ToDictionary(StringComparer.Ordinal), a.Words("order")))),
    };

    private static JsonObject Layout(PlaylistLayout p) => new()
    {
        ["lines"] = TwinVectors.List(p.Lines, Line),
        ["tail"] = Names(p.Tail),
        ["terminals"] = Names(p.Terminals),
        ["loose"] = TwinVectors.List(
            p.Loose,
            l => l.Reader is { } by
                ? new JsonObject { ["block"] = l.Block, ["reason"] = l.Reason, ["reader"] = by }
                : new JsonObject { ["block"] = l.Block, ["reason"] = l.Reason }),
        ["groups"] = TwinVectors.List(p.Groups, g => new JsonObject { ["title"] = g.Title, ["custom"] = g.Custom, ["partial"] = g.Partial, ["lines"] = Names(g.Lines) }),
        ["links"] = TwinVectors.List(
            p.Links,
            l => new JsonObject { ["kind"] = l.Kind, ["from"] = l.From, ["to"] = l.To, ["fromLine"] = l.FromLine, ["toLine"] = l.ToLine }),
    };

    private static JsonObject Line(PlaylistLine l) => new()
    {
        ["id"] = l.Id,
        ["name"] = l.Name,
        ["custom"] = l.CustomName,
        ["terminal"] = l.Terminal,
        ["port"] = l.Port,
        ["chain"] = Names(l.Chain),
        ["sources"] = TwinVectors.List(l.Sources, s => new JsonObject { ["block"] = s.Block, ["pre"] = Names(s.Pre) }),
        ["noteSides"] = TwinVectors.List(l.NoteSides, n => new JsonObject { ["instrument"] = n.Instrument, ["steps"] = Names(n.Steps) }),
        ["lanes"] = Names(l.Lanes),
        ["group"] = l.Group,
        ["shared"] = Names(l.SharedNotes),
        ["clips"] = TwinVectors.List(l.Clips, Clip),
    };

    private static JsonObject Clip(PlaylistClip c)
    {
        JsonObject clip = new() { ["block"] = c.Block, ["index"] = c.Index, ["at"] = c.At, ["length"] = c.Length, ["name"] = c.Name, ["implicit"] = c.Implicit };
        if (c.Silent.Count > 0) clip["silent"] = TwinVectors.List(c.Silent, s => new JsonObject { ["at"] = s.At, ["length"] = s.Length, ["by"] = Names(s.By) });
        return clip;
    }

    private static JsonArray Names(IEnumerable<string> names) => TwinVectors.List(names, n => n);
}
