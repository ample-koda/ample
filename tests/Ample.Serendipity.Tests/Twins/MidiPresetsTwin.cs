using System.Text.Json.Nodes;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>Presets of mappings and pads, twin of web/lib/midi-presets.mjs.</summary>
public sealed class MidiPresetsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "midi-presets";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["read"] = Read,
        ["fit"] = Fit,
        ["said"] = a => MidiPresets.Said(a.Whole("used"), a.Whole("total") - a.Whole("used"), a.Word("what")),
    };

    private static JsonObject Read(JsonObject a)
    {
        (PadPreset? pads, MappingPreset? mappings, string? error) = MidiPresets.Read(a.Word("text"));
        if (pads is not null)
        {
            JsonNode written = JsonNode.Parse(MidiPresets.Write(pads))!;
            return new JsonObject
            {
                ["kind"] = "pads",
                ["name"] = pads.Name,
                ["layout"] = pads.Layout,
                ["items"] = written["pads"]!.DeepClone(),
                ["total"] = pads.Pads.Count + pads.Skipped,
            };
        }

        if (mappings is null) return new JsonObject { ["error"] = error };
        JsonNode text = JsonNode.Parse(MidiPresets.Write(mappings))!;
        return new JsonObject
        {
            ["kind"] = "mappings",
            ["name"] = mappings.Name,
            ["device"] = mappings.Device,
            ["items"] = text["mappings"]!.DeepClone(),
            ["total"] = mappings.Mappings.Count + mappings.Skipped,
        };
    }

    // the kit of the Studio finds a voice by its name; a drum of General MIDI stays its note
    private static JsonObject Fit(JsonObject a)
    {
        HashSet<string> voices = [.. a.Words("voices")];
        JsonObject pads = [];
        List<JsonNode> items = a.Items("items", n => n);
        foreach (PresetPad pad in MidiPresets.Fitting([.. items.Select(n => new PresetPad(n.Whole("note"), n.Text("drum"), n["pitch"] is null ? null : n.Whole("pitch")))], voices))
        {
            pads[pad.Note.ToString(System.Globalization.CultureInfo.InvariantCulture)] = pad.Drum is { } drum ? new JsonObject { ["drum"] = drum } : new JsonObject { ["pitch"] = pad.Pitch };
        }

        return new JsonObject { ["pads"] = pads, ["used"] = pads.Count };
    }
}
