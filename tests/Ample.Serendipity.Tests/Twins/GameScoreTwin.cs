using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The levels of a game score (web: <c>game-score-model.mjs</c>).</summary>
public sealed class GameScoreTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "game-score";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["level"] = a => GameScoreLevels.LevelOf(Score(a), a.Word("state"), a.Word("layer")),
        ["problem"] = a => GameScoreLevels.Problem(Score(a), a.Word("state"), a.Word("layer"), Value(a)),
        ["withLevel"] = a => GameScoreLevels.WithLevel(a["score"]!.ToJsonString(), a.Word("state"), a.Word("layer"), Value(a)) is (string text, _) ? text : null,
    };

    private static double Value(JsonObject a) => a["value"] is JsonValue v && v.TryGetValue(out string? word) ? double.Parse(word, System.Globalization.CultureInfo.InvariantCulture) : a.Num("value");

    private static GameScoreDefinition Score(JsonObject a) =>
        GameScoreDefinition.TryParse(a["score"]!.ToJsonString(), out GameScoreDefinition? score, out IReadOnlyList<string> problems) && score is not null
            ? score
            : throw new InvalidOperationException(string.Join(' ', problems));
}
