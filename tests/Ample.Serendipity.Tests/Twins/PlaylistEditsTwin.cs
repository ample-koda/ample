using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What the menus of the Playlist offer for a line, and the blocks it is made of (web: <c>playlist-edits.mjs</c>).</summary>
public sealed class PlaylistEditsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "playlist-edits";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["effectTypes"] = _ => Names(PlaylistChoices.EffectTypes(TwinSong.Spec)),
        ["sourceTypes"] = _ => Names(PlaylistChoices.SourceTypes(TwinSong.Spec)),
        ["targets"] = a => Names(PlaylistChoices.Targets(Doc(a), Line(a))),
        ["sendTargets"] = a => Names(PlaylistChoices.SendTargets(Doc(a), Line(a))),
        ["ownBlocks"] = a => Names(PlaylistChoices.OwnBlocks(Line(a)).Order(StringComparer.Ordinal)),
    };

    private static AmpleDocument Doc(JsonObject a) => TwinSong.Parse(a.SongText());

    private static PlaylistLayout Layout(JsonObject a) => PlaylistModel.Derive(Doc(a), TwinSong.Spec);

    private static PlaylistLine Line(JsonObject a) => Layout(a).Lines.First(l => l.Chain.Contains(a.Word("line")) || l.Sources.Any(s => s.Block == a.Word("line")));

    private static JsonArray Names(IEnumerable<string> names) => TwinVectors.List(names, n => n);
}
