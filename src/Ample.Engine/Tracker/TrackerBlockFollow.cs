using System.Globalization;
using System.Text;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>
/// The channels, instruments and subsongs that the block around a module names (<c>lanes</c>, <c>mute</c>, <c>controls</c>, <c>subsong</c>, <c>channel 3 { }</c>), after a
/// command gave them another number or name. The twin of <c>web/lib/tracker-host/block-follow.mjs</c>.
/// </summary>
public static class TrackerBlockFollow
{
    private enum Kind
    {
        Channel,
        Instrument,
        Sequence,
    }

    // what a command makes of the names of a kind: Now[i] is the new name of what stood at place i, More is a name that it adds
    private sealed record NewNames(Kind Kind, IReadOnlyList<string> Now, string? More);

    // the new number of an old one, for the kind that a command moves
    private sealed record NewPlaces(Func<int, int?>? Channel = null, Func<int, int?>? Instrument = null, Func<int, int?>? Plugin = null, Func<int, int?>? Sequence = null);

    /// <summary>What a command makes of the numbers and names, or null when it changes none. In a module without instruments the cells name samples, so there <c>ins:3</c>
    /// follows a sample.</summary>
    /// <param name="command">The command.</param>
    /// <param name="module">The module before it.</param>
    /// <returns>The new number of an old one, null for one that is gone, and how a list writes an old name.</returns>
    public static TrackerNewNumbers? Numbers(TrackerEditCommand command, TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        static int? Same(int n) => n;
        static Func<int, int?> Swap(int a, int b) => n => n == a ? b : n == b ? a : n;
        bool mode = module.ByInstruments;
        int count = module.Channels.Length;
        NewPlaces? places = command switch
        {
            TrackerEditCommand.ChannelAdd { At: { } at } when at <= count => new NewPlaces(Channel: n => n >= at ? n + 1 : n),
            TrackerEditCommand.ChannelDelete c => new NewPlaces(Channel: n => n == c.Channel ? null : n > c.Channel ? n - 1 : n),
            TrackerEditCommand.ChannelDuplicate c => new NewPlaces(Channel: n => n > c.Channel ? n + 1 : n),
            TrackerEditCommand.ChannelMove c when c.To != c.Channel => new NewPlaces(Channel: n => Moved(n, c.Channel, Math.Clamp(c.To, 1, count))),
            TrackerEditCommand.InstrumentMove i when i.To != i.Instrument => new NewPlaces(Instrument: Swap(i.Instrument, i.To)),
            TrackerEditCommand.SampleMove s when s.To != s.Sample && !mode => new NewPlaces(Instrument: Swap(s.Sample, s.To)),
            TrackerEditCommand.PluginMove p when p.To != p.Slot => new NewPlaces(Plugin: Swap(p.Slot, p.To)),
            TrackerEditCommand.PluginDelete p => new NewPlaces(Plugin: n => n == p.Slot ? null : n),
            TrackerEditCommand.SequenceDelete q => new NewPlaces(Sequence: n => n == q.Sequence ? null : n > q.Sequence ? n - 1 : n),
            _ => null,
        };
        string[] channels = [.. module.Channels.Select(c => c.Name)], sequences = [.. module.Sequences.Select(q => q.Name)];
        string[] instruments = mode ? [.. module.Instruments.Select(i => i.Name)] : [.. module.Samples.Select(s => s.Name)];
        NewNames? other = Renamed(command, channels, instruments, sequences, mode);
        if (places is null && other is null) return null;
        Func<int, int?> channel = places?.Channel ?? Same, instrument = places?.Instrument ?? Same, sequence = places?.Sequence ?? Same;
        return new TrackerNewNumbers(channel, instrument, places?.Plugin ?? Same, sequence)
        {
            ChannelName = Naming(channels, Of(Kind.Channel), channel, 1),
            InstrumentName = Naming(instruments, Of(Kind.Instrument), instrument, 1),
            SequenceName = Naming(sequences, Of(Kind.Sequence), sequence, 0),
            Moves = places is not null || other?.More is null,
        };

        NewNames? Of(Kind kind) => other?.Kind == kind ? other : null;
    }

    private static NewNames? Renamed(TrackerEditCommand command, string[] channels, string[] instruments, string[] sequences, bool mode)
    {
        static NewNames Set(Kind kind, string[] was, int at, string name) => new(kind, [.. was.Select((old, i) => i == at ? name : old)], null);
        static NewNames Copy(Kind kind, string[] was, int at) => new(kind, was, at >= 0 && at < was.Length ? was[at] : string.Empty);
        const Kind ins = Kind.Instrument;
        return command switch
        {
            TrackerEditCommand.ChannelAdd c => new NewNames(Kind.Channel, channels, c.Name),
            TrackerEditCommand.ChannelDuplicate c => Copy(Kind.Channel, channels, c.Channel - 1),
            TrackerEditCommand.ChannelSet { Name: { } name } c => Set(Kind.Channel, channels, c.Channel - 1, name),
            TrackerEditCommand.SequenceAdd q => new NewNames(Kind.Sequence, sequences, q.Name),
            TrackerEditCommand.SequenceSet { Name: { } name } q => Set(Kind.Sequence, sequences, q.Sequence, name),
            TrackerEditCommand.InstrumentAdd i when mode => new NewNames(ins, instruments, i.Name),
            TrackerEditCommand.InstrumentDuplicate i when mode => Copy(ins, instruments, i.Instrument - 1),
            TrackerEditCommand.InstrumentDelete i when mode => Set(ins, instruments, i.Instrument - 1, string.Empty),
            TrackerEditCommand.InstrumentSet { Field: "name" } i when mode => Set(ins, instruments, i.Instrument - 1, i.Value),
            TrackerEditCommand.SampleAdd s when !mode => new NewNames(ins, instruments, s.Name),
            TrackerEditCommand.SampleDuplicate s when !mode => Copy(ins, instruments, s.Sample - 1),
            TrackerEditCommand.SampleDelete s when !mode => Set(ins, instruments, s.Sample - 1, string.Empty),
            TrackerEditCommand.SampleSet { Field: "name" } s when !mode => Set(ins, instruments, s.Sample - 1, s.Value),
            _ => null,
        };
    }

    // How a list writes what it called by a name: by its new name, or by its number when no name says any more which one is meant. False when the module had no such name, or
    // had it twice; a null text when it is gone.
    private static TrackerNameOf Naming(string[] was, NewNames? change, Func<int, int?> number, int first)
    {
        IReadOnlyList<string> now = change?.Now ?? was;
        return (string name, out string? written) =>
        {
            written = null;
            int at = Array.IndexOf(was, name);
            if (at < 0 || Array.LastIndexOf(was, name) != at) return false;
            if (number(at + first) is not { } to) return true;
            string next = now[at];
            int called = now.Where((n, i) => n == next && number(i + first) is not null).Count() + (change?.More == next ? 1 : 0);
            written = next.Length > 0 && next.IndexOfAny(['"', '\\']) < 0 && called == 1 ? $"\"{next}\"" : Text(to);
            return true;
        };
    }

    /// <summary>The changes of the block's own lines.</summary>
    /// <param name="song">The song.</param>
    /// <param name="headerLine">The 0-based line on which the block begins.</param>
    /// <param name="numbers">What the command makes of the numbers and names (<see cref="Numbers"/>).</param>
    /// <returns>The changes, sorted and apart.</returns>
    public static IReadOnlyList<TextPatch> Patches(string song, int headerLine, TrackerNewNumbers numbers)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(numbers);
        List<TextPatch> patches = [];
        List<(int At, string Text)> lines = [];
        for (int at = 0; at <= song.Length;)
        {
            int end = song.IndexOf('\n', at);
            if (end < 0) end = song.Length;
            lines.Add((at, song[at..end]));
            at = end + 1;
        }

        if (headerLine < 0 || headerLine >= lines.Count) return patches;
        if (OneLineBlock.Read(lines[headerLine].Text) is { Problem: null } form)
        {
            // a block on one line: the same lines, each at its place in the line
            string block = string.Join('\n', OneLineBlock.Lines(lines[headerLine].Text, form));
            if (SpreadText.Of(lines[headerLine].Text) is not { } spread) return patches;
            foreach (TextPatch p in Patches(block, 0, numbers))
            {
                string before = block[..p.Start];
                int line = before.Count(c => c == '\n'), from = before.LastIndexOf('\n') + 1;
                int start = At(line, p.Start - from);
                // a setting that goes away takes its line there; here it takes its own text and what stands between it and the next setting, or the closing brace
                patches.Add(p.Start == from ? new TextPatch(start, At(line + 1, 0) - start, "") : p with { Start = start });
            }

            // A place of the block over several lines in the song: in the characters of the string, as a change counts them, and in the line as it is written,
            // so the indent of the block does not count
            int At(int line, int column) => lines[headerLine].At + spread.HereInText(line, column).Column;

            return patches;
        }

        int outer = IndentOf(lines[headerLine].Text);
        for (int i = headerLine + 1; i < lines.Count; i++)
        {
            (int at, string raw) = lines[i];
            string line = raw.TrimEnd('\r'), trimmed = line.Trim();
            int indent = IndentOf(line);
            if (trimmed == "}" && indent == outer) break;
            string word = trimmed.Split(' ', 2)[0];
            if (trimmed.EndsWith('{') || trimmed.Contains(" {", StringComparison.Ordinal))
            {
                int close = i;
                if (!trimmed.EndsWith('}'))
                {
                    while (close + 1 < lines.Count && !(lines[close].Text.Trim() == "}" && IndentOf(lines[close].Text) == indent)) close++;
                }

                string label = trimmed[word.Length..].TrimStart().Split([' ', '{'], 2)[0];
                if (word is "channel" or "plugin" && int.TryParse(label, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                {
                    int? next = (word == "channel" ? numbers.Channel : numbers.Plugin)(number);
                    int digits = line.IndexOf(label, indent + word.Length, StringComparison.Ordinal);
                    if (next is null) patches.Add(new TextPatch(at, (close + 1 < lines.Count ? lines[close + 1].At : song.Length) - at, ""));
                    else if (next != number) patches.Add(new TextPatch(at + digits, label.Length, Text(next.Value)));
                }

                i = close;
                continue;
            }

            if (Array.IndexOf(Followed, word) < 0) continue;
            string value = Comments.WithoutTrailing(line[(indent + word.Length)..]);
            string old = value.Trim(), changed = Value(word, old, numbers);
            if (changed == old) continue;
            int start = at + indent + word.Length + (value.Length - value.TrimStart().Length);
            // a list that names nothing any more goes away with its line
            if (changed.Length == 0) patches.Add(new TextPatch(at, (i + 1 < lines.Count ? lines[i + 1].At : song.Length) - at, ""));
            else patches.Add(new TextPatch(start, old.Length, changed));
        }

        return patches;
    }

    private static readonly string[] Followed = ["lanes", "note-lanes", "controls", "mute", "solo", "outside", "note-channels", "instrument", "subsong"];

    private static int Moved(int n, int from, int to) => n == from ? to : from < to && n > from && n <= to ? n - 1 : from > to && n >= to && n < from ? n + 1 : n;

    /// <summary>One list with its new numbers and names.</summary>
    /// <param name="word">The parameter.</param>
    /// <param name="value">Its value.</param>
    /// <param name="numbers">What the command makes of the numbers and names.</param>
    /// <returns>The new value; a lane that has nothing left is left out.</returns>
    public static string Value(string word, string value, TrackerNewNumbers numbers)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(numbers);
        if (word == "subsong") return Subsong(value, numbers);
        // a value that is no list is one name, also without quotes
        if (word is "mute" or "solo" && value.Length > 0 && !char.IsAsciiDigit(value[0]) && value.IndexOfAny(['"', '+', ':', '=']) < 0
            && numbers.ChannelName(value, out string? called))
        {
            return called == $"\"{value}\"" ? value : called ?? string.Empty;
        }

        if (word is "mute" or "solo" or "outside") return List(value, numbers);
        if (word == "instrument")
        {
            string plain = value.Trim('"');
            if (!int.TryParse(plain, NumberStyles.None, CultureInfo.InvariantCulture, out int one)) return value;
            return numbers.Instrument(one) is { } other && other != one ? Text(other) : value;
        }

        List<string> kept = [];
        foreach (string piece in Split(value, ' '))
        {
            int equals = piece.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                kept.Add(piece);
                continue;
            }

            string port = piece[..equals], what = piece[(equals + 1)..];
            if (word == "note-channels")
            {
                string digits = port.Length > 3 ? port[3..].TrimStart(':') : "";
                if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int own)) kept.Add(piece);
                else if (numbers.Instrument(own) is { } next) kept.Add(next == own ? piece : $"ins{Text(next)}={what}");
                continue;
            }

            if (word == "controls")
            {
                string[] parts = what.Split(':');
                bool follows = parts.Length == 2 && parts[0].ToLowerInvariant() is "volume" or "pan" or "macro";
                if (!follows || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int own)) kept.Add(piece);
                else if (numbers.Channel(own) is { } next) kept.Add($"{port}={parts[0]}:{Text(next)}");
                continue;
            }

            string list = List(what, numbers);
            if (list.Length > 0) kept.Add(port + "=" + list);
        }

        return string.Join(' ', kept);
    }

    // a value in quotes is a name first, as the settings read it
    private static string Subsong(string value, TrackerNewNumbers numbers)
    {
        string text = value.Trim('"');
        bool isNumber = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number);
        if ((!isNumber || value.StartsWith('"')) && numbers.SequenceName(text, out string? called)) return called == $"\"{text}\"" ? value : called ?? string.Empty;
        if (!isNumber) return value;
        int? next = numbers.Sequence(number);
        return next == number ? value : next is { } other ? Text(other) : string.Empty;
    }

    // "1+3..4+ins:2" with new numbers: the ranges are taken apart and put together again where the numbers follow each other
    private static string List(string text, TrackerNewNumbers numbers)
    {
        List<string> done = [];
        List<int> run = [];
        string kind = "";
        void Flush()
        {
            run.Sort();
            for (int i = 0; i < run.Count; i++)
            {
                int from = i;
                while (i + 1 < run.Count && run[i + 1] == run[i] + 1) i++;
                done.Add(kind + (i == from ? Text(run[i]) : Text(run[from]) + ".." + Text(run[i])));
            }

            run.Clear();
        }

        bool changed = false;
        foreach (string piece in Split(text, '+'))
        {
            bool ins = piece.StartsWith("ins:", StringComparison.OrdinalIgnoreCase);
            string item = ins ? piece[4..] : piece;
            string[] ends = item.Split("..");
            if (ends.Length > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int from)
                || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int to) || to < from || to > TrackerRouting.MostInstruments)
            {
                Flush();
                string? now = piece;
                bool quoted = item.Length > 2 && item[0] == '"' && item[^1] == '"';
                if (quoted && (ins ? numbers.InstrumentName : numbers.ChannelName)(item[1..^1], out string? called)) now = called is null ? null : ins ? piece[..4] + called : called;
                changed |= now != piece;
                if (now is not null) done.Add(now);
                continue;
            }

            string own = ins ? "ins:" : "";
            if (own != kind) Flush();
            kind = own;
            for (int n = from; n <= to; n++)
            {
                int? next = (ins ? numbers.Instrument : numbers.Channel)(n);
                changed |= next != n;
                if (next is { } found && !run.Contains(found)) run.Add(found);
            }
        }

        Flush();
        return changed ? string.Join('+', done) : text;
    }

    // splits outside quotes
    private static IEnumerable<string> Split(string text, char at)
    {
        StringBuilder piece = new();
        bool quoted = false;
        foreach (char c in text)
        {
            // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
            if (c == '"') quoted = !quoted;
            if (quoted || (c != at && !(at == ' ' && c == '\t')))
            {
                piece.Append(c);
                continue;
            }

            if (piece.Length > 0) yield return piece.ToString().Trim();
            piece.Clear();
        }

        if (piece.Length > 0) yield return piece.ToString().Trim();
    }

    private static int IndentOf(string line) => line.Length - line.TrimStart().Length;

    private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>How a list writes what it called by a name.</summary>
/// <param name="name">The name before the command.</param>
/// <param name="written">The item now, a name in quotes or a number; null when it is gone.</param>
/// <returns>False when the module had no such name, or had it twice.</returns>
public delegate bool TrackerNameOf(string name, out string? written);

/// <summary>What a command makes of the numbers and names of a module; each function gives null for a number that is gone.</summary>
/// <param name="Channel">The new number of a channel.</param>
/// <param name="Instrument">The new number of an instrument, or of a sample in a module without instruments.</param>
/// <param name="Plugin">The new slot of a plugin.</param>
/// <param name="Sequence">The new number of a sequence, from 0.</param>
public sealed record TrackerNewNumbers(Func<int, int?> Channel, Func<int, int?> Instrument, Func<int, int?> Plugin, Func<int, int?> Sequence)
{
    /// <summary>Gets how a list writes the old name of a channel.</summary>
    public required TrackerNameOf ChannelName { get; init; }

    /// <summary>Gets how a list writes the old name of an instrument, or of a sample in a module without instruments.</summary>
    public required TrackerNameOf InstrumentName { get; init; }

    /// <summary>Gets how the block writes the old name of a sequence.</summary>
    public required TrackerNameOf SequenceName { get; init; }

    /// <summary>Gets whether an old number or name is another one now; something that is only added leaves them alone.</summary>
    public bool Moves { get; init; }
}
