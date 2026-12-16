using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The edits of the sequencer workspace (plan/native-studio-gaps.md I1) on a <see cref="SequenceFile"/>: the native twin of the edit functions of web/lib/seq-model.mjs.
/// Every edit returns a new sequence and leaves its argument alone; the workspace writes the result with <see cref="SequenceFile.Format"/>, so the text stays the source.
/// </summary>
public static partial class SequenceEdits
{
    /// <summary>The cycle of a drum step on a click: off, hit, accent, open.</summary>
    public const string DrumCycle = ".xXo";

    /// <summary>The channel types a person can add from the rack (the types the engine reads).</summary>
    public static IReadOnlyList<string> Types => SequenceFile.Types;

    /// <summary>The number of sixteenths in a bar of a meter given as quarter beats per bar (16 in 4/4, 12 in 3/4 and 6/8).</summary>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The sixteenths, at least 1.</returns>
    public static int StepsPerBar(double beatsPerBar) => Math.Max(1, (int)Math.Round(beatsPerBar * 4));

    /// <summary>A name that is not taken yet: the base made safe (letters, digits, - and _), with -2, -3 ... when it is.</summary>
    /// <param name="baseName">The wished name.</param>
    /// <param name="taken">The names in use.</param>
    /// <returns>The name.</returns>
    public static string UniqueName(string? baseName, IEnumerable<string> taken)
    {
        string clean;
        try { clean = UnsafeName().Replace(baseName ?? string.Empty, "-").Trim('-'); }
        catch (RegexMatchTimeoutException) { clean = string.Empty; }   // not made safe in time: the name is not used at all
        if (clean.Length == 0) clean = "item";
        if (clean.Length > 50) clean = clean[..50];
        HashSet<string> used = new(taken, StringComparer.Ordinal);
        if (!used.Contains(clean)) return clean;
        for (int i = 2; ; i++)
        {
            string next = clean + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(next)) return next;
        }
    }

    /// <summary>Whether a text is a valid name of a channel or a pattern.</summary>
    /// <param name="name">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsName(string? name) => name is { Length: >= 1 and <= 60 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The steps of a drum row, one string per bar, each as long as the engine plays it; a missing bar repeats from the first one (as the engine reads them).</summary>
    /// <param name="row">The text of the row (bars split by |).</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The bars.</returns>
    public static IReadOnlyList<string> BarsOfRow(string? row, int bars, int sixteenths = 16)
    {
        IReadOnlyList<string> written = WrittenBars(row, bars);
        return [.. written.Select(g => StepsOf(g, sixteenths))];
    }

    /// <summary>How many steps the engine plays for a bar as written: 12, 24 or 32 characters are that many (triplets, thirty-seconds), any other bar has the steps of the meter.</summary>
    /// <param name="written">The bar as written.</param>
    /// <param name="sixteenths">The sixteenths of a bar.</param>
    /// <returns>The steps.</returns>
    public static int StepsOfBar(string written, int sixteenths = 16) => written?.Length is 12 or 24 or 32 ? written.Length : Math.Max(1, sixteenths);

    /// <summary>Whether a step character sounds (anything but a dot, a dash or a space).</summary>
    /// <param name="c">The character.</param>
    /// <returns>True when it is a hit.</returns>
    public static bool IsHit(char c) => c is not ('.' or '-' or ' ');

    /// <summary>
    /// Clicks a step of a drum row: only the clicked bar is written out as its steps, every other bar keeps its text (a triplet row stays a triplet row). An inherited row of a
    /// variation is the start of the variation's own row.
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="bar">The bar of the pattern (0-based).</param>
    /// <param name="step">The step in that bar (0-based).</param>
    /// <param name="sixteenths">The sixteenths of a bar of the song.</param>
    /// <returns>The new sequence, or the same one when the step is not there.</returns>
    public static SequenceFile ToggleStep(SequenceFile seq, string pattern, string channel, int bar, int step, int sixteenths = 16)
    {
        ArgumentNullException.ThrowIfNull(seq);
        SeqPattern? p = seq.Patterns.FirstOrDefault(x => x.Name == pattern);
        if (p is null || bar < 0 || bar >= p.Bars) return seq;
        IReadOnlyList<string> written = WrittenBars(seq.RowsOf(p).GetValueOrDefault(channel), p.Bars);
        string[] rows = [.. written.Select(g => g.Length > 0 ? g : new string('.', Math.Max(1, sixteenths)))];
        char[] chars = StepsOf(written[bar], sixteenths).ToCharArray();
        if (step < 0 || step >= chars.Length) return seq;
        int at = DrumCycle.IndexOf(chars[step], StringComparison.Ordinal);
        chars[step] = at < 0 ? '.' : DrumCycle[(at + 1) % DrumCycle.Length];
        rows[bar] = new string(chars);
        return SetRow(seq, pattern, channel, Compact(rows));
    }

    /// <summary>Sets the row of a channel in a pattern; an empty text removes it.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="text">The text of the row.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile SetRow(SequenceFile seq, string pattern, string channel, string? text)
    {
        ArgumentNullException.ThrowIfNull(seq);
        string row = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return With(seq, patterns: [.. seq.Patterns.Select(p =>
        {
            if (p.Name != pattern) return p;
            Dictionary<string, string> rows = new(p.Rows, StringComparer.Ordinal);
            Dictionary<string, IReadOnlyList<string>>? notes = p.RowNotes is null ? null : new(p.RowNotes, StringComparer.Ordinal);
            if (row.Length == 0)
            {
                rows.Remove(channel);
                notes?.Remove(channel);
            }
            else
            {
                rows[channel] = row;
            }

            return p with { Rows = rows, RowNotes = notes is { Count: > 0 } ? notes : null };
        })]);
    }

    /// <summary>Adds a channel of a type with a unique name; a drum channel gets an empty row in no pattern (its steps are clicked in).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The wished name.</param>
    /// <param name="type">The type.</param>
    /// <returns>The new sequence and the name it got.</returns>
    public static (SequenceFile Seq, string Name) AddChannel(SequenceFile seq, string? name, string type)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (!SequenceFile.Types.Contains(type)) throw new ArgumentException("Unknown channel type: " + type, nameof(type));
        string unique = UniqueName(string.IsNullOrWhiteSpace(name) ? type : name, seq.Channels.Select(c => c.Name));
        Dictionary<string, string> settings = new(StringComparer.Ordinal);
        return (With(seq, channels: [.. seq.Channels, new SeqChannel(unique, type, settings)]), unique);
    }

    /// <summary>Removes a channel and its rows in every pattern.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The channel.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile RemoveChannel(SequenceFile seq, string name)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return With(
            seq,
            channels: [.. seq.Channels.Where(c => c.Name != name)],
            patterns: [.. seq.Patterns.Select(p =>
            {
                if (!p.Rows.ContainsKey(name)) return p;
                Dictionary<string, string> rows = new(p.Rows.Where(r => r.Key != name), StringComparer.Ordinal);
                Dictionary<string, IReadOnlyList<string>>? notes = p.RowNotes is null ? null : new(p.RowNotes.Where(r => r.Key != name), StringComparer.Ordinal);
                return p with { Rows = rows, RowNotes = notes is { Count: > 0 } ? notes : null };
            })]);
    }

    /// <summary>Renames a channel and its rows; null when the new name is not valid or taken.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new sequence, or null.</returns>
    public static SequenceFile? RenameChannel(SequenceFile seq, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (!IsName(to) || seq.Channels.Any(c => c.Name == to) || seq.Channels.All(c => c.Name != from)) return null;
        return With(
            seq,
            channels: [.. seq.Channels.Select(c => c.Name == from ? c with { Name = to } : c)],
            patterns: [.. seq.Patterns.Select(p => p with
            {
                Rows = new Dictionary<string, string>(p.Rows.Select(r => new KeyValuePair<string, string>(r.Key == from ? to : r.Key, r.Value)), StringComparer.Ordinal),
                RowNotes = p.RowNotes is null ? null
                    : new Dictionary<string, IReadOnlyList<string>>(
                        p.RowNotes.Select(r => new KeyValuePair<string, IReadOnlyList<string>>(r.Key == from ? to : r.Key, r.Value)), StringComparer.Ordinal),
            })]);
    }

    /// <summary>Sets (or with an empty value clears) one setting of a channel, keeping the order of the others.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The channel.</param>
    /// <param name="key">The setting.</param>
    /// <param name="value">The value, or empty to remove it.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile SetChannel(SequenceFile seq, string name, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return With(seq, channels: [.. seq.Channels.Select(c =>
        {
            if (c.Name != name) return c;
            Dictionary<string, string> settings = new(c.Settings, StringComparer.Ordinal);
            if (string.IsNullOrEmpty(value)) settings.Remove(key);
            else settings[key] = value;
            return c with { Settings = settings };
        })]);
    }

    /// <summary>Whether a channel is muted (<c>mute=1</c>, <c>mute=true</c> or <c>mute=on</c>).</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True when it is.</returns>
    public static bool IsMuted(SeqChannel channel) => channel?.Get("mute") is "1" or "true" or "on" or "yes";

    /// <summary>Adds an empty pattern with a unique name.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The wished name.</param>
    /// <param name="bars">The bars (1 to 999).</param>
    /// <returns>The new sequence and the name it got.</returns>
    public static (SequenceFile Seq, string Name) AddPattern(SequenceFile seq, string? name, int bars = 1)
    {
        ArgumentNullException.ThrowIfNull(seq);
        string unique = UniqueName(string.IsNullOrWhiteSpace(name) ? "pattern" : name, seq.Patterns.Select(p => p.Name));
        SeqPattern added = new(unique, Math.Clamp(bars, 1, 999), string.Empty, new Dictionary<string, string>(StringComparer.Ordinal));
        return (With(seq, patterns: [.. seq.Patterns, added]), unique);
    }

    /// <summary>Copies a pattern under a new name (its comments stay with the original).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="from">The pattern.</param>
    /// <returns>The new sequence and the name of the copy.</returns>
    public static (SequenceFile Seq, string Name) DuplicatePattern(SequenceFile seq, string from)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == from) is not { } source) return (seq, from);
        string unique = UniqueName(from + "-copy", seq.Patterns.Select(p => p.Name));
        SeqPattern copy = source with { Name = unique, Rows = new Dictionary<string, string>(source.Rows, StringComparer.Ordinal), Notes = null, RowNotes = null };
        return (With(seq, patterns: [.. seq.Patterns, copy]), unique);
    }

    /// <summary>Renames a pattern, the variations made from it and its clips; null when the name is not valid or taken.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    /// <returns>The new sequence, or null.</returns>
    public static SequenceFile? RenamePattern(SequenceFile seq, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (!IsName(to) || seq.Patterns.Any(p => p.Name == to) || seq.Patterns.All(p => p.Name != from)) return null;
        return With(
            seq,
            patterns: [.. seq.Patterns.Select(p => p with { Name = p.Name == from ? to : p.Name, From = p.From == from ? to : p.From })],
            clips: [.. seq.Clips.Select(c => c.Pattern == from ? c with { Pattern = to } : c)]);
    }

    /// <summary>The names that go with a pattern: the pattern and the variations made from it (a variation cannot outlive its base).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The pattern.</param>
    /// <returns>The names.</returns>
    public static IReadOnlySet<string> PatternFamily(SequenceFile seq, string name)
    {
        ArgumentNullException.ThrowIfNull(seq);
        HashSet<string> gone = new(StringComparer.Ordinal) { name };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (SeqPattern p in seq.Patterns)
            {
                if (p.From.Length > 0 && gone.Contains(p.From) && gone.Add(p.Name)) grew = true;
            }
        }

        return gone;
    }

    /// <summary>Deletes a pattern with its variations and their clips.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The pattern.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile DeletePattern(SequenceFile seq, string name)
    {
        IReadOnlySet<string> gone = PatternFamily(seq, name);
        return With(seq, patterns: [.. seq.Patterns.Where(p => !gone.Contains(p.Name))], clips: [.. seq.Clips.Where(c => !gone.Contains(c.Pattern))]);
    }

    /// <summary>Sets the length of a pattern in bars (1 to 999).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="name">The pattern.</param>
    /// <param name="bars">The bars.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile SetPatternBars(SequenceFile seq, string name, int bars)
    {
        ArgumentNullException.ThrowIfNull(seq);
        return With(seq, patterns: [.. seq.Patterns.Select(p => p.Name == name ? p with { Bars = Math.Clamp(bars, 1, 999) } : p)]);
    }

    /// <summary>Places a pattern on the playlist (its own length when no length is given).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="at">The first bar (1 and up).</param>
    /// <param name="track">The track (1 and up).</param>
    /// <param name="bars">The length, or null for the pattern's.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile AddClip(SequenceFile seq, string pattern, int at, int track = 1, int? bars = null)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p) return seq;
        SeqClip clip = new(pattern, Math.Clamp(track, 1, 999), Math.Clamp(at, 1, 99999), Math.Clamp(bars ?? p.Bars, 1, 99999));
        return With(seq, clips: [.. seq.Clips, clip]);
    }

    /// <summary>Moves or resizes a clip of the playlist (values are kept inside what the file allows).</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="track">The track.</param>
    /// <param name="bars">The length.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile UpdateClip(SequenceFile seq, int index, int at, int track, int bars)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (index < 0 || index >= seq.Clips.Count) return seq;
        SeqClip[] clips = [.. seq.Clips];
        clips[index] = clips[index] with { At = Math.Clamp(at, 1, 99999), Track = Math.Clamp(track, 1, 999), Bars = Math.Clamp(bars, 1, 99999) };
        return With(seq, clips: clips);
    }

    /// <summary>Removes a clip of the playlist.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <returns>The new sequence.</returns>
    public static SequenceFile RemoveClip(SequenceFile seq, int index)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (index < 0 || index >= seq.Clips.Count) return seq;
        return With(seq, clips: [.. seq.Clips.Where((_, i) => i != index)]);
    }

    /// <summary>The bars the playlist covers (the end of the last clip), at least 1.</summary>
    /// <param name="seq">The sequence.</param>
    /// <returns>The bars.</returns>
    public static int SongBars(SequenceFile seq) => Math.Max(1, seq?.Clips.Select(c => c.At + c.Bars - 1).DefaultIfEmpty(0).Max() ?? 0);

    /// <summary>The playlist tracks to show: the highest track in use, at least <paramref name="min"/>.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="min">The fewest tracks.</param>
    /// <returns>The count.</returns>
    public static int TrackCount(SequenceFile seq, int min = 4) => Math.Max(min, seq?.Clips.Select(c => c.Track).DefaultIfEmpty(0).Max() ?? 0);

    /// <summary>
    /// What plays at a point of the playlist (a song bar, 1-based with a fraction): the first clip that covers it and the bar of its pattern (0-based with the fraction),
    /// or null where nothing plays. The loop of the playlist is applied first (the range repeats).
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="bar">The bar of the song, from 1.</param>
    /// <returns>The clip index, its pattern and the position in the pattern, or null.</returns>
    public static (int Clip, string Pattern, double PatternBar)? PlayingAt(SequenceFile seq, double bar)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (bar < 1) return null;
        int whole = (int)Math.Floor(bar);
        double source = seq.SourceBar(whole) + (bar - whole);
        for (int i = 0; i < seq.Clips.Count; i++)
        {
            SeqClip c = seq.Clips[i];
            if (source < c.At || source >= c.At + c.Bars) continue;
            if (seq.Patterns.FirstOrDefault(p => p.Name == c.Pattern) is not { } p) continue;
            double into = source - c.At;
            return (i, p.Name, into % p.Bars);
        }

        return null;
    }

    /// <summary>The bars that "play the pattern" repeats: the first place of the pattern on the playlist, or null when it is not placed.</summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The first bar and the length, or null.</returns>
    public static (int At, int Bars)? PatternRange(SequenceFile seq, string? pattern)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p) return null;
        SeqClip? first = seq.Clips.Where(c => c.Pattern == p.Name).OrderBy(c => c.At).FirstOrDefault();
        return first is null ? null : (first.At, Math.Min(first.Bars, p.Bars));
    }

    /// <summary>
    /// The sequence that plays one pattern alone (twin of <c>isolatePattern</c> in web/lib/seq-model.mjs, issue 238): its only clip is that pattern at bar 1 on
    /// track 1, without a loop range; the pattern needs no place on the playlist. Null when there is no such pattern.
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The sequence, or null.</returns>
    public static SequenceFile? IsolatePattern(SequenceFile seq, string? pattern)
    {
        ArgumentNullException.ThrowIfNull(seq);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p) return null;
        return new SequenceFile
        {
            Channels = seq.Channels,
            Patterns = seq.Patterns,
            Clips = [new SeqClip(p.Name, 1, 1, p.Bars)],
            Sections = seq.Sections,
            Markers = seq.Markers,
            Loop = null,
            Intro = seq.Intro,
            PlaylistNotes = seq.PlaylistNotes,
            Footer = seq.Footer,
        };
    }

    /// <summary>The problems the engine would report about the playlist and the rows (a clip of a pattern that is not there, a row of a channel that is not there).</summary>
    /// <param name="seq">The sequence.</param>
    /// <returns>The problems in words.</returns>
    public static IReadOnlyList<string> Check(SequenceFile seq)
    {
        ArgumentNullException.ThrowIfNull(seq);
        List<string> problems = [];
        foreach (SeqClip c in seq.Clips.Where(c => seq.Patterns.All(p => p.Name != c.Pattern))) problems.Add($"a clip names the pattern '{c.Pattern}', which is not defined");
        foreach (SeqPattern p in seq.Patterns)
        {
            foreach (string k in p.Rows.Keys)
            {
                string channel = k.EndsWith(".events", StringComparison.Ordinal) ? k[..^".events".Length] : k;
                if (seq.Channels.All(c => c.Name != channel)) problems.Add($"the pattern '{p.Name}' has a row for '{k}', which is not a channel");
            }
        }

        return problems;
    }

    /// <summary>The notes of a row written as <c>bar:beat:length:pitch:velocity</c> entries (bar from 1, beat and length in beats); a formula or drum steps give none.</summary>
    /// <param name="row">The text of the row.</param>
    /// <returns>The notes.</returns>
    public static IReadOnlyList<(int Bar, double Beat, double Length, int Pitch, int Velocity)> NotesOf(string? row)
    {
        if (string.IsNullOrWhiteSpace(row) || row.TrimStart().StartsWith('=')) return [];
        List<(int, double, double, int, int)> notes = [];
        foreach (Match m in SafeRegex.Matches(NoteEntry(), row))
        {
            if (notes.Count >= 4096) break;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int bar)
                || !double.TryParse(m.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double beat)
                || !double.TryParse(m.Groups[3].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double length)
                || !int.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pitch)
                || !int.TryParse(m.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int velocity))
            {
                continue;   // twenty digits do not overflow: such an entry is not a note
            }

            notes.Add((bar, beat, length, pitch, velocity));
        }

        return notes;
    }

    /// <summary>
    /// The channels that sound at a point of a pattern (its channel lights): a drum row with a hit on that step, a notes row with a note that covers that beat. A muted
    /// channel never lights.
    /// </summary>
    /// <param name="seq">The sequence.</param>
    /// <param name="pattern">The pattern that plays.</param>
    /// <param name="patternBar">The position in the pattern (0-based bars with the fraction).</param>
    /// <param name="beatsPerBar">Quarter beats per bar.</param>
    /// <returns>The names of the channels that sound.</returns>
    public static IReadOnlySet<string> LitChannels(SequenceFile seq, string pattern, double patternBar, double beatsPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(seq);
        HashSet<string> lit = new(StringComparer.Ordinal);
        if (seq.Patterns.FirstOrDefault(p => p.Name == pattern) is not { } p || patternBar < 0) return lit;
        IReadOnlyDictionary<string, string> rows = seq.RowsOf(p);
        int bar = Math.Min(p.Bars - 1, (int)Math.Floor(patternBar));
        double into = patternBar - Math.Floor(patternBar);
        int sixteenths = StepsPerBar(beatsPerBar);
        foreach (SeqChannel c in seq.Channels)
        {
            if (IsMuted(c) || !rows.TryGetValue(c.Name, out string? row)) continue;
            if (c.Type == "drum")
            {
                string steps = BarsOfRow(row, p.Bars, sixteenths)[bar];
                if (IsHit(steps[Math.Min(steps.Length - 1, (int)Math.Floor(into * steps.Length))])) lit.Add(c.Name);
            }
            else
            {
                double beat = into * beatsPerBar;
                if (NotesOf(row).Any(n => n.Bar - 1 == bar && beat >= n.Beat && beat < n.Beat + Math.Max(0.05, n.Length))) lit.Add(c.Name);
            }
        }

        return lit;
    }

    /// <summary>A copy of a sequence with some lists replaced (the comments and the loop stay).</summary>
    private static SequenceFile With(
        SequenceFile seq, IReadOnlyList<SeqChannel>? channels = null, IReadOnlyList<SeqPattern>? patterns = null, IReadOnlyList<SeqClip>? clips = null) => new()
        {
            Channels = channels ?? seq.Channels,
            Patterns = patterns ?? seq.Patterns,
            Clips = clips ?? seq.Clips,
            Sections = seq.Sections,
            Markers = seq.Markers,
            Loop = seq.Loop,
            Intro = seq.Intro,
            PlaylistNotes = seq.PlaylistNotes,
            Footer = seq.Footer,
        };

    // the bars of a drum row as written, white space removed; a missing bar repeats from the first one, as the engine reads them
    private static string[] WrittenBars(string? row, int bars)
    {
        string[] groups = (row ?? string.Empty).Split('|').Select(g => new string([.. g.Where(c => !char.IsWhiteSpace(c))])).ToArray();
        return [.. Enumerable.Range(0, Math.Max(1, bars)).Select(i => groups[i % groups.Length])];
    }

    private static string StepsOf(string written, int sixteenths)
    {
        int steps = StepsOfBar(written, sixteenths);
        if (written.Length == 0) return new string('.', steps);
        return new string([.. Enumerable.Range(0, steps).Select(s => written[s % written.Length])]);
    }

    // a row whose bars are all the same is written as one bar (the engine repeats it), as the file usually has it
    private static string Compact(string[] rows) => rows.Distinct(StringComparer.Ordinal).Count() == 1 ? rows[0] : string.Join('|', rows);

    [GeneratedRegex("[^A-Za-z0-9_-]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UnsafeName();

    // (?<!\d): an entry starts at the beginning of a run of digits, not at every digit of it (the same matches, but a long run of digits is read once, not once per digit)
    [GeneratedRegex(@"(?<!\d)(\d+):([\d.]+):([\d.]+):(\d+):(\d+)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteEntry();
}
