using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;

namespace Ample.Language;

/// <summary>
/// The edits of the text of a sequence (an <c>.ampleseq</c> file, or the sequence kept in a song; read by <see cref="SequenceFile"/>): the channels and the rows of the patterns here,
/// the patterns in SequenceEdits.Patterns.cs, the playlist in SequenceEdits.Timeline.cs. An edit writes only the lines it changes (<see cref="SequenceText"/>); only <see cref="Tidy"/>
/// writes the whole text in its canonical form (<see cref="SequenceFile.Format"/>). An edit whose text could not be read again is refused.
/// </summary>
public static partial class SequenceEdits
{
    /// <summary>The most bars, and the last bar a clip may start at.</summary>
    public const int MaxBar = 99_999;

    /// <summary>The highest track of a clip.</summary>
    public const int MaxTrack = 999;

    /// <summary>The longest name of a channel or a pattern.</summary>
    public const int MaxName = 60;

    // a bar of a song has far fewer sixteenths; the limit keeps a row of 999 bars small
    private const int MaxSixteenths = 1024;

    private const string BadName = "That name is taken or not allowed: a name has 1 to 60 letters, digits, - and _.";
    private const string BadColor = "A colour is # and six hexadecimal digits (#4a90d9), or empty.";
    private const string EventRow = ".events";   // the row of the events of a channel: kick.events
    private const string LongName = "A name has at most 60 characters.";
    private const string NoChannel = "There is no such channel.";

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("seq.tidy", (text, _, _) => Tidy(text)),
        new("seq.put-back", (text, op, _) => PutBack(text, op.Text("before"))),
        new("seq.step", (text, op, _) => ToggleStep(
            text, op.Text("pattern"), op.Text("channel"), op.Whole("bar"), op.Whole("step"), op.WholeOrNull("sixteenths") ?? 16, op.TextOrNull("value"))),
        new("seq.row", (text, op, _) => SetRow(text, op.Text("pattern"), op.Text("channel"), op.TextOrNull("row"))),
        new("seq.channel-add", (text, op, _) => AddChannel(text, op.TextOrNull("name"), op.Text("kind"), SettingsOf(op), op.Has("fromFile") && op.Flag("fromFile"))),
        new("seq.channel-remove", (text, op, _) => RemoveChannel(text, op.Text("channel"))),
        new("seq.channel-rename", (text, op, _) => RenameChannel(text, op.Text("channel"), op.Text("to"))),
        new("seq.channel-set", (text, op, _) => SetChannel(text, op.Text("channel"), SettingsOf(op), op.TextOrNull("kind"))),
        .. StepRules,
        .. PatternRules,
        .. TimelineRules,
    ];

    /// <summary>Whether a text is a valid name of a channel or a pattern.</summary>
    /// <param name="name">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsName(string? name) => name is { Length: >= 1 and <= MaxName } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>A name that is not taken yet: the base made safe (letters, digits, - and _), with -2, -3 ... when it is. It is never cut, so it can be longer than a name may be.</summary>
    /// <param name="baseName">The wished name.</param>
    /// <param name="taken">The names in use.</param>
    /// <returns>The name.</returns>
    public static string UniqueName(string? baseName, IEnumerable<string> taken) => Unique(baseName, taken, int.MaxValue);

    // the name of a file can be any length, so a name made from it is cut to what a name may be (the number it gets included); a name that a person typed never is
    private static string Unique(string? baseName, IEnumerable<string> taken, int longest)
    {
        string clean = UnsafeName().Replace(baseName ?? string.Empty, "-").Trim('-');
        if (clean.Length == 0) clean = "item";
        HashSet<string> used = new(taken, StringComparer.Ordinal);
        for (int i = 1; ; i++)
        {
            string number = i == 1 ? string.Empty : "-" + i.ToString(CultureInfo.InvariantCulture);
            string next = (clean.Length + number.Length > longest ? clean[..(longest - number.Length)] : clean) + number;
            if (!used.Contains(next)) return next;
        }
    }

    /// <summary>The text in its canonical form.</summary>
    /// <param name="text">The sequence.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Tidy(string text) => Change(text, seq => new(seq with { }), tidy: true);

    /// <summary>
    /// Puts back what a new text of a sequence took away from the one before it: the channels and the patterns that are gone, and the rows that were filled and are empty now. The playlist
    /// stays as the new text has it.
    /// </summary>
    /// <param name="text">The new sequence.</param>
    /// <param name="before">The sequence before it.</param>
    /// <returns>The result.</returns>
    public static SongEditResult PutBack(string text, string before) => Change(text, seq =>
    {
        SequenceFile old = SequenceFile.Parse(before);
        SeqPattern Filled(SeqPattern p)
        {
            if (old.Patterns.FirstOrDefault(x => x.Name == p.Name) is not { } was) return p;
            OrderedDictionary<string, string> rows = new(p.Rows, StringComparer.Ordinal);
            OrderedDictionary<string, IReadOnlyList<string>> notes = NotesOf(p);
            foreach ((string channel, string row) in was.Rows)
            {
                if (row.Length == 0 || rows.GetValueOrDefault(channel, string.Empty).Length > 0) continue;
                rows[channel] = row;
                if (was.RowNotes?.GetValueOrDefault(channel) is { } above) notes[channel] = above;
            }

            return p with { Rows = rows, RowNotes = notes.Count > 0 ? notes : null };
        }

        return new(seq with
        {
            Channels = [.. seq.Channels, .. old.Channels.Where(c => seq.Channels.All(x => x.Name != c.Name))],
            Patterns = [.. seq.Patterns.Select(Filled), .. old.Patterns.Where(p => seq.Patterns.All(x => x.Name != p.Name))],
        });
    });

    /// <summary>
    /// Clicks a step of a drum row: only the clicked bar is written out as its steps, every other bar keeps its text (a triplet row stays a triplet row). An inherited row of a
    /// variation is the start of the variation's own row. A row whose bars are all the same is written as one bar: it repeats.
    /// </summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="bar">The bar of the pattern (0-based).</param>
    /// <param name="step">The step in that bar (0-based).</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <param name="value">What the step becomes (<c>.</c>, <c>x</c>, <c>X</c> or <c>o</c>), or null for the next one of the cycle.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ToggleStep(
        string text, string pattern, string channel, int bar, int step, int sixteenths = 16, string? value = null) => Change(text, seq =>
    {
        if (value is not null && StepOf(value) is null) return BadStep;
        if (seq.Patterns.FirstOrDefault(x => x.Name == pattern) is not { } p) return NoPattern;
        if (sixteenths is < 1 or > MaxSixteenths) return $"A bar has 1 to {MaxSixteenths} steps.";
        if (bar < 0 || bar >= p.Bars) return NoBar;
        string[] written = SequenceSteps.Written(seq.RowsOf(p).GetValueOrDefault(channel), p.Bars);
        char[] steps = SequenceSteps.Played(written[bar], sixteenths).ToCharArray();
        if (step < 0 || step >= steps.Length) return NoStep;
        int at = SequenceSteps.Cycle.IndexOf(steps[step], StringComparison.Ordinal);
        char next = StepOf(value) ?? (at < 0 ? '.' : SequenceSteps.Cycle[(at + 1) % SequenceSteps.Cycle.Length]);
        if (value is not null && next == steps[step]) return seq;
        steps[step] = next;
        return WithBars(seq, pattern, channel, written, new Dictionary<int, char[]> { [bar] = steps }, sixteenths);
    });

    /// <summary>Sets the row of a channel in a pattern; an empty text removes it. A row is one line: a line break in it becomes a space.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="row">The text of the row, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetRow(string text, string pattern, string channel, string? row) => Change(text, seq => WithRow(seq, pattern, channel, row));

    /// <summary>Adds a channel of a type with a name that is free; its steps and notes come later.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="name">The wished name (null or blank: the type).</param>
    /// <param name="type">The type (<see cref="SequenceFile.Types"/>).</param>
    /// <param name="settings">Its settings, or null for none.</param>
    /// <param name="fromFile">Whether the name is the one of a file: it is cut when it is too long, a typed one is refused.</param>
    /// <returns>The result; the new channel is chosen.</returns>
    public static SongEditResult AddChannel(
        string text, string? name, string type, IReadOnlyList<(string Key, string? Value)>? settings = null, bool fromFile = false) => Change(text, seq =>
    {
        if (!SequenceFile.Types.Contains(type)) return NoType(type);
        string unique = Unique(string.IsNullOrWhiteSpace(name) ? type : name, seq.Channels.Select(c => c.Name), fromFile ? MaxName : int.MaxValue);
        if (unique.Length > MaxName) return LongName;
        if (SettingProblem(settings ?? []) is { } problem) return problem;
        SeqChannel added = With(new SeqChannel(unique, type, new OrderedDictionary<string, string>(StringComparer.Ordinal)), settings ?? []);
        return new(seq with { Channels = [.. seq.Channels, added] }, SongSelection.One("channel", unique));
    });

    /// <summary>Removes a channel and its rows in every pattern, the row of its events (<c>name.events</c>) too.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RemoveChannel(string text, string channel) => Change(text, seq => seq.Channels.All(c => c.Name != channel)
        ? NoChannel
        : new Changed(
            seq with { Channels = [.. seq.Channels.Where(c => c.Name != channel)], Patterns = [.. seq.Patterns.Select(p => Row(Row(p, channel, null), channel + EventRow, null))] },
            SongSelection.None("channel")));

    /// <summary>Moves a channel to another place in the list of channels.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="to">The place (0-based, kept inside the list).</param>
    /// <returns>The result; the channel is chosen.</returns>
    public static SongEditResult MoveChannel(string text, string channel, int to) => Change(text, seq =>
    {
        List<SeqChannel> order = [.. seq.Channels];
        int from = order.FindIndex(c => c.Name == channel), place = Math.Clamp(to, 0, Math.Max(0, order.Count - 1));
        if (from < 0) return NoChannel;
        if (from == place) return seq;
        SeqChannel moved = order[from];
        order.RemoveAt(from);
        order.Insert(place, moved);
        return new Changed(seq with { Channels = order }, SongSelection.One("channel", channel));
    });

    /// <summary>Renames a channel and its rows in every pattern, the row of its events (<c>name.events</c>) too.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="channel">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The result; the channel is chosen.</returns>
    public static SongEditResult RenameChannel(string text, string channel, string to) => Change(text, seq =>
    {
        if (seq.Channels.All(c => c.Name != channel)) return NoChannel;
        if (!IsName(to) || seq.Channels.Any(c => c.Name == to)) return BadName;
        OrderedDictionary<string, T> Renamed<T>(IEnumerable<KeyValuePair<string, T>> rows)
        {
            OrderedDictionary<string, T> renamed = new(StringComparer.Ordinal);
            foreach ((string key, T value) in rows) renamed[key == channel || key == channel + EventRow ? to + key[channel.Length..] : key] = value;
            return renamed;
        }

        return new(
            seq with
            {
                Channels = [.. seq.Channels.Select(c => c.Name == channel ? c with { Name = to } : c)],
                Patterns = [.. seq.Patterns.Select(p => p with { Rows = Renamed(p.Rows), RowNotes = p.RowNotes is null ? null : Renamed(p.RowNotes) })],
            },
            SongSelection.One("channel", to));
    });

    /// <summary>Changes settings of a channel (an empty value takes the setting away, a new one comes last) and, when it is given, its type.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="settings">The settings that change.</param>
    /// <param name="type">The new type, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetChannel(string text, string channel, IReadOnlyList<(string Key, string? Value)> settings, string? type = null) => Change(text, seq =>
        seq.Channels.All(c => c.Name != channel) ? NoChannel
        : type is not null && !SequenceFile.Types.Contains(type) ? NoType(type)
        : SettingProblem(settings) is { } problem ? problem
        : new Changed(seq with { Channels = [.. seq.Channels.Select(c => c.Name != channel ? c : With(c with { Type = type ?? c.Type }, settings))] }));

    // what an edit gives: the sequence after it and what is chosen, or why it was refused
    private readonly record struct Changed(SequenceFile? Seq, SongSelection? Selection = null, string? Error = null)
    {
        public static implicit operator Changed(string error) => new(null, null, error);

        public static implicit operator Changed(SequenceFile seq) => new(seq);
    }

    /// <summary>The numbers a setting of a channel takes, or null when the setting is a text.</summary>
    /// <param name="key">The setting (vol, pan, bars ...).</param>
    /// <returns>The lowest and the highest number, and whether it is a whole one.</returns>
    public static (int Min, int Max, bool Whole)? RangeOf(string key) => key switch
    {
        "vol" => (-60, 12, false),
        "pan" => (-32, 32, false),
        "stagger" => (0, 80, false),
        "swing" => (0, 60, false),
        "bars" => (1, 64, true),
        "shift" => (-48, 48, true),
        "program" or "bank" => (0, 127, true),
        _ => null,
    };

    /// <summary>The whole number that a person typed (spaces around it are fine), or null when it is none; whether it is in range is asked of the edit.</summary>
    /// <param name="typed">What was typed.</param>
    /// <returns>The number, or null.</returns>
    public static int? WholeOf(string? typed)
    {
        string t = (typed ?? string.Empty).Trim();
        return t.Length <= 10 && int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : null;
    }

    // whether a text is a colour of a channel, a pattern or a section; empty takes the colour away
    private static bool IsColor(string? color) => string.IsNullOrEmpty(color) || (color.Length == 7 && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit));

    /// <summary>Why a value cannot be a setting of a channel: a number that was typed is taken as it is or refused, never moved to the nearest one that can.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The reason, or null.</returns>
    public static string? SettingProblem(IEnumerable<(string Key, string? Value)> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach ((string key, string? value) in settings)
        {
            if (key == "color" && !IsColor(value)) return BadColor;
            if (string.IsNullOrEmpty(value) || RangeOf(key) is not { } range) continue;
            bool number = double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n);
            if (!number || !(n >= range.Min && n <= range.Max) || (range.Whole && WholeOf(value) is null))
            {
                return string.Create(CultureInfo.InvariantCulture, $"{key} takes a {(range.Whole ? "whole number" : "number")} from {range.Min} to {range.Max}, not \"{value}\".");
            }
        }

        return null;
    }

    // reads the text, makes the edit and writes the lines that changed (or, tidy, the whole text in its canonical form);
    // a text that does not say the same when it is read again (a quote in a name, a bar past the last one) is refused
    private static SongEditResult Change(string text, Func<SequenceFile, Changed> edit, bool tidy = false) => SongLineEnds.Keep(text, plain =>
    {
        try
        {
            List<(int, SeqLineKind, string)> read = [];
            SequenceFile seq = SequenceFile.Parse(plain, read);
            Changed made = edit(seq);
            if (made.Error is not null) return SongEditResult.Refuse(made.Error);
            if (ReferenceEquals(made.Seq, seq)) return SongEditResult.Of(plain, made.Selection);
            string written = tidy ? made.Seq!.Format() : SequenceText.Write(plain, seq, read, made.Seq!);
            return Says(SequenceFile.Parse(written)) == Says(made.Seq!)
                ? SongEditResult.Of(written, made.Selection)
                : SongEditResult.Refuse("That cannot be written in a sequence.");
        }
        catch (AmpleException ex)
        {
            return SongEditResult.Refuse(ex.Message);
        }
    });

    // what a sequence says: without its comments, and the rows of a pattern in any order
    private static string Says(SequenceFile seq)
    {
        static SeqPattern Sorted(SeqPattern p) => p with { Rows = new SortedDictionary<string, string>(p.Rows.ToDictionary(), StringComparer.Ordinal) };
        string text = (seq with { Patterns = [.. seq.Patterns.Select(Sorted)] }).Format();
        return string.Join('\n', text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));
    }

    private static string NoType(string type) => $"There is no channel type '{type}': the types are {string.Join(", ", SequenceFile.Types)}.";

    private static Changed WithRow(SequenceFile seq, string pattern, string channel, string? row)
    {
        if (seq.Patterns.All(p => p.Name != pattern)) return NoPattern;
        if (channel.Length == 0 || channel[0] == '#' || channel.Any(char.IsWhiteSpace)) return "A row needs the name of its channel.";
        string line = (row ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return seq with { Patterns = [.. seq.Patterns.Select(p => p.Name == pattern ? Row(p, channel, line) : p)] };
    }

    // a pattern with a row set, or taken out with its comments (null or empty)
    private static SeqPattern Row(SeqPattern p, string channel, string? row)
    {
        OrderedDictionary<string, string> rows = new(p.Rows, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(row))
        {
            rows[channel] = row;
            return p with { Rows = rows };
        }

        OrderedDictionary<string, IReadOnlyList<string>> notes = NotesOf(p);
        rows.Remove(channel);
        notes.Remove(channel);
        return p with { Rows = rows, RowNotes = notes.Count > 0 ? notes : null };
    }

    private static OrderedDictionary<string, IReadOnlyList<string>> NotesOf(SeqPattern p) => new(p.RowNotes ?? new Dictionary<string, IReadOnlyList<string>>(), StringComparer.Ordinal);

    private static SeqChannel With(SeqChannel channel, IReadOnlyList<(string Key, string? Value)> settings)
    {
        OrderedDictionary<string, string> all = new(channel.Settings, StringComparer.Ordinal);
        foreach ((string key, string? value) in settings)
        {
            if (string.IsNullOrEmpty(value)) all.Remove(key);
            else all[key] = value;
        }

        return channel with { Settings = all };
    }

    // the settings of an edit: { "vol": "-3", "mute": null }
    private static List<(string Key, string? Value)> SettingsOf(SongEditOp op)
    {
        if (op.ObjectOrNull("settings") is not { } settings) return [];
        List<(string Key, string? Value)> read = [];
        foreach (JsonProperty p in settings.Json.EnumerateObject())
        {
            if (read.Count == 100) throw new SongEditFieldException("settings", "an object of at most 100 settings");
            read.Add((p.Name, settings.TextOrNull(p.Name)));
        }

        return read;
    }

    [GeneratedRegex("[^A-Za-z0-9_-]+", RegexOptions.NonBacktracking)]
    private static partial Regex UnsafeName();
}
