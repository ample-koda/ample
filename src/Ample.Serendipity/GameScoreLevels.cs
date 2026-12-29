using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The levels of a game score (game/score.json, docs/game-score.md) as the States view edits them, the same rules as the web Playlist
/// (web/lib/game-score-model.mjs): a level is a number from 0 to 1 for a layer and a state that exist, rounded to hundredths; 0 takes the
/// level away. The new text keeps the file's key order with a two-space indent and must still pass <see cref="GameScoreDefinition.TryParse"/>.
/// </summary>
public static class GameScoreLevels
{
    /// <summary>The score file a project has when it has one.</summary>
    public const string DefaultPath = "game/score.json";

    /// <summary>The biggest score file that is read.</summary>
    public const int MostBytes = 1_000_000;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Gives the level of a layer in a state (0 when the state does not name it).</summary>
    /// <param name="definition">The score.</param>
    /// <param name="state">The state id.</param>
    /// <param name="layer">The layer id.</param>
    /// <returns>The level.</returns>
    public static double LevelOf(GameScoreDefinition definition, string state, string layer)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.States.FirstOrDefault(s => s.Id == state)?.Levels.GetValueOrDefault(layer) ?? 0;
    }

    /// <summary>Reads a level as it is typed ("0.5", "50 %", "0,5"), or null when it is not a number.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The level, or null.</returns>
    public static double? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        string t = text.Trim().Replace(',', '.');
        bool percent = t.EndsWith('%');
        if (percent) t = t[..^1].Trim();
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v)) return null;
        return percent ? v / 100 : v;
    }

    /// <summary>Gives why a level is not allowed, or null.</summary>
    /// <param name="definition">The score.</param>
    /// <param name="state">The state id.</param>
    /// <param name="layer">The layer id.</param>
    /// <param name="value">The level.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(GameScoreDefinition definition, string state, string layer, double value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!definition.States.Any(s => s.Id == state)) return $"There is no state \"{state}\" in the score.";
        if (!definition.Layers.Any(l => l.Id == layer)) return $"There is no layer \"{layer}\" in the score.";
        if (!double.IsFinite(value) || value < 0 || value > 1) return "A level is a number from 0 to 1.";
        return null;
    }

    /// <summary>Gives the score text with one level changed.</summary>
    /// <param name="json">The score text.</param>
    /// <param name="state">The state id.</param>
    /// <param name="layer">The layer id.</param>
    /// <param name="value">The level from 0 to 1 (0 takes it away).</param>
    /// <returns>The new text, or the reason it cannot be written.</returns>
    public static (string? Text, string? Error) WithLevel(string json, string state, string layer, double value)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (!GameScoreDefinition.TryParse(json, out GameScoreDefinition? before, out IReadOnlyList<string> problems) || before is null)
        {
            return (null, "The score has problems; fix it as text first: " + string.Join(" ", problems.Take(3)));
        }

        if (Problem(before, state, layer, value) is { } problem) return (null, problem);
        JsonNode? root;
        try
        {
            root = Ample.Core.Abstractions.StrictJson.Parse(json);
        }
        catch (JsonException ex)
        {
            return (null, "The score is not JSON: " + ex.Message);
        }

        if (root?["states"] is not JsonArray list || list.OfType<JsonObject>().FirstOrDefault(s => (string?)s["id"] == state) is not { } target)
        {
            return (null, $"There is no state \"{state}\" in the score.");
        }

        if (target["levels"] is not JsonObject levels)
        {
            levels = [];
            target["levels"] = levels;
        }

        if (value == 0) levels.Remove(layer);
        else levels[layer] = WebRounding.HalfUp(value * 100) / 100;
        string text = root.ToJsonString(Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        return GameScoreDefinition.TryParse(text, out _, out IReadOnlyList<string> after)
            ? (text, null)
            : (null, "The score would not be valid: " + string.Join(" ", after.Take(3)));
    }
}
