using System.Globalization;
using Ample.Tracker;

namespace Ample.Language;

/// <content>What can be written in the lines of a tracker block, and what their words stand for.</content>
public static partial class TrackerLanguage
{
    private const int MostRows = 256;

    /// <summary>What can be written at a place of a tracker block, or null when the lists of the language itself answer.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The proposals.</returns>
    public static IReadOnlyList<CompletionItem>? CompletionAt(AmpleDocument doc, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (SourceAt(doc, line) is { } source)
        {
            int at = source.Offset(line - 1, col - 1);
            return [.. TrackerText.Complete(source.Text, at).Select(c => InSong(source, c))];
        }

        if (StatementAt(doc, line, col) is not { } s || col < s.ValueAt || MusicOf(doc, s.Block) is not { } music) return null;
        return s.Name switch
        {
            "lanes" => Outputs(s, music, col, "lane", TrackerRouting.Lanes, rest: true),
            "note-lanes" => Outputs(s, music, col, "notes", TrackerRouting.SmallOutputs, rest: true),
            "mute" or "solo" => Items(s, music, col, channels: true, rest: false),
            "outside" => Items(s, music, col, channels: false, rest: false),
            "note-channels" => NoteChannels(s, music, col),
            "instrument" => Numbers(s, music.Instruments, "instrument", col),
            "subsong" => Subsongs(s, music, col),
            "start" or "stop" => Orders(s, music, col),
            _ => null,
        };
    }

    /// <summary>What can be written at a place of a tracker file.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The proposals.</returns>
    public static IReadOnlyList<CompletionItem> InFileAt(string text, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(text);
        return
        [
            .. TrackerText.Complete(text, OffsetOf(text, line, col)).Select(c =>
            {
                Location at = InFile(text, c.Replace);
                return new CompletionItem(c.Label, "keyword", c.Detail, c.Insert) { Replace = new(at.Col, at.EndCol) };
            }),
        ];
    }

    /// <summary>The place in a text of a line and a column.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="col">The column, from 1.</param>
    /// <returns>The place, from 0.</returns>
    public static int OffsetOf(string text, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(text);
        int at = 0;
        for (int i = 1; i < line; i++)
        {
            int next = text.IndexOf('\n', at);
            if (next < 0) return text.Length;
            at = next + 1;
        }

        int end = text.IndexOf('\n', at);
        return Math.Clamp(at + col - 1, at, end < 0 ? text.Length : end);
    }

    private static CompletionItem InSong(TrackerSource source, TrackerCompletion c)
    {
        Location at = source.At(c.Replace);
        return new CompletionItem(c.Label, "keyword", c.Detail, c.Insert) { Replace = new(at.Col, at.EndCol) };
    }

    // lane1=1+2 lane2=rest: the outputs that have no line yet, and behind the equals sign what one can carry
    private static List<CompletionItem> Outputs(Statement s, TrackerScore music, int col, string port, int count, bool rest)
    {
        string before = s.Raw[(s.ValueAt - 1)..(col - 1)];
        int space = LastSpace(before);
        if (before.IndexOf('=', space + 1) >= 0) return Items(s, music, col, channels: true, rest);
        ReplacedColumns range = new(s.ValueAt + space + 1, WordEnd(s, col));
        List<CompletionItem> found = [];
        for (int n = 1; n <= count; n++)
        {
            string name = port + n.ToString(CultureInfo.InvariantCulture);
            if (s.Value.Contains(name + "=", StringComparison.OrdinalIgnoreCase)) continue;
            found.Add(new CompletionItem(name, "lane", port == "lane" ? $"What lane {n} carries." : $"What the output {name} carries.", name + "=") { Replace = range });
        }

        return found;
    }

    private static List<CompletionItem> Items(Statement s, TrackerScore music, int col, bool channels, bool rest)
    {
        string before = s.Raw[(s.ValueAt - 1)..(col - 1)];
        int from = 0;
        bool quoted = false;
        for (int i = 0; i < before.Length; i++)
        {
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            if (before[i] == '"') quoted = !quoted;
            else if (!quoted && before[i] is ' ' or '\t' or '+' or '=') from = i + 1;
        }

        ReplacedColumns range = new(s.ValueAt + from, WordEnd(s, col));
        List<CompletionItem> found = [];
        if (channels) Named(found, music.Channels, "channel", string.Empty, range);
        Named(found, music.Instruments, "instrument", "ins:", range);
        if (channels) found.Add(new CompletionItem("all", "keyword", "Every channel.") { Replace = range });
        if (rest) found.Add(new CompletionItem("rest", "keyword", "Every channel no other output names.") { Replace = range });
        return found;
    }

    // a name that is there once can stand for its number
    private static void Named(List<CompletionItem> found, IReadOnlyList<string> names, string what, string prefix, ReplacedColumns range)
    {
        for (int i = 0; i < names.Count; i++)
        {
            string number = (i + 1).ToString(CultureInfo.InvariantCulture), name = names[i];
            found.Add(new CompletionItem(prefix + number, "lane", name.Length == 0 ? $"{what} {number}" : $"{what} {number}, \"{name}\"") { Replace = range });
            if (name.Trim().Length == 0 || name.Contains('"', StringComparison.Ordinal) || names.Count(n => n == name) != 1) continue;
            found.Add(new CompletionItem($"{prefix}\"{name}\"", "lane", $"{what} {number}") { Replace = range });
        }
    }

    private static List<CompletionItem> NoteChannels(Statement s, TrackerScore music, int col)
    {
        string before = s.Raw[(s.ValueAt - 1)..(col - 1)];
        int from = LastSpace(before) + 1, equals = before.IndexOf('=', from);
        if (equals >= 0)
        {
            ReplacedColumns number = new(s.ValueAt + equals + 1, WordEnd(s, col));
            return [.. Enumerable.Range(1, 16).Select(n => new CompletionItem(n.ToString(CultureInfo.InvariantCulture), "keyword", $"MIDI channel {n}.") { Replace = number })];
        }

        ReplacedColumns range = new(s.ValueAt + from, WordEnd(s, col));
        return
        [
            .. music.Instruments.Select((name, i) => (Name: name, Word: $"ins{i + 1}")).Where(x => !s.Value.Contains(x.Word + "=", StringComparison.Ordinal))
                .Select(x => new CompletionItem(x.Word, "lane", x.Name.Length == 0 ? "The MIDI channel of this instrument." : $"The MIDI channel of \"{x.Name}\".", x.Word + "=") { Replace = range }),
        ];
    }

    private static List<CompletionItem> Numbers(Statement s, IReadOnlyList<string> names, string what, int col) =>
    [
        .. names.Select((name, i) => new CompletionItem((i + 1).ToString(CultureInfo.InvariantCulture), "lane", name.Length == 0 ? $"{what} {i + 1}" : $"\"{name}\"")
        {
            Replace = new(s.ValueAt, WordEnd(s, col)),
        }),
    ];

    // the numbers count from 0, as the block counts them
    private static List<CompletionItem> Subsongs(Statement s, TrackerScore music, int col)
    {
        ReplacedColumns range = new(s.ValueAt, WordEnd(s, col));
        List<CompletionItem> found = [];
        TrackerSequence[] all = [.. music.Module.Sequences];
        for (int i = 0; i < all.Length; i++)
        {
            string name = all[i].Name;
            string what = name.Length == 0 ? "A sequence" : $"\"{name}\"";
            found.Add(new CompletionItem(i.ToString(CultureInfo.InvariantCulture), "lane", $"{what} of {all[i].Orders.Length} orders") { Replace = range });
            if (name.Trim().Length == 0 || name.Contains('"', StringComparison.Ordinal) || all.Count(x => x.Name == name) != 1) continue;
            found.Add(new CompletionItem($"\"{name}\"", "lane", $"subsong {i}") { Replace = range });
        }

        return found;
    }

    // an order with its pattern; behind the colon the rows on which a measure begins
    private static List<CompletionItem> Orders(Statement s, TrackerScore music, int col)
    {
        if (Subsong(s.Block, music) is not { } sequence) return [];
        string before = s.Raw[(s.ValueAt - 1)..(col - 1)];
        int colon = before.IndexOf(':', StringComparison.Ordinal);
        List<CompletionItem> found = [];
        if (colon >= 0)
        {
            if (!Order(before[..colon], out int order, out _) || PatternOf(s.Block, music, order) is not { } number) return [];
            TrackerPattern pattern = music.Module.Patterns[number];
            int step = Math.Max(1, pattern.RowsPerMeasure > 0 ? pattern.RowsPerMeasure : music.Module.Profile.RowsPerMeasure);
            for (int row = 0; row < pattern.Rows && row <= MostRows; row += step)
            {
                string text = row.ToString(CultureInfo.InvariantCulture);
                found.Add(new CompletionItem(text, "lane", $"row {text} of pattern {number}") { Replace = new(s.ValueAt + colon + 1, WordEnd(s, col)) });
            }

            return found;
        }

        ushort[] orders = [.. music.Module.Sequences[sequence].Orders];
        for (int i = 0; i < orders.Length; i++)
        {
            if (orders[i] >= music.Module.Patterns.Length) continue;
            found.Add(new CompletionItem(i.ToString(CultureInfo.InvariantCulture), "lane", PatternName(music, orders[i])) { Replace = new(s.ValueAt, WordEnd(s, col)) });
        }

        return found;
    }

    private static string PatternName(TrackerScore music, int number)
    {
        TrackerPattern pattern = music.Module.Patterns[number];
        return $"pattern {number}{(pattern.Name.Length == 0 ? string.Empty : $" \"{pattern.Name}\"")}, {pattern.Rows} rows";
    }

    private static string SequenceName(TrackerScore music, int number)
    {
        TrackerSequence sequence = music.Module.Sequences[number];
        return $"Subsong {number}{(sequence.Name.Length == 0 ? string.Empty : $", \"{sequence.Name}\"")}: {sequence.Orders.Length} orders.";
    }

    private static int LastSpace(string text)
    {
        int found = -1;
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            if (text[i] == '"') quoted = !quoted;
            else if (!quoted && text[i] is ' ' or '\t') found = i;
        }

        return found;
    }

    // the column behind the word the caret is in
    private static int WordEnd(Statement s, int col)
    {
        int at = col - 1;
        while (at < s.End - 1 && s.Raw[at] is not (' ' or '\t' or '+' or '=' or ':')) at++;
        return at + 1;
    }

    private static string? ItemHelp(TrackerScore music, TrackerItem item)
    {
        if (item.Kind == TrackerItemKind.All) return "Every channel.";
        if (item.Kind == TrackerItemKind.Rest) return "Every channel no other output names.";
        bool instrument = TrackerRouting.IsInstrument(item);
        IReadOnlyList<string> names = instrument ? music.Instruments : music.Channels;
        string what = instrument ? "instrument" : "channel";
        if (item.Name.Length > 0)
        {
            int at = names.ToList().IndexOf(item.Name);
            return at < 0 ? $"The module has no {what} called \"{item.Name}\"." : $"\"{item.Name}\" is {what} {at + 1}.";
        }

        if (item.From > names.Count) return $"The module has {names.Count} {what}s.";
        IEnumerable<string> list = Enumerable.Range(item.From, Math.Min(item.To, names.Count) - item.From + 1).Take(16)
            .Select(n => names[n - 1].Length == 0 ? $"{what} {n}" : $"{what} {n}, \"{names[n - 1]}\"");
        return string.Join("  \n", list);
    }

    private static readonly TimeSpan MostHelpTime = TimeSpan.FromSeconds(1);

    // where an order lies in the block when it plays from the beginning: the pattern, and the time and the bar of the song
    private static string? OrderHelp(AmpleDocument doc, Statement s, TrackerScore music)
    {
        if (!Order(s.Value, out int order, out int row) || PatternOf(s.Block, music, order) is not { } pattern) return null;
        string what = $"Order {order}, row {row}: {PatternName(music, pattern)}.";
        if (doc.Project is not { } song || music.Play?.Invoke() is not { } play) return what;
        TrackerPlayOptions options = play.Options with { StartOrder = 0, StartRow = 0, EndOrder = -1, EndRow = 0, Repeats = 0, Tail = TrackerTail.Cut };
        IReadOnlyList<TrackerRowTime> rows;
        try
        {
            // a person waits for this text: a song that takes long to walk through gets the help without the time
            using CancellationTokenSource enough = new(MostHelpTime);
            rows = TrackerTimeline.Rows(TrackerPlayer.Prepare(music.Module, options, TrackerLimits.Default, enough.Token), enough.Token);
        }
        catch (OperationCanceledException)
        {
            return what;
        }

        foreach (TrackerRowTime time in rows)
        {
            if (time.Order != order || time.Row != row) continue;
            double seconds = (double)time.Frame / options.SampleRate, bar = SongPlaces.BarsAt(SongPlaces.From(song, SongPlaces.Origin(s.Block)), seconds);
            string at = $"{(int)(seconds / 60)}:{(seconds % 60).ToString("00.000", CultureInfo.InvariantCulture)}";
            return $"{what}\n\nWhen the block plays from order 0 this is at {at}, bar {bar.ToString("0.##", CultureInfo.InvariantCulture)} of the block.";
        }

        return what + "\n\nThe module never plays this row.";
    }

    private static string? TempoHelp(TrackerScore music)
    {
        if (music.Play?.Invoke() is not { } play) return null;
        double factor = (double)play.Options.TempoFactor.Numerator / play.Options.TempoFactor.Denominator;
        return $"The module begins at {play.FirstTempo} bpm here: {factor.ToString("0.####", CultureInfo.InvariantCulture)} times its own tempo.";
    }
}
