using System.Text.Json.Nodes;

namespace Ample.Stairway.Performance;

/// <summary>The kind of a MIDI control the Perform screen listens to.</summary>
public enum MidiKind
{
    /// <summary>A key or a pad (note on and off).</summary>
    Note,

    /// <summary>A knob, a fader or a wheel (a controller change).</summary>
    Cc,
}

/// <summary>One MIDI message as the Perform screen reads it.</summary>
/// <param name="Kind">A note or a controller change.</param>
/// <param name="Channel">The channel, 0 to 15.</param>
/// <param name="Number">The note or the controller number, 0 to 127.</param>
/// <param name="Value">The velocity or the controller value, 0 to 127 (a note off is 0).</param>
public readonly record struct MidiMessage(MidiKind Kind, int Channel, int Number, int Value)
{
    /// <summary>Gets whether the message presses something (a note on, or a controller change above 0).</summary>
    public bool Pressed => Value > 0;
}

/// <summary>One control of a controller tied to one thing of the Perform screen.</summary>
/// <param name="Kind">The kind of control.</param>
/// <param name="Channel">The channel.</param>
/// <param name="Number">The note or controller number.</param>
/// <param name="Target">What it does (<see cref="MidiTargets"/>).</param>
public sealed record MidiBinding(MidiKind Kind, int Channel, int Number, string Target)
{
    /// <summary>Gets whether a message comes from this control.</summary>
    /// <param name="message">The message.</param>
    /// <returns>True when it does.</returns>
    public bool Matches(MidiMessage message) => message.Kind == Kind && message.Channel == Channel && message.Number == Number;
}

/// <summary>The things a controller can be tied to, as the text that is stored (PF13).</summary>
public static class MidiTargets
{
    /// <summary>The separator between a lane and a clip in a pad target (a unit separator: no name has one).</summary>
    public const char Separator = '\u001F';

    /// <summary>Stop everything.</summary>
    public const string StopAll = "stop-all";

    /// <summary>Switch the quantize between bar and beat.</summary>
    public const string Quantize = "quantize";

    /// <summary>The crossfader (a controller change).</summary>
    public const string Crossfader = "crossfader";

    /// <summary>The jog wheel of deck A (a relative controller change).</summary>
    public const string JogA = "jog-a";

    /// <summary>The jog wheel of deck B.</summary>
    public const string JogB = "jog-b";

    /// <summary>Start the transition on the song decks.</summary>
    public const string Transition = "transition";

    /// <summary>The target of a pad.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="clip">The clip id.</param>
    /// <returns>The target.</returns>
    public static string Pad(string lane, string clip) => "pad/" + lane + Separator + clip;

    /// <summary>The target of a scene.</summary>
    /// <param name="sceneId">The scene id.</param>
    /// <returns>The target.</returns>
    public static string Scene(string sceneId) => "scene/" + sceneId;

    /// <summary>The lane and clip of a pad target, or null when it is no pad.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The lane and the clip.</returns>
    public static (string Lane, string Clip)? PadOf(string? target)
    {
        if (target is null || !target.StartsWith("pad/", StringComparison.Ordinal)) return null;
        string[] parts = target[4..].Split(Separator);
        return parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0 ? (parts[0], parts[1]) : null;
    }

    /// <summary>The scene id of a scene target, or null.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The id.</returns>
    public static string? SceneOf(string? target) => target is not null && target.StartsWith("scene/", StringComparison.Ordinal) && target.Length > 6 ? target[6..] : null;

    /// <summary>Whether a text is a target the Perform screen knows (the shape only: whether the pad is still there is decided when it is used).</summary>
    /// <param name="target">The text.</param>
    /// <returns>True for a target.</returns>
    public static bool IsTarget(string? target) =>
        target is StopAll or Quantize or Crossfader or JogA or JogB or Transition || PadOf(target) is not null || SceneOf(target) is not null;

    /// <summary>Whether a target wants a controller change (a fader, a knob, a wheel) rather than a press.</summary>
    /// <param name="target">The target.</param>
    /// <returns>True for a fader, knob or wheel.</returns>
    public static bool IsContinuous(string? target) => target is Crossfader or JogA or JogB;
}

/// <summary>
/// The map of a controller (PF13): which control does what. Generic learn: any controller, nothing is named by a project. Binding a control to a target frees the control from what it did
/// before and the target from the control it had. Kept in the project ui-state under <see cref="StoreKey"/> (the web ignores it).
/// </summary>
public sealed record MidiMap
{
    /// <summary>The key of the map in the project ui-state.</summary>
    public const string StoreKey = "performanceMidi";

    /// <summary>The most bindings a map holds.</summary>
    public const int MaxBindings = 128;

    /// <summary>Gets the empty map.</summary>
    public static MidiMap Empty { get; } = new();

    /// <summary>Gets the bindings.</summary>
    public IReadOnlyList<MidiBinding> Bindings { get; init; } = [];

    /// <summary>Ties a control to a target (a controller change for a pad is taken as a press).</summary>
    /// <param name="source">The message that was learned.</param>
    /// <param name="target">The target.</param>
    /// <returns>The new map, or this one when the target is not valid or the map is full.</returns>
    public MidiMap Bind(MidiMessage source, string target)
    {
        if (!MidiTargets.IsTarget(target) || source.Channel is < 0 or > 15 || source.Number is < 0 or > 127) return this;
        List<MidiBinding> next = [.. Bindings.Where(b => !b.Matches(source) && b.Target != target)];
        if (next.Count >= MaxBindings) return this;
        next.Add(new MidiBinding(source.Kind, source.Channel, source.Number, target));
        return this with { Bindings = next };
    }

    /// <summary>Frees a target (the control keeps working for nothing).</summary>
    /// <param name="target">The target.</param>
    /// <returns>The new map.</returns>
    public MidiMap Unbind(string target) => this with { Bindings = [.. Bindings.Where(b => b.Target != target)] };

    /// <summary>The binding a message belongs to, or null.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The binding.</returns>
    public MidiBinding? Find(MidiMessage message) => Bindings.FirstOrDefault(b => b.Matches(message));

    /// <summary>The map without the bindings whose pad or scene is no longer in the set.</summary>
    /// <param name="layout">The set.</param>
    /// <returns>The new map.</returns>
    public MidiMap Pruned(PerformanceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        bool Alive(string target) => MidiTargets.PadOf(target) is { } pad
            ? layout.Lane(pad.Lane)?.Clips.Any(c => c.Id == pad.Clip) == true
            : MidiTargets.SceneOf(target) is not { } id || layout.Scenes.Any(s => s.Id == id);
        return this with { Bindings = [.. Bindings.Where(b => Alive(b.Target))] };
    }

    /// <summary>Reads a stored map; anything wrong gives an empty map or leaves the bad binding out.</summary>
    /// <param name="node">The value of <see cref="StoreKey"/>, or null.</param>
    /// <returns>The map.</returns>
    public static MidiMap Parse(JsonNode? node)
    {
        MidiMap map = Empty;
        if (node is not JsonObject data || data["bindings"] is not JsonArray list) return map;
        foreach (JsonNode? item in list)
        {
            if (item is not JsonObject o) continue;
            string? kind = Text(o["kind"]), target = Text(o["target"]);
            if (kind is not ("note" or "cc") || target is null || Number(o["channel"]) is not { } channel || Number(o["number"]) is not { } number) continue;
            map = map.Bind(new MidiMessage(kind == "note" ? MidiKind.Note : MidiKind.Cc, channel, number, 127), target);
        }

        return map;
    }

    /// <summary>The map as it is stored.</summary>
    /// <returns>The object.</returns>
    public JsonObject ToJson()
    {
        JsonArray list = new();
        foreach (MidiBinding b in Bindings)
        {
            list.Add(new JsonObject { ["kind"] = b.Kind == MidiKind.Note ? "note" : "cc", ["channel"] = b.Channel, ["number"] = b.Number, ["target"] = b.Target });
        }

        return new JsonObject { ["version"] = 1, ["bindings"] = list };
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? text) ? text : null;

    private static int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue(out int n) ? n : null;
}

/// <summary>Learn: the person picks a target on the screen, then moves a control on the controller, and the next message ties them (PF13).</summary>
public sealed class MidiLearn
{
    private string? target;

    /// <summary>Gets whether a target waits for a control.</summary>
    public bool Waiting => target is not null;

    /// <summary>Gets the target that waits.</summary>
    public string? Target => target;

    /// <summary>A target is chosen; the next message that can be learned is tied to it.</summary>
    /// <param name="newTarget">The target.</param>
    /// <returns>False when it is not a target.</returns>
    public bool Arm(string newTarget)
    {
        if (!MidiTargets.IsTarget(newTarget)) return false;
        target = newTarget;
        return true;
    }

    /// <summary>Stops waiting.</summary>
    public void Cancel() => target = null;

    /// <summary>Offers a message: when a target waits and the message can be learned, it is tied and the target is done.</summary>
    /// <param name="message">The message.</param>
    /// <param name="learned">The target it was tied to.</param>
    /// <returns>True when it was learned.</returns>
    public bool TryLearn(MidiMessage message, out string learned)
    {
        learned = string.Empty;
        if (target is not { } t) return false;
        if (message.Kind == MidiKind.Note && !message.Pressed) return false;   // a key that is let go is not the control that was meant
        if (MidiTargets.IsContinuous(t) && message.Kind != MidiKind.Cc) return false;   // a fader or a wheel needs a controller change
        learned = t;
        target = null;
        return true;
    }
}

/// <summary>The lights of a controller (PF13): a pad that is bound to a key lights as the pad on the screen does, and only what changed is sent.</summary>
public sealed class MidiLeds
{
    private readonly Dictionary<(int Channel, int Number), int> sent = [];

    /// <summary>The velocity a light gets for a pad state: full when it plays, dim when it waits, a little when it renders, off otherwise.</summary>
    /// <param name="kind">The state of the pad.</param>
    /// <returns>The velocity, 0 to 127.</returns>
    public static int VelocityOf(PadKind kind) => kind switch { PadKind.Playing => 127, PadKind.Queued => 64, PadKind.Render => 24, _ => 0 };

    /// <summary>The messages to send so the controller shows the states of the pads, only for the lights that changed since the last call.</summary>
    /// <param name="lights">The pads that are bound to a key: the binding and the state of the pad.</param>
    /// <returns>The note messages to send.</returns>
    public IReadOnlyList<MidiMessage> Diff(IEnumerable<(MidiBinding Binding, PadKind State)> lights)
    {
        List<MidiMessage> messages = [];
        foreach ((MidiBinding binding, PadKind state) in lights)
        {
            if (binding.Kind != MidiKind.Note) continue;
            int velocity = VelocityOf(state);
            (int, int) key = (binding.Channel, binding.Number);
            if (sent.TryGetValue(key, out int before) && before == velocity) continue;
            sent[key] = velocity;
            messages.Add(new MidiMessage(MidiKind.Note, binding.Channel, binding.Number, velocity));
        }

        return messages;
    }

    /// <summary>Forgets what was sent (the controller was opened again): every light is sent once more.</summary>
    public void Reset() => sent.Clear();
}
