using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The renderer of the <c>tracker</c> block: the mix, the lanes, the notes, the controls and the warnings of a module. It plays through <see cref="TrackerRun"/>, as the live
/// twins do, so a take and live play are the same samples.
/// </summary>
internal sealed class TrackerRenderer : IFileDurationPlanner
{
    private const int Chunk = 1024;

    /// <inheritdoc/>
    public string BlockType => "tracker";

    /// <inheritdoc/>
    public string Id => "builtin.tracker";

    /// <inheritdoc/>
    public string Version => string.Create(CultureInfo.InvariantCulture, $"1/{TrackerPlayer.EngineRevision}/{TrackerRun.Revision}");

    /// <inheritdoc/>
    public string ToolprintJson => JsonSerializer.Serialize(new { engine = "ample-tracker", dsp = "float" });

    /// <inheritdoc/>
    /// <remarks>The length of the module as this block plays it: its speed, its repeats, its first and last place and its tail. Notes from the song have the length of what gives them.</remarks>
    public long? PlannedFrames(BlockNode block, TemplateSpec spec, BuildFiles files, BlockClock clock, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(clock);
        TrackerLoadResult load = TrackerFiles.TryLoad(files, block, TrackerLimits.Default, token);
        if (load.Loaded is not { } loaded) return null;
        // a loop needs the length of the block; without one it has the default of every block
        if (TrackerFiles.Value(block, "end") == "loop") return null;
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, clock, 0, TrackerLimits.Default, token);
        settings.ThrowIfWrong();
        return settings.Options.PlayPatterns ? TrackerPlanCache.Get(loaded, settings.Options, TrackerLimits.Default, token).LengthFrames : null;
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RenderRequest r = request;
        TrackerPrepared prepared = TrackerPrepared.Of(
            BuildFiles.Of(r.ProjectRoot, r.AmpleRoot), r.Block, BlockClock.Of(r), LastBar(r), r.Inputs.GetValueOrDefault("notes"), TrackerLimits.Default, cancellationToken);
        List<string> warnings = [.. prepared.Warnings];
        IReadOnlySet<string> wanted = r.WantedOutputs ?? TrackerOutputs.All(prepared.Settings.Routing);
        List<RenderOutput> outputs = [];
        using (TrackerPluginRack? rack = TrackerPluginHost.Start(r.ProjectRoot, prepared.Loaded, prepared.Settings, live: false, prepared.Plan, warnings, cancellationToken))
        {
            Sound(r, prepared, rack, wanted, outputs, cancellationToken);
        }

        outputs.AddRange(TrackerOutputs.Data(prepared, wanted, r.FirstBar, LastBar(r) - r.FirstBar + 1, warnings, cancellationToken));
        if (warnings.Count > 0) outputs.Add(new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings))));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(outputs);
    }

    // the last bar of the render by the bars of the song (with later tempos the request itself is one long bar)
    internal static int LastBar(RenderRequest r) => r.Span?.Bars ?? (r.FirstBar + r.BarCount - 1);

    private static void Sound(
        RenderRequest r, TrackerPrepared prepared, TrackerPluginRack? rack, IReadOnlySet<string> wanted, List<RenderOutput> outputs, CancellationToken token)
    {
        string[] names = [.. TrackerOutputs.Sounds(prepared.Settings.Routing).Where(wanted.Contains)];
        if (names.Length == 0) return;
        long length = (long)r.BarCount * r.SamplesPerBar;
        bool floats = InstrumentOut.Floats("tracker", r);
        RenderLimits.CheckOutputs(length, names.Length, floats ? 8 : 4);   // before anything is allocated
        int frames = (int)length;
        TrackerRun run = new(prepared, rack?.Plugins) { Turns = rack?.Place is { } place ? plan => place(plan.Module, plan, 0) : null };
        long before = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        if (before > 0)
        {
            r.Report?.Invoke(new ProgressReport(0, "to the first bar"));
            run.Advance(before, token);
        }

        byte[][] takes = [.. names.Select(_ => floats ? FloatTake.Header(frames, stereo: true, r.SampleRate) : StereoWav.Header(frames, r.SampleRate))];
        float[]?[] buffers = new float[]?[TrackerRun.Outputs];
        int[] slots = [.. names.Select(TrackerOutputs.SlotOf)];
        foreach (int slot in slots) buffers[slot] = new float[2 * Chunk];
        int percent = -1;
        for (int at = 0; at < frames; at += Chunk)
        {
            token.ThrowIfCancellationRequested();
            int count = Math.Min(Chunk, frames - at);
            run.Render(buffers, count);
            for (int o = 0; o < takes.Length; o++) Store(buffers[slots[o]]!, takes[o], at, count, floats);
            int now = (int)(100L * at / frames);
            if (now != percent) r.Report?.Invoke(new ProgressReport((percent = now) / 100.0));
        }

        for (int o = 0; o < takes.Length; o++) outputs.Add(new RenderOutput(names[o], takes[o]));
    }

    private static void Store(float[] from, byte[] take, int at, int frames, bool floats)
    {
        if (floats)
        {
            Span<byte> to = take.AsSpan(44 + (at * 8), frames * 8);
            for (int i = 0; i < 2 * frames; i++) BinaryPrimitives.WriteSingleLittleEndian(to[(4 * i)..], from[i]);
            return;
        }

        Span<byte> steps = take.AsSpan(44 + (at * 4), frames * 4);
        for (int i = 0; i < 2 * frames; i++) BinaryPrimitives.WriteInt16LittleEndian(steps[(2 * i)..], FloatTake.Round(from[i]));
    }
}

/// <summary>The outputs of a tracker block: which there are, and what is in those that are no sound.</summary>
public static class TrackerOutputs
{
    /// <summary>The whole sound of the block: <c>audio</c> in a song, <c>mix</c> in the parsed song and in the take, as for a sequencer (internalName in the template).</summary>
    public const string Mix = "mix";

    /// <summary>The outputs a block has: the mix and the notes always, a lane, a notes lane or a control when its line is written.</summary>
    /// <param name="routing">The lists of the block.</param>
    /// <returns>The names, without the warnings (those are there when there are any).</returns>
    public static IReadOnlySet<string> All(TrackerRouting routing)
    {
        ArgumentNullException.ThrowIfNull(routing);
        HashSet<string> all = [.. Sounds(routing), "notes"];
        all.UnionWith(routing.NoteLaneItems.Keys.Order().Select(n => FormattableString.Invariant($"notes{n}")));
        all.UnionWith(routing.ControlLines.Keys.Order().Select(n => FormattableString.Invariant($"control{n}")));
        return all;
    }

    /// <summary>The outputs that are sound: the mix, then the lanes in order.</summary>
    /// <param name="routing">The lists of the block.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> Sounds(TrackerRouting routing)
    {
        ArgumentNullException.ThrowIfNull(routing);
        return [Mix, .. routing.LaneItems.Keys.Order().Select(n => FormattableString.Invariant($"lane{n}"))];
    }

    /// <summary>The place of a sound in <see cref="TrackerRun.Render"/>: 0 for the mix (<c>mix</c> or <c>audio</c>), 1 to 8 for a lane.</summary>
    /// <param name="output">The name.</param>
    /// <returns>The place, or -1 for an output that is no sound.</returns>
    public static int SlotOf(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (output is Mix or "audio") return 0;
        return output.Length == 5 && output.StartsWith("lane", StringComparison.Ordinal) && output[4] is >= '1' and <= '8' ? output[4] - '0' : -1;
    }

    /// <summary>The notes and controls of a block, made from its plan: nothing is played for them.</summary>
    /// <param name="prepared">The block.</param>
    /// <param name="wanted">The outputs that are asked for.</param>
    /// <param name="firstBar">The first bar of the render, from 1.</param>
    /// <param name="bars">The bars of the render.</param>
    /// <param name="warnings">Takes what the notes leave out.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The outputs.</returns>
    public static IReadOnlyList<RenderOutput> Data(
        TrackerPrepared prepared, IReadOnlySet<string> wanted, int firstBar, int bars, ICollection<string> warnings, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(warnings);
        TrackerRouting routing = prepared.Settings.Routing;
        BlockClock clock = prepared.Settings.Clock;
        List<RenderOutput> outputs = [];
        int[] lanes = [.. routing.NoteLaneItems.Keys.Order().Where(n => wanted.Contains(FormattableString.Invariant($"notes{n}")))];
        if (wanted.Contains("notes") || lanes.Length > 0)
        {
            IReadOnlyList<TrackerNoteEvent> events = TrackerNotes.Events(prepared.Plan, token);
            IReadOnlyList<TrackerNoteTake.Note> notes = TrackerNoteTake.Of(prepared, events, token);
            long from = clock.StartOf(firstBar), to = clock.StartOf(firstBar + bars);
            TrackerNoteTake.Note[] here = [.. notes.Where(n => n.Frame >= from && n.Frame < to)];
            if (wanted.Contains("notes")) outputs.Add(new RenderOutput("notes", TrackerNoteTake.Encode(here, clock, routing.MidiChannelOf)));
            foreach (int lane in lanes)
            {
                IEnumerable<TrackerNoteTake.Note> own = here.Where(n => routing.TakesNote(lane, n.First.Channel, n.First.Instrument));
                outputs.Add(new RenderOutput(FormattableString.Invariant($"notes{lane}"), TrackerNoteTake.Encode(own, clock, routing.MidiChannelOf)));
            }

            foreach (string said in TrackerNoteTake.Said(TrackerNotes.Project(prepared.Plan, new TrackerNoteOptions(), events, token).Losses)) warnings.Add(said);
        }

        foreach ((int number, TrackerControlLine line) in routing.ControlLines.OrderBy(c => c.Key))
        {
            string name = FormattableString.Invariant($"control{number}");
            if (wanted.Contains(name)) outputs.Add(new RenderOutput(name, Control(prepared, line, firstBar, bars, token).Encode()));
        }

        return outputs;
    }

    /// <summary>A movement of the module as a control of the song: 1000 values a second, each the step that holds there.</summary>
    /// <param name="prepared">The block.</param>
    /// <param name="line">What it follows.</param>
    /// <param name="firstBar">The first bar, from 1.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The control.</returns>
    public static ControlCurve Control(TrackerPrepared prepared, TrackerControlLine line, int firstBar, int bars, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        BlockClock clock = prepared.Settings.Clock;
        TrackerControlSource source = new(Kind(line.Kind), line.A, line.B);
        IReadOnlyList<(long Frame, int Value)> steps = TrackerNotes.Controls(prepared.Plan, source, token);
        long first = clock.StartOf(firstBar);
        int[] values = new int[(int)(((clock.StartOf(firstBar + bars) - first) * ControlCurve.Rate / clock.Rate) + 1)];
        int part = 0, step = -1;
        IReadOnlyList<(long Start, long End)> parts = prepared.Places.Parts;
        for (int i = 0; i < values.Length; i++)
        {
            long frame = first + ((long)i * clock.Rate / ControlCurve.Rate);
            while (part < parts.Count && frame >= parts[part].End)
            {
                part++;
                if (prepared.Places.Restart) step = -1;
                if (prepared.Plans.Count > 0 && part < parts.Count) steps = TrackerNotes.Controls(prepared.PlanOf(part), source, token);
            }

            if (part >= parts.Count || frame < parts[part].Start) continue;   // 0 where the block is silent
            long own = prepared.Places.Restart ? frame - parts[part].Start : frame;
            while (step + 1 < steps.Count && steps[step + 1].Frame <= own) step++;
            values[i] = step < 0 ? 0 : steps[step].Value;
        }

        return new ControlCurve(firstBar, null, values);
    }

    private static TrackerControlKind Kind(string word) => word switch
    {
        "volume" => TrackerControlKind.Volume,
        "pan" => TrackerControlKind.Pan,
        "row" => TrackerControlKind.Row,
        "beat" => TrackerControlKind.Beat,
        "plugin" => TrackerControlKind.Plugin,
        "macro" => TrackerControlKind.Macro,
        _ => TrackerControlKind.Global,
    };
}

/// <summary>What the plan of a take says about a tracker block besides its own lines: the music, whatever file it is in, and the outputs that are asked for.</summary>
public static class TrackerBuildInputs
{
    /// <summary>The outputs of a block that something in the song reads. The mix is always one: the block card and Listen play it.</summary>
    /// <param name="block">The block.</param>
    /// <param name="readers">Every connection of the song.</param>
    /// <returns>The names.</returns>
    public static IReadOnlySet<string> Wanted(BlockNode block, IEnumerable<FromLine> readers)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(readers);
        IEnumerable<string> read = readers.Where(f => !f.Disabled && f.Block == block.Name).Select(f => f.Output == "audio" ? TrackerOutputs.Mix : f.Output);
        return new HashSet<string>([.. read, TrackerOutputs.Mix], StringComparer.Ordinal);
    }

    /// <summary>The inputs of the plan, or null when the music cannot be loaded (the render says why).</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block.</param>
    /// <param name="wanted">The outputs that are asked for.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>Pairs of a text that names the content and what it is.</returns>
    public static IReadOnlyList<(string Value, string What)>? Of(BuildFiles files, BlockNode block, IReadOnlySet<string> wanted, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(wanted);
        if (TrackerFiles.TryLoad(files, block, TrackerLimits.Default, token).Loaded is not { } loaded) return null;
        List<(string Value, string What)> inputs =
        [
            ("tracker-music:" + loaded.Identity, "music"),
            ("tracker-outputs:" + string.Join(',', wanted.Order(StringComparer.Ordinal)), "outputs"),
        ];
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block), 0, TrackerLimits.Default, token);
        if (TrackerPluginHost.Facts(files.ProjectRoot, loaded, settings, live: false) is { } plugins) inputs.Add(("tracker-plugins:" + plugins.Identity, "plugins"));
        return inputs;
    }

    /// <summary>The block without the lines that only say where its music is: the same music in another file, or in the song, is the same take.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A copy.</returns>
    public static BlockNode WithoutMusic(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Where(p => p.Name is not ("file" or "source" or "samples")));
        return copy;
    }
}
