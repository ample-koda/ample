using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Serendipity.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>Why no control can be heard.</summary>
public enum LearnObstacle
{
    /// <summary>MIDI in is off.</summary>
    MidiOff,

    /// <summary>No MIDI device is connected.</summary>
    NoDevice,
}

/// <summary>
/// MIDI Learn, the live part: the mappings of the project and of the person, the one thing that is being learned (<see cref="LearnFlow"/>), the knobs that are
/// shown now, and what a control does. Everything runs on the window's thread; only <see cref="Wants"/> is asked on the thread of the driver.
/// </summary>
public static class KnobLearn
{
    private static readonly List<WeakReference<FrameworkElement>> Live = [];
    private static readonly KnobFollower Follower = new();
    private static readonly CommandPress Presses = new();
    private static readonly HashSet<string> Down = new(StringComparer.Ordinal);   // the buttons that are held
    private static readonly ConcurrentDictionary<string, bool[]> TakenNotes = new(StringComparer.Ordinal);   // per port, a note that was taken here: its release is taken too
    private static readonly bool[] TakenElsewhere = new bool[16 * 128];   // for more ports than anybody has
    private static readonly ConcurrentDictionary<string, string> Devices = new(StringComparer.Ordinal);   // the device of a port, asked once
    private static ControlTable table = ControlTable.Empty;
    private static bool waiting;
    private static LearnTarget? asked;
    private static string? heardOn;   // the device of the control that is being learned
    private static (KnobLearnState State, string Key, EncodingGuess Guess)? guessing;
    private static List<(LearnScope Scope, string Key, MidiMapping? Before)> undo = [];
    private static HashSet<string> connected = [];
    private static DispatcherTimer? timer;

    /// <summary>Gets the mappings of the project; they count first.</summary>
    public static KnobLearnState State { get; } = new();

    /// <summary>Gets the mappings of the person, for every project.</summary>
    public static KnobLearnState Global { get; } = new();

    /// <summary>Gets what is being learned.</summary>
    public static LearnFlow Flow { get; } = new(() => Now!(), (scope, key) => Of(scope).Find(key) is { } mapping ? ItemOf(mapping.Target) : null);

    /// <summary>Gets or sets what saves the mappings of the project; null: not saved.</summary>
    public static Action<string>? Save { get; set; }

    /// <summary>Gets or sets what saves the mappings of the person; null: not saved.</summary>
    public static Action<string>? SaveGlobal { get; set; }

    /// <summary>Gets or sets what switches MIDI in on when something starts to wait and it is off; null: nothing.</summary>
    public static Action? EnsureMidiOn { get; set; }

    /// <summary>Gets or sets what tells whether MIDI in is on; null: not known.</summary>
    public static Func<bool>? MidiIsOn { get; set; }

    /// <summary>Gets or sets what tells whether a MIDI device is connected; null: not known.</summary>
    public static Func<bool>? HasDevice { get; set; }

    /// <summary>Gets or sets what opens the list of MIDI devices.</summary>
    public static Action? OpenDevices { get; set; }

    /// <summary>Gets or sets what runs an action (<see cref="LearnTarget.Commands"/>); null: nothing.</summary>
    public static Action<string>? RunCommand { get; set; }

    /// <summary>Gets or sets the parameters of the song, for a control whose panel is closed and for the knobs of the chosen block; null: only shown knobs turn.</summary>
    public static SongKnobs? Song { get; set; }

    /// <summary>Gets or sets what gives the device of a port; null: the name of the port. Asked once per port, on the thread of the driver.</summary>
    public static Func<string, string>? DeviceOf { get; set; }

    /// <summary>Gets or sets what gives the name a control has on its device ("Knob 1"), or null for one without a name.</summary>
    public static Func<string?, string, string?>? NameOf { get; set; }

    /// <summary>Gets or sets what opens the list of mappings at a target.</summary>
    public static Action<LearnTarget>? OpenMapping { get; set; }

    /// <summary>Gets a value indicating whether the next knob that is clicked is learned.</summary>
    public static bool Picking { get; private set; }

    /// <summary>Gets a value indicating whether the last change can be taken back.</summary>
    public static bool CanUndo => undo.Count > 0;

    /// <summary>Gets why nothing can be heard while a target or a click is waited for, or null.</summary>
    public static LearnObstacle? Obstacle => Flow.Phase != LearnPhase.Waiting && !Picking ? null
        : MidiIsOn?.Invoke() == false ? LearnObstacle.MidiOff
        : HasDevice?.Invoke() == false ? LearnObstacle.NoDevice : null;

    /// <summary>Gets what is said about learning now: at the control, in the list of mappings and in the status bar.</summary>
    public static string Says => Obstacle switch
    {
        LearnObstacle.MidiOff => "MIDI in is off.",
        LearnObstacle.NoDevice => "No MIDI device is connected.",
        _ when Picking && Flow.Phase == LearnPhase.Idle => "Click the control to map. Esc cancels.",
        _ when Flow.Phase == LearnPhase.Conflict && heardOn is { } now && Of(Flow.Target!.Scope).Find(Flow.Control!.Key)?.Device is { } other && other != now =>
            Flow.Text + " A MIDI message has one mapping, also when two devices send it.",
        _ => Flow.Text,
    };

    /// <summary>Gets or sets the clock in milliseconds (a test gives its own).</summary>
    internal static Func<long> Now { get; set; } = () => Environment.TickCount64;

    /// <summary>Gets the target that was learned last, or null.</summary>
    internal static LearnTarget? Asked => asked;

    /// <summary>A line for the status bar.</summary>
    public static event Action<string>? Said;

    /// <summary>Raised on the window's thread when a control turned the parameter it has, with its key and its value.</summary>
    public static event Action<string, int>? Turned;

    /// <summary>Raised when a mapping, the learning or the picking changed.</summary>
    public static event Action? Changed;

    /// <summary>The mappings of a scope.</summary>
    /// <param name="scope">The scope.</param>
    /// <returns>The mappings.</returns>
    public static KnobLearnState Of(LearnScope scope) => scope == LearnScope.Global ? Global : State;

    /// <summary>Writes every value that a MIDI control turned and that still waits for its rest: a song or the Studio closes.</summary>
    public static void Land()
    {
        foreach (LearnSpot spot in Spots()) spot.Land();
        Song?.Land();
    }

    /// <summary>Makes a knob learnable for a parameter of a block (the effect panels call it).</summary>
    /// <param name="knob">The knob.</param>
    /// <param name="target">Its parameter.</param>
    public static void Attach(Knob knob, LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(knob);
        knob.PlainTip ??= knob.ToolTip as string;
        // a menu of the knob stays, with MIDI Learn behind its lines, whichever of the two came first
        bool first = knob.Learn is null;
        knob.Learn = target;
        if (first && knob.ContextMenu is { } own) LearnMenu.Into(own, () => knob.Learn);
        else knob.ContextMenu ??= LearnMenu.For(() => knob.Learn);
        Add(new KnobSpot(knob, target));
    }

    /// <summary>
    /// Makes any control learnable: it gets the menu (after what its own menu has), Shift and a right click, the L key while it has the focus, a dot while it is mapped
    /// and the words in its tooltip. Set its own tooltip and menu first. Called again on the same control it replaces what the control turns.
    /// </summary>
    /// <param name="control">The control; it is not kept alive.</param>
    /// <param name="target">What it turns.</param>
    /// <param name="value">Its value.</param>
    public static void Attach(FrameworkElement control, LearnTarget target, LearnValue value)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(value);
        if (LearnSpot.Of(control) is ControlSpot known) known.Use(target, value);
        Add(LearnSpot.Of(control) as ControlSpot ?? new ControlSpot(control, target, value));
    }

    /// <summary>Whether a key is the one of MIDI Learn on a control: L without Ctrl, Alt or Shift.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLearnKey(Key key, ModifierKeys modifiers) => key == Key.L && modifiers == ModifierKeys.None;

    /// <summary>Whether a key belongs to the control that has the focus, so it is no shortcut of the window.</summary>
    /// <param name="focused">What has the focus.</param>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <returns>True when it does.</returns>
    public static bool OwnsKey(object? focused, Key key, ModifierKeys modifiers) =>
        IsLearnKey(key, modifiers) && focused is DependencyObject control && LearnSpot.Of(control) is not null;

    /// <summary>L, or Shift and a right click: learns a target without a control, opens the mapping of one that has it, stops when it waits already.</summary>
    /// <param name="target">The target.</param>
    public static void Ask(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Flow.Active && asked?.Key == target.Key) Cancel();
        else if (ControlsOf(target).Count > 0 && OpenMapping is { } open) open(target);
        else Learn(target);
    }

    /// <summary>A target waits for a control; the controls it has stay.</summary>
    /// <param name="target">The target.</param>
    public static void Learn(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Picking = false;
        if (Of(target.Item.Scope).Mappings.Count >= KnobLearnState.MaxBindings)
        {
            Said?.Invoke(target.IsGlobal
                ? $"There is room for {KnobLearnState.MaxBindings} global mappings. Remove one first."
                : $"A project holds {KnobLearnState.MaxBindings} mappings. Remove one first.");
            return;
        }

        EnsureMidiOn?.Invoke();
        asked = target;
        undo = [];
        Flow.Learn(ItemOf(target));
        Moved();
    }

    /// <summary>The next knob that is clicked is learned.</summary>
    /// <param name="on">False to stop.</param>
    public static void Pick(bool on)
    {
        if (on) Flow.Rest();
        Picking = on;
        Moved();
    }

    /// <summary>Stops learning (Esc).</summary>
    /// <returns>True when there was something to stop.</returns>
    public static bool Cancel()
    {
        bool was = Picking;
        Picking = false;
        if (!Flow.Cancel() && !was) return false;
        Moved();
        return true;
    }

    /// <summary>The control that is in use gets the target.</summary>
    public static void Replace()
    {
        if (Flow.Replace() is { } act) Write(act, 0);
    }

    /// <summary>Takes the last change of the mappings back, with everything the mapping said.</summary>
    /// <returns>True when there was one.</returns>
    public static bool Undo()
    {
        if (undo.Count == 0) return false;
        List<(LearnScope Scope, string Key, MidiMapping? Before)> back = undo;
        undo = [];
        Flow.Undo();
        guessing = null;
        foreach ((LearnScope scope, string key, MidiMapping? before) in back)
        {
            Follower.Forget(key);
            if (before is null) Of(scope).Remove(key);
            else Of(scope).Put(key, before);
        }

        Store([.. back.Select(b => b.Scope).Distinct()]);
        Moved();
        return true;
    }

    /// <summary>The controls of a target in both scopes.</summary>
    /// <param name="target">The target.</param>
    /// <returns>Where each is kept, and its key.</returns>
    public static IReadOnlyList<(LearnScope Scope, string Key)> ControlsOf(LearnTarget target) =>
        [.. Enum.GetValues<LearnScope>().SelectMany(scope => Of(scope).ControlsOf(target).Select(key => (scope, key)))];

    /// <summary>Takes mappings away; <see cref="Undo"/> puts them back.</summary>
    /// <param name="which">Where each is kept, and its key.</param>
    /// <returns>What was done, for a message; empty when nothing was removed.</returns>
    public static string Remove(IReadOnlyList<(LearnScope Scope, string Key)> which)
    {
        ArgumentNullException.ThrowIfNull(which);
        List<(LearnScope Scope, string Key, MidiMapping? Before)> gone = [];
        foreach ((LearnScope scope, string key) in which)
        {
            if (Of(scope).Remove(key) is { } was) gone.Add((scope, key, was));
        }

        if (gone.Count == 0) return string.Empty;
        Did(gone);
        string text = gone.Count == 1 ? $"Mapping of {ControlName(gone[0].Key, gone[0].Before!.Device)} removed." : $"{gone.Count} mappings removed.";
        Said?.Invoke(text);
        return text;
    }

    /// <summary>Changes what a mapping says; <see cref="Undo"/> puts it back.</summary>
    /// <param name="scope">Where it is kept.</param>
    /// <param name="key">The key of the control.</param>
    /// <param name="to">The new mapping.</param>
    public static void Change(LearnScope scope, string key, MidiMapping to)
    {
        ArgumentNullException.ThrowIfNull(to);
        if (guessing?.Key == key) guessing = null;   // the person chose: nothing guesses over it
        if (Of(scope).Find(key) is not { } was || was == to || !Of(scope).Put(key, to)) return;
        Did([(scope, key, was)]);
    }

    /// <summary>Keeps a mapping in the other scope: an action or a knob of the chosen block only.</summary>
    /// <param name="scope">Where it is kept now.</param>
    /// <param name="key">The key of the control.</param>
    /// <returns>Why not, or null.</returns>
    public static string? Move(LearnScope scope, string key)
    {
        LearnScope to = scope == LearnScope.Project ? LearnScope.Global : LearnScope.Project;
        if (Of(scope).Find(key) is not { } mapping) return null;
        if (!mapping.Target.IsGlobal) return "A parameter of a block is kept in the project.";
        if (mapping.Target.Level is not null) return "A volume of the Studio is kept for every project.";
        if (Of(to).Find(key) is { } other) return $"{ControlName(key, mapping.Device)} is mapped to {other.Target.Label} there.";
        if (!Of(to).Put(key, mapping)) return $"There is room for {KnobLearnState.MaxBindings} mappings. Remove one first.";
        Of(scope).Remove(key);
        Did([(scope, key, mapping), (to, key, null)]);
        return null;
    }

    /// <summary>Puts the mappings of a preset in: a control that is used there gets the one of the preset.</summary>
    /// <param name="scope">Where actions go; a parameter always goes to the project.</param>
    /// <param name="mappings">The mappings.</param>
    /// <returns>How many were taken.</returns>
    public static int Take(LearnScope scope, IReadOnlyDictionary<string, MidiMapping> mappings)
    {
        ArgumentNullException.ThrowIfNull(mappings);
        List<(LearnScope Scope, string Key, MidiMapping? Before)> done = [];
        foreach ((string key, MidiMapping mapping) in mappings)
        {
            LearnScope into = mapping.Target.IsGlobal ? scope : LearnScope.Project;
            MidiMapping? before = Of(into).Find(key);
            if (Of(into).Put(key, mapping)) done.Add((into, key, before));
        }

        Did(done);
        return done.Count;
    }

    /// <summary>
    /// Whether a message is for a mapping or for learning. Asked on the thread of the driver: no lock and no allocation (the first message of a port aside). A
    /// message that is wanted is handed to <see cref="Hear"/> on the window's thread and is not music.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>True when it is.</returns>
    public static bool Wants(LiveMidiMessage message)
    {
        if (message.Channel is < 1 or > 16 || message.Number is < 0 or > 127) return false;
        int slot = ((message.Channel - 1) * 128) + message.Number;
        switch (message.Kind)
        {
            case LiveMidiKind.NoteOn:
                return TakenOf(message.Port)[slot] = IsWanted(message);
            case LiveMidiKind.NoteOff:
                bool[] notes = TakenOf(message.Port);
                bool taken = notes[slot];
                notes[slot] = false;
                return taken;
            case LiveMidiKind.Control:
                return message.Number != MidiDecoder.Sustain && IsWanted(message);
            default:
                return false;
        }
    }

    /// <summary>The devices that are there now: a mapping that names one listens to that one only; while it is not there, any device will do.</summary>
    /// <param name="names">The names, as <see cref="DeviceOf"/> gives them.</param>
    public static void UseDevices(IEnumerable<string> names)
    {
        connected = [.. names];
        Devices.Clear();
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>Whether a device is there.</summary>
    /// <param name="device">Its name.</param>
    /// <returns>True when it is.</returns>
    public static bool IsConnected(string device) => connected.Contains(device);

    /// <summary>A message that <see cref="Wants"/> took, on the window's thread: it is learned, runs its action or turns its parameter.</summary>
    /// <param name="message">The message.</param>
    /// <returns>How many knobs or parameters it turned.</returns>
    public static int Hear(LiveMidiMessage message)
    {
        bool note = message.Kind is LiveMidiKind.NoteOn or LiveMidiKind.NoteOff;
        if (!note && message.Kind != LiveMidiKind.Control) return 0;
        int value = message.Kind == LiveMidiKind.NoteOff ? 0 : message.Value;
        string key = note ? ControlKeys.Note(message.Channel, message.Number) : ControlKeys.Cc(message.Channel, message.Number);
        string? device = message.Port.Length > 0 ? Device(message.Port) : null;
        if (!Flow.Active) return Drive(key, note, value, device);
        LearnPhase before = Flow.Phase;
        LearnAct? act = Flow.Hear(new LearnControl(key, ControlName(key, device), FullName(key, device)), value);
        if (Flow.Control?.Key == key) heardOn = device;
        if (act is not null) Write(act, value);
        else if (Flow.Phase != before) Moved();
        return 0;
    }

    /// <summary>A controller moved.</summary>
    /// <param name="channel">The channel, 1 to 16.</param>
    /// <param name="cc">The controller.</param>
    /// <param name="value">Its value, 0 to 127.</param>
    /// <returns>How many knobs or parameters it turned.</returns>
    public static int Controller(int channel, int cc, int value) => Hear(new LiveMidiMessage(string.Empty, LiveMidiKind.Control, channel, cc, value, 0));

    /// <summary>Moves the time of learning on (a timer does it while something is said).</summary>
    public static void Tick()
    {
        LearnPhase before = Flow.Phase;
        if (Flow.Tick() is { } act) Write(act, 0);
        else if (Flow.Phase != before) Moved();
    }

    /// <summary>Takes the saved mappings of a project (another project: other mappings).</summary>
    /// <param name="saved">The saved text, or null.</param>
    public static void Use(string? saved)
    {
        State.Load(saved);
        Start();
    }

    /// <summary>Takes the saved mappings of the person.</summary>
    /// <param name="saved">The saved text, or null.</param>
    /// <param name="save">What saves them, or null.</param>
    public static void UseGlobal(string? saved, Action<string>? save)
    {
        Global.Load(saved);
        SaveGlobal = save;
        Start();
    }

    /// <summary>
    /// Takes the mappings of the project that opens and keeps every change in that project, where the web Studio keeps them too. The ones the Studio had in its
    /// own settings go into the project once; the settings are not changed.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="old">The text the settings have for this project, or null.</param>
    /// <param name="mayWrite">Whether the project may be written.</param>
    public static void UseProject(string projectRoot, string? old, bool mayWrite)
    {
        (KnobLearnState loaded, string? error) = LearnStore.Load(projectRoot, old, mayWrite);
        Use(loaded.Serialize());
        Save = mayWrite ? _ => Tell(LearnStore.Save(projectRoot, State)) : null;
        Tell(error);

        static void Tell(string? why)
        {
            if (why is not null) Said?.Invoke("The mappings were not saved: " + why);
        }
    }

    /// <summary>The short name of a control: the one on the device, or its MIDI message.</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="device">Its device, or null.</param>
    /// <returns>The name.</returns>
    public static string ControlName(string key, string? device) => NameOf?.Invoke(device, key) ?? KnobLearnState.Label(key);

    /// <summary>The full name of a control: Knob 1 (CC 21), Launchkey Mini.</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="device">Its device, or null.</param>
    /// <returns>The name.</returns>
    public static string FullName(string key, string? device) => device is null ? NameOn(key, null) : NameOn(key, device) + ", " + device;

    /// <summary>The name a control has on a device, with its MIDI message: Knob 1 (CC 21).</summary>
    /// <param name="key">The key of the control.</param>
    /// <param name="device">Its device, or null.</param>
    /// <returns>The name.</returns>
    public static string NameOn(string key, string? device) =>
        NameOf?.Invoke(device, key) is { } own ? own + " (" + KnobLearnState.Label(key) + ")" : KnobLearnState.Label(key);

    /// <summary>The values of a target: those of the song, or those of the knob that is shown.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The range, or null for an action and for a choice of words.</returns>
    public static ParameterRange? RangeOf(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (StudioLevel.Find(target.Level) is { } level) return level == StudioLevel.Keys ? new ParameterRange(level.Lowest, level.Highest, "dB", 1, false) : null;
        if (Parameter(target) is not { } parameter) return null;
        return Song?.Range(parameter) ?? Shown(parameter).FirstOrDefault()?.Range;
    }

    /// <summary>The value of a target now, or null.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The value with its unit.</returns>
    public static string? ValueOf(LearnTarget target) =>
        StudioLevel.Find(target?.Level) is { } level ? level.Text : Parameter(target!) is { } parameter ? Shown(parameter).FirstOrDefault()?.Text ?? Song?.Text(parameter) : null;

    /// <summary>The parameter a control has, as an encoder shows it: its position is the one of the control.</summary>
    /// <param name="key">The key of the control.</param>
    /// <returns>The parameter, or null for an action, for no mapping and for a block that is not in the song.</returns>
    public static LaunchkeyKnob? KnobOf(string key)
    {
        if ((State.Find(key) ?? Global.Find(key)) is not { Mode.Encoding: KnobEncoding.Absolute } mapping) return null;
        if (Parameter(mapping.Target) is not { } target || PlaceOf(target) is not { } place) return null;
        if (StudioLevel.Find(target.Level) is { } level) return new LaunchkeyKnob(target.Key, "Studio", level.Name, mapping.TravelOf(place), level.Text);
        return new LaunchkeyKnob("parameter\n" + target.Block + "\n" + target.Name, target.Block, target.Name, mapping.TravelOf(place), ValueOf(target) ?? string.Empty);
    }

    /// <summary>The control that is in view for a target, or null.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The control.</returns>
    internal static FrameworkElement? InView(LearnTarget target) => Shown(target).FirstOrDefault(s => s.Element.IsVisible)?.Element;

    /// <summary>Says a line in the status bar.</summary>
    /// <param name="line">The line.</param>
    internal static void Tell(string line) => Said?.Invoke(line);

    /// <summary>Forgets the knobs that are shown (a test starts without the ones of another).</summary>
    internal static void DropKnobs() => Live.Clear();

    private static void Add(LearnSpot spot)
    {
        spot.Keep();
        LearnPopup.Use();
        Live.RemoveAll(w => !w.TryGetTarget(out FrameworkElement? e) || ReferenceEquals(e, spot.Element));
        Live.Add(new WeakReference<FrameworkElement>(spot.Element));
        Paint(spot);
    }

    private static LearnItem ItemOf(LearnTarget target) =>
        target.Command is null && Shown(target).FirstOrDefault() is { IsSwitch: true } ? target.Item with { Shape = LearnShape.Switch } : target.Item;

    private static bool[] TakenOf(string port) =>
        TakenNotes.TryGetValue(port, out bool[]? notes) ? notes : TakenNotes.Count < 64 ? TakenNotes.GetOrAdd(port, static _ => new bool[16 * 128]) : TakenElsewhere;

    // other mappings: what was held, learned or could be undone belongs to the ones before
    private static void Start()
    {
        Follower.Forget();
        Down.Clear();
        guessing = null;
        undo = [];
        asked = null;
        Picking = false;
        Flow.Rest();
        Moved();
    }

    // a mapping that learning made
    private static void Write(LearnAct act, int value)
    {
        if (act.Do != LearnDo.Write || asked is not { } target) return;
        KnobLearnState state = Of(act.Scope);
        KnobEncoding encoding = act.Encoding ?? KnobEncoding.Absolute;
        MidiMapping? before = state.Find(act.Control);
        MidiMapping made = before?.Target.Key == target.Key   // learned again for what it does: its range and its takeover stay
            ? before with { Mode = before.Mode with { Encoding = encoding }, Device = heardOn }
            : new MidiMapping(target) { Mode = new KnobMode(encoding), Device = heardOn, Press = act.Press };
        if (!state.Put(act.Control, made)) return;
        undo = [(act.Scope, act.Control, before)];
        Follower.Forget(act.Control);
        Presses.Is(act.Control, value);   // the press that taught an action does not run it, nor does its release
        guessing = act.Encoding is not null && ControlKeys.Read(act.Control) is { Note: false } ? (state, act.Control, Flow.Guess) : null;
        Store([act.Scope]);
        Moved();
    }

    private static int Drive(string key, bool note, int value, string? device)
    {
        KnobLearnState state = State.Find(key) is not null ? State : Global;
        if (state.Find(key) is not { } mapping || !Listens(mapping, device)) return 0;
        bool down = value >= (note ? 1 : 64), was = down ? !Down.Add(key) : Down.Remove(key);
        bool pressed = note ? down : Presses.Is(key, value);
        bool held = mapping.Press == ButtonPress.Momentary;
        if (mapping.Target.Command is { } command)
        {
            if (held ? down && !was : pressed) RunCommand?.Invoke(command);
            else if (held && was && !down && Released(command) is { } back) RunCommand?.Invoke(back);
            return 0;
        }

        if (Parameter(mapping.Target) is not { } target || PlaceOf(target) is not { } now) return 0;   // its block is not there: nothing to move
        if (held) return down == was ? 0 : Turn(target, down != mapping.Invert ? mapping.Max : mapping.Min);
        if (note || mapping.Press is not null)
        {
            bool high = Math.Abs(now - mapping.Max) <= Math.Abs(now - mapping.Min);
            return pressed ? Turn(target, high ? mapping.Min : mapping.Max) : 0;
        }

        Recognise(state, key, value);
        mapping = state.Find(key)!;
        if (Follower.Move(key, mapping.Mode, value, mapping.TravelOf(now)) is not { } travel) return 0;
        int turned = Turn(target, mapping.PlaceOf(travel));
        Follower.Landed(key, mapping.TravelOf(PlaceOf(target) ?? now));
        if (turned > 0) Turned?.Invoke(key, value);
        return turned;
    }

    // what letting go does for an action that is on while its button is down
    private static string? Released(string command) => command switch { "play" => "stop", "record" or "metronome" => command, _ => null };

    private static bool Listens(MidiMapping mapping, string? device) =>
        mapping.Device is not { } own || device is null || own == device || !connected.Contains(own);

    private static LearnTarget? Parameter(LearnTarget target) =>
        target.Command is not null ? null : target.Chosen is { } knob ? Song?.Chosen(knob) : Song is { } from ? from.Home(target) : target;

    // the places are over the range of the song, so a mapping means the same with the panel of its block open and closed
    private static double? PlaceOf(LearnTarget target)
    {
        if (StudioLevel.Find(target.Level) is { } level) return level.Place;
        if (Shown(target).FirstOrDefault() is not { } spot) return Song?.Place(target);
        return spot.Range is not null && Song?.Range(target) is { } range ? range.PlaceOf(spot.Value) : spot.Place;
    }

    private static int Turn(LearnTarget target, double place)
    {
        if (StudioLevel.Find(target.Level) is { } level)
        {
            level.SetPlace(place);   // the sliders follow it
            return 1;
        }

        List<LearnSpot> spots = [.. Shown(target)];
        if (spots.Count == 0) return Song?.Turn(target, place) == true ? 1 : 0;
        ParameterRange? range = Song?.Range(target);
        return spots.Count(spot => spot.Drive(range is null || spot.Range is not { } own ? place : own.PlaceOf(range.ValueOf(place))));
    }

    // the first values after learning say what kind of knob it is; the person can change it in the list of mappings
    private static void Recognise(KnobLearnState state, string key, int value)
    {
        if (guessing is not { } g || g.Key != key || !ReferenceEquals(g.State, state)) return;
        KnobMode mode = state.ModeOf(key);
        if (g.Guess.See(value) is { } encoding && encoding != mode.Encoding)
        {
            state.SetMode(key, mode with { Encoding = encoding });
            Follower.Forget(key);
            Store([ReferenceEquals(state, Global) ? LearnScope.Global : LearnScope.Project]);
            Changed?.Invoke();
        }

        if (g.Guess.Done) guessing = null;
    }

    // a change by the person: one undo at a time
    private static void Did(List<(LearnScope Scope, string Key, MidiMapping? Before)> changes)
    {
        if (changes.Count == 0) return;
        foreach ((_, string key, _) in changes) Follower.Forget(key);
        if (Flow.Phase == LearnPhase.Assigned) Flow.Rest();
        undo = changes;
        Store([.. changes.Select(c => c.Scope).Distinct()]);
        Moved();
    }

    private static void Store(IReadOnlyList<LearnScope> scopes)
    {
        if (scopes.Contains(LearnScope.Project)) Save?.Invoke(State.Serialize());
        if (scopes.Contains(LearnScope.Global)) SaveGlobal?.Invoke(Global.Serialize());
    }

    // something of the mappings or of the learning changed
    private static void Moved()
    {
        Refresh();
        if (Flow.Phase is LearnPhase.Heard or LearnPhase.Assigned or LearnPhase.Cancelled)
        {
            timer ??= NewTimer();
            timer.Start();
        }
        else
        {
            timer?.Stop();
        }

        if (Says is { Length: > 0 } says) Said?.Invoke(says);
        foreach (LearnSpot spot in Spots()) Paint(spot);
        Changed?.Invoke();
    }

    private static DispatcherTimer NewTimer()
    {
        DispatcherTimer made = new() { Interval = TimeSpan.FromMilliseconds(50) };
        made.Tick += (_, _) => Tick();
        return made;
    }

    private static bool IsWanted(LiveMidiMessage message) => Volatile.Read(ref waiting) || Volatile.Read(ref table).Has(message, Device(message.Port));

    private static string Device(string port)
    {
        if (Devices.TryGetValue(port, out string? device)) return device;
        device = DeviceOf?.Invoke(port) ?? port;
        if (Devices.Count < 256) Devices[port] = device;
        return device;
    }

    private static void Refresh()
    {
        Volatile.Write(ref waiting, Flow.Active);
        Volatile.Write(ref table, new ControlTable([State.Mappings, Global.Mappings], connected));
    }

    private static List<LearnSpot> Spots()
    {
        List<LearnSpot> found = [];
        Live.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (WeakReference<FrameworkElement> w in Live)
        {
            if (w.TryGetTarget(out FrameworkElement? e) && LearnSpot.Of(e) is { } spot) found.Add(spot);
        }

        return found;
    }

    private static IEnumerable<LearnSpot> Shown(LearnTarget target) => Spots().Where(s => s.Target.Key == target.Key && s.IsThere);

    /// <summary>Shows on a control whether it is learned or mapped.</summary>
    /// <param name="spot">The control.</param>
    internal static void Paint(LearnSpot spot)
    {
        LearnTarget target = spot.Target;
        bool learning = Flow.Active && asked?.Key == target.Key;
        string? word = !learning ? null : Flow.Phase switch { LearnPhase.Waiting => "MIDI Learn", LearnPhase.Conflict => "In use", _ => Flow.Control!.Name };
        IReadOnlyList<(LearnScope Scope, string Key)> controls = ControlsOf(target);
        string about = controls.Count == 0 ? "right click or L: MIDI Learn" : string.Join("; ", controls.Select(c => FullName(c.Key, Of(c.Scope).Find(c.Key)?.Device)));
        spot.Show(word, controls.Count > 0, about);
    }

    /// <summary>The controls that have a mapping, for the thread of a driver. It never changes: another mapping makes another table.</summary>
    private sealed class ControlTable
    {
        private readonly ControlSet any;
        private readonly Dictionary<int, string> only = [];

        public ControlTable(IReadOnlyList<IReadOnlyDictionary<string, MidiMapping>> scopes, HashSet<string> there)
        {
            Dictionary<string, MidiMapping> first = new(StringComparer.Ordinal);
            foreach ((string key, MidiMapping mapping) in scopes.SelectMany(s => s)) first.TryAdd(key, mapping);
            any = ControlSet.OfKeys(first.Keys);
            foreach ((string key, MidiMapping mapping) in first)
            {
                if (mapping.Device is { } device && there.Contains(device) && ControlKeys.Read(key) is { } k) only[Slot(k.Note, k.Channel, k.Number)] = device;
            }
        }

        public static ControlTable Empty { get; } = new([], []);

        public bool Has(LiveMidiMessage message, string device) =>
            any.Has(message) && (!only.TryGetValue(Slot(message.Kind != LiveMidiKind.Control, message.Channel, message.Number), out string? own) || own == device);

        private static int Slot(bool note, int channel, int number) => (note ? 16 * 128 : 0) + ((channel - 1) * 128) + number;
    }
}
