using System.Collections.Concurrent;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The Novation Launchkey MK4 in the Studio (M25, LK8): it takes the DAW port of the device over, gives it back when it is disposed (the Studio closes, or the
/// integration is switched off), and starts again after an unplug or a crash. Anything unexpected gives the device back as a plain keyboard. <see cref="Handle"/> runs on the thread of the
/// driver and only hands on; everything else runs on the window's thread.
/// </summary>
public sealed class LaunchkeyProfile : IDeviceProfile
{
    /// <summary>How long the device may take to answer (milliseconds).</summary>
    public const int AnswerMs = 1000;

    /// <summary>How long a press may have waited for the window, in milliseconds: an older one is not done any more, a release always is.</summary>
    public const int OldPressMs = 1000;

    private const int MostWaiting = 1024;
    private const int LookAgainMs = 2000;   // how often it looks for a device that refused
    private const int LongestPauseMs = 30_000;   // between two tries after the drawing failed
    private const int NoteMs = 1000;   // the least time between two lines for the log
    private const int MostUnknown = 5, MostUnknownBytes = 32;   // the messages of the device that go to the log
    private const string NoDrawing = "Connected. Text only: the drawings stopped. Trying again.";

    private readonly IMidiPorts ports;
    private readonly ILaunchkeyStudio studio;
    private readonly IStudioTransport transport;
    private readonly Action<LiveMidiMessage> play;
    private readonly Action<Action> post;
    private readonly Func<long> now;
    private readonly Action drain;
    private readonly bool threaded;
    private readonly ConcurrentQueue<(LaunchkeyEvent Event, long At)> waiting = new();
    private readonly int[] places = new int[LaunchkeyProtocol.Knobs];   // where each encoder is, or how far it turned: one event waits per encoder
    private readonly int[] steps = new int[LaunchkeyProtocol.Knobs];
    private readonly int[] knobWaits = new int[2 * LaunchkeyProtocol.Knobs];
    private volatile LaunchkeyProfiles names = new(new Dictionary<string, string>());
    private DisplayCenter? center;
    private volatile Link? link;   // the port that is taken over: read on the thread of the driver
    private volatile bool heard;
    private volatile bool disposed;
    private bool following;
    private int posted;
    private long lookAt;   // when to look again without a device
    private string? blocked;   // the port on which something went wrong: left alone until it is gone
    private long? askedAt;
    private readonly ConcurrentQueue<string> unknown = new();   // system exclusive messages that are not the answer to a picture, for the log
    private int unknownHeard;
    private const int MostStrange = 12;   // messages without a rule, each once
    private readonly HashSet<int> strange = new(MostStrange);   // the thread of the port only
    private readonly HashSet<int> buttonsHeard = new(64);   // what each button sends goes to the log once
    private int triesNoted;
    private int modesSaid;
    private int sysExHeard;
    private string? note;   // the newest line for the log that was not raised yet
    private long notedAt = long.MinValue / 2;
    private readonly bool[] padDown = new bool[LaunchkeyProtocol.Pads];   // pads of the mode for clips that sound as a drum; thread of the driver

    /// <summary>Initializes a new instance of the <see cref="LaunchkeyProfile"/> class. Call <see cref="Look"/> once the ports are open.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="studio">What the pads and encoders reach.</param>
    /// <param name="transport">The transport.</param>
    /// <param name="play">Plays a note of the pads in Drum mode as if it came from the first port, on the thread of the driver (the router's entry).</param>
    /// <param name="post">Runs something on the window's thread, later.</param>
    /// <param name="now">The time in milliseconds; read on the thread of the driver too.</param>
    /// <param name="threaded">Everything that is sent goes on a thread of its own (the Studio); else at once (a test).</param>
    public LaunchkeyProfile(
        IMidiPorts ports, ILaunchkeyStudio studio, IStudioTransport transport, Action<LiveMidiMessage> play, Action<Action> post, Func<long> now,
        bool threaded = false)
    {
        this.ports = ports ?? throw new ArgumentNullException(nameof(ports));
        this.studio = studio ?? throw new ArgumentNullException(nameof(studio));
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.play = play ?? throw new ArgumentNullException(nameof(play));
        this.post = post ?? throw new ArgumentNullException(nameof(post));
        this.now = now ?? throw new ArgumentNullException(nameof(now));
        this.threaded = threaded;
        drain = Drain;
        ports.Changed += PortsChanged;
        ports.SysExReceived += HearSysEx;
    }

    /// <summary>Raised on the window's thread when a control was touched for MIDI Learn that this profile uses itself, with the reason in one line.</summary>
    public event Action<string>? Taken;

    /// <summary>Raised on the window's thread with a line for the log: how the display answers, and the first messages of the device that are not known. Once a second at the most.</summary>
    public event Action<string>? DisplayNoted;

    /// <summary>Gets or sets the version that is shown when the device connects.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets whether something waits for a control now (MIDI Learn, or Map in Perform).</summary>
    public Func<bool> Learning { get; set; } = () => false;

    /// <summary>Gets or sets whether an encoder (0 to 7) is given to MIDI Learn or a mapping now; set before <see cref="Look"/>. Asked on the window's thread.</summary>
    public Func<int, bool> Given { get; set; } = _ => false;

    /// <summary>Raised on the window's thread when <see cref="Status"/> changed.</summary>
    public event Action? StatusChanged;

    /// <inheritdoc/>
    public string Name => "Launchkey";

    /// <summary>Gets the last thing that went wrong, for the log: the status says it in words for a person.</summary>
    public Exception? Fault { get; private set; }

    /// <summary>Writes a turn that was not written yet into the song: before the question to save, and before a song closes.</summary>
    public void Flush()
    {
        if (link is { } at) Try(at.Surface.Flush);
    }

    /// <summary>An encoder turned the parameter that MIDI Learn gave it (window's thread): the display shows it.</summary>
    /// <param name="encoder">The encoder, 0 to 7.</param>
    /// <param name="value">Where it is, 0 to 127.</param>
    public void ShowMapped(int encoder, int value)
    {
        if (link is { } at && encoder is >= 0 and < LaunchkeyProtocol.Knobs) Try(() => at.Surface.ShowMapped(encoder, value));
    }

    /// <summary>Gets the control port that is held, or null.</summary>
    public string? Port => link?.Control;

    /// <summary>Gets what the settings say about the device.</summary>
    public string Status { get; private set; } = "Not connected";

    /// <summary>
    /// Gets or sets the screens of AMPLE: the display of the device becomes one of them. Without it the device shows its own text. Set before <see cref="Look"/>, on the
    /// window's thread; what the person chooses there works at once.
    /// </summary>
    public DisplayCenter? Center
    {
        get => center;
        set
        {
            if (center is not null) center.Changed -= Follow;
            center = value;
            if (center is null) return;
            center.Changed += Follow;
        }
    }

    /// <summary>Gets or sets which device a port belongs to. A change gives the device back and looks again; the roles of the ports have to be asked again after it.</summary>
    public LaunchkeyProfiles Names
    {
        get => names;
        set
        {
            LaunchkeyProfiles before = names;
            names = value ?? throw new ArgumentNullException(nameof(value));
            if (disposed || link is not { } at) return;
            if (before.PortOf(at.Control) == names.PortOf(at.Control) && before.PortOf(at.Keyboard) == names.PortOf(at.Keyboard)) return;   // another device was changed
            Release();
            Look();
        }
    }

    /// <inheritdoc/>
    public MidiPortRole? RoleOf(string port) => names.PortOf(port)?.Role;

    /// <inheritdoc/>
    public bool Handle(LiveMidiMessage message)
    {
        if (link is not { } at) return false;
        if (message.Port != at.Control)
        {
            // a key of the keyboard ends the logo; the note itself goes on to the music
            if (at.Splashes && message is { Kind: LiveMidiKind.NoteOn, Value: > 0 } && message.Port == at.Keyboard)
            {
                int key = message.Number;
                post(() => link?.Surface.Screens?.Key(key));
            }

            return false;
        }

        heard = true;
        if (LaunchkeyProtocol.Read(message.Kind, message.Channel, message.Number, message.Value) is not { } e)
        {
            if (strange.Count < MostStrange && strange.Add(Which(message))) Write("No rule for", message);
            return true;   // never music
        }

        if (e.Kind == LaunchkeyEventKind.Button && buttonsHeard.Count < 64 && buttonsHeard.Add(Which(message))) Write("Button " + (LaunchkeyButton)e.Index, message);
        e = AsDrum(at, e, ref message);
        if (e.Kind is LaunchkeyEventKind.Drum or LaunchkeyEventKind.DrumPress) play(message with { Port = at.Keyboard, Channel = 10 });
        if (e.Kind is LaunchkeyEventKind.Press or LaunchkeyEventKind.DrumPress) return true;
        if (e.Kind is LaunchkeyEventKind.Knob or LaunchkeyEventKind.Turn)
        {
            bool place = e.Kind == LaunchkeyEventKind.Knob;
            if (place) Volatile.Write(ref places[e.Index], e.Value);
            else Interlocked.Add(ref steps[e.Index], e.Value);
            if (Interlocked.Exchange(ref knobWaits[place ? e.Index : e.Index + LaunchkeyProtocol.Knobs], 1) != 0) return true;   // the one that waits takes this too
        }
        else if (waiting.Count >= (IsPress(e) ? MostWaiting : 2 * MostWaiting))
        {
            return true;   // presses are refused first: what lets go still has room
        }

        waiting.Enqueue((e, now()));
        if (Interlocked.Exchange(ref posted, 1) == 0) post(drain);
        return true;
    }

    // without a set in Perform a pad of the mode for clips is the drum of its place; what was hit as a drum ends as one
    private LaunchkeyEvent AsDrum(Link at, LaunchkeyEvent e, ref LiveMidiMessage message)
    {
        if (e.Kind is not (LaunchkeyEventKind.Pad or LaunchkeyEventKind.Press) || e.Index is < 0 or >= LaunchkeyProtocol.Pads) return e;
        if (e.Kind == LaunchkeyEventKind.Pad && e.Value > 0) padDown[e.Index] = at.Surface.PadsAreDrums;
        if (!padDown[e.Index]) return e;
        if (e.Kind == LaunchkeyEventKind.Pad && e.Value == 0) padDown[e.Index] = false;
        message = message with { Number = LaunchkeyProtocol.DrumNote(e.Index) };
        return e with { Kind = e.Kind == LaunchkeyEventKind.Pad ? LaunchkeyEventKind.Drum : LaunchkeyEventKind.DrumPress };
    }

    /// <summary>Looks which ports are there (window's thread): takes the device over, or notices that it is gone.</summary>
    public void Look()
    {
        if (disposed) return;
        IReadOnlyList<MidiPortInfo> all = ports.Ports;
        (MidiPortInfo Port, LaunchkeyPortName Name)? found = null;
        string? error = null;
        foreach (MidiPortInfo one in all)
        {
            if (names.PortOf(one.Name) is not { Role: MidiPortRole.Control } name) continue;
            error ??= one.Error;
            if (found is null && one is { Role: MidiPortRole.Control, HasOutput: true, Error: null }) found = (one, name);
        }

        if (blocked is not null && all.All(p => p.Name != blocked)) blocked = null;
        if (found is not { } there)
        {
            Forget();
            bool used = error?.Contains("another program", StringComparison.OrdinalIgnoreCase) == true;
            Say(error is null ? "Not connected" : used ? "In use by another program" : "Could not be opened: " + error);
            return;
        }

        if (blocked == there.Port.Name) return;
        if (link is { } same && same.Control == there.Port.Name)
        {
            Ask(same);   // it may have been unplugged and back between two looks
            return;
        }

        Forget();
        string keyboard = all.FirstOrDefault(p => names.PortOf(p.Name) is { Role: MidiPortRole.Keyboard } n && n.Device == there.Name.Device)?.Name ?? there.Name.Device;
        string port = there.Port.Name;
        DeviceSender sender = new(bytes => ports.Send(port, bytes), threaded);
        Link made = new(port, keyboard, there.Name, new LaunchkeySurface(sender.Post, now, there.Name.Mini, studio, transport), sender);
        made.Surface.Given = i => Given(i);
        made.Surface.ModeSaid = (mode, expected) =>
        {
            if (++modesSaid <= MostUnknown) unknown.Enqueue($"Pads: the device says mode {mode}, expected {expected}");
        };
        made.Surface.Screens = center?.Director;
        made.Surface.Display = Wanted(made);
        waiting.Clear();
        Array.Clear(knobWaits);
        Array.Clear(steps);
        Array.Clear(padDown);
        heard = false;
        link = made;
        Say("No answer yet");
        Try(() =>
        {
            made.Surface.Connect();
            askedAt = now();
        });
    }

    // for the log, a handful of times for each device: what no rule takes, and what a button really sends
    private void Write(string what, LiveMidiMessage message) =>
        unknown.Enqueue($"{what}: {message.Kind}, channel {message.Channel}, number {message.Number}, value {message.Value}");

    private static int Which(LiveMidiMessage message) => ((int)message.Kind << 16) | (message.Channel << 8) | Math.Clamp(message.Number, 0, 127);

    /// <summary>About ten times a second (window's thread): the lights, the positions and the display follow the Studio.</summary>
    public void Poll()
    {
        if (link is not { } at)
        {
            if (disposed || now() < lookAt) return;
            lookAt = now() + LookAgainMs;
            Look();   // a device that refused can be back without a change of the ports
            return;
        }

        if (askedAt is { } asked)
        {
            if (heard)
            {
                askedAt = null;
                if (!at.Proven) Prove(at);
                else Say(at.Silent ? NoDrawing : "Connected");
            }
            else if (at.Asked && now() - asked >= AnswerMs)
            {
                // it answered before and does not now: it started again as a plain keyboard
                at.Asked = at.Proven = at.Silent = false;
                TakeScreen(at);
                at.Surface.Display = Wanted(at);
                Say("No answer yet");
                Try(at.Surface.Connect);
            }
        }

        LookAtDisplay(at);
        LookAtTry(at);
        at.Splashes = at.Proven && center?.Director.Model.Kind == ScreenKind.Splash;   // also one that was asked for in the simulator

        Try(at.Surface.Poll);
        if (now() - notedAt < NoteMs) return;
        string? line = note;
        if (line is null && !unknown.TryDequeue(out line)) return;
        (note, notedAt) = (null, now());
        DisplayNoted?.Invoke(line);
    }

    // a display that does not answer still draws: its pictures go on a clock. Text comes when the drawing itself failed; it is tried again after 2, 4, 8, 16 and then
    // every 30 seconds
    private void LookAtDisplay(Link at)
    {
        if (at.Pump is { Silent: true } silent)
        {
            Fault = silent.Fault ?? Fault;
            at.Silent = true;
            at.Tries++;
            int pause = Math.Min(LongestPauseMs, 1000 << Math.Min(at.Tries, 5));
            at.AgainAt = now() + pause;
            note = $"Display stopped: the drawing failed, try {at.Tries}, next in {pause / 1000} s";
            Follow();
            Say(NoDrawing);
        }
        else if (at.AgainAt is { } again && now() >= again)
        {
            (at.AgainAt, at.Silent) = (null, false);
            Follow();
        }
        else if (at.Pump is { Sent: > 0 } fine)
        {
            if (at.OnClock != fine.OnClock && (!fine.OnClock || now() - at.ShownSince >= AnswerMs))
            {
                at.OnClock = fine.OnClock;
                note = fine.OnClock
                    ? $"Display without answers: pictures on a clock, {fine.Sent} sent, {fine.Answered} answered (last {fine.LastAnswerMs} ms), " +
                        $"{Volatile.Read(ref sysExHeard)} SysEx heard, queue {at.Sender.Waiting}"
                    : $"Display answers: {fine.LastAnswerMs} ms, {fine.Sent} sent, {fine.Answered} answered";
            }

            if (at.Tries == 0) return;
            Say("Connected");

            if (now() - at.ShownSince > LongestPauseMs) at.Tries = 0;   // it was fine for a while: the pauses start short again
        }
    }

    // a picture over the one the device shows while Shift is down: whether it is seen is not known here, only what was sent and answered
    private void LookAtTry(Link at)
    {
        if (at.Screen is not { } screen) return;
        if (screen.Tried != at.TriesSeen) (at.TriesSeen, at.TriedAt) = (screen.Tried, now());
        if (at.TriedAt is not { } since || now() - since < AnswerMs) return;
        at.TriedAt = null;
        if (++triesNoted <= MostUnknown) unknown.Enqueue($"Shift: picture to display 21h and show; {screen.Answered} answers in {now() - since} ms");
    }

    // the first answer: this is the device, and not only a port with its name
    private void Prove(Link at)
    {
        at.Proven = true;
        Say("Connected");
        if (center is not null) center.Device = LaunchkeyProfiles.Screens[at.Name.Mini ? 1 : 0];   // tells the simulator, which may follow it
        Follow();
        if (center is null) return;
        at.Splashes = true;
        string device = at.Name.Device.Length > 0 ? at.Name.Device : at.Keyboard;
        center.Director.Splash(Version.Length > 0 ? "Version " + Version : string.Empty, "Connected", device, arrives: true);
        Try(() => at.Surface.Welcome(Version, device));
    }

    private DisplayMode Wanted(Link at) => center is null ? DisplayMode.Text : at.Silent && center.OnDevice ? DisplayMode.Text : center.DeviceMode;

    // the display of the device does what was chosen
    private void Follow()
    {
        if (link is not { } at || center is null || following) return;
        following = true;   // the center says that a screen came or went while it does this
        try
        {
            if (at.Attempt != center.Attempt)
            {
                (at.Attempt, at.Silent, at.Tries, at.AgainAt) = (center.Attempt, false, 0, null);
                if (at.Proven) Say("Connected");
            }

            Follow(at, center, Wanted(at));
        }
        finally
        {
            following = false;
        }
    }

    private void Follow(Link at, DisplayCenter from, DisplayMode wanted)
    {
        if (wanted != at.Surface.Display)
        {
            TakeScreen(at);   // first: the picture goes before the text comes
            Try(() => at.Surface.Display = wanted);
        }

        if (link != at || !at.Proven || at.Pump is not null || wanted is not (DisplayMode.Graphics or DisplayMode.Mixed)) return;
        DeviceSender sender = at.Sender;
        string control = at.Control;
        at.Screen = new LaunchkeyScreen(
            at.Name.Mini,
            wanted == DisplayMode.Mixed ? LaunchkeyProtocol.ScreenMoment : LaunchkeyProtocol.ScreenStill,
            Send,
            () => sender.Waiting > 0 || ports.IsBusy(control));
        at.Pump = from.Add(at.Screen);
        (at.ShownSince, at.OnClock) = (now(), null);

        // in the order of the lights and texts. A frame waits until the one before it left, so at most one of them is in the queue
        bool Send(byte[] frame)
        {
            sender.Post(frame);
            return !sender.Failed;
        }
    }

    private void TakeScreen(Link at)
    {
        (at.TriesSeen, at.TriedAt) = (0, null);
        if (at.Pump is not { } pump) return;
        at.Pump = null;
        at.Screen = null;
        center?.Remove(pump);
    }

    // the device is not ours (any more)
    private void Forget()
    {
        if (link is not { } at) return;
        link = null;
        askedAt = null;
        lookAt = now() + LookAgainMs;
        TakeScreen(at);
        at.Sender.Drop();
        if (center is not null) center.Device = null;
    }

    // on the thread of the driver
    private void HearSysEx(string port, byte[] message)
    {
        if (link is not { } at || (port != at.Control && port != at.Keyboard)) return;   // the guide does not say on which port the answer comes
        if (port == at.Control) heard = true;
        Interlocked.Increment(ref sysExHeard);
        if (LaunchkeyProtocol.IsBitmapAnswer(message))
        {
            at.Screen?.Hear(message);
            return;
        }

        if (Volatile.Read(ref unknownHeard) >= MostUnknown || Interlocked.Increment(ref unknownHeard) > MostUnknown) return;
        string hex = Convert.ToHexString(message.AsSpan(0, Math.Min(message.Length, MostUnknownBytes)));
        unknown.Enqueue($"Unknown SysEx on the {(port == at.Control ? "DAW" : "keys")} port, {message.Length} bytes: {hex}");
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (disposed) return;
        ports.Changed -= PortsChanged;
        ports.SysExReceived -= HearSysEx;
        Release();
        Center = null;
        disposed = true;
    }

    private void PortsChanged() => post(Look);

    private void Ask(Link at)
    {
        heard = false;
        at.Asked = true;
        askedAt = now();
        Try(() => at.Sender.Post(LaunchkeyProtocol.AskPadMode()));
    }

    private void Drain()
    {
        Volatile.Write(ref posted, 0);
        while (waiting.TryDequeue(out (LaunchkeyEvent Event, long At) one))
        {
            LaunchkeyEvent e = Newest(one.Event);
            if (link is not { } at) return;
            if (IsPress(e) && now() - one.At > OldPressMs) continue;   // the window stood still: three old hits on Play are no Play, Stop, Play
            if (e.Value != 0 && Learning() && NotFree(e.Kind) is { } why) Taken?.Invoke(why);
            Try(() => at.Surface.Handle(e));
        }
    }

    // of an encoder that turned more often than the window looked only where it is now counts, or the sum of its steps
    private LaunchkeyEvent Newest(LaunchkeyEvent e)
    {
        if (e.Kind is not (LaunchkeyEventKind.Knob or LaunchkeyEventKind.Turn)) return e;
        bool place = e.Kind == LaunchkeyEventKind.Knob;
        Interlocked.Exchange(ref knobWaits[place ? e.Index : e.Index + LaunchkeyProtocol.Knobs], 0);   // first: a turn that comes now makes an event of its own
        return e with { Value = place ? Volatile.Read(ref places[e.Index]) : Interlocked.Exchange(ref steps[e.Index], 0) };
    }

    private static bool IsPress(LaunchkeyEvent e) => e.Value > 0 && e.Kind is LaunchkeyEventKind.Pad or LaunchkeyEventKind.Drum or LaunchkeyEventKind.Button;

    // what the device does while AMPLE has it: MIDI Learn hears nothing of these, so it says why
    private string? NotFree(LaunchkeyEventKind kind) => kind switch
    {
        LaunchkeyEventKind.Knob => "The encoders already turn the chosen block. Choose a Custom mode on the Launchkey to map them.",
        LaunchkeyEventKind.Pad => "The pads start clips now. Choose Drum or a Custom mode on the Launchkey to map them.",
        LaunchkeyEventKind.Button => "This button belongs to the Launchkey profile.",
        _ => null,
    };

    // gives the device back as a plain keyboard
    private void Release()
    {
        if (link is not { } at) return;
        TakeScreen(at);   // no frame after the goodbye
        Try(at.Surface.Close);
        at.Sender.Dispose();   // the goodbye has a moment to get out
        Forget();
    }

    private void Try(Action act)
    {
        try
        {
            act();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // whatever it was, the person has a keyboard: the device goes back to its own mode and is left alone
            if (link is { } at)
            {
                blocked = at.Control;
                TakeScreen(at);
                at.Sender.Post(LaunchkeyProtocol.Drums(false));
                at.Sender.Post(LaunchkeyProtocol.Daw(false));
                at.Sender.Dispose();
            }

            Forget();
            Fault = e;
            Say("Stopped. The keys play on.");
            return;
        }

        if (link is not { Sender.Failed: true }) return;
        Forget();   // the port is gone or refuses: it looks again after a while and at the next change of the ports
        Say("Not connected");
    }

    private void Say(string status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke();
    }

    private sealed class Link(string control, string keyboard, LaunchkeyPortName name, LaunchkeySurface surface, DeviceSender sender)
    {
        public DeviceSender Sender => sender;

        public string Control => control;

        public string Keyboard => keyboard;

        public LaunchkeyPortName Name => name;

        // whether it answered since it was taken over
        public bool Proven { get; set; }

        // how the pictures go, as the log knows it; null: not told yet
        public bool? OnClock { get; set; }

        // whether the drawing failed: text only; how often that was, and when it is tried again
        public bool Silent { get; set; }

        public int Tries { get; set; }

        public long? AgainAt { get; set; }

        public long ShownSince { get; set; }

        // the tries over the picture of Shift: how many were seen here, and when the last one was
        public int TriesSeen { get; set; }

        public long? TriedAt { get; set; }

        public int Attempt { get; set; }

        public FramePump? Pump { get; set; }

        // read on the thread of the driver
        public volatile LaunchkeyScreen? Screen;

        // whether a key may still end the logo; read and cleared on the thread of the driver
        public volatile bool Splashes;

        public LaunchkeySurface Surface => surface;

        // whether the question was asked of a device that was taken over before
        public bool Asked { get; set; }
    }
}
