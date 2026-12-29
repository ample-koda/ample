using System.Globalization;
using System.Text;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What an import makes of a module.</summary>
public enum TrackerImportMode
{
    /// <summary>A block that plays the file as it is.</summary>
    Original,

    /// <summary>A block that plays a text made of the file, which can be edited.</summary>
    Edit,

    /// <summary>A midi-clip and a sampler for every instrument.</summary>
    Tracks,

    /// <summary>Nothing: a person only looks.</summary>
    Inspect,
}

/// <summary>Which outputs a new tracker block gets.</summary>
public enum TrackerImportLanes
{
    /// <summary>The mix alone.</summary>
    None,

    /// <summary>One for each channel; more than eight channels share them, side by side.</summary>
    Channels,

    /// <summary>One for each instrument that is played, up to eight; the eighth takes the rest when there are more.</summary>
    Instruments,
}

/// <summary>The choices of an import.</summary>
/// <param name="Mode">What it makes.</param>
/// <param name="Subsong">The order list that plays, from 1; 0 makes a block for each of them.</param>
/// <param name="Lanes">The outputs of the block.</param>
/// <param name="TakeTempo">Whether the song gets the tempo and the meter of the module.</param>
/// <param name="Inline">For <see cref="TrackerImportMode.Edit"/>: the text goes into the song instead of a file; samples are files in both cases.</param>
public sealed record TrackerImportOptions(
    TrackerImportMode Mode = TrackerImportMode.Original, int Subsong = 1, TrackerImportLanes Lanes = TrackerImportLanes.None, bool TakeTempo = false, bool Inline = false)
{
    /// <summary>Reads the words of the command line, a request or a dialog.</summary>
    /// <param name="mode">original, edit, tracks or inspect; empty is original.</param>
    /// <param name="subsong">A number from 1, <c>all</c>, or empty for the first.</param>
    /// <param name="lanes">none, channels or instruments; empty is none.</param>
    /// <param name="takeTempo">Whether the tempo is taken over.</param>
    /// <param name="inline">Whether the text goes into the song.</param>
    /// <param name="problem">What is wrong, or null.</param>
    /// <returns>The choices, or null.</returns>
    public static TrackerImportOptions? Read(string? mode, string? subsong, string? lanes, bool takeTempo, bool inline, out string? problem)
    {
        problem = null;
        TrackerImportMode? m = (mode ?? string.Empty) switch
        {
            "" or "original" => TrackerImportMode.Original,
            "edit" => TrackerImportMode.Edit,
            "tracks" => TrackerImportMode.Tracks,
            "inspect" => TrackerImportMode.Inspect,
            _ => null,
        };
        TrackerImportLanes? l = (lanes ?? string.Empty) switch
        {
            "" or "none" => TrackerImportLanes.None,
            "channels" => TrackerImportLanes.Channels,
            "instruments" => TrackerImportLanes.Instruments,
            _ => null,
        };
        int number = 1;
        if (subsong == "all") number = 0;
        else if (!string.IsNullOrEmpty(subsong) && (!int.TryParse(subsong, NumberStyles.None, CultureInfo.InvariantCulture, out number)
            || number < 1)) problem = "The subsong is a number from 1, or all.";
        if (m is null) problem = "The mode is original, edit, tracks or inspect.";
        else if (l is null) problem = "The lanes are none, channels or instruments.";
        return problem is null ? new TrackerImportOptions(m!.Value, number, l!.Value, takeTempo, inline) : null;
    }
}

/// <summary>A module that is going to be imported.</summary>
/// <param name="FileName">Its file name, without a folder.</param>
/// <param name="InProject">Its path when it is a file of the project already, or null.</param>
/// <param name="Bytes">The file.</param>
/// <param name="Module">What was read from it.</param>
public sealed record TrackerImportSource(string FileName, string? InProject, byte[] Bytes, TrackerModule Module);

/// <summary>What an import makes; nothing of it is written yet.</summary>
/// <param name="Song">The new text of the song, or null when it stays as it is.</param>
/// <param name="Files">The new files, by their path in the project.</param>
/// <param name="Lost">What does not translate, one sentence each.</param>
/// <param name="Blocks">The new blocks, the most important first.</param>
/// <param name="Problem">Why nothing can be made, or null.</param>
public sealed record TrackerImportResult(
    string? Song, IReadOnlyList<(string Path, byte[] Bytes)> Files, IReadOnlyList<string> Lost, IReadOnlyList<string> Blocks, string? Problem = null);

/// <summary>
/// Brings a module into a song: the same for the Studio, the server, the command line and the assistant. It only works out the text and the files; the caller writes the files
/// first (<see cref="TrackerNewFiles.Write"/>, all or none) and then the song.
/// </summary>
/// <param name="parse">Reads a song.</param>
/// <param name="spec">The block types.</param>
public sealed class TrackerImporter(Func<string, AmpleDocument> parse, SpecData spec)
{
    /// <summary>The folder for modules and their texts.</summary>
    public const string Folder = "trackers";

    // a clip note names one of the 16 MIDI channels, so an instrument on more channels of the module cannot keep them apart
    private const int MostClipChannels = 16;

    private const int MostLanes = 8;

    /// <summary>Works out an import.</summary>
    /// <param name="source">The module.</param>
    /// <param name="options">The choices.</param>
    /// <param name="song">The text of the song, or null for a new one.</param>
    /// <param name="free">Gives a path that no file has yet (<see cref="TrackerNewFiles.Free"/>).</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song and the files, or why there are none.</returns>
    public TrackerImportResult Import(TrackerImportSource source, TrackerImportOptions options, string? song, Func<string, string?> free, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(free);
        TrackerModule module = source.Module;
        int count = Math.Max(1, module.Sequences.Length);
        if (options.Subsong > count) return Refused($"The module has {count} order {(count == 1 ? "list" : "lists")}; there is no number {options.Subsong}.");
        if (options.Mode == TrackerImportMode.Inspect) return new TrackerImportResult(null, [], [], []);
        string stem = TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(source.FileName));
        string text = song ?? NewSong(module.Title.Length > 0 ? module.Title : stem);
        List<string> lost = [];
        if (options.TakeTempo || song is null)
        {
            (text, string? problem) = WithTempo(text, module, Math.Max(1, options.Subsong), lost, token);
            if (problem is not null) return Refused(problem);
        }

        if (options.Mode == TrackerImportMode.Tracks) return Tracks(source, options, text, stem, free, lost, token);
        List<(string Path, byte[] Bytes)> files = [];
        string body;
        if (options.Mode == TrackerImportMode.Original)
        {
            string? path = source.InProject ?? free($"{Folder}/{stem}{Path.GetExtension(source.FileName).ToLowerInvariant()}");
            if (path is null) return Refused("There are too many files with this name.");
            if (source.InProject is null) files.Add((path, source.Bytes));
            body = $"  file {Written(path)}\n";
        }
        else
        {
            (string Text, string Path)? made = Editable(module, stem, options.Inline, free, files, token);
            if (made is not { } text2) return Refused("There are too many files with this name.");
            body = options.Inline ? Source(text2.Text) : $"  file {Written(text2.Path)}\n";
        }

        List<string> blocks = [];
        TrackerSongActions actions = new(parse, spec);
        foreach (int number in options.Subsong == 0 ? Enumerable.Range(1, count) : [options.Subsong])
        {
            AmpleDocument doc = parse(text);
            string name = TrackerSongActions.FreeName(doc, count > 1 && options.Subsong == 0 ? $"{stem}_{number.ToString(CultureInfo.InvariantCulture)}" : stem);
            IReadOnlyList<string> lanes = Lanes(module, options.Lanes);
            // a block counts its subsongs from 0
            string lines = (number > 1 ? $"  subsong {(number - 1).ToString(CultureInfo.InvariantCulture)}\n" : string.Empty)
                + (lanes.Count > 0 ? "  lanes " + string.Join(' ', lanes.Select((l, i) => $"lane{(i + 1).ToString(CultureInfo.InvariantCulture)}={l}")) + "\n" : string.Empty);
            // the source of a text comes last, so the settings of the block can be seen
            string inside = options is { Mode: TrackerImportMode.Edit, Inline: true } ? lines + body : body + lines;
            EditResult added = Edits.InsertBlocks(doc, $"tracker {Edits.Quote(name)} {{\n{inside}}}");
            if (!added.Ok) return Refused(added.Error!);
            text = Edits.Apply(text, added.Edits);
            foreach (string output in lanes.Count == 0 ? ["audio"] : lanes.Select((_, i) => "lane" + (i + 1).ToString(CultureInfo.InvariantCulture)))
            {
                TrackerSongAction wired = actions.ToMaster(text, name, [], [], output);
                text = wired.Song ?? text;
                lost.AddRange(wired.Lost.Where(l => !lost.Contains(l)));
            }

            blocks.Add(name);
        }

        return new TrackerImportResult(text, files, lost, blocks);
    }

    /// <summary>The text of a module and its samples as new files of the project: what "Make it editable" writes.</summary>
    /// <param name="module">The module.</param>
    /// <param name="stem">The name, without an extension.</param>
    /// <param name="inline">Whether the text goes into a song: then only the samples are files.</param>
    /// <param name="free">Gives a path that no file has.</param>
    /// <param name="files">Gets the files.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The text and its path (empty inside a song), or null when there are too many files with this name.</returns>
    public static (string Text, string Path)? Editable(
        TrackerModule module, string stem, bool inline, Func<string, string?> free, List<(string Path, byte[] Bytes)> files, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(files);
        if (free($"{Folder}/{stem}.ampletracker") is not { } path) return null;
        // the folder of the samples has the name of the text; a folder of that name that is there already gets another one
        if (free(path[..^".ampletracker".Length]) is not { } samples) return null;
        TrackerExtract made = TrackerImport.ToText(module, inline ? samples : samples[(Folder.Length + 1)..], token);
        foreach ((string file, byte[] bytes) in made.Files) files.Add((inline ? file : $"{Folder}/{file}", bytes));
        if (!inline) files.Add((path, Encoding.UTF8.GetBytes(made.Text)));
        return (made.Text, inline ? string.Empty : path);
    }

    /// <summary>The lines of <c>source { }</c> inside a block.</summary>
    /// <param name="text">The text of the module.</param>
    /// <returns>The lines, with the indent they have in a song.</returns>
    public static string Source(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder all = new("  source {\n");
        foreach (string line in text.Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd().Split('\n'))
        {
            if (line.Length > 0) all.Append("    ").Append(line);
            all.Append('\n');
        }

        return all.Append("  }\n").ToString();
    }

    /// <summary>The song with the tempo and the meter of a module.</summary>
    /// <param name="song">The song.</param>
    /// <param name="module">The module.</param>
    /// <param name="subsong">The order list, from 1.</param>
    /// <param name="lost">Gets what the line of the song cannot say.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song, and why it could not be changed or null.</returns>
    public (string Song, string? Problem) WithTempo(string song, TrackerModule module, int subsong, List<string> lost, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(lost);
        if (TrackerSongTimeline.Of(module, subsong, spec.MinTempo, spec.MaxTempo, token) is not { } wanted) return (song, null);
        AmpleDocument doc = parse(song);
        if (doc.Project is not { } project || project.Line < 0 || project.Line >= doc.Lines.Count) return (song, "The song has no composition line for the tempo.");
        if (wanted.Clamped) lost.Add($"A part of the module is slower or faster than a song can be ({Show(spec.MinTempo)} to {Show(spec.MaxTempo)} bpm).");
        IReadOnlyList<TimelineEntry> later = wanted.Entries;
        if (later.Count > 0 && AmpleVersions.Of(project) < AmpleVersions.TimelineFrom)
        {
            lost.Add($"The module changes its tempo or its meter {later.Count} times. A song takes that over from ample {AmpleVersions.TimelineFrom} on; this one keeps the first tempo.");
            later = [];
        }
        else if (wanted.Thinned)
        {
            string off = wanted.WorstMilliseconds.ToString("0.#", CultureInfo.InvariantCulture);
            lost.Add($"The module changes its tempo more often than a song can. The song follows it at bar lines; a row lies at most {off} ms from its place.");
        }

        EditResult made = TimelineEdits.All(doc, spec, later, wanted.Tempo, wanted.Meter);
        return made.Ok ? (Edits.Apply(song, made.Edits), null) : (song, made.Error);
    }

    /// <summary>The tempo a person counts and the beats of a bar, from the first pattern that plays.</summary>
    /// <param name="module">The module.</param>
    /// <param name="subsong">The order list, from 1.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The bpm, the beats of a bar and how often the tempo changes; null for a module without rows.</returns>
    public static (double Bpm, int Beats, int Changes)? Tempo(TrackerModule module, int subsong, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(module);
        TrackerPlan plan = TrackerPlayer.Prepare(module, new TrackerPlayOptions { Sequence = subsong - 1 }, TrackerLimits.Default, token);
        TrackerProjection notes = TrackerNotes.Project(plan, new TrackerNoteOptions(), token);
        if (notes.Tempo.Count == 0) return null;
        TrackerPattern? first = null;
        if (subsong <= module.Sequences.Length)
        {
            first = module.Sequences[subsong - 1].Orders.Where(o => o < module.Patterns.Length).Select(o => module.Patterns[o]).FirstOrDefault();
        }

        int beat = first is { RowsPerBeat: > 0 } ? first.RowsPerBeat : module.Profile.RowsPerBeat, measure = first is { RowsPerMeasure: > 0 } ? first.RowsPerMeasure : module.Profile.RowsPerMeasure;
        int beats = beat > 0 && measure % beat == 0 ? Math.Clamp(measure / beat, 1, 16) : 4;
        int changes = notes.Tempo.Skip(1).Where((t, i) => t.TempoTenThousandths != notes.Tempo[i].TempoTenThousandths).Count();
        return (notes.Tempo[0].TempoTenThousandths / 10000.0, beats, changes);
    }

    // a clip and a sampler for every instrument that plays
    private TrackerImportResult Tracks(
        TrackerImportSource source, TrackerImportOptions options, string song, string stem, Func<string, string?> free, List<string> lost, CancellationToken token)
    {
        TrackerModule module = source.Module;
        ProjectInfo? project = parse(song).Project;
        int subsong = Math.Max(1, options.Subsong);
        if (options.Subsong == 0 && module.Sequences.Length > 1) lost.Add("Only the first order list is made into tracks.");
        TrackerPlan plan = TrackerPlayer.Prepare(module, new TrackerPlayOptions { Sequence = subsong - 1 }, TrackerLimits.Default, token);
        double beats = project?.BeatsPerBar ?? 4;
        // bars of one length with whole beats: the module counts them itself; else its notes are placed on the clock of the song
        SongClock clock = SongClock.Of(project, TrackerSongNotes.Rate);
        bool ruled = clock.IsConstant && beats == Math.Floor(beats);
        TrackerProjection notes = TrackerNotes.Project(plan, new TrackerNoteOptions
        {
            Ppq = ruled ? TrackerSongNotes.Ppq : TrackerSongNotes.Rate,
            BeatsPerBar = ruled ? (int)beats : TrackerSongNotes.RulerBeats,
            TempoTenThousandths = ruled ? (int)Math.Round((project?.Tempo ?? 120) * 10000) : TrackerSongNotes.RulerTempo,
        }, token);
        foreach (TrackerLoss loss in notes.Losses) lost.Add($"{loss.What} ({loss.Count.ToString(CultureInfo.InvariantCulture)})");
        List<(string Path, byte[] Bytes)> files = [];
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        if (free($"{Folder}/{stem}-samples") is not { } folder) return Refused("There are too many files with this name.");
        TrackerSongActions actions = new(parse, spec);
        List<string> blocks = [];
        double bar = 60.0 / (project?.Tempo ?? 120) * beats;
        int tie = 2_000_000;   // the module numbers its notes from 1 up
        int bars = ruled ? (int)Math.Max(1, Math.Ceiling(plan.LengthFrames / 44100.0 / bar)) : clock.BarAt(Math.Max(1, plan.LengthFrames) - 1);
        foreach (IGrouping<int, TrackerNoteTrack> one in notes.Tracks.Where(t => t.Instrument > 0).GroupBy(t => t.Instrument).OrderBy(g => g.Key))
        {
            token.ThrowIfCancellationRequested();
            // a note keeps its channel, so that a new note meets the ones before it there and not those of another channel
            int[] channels = [.. one.Select(t => t.Channel).Distinct().Order()];
            bool perChannel = channels.Length <= MostClipChannels;
            IEnumerable<string> entries = one
                .SelectMany(t => (ruled ? t.ClipText : TrackerSongNotes.Place(t.ClipText, clock, () => tie--))
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => channels.Length > 1 && perChannel ? OnChannel(e, Array.IndexOf(channels, t.Channel)) : e))
                .OrderBy(Place);
            string lines = $"  ppq {N(TrackerSongNotes.Ppq)}\n  notes \"{string.Join(' ', entries)}\"\n  bars {bars.ToString(CultureInfo.InvariantCulture)}\n";
            TrackerSongAction made = actions.MakeSampler(song, stem, module, one.Key, folder, wanted => Untaken(wanted, taken, free), lines, perChannel, true);
            if (made.Song is null)
            {
                lost.Add($"Instrument {one.Key.ToString(CultureInfo.InvariantCulture)}: {made.Problem}");
                continue;
            }

            song = made.Song;
            files.AddRange(made.Files);
            blocks.Add(made.Block);
            lost.AddRange(made.Lost.Select(l => $"{made.Block}: {l}"));
        }

        return blocks.Count == 0 ? Refused("No instrument of this module plays a sample.") : new TrackerImportResult(song, files, lost, blocks);
    }

    // the entry "bar:tick:length:pitch:velocity;..." with a channel (and bank 0, program 0) behind its velocity
    private static string OnChannel(string entry, int channel)
    {
        int more = entry.IndexOf(';', StringComparison.Ordinal);
        string note = more < 0 ? entry : entry[..more], rest = more < 0 ? string.Empty : entry[more..];
        return $"{note}:{channel.ToString(CultureInfo.InvariantCulture)}:0:0{rest}";
    }

    // several instruments can have a sample of the same name; none of them is on the disk yet
    private static string? Untaken(string wanted, HashSet<string> taken, Func<string, string?> free)
    {
        string stem = wanted[..wanted.LastIndexOf('.')], extension = wanted[stem.Length..];
        for (int i = 1; i < 1000; i++)
        {
            string? path = free(i == 1 ? wanted : $"{stem}-{i.ToString(CultureInfo.InvariantCulture)}{extension}");
            if (path is null) return null;
            if (taken.Add(path)) return path;
        }

        return null;
    }

    // bar and tick of an entry "bar:tick:..."
    private static (long Bar, long Tick) Place(string entry)
    {
        string[] parts = entry.Split(':', 3);
        long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long bar);
        long.TryParse(parts.Length > 1 ? parts[1] : "0", NumberStyles.None, CultureInfo.InvariantCulture, out long tick);
        return (bar, tick);
    }

    /// <summary>The values of <c>lanes</c> for a choice, in their order.</summary>
    /// <param name="module">The module.</param>
    /// <param name="choice">The choice.</param>
    /// <returns>What each lane carries; empty for the mix alone.</returns>
    public static IReadOnlyList<string> Lanes(TrackerModule module, TrackerImportLanes choice)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (choice == TrackerImportLanes.Channels)
        {
            int channels = module.Channels.Length, lanes = Math.Min(MostLanes, channels);
            List<string> all = [];
            for (int i = 0; i < lanes; i++)
            {
                int from = (i * channels / lanes) + 1, to = (i + 1) * channels / lanes;
                all.Add(from == to ? N(from) : $"{N(from)}..{N(to)}");
            }

            return all;
        }

        if (choice == TrackerImportLanes.Instruments)
        {
            List<int> used = [.. module.Patterns.SelectMany(p => p.Cells).Select(c => (int)c.Instrument).Where(i => i > 0).Distinct().Order()];
            return used.Count <= MostLanes ? [.. used.Select(i => "ins:" + N(i))] : [.. used.Take(MostLanes - 1).Select(i => "ins:" + N(i)), "rest"];
        }

        return [];
    }

    /// <summary>A new song with a mixer and a master.</summary>
    /// <param name="title">The title.</param>
    /// <returns>The text.</returns>
    public static string NewSong(string title)
    {
        string name = new([.. (title ?? string.Empty).Where(c => !char.IsControl(c) && c is not ('"' or '\\' or '{' or '}'))]);
        name = name.Trim().Length == 0 ? "module" : name.Trim();
        string line = $"composition \"{name}\" {{ {AmpleVersions.Stated}  tempo 125  master-seed 1 }}";
        return line + "\n\nmixer mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
    }

    internal static string Written(string path) =>
        path.All(c => char.IsAsciiLetterOrDigit(c) || "_./:@+-".Contains(c, StringComparison.Ordinal)) ? path : System.Text.Json.JsonSerializer.Serialize(path);

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Show(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static TrackerImportResult Refused(string problem) => new(null, [], [], [], problem);
}
