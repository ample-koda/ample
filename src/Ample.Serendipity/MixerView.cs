using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The mixer of a song: one strip per input lane of every mixer and bus block (named after the block that feeds the lane), one strip for the bus itself
/// (its own gain, mute, solo and fader knob), one strip for a mixer itself (its fader knob, 0 to 100 %)
/// and a master meter at the end. A strip has a fader (-60 to +12 dB, in tenths), a pan control (-32 to 32), M and S and a
/// level meter. Drawn with the drawing context like the piano roll. The text stays the truth: a finished change raises <see cref="ParameterChanged"/> with
/// the block, the parameter and its whole new value (a list parameter such as <c>gains</c> is written complete, <c>0 -6 0</c>), and the host writes it.
/// Only the master meter moves: the input lanes have an empty meter box for now (per-lane levels are not measured).
/// </summary>
public sealed partial class MixerView : FrameworkElement, ICancelDrag
{
    private static readonly Brush Back = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Brush StripBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush ControlBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1B, 0x1B, 0x1C)));
    private static readonly Brush TextBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Brush DimBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush AccentBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)));
    private static readonly Brush MuteOn = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xC5, 0x4B, 0x3C)));
    private static readonly Brush SoloOn = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xD7, 0xBA, 0x3D)));
    private static readonly Brush HotBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xE5, 0x51, 0x40)));
    private static readonly Brush CapBrush = Frozen(new SolidColorBrush(StudioTheme.Rgb(0xC8, 0xC8, 0xC8)));
    private static readonly Brush DarkText = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1E, 0x1E, 0x1E)));
    private static readonly Pen ChosenPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 2));
    private static readonly Pen LinePen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 1));
    private static readonly Pen ZeroPen = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x6E, 0x6E, 0x74)), 1));
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface BoldFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private const double StripWidth = MixerStripPlan.StripWidth;
    private const double Gap = 4;
    private const double GroupGap = 12;
    private const double NameHeight = 36;
    private const int MinDb = MixerLevels.Min;
    private const int MaxDb = MixerLevels.ScaleMax;   // the top of the fader scale; what a level may be is MixerLevels.Max

    /// <summary>The lowest level of a fader, in dB.</summary>
    public const int MinGain = MinDb;

    /// <summary>The highest level of a strip, in dB (what can be typed; the fader scale ends at +12).</summary>
    public const int MaxGain = MixerLevels.Max;

    private readonly List<Strip> strips = [];

    // the values of the mix parameters as the song has them (from the last Show, then each change made here), so a change writes the whole list
    private readonly Dictionary<(string Block, string Name), string> lists = [];
    private double scrollX;
    private float masterPeak;      // what the master meter shows (falls back slowly)
    private AmpleDocument? pending;   // a song that came while a control was dragged: shown when the drag ends

    private Drag drag = Drag.None;
    private Strip? dragged;
    private Point downAt;
    private Point lastAt;      // the pointer while dragging (the value label follows it)
    private double dragFrom;

    private enum Drag { None, Fader, Pan, Knob }

    private enum StripKind { Lane, Bus, Mixer, Master }

    /// <summary>Raised with block, parameter and the full new value after a control was changed (at the end of a drag, or at once for M and S).</summary>
    public event Action<string, string, string>? ParameterChanged;

    /// <inheritdoc/>
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "MixerView");

    private int chosen = -1;      // the strip chosen with the keyboard (or the last one clicked), -1 for none
    private bool keyboardUsed;    // the focus ring shows after a key, not after a click

    /// <summary>Gets the title of the chosen strip, or null.</summary>
    public string? ChosenStrip => chosen >= 0 && chosen < strips.Count ? strips[chosen].Title : null;

    /// <summary>Creates the view.</summary>
    public MixerView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    /// <summary>Shows the mixer and bus blocks of a song (or none when <paramref name="doc"/> is null).</summary>
    public void Show(AmpleDocument? doc)
    {
        if (drag != Drag.None || wheelStrip is not null)
        {
            pending = doc;
            return;
        }

        pending = null;
        string key = MixerShowKey.Of(doc);   // the same song as the last time shows the same strips: nothing to make again (Z125)
        if (key.Length > 0 && key == showKey && strips.Count > 0) return;
        showKey = key;
        strips.Clear();
        lists.Clear();
        tints.Clear();
        if (doc is not null)
        {
            foreach (BlockNode source in doc.Blocks)
            {
                if (BlockTints.ColourOf(Value(source, "tint")) is { } colour) tints[source.Name] = colour;   // the colour of a block shows on its strip
            }

            foreach (BlockNode block in doc.Blocks.Where(b => b.Type is "mixer" or "bus"))
            {
                AddStrips(block, doc);
            }
        }

        strips.Add(new Strip { Kind = StripKind.Master, Block = string.Empty, Title = "Master", Sub = "output", FirstOfGroup = true });
        stripsStamp++;
        ClampScroll();
        InvalidateVisual();
        StripsChanged?.Invoke();
        FindWanted();
    }

    /// <summary>Raised when the place of the lane strips changed (scroll, size, other strips): the effect chips under them follow (E3).</summary>
    public event Action? ColumnsChanged;

    /// <summary>Gets the lane strips with where they are now (left edge in the view, width): the effect chips are put under them.</summary>
    public IReadOnlyList<MixerLaneColumn> LaneColumns =>
        [.. strips.Select((s, i) => (s, i)).Where(t => t.s.Kind == StripKind.Lane && t.s.Index >= 0).Select(t => new MixerLaneColumn(t.s.Block, t.s.Index, StripLeft(t.i), StripWidth))];

    /// <summary>Gets the controls that are in view: what each writes and where it is (MIDI Learn).</summary>
    internal IReadOnlyList<MixerPart> Parts
    {
        get
        {
            List<MixerPart> parts = [];
            for (int i = 0; i < strips.Count; i++)
            {
                double left = StripLeft(i);
                if (left <= ActualWidth && left + StripWidth >= 0) parts.AddRange(PartsOf(strips[i], left));
            }

            return parts;
        }
    }

    /// <summary>Gets the level of the strip that is chosen: what L learns.</summary>
    internal MixerPart? ChosenPart => chosen < 0 || chosen >= strips.Count ? null
        : PartsOf(strips[chosen], StripLeft(chosen)).LastOrDefault();

    // the level is the last of a strip
    private IEnumerable<MixerPart> PartsOf(Strip s, double left)
    {
        if (s.HasFader) yield return new(s.Block, "fader", PanRect(left));
        if (!HasLevel(s)) yield break;
        bool lane = s.Kind == StripKind.Lane;
        string Name(string what) => lane ? MidiLive.SongValues.OfLane(what, s.Index) : what;
        if (lane) yield return new(s.Block, Name("pan"), PanRect(left));
        yield return new(s.Block, Name("mute"), MuteRect(left));
        yield return new(s.Block, Name("solo"), SoloRect(left));
        yield return new(s.Block, Name("gain"), FaderRect(left));
    }

    /// <summary>A MIDI control turns a value: it is drawn, not written (it is written when the control rests).</summary>
    /// <param name="block">The mixer or bus.</param>
    /// <param name="name">What is turned, as <see cref="Parts"/> names it.</param>
    /// <param name="text">The value as the song writes it.</param>
    internal void ShowTurned(string block, string name, string text)
    {
        if (strips.FirstOrDefault(x => x.Block == block && PartsOf(x, 0).Any(p => p.Name == name)) is not { } s || ReferenceEquals(s, dragged)) return;
        switch (name.Split(' ')[0])
        {
            case "gain": s.Gain = ReadDb(text); break;
            case "pan": s.Pan = ReadPan(text); break;
            case "mute": s.Mute = text == "on"; break;
            case "solo": s.Solo = text == "on"; break;
            case "fader": s.Fader = MixerFaderKnob.Read(text); break;
        }

        InvalidateVisual();
    }
    /// <summary>Gets where the strip of the master is drawn, or null without one.</summary>
    public (double Left, double Width)? MasterColumn => strips.FindIndex(s => s.Kind == StripKind.Master) is >= 0 and var i ? (StripLeft(i), StripWidth) : null;

    /// <summary>Gets or sets the spec the lanes are read with when the song carries none (the session's).</summary>
    public SpecData? Spec { get; set; }

    private string columnsKey = string.Empty;
    private string showKey = string.Empty;
    private int stripsStamp;

    /// <summary>Raised when the strips or their values changed (a new song, a finished change), for the accessible copy of the mixer.</summary>
    public event Action? StripsChanged;

    private List<Strip> Controllable() => [.. strips.Where(HasLevel)];

    private List<Strip> FaderStrips() => [.. strips.Where(s => s.HasFader)];

    /// <summary>Gets the fader knob of every bus and mixer, in the order of the strips.</summary>
    public IReadOnlyList<MixerFaderState> FaderStates =>
        [.. FaderStrips().Select(s => new MixerFaderState(s.Block + " fader", s.Fader, s.FaderMoving, MixerFaderKnob.Tip(s.Fader, s.FaderCurve, s.FaderMoving)))];

    /// <summary>Sets a fader knob as a drag or a click would: written to the song at once. A fader that moves (a curve, a control) is not changed.</summary>
    /// <param name="faderIndex">The index in <see cref="FaderStates"/>.</param>
    /// <param name="knob">The knob in hundredths of a percent, 0 to 10000.</param>
    public void SetFaderValue(int faderIndex, int knob)
    {
        List<Strip> list = FaderStrips();
        if (faderIndex < 0 || faderIndex >= list.Count || !ChangeFader(list[faderIndex], knob)) return;
        Commit(list[faderIndex], "fader");
    }

    /// <summary>Puts a fader knob back at its default (100 %), as a double click does.</summary>
    /// <param name="faderIndex">The index in <see cref="FaderStates"/>.</param>
    public void ResetFader(int faderIndex) => SetFaderValue(faderIndex, MixerFaderKnob.Full);

    /// <summary>Turns a fader knob by a wheel notch: drawn at once, written 400 ms after the last notch, as the pan knob.</summary>
    /// <param name="faderIndex">The index in <see cref="FaderStates"/>.</param>
    /// <param name="delta">The wheel delta (120 a notch).</param>
    /// <param name="fine">True with Shift: 0.1 % a notch.</param>
    internal void TurnFader(int faderIndex, int delta, bool fine)
    {
        List<Strip> list = FaderStrips();
        if (faderIndex < 0 || faderIndex >= list.Count) return;
        Strip s = list[faderIndex];
        if ((wheelStrip is not null && wheelStrip != s) || wheelWhat != "fader") FlushWheel();
        if (!ChangeFader(s, MixerFaderKnob.Wheel(s.Fader, delta, fine))) return;
        Wait(s, "fader");
    }

    // sets a fader knob and redraws; false when nothing changed or the fader moves (read-only)
    private bool ChangeFader(Strip s, int knob)
    {
        int next = Math.Clamp(knob, 0, MixerFaderKnob.Full);
        if (!s.HasFader || s.FaderMoving == "control" || s.Fader == next) return false;
        s.Fader = next;
        FuseChainHost.Preview(s.Block, "fader", MixerFaderKnob.Text(next));   // heard at once, and kept by a recording
        InvalidateVisual();
        return true;
    }

    /// <summary>Gets what every strip that has controls holds (not the master), in the order of the strips.</summary>
    public IReadOnlyList<MixerStripState> StripStates =>
        [.. Controllable().Select(s => new MixerStripState((s.Title + " " + s.Sub).Trim(), s.Gain, s.Pan, s.Mute, s.Solo, s.Kind == StripKind.Lane))];

    /// <summary>Changes a value of a strip that has controls, as a change made with the mouse or the keyboard would: it is written back to the song.</summary>
    /// <param name="stripIndex">The index in <see cref="StripStates"/>.</param>
    /// <param name="what">"gain", "pan", "mute" or "solo".</param>
    /// <param name="value">The value: dB, pan, or 1 and 0 for on and off.</param>
    public void SetStripValue(int stripIndex, string what, int value)
    {
        List<Strip> list = Controllable();
        if (stripIndex < 0 || stripIndex >= list.Count) return;
        Strip s = list[stripIndex];
        if (!Change(s, what, value)) return;
        Commit(s, what);
    }

    /// <summary>Turns the pan knob of a strip by a wheel notch: drawn at once, written to the song 400 ms after the last notch, so a turn is one change.</summary>
    /// <param name="stripIndex">The index in <see cref="StripStates"/>.</param>
    /// <param name="delta">The wheel delta (120 a notch).</param>
    /// <param name="fine">True with Shift: one step a notch.</param>
    internal void TurnPan(int stripIndex, int delta, bool fine)
    {
        List<Strip> list = Controllable();
        if (stripIndex < 0 || stripIndex >= list.Count || list[stripIndex] is not { Kind: StripKind.Lane } s) return;
        if ((wheelStrip is not null && wheelStrip != s) || wheelWhat != "pan") FlushWheel();
        if (s.PanSteered || !Change(s, "pan", WheelPan(s.Pan, delta, s.SnapPan, fine))) return;
        Wait(s, "pan");
    }

    // the write of a wheel turn waits for the last notch
    private void Wait(Strip s, string what)
    {
        wheelStrip = s;
        wheelWhat = what;
        if (wheelCommit is null)
        {
            wheelCommit = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            wheelCommit.Tick += (_, _) => FlushWheel();
        }

        wheelCommit.Stop();
        wheelCommit.Start();
    }

    /// <summary>Writes a turn of the wheel that is still waiting to the song now.</summary>
    internal void FlushWheel()
    {
        wheelCommit?.Stop();
        if (wheelStrip is not { } s) return;
        wheelStrip = null;
        Commit(s, wheelWhat);
        if (drag == Drag.None) pending = null;   // a song that came during the turn is older than the turn; the check of the written text shows the next one
    }

    private DispatcherTimer? wheelCommit;
    private bool previewing;   // Commit hands its value to the live chain only (a drag that moves)
    private Strip? wheelStrip;   // the strip whose wheel turn is not written yet
    private string wheelWhat = "pan";   // what that turn changed: "pan" or "fader"

    // sets a value of a strip and redraws; false when nothing changed
    private bool Change(Strip s, string what, int value)
    {
        switch (what)
        {
            case "gain":
                double gain = Math.Clamp(value, MixerLevels.Min, MixerLevels.Max);
                if (s.Gain == gain) return false;
                s.Gain = gain;
                break;
            case "pan" when s.Kind == StripKind.Lane:
                int pan = Math.Clamp(value, -32, 32);
                if (s.SnapPan) pan = pan <= -16 ? -32 : pan >= 16 ? 32 : 0;
                if (s.Pan == pan) return false;
                s.Pan = pan;
                break;
            case "mute":
                if (s.Mute == (value != 0)) return false;
                s.Mute = value != 0;
                break;
            case "solo":
                if (s.Solo == (value != 0)) return false;
                s.Solo = value != 0;
                break;
            default:
                return false;
        }

        InvalidateVisual();
        return true;
    }

    private Dictionary<(string Mixer, int Index), float[]> laneEnvelopes = [];
    private readonly Dictionary<(string Mixer, int Index), float> laneLevels = [];

    /// <summary>Gives the mixer the level envelopes of the lanes of the song that plays (they come after the build; the meters stay empty until then).</summary>
    public void SetLaneEnvelopes(Dictionary<(string Mixer, int Index), float[]> envelopes)
    {
        laneEnvelopes = envelopes;
        laneLevels.Clear();
        InvalidateVisual();
    }

    /// <summary>Moves the lane meters to a playback position: each shows its lane's peak there after the fader (a muted lane shows nothing) and falls back slowly.</summary>
    public void SetLanePosition(TimeSpan at)
    {
        bool changed = false;
        foreach (Strip s in strips.Where(s => s.Kind == StripKind.Lane && s.Index >= 0))
        {
            (string, int) key = (s.Block, s.Index);
            float peak = laneEnvelopes.TryGetValue(key, out float[]? envelope) && !s.Mute ? LaneLevels.PeakAt(envelope, at) * (float)Math.Pow(10, s.Gain / 20.0) : 0f;
            laneLevels.TryGetValue(key, out float old);
            float next = Math.Max(Math.Clamp(peak, 0f, 1f), old * 0.82f);
            if (next < 0.0005f) next = 0;
            if (next == old) continue;
            laneLevels[key] = next;
            changed = true;
        }

        if (changed) InvalidateVisual();
    }

    /// <summary>Clears the lane meters (nothing plays).</summary>
    public void ClearLaneLevels()
    {
        if (laneLevels.Count == 0) return;
        laneLevels.Clear();
        InvalidateVisual();
    }

    private readonly Dictionary<string, Color> tints = new(StringComparer.Ordinal);
    private MasterMeasure? masterMeasure;
    private float masterHold;   // the highest level since the hold was cleared (a click on the master strip clears it)

    /// <summary>Gives the master strip the measurement of the last build (loudness and highest sample); a new build starts the hold again.</summary>
    public void SetMasterMeasure(MasterMeasure? measure)
    {
        masterMeasure = measure;
        masterHold = 0;
        InvalidateVisual();
    }

    /// <summary>Picture mode: a master measurement of a 4 s sine, and the first lane's knob turned to L12 with its value label shown as in a drag.</summary>
    public void ShowForPicture()
    {
        short[] sine = [.. Enumerable.Range(0, 44100 * 4).Select(i => (short)Math.Round(0.7 * 32767 * Math.Sin(2 * Math.PI * 440 * i / 44100)))];
        SetMasterMeasure(MasterMeasure.Measure(Ample.Audio.Engine.Wav.Encode(sine, 44100)));
        SetMasterLevel(0.6f);
        if (strips.FirstOrDefault(s => s.Kind == StripKind.Lane && s.Index >= 0) is { } first)
        {
            first.Pan = -12;
            dragged = first;
            drag = Drag.Pan;
            lastAt = new Point(StripLeft(0) + 50, Plan.Knob.Y + 40);
            InvalidateVisual();
        }
    }

    /// <summary>Gets the text of the hold readout of the master ("-1.2 dB"), for a test.</summary>
    public string MasterHoldText => MasterMeasure.DbText(masterHold);

    /// <summary>Sets the level of what plays now (0..1, the peak of the last buffer; 0 when nothing plays). The meter falls back slowly.</summary>
    public void SetMasterLevel(float peak)
    {
        masterHold = Math.Max(masterHold, Math.Clamp(peak, 0f, 1f));
        float next = Math.Max(Math.Clamp(peak, 0f, 1f), masterPeak * 0.82f);
        if (next < 0.0005f) next = 0;
        if (next == masterPeak) return;
        masterPeak = next;
        InvalidateVisual();
    }

    private void AddStrips(BlockNode written, AmpleDocument doc)
    {
        BlockNode block = CurveCalls.Seen(written, doc);   // from ample 4 a spaced curve on the gain moves it
        bool bus = block.Type == "bus";
        foreach (string name in new[] { "gains", "pan", "mutes", "solos", "gain" })
        {
            if (Value(block, name) is { } raw) lists[(block.Name, name)] = raw;
        }

        foreach (Parameter own in block.Parameters.Where(p => MixChannels.Of(p.Name) is not null)) lists[(block.Name, own.Name)] = own.Value;

        string? gains = Value(block, "gains"), pans = Value(block, "pan"), mutes = Value(block, "mutes"), solos = Value(block, "solos");
        List<(int Index, string Source)> lanes = [];
        foreach (FromLine link in block.Froms.Where(f => !f.Disabled))
        {
            // the song writes audio1, the parser keeps the template's internal name in1: both are lane 1
            int lane = LaneLevels.LaneOf(link.Input);
            if (lane >= 0) lanes.Add((lane, link.Block));
        }

        bool first = true;
        foreach ((int index, string source) in lanes.OrderBy(l => l.Index))
        {
            // what counts for the input: its own gain2 or pan2, else its item in the list; a recording that holds a turned knob back goes before both
            string? Own(string kind) => MixChannels.Own(n => Value(block, n), kind, index + 1);
            string? Now(string kind) => Held(block.Name, MixChannels.Name(kind, index + 1)) ?? MixChannels.FirstOfCurve(Own(kind)) ?? Own(kind);
            string? ownGain = Now("gain"), ownPan = Now("pan");
            strips.Add(new Strip
            {
                Kind = StripKind.Lane,
                GainMoving = AutomationModel.IsAutomation(Own("gain")),
                PanMoving = AutomationModel.IsAutomation(Own("pan")),
                GainSteered = MixChannels.Steered(block, MixChannels.Name("gain", index + 1)),
                PanSteered = MixChannels.Steered(block, MixChannels.Name("pan", index + 1)),
                Block = block.Name,
                Index = index,
                Title = (doc.Spec ?? Spec) is { } spec ? MixerLane.Of(doc, spec, block.Name, index)?.Source ?? source : source,   // the instrument, not an effect in front (E3)
                Sub = block.Name + " · " + (index + 1).ToString(CultureInfo.InvariantCulture),
                Gain = ReadDb(ownGain ?? Item(GainItems(gains), index)),
                Pan = ReadPan(ownPan ?? Item(Items(pans), index)),
                Mute = Item(Items(mutes), index) == "on",
                Solo = Item(Items(solos), index) == "on",
                SnapPan = bus,   // a bus places its inputs only left, centre or right
                FirstOfGroup = first,
            });
            first = false;
        }

        // the bus strip, or the mixer's own strip, carries the fader knob of the block
        string? gainText = Value(block, "gain"), faderText = Value(block, "fader");
        strips.Add(new Strip
        {
            Kind = bus ? StripKind.Bus : StripKind.Mixer,
            Block = block.Name,
            Title = block.Name,
            Sub = bus ? "bus" : lanes.Count == 0 ? "no inputs" : "mixer",
            Gain = ReadDb(Held(block.Name, "gain") ?? MixChannels.FirstOfCurve(gainText) ?? gainText),
            GainMoving = bus && AutomationModel.IsAutomation(gainText),
            GainSteered = bus && MixChannels.Steered(block, "gain"),
            Mute = bus && Value(block, "mute")?.Trim() == "on",
            Solo = bus && Value(block, "solo")?.Trim() == "on",
            HasFader = true,
            Fader = MixerFaderKnob.Read(Held(block.Name, "fader") ?? MixChannels.FirstOfCurve(faderText) ?? faderText),
            FaderCurve = MixerFaderKnob.Curve(block),
            FaderMoving = MixerFaderKnob.Moving(block) is { } why ? AutomationModel.IsAutomation(faderText) ? why : "control" : null,   // an expression over controls cannot be turned over
            FirstOfGroup = first,
        });
    }

    /// <summary>Whether a strip has the dB fader, mute and solo (a lane or a bus; a mixer's own strip has only the fader knob).</summary>
    private static bool HasLevel(Strip s) => s.Kind is StripKind.Lane or StripKind.Bus && !(s.Kind == StripKind.Lane && s.Index < 0);

    // ---------- reading and writing the values ----------

    private static string? Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value;

    private static string Unquote(string text)
    {
        string t = text.Trim();
        return t.Length >= 2 && t[0] == '"' && t[^1] == '"' ? t[1..^1] : t;
    }

    internal static List<string> Items(string? list) =>
        [.. Unquote(list ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>The items of a gains list; a separate "dB" word is not an item.</summary>
    internal static List<string> GainItems(string? list) =>
        [.. Items(list).Where(i => !string.Equals(i, "dB", StringComparison.OrdinalIgnoreCase))];

    internal static string? Item(List<string> items, int index) => index >= 0 && index < items.Count ? items[index] : null;

    /// <summary>A level in dB from "-6", "-6dB" or "-6 dB"; a missing or unreadable value is 0 dB.</summary>
    internal static double ReadDb(string? text) => MixerLevels.Read(text);

    internal static int ReadPan(string? text) => text?.Trim() switch
    {
        null or "c" => 0,
        "l" => -32,
        "r" => 32,
        string t when int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int p) => Math.Clamp(p, -32, 32),
        _ => 0,
    };

    internal static string PanText(int pan) => pan switch
    {
        <= -32 => "l",
        0 => "c",
        >= 32 => "r",
        _ => pan.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The list with one item replaced (shorter lists are filled with the default first); quotes around the list stay.</summary>
    internal static string WithItem(string? list, bool gainList, int index, string value, string fallback)
    {
        List<string> items = gainList ? GainItems(list) : Items(list);
        while (items.Count <= index) items.Add(fallback);
        items[index] = value;
        string joined = string.Join(" ", items);
        return list is not null && list.Trim().StartsWith('"') ? "\"" + joined + "\"" : joined;
    }

    // a value that is turned and not in the song: a recording holds it back, or the parameter follows a curve
    private static string? Held(string block, string name) => KnobTape.ValueOf(block, name) ?? CurveTurns.ValueOf(block, name);

    private string? CurrentList(string block, string name) => lists.TryGetValue((block, name), out string? v) ? v : null;

    private void Commit(Strip strip, string what)
    {
        if (strip.Kind == StripKind.Master || strip.Block.Length == 0) return;
        if (what == "fader")
        {
            if (strip.FaderMoving == "curve") TurnCurve(strip.Block, "fader", MixerFaderKnob.Text(strip.Fader));
            else if (strip.HasFader && strip.FaderMoving is null) Raise(strip.Block, "fader", MixerFaderKnob.Text(strip.Fader));
            return;
        }

        if (strip.Kind == StripKind.Mixer) return;
        if (strip.Kind == StripKind.Bus)
        {
            switch (what)
            {
                case "gain" when !strip.GainSteered:   // a turn on a curve is heard and not written (CurveTurns)
                    if (strip.GainMoving)
                    {
                        TurnCurve(strip.Block, "gain", strip.Gain.ToString(CultureInfo.InvariantCulture) + " dB");
                        break;
                    }

                    string? old = CurrentList(strip.Block, "gain");
                    bool plain = old is not null && !old.Contains("dB", StringComparison.OrdinalIgnoreCase);
                    Raise(strip.Block, "gain", strip.Gain.ToString(CultureInfo.InvariantCulture) + (plain ? string.Empty : " dB"));
                    break;
                case "mute":
                    Raise(strip.Block, "mute", strip.Mute ? "on" : "off");
                    break;
                case "solo":
                    Raise(strip.Block, "solo", strip.Solo ? "on" : "off");
                    break;
            }

            return;
        }

        if (strip.Index < 0 || (what == "gain" && strip.GainSteered) || (what == "pan" && strip.PanSteered)) return;
        if (what is "gain" or "pan" && CurrentList(strip.Block, MixChannels.Name(what, strip.Index + 1)) is not null)
        {
            // the input has a parameter of its own: that one counts. A turn on a curve is always heard first, so it is held and the curve stays (CurveTurns)
            string own = MixChannels.Name(what, strip.Index + 1), text = what == "gain" ? strip.Gain.ToString(CultureInfo.InvariantCulture) + " dB" : PanText(strip.Pan);
            if (what == "gain" ? strip.GainMoving : strip.PanMoving) TurnCurve(strip.Block, own, text);
            else Raise(strip.Block, own, text);
            return;
        }

        (string name, string value, string fallback, bool gainList) = what switch
        {
            "gain" => ("gains", strip.Gain.ToString(CultureInfo.InvariantCulture), "0", true),
            "pan" => ("pan", PanText(strip.Pan), "c", false),
            "mute" => ("mutes", strip.Mute ? "on" : "off", "off", false),
            _ => ("solos", strip.Solo ? "on" : "off", "off", false),
        };
        Raise(strip.Block, name, WithItem(CurrentList(strip.Block, name), gainList, strip.Index, value, fallback));
    }

    // a turn on a parameter that follows a curve: heard at once; the song then holds it back (CurveTurns) or a recording keeps it, and the curve stays as it is written
    private void TurnCurve(string block, string name, string value)
    {
        FuseChainHost.Preview(block, name, value);
        if (!previewing) Song?.SetParameter(block, name, value);
    }

    private void Raise(string block, string name, string value)
    {
        if (previewing)
        {
            // P1a of plan/pulse-live: a level that is dragged is heard while it moves when the mixer or bus runs live; the text changes on release
            FuseChainHost.Preview(block, name, value);
            return;
        }

        StripsChanged?.Invoke();
        lists[(block, name)] = value;   // a second change before the song is checked again builds on this one
        if (gathered is { } together) together.Add((block, name, value));
        else ParameterChanged?.Invoke(block, name, value);
    }

    // ---------- geometry ----------

    private double StripLeft(int i)
    {
        double x = Gap;
        for (int k = 0; k < i; k++) x += StripWidth + Gap + (strips[k + 1].FirstOfGroup ? GroupGap : 0);
        return x - scrollX;
    }

    private double ContentWidth => strips.Count == 0 ? 0 : StripLeft(strips.Count - 1) + scrollX + StripWidth + Gap;

    // where the parts of a strip stand at the height of now; every box can be drawn at any height
    private MixerStripPlan Plan => new(ActualHeight);

    private double FaderTop => Plan.FaderTop;

    private double FaderBottom => Plan.FaderBottom;

    private double YOfDb(double db) => FaderBottom - ((MixerLevels.FaderAt(db) - MinDb) / (MaxDb - MinDb) * (FaderBottom - FaderTop));

    private static Rect At(double left, StripBox box) => new(left + box.X, box.Y, box.Width, box.Height);

    private Rect PanRect(double left) => At(left, Plan.Knob);

    private Rect MuteRect(double left) => At(left, Plan.Mute);

    private Rect SoloRect(double left) => At(left, Plan.Solo);

    // the value beside the knob (the pan of an input, the fader of a bus or mixer): a click there types it
    private Rect KnobTextRect(double left) => At(left, Plan.KnobText);

    // the level under the fader: a click there types it
    private Rect GainTextRect(double left) => At(left, Plan.Level);

    private Rect FaderRect(double left) => At(left, Plan.Fader);

    private Rect ClearSoloRect(double left) => At(left, Plan.ClearSolo);

    private Rect MeterRect(double left, bool wide) => At(left, wide ? Plan.MasterMeter : Plan.Meter);

    /// <summary>Gets or sets what the wheel does when the page of the mixer is higher than its place: scrolls the page and gives true, or false when all of it is in view.</summary>
    internal Func<int, bool>? PageWheel { get; set; }

    /// <summary>Gets the left edge of every strip in the view, with its title (a test of the boxes).</summary>
    internal IReadOnlyList<(string Title, double Left, bool Master)> StripPlaces => [.. strips.Select((s, i) => (s.Title, StripLeft(i), s.Kind == StripKind.Master))];

    private void ClampScroll() => scrollX = Math.Clamp(scrollX, 0, Math.Max(0, ContentWidth - ActualWidth));

    /// <inheritdoc/>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ClampScroll();
        InvalidateVisual();
    }

    // ---------- drawing ----------

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        // the effect chips under the strips (E3) follow the strips: told only when the scroll, the size or the strips changed, never per frame
        string columns = string.Create(CultureInfo.InvariantCulture, $"{scrollX:0.#}|{ActualWidth:0}|{strips.Count}|{stripsStamp}");
        if (columns != columnsKey)
        {
            columnsKey = columns;
            Dispatcher.BeginInvoke(new Action(() => ColumnsChanged?.Invoke()));
        }

        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        if (w <= 0 || h <= 0) return;
        RefreshStatus();   // the level it tells follows every change of the chosen strip
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (strips.Count <= 1)
        {
            FormattedText hint = Text("This song has no mixer or bus block yet: add one from the Toolbox and connect tracks to it.", 12, DimBrush, dpi, BoldFace);
            dc.DrawText(hint, new Point(StripWidth + (Gap * 3) + GroupGap, 12));
        }

        for (int i = 0; i < strips.Count; i++)
        {
            double left = StripLeft(i);
            if (left > w || left + StripWidth < 0) continue;
            DrawStrip(dc, strips[i], left, h, dpi);
            if (i == chosen) dc.DrawRectangle(null, ChosenPen, new Rect(left + 1, 1, StripWidth - 2, Math.Max(0, h - 2)));
        }

        // E6: the value label of a dragged knob or fader sits right of the pointer, so it reaches into the next strip: drawn after every strip, on top
        if (drag != Drag.None && dragged is not null) DrawDragValue(dc, dpi);

        if (ShotFocus.Shows(this) && keyboardUsed && chosen < 0) dc.DrawRectangle(null, ChosenPen, new Rect(1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2)));
    }

    // keyboard: Tab, Shift+Tab, Left and Right choose a strip (Tab past the last one leaves the mixer); Up and Down move the fader of the chosen strip by 1 dB
    // (with Shift 6 dB), M and S switch mute and solo; every change is written at once, as one edit
    internal bool KeyboardControl(Key key, ModifierKeys mods)
    {
        if (strips.Count == 0) return false;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        if (key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            List<int?> order = [.. Enumerable.Range(0, strips.Count).Select(i => (int?)i)];
            int? next = KeyboardNav.Step(order, chosen >= 0 ? chosen : null, shift);
            Choose(next ?? -1);
            return next is not null;
        }

        if (key is Key.Left or Key.Right && mods == ModifierKeys.None)
        {
            Choose(chosen < 0 ? 0 : Math.Clamp(chosen + (key == Key.Right ? 1 : -1), 0, strips.Count - 1));
            return true;
        }

        if (chosen < 0 || chosen >= strips.Count) return false;
        Strip s = strips[chosen];
        bool editable = HasLevel(s);
        if (key == Key.Enter && (mods & ~ModifierKeys.Shift) == 0 && (s.HasFader || editable))
        {
            // Enter types the level of the strip, with Shift its knob: the pan of an input, the fader of a bus. The mixer's own strip has only the knob
            string part = !shift && editable ? "gain" : s.HasFader ? "fader" : s.Kind == StripKind.Lane ? "pan" : "gain";
            return ControlMenu.TypeOn(FactsOf(s, part), this, part == "gain" ? FaderRect(StripLeft(chosen)) : PanRect(StripLeft(chosen)));
        }

        if (key is Key.Up or Key.Down && (mods & ~ModifierKeys.Shift) == 0 && s.Kind == StripKind.Mixer)
        {
            // the mixer's own strip: the fader knob by 1 % (with Shift 10 %)
            if (ChangeFader(s, s.Fader + ((key == Key.Up ? 1 : -1) * (shift ? 1000 : 100)))) Commit(s, "fader");
            return true;
        }

        if (key is Key.Up or Key.Down && (mods & ~ModifierKeys.Shift) == 0)
        {
            if (!editable || s.GainSteered) return true;
            double next = MixerLevels.Step(s.Gain, (key == Key.Up ? 1 : -1) * (shift ? 6 : 1));
            if (next != s.Gain)
            {
                s.Gain = next;
                Commit(s, "gain");
            }

            return true;
        }

        if (key == Key.F2 && mods == ModifierKeys.None) return RenameChosen();
        if (key == Key.Apps || (key == Key.F10 && mods == ModifierKeys.Shift)) return KeyMenu();
        if (key is Key.M or Key.S && mods == ModifierKeys.None)
        {
            if (!editable) return true;
            if (key == Key.M) s.Mute = !s.Mute;
            else s.Solo = !s.Solo;
            Commit(s, key == Key.M ? "mute" : "solo");
            return true;
        }

        return false;
    }

    /// <summary>What a screen reader reads for the chosen strip: its name and its real level, also above the end of the scale.</summary>
    internal string StripStatus => ChosenStrip is { } title ? MixerLevels.Status(title, strips[chosen].Sub, strips[chosen].Gain, strips[chosen].GainSteered, strips[chosen].GainMoving) : string.Empty;

    private void RefreshStatus() => System.Windows.Automation.AutomationProperties.SetItemStatus(this, StripStatus);

    private void Choose(int index)
    {
        chosen = index;
        RefreshStatus();
        if (chosen >= 0)
        {
            double left = StripLeft(chosen);   // scroll the strip into view
            if (left < 0) scrollX += left - Gap;
            else if (left + StripWidth > ActualWidth) scrollX += left + StripWidth + Gap - ActualWidth;
            ClampScroll();
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        keyboardUsed = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    private void DrawStrip(DrawingContext dc, Strip s, double left, double h, double dpi)
    {
        dc.DrawRectangle(StripBack, LinePen, new Rect(left + 0.5, 0.5, StripWidth - 1, Math.Max(0, h - 1)));
        if (s.Kind == StripKind.Lane && tints.TryGetValue(s.Title, out Color tint))
        {
            dc.DrawRectangle(new SolidColorBrush(tint), null, new Rect(left + 1, 1, StripWidth - 2, 3));   // the colour of the block that feeds the lane
        }

        FormattedText title = Text(s.Title, 11, TextBrush, dpi, BoldFace, StripWidth - 10);
        dc.DrawText(title, new Point(left + 5, 4));
        MixerStripPlan plan = Plan;
        if (!plan.Low) dc.DrawText(Text(s.Sub, 9, DimBrush, dpi, Face, StripWidth - 10), new Point(left + 5, 20));

        if (s.Kind == StripKind.Master)
        {
            DrawMeter(dc, MeterRect(left, wide: true), masterPeak);
            double db = masterPeak > 0 ? 20 * Math.Log10(masterPeak) : double.NegativeInfinity;
            string level = double.IsFinite(db) && db > -60 ? db.ToString("0.0", CultureInfo.InvariantCulture) + " dB" : "-inf";
            FormattedText value = Text(level, 10, DimBrush, dpi, Face);
            dc.DrawText(value, new Point(left + ((StripWidth - value.Width) / 2), plan.Level.Y + 2));
            // the readouts: the loudness of the built master, its highest sample, and the hold of what played (a click clears it)
            string peakText = masterMeasure is { } m ? MasterMeasure.DbText(Math.Pow(10, m.PeakDb / 20)) : "-";
            string[] readouts = [masterMeasure?.LufsText ?? "- LUFS", masterMeasure?.ShortTermText ?? "ST -", "peak " + peakText, masterMeasure?.TruePeakText ?? "TP -",
                "hold " + MasterMeasure.DbText(masterHold)];
            for (int i = 0; i < readouts.Length; i++)
            {
                FormattedText readout = Text(readouts[i], 9, i == 0 ? TextBrush : DimBrush, dpi, i == 0 ? BoldFace : Face, plan.Readout(i).Width);
                dc.DrawText(readout, new Point(left + plan.Readout(i).X + ((plan.Readout(i).Width - readout.Width) / 2), plan.Readout(i).Y));
            }

            if (strips.Any(x => x.Solo))
            {
                DrawButton(dc, ClearSoloRect(left), "Clear solo", false, SoloOn, dpi);   // takes every solo away in one go
            }

            if (masterHold > 0)
            {
                Rect meter = MeterRect(left, wide: true);
                double holdAt = meter.Bottom - 1 - (Math.Max(0, meter.Height - 2) * Math.Clamp((20 * Math.Log10(masterHold) + 60) / 60, 0, 1));
                dc.DrawLine(new Pen(masterHold > 0.89f ? HotBrush : CapBrush, 1.5), new Point(meter.Left + 1, holdAt), new Point(meter.Right - 1, holdAt));
            }

            return;
        }

        if (s.Kind == StripKind.Lane && s.Index < 0) return;   // a lane strip without a lane: only its name

        if (s.Kind == StripKind.Lane)
        {
            Rect pan = PanRect(left);
            DrawKnob(dc, pan, KnobAngle(s.Pan), 0, drag == Drag.Pan && ReferenceEquals(dragged, s), false);
            FormattedText panText = Text(PanLabel(s.Pan), 10, DimBrush, dpi, Face);
            dc.DrawText(panText, plan.Low ? new Point(left + plan.KnobText.X + 2, plan.KnobText.Y) : new Point(pan.Right + 6, pan.Top + ((pan.Height - panText.Height) / 2)));
        }

        if (s.HasFader)
        {
            // the fader knob of the bus or mixer (0 to 100 %); a curve or a control moves it, so it is shown dim and does not turn
            Rect knob = PanRect(left);
            bool still = s.FaderMoving is null;
            DrawKnob(dc, knob, MixerFaderKnob.Angle(s.Fader), -135, drag == Drag.Knob && ReferenceEquals(dragged, s), !still);
            string label = still ? MixerFaderKnob.Text(s.Fader).Replace(" ", string.Empty, StringComparison.Ordinal) : s.FaderMoving!;
            FormattedText knobText = Text(label, 10, still ? TextBrush : DimBrush, dpi, Face, StripWidth - (knob.Right - left) - 8);
            // a low strip of a bus has mute and solo beside the knob, so only the value fits under them
            dc.DrawText(knobText, new Point(knob.Right + 4, plan.Low ? plan.KnobText.Y : knob.Top + 2));
            if (!plan.Low) dc.DrawText(Text("Fader", 9, DimBrush, dpi, Face, StripWidth - (knob.Right - left) - 8), new Point(knob.Right + 4, knob.Top + 2 + knobText.Height));
        }

        if (s.Kind == StripKind.Mixer) return;   // the mixer's own strip has only the fader knob

        DrawButton(dc, MuteRect(left), "M", s.Mute, MuteOn, dpi);
        DrawButton(dc, SoloRect(left), "S", s.Solo, SoloOn, dpi);

        // the fader: a track with marks every 12 dB and a cap at the level
        Rect fader = FaderRect(left);
        double cx = fader.Left + 14;
        dc.DrawRectangle(ControlBack, LinePen, new Rect(cx - 2, FaderTop, 4, FaderBottom - FaderTop));
        for (int mark = MinDb; mark <= MaxDb; mark += 12)
        {
            double y = Math.Round(YOfDb(mark)) + 0.5;
            dc.DrawLine(mark == 0 ? ZeroPen : LinePen, new Point(cx + 6, y), new Point(cx + 12, y));
            if (!plan.WholeScale && mark is not (0 or -24 or MinDb)) continue;
            FormattedText markText = Text(mark.ToString(CultureInfo.InvariantCulture), 7, DimBrush, dpi, Face);
            dc.DrawText(markText, new Point(cx + 13, y - (markText.Height / 2)));
        }

        double capY = YOfDb(s.Gain);
        dc.DrawRectangle(drag == Drag.Fader && ReferenceEquals(dragged, s) ? AccentBrush : CapBrush, LinePen, new Rect(cx - 10, capY - 5, 20, 10));
        dc.DrawLine(new Pen(DarkText, 1), new Point(cx - 8, capY), new Point(cx + 8, capY));
        if (MixerLevels.AboveScale(s.Gain) && !s.GainMoving && !s.GainSteered)
        {
            // above the end of the scale: the cap stands at the top and an arrow over it says the level goes on
            PathFigure arrow = new(new Point(cx, capY - 13), [new LineSegment(new Point(cx - 5, capY - 7), true), new LineSegment(new Point(cx + 5, capY - 7), true)], true);
            dc.DrawGeometry(AccentBrush, null, new PathGeometry([arrow]));
        }

        DrawMeter(dc, MeterRect(left, wide: false), s.Kind == StripKind.Lane && laneLevels.TryGetValue((s.Block, s.Index), out float laneLevel) ? laneLevel : null);

        string gain = s.GainSteered ? "control" : s.GainMoving ? "curve" : (s.Gain > 0 ? "+" : string.Empty) + s.Gain.ToString(CultureInfo.InvariantCulture) + " dB";
        FormattedText gainText = Text(gain, 10, s.GainMoving ? DimBrush : MixerLevels.AboveScale(s.Gain) && !s.GainSteered ? AccentBrush : TextBrush, dpi, Face);
        dc.DrawText(gainText, new Point(left + ((StripWidth - gainText.Width) / 2), plan.Level.Y + 2));
    }

    /// <summary>
    /// Gets the pan after one notch of the wheel over a knob: up turns right, by 2 (with Shift by 1); a lane of a bus, which only knows left, centre and right,
    /// moves one whole place (32), so the wheel also comes back to the centre (a step of 16 snapped back to the side it came from).
    /// </summary>
    /// <param name="pan">The pan now, -32 to 32.</param>
    /// <param name="delta">The wheel's delta (positive is up).</param>
    /// <param name="snap">Whether the lane snaps to left, centre and right (a bus).</param>
    /// <param name="fine">Whether Shift is held.</param>
    public static int WheelPan(int pan, int delta, bool snap, bool fine)
    {
        int step = delta > 0 ? 1 : delta < 0 ? -1 : 0;
        int next = Math.Clamp(pan + (step * (snap ? 32 : fine ? 1 : 2)), -32, 32);
        return snap ? (next <= -16 ? -32 : next >= 16 ? 32 : 0) : next;
    }

    /// <summary>Gets the angle in degrees of a knob at a pan value: -135 (full left) through 0 (up, centre) to +135 (full right).</summary>
    /// <param name="pan">The pan, -32 to 32.</param>
    public static double KnobAngle(int pan) => Math.Clamp(pan, -32, 32) / 32.0 * 135;

    private static readonly Pen KnobRing = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)), 2));
    private static readonly Pen KnobPointer = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen KnobArc = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 2.5));
    private static readonly Pen KnobActive = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x00, 0x7A, 0xCC)), 2));

    /// <summary>A round knob drawn with a few primitives: a disc, the accent arc from its start angle (the centre of a pan, the bottom of a fader) to the value, and a pointer.</summary>
    private static void DrawKnob(DrawingContext dc, Rect r, double angle, double start, bool active, bool dim)
    {
        Point c = new(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
        double rad = (r.Width / 2) - 1;
        dc.DrawEllipse(ControlBack, KnobRing, c, rad, rad);
        double a = angle * Math.PI / 180, s = start * Math.PI / 180;
        if (angle != start && !dim)
        {
            Point from = new(c.X + (rad * Math.Sin(s)), c.Y - (rad * Math.Cos(s)));
            Point to = new(c.X + (rad * Math.Sin(a)), c.Y - (rad * Math.Cos(a)));
            StreamGeometry g = new();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(from, false, false);
                ctx.ArcTo(to, new Size(rad, rad), 0, Math.Abs(angle - start) > 180, angle > start ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
            }

            g.Freeze();
            dc.DrawGeometry(null, KnobArc, g);
        }

        dc.DrawLine(dim ? KnobRing : active ? KnobActive : KnobPointer, new Point(c.X + (Math.Sin(a) * 2), c.Y - (Math.Cos(a) * 2)),
            new Point(c.X + (Math.Sin(a) * (rad - 3)), c.Y - (Math.Cos(a) * (rad - 3))));
    }

    /// <summary>The text a dragged control shows (E6): its value in the units of the control.</summary>
    /// <param name="fader">True for a fader (dB), false for a pan knob.</param>
    /// <param name="value">The value.</param>
    public static string DragText(bool fader, double value) =>
        fader ? (value > 0 ? "+" : string.Empty) + value.ToString("0.#", CultureInfo.InvariantCulture) + " dB" : PanLabel((int)value);

    /// <summary>Gets the text of the value label shown while a knob or fader is dragged, or null when nothing is dragged.</summary>
    public string? DragValueText => drag == Drag.None || dragged is null ? null
        : drag == Drag.Knob ? MixerFaderKnob.Tip(dragged.Fader, dragged.FaderCurve, null)
        : DragText(drag == Drag.Fader, drag == Drag.Fader ? dragged.Gain : dragged.Pan);

    /// <summary>Gets the text of the open hover tip of a fader knob, or null.</summary>
    public string? OpenFaderTip => faderTip.IsOpen ? faderTip.Content as string : null;

    private readonly System.Windows.Controls.ToolTip faderTip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    // the hover tip of a fader knob: opened by hand, since the mouse is already over the one drawn element (a ToolTip property would never open)
    private void ShowFaderTip(string? tip)
    {
        if (tip is null)
        {
            faderTip.IsOpen = false;
            return;
        }

        if (faderTip.IsOpen && Equals(faderTip.Content, tip)) return;
        faderTip.IsOpen = false;
        faderTip.Content = tip;
        faderTip.PlacementTarget = this;
        faderTip.IsOpen = true;
    }

    /// <summary>Opens or closes the hover tip for a place in the view, as the mouse does.</summary>
    /// <param name="at">The place.</param>
    internal void HoverAt(Point at) =>
        ShowFaderTip(StripAt(at) is { } hit && hit.Strip.HasFader && PanRect(hit.Left).Contains(at)
            ? MixerFaderKnob.Tip(hit.Strip.Fader, hit.Strip.FaderCurve, hit.Strip.FaderMoving) : null);

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ShowFaderTip(null);
    }

    private void DrawDragValue(DrawingContext dc, double dpi)
    {
        FormattedText t = Text(DragValueText ?? string.Empty, 11, DarkText, dpi, BoldFace);
        double x = Math.Clamp(lastAt.X + 14, 2, Math.Max(2, ActualWidth - t.Width - 10));
        double y = Math.Clamp(lastAt.Y - 26, 2, Math.Max(2, ActualHeight - t.Height - 8));
        dc.DrawRoundedRectangle(CapBrush, LinePen, new Rect(x - 4, y - 2, t.Width + 8, t.Height + 4), 3, 3);
        dc.DrawText(t, new Point(x, y));
    }

    private static string PanLabel(int pan) => pan switch
    {
        0 => "C",
        < 0 => "L" + (-pan).ToString(CultureInfo.InvariantCulture),
        _ => "R" + pan.ToString(CultureInfo.InvariantCulture),
    };

    private static void DrawButton(DrawingContext dc, Rect r, string label, bool on, Brush onBrush, double dpi)
    {
        dc.DrawRectangle(on ? onBrush : ControlBack, LinePen, r);
        FormattedText t = Text(label, 10, on ? DarkText : DimBrush, dpi, BoldFace);
        dc.DrawText(t, new Point(r.Left + ((r.Width - t.Width) / 2), r.Top + ((r.Height - t.Height) / 2)));
    }

    /// <summary>A meter box; with a level (0..1 amplitude) it is filled on a scale of -60 to 0 dB, red over -1 dB.</summary>
    private static void DrawMeter(DrawingContext dc, Rect r, float? peak)
    {
        dc.DrawRectangle(ControlBack, LinePen, r);
        if (peak is not { } p || p <= 0) return;
        double db = 20 * Math.Log10(p);
        double fraction = Math.Clamp((db + 60) / 60, 0, 1);
        double height = Math.Max(0, r.Height - 2) * fraction;
        dc.DrawRectangle(db > -1 ? HotBrush : AccentBrush, null, new Rect(r.Left + 1, r.Bottom - 1 - height, r.Width - 2, height));
    }

    // ---------- mouse ----------

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Point over = e.GetPosition(this);
        if (drag == Drag.None && StripAt(over) is { } hit && hit.Strip.Kind == StripKind.Lane && hit.Strip.Index >= 0 && PanRect(hit.Left).Contains(over))
        {
            // the wheel over a knob turns it (a bus snaps to left, centre, right)
            TurnPan(Controllable().IndexOf(hit.Strip), e.Delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
            return;
        }

        if (drag == Drag.None && StripAt(over) is { } knob && knob.Strip.HasFader && PanRect(knob.Left).Contains(over))
        {
            TurnFader(FaderStrips().IndexOf(knob.Strip), e.Delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            HoverAt(over);   // the tip follows the value
            e.Handled = true;
            return;
        }

        if (drag == Drag.None && StudioBehaviour.Of("knob.wheel") == "hover" && StripAt(over) is { } fader && HasLevel(fader.Strip) && !fader.Strip.GainMoving && FaderRect(fader.Left).Contains(over))
        {
            TurnGain(fader.Strip, e.Delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));   // half a dB a notch, a tenth with Shift; written when the wheel rests
            e.Handled = true;
            return;
        }

        // a page that is higher than its place scrolls up and down; with Shift, and when all of it is in view, the wheel goes along the strips
        if (drag == Drag.None && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && PageWheel?.Invoke(e.Delta) == true)
        {
            e.Handled = true;
            return;
        }

        scrollX -= e.Delta / 120.0 * 60;
        ClampScroll();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        keyboardUsed = false;
        FlushWheel();   // a turn of the wheel is written before anything else changes
        if (e.ChangedButton != MouseButton.Left || drag != Drag.None) return;
        e.Handled = Press(e.GetPosition(this), e.ClickCount);
    }

    /// <summary>A press of the left button at a place of the view (the mouse, or a test); true when a control took it.</summary>
    /// <param name="at">The place.</param>
    /// <param name="clickCount">2 for a double click.</param>
    internal bool Press(Point at, int clickCount)
    {
        if (drag != Drag.None || StripAt(at) is not { } hit) return false;
        chosen = strips.IndexOf(hit.Strip);   // a click chooses the strip for the keyboard too
        (Strip s, double left) = hit;
        if (s.Kind == StripKind.Master)
        {
            if (strips.Any(x => x.Solo) && ClearSoloRect(left).Contains(at))
            {
                ClearSolo();
            }
            else
            {
                masterHold = 0;   // a click on the master strip clears the hold
                InvalidateVisual();
            }

            return true;
        }

        if (s.Kind == StripKind.Lane && s.Index < 0) return false;
        if (s.HasFader && PanRect(left).Contains(at))
        {
            ShowFaderTip(null);
            if (s.FaderMoving == "control") return true;   // read-only; a curve can be turned over: heard, and written only by a recording
            if (clickCount == 2 && s.FaderMoving is null)
            {
                ResetFader(FaderStrips().IndexOf(s));
                return true;
            }

            Begin(Drag.Knob, s, at, s.Fader);
            return true;
        }

        if (KnobTextRect(left).Contains(at) && (s.HasFader || s.Kind == StripKind.Lane) && ControlMenu.TypeOn(FactsOf(s, s.HasFader ? "fader" : "pan"), this, KnobTextRect(left))) return true;
        if (!HasLevel(s)) return true;   // the mixer's own strip has only the knob
        if (GainTextRect(left).Contains(at) && ControlMenu.TypeOn(FactsOf(s, "gain"), this, GainTextRect(left))) return true;
        if (MuteRect(left).Contains(at))
        {
            s.Mute = !s.Mute;
            InvalidateVisual();
            Commit(s, "mute");
            return true;
        }

        if (SoloRect(left).Contains(at))
        {
            s.Solo = !s.Solo;
            InvalidateVisual();
            Commit(s, "solo");
            return true;
        }

        if (s.Kind == StripKind.Lane && PanRect(left).Contains(at))
        {
            if (s.PanSteered) return true;
            if (clickCount == 2 && !s.PanMoving)
            {
                if (s.Pan != 0) { s.Pan = 0; InvalidateVisual(); Commit(s, "pan"); }
                return true;
            }

            Begin(Drag.Pan, s, at, s.Pan);
            return true;
        }

        if (FaderRect(left).Contains(at) && !s.GainSteered)
        {
            if (clickCount == 2 && !s.GainMoving)
            {
                if (s.Gain != 0) { s.Gain = 0; InvalidateVisual(); Commit(s, "gain"); }
                return true;
            }

            // a press on the cap grabs it; a press elsewhere on the track jumps there first
            if (Math.Abs(at.Y - YOfDb(s.Gain)) > 6) s.Gain = DbAt(at.Y);
            Begin(Drag.Fader, s, at, s.Gain);
        }

        return true;
    }

    /// <summary>Takes the solo away from every strip (one edit per mixer or bus that had one).</summary>
    public void ClearSolo()
    {
        foreach (Strip soloed in strips.Where(x => x.Solo).ToList())
        {
            soloed.Solo = false;
            Commit(soloed, "solo");
        }

        InvalidateVisual();
    }

    private void Begin(Drag kind, Strip s, Point at, double from)
    {
        drag = kind;
        dragged = s;
        downAt = at;
        lastAt = at;
        dragFrom = from;
        s.Before = kind switch { Drag.Fader => s.Gain, Drag.Knob => s.Fader, _ => s.Pan };
        CaptureMouse();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (drag == Drag.None || dragged is null)
        {
            HoverAt(e.GetPosition(this));
            return;
        }

        DragTo(e.GetPosition(this), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    /// <summary>Moves the control that is dragged to a place of the view (the mouse, or a test).</summary>
    /// <param name="at">The place.</param>
    /// <param name="fine">Whether Shift is held.</param>
    internal void DragTo(Point at, bool fine)
    {
        if (drag == Drag.None || dragged is null) return;
        lastAt = at;
        if (drag == Drag.Knob)
        {
            dragged.Fader = MixerFaderKnob.Dragged((int)dragFrom, downAt.Y - at.Y, fine);
        }
        else if (drag == Drag.Fader)
        {
            double perDb = (FaderBottom - FaderTop) / (MaxDb - MinDb);
            dragged.Gain = MixerLevels.Dragged(dragFrom, downAt.Y - at.Y, perDb, fine);
        }
        else
        {
            double moved = (downAt.Y - at.Y) * (64.0 / 100) / (fine ? 4 : 1);   // up turns right; 100 px for the whole range
            int next = (int)Math.Clamp(Math.Round(dragFrom + moved), -32, 32);
            dragged.Pan = dragged.SnapPan ? (next <= -16 ? -32 : next >= 16 ? 32 : 0) : next;
        }

        // the live sum takes levels, pans and the fader while it plays (MixSource.Turn); the song is written on release
        if (drag != Drag.None)
        {
            previewing = true;
            try
            {
                Commit(dragged, drag == Drag.Fader ? "gain" : drag == Drag.Knob ? "fader" : "pan");
            }
            finally
            {
                previewing = false;
            }
        }

        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || drag == Drag.None) return;
        EndDrag();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (drag != Drag.None) EndDrag();   // capture taken away: keep the value reached so far
    }

    private void EndDrag()
    {
        Drag ended = drag;
        Strip? s = dragged;
        drag = Drag.None;   // first, so the capture release below does not end twice
        dragged = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (s is not null)
        {
            if (ended == Drag.Fader && s.Gain != s.Before) Commit(s, "gain");
            else if (ended == Drag.Pan && s.Pan != s.Before) Commit(s, "pan");
            else if (ended == Drag.Knob && s.Fader != s.Before) Commit(s, "fader");
        }

        if (pending is { } doc) Show(doc);
        InvalidateVisual();
    }

    /// <summary>Gets a value indicating whether a knob or fader is being dragged.</summary>
    public bool Dragging => drag != Drag.None;

    /// <inheritdoc/>
    public bool CancelDrag()
    {
        if (drag == Drag.None || dragged is not { } s) return false;
        if (drag == Drag.Fader) s.Gain = s.Before;
        else if (drag == Drag.Knob) s.Fader = (int)s.Before;
        else s.Pan = (int)s.Before;
        Drag was = drag;
        EndDrag();   // the value is the one before the drag again: nothing is written
        if (was != Drag.Pan) KnobTape.Cancel(s.Block, was == Drag.Knob ? "fader" : "gain");
        return true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CancelDrag())
        {
            e.Handled = true;
        }
        else if (drag == Drag.None && KeyboardControl(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers))
        {
            keyboardUsed = true;
            e.Handled = true;
        }
    }

    private double DbAt(double y) =>
        Math.Clamp(Math.Round(MinDb + ((FaderBottom - y) / (FaderBottom - FaderTop) * (MaxDb - MinDb)), 1), MinDb, MaxDb);

    private (Strip Strip, double Left)? StripAt(Point at)
    {
        for (int i = 0; i < strips.Count; i++)
        {
            double left = StripLeft(i);
            if (at.X >= left && at.X < left + StripWidth) return (strips[i], left);
        }

        return null;
    }

    // ---------- helpers ----------

    private static FormattedText Text(string text, double size, Brush brush, double dpi, Typeface face, double maxWidth = 0)
    {
        FormattedText t = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi);
        if (maxWidth > 0)
        {
            t.MaxTextWidth = maxWidth;
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
        }

        return t;
    }

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>One strip: an input lane of a mixer or bus (<see cref="Index"/> 0-based), the bus itself, or the master meter.</summary>
    private sealed class Strip
    {
        public StripKind Kind { get; init; }

        public string Block { get; init; } = string.Empty;

        public int Index { get; init; }

        public string Title { get; init; } = string.Empty;

        public string Sub { get; init; } = string.Empty;

        public bool SnapPan { get; init; }

        public bool FirstOfGroup { get; init; }

        public double Gain { get; set; }

        public int Pan { get; set; }

        public bool Mute { get; set; }

        public bool Solo { get; set; }

        /// <summary>Gets a value indicating whether the bus gain is a curve or a control (its dB fader does not move).</summary>
        public bool GainMoving { get; init; }

        /// <summary>Gets a value indicating whether a control moves the gain of the bus or the input: then nobody can turn it here.</summary>
        public bool GainSteered { get; init; }

        /// <summary>Gets a value indicating whether a control moves the pan of the input: then nobody can turn it here.</summary>
        public bool PanSteered { get; init; }

        /// <summary>Gets a value indicating whether the pan of the input follows a curve.</summary>
        public bool PanMoving { get; init; }

        /// <summary>Gets a value indicating whether the strip has the fader knob of its bus or mixer.</summary>
        public bool HasFader { get; init; }

        /// <summary>Gets or sets the fader knob in hundredths of a percent.</summary>
        public int Fader { get; set; } = MixerFaderKnob.Full;

        /// <summary>Gets the fader-curve as written, or null.</summary>
        public string? FaderCurve { get; init; }

        /// <summary>Gets "curve" or "control" when the fader moves (read-only), else null.</summary>
        public string? FaderMoving { get; init; }

        /// <summary>The value when the drag began (to tell whether it changed, and for Escape).</summary>
        public double Before { get; set; }
    }
}

/// <summary>A lane strip of the mixer and where it is drawn now.</summary>
/// <param name="Mixer">The mixer or bus block.</param>
/// <param name="Index">The lane (0 for audio1).</param>
/// <param name="Left">The left edge in the view.</param>
/// <param name="Width">The width of the strip.</param>
public sealed record MixerLaneColumn(string Mixer, int Index, double Left, double Width);

/// <summary>The fader knob of a bus or mixer in the mixer view.</summary>
/// <param name="Name">The name a screen reader says: the block and "fader".</param>
/// <param name="Knob">The knob in hundredths of a percent (10000 is 100 %).</param>
/// <param name="Moving">"curve" or "control" when the fader moves and the knob is read-only, else null.</param>
/// <param name="Tip">The hover text: the value and the level it gives with the block's fader-curve.</param>
public sealed record MixerFaderState(string Name, int Knob, string? Moving, string Tip);
