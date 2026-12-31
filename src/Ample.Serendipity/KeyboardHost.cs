using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The drum block the keys play.</summary>
/// <param name="Block">Its name.</param>
/// <param name="Keys">The voice of each key of a drum-voice block, or null.</param>
public sealed record KeysDrums(string Block, Ample.Audio.Live.DrumKeys? Keys);

/// <summary>What the Keyboard panel needs from the Studio. What is not given is not shown, or the panel does it itself.</summary>
/// <param name="Song">Gives the song that is shown (the block chosen on its board is what the keys play), or null.</param>
public sealed record KeyboardHost(Func<SongDocument?> Song)
{
    /// <summary>Gets or sets the router every key, pad and wheel goes through: it plays the sound and tells the recorder. Null: the panel plays and records on its own.</summary>
    public Action<LiveMidiMessage>? Router { get; set; }

    /// <summary>Gets or sets what tells whether the letters of the computer keyboard play in the whole window: they stand on the keys then, also without the focus here.</summary>
    public Func<bool>? LettersPlay { get; set; }

    /// <summary>Gets or sets what plays a note of a take that is listened to (<see cref="InputRouter.Audition"/>).</summary>
    public Action<LiveTarget, int, int>? Audition { get; set; }

    /// <summary>Gets or sets what plays a key without a router when Fuse does not (a test gives a silent one); null for the General MIDI sound.</summary>
    public Func<int, int, Task>? OwnSound { get; set; }

    /// <summary>Gets or sets what the keys play through the router, and why that is not the chosen block (or an empty text).</summary>
    public Func<(string Sound, string Instead)>? LiveSound { get; set; }

    /// <summary>Gets or sets what gives a line about a sound that plays, but not as it should (<see cref="LiveInstruments.SaysOf"/>), or an empty text.</summary>
    public Func<string>? Says { get; set; }

    /// <summary>Gets or sets what gives the drum block the keys play, or null for another sound: the voices stand on the keys, and the view goes to the drums when it is chosen.</summary>
    public Func<KeysDrums?>? Drums { get; set; }

    /// <summary>Gets or sets what switches MIDI in and tells whether it is on.</summary>
    public Func<bool, bool>? MidiIn { get; set; }

    /// <summary>Gets or sets what tells whether MIDI in is on.</summary>
    public Func<bool>? MidiIsOn { get; set; }

    /// <summary>Gets or sets what ends everything that sounds.</summary>
    public Action? AllNotesOff { get; set; }

    /// <summary>Gets or sets the recorder of the Studio, which hears every key; null: the panel has its own.</summary>
    public TakeSession? Takes { get; set; }

    /// <summary>Gets or sets what is done after a choice for recording changed (the Studio saves its settings).</summary>
    public Action? SettingsChanged { get; set; }

    /// <summary>Gets or sets what is done after another own sound was chosen.</summary>
    public Action<int>? OwnProgramChanged { get; set; }

    /// <summary>Gets or sets what asks where a MIDI file is saved, with the name it proposes; null when nothing can be saved.</summary>
    public Func<string, string?>? AskMidiFile { get; set; }

    /// <summary>Gets or sets what opens another panel ("midi-devices", "midi-mappings", "audio-setup", "sound-packs").</summary>
    public Action<string>? Open { get; set; }

    /// <summary>Gets or sets what gives the choice of effects while playing (<see cref="LiveEffectChoices"/>).</summary>
    public Func<string>? Effects { get; set; }

    /// <summary>Gets or sets what sets that choice.</summary>
    public Action<string>? SetEffects { get; set; }

    /// <summary>Gets or sets what gives the effects the keys do not go through (<see cref="LiveInstruments.EffectsOf"/>).</summary>
    public Func<LiveEffectsReport>? EffectsReport { get; set; }

    /// <summary>Gets or sets what says why the keys cannot play a block of the project, or null; asked outside the window's thread.</summary>
    public Func<BlockNode, string, string?> WhyNot { get; set; } = LiveSounds.WhyNot;

    /// <summary>Gets or sets what tells whether the keys play a plugin of the song (<see cref="LiveInstruments.PlaysPlugin"/>).</summary>
    public Func<bool>? PlaysPlugin { get; set; }

    /// <summary>Gets or sets what gives the choice "Plugins on the keys" of the project (<see cref="PluginKeysChoice.Of"/>).</summary>
    public Func<string>? PluginKeys { get; set; }

    /// <summary>Gets or sets what sets that choice (<see cref="PluginKeysChoice.Set"/>).</summary>
    public Action<string>? SetPluginKeys { get; set; }

    /// <summary>Gets or sets what tells whether the person was told once that song and keys share a plugin.</summary>
    public Func<bool>? PluginShareTold { get; set; }

    /// <summary>Gets or sets what remembers that the person was told.</summary>
    public Action? RememberPluginShare { get; set; }

    /// <summary>Gets or sets what the sound sets need (the choice of the keys, the favourites, the songs), or null: the Instrument menu has no sets.</summary>
    public SoundSetHost? Sets { get; set; }

    /// <summary>Gets or sets what gives the output latency for the recording options: the milliseconds, and whether they were measured.</summary>
    public Func<(double Ms, bool Measured)?>? OutputLatency { get; set; }
}

/// <summary>A button that opens choices under it. A click beside them or Esc closes them.</summary>
public sealed class Flyout : ToggleButton
{
    [ThreadStatic]
    private static Flyout? open;   // a control belongs to the thread that made it

    private readonly Popup popup;
    private readonly string tip;

    /// <summary>Initializes a new instance of the <see cref="Flyout"/> class.</summary>
    /// <param name="text">The word on the button.</param>
    /// <param name="tip">Its tooltip.</param>
    /// <param name="content">The choices.</param>
    public Flyout(string text, string tip, UIElement content)
    {
        SetResourceReference(StyleProperty, typeof(ToggleButton));
        Padding = new Thickness(8, 1, 8, 1);
        MinHeight = 24;
        ToolTip = this.tip = tip;
        Label = text;
        Border frame = new() { Padding = new Thickness(12, 8, 12, 8), BorderThickness = new Thickness(1), Child = content };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        frame.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
        popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, Child = frame };
        Checked += (_, _) =>
        {
            Opening?.Invoke();
            IsHitTestVisible = false;   // the click that closes the choices does not open them again
            open = this;
            popup.IsOpen = true;
        };
        popup.Opened += (_, _) => Shown?.Invoke();
        Unchecked += (_, _) => popup.IsOpen = false;
        popup.Closed += (_, _) =>
        {
            IsChecked = false;
            if (ReferenceEquals(open, this)) open = null;
            Dispatcher.BeginInvoke(() => IsHitTestVisible = true, DispatcherPriority.Input);
        };
        frame.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = ShutOpen();
        };
    }

    /// <summary>Raised before the choices show.</summary>
    public event Action? Opening;

    /// <summary>Raised when the choices are on the screen.</summary>
    public event Action? Shown;

    /// <summary>Esc: closes the choices that are open and gives their button the focus. The window asks this before its own Esc, which stops the song.</summary>
    /// <returns>False when none are open.</returns>
    public static bool ShutOpen()
    {
        if (open is not { IsChecked: true } now) return false;
        now.Shut();
        now.Focus();
        return true;
    }

    /// <summary>Gets a value indicating whether a long word ends in three dots when the button has a <see cref="FrameworkElement.MaxWidth"/>; the whole word is in the tooltip.</summary>
    public bool Trims { get; init; }

    /// <summary>Gets or sets the word on the button.</summary>
    public string Label
    {
        get => AutomationProperties.GetName(this);
        set
        {
            Content = Trims
                ? new TextBlock { Text = value + " ▾", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = tip + ": " + value }
                : value + " ▾";
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>Closes the choices.</summary>
    public void Shut() => IsChecked = false;
}

/// <summary>Plays the notes of a take once, with the timing it would be written with. The moments come from the caller, so a test needs no wait.</summary>
/// <param name="play">Plays a note: the target, the pitch and the velocity, 0 to let go.</param>
/// <param name="turn">Turns a knob: the block, the parameter and the value; null for the value the song has.</param>
internal sealed class TakeListen(Action<LiveTarget, int, int> play, Action<string, string, double?>? turn = null)
{
    private readonly List<(double Seconds, string Block, string Parameter, double Value)> moves = [];
    private readonly HashSet<(string Block, string Parameter)> turned = [];
    private int nextMove;
    private readonly List<(double Seconds, LiveTarget Target, int Pitch, int Velocity)> events = [];
    private readonly HashSet<(LiveTarget Target, int Pitch)> sounding = [];
    private int next;

    /// <summary>Raised when it starts and when it ends, whoever ended it: the one place the button, the timer and the words follow.</summary>
    public event Action? Changed;

    /// <summary>Gets a value indicating whether notes are left to play.</summary>
    public bool IsOn { get; private set; }

    /// <summary>Starts from the first bar that is kept.</summary>
    /// <param name="parts">The parts.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="knobs">The knobs that were turned, or null.</param>
    /// <param name="from">The beat of the song the bars that are kept begin at.</param>
    public void Start(IReadOnlyList<KeptPart> parts, double tempo, IReadOnlyList<KnobLane>? knobs = null, double from = 0)
    {
        Stop();
        double beat = 60 / (double.IsFinite(tempo) && tempo > 0 ? tempo : 120);
        events.Clear();
        foreach (KeptPart part in parts)
        {
            foreach (KeptNote note in part.Notes)
            {
                double at = Math.Max(0, note.Start - (part.InSong ? part.From : 0)) * beat;
                events.Add((at, part.Target, note.Pitch, Math.Clamp(note.Velocity, 1, 127)));
                events.Add((at + (note.Length * beat), part.Target, note.Pitch, 0));
            }
        }

        events.Sort((a, b) => a.Seconds != b.Seconds ? a.Seconds.CompareTo(b.Seconds) : a.Velocity.CompareTo(b.Velocity));   // the end of a note before the next on its key
        moves.Clear();
        foreach (KnobLane lane in knobs ?? [])
        {
            int lap = lane.Points[^1].Lap;   // the lap that counts at Keep
            moves.AddRange(lane.Points.Where(p => p.Lap == lap).Select(p => (Math.Max(0, p.Beat - from) * beat, lane.Block, lane.Parameter, p.Value)));
        }

        moves.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        (next, nextMove) = (0, 0);
        Turn(events.Count + moves.Count > 0);
    }

    /// <summary>Plays what is due.</summary>
    /// <param name="seconds">The time since the start.</param>
    public void Step(double seconds)
    {
        for (; IsOn && next < events.Count && events[next].Seconds <= seconds; next++)
        {
            (_, LiveTarget target, int pitch, int velocity) = events[next];
            if (velocity > 0 ? !sounding.Add((target, pitch)) : !sounding.Remove((target, pitch))) continue;   // two layers on one key are one key
            play(target, pitch, velocity);
        }

        for (; IsOn && nextMove < moves.Count && moves[nextMove].Seconds <= seconds; nextMove++)
        {
            (_, string block, string parameter, double value) = moves[nextMove];
            turned.Add((block, parameter));
            turn?.Invoke(block, parameter, value);
        }

        if (next >= events.Count && nextMove >= moves.Count) Stop();
    }

    /// <summary>Stops, and lets go of what sounds.</summary>
    public void Stop()
    {
        foreach ((LiveTarget target, int pitch) in sounding) play(target, pitch, 0);
        sounding.Clear();
        foreach ((string block, string parameter) in turned) turn?.Invoke(block, parameter, null);
        turned.Clear();
        Turn(false);
    }

    private void Turn(bool on)
    {
        if (IsOn == on) return;
        IsOn = on;
        Changed?.Invoke();
    }
}
