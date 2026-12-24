using System.Text.Json.Nodes;
using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The freeze ladder and the seeds of a block, twin of web/lib/freeze-ladder.mjs.</summary>
public sealed class FreezeLadderTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "freeze-ladder";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["levels"] = _ => TwinVectors.List(FreezeLadder.Levels, l => new JsonArray(l.Level, l.Label, l.Meaning)),
        ["level"] = a => FreezeLadder.LevelOf(Block(a)),
        ["change"] = a => Changed(a),
        ["seedLabel"] = a => FreezeLadder.SeedLabel(a.Word("name")),
        ["outcomeLabel"] = a => FreezeLadder.OutcomeLabel(a.Word("outcome")),
        ["seedWarning"] = a => FreezeLadder.SeedWarning(a.Word("level")),
        ["parseSeed"] = a => FreezeLadder.ParseSeed(a.Text("text"))?.ToString(CultureInfo.InvariantCulture),
    };

    private static string Song(JsonNode? a) =>
        $"ample 3\ntempo 120\nace-music song{string.Concat(a.Words("flags").Select(f => " " + f))}{(a.Text("freeze") is { } f ? " freeze " + f : string.Empty)} {{\n}}\n";

    private static BlockNode Block(JsonNode? a) => TwinSong.Parse(Song(a)).Blocks[0];

    private static JsonObject Changed(JsonNode? a)
    {
        string text = Song(a);
        (string? next, string? error) = FreezeLadder.WithLevel(TwinSong.Parse(text), text, "song", a.Word("level"), TwinSong.Parse);
        if (next is null) throw new InvalidOperationException(error);
        BlockNode block = TwinSong.Parse(next).Blocks[0];
        return new JsonObject { ["baked"] = block.Flags.Contains("bake"), ["freeze"] = block.Freeze };
    }
}
