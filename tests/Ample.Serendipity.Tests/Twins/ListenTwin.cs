using System.Text.Json.Nodes;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What is listened to and which text lights up while it plays (web: <c>listen-highlight.mjs</c>, <c>listen-timing.mjs</c>, <c>listen-segments.mjs</c>).</summary>
public sealed class ListenTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "listen";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["audible"] = a => ListenModel.AudibleBlock(TwinSong.Parse(a.SongText()), TwinSong.Spec, a.Word("block")),
        ["span"] = a => ListenHighlight.BlockSpan(a.Word("text"), a.Word("block")) is { } s
            ? new JsonObject { ["from"] = s.From, ["to"] = s.To, ["open"] = s.Open, ["type"] = s.Type }
            : null,
        ["notesLines"] = a => TwinVectors.List(
            ListenHighlight.NotesLines(a.Word("text"), ListenHighlight.BlockSpan(a.Word("text"), a.Word("block"))!.Value),
            l => new JsonObject { ["from"] = l.From, ["to"] = l.To, ["literal"] = l.Literal }),
        ["tokens"] = a => TwinVectors.List(
            ListenHighlight.SoundingTokens(a.Word("text"), (0, a.Word("text").Length), a.Num("bar"), a.Whole("clipFirstBar"), a.Num("quartersPerBar")),
            m => a.Word("text")[m.From..m.To]),
        ["marks"] = Marks,
        ["loop"] = a => Loop(ListenModel.LoopOf(
            new ListenJob("bars", "out", a.Whole("first"), a.Whole("last"), string.Empty), a.Num("tempo"), a.Num("beatsPerBar"), TimeSpan.FromHours(10))),
    };

    // what sounds now; the lines of the block itself are the first mark
    private static JsonArray Marks(JsonObject a)
    {
        string text = a.Word("text");
        int first = a["clipFirstBar"] is null ? 1 : a.Whole("clipFirstBar");
        double quarters = a["quartersPerBar"] is null ? 4 : a.Num("quartersPerBar");
        IEnumerable<ListenMark> now = ListenHighlight.Marks(text, a.Word("block"), a.Num("bar"), first, quarters).Where(m => m.Now).OrderBy(m => m.From);
        return TwinVectors.List(now, m => new JsonObject { ["from"] = m.From, ["to"] = m.To, ["text"] = text[m.From..m.To] });
    }

    private static JsonObject? Loop((TimeSpan From, TimeSpan To)? loop) =>
        loop is { } l ? new JsonObject { ["start"] = l.From.TotalSeconds, ["end"] = l.To.TotalSeconds } : null;
}
