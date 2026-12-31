using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A knob showed a value while a take was recorded: raw, before the clock of the take gives it a place.</summary>
/// <param name="Block">The block.</param>
/// <param name="Parameter">The parameter.</param>
/// <param name="Ticks">When, on the clock of the take (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>).</param>
/// <param name="Value">What it showed, in the unit of the parameter.</param>
/// <param name="Text">The value as the song would write it.</param>
public readonly record struct KnobTurn(string Block, string Parameter, long Ticks, double Value, string Text)
{
    /// <summary>Gets what the knob showed before this turn, or null while a take is recorded: the song still has the old value then.</summary>
    public double? From { get; init; }
}

/// <summary>
/// The knobs while a take is recorded (issue 68, plan/nectar/handover/knob-curves.md): it hears what every knob shows and holds back what a knob would write. It is no recorder: the take
/// opens it when it records with the song, reads it when it ends and keeps the moves with its notes. What a controller sends before it has taken a knob over never comes here, because the
/// knob does not move then. All of it is on the window's thread.
/// </summary>
public static partial class KnobTape
{
    private static readonly List<(KnobTurn Turn, int Movement)> Turns = [];
    private static readonly Dictionary<string, (int Movement, string Text, bool Open)> Held = new(StringComparer.Ordinal);   // Open: heard, and not let go yet
    private static readonly LateWrites Late = new();
    private static SongDocument? song;
    private static int movements;

    /// <summary>Raised when the tape opens or closes and when a knob is turned for the first time: a knob that is recorded shows it.</summary>
    public static event Action? Changed;

    /// <summary>
    /// Gets how many takes have ended. Whoever keeps turned values of its own compares it with the number it saw last and forgets them when it
    /// differs, so all of them are reached and nobody has to know them.
    /// </summary>
    public static int Ended { get; private set; }

    /// <summary>Gets a value indicating whether a take listens.</summary>
    public static bool IsOpen { get; private set; }

    /// <summary>
    /// Gets or sets what says whether the person wants knob moves recorded ("Record knob moves", <c>TakeSettings.KnobMoves</c> of M25); asked once, when a take begins. On until M25 gives it.
    /// </summary>
    public static Func<bool> Wanted { get; set; } = () => true;

    /// <summary>Gets or sets what is told that a knob moved while nothing listens: a take without the song says once that the knob is written as a value.</summary>
    internal static Action? Loose { get; set; }

    /// <summary>Gets or sets the clock (a test gives its own).</summary>
    internal static Func<long> Now { get; set; } = System.Diagnostics.Stopwatch.GetTimestamp;

    /// <summary>Starts hearing: called when a take records with the song, after what was turned before it has landed.</summary>
    /// <param name="of">The song that plays.</param>
    public static void Open(SongDocument of)
    {
        ArgumentNullException.ThrowIfNull(of);
        song = of;
        Turns.Clear();
        Held.Clear();
        Late.Clear();
        if (!Wanted()) return;   // the take has its notes, bend, modulation and pedal only, and a knob writes as always
        IsOpen = true;
        Changed?.Invoke();
    }

    /// <summary>Stops hearing. What is turned after this is written as always; a movement that still goes on belongs to the take and is not written.</summary>
    /// <returns>Everything that was turned, in the order it came.</returns>
    public static IReadOnlyList<KnobTurn> Close()
    {
        if (!IsOpen) return [];
        IsOpen = false;
        Ended++;
        // the list of a mixer holds every input: a write that comes late has also those that were let go already
        Late.Ended(Held.Where(h => h.Value.Open || MixChannels.Of(h.Key[(h.Key.LastIndexOf('.') + 1)..]) is not null).Select(h => new KeyValuePair<string, string>(h.Key, h.Value.Text)));
        List<KnobTurn> all = [.. Turns.Select(t => t.Turn)];
        Turns.Clear();
        Held.Clear();
        CurveTurns.EndTake();
        Changed?.Invoke();
        return all;
    }

    /// <summary>A knob moved and goes to the sound. Called before anybody asks whether the block plays live: a block that does not is recorded too.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">What it shows, as it would be written.</param>
    public static void Heard(string block, string parameter, string value)
    {
        if (!IsOpen)
        {
            Loose?.Invoke();
            Remember(block, parameter, value);
        }

        if (ChannelsOf(song, block, parameter, value, HeldText) is { } channels)
        {
            foreach ((string name, double level, string text, bool changed) in channels.Where(c => c.Changed))
            {
                if (IsOpen) Hear(block, name, level, text, open: true);
                else Late.Moved(Key(block, name));
            }

            return;
        }

        if (!IsOpen) Late.Moved(Key(block, parameter));   // a new turn after the take: it is written
        else if (NumberOf(song, block, parameter, value) is { } number) Hear(block, parameter, number, value, open: true);
    }

    /// <summary>The movement that goes on was taken back (Esc, a lost mouse): it does not count, nor does the old value that was played for it.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Cancel(string block, string parameter)
    {
        string key = Key(block, parameter);
        CurveTurns.Cancel(block, parameter);
        Late.Moved(key);
        if (!IsOpen) TakeBack(key);
        if (!Held.TryGetValue(key, out (int Movement, string Text, bool Open) now) || !now.Open) return;
        Turns.RemoveAll(t => t.Movement == now.Movement);
        int last = Turns.FindLastIndex(t => t.Turn.Block == block && t.Turn.Parameter == parameter);
        if (last < 0) Held.Remove(key);
        else Held[key] = (Turns[last].Movement, Turns[last].Turn.Text, false);
    }

    /// <summary>A movement ended where it began: nothing is written for it, and the sound is that of the song again (a curve is followed).</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    public static void Back(string block, string parameter)
    {
        Cancel(block, parameter);
        // no value of its own (an item of a list, a preset): nothing is sent, "default" would take the place of what the list or the preset gives
        if (SoundingValue(block, parameter) is { } value) FuseChainHost.Shared?.PreviewValue(block, parameter, value);
    }

    /// <summary>What a knob that came back is heard at: the value it is held at, else the written one.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The value, or null when there is none.</returns>
    internal static string? SoundingValue(string block, string parameter)
    {
        BlockNode? node = Shown?.Invoke()?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        return CurveTurns.ValueOf(block, parameter) ?? CurveTargets.Written(node, parameter);
    }

    /// <summary>A value is about to be written into a song: while a take listens it is held back.</summary>
    /// <param name="into">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="changes">The values.</param>
    /// <returns>True when nothing has to be written.</returns>
    public static bool Holds(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (!IsOpen)
        {
            IReadOnlyList<(string Name, string Value)> whole = LetGo(into, block, changes);
            bool late = Handled(into, block, changes);
            if (!late) RememberWrites(into, block, whole);   // what a take kept already is no turn of its own
            return late;
        }

        return Handled(into, block, changes);
    }

    // whether nothing has to be written: a take that listens keeps the values, or one that ended has them
    private static bool Handled(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        if (!ReferenceEquals(song, into) || changes.Count == 0) return false;
        if (changes.Count == 1 && ChannelsOf(song, block, changes[0].Name, changes[0].Value, HeldText) is { } channels)
        {
            // the lists of a mixer (gains, pan): the inputs that changed are recorded each by itself (gain2, pan2)
            bool Moving(string name) => IsOpen && Held.TryGetValue(Key(block, name), out (int Movement, string Text, bool Open) now) && now.Open;
            List<(string Name, double Number, string Text, bool Changed)> moved = [.. channels.Where(c => c.Changed || Moving(c.Name))];
            if (!IsOpen) return moved.Count > 0 && moved.Count(c => Late.Drops(Key(block, c.Name), c.Text)) == moved.Count;
            foreach ((string name, double level, string text, _) in moved) Hear(block, name, level, text, open: false);
            return moved.Count > 0;
        }

        if (!IsOpen)
        {
            int dropped = 0;
            foreach ((string name, string value) in changes) dropped += Late.Drops(Key(block, name), value) ? 1 : 0;
            return dropped == changes.Count;
        }

        List<(string Name, string Value, double Number)> numbers = [];
        foreach ((string name, string value) in changes)
        {
            if (NumberOf(song, block, name, value) is not { } number) return false;   // a word, a list or a curve somebody typed is no knob: it is written as always
            numbers.Add((name, value, number));
        }

        foreach ((string name, string value, double number) in numbers) Hear(block, name, number, value, open: false);
        return true;
    }

    /// <summary>The value a knob keeps while a take holds it back: what the screen and the device show, since the song still has the old one.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The value as it would be written, or null when the knob was not turned in this take.</returns>
    public static string? ValueOf(string block, string parameter) => IsOpen && Held.TryGetValue(Key(block, parameter), out (int Movement, string Text, bool Open) now) ? now.Text : null;

    private static void Hear(string block, string parameter, double number, string text, bool open)
    {
        string key = Key(block, parameter);
        bool known = Held.TryGetValue(key, out (int Movement, string Text, bool Open) now);
        int movement = known && now.Open ? now.Movement : ++movements;
        Held[key] = (movement, text, open);
        Turns.Add((new KnobTurn(block, parameter, Now(), number, text), movement));
        if (!known) Changed?.Invoke();
    }

    private static string? HeldText(string key) => Held.TryGetValue(key, out (int Movement, string Text, bool Open) now) ? now.Text : null;

    // the inputs in a list of a mixer or bus, with whether each differs from what holds now; null for any other parameter. An input that has a parameter of its own does not listen to the list
    private static List<(string Name, double Number, string Text, bool Changed)>? ChannelsOf(
        SongDocument? of, string block, string parameter, string value, Func<string, string?> shown)
    {
        string? kind = parameter switch { "gains" => "gain", "pan" => "pan", "levels" => "level", _ => null };
        if (kind is null || of?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !MixChannels.Has(node.Type)) return null;
        string? Written(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        string? unit = kind == "pan" ? null : "dB";
        List<(string, double, string, bool)> found = [];
        IReadOnlyList<string> items = MixChannels.Items(value);
        for (int input = 1; input <= Math.Min(items.Count, MixChannels.Most); input++)
        {
            string name = MixChannels.Name(kind, input);
            if (MixChannels.Own(Written, kind, input) is not null || CurveTargets.PlainNumber(items[input - 1], unit) is not { } number) continue;
            string held = shown(Key(block, name)) ?? MixChannels.Text(Written, kind, input);
            string text = number.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + (unit is null ? string.Empty : " " + unit);
            found.Add((name, number, text, CurveTargets.PlainNumber(held, unit) != number));
        }

        return found;
    }

    // the number a knob shows, or null when this is no knob: a parameter that is no number, or a value that is none
    private static double? NumberOf(SongDocument? of, string block, string parameter, string value)
    {
        if (of?.Parsed is not { } doc || doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return null;
        TemplateSpec? template = BlockTemplates.Of(doc, node, of.Spec);
        // an option of a section that follows no curve is written as always
        if (CurveTargets.IsOption(parameter)) return CurveTargets.Find(template, parameter) is { } option ? CurveTargets.PlainNumber(value, option.Unit) : null;
        if (template?.ParameterSpecs.GetValueOrDefault(parameter) is not { } spec) return null;
        return spec.Kind == "number" || spec.Follows is not null || spec.Automatable ? CurveTargets.PlainNumber(value, spec.Unit) : null;
    }

    private static string Key(string block, string parameter) => block + "." + parameter;
}
