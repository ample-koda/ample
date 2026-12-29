using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The knobs while nothing is recorded: what was turned in the last two minutes, so Capture can keep it with the notes. It only listens: every value is written into the song as always.
/// </summary>
public static partial class KnobTape
{
    /// <summary>How long a turn is remembered, as the notes that were played.</summary>
    internal const int PlayedSeconds = MidiLive.TakeSession.HistorySeconds;

    private const int MostPlayed = 20_000;

    private static readonly List<(string Song, int Movement, KnobTurn Turn)> Turned = [];
    private static readonly Dictionary<string, (int Movement, string Text, double Value)> Turning = new(StringComparer.Ordinal);   // the movements that go on
    private static readonly Dictionary<int, double> Wrote = [];   // what a movement wrote when it was let go

    /// <summary>Gets or sets what gives the song a knob belongs to while nothing is recorded; null remembers nothing.</summary>
    internal static Func<SongDocument?>? Shown { get; set; }

    /// <summary>Gets or sets the ticks of a second of <see cref="Now"/> (a test gives its own).</summary>
    internal static long TicksPerSecond { get; set; } = System.Diagnostics.Stopwatch.Frequency;

    /// <summary>
    /// What was turned in a song in the last two minutes without a recording. A turn that was undone, or whose value was replaced by something else than a knob,
    /// does not count.
    /// </summary>
    /// <param name="of">The song.</param>
    /// <returns>The turns, in the order they came.</returns>
    internal static IReadOnlyList<KnobTurn> Played(SongDocument of)
    {
        ArgumentNullException.ThrowIfNull(of);
        long oldest = Now() - (PlayedSeconds * TicksPerSecond);
        List<(string Song, int Movement, KnobTurn Turn)> all = [.. Turned.Where(t => t.Song == of.Path && t.Turn.Ticks >= oldest)];
        if (all.Count == 0) return [];
        HashSet<int> undone = [];
        foreach (IGrouping<(string Block, string Parameter), (string Song, int Movement, KnobTurn Turn)> knob in all.GroupBy(t => (t.Turn.Block, t.Turn.Parameter)))
        {
            // back from the value of the song: a movement counts when it left what stood there next. A parameter that follows a curve has no value, and its turns count
            double? stands = Stood(of, knob.Key.Block, knob.Key.Parameter);
            foreach (IGrouping<int, (string Song, int Movement, KnobTurn Turn)> movement in knob.GroupBy(t => t.Movement).Reverse())
            {
                if (stands is { } value && Wrote.TryGetValue(movement.Key, out double wrote) && Math.Abs(wrote - value) > 1e-6) undone.Add(movement.Key);
                else stands = movement.First().Turn.From;
            }
        }

        return [.. all.Where(t => !undone.Contains(t.Movement)).Select(t => t.Turn)];
    }

    /// <summary>Forgets what was turned without a recording (a test).</summary>
    internal static void ForgetPlayed()
    {
        Turned.Clear();
        Turning.Clear();
        Wrote.Clear();
    }

    private static void Remember(string block, string parameter, string value)
    {
        if (Shown?.Invoke() is not { } of) return;
        Trim();
        if (ChannelsOf(of, block, parameter, value, key => Turning.TryGetValue(key, out (int Movement, string Text, double Value) now) ? now.Text : null) is { } channels)
        {
            foreach ((string name, double level, string text, _) in channels.Where(c => c.Changed)) Add(of, block, name, level, text);
        }
        else if (NumberOf(of, block, parameter, value) is { } number)
        {
            Add(of, block, parameter, number, value);
        }
    }

    // a value that is written at once, without a turn that was heard first (the level of the Channel rack, a typed number), is one point, as a recording has it
    private static void RememberWrites(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        if (changes.Count == 0 || Shown?.Invoke() is not { } of || !ReferenceEquals(of, into)) return;
        Trim();
        foreach ((string name, string value) in changes)
        {
            if (ChannelsOf(of, block, name, value, _ => null) is { } channels)
            {
                foreach ((string input, double level, string text, _) in channels) Whole(input, level, text);
            }
            else if (NumberOf(of, block, name, value) is { } number)
            {
                Whole(name, number, value);
            }
        }

        void Whole(string name, double number, string text)
        {
            if (Stood(of, block, name) == number) return;
            Add(of, block, name, number, text);
            if (Turning.Remove(Key(block, name), out (int Movement, string Text, double Value) now)) Wrote[now.Movement] = number;
        }
    }

    private static void Trim()
    {
        long oldest = Now() - (PlayedSeconds * TicksPerSecond);
        int gone = Turned.FindIndex(t => t.Turn.Ticks >= oldest);
        if (gone != 0) Turned.RemoveRange(0, gone < 0 ? Turned.Count : gone);
        if (Turned.Count >= MostPlayed) Turned.RemoveRange(0, MostPlayed / 10);
        if (Turned.Count == 0) Wrote.Clear();
    }

    private static void Add(SongDocument of, string block, string name, double number, string text)
    {
        string key = Key(block, name);
        bool goesOn = Turning.TryGetValue(key, out (int Movement, string Text, double Value) now);
        double? from = goesOn ? now.Value : Stood(of, block, name);
        int movement = goesOn ? now.Movement : ++movements;
        Turning[key] = (movement, text, number);
        Turned.Add((of.Path, movement, new KnobTurn(block, name, Now(), number, text) { From = from }));
    }

    // what a parameter is in the song before a knob writes it
    private static double? Stood(SongDocument of, string block, string name)
    {
        AmpleDocument doc = of.ModelNow();
        return doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? CurveTargets.ValueNow(BlockTemplates.Of(doc, node, of.Spec), node, name) : null;
    }

    // a movement was taken back: it was not played
    private static void TakeBack(string key)
    {
        if (Turning.Remove(key, out (int Movement, string Text, double Value) now)) Turned.RemoveAll(t => t.Movement == now.Movement);
    }

    // a knob is let go and writes its value: the next turn is another movement. The list of a mixer lets every input of it go. What is left was written without a movement
    private static List<(string Name, string Value)> LetGo(SongDocument into, string block, IReadOnlyList<(string Name, string Value)> changes)
    {
        List<(string Name, string Value)> whole = [];
        foreach ((string name, string value) in changes)
        {
            bool ended = false;
            if (ChannelsOf(into, block, name, value, _ => null) is { } channels)
            {
                foreach ((string input, double level, _, _) in channels) ended |= End(input, level);
            }
            else
            {
                ended = End(name, NumberOf(into, block, name, value));
            }

            if (!ended) whole.Add((name, value));
        }

        return whole;

        bool End(string name, double? wrote)
        {
            if (!Turning.Remove(Key(block, name), out (int Movement, string Text, double Value) now)) return false;
            if (wrote is { } number) Wrote[now.Movement] = number;
            return true;
        }
    }
}
