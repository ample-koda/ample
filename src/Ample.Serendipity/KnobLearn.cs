using System.Globalization;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>A parameter of a block that a controller can turn.</summary>
/// <param name="Block">The block.</param>
/// <param name="Name">The parameter.</param>
public sealed record LearnTarget(string Block, string Name)
{
    /// <summary>Gets the key of the target ("block.name").</summary>
    public string Key => Block + "." + Name;
}

/// <summary>
/// K3, MIDI-learn for knobs, the pure part (a port of <c>web/lib/midi-learn-model.mjs</c>): a controller (channel and CC number) is bound to a parameter of a
/// block, at most one target waits for its controller, and the bindings are one small JSON text. A target has one controller and a controller one target.
/// </summary>
public sealed class KnobLearnState
{
    /// <summary>The most bindings kept (a saved text is data from disk).</summary>
    public const int MaxBindings = 512;

    private readonly Dictionary<string, LearnTarget> bindings = new(StringComparer.Ordinal);

    /// <summary>Gets the target that waits for its controller, or null.</summary>
    public LearnTarget? Waiting { get; private set; }

    /// <summary>Gets the bindings by controller key ("channel:cc").</summary>
    public IReadOnlyDictionary<string, LearnTarget> Bindings => bindings;

    /// <summary>The key of a controller.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="cc">The controller number.</param>
    /// <returns>"channel:cc".</returns>
    public static string CcKey(int channel, int cc) => channel.ToString(CultureInfo.InvariantCulture) + ":" + cc.ToString(CultureInfo.InvariantCulture);

    /// <summary>A controller value 0 to 127 as 0 to 1.</summary>
    /// <param name="value">The value.</param>
    /// <returns>0 to 1.</returns>
    public static double CcToNorm(int value) => Math.Clamp(value, 0, 127) / 127.0;

    /// <summary>A controller key as text for a label: "CC 21", and "CC 21 ch 3" for another channel than 1.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The label.</returns>
    public static string Label(string key)
    {
        string[] parts = (key ?? string.Empty).Split(':');
        if (parts.Length != 2) return key ?? string.Empty;
        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int channel) && channel > 1 ? $"CC {parts[1]} ch {channel}" : $"CC {parts[1]}";
    }

    /// <summary>Starts waiting for a controller for a target (any other wait ends).</summary>
    /// <param name="target">The target.</param>
    public void Listen(LearnTarget target) => Waiting = target;

    /// <summary>Stops waiting.</summary>
    public void Cancel() => Waiting = null;

    /// <summary>A controller moved: while a target waits it is bound to it (the target loses its old controller, the controller its old target).</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="cc">The controller.</param>
    /// <returns>The target that was bound, or null when nothing waited.</returns>
    public LearnTarget? Hear(int channel, int cc)
    {
        if (Waiting is not { } target) return null;
        Waiting = null;
        Clear(target);
        if (bindings.Count >= MaxBindings) return null;
        bindings[CcKey(channel, cc)] = target;
        return target;
    }

    /// <summary>The target of a controller, or null.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="cc">The controller.</param>
    /// <returns>The target.</returns>
    public LearnTarget? Lookup(int channel, int cc) => bindings.GetValueOrDefault(CcKey(channel, cc));

    /// <summary>The controller key of a target, or null.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The key.</returns>
    public string? ControllerOf(LearnTarget target) => bindings.FirstOrDefault(b => b.Value.Key == target.Key).Key;

    /// <summary>Takes the controller of a target away.</summary>
    /// <param name="target">The target.</param>
    public void Clear(LearnTarget target)
    {
        foreach (string key in bindings.Where(b => b.Value.Key == target.Key).Select(b => b.Key).ToList()) bindings.Remove(key);
    }

    /// <summary>Forgets every binding and the wait.</summary>
    public void Reset()
    {
        bindings.Clear();
        Waiting = null;
    }

    /// <summary>The bindings as one JSON text: {"1:21": {"block": "...", "name": "..."}}.</summary>
    /// <returns>The text.</returns>
    public string Serialize() =>
        JsonSerializer.Serialize(bindings.ToDictionary(b => b.Key, b => new Dictionary<string, string> { ["block"] = b.Value.Block, ["name"] = b.Value.Name }));

    /// <summary>Reads saved bindings (an unreadable text, a bad key or a target without block or name is left out).</summary>
    /// <param name="saved">The saved text, or null.</param>
    public void Load(string? saved)
    {
        bindings.Clear();
        Waiting = null;
        if (string.IsNullOrWhiteSpace(saved)) return;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(saved, new JsonDocumentOptions { MaxDepth = 4 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (bindings.Count >= MaxBindings) break;
                if (!IsKey(p.Name) || p.Value.ValueKind != JsonValueKind.Object) continue;
                string block = p.Value.TryGetProperty("block", out JsonElement b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? string.Empty : string.Empty;
                string name = p.Value.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? string.Empty : string.Empty;
                if (block.Length is > 0 and <= 200 && name.Length is > 0 and <= 200) bindings[p.Name] = new LearnTarget(block, name);
            }
        }
        catch (JsonException)
        {
            bindings.Clear();   // an unreadable saved text starts empty
        }
    }

    // "channel:cc" with a channel 1 to 16 and a controller 0 to 127
    private static bool IsKey(string key)
    {
        string[] parts = key.Split(':');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int channel) && channel is >= 1 and <= 16
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int cc) && cc is >= 0 and <= 127;
    }
}

/// <summary>
/// K3, MIDI-learn for knobs, the live part: the one state of the window, the knobs that are shown now (by their target), and what a controller does. Shift and a
/// right click on a knob, or L while it has the focus, makes it wait for a controller (again: stop waiting; on a knob with a controller: clear it); the next
/// controller that moves is bound, and from then on it turns every knob of that parameter (shown while it moves, one change when it rests). Everything here runs
/// on the window's thread; the MIDI thread hands its messages over first.
/// </summary>
public static class KnobLearn
{
    private static readonly List<WeakReference<Knob>> Live = [];

    /// <summary>Gets the state (bindings and the wait).</summary>
    public static KnobLearnState State { get; } = new();

    /// <summary>Gets or sets what saves the bindings (the window keeps them per project); null: not saved.</summary>
    public static Action<string>? Save { get; set; }

    /// <summary>Gets or sets what switches MIDI in on when a knob starts to wait and it is off; null: nothing.</summary>
    public static Action? EnsureMidiOn { get; set; }

    /// <summary>A line for the status bar (bound, cleared, waiting).</summary>
    public static event Action<string>? Said;

    /// <summary>Makes a knob learnable for a parameter of a block (the effect panels call it).</summary>
    /// <param name="knob">The knob.</param>
    /// <param name="target">Its parameter.</param>
    public static void Attach(Knob knob, LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(knob);
        if (knob.Learn is null && knob.ToolTip is string tip) knob.ToolTip = tip + "; Shift + right click or L: MIDI learn";
        knob.Learn = target;
        Live.RemoveAll(w => !w.TryGetTarget(out Knob? k) || ReferenceEquals(k, knob));
        Live.Add(new WeakReference<Knob>(knob));
        Paint(knob);
    }

    /// <summary>A knob asks to learn, to stop waiting or to clear its controller (Shift + right click, L).</summary>
    /// <param name="target">The parameter of the knob.</param>
    public static void Toggle(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (State.ControllerOf(target) is { } key)
        {
            State.Clear(target);
            Save?.Invoke(State.Serialize());
            Said?.Invoke($"Cleared {KnobLearnState.Label(key)} from {target.Name} of {target.Block}.");
        }
        else if (State.Waiting?.Key == target.Key)
        {
            State.Cancel();
            Said?.Invoke("Stopped waiting for a controller.");
        }
        else
        {
            EnsureMidiOn?.Invoke();
            State.Listen(target);
            Said?.Invoke($"Move a knob or slider on the MIDI controller for {target.Name} of {target.Block} (Esc stops).");
        }

        PaintAll();
    }

    /// <summary>Stops waiting (Esc on a waiting knob).</summary>
    public static void Cancel()
    {
        if (State.Waiting is null) return;
        State.Cancel();
        PaintAll();
    }

    /// <summary>A controller moved (on the window's thread): it is bound when a knob waits, otherwise it turns the knobs of its parameter.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="cc">The controller.</param>
    /// <param name="value">Its value, 0 to 127.</param>
    /// <returns>How many knobs it turned (0 also when it was just bound).</returns>
    public static int Controller(int channel, int cc, int value)
    {
        if (State.Hear(channel, cc) is { } bound)
        {
            Save?.Invoke(State.Serialize());
            Said?.Invoke($"Bound {KnobLearnState.Label(KnobLearnState.CcKey(channel, cc))} to {bound.Name} of {bound.Block}.");
            PaintAll();
            return 0;
        }

        if (State.Lookup(channel, cc) is not { } target) return 0;
        int turned = 0;
        double norm = KnobLearnState.CcToNorm(value);
        foreach (Knob knob in Knobs())
        {
            if (knob.Learn?.Key != target.Key || !knob.IsEnabled) continue;
            knob.Drive(norm);
            turned++;
        }

        return turned;
    }

    /// <summary>Takes the saved bindings of a project (another project: other bindings).</summary>
    /// <param name="saved">The saved text, or null.</param>
    public static void Use(string? saved)
    {
        State.Load(saved);
        PaintAll();
    }

    private static IEnumerable<Knob> Knobs()
    {
        Live.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (WeakReference<Knob> w in Live.ToList())
        {
            if (w.TryGetTarget(out Knob? k)) yield return k;
        }
    }

    private static void PaintAll()
    {
        foreach (Knob k in Knobs()) Paint(k);
    }

    private static void Paint(Knob knob)
    {
        if (knob.Learn is not { } target) return;
        knob.LearnState = State.Waiting?.Key == target.Key ? "learning…" : State.ControllerOf(target) is { } key ? KnobLearnState.Label(key) : null;
    }
}
