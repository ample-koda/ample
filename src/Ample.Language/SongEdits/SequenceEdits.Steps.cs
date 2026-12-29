using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The edits of the channel rack that work on more than one step or line at once: a drag over the steps of a row, a row filled every so many steps, a channel copied with its
/// steps, and a sound file put on the playlist. Each is one edit, so each is one step of Undo.
/// </summary>
public static partial class SequenceEdits
{
    private const string NoBar = "There is no such bar in the pattern.";
    private const string NoStep = "There is no such step in the bar.";
    private const string BadStep = "A step is . (off), x (a hit), X (an accent) or o (soft).";

    private static IEnumerable<KeyValuePair<string, SongEditRule>> StepRules =>
    [
        new("seq.row-paint", (text, op, _) => PaintRow(
            text, op.Text("pattern"), op.Text("channel"), [.. op.Objects("steps").Select(s => (s.Whole("bar"), s.Whole("step")))], op.Text("value"), op.WholeOrNull("sixteenths") ?? 16)),
        new("seq.row-fill", (text, op, _) => FillRow(text, op.Text("pattern"), op.Text("channel"), op.Whole("every"), op.WholeOrNull("sixteenths") ?? 16)),
        new("seq.channel-copy", (text, op, _) => CopyChannel(text, op.Text("channel"))),
        new("seq.sound-clip", (text, op, _) => SoundClip(text, op.Text("file"), op.Whole("at"), op.WholeOrNull("track") ?? 1, op.WholeOrNull("bars") ?? 1)),
    ];

    /// <summary>
    /// Draws one value on many steps of a drum row, the way a drag does. A step that sounds already keeps its strength when the drag turns steps on (<c>x</c>); every other value is
    /// written as it is. The bars that no step of the drag is in keep their text.
    /// </summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="cells">The steps: the bar of the pattern and the step in that bar, both from 0.</param>
    /// <param name="value">The step: <c>.</c>, <c>x</c>, <c>X</c> or <c>o</c>.</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The result.</returns>
    public static SongEditResult PaintRow(
        string text, string pattern, string channel, IReadOnlyList<(int Bar, int Step)> cells, string value, int sixteenths = 16) => Change(text, seq =>
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (StepOf(value) is not { } drawn) return BadStep;
        if (Steps(seq, pattern, channel, sixteenths, out string[] written) is { } problem) return problem;
        if (cells.Count == 0) return seq;
        Dictionary<int, char[]> played = [];
        bool changed = false;
        foreach ((int bar, int step) in cells)
        {
            if (bar < 0 || bar >= written.Length) return NoBar;
            if (!played.TryGetValue(bar, out char[]? steps)) played[bar] = steps = SequenceSteps.Played(written[bar], sixteenths).ToCharArray();
            if (step < 0 || step >= steps.Length) return NoStep;
            if (steps[step] == drawn || (drawn == 'x' && SequenceSteps.IsHit(steps[step]))) continue;
            steps[step] = drawn;
            changed = true;
        }

        return changed ? WithBars(seq, pattern, channel, written, played, sixteenths) : seq;
    });

    /// <summary>Sets how hard steps of a drum row sound. A step that is empty stays empty.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="cells">The steps: the bar of the pattern, the step in that bar, both from 0, and the strength 1 to 9.</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetStrengths(
        string text, string pattern, string channel, IReadOnlyList<(int Bar, int Step, int Strength)> cells, int sixteenths = 16) => Change(text, seq =>
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Any(c => c.Strength is < 1 or > 9)) return "The strength of a step is 1 to 9.";
        if (Steps(seq, pattern, channel, sixteenths, out string[] written) is { } problem) return problem;
        Dictionary<int, char[]> played = [];
        bool changed = false;
        foreach ((int bar, int step, int strength) in cells)
        {
            if (bar < 0 || bar >= written.Length) return NoBar;
            if (!played.TryGetValue(bar, out char[]? steps)) played[bar] = steps = SequenceSteps.Played(written[bar], sixteenths).ToCharArray();
            if (step < 0 || step >= steps.Length) return NoStep;
            char drawn = (char)('0' + strength);
            if (steps[step] == drawn || !SequenceSteps.IsHit(steps[step])) continue;
            steps[step] = drawn;
            changed = true;
        }

        return changed ? WithBars(seq, pattern, channel, written, played, sixteenths) : seq;
    });

    /// <summary>Fills the whole row of a drum channel in a pattern: a hit every so many steps, counted from the first step of the pattern. What was in the row goes.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="every">The steps from one hit to the next, 1 to 64.</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The result.</returns>
    public static SongEditResult FillRow(string text, string pattern, string channel, int every, int sixteenths = 16) => Change(text, seq =>
    {
        if (every is < 1 or > 64) return "A row is filled every 1 to 64 steps.";
        if (Steps(seq, pattern, channel, sixteenths, out string[] written) is { } problem) return problem;
        Dictionary<int, char[]> filled = [];
        for (int bar = 0; bar < written.Length; bar++)
        {
            filled[bar] = [.. Enumerable.Range(bar * sixteenths, sixteenths).Select(i => i % every == 0 ? 'x' : '.')];
        }

        return WithBars(seq, pattern, channel, written, filled, sixteenths);
    });

    /// <summary>Copies a channel with its settings and its rows in every pattern, its events too, under a name that is free. A row of a variation is copied as the variation has it.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The result; the copy is chosen.</returns>
    public static SongEditResult CopyChannel(string text, string channel) => Change(text, seq =>
    {
        if (seq.Channels.FirstOrDefault(c => c.Name == channel) is not { } source) return NoChannel;
        string name = Unique(channel + "-copy", seq.Channels.Select(c => c.Name), MaxName);
        SeqPattern Copied(SeqPattern p)
        {
            SeqPattern made = p;
            foreach (string end in new[] { string.Empty, EventRow })
            {
                if (p.Rows.TryGetValue(channel + end, out string? row) && row.Length > 0) made = Row(made, name + end, row);
            }

            return made;
        }

        return new(
            seq with { Channels = [.. seq.Channels, source with { Name = name, Notes = null }], Patterns = [.. seq.Patterns.Select(Copied)] },
            SongSelection.One("channel", name));
    });

    /// <summary>
    /// Puts a sound file on the playlist. A clip places a pattern, so the sound gets a channel and a pattern that starts it on its first step; a channel that plays the file already,
    /// and a pattern that does nothing but start it, are used again. A sound of one bar is a drum channel, a longer one a loop of its own length.
    /// </summary>
    /// <param name="text">The sequence.</param>
    /// <param name="file">The file, as a channel names it (a path in the project, or pack:...).</param>
    /// <param name="at">The first bar of the clip.</param>
    /// <param name="track">The track.</param>
    /// <param name="bars">How long the sound is, in whole bars.</param>
    /// <returns>The result; the clip is chosen.</returns>
    public static SongEditResult SoundClip(string text, string file, int at, int track = 1, int bars = 1) => Change(text, seq =>
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length == 0 || file.Any(char.IsControl)) return "A sound clip needs the path of its file.";
        if (!IsLength(bars)) return BadLength;
        if (PlaceProblem(at, bars, track) is { } problem) return problem;
        string stem = file[(file.LastIndexOfAny(['/', '\\', ':']) + 1)..];
        if (stem.LastIndexOf('.') is > 0 and var dot) stem = stem[..dot];
        bool loop = bars is > 1 and <= 64;   // a loop channel says its length in 1 to 64 bars; a longer sound is started once by its pattern
        SequenceFile next = seq;
        SeqChannel? channel = seq.Channels.FirstOrDefault(c => (c.Type == "drum" && c.Get("sample") == file) || (c.Type == "loop" && c.Get("file") == file));
        if (channel is null)
        {
            OrderedDictionary<string, string> settings = new(StringComparer.Ordinal) { [loop ? "file" : "sample"] = file };
            if (loop) settings["bars"] = bars.ToString(CultureInfo.InvariantCulture);
            channel = new SeqChannel(Unique(stem, seq.Channels.Select(c => c.Name), MaxName), loop ? "loop" : "drum", settings);
            next = next with { Channels = [.. next.Channels, channel] };
        }

        string name = channel.Name;
        SeqPattern? pattern = next.Patterns.FirstOrDefault(p => p.Bars == bars && p.From.Length == 0 && p.Rows.Count == 1
            && p.Rows.TryGetValue(name, out string? row) && (channel.Type == "loop" || Starts(row, bars)));
        if (pattern is null)
        {
            string free = Unique(stem, next.Patterns.Select(p => p.Name), MaxName);
            string first = "x" + new string('.', 15);
            string own = bars == 1 || channel.Type == "loop" ? first : string.Join('|', Enumerable.Range(0, bars).Select(b => b == 0 ? first : new string('.', 16)));
            pattern = new SeqPattern(free, bars, string.Empty, new OrderedDictionary<string, string>(StringComparer.Ordinal) { [name] = own });
            next = next with { Patterns = [.. next.Patterns, pattern] };
        }

        return new Changed(next with { Clips = [.. next.Clips, new SeqClip(pattern.Name, track, at, bars)] }, SongSelection.At("clip", next.Clips.Count));
    });

    /// <summary>The step a text means, or null when it is none of <see cref="SequenceSteps.Cycle"/>.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The step.</returns>
    internal static char? StepOf(string? value) => value is { Length: 1 } && SequenceSteps.Cycle.Contains(value[0], StringComparison.Ordinal) ? value[0] : null;

    // a row that starts its sound once, on the first step
    private static bool Starts(string row, int bars)
    {
        string plain = string.Concat(SequenceSteps.BarsOfRow(row, bars));
        return plain[0] == 'x' && (row.Contains('|', StringComparison.Ordinal) || bars == 1) && plain.Skip(1).All(c => !SequenceSteps.IsHit(c));
    }

    // the bars of a drum row as they are written, or why the row cannot be edited as steps
    private static string? Steps(SequenceFile seq, string pattern, string channel, int sixteenths, out string[] written)
    {
        written = [];
        if (Find(seq, pattern) is not { } p) return NoPattern;
        if (sixteenths is < 1 or > MaxSixteenths) return $"A bar has 1 to {MaxSixteenths} steps.";
        if (seq.Channels.FirstOrDefault(c => c.Name == channel) is not { } own) return NoChannel;
        if (own.Type != "drum") return $"{channel} plays {(own.Type == "loop" ? "a loop" : "notes")}, not steps.";
        written = SequenceSteps.Written(seq.RowsOf(p).GetValueOrDefault(channel), p.Bars);
        return null;
    }

    // the row with some of its bars written out as steps; bars that are all the same are written as one, it repeats
    private static Changed WithBars(SequenceFile seq, string pattern, string channel, string[] written, Dictionary<int, char[]> changed, int sixteenths)
    {
        string[] rows = [.. written.Select((g, i) => changed.TryGetValue(i, out char[]? steps) ? new string(steps) : g.Length > 0 ? g : new string('.', sixteenths))];
        return WithRow(seq, pattern, channel, rows.All(r => r == rows[0]) ? rows[0] : string.Join('|', rows));
    }
}
