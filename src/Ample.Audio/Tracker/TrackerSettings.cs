using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>What a second placement of a tracker block does.</summary>
public enum TrackerPlacement
{
    /// <summary>It goes on in the block's own time.</summary>
    Continue,

    /// <summary>The module begins again.</summary>
    Restart,
}

/// <summary>What a <c>plugin N { }</c> section says about a slot of the module.</summary>
/// <param name="Slot">The slot, from 1.</param>
/// <param name="Id">The installed plugin, or empty for the one the module names.</param>
/// <param name="State">Its state as a plugin block writes it, or empty for the one in the module.</param>
/// <param name="Enabled">Whether it plays.</param>
/// <param name="Mix">How much of its sound there is, in hundredths of a percent (10000 is all).</param>
public sealed record TrackerPluginLine(int Slot, string Id, string State, bool Enabled, int Mix);

/// <summary>How a block plays its module: what the core gets, and what the program around it does itself.</summary>
/// <param name="Options">The options of the core. The notes of the notes input are added by the caller.</param>
/// <param name="Routing">The lists of the block, with the names of the module.</param>
/// <param name="Clock">The clock of the block.</param>
/// <param name="Controls">The curves and values for the core; empty when nothing is steered.</param>
/// <param name="GainText">The curve on the gain, or null.</param>
/// <param name="Gain">The gain in hundredths of a decibel (when it has no curve).</param>
/// <param name="Placement">What a second placement does.</param>
/// <param name="FirstTempo">The bpm of the module's first row as it is played, for the panels.</param>
/// <param name="Instrument">The instrument that plays the notes of the notes input.</param>
/// <param name="SilentWhenMissing">Whether a missing sample or plugin is silent in place of a stop.</param>
/// <param name="PluginsOn">Whether the plugins of the module play.</param>
/// <param name="Plugins">What the block says about the slots.</param>
/// <param name="Mono">Whether the two channels are summed to one.</param>
/// <param name="Problems">What cannot be done; the render stops at the first.</param>
/// <param name="Warnings">What the person should know.</param>
public sealed record TrackerSettingsResult(
    TrackerPlayOptions Options,
    TrackerRouting Routing,
    BlockClock Clock,
    IReadOnlyList<TrackerControlValue> Controls,
    string? GainText,
    int Gain,
    TrackerPlacement Placement,
    string FirstTempo,
    int Instrument,
    bool SilentWhenMissing,
    bool PluginsOn,
    IReadOnlyList<TrackerPluginLine> Plugins,
    bool Mono,
    IReadOnlyList<TrackerRoutingProblem> Problems,
    IReadOnlyList<TrackerRoutingProblem> Warnings)
{
    /// <summary>Gets the points when the gain follows a control, or null.</summary>
    public TrackerPoints? GainPoints { get; init; } = TrackerPoints.Of(GainText);

    /// <summary>
    /// Gets the options of every placement when each begins the module again and the tempo of the song changes: the first tempo and the later ones at its own place. Empty when
    /// <see cref="Options"/> hold for all of them. The notes of the notes input are not in them.
    /// </summary>
    public IReadOnlyList<TrackerPlayOptions> Each { get; init; } = [];

    /// <summary>Stops at the first problem.</summary>
    /// <exception cref="AmpleException">AMP5813 for a tempo out of reach, else AMP5810 with the code of the problem behind the sentence.</exception>
    public void ThrowIfWrong()
    {
        if (Problems.Count == 0) return;
        TrackerRoutingProblem first = Problems[0];
        throw new AmpleException(AmpleException.RuntimeCodeOr(first.Code, "AMP5810"),
            AmpleException.IsRuntimeCode(first.Code) ? first.Message : $"{first.Message} ({first.Code})");
    }
}

/// <summary>
/// The one reader of the parameters of a tracker block: Build, the live twins, Pulse, the panels and the commands play what it says. The browser twin is
/// <c>web/lib/tracker-host/settings.mjs</c>; both are tested with <c>spec-tests/tracker-block/settings.json</c>.
/// </summary>
public static class TrackerSettings
{
    /// <summary>The most frames of a module that ends by itself (101 minutes at 44,100 Hz).</summary>
    public const long MostFrames = 1L << 28;

    /// <summary>The lowest gain and the highest, in hundredths of a decibel.</summary>
    public const int LeastGain = -6000, MostGain = 1200;

    private static readonly (string Name, TrackerControl What, string? Unit, int Min, int Max)[] ChannelValues =
    [
        ("gain", TrackerControl.Gain, "dB", LeastGain, MostGain),
        ("pan", TrackerControl.Pan, null, -10_000, 10_000),
        ("pitch", TrackerControl.Pitch, "cents", -240_000, 240_000),
        ("cutoff", TrackerControl.Cutoff, null, 0, 12_700),
    ];

    /// <summary>Reads a block.</summary>
    /// <param name="block">The block, its control curves worked out.</param>
    /// <param name="loaded">Its music.</param>
    /// <param name="clock">The clock it is played with.</param>
    /// <param name="frames">The frames of the block, for a module that loops; 0 when they are not known yet.</param>
    /// <param name="limits">What a walk through the module may cost.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The settings.</returns>
    public static TrackerSettingsResult Read(BlockNode block, TrackerLoaded loaded, BlockClock clock, long frames, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(clock);
        return new Reader(block, loaded, clock, limits, token).Read(frames);
    }

    /// <summary>A number with the unit of its setting, in hundredths, or null when it is not one.</summary>
    /// <param name="text">The value.</param>
    /// <param name="unit">The unit, or null.</param>
    /// <returns>The hundredths.</returns>
    internal static int? Hundredths(string text, string? unit)
    {
        string bare = UnitValues.Bare(UnitValues.Normalize(text, unit), unit).Trim();
        if (!decimal.TryParse(bare, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)) return null;
        return Math.Abs(value) > 1_000_000 ? null : (int)Math.Round(value * 100, MidpointRounding.AwayFromZero);
    }

    private sealed class Reader(BlockNode block, TrackerLoaded loaded, BlockClock clock, TrackerLimits limits, CancellationToken token)
    {
        private readonly List<TrackerRoutingProblem> problems = [];
        private readonly List<TrackerRoutingProblem> warnings = [];
        private readonly TrackerModule module = loaded.Module;
        private (BigInteger Numerator, BigInteger Denominator)? rowTempo;   // the same for every placement
        private int sequenceNow;   // start and stop are places in this one
        private int tempoNow;      // the tempo of the first row, in ten-thousandths

        private int Instruments => module.ByInstruments ? module.Instruments.Length : module.Samples.Length;

        public TrackerSettingsResult Read(long frames)
        {
            TrackerRouting routing = TrackerRouting.Parse(block, loaded.Names, problems);
            int channels = module.Channels.Length, sequence = Sequence();
            sequenceNow = sequence;
            bool loop = Text("end", "stop") == "loop";
            (int startOrder, int startRow) = Place("start", (0, 0));
            (int endOrder, int endRow) = Place("stop", (-1, 0));
            int tail = Number("tail", "s", 0, 0, 3000);
            bool notes = block.Froms.Any(f => !f.Disabled && f.Input == "notes");
            string play = Text("play", "auto");
            bool patterns = play is "patterns" or "both" || (play != "notes" && !notes);
            TrackerPlayOptions options = new()
            {
                SampleRate = clock.Rate,
                Sequence = sequence,
                StartOrder = startOrder,
                StartRow = startRow,
                EndOrder = endOrder,
                EndRow = endRow,
                Repeats = loop ? -1 : Number("repeats", null, 0, 0, 9900) / 100,
                MaxFrames = loop ? Math.Clamp(frames, 1, MostFrames) : MostFrames,
                Tail = tail == 0 || loop ? TrackerTail.Cut : TrackerTail.Ring,
                TailSeconds = loop ? 0 : (tail + 99) / 100,
                Profile = Text("profile", "auto"),
                Interpolation = Choice("interpolation", TrackerInterpolation.Song),
                Ramping = Choice("ramping", TrackerRamping.Song),
                Ticks = Choice("ticks", TrackerTicks.Exact),
                StereoSeparation = Number("separation", "%", 10_000, 0, 20_000) / 100,
                Seed = Seed(),
                LaneOfChannel = [.. routing.LaneOfChannel(channels)],
                LaneOfInstrument = [.. routing.LaneOfInstrument(Instruments)],
                Notes = [],
                PlayPatterns = patterns,
                SilentInstruments = Silent(routing),
                MutedChannels = routing.ChannelBits([.. routing.Mute, .. MutedSections()], channels),
                SoloChannels = routing.ChannelBits(routing.Solo, channels),
                TempoFactor = Rational.One,
                PitchFactor = Rational.One,
            };
            TrackerPlayOptions bare = options;
            string firstTempo = Factors(ref options, clock);
            bool restart = Text("placements", "continue") == "restart";
            List<TrackerPlayOptions> each = [];
            if (restart && block.Parts.Count > 1 && clock.Song is { SteadyFrom: > 0 } song && problems.Count == 0)
            {
                foreach ((long start, _) in TrackerPlaces.Of(block, clock, 1).Parts)
                {
                    SongClock own = song.From(song.BarAt(start));
                    TrackerPlayOptions there = bare;
                    if (each.Count > 0) Factors(ref there, clock with { Song = own, TempoMilli = (long)Math.Round(own.TempoAt(0) * 1000) });
                    each.Add(each.Count == 0 ? options : there);
                    if (problems.Count > 0) break;
                }
            }

            (string? gainText, int gain) = Gain();
            return new TrackerSettingsResult(
                options, routing, clock, Controls(), gainText, gain, restart ? TrackerPlacement.Restart : TrackerPlacement.Continue,
                firstTempo, NoteInstrument(notes), Text("missing", "stop") == "silent", Text("plugins", "on") != "off", PluginLines(), Text("channels", "auto") == "mono", problems, warnings)
            {
                Each = each,
            };
        }

        private string Text(string name, string otherwise)
        {
            string value = TrackerFiles.Value(block, name);
            return value.Length == 0 ? otherwise : value;
        }

        // a number is hundredths of its unit, cut to the range of the template as every other block cuts it (the check of the song has warned)
        private int Number(string name, string? unit, int otherwise, int min, int max)
        {
            string value = TrackerFiles.Value(block, name);
            if (value.Length == 0) return otherwise;
            if (Hundredths(value, unit) is { } number) return Math.Clamp(number, min, max);
            Wrong("AMP5371", name, value, $"{name} \"{value}\" is not a number" + (unit is null ? "." : $" of {unit}."));
            return otherwise;
        }

        private T Choice<T>(string name, T otherwise)
            where T : struct, Enum =>
            Text(name, string.Empty) is { Length: > 0 } word && Enum.TryParse(word, ignoreCase: true, out T value) && !char.IsAsciiDigit(word[0]) ? value : otherwise;

        private ulong Seed() => ulong.TryParse(Text("seed", "0"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) ? seed : 0;

        private void Wrong(string code, string parameter, string text, string message) => problems.Add(new TrackerRoutingProblem(code, parameter, text, message));

        // a number, or a name: a value in quotes is a name first
        private int Sequence()
        {
            Parameter? written = block.Parameters.LastOrDefault(p => p.Name == "subsong");
            string text = TrackerFiles.Value(block, "subsong");
            if (text.Length == 0) return 0;
            int count = module.Sequences.Length;
            bool quoted = written!.Source.TrimStart().StartsWith('"');
            int[] named = [.. Enumerable.Range(0, count).Where(i => module.Sequences[i].Name == text)];
            bool number = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int at);
            if (number && !(quoted && named.Length > 0))
            {
                if (at < count) return at;
                Wrong("AMP7106", "subsong", text, count == 1 ? $"There is no subsong {text}: the module has only 0." : $"There is no subsong {text}: the module has 0 to {count - 1}.");
                return 0;
            }

            if (named.Length == 1) return named[0];
            if (named.Length > 1)
            {
                Wrong("AMP7107", "subsong", text, $"The module has {named.Length} subsongs called \"{text}\"; write its number, 0 to {count - 1}.");
                return 0;
            }

            Wrong("AMP7106", "subsong", text, $"The module has no subsong called \"{text}\".");
            return 0;
        }

        // an order, or order:row
        private (int Order, int Row) Place(string name, (int Order, int Row) otherwise)
        {
            string text = TrackerFiles.Value(block, name);
            if (text.Length == 0) return otherwise;
            string[] parts = text.Split(':');
            int row = 0;
            if (parts.Length <= 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int order)
                && (parts.Length == 1 || int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out row)))
            {
                ImmutableArray<ushort> orders = module.Sequences.IsEmpty ? [] : module.Sequences[Math.Min(sequenceNow, module.Sequences.Length - 1)].Orders;
                if (order >= orders.Length && !(name == "stop" && order == orders.Length && row == 0))
                {
                    Wrong("AMP7106", name, text, orders.Length == 1 ? $"{name} {text}: the order list has only order 0." : $"{name} {text}: the order list has the orders 0 to {orders.Length - 1}.");
                    return otherwise;
                }

                int rows = order < orders.Length && orders[order] < module.Patterns.Length ? module.Patterns[orders[order]].Rows : 0;
                if (row > 0 && row >= rows)
                {
                    Wrong("AMP7106", name, text, $"{name} {text}: the pattern at order {order} has " + (rows == 0 ? "no rows." : $"the rows 0 to {rows - 1}."));
                    return otherwise;
                }

                return (order, row);
            }

            Wrong("AMP7105", name, text, $"{name} \"{text}\" is not a place: write an order (4), or an order and a row (4:32).");
            return otherwise;
        }

        private IEnumerable<TrackerItem> MutedSections() => block.Sections
            .Where(s => s.Kind == "channel" && NumberOf(s) > 0 && Option(s, "mute") == "on")
            .Select(s => new TrackerItem(TrackerItemKind.Channels, NumberOf(s), NumberOf(s), string.Empty));

        private static int NumberOf(SectionNode section) =>
            int.TryParse(section.Label, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;

        private static string Option(SectionNode section, string name) =>
            Comments.WithoutTrailing(section.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Trim();

        // instruments that make no sound here: muted, played by another block, or not among those of solo
        private ulong[] Silent(TrackerRouting routing)
        {
            ulong[] silent = routing.InstrumentBits([.. routing.Mute, .. routing.Outside], Instruments);
            ulong[] only = routing.InstrumentBits(routing.Solo, Instruments);
            if (only.Length == 0) return silent;
            ulong[] all = new ulong[(Instruments + 63) / 64];
            for (int i = 0; i < Instruments; i++)
            {
                bool off = ((only[i / 64] >> (i % 64)) & 1) == 0 || (silent.Length > i / 64 && ((silent[i / 64] >> (i % 64)) & 1) != 0);
                if (off) all[i / 64] |= 1UL << (i % 64);
            }

            return all;
        }

        private int NoteInstrument(bool connected)
        {
            int number = Number("instrument", null, 100, 100, 99_900) / 100;
            if (connected && Text("play", "auto") != "patterns" && number > Instruments)
            {
                Wrong("AMP7106", "instrument", TrackerFiles.Value(block, "instrument"), $"There is no instrument {number}: the module has {Instruments}.");
            }

            return number;
        }

        // tempo and speed together: the factor on time, and on pitch with varispeed
        private string Factors(ref TrackerPlayOptions options, BlockClock there)
        {
            string tempo = Text("tempo", "original");
            int speed = Number("speed", "%", 10_000, 2_500, 40_000);
            (BigInteger first, BigInteger under) = rowTempo ??= FirstTempo(options);
            BigInteger up = speed, down = 10_000;
            if (tempo != "original")
            {
                long? wanted = tempo == "song" ? there.TempoMilli * 10 : Hundredths(tempo, "bpm") is { } bpm ? Math.Clamp(bpm, 2_000, 99_900) * 100L : null;
                if (wanted is not { } to)
                {
                    Wrong("AMP5371", "tempo", tempo, $"tempo \"{tempo}\" is not original, song or a number of bpm.");
                }
                else
                {
                    up *= to * under;
                    down *= first;
                }
            }

            if (!TrackerTempo.InRange(up, down))
            {
                // what the first row can become at this speed: a quarter to four times the module's own tempo, over the speed
                string low = TrackerTempo.Show(first * 10_000, under * 4 * speed), high = TrackerTempo.Show(first * 40_000, under * speed);
                string own = TrackerTempo.Show(first, under);
                Wrong("AMP5813", tempo == "original" ? "speed" : "tempo", tempo, $"The module plays at {own} bpm; with speed {speed / 100.0:0.##} % its tempo can be {low} to {high} bpm.");
                return own;
            }

            Rational factor = TrackerTempo.Fit(up, down);
            if (tempo == "song") options = options with { TempoMap = TrackerTempoMap.Of(there.Song) };

            bool pitchToo = Text("varispeed", "off") == "on";
            options = options with { TempoFactor = factor, PitchFactor = pitchToo ? factor : Rational.One, TempoMapMovesPitch = pitchToo && !options.TempoMap.IsDefaultOrEmpty };
            if (tempo != "original" && ReferenceEquals(there, clock) && ChangesTempo(options))
            {
                warnings.Add(new TrackerRoutingProblem("AMP7112", "tempo", tempo, "The module changes its tempo while it plays; those changes move along in the same ratio."));
            }

            if (tempo == "song") RunsAhead(options);
            return TrackerTempo.Show(first * factor.Numerator, under * factor.Denominator);
        }

        // ticks of whole frames do not keep the tempo of the song: how much the module runs ahead of it. The modern tempo loses nothing. A tick is cut at the first tempo and then
        // follows the later ones of the song (OuterClock), so this share holds for the whole placement. Said once, for the first placement that loses something.
        private void RunsAhead(TrackerPlayOptions options)
        {
            if (options.Ticks != TrackerTicks.OpenMpt || !options.PlayPatterns || module.Profile.Tempo == TempoMode.Modern || problems.Count > 0 || module.Sequences.IsEmpty) return;
            if (warnings.Any(w => w.Code == "AMP7117")) return;
            BigInteger over = (BigInteger)options.SampleRate * (module.Profile.Tempo == TempoMode.Alternative ? 10_000 : 25_000) * options.TempoFactor.Denominator;
            BigInteger down = (BigInteger)Math.Max(1, tempoNow) * options.TempoFactor.Numerator, whole = over / down * down, lost = over - whole;
            if (whole == 0 || (lost == 0 && !ChangesTempo(options))) return;
            string how = lost == 0 ? "it can run ahead from its first change of tempo on." : $"at its first tempo it runs {TrackerTempo.Show(lost * 1_000_000, whole)} % ahead.";
            warnings.Add(new TrackerRoutingProblem("AMP7117", "ticks", "openmpt", "With ticks openmpt the module does not stay with the tempo of the song: " + how));
        }

        // the tempo of the first row that plays: its own effects may set it, so the core is asked for that row
        private (BigInteger Numerator, BigInteger Denominator) FirstTempo(TrackerPlayOptions options)
        {
            TrackerProfile profile = module.Profile;
            if (problems.Count > 0 || module.Sequences.IsEmpty) return TrackerTempo.Bpm(profile.Tempo, 125 * TrackerTempo.Unit, 6, profile.RowsPerBeat);
            TrackerPlan plan = TrackerPlayer.Prepare(module, options with { MaxFrames = 1, Repeats = 0, PlayPatterns = true }, limits, token);
            IReadOnlyList<TrackerRowTime> rows = TrackerTimeline.Rows(plan, token);
            TrackerSequence sequence = module.Sequences[options.Sequence];
            (int tempo, int speed) = rows.Count > 0 ? (rows[0].TempoTenThousandths, rows[0].Speed) : (sequence.Tempo, sequence.Speed);
            tempoNow = tempo;
            int beat = rows.Count > 0 && rows[0].Pattern < module.Patterns.Length && module.Patterns[rows[0].Pattern].RowsPerBeat is > 0 and var own ? own : profile.RowsPerBeat;
            return TrackerTempo.Bpm(profile.Tempo, Math.Max(1, tempo), speed, beat);
        }

        // whether a tempo effect stands in the patterns this sequence plays, after its first row
        private bool ChangesTempo(TrackerPlayOptions options)
        {
            ImmutableArray<ushort> orders = module.Sequences[options.Sequence].Orders;
            bool first = true;
            foreach (ushort order in orders.Skip(options.StartOrder).Distinct())
            {
                if (order >= module.Patterns.Length) continue;
                TrackerPattern pattern = module.Patterns[order];
                int from = first ? (options.StartRow + 1) * pattern.Channels : 0;
                first = false;
                for (int i = from; i < pattern.Cells.Length; i++)
                {
                    if (pattern.Cells[i].Effect == TrackerEffect.Tempo) return true;
                }
            }

            return false;
        }

        private (string? Text, int Value) Gain()
        {
            string value = TrackerFiles.Value(block, "gain");
            return Automation.Is(value) ? (UnitValues.Normalize(value, "dB"), 0) : (null, Number("gain", "dB", 0, LeastGain, MostGain));
        }

        private List<TrackerControlValue> Controls()
        {
            List<TrackerControlValue> values = [];
            Add(values, 0, TrackerControl.Pitch, "pitch", TrackerFiles.Value(block, "pitch"), "st", -2_400, 2_400);
            foreach (SectionNode section in block.Sections.Where(s => s.Kind == "channel"))
            {
                int channel = NumberOf(section);
                if (channel < 1 || channel > module.Channels.Length)
                {
                    Wrong("AMP7106", "channel", section.Label ?? string.Empty, $"There is no channel {section.Label}: the module has {module.Channels.Length}.");
                    continue;
                }

                foreach ((string name, TrackerControl what, string? unit, int min, int max) in ChannelValues)
                {
                    Add(values, channel, what, name, Option(section, name), unit, min, max);
                }
            }

            return values;
        }

        // a value of nothing (0 dB, the middle, no pitch) is left out, so the core does not ask for it
        private void Add(List<TrackerControlValue> values, int channel, TrackerControl what, string name, string text, string? unit, int min, int max)
        {
            if (text.Length == 0) return;
            if (Automation.Is(text))
            {
                values.Add(new TrackerControlValue(channel, what, UnitValues.Normalize(text, unit), 0, min, max) { Points = TrackerPoints.Of(text) });
            }
            else if (Hundredths(text, unit) is not { } number)
            {
                Wrong("AMP5371", name, text, $"{name} \"{text}\" is not a number" + (unit is null ? "." : $" of {unit}."));
            }
            else if (Math.Clamp(number, min, max) is not 0 and var value)
            {
                values.Add(new TrackerControlValue(channel, what, null, value, min, max));
            }
        }

        private List<TrackerPluginLine> PluginLines()
        {
            List<TrackerPluginLine> lines = [];
            foreach (SectionNode section in block.Sections.Where(s => s.Kind == "plugin"))
            {
                int slot = NumberOf(section);
                if (!module.Plugins.Any(p => p.Slot == slot))
                {
                    Wrong("AMP7106", "plugin", section.Label ?? string.Empty, $"The module has no plugin in slot {section.Label}.");
                    continue;
                }

                int mix = Hundredths(Option(section, "mix"), "%") is { } written ? Math.Clamp(written, 0, 10_000) : 10_000;
                lines.Add(new TrackerPluginLine(slot, Option(section, "id"), Option(section, "state"), Option(section, "enabled") != "off", mix));
            }

            return lines;
        }
    }
}
