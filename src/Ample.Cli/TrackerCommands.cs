using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Cli;

/// <summary>
/// The <c>ample tracker</c> commands: what is in a module, taking one in, changing one, writing one out. Everything that decides something is in Ample.Engine.Tracker, which the
/// Studio, the server and the assistant use too; here are only the words, the files and the exit code: 0 done, 1 refused or errors found, 2 an export with losses that were not
/// accepted.
/// </summary>
internal static partial class TrackerCommands
{
    /// <summary>The exit code of an export whose losses nobody accepted.</summary>
    internal const int LossesNotAccepted = 2;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static Command Create(TextWriter output) => new("tracker", "Tracker music: MOD, S3M, XM, IT and MPTM modules, .ampletracker text and tracker blocks in a song.")
    {
        Info(output), Check(output), Import(output), Notes(output), Export(output), Render(output), Extract(output), Embed(output), Timeline(output), Diff(output), Set(output), Fmt(output),
    };

    /// <summary>Whether a path is the text of a tracker.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for <c>.ampletracker</c>.</returns>
    internal static bool IsText(string path) => path.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);

    private static Command Info(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<string?> block = Block(), root = Root();
        Option<bool> json = AsJson();
        Command command = new("info", "Shows what is in a module: its songs, channels, instruments, samples and what is missing.") { file, block, json, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            (_, TrackerTarget target) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            if (parse.GetValue(json)) output.WriteLine(JsonSerializer.Serialize(TrackerReport.Info(target, token), Json));
            else WriteInfo(output, target, token);
            return 0;
        })));
        return command;
    }

    private static void WriteInfo(TextWriter output, TrackerTarget target, CancellationToken token)
    {
        TrackerLoaded loaded = target.Loaded;
        TrackerModule m = loaded.Module;
        TrackerFacts facts = TrackerFacts.Of(m, loaded.Sniff, loaded.Issues, token);
        output.WriteLine($"{(facts.Title.Length > 0 ? TrackerReport.Clean(facts.Title) : "(no title)")}  {target.Path}{(target.InSong ? "  block " + target.Block.Name : string.Empty)}");
        output.WriteLine($"format       {facts.Format}, plays as {facts.Profile}{(facts.Certain ? string.Empty : " (a guess)")}");
        if (facts.MadeWith.Length > 0) output.WriteLine($"made with    {TrackerReport.Clean(facts.MadeWith)}");
        TrackerSummary s = facts.Summary;
        output.WriteLine($"channels     {N(s.Channels)}");
        output.WriteLine($"patterns     {N(s.Patterns)}");
        output.WriteLine($"instruments  {N(s.Instruments)}");
        output.WriteLine($"samples      {N(s.Samples)} ({s.SampleBytes.ToString(CultureInfo.InvariantCulture)} bytes)");
        if (s.Opl > 0) output.WriteLine($"fm sounds    {N(s.Opl)}");
        if (s.Tunings > 0) output.WriteLine($"tunings      {N(s.Tunings)}");
        foreach (TrackerSubsong song in facts.Subsongs)
        {
            string name = song.Name.Length > 0 ? " \"" + TrackerReport.Clean(song.Name) + "\"" : string.Empty;
            string changes = song.TempoChanges > 0 ? $", {N(song.TempoChanges)} tempo changes" : string.Empty;
            output.WriteLine($"subsong {N(song.Number)}{name}  {N(song.Orders)} orders, {TrackerFacts.Time(song.Seconds)}, {song.Bpm.ToString("0.###", CultureInfo.InvariantCulture)} bpm{changes}");
        }

        for (int i = 0; i < m.Instruments.Length; i++) output.WriteLine($"instrument {N(i + 1)}  {TrackerReport.Clean(m.Instruments[i].Name)}");
        for (int i = 0; i < m.Samples.Length; i++)
        {
            TrackerSample sample = m.Samples[i];
            string what = sample.Opl is not null ? "fm" : $"{sample.Frames.ToString(CultureInfo.InvariantCulture)} frames";
            output.WriteLine($"sample {N(i + 1)}  {TrackerReport.Clean(sample.Name)}  {what}{(sample.Missing ? "  missing" : string.Empty)}");
        }

        foreach (TrackerPluginNeed plugin in TrackerDependencies.Plugins(m)) output.WriteLine($"plugin {N(plugin.Slot)}  {TrackerReport.Clean(plugin.Name)} ({plugin.Format})");
        foreach (TrackerMissingSample missing in loaded.Missing) output.WriteLine($"missing: {TrackerReport.Clean(missing.Sentence)}");
        foreach (TrackerIssue issue in loaded.Issues.Where(i => i.Severity != TrackerSeverity.Info)) output.WriteLine($"{Word(issue.Severity)}: {TrackerReport.Clean(issue.Message)} ({issue.Code})");
        if (m.Message.Length > 0) output.WriteLine("message:\n" + TrackerReport.Clean(m.Message, lines: true));
    }

    private static Command Check(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<bool> strict = new("--strict") { Description = "A warning is an error too." };
        Option<bool> json = AsJson();
        Option<string?> root = Root();
        Command command = new("check", "Reads a tracker text or a module and lists every problem with its line and column; exit code 1 when there are errors.") { file, strict, json, root };
        command.SetAction((parse, token) => Task.FromResult(CheckFile(output, parse.GetValue(file)!, parse.GetValue(strict), parse.GetValue(json), token)));
        return command;
    }

    /// <summary>Checks a tracker file, also for <c>ample check</c>.</summary>
    /// <param name="output">Gets the lines.</param>
    /// <param name="path">The file.</param>
    /// <param name="strict">Whether a warning is an error.</param>
    /// <param name="json">Whether the list is JSON.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The exit code.</returns>
    internal static int CheckFile(TextWriter output, string path, bool strict, bool json, CancellationToken token) => Say(output, () =>
    {
        if (IsSong(path)) throw new AmpleException("AMP5458", "This is a song. Its trackers are checked with it: ample check.");
        (_, TrackerTarget target) = Open(path, null, token);
        TrackerLoadResult load = target.Document.Load;
        List<Found> all = [];
        foreach (TrackerIssue issue in load.Issues)
        {
            (int line, int column, _) = issue.Place.Line > 0 ? TrackerPreflight.InText(issue, load.Fill) : (-1, -1, -1);
            all.Add(new Found(issue.Code, Word(issue.Severity), line + 1, column + 1, TrackerReport.Clean(issue.Message), issue.Fix));
        }

        if (load.Loaded is null && !all.Any(i => i.Severity == "error"))
        {
            all.Add(new Found(load.Code ?? "AMP5810", "error", 0, 0, TrackerReport.Clean(load.Message ?? "It cannot be read."), null));
        }

        foreach (TrackerMissingSample missing in load.Loaded?.Missing ?? []) all.Add(new Found(missing.Code, "error", 0, 0, TrackerReport.Clean(missing.Sentence), null));
        if (json) output.WriteLine(JsonSerializer.Serialize(all, Json));
        else
        {
            foreach (Found f in all)
            {
                output.WriteLine($"{path}{(f.Line > 0 ? $":{N(f.Line)}:{N(Math.Max(1, f.Col))}" : string.Empty)}: {f.Severity} {f.Code} {f.Message}");
                if (!string.IsNullOrEmpty(f.Hint)) output.WriteLine($"  hint: {f.Hint}");
            }

            int errors = all.Count(f => f.Severity == "error");
            output.WriteLine(all.Count == 0 ? $"{path}: no problems" : $"{path}: {N(errors)} error(s), {N(all.Count - errors)} other(s)");
        }

        return all.Any(f => f.Severity == "error" || (strict && f.Severity == "warning")) ? 1 : 0;
    });

    private static Command Notes(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<string?> block = Block(), root = Root();
        Option<string?> midi = new("--midi") { Description = "Write the notes to this MIDI file, with the tempo changes of the module." };
        Option<bool> clip = new("--clip") { Description = "Print each track as the text of a midi-clip block." };
        Option<bool> force = Force();
        Option<int?> subsong = Subsong();
        Command command = new("notes", "Shows the notes of a module as tracks: one per channel and instrument.") { file, block, midi, clip, force, subsong, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            (Place place, TrackerTarget opened) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            TrackerTarget target = WithSubsong(opened, parse.GetValue(subsong));
            TrackerPlan plan = TrackerReport.PlanOf(target, 44_100, token);
            if (parse.GetValue(midi) is { } to)
            {
                TrackerMidiFile made = TrackerMidi.Write(plan, token);
                string full = NewFile(place, target, to, parse.GetValue(force));
                Save(full, made.Bytes);
                output.WriteLine($"{N(made.Notes)} notes written to {to}");
                foreach (string lost in made.Lost) output.WriteLine("lost: " + lost);
                return 0;
            }

            TrackerProjection all = TrackerNotes.Project(plan, new TrackerNoteOptions(), token);
            foreach (TrackerNoteTrack track in all.Tracks)
            {
                string name = TrackerReport.Clean(track.Name);
                if (!parse.GetValue(clip))
                {
                    int count = track.ClipText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                    output.WriteLine($"channel {N(track.Channel)}, instrument {N(track.Instrument)}  {name}  {N(count)} notes");
                    continue;
                }

                string title = TrackerNewFiles.SafeStem($"ch{N(track.Channel)}-{name}");
                output.WriteLine($"midi-clip {Edits.Quote(title)} {{\n  ppq {N(track.Ppq)}\n  notes \"{track.ClipText}\"\n}}");
            }

            if (all.Tracks.Count == 0) output.WriteLine("No notes play.");
            foreach (TrackerLoss loss in all.Losses) output.WriteLine($"{(parse.GetValue(clip) ? "# " : string.Empty)}lost: {TrackerExporter.Line(loss)}");
            return 0;
        })));
        return command;
    }

    private static Command Timeline(TextWriter output)
    {
        Argument<string> file = Music("file");
        Option<string?> block = Block(), root = Root();
        Option<bool> json = AsJson();
        Option<int?> subsong = Subsong();
        Option<int> page = new("--page") { Description = $"With --json: the page of {N(TrackerReport.PageRows)} rows, from 0.", DefaultValueFactory = _ => 0 };
        Option<int> rate = new("--rate") { Description = "Frames per second.", DefaultValueFactory = _ => 44_100 };
        Command command = new("timeline", "Lists every row that plays with its frame, speed and tempo.") { file, block, json, subsong, page, rate, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            int hertz = RateOf(parse.GetValue(rate));
            (_, TrackerTarget opened) = Open(parse.GetValue(file)!, parse.GetValue(block), token);
            TrackerTarget target = WithSubsong(opened, parse.GetValue(subsong));
            if (parse.GetValue(json))
            {
                output.WriteLine(JsonSerializer.Serialize(TrackerReport.Timeline(target, hertz, parse.GetValue(page), token), Json));
                return 0;
            }

            TrackerPlan plan = TrackerReport.PlanOf(target, hertz, token);
            output.WriteLine("frame  order  pattern:row  speed  tempo");
            foreach (TrackerRowTime row in TrackerTimeline.Rows(plan, token))
            {
                string tempo = (row.TempoTenThousandths / 10_000.0).ToString("0.####", CultureInfo.InvariantCulture);
                output.WriteLine($"{row.Frame.ToString(CultureInfo.InvariantCulture)}  {N(row.Order)}  {N(row.Pattern)}:{N(row.Row)}  {N(row.Speed)}  {tempo}");
            }

            output.WriteLine($"{plan.LengthFrames.ToString(CultureInfo.InvariantCulture)} frames at {N(hertz)} Hz");
            return 0;
        })));
        return command;
    }

    private static Command Diff(TextWriter output)
    {
        Argument<string> a = new("a") { Description = "A module or an .ampletracker file." };
        Argument<string> b = new("b") { Description = "The file it is compared with." };
        Option<string?> root = Root();
        Command command = new("diff", "Compares two modules as music, whatever their formats; exit code 1 when they differ.") { a, b, root };
        command.SetAction((parse, token) => Task.FromResult(Say(output, () =>
        {
            (_, TrackerTarget one) = Open(parse.GetValue(a)!, null, token);
            (_, TrackerTarget two) = Open(parse.GetValue(b)!, null, token);
            IReadOnlyList<(TrackerPlace Place, string What)> all = TrackerModule.Difference(one.Module, two.Module);
            foreach ((TrackerPlace place, string what) in all) output.WriteLine($"{At(one, place)}{TrackerReport.Clean(what)}");
            output.WriteLine(all.Count == 0 ? "The same music." : $"{N(all.Count)} difference(s).");
            return all.Count == 0 ? 0 : 1;
        })));
        return command;
    }

    // the place in the first file: its line when it is a text, and what a person calls it
    private static string At(TrackerTarget target, TrackerPlace place)
    {
        List<string> words = [];
        if (place.Sequence >= 0) words.Add("sequence " + N(place.Sequence + 1));
        if (place.Order >= 0) words.Add("order " + N(place.Order));
        if (place.Pattern >= 0) words.Add("pattern " + N(place.Pattern));
        if (place.Row >= 0) words.Add("row " + N(place.Row));
        if (place.Channel > 0) words.Add("channel " + N(place.Channel));
        if (!string.IsNullOrEmpty(place.Field)) words.Add(place.Field);
        string line = target.Document.IsText && place is { Pattern: >= 0, Row: >= 0 } ? $"{target.Path}:{N(target.Document.LineOf(place.Pattern, place.Row) + 1)}: " : string.Empty;
        return line + (words.Count > 0 ? string.Join(", ", words) + ": " : string.Empty);
    }

    private static Command Fmt(TextWriter output)
    {
        Argument<string> file = new("file") { Description = "The .ampletracker file." };
        Option<bool> check = new("--check") { Description = "Do not write; exit code 1 when the file is not formatted." };
        Command command = new("fmt", "Rewrites a tracker text into the canonical form; comments stay. Also through ample fmt.") { file, check };
        command.SetAction(parse => FormatFile(output, parse.GetValue(file)!, parse.GetValue(check)));
        return command;
    }

    /// <summary>Formats a tracker text, also for <c>ample fmt</c>.</summary>
    /// <param name="output">Gets the line.</param>
    /// <param name="path">The file.</param>
    /// <param name="check">Whether it is only looked at.</param>
    /// <returns>The exit code.</returns>
    internal static int FormatFile(TextWriter output, string path, bool check) => Say(output, () =>
    {
        if (!IsText(path)) throw new AmpleException("AMP5458", "Only an .ampletracker file can be formatted; a song goes through ample fmt.");
        string text = ReadText(path), formatted = TrackerText.FormatText(text);
        bool same = string.Equals(text.ReplaceLineEndings("\n"), formatted, StringComparison.Ordinal);
        if (!same && !check) Save(Path.GetFullPath(path), Ample.Audio.IO.ProjectText.BytesFor(path, formatted));
        output.WriteLine(same ? $"{path}: {(check ? string.Empty : "already ")}formatted" : check ? $"{path}: needs formatting" : $"{path}: formatted");
        return same || !check ? 0 : 1;
    });

    private sealed record Found(string Code, string Severity, int Line, int Col, string Message, string? Hint);

    private static Argument<string> Music(string name) => new(name)
    {
        Description = "A module (.mod, .nst, .m15, .stk, .wow, .s3m, .xm, .it, .mptm), an .ampletracker file, or a song with a tracker block.",
    };

    private static Option<string?> Block() => new("--block") { Description = "The tracker block of the song; not needed when there is one." };

    private static Option<string?> Root() => new("--root") { Description = "The folder the files are read from (default: the project above the file, or its own folder)." };

    private static Option<bool> AsJson() => new("--json") { Description = "Write JSON." };

    private static Option<bool> Force() => new("--force") { Description = "Write over a file that is there. The music itself is never written over." };

    private static Option<int?> Subsong() => new("--subsong") { Description = "The order list, from 1 (default: what the block says, or the first)." };

    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Word(TrackerSeverity severity) => severity.ToString().ToLowerInvariant();
}
