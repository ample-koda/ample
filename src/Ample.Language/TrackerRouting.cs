using System.Globalization;

namespace Ample.Language;

/// <summary>The names of a module that a song may use in place of numbers, in the order of their numbers (the first is number 1).</summary>
/// <param name="Channels">The channel names; an empty text for a channel without one.</param>
/// <param name="Instruments">The instrument names, or the sample names of a module without instruments.</param>
public sealed record TrackerNames(IReadOnlyList<string> Channels, IReadOnlyList<string> Instruments);

/// <summary>What one item of a list stands for.</summary>
public enum TrackerItemKind
{
    /// <summary>Channels <c>From</c> to <c>To</c>.</summary>
    Channels,

    /// <summary>Instruments <c>From</c> to <c>To</c>.</summary>
    Instruments,

    /// <summary>The channel called <c>Name</c>.</summary>
    ChannelName,

    /// <summary>The instrument called <c>Name</c>.</summary>
    InstrumentName,

    /// <summary>Everything.</summary>
    All,

    /// <summary>Every channel no other output names.</summary>
    Rest,
}

/// <summary>One item of a list of channels and instruments.</summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="From">The first number, 1 or more; 0 for a name, all and rest.</param>
/// <param name="To">The last number.</param>
/// <param name="Name">The name, or an empty text.</param>
public readonly record struct TrackerItem(TrackerItemKind Kind, int From, int To, string Name);

/// <summary>What a control output follows (<c>control1=volume:3</c>).</summary>
/// <param name="Kind">volume, pan, row, beat, global, plugin or macro.</param>
/// <param name="A">The channel of volume, pan and macro, the slot of plugin; 0 for the others.</param>
/// <param name="B">The parameter of plugin; 0 for the others.</param>
public readonly record struct TrackerControlLine(string Kind, int A, int B);

/// <summary>A problem in one of the lists.</summary>
/// <param name="Code">AMP7105 (cannot be read), AMP7106 (the module does not have it) or AMP7107 (a name that is there twice).</param>
/// <param name="Parameter">The parameter it is in.</param>
/// <param name="Text">The piece of the value it is about.</param>
/// <param name="Message">What is wrong, as a sentence.</param>
public sealed record TrackerRoutingProblem(string Code, string Parameter, string Text, string Message);

/// <summary>
/// The one reader of the lists of a tracker block: lanes, note-lanes, controls, mute, solo, outside and note-channels. Without the names of a module it reads
/// the form only (the check of a song); with them it also says which channels and instruments are meant (the build, the live twins, the editors).
/// The browser twin is web/lib/tracker-host/routing.mjs; both are tested with spec-tests/tracker-block/routing.json.
/// </summary>
public sealed class TrackerRouting
{
    /// <summary>The most channels a module can have.</summary>
    public const int MostChannels = 128;

    /// <summary>The highest number of an instrument.</summary>
    public const int MostInstruments = 999;

    /// <summary>The number of lanes.</summary>
    public const int Lanes = 8;

    /// <summary>The number of notes outputs beside <c>notes</c>, and of control outputs.</summary>
    public const int SmallOutputs = 4;

    /// <summary>The parameters this reads.</summary>
    public static readonly IReadOnlyList<string> Parameters = ["lanes", "note-lanes", "controls", "mute", "solo", "outside", "note-channels"];

    private const string Grammar = "Write numbers (3), ranges (3..6), instruments (ins:4), names in quotes, all or rest, joined with +.";

    private readonly TrackerNames? names;

    private TrackerRouting(TrackerNames? names) => this.names = names;

    /// <summary>Gets the items of each lane that has a line, by its number (1 to 8).</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<TrackerItem>> LaneItems { get; private set; } = new Dictionary<int, IReadOnlyList<TrackerItem>>();

    /// <summary>Gets the items of each of the outputs notes1 to notes4 that has a line, by its number.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<TrackerItem>> NoteLaneItems { get; private set; } = new Dictionary<int, IReadOnlyList<TrackerItem>>();

    /// <summary>Gets what each of the outputs control1 to control4 that has a line follows, by its number.</summary>
    public IReadOnlyDictionary<int, TrackerControlLine> ControlLines { get; private set; } = new Dictionary<int, TrackerControlLine>();

    /// <summary>Gets the items of <c>mute</c>.</summary>
    public IReadOnlyList<TrackerItem> Mute { get; private set; } = [];

    /// <summary>Gets the items of <c>solo</c>.</summary>
    public IReadOnlyList<TrackerItem> Solo { get; private set; } = [];

    /// <summary>Gets the items of <c>outside</c> (instruments only).</summary>
    public IReadOnlyList<TrackerItem> Outside { get; private set; } = [];

    /// <summary>Gets the MIDI channel (1 to 16) of the instruments that have one of their own, by instrument.</summary>
    public IReadOnlyDictionary<int, int> NoteChannels { get; private set; } = new Dictionary<int, int>();

    /// <summary>Reads the lists of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="names">The names of its module, or null when it is not loaded.</param>
    /// <param name="problems">Takes the problems.</param>
    /// <returns>What could be read.</returns>
    public static TrackerRouting Parse(BlockNode block, TrackerNames? names, List<TrackerRoutingProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Parse(name => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value, names, problems);
    }

    /// <summary>Reads the lists from the values of a block.</summary>
    /// <param name="value">Gives the text of a parameter, or null when the block does not write it.</param>
    /// <param name="names">The names of the module, or null when it is not loaded.</param>
    /// <param name="problems">Takes the problems.</param>
    /// <returns>What could be read.</returns>
    public static TrackerRouting Parse(Func<string, string?> value, TrackerNames? names, List<TrackerRoutingProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(problems);
        Reader read = new(names, problems);
        string Text(string name) => Comments.WithoutTrailing(value(name) ?? string.Empty).Trim();
        TrackerRouting routing = new(names)
        {
            LaneItems = read.Outputs("lanes", "lane", Lanes, Text("lanes"), oneEach: true),
            NoteLaneItems = read.Outputs("note-lanes", "notes", SmallOutputs, Text("note-lanes"), oneEach: false),
            ControlLines = read.Controls(Text("controls")),
            Mute = read.Plain("mute", Text("mute"), instrumentsOnly: false),
            Solo = read.Plain("solo", Text("solo"), instrumentsOnly: false),
            Outside = read.Plain("outside", Text("outside"), instrumentsOnly: true),
            NoteChannels = read.Channels(Text("note-channels")),
        };
        if (routing.Solo.Any(IsInstrument) && routing.Solo.Any(i => i.Kind is TrackerItemKind.Channels or TrackerItemKind.ChannelName))
        {
            problems.Add(new TrackerRoutingProblem("AMP7105", "solo", Text("solo"), "solo takes channels or instruments, not both."));
            routing.Solo = [];
        }

        return routing;
    }

    /// <summary>The lane of every channel: 0 when no lane has it, else 1 to 8. A lane with <c>all</c> is no lane of a channel (<see cref="IsWhole"/>).</summary>
    /// <param name="channels">The number of channels of the module.</param>
    /// <returns>One number per channel.</returns>
    public int[] LaneOfChannel(int channels)
    {
        int[] lane = new int[channels];
        foreach ((int number, IReadOnlyList<TrackerItem> items) in LaneItems.Where(l => !IsWhole(l.Key)).OrderBy(l => l.Key))
        {
            foreach (int channel in items.SelectMany(i => ChannelsOf(i, channels))) lane[channel - 1] = number;
        }

        int rest = LaneItems.Where(l => l.Value.Any(i => i.Kind == TrackerItemKind.Rest)).Select(l => l.Key).DefaultIfEmpty(0).First();
        for (int c = 0; rest > 0 && c < channels; c++)
        {
            if (lane[c] == 0) lane[c] = rest;
        }

        return lane;
    }

    /// <summary>The lane of every instrument: 0 when it goes with its channel, else 1 to 8.</summary>
    /// <param name="instruments">The number of instruments of the module.</param>
    /// <returns>One number per instrument.</returns>
    public int[] LaneOfInstrument(int instruments)
    {
        int[] lane = new int[instruments];
        foreach ((int number, IReadOnlyList<TrackerItem> items) in LaneItems.Where(l => !IsWhole(l.Key)).OrderBy(l => l.Key))
        {
            foreach (int instrument in items.SelectMany(i => InstrumentsOf(i, instruments))) lane[instrument - 1] = number;
        }

        return lane;
    }

    /// <summary>Whether a lane has everything (<c>lane6=all</c>): it is the same sound as the audio output.</summary>
    /// <param name="lane">The lane, 1 to 8.</param>
    /// <returns>True when it has.</returns>
    public bool IsWhole(int lane) => LaneItems.TryGetValue(lane, out IReadOnlyList<TrackerItem>? items) && items.Any(i => i.Kind == TrackerItemKind.All);

    /// <summary>Whether a note goes to one of the outputs notes1 to notes4.</summary>
    /// <param name="output">The output, 1 to 4.</param>
    /// <param name="channel">The channel of the note, 1-based.</param>
    /// <param name="instrument">The instrument of the note, 1-based.</param>
    /// <returns>True when it does.</returns>
    public bool TakesNote(int output, int channel, int instrument)
    {
        if (!NoteLaneItems.TryGetValue(output, out IReadOnlyList<TrackerItem>? items)) return false;
        if (items.Any(i => i.Kind == TrackerItemKind.All || Holds(i, channel, instrument))) return true;
        return items.Any(i => i.Kind == TrackerItemKind.Rest)
            && !NoteLaneItems.Where(o => o.Key != output).SelectMany(o => o.Value).Any(i => Holds(i, channel, instrument));
    }

    /// <summary>The channels of a list, as a set of bits (64 in a word, bit 0 of word 0 is channel 1).</summary>
    /// <param name="items">The list.</param>
    /// <param name="channels">The number of channels of the module.</param>
    /// <returns>The words; empty when no channel is in it.</returns>
    public ulong[] ChannelBits(IReadOnlyList<TrackerItem> items, int channels)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Bits(items.SelectMany(i => ChannelsOf(i, channels)), channels);
    }

    /// <summary>The instruments of a list, as a set of bits.</summary>
    /// <param name="items">The list.</param>
    /// <param name="instruments">The number of instruments of the module.</param>
    /// <returns>The words; empty when no instrument is in it.</returns>
    public ulong[] InstrumentBits(IReadOnlyList<TrackerItem> items, int instruments)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Bits(items.SelectMany(i => InstrumentsOf(i, instruments)), instruments);
    }

    /// <summary>The MIDI channel an instrument has on the notes outputs: its own (<c>note-channels</c>), else its number, and 1 again after 16.</summary>
    /// <param name="instrument">The instrument, 1-based.</param>
    /// <returns>1 to 16.</returns>
    public int MidiChannelOf(int instrument) => NoteChannels.TryGetValue(instrument, out int channel) ? channel : ((Math.Max(1, instrument) - 1) % 16) + 1;

    /// <summary>The instrument that plays the notes of a MIDI channel on the notes input: the lowest one <c>note-channels</c> gives that channel, else the block's own.</summary>
    /// <param name="channel">The MIDI channel, 1 to 16.</param>
    /// <param name="otherwise">The instrument of the block.</param>
    /// <returns>The instrument.</returns>
    public int InstrumentOf(int channel, int otherwise) =>
        NoteChannels.Where(n => n.Value == channel).Select(n => n.Key).DefaultIfEmpty(otherwise).Min();

    /// <summary>Whether an item stands for instruments.</summary>
    /// <param name="item">The item.</param>
    /// <returns>True when it does.</returns>
    public static bool IsInstrument(TrackerItem item) => item.Kind is TrackerItemKind.Instruments or TrackerItemKind.InstrumentName;

    /// <summary>What one item of a list says (<c>3..6</c>, <c>ins:4</c>, <c>"Lead"</c>), for the editors.</summary>
    /// <param name="piece">The item as it is written.</param>
    /// <returns>The item, or null when it is none.</returns>
    internal static TrackerItem? ItemOf(string piece) => Reader.Item(piece);

    private static ulong[] Bits(IEnumerable<int> numbers, int count)
    {
        ulong[] words = new ulong[(count + 63) / 64];
        bool any = false;
        foreach (int number in numbers)
        {
            words[(number - 1) / 64] |= 1UL << ((number - 1) % 64);
            any = true;
        }

        return any ? words : [];
    }

    private static IEnumerable<int> Range(int from, int to, int count) => from > count ? [] : Enumerable.Range(from, Math.Min(to, count) - from + 1);

    private IEnumerable<int> ChannelsOf(TrackerItem item, int channels) => item.Kind switch
    {
        TrackerItemKind.All => Enumerable.Range(1, channels),
        TrackerItemKind.Channels => Range(item.From, item.To, channels),
        TrackerItemKind.ChannelName => Named(names?.Channels, item.Name, channels),
        _ => [],
    };

    private IEnumerable<int> InstrumentsOf(TrackerItem item, int instruments) => item.Kind switch
    {
        TrackerItemKind.Instruments => Range(item.From, item.To, instruments),
        TrackerItemKind.InstrumentName => Named(names?.Instruments, item.Name, instruments),
        _ => [],
    };

    private static IEnumerable<int> Named(IReadOnlyList<string>? list, string name, int count)
    {
        for (int i = 0; list is not null && i < list.Count && i < count; i++)
        {
            if (string.Equals(list[i], name, StringComparison.Ordinal))
            {
                yield return i + 1;
                yield break;
            }
        }
    }

    private bool Holds(TrackerItem item, int channel, int instrument) => item.Kind switch
    {
        TrackerItemKind.Channels => channel >= item.From && channel <= item.To,
        TrackerItemKind.Instruments => instrument >= item.From && instrument <= item.To,
        TrackerItemKind.ChannelName => ChannelsOf(item, MostChannels).Contains(channel),
        TrackerItemKind.InstrumentName => InstrumentsOf(item, MostInstruments).Contains(instrument),
        _ => false,
    };

    private sealed class Reader(TrackerNames? names, List<TrackerRoutingProblem> problems)
    {
        private void Bad(string parameter, string text, string message) =>
            problems.Add(new TrackerRoutingProblem("AMP7105", parameter, text, message + " " + Grammar));

        public Dictionary<int, IReadOnlyList<TrackerItem>> Outputs(string parameter, string port, int count, string text, bool oneEach)
        {
            Dictionary<int, IReadOnlyList<TrackerItem>> outputs = [];
            foreach ((int number, string list) in Lines(parameter, port, count, text))
            {
                if (outputs.ContainsKey(number)) Bad(parameter, $"{port}{number}", $"{port}{number} is there twice.");
                else if (List(parameter, list, instrumentsOnly: false, rest: true) is { Count: > 0 } items) outputs[number] = items;
            }

            if (outputs.Values.Count(o => o.Any(i => i.Kind == TrackerItemKind.Rest)) > 1) Bad(parameter, "rest", "rest is there twice.");
            if (oneEach) Overlap(parameter, port, outputs);
            return outputs;
        }

        // a channel or an instrument sounds on one lane; a lane with all is the whole sound and takes nothing away from another
        private void Overlap(string parameter, string port, Dictionary<int, IReadOnlyList<TrackerItem>> outputs)
        {
            Dictionary<(bool Instrument, int Number, string Name), int> taken = [];
            foreach ((int number, IReadOnlyList<TrackerItem> items) in outputs.OrderBy(o => o.Key))
            {
                if (items.Any(i => i.Kind == TrackerItemKind.All)) continue;
                foreach (TrackerItem item in items.Where(i => i.Kind != TrackerItemKind.Rest))
                {
                    int from = Math.Max(1, item.From), to = Math.Max(from, item.To);
                    for (int n = from; n <= to; n++)
                    {
                        (bool, int, string) key = (IsInstrument(item), item.Name.Length > 0 ? 0 : n, item.Name);
                        if (taken.TryAdd(key, number) || taken[key] == number) continue;
                        string what = (IsInstrument(item) ? "instrument " : "channel ") + (item.Name.Length > 0 ? $"\"{item.Name}\"" : n.ToString(CultureInfo.InvariantCulture));
                        Bad(parameter, $"{port}{number}", $"{what} is in {port}{taken[key]} and in {port}{number}; it can sound on one lane.");
                        break;
                    }
                }
            }
        }

        public Dictionary<int, TrackerControlLine> Controls(string text)
        {
            Dictionary<int, TrackerControlLine> controls = [];
            foreach ((int number, string source) in Lines("controls", "control", SmallOutputs, text))
            {
                string[] words = source.Split(':');
                string kind = words[0].ToLowerInvariant();
                int a = 0, b = 0;
                bool ok = kind switch
                {
                    "row" or "beat" or "global" => words.Length == 1,
                    "volume" or "pan" or "macro" => words.Length == 2 && Number(words[1], MostChannels, out a),
                    "plugin" => words.Length == 3 && Number(words[1], 250, out a) && Number(words[2], 65_535, out b, lowest: 0),
                    _ => false,
                };
                if (!ok)
                {
                    const string forms = "A control follows volume:3, pan:3, macro:3 (a channel), row, beat, global or plugin:1:12 (a slot and a parameter).";
                    problems.Add(new TrackerRoutingProblem("AMP7105", "controls", source, $"\"{source}\" is no source of a control. {forms}"));
                }
                else if (!controls.TryAdd(number, new TrackerControlLine(kind, a, b)))
                {
                    problems.Add(new TrackerRoutingProblem("AMP7105", "controls", $"control{number}", $"control{number} is there twice."));
                }
                else if (kind is "volume" or "pan" or "macro" && names is not null && a > names.Channels.Count)
                {
                    problems.Add(new TrackerRoutingProblem("AMP7106", "controls", source, $"There is no channel {a}: the module has {names.Channels.Count}."));
                }
            }

            return controls;
        }

        public Dictionary<int, int> Channels(string text)
        {
            Dictionary<int, int> channels = [];
            foreach (string piece in Pieces(text))
            {
                int equals = piece.IndexOf('=', StringComparison.Ordinal);
                if (equals > 3 && piece.StartsWith("ins", StringComparison.OrdinalIgnoreCase) && Number(piece[3..equals].TrimStart(':'), MostInstruments, out int instrument)
                    && Number(piece[(equals + 1)..], 16, out int channel) && channels.TryAdd(instrument, channel))
                {
                    if (names is not null && instrument > names.Instruments.Count) Missing("note-channels", piece, "instrument", instrument, names.Instruments.Count);
                    continue;
                }

                problems.Add(new TrackerRoutingProblem(
                    "AMP7105", "note-channels", piece, $"\"{piece}\" gives no instrument a MIDI channel. Write ins2=10, each instrument once and a channel from 1 to 16."));
            }

            return channels;
        }

        // one list without an output before it; quotes around the whole value are gone in an ample 2 song, so a value that is no list is one name
        public List<TrackerItem> Plain(string parameter, string text, bool instrumentsOnly)
        {
            if (text.Length == 0) return [];
            List<TrackerRoutingProblem> tried = [];
            List<TrackerItem>? items = new Reader(names, tried).List(parameter, text, instrumentsOnly, rest: false);
            if (items is null && !instrumentsOnly && text.IndexOfAny(['+', '"', ':', '=']) < 0 && !char.IsAsciiDigit(text[0]))
            {
                tried.Clear();
                items = new Reader(names, tried).List(parameter, $"\"{text}\"", instrumentsOnly, rest: false);
            }

            problems.AddRange(tried);
            return items ?? [];
        }

        // "lane1=1+2 lane2=rest" as number and list
        private IEnumerable<(int Number, string List)> Lines(string parameter, string port, int count, string text)
        {
            foreach (string piece in Pieces(text))
            {
                int equals = piece.IndexOf('=', StringComparison.Ordinal);
                if (equals > port.Length && piece.StartsWith(port, StringComparison.OrdinalIgnoreCase) && Number(piece[port.Length..equals], count, out int number))
                {
                    yield return (number, piece[(equals + 1)..]);
                }
                else
                {
                    Bad(parameter, piece, $"\"{piece}\" does not say what {port}1 to {port}{count} carry ({port}1=1+2).");
                }
            }
        }

        // null: it could not be read, and a problem says why
        private List<TrackerItem>? List(string parameter, string text, bool instrumentsOnly, bool rest)
        {
            List<TrackerItem> items = [];
            foreach (string piece in Split(text, '+'))
            {
                if (Item(piece) is not { } item)
                {
                    Bad(parameter, piece, piece.Length == 0 ? "An item is missing." : $"\"{piece}\" is no channel or instrument.");
                    return null;
                }

                if (item.Kind == TrackerItemKind.Rest && (!rest || items.Contains(item)))
                {
                    Bad(parameter, piece, rest ? "rest is there twice." : $"{parameter} has no rest: name the channels.");
                    return null;
                }

                if (instrumentsOnly && !IsInstrument(item))
                {
                    Bad(parameter, piece, $"{parameter} takes instruments (ins:4), not channels.");
                    return null;
                }

                if (names is not null && !Known(parameter, piece, item)) return null;
                items.Add(item);
            }

            return items;
        }

        public static TrackerItem? Item(string piece)
        {
            if (piece.Equals("all", StringComparison.OrdinalIgnoreCase)) return new TrackerItem(TrackerItemKind.All, 0, 0, string.Empty);
            if (piece.Equals("rest", StringComparison.OrdinalIgnoreCase)) return new TrackerItem(TrackerItemKind.Rest, 0, 0, string.Empty);
            bool instrument = piece.StartsWith("ins:", StringComparison.OrdinalIgnoreCase);
            string what = instrument ? piece[4..] : piece;
            if (what.Length > 2 && what[0] == '"' && what[^1] == '"')
            {
                return new TrackerItem(instrument ? TrackerItemKind.InstrumentName : TrackerItemKind.ChannelName, 0, 0, what[1..^1]);
            }

            int dots = what.IndexOf("..", StringComparison.Ordinal), most = instrument ? MostInstruments : MostChannels;
            if (!Number(dots < 0 ? what : what[..dots], most, out int from)) return null;
            int to = from;
            if (dots >= 0 && (!Number(what[(dots + 2)..], most, out to) || to < from)) return null;
            return new TrackerItem(instrument ? TrackerItemKind.Instruments : TrackerItemKind.Channels, from, to, string.Empty);
        }

        // whether the module has it, and has it once
        private bool Known(string parameter, string piece, TrackerItem item)
        {
            if (item.Kind is TrackerItemKind.All or TrackerItemKind.Rest) return true;
            string what = IsInstrument(item) ? "instrument" : "channel";
            IReadOnlyList<string> list = IsInstrument(item) ? names!.Instruments : names!.Channels;
            if (item.Name.Length == 0)
            {
                if (item.To <= list.Count) return true;
                Missing(parameter, piece, what, item.To, list.Count);
                return false;
            }

            int found = list.Count(n => string.Equals(n, item.Name, StringComparison.Ordinal));
            if (found == 1) return true;
            problems.Add(found == 0
                ? new TrackerRoutingProblem("AMP7106", parameter, piece, $"There is no {what} called \"{item.Name}\" in the module.")
                : new TrackerRoutingProblem("AMP7107", parameter, piece, $"{found} {what}s are called \"{item.Name}\": use the number."));
            return false;
        }

        private void Missing(string parameter, string piece, string what, int number, int count) =>
            problems.Add(new TrackerRoutingProblem("AMP7106", parameter, piece, $"There is no {what} {number}: the module has {count}."));

        private static bool Number(string text, int most, out int number, int lowest = 1) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= lowest && number <= most;

        private static IEnumerable<string> Pieces(string text) => Split(text, ' ').Where(p => p.Length > 0);

        // splits outside quotes; a tab is a space
        private static List<string> Split(string text, char at)
        {
            List<string> pieces = [];
            int start = 0;
            bool quoted = false;
            for (int i = 0; i <= text.Length; i++)
            {
                // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
                if (i < text.Length && text[i] == '"') quoted = !quoted;
                if (i < text.Length && (quoted || (text[i] != at && !(at == ' ' && text[i] == '\t')))) continue;
                pieces.Add(text[start..i].Trim());
                start = i + 1;
            }

            return pieces;
        }
    }
}
