using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A knob on a parameter that follows a curve, turned outside a recording: it is heard and not written, because a number would throw the curve away (agreed with M25, 2026-12-23). The value
/// holds until the song stops, jumps or starts again; then the curve is followed again. The person is told once per knob per playing. The same rule holds on the web
/// (<c>web/app/knob-tape.js</c>) and for a mapped knob. On the window's thread.
/// </summary>
public static class CurveTurns
{
    private static readonly Dictionary<string, TurnedKnob> Held = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, TurnedKnob> Sounding = new(StringComparer.Ordinal);   // what is held, the knobs that still move and those whose text is on its way
    private static readonly Dictionary<string, (long Number, TurnedKnob Knob)> Landing = new(StringComparer.Ordinal);   // let go and written: heard until the keys have that text
    private static readonly Dictionary<string, (long Number, string Print)> Began = new(StringComparer.Ordinal);   // the block when the movement began
    private static long count;
    private static HeardKnobs now = HeardKnobs.None;
    private static readonly HashSet<string> Moving = new(StringComparer.Ordinal);   // heard since the last write: a gesture of a knob, and not a number somebody typed
    private static readonly HashSet<string> Told = new(StringComparer.Ordinal);

    /// <summary>Raised once per knob per playing: the line for the person. The window offers Record beside it.</summary>
    public static event Action<string>? Said;

    /// <summary>Raised when a value is held or let go: a knob shows it.</summary>
    public static event Action? Changed;

    /// <summary>Raised when <see cref="Now"/> is another one: the live keys take it.</summary>
    public static event Action? Turned;

    /// <summary>Gets the values that are heard now and are not in the text (any thread).</summary>
    public static HeardKnobs Now => Volatile.Read(ref now);

    /// <summary>Gets the number of the last movement or write: what the keys are given now has everything up to it (<see cref="Seen"/>).</summary>
    public static long Mark => count;

    /// <summary>A knob moved and goes to the sound.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">What it shows, as it would be written.</param>
    public static void Heard(string block, string parameter, string value)
    {
        string key = Key(block, parameter);
        bool first = Moving.Add(key);
        if (KnobTape.Shown?.Invoke() is not { Parsed: { } doc } song || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return;
        if (first) Began[key] = (++count, FuseChainHost.Fingerprint(node));
        string written = CurveTargets.Written(node, parameter) ?? string.Empty;
        // back at the written value nothing is turned; while a text is on its way the written value is an older one
        bool turned = IsCurve(written) ? IsNumber(value) : Landing.ContainsKey(key) || Bare(value) != Bare(written);
        Sound(key, turned ? new TurnedKnob(song.Path, block, parameter, written, value) : null);
    }

    /// <summary>A knob is let go and would write its value: held back when the parameter follows a curve. A number that is typed takes the place of the curve, as it always did.</summary>
    /// <param name="into">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="changes">The values.</param>
    /// <returns>True when nothing has to be written.</returns>
    public static bool Holds(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(changes);
        bool turned = changes.Count > 0 && changes.All(c => Moving.Contains(Key(block, c.Name)));
        foreach ((string name, _) in changes) Ends(Key(block, name));
        if (!turned || into.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return Written();
        List<(string Name, string Value, string Curve)> curves = [];
        foreach ((string name, string value) in changes)
        {
            string? written = CurveTargets.Written(node, name);
            if (!IsCurve(written) || !IsNumber(value)) return Written();
            curves.Add((name, value, written!));
        }

        foreach ((string name, string value, string curve) in curves)
        {
            Sounding[Key(block, name)] = Held[Key(block, name)] = new TurnedKnob(into.Path, block, name, curve, value);
            if (Told.Add(Key(block, name))) Said?.Invoke($"{name} of {block} follows a curve. Record to change it.");
        }

        Changed?.Invoke();
        Publish();
        return true;

        // the song gets the values itself: they are heard on until the keys have its text, or the old value would come back in between
        bool Written()
        {
            bool followed = false;
            foreach ((string name, string value) in changes)
            {
                string key = Key(block, name);
                followed |= Held.Remove(key);   // the text has a value of its own: the curve does not come back
                if (!Sounding.TryGetValue(key, out TurnedKnob? knob)) continue;
                knob = knob with { Written = string.Empty, Value = value };
                Landing[key] = (++count, knob);
                Sound(key, knob);
            }

            if (followed) Changed?.Invoke();
            return false;
        }
    }

    /// <summary>A write was refused, or changed nothing: no text comes, and the song is heard as it is.</summary>
    /// <param name="block">The block.</param>
    /// <param name="changes">The values.</param>
    public static void Refused(string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        foreach ((string name, _) in changes)
        {
            string key = Key(block, name);
            Landing.Remove(key);
            Sound(key, Held.GetValueOrDefault(key));
        }
    }

    /// <summary>
    /// The keys have a text of the song: the knobs that were written in it are done. A curve that somebody changed is followed, in the place of the value a knob held.
    /// </summary>
    /// <param name="song">The file of the song.</param>
    /// <param name="doc">The song, read from the text as it was when the keys were asked.</param>
    /// <param name="mark"><see cref="Mark"/> at that moment: what was turned or written after it goes on.</param>
    public static void Seen(string song, AmpleDocument doc, long mark)
    {
        ArgumentNullException.ThrowIfNull(doc);
        KeyValuePair<string, TurnedKnob>[] all = [.. Sounding.Where(t => t.Value.Song == song)];
        HashSet<string> landed = [.. all.Where(t => Landing.ContainsKey(t.Key)).Select(t => t.Value.Block)];
        bool any = false, followed = false;
        foreach ((string key, TurnedKnob knob) in all)
        {
            // a block that is not there is half typed: it is looked at once it is back
            if (doc.Blocks.FirstOrDefault(b => b.Name == knob.Block) is not { } node) continue;
            bool gone;
            if (Landing.TryGetValue(key, out (long Number, TurnedKnob Knob) write))
            {
                if (write.Number > mark) continue;
                Landing.Remove(key);
                gone = !Moving.Contains(key);   // turned again meanwhile: that one goes on
            }
            else if (knob.OnCurve)
            {
                gone = CurveTargets.Written(node, knob.Parameter) != knob.Written;
            }
            else
            {
                // a movement that ended without a word (another way to write it): its block has another text, and no knob beside it is the reason
                gone = !landed.Contains(knob.Block) && Began.TryGetValue(key, out (long Number, string Print) began) && began.Number <= mark && began.Print != FuseChainHost.Fingerprint(node);
            }

            if (gone)
            {
                Sounding.Remove(key);
                followed |= Held.Remove(key);
                any = true;
            }
            else if (landed.Contains(knob.Block) && Began.TryGetValue(key, out (long Number, string Print) moving))
            {
                Began[key] = (moving.Number, FuseChainHost.Fingerprint(node));
            }
        }

        if (followed) Changed?.Invoke();
        if (any) Publish();
    }

    /// <summary>The value a knob is held at, or null when its curve is followed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The value as it would be written.</returns>
    public static string? ValueOf(string block, string parameter) => Held.TryGetValue(Key(block, parameter), out TurnedKnob? held)
        && (KnobTape.Shown?.Invoke() is not { } shown || shown.Path == held.Song) ? held.Value : null;   // another song can have a block of that name

    /// <summary>A movement was taken back (Esc): what was heard before it is heard again, and the next value that is written is no knob, unless it is heard first.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Cancel(string block, string parameter)
    {
        string key = Key(block, parameter);
        Ends(key);
        Sound(key, Held.GetValueOrDefault(key) ?? Landing.GetValueOrDefault(key).Knob);
    }

    /// <summary>A take keeps a movement: the next value that is written is no knob, unless it is heard first. The value sounds until the take ends (<see cref="EndTake"/>).</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Kept(string block, string parameter) => Ends(Key(block, parameter));

    /// <summary>A take ended: what was turned in it is in the take, and the song is followed again.</summary>
    public static void EndTake()
    {
        Sounding.Clear();
        foreach ((string key, TurnedKnob held) in Held) Sounding[key] = held;
        foreach ((string key, (_, TurnedKnob knob)) in Landing) Sounding[key] = knob;
        Publish();
    }

    /// <summary>The song stopped, jumped or starts: every curve is followed again, and the next turn is told again. A movement that ended without a word ends here too; only what is
    /// written goes on until the keys have it.</summary>
    public static void Release()
    {
        List<TurnedKnob> done = [.. Held.Values];
        Held.Clear();
        foreach (string key in Sounding.Where(t => t.Value.OnCurve || !Landing.ContainsKey(t.Key)).Select(t => t.Key).ToList()) Sounding.Remove(key);
        Told.Clear();
        foreach ((_, string block, string parameter, string curve, _) in done) FuseChainHost.Shared?.PreviewValue(block, parameter, curve);
        if (done.Count > 0) Changed?.Invoke();
        Publish();
    }

    /// <summary>A song was closed: nothing of it is held or heard any more.</summary>
    /// <param name="song">The file of the song, or null for every song.</param>
    public static void Closed(string? song)
    {
        string[] gone = [.. Sounding.Concat(Held).Where(t => song is null || t.Value.Song == song).Select(t => t.Key).Distinct()];
        foreach (string key in gone)
        {
            Ends(key);
            Sounding.Remove(key);
            Held.Remove(key);
            Landing.Remove(key);
            Told.Remove(key);
        }

        if (gone.Length == 0) return;
        Changed?.Invoke();
        Publish();
    }

    /// <summary>Everything is forgotten, without a word to anybody: between two tests.</summary>
    internal static void Reset()
    {
        Held.Clear();
        Sounding.Clear();
        Landing.Clear();
        Began.Clear();
        Moving.Clear();
        Told.Clear();
        Volatile.Write(ref now, HeardKnobs.None);
    }

    /// <summary>Whether a parameter follows a curve.</summary>
    /// <param name="written">What the song has there, or null.</param>
    /// <returns>True when it does.</returns>
    internal static bool IsCurve(string? written) => AutomationModel.IsAutomation(CurveCalls.Canonical(written ?? string.Empty));

    private static bool IsNumber(string value) => char.IsAsciiDigit(value.TrimStart('"', '-', '+', '.', ' ').FirstOrDefault());

    private static string Bare(string value) => value.Trim().Trim('"').Trim();

    private static void Ends(string key)
    {
        Moving.Remove(key);
        Began.Remove(key);
    }

    // null: the song is followed
    private static void Sound(string key, TurnedKnob? turned)
    {
        if (Sounding.GetValueOrDefault(key) == turned) return;
        if (turned is null) Sounding.Remove(key);
        else Sounding[key] = turned;
        Publish();
    }

    private static void Publish()
    {
        if (Sounding.Count == 0 && !Now.Any) return;
        Volatile.Write(ref now, Sounding.Count == 0 ? HeardKnobs.None : new HeardKnobs([.. Sounding.Values]));
        Turned?.Invoke();
    }

    private static string Key(string block, string parameter) => block + "." + parameter;
}
