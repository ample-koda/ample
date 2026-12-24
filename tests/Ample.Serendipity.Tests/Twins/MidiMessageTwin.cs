using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>A short MIDI message, twin of web/lib/midi-message.mjs.</summary>
public sealed class MidiMessageTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "midi-message";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["read"] = a => Read(a),
        ["live"] = a => Live(a),
    };

    private static LiveMidiMessage? Message(JsonNode? a)
    {
        int raw = 0, shift = 0;
        foreach (int part in a.Items("bytes", b => b.GetValue<int>()))
        {
            raw |= part << shift;
            shift += 8;
        }

        return MidiDecoder.Read("port", raw, 0);
    }

    private static JsonObject Plain(string kind, LiveMidiMessage m, int value) => new() { ["kind"] = kind, ["number"] = m.Number, ["value"] = value, ["channel"] = m.Channel };

    // the web's older reader knows the pedal as a kind of its own and leaves out what it has no use for
    private static JsonObject? Read(JsonNode? a)
    {
        if (Message(a) is not { } m || !MidiDecoder.OnChannel(m, a.Whole("channel"))) return null;
        return m.Kind switch
        {
            LiveMidiKind.NoteOn => Plain("on", m, m.Value),
            LiveMidiKind.NoteOff => Plain("off", m, 0),
            LiveMidiKind.Control when m.Number == MidiDecoder.Sustain => Plain("sustain", m, m.Value >= 64 ? 127 : 0),
            LiveMidiKind.Control => Plain("control", m, m.Value),
            LiveMidiKind.Bend => Plain("bend", m, m.Value),
            LiveMidiKind.Program => new JsonObject { ["kind"] = "program", ["number"] = m.Value, ["value"] = 0, ["channel"] = m.Channel },
            _ => null,
        };
    }

    private static JsonObject? Live(JsonNode? a) => Message(a) is not { } m ? null : Plain(
        m.Kind switch
        {
            LiveMidiKind.NoteOn => "on",
            LiveMidiKind.NoteOff => "off",
            LiveMidiKind.PolyPressure => "pressure",
            LiveMidiKind.ChannelPressure => "channel-pressure",
            LiveMidiKind.Control => "control",
            LiveMidiKind.Program => "program",
            LiveMidiKind.Bend => "bend",
            LiveMidiKind.SongPosition => "position",
            LiveMidiKind.Clock => "clock",
            LiveMidiKind.Start => "start",
            LiveMidiKind.Continue => "continue",
            _ => "stop",
        },
        m,
        m.Value);
}
