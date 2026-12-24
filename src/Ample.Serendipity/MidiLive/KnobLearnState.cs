using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>What a control can do: turn a parameter of a block, turn a knob of whatever block is chosen, or run an action of the Studio.</summary>
/// <param name="Block">The block; empty for the others.</param>
/// <param name="Name">The parameter; empty for the others.</param>
public sealed record LearnTarget(string Block, string Name)
{
    /// <summary>The action that changes between one plugin for song and keys and a copy for the keys (<see cref="PluginKeysChoice.Toggle"/>).</summary>
    public const string PluginKeys = "pluginKeys";

    /// <summary>How many knobs of the chosen block there are.</summary>
    public const int ChosenKnobs = 8;

    /// <summary>Gets the actions a control can run, with their names.</summary>
    public static IReadOnlyList<(string Command, string Label)> Commands { get; } =
    [
        ("play", "Play"), ("stop", "Stop"), ("record", "Record"), ("metronome", "Metronome"), ("previousBlock", "Previous block"), ("nextBlock", "Next block"),
        (PluginKeys, PluginKeysChoice.Title),
    ];

    /// <summary>Gets the action, or null.</summary>
    public string? Command { get; init; }

    /// <summary>Gets the knob of the chosen block, 1 to <see cref="ChosenKnobs"/>, or null.</summary>
    public int? Chosen { get; init; }

    /// <summary>Gets the volume of the Studio it turns (<see cref="StudioLevel.Key"/>), or null.</summary>
    public string? Level { get; init; }

    /// <summary>Gets a value indicating whether it is no part of a song, so it can be kept with the person.</summary>
    public bool IsGlobal => Command is not null || Chosen is not null || Level is not null;

    /// <summary>Gets the key of the target ("block.name", "command:play", "chosen:3" or "level:keysVolume").</summary>
    public string Key => Command is { } command ? "command:" + command : Chosen is { } knob ? "chosen:" + knob.ToString(CultureInfo.InvariantCulture)
        : Level is { } level ? "level:" + level : Block + "." + Name;

    /// <summary>Gets the target as a person reads it.</summary>
    public string Label => Command is { } command ? Commands.FirstOrDefault(c => c.Command == command).Label ?? command + " (unknown action)"
        : Chosen is { } knob ? "knob " + knob.ToString(CultureInfo.InvariantCulture) + " of the chosen block"
        : Level is { } level ? StudioLevel.Find(level)?.Name ?? level : $"{Name} of {Block}";

    /// <summary>Gets the target as learning names it.</summary>
    internal LearnItem Item => new(Key, Label, Command is null ? LearnShape.Knob : LearnShape.Action);

    /// <summary>The target of an action. One that this version does not know (of the web Studio, or of a newer AMPLE) is kept, so the file loses nothing, and does nothing.</summary>
    /// <param name="command">The action.</param>
    /// <returns>The target, or null for a text that cannot be the word of an action.</returns>
    public static LearnTarget? For(string? command) =>
        IsAction(command) ? new LearnTarget(string.Empty, string.Empty) { Command = command } : null;

    // a letter, then letters and digits: isAction of web/lib/midi-learn-model.mjs
    private static bool IsAction(string? word) => word is { Length: > 0 and <= 40 } && char.IsAsciiLetter(word[0]) && word.All(char.IsAsciiLetterOrDigit);

    /// <summary>A volume of the Studio.</summary>
    /// <param name="level">Its word (<see cref="StudioLevel.Key"/>).</param>
    /// <returns>The target, or null for another word.</returns>
    public static LearnTarget? OfLevel(string? level) => StudioLevel.Find(level) is { } found ? new LearnTarget(string.Empty, string.Empty) { Level = found.Key } : null;

    /// <summary>A knob of the chosen block.</summary>
    /// <param name="knob">1 to <see cref="ChosenKnobs"/>.</param>
    /// <returns>The target, or null for another number.</returns>
    public static LearnTarget? OfChosen(int knob) => knob is >= 1 and <= ChosenKnobs ? new LearnTarget(string.Empty, string.Empty) { Chosen = knob } : null;
}

/// <summary>
/// The mappings of one scope, the pure part (a port of <c>web/lib/midi-learn-model.mjs</c>): a control (<see cref="ControlKeys"/>) has one target, a target can
/// have more controls, and the mappings are one small JSON text. What a mapping does not say is the default.
/// </summary>
public sealed class KnobLearnState
{
    /// <summary>The most mappings kept (a saved text is data from disk).</summary>
    public const int MaxBindings = 512;

    private readonly Dictionary<string, MidiMapping> mappings = new(StringComparer.Ordinal);

    /// <summary>Gets the target that waits for its control, or null.</summary>
    public LearnTarget? Waiting { get; private set; }

    /// <summary>Gets the mappings by the key of the control.</summary>
    public IReadOnlyDictionary<string, MidiMapping> Mappings => mappings;

    /// <summary>Gets the targets by the key of the control.</summary>
    public IReadOnlyDictionary<string, LearnTarget> Bindings => mappings.ToDictionary(m => m.Key, m => m.Value.Target);

    /// <summary>The key of a controller.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="cc">The controller number.</param>
    /// <returns>"channel:cc".</returns>
    public static string CcKey(int channel, int cc) => ControlKeys.Cc(channel, cc);

    /// <summary>A controller value 0 to 127 as 0 to 1.</summary>
    /// <param name="value">The value.</param>
    /// <returns>0 to 1.</returns>
    public static double CcToNorm(int value) => Math.Clamp(value, 0, 127) / 127.0;

    /// <summary>The key of a control as a label: "CC 21", "CC 21 ch 3" for another channel than 1, "note E2" for a pad or key.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The label.</returns>
    public static string Label(string key)
    {
        if (ControlKeys.Read(key) is { Note: true } note)
        {
            return "note " + VirtualKeys.PitchName(note.Number) + (note.Channel > 1 ? " ch " + note.Channel.ToString(CultureInfo.InvariantCulture) : string.Empty);
        }

        string[] parts = (key ?? string.Empty).Split(':');
        if (parts.Length != 2) return key ?? string.Empty;
        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int channel) && channel > 1 ? $"CC {parts[1]} ch {channel}" : $"CC {parts[1]}";
    }

    /// <summary>The mapping of a control, or null.</summary>
    /// <param name="key">The key of the control.</param>
    /// <returns>The mapping.</returns>
    public MidiMapping? Find(string key) => mappings.GetValueOrDefault(key);

    /// <summary>Gives a control its mapping, in the place of what it did.</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="mapping">The mapping.</param>
    /// <returns>False for a key that is no control, and when there are too many mappings.</returns>
    public bool Put(string key, MidiMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        if (ControlKeys.Read(key) is not { } control || (mappings.Count >= MaxBindings && !mappings.ContainsKey(key))) return false;
        bool isDefault = mapping.Press == ButtonPress.Toggle && (control.Note || mapping.Target.Command is not null);   // only a controller on a parameter has to say it
        mappings[key] = isDefault ? mapping with { Press = null } : mapping;
        return true;
    }

    /// <summary>Takes the mapping of a control away.</summary>
    /// <param name="key">The key of the control.</param>
    /// <returns>What it was, or null.</returns>
    public MidiMapping? Remove(string key) => mappings.Remove(key, out MidiMapping? was) ? was : null;

    /// <summary>How a control drives its target.</summary>
    /// <param name="key">The key of the control.</param>
    /// <returns>The mode; the default when the mapping says nothing.</returns>
    public KnobMode ModeOf(string key) => Find(key)?.Mode ?? KnobMode.Default;

    /// <summary>Sets how a control drives its target.</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="mode">The mode.</param>
    /// <returns>False when the control has no mapping.</returns>
    public bool SetMode(string key, KnobMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return Find(key) is { } mapping && Put(key, mapping with { Mode = mode });
    }

    /// <summary>Starts waiting for a control for a target (any other wait ends).</summary>
    /// <param name="target">The target.</param>
    public void Listen(LearnTarget target) => Waiting = target;

    /// <summary>Stops waiting.</summary>
    public void Cancel() => Waiting = null;

    /// <summary>
    /// A controller moved: while a target waits it is bound to it (the target loses its old controllers, the controller its old target). The Studio learns with
    /// <see cref="LearnFlow"/> and <see cref="Put"/>, where a target keeps its other controls.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="cc">The controller.</param>
    /// <returns>The target that was bound, or null when nothing waited.</returns>
    public LearnTarget? Hear(int channel, int cc)
    {
        if (Waiting is not { } target) return null;
        Waiting = null;
        Clear(target);
        return Put(CcKey(channel, cc), new MidiMapping(target)) ? target : null;
    }

    /// <summary>The target of a controller, or null.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="cc">The controller.</param>
    /// <returns>The target.</returns>
    public LearnTarget? Lookup(int channel, int cc) => Find(CcKey(channel, cc))?.Target;

    /// <summary>The controls of a target.</summary>
    /// <param name="target">The target.</param>
    /// <returns>Their keys.</returns>
    public IReadOnlyList<string> ControlsOf(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return [.. mappings.Where(m => m.Value.Target.Key == target.Key).Select(m => m.Key)];
    }

    /// <summary>The first control of a target, or null.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The key.</returns>
    public string? ControllerOf(LearnTarget target) => ControlsOf(target).FirstOrDefault();

    /// <summary>Takes every control of a target away.</summary>
    /// <param name="target">The target.</param>
    public void Clear(LearnTarget target)
    {
        foreach (string key in ControlsOf(target)) mappings.Remove(key);
    }

    /// <summary>Forgets every mapping and the wait.</summary>
    public void Reset()
    {
        mappings.Clear();
        Waiting = null;
    }

    /// <summary>Adds the mappings of another state whose control and target are both free here.</summary>
    /// <param name="other">The other state.</param>
    /// <returns>True when one was added.</returns>
    public bool AddMissing(KnobLearnState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        bool added = false;
        foreach ((string key, MidiMapping mapping) in other.mappings)
        {
            if (!mappings.ContainsKey(key) && ControllerOf(mapping.Target) is null) added |= Put(key, mapping);
        }

        return added;
    }

    /// <summary>The mappings as one JSON text: {"1:21": {"block": "...", "name": "..."}} (<see cref="MidiMapping.Write"/>).</summary>
    /// <returns>The text.</returns>
    public string Serialize()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter json = new(stream))
        {
            json.WriteStartObject();
            foreach ((string key, MidiMapping mapping) in mappings)
            {
                json.WriteStartObject(key);
                mapping.Write(json);
                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Reads saved mappings. An unreadable text starts empty; a key that is no control and an entry without a target are left out.</summary>
    /// <param name="saved">The saved text, or null.</param>
    public void Load(string? saved)
    {
        Reset();
        if (string.IsNullOrWhiteSpace(saved)) return;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(saved, new JsonDocumentOptions { MaxDepth = LearnStore.MaxDepth });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (MidiMapping.Read(p.Value) is { } mapping) Put(p.Name, mapping);
            }
        }
        catch (JsonException)
        {
            Reset();
        }
    }
}
