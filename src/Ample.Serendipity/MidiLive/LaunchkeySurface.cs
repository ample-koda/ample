using System.Globalization;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// What the pads, encoders, buttons and the display of a Launchkey do in AMPLE (M25, LK8), without ports, windows or a clock of its own: events go in, messages
/// come out, and everything of the song goes through <see cref="ILaunchkeyStudio"/> and <see cref="IStudioTransport"/>. Used on one thread, the window's.
/// The twin of web/lib/launchkey-surface.mjs; both are held to spec-tests/twins/launchkey-surface.json.
/// </summary>
public sealed class LaunchkeySurface
{
    /// <summary>A turn is one change of the song, written when the encoder rests this long (milliseconds).</summary>
    public const int RestMs = 400;

    private const int ModeMs = 500;   // how long the device may still say the mode it had before one was set
    private const int RepaintMs = 300;   // the lights go once more this long after the device said its new mode
    private const int RefreshMs = 200;   // one light goes again this often, so each of them every few seconds
    private const int HoldMs = 500, StepMs = 250, FastAfterMs = 2000, FastMs = 100;   // Up and Down that are held: before the first step, between two, and after a while
    private const int MostSteps = 256;   // of one press: a key up can get lost
    private const int SettleMs = 2000;   // how long a written value may take to come back from the song
    private const int Dim = 16, Lit = 127, WaitColour = 1, SceneColour = 3, LowTempo = 20, HighTempo = 300;

    private static readonly LaunchkeyButton[] Lights =
        [LaunchkeyButton.Play, LaunchkeyButton.Record, LaunchkeyButton.Up, LaunchkeyButton.Down, LaunchkeyButton.Scene, LaunchkeyButton.Func];

    private readonly Action<byte[]> send;
    private readonly Func<long> now;
    private readonly bool mini;
    private readonly ILaunchkeyStudio studio;
    private readonly IStudioTransport transport;
    private readonly (int Colour, LaunchkeyLight Light)?[] sentPads = new (int, LaunchkeyLight)?[LaunchkeyProtocol.Pads];
    private readonly long?[] mappedAt = new long?[LaunchkeyProtocol.Knobs];   // when an encoder with a mapping turned last
    private readonly int?[] sentDrums = new int?[LaunchkeyProtocol.Pads];   // the lights of the Drum mode; those of the mode for clips are in sentPads
    private readonly int?[] sentKnobs = new int?[LaunchkeyProtocol.Knobs];
    private readonly Dictionary<LaunchkeyButton, int> sentLights = [];
    private readonly Dictionary<(int Target, int Field), string> sentText = [];
    private readonly HashSet<int> held = [];
    private readonly Dictionary<uint, int> nearest = [];
    private readonly Dictionary<string, Turning> turning = new(StringComparer.Ordinal);
    private int padMode = LaunchkeyProtocol.PadModeDaw;   // what the device chooses when DAW mode starts (p10)
    private int knobMode = LaunchkeyProtocol.KnobModePlugin;
    private bool shift, scenesShown, moment, connected, askAgain;
    private long? repaintAt;
    private long refreshedAt;
    private int refreshed;   // the pad or button light that went again last
    private long? modeSetAt;   // the mode of the pads was set here and the device did not confirm it yet
    private volatile bool clips;   // Perform is open with a set: read on the thread of the driver
    private DisplayMode display = DisplayMode.Text;
    private int row, firstLane, bank;
    private const int Middle = 64, Edge = 8;   // where the encoder of a list stands, and how near to its end it goes back there
    private const double VolumeStep = 0.5;   // dB
    private const int NotchSteps = 2, NotchMs = 1000;   // at 0 dB a volume takes this many steps to go on; after a rest it goes on at once
    private readonly (int Left, long At)[] notches = new (int, long)[2];
    private (LaunchkeyButton Button, long Since, long At, int Steps)? going;   // the button that goes through the sounds
    private bool saidInShift;
    private RollScale? sentScale;
    private (double Beats, long At)? seeked;
    private (int Bpm, long At)? tempo;

    /// <summary>Initializes a new instance of the <see cref="LaunchkeySurface"/> class.</summary>
    /// <param name="send">Sends a message to the DAW port.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="mini">Whether the device is a Mini.</param>
    /// <param name="studio">The Studio.</param>
    /// <param name="transport">The transport.</param>
    public LaunchkeySurface(Action<byte[]> send, Func<long> now, bool mini, ILaunchkeyStudio studio, IStudioTransport transport)
    {
        this.send = send ?? throw new ArgumentNullException(nameof(send));
        this.now = now ?? throw new ArgumentNullException(nameof(now));
        this.studio = studio ?? throw new ArgumentNullException(nameof(studio));
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.mini = mini;
    }

    /// <summary>Gets or sets what decides the drawings, or null. It hears what turns, is hit and is moved here.</summary>
    public ScreenDirector? Screens { get; set; }

    /// <summary>
    /// Gets or sets what the display does (the browser asks its own permission for it). A change works at once: the texts and what comes up by itself follow it. The
    /// drawings are not sent here (<see cref="LaunchkeyScreen"/>).
    /// </summary>
    public DisplayMode Display
    {
        get => display;
        set
        {
            if (display == value) return;
            display = value;
            if (!connected) return;
            sentText.Clear();
            moment = false;
            if (value == DisplayMode.Off)
            {
                send(LaunchkeyProtocol.Hide(mini, LaunchkeyProtocol.ScreenMoment));
                send(LaunchkeyProtocol.Hide(mini, LaunchkeyProtocol.ScreenStill));
                for (int i = 0; i < LaunchkeyProtocol.Knobs; i++) send(LaunchkeyProtocol.Layout(mini, LaunchkeyProtocol.ScreenKnob + i, 4));   // as the device begins (p18)
                return;
            }

            Arrange();
            Refresh();
            if (StillText) send(LaunchkeyProtocol.Show(mini, LaunchkeyProtocol.ScreenStill));
        }
    }

    private bool StillText => display is DisplayMode.Text or DisplayMode.Mixed;

    /// <summary>Gets a value indicating whether every pad is a drum, also in the mode for clips: there is no set to start. Read on any thread.</summary>
    public bool PadsAreDrums => !clips;

    /// <summary>Takes the device over: DAW mode off and on again (it may still be on after a crash), the Drum mode to this port, and every light.</summary>
    public void Connect()
    {
        send(LaunchkeyProtocol.Daw(false));
        send(LaunchkeyProtocol.Daw(true));
        send(LaunchkeyProtocol.Drums(true));
        padMode = LaunchkeyProtocol.PadModeDaw;
        clips = HasSet(studio.Clips);
        (modeSetAt, askAgain, repaintAt, refreshedAt) = (null, false, null, now());
        if (!clips) SetPadMode(LaunchkeyProtocol.PadModeDrum);
        knobMode = LaunchkeyProtocol.KnobModePlugin;
        saidInShift = false;
        sentScale = null;
        SetShift(false);
        going = null;
        held.Clear();
        ForgetPads();
        Array.Clear(sentKnobs);
        Array.Clear(mappedAt);
        sentLights.Clear();
        sentText.Clear();
        moment = false;
        connected = true;
        Arrange();
        Refresh();
        if (StillText) send(LaunchkeyProtocol.Show(mini, LaunchkeyProtocol.ScreenStill));
        send(LaunchkeyProtocol.AskPadMode());   // the first answer says that the device listens
        send(LaunchkeyProtocol.AskKnobMode());
        TellScale();
    }

    // The scale button and the chords of the device follow the song. Only a change goes out: what the person chooses on the device stays until then, and the scale is never turned on here
    private void TellScale()
    {
        if (studio.Scale is not { } scale || scale == sentScale) return;
        sentScale = scale;
        if (LaunchkeyProtocol.ScaleNumber(scale.Id) is not { } number) return;
        send(LaunchkeyProtocol.ScaleRoot(scale.Root));
        send(LaunchkeyProtocol.ScaleType(number));
    }

    private void ForgetPads()
    {
        Array.Clear(sentPads);
        Array.Clear(sentDrums);
    }

    private void PaintAgain()
    {
        ForgetPads();
        repaintAt = now() + RepaintMs;
    }

    // a light that got lost on its way does not stay wrong: they all go again in turn, slowly. A light that moves by itself is left alone
    private void RefreshOne()
    {
        if (repaintAt is { } at && now() >= at)
        {
            repaintAt = null;
            ForgetPads();
        }

        if (now() - refreshedAt < RefreshMs) return;
        refreshedAt = now();
        refreshed = (refreshed + 1) % (LaunchkeyProtocol.Pads + Lights.Length);
        if (refreshed >= LaunchkeyProtocol.Pads)
        {
            sentLights.Remove(Lights[refreshed - LaunchkeyProtocol.Pads]);
            return;
        }

        sentDrums[refreshed] = null;
        if (sentPads[refreshed] is { Light: LaunchkeyLight.Still }) sentPads[refreshed] = null;
    }

    private static bool HasSet(LaunchkeySet? set) => set is not null && (set.Lanes.Count > 0 || set.Scenes.Count > 0);

    private void SetPadMode(int mode)
    {
        padMode = mode;
        modeSetAt = now();
        ForgetPads();
        send(LaunchkeyProtocol.SetPadMode(mode));
    }

    // Perform opened with a set: the pads are its clips. It closed: they are drums. In between the mode the person chose on the device stays
    private void FollowPerform(LaunchkeySet? set)
    {
        bool open = HasSet(set);
        if (open == clips) return;
        clips = open;
        held.Clear();
        SetPadMode(open ? LaunchkeyProtocol.PadModeDaw : LaunchkeyProtocol.PadModeDrum);
        send(LaunchkeyProtocol.AskPadMode());
    }

    // the device says its mode: true when it is not the choice of the person
    private bool Confirms(int mode)
    {
        if (mode != padMode) ModeSaid?.Invoke(mode, padMode);
        if (modeSetAt is not { } at || now() - at >= ModeMs) return mode == padMode;
        if (mode != padMode)
        {
            askAgain = true;   // most likely the mode it had before; it is asked once more
            return true;
        }

        modeSetAt = null;
        PaintAgain();   // what was sent before the device was in this mode can be lost
        return true;
    }

    /// <summary>Gets or sets what hears that the device says another mode of the pads than the one it should have: the mode and the expected one. For the log.</summary>
    public Action<int, int>? ModeSaid { get; set; }

    /// <summary>Gets or sets whether an encoder (0 to 7) is given to something else (MIDI Learn, a mapping): then it gets no position and no name of the block.</summary>
    public Func<int, bool> Given { get; set; } = _ => false;

    /// <summary>An encoder turned the parameter that MIDI Learn gave it: the display shows it, whatever the page.</summary>
    /// <param name="encoder">The encoder, 0 to 7.</param>
    /// <param name="value">Where it is, 0 to 127.</param>
    public void ShowMapped(int encoder, int value)
    {
        (sentKnobs[encoder], mappedAt[encoder]) = (value, now());
        if (studio.Mapped(encoder) is not { } knob) return;
        if (display == DisplayMode.Text) Line(LaunchkeyProtocol.ScreenKnob + encoder, 2, knob.Text);
        Screens?.Knob(knob.Title, knob.Name, knob.Text, knob.Norm, [], NameOf(knob.Key));
    }

    /// <summary>Writes every turn that was not written yet.</summary>
    public void Flush()
    {
        foreach (string key in turning.Where(t => !t.Value.Done).Select(t => t.Key).ToList()) Write(key);
        WriteTempo();
    }

    /// <summary>Gives the device back as a plain keyboard; a turn that was not written yet is written.</summary>
    public void Close()
    {
        Flush();
        connected = false;
        if (display != DisplayMode.Off)
        {
            send(LaunchkeyProtocol.Hide(mini, LaunchkeyProtocol.ScreenMoment));
            send(LaunchkeyProtocol.Hide(mini, LaunchkeyProtocol.ScreenStill));
        }

        send(LaunchkeyProtocol.Drums(false));
        send(LaunchkeyProtocol.Daw(false));
    }

    /// <summary>The device answered for the first time: in Text it says so for a moment (the logo of the other modes is of <see cref="Screens"/>).</summary>
    /// <param name="version">The version of AMPLE, or empty.</param>
    /// <param name="device">The name of the device.</param>
    public void Welcome(string version, string device)
    {
        if (display == DisplayMode.Text) Lines(("AMPLE " + version).TrimEnd(), "Connected", device);
    }

    /// <summary>Takes one event of the device.</summary>
    /// <param name="e">The event.</param>
    public void Handle(LaunchkeyEvent e)
    {
        if (e.Kind == LaunchkeyEventKind.Pad && !clips) e = e with { Kind = LaunchkeyEventKind.Drum };   // no clip to start: a hit is never dead
        bool answers = (e.Kind == LaunchkeyEventKind.PadMode && Confirms(e.Value)) || (e.Kind == LaunchkeyEventKind.KnobMode && e.Value == knobMode);
        bool strikes = e.Kind == LaunchkeyEventKind.Drum;   // it says so itself, below
        if (!answers && !strikes && (e.Value != 0 || e.Kind == LaunchkeyEventKind.Knob)) Screens?.Touch();   // an answer says what the device has: nobody touched it
        switch (e.Kind)
        {
            case LaunchkeyEventKind.Drum:
                if (e.Value > 0) held.Add(e.Index);
                else held.Remove(e.Index);
                Screens?.Strike(e.Index, e.Value > 0, LookAt(e.Index).Name);
                PaintDrum(e.Index);
                return;
            case LaunchkeyEventKind.PadMode:
                if (!answers)
                {
                    padMode = e.Value;
                    modeSetAt = null;
                    PaintAgain();
                    if (padMode == LaunchkeyProtocol.PadModeDrum) Screens?.Drums();
                }

                break;
            case LaunchkeyEventKind.KnobMode:
                if (e.Value != knobMode)
                {
                    knobMode = e.Value;
                    bank = 0;
                    Array.Clear(sentKnobs);
                    ShowBars(-1, string.Empty);
                }

                break;
            case LaunchkeyEventKind.Button when (LaunchkeyButton)e.Index == LaunchkeyButton.Shift:
                SetShift(e.Value > 0);
                return;
            case LaunchkeyEventKind.Button:
                if (e.Value > 0) Press((LaunchkeyButton)e.Index);
                else if (going?.Button == (LaunchkeyButton)e.Index) going = null;
                break;
            case LaunchkeyEventKind.Pad:
                if (e.Value > 0) PressPad(e.Index);
                break;
            case LaunchkeyEventKind.Knob:
                TurnKnob(e.Index, e.Value);
                return;
            case LaunchkeyEventKind.Turn:
                TurnTransport(e.Index, e.Value);
                return;
            default:
                return;
        }

        Refresh();
    }

    /// <summary>About ten times a second: writes what rests, and sends what changed.</summary>
    public void Poll()
    {
        IReadOnlyList<LaunchkeyKnob> knobs = Page();
        foreach ((string key, Turning turn) in turning.ToList())
        {
            if (!turn.Done)
            {
                if (now() - turn.At >= RestMs) Write(key);
                continue;
            }

            LaunchkeyKnob? knob = knobs.FirstOrDefault(k => k.Key == key);
            if (knob is null || knob.Norm != turn.Before || now() - turn.At >= SettleMs) turning.Remove(key);   // the song has the value now
        }

        if (tempo is { } t && now() - t.At >= RestMs) WriteTempo();
        if (askAgain && now() - (modeSetAt ?? 0) >= ModeMs)
        {
            (askAgain, modeSetAt) = (false, null);
            send(LaunchkeyProtocol.AskPadMode());
        }

        TellScale();
        GoOn();
        RefreshOne();
        Refresh();
    }

    private void Choose(LaunchkeyButton button, bool again) => SayChosen(studio.ChooseBlock(button == LaunchkeyButton.Up ? -1 : 1), again);

    // the device covers it while Shift is down, so it comes once more when Shift goes up
    private void SayChosen(string? name, bool again = false)
    {
        saidInShift = shift;
        LaunchkeyChosen? chosen = name is null || Screens is not { On: true } ? null : studio.Chosen;
        name ??= "No instruments";
        string place = chosen is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{chosen.List} {chosen.Place} / {chosen.Count}");
        Screens?.Choice("Instrument", chosen?.Name ?? name, again, chosen?.From ?? string.Empty, place);
        if (display == DisplayMode.Text) Lines("Instrument", name, string.Empty);
    }

    private void GoOn()
    {
        if (going is not { } on || now() < on.At) return;
        if (on.Steps + 1 >= MostSteps)
        {
            going = null;
            return;
        }

        Choose(on.Button, true);
        going = on with { Steps = on.Steps + 1, At = now() + (now() - on.Since >= FastAfterMs ? FastMs : StepMs) };
    }

    private void SetShift(bool on)
    {
        shift = on;
        if (Screens is { } screens) screens.Held = on;
        if (on) return;
        if (saidInShift && display == DisplayMode.Text) send(LaunchkeyProtocol.Show(mini, LaunchkeyProtocol.ScreenMoment));
        saidInShift = false;
    }

    private static int Rows(LaunchkeySet set) => set.Lanes.Count == 0 ? 0 : set.Lanes.Max(l => l.Clips.Count);

    private static T? At<T>(IReadOnlyList<T>? list, int index)
        where T : class => list is not null && index >= 0 && index < list.Count ? list[index] : null;

    private IReadOnlyList<LaunchkeyKnob> Page() => PageOf(knobMode) is { } page ? studio.Knobs(page) : [];

    private static LaunchkeyKnobPage? PageOf(int mode) => mode switch
    {
        LaunchkeyProtocol.KnobModePlugin => LaunchkeyKnobPage.Plugin,
        LaunchkeyProtocol.KnobModeMixer => LaunchkeyKnobPage.Mixer,
        LaunchkeyProtocol.KnobModeSends => LaunchkeyKnobPage.Sends,
        _ => null,
    };

    private void Line(int target, int field, string words)
    {
        if (sentText.GetValueOrDefault((target, field)) == words) return;
        sentText[(target, field)] = words;
        send(LaunchkeyProtocol.Text(mini, target, field, words));
    }

    // which displays there are, and which come up by themselves: a drawing has to stay when an encoder moves
    private void Arrange()
    {
        if (display == DisplayMode.Off) return;
        if (StillText) send(LaunchkeyProtocol.Layout(mini, LaunchkeyProtocol.ScreenStill, 2));
        for (int i = 0; i < LaunchkeyProtocol.Knobs; i++) send(LaunchkeyProtocol.Layout(mini, LaunchkeyProtocol.ScreenKnob + i, 2, display == DisplayMode.Text));
    }

    // something for a moment: the same words as text and as a drawing
    private void Say(string title, string name, string value)
    {
        Screens?.Place(title, name, value);
        if (display == DisplayMode.Text) Lines(title, name, value);
    }

    private void Lines(string title, string name, string value)
    {
        if (!moment) send(LaunchkeyProtocol.Layout(mini, LaunchkeyProtocol.ScreenMoment, 2));
        moment = true;
        Line(LaunchkeyProtocol.ScreenMoment, 0, title);
        Line(LaunchkeyProtocol.ScreenMoment, 1, name);
        Line(LaunchkeyProtocol.ScreenMoment, 2, value);
        send(LaunchkeyProtocol.Show(mini, LaunchkeyProtocol.ScreenMoment));
    }

    // sends what changed since the last time
    private void Refresh()
    {
        LaunchkeySet? set = studio.Clips;
        FollowPerform(set);
        ShowCells();
        PaintPads(set);
        PaintLights(set);
        PaintKnobs();
        if (!StillText) return;
        (string title, string name) = ScreenDirector.Resting(studio.Block, studio.Song, studio.Sound);
        Line(LaunchkeyProtocol.ScreenStill, 0, title);
        Line(LaunchkeyProtocol.ScreenStill, 1, name);
        Line(LaunchkeyProtocol.ScreenStill, 2, Bpm(Whole(transport.Tempo)));
    }

    // The lights of both modes are kept right all the time, whatever mode the device says it has: on the second trial a pad kept its old colour after Pad Mapping, because
    // a light only went to the mode that was believed
    private void PaintPads(LaunchkeySet? set)
    {
        for (int i = 0; i < LaunchkeyProtocol.Pads; i++) PaintDrum(i);
        if (!clips) return;
        for (int i = 0; i < LaunchkeyProtocol.Pads; i++) PaintClip(i, set);   // after them, as in the browser: the vectors hold the order
    }

    // the palette is only searched for a colour that was not seen before
    private int Nearest(uint rgb)
    {
        if (nearest.TryGetValue(rgb, out int known)) return known;
        if (nearest.Count >= 256) nearest.Clear();
        return nearest[rgb] = LaunchkeyProtocol.NearestColour(rgb);
    }

    private void PaintClip(int i, LaunchkeySet? set)
    {
        LaunchkeyClip? clip = At(At(set?.Lanes, firstLane + (i % 8))?.Clips, row + (i / 8));
        LaunchkeyScene? scene = At(set?.Scenes, i);
        LaunchkeyClipState state = (scenesShown ? scene?.State : clip?.State) ?? LaunchkeyClipState.Off;
        int colour = state switch
        {
            LaunchkeyClipState.Off => 0,
            LaunchkeyClipState.Wait => WaitColour,
            _ => scenesShown ? SceneColour : Nearest(clip!.Colour),
        };
        LaunchkeyLight light = state switch
        {
            LaunchkeyClipState.Queued => LaunchkeyLight.Flash,
            LaunchkeyClipState.Playing => LaunchkeyLight.Pulse,
            _ => LaunchkeyLight.Still,
        };
        if (sentPads[i] == (colour, light)) return;
        sentPads[i] = (colour, light);
        if (light == LaunchkeyLight.Pulse)
        {
            send(LaunchkeyProtocol.Pad(i, colour, light));
            return;
        }

        send(LaunchkeyProtocol.Pad(i, colour));
        if (light == LaunchkeyLight.Flash) send(LaunchkeyProtocol.Pad(i, 0, light));   // between its colour and off
    }

    // the drum a pad plays: the one it was given, else that of its own note
    private int DrumAt(int pad) => studio.DrumOf(LaunchkeyProtocol.DrumNote(pad));

    // how a pad looks: as it was made to look, else as its drum
    private DrumLook LookAt(int pad) => studio.LookOf(LaunchkeyProtocol.DrumNote(pad)) ?? DrumLook.Of(DrumAt(pad));

    // the cells of the display follow the drums of the pads
    private void ShowCells()
    {
        if (Screens is not { On: true } screens) return;
        for (int i = 0; i < LaunchkeyProtocol.Pads; i++)
        {
            if (i < screens.Cells.Count && screens.Cells[i] == LookAt(i).Cell) continue;
            screens.Cells = [.. Enumerable.Range(0, LaunchkeyProtocol.Pads).Select(pad => LookAt(pad).Cell)];
            return;
        }
    }

    // the drum of a pad in Drum mode, and without a set also in the mode for clips
    private void PaintDrum(int i)
    {
        DrumLook look = LookAt(i);
        int colour = held.Contains(i) ? look.Lit : look.Dim;
        if (sentDrums[i] != colour)
        {
            sentDrums[i] = colour;
            send(LaunchkeyProtocol.DrumPad(i, colour));
        }

        if (clips || sentPads[i] == (colour, LaunchkeyLight.Still)) return;
        sentPads[i] = (colour, LaunchkeyLight.Still);
        send(LaunchkeyProtocol.Pad(i, colour));
    }

    private void PaintLights(LaunchkeySet? set)
    {
        bool paged = set is not null && !scenesShown;
        bool? own = set is null ? studio.PlaysOwn : null;
        foreach (LaunchkeyButton button in Lights)
        {
            int want = button switch
            {
                LaunchkeyButton.Play => transport.IsPlaying || studio.Take is { Playing: true } ? Lit : Dim,
                LaunchkeyButton.Record => transport.IsRecording ? Lit : Dim,
                LaunchkeyButton.Up => paged && row > 0 ? Lit : 0,
                LaunchkeyButton.Down => paged && row + 2 < Rows(set!) ? Lit : 0,
                LaunchkeyButton.Scene when set is null => own switch { true => Lit, false => Dim, _ => 0 },
                LaunchkeyButton.Scene => At(set?.Scenes, row) is not null ? Lit : 0,
                _ => set is null ? 0 : scenesShown ? Lit : Dim,
            };
            if (sentLights.TryGetValue(button, out int was) && was == want) continue;
            sentLights[button] = want;
            send(LaunchkeyProtocol.Button(button, want));
        }
    }

    private void PaintKnobs()
    {
        if (PageOf(knobMode) is null) return;
        IReadOnlyList<LaunchkeyKnob> knobs = Page();
        int last = ((knobs.Count + LaunchkeyProtocol.Knobs - 1) / LaunchkeyProtocol.Knobs) - 1;
        bank = Math.Max(0, Math.Min(bank, last));
        for (int i = 0; i < LaunchkeyProtocol.Knobs; i++)
        {
            if (Given(i))
            {
                PaintMapped(i);
                continue;
            }

            LaunchkeyKnob? knob = At(knobs, (bank * LaunchkeyProtocol.Knobs) + i);
            bool turns = knob is not null && turning.ContainsKey(knob.Key);
            int at = knob is null ? 0 : knob.Steps > 1 ? Middle : Whole(knob.Norm * 127);
            if (!turns && sentKnobs[i] != at)
            {
                sentKnobs[i] = at;
                send(LaunchkeyProtocol.Knob(i, at));
            }

            if (display != DisplayMode.Text) continue;
            Line(LaunchkeyProtocol.ScreenKnob + i, 0, knob?.Title ?? "AMPLE");
            Line(LaunchkeyProtocol.ScreenKnob + i, 1, knob?.Name ?? "-");
            if (!turns) Line(LaunchkeyProtocol.ScreenKnob + i, 2, knob?.Text ?? "-");
        }
    }

    // an encoder with a mapping stands where its parameter is, so the first turn does not jump and does not have to pick it up
    private void PaintMapped(int i)
    {
        LaunchkeyKnob? knob = studio.Mapped(i);
        if (knob is null) sentKnobs[i] = null;   // an action, or a block that is not in this song: its own position goes out again once it is back
        else if ((mappedAt[i] is not { } at || now() - at >= RestMs) && sentKnobs[i] != Whole(knob.Norm * 127))
        {
            sentKnobs[i] = Whole(knob.Norm * 127);
            send(LaunchkeyProtocol.Knob(i, sentKnobs[i]!.Value));
        }

        if (display != DisplayMode.Text) return;
        Line(LaunchkeyProtocol.ScreenKnob + i, 0, knob?.Title ?? "MIDI Learn");
        Line(LaunchkeyProtocol.ScreenKnob + i, 1, knob?.Name ?? "Mapped");
        Line(LaunchkeyProtocol.ScreenKnob + i, 2, knob?.Text ?? "-");
    }

    private void Write(string key)
    {
        Turning turn = turning[key];
        studio.Turn(key, turn.Norm, true);
        turning[key] = turn with { Done = true, At = now() };
    }

    private void WriteTempo()
    {
        if (tempo is not { } t) return;
        tempo = null;
        studio.SetTempo(t.Bpm);
    }

    private void TurnKnob(int index, int value)
    {
        int was = sentKnobs[index] ?? Middle;
        sentKnobs[index] = value;   // where the encoder is now
        if (At(Page(), (bank * LaunchkeyProtocol.Knobs) + index) is not { } knob) return;
        double norm = value / 127.0;
        if (knob.Steps > 1)
        {
            // a list: one choice for each message, whichever way it turned and however fast. The encoder never comes to its end
            int step = Math.Sign(value - was);
            if (value is < Edge or > 127 - Edge) send(LaunchkeyProtocol.Knob(index, (sentKnobs[index] = Middle).Value));
            if (step == 0) return;
            norm = Math.Clamp(NormOf(knob) + (step / (knob.Steps - 1.0)), 0, 1);
        }

        turning[knob.Key] = new(norm, knob.Norm, now(), false);
        string shown = studio.Turn(knob.Key, norm, false) ?? "-";
        if (knob.Steps > 1)
        {
            knob = Page().FirstOrDefault(k => k.Key == knob.Key) ?? knob;   // the other half of the name goes along: the family with the sound
            if (display == DisplayMode.Text) Line(LaunchkeyProtocol.ScreenKnob + index, 0, knob.Title);
        }

        if (display == DisplayMode.Text) Line(LaunchkeyProtocol.ScreenKnob + index, 2, shown);
        if (Screens is not { On: true } screens) return;
        if (knobMode != LaunchkeyProtocol.KnobModePlugin) ShowBars(index, shown);
        else screens.Knob(knob.Title, knob.Name, shown, norm, [.. Page().Select(k => new ScreenValue(NameOf(k.Key), NormOf(k), k.Key == knob.Key ? shown : k.Text))], NameOf(knob.Key));
    }

    // the name in the song at the end of a key ("parameter", the block and the name, a line each)
    private static string NameOf(string key) => key[(key.LastIndexOf('\n') + 1)..];

    private double NormOf(LaunchkeyKnob knob) => turning.TryGetValue(knob.Key, out Turning? turn) ? turn.Norm : knob.Norm;

    // the eight volumes or sends that the encoders turn now
    private void ShowBars(int index, string value)
    {
        if (Screens is not { On: true } screens || knobMode is not (LaunchkeyProtocol.KnobModeMixer or LaunchkeyProtocol.KnobModeSends)) return;
        List<LaunchkeyKnob> eight = [.. Page().Skip(bank * LaunchkeyProtocol.Knobs).Take(LaunchkeyProtocol.Knobs)];
        LaunchkeyKnob? moved = At(eight, index);
        string page = knobMode == LaunchkeyProtocol.KnobModeMixer ? "Volume" : "Sends";
        screens.Bars(moved?.Title ?? page, moved?.Name ?? page, value, [.. eight.Select(NormOf)], index);
    }

    private void TurnTransport(int index, int steps)
    {
        if (steps == 0) return;
        switch (index)
        {
            case 0:
                double from = seeked is { } s && now() - s.At < 500 ? s.Beats : transport.PositionBeats;
                double beats = Math.Max(0, (steps > 0 ? Math.Floor(from) : Math.Ceiling(from)) + steps);
                seeked = (beats, now());
                transport.Seek(beats);
                Say("Transport", "Position", Place(beats));
                break;
            case 1:
                Say("Transport", "Zoom", studio.Zoom(steps) ?? "-");
                break;
            case 4:
                JumpToSection(steps > 0);
                break;
            case 5 or 6:
                TurnVolume(index == 5, steps);
                break;
            case 2 or 3:
                Say("Transport", index == 2 ? "Loop start" : "Loop end", studio.MoveLoop(index == 3, steps) ?? "No loop");
                break;
            case 7:
                int bpm = Math.Clamp((tempo?.Bpm ?? Whole(transport.Tempo)) + steps, LowTempo, HighTempo);
                tempo = (bpm, now());
                Say("Transport", "Tempo", Bpm(bpm));
                break;
        }
    }

    private void TurnVolume(bool keys, int steps)
    {
        if (studio.Volume(keys) is not { } volume)
        {
            Say("Transport", keys ? "Keys volume" : "Studio volume", "-");
            return;
        }

        ref (int Left, long At) notch = ref notches[keys ? 0 : 1];
        if (now() - notch.At >= NotchMs) notch.Left = 0;
        double db = Math.Round(volume.Db * 10, MidpointRounding.AwayFromZero) / 10;
        for (int i = Math.Abs(steps); i > 0; i--)
        {
            if (db == 0 && notch.Left > 0)
            {
                notch.Left--;
                continue;
            }

            double next = Math.Round(db + (Math.Sign(steps) * VolumeStep), 1);   // tenths
            if (db != 0 && next * db <= 0) (next, notch.Left) = (0, NotchSteps);   // it stops at 0 dB
            db = Math.Clamp(next, volume.Low, volume.High);
        }

        notch.At = now();
        studio.SetVolume(keys, db);
        string shown = db <= volume.Low ? "Off" : (db > 0 ? "+" : string.Empty) + db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
        if (display == DisplayMode.Text) Lines("Transport", volume.Name, shown);
        Screens?.Bars("Transport", volume.Name, shown, [(db - volume.Low) / (volume.High - volume.Low)], 0);
    }

    private void JumpToSection(bool forward)
    {
        double from = seeked is { } s && now() - s.At < 500 ? s.Beats : transport.PositionBeats;
        List<LaunchkeySection> places = [.. studio.Sections.OrderBy(p => p.Beat)];
        LaunchkeySection? place = forward ? places.Find(p => p.Beat > from + 1e-6) : places.FindLast(p => p.Beat < from - 1e-6);
        if (place is not null)
        {
            seeked = (place.Beat, now());
            transport.Seek(place.Beat);
        }

        Say("Transport", "Section", place?.Name ?? (places.Count > 0 ? "No more" : "No sections"));
    }

    private void Press(LaunchkeyButton button)
    {
        LaunchkeySet? set = studio.Clips;
        switch (button)
        {
            case LaunchkeyButton.Play when !shift && studio.Take is { } take:
                if (!take.Playing && transport.IsPlaying) transport.Stop();   // the take is heard alone
                Say("Transport", "Take", !studio.ToggleTake() ? "No notes" : take.Playing ? "Stopped" : Bars(take.Bars));
                break;
            case LaunchkeyButton.Play when shift:
                StopTake();
                transport.Seek(0);
                if (!transport.IsPlaying) transport.Play();
                break;
            case LaunchkeyButton.Play:
                if (transport.IsPlaying) transport.Stop();
                else transport.Play();
                break;
            case LaunchkeyButton.Stop:
                StopTake();
                transport.Stop();
                break;
            case LaunchkeyButton.Record:
                StopTake();
                transport.ToggleRecord();
                break;
            case LaunchkeyButton.Up or LaunchkeyButton.Down:
                int step = button == LaunchkeyButton.Up ? -1 : 1;
                if (shift || set is null)   // without clips the two buttons have no rows to go through
                {
                    Choose(button, false);
                    going = (button, now(), now() + HoldMs, 0);
                }
                else if (!scenesShown) row = Math.Max(0, Math.Min(row + step, Math.Max(0, Rows(set) - 2)));
                break;
            case LaunchkeyButton.Scene when set is null:
                if (studio.PlaysOwn is not null) SayChosen(studio.SwapSound());
                break;
            case LaunchkeyButton.Scene when shift:
                firstLane = set is not null && firstLane + 8 < set.Lanes.Count ? firstLane + 8 : 0;
                break;
            case LaunchkeyButton.Scene:
                if (At(set?.Scenes, row) is { } scene) studio.LaunchScene(scene.Id);
                break;
            case LaunchkeyButton.Func when shift:
                studio.StopClips();
                break;
            case LaunchkeyButton.Func:
                scenesShown = !scenesShown;
                break;
            case LaunchkeyButton.BankUp:
                bank = Math.Max(0, bank - 1);
                ShowBars(-1, string.Empty);
                break;
            case LaunchkeyButton.BankDown:
                bank = Math.Max(0, Math.Min(bank + 1, ((Page().Count + LaunchkeyProtocol.Knobs - 1) / LaunchkeyProtocol.Knobs) - 1));
                ShowBars(-1, string.Empty);
                break;
        }
    }

    private void StopTake()
    {
        if (studio.Take is { Playing: true }) studio.ToggleTake();
    }

    private void PressPad(int index)
    {
        if (studio.Clips is not { } set) return;   // it closed a moment ago
        if (scenesShown)
        {
            if (At(set.Scenes, index) is { } scene) studio.LaunchScene(scene.Id);
            return;
        }

        LaunchkeyLane? lane = At(set.Lanes, firstLane + (index % 8));
        if (At(lane?.Clips, row + (index / 8)) is { } clip) studio.Launch(lane!.Name, clip.Id);
    }

    private string Place(double beats)
    {
        double perBar = Math.Max(1, studio.BeatsPerBar), bar = Math.Floor(beats / perBar);
        return "Bar " + (bar + 1).ToString("0", CultureInfo.InvariantCulture) + "." + (Math.Floor(beats - (bar * perBar)) + 1).ToString("0", CultureInfo.InvariantCulture);
    }

    // half goes up, as Math.round of the browser
    private static int Whole(double value) => (int)Math.Floor(value + 0.5);

    private static string Bars(int bars) => bars.ToString(CultureInfo.InvariantCulture) + (bars == 1 ? " bar" : " bars");

    private static string Bpm(int bpm) => bpm.ToString(CultureInfo.InvariantCulture) + " BPM";

    private sealed record Turning(double Norm, double Before, long At, bool Done);
}
