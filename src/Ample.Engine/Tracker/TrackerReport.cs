using System.Globalization;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>
/// What there is to tell of a tracker, ready to be written as JSON: for the server, the command line with <c>--json</c> and the assistant. A text of a module (a name, a message)
/// is data of somebody else: signs that cannot be printed are taken out, and who shows it shows it as text.
/// </summary>
public static class TrackerReport
{
    /// <summary>The most rows of a page of a timeline.</summary>
    public const int PageRows = 20_000;

    /// <summary>The most rows and channels of a slice of a pattern.</summary>
    public const int SliceRows = 64, SliceChannels = 16;

    /// <summary>What the module is.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>Title, format, order lists, channels, instruments, samples, what it needs, and what the reader says.</returns>
    public static object Info(TrackerTarget target, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerLoaded loaded = target.Loaded;
        TrackerModule m = loaded.Module;
        TrackerFacts facts = TrackerFacts.Of(m, loaded.Sniff, loaded.Issues, token);
        return new
        {
            name = target.Block.Name,
            path = target.Path,
            inSong = target.InSong,
            editable = target.Document.IsText,
            title = Clean(facts.Title),
            artist = Clean(m.Artist),
            message = Clean(m.Message, lines: true),
            facts.Format,
            facts.Profile,
            dialect = Clean(loaded.Sniff?.Dialect ?? string.Empty),
            madeWith = Clean(facts.MadeWith),
            facts.Certain,
            instrumentMode = m.Profile.InstrumentMode,
            m.Profile.RowsPerBeat,
            identity = loaded.Identity,
            facts.Summary,
            sequences = facts.Subsongs.Select(s => new
            {
                s.Number,
                name = Clean(s.Name),
                s.Orders,
                seconds = Math.Round(s.Seconds, 3),
                tempo = s.Bpm,
                s.Beats,
                s.TempoChanges,
            }).ToArray(),
            channels = m.Channels.Select((c, i) => new { number = i + 1, name = Clean(c.Name), c.Muted }).ToArray(),
            instruments = Instruments(m),
            samples = Samples(m),
            dependencies = Dependencies(target),
            kept = m.Extras.IsDefaultOrEmpty ? [] : m.Extras.Select(e => new { id = Clean(e.Id), bytes = e.Data.Length }).ToArray(),
            issues = Issues(target.Document, loaded.Issues),
        };
    }

    /// <summary>The samples of a module, without their sound.</summary>
    /// <param name="module">The module.</param>
    /// <returns>A row per sample.</returns>
    public static object[] Samples(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return [.. module.Samples.Select((s, i) => (object)new
        {
            number = i + 1, name = Clean(s.Name), kind = s.Opl is null ? "sound" : "fm", s.Frames, s.Channels, rate = s.C5Rate, s.Volume,
            loop = s.Loop is { } l ? new[] { l.Start, l.End } : null, pingPong = s.Loop?.Kind == LoopKind.PingPong,
            sustain = s.Sustain is { } u ? new[] { u.Start, u.End } : null, s.Missing, external = s.ExternalPath is { Length: > 0 } e ? Clean(e) : null,
        })];
    }

    /// <summary>The instruments of a module; for one without instruments its samples are the instruments.</summary>
    /// <param name="module">The module.</param>
    /// <returns>A row per instrument.</returns>
    public static object[] Instruments(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (!module.Profile.InstrumentMode) return [];
        return [.. module.Instruments.Select((x, i) => (object)new
        {
            number = i + 1, name = Clean(x.Name), nna = x.Nna.ToString().ToLowerInvariant(), x.Fadeout, x.Plugin, x.Tuning,
            volumeEnvelope = x.VolumeEnvelope.On, panEnvelope = x.PanEnvelope.On, pitchEnvelope = x.PitchEnvelope.On && !x.PitchEnvelope.IsFilter,
            filterEnvelope = x.PitchEnvelope.On && x.PitchEnvelope.IsFilter,
            keys = TrackerSongActions.Ranges(x.Map).Select(r => new
            {
                from = CellCodec.NoteName((byte)r.From), to = CellCodec.NoteName((byte)r.To), r.Sample, r.Shift,
            }).ToArray(),
        })];
    }

    /// <summary>What a module needs from outside: samples and plugins.</summary>
    /// <param name="target">The tracker.</param>
    /// <returns>The samples that are not in it, those that are missing, and its plugin slots.</returns>
    public static object Dependencies(TrackerTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerLoaded loaded = target.Loaded;
        return new
        {
            samples = TrackerDependencies.Samples(loaded.Module).Select(s => new
            {
                s.Sample,
                written = Clean(s.Path),
                file = s.SafeName,
                missing = loaded.Missing.Any(x => x.Sample == s.Sample),
            }).ToArray(),
            missing = loaded.Missing.Select(x => new { x.Sample, sentence = Clean(x.Sentence), x.Code }).ToArray(),
            plugins = TrackerDependencies.Plugins(loaded.Module).Select(p => new
            {
                p.Slot,
                p.Format,
                name = Clean(p.Name),
                library = Clean(p.Library),
                id = p.UniqueId.ToString("X8", CultureInfo.InvariantCulture),
                instrument = p.IsInstrument,
                p.Uses,
                here = p.Format is "dmo" or "builtin",
            }).ToArray(),
        };
    }

    /// <summary>The order lists.</summary>
    /// <param name="module">The module.</param>
    /// <returns>A row per list; a skipped place is -1 and an end is -2.</returns>
    public static object[] Orders(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return [.. module.Sequences.Select((s, i) => (object)new
        {
            number = i + 1, name = Clean(s.Name), s.Restart, tempo = s.Tempo / 10_000.0, s.Speed,
            orders = s.Orders.Select(o => o == TrackerSequence.Skip ? -1 : o == TrackerSequence.End ? -2 : o).ToArray(),
        })];
    }

    /// <summary>A part of a pattern as text, at most 64 rows of 16 channels. Only rows with something in them are there.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="row">The first row.</param>
    /// <param name="channel">The first channel, from 1.</param>
    /// <returns>The rows, and where to go on.</returns>
    /// <exception cref="AmpleException">AMP5458: there is no such pattern or place.</exception>
    public static object Pattern(TrackerTarget target, int pattern, int row = 0, int channel = 1)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerModule m = target.Module;
        if (pattern < 0 || pattern >= m.Patterns.Length) throw new AmpleException("AMP5458", $"There is no pattern {N(pattern)}: the module has 0 to {N(m.Patterns.Length - 1)}.");
        TrackerPattern p = m.Patterns[pattern];
        if (row < 0 || row >= p.Rows || channel < 1 || channel > p.Channels) throw new AmpleException("AMP5458", $"Pattern {N(pattern)} has {N(p.Rows)} rows and {N(p.Channels)} channels.");
        int rows = Math.Min(SliceRows, p.Rows - row), channels = Math.Min(SliceChannels, p.Channels - channel + 1);
        List<object> lines = [];
        for (int r = row; r < row + rows; r++)
        {
            List<string> cells = [];
            for (int c = channel; c < channel + channels; c++)
            {
                TrackerCell cell = p.Cells[(r * p.Channels) + c - 1];
                if (!cell.IsEmpty) cells.Add($"{N(c)} {CellCodec.WriteCell(cell, m.Profile.Format)}");
            }

            if (cells.Count > 0) lines.Add(new { row = r, line = target.Document.IsText ? target.Document.LineOf(pattern, r) + 1 : (int?)null, text = string.Join(" | ", cells) });
        }

        List<string> more = [];
        if (row + rows < p.Rows) more.Add($"row {N(row + rows)}");
        if (channel + channels <= p.Channels) more.Add($"channel {N(channel + channels)}");
        return new
        {
            pattern,
            name = Clean(p.Name),
            rows = p.Rows,
            channels = p.Channels,
            firstRow = row,
            firstChannel = channel,
            cells = lines,
            next = more.Count == 0 ? null : "Ask again from " + string.Join(", or from ", more) + " for the rest.",
        };
    }

    /// <summary>The rows with their frames.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="page">The page, from 0.</param>
    /// <param name="token">Stops the work.</param>
    /// <param name="size">The most rows of a page.</param>
    /// <returns>The rows of the page, each as frame, order, pattern, row, pass, speed and tempo, and how many pages there are.</returns>
    public static object Timeline(TrackerTarget target, int sampleRate, int page, CancellationToken token, int size = PageRows)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        TrackerPlan plan = PlanOf(target, sampleRate, token);
        IReadOnlyList<TrackerRowTime> rows = TrackerTimeline.Rows(plan, token);
        int pages = Math.Max(1, (rows.Count + size - 1) / size);
        if (page < 0 || page >= pages) throw new AmpleException("AMP5458", $"There is no page {N(page)}: there are {N(pages)}, from 0.");
        int first = page * size;
        return new
        {
            sampleRate,
            frames = plan.LengthFrames,
            plan.SongFrames,
            plan.LoopStartFrame,
            end = plan.End.ToString(),
            total = rows.Count,
            page,
            pages,
            columns = new[] { "frame", "order", "pattern", "row", "pass", "speed", "tempo" },
            rows = rows.Skip(first).Take(size).Select(r => new[] { r.Frame, r.Order, r.Pattern, r.Row, r.Pass, r.Speed, r.TempoTenThousandths }).ToArray(),
        };
    }

    /// <summary>The effects that a module of this format knows.</summary>
    /// <param name="module">The module.</param>
    /// <param name="letter">Only this one, as a cell writes it, or null for all.</param>
    /// <returns>A row per effect.</returns>
    public static object[] Effects(TrackerModule module, string? letter = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        return [.. TrackerEffects.For(module.Profile.Format).Where(e => string.IsNullOrEmpty(letter) || e.Letter == letter).Select(e => (object)new
        {
            e.Letter, e.Name, e.Help, e.Range, e.Memory,
        })];
    }

    /// <summary>What an export would lose.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The plan with its losses as sentences.</returns>
    public static object Losses(TrackerExportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new
        {
            plan.Target,
            plan.FileName,
            plan.Bytes,
            planId = plan.PlanId,
            plan.Refusals,
            losses = plan.Losses.Select(l => new
            {
                l.Code,
                l.What,
                l.Count,
                heard = l.ChangesSound,
                line = TrackerExporter.Line(l),
                place = new { l.First.Sequence, l.First.Order, l.First.Pattern, l.First.Row, l.First.Channel },
            }).ToArray(),
        };
    }

    /// <summary>The issues of a reader, with the lines of the text that is open.</summary>
    /// <param name="document">The document.</param>
    /// <param name="issues">The issues.</param>
    /// <returns>A row per issue; the line counts from 1, 0 is none.</returns>
    public static object[] Issues(TrackerDocument document, IReadOnlyList<TrackerIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(issues);
        return [.. issues.Select(i => (object)new
        {
            i.Code, severity = i.Severity.ToString().ToLowerInvariant(), message = Clean(i.Message), line = document.LineOf(i) + 1, i.Place.Pattern, i.Place.Row, i.Place.Channel, i.Fix,
        })];
    }

    /// <summary>How a tracker plays from its beginning, as its block says.</summary>
    /// <param name="target">The tracker.</param>
    /// <param name="sampleRate">Frames per second.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="AmpleException">The block has a wrong setting, or the module is too long.</exception>
    public static TrackerPlan PlanOf(TrackerTarget target, int sampleRate, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(target);
        TrackerSettingsResult settings = TrackerSettings.Read(
            target.Block, target.Loaded, TrackerAudio.ClockOf(target.Block, sampleRate), 0, TrackerLimits.Default, token);
        settings.ThrowIfWrong();
        return TrackerPlanCache.Get(target.Loaded, settings.Options, TrackerLimits.Default, token);
    }

    /// <summary>A text of a module without signs that cannot be printed.</summary>
    /// <param name="text">The text.</param>
    /// <param name="lines">Whether it may have more than one line.</param>
    /// <returns>The text.</returns>
    public static string Clean(string text, bool lines = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        string even = lines ? text.ReplaceLineEndings("\n") : text;
        // marks that turn the direction of writing around can make a name look like another one
        static bool Bad(char c) => char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';
        return even.Any(c => Bad(c) && !(lines && c is '\n' or '\t')) ? string.Concat(even.Where(c => !Bad(c) || (lines && c is '\n' or '\t'))) : even;
    }

    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);
}
