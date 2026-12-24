using System.Globalization;
using System.Text.Json;

namespace Ample.Serendipity.MidiLive;

/// <summary>What a button does to its target.</summary>
public enum ButtonPress
{
    /// <summary>Every press changes it.</summary>
    Toggle,

    /// <summary>It is on while the button is down.</summary>
    Momentary,
}

/// <summary>Where a mapping is kept.</summary>
public enum LearnScope
{
    /// <summary>In the project; it counts before a global one.</summary>
    Project,

    /// <summary>With the person, for every project: actions and the knobs of the chosen block.</summary>
    Global,
}

/// <summary>A control that is tied to a target, with everything the file says about it. The control itself is the key it is kept under (<see cref="ControlKeys"/>).</summary>
/// <param name="Target">The parameter or the action.</param>
public sealed record MidiMapping(LearnTarget Target)
{
    private const int MostText = 200;
    private const int MostExtra = 8;
    private const int LongestField = 40;
    private static readonly string[] Known = ["block", "name", "command", "chosen", "level", "encoding", "takeover", "device", "min", "max", "invert", "press"];

    /// <summary>Gets how the values are counted and taken over.</summary>
    public KnobMode Mode { get; init; } = KnobMode.Default;

    /// <summary>Gets the name of the device, or null for any device.</summary>
    public string? Device { get; init; }

    /// <summary>Gets the lowest place, 0 to 1 over the range of the parameter.</summary>
    public double Min { get; init; }

    /// <summary>Gets the highest place, 0 to 1; above <see cref="Min"/>.</summary>
    public double Max { get; init; } = 1;

    /// <summary>Gets a value indicating whether the control goes the other way.</summary>
    public bool Invert { get; init; }

    /// <summary>Gets what a button does; null for a knob, and for a note or an action that is a <see cref="ButtonPress.Toggle"/>, their default.</summary>
    public ButtonPress? Press { get; init; }

    /// <summary>Gets the simple fields of the file this version does not know: they are written back.</summary>
    public IReadOnlyList<(string Name, string Json)> Extra { get; init; } = [];

    /// <summary>Whether a range can be used.</summary>
    /// <param name="min">The lowest place.</param>
    /// <param name="max">The highest place.</param>
    /// <returns>True when both are places and the highest is above the lowest.</returns>
    public static bool IsRange(double min, double max) => min >= 0 && max <= 1 && min < max;

    /// <summary>Reads the fields of a mapping. A field with a value that cannot be is the default; without a target there is no mapping.</summary>
    /// <param name="from">The object.</param>
    /// <returns>The mapping, or null.</returns>
    public static MidiMapping? Read(JsonElement from)
    {
        if (from.ValueKind != JsonValueKind.Object || TargetOf(from) is not { } target) return null;
        double min = Number(from, "min") is { } low && low > 0 && low < 1 ? low : 0, max = Number(from, "max") is { } high && high > 0 && high < 1 ? high : 1;
        if (!IsRange(min, max)) (min, max) = (0, 1);
        string device = Text(from, "device");
        List<(string Name, string Json)> extra = [];
        foreach (JsonProperty p in from.EnumerateObject())
        {
            if (Known.Contains(p.Name) || p.Name.Length > LongestField || extra.Count >= MostExtra || extra.Exists(e => e.Name == p.Name)) continue;
            bool simple = p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number
                || (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length <= MostText);
            if (simple) extra.Add((p.Name, p.Value.GetRawText()));
        }

        KnobEncoding encoding = KnobEncodings.Read(Text(from, "encoding")) ?? KnobMode.Default.Encoding;
        return new MidiMapping(target)
        {
            Mode = new(encoding, KnobEncodings.ReadTakeover(Text(from, "takeover")) ?? KnobMode.Default.Takeover),
            Device = device.Length is > 0 and <= MostText ? device : null,
            Min = min,
            Max = max,
            Invert = from.TryGetProperty("invert", out JsonElement invert) && invert.ValueKind == JsonValueKind.True,
            Press = Text(from, "press") switch { "toggle" => ButtonPress.Toggle, "momentary" => ButtonPress.Momentary, _ => null },
            Extra = extra,
        };
    }

    /// <summary>Writes the fields inside an object; what is the default is left out.</summary>
    /// <param name="json">The writer.</param>
    public void Write(Utf8JsonWriter json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Target.Command is { } command)
        {
            json.WriteString("command", command);
        }
        else if (Target.Chosen is { } knob)
        {
            json.WriteNumber("chosen", knob);
        }
        else if (Target.Level is { } level)
        {
            json.WriteString("level", level);
        }
        else
        {
            json.WriteString("block", Target.Block);
            json.WriteString("name", Target.Name);
        }

        if (Mode.Encoding != KnobMode.Default.Encoding) json.WriteString("encoding", KnobEncodings.Word(Mode.Encoding));
        if (Mode.Takeover != KnobMode.Default.Takeover) json.WriteString("takeover", KnobEncodings.Word(Mode.Takeover));
        if (Device is { } device) json.WriteString("device", device);
        if (Min != 0) json.WriteNumber("min", Min);
        if (Max != 1) json.WriteNumber("max", Max);
        if (Invert) json.WriteBoolean("invert", true);
        if (Press is { } press) json.WriteString("press", press == ButtonPress.Toggle ? "toggle" : "momentary");
        foreach ((string name, string raw) in Extra)
        {
            json.WritePropertyName(name);
            json.WriteRawValue(raw);
        }
    }

    /// <summary>Where the control would stand for a place of the parameter.</summary>
    /// <param name="place">The place, 0 to 1 over the range of the parameter.</param>
    /// <returns>0 to 1 over the travel of the control.</returns>
    public double TravelOf(double place)
    {
        double part = Math.Clamp((place - Min) / (Max - Min), 0, 1);
        return Invert ? 1 - part : part;
    }

    /// <summary>The place of the parameter for a control.</summary>
    /// <param name="travel">0 to 1 over the travel of the control.</param>
    /// <returns>The place, from <see cref="Min"/> to <see cref="Max"/>.</returns>
    public double PlaceOf(double travel) => Min + (Math.Clamp(Invert ? 1 - travel : travel, 0, 1) * (Max - Min));

    private static LearnTarget? TargetOf(JsonElement from)
    {
        string block = Text(from, "block"), name = Text(from, "name");
        if (block.Length is > 0 and <= MostText && name.Length is > 0 and <= MostText) return new LearnTarget(block, name);
        if (LearnTarget.For(Text(from, "command")) is { } command) return command;
        if (LearnTarget.OfLevel(Text(from, "level")) is { } level) return level;
        bool knob = from.TryGetProperty("chosen", out JsonElement chosen) && chosen.ValueKind == JsonValueKind.Number;
        return knob && chosen.TryGetInt32(out int number) ? LearnTarget.OfChosen(number) : null;
    }

    private static string Text(JsonElement of, string name) =>
        of.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static double? Number(JsonElement of, string name) =>
        of.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) ? number : null;
}

/// <summary>The keys controls are kept under: "channel:controller" for a knob, fader or button, "n:channel:note" for a pad or key.</summary>
public static class ControlKeys
{
    /// <summary>The key of a controller.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="cc">The controller.</param>
    /// <returns>The key.</returns>
    public static string Cc(int channel, int cc) => string.Create(CultureInfo.InvariantCulture, $"{channel}:{cc}");

    /// <summary>The key of a note.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="note">The note.</param>
    /// <returns>The key.</returns>
    public static string Note(int channel, int note) => string.Create(CultureInfo.InvariantCulture, $"n:{channel}:{note}");

    /// <summary>Reads a key.</summary>
    /// <param name="key">The key.</param>
    /// <returns>Whether it is a note, the channel and the number; null for anything else.</returns>
    public static (bool Note, int Channel, int Number)? Read(string? key)
    {
        string[] parts = (key ?? string.Empty).Split(':');
        bool note = parts.Length == 3 && parts[0] == "n";
        if (parts.Length != 2 && !note) return null;
        if (!int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out int channel) || channel is < 1 or > 16) return null;
        if (!int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number is < 0 or > 127) return null;
        return (note, channel, number);
    }

    /// <summary>The MIDI message of a key as a person reads it: "CC 21, channel 1".</summary>
    /// <param name="key">The key.</param>
    /// <returns>The text.</returns>
    public static string Address(string key)
    {
        if (Read(key) is not { } k) return key;
        string message = k.Note ? $"Note {VirtualKeys.PitchName(k.Number)} ({k.Number})" : $"CC {k.Number}";
        return $"{message}, channel {k.Channel}";
    }
}
