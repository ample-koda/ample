using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>A sequence file read: channels, patterns, the playlist and the lanes (web: <c>seq-model.mjs</c>).</summary>
public sealed class SequencesTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "sequences";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["read"] = a => Try(a.Word("text")),
        ["rows"] = a => TwinVectors.List(Read(a).Patterns, p => new JsonObject { ["name"] = p.Name, ["rows"] = TwinVectors.Map(Read(a).RowsOf(p), r => r) }),
        ["sourceBars"] = a => TwinVectors.List(a.Items("bars", TwinVectors.Number), bar => Read(a).SourceBar((int)bar)),
        ["size"] = a => new JsonObject { ["bars"] = SequenceReads.SongBars(Read(a)), ["tracks"] = SequenceReads.TrackCount(Read(a)) },
        ["check"] = a => TwinVectors.List(SequenceReads.Check(Read(a)), p => p),
        ["barsOfRow"] = a => TwinVectors.List(SequenceSteps.BarsOfRow(a.Text("row"), a.Whole("bars"), a.Whole("sixteenths", 16)), b => b),
        ["activity"] = a => TwinVectors.List(Lit(Read(a), a.Num("position"), a.Num("beatsPerBar", 4)).Order(StringComparer.Ordinal), c => c),
        ["program"] = a => SequencerChannels.ProgramOf(a.Text("text")),
        ["lanes"] = a => new JsonObject(SequenceLanes.Parse(a.Text("text"), a.Words("channels"))
            .Select(p => KeyValuePair.Create(p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), (JsonNode?)TwinVectors.List(p.Value, c => c)))),
    };

    private static SequenceFile Read(JsonNode a) => SequenceFile.Parse(a.Word("text"));

    private static IEnumerable<string> Lit(SequenceFile seq, double bar, double beats) =>
        SequenceReads.PlayingAt(seq, bar) is { } now ? SequenceReads.LitChannels(seq, now.Pattern, now.PatternBar, beats) : [];

    private static JsonObject? Try(string text)
    {
        try { return Parts(SequenceFile.Parse(text)); }
        catch (AmpleException) { return null; }
    }

    // what a file says, without its comments
    private static JsonObject Parts(SequenceFile file) => new()
    {
        ["channels"] = TwinVectors.List(
            file.Channels, c => new JsonObject { ["name"] = c.Name, ["type"] = c.Type, ["settings"] = TwinVectors.Map(c.Settings, v => v) }),
        ["patterns"] = TwinVectors.List(
            file.Patterns,
            p => new JsonObject { ["name"] = p.Name, ["bars"] = p.Bars, ["color"] = p.Color, ["from"] = p.From, ["rows"] = TwinVectors.Map(p.Rows, r => r) }),
        ["clips"] = TwinVectors.List(
            file.Clips, c => new JsonObject { ["pattern"] = c.Pattern, ["track"] = c.Track, ["at"] = c.At, ["bars"] = c.Bars }),
        ["sections"] = TwinVectors.List(
            file.Sections, x => new JsonObject { ["name"] = x.Name, ["at"] = x.At, ["bars"] = x.Bars, ["color"] = x.Color }),
        ["markers"] = TwinVectors.List(file.Markers, m => new JsonObject { ["name"] = m.Name, ["at"] = m.At }),
        ["loop"] = TwinVectors.List(file.Loop is { } loop ? [loop] : Array.Empty<SeqLoop>(), l => new JsonObject { ["at"] = l.At, ["bars"] = l.Bars }),
    };
}
