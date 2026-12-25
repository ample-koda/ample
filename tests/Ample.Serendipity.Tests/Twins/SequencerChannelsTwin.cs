using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The settings of a sequencer channel, twin of web/lib/seq-channel-model.mjs and web/lib/gm-programs.mjs.</summary>
public sealed class SequencerChannelsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "sequencer-channels";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["settings"] = a => TwinVectors.List(SequencerChannels.SettingsOf(a.Word("type")), s => new JsonObject
        {
            ["key"] = s.Key,
            ["label"] = s.Label,
            ["fallback"] = s.Fallback,
            ["min"] = SequenceEdits.RangeOf(s.Key)?.Min,
            ["max"] = SequenceEdits.RangeOf(s.Key)?.Max,
            ["whole"] = SequenceEdits.RangeOf(s.Key)?.Whole is true ? true : null,
            ["options"] = s.Options is null ? null : TwinVectors.List(s.Options, o => o),
        }),
        ["changes"] = a => SequencerChannels.Changes(Channel(a), a.Fields("typed")) is var (changes, error) && error is null
            ? new JsonObject { ["changes"] = new JsonObject(changes.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))) }
            : new JsonObject { ["error"] = SequencerChannels.Changes(Channel(a), a.Fields("typed")).Error },
        ["drop"] = a => SequencerChannels.DropKey(Channel(a), a.Word("path"), a.Flag("folder")) is ({ } key, _)
            ? new JsonObject { ["key"] = key }
            : new JsonObject { ["problem"] = SequencerChannels.DropKey(Channel(a), a.Word("path"), a.Flag("folder")).Problem },
        ["program"] = a => SequencerChannels.ProgramOf(a.Text("text")),
        ["noSound"] = a => SequencerChannels.NoSound(Channel(a)) is ({ } mark, { } tip) ? new JsonObject { ["mark"] = mark, ["tip"] = tip } : null,
        ["auditionPitch"] = a => SequencerChannels.AuditionPitch(Channel(a)),
    };

    private static SeqChannel Channel(JsonNode? a) => new(a!["channel"].Word("name"), a["channel"].Word("type"), a["channel"].Fields("settings"));
}
