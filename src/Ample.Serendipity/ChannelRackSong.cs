using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a row of the channel rack of a song is.</summary>
public enum RackRowKind
{
    /// <summary>The head of a block whose voices or channels are under it.</summary>
    Block,

    /// <summary>A voice of a drums block, with its steps.</summary>
    Voice,

    /// <summary>A channel of a sequencer: steps for a drum, notes for another one.</summary>
    Channel,

    /// <summary>An instrument that plays a midi-clip.</summary>
    Notes,

    /// <summary>An instrument without a midi-clip, or a sound file.</summary>
    Sound,

    /// <summary>What cannot be shown as steps; <see cref="RackRow.Why"/> says why.</summary>
    Closed,

    /// <summary>The head of a group: only the view of AMPLE Metal puts it between the rows, <see cref="ChannelRackSong.Rows"/> gives none.</summary>
    Group,
}

/// <summary>A step of a row: the bar of the pattern and the step in it, both from 0, and what is written there.</summary>
/// <param name="Bar">The bar.</param>
/// <param name="Step">The step.</param>
/// <param name="Value">The step as written.</param>
public readonly record struct RackCell(int Bar, int Step, char Value);

/// <summary>A row of the channel rack of a song.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Block">The block it belongs to.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Type">The type of the block.</param>
public sealed record RackRow(RackRowKind Kind, string Block, string Name, string Type)
{
    /// <summary>Gets the line of the Playlist, or null when the sound reaches no mixer.</summary>
    public string? Line { get; init; }

    /// <summary>Gets the mixer and the input (0 for audio1) the sound plays into, or null.</summary>
    public (string Block, int Lane)? Mixer { get; init; }

    /// <summary>Gets the midi-clip an instrument plays.</summary>
    public string? Clip { get; init; }

    /// <summary>Gets the place of the voice in the pattern or of the channel in the sequence.</summary>
    public int Index { get; init; }

    /// <summary>Gets the steps, or null for a row without steps.</summary>
    public IReadOnlyList<RackCell>? Steps { get; init; }

    /// <summary>Gets how many steps every bar of the pattern has (12, 24 and 32 are written that way in the row).</summary>
    public IReadOnlyList<int> BarSizes { get; init; } = [];

    /// <summary>Gets the notes of a channel as they are written.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the voice or the channel is muted in the song.</summary>
    public bool Mute { get; init; }

    /// <summary>Gets the swing of the voice or the channel itself in percent; null when it has that of its block, or none (a loop).</summary>
    public double? Swing { get; init; }

    /// <summary>Gets the colour of the channel itself (<c>#rrggbb</c>) or of the voice (a name of a tint), or null when it has that of its block.</summary>
    public string? Colour { get; init; }

    /// <summary>Gets the steps of one bar.</summary>
    public int Width { get; init; } = 16;

    /// <summary>Gets what each step is in the song of now, for a row of an older checkpoint; null when there is nothing to compare with.</summary>
    public IReadOnlyList<char>? Now { get; init; }

    /// <summary>Tells whether a step of an older checkpoint is another one now: on or off, or another strength.</summary>
    /// <param name="step">The place in <see cref="Steps"/>.</param>
    /// <returns>True when it is.</returns>
    public bool Differs(int step) => Now is { } now && Steps is { } steps && ChannelRack.Level(steps[step].Value) != ChannelRack.Level(now[step]);

    /// <summary>Gets the bars of the pattern.</summary>
    public int Bars { get; init; } = 1;

    /// <summary>Gets a value indicating whether the channel is a loop, which has no steps to swing.</summary>
    public bool Loop { get; init; }

    /// <summary>Gets the pattern of the sequence that is shown.</summary>
    public string Pattern { get; init; } = string.Empty;

    /// <summary>Gets why the channel is silent because it has no sample or file yet (<see cref="SequencerChannels.NoSound"/>), or null.</summary>
    public string? NoSound { get; init; }

    /// <summary>Gets why the row has no steps.</summary>
    public string Why { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether it is a row inside a block: the mixer strip belongs to the head of the block.</summary>
    public bool Inside => Kind is RackRowKind.Voice or RackRowKind.Channel or RackRowKind.Closed;
}

/// <summary>The pattern that is open in the rack: what the Pattern button and L play.</summary>
/// <param name="Block">The block.</param>
/// <param name="Pattern">The pattern; <see cref="DrumPatternSet.Main"/> for the pattern line of a drums block, as a song of patterns names it.</param>
/// <param name="At">The first bar of the song that plays it, or null when the song never does.</param>
/// <param name="Bars">How long it is.</param>
public sealed record OpenPattern(string Block, string Pattern, int? At, int Bars);

/// <summary>
/// The rows of the channel rack of a whole song: one for every instrument, in the order of the Playlist. A drums block gives a row per voice, a sequencer a row per channel. The web has
/// the same rows in web/lib/rack-model.mjs; both read spec-tests/nectar/rack-rows.json. @ample:rack
/// </summary>
public static class ChannelRackSong
{
    /// <summary>The most rows one block gives; the Patterns view has them all.</summary>
    public const int MostRows = 64;

    /// <summary>Puts beside each step of an older checkpoint what it is in the song of now. A row that is not there any more has no steps now.</summary>
    /// <param name="rows">The rows of the checkpoint.</param>
    /// <param name="now">The rows of now, of the same patterns.</param>
    /// <returns>The rows of the checkpoint.</returns>
    public static IReadOnlyList<RackRow> BesideNow(IReadOnlyList<RackRow> rows, IReadOnlyList<RackRow> now)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(now);
        List<RackRow> left = [.. now.Where(r => r.Steps is not null)];
        return
        [
            .. rows.Select(row =>
            {
                if (row.Steps is not { } steps) return row;
                RackRow? same = left.FirstOrDefault(r => (r.Kind, r.Block, r.Name, r.Pattern) == (row.Kind, row.Block, row.Name, row.Pattern));
                if (same is not null) left.Remove(same);   // two voices with one name: the second is compared with the second
                Dictionary<(int, int), char> there = (same?.Steps ?? []).ToDictionary(c => (c.Bar, c.Step), c => c.Value);
                return row with { Now = [.. steps.Select(c => there.GetValueOrDefault((c.Bar, c.Step), '.'))] };
            }),
        ];
    }

    /// <summary>Gives the rows.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="layout">The lines of the Playlist.</param>
    /// <param name="sequenceOf">Gives the text of the sequence of a sequencer block, or null when it cannot be read.</param>
    /// <param name="patternOf">Gives the pattern of a sequencer block that is chosen, or null for the first.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<RackRow> Rows(AmpleDocument doc, SpecData spec, PlaylistLayout layout, Func<BlockNode, string?> sequenceOf, Func<string, string?>? patternOf = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sequenceOf);
        Dictionary<string, BlockNode> blocks = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks) blocks.TryAdd(b.Name, b);
        List<RackRow> rows = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (PlaylistLine line in layout.Lines)
        {
            foreach (string source in line.Sources.Select(s => s.Block).OfType<string>())
            {
                if (blocks.TryGetValue(source, out BlockNode? node) && seen.Add(source)) rows.AddRange(Of(doc, node, line, blocks, sequenceOf, patternOf, spec));
            }
        }

        foreach (string loose in layout.Loose.Select(l => l.Block))
        {
            if (blocks.TryGetValue(loose, out BlockNode? node) && RouteEdits.IsSound(BlockTemplates.Of(doc, node, spec)) && seen.Add(loose))
            {
                rows.AddRange(Of(doc, node, null, blocks, sequenceOf, patternOf, spec));
            }
        }

        return rows;
    }

    /// <summary>The rows with the colours that the view block of the song gives to voices.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="view">The view block.</param>
    /// <returns>The rows; the same ones when no voice has a colour.</returns>
    public static IReadOnlyList<RackRow> Coloured(IReadOnlyList<RackRow> rows, ViewData view)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(view);
        if (view.Colors.Count == 0) return rows;
        string? Own(RackRow row) => row.Kind == RackRowKind.Voice && view.Colors.TryGetValue(row.Block, out var voices) ? voices.GetValueOrDefault(row.Name) : null;
        return [.. rows.Select(r => Own(r) is { } colour ? r with { Colour = colour } : r)];
    }

    /// <summary>Where the pattern that is open in the rack plays: its first bar in the song, null when the song never plays it.</summary>
    /// <param name="node">The block.</param>
    /// <param name="pattern">The pattern (<c>main</c> for the pattern line of a drums block).</param>
    /// <param name="seq">The sequence of a sequencer, or null.</param>
    /// <returns>The bar.</returns>
    public static int? FirstBar(BlockNode node, string pattern, SequenceFile? seq)
    {
        ArgumentNullException.ThrowIfNull(node);
        int start = node.Parts.Count > 0 ? node.Parts.Min(p => p.At) : 1;
        if (node.Type == "sequencer") return seq?.Clips.Where(c => c.Pattern == pattern).Select(c => (int?)(start + c.At - 1)).Min();
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(node.Parameters.LastOrDefault(p => p.Name == "song")?.Value.Trim().Trim('"'));
        if (sections.Count == 0) return pattern == DrumPatternSet.Main ? start : null;
        return DrumPatternSet.Ranges(sections).Where(r => r.Section.Name == pattern).Select(r => (int?)(start + r.Start - 1)).FirstOrDefault();
    }

    /// <summary>The rows that are drawn for a scroll place, with a few above and below.</summary>
    /// <param name="count">All rows.</param>
    /// <param name="height">The height of a row.</param>
    /// <param name="top">Where the view begins.</param>
    /// <param name="room">The height of the view.</param>
    /// <param name="spare">The rows more on both sides.</param>
    /// <returns>The first row and the one after the last.</returns>
    public static (int First, int Last) Visible(int count, double height, double top, double room, int spare = 8)
    {
        int first = Math.Clamp((int)Math.Floor(top / height) - spare, 0, count), last = Math.Min(count, (int)Math.Ceiling((top + room) / height) + spare);
        return (first, Math.Max(first, last));
    }

    /// <summary>The voices of a pattern with other steps for one of them: a voice that is shorter than the bar is written out over the bar first, as it plays.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="index">The voice.</param>
    /// <param name="cells">The steps, from 0.</param>
    /// <param name="value">What is written there.</param>
    /// <param name="width">The steps of a bar.</param>
    /// <returns>The voices.</returns>
    public static IReadOnlyList<DrumVoice> WithSteps(IReadOnlyList<DrumVoice> voices, int index, IEnumerable<int> cells, char value, int width)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(cells);
        return [.. voices.Select((v, i) =>
        {
            if (i != index) return v;
            char[] steps = StepPatterns.Full(v.Steps, width).ToCharArray();
            foreach (int at in cells.Where(c => c >= 0 && c < steps.Length)) steps[at] = value;
            return v with { Steps = new string(steps), Length = steps.Length };
        })];
    }

    /// <summary>The voices with other strengths on steps that sound; an empty step stays empty.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="index">The voice.</param>
    /// <param name="strengths">The steps, counted from the first one of the pattern, and the strength 1 to 9.</param>
    /// <param name="width">The steps of the pattern.</param>
    /// <returns>The voices.</returns>
    public static IReadOnlyList<DrumVoice> WithStrengths(IReadOnlyList<DrumVoice> voices, int index, IEnumerable<(int At, int Strength)> strengths, int width)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(strengths);
        return [.. voices.Select((v, i) =>
        {
            if (i != index) return v;
            char[] steps = StepPatterns.Full(v.Steps, width).ToCharArray();
            foreach ((int at, int strength) in strengths)
            {
                if (at >= 0 && at < steps.Length && SequenceSteps.IsHit(steps[at])) steps[at] = (char)('0' + Math.Clamp(strength, 1, 9));
            }

            return v with { Steps = new string(steps), Length = steps.Length };
        })];
    }

    /// <summary>The voices of a pattern with another number of steps (twin of withLength in rack-model.mjs): new steps are empty, and what lies behind the end goes.</summary>
    /// <param name="voices">The voices.</param>
    /// <param name="from">The steps of the pattern now.</param>
    /// <param name="to">The steps it gets.</param>
    /// <returns>The voices, and how many hits went.</returns>
    public static (IReadOnlyList<DrumVoice> Voices, int Lost) WithLength(IReadOnlyList<DrumVoice> voices, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(voices);
        int lost = 0;
        List<DrumVoice> next = [];
        foreach (DrumVoice voice in voices)
        {
            string steps = StepPatterns.Full(voice.Steps, from);
            lost += steps.Skip(to).Count(SequenceSteps.IsHit);
            next.Add(voice with { Steps = (steps.Length > to ? steps[..to] : steps).PadRight(to, '.'), Length = to, Rest = string.Empty });
        }

        return (next, lost);
    }

    /// <summary>What the row of a sound without a clip of its own says: short, for the width of the row.</summary>
    /// <param name="node">The block.</param>
    /// <param name="spec">The specification.</param>
    /// <returns>The words.</returns>
    internal static string WithoutClip(BlockNode node, SpecData spec)
    {
        bool plays = spec.Templates.GetValueOrDefault(node.Type)?.Inputs.Any(p => p.Name == "notes") ?? false;
        if (!plays) return "Makes its own sound";
        return node.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes") is { } from ? $"Notes from {from.Block}" : "No notes yet";
    }

    private static List<RackRow> Of(
        AmpleDocument doc, BlockNode node, PlaylistLine? line, Dictionary<string, BlockNode> blocks, Func<BlockNode, string?> sequenceOf, Func<string, string?>? patternOf,
        SpecData spec)
    {
        RackRow head = new(RackRowKind.Block, node.Name, node.Name, node.Type)
        {
            Line = line?.Id,
            // the Playlist ends a line at a mixer with two sounds or more; a mixer with one sound is a step of its line there, and has a strip all the same
            Mixer = line is { Terminal: { } mixer, Port: > 0 } ? (mixer, line.Port - 1) : line is { Terminal: null } ? RouteEdits.TrackOf(doc, spec, node.Name) : null,
        };
        if (node.Type == "drums") return [head, .. Voices(doc, node, head, patternOf?.Invoke(node.Name))];
        if (node.Type == "sequencer") return [head, .. Channels(doc, node, head, sequenceOf(node), patternOf?.Invoke(node.Name))];
        string? clip = line?.NoteSides.FirstOrDefault(s => s.Instrument == node.Name)?.Steps.FirstOrDefault(s => blocks.TryGetValue(s, out BlockNode? step) && step.Type == "midi-clip");
        return [head with { Kind = clip is null ? RackRowKind.Sound : RackRowKind.Notes, Clip = clip }];
    }

    private static RackRow Closed(RackRow head, string name, string why) => head with { Kind = RackRowKind.Closed, Name = name, Why = why };

    /// <summary>
    /// The pattern of a drums block that the rack shows: the chosen one, else the first of its song of patterns, because the plain pattern may not play at all; else the plain one
    /// (<see cref="DrumPatternSet.Main"/>).
    /// </summary>
    /// <param name="node">The drums block.</param>
    /// <param name="chosen">The pattern that was chosen, or null.</param>
    /// <returns>Its name and its grid.</returns>
    public static (string Name, string Grid) DrumPattern(BlockNode node, string? chosen)
    {
        ArgumentNullException.ThrowIfNull(node);
        string? Value(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim();
        (IReadOnlyList<NamedPattern> named, _) = DrumPatternSet.ParsePatterns(Value("patterns"));
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(Value("song"));
        foreach (string? name in new[] { chosen, sections.Count > 0 ? sections[0].Name : null })
        {
            if (name == DrumPatternSet.Main) break;
            if (named.FirstOrDefault(p => p.Name == name) is { } own) return (own.Name, own.Grid);
        }

        return (DrumPatternSet.Main, Value("pattern") is { Length: > 0 } written ? written : "beat-A");
    }

    /// <summary>What a sound becomes that is dropped on the rack (twin of rackDrop in rack-model.mjs; spec-tests/nectar/rack-drop.json).</summary>
    /// <param name="rows">The rows of the rack.</param>
    /// <param name="row">The row under the sound, or null for the empty place.</param>
    /// <param name="path">The file: a path of the project, or pack:...</param>
    /// <returns>Whether the row plays the file from now on, the block that changes (null: a new sequencer), or why it cannot be.</returns>
    public static (bool Replace, string? Block, string? Why) DropOf(IReadOnlyList<RackRow> rows, RackRow? row, string path)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(path);
        if (row is { Kind: RackRowKind.Channel, Steps: not null }) return (true, row.Block, null);
        if (row is { Kind: RackRowKind.Voice })
        {
            return path.StartsWith("pack:", StringComparison.Ordinal)
                ? (false, null, $"{row.Name} is a voice of a drum kit and plays files of the project: drop this sound on the empty place below, then it is a channel")
                : (true, row.Block, null);
        }

        static bool IsSequencer(RackRow r) => r is { Kind: RackRowKind.Block, Type: "sequencer" } or { Kind: RackRowKind.Channel };
        return (false, (row is not null && IsSequencer(row) ? row : rows.FirstOrDefault(IsSequencer))?.Block, null);
    }

    /// <summary>The voice map of a drums block with a file for one voice: <c>voice:folder/sample</c>, entries with ; between them; another entry of the voice goes.</summary>
    /// <param name="map">The map as written, or null.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="file">The file, a path of the project.</param>
    /// <returns>The map, or null for a file that is in no folder.</returns>
    public static string? WithMapEntry(string? map, string voice, string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        int slash = file.LastIndexOf('/'), dot = file.LastIndexOf('.');
        if (slash <= 0 || dot <= slash) return null;
        IEnumerable<string> kept = (map ?? string.Empty).Trim().Trim('"').Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(e => !e.StartsWith(voice + ":", StringComparison.OrdinalIgnoreCase));
        return string.Join(';', kept.Append($"{voice}:{file[..dot]}"));
    }

    private static List<RackRow> Voices(AmpleDocument doc, BlockNode node, RackRow head, string? chosen)
    {
        string? Value(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
        List<string> formulas = [.. node.Parameters.Where(p => p.Value.TrimStart().StartsWith('=') || DrumHelpers.IsVoiceLine(p.Value)).Select(p => p.Name)];
        if (formulas.Count > 0) return [Closed(head, string.Join(", ", formulas), "These voices are written as formulas. Open the Patterns view to bake them to steps.")];
        int width = StepPatterns.StepsOfBlock(Value("steps"), SongPlaces.BeatsOf(doc.Project, node)), version = AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project));
        (string open, string text) = DrumPattern(node, chosen);
        int wide = StepPatterns.GridWidth(text, width, version);   // every bar of the pattern
        (IReadOnlyList<DrumVoice> voices, _, string? error) = StepPatterns.ParseDrums(text, wide, version);
        if (error is not null) return [Closed(head, "pattern", $"The pattern cannot be shown as steps: {error}.")];
        List<RackRow> rows = [.. voices.Take(MostRows).Select((v, i) => head with
        {
            Kind = RackRowKind.Voice,
            Name = v.Name,
            Pattern = open,
            Index = i,
            Mute = v.Mute,
            Swing = v.Swing >= 0 ? v.Swing : null,
            Width = width,
            Bars = wide / width,
            BarSizes = [.. Enumerable.Repeat(width, wide / width)],
            Steps = [.. StepPatterns.Full(v.Steps, wide).Select((c, s) => new RackCell(s / width, s % width, c))],
        })];
        if (voices.Count > MostRows) rows.Add(Closed(head, $"{voices.Count - MostRows} more", "The Patterns view shows every voice."));
        return rows;
    }

    private static List<RackRow> Channels(AmpleDocument doc, BlockNode node, RackRow head, string? text, string? chosen)
    {
        SequenceFile? seq = null;
        try
        {
            if (text is not null) seq = SequenceFile.Parse(text);
        }
        catch (AmpleException)
        {
            // the row says that it cannot be read
        }

        if (seq is null) return [Closed(head, "sequence", "This sequence cannot be read here. Open the sequencer to see what is wrong.")];
        SeqPattern? pattern = seq.Patterns.FirstOrDefault(p => p.Name == chosen) ?? seq.Patterns.FirstOrDefault();
        if (pattern is null || seq.Channels.Count == 0) return [Closed(head, "empty", "This sequencer has no channel or no pattern yet. Open it to add one.")];
        IReadOnlyDictionary<string, string> written = seq.RowsOf(pattern);
        int width = SequenceSteps.PerBar(SongPlaces.BeatsOf(doc.Project, node));
        return [.. seq.Channels.Take(MostRows).Select((c, i) =>
        {
            string row = written.GetValueOrDefault(c.Name, string.Empty);
            IReadOnlyList<string> bars = c.Type == "drum" ? SequenceSteps.BarsOfRow(row, pattern.Bars, width) : [];
            return head with
            {
                Kind = RackRowKind.Channel,
                Name = c.Name,
                Index = i,
                Pattern = pattern.Name,
                Bars = pattern.Bars,
                Mute = SequenceReads.IsMuted(c),
                Swing = c.Get(SequencerSwing.Word).Length > 0 && SequencerSwing.Of(null, c.Get(SequencerSwing.Word)) is { } own ? own / 100.0 : null,
                Loop = c.Type == "loop",
                Colour = c.Get("color") is { Length: > 0 } colour ? colour : null,
                NoSound = SequencerChannels.NoSound(c)?.Tip,
                Width = width,
                BarSizes = [.. bars.Select(b => b.Length)],
                Steps = c.Type == "drum" ? [.. bars.SelectMany((bar, at) => bar.Select((v, s) => new RackCell(at, s, v)))] : null,
                Text = c.Type == "drum" ? string.Empty : row,
            };
        })];
    }
}
