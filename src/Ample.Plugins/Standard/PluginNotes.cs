using System.Diagnostics;
using System.Text.Json.Nodes;
using Ample.Audio.Live;

namespace Ample.Plugins.Standard;

/// <summary>Who asks a running plugin for a block.</summary>
internal enum PluginDriver
{
    /// <summary>The twin that plays the song.</summary>
    Song,

    /// <summary>The keys, while the song does not ask for blocks.</summary>
    Keys,
}

/// <summary>What the keys do.</summary>
internal enum KeyAct : byte
{
    /// <summary>A key goes down.</summary>
    On,

    /// <summary>A key goes up.</summary>
    Off,

    /// <summary>A controller moves.</summary>
    Control,

    /// <summary>The wheel, -1 to 1.</summary>
    Bend,

    /// <summary>Pressure on the channel, 0 to 1.</summary>
    Pressure,

    /// <summary>Pressure on a key, 0 to 1.</summary>
    Poly,

    /// <summary>Every key goes up and every movement goes back.</summary>
    Rest,
}

/// <summary>One act of the keys, on its way to the plugin.</summary>
/// <param name="Act">What.</param>
/// <param name="Note">The note or the controller.</param>
/// <param name="Value">The velocity or the value of the controller.</param>
/// <param name="Amount">The wheel or the pressure.</param>
/// <param name="Ticks">When it was played.</param>
internal readonly record struct KeyStep(KeyAct Act, int Note, int Value, double Amount, long Ticks);

/// <summary>
/// The notes of one running plugin (plan M25): those of the song and those of the keys go to the same instance. The keys write without a lock and without allocating; the
/// rest runs in the turn of the session, on the thread that asks the plugin for a block. Both play on channel 1, as a plugin can listen to one channel only, or play
/// another sound on another one. Few plugins tell two notes of one pitch apart (VST2 cannot, and most VST3 and CLAP plugins make MIDI of their notes), so they are
/// counted: a pitch goes up when the last of the two lets go. Without an act of the keys the events of the song pass as they are.
/// </summary>
internal sealed class PluginNotes
{
    /// <summary>How long the song must not have asked for a block before the keys may: it is paused then, or stopped.</summary>
    public static readonly TimeSpan SongRests = TimeSpan.FromMilliseconds(250);

    /// <summary>A key that waited longer than this is not played any more (the plugin was still loading).</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromMilliseconds(500);

    private const double Silent = 1e-6;
    private const int Pitches = 128;
    private const int SpareActs = 16;   // so many notes in a row had time to spare: that time goes off the short delay

    private readonly LiveMessages<KeyStep> queue = new(1024);
    private readonly int[] keys = new int[Pitches];
    private readonly bool[] song = new bool[Pitches];
    private readonly int[] owed = new int[Pitches];   // the note offs that wait for the other one
    private readonly int[] songControls = new int[Pitches];
    private readonly bool[] keyControls = new bool[Pitches];
    private readonly bool[] keyPoly = new bool[Pitches];
    private readonly long frequency;
    private bool keyBend, keyPressure;
    private PluginDriver driver;
    private long frame;   // the frames this driver has asked for
    private double offset;
    private double spare = double.MaxValue;
    private int spared;
    private bool placed;
    private long lastSong;
    private long quiet;
    private int interrupted;
    private int lost;
    private int held;
    private int ringing;
    private int used;
    private int replace;   // nobody asked for blocks for a while: the next act sets the delay again
    private bool fresh;
    private volatile bool window;
    private readonly Lock speakers = new();
    private object? speaker;
    private bool speakerForWindow;

    /// <summary>Initializes a new instance of the <see cref="PluginNotes"/> class.</summary>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    public PluginNotes(long ticksPerSecond = 0)
    {
        frequency = ticksPerSecond > 0 ? ticksPerSecond : Stopwatch.Frequency;
        Array.Fill(songControls, -1);
    }

    /// <summary>Gets or sets the clock (a test gives its own).</summary>
    public Func<long> Clock { get; set; } = Stopwatch.GetTimestamp;

    /// <summary>Gets or sets the rate the plugin runs at.</summary>
    public int Rate { get; set; } = 44_100;

    /// <summary>Gets the keys that are down.</summary>
    public int Held => Volatile.Read(ref held);

    /// <summary>Gets or sets a value indicating whether the keys or the song have it in hand.</summary>
    public bool Wanted { get; set; }

    /// <summary>Gets or sets a value indicating whether the keys want the short delay (<see cref="PluginSharedKeys.ShortDelay"/>): the delay a late key gave goes away again.</summary>
    public bool Short { get; set; }

    /// <summary>Gets a value indicating whether the plugin was asked for a block since it started.</summary>
    public bool Used => Volatile.Read(ref used) != 0;

    /// <summary>Gets a value indicating whether the song asks this plugin for its blocks: the keys are then heard in the song.</summary>
    public bool InSong => Interlocked.Read(ref lastSong) is var last && last != 0 && Clock() - last < SongRests.TotalSeconds * frequency;

    /// <summary>Gets a value indicating whether the keys need blocks of their own when the song asks for none.</summary>
    /// <remarks>The queue is read first: a key that left it rings already (<see cref="Merge"/>), so there is no moment in which it counts nowhere.</remarks>
    public bool KeysNeed => queue.TryPeek(out _) || Held > 0 || Volatile.Read(ref ringing) != 0 || Volatile.Read(ref lost) != 0;

    /// <summary>
    /// Gets or sets a value indicating whether the window of the plugin is open: it can be played there (the keys, the teeth it draws), which only sounds in a block
    /// that is asked for.
    /// </summary>
    public bool Window
    {
        get => window;
        set => window = value;
    }

    /// <summary>Whether this one asks for the blocks when the song does not. Two that ask would each get half of the sound; the keys go before the window.</summary>
    /// <param name="who">Who asks.</param>
    /// <param name="forWindow">Whether it is there for the window.</param>
    /// <returns>True when it does.</returns>
    public bool Speaks(object who, bool forWindow)
    {
        lock (speakers)
        {
            if (speaker is null || (speakerForWindow && !forWindow)) (speaker, speakerForWindow) = (who, forWindow);
            return ReferenceEquals(speaker, who);
        }
    }

    /// <summary>This one asks for no more blocks.</summary>
    /// <param name="who">Who asked.</param>
    public void Leaves(object who)
    {
        lock (speakers)
        {
            if (ReferenceEquals(speaker, who)) speaker = null;
        }
    }

    /// <summary>Gets the frames the last key came after the first place it could have had: how uneven the blocks are asked for.</summary>
    public int Late { get; private set; }

    /// <summary>Raised (on the thread that asks for the block) when a key sounds in the song.</summary>
    public event Action? Joined;

    /// <summary>Hands on an act of the keys (the audio thread).</summary>
    /// <param name="step">The act.</param>
    public void Play(in KeyStep step)
    {
        if (!queue.TryWrite(step, step.Act is KeyAct.On or KeyAct.Off or KeyAct.Rest ? 0 : 512) && step.Act is KeyAct.On or KeyAct.Off or KeyAct.Rest) Volatile.Write(ref lost, 1);
    }

    /// <summary>The song is about to ask for a block.</summary>
    /// <returns>True when the keys had the plugin since its last one: the notes the song holds were let go, and it must say them again.</returns>
    public bool SongIn()
    {
        Interlocked.Exchange(ref lastSong, Math.Max(1, Clock()));
        return Interlocked.Exchange(ref interrupted, 0) != 0;
    }

    /// <summary>The twin of the song ended: the keys need not wait.</summary>
    public void SongOut() => Interlocked.Exchange(ref lastSong, 0);

    /// <summary>A new twin of the song takes the plugin (in the turn of the session): what the one before it held is let go in the next block.</summary>
    /// <returns>True when the keys are silent: the plugin may then be put back to silence as a whole.</returns>
    public bool SongStarts()
    {
        fresh = KeysNeed;
        if (fresh) return false;
        Array.Clear(song);
        Array.Clear(owed);
        return true;
    }

    /// <summary>The keys get no block now.</summary>
    public void Idle() => Volatile.Write(ref replace, 1);

    /// <summary>Whether the keys really need a block (in the turn of the session): what still rings of the song when it stops is not for them.</summary>
    /// <returns>True when they do.</returns>
    public bool KeysWant()
    {
        if (driver == PluginDriver.Song && Held == 0 && !queue.TryPeek(out _) && Volatile.Read(ref lost) == 0) Volatile.Write(ref ringing, 0);
        return KeysNeed;
    }

    /// <summary>The events of a block with the acts of the keys in them.</summary>
    /// <param name="events">The events of the driver.</param>
    /// <param name="who">The driver.</param>
    /// <param name="frames">The frames of the block.</param>
    /// <returns>The events; the same list when the keys do nothing.</returns>
    public JsonArray Merge(JsonArray events, PluginDriver who, int frames)
    {
        if (who == PluginDriver.Song || KeysNeed) Volatile.Write(ref used, 1);   // not by a window that is only open
        bool letGo = fresh && who == PluginDriver.Song;
        if (letGo) fresh = false;
        if (Interlocked.Exchange(ref replace, 0) != 0) placed = false;
        if (who != driver)
        {
            driver = who;
            placed = false;
            letGo |= who == PluginDriver.Keys;
        }

        if (who == PluginDriver.Keys) Volatile.Write(ref interrupted, 1);
        List<JsonObject> made = [];
        if (letGo) LetGoOfSong(made);
        bool all = Interlocked.Exchange(ref lost, 0) != 0;
        if (all)
        {
            while (queue.TryPeek(out _)) queue.Skip();
            Rest(made, 0);
        }

        bool plain = made.Count == 0 && Held == 0 && !queue.TryPeek(out _) && !Array.Exists(owed, o => o > 0);
        if (plain)
        {
            foreach (JsonNode? e in events) Track(e as JsonObject);
            frame += frames;
            return events;
        }

        bool joined = false;
        List<(int At, KeyStep Step)> steps = [];
        int last = 0;
        while (queue.TryPeek(out KeyStep step))
        {
            if (step.Act == KeyAct.On && Clock() - step.Ticks > Stale.TotalSeconds * frequency)
            {
                queue.Skip();
                continue;
            }

            int at = Math.Max(last, Place(step));
            if (at >= frames) break;
            last = at;
            if (step.Act == KeyAct.On) Volatile.Write(ref ringing, 1);   // before it leaves the queue: KeysNeed is asked on other threads
            queue.Skip();
            steps.Add((at, step));
        }

        JsonObject[] own = [.. events.OfType<JsonObject>()];
        events.Clear();
        int next = 0;
        foreach (JsonObject e in own)
        {
            int at = At(e);
            for (; next < steps.Count && steps[next].At < at; next++) joined |= Add(made, steps[next].At, steps[next].Step);   // at one frame the song goes first
            Pass(made, e);
        }

        for (; next < steps.Count; next++) joined |= Add(made, steps[next].At, steps[next].Step);
        foreach (JsonObject e in made) events.Add(e);
        frame += frames;
        if (joined && who == PluginDriver.Song) Joined?.Invoke();
        return events;
    }

    /// <summary>Listens to a block the keys asked for: when it has been silent for a second and no key is down, they need no more.</summary>
    /// <param name="audio">The block.</param>
    public void Heard(float[] audio)
    {
        bool sounds = Held > 0;
        for (int i = 0; i < audio.Length && !sounds; i++) sounds = Math.Abs(audio[i]) > Silent;
        quiet = sounds ? 0 : quiet + (audio.Length / 2);
        if (quiet >= Rate) Volatile.Write(ref ringing, 0);
    }

    private static int At(JsonObject e) => e["at"] is JsonValue v && v.TryGetValue(out int at) ? at : 0;

    private static int Number(JsonObject e, string name) => e[name] is JsonValue v && v.TryGetValue(out int n) ? Math.Clamp(n, 0, Pitches - 1) : 0;

    private static JsonObject Note(int at, bool on, int note, int velocity = 0)
    {
        JsonObject e = new() { ["at"] = at, ["type"] = on ? "on" : "off", ["note"] = note };
        if (on) e["velocity"] = velocity;
        return e;
    }

    // each act keeps its distance to the one before it: the blocks are asked for unevenly, so the first one sets the delay and a late one makes it longer
    private int Place(in KeyStep step)
    {
        double at = step.Ticks * (double)Rate / frequency, off = at + offset - frame;
        bool note = step.Act is KeyAct.On or KeyAct.Off;
        if (!placed || (note && Math.Abs(off) > Rate / 2.0))   // a clock that stood still, or the first one
        {
            offset = frame - at;
            placed = true;
            Late = 0;
            (spare, spared) = (double.MaxValue, 0);
        }

        double inside = at + offset - frame;
        if (Short && note && driver == PluginDriver.Keys)
        {
            spare = Math.Min(spare, Math.Max(0, inside));
            if (++spared == SpareActs)
            {
                offset -= spare;
                inside -= spare;
                Late = Math.Max(0, Late - (int)spare);
                (spare, spared) = (double.MaxValue, 0);
            }
        }

        if (inside >= 0) return (int)Math.Min(int.MaxValue, inside + 1e-6);
        if (!note) return 0;   // a movement that comes late is taken at once
        offset -= inside;
        Late += (int)Math.Min(Rate, Math.Ceiling(-inside));
        return 0;
    }

    private void Track(JsonObject? e)
    {
        if (e?["type"] is not JsonValue type || !type.TryGetValue(out string? what)) return;
        if (what == "on") song[Number(e, "note")] = true;
        else if (what == "off") song[Number(e, "note")] = false;
        else if (what == "cc") songControls[Number(e, "note")] = Number(e, "value");
    }

    // an event of the song: only the end of a note whose pitch a key still holds waits
    private void Pass(List<JsonObject> into, JsonObject e)
    {
        Track(e);
        bool off = e["type"] is JsonValue type && type.TryGetValue(out string? what) && what == "off";
        int note = off ? Number(e, "note") : 0;
        if (off && keys[note] > 0)
        {
            owed[note]++;
            return;
        }

        into.Add(e);
        if (off) PayOff(into, At(e), note);
    }

    private void PayOff(List<JsonObject> into, int at, int note)
    {
        for (int i = Math.Min(owed[note], 4); i > 0; i--) into.Add(Note(at, on: false, note));
        owed[note] = 0;
    }

    private bool Add(List<JsonObject> into, int at, in KeyStep step)
    {
        switch (step.Act)
        {
            case KeyAct.On:
                keys[step.Note]++;
                Volatile.Write(ref held, held + 1);
                Volatile.Write(ref ringing, 1);
                quiet = 0;
                into.Add(Note(at, on: true, step.Note, step.Value));
                return true;
            case KeyAct.Off:
                Up(into, at, step.Note);
                break;
            case KeyAct.Control:
                if (!PluginExpression.SendsToPlugin("cc", step.Note)) break;   // volume, pan and expression of the song are applied after the plugin: the keys leave them alone
                keyControls[step.Note] = true;
                into.Add(new JsonObject { ["at"] = at, ["type"] = "cc", ["note"] = step.Note, ["value"] = step.Value });
                break;
            case KeyAct.Bend:
                keyBend = step.Amount != 0;
                into.Add(new JsonObject { ["at"] = at, ["type"] = "bend", ["value"] = step.Amount });
                break;
            case KeyAct.Pressure:
                keyPressure = step.Amount != 0;
                into.Add(new JsonObject { ["at"] = at, ["type"] = "pressure", ["value"] = step.Amount });
                break;
            case KeyAct.Poly:
                keyPoly[step.Note] = step.Amount != 0;
                into.Add(new JsonObject { ["at"] = at, ["type"] = "poly", ["note"] = step.Note, ["value"] = step.Amount });
                break;
            default:
                Rest(into, at);
                break;
        }

        return false;
    }

    private void Up(List<JsonObject> into, int at, int note)
    {
        if (keys[note] == 0) return;
        keys[note]--;
        Volatile.Write(ref held, held - 1);
        if (keys[note] > 0 || song[note])
        {
            owed[note]++;
            return;
        }

        into.Add(Note(at, on: false, note));
        PayOff(into, at, note);
    }

    // only what the keys did: their notes, and each movement goes back to what the song said last, or to its place of rest
    private void Rest(List<JsonObject> into, int at)
    {
        for (int note = 0; note < Pitches; note++)
        {
            while (keys[note] > 0) Up(into, at, note);
            if (keyPoly[note]) into.Add(new JsonObject { ["at"] = at, ["type"] = "poly", ["note"] = note, ["value"] = 0.0 });
            if (keyControls[note])
            {
                int back = songControls[note] >= 0 ? songControls[note] : note is >= 71 and <= 78 ? 64 : 0;
                into.Add(new JsonObject { ["at"] = at, ["type"] = "cc", ["note"] = note, ["value"] = back });
            }
        }

        Array.Clear(keyPoly);
        Array.Clear(keyControls);
        if (keyBend) into.Add(new JsonObject { ["at"] = at, ["type"] = "bend", ["value"] = 0.0 });
        if (keyPressure) into.Add(new JsonObject { ["at"] = at, ["type"] = "pressure", ["value"] = 0.0 });
        (keyBend, keyPressure) = (false, false);
    }

    // the song does not hold the plugin any more, or starts again: its notes end, except a pitch that a key holds
    private void LetGoOfSong(List<JsonObject> into)
    {
        for (int note = 0; note < Pitches; note++)
        {
            if (!song[note]) continue;
            song[note] = false;
            if (keys[note] > 0)
            {
                owed[note]++;
                continue;
            }

            into.Add(Note(0, on: false, note));
            PayOff(into, 0, note);
        }

        if (songControls[64] < 64) return;
        songControls[64] = 0;   // the pedal of the song must not hold the keys
        into.Add(new JsonObject { ["at"] = 0, ["type"] = "cc", ["note"] = 64, ["value"] = 0 });
    }
}
