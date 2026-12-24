using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What Koda says by itself about a block or a selected text (web: <c>koda-context.mjs</c>).</summary>
public sealed class KodaExplainTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "koda-explain";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["block"] = a => Said(KodaExplain.Local(new KodaSubject("song.amplet", a.Word("block"), string.Empty), TwinSong.Parse(a.SongText()), TwinSong.Spec)),
        ["selection"] = a => Said(KodaExplain.Local(new KodaSubject("song.amplet", string.Empty, a.Word("selection")), a.Song(), TwinSong.Spec)),
    };

    private static JsonObject? Said(KodaLocalAnswer? answer) =>
        answer is null ? null : new JsonObject { ["title"] = answer.Title, ["text"] = answer.Text, ["more"] = answer.More };
}
