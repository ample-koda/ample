using System.Globalization;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Screens;

/// <summary>A clip or a scene that waits for its bar.</summary>
/// <param name="Id">Which one.</param>
/// <param name="Name">Its name.</param>
/// <param name="Lane">Its lane, or empty for a scene.</param>
public readonly record struct ScreenClip(string Id, string Name, string Lane);

/// <summary>What the screens read from AMPLE. Asked on the window's thread while a screen is there, and never otherwise.</summary>
public interface IScreenFeed
{
    /// <summary>Gets the name of the chosen block, or null.</summary>
    string? Block { get; }

    /// <summary>Gets the name of the song that is shown, or null.</summary>
    string? Song => null;

    /// <summary>Gets the name of the own sound of the keys while they play it, or null.</summary>
    string? Sound => null;

    /// <summary>Gets how far the sound is that was chosen last for the keys.</summary>
    LiveStage Stage => LiveStage.None;

    /// <summary>Gets the beats of a bar.</summary>
    double BeatsPerBar { get; }

    /// <summary>Gets the tempo.</summary>
    double Tempo { get; }

    /// <summary>Gets the place that is heard, in beats from the start of the song.</summary>
    double Beat { get; }

    /// <summary>Gets a value indicating whether the song plays.</summary>
    bool Playing { get; }

    /// <summary>Gets a value indicating whether a take is recorded.</summary>
    bool Recording { get; }

    /// <summary>Gets the beats of the count-in that runs now, from its first to its last, or 0.</summary>
    double CountIn { get; }

    /// <summary>Gets the level the meters of AMPLE show, left and right; 1 is full.</summary>
    (double Left, double Right) Level { get; }

    /// <summary>Gets a clip or scene of Perform that waits, or null.</summary>
    ScreenClip? Waiting { get; }

    /// <summary>Whether a clip or scene plays now.</summary>
    /// <param name="id">Which one.</param>
    /// <returns>True when it does.</returns>
    bool IsPlaying(string id);
}

/// <summary>
/// Decides what the screens show: the resting screen, what lasts (a count-in, a take) and what comes up for a moment and goes again. It knows no device and draws nothing.
/// On the window's thread. The twin of web/lib/screen-director.mjs; both are held to spec-tests/twins/screen-director.json.
/// </summary>
/// <param name="feed">What it reads.</param>
/// <param name="now">The time in milliseconds.</param>
public sealed class ScreenDirector(IScreenFeed feed, Func<long> now)
{
    /// <summary>How long the logo is shown once a screen took it, in milliseconds.</summary>
    public const int SplashMs = 3000;

    /// <summary>How long the logo waits for a screen that takes it.</summary>
    public const int SplashWaitMs = 3000;

    /// <summary>How long the logo stays although a key or pad is played: its letters come one after another.</summary>
    public const int SplashLeastMs = 1500;

    /// <summary>How long a parameter, a volume, a pad, a clip that began or a place is shown after its last change.</summary>
    public const int MomentMs = 1500;

    /// <summary>How long Play or Stop is shown.</summary>
    public const int TransportMs = 900;

    /// <summary>How long a message is shown.</summary>
    public const int MessageMs = 2500;

    /// <summary>How long a clip that waits is shown at the most.</summary>
    public const int WaitingMs = 10_000;

    /// <summary>How long a chosen sound is shown, in milliseconds; also from the moment Shift goes up.</summary>
    public const int ChoiceMs = 2000;

    /// <summary>The longest a chosen sound is shown while it is being made.</summary>
    public const int ChoiceMostMs = 10_000;

    /// <summary>The longest it is shown to let its name go by once. A name that needs more goes on at rest, where it moves for as long as it is there.</summary>
    public const int ChoiceNameMs = 30_000;

    /// <summary>How long a chosen sound stays after it became ready.</summary>
    public const int ChoiceReadyMs = 1000;

    private const int Corners = 1 | (1 << (ScreenModel.MostCells - 1));   // the first and the last pad
    private const int LookMs = 100;   // how often Perform is asked

    private static readonly int[] Tune = [0, 4, 7, 12];   // C, E, G and C, upwards

    private readonly ScreenModel moment = new();
    private bool momentOn;
    private bool held;     // Shift is down
    private bool inHeld;   // the moment came up in it
    private int fresh;
    private int over;
    private bool splashWaits;   // no screen took the logo yet
    private int tune;       // how many notes of the tune were played
    private int tuneFrom;   // its first C
    private long momentEnds;
    private long choiceLasts = ChoiceMs;
    private long choiceMost;
    private LiveStage stage;
    private bool again = true;   // every text begins at its start
    private bool known;   // whether Play and Record were read before: the first look is no change
    private bool played;
    private bool recorded;
    private long takeSince;
    private long? countSince;
    private long lookedAt = long.MinValue / 2;
    private ScreenClip? watched;
    private int bpm = -1;
    private string bpmText = string.Empty;

    /// <summary>Raised when something else is shown than at the last <see cref="Poll"/>.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets a value indicating whether there is a screen. Without one nothing is read or made.</summary>
    public bool On { get; set; }

    /// <summary>Gets or sets a value indicating whether a text that is too wide for its place moves.</summary>
    public bool Scrolls { get; set; } = true;

    /// <summary>Gets or sets what chooses the splash: whether a device was connected just now, and whether a song plays or is recorded.</summary>
    public Func<bool, bool, SplashPick> Splashes { get; set; } = (_, _) => default;

    /// <summary>Gets or sets a value indicating whether keys and pads can call an easter egg while a splash is on.</summary>
    public bool Eggs { get; set; }

    /// <summary>Gets what is shown.</summary>
    public ScreenModel Model { get; } = new();

    /// <summary>Gets the same as three lines of text.</summary>
    public ScreenText Text { get; private set; } = new(string.Empty, string.Empty, string.Empty);

    /// <summary>Gets or sets the two letters of each pad in Drum mode.</summary>
    public IReadOnlyList<string> Cells { get; set; } = [];

    /// <summary>Whether a drawing says more than the text a device has of its own: everything that comes up for a moment, and what is heard or counted.</summary>
    /// <param name="kind">What is shown.</param>
    /// <returns>False for the resting screen and for Play and Stop.</returns>
    public static bool Gains(ScreenKind kind) => kind is not (ScreenKind.Rest or ScreenKind.Transport or ScreenKind.Blank);

    /// <summary>Shows the logo.</summary>
    /// <param name="product">The name below the logo, or empty.</param>
    /// <param name="line">What happened ("Connected").</param>
    /// <param name="device">The device.</param>
    /// <param name="arrives">Whether the device was connected just now.</param>
    /// <param name="asked">The one to show, or null for the one of <see cref="Splashes"/>.</param>
    public void Splash(string product, string line, string device, bool arrives = false, SplashPick? asked = null)
    {
        if (!On) return;
        splashWaits = true;
        tune = 0;
        (moment.Look, moment.Count) = asked ?? Splashes(arrives, IsBusy());
        Begin(ScreenKind.Splash, SplashWaitMs, product, line, device);
    }

    /// <summary>Gets a value indicating whether the logo waits for a screen that takes it.</summary>
    public bool SplashWaits => splashWaits && momentOn && moment.Kind == ScreenKind.Splash;

    /// <summary>A screen took the first frame of the logo: its time starts there.</summary>
    /// <param name="at">When; a moment before the logo began does not count.</param>
    public void Taken(long at)
    {
        if (!On || !SplashWaits || at < moment.Since) return;
        splashWaits = false;
        moment.Since = at;
        momentEnds = at + SplashMs;
        Tell();
    }

    /// <summary>A key, pad, knob or button was used: the logo makes room, once it was seen.</summary>
    public void Touch()
    {
        if (!On || !momentOn || moment.Kind != ScreenKind.Splash || IsSplashNew(now())) return;
        momentOn = false;
        Tell();
    }

    /// <summary>A key was played, which goes on to the music whatever this does. It ends the logo as <see cref="Touch"/>; C, E, G and C upwards call an easter egg.</summary>
    /// <param name="note">Its note.</param>
    public void Key(int note)
    {
        if (!On) return;
        if (Listens() && tune > 0 && note == tuneFrom + Tune[tune])
        {
            tune++;
            if (tune == Tune.Length) Egg(SplashLook.Dance);
            return;   // the logo stays for the rest of the tune
        }

        (tune, tuneFrom) = (note % 12 == 0 ? 1 : 0, note);
        Touch();
    }

    /// <summary>A parameter turns.</summary>
    /// <param name="block">Its block.</param>
    /// <param name="name">Its name.</param>
    /// <param name="value">Its value.</param>
    /// <param name="norm">Its position, 0 to 1.</param>
    /// <param name="all">The values of the block, for a curve.</param>
    /// <param name="moving">Which of them it is.</param>
    public void Knob(string block, string name, string value, double norm, IReadOnlyList<ScreenValue> all, string moving)
    {
        if (!On) return;
        moment.Curve.Find(all, moving);
        moment.Norm = norm;
        Begin(ScreenKind.Knob, MomentMs, block, name, value);
    }

    /// <summary>A volume or a send turns, or their page is chosen.</summary>
    /// <param name="title">The mixer.</param>
    /// <param name="name">The lane, or the page.</param>
    /// <param name="value">Its value, or empty.</param>
    /// <param name="bars">The positions, eight at the most.</param>
    /// <param name="marked">The one that moves, or -1.</param>
    public void Bars(string title, string name, string value, IReadOnlyList<double> bars, int marked)
    {
        ArgumentNullException.ThrowIfNull(bars);
        if (!On) return;
        moment.BarCount = Math.Min(bars.Count, ScreenModel.MostBars);
        for (int i = 0; i < moment.BarCount; i++) moment.Bars[i] = bars[i];
        moment.Marked = marked;
        Begin(ScreenKind.Bars, MomentMs, title, name, value);
    }

    /// <summary>A name and a value: a loop, the zoom, a section, the tempo, the position.</summary>
    /// <param name="title">Where it belongs.</param>
    /// <param name="name">What it is.</param>
    /// <param name="value">Its value.</param>
    public void Place(string title, string name, string value) => Begin(ScreenKind.Place, MomentMs, title, name, value);

    /// <summary>Something did not work.</summary>
    /// <param name="title">Where.</param>
    /// <param name="name">What.</param>
    /// <param name="value">Why, in a few words.</param>
    public void Message(string title, string name, string value) => Begin(ScreenKind.Message, MessageMs, title, name, value);

    /// <summary>A pad in Drum mode was hit or let go.</summary>
    /// <param name="cell">The pad, 0 to 15 from the top left.</param>
    /// <param name="on">Hit.</param>
    /// <param name="name">The name of its voice.</param>
    public void Strike(int cell, bool on, string name)
    {
        if (!On || cell is < 0 or >= ScreenModel.MostCells) return;
        int lit = on ? moment.Lit | (1 << cell) : moment.Lit & ~(1 << cell);
        moment.Lit = lit;
        if (on && (lit & Corners) == Corners && Listens()) Egg(SplashLook.Run);
        else if (on) Begin(ScreenKind.Drums, MomentMs, string.Empty, name, string.Empty);
        else if (momentOn && moment.Kind == ScreenKind.Drums) Tell();
    }

    /// <summary>The pads became drums.</summary>
    public void Drums()
    {
        moment.Lit = 0;
        Begin(ScreenKind.Drums, MomentMs, string.Empty, string.Empty, string.Empty);
    }

    /// <summary>About twenty times a second while there is a screen: follows the song.</summary>
    public void Poll()
    {
        if (On) Tell();
    }

    /// <summary>
    /// Gets or sets a value indicating whether Shift of the device is down: it shows a picture of its own then. What came up meanwhile stays until Shift goes up, and is
    /// sent again and shown for <see cref="ChoiceMs"/> from there.
    /// </summary>
    public bool Held
    {
        get => held;
        set
        {
            if (held == value) return;
            held = value;
            if (held || !On || !momentOn || !inHeld) return;
            momentEnds = now() + (moment.Kind == ScreenKind.Choice ? choiceLasts : ChoiceMs);
            choiceMost = now() + ChoiceMostMs;
            inHeld = false;
            again = true;   // it was covered until now
            fresh++;
            Tell();
        }
    }

    /// <summary>A sound was chosen.</summary>
    /// <param name="title">What it is.</param>
    /// <param name="name">Its name.</param>
    /// <param name="step">Whether the button is held and this is not its first step.</param>
    /// <param name="from">Where it is from: the song, or General MIDI.</param>
    /// <param name="place">Its place in the list, "Song 3 / 12".</param>
    public void Choice(string title, string name, bool step = false, string from = "", string place = "")
    {
        if (!On) return;
        if (held && !step) over++;
        choiceLasts = Math.Max(ChoiceMs, Scrolls ? Math.Min(ChoiceNameMs, Marquee.FirstPassMs(ScreenPainter.ChoiceOver(name))) : 0);
        choiceMost = now() + ChoiceMostMs;
        Begin(ScreenKind.Choice, (int)choiceLasts, title, name, from, place);
    }

    private void Begin(ScreenKind kind, int lasts, string title, string name, string value, string place = "")
    {
        if (!On) return;
        long at = now();
        if (kind == ScreenKind.Drums && IsSplashNew(at)) return;   // the pads become drums when the device comes, and it is played at once
        if (!momentOn || moment.Kind != kind) moment.Since = at;
        if (kind == ScreenKind.Splash) moment.Since = at;
        if (kind != ScreenKind.Knob) moment.Curve.Clear();
        (moment.Kind, moment.Title, moment.Name, moment.Value, moment.Place) = (kind, title, name, value, place);
        momentOn = true;
        momentEnds = at + lasts;
        inHeld = held;
        Tell();
    }

    // whether a key or a pad can call an easter egg now
    private bool Listens() => Eggs && momentOn && moment.Kind == ScreenKind.Splash && !SplashLooks.IsEgg(moment.Look) && !IsBusy();

    private bool IsBusy() => feed.Playing || feed.Recording || feed.CountIn > 0;

    // in the place of the splash that is on, with a time of its own when a screen took that already
    private void Egg(SplashLook look)
    {
        (moment.Look, tune) = (look, 0);
        if (!splashWaits)
        {
            moment.Since = now();
            momentEnds = moment.Since + SplashMs;
        }

        Tell();
    }

    private bool IsSplashNew(long at) => momentOn && moment.Kind == ScreenKind.Splash && (splashWaits || at - moment.Since < SplashLeastMs);

    private void Tell()
    {
        long at = now();
        Follow(at);
        Watch(at);
        if (momentOn && at >= momentEnds && !(held && inHeld)) momentOn = false;
        bool counting = countSince is not null, splash = momentOn && moment.Kind == ScreenKind.Splash;
        (ScreenKind kind, string title, string name, string value) = (Model.Kind, Model.Title, Model.Name, Model.Value);
        (long titleSince, long nameSince, long valueSince) = (Model.TitleSince, Model.NameSince, Model.ValueSince);
        if (momentOn && (splash || !counting)) Model.CopyFrom(moment);
        else Last(at, counting);
        // a text keeps its time while it stays on the same screen, whatever changes beside it
        bool anew = again || Model.Kind != kind;
        Model.TitleSince = anew || Model.Title != title ? at : titleSince;
        Model.NameSince = anew || Model.Name != name ? at : nameSince;
        Model.ValueSince = anew || Model.Value != value ? at : valueSince;
        again = false;
        (Model.Scrolls, Model.Stage) = (Scrolls, stage);
        (Model.Fresh, Model.Over) = (fresh, over);
        Model.Tempo = feed.Tempo;
        Model.BeatsPerBar = feed.BeatsPerBar;
        Model.Beat = feed.Beat;
        Model.Cells = Cells;
        (Model.Left, Model.Right) = feed.Level;
        if (Model.Kind is ScreenKind.Rest or ScreenKind.Transport) Model.Playing = played;
        Say();
        Changed?.Invoke();
    }

    // a chosen sound stays while it is being made, and a moment after it became ready
    private void Watch(long at)
    {
        LiveStage before = stage;
        stage = feed.Stage;
        if (!momentOn || moment.Kind != ScreenKind.Choice) return;
        if (IsBusy(stage)) momentEnds = Math.Max(momentEnds, Math.Min(choiceMost, at + 1));
        else if (IsBusy(before)) momentEnds = Math.Max(momentEnds, Math.Min(choiceMost, at + ChoiceReadyMs));
    }

    private static bool IsBusy(LiveStage stage) => stage is LiveStage.Preparing or LiveStage.Playable;

    // what stays: a count-in, a take or the resting screen
    private void Last(long at, bool counting)
    {
        Model.Kind = counting ? ScreenKind.Count : recorded ? ScreenKind.Record : ScreenKind.Rest;
        Model.Since = 0;
        Model.Value = string.Empty;
        (string title, string name) = Resting(feed.Block, feed.Song, feed.Sound);
        bool both = feed.Block is null && title != Product.Brand;   // the sound, and the song below it
        (Model.Name, Model.Title) = both ? (name, title) : (name.Length > 0 ? name : title, string.Empty);
        double perMinute = feed.Tempo;
        if (counting) Model.Count = (int)Math.Max(1, Math.Ceiling(feed.CountIn - ((at - countSince!.Value) * perMinute / 60_000)));
        if (recorded) Model.Length = (at - takeSince) * perMinute / 60_000;
    }

    // Play, Stop, a take, a count-in and Perform are seen here, whoever started them
    private void Follow(long at)
    {
        bool playing = feed.Playing, recording = feed.Recording, counting = feed.CountIn > 0;
        if (counting) countSince ??= at;
        else countSince = null;
        if (recording && (!recorded || counting)) takeSince = at;
        bool begins = (playing && !played) || (recording && !recorded) || counting;
        if (known && begins && momentOn && moment.Kind == ScreenKind.Splash && SplashLooks.IsEgg(moment.Look)) momentOn = false;   // none over a song
        if (known && playing != played && !recording && !(momentOn && moment.Kind == ScreenKind.Splash))
        {
            moment.Curve.Clear();
            (moment.Kind, moment.Since, momentOn, momentEnds) = (ScreenKind.Transport, at, true, at + TransportMs);
        }

        (known, played, recorded) = (true, playing, recording);
        if (at - lookedAt < LookMs) return;
        lookedAt = at;
        ScreenClip? waits = feed.Waiting;
        if (waits is { } clip)
        {
            if (watched?.Id != clip.Id) Clip(at, clip, false, WaitingMs);
        }
        else if (watched is { } was)
        {
            if (feed.IsPlaying(was.Id)) Clip(at, was, true, MomentMs);
            else if (momentOn && moment.Kind == ScreenKind.Perform) momentOn = false;   // it was taken back
        }

        watched = waits;
    }

    private void Clip(long at, ScreenClip clip, bool playing, int lasts)
    {
        moment.Curve.Clear();
        (moment.Kind, moment.Title, moment.Name, moment.Value) = (ScreenKind.Perform, clip.Lane, clip.Name, string.Empty);
        (moment.Since, moment.Playing, momentOn, momentEnds) = (at, playing, true, at + lasts);
    }

    /// <summary>The first two lines at rest: the chosen block; without one the song and the own sound of the keys, or the one of them that is there.</summary>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="song">The song, or null.</param>
    /// <param name="sound">The own sound of the keys, or null.</param>
    /// <returns>The title and the name.</returns>
    public static (string Title, string Name) Resting(string? block, string? song, string? sound) =>
        block is not null ? (Product.Brand, block) : song is not null && sound is not null ? (song, sound) : (Product.Brand, song ?? sound ?? string.Empty);

    private ScreenText RestingText()
    {
        (string title, string name) = Resting(feed.Block, feed.Song, feed.Sound);
        return new(title, name, bpmText);
    }

    // the lines a device shows in Text: what has no text of its own shows the resting lines
    private void Say()
    {
        int whole = (int)Math.Floor(feed.Tempo + 0.5);
        if (whole != bpm) (bpm, bpmText) = (whole, whole.ToString(CultureInfo.InvariantCulture) + " BPM");
        Text = Model.Kind switch
        {
            ScreenKind.Splash => new("AMPLE", Model.Name, Model.Value),
            ScreenKind.Knob or ScreenKind.Bars or ScreenKind.Place or ScreenKind.Choice or ScreenKind.Message => new(Model.Title, Model.Name, Model.Value),
            _ => RestingText(),
        };
    }
}
