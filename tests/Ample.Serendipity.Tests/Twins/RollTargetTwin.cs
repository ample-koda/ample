using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The clip that the piano roll shows for the chosen block (web: <c>roll-target.mjs</c>).</summary>
public sealed class RollTargetTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "roll-target";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["clip"] = a => RollTarget.ForSelection(TwinSong.Parse(a.SongText()), a.Word("selected"), null).Node is { Type: "midi-clip" } clip ? clip.Name : null,
    };
}
