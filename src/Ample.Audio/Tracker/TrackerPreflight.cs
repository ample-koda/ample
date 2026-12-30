using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// What the build would say about a tracker block, found when the song is checked: music that cannot be read (at its own line for music kept in the song), channels, instruments and
/// subsongs the module does not have, samples that are missing, a length or a tempo that does not fit the song. It reads the same files and settings as the renderer.
/// </summary>
public static class TrackerPreflight
{
    private const int MostIssues = 20;

    /// <summary>Checks one block.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block.</param>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="found">Takes the diagnostics.</param>
    /// <param name="token">Ends the check with an <see cref="OperationCanceledException"/>: a check that nobody waits for is no diagnostic.</param>
    public static void Check(BuildFiles files, BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(found);
        Parameter? source = Written(block, "source");
        bool inline = source is not null && source.Value.Trim().Length > 0;
        Parameter? music = inline ? source : Written(block, "file");
        if (music is null || TrackerFiles.Value(block, music.Name, raw: true).Trim().Length == 0) return;   // AMP7100 says it
        if (inline && files.ProjectRoot.Length == 0 && ReferenceEquals(files, BuildFiles.None)) return;     // no project: the samples cannot be looked at
        try
        {
            TrackerLoadResult load = TrackerFiles.TryLoad(files, block, TrackerLimits.Default, token);
            if (inline) InTheSong(load, music, lines, found);
            else AtTheFile(load, music, lines, found);
            if (load.Loaded is { } loaded) Settings(block, loaded, music, inline, lines, found, token);
        }
        catch (AmpleException ex)
        {
            found.Add(At(music, lines, ex.DiagnosticCode, Severity.Error, ex.Message, "The build says this too."));
        }
    }

    // every issue of a text in the song stands at its own line and column; the fill lines have said theirs in the parser
    private static void InTheSong(TrackerLoadResult load, Parameter source, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (load.Loaded is null && load.Issues.Count == 0 && load.Fill is null)
        {
            found.Add(new Diagnostic(load.Code!, Severity.Error, source.Line + 1, 1, Math.Max(2, Length(lines, source.Line) + 1), load.Message!, string.Empty, null, null));
            return;
        }

        foreach (TrackerIssue issue in load.Issues.Where(i => i.Severity != TrackerSeverity.Info).Take(MostIssues))
        {
            (int line, int column, int end) = InText(issue, load.Fill);
            (int at, int from) = RawBodies.InSong(lines, source, line, column);
            (_, int to) = RawBodies.InSong(lines, source, line, end);
            string raw = at < lines.Count ? lines[at] : string.Empty;
            found.Add(new Diagnostic(issue.Code,
                Of(issue.Severity), at + 1, CodePoints(raw, from) + 1, Math.Max(CodePoints(raw, from) + 2, CodePoints(raw, to) + 1),
                issue.Message, issue.Fix ?? string.Empty, null, null));
        }
    }

    /// <summary>The place of an issue in the text a person wrote, 0-based: the issue counts from 1 and stands in the text after its fill lines were worked out.</summary>
    /// <param name="issue">The issue.</param>
    /// <param name="fill">What the fill lines gave, or null.</param>
    /// <returns>The line, the column and the column behind it.</returns>
    public static (int Line, int Column, int End) InText(TrackerIssue issue, TrackerFillResult? fill)
    {
        ArgumentNullException.ThrowIfNull(issue);
        int line = Math.Max(0, issue.Place.Line - 1), column = Math.Max(0, issue.Place.Column - 1), end = Math.Max(column + 1, issue.Place.EndColumn - 1);
        if (fill is null || line >= fill.Lines.Count) return (line, column, end);
        TrackerFillLine from = fill.Lines[line];
        int start = from.Column(column);
        return (from.Line, start, Math.Max(start + 1, from.Column(end)));
    }

    private static void AtTheFile(TrackerLoadResult load, Parameter file, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (load.Loaded is null) found.Add(At(file, lines, load.Code!, Severity.Error, load.Message!, "Open the file in the Tracker editor to see every problem."));
        TrackerIssue[] warnings = [.. load.Issues.Where(i => i.Severity == TrackerSeverity.Warning)];
        foreach (TrackerIssue issue in warnings.Take(MostIssues))
        {
            string where = issue.Place.Line > 0 ? $"Line {issue.Place.Line.ToString(CultureInfo.InvariantCulture)}: " : string.Empty;
            found.Add(At(file, lines, issue.Code, Severity.Warning, where + issue.Message, issue.Fix ?? string.Empty));
        }
    }

    private static void Settings(BlockNode block, TrackerLoaded loaded, Parameter music, bool inline, IReadOnlyList<string> lines, List<Diagnostic> found, CancellationToken token)
    {
        bool silent = TrackerFiles.Value(block, "missing") == "silent";
        foreach (TrackerMissingSample gone in loaded.Missing.Take(MostIssues))
        {
            Parameter at = gone.Sample > 0 && Written(block, "samples") is { } samples ? samples : music;
            found.Add(At(at, lines, gone.Code, silent ? Severity.Warning : Severity.Error, gone.Sentence, "Put the file there, name another folder in samples, or write missing silent."));
        }

        BlockClock clock = ClockOf(block);
        int? bars = BarsOf(block);
        long frames = clock.StartOf((bars ?? 1) + 1);
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, clock, frames, TrackerLimits.Default, token);
        // the form of the lists was read by the parser already
        // a value that reads a control is no number yet: the build works it out before the module plays
        bool Steered(TrackerRoutingProblem p) => block.ControlRefs.Any(r => r.Parameter == p.Parameter) && ControlExpression.LooksLike(p.Text);
        foreach (TrackerRoutingProblem p in settings.Problems.Where(p => !Steered(p) && (p.Code != "AMP7105" || !TrackerRouting.Parameters.Contains(p.Parameter))))
        {
            found.Add(AtParameter(block, p.Parameter, p.Text, music, lines, p.Code, Severity.Error, p.Message, string.Empty));
        }

        foreach (TrackerRoutingProblem p in settings.Warnings) found.Add(AtParameter(block, p.Parameter, p.Text, music, lines, p.Code, Severity.Warning, p.Message, string.Empty));
        if (loaded.Sniff is { Certain: false } && settings.Options.Profile == "auto" && !inline)
        {
            found.Add(At(music, lines, "AMP7116", Severity.Warning,
                "The file does not say for certain which program made it; it plays as " + loaded.Module.Profile.Name + ".",
                "Choose another profile when it sounds wrong."));
        }

        if (settings.Problems.Count > 0) return;
        Bars(block, loaded, settings, clock, music, lines, found);
        if (settings.Options.Repeats < 0) return;
        TrackerPlan plan = TrackerPlanCache.Get(loaded, settings.Options, TrackerLimits.Default, token);
        if (bars is { } written && plan.LengthFrames > frames)
        {
            long lost = clock.BarsFor(plan.LengthFrames) - written;
            found.Add(AtHeader(block, lines, "AMP7111", Severity.Warning,
                $"The module is about {lost} bars longer than \"{block.Name}\", so its end is not heard.",
                "Leave the length out to give the block the length of the module."));
        }
        else if (bars is null && clock.StartOf((int)clock.BarsFor(plan.LengthFrames) + 1) > plan.LengthFrames)
        {
            found.Add(AtHeader(block, lines, "AMP7111", Severity.Info, "The module ends inside the last bar of the block; the rest of that bar is silent.", string.Empty));
        }
    }

    // the bar lines of the song and of the module, when both have a tempo and a meter
    private static void Bars(BlockNode block, TrackerLoaded loaded, TrackerSettingsResult settings, BlockClock clock, Parameter music, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (!settings.Options.PlayPatterns) return;
        TrackerProfile profile = loaded.Module.Profile;
        string song = TrackerTempo.Show(clock.TempoMilli * 10, 1);
        double beats = (double)Math.Max(1, profile.RowsPerMeasure) / Math.Max(1, profile.RowsPerBeat);
        if (song == settings.FirstTempo && beats == clock.BeatsPerBar) return;
        string what = song == settings.FirstTempo
            ? FormattableString.Invariant($"A bar of the module is {beats:0.###} beats, one of the song {clock.BeatsPerBar:0.###}")
            : $"The module begins at {settings.FirstTempo} bpm and the song is at {song}";
        found.Add(At(music, lines, "AMP7113", Severity.Info, what + ": bar lines of the song do not fall on its rows.", "Write tempo song, or give the song the tempo and the meter of the module."));
    }

    /// <summary>The clock of the song a block stands in, from what the parser gave the block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="rate">Frames per second.</param>
    /// <returns>The clock.</returns>
    public static BlockClock ClockOf(BlockNode block, int rate = 44_100)
    {
        ArgumentNullException.ThrowIfNull(block);
        NotePipeline.Context? song = block.NoteContext?.Invoke();
        double tempo = double.TryParse(song?.Tempo, NumberStyles.Float, CultureInfo.InvariantCulture, out double bpm) && bpm > 0 ? bpm : 120;
        long milli = (long)((tempo * 1000) + 0.5);
        double beats = (double)(song?.BeatsPerBar ?? 4m);
        if (song?.ClockAt?.Invoke(rate) is { } map)
        {
            double first = map.BeatsInBar(1);
            return new BlockClock(rate, map.BarFrames(1), first, (long)Math.Round(map.TempoAt(0) * 1000), AmpleVersions.Current) { Song = map };
        }

        return new BlockClock(rate, Math.Max(1, (int)(rate * beats * 60_000 / milli)), beats, milli, AmpleVersions.Current);
    }

    // the bars a person gave the block: its placements in the block's own time, or bars; null when the module decides
    private static int? BarsOf(BlockNode block)
    {
        if (block.Parts.Count > 0)
        {
            int first = block.Parts.Min(p => p.At);
            return TrackerFiles.Value(block, "placements") == "restart" ? block.Parts.Max(p => p.Length) : block.Parts.Max(p => p.At + p.Length) - first;
        }

        return int.TryParse(TrackerFiles.Value(block, "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int bars) && bars > 0 ? bars : null;
    }

    private static Parameter? Written(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name);

    private static Severity Of(TrackerSeverity severity) =>
        severity switch { TrackerSeverity.Error => Severity.Error, TrackerSeverity.Warning => Severity.Warning, _ => Severity.Info };

    private static Diagnostic AtParameter(
        BlockNode block, string parameter, string text, Parameter music, IReadOnlyList<string> lines, string code, Severity severity, string message, string hint)
    {
        if (Written(block, parameter) is { } written) return At(written with { Value = text.Length > 0 ? text : written.Value }, lines, code, severity, message, hint);
        if (block.Sections.FirstOrDefault(s => s.Kind == parameter && s.Label == text) is { } section)
        {
            string raw = section.Line < lines.Count ? lines[section.Line] : string.Empty;
            int from = CodePoints(raw, section.Column) + 1;
            return new Diagnostic(code, severity, section.Line + 1, from, from + Math.Max(1, parameter.Length), message, hint, null, null);
        }

        return At(music, lines, code, severity, message, hint);
    }

    private static Diagnostic AtHeader(BlockNode block, IReadOnlyList<string> lines, string code, Severity severity, string message, string hint)
    {
        string raw = block.Line < lines.Count ? lines[block.Line] : string.Empty;
        int at = Math.Max(0, raw.IndexOf(block.RawName, StringComparison.Ordinal)), from = CodePoints(raw, at) + 1;
        return new Diagnostic(code, severity, block.Line + 1, from, from + Math.Max(1, block.RawName.Length), message, hint, null, null);
    }

    private static Diagnostic At(Parameter parameter, IReadOnlyList<string> lines, string code, Severity severity, string message, string hint)
    {
        string raw = parameter.Line < lines.Count ? lines[parameter.Line] : string.Empty;
        string shown = parameter.BodyIndent > 0 ? parameter.Name : Comments.WithoutTrailing(parameter.Value).Trim().Trim('"');
        int at = shown.Length > 0 ? raw.LastIndexOf(shown, StringComparison.Ordinal) : -1;
        if (at < 0) (at, shown) = (Math.Max(0, raw.IndexOf(parameter.Name, StringComparison.Ordinal)), parameter.Name);
        int from = CodePoints(raw, at) + 1;
        return new Diagnostic(code, severity, parameter.Line + 1, from, from + Math.Max(1, CodePoints(shown, shown.Length)), message, hint, null, null);
    }

    private static int Length(IReadOnlyList<string> lines, int line) => line < lines.Count ? lines[line].Length : 0;

    // columns of a diagnostic count characters, and a character outside the first plane is two in a string
    private static int CodePoints(string raw, int column)
    {
        int count = 0;
        for (int i = 0; i < Math.Min(column, raw.Length); i++)
        {
            if (!char.IsLowSurrogate(raw[i])) count++;
        }

        return count + Math.Max(0, column - raw.Length);
    }
}
