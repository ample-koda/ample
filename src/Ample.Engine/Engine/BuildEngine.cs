using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Audio.Midi;
using Ample.Audio.Random;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Engine;

/// <summary>A range of bars to render (a preview of part of the song).</summary>
/// <param name="FirstBar">First bar (1-based).</param>
/// <param name="Bars">Number of bars.</param>
public sealed record BarRange(int FirstBar, int Bars);

/// <summary>Options of a build.</summary>
/// <param name="Intent"><c>bake</c> (full quality) or <c>preview</c> (low sample rate, optional range).</param>
/// <param name="Range">Only these bars (previews).</param>
/// <param name="Only">Build only this block and what it needs.</param>
/// <param name="Parallelism">How many blocks may render at the same time: 0 for no wish (the project's number, else the cores); a number is a wish that the project and the server can only lower (see <see cref="BuildParallelism"/>).</param>
/// <param name="ExtraRenderers">Renderers added to the built-in ones (plugins, tests).</param>
/// <param name="Progress">Called with a block name and status when a block is done and its take is stored (a write that fails or is dropped by a stop is told as failed or cancelled).</param>
/// <param name="Control">Seeds, selected takes and pinned melodies (freeze ladder); null for none.</param>
/// <param name="Override">A one-block override (variant seed, intent, forced render, parent plan).</param>
/// <param name="Detail">Called while blocks are queued and render, with how far each block is (and its sub-steps).</param>
public sealed record BuildOptions(string Intent = "bake", BarRange? Range = null, string? Only = null, int Parallelism = 0, IReadOnlyList<IBlockRenderer>? ExtraRenderers = null, Action<string, string>? Progress = null, IBuildControl? Control = null, BlockOverride? Override = null, Action<BlockProgress>? Detail = null)
{
    /// <summary>Gets unsaved project module sources to use for this build, keyed by relative project path.</summary>
    public IReadOnlyDictionary<string, string>? ModuleSources { get; init; }
    /// <summary>Gets the folder of the song file, when known (the AMP5350 text names it when a file is there but the folder is not the project).</summary>
    public string? SongFolder { get; init; }

    /// <summary>
    /// Gets how the rendered takes are stored: <see cref="TakeStore.AsConfigured"/> (packed during the build, as before), or plain for now, packed by the host
    /// afterwards (<see cref="Takebank.CompressTakes"/>) or never for a store that is thrown away (owner, 2026-12-19: plain during the build).
    /// </summary>
    public TakeStore Store { get; init; }

    /// <summary>
    /// Gets whether a rendered take is written behind the build (plan D step 6, on by default): the render worker hashes it and goes on, the writer stores it,
    /// and the blocks after it read it from memory; the build returns when every take is written. Off: every block writes its own take before it is done.
    /// Either way the takes and their ids are the same.
    /// </summary>
    public bool WriteBehind { get; init; } = true;

    /// <summary>A seam for tests: awaited before each write of a take written behind the build; null for none.</summary>
    internal Func<Task>? BeforeWrite { get; init; }

    /// <summary>Gets how the host parses another song of the project for an import-amplet block (with its module library); null: the project's modules only.</summary>
    public Func<string, AmpleDocument>? ParseSong { get; init; }

    /// <summary>Gets host-enforced renderer settings, keyed by renderer settings prefix and name.</summary>
    public IReadOnlyDictionary<string, string>? RendererSettings { get; init; }

    /// <summary>Gets whether the blocks of a song an import-amplet block builds report their progress too, named <c>import/block</c> (the export window shows them per song).</summary>
    public bool ReportImports { get; init; }

    /// <summary>Gets whether to only work out the plan of every block and look for its take (a dry run): nothing is rendered or stored, a block without a take is <c>stale</c>.</summary>
    public bool PlanOnly { get; init; }

    /// <summary>Gets what is called with the result of each block as soon as it is done (its take id included), on the build's own loop; null for none. It must not throw:
    /// it runs inside the build's loop, so an exception ends the build (as for <c>Progress</c>).</summary>
    public Action<BlockResult>? Finished { get; init; }

    /// <summary>Gets several blocks to build with what feeds them, in one build (Pulse: the notes of every note block in one pass); null for <see cref="Only"/>.</summary>
    public IReadOnlyCollection<string>? OnlyBlocks { get; init; }

    /// <summary>
    /// Gets a hand-over of saved audio (plan bundles BU02): asked for a block that has no take yet, it may return the outputs of that block, which are then stored as its take
    /// instead of rendering. Used when a library bundle is placed, so a generative block sounds exactly as it was saved.
    /// </summary>
    public Func<string, IReadOnlyList<RenderOutput>?>? Adopt { get; init; }

    /// <summary>
    /// Gets the bars of a fast draft of a range (0: exact). With a range, the blocks after a mixer are made from this many bars before the range to one bar
    /// after it instead of over the whole song, and the master take is cut from that: faster, and the same as the exact take only when no state reaches back
    /// further and no look-ahead reaches past the bar after the range. Its plans differ from the exact ones, so a draft is never taken for the exact take.
    /// </summary>
    public int PreRollBars { get; init; }

    /// <summary>Gets a recorder of the sample files and SoundFont presets the blocks use. With it the build renders every block again (no take is reused), so the record is complete.</summary>
    public UsageTrace? Trace { get; init; }

    /// <summary>
    /// Gets the claims shared by the builds that may run side by side on one project (one render per plan at a time, the second finds the take); null when
    /// this build runs alone. It changes no plan and no take: only who renders first.
    /// </summary>
    public PlanClaims? Claims { get; init; }

    /// <summary>
    /// Gets whether a finished full build also records the checkpoints Pulse seeks from (plan/pulse/segments-on-demand.md, T1b): after the takes are made, the planner's walk takes the saved
    /// state of every instrument and effect at the bar lines and keeps it in the project's private cache (<see cref="Segments.CheckpointRecorder"/>). It reads the takes and changes none of them.
    /// Off by default: it costs about as much again as the build.
    /// </summary>
    public bool RecordCheckpoints { get; init; }

    /// <summary>Gets how many threads the checkpoint walk uses (0: the cores, at most 4).</summary>
    public int CheckpointLanes { get; init; }
}

/// <summary>One sub-step of a block and how far it is (null: busy, end unknown).</summary>
/// <param name="Name">The name of the step.</param>
/// <param name="Fraction">How far it is from 0 to 1, or null.</param>
public sealed record StepProgress(string Name, double? Fraction);

/// <summary>How far a block is while a build runs.</summary>
/// <param name="Block">The block name.</param>
/// <param name="State"><c>queued</c> or <c>running</c>.</param>
/// <param name="Fraction">The whole block from 0 to 1.</param>
/// <param name="Steps">The sub-steps the renderer reported, in order.</param>
public sealed record BlockProgress(string Block, string State, double Fraction, IReadOnlyList<StepProgress> Steps);

/// <summary>What the freeze ladder tells the engine.</summary>
public interface IBuildControl
{
    /// <summary>Gets the seed to use for a block, or null for the derived default.</summary>
    ulong? SeedFor(string block);

    /// <summary>Gets the take selected for a block, or null.</summary>
    string? SelectedTake(string block);

    /// <summary>Gets the data id of the melody plan pinned for a block (<c>freeze plan</c>), or null.</summary>
    string? PinnedMelodyDataId(string block);
}

/// <summary>A one-block override of a build.</summary>
/// <param name="Block">The block.</param>
/// <param name="Seed">Seed to use instead of the block's seed.</param>
/// <param name="Intent">Plan intent for this block (for example <c>variant</c> or <c>verify</c>).</param>
/// <param name="Force">Render even when a take for the plan exists (to check reproduction).</param>
/// <param name="ParentPlanId">The plan this one regenerates.</param>
/// <param name="Parameters">Temporary parameter values for a variant; they are included in its render plan and never written to the song.</param>
/// <param name="ParameterOriginals">The source values for the temporary variant fields.</param>
/// <param name="VariantIndex">The stable zero-based position in a variant request.</param>
public sealed record BlockOverride(string Block, ulong? Seed, string? Intent, bool Force, string? ParentPlanId, IReadOnlyDictionary<string, string>? Parameters = null, IReadOnlyDictionary<string, string>? ParameterOriginals = null, int? VariantIndex = null);

/// <summary>What happened to one block.</summary>
/// <param name="Block">Block name.</param>
/// <param name="Status"><c>cached</c>, <c>rendered</c>, <c>deferred</c>, <c>skipped</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="TakeId">The take, when there is one.</param>
/// <param name="Message">Why it was skipped or failed.</param>
/// <param name="Seconds">Only for a block that rendered: the seconds it really worked (reading its inputs and rendering and storing it), not the time it waited for the scheduler or for its inputs. <c>null</c> for every other block.</param>
public sealed record BlockResult(string Block, string Status, string? TakeId, string? Message, double? Seconds = null)
{
    /// <summary>Of <see cref="Seconds"/>: reading the inputs from the take bank (issue 291).</summary>
    public double? LoadSeconds { get; init; }

    /// <summary>Of <see cref="Seconds"/>: the renderer and the changes after it.</summary>
    public double? RenderSeconds { get; init; }

    /// <summary>Of <see cref="Seconds"/>: hashing, packing and writing the take.</summary>
    public double? StoreSeconds { get; init; }

    /// <summary>Gets the seconds the writer spent on the take of this block, when it was written behind the build (its wait for its turn not included).</summary>
    public double? WriteSeconds { get; init; }

    /// <summary>Why the block rendered again: what differs from the plan of its latest earlier take (BL5 c), or null.</summary>
    public string? Why { get; init; }
}

/// <summary>The outcome of a build.</summary>
/// <param name="Blocks">Per block, in build order.</param>
/// <param name="MasterTakeId">The take of the master block (or the last audio block), if built.</param>
/// <param name="Hits">Blocks served from the cache.</param>
/// <param name="Misses">Blocks that had to be rendered.</param>
public sealed record BuildReport(IReadOnlyList<BlockResult> Blocks, string? MasterTakeId, int Hits, int Misses)
{
    /// <summary>The wall time of the build from the start of <c>BuildAsync</c> to its report, also for a build that only read the cache (issue 291).</summary>
    public double ElapsedSeconds { get; init; }

    /// <summary>Why fewer blocks rendered at the same time than the cores allow (the memory budget of a long song), or null when the budget did not lower it.</summary>
    public string? MemoryNote { get; init; }

    /// <summary>Gets the seconds the build waited at its end for the takes written behind it (plan D step 6); 0 when none were left.</summary>
    public double WriteWaitSeconds { get; init; }

    /// <summary>Gets what recording the checkpoints did (null: it was not asked for). Its time is not in <see cref="ElapsedSeconds"/>.</summary>
    public Segments.CheckpointRecord? Checkpoints { get; init; }
}

/// <summary>Builds a song: orders the blocks by their connections, and for each block either finds the take of an identical plan (cache hit) or stores the plan first (the Always rule), renders and commits a take. The cache key is the plan id, which includes the source of the block, the takes of its inputs, its seeds, the renderer and its settings, so changing one block re-renders it and what depends on it, and nothing else.</summary>
public sealed partial class BuildEngine(Takebank bank, SpecData spec, Guid projectId, string projectRoot, string? ampleRoot, Takebank? readOnlyCache)
{
    /// <summary>Tells why a block does nothing in this song and on this computer; the reason stays null when it may run.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="doc">The song.</param>
    /// <param name="reason">The reason.</param>
    static partial void PluginsOff(string blockType, AmpleDocument doc, ref string? reason);

    /// <summary>Gets whether an error of this engine may name folders of this machine (AMP5350): the CLI and the Studio set it; Lite and a server others reach do not.</summary>
    public bool ShowProjectPaths { get; init; }

    // What a disabled source does to an input is decided here and only here: a required input disables the block (and says so with AMP5253), an optional one is just left out.
    // A later template flag per input (for example onMissing: silence | error) plugs into NeedsInput without touching the callers.
    // the curves of the clip that are put on the sound after the render are read once before it, so a mistake in one is not said after a minute of work
    internal static void CheckCurves(RenderRequest r, CancellationToken cancellationToken)
    {
        PitchBend.Check(r);
        if (r.Template.Outputs.FirstOrDefault(o => o.Type == "audio")?.Name is { } role)
        {
            _ = ClipControls.Apply([new RenderOutput(role, Wav.Encode(new short[1], r.SampleRate, cancellationToken))], r, cancellationToken);
        }
    }

    private static bool NeedsInput(TemplateSpec template, string input) => template.Inputs.Any(p => p.Name == input && p.Required);

    /// <summary>
    /// The length in bars that a build gives a block: the placement span (gaps between placements included), its <c>bars</c> parameter, the playlist of an unplaced sequencer,
    /// else the length of the block that feeds it, else 8. The build and a host policy (the Remix speech quota) both use this one definition.
    /// </summary>
    /// <param name="block">The block to measure.</param>
    /// <param name="doc">The song the block belongs to.</param>
    /// <param name="files">The files of the song: of its project (<see cref="BuildFiles.Of"/>), of the host, or <see cref="BuildFiles.None"/> when it has none.</param>
    /// <param name="spec">The templates of the project, never those of the document alone: <see cref="AmpleDocument.Spec"/> is null for a song without components.</param>
    /// <returns>The bars.</returns>
    /// <remarks>
    /// No argument has a default and none may be null: a caller that leaves the files or the templates out measures a block that needs them wrongly, and gets 8 bars.
    /// </remarks>
    public static int EffectiveBars(BlockNode block, AmpleDocument doc, BuildFiles files, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(spec);
        Dictionary<string, IBlockRenderer> renderers = BuiltInRenderers.All.ToDictionary(r => r.BlockType);
        return BlockTiming.Bars(block, doc, [], InferredBars(doc, renderers, spec, files, CancellationToken.None));
    }

    /// <summary>The bars an echo rings on after its input ends (<see cref="EchoRing"/>), as the build counts them; they are part of <see cref="EffectiveBars"/>.</summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="files">The files of the song.</param>
    /// <param name="spec">The templates of the project.</param>
    /// <returns>The bars; 0 for a block that does not ring on.</returns>
    internal static int RingBars(BlockNode block, AmpleDocument doc, BuildFiles files, SpecData spec) =>
        BlockTiming.RingBars(block, doc, InferredBars(doc, BuiltInRenderers.All.ToDictionary(r => r.BlockType), spec, files, CancellationToken.None));

    /// <summary>
    /// The bars a build of the whole song renders of a block: those of the song, with the bars of a tail, for a block on the time of the song (a mixer, the master and the
    /// effects behind them), else its own (<see cref="EffectiveBars"/>). A live twin in a song with later tempos or meters sees them as one long bar, as the renderer does.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="files">The files of the song: a block without a placement can be as long as the file it plays.</param>
    /// <param name="spec">The templates of the project. A document has templates of its own only when it brings components (<see cref="AmpleDocument.Spec"/>); those come first.</param>
    /// <returns>The bars.</returns>
    public static int RenderedBars(BlockNode block, AmpleDocument doc, BuildFiles files, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);   // without templates no block has a length of its own, and the rule would answer 8 bars
        spec = doc.Spec ?? spec;
        if (!BlockTiming.IsArranged(block, doc, [])) return EffectiveBars(block, doc, files, spec);
        List<BlockNode> blocks = [.. doc.Blocks.Where(b => !b.Skipped && spec.Templates.ContainsKey(b.Type) && b.Class.Length > 0)];
        Dictionary<string, IBlockRenderer> renderers = BuiltInRenderers.All.ToDictionary(r => r.BlockType);
        int bars = SongBars(blocks, InferredBars(doc, renderers, spec, files, CancellationToken.None));
        return blocks.LastOrDefault(b => b.Type == "master") is { } master && MasterTail.IsOn(master) ? bars + MasterTail.Bars(SongClockOf(doc), bars) : bars;
    }

    /// <summary>
    /// The timing of the live twin of one block: in a song with later tempos or meters its clock starts at the bar where the block (or what feeds it) starts, and it has the
    /// bars that the build renders. The same timing in any other song.
    /// </summary>
    /// <param name="timing">The timing of the song.</param>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates of the project.</param>
    /// <param name="files">The files of the song (<see cref="RenderedBars"/>).</param>
    /// <returns>The timing of the block.</returns>
    public static StreamTiming LiveTimingOf(StreamTiming timing, BlockNode block, AmpleDocument doc, SpecData spec, BuildFiles files)
    {
        ArgumentNullException.ThrowIfNull(timing);
        timing = timing with { ClockStart = ClockStartOf(doc, block, timing.SongRate) };
        return timing.Song is null ? timing : timing with { Song = SongClockOf(doc, block), Bars = RenderedBars(block, doc, files, spec) };
    }

    /// <summary>The sample of the song where bar 1 of a block lies (its take starts there): what a free LFO or oscillator counts from. 0 for a block on the time of the song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="rate">The rate of the song's samples.</param>
    /// <returns>The sample.</returns>
    public static long ClockStartOf(AmpleDocument doc, BlockNode block, int rate)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        if (!FreePhase.Word.Types.Contains(block.Type)) return 0;   // only a synth and a sampler count a phase from the song
        int bar = FirstBarOf(doc, block);
        return bar > 1 ? SongClock.Of(doc.Project, rate).BarStart(bar) : 0;
    }

    /// <summary>
    /// The seed a block gets from its song (no build control, no variant): its own <c>seed</c> when it has one, else the one derived from the master seed and its
    /// name (the build sets 0 for a type that uses no seed). The build and a live twin (humanize, the drums' noise; W18, W20) share this one rule.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The seed.</returns>
    public static ulong SongSeed(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        ulong master = (ulong)(doc.Project?.MasterSeed ?? 0);
        Parameter? typed = block.Parameters.FirstOrDefault(p => p.Name == "seed" && ulong.TryParse(p.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _));
        return typed is null ? SeedDeriver.Derive(master, "block", block.Name, "seed", "seed") : ulong.Parse(typed.Value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The length in bars of a block that has no placement and no <c>bars</c> parameter, as far as it can be known before rendering: what the renderer of the
    /// block says about its own content (<see cref="IFileDurationPlanner"/>: the playlist of a sequencer, a tracker module) or about its own duration
    /// (<see cref="IBlockDurationPlanner"/>, speech). The duration is counted at the full sample rate and only the number of bars is rounded up, so a preview
    /// and a full build give a block the same bars.
    /// </summary>
    internal static Func<BlockNode, int?> InferredBars(
        AmpleDocument doc, IReadOnlyDictionary<string, IBlockRenderer> renderers, SpecData spec, BuildFiles files, CancellationToken token)
    {
        long tempoMilli = (long)((doc.Project?.Tempo ?? 92) * 1000 + 0.5);
        SongClock song = SongClock.Of(doc.Project, FullRate);
        int version = AmpleVersions.Of(doc.Project);
        return block =>
        {
            if (block.Parts.Count > 0 || block.Parameters.Any(p => p.Name == "bars")) return null;
            if (!renderers.TryGetValue(block.Type, out IBlockRenderer? renderer) || renderer is not (IBlockDurationPlanner or IFileDurationPlanner)) return null;
            if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) return null;

            // the bars are counted from where the block starts: a song with later tempos or meters has other bars there
            SongClock from = song.IsConstant ? song : song.From(BlockTiming.Origin(block, doc));
            if (from.BarFrames(1) <= 0) return null;
            BlockClock clock = new(FullRate, from.BarFrames(1), from.BeatsInBar(1), tempoMilli, version) { Song = song.IsConstant ? null : from };
            long? frames;
            try
            {
                if (renderer is IFileDurationPlanner reader)
                {
                    // content that is there lasts at least one bar, also when it has no frames
                    frames = reader.PlannedFrames(block, template, files, clock, token) is { } content ? Math.Max(1, content) : null;
                }
                else
                {
                    frames = ((IBlockDurationPlanner)renderer).PlannedSamples(block, template, FullRate, version);
                }
            }
            catch (AmpleException)
            {
                return null;   // the render reports it
            }

            if (frames is not > 0) return null;
            long bars = renderer is IFileDurationPlanner ? clock.BarsFor(frames.Value) : from.BarAt(frames.Value - 1);
            return bars >= int.MaxValue - 1 ? null : (int)bars;
        };
    }

    private static string? FileParameter(string projectRoot, BlockNode block, string name)
    {
        string value = block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        if (value.Length == 0) return null;
        string full = Ample.Audio.Engine.EngineFiles.Resolve(projectRoot, value);
        return File.Exists(full) ? full : null;
    }

    /// <summary>
    /// The files the voice sections of a drums block read through their sources: the samples and wavetables of a synth block a lane plays
    /// (<c>source synth:bell</c>) and the WAVs of a folder a lane takes its sound from (<c>source samples/kit.kick</c>, as the renderer reads it).
    /// </summary>
    private static IEnumerable<PlanInput> DrumSectionFiles(AmpleDocument doc, BlockNode block, string? projectRoot, string? ampleRoot)
    {
        if (projectRoot is null) yield break;
        foreach (string source in DrumKitSources.SectionSources(block))
        {
            string bare = DrumKitSources.Bare(source);
            if (DrumKitSources.IsSynth(source))
            {
                if (doc.Blocks.FirstOrDefault(b => !b.Skipped && b.Type == "synth" && b.Name == bare) is not { } synth) continue;
                foreach (string name in Ample.Audio.Voice.SynthFiles.Of(synth))
                {
                    string? full = null;
                    try
                    {
                        full = EngineFiles.Resolve(projectRoot, name);
                    }
                    catch (AmpleException)
                    {
                        // the renderer of the synth says why the file cannot be read
                    }

                    if (full is not null && File.Exists(full))
                    {
                        yield return new PlanInput("sample", "sha256:" + FileHashCache.Sha256Hex(full), Path.GetRelativePath(projectRoot, full).Replace('\\', '/'));
                    }
                }

                continue;
            }

            // a built-in kit or a .ampledrum file is in the plan through DrumKitSources.PlanOfSections; a folder is the whole value or the part before its last dot
            int dot = source.LastIndexOf('.');
            string? folder = SampleSet.IsFound(projectRoot, ampleRoot, source) ? source
                : dot > 0 && SampleSet.IsFound(projectRoot, ampleRoot, source[..dot]) ? source[..dot] : null;
            if (folder is null || DrumKits.IsVoiceKit(folder) || DrumVoiceFile.IsPath(folder)) continue;
            if (folder == DrumKits.Rusty) folder = DrumKits.RustyFolder;
            IReadOnlyList<(string Name, string Hash)> hashes;
            try
            {
                hashes = SampleSet.Hashes(projectRoot, ampleRoot, folder);
            }
            catch (Exception ex) when (ex is AmpleException or IOException)
            {
                continue;   // the renderer says why the folder cannot be read
            }

            foreach ((string name, string hash) in hashes) yield return new PlanInput("sample", hash, "drum-source:" + folder + "/" + name);
        }
    }

    /// <summary>The recording a block takes as reference: the voice to clone (voice-clone, parameter file) or the voice an ACE voice should come close to (ai-voice, parameter voice_sample).</summary>
    private static string? ReferenceFile(string projectRoot, BlockNode block) => block.Type switch
    {
        "voice-clone" => FileParameter(projectRoot, block, "file"),
        // a recording linked to the reference port wins over the file parameter
        "ai-voice" => block.Froms.Any(link => link.Input == "reference" && !link.Disabled) ? null : FileParameter(projectRoot, block, "voice_sample"),
        _ => null,
    };

    private static string ImplicitlyDisabled(string input, string upstream) => $"AMP5253: implicitly disabled, its required input '{input}' comes from '{upstream}', which is disabled.";

    // Blocks whose renderer never reads its seed: their plan carries seed 0, so changing the master seed (or the block name) does not make them a new take.
    private static readonly HashSet<string> SeedFree = new(StringComparer.Ordinal)
    {
        "midi-clip", "midi", "midi-render", "mixer", "bus", "master", "group", "lyrics", "mood-scene", "splitter", "synth",
        "click", "import-audio", "sampler", "send", "volume", "duck", "scratch", "pan", "fade", "crossfade", "sequencer", "tracker",
        "mda-piano", "mda-epiano", "mda-dx10", "opl",
        "import-amplet",   // the song it builds has its own seeds; the block itself draws none
    };

    /// <summary>
    /// The seed Build hands the renderer of a block that is not a variant: 0 for a seed-free type (<see cref="IsSeedFree"/>), else <see cref="SongSeed"/>.
    /// A live twin takes this one, so its random sources (the unison phases of a synth 2.0) are the take's.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The seed.</returns>
    public static ulong RenderSeed(AmpleDocument doc, BlockNode block) => IsSeedFree(block?.Type ?? throw new ArgumentNullException(nameof(block))) ? 0 : SongSeed(doc, block);

    /// <summary>Gets whether a block type never reads its seed (the plan then carries seed 0, whatever the master seed is).</summary>
    public static bool IsSeedFree(string blockType) =>
        SeedFree.Contains(blockType) || ControlBlocks.Types.Contains(blockType) || blockType is "trim" or "silence"
        || AudioEffects.All.Any(r => r.BlockType == blockType) || (ExtraEffects.Types.Contains(blockType) && blockType is not ("granular" or "ambience"))
        || (MidiEffects.All.Any(r => r.BlockType == blockType) && blockType is not ("midi-humanize" or "arpeggiator" or "marbles"));

    /// <summary>Gets whether the seed of a block follows the master seed: it has no custom seed, is not locked (<paramref name="locked"/>) and its type reads a seed.</summary>
    public static bool FollowsMasterSeed(BlockNode block, bool locked) => !locked && !IsSeedFree(block.Type) && !block.Parameters.Any(p => p.Name == "seed" && ulong.TryParse(p.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _));

    internal const int FullRate = 44100;
    /// <summary>
    /// The sample rate of a preview build (Play preview): lower than a full build so a preview renders fast. 22050 Hz keeps sound up to 11 kHz (cymbals, attacks);
    /// 11025 Hz sounded dull and hissed (it was the rate until 2026-11-02). To change it, change this number and PREVIEW_RATE in web/lib/preview-rate.mjs
    /// (the browser preview renders at the same rate; a test checks that the two agree).
    /// </summary>
    public const int PreviewRate = 22050;
    private static readonly Regex MidiModuleUse = new(@"^\s*use\s+(?<module>[A-Za-z0-9_-]+)(?:@[^\s{]+)?\s+as\s+(?<instance>[A-Za-z0-9_-]+)\s*\{", RegexOptions.CultureInvariant);
    private static readonly Regex MidiModuleHeader = new(@"^# midi-source version=1 format=[01] ppq=(\d+)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex MidiSourceEvent = new(@"^\s*# source-event track=(\d+) tick=(\d+) kind=(\w+) channel=(\d+) data1=(\d+) data2=(\d+) meta=(none|[0-9A-Fa-f]{2}) payload=([0-9A-Fa-f]*)\s*$", RegexOptions.CultureInvariant);

    private sealed record ModuleMidiSource(string Module, string Instance, string Path, string Hash, int Ppq, IReadOnlyList<(int Track, SmfEvent Event)> Events, IReadOnlyList<SmfTempo> Tempos);

    /// <summary>Creates an engine for a direct CLI or test build without a separately supplied AMPLE root.</summary>
    public BuildEngine(Takebank bank, SpecData spec, Guid projectId, string projectRoot) : this(bank, spec, projectId, projectRoot, null) { }

    /// <summary>Creates an engine that can reuse exact-plan takes from an additional read-only cache bank.</summary>
    public BuildEngine(Takebank bank, SpecData spec, Guid projectId, string projectRoot, string? ampleRoot) : this(bank, spec, projectId, projectRoot, ampleRoot, null) { }

    private sealed class MidiTempoTimeline
    {
        private readonly SmfTempo[] tempos;
        private readonly BigInteger[] elapsed;

        public MidiTempoTimeline(IReadOnlyList<SmfTempo> source)
        {
            tempos = [.. source];
            elapsed = new BigInteger[tempos.Length];
            for (int i = 1; i < tempos.Length; i++) elapsed[i] = elapsed[i - 1] + (BigInteger)(tempos[i].Tick - tempos[i - 1].Tick) * tempos[i - 1].MicrosecondsPerQuarter;
        }

        public int Sample(long tick, int ppq, int sampleRate, int samplesPerBar, int firstBar, int maximumSamples)
        {
            int low = 0, high = tempos.Length - 1;
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (tempos[mid].Tick <= tick) low = mid; else high = mid - 1;
            }
            BigInteger time = elapsed[low] + (BigInteger)(tick - tempos[low].Tick) * tempos[low].MicrosecondsPerQuarter;
            BigInteger sample = time * sampleRate / ((BigInteger)ppq * 1_000_000) - (BigInteger)(firstBar - 1) * samplesPerBar;
            return sample <= 0 ? 0 : sample >= maximumSamples ? maximumSamples : (int)sample;
        }
    }

    /// <summary>Gets the length of the song in seconds as a build would use it (the base of the size and time estimate).</summary>
    public double SongSeconds(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        SongClock clock = SongClock.Of(doc.Project, FullRate);
        return clock.IsConstant ? SongBars(doc) * 4 * 60.0 / (doc.Project?.Tempo ?? 92) : clock.Frames(1, SongBars(doc)) / (double)FullRate;
    }

    /// <summary>Gets the length of the song in bars as a build uses it (a block take that is not placed covers them all; the Fuse twins of instruments, W18).</summary>
    public int SongBars(AmpleDocument doc) => SongBars(doc, BuildFiles.Of(projectRoot, ampleRoot), spec);

    /// <summary>The same for a caller without an engine: the lap of a live tree.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="files">The files of the song: a tracker without a placement is as long as its file.</param>
    /// <param name="spec">The templates of the project.</param>
    /// <returns>The bars, without the tail of the master.</returns>
    public static int SongBars(AmpleDocument doc, BuildFiles files, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        List<BlockNode> blocks = [.. doc.Blocks.Where(b => !b.Skipped && spec.Templates.ContainsKey(b.Type) && b.Class.Length > 0)];
        Dictionary<string, IBlockRenderer> known = BuiltInRenderers.All.ToDictionary(r => r.BlockType);
        return SongBars(blocks, InferredBars(doc, known, spec, files, CancellationToken.None));
    }

    /// <summary>
    /// The bars until the last block of the song is over: those of the song, and under a master with its tail also those of an echo that rings on after them
    /// (<see cref="EchoRing"/>) and of what reads it. Without a tail the build ends with the song.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="files">The files of the song.</param>
    /// <param name="spec">The templates of the project.</param>
    /// <returns>The bars.</returns>
    public static int SoundingBars(AmpleDocument doc, BuildFiles files, SpecData spec)
    {
        int bars = SongBars(doc, files, spec);
        if (doc.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped) is not { } master || !MasterTail.IsOn(master)) return bars;
        return EchoEnds(doc).Select(b => BlockTiming.Origin(b, doc) - 1 + EffectiveBars(b, doc, files, spec)).Append(bars).Max();
    }

    /// <summary>The echoes that ring on after their input (<see cref="EchoRing"/>), the instruments whose last notes may (<see cref="LastNotes"/>),
    /// the files with <c>tail-bars</c>, and the blocks before a mixer, a bus or the master that read one: they last as long.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<BlockNode> EchoEnds(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int version = AmpleVersions.Of(doc.Project);
        List<BlockNode> own = [.. doc.Blocks.Where(b => !b.Skipped && !BlockTiming.IsArranged(b, doc, []))];
        List<BlockNode> longer = [.. own.Where(b => EchoRing.Rings(b, doc.Blocks, version) || LastNotes.Rings(b, doc.Blocks, version)
            || TailBars.Of(b) > 0)];
        HashSet<string> names = [.. longer.Select(b => b.Name)];
        for (int i = 0; i < longer.Count; i++)
        {
            foreach (BlockNode reader in own.Where(b => b.Froms.Any(f => !f.Disabled && f.Block == longer[i].Name) && names.Add(b.Name))) longer.Add(reader);
        }

        return longer;
    }

    /// <summary>The clock of a build (Fuse W59): its sample rate and the samples of one bar, the one rule the build and a live twin of an automated value share.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="intent">The build intent ("preview" renders at the preview rate).</param>
    /// <returns>The rate and the samples per bar.</returns>
    public static (int Rate, int SamplesPerBar) Clock(AmpleDocument doc, string? intent = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int rate = intent == "preview" ? PreviewRate : FullRate;
        long tempoMilli = (long)(((doc.Project?.Tempo ?? 92) * 1000) + 0.5);
        return (rate, FixedAudio.SamplesPerBar(rate, tempoMilli, doc.Project?.MeterNumerator ?? 4, doc.Project?.MeterDenominator ?? 4));
    }

    /// <summary>The clock of a build with every later tempo and meter of the song: where each bar and beat falls in frames.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="intent">The build intent ("preview" renders at the preview rate).</param>
    /// <returns>The clock.</returns>
    public static SongClock SongClockOf(AmpleDocument doc, string? intent = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return SongClock.Of(doc.Project, intent == "preview" ? PreviewRate : FullRate);
    }

    /// <summary>The clock of the bars of one block: bar 1 is the bar where the block (or, when it is not placed, what feeds it) starts in the song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="intent">The build intent ("preview" renders at the preview rate).</param>
    /// <returns>The clock; the song's own when it has one tempo and one meter.</returns>
    public static SongClock SongClockOf(AmpleDocument doc, BlockNode block, string? intent = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        SongClock song = SongClockOf(doc, intent);
        return song.IsConstant || BlockTiming.IsArranged(block, doc, []) ? song : song.From(BlockTiming.Origin(block, doc));
    }

    /// <summary>The bar of the song where the take of a block starts: 1 for a block that plays on the time of the song (a mixer, the master).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The bar, from 1.</returns>
    public static int FirstBarOf(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return BlockTiming.IsArranged(block, doc, []) ? 1 : Math.Max(1, BlockTiming.Origin(block, doc));
    }

    /// <summary>
    /// The bar an input of a block is placed at in the song (the one rule of the build, also for the live tree of Fuse and Pulse): an audio input of a
    /// timeline block (mixer, bus, master) whose block is not already on the song's time is placed at its origin (its first part, or that of what feeds
    /// it); 0 when the input is not placed (it plays as it is).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="owner">The block the input goes into.</param>
    /// <param name="from">The input.</param>
    /// <returns>The bar (1 is the start), or 0.</returns>
    public static int PlacedAt(AmpleDocument doc, SpecData spec, BlockNode owner, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        BlockNode? upstream = doc.Blocks.FirstOrDefault(b => b.Name == from.Block);
        bool placed = BlockTiming.IsTimeline(owner) && upstream is not null && !BlockTiming.IsArranged(upstream, doc, []) && IsSound(spec, upstream, from);
        return placed ? BlockTiming.Origin(upstream!, doc) : 0;
    }

    /// <summary>
    /// The bar of the song a sound begins at inside a send without a placement: its own (<see cref="InputPlaces"/>), or the first bar of the send, where ample 1 to 3 laid all of them.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="send">The send.</param>
    /// <param name="from">Its input.</param>
    /// <returns>The bar, or 0 for a sound on the time of the song.</returns>
    public static int BeginsInSend(AmpleDocument doc, BlockNode send, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(from);
        if (doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is not { } sound || BlockTiming.IsArranged(sound, doc, [])) return 0;
        return BlockTiming.Origin(InputPlaces.Places(send, AmpleVersions.Of(doc)) ? sound : send, doc);
    }

    // whether a wire carries sound: a control and notes are no take that can be cut to bars
    private static bool IsSound(SpecData spec, BlockNode? upstream, FromLine from) => upstream is not null
        && spec.Templates.TryGetValue(upstream.Type, out TemplateSpec? template) && template.Outputs.Any(p => p.Name == from.Output && p.Type == "audio");

    /// <summary>
    /// How many bars an audio input of a placed block that is not on the song's time (an effect <c>at 17 for 8</c>) is moved,
    /// so that the block reads the bars of its own placement: its first part minus the origin of the block that feeds it.
    /// The same for a block without a placement that puts its sounds on their own bars (<see cref="InputPlaces"/>).
    /// 0 when any other block has no placement of its own, is arranged, or starts where its input starts (the input then plays as it is).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="owner">The block the input goes into.</param>
    /// <param name="from">The input.</param>
    /// <returns>The shift in bars (negative when the block starts before its input).</returns>
    public static int InputShift(AmpleDocument doc, SpecData spec, BlockNode owner, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        bool places = InputPlaces.PlacesInput(owner, from, doc.Blocks, AmpleVersions.Of(doc));
        if ((owner.Parts.Count == 0 && !places) || BlockTiming.IsTimeline(owner)) return 0;
        BlockNode? upstream = doc.Blocks.FirstOrDefault(b => b.Name == from.Block);
        if (upstream is null) return 0;
        if (!IsSound(spec, upstream, from)) return 0;
        // a sound that lies on its own bars of the song: from the first bar of the block that reads it
        if (places) return TakeStartBar(doc, owner) - TakeStartBar(doc, upstream);
        // an effect with a window of its own after an arranged sound (ample 3): it reads the bars of its placement from the song's time, also from bar 1
        if (EffectWindow.Of(owner, doc.Blocks, AmpleVersions.Of(doc.Project)) is not null) return owner.Parts.Min(p => p.At) - BlockTiming.Origin(upstream, doc);
        if (BlockTiming.IsArranged(owner, doc, []) || BlockTiming.IsArranged(upstream, doc, [])) return 0;
        return owner.Parts.Min(p => p.At) - BlockTiming.Origin(upstream, doc);
    }

    /// <summary>
    /// The bars of an input that a placed block reads, when they are not simply its input from the first frame on: an effect at another bar than its sound, or one with
    /// at/for after a mixer (<see cref="EffectWindow"/>). The build cuts them out of the input's take before it makes the block; a live chain reads them there.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="owner">The block the input goes into.</param>
    /// <param name="from">The input.</param>
    /// <returns>The bar of the song where the input's own sound starts, the first bar that is read and how many; null when the input is read as it is.</returns>
    public static (int InputStart, int First, int Bars)? InputCut(AmpleDocument doc, SpecData spec, BlockNode owner, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(from);
        int shift = InputShift(doc, spec, owner, from);   // checks the other arguments
        if (shift == 0 && EffectWindow.Of(owner, doc.Blocks, AmpleVersions.Of(doc.Project)) is null) return null;
        if (KeyPlacedAt(doc, owner, from) > 0) return null;   // nothing is cut: it lies on the time of the song
        if (doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is not { } upstream) return null;
        return (TakeStartBar(doc, upstream), FirstRead(doc, owner, from, upstream, shift), BlockTiming.Bars(owner, doc, []));
    }

    /// <summary>
    /// The bar a key lies at when the block that listens to it is on the time of the song (behind a mixer or a bus): it is placed there as an input of a mixer is
    /// (<see cref="InputPlaces"/>).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="owner">The block the key goes into.</param>
    /// <param name="from">The key.</param>
    /// <returns>The bar, or 0 for any other block and for a key that is on the time of the song itself.</returns>
    public static int KeyPlacedAt(AmpleDocument doc, BlockNode owner, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        return InputPlaces.IsKey(owner, from) && InputPlaces.PlacesInput(owner, from, doc.Blocks, AmpleVersions.Of(doc)) && BlockTiming.IsArranged(owner, doc, [])
            && doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is { } key && !BlockTiming.IsArranged(key, doc, []) ? BlockTiming.Origin(key, doc) : 0;
    }

    /// <summary>
    /// The bars of a key that live play reads when the key is laid on the first frame of the block and lasts longer or shorter than it: as many as the block has, so that both begin again
    /// together. A build reads no more of the key than the block lasts, and silence after its end.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="owner">The block the key goes into.</param>
    /// <param name="key">The block that gives the key.</param>
    /// <returns>The bar where the sound of the key starts, the first bar that is read and how many; null when both last as long, and for a block on the time of the song.</returns>
    public static (int InputStart, int First, int Bars)? KeyLap(AmpleDocument doc, BlockNode owner, BlockNode key)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int lasts = BlockTiming.Bars(owner, doc, []), begins = TakeStartBar(doc, key);
        return BlockTiming.IsArranged(owner, doc, []) || BlockTiming.Bars(key, doc, []) == lasts ? null : (begins, begins, lasts);
    }

    /// <summary>
    /// The bars of a sound that live play reads for a crossfade or a vocoder that begins with it and lasts longer or shorter
    /// than it does (<see cref="InputPlaces"/>): the sound is silent after its end
    /// there, and does not begin again on its own.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="owner">The block the sound goes into.</param>
    /// <param name="from">The sound.</param>
    /// <returns>The bar where the sound starts, the first bar that is read and how many; null when it plays as it is.</returns>
    public static (int InputStart, int First, int Bars)? SoundLap(AmpleDocument doc, BlockNode owner, FromLine from)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(from);
        bool ruled = owner.Type is "crossfade" or "vocoder" && InputPlaces.PlacesInput(owner, from, doc.Blocks, AmpleVersions.Of(doc))
            && owner.Froms.Any(f => !f.Disabled && doc.Blocks.FirstOrDefault(b => b.Name == f.Block) is { } sound && TakeStartBar(doc, sound) > 1);
        return ruled && doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is { } read ? KeyLap(doc, owner, read) : null;
    }

    // the first bar of the song that is read of a sound that is moved: InputShift counts from the start of its take by the rule of InputPlaces, else from its first part
    private static int FirstRead(AmpleDocument doc, BlockNode owner, FromLine from, BlockNode upstream, int shift) =>
        shift + (InputPlaces.PlacesInput(owner, from, doc.Blocks, AmpleVersions.Of(doc)) ? TakeStartBar(doc, upstream) : BlockTiming.Origin(upstream, doc));

    /// <summary>
    /// The bar of the song where the first frame of a block's take sits (a full build): 1 for a block on the song's time (a mixer, bus or master, or a
    /// block fed by one), else its origin (its first part, or that of the block that feeds it), because such a block is made from its own start
    /// (<c>BlockTiming.Local</c>) and placed by the mixer. A part at bar <c>at</c> is at <c>at - TakeStartBar</c> bars into the take.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The bar (1 is the start of the song).</returns>
    public static int TakeStartBar(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return BlockTiming.IsArranged(block, doc, []) ? 1 : BlockTiming.Origin(block, doc);
    }

    /// <summary>Builds the document.</summary>
    public async Task<BuildReport> BuildAsync(AmpleDocument doc, BuildOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(doc);
        using IDisposable takes = await UseTakesAsync(cancellationToken).ConfigureAwait(false);   // no take goes away under a build
        doc = AmpleVersions.ForBuild(doc);   // an older song builds with its blocks carried to the current version (the same sound; the text stays)
        options ??= new BuildOptions();
        bool preview = options.Intent == "preview";
        long buildStarted = Stopwatch.GetTimestamp();
        int rate = preview ? PreviewRate : FullRate;
        double tempo = doc.Project?.Tempo ?? 92;
        long tempoMilli = (long)(tempo * 1000 + 0.5);
        Dictionary<string, ModuleMidiSource> midiModules = ReadMidiModules(projectRoot, doc, tempoMilli, options.ModuleSources);
        Dictionary<string, IBlockRenderer> renderers = [];
        foreach (IBlockRenderer r in BuiltInRenderers.All.Concat(options.ExtraRenderers ?? []))
        {
            renderers[r.BlockType] = r;
        }

        List<BlockNode> blocks = [.. doc.Blocks.Where(b => !b.Skipped && spec.Templates.ContainsKey(b.Type) && b.Class.Length > 0)];
        HashSet<string> wanted = options.OnlyBlocks is { } several ? [.. several.SelectMany(o => Needed(blocks, o))]
            : options.Only is null ? [.. blocks.Select(b => b.Name)] : Needed(blocks, options.Only);
        List<List<BlockNode>> levels = Levels(blocks.Where(b => wanted.Contains(b.Name)).ToList());

        int songBars = SongBars(blocks, InferredBars(doc, renderers, spec, BuildFiles.Of(projectRoot, ampleRoot), cancellationToken));
        SongClock clock = SongClockOf(doc, options.Intent);
        // tail on: the mix runs on after the last bar (up to MasterTail.CapSeconds) and the master take is cut where it is quiet (TailCutAsync); a range keeps its bars
        BlockNode? tailMaster = options.Range is null ? blocks.LastOrDefault(b => b.Type == "master" && MasterTail.IsOn(b)) : null;
        int tailBars = tailMaster is null ? 0 : MasterTail.Bars(clock, songBars);
        BarRange range = options.Range ?? new BarRange(1, songBars + tailBars);
        // every block is made over the whole song, also for a range: an effect after a mixer and the master's limiter carry state from the bars before the
        // range into it and look past its end, so a range is the same bars of the full build only when it is cut from the full takes (same plans, so a full
        // build's takes are reused). The master take of a range is that cut (RangeCutAsync)
        BarRange whole = new(1, songBars + tailBars);
        // a song with later tempos or meters is always made whole: its blocks see their bars as one, and a part of that is not the same bar
        BarRange made = (clock.IsConstant ? DraftSpan(options, songBars) : null) ?? whole;   // the bars the blocks after a mixer are made over (a fast draft: around the range)
        ConcurrentDictionaryLike results = new();
        List<BlockResult> report = [];
        // the number of blocks at the same time: the wish of the caller and the project, and no more than fit in the memory for a song of this length
        int byCores = BuildParallelism.Effective(options.Parallelism, BuildParallelism.OfProject(projectRoot));
        long budget = BuildParallelism.MemoryBudget(projectRoot);
        long frames = clock.Frames(made.FirstBar, made.Bars);
        int atOnce = Math.Min(byCores, BuildParallelism.ByMemory(frames, budget));
        double minutes = frames / (double)rate / 60, perBlockGb = frames * BuildParallelism.BytesPerFrame / 1e9, budgetGb = budget / 1e9;
        string? memoryNote = atOnce < byCores
            ? string.Create(CultureInfo.InvariantCulture,
                $"{atOnce} block(s) at a time instead of {byCores}: every block is made over {minutes:0.0} minutes (the tail of the master included), "
                + $"about {perBlockGb:0.0} GB per block, and {budgetGb:0.0} GB may be used (settings.build.memoryGb of the project or AMPLE_BUILD_MEMORY_GB sets it).")
            : null;
        using SemaphoreSlim gate = new(atOnce);
        BuildWrites writes = new(atOnce);
        foreach (BlockNode queued in levels.SelectMany(l => l))
        {
            options.Detail?.Invoke(new BlockProgress(queued.Name, "queued", 0, []));
        }

        // a block starts as soon as its own inputs have finished (under the limit of the gate), not when every block of its level has: a slow generator on one branch does not hold back an
        // independent chain that is ready. The report keeps the order of the levels, and a mixer still waits for all of its inputs (issue 288)
        Dictionary<string, Task<BlockResult>> running = new(StringComparer.Ordinal);
        List<BlockNode> inOrder = [.. levels.SelectMany(l => l)];

        async Task<BlockResult> RunOneAsync(BlockNode b)
        {
            try { await gate.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return new BlockResult(b.Name, "cancelled", null, "The build was cancelled before this block started."); }
            try
            {
                if (b.Flags.Contains("disabled")) return new BlockResult(b.Name, "disabled", null, "This block is disabled.");
                if (b.Type is "mixer" or "bus" && b.Froms.All(f => f.Disabled || results.Get(f.Block)?.Status == "disabled")) return new BlockResult(b.Name, "disabled", null, "No active mixer inputs.");
                if (b.Froms.Any(f => f.Disabled) && !b.Froms.Any(f => !f.Disabled) && b.Type is not ("mixer" or "bus")) return new BlockResult(b.Name, "disabled", null, "No active connections.");
                FromLine? disabledInput = b.Froms.FirstOrDefault(f => (f.Disabled || results.Get(f.Block)?.Status == "disabled") && (NeedsInput(spec.Templates[b.Type], f.Input) || spec.Templates[b.Type].Inputs.Any(p => p.Name == "render_in") && f.Input is "in" or "render_in"));
                if (disabledInput is not null) return new BlockResult(b.Name, "disabled", null, ImplicitlyDisabled(disabledInput.Input, disabledInput.Block));
                if (RenderChain.IsDeferred(b, doc, spec, wanted, options.Only)) return new BlockResult(b.Name, "deferred", null, null);
                try
                {
                    return await BuildBlockAsync(b, doc, renderers, results, preview, rate, clock, made, songBars, tempoMilli, midiModules, options.Intent, options, writes,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return new BlockResult(b.Name, "cancelled", null, "The build was cancelled before this block completed."); }
                // an AmpleException while the block is planned and its inputs are loaded (before its take ticket, #2553) fails this block
                // alone, as in the render: its dependants fail with "required input did not complete", independent blocks still build
                // and the caller gets the report. Not caught here, so they still stop the build: a cancel (above), a refusal of the whole
                // build that is not an AmpleException (Lite limits), a programming error, and an import-amplet that cannot be made
                // (docs/language/07-references-and-modules.md)
                catch (AmpleException ex) when (b.Type != "import-amplet" && ex.Message.Length > 0)
                {
                    return new BlockResult(b.Name, "failed", null, $"{ex.DiagnosticCode}: {ex.Message}");
                }
            }
            finally
            {
                gate.Release();
            }
        }

        // the build was stopped before this block: it failed only when an input it needs failed; an input that was stopped too makes it stopped, not broken
        BlockResult CancelledBeforeStart(BlockNode block)
        {
            bool Needed(FromLine f) => !f.Disabled
                && (NeedsInput(spec.Templates[block.Type], f.Input) || (spec.Templates[block.Type].Inputs.Any(p => p.Name == "render_in") && f.Input is ("in" or "render_in")));
            if (block.Froms.FirstOrDefault(f => Needed(f) && results.Get(f.Block)?.Status == "failed") is { } broken)
            {
                return new BlockResult(block.Name, "failed", null, $"Required input '{broken.Input}' from '{broken.Block}' did not complete (failed).");
            }

            return block.Froms.FirstOrDefault(f => Needed(f) && results.Get(f.Block)?.Status == "cancelled") is { } stopped
                ? new BlockResult(block.Name, "cancelled", null, $"Required input '{stopped.Input}' from '{stopped.Block}' was cancelled.")
                : new BlockResult(block.Name, "cancelled", null, "The build was cancelled before this block started.");
        }

        async Task<BlockResult> RunWhenReadyAsync(BlockNode b, Task<BlockResult>[] inputs)
        {
            await Task.WhenAll(inputs).ConfigureAwait(false);
            BlockResult result = cancellationToken.IsCancellationRequested ? CancelledBeforeStart(b) : await RunOneAsync(b).ConfigureAwait(false);
            results.Set(result);   // the blocks that wait for this one read it from here
            return result;
        }

        foreach (BlockNode block in inOrder)
        {
            IEnumerable<string> inputNames = Needs(block, doc.Blocks).Where(f => !f.Disabled).Select(f => f.Block).Distinct(StringComparer.Ordinal);
            Task<BlockResult>[] inputs = [.. inputNames.Select(name => running.GetValueOrDefault(name)).OfType<Task<BlockResult>>()];
            running[block.Name] = RunWhenReadyAsync(block, inputs);
        }

        // Finished is told when the block is built (Pulse hands its notes on at once, from the take in memory); Progress is told when its take is stored too, so a block that
        // is told as done keeps its take when the build is stopped that moment (the stop drops the writes that have not started). Both are called from this loop only, one
        // after another, and what they throw fails the build.
        List<Task<(BlockResult Result, string? Stored)>> pending = [.. running.Values.Select(async t => (await t.ConfigureAwait(false), (string?)null))];
        while (pending.Count > 0)
        {
            Task<(BlockResult Result, string? Stored)> finished = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(finished);
            if (!finished.IsCompletedSuccessfully) continue;
            (BlockResult result, string? stored) = finished.Result;
            if (stored is not null)
            {
                options.Progress?.Invoke(result.Block, stored);
                continue;
            }

            options.Finished?.Invoke(result);
            if (writes.Of(result.Block) is { } write) pending.Add(StoredAsync(result, write));
            else options.Progress?.Invoke(result.Block, result.Status);
        }

        // the status a block is told with once its write is done: its own, or cancelled/failed when the write was dropped or failed
        static async Task<(BlockResult Result, string? Stored)> StoredAsync(BlockResult built, Task<(Exception? Error, double Seconds)> write)
        {
            (Exception? error, _) = await write.ConfigureAwait(false);
            return (built, error switch { null => built.Status, OperationCanceledException => "cancelled", _ => "failed" });
        }

        await Task.WhenAll(running.Values).ConfigureAwait(false);
        // the takes written behind the build (plan D step 6): the report is final when they are stored; a take that could not be stored fails its block
        long writeWaitStart = Stopwatch.GetTimestamp();
        foreach ((string name, Task<(Exception? Error, double Seconds)> write) in writes.All())
        {
            (Exception? error, double seconds) = await write.ConfigureAwait(false);
            BlockResult made1 = results.Get(name)!;
            results.Set(error switch
            {
                null => made1 with { WriteSeconds = seconds },
                OperationCanceledException => made1 with { Status = "cancelled", TakeId = null, Message = "The build was cancelled before the take of this block was stored." },
                AmpleException known => made1 with { Status = "failed", TakeId = null, Message = $"{known.DiagnosticCode}: {known.Message}" },
                _ => made1 with { Status = "failed", TakeId = null, Message = error.Message },
            });
        }

        double writeWait = Stopwatch.GetElapsedTime(writeWaitStart).TotalSeconds;
        foreach (BlockNode block in inOrder)
        {
            report.Add(results.Get(block.Name) ?? await running[block.Name].ConfigureAwait(false));
        }

        if (BuildStages.TryGetValue(options, out StageShare? stages))
        {
            stages.Clear();
            BuildStages.Remove(options);
        }
        BlockNode? master = blocks.LastOrDefault(b => b.Type == "master") ?? blocks.LastOrDefault(b => spec.Templates[b.Type].Outputs.Any(o => o.Type == "audio"));
        string? masterTake = master is null ? null : results.Get(master.Name)?.TakeId;
        // the cuts below look at no stop: every take is stored by now, so a stop that comes this late keeps the report and its master (as in a song without a cut)
        if (masterTake is not null && range != made && !options.PlanOnly)
        {
            // the take starts where the block renders from: an arranged block (a mixer, a master, an effect after one) over the bars made, any other block
            // from its own origin (BlockTiming.Origin: its placement, or the block that feeds it), whatever the range or the draft
            int from = BlockTiming.IsArranged(master!, doc, []) ? made.FirstBar : BlockTiming.Origin(master!, doc);
            masterTake = await RangeCutAsync(master!, masterTake, from, range, clock, options.Intent, CancellationToken.None).ConfigureAwait(false);
        }
        if (masterTake is not null && tailMaster is not null && master == tailMaster && !options.PlanOnly)
            masterTake = await TailCutAsync(master, masterTake, clock.BarStart(songBars + 1), options.Intent, CancellationToken.None).ConfigureAwait(false);
        int hits = report.Count(r => r.Status is "cached" or "frozen" or "adopted");
        int misses = report.Count(r => r.Status is "rendered" or "failed" or "cancelled");
        BuildReport built = new(report, masterTake, hits, misses)
        {
            ElapsedSeconds = Stopwatch.GetElapsedTime(buildStarted).TotalSeconds,
            MemoryNote = memoryNote,
            WriteWaitSeconds = writeWait,
        };
        // after the report is final: the takes are done and nothing below changes them (a range, one block, a preview or a dry run has no checkpoints a seek could use)
        if (options.RecordCheckpoints && !options.PlanOnly && !preview && options.Range is null && options.Only is null && options.OnlyBlocks is null)
        {
            built = built with { Checkpoints = Segments.CheckpointRecorder.Record(bank, spec, projectRoot, doc, built, options.CheckpointLanes, 0, null, 2, cancellationToken) };
        }

        return built;
    }

    /// <summary>The take of <paramref name="range"/> cut from the master take of the whole song (a take of its own, kept like any other).</summary>
    /// <param name="master">The master block.</param>
    /// <param name="takeId">Its take, made from bar <paramref name="from"/>.</param>
    /// <param name="from">The first bar of that take (1, or the start of a fast draft).</param>
    /// <param name="range">The bars wanted.</param>
    /// <param name="clock">The clock of the song.</param>
    /// <param name="intent">The build's intent.</param>
    /// <param name="cancellationToken">Cancels the cut.</param>
    /// <returns>The take of the range.</returns>
    private async Task<string> RangeCutAsync(BlockNode master, string takeId, int from, BarRange range, SongClock clock, string intent, CancellationToken cancellationToken)
    {
        string settings = clock.IsConstant
            ? JsonSerializer.Serialize(new { firstBar = range.FirstBar, bars = range.Bars, samplesPerBar = clock.BarFrames(1), from })
            : JsonSerializer.Serialize(new { firstBar = range.FirstBar, bars = range.Bars, clock = clock.Identity, rate = clock.Rate, from });
        PlanRecord plan = new(projectId, "range:" + master.Name, master.Name, "range-cut-v1", [new PlanInput("take", takeId, "master")], [], RngVersion.Current,
            "range-cut", "1", "{}", settings, intent, null);
        if (bank.FindTakeForPlan(PlanCanonical.PlanId(plan)) is { } kept) return kept.TakeId;
        TakeRecord whole = bank.GetTake(takeId);
        List<(string Role, Stream Data)> outputs = [];
        foreach (TakeDataRef data in whole.Data)
        {
            await using Stream read = bank.OpenData(data.DataId);   // only the frames of the range are read (a long take is not held in memory)
            outputs.Add((data.Role, new MemoryStream(await BlockTiming.PlaceAsync(read, from, range, clock, cancellationToken).ConfigureAwait(false))));
        }

        TakeTicket ticket = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
        try
        {
            return (await ticket.CommitAsync(outputs, "{\"cut\":\"range\"}", cancellationToken).ConfigureAwait(false)).TakeId;
        }
        catch (OperationCanceledException)
        {
            await ticket.CancelAsync("the build was cancelled").ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Cuts the master take of a song with <c>tail on</c> where its tail is quiet (<see cref="MasterTail.Cut"/>); the cut is a take of its own.</summary>
    /// <param name="master">The master block.</param>
    /// <param name="takeId">Its take, made over the song and the tail bars.</param>
    /// <param name="songEnd">The first sample after the last bar.</param>
    /// <param name="intent">The build's intent.</param>
    /// <param name="cancellationToken">Cancels the cut.</param>
    /// <returns>The take of the song with its tail.</returns>
    private async Task<string> TailCutAsync(BlockNode master, string takeId, long songEnd, string intent, CancellationToken cancellationToken)
    {
        string settings = JsonSerializer.Serialize(new { songEnd, capSeconds = MasterTail.CapSeconds, quietSeconds = MasterTail.QuietSeconds, quietDb = MasterTail.QuietDb });
        PlanRecord plan = new(projectId, "tail:" + master.Name, master.Name, "tail-cut-v1", [new PlanInput("take", takeId, "master")], [], RngVersion.Current,
            TailExport.CutPlugin, "1", "{}", settings, intent, null);
        if (bank.FindTakeForPlan(PlanCanonical.PlanId(plan)) is { } kept) return kept.TakeId;
        TakeRecord whole = bank.GetTake(takeId);
        List<(string Role, Stream Data)> outputs = [];
        foreach (TakeDataRef data in whole.Data)
        {
            await using Stream read = bank.OpenData(data.DataId);
            byte[] take = await ReadAllAsync(read).ConfigureAwait(false);   // the bytes the takebank holds or decodes, without a copy of them (MEM-3)
            byte[] cut = MasterTail.Cut(take, songEnd);
            outputs.Add((data.Role, new MemoryStream(cut, 0, cut.Length, false, true)));   // its buffer is visible: packed straight, no plain file first
        }

        TakeTicket ticket = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
        try
        {
            return (await ticket.CommitAsync(outputs, "{\"cut\":\"tail\"}", cancellationToken).ConfigureAwait(false)).TakeId;
        }
        catch (OperationCanceledException)
        {
            await ticket.CancelAsync("the build was cancelled").ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The bars a fast draft makes the blocks after a mixer over: PreRollBars before the range to one bar after it, inside the song; null when exact.</summary>
    /// <param name="options">The build's options.</param>
    /// <param name="songBars">The song's bars.</param>
    /// <returns>The bars, or null.</returns>
    internal static BarRange? DraftSpan(BuildOptions options, int songBars)
    {
        if (options.Range is not { } asked || options.PreRollBars <= 0) return null;
        int first = Math.Max(1, asked.FirstBar - options.PreRollBars);
        int end = Math.Min(songBars, asked.FirstBar + asked.Bars);   // one bar after the range, for a look-ahead
        return new BarRange(first, Math.Max(asked.FirstBar + asked.Bars - first, end - first + 1));
    }

    private const long InputBlobBudgetBytes = 512L * 1024 * 1024;
    private static long stageShareBudgetBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Sets how much the builds of this program keep to save work: the inputs read, the scratch arrays and the shared stages of recipes, together. For a process with a small
    /// memory of its own (a build of Remix): the usual 1280 MB does not count in <see cref="BuildParallelism.MemoryBudget"/>, so there it stood on top of the blocks.
    /// It changes no plan and no take: what is not kept is read or made again.
    /// </summary>
    /// <param name="bytes">The bytes together: half for the inputs, a quarter for the scratch arrays and a quarter for the stages.</param>
    public static void KeepAtMost(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        SharedInputs.BudgetBytes = bytes / 2;
        ScratchPool.BudgetBytes = bytes / 4;
        Volatile.Write(ref stageShareBudgetBytes, bytes / 4);
    }

    // the stages of the render recipes of the build that is running: endpoints that share a source or a prefix of effects render it once (issue 298)
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuildOptions, StageShare> BuildStages = new();

    // the input bytes of recent takes, by data id (content addressed, so the same id is always the same bytes): blocks that read the same take, in this build or the next, share one decode.
    // The arrays are shared: readers never write into them. The oldest go out when the cache is over its budget.
    /// <summary>Lets go of the input bytes the builds of a project kept (call it when the project is closed; they would only be pushed out by the 512 MB budget).</summary>
    /// <param name="projectRoot">The project folder the engine was made with.</param>
    /// <returns>The bytes that were let go.</returns>
    public static long DropProjectInputs(string projectRoot) => SharedInputs.DropProject(projectRoot);

    /// <summary>Lets go of the input bytes of every project, also of one that stays open: the next build reads the ones it needs again.</summary>
    /// <returns>The bytes that were let go.</returns>
    public static long ReleaseInputs() => SharedInputs.Release();

    internal static readonly InputBlobs SharedInputs = new(InputBlobBudgetBytes);

    /// <summary>
    /// The bytes of a stream in one array: a stream that knows its length is read straight into an array of that size, so a 150 MB take of a long song is not
    /// copied while a growing buffer doubles and again by <c>ToArray</c> (2026-12-19: a 7-minute song took 21 GB). A stream without a length is read as before.
    /// </summary>
    /// <param name="stream">The stream, at its start.</param>
    internal static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        // a decoded take (Takebank.OpenData) is a memory stream over exactly its bytes: they are taken as they are, without a copy
        if (stream is MemoryStream memory && memory.Position == 0 && memory.TryGetBuffer(out ArraySegment<byte> held)
            && held.Offset == 0 && held.Array is { } whole && held.Count == whole.Length)
        {
            return whole;
        }

        long left = stream.CanSeek ? stream.Length - stream.Position : -1;
        if (left >= 0 && left <= Array.MaxLength)
        {
            byte[] all = new byte[left];
            await stream.ReadExactlyAsync(all, CancellationToken.None).ConfigureAwait(false);
            return all;
        }

        using MemoryStream ms = new();
        await stream.CopyToAsync(ms, CancellationToken.None).ConfigureAwait(false);
        return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
    }   // internal: the resource tests read its counters

    private async Task<BlockResult> BuildBlockAsync(BlockNode block, AmpleDocument doc, Dictionary<string, IBlockRenderer> renderers, ConcurrentDictionaryLike results,
        bool preview, int rate, SongClock song, BarRange range, int songBars, long tempoMilli, IReadOnlyDictionary<string, ModuleMidiSource> midiModules, string intent,
        BuildOptions options, BuildWrites writes, CancellationToken cancellationToken)
    {
        BlockNode owner = block;
        int spb = song.IsConstant ? song.BarFrames(1) : 0;   // 0 in a song with later tempos or meters: its bars have no one length
        RenderChain? recipe = RenderChain.Resolve(block, doc, spec);
        BlockOverride? ov = options.Override is { } requested && requested.Block == owner.Name ? requested : null;
        if (ov?.Parameters is { Count: > 0 } parameterOverrides)
        {
            BlockNode With(BlockNode b) => SoundWords.With(b, AmpleVersions.Of(doc.Project), x => WithParameters(x, parameterOverrides))!;
            if (recipe is null) block = With(block);
            else
            {
                BlockNode source = recipe.Source.Name == owner.Name ? With(recipe.Source) : recipe.Source;
                recipe = recipe with { Source = source, Effects = [.. recipe.Effects.Select(effect => effect.Name == owner.Name ? With(effect) : effect)] };
            }
        }
        if (recipe is not null)
        {
            if (new[] { recipe.Source }.Concat(recipe.Effects).Any(b => b.Flags.Contains("disabled"))) return new BlockResult(owner.Name, "disabled", null, "The render recipe contains a disabled block.");
            block = recipe.Source;
        }
        block = ResolveSing(block, doc);
        block = ApplyBusSolo(block, doc);
        // a sequencer that is not placed is as long as its playlist, not the default of 8 bars, and so is every unplaced block that follows it
        Func<BlockNode, int?> inferredBars = InferredBars(doc, renderers, spec, BuildFiles.Of(projectRoot, ampleRoot), cancellationToken);
        int localBars = BlockTiming.Bars(block, doc, [], inferredBars), ringBars = BlockTiming.RingBars(block, doc, inferredBars);
        block = BlockTiming.Local(block);
        TemplateSpec template = spec.Templates[block.Type];
        if (block.Flags.Contains("disabled")) return new BlockResult(block.Name, "disabled", null, "AMP5254: this block is disabled.");
        string? pluginsOff = null;
        PluginsOff(block.Type, doc, ref pluginsOff);
        if (pluginsOff is not null) return new BlockResult(block.Name, doc.Project?.Strict == true ? "failed" : "disabled", null, pluginsOff);
        if (!renderers.TryGetValue(block.Type, out IBlockRenderer? renderer) || (template.Dynamic && !renderers.ContainsKey(block.Type)))
        {
            string needs = template.Plugin is { Length: > 0 } plugin ? $" They need the plugin '{plugin}', which is not installed or did not start." : string.Empty;
            return new BlockResult(owner.Name, "skipped", null, $"AMP5251: there is no renderer for '{block.Type}' blocks.{needs}");
        }

        // a router (the ACE blocks) picks the renderer and the model for this block from its engine parameter; the plan below then holds that choice
        Dictionary<string, string>? engineSettings = null;
        if (renderer is IBlockRouter router)
        {
            RouterContext.ProjectRoot.Value = projectRoot;
            string routerPrefix = (renderer is IConfigurableRenderer routed ? routed.SettingsKey : string.Empty) + ".";
            try
            {
                RoutedRenderer choice = router.RendererFor(block, doc.Settings.Where(s => s.Key.StartsWith(routerPrefix, StringComparison.Ordinal)).ToDictionary(s => s.Key[routerPrefix.Length..], s => s.Value, StringComparer.Ordinal));
                renderer = choice.Renderer;
                engineSettings = choice.Overrides.Count > 0 ? new Dictionary<string, string>(choice.Overrides, StringComparer.Ordinal) : null;
            }
            catch (AmpleException ex)
            {
                // an engine that is not valid, or Faer asked for without a connection: this block fails with the reason, the rest of the song still builds
                return new BlockResult(owner.Name, "failed", null, ex.DiagnosticCode + ": " + ex.Message);
            }
        }

        if (recipe is not null)
        {
            StageShare stageShare = BuildStages.GetValue(options, _ => new StageShare(Volatile.Read(ref stageShareBudgetBytes)));
            renderer = new RenderChainRenderer(renderer, recipe, spec, renderers, (ulong)(doc.Project?.MasterSeed ?? 0), options.Control, ov?.Block, ov?.Seed, stageShare);
        }
        if (template.Inputs.Any(p => p.Name == "render_in") && !block.Froms.Any(f => f.Input is "in" or "render_in" or "region_in")) return new BlockResult(owner.Name, "skipped", null, "AMP5255: the effect has no audio or render input connected, so it is left out of the build.");

        if (ov is null && owner.Flags.Contains("bake") && options.Control?.SelectedTake(owner.Name) is string selected)
        {
            TakeRead frozen = bank.ReadTake(selected);
            return frozen.Missing.Count > 0
                ? new BlockResult(owner.Name, "failed", selected, "AMP5221: the frozen take's data is not on disk; restore it from a backup or re-render it on purpose.")
                : new BlockResult(owner.Name, "frozen", selected, owner.Type == "import-amplet" ? ImportAmplet.Baked(projectRoot, spec, block, doc.Project?.Tempo, doc.Project?.Timeline) : null);
        }

        SortedDictionary<string, (string TakeId, string Role)> sources = new(StringComparer.Ordinal);
        FromLine? dropped = null;
        Dictionary<string, byte[]> inputs = [];
        List<PlanInput> shifts = [];   // inputs of a placed effect that are moved to its placement: part of its plan
        // an effect after a mixer, a bus or the master is a placed effect from ample 3 (EffectWindow): its input is cut to its own bars and it is made on them
        (int At, int Bars)? window = EffectWindow.Of(owner, doc.Blocks, AmpleVersions.Of(doc.Project));
        if (window is { } own) shifts.Add(new PlanInput("setting", string.Create(CultureInfo.InvariantCulture, $"effect-window:{own.At}+{own.Bars}"), "in"));
        Dictionary<string, InputPlacement> placements = [];   // inputs of a mixer or bus that are not padded to the range but start in it (issue 294)
        List<Func<Task>> loads = [];   // audio is read only when the block must render: a cache hit resolves from take ids alone
        TimeSpan loading = TimeSpan.Zero;
        foreach (FromLine f in Needs(block, doc.Blocks).Where(f => !f.Disabled))
        {
            BlockResult? up = results.Get(f.Block);
            if (up?.TakeId is null)
            {
                if (up?.Status == "disabled")
                {
                    if (NeedsInput(template, f.Input)) return new BlockResult(owner.Name, "disabled", null, ImplicitlyDisabled(f.Input, f.Block));
                    continue;
                }

                if (up?.Status is "failed" or "cancelled" && NeedsInput(template, f.Input))
                {
                    // the status of the input, unless another one it needs failed
                    bool failed = Needs(block, doc.Blocks).Any(o => !o.Disabled && NeedsInput(template, o.Input) && results.Get(o.Block)?.Status == "failed");
                    return new BlockResult(owner.Name, failed ? "failed" : "cancelled", null, $"Required input '{f.Input}' from '{f.Block}' did not complete ({up.Status}).");
                }

                // a dry run cannot know the plan of a block whose input has no take yet: it waits for that block
                if (options.PlanOnly && up?.Status is "stale" or "waiting") return new BlockResult(owner.Name, "waiting", null, $"waits for '{f.Block}'");
                // a skipped block (an optional input of a component that is not connected) only takes away what it would have given an optional input, such as a mix of a few sounds, and does not stop the mix
                if (up?.Status == "skipped" && !NeedsInput(template, f.Input)) { dropped ??= f; continue; }

                return new BlockResult(block.Name, "skipped", null, $"AMP5251: its input '{f.Input}' comes from '{f.Block}', which has no take.");
            }

            TakeRecord take = bank.GetTake(up.TakeId);
            TakeDataRef? exact = take.Data.FirstOrDefault(d => d.Role == f.Output);
            if (exact is null && doc.Blocks.FirstOrDefault(b => b.Name == f.Block)?.Type == "sequencer") return new BlockResult(block.Name, "skipped", null, $"AMP5251: its input '{f.Input}' comes from '{f.Block}.{f.Output}', which carries no channels: name them in the lanes of '{f.Block}' (for example lanes lane1=kick).");
            if (exact is null && doc.Blocks.FirstOrDefault(b => b.Name == f.Block) is { Type: "tracker" } maker) return new BlockResult(block.Name, "skipped", null, NoTrackerOutput(maker, f));
            TakeDataRef data = exact ?? take.Data[0];
            BlockNode? upstream = doc.Blocks.FirstOrDefault(b => b.Name == f.Block);
            string slot = f.Input == "region_in" ? "in" : f.Input;   // a region goes through an effect as the sound it is
            inputs[slot] = [];
            // the notes of another sampler that lie in a gap of that one are not heard and cut nothing: which bars that are is part of this plan
            if (PlayedNotes.CutterWithGap(slot, doc.Blocks) is { } cutter) shifts.Add(new PlanInput("setting", "choke-gap:" + string.Join(',', GapNotes.GapBars(cutter)), slot));
            // where a strum stops for a gap in the clip of the chords: the notes alone do not say it
            if (slot == "notes" && PlayedNotes.StrumStops(block, doc) is { Count: > 0 } stops) shifts.Add(new PlanInput("setting", "strum-stops:" + string.Join(',', stops), slot));
            // an echo that rings on gets silence after its input, as live play gives it
            bool rings = ringBars > 0 && slot == "in";
            if (rings) shifts.Add(new PlanInput("setting", "ring-out:" + ringBars.ToString(CultureInfo.InvariantCulture), slot));
            // a placed effect reads the bars of its own placement from its input, not the first bars of the input's take
            int shift = f.Input == "region_in" ? 0 : InputShift(doc, spec, owner, f);
            if (shift != 0) shifts.Add(new PlanInput("setting", "input-shift:" + shift.ToString(CultureInfo.InvariantCulture), slot));
            // a fast draft makes what is on the time of the song from its first bar, and what has a placement whole: both begin at bar 1, and their first frames do not lie together
            bool drafted = shift == 0 && range.FirstBar != 1 && upstream is not null && IsSound(spec, upstream, f) && InputPlaces.PlacesInput(owner, f, doc.Blocks, AmpleVersions.Of(doc))
                && BlockTiming.IsArranged(owner, doc, []) != BlockTiming.IsArranged(upstream, doc, []);
            if (drafted) shifts.Add(new PlanInput("setting", "input-from:" + range.FirstBar.ToString(CultureInfo.InvariantCulture), slot));
            if (!options.PlanOnly)
            {
                string dataId = data.DataId;
                FromLine from = f;
                loads.Add(async () =>
                {
                    bool placed = PlacedAt(doc, spec, owner, from) > 0;
                    bool mixed = owner.Type is "mixer" or "bus";
                    // a mixer or a bus holds an input only from its first to its last sample that is not zero, placed at that frame (plan D step 10b):
                    // adding zero changes no sum, so the mix is the same bytes, and the silence around a part that sounds briefly is never held
                    bool sounding = mixed && (placed || (shift == 0 && window is null && from.Input != "region_in"));
                    // per project: another project's bytes are never used for this one, even when their id is the same. The load itself runs
                    // without this build's token (another build may wait for it); this build stops waiting when it is cancelled
                    byte[] input = await SharedInputs.GetAsync(projectRoot + "|" + dataId + (sounding ? "|sounding" : ""), async () =>
                    {
                        await using Stream s = bank.OpenData(dataId);
                        byte[] whole = await ReadAllAsync(s).ConfigureAwait(false);
                        return sounding ? SoundingSpan.Trim(whole) : whole;
                    }, cancellationToken).ConfigureAwait(false);

                    long first = sounding ? SoundingSpan.FirstFrameOf(input) : 0;
                    if (placed && mixed)
                    {
                        // the mixer adds only the frames that overlap its range: no padded copy of the clip, no encode and decode of the silence around it
                        placements[slot] = new InputPlacement(BlockTiming.Offset(BlockTiming.Origin(upstream!, doc), range, song) + first);
                    }
                    else if (placed)
                    {
                        input = BlockTiming.Place(input, BlockTiming.Origin(upstream!, doc), range, song);
                    }
                    else if (rings || shift != 0 || drafted || (window is not null && from.Input != "region_in" && IsSound(spec, upstream, from)))
                    {
                        // the input's take starts at its origin (an arranged one at the first bar it was made for); the block's own take starts at its first part and lasts its bars
                        int origin = BlockTiming.Origin(upstream!, doc);
                        int takeStart = BlockTiming.IsArranged(upstream!, doc, []) ? range.FirstBar : origin;
                        // a block on the time of the song is made from the first bar of the range, any other from its own
                        BarRange read = InputPlaces.PlacesInput(owner, from, doc.Blocks, AmpleVersions.Of(doc)) && BlockTiming.IsArranged(owner, doc, []) ? range
                            : new BarRange(FirstRead(doc, owner, from, upstream!, shift), localBars);
                        input = BlockTiming.Place(input, takeStart, read, song);
                    }
                    else if (first != 0)
                    {
                        placements[slot] = new InputPlacement(first);
                    }

                    inputs[slot] = input;
                });
            }

            sources[slot] = (up.TakeId, data.Role);
        }

        // every input was a skipped block: there is nothing to mix, so this block is skipped too
        if (dropped is not null && inputs.Count == 0) return new BlockResult(block.Name, "skipped", null, $"AMP5251: its input '{dropped.Input}' comes from '{dropped.Block}', which has no take.");

        if (ReferenceFile(projectRoot, block) is { } voiceSample)
        {
            inputs["reference"] = [];
            if (!options.PlanOnly)
            {
                loads.Add(async () =>
                    inputs["reference"] = await File.ReadAllBytesAsync(voiceSample, cancellationToken).ConfigureAwait(false));
            }
        }

        // import-amplet: the song it imports is built first (as that song builds alone); the take of its output is an input of this plan like an upstream take
        if (block.Type == "import-amplet")
        {
            if (options.PlanOnly) return new BlockResult(owner.Name, "waiting", null, "waits for the song it imports");
            ImportAmplet.Inner inner = await ImportAmplet.BuildAsync(this, bank, spec, projectRoot, block, options, doc.Project, doc.ProjectLayers, cancellationToken).ConfigureAwait(false);
            string songData = bank.GetTake(inner.TakeId).Data.First(d => d.Role == inner.Role).DataId;
            sources["song"] = (inner.TakeId, inner.Role);
            shifts.Add(new PlanInput("file", inner.TextHash, "song:" + inner.File));   // the text built: its provenance is part of the take
            inputs["provenance"] = System.Text.Encoding.UTF8.GetBytes(inner.Provenance);
            if (inner.Note is { } note) inputs["note"] = System.Text.Encoding.UTF8.GetBytes(note);
            if (inner.Part is { } part) inputs["part"] = System.Text.Encoding.UTF8.GetBytes(part);
            if (inner.Right is { } right)
            {
                // the right side of a pair: a second take of the imported song, read as the first
                string rightData = bank.GetTake(right.TakeId).Data.First(d => d.Role == right.Role).DataId;
                sources["right"] = (right.TakeId, right.Role);
                inputs["right"] = [];
                loads.Add(async () =>
                {
                    await using Stream s = bank.OpenData(rightData);
                    using MemoryStream ms = new();
                    await s.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                    inputs["right"] = ms.ToArray();
                });
            }
            inputs["song"] = [];
            loads.Add(async () =>
            {
                await using Stream s = bank.OpenData(songData);
                using MemoryStream ms = new();
                await s.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
                inputs["song"] = ms.ToArray();
            });
        }

        List<PlanInput> pinned = [.. shifts];
        if (BlockTiming.IsTimeline(owner))
        {
            string placement = string.Join('\n', owner.Froms.Where(f => !f.Disabled).Select(f => $"{f.Input}:{BlockTiming.Origin(doc.Blocks.First(b => b.Name == f.Block), doc)}"));
            pinned.Add(new PlanInput("placement", "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(placement))), null));
        }
        ModuleMidiSource? moduleMidi = FindMidiModule(block, midiModules);
        if (moduleMidi is not null) pinned.Add(new PlanInput("midi-events", "sha256:" + moduleMidi.Hash, moduleMidi.Path));
        string? melodyId = block.Freeze == "plan" ? options.Control?.PinnedMelodyDataId(block.Name) : null;
        if (melodyId is not null)
        {
            inputs["melody"] = [];
            if (!options.PlanOnly)
            {
                string pinnedMelody = melodyId;
                loads.Add(async () =>
                {
                    await using Stream melodyStream = bank.OpenData(pinnedMelody);
                    using MemoryStream melody = new();
                    await melodyStream.CopyToAsync(melody, cancellationToken).ConfigureAwait(false);
                    inputs["melody"] = melody.ToArray();
                });
            }

            pinned.Add(new PlanInput("data", melodyId, null));
        }

        // The samples a block plays are part of its plan: change a sample and the block is a new take; the plan says which files were used.
        if (SampleSet.FolderOf(projectRoot, ampleRoot, block) is { } sampleFolder && !sampleFolder.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase))
        {
            pinned.AddRange(SampleSet.Hashes(projectRoot!, ampleRoot, sampleFolder).Select(h => new PlanInput("sample", h.Hash, SamplePlanPath(sampleFolder, h.Name))));
            if (SampleSet.SettingsHash(projectRoot!, ampleRoot, sampleFolder) is { } settingsHash)
            {
                pinned.Add(new PlanInput("sample", settingsHash, $"{sampleFolder}/{SampleSet.SettingsFile}"));
            }

            // an SFZ file can mean something else while its bytes stay the same: how it is read is part of the plan
            if (SampleSet.IsSfz(sampleFolder) || SampledInstruments.ExtraKitFolders(block).Any(SampleSet.IsSfz))
            {
                pinned.Add(new PlanInput("setting", "sfz-reading:" + SampleSet.SfzReading, "sfz"));
            }

            // Kits named by the voice map or as the fallback are part of the plan as well.
            foreach (string extra in SampledInstruments.ExtraKitFolders(block).Where(f => f != sampleFolder))
            {
                try
                {
                    pinned.AddRange(SampleSet.Hashes(projectRoot!, ampleRoot, extra).Select(h => new PlanInput("sample", h.Hash, SamplePlanPath(extra, h.Name))));
                }
                catch (Exception ex) when (ex is AmpleException or IOException)
                {
                    // A kit that is not there is reported by the renderer with its own message.
                }
            }
        }

        static string SamplePlanPath(string folder, string name)
        {
            if (!SampleSet.IsSfz(folder))
            {
                return $"{folder}/{name}.wav";
            }

            int slash = folder.LastIndexOfAny(['/', '\\']);
            return slash < 0 ? name : $"{folder[..slash]}/{name}";
        }

        // a tracker is known by its music, not by where that stands, and by the outputs that are read: a take without lane 3 is not the answer for a song that reads it
        IReadOnlySet<string>? wantedOutputs = null;
        BlockNode identity = block;
        if (block.Type == "tracker")
        {
            wantedOutputs = TrackerBuildInputs.Wanted(owner, doc.Blocks.SelectMany(b => Needs(b, doc.Blocks)));
            if (TrackerBuildInputs.Of(BuildFiles.Of(projectRoot, ampleRoot), block, wantedOutputs, cancellationToken) is { } music)
            {
                pinned.AddRange(music.Select(m => new PlanInput("setting", m.Value, m.What)));
                identity = TrackerBuildInputs.WithoutMusic(block);
            }
        }

        // A sequencer reads its sequence file and the samples, loops and sample sets of its channels: all of them are part of the plan.
        if (block.Type == "sequencer")
        {
            foreach (string sequenceFile in SequencerFiles.Of(projectRoot!, ampleRoot, block))
            {
                pinned.Add(new PlanInput("file", "sha256:" + FileHashCache.Sha256Hex(sequenceFile), Path.GetRelativePath(projectRoot!, sequenceFile).Replace('\\', '/')));
            }
        }

        // a built-in drum kit is a table of voices in the code: its fingerprint is part of the plan, so a changed voice makes a new take
        if (block.Type == "drums" && DrumKits.NameOf(block) is { } builtInKit && DrumKits.IsVoiceKit(builtInKit))
        {
            pinned.Add(new PlanInput("setting", "drum-kit:" + DrumKits.TableKitOf(builtInKit) + ":" + DrumKits.Fingerprint(builtInKit), "kit"));
        }

        // a drums block with a synth: kit and a drum-voice block with a kit start from the voices of other blocks, files and built-in kits: all of them are part of the plan
        if ((block.Type == "drums" && DrumKitSources.IsSynth(DrumKitSources.KitOf(block))) || (block.Type == "drum-voice" && DrumKitSources.KitOf(block).Length > 0))
        {
            IReadOnlyDictionary<string, BlockNode> voiceBlocks = DrumKitSources.VoiceBlocks(doc.Blocks);
            foreach ((string label, string hash) in DrumKitSources.PlanOf(DrumKitSources.KitOf(block), projectRoot, voiceBlocks, DrumKitSources.WrittenKitOf(block)))
            {
                pinned.Add(new PlanInput("setting", hash, "drum-kit:" + label));
            }
        }

        // the voice sections of a drums block name sources of their own (kits, files, drum-voice blocks, synth blocks)
        if (block.Type == "drums" && block.Sections.Count > 0)
        {
            foreach ((string label, string hash) in DrumKitSources.PlanOfSections(block, projectRoot, doc.Blocks))
            {
                pinned.Add(new PlanInput("setting", hash, "drum-source:" + label));
            }

            // the files those sources read: the samples and wavetables of a synth block a lane plays, and a folder of samples a lane takes its sound from
            foreach (PlanInput input in DrumSectionFiles(doc, block, projectRoot, ampleRoot).Where(i => !pinned.Contains(i)))
            {
                pinned.Add(input);
            }
        }

        // the .ampledrum file of a drum-voice (NT9) is part of its plan: a change of its voices makes a new take (a path the project refuses is reported by the renderer)
        if ((block.Type == "drum-voice" ? block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"')
            : block.Type == "drums" ? block.Parameters.LastOrDefault(p => p.Name == "kit")?.Value.Trim().Trim('"') : null) is { Length: > 0 } drumFile
            && (block.Type == "drum-voice" || DrumVoiceFile.IsPath(drumFile)))
        {
            try
            {
                string full = EngineFiles.Resolve(projectRoot!, drumFile);
                if (File.Exists(full)) pinned.Add(new PlanInput("file", "sha256:" + FileHashCache.Sha256Hex(full), Path.GetRelativePath(projectRoot!, full).Replace('\\', '/')));
            }
            catch (AmpleException)
            {
                // the renderer says why the file cannot be read
            }
        }

        // The lyrics file a block reads is part of its plan too, so editing the words in the lyrics editor makes a new take.
        if (BuiltInRenderers.LyricsFile(projectRoot, block) is { } lyricsFile)
        {
            pinned.Add(new PlanInput("file", "sha256:" + FileHashCache.Sha256Hex(lyricsFile), Path.GetRelativePath(projectRoot!, lyricsFile).Replace('\\', '/')));
        }

        // an audio file a block plays (import-audio) is part of its plan, so a new recording or another file makes a new take
        if (block.Type is "import-audio" or "sampler" or "convolution" or "ambience" && ImportAudioRenderer.FileOf(projectRoot, block, ampleRoot) is { } audioFile)
        {
            pinned.Add(new PlanInput("sample", "sha256:" + FileHashCache.Sha256Hex(audioFile), Path.GetRelativePath(projectRoot!, audioFile).Replace('\\', '/')));
        }

        // the samples and wavetables a synth 2.0 names in its sections
        foreach (string name in Ample.Audio.Voice.SynthFiles.Of(block))
        {
            try
            {
                string full = EngineFiles.Resolve(projectRoot!, name);
                if (File.Exists(full)) pinned.Add(new PlanInput("sample", "sha256:" + FileHashCache.Sha256Hex(full), Path.GetRelativePath(projectRoot!, full).Replace('\\', '/')));
            }
            catch (AmpleException)
            {
                // the renderer says why the file cannot be read
            }
        }

        // the WAVs and the SFZ file (with its includes and samples) a sampler 2.0 names in its sections
        foreach ((string samplerPath, string samplerHash) in Ample.Audio.Voice.SamplerFiles.Of(projectRoot!, block, template.Sections))
        {
            pinned.Add(new PlanInput("sample", samplerHash, samplerPath));
            if (SampleSet.IsSfz(samplerPath)) pinned.Add(new PlanInput("setting", "sfz-reading:" + SampleSet.SfzReading, "sfz"));   // how the file is read is the sound too
        }

        if (ReferenceFile(projectRoot!, block) is { } voiceSampleFile)
        {
            pinned.Add(new PlanInput("sample", "sha256:" + FileHashCache.Sha256Hex(voiceSampleFile), Path.GetRelativePath(projectRoot!, voiceSampleFile).Replace('\\', '/')));
        }

        if (block.Type == "midi" && BuiltInRenderers.MidiFile(projectRoot!, block) is { } midiFile)
        {
            pinned.Add(new PlanInput("file", "sha256:" + Convert.ToHexStringLower(SHA256.HashData(BuiltInRenderers.ReadMidiFile(midiFile))), Path.GetRelativePath(projectRoot!, midiFile).Replace('\\', '/')));
        }

        if (block.Type is "gm" or "midi-render" or "midi")
        {
            string soundFontRef = block.Type == "midi" ? SoundFontAsset.GeneralMidi : block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? template.Parameters.GetValueOrDefault("file") ?? string.Empty;
            if (soundFontRef.Length > 0)
            {
                string soundFont = SoundFontAsset.Resolve(projectRoot!, ampleRoot, soundFontRef);
                if (File.Exists(soundFont))
                {
                    FileInfo info = new(soundFont);
                    if (info.Length > 512L * 1024 * 1024) throw new AmpleException("AMP5311", "The GM SoundFont exceeds the 512 MiB size limit.");
                    pinned.Add(new PlanInput("file", "sha256:" + FileHashCache.Sha256Hex(soundFont), soundFontRef.StartsWith("pack:", StringComparison.Ordinal) ? soundFontRef : soundFontRef.Replace('\\', '/')));
                }
            }
        }

        // The settings of this song for the renderer's plugin are part of its plan: choose another model and the block is a new take.
        Dictionary<string, string>? songSettings = null;
        if (renderer is IConfigurableRenderer configurable)
        {
            string prefix = configurable.SettingsKey + ".";
            songSettings = doc.Settings.Where(s => s.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(s => s.Key[prefix.Length..], s => s.Value, StringComparer.Ordinal);
            if (engineSettings is not null)
            {
                if (engineSettings.ContainsKey("synthModel") && !engineSettings.ContainsKey("synthModelFile"))
                {
                    songSettings.Remove("synthModelFile");   // a file of the song would win over the family the block asks for
                }

                foreach (KeyValuePair<string, string> over in engineSettings)
                {
                    songSettings[over.Key] = over.Value;
                }
            }

            if (options.RendererSettings is not null)
            {
                // host limits are applied after the song's settings, so a song cannot loosen them
                foreach ((string key, string value) in options.RendererSettings)
                    if (key.StartsWith(prefix, StringComparison.Ordinal)) songSettings[key[prefix.Length..]] = value;
            }

            if (songSettings.Count > 0)
            {
                string canonical = string.Join('\n', songSettings.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Key + "=" + s.Value));
                pinned.Add(new PlanInput("setting", "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), configurable.SettingsKey));
            }
        }

        // the channel mode is part of the plan (a mode set only by the master block is pinned here, a mode on the block is in its fingerprint)
        string channelMode = ChannelMode.Of(block, doc);
        if (channelMode != ChannelMode.Auto && !block.Parameters.Any(p => p.Name == "channels")) pinned.Add(new PlanInput("setting", "channels:" + channelMode, "channels"));

        bool arranged = BlockTiming.IsArranged(owner, doc, []);
        int first = arranged ? range.FirstBar : 1;
        int count = arranged ? range.Bars : localBars;
        // the clock of the block: its bar 1 is the bar it starts at (an arranged block starts with the song)
        SongClock local = song.From(arranged ? range.FirstBar : BlockTiming.Origin(owner, doc));
        if (song.IsConstant) RenderLimits.Check(spb, count);
        else first = 1;
        HashSet<int> active = [.. block.Parts.Count == 0 ? Enumerable.Range(1, count) : block.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length))];
        ulong seed = recipe is null && ov?.Seed is not null ? ov.Seed.Value : options.Control?.SeedFor(block.Name) ?? SongSeed(doc, block);
        if (ov?.Seed is null && IsSeedFree(block.Type)) seed = 0;   // block is the source of a render recipe when there is one; a variant asked for with its own seed keeps it

        Dictionary<string, object?> settings = new(StringComparer.Ordinal)
        {
            ["timeline"] = "local-v1",
            ["codeBuild"] = EngineBuild.For(renderer),   // a rebuilt engine whose code changed renders again
            ["sampleRate"] = rate,
            ["firstBar"] = first,
            ["barCount"] = count,
            ["tempoMilli"] = tempoMilli,
            ["bars"] = string.Join(',', active.Order()),
            // an empty engine is not a default; the host of a VST3 plugin and the decimals of a clip level are in the parameters, and a joined bend has a setting of its own:
            // old plans keep their identity
            ["templateDefaults"] = template.Parameters.Where(p => !(p.Key == "engine" && p.Value.Length == 0) && p.Key != Vst3Host.Parameter && !ClipLevels.IsLine(p.Key)
                    && !TiedBends.IsLine(block.Type, p.Key) && !FileStart.IsLine(block.Type, p.Key) && !EchoRing.IsLine(block.Type, p.Key) && !TailBars.IsLine(block.Type, p.Key)
                    && !SoundWords.IsLine(block.Type, p.Key)
                    && !(p.Key == ClipPlaces.Parameter && block.Type is "midi-clip" or "sequencer" or "midi" or "drums" or "import-audio")   // the word came later: a song without it keeps its takes
                    && !(p.Key == ClipWindow.Parameter && block.Type == "midi-clip")
                    && !(p.Key == PlacedClips.Mark && block.Type == "shift")
                    && !(p.Key == SequencerSwing.Word && block.Type == "sequencer")
                    && !HelperBars.IsLine(block.Type, p.Key)
                    && !(p.Key == LoopCount.Parameter && block.Type == "midi-clip")
                    && !(ClipChords.IsLine(p.Key) && ClipChords.Types.Contains(block.Type)))   // the word came later: ClipChords.Identity says it where it is heard
                .OrderBy(p => p.Key, StringComparer.Ordinal).ToArray(),
            ["parameters"] = ClipChords.Identity(identity, ClipLevels.Identity(identity, Vst3Host.Identity(identity)))
                .Where(p => p.Name != "tint" && !TiedBends.IsLine(block.Type, p.Name) && !FileStart.IsLine(block.Type, p.Name) && !HelperBars.IsLine(block.Type, p.Name)
                    && !EchoRing.IsLine(block.Type, p.Name) && !TailBars.IsLine(block.Type, p.Name) && !SoundWords.IsLine(block.Type, p.Name))
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new { p.Name, Value = IdentityValue(block.Type, p) }).ToArray(),
            ["pluginSettings"] = songSettings,
            ["source"] = new { block.Type, block.Name, block.Class, block.Version, block.Parts, Froms = block.Froms.Select(f => new { f.Block, f.Output, f.Input, f.Disabled }) },
        };
        if (block.Sections.Count > 0) settings["sections"] = UnitValues.SectionValues(block.Sections, template.Sections, ofTake: true);   // the voices of a drum-voice and the like are the sound too
        FloatMode songMode = TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true);
        FloatMode takeMode = TakePrecision.BlockMode(songMode, block.Parameters.FirstOrDefault(p => p.Name == "takes")?.Value);
        if (FloatTake.Makes(block.Type, block.Sections.Count > 0, takeMode)) settings["take"] = takeMode == FloatMode.All ? "float-all" : "float";   // old plans keep "float"
        if (doc.Project is { } meterOf && (meterOf.MeterNumerator != 4 || meterOf.MeterDenominator != 4)) settings["meter"] = $"{meterOf.MeterNumerator}/{meterOf.MeterDenominator}";
        if (!song.IsConstant) settings["clock"] = local.Identity;
        // the new place of a sound file, only where it can be heard: the takes of an older song keep their identity
        if (FileStart.Types.Contains(block.Type) && FileStart.Matters(block) && !FileStart.IsLegacy(block) && FloatTake.Makes(block.Type, false, takeMode)) settings["fileStart"] = FileStart.Exact;
        foreach ((string word, string reading) in SoundWords.InTake(block)) settings[word] = reading;   // the same for every rule of that shape
        if (KitDefaults.InFallbackOrMap(block)) settings["kitNames"] = "ample-4";   // kit and source have the fingerprint of their voices; these two only their name
        // a control above input 16 did nothing in a build before 0.4: the take of such a block, and of no other, gets a name of its own
        if (MixChannels.SteeredAboveListed(block)) settings["wideControls"] = "followed";
        // a free LFO or oscillator counts from the song: the bar the block starts at is in its identity then, and only then (a moved clip is another take; an older song keeps its takes)
        if (FreePhase.OriginIn(owner, doc.Blocks) is int freeFrom) settings["freePhaseFrom"] = freeFrom;
        if (ClipPlaces.HasFade(block)) settings["clips"] = "crossfade";   // two placements of a sound file that overlap
        // only for a block in which the new reading of the bends is heard: every other plan keeps its identity
        // song-clock-ok: read only for a song with one tempo and one meter; another one gives its own bars
        if (JoinsABend(block, doc, song.IsConstant ? ClipBars.Of(doc.Project?.BeatsPerBar ?? 4.0) : local.ClipBars(), projectRoot)) settings["bends"] = TiedBends.Joined;
        // the same for the ties: only a clip that has the new reading and in which the two mark other pieces
        if (TiedNotes.Word.Types.Contains(block.Type) && TiedNotes.Word.IsNew(block, AmpleVersions.Of(doc.Project))
            && (block.Type == "sequencer"
                ? SequencerTiesDiffer(block, doc, projectRoot)
                : TiedNotes.Differs(block, song.IsConstant ? ClipBars.Of(doc.Project?.BeatsPerBar ?? 4.0) : local.ClipBars())))   // song-clock-ok: as above
        {
            settings[TiedNotes.Parameter] = TiedNotes.SamePitch;
        }

        if (ov?.Parameters is { Count: > 0 } effectiveParameters)
            settings["variantChanges"] = effectiveParameters.Select(parameter => new { name = parameter.Key, from = ov.ParameterOriginals?.GetValueOrDefault(parameter.Key) ?? string.Empty, to = parameter.Value }).ToArray();
        if (ov?.VariantIndex is int variantIndex) settings["variantIndex"] = variantIndex;

        PlanRecord plan = new(
            projectId,
            "block:" + owner.Name,
            owner.Name,
            recipe?.Fingerprint() ?? Fingerprint(identity),
            [.. sources.Select(s => new PlanInput("take", s.Value.TakeId, s.Key + ":" + s.Value.Role)), .. pinned],
            [new PlanSeed("seed", seed), .. (renderer is RenderChainRenderer chained ? chained.EffectSeeds : Array.Empty<PlanSeed>())],
            RngVersion.Current,
            renderer.Id,
            renderer.Version,
            renderer.ToolprintJson,
            JsonSerializer.Serialize(settings),
            ov?.Intent ?? intent,
            ov?.ParentPlanId);
        string planId = PlanCanonical.PlanId(plan);
        // another build of this project that renders the same plan goes first; this one then finds its take (a dry run only looks)
        // it holds the claim until its take is stored, also when that is behind the build: a take that is not written yet is not found by its plan
        using PlanClaims.Held claim =
            new(options.PlanOnly || options.Claims is null ? null : await options.Claims.ClaimAsync(planId, cancellationToken).ConfigureAwait(false));
        TakeRecord? cached = ov?.Force == true || options.Trace is not null ? null : bank.FindTakeForPlan(planId);
        if (cached is null && ov?.Force != true && options.Trace is null && readOnlyCache?.FindTakeForPlan(planId) is { } external && external.Data.All(d => readOnlyCache.DataExists(d.DataId)))
        {
            await readOnlyCache.CopyPlanLineageToAsync(bank, plan, cancellationToken).ConfigureAwait(false);
            TakeTicket import = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
            // as the file it is there, not unpacked and packed again; damaged data in the cache is no hit: the block renders
            cached = await import.CommitCopyAsync(readOnlyCache, external, options.Store, cancellationToken).ConfigureAwait(false);
        }
        // a take whose data was moved away or lost is not a cache hit: the block renders again instead of failing on the missing file
        if (cached is not null && !cached.Data.All(d => bank.DataExists(d.DataId))) cached = null;
        if (cached is not null)
        {
            string? cachedReport = null;
            if (owner.Type is "meter" or "trim" or "import-amplet" && cached.Data.FirstOrDefault(d => d.Role == "report") is { } reportRef)
            {
                await using Stream reportStream = bank.OpenData(reportRef.DataId);
                using StreamReader reportReader = new(reportStream);
                cachedReport = await reportReader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);   // a meter says what it measured, also when it comes from the cache
            }

            return new BlockResult(owner.Name, "cached", cached.TakeId, cachedReport);
        }

        string? why = null;
        if (!options.PlanOnly)
        {
            try
            {
                TakeRecord? earlier = bank.ListTakes(plan.BlockUuid).Where(t => !t.Tombstoned && t.PlanId != planId).FirstOrDefault();
                why = ov?.Force == true ? "a render was asked for again" : RenderWhy.Explain(plan, earlier is null ? null : bank.GetPlan(earlier.PlanId).Plan);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                why = null;   // the explanation is a help only; the build goes on
            }
        }

        if (options.PlanOnly) return new BlockResult(owner.Name, "stale", null, null);
        if (options.Adopt?.Invoke(owner.Name) is { } adopted)
        {
            TakeTicket handOver = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
            TakeRecord kept = await handOver.CommitAsync([.. adopted.Select(o => (o.Role, (Stream)new MemoryStream(o.Data)))], "{\"adopted\":\"bundle\"}", cancellationToken).ConfigureAwait(false);
            return new BlockResult(owner.Name, "adopted", kept.TakeId, null);
        }

        long loadStart = Stopwatch.GetTimestamp();
        foreach (Func<Task> load in loads) await load().ConfigureAwait(false);
        // the reads happen here now, after the cache lookup; still a local of this block alone
        loading += Stopwatch.GetElapsedTime(loadStart);
        long workStart = Stopwatch.GetTimestamp();
        TakeTicket ticket = await bank.BeginAsync(plan, cancellationToken).ConfigureAwait(false);
        try
        {
            UsageTrace.Begin(options.Trace, owner.Name);
            ProgressTracker tracker = new(owner.Name, options.Detail);
            tracker.Report(new ProgressReport(0));
            // the controls that steer parameters of this block become curves of the song for the renderer (it follows them like auto(...))
            // a value with a prefixed unit (1 kHz for Hz) is written in the declared unit before a renderer reads it
            BlockNode unitBlock = UnitValues.Normalize(block, template.Sections);   // flat parameters and section options: one unit rule
            // in a song with later tempos or meters the block sees its bars as one (RenderClock): the length of that bar is the length of the block
            SongSpan? span = song.IsConstant ? null : new SongSpan(local, count, active, inputs);
            // a clip that begins again at every placement keeps the bars of its curves: they begin again with the notes, and what plays the notes reads them on the clock (ClockNotes)
            bool again = block.Type == "midi-clip" && ClipPlaces.Of(block) is not null;
            if (span is not null && !again) unitBlock = ClockText.Rewrite(unitBlock, template, local);
            (int length, int oneBar, int bars) = span is null ? (count * spb, spb, count) : (RenderClock.FramesOf(span), RenderClock.FramesOf(span), 1);
            (BlockNode renderBlock, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>> controlPoints) =
                ControlBinding.Resolve(unitBlock, BlockTemplates.Wider(template, unitBlock)!, inputs, rate, oneBar, first, bars);
            using IDisposable controls = ControlBinding.Use(controlPoints);
            // a curve on the gain of an instrument that plays its gain as a number: the renderer runs at the default gain and the curve is applied to its audio afterwards
            // (a flat curve is its value: exactly the samples of the fixed gain)
            renderBlock = GainCurve.Settle(renderBlock, template, oneBar, rate, first, length);
            bool gainCurve = GainCurve.Has(renderBlock);
            BlockNode curveBlock = renderBlock;
            if (gainCurve) renderBlock = GainCurve.Without(renderBlock);
            IReadOnlyDictionary<string, BlockNode>? voiceBlocks = block.Type is "drums" or "drum-voice" ? DrumKitSources.VoiceBlocks(doc.Blocks) : null;
            // no note begins in a bar without a clip, whatever plays it
            if (inputs.TryGetValue("notes", out byte[]? given)) inputs["notes"] = PlayedNotes.WithStops(block, PlayedNotes.Of(block, given, active), doc)!;
            foreach (string cut in inputs.Keys.Where(k => PlayedNotes.CutterWithGap(k, doc.Blocks) is not null).ToArray()) inputs[cut] = PlayedNotes.Cutting(cut, inputs[cut], doc.Blocks);
            RenderRequest request = new(renderBlock, template, rate, spb, first, count, active, inputs, seed, projectRoot,
                options.Detail is null ? null : tracker.Report, songSettings)
            {
                Span = span,
                SongOrigin = arranged ? 0 : song.BarStart(BlockTiming.Origin(owner, doc)),   // where the take lies on the clock of the song (a free phase counts from it)
                BeatsPerBar = span is null ? doc.Project?.BeatsPerBar ?? 4.0 : 0,
                AmpleVersion = AmpleVersions.Of(doc.Project),
                FloatTakes = doc.Project?.FloatTakes == true,
                FloatAll = doc.Project?.FloatAll == true,
                ExactSamplesPerBar = span is null ? (doc.Project?.BeatsPerBar ?? 4.0) * 60.0 * rate * 1000 / tempoMilli : 0,
                Blocks = voiceBlocks,
                SynthSound = block.Type == "drums" ? DrumSynthSounds.For(doc, spec, renderers, rate, projectRoot, ampleRoot, local.BarFrames(1), local.BeatsInBar(1), cancellationToken) : null,
                AmpleRoot = ampleRoot,
                SongFolder = options.SongFolder,
                ShowProjectPaths = ShowProjectPaths,
                ForceRender = ov?.Force == true,
                Placements = placements.Count > 0 ? placements : null,
                WantedOutputs = wantedOutputs,
                Threads = BuildParallelism.Effective(options.Parallelism, BuildParallelism.OfProject(projectRoot)),
            };
            if (moduleMidi is not null)
            {
                int origin = BlockTiming.Origin(owner, doc);
                // a song with later tempos plays a module by its own map: the notes stand at their beats, and so do the events
                request = span is null
                    ? request with { MidiPpq = moduleMidi.Ppq, MidiTempoMap = moduleMidi.Tempos, PerformanceEvents = PerformanceEvents(block, moduleMidi, rate, spb, first + origin - 1, count) }
                    : request with { PerformanceEvents = PerformanceEvents(block, moduleMidi, song, origin, length) };
            }

            // the chain of a render recipe puts every stage in the form its own block reads (RenderChainRenderer)
            RenderRequest whole = RenderClock.Prepare(request);
            // a pitch bend that comes with the notes (the curve of a midi-clip, the bend of single notes) bends the sound of the block that plays them, whatever instrument it is
            CheckCurves(whole, cancellationToken);
            long renderStart = Stopwatch.GetTimestamp();
            IReadOnlyList<RenderOutput> made = await renderer.RenderAsync(renderer is RenderChainRenderer ? request : whole, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<RenderOutput> outputs = ChannelMode.Apply(PitchBend.Apply(ClipControls.Apply(made, whole, cancellationToken), whole, cancellationToken), channelMode);
            if (gainCurve) outputs = GainCurve.Apply(outputs, whole, curveBlock);
            outputs = PlayedNotes.Given(block, outputs, active);   // no clip, no notes: also for what gives them
            string metadata = JsonSerializer.Serialize(outputs.Where(o => o.MetadataJson is not null).ToDictionary(o => o.Role, o => JsonSerializer.Deserialize<JsonElement>(o.MetadataJson!)));
            // a stream that exposes its buffer (publiclyVisible) lets the takebank see which roles share one buffer
            List<(string Role, Stream Data)> storedOutputs =
                [.. outputs.Select(o => (o.Role, (Stream)new MemoryStream(o.Data, 0, o.Data.Length, false, true)))];
            if (metadata != "{}" && !outputs.Any(o => o.Role == "render-recipe")) storedOutputs.Add(("render-recipe", new MemoryStream(Encoding.UTF8.GetBytes(metadata))));
            TimeSpan rendering = Stopwatch.GetElapsedTime(renderStart);
            long storeStart = Stopwatch.GetTimestamp();
            string takeId;
            PendingCommit? behind = null;
            if (options.WriteBehind)
            {
                // back-pressure: no more takes wait for the writer than blocks may render at once; a slow writer holds back new renders, never drops a write
                await writes.Room.WaitAsync(cancellationToken).ConfigureAwait(false);
                behind = ticket.CommitBehind(storedOutputs, metadata, options.Store, options.BeforeWrite, cancellationToken);
                if (behind is null) writes.Room.Release();
            }

            OutputGauge.Enter(outputs, out int heldCount, out long heldBytes);
            if (behind is not null)
            {
                takeId = behind.TakeId;
                IDisposable? untilWritten = claim.HandOn();
                writes.Add(owner.Name, behind, () =>
                {
                    OutputGauge.Exit(heldCount, heldBytes);
                    untilWritten?.Dispose();
                });
            }
            else
            {
                try
                {
                    takeId = (await ticket.CommitAsync(storedOutputs, metadata, options.Store, cancellationToken).ConfigureAwait(false)).TakeId;
                }
                finally
                {
                    OutputGauge.Exit(heldCount, heldBytes);
                }
            }

            TimeSpan storing = Stopwatch.GetElapsedTime(storeStart);
            bool reports = owner.Type is "meter" or "trim" or "normalize" or "import-amplet";
            string? report = reports && outputs.FirstOrDefault(o => o.Role == "report") is { } measured ? System.Text.Encoding.UTF8.GetString(measured.Data) : null;
            return new BlockResult(owner.Name, "rendered", takeId, report, (loading + Stopwatch.GetElapsedTime(workStart)).TotalSeconds)
            {
                LoadSeconds = loading.TotalSeconds,
                RenderSeconds = rendering.TotalSeconds,
                StoreSeconds = storing.TotalSeconds,
                Why = why,
            };
        }
        catch (OperationCanceledException)
        {
            await ticket.CancelAsync("the build was cancelled").ConfigureAwait(false);
            return new BlockResult(owner.Name, "cancelled", null, "cancelled");
        }
        catch (OutOfMemoryException)
        {
            string message = OutOfMemoryText(owner, songBars, BuildParallelism.Effective(options.Parallelism, BuildParallelism.OfProject(projectRoot)));
            await ticket.FailAsync(message).ConfigureAwait(false);
            return new BlockResult(owner.Name, "failed", null, message);
        }
        catch (Exception ex) when (ex is not AmpleException || ex.Message.Length > 0)
        {
            string message = ex is AmpleException known ? $"{known.DiagnosticCode}: {known.Message}" : ex.Message;
            await ticket.FailAsync(message).ConfigureAwait(false);
            return new BlockResult(owner.Name, "failed", null, message);
        }
    }

    /// <summary>What to say when a line reads an output a tracker block does not have.</summary>
    private static string NoTrackerOutput(BlockNode tracker, FromLine from)
    {
        string there = string.Join(", ", TrackerOutputs.All(TrackerRouting.Parse(tracker, null, [])).Order(StringComparer.Ordinal));
        return $"AMP5251: its input '{from.Input}' comes from '{from.Block}.{from.Output}', which '{from.Block}' does not have; it has {there}. " +
            $"Name the output in lanes, note-lanes or controls of '{from.Block}' (for example lanes lane1=1..4).";
    }

    /// <summary>The text of AMP5608: a block that ran out of memory, with what the runtime reports, instead of the bare exception.</summary>
    /// <param name="owner">The block.</param>
    /// <param name="songBars">The length of the song in bars.</param>
    /// <param name="parallelism">How many blocks may render at the same time.</param>
    /// <returns>The message, starting with the code.</returns>
    internal static string OutOfMemoryText(BlockNode owner, int songBars, int parallelism)
    {
        GCMemoryInfo info = GC.GetGCMemoryInfo();
        const double Mb = 1048576.0;
        string where = FormattableString.Invariant(
            $"AMP5608: The block '{owner.Name}' ({owner.Type}) ran out of memory while it rendered a song of {songBars} bars with {parallelism} block(s) rendering at the same time. ");
        string available = FormattableString.Invariant($"The runtime reports {info.TotalAvailableMemoryBytes / Mb:0} MB available to this process and ");
        string heap = FormattableString.Invariant($"a managed heap of {GC.GetTotalMemory(false) / Mb:0} MB (as of the last collection: {info.HeapSizeBytes / Mb:0} MB). ");
        return where + available + heap
            + "Lower the build parallelism (settings.build.parallelism of the project, or ample serve --parallelism 1), "
            + "build a range of bars instead of the whole song, or free memory on this machine; a long song with many effects needs several gigabytes.";
    }

    private static BlockNode WithParameters(BlockNode block, IReadOnlyDictionary<string, string> values)
    {
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Parameters.AddRange(block.Parameters.Select(parameter => values.TryGetValue(parameter.Name, out string? value) ? parameter with { Value = value } : parameter));
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        foreach (string name in values.Keys.Where(name => name != "$seed" && copy.Parameters.All(parameter => parameter.Name != name))) copy.Parameters.Add(new Parameter(name, values[name], block.Line));
        return copy;
    }

    private static Dictionary<string, ModuleMidiSource> ReadMidiModules(string projectRoot, AmpleDocument doc, long tempoMilli, IReadOnlyDictionary<string, string>? sourceOverrides)
    {
        Dictionary<string, ModuleMidiSource> modules = new(StringComparer.Ordinal);
        foreach (string line in doc.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            Match use = MidiModuleUse.Match(line);
            if (!use.Success) continue;
            string name = use.Groups["module"].Value, instance = use.Groups["instance"].Value;
            string relative = "modules/" + name + ".module", path = Path.Combine(EngineFiles.ReadRootOf(projectRoot), "modules", name + ".module");
            string source;
            if (sourceOverrides?.TryGetValue(relative, out string? workingSource) == true) source = workingSource;
            else
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 64L * 1024 * 1024) continue;
                source = File.ReadAllText(path);
            }
            if (Encoding.UTF8.GetByteCount(source) > 64L * 1024 * 1024) continue;
            Match header = MidiModuleHeader.Match(source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').FirstOrDefault(text => text.StartsWith("# midi-source ", StringComparison.Ordinal)) ?? string.Empty);
            if (!header.Success || !int.TryParse(header.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int ppq) || ppq is < 1 or > 0x7FFF) continue;
            List<(int Track, SmfEvent Event)> events = [];
            foreach (string eventLine in source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                Match item = MidiSourceEvent.Match(eventLine);
                if (!item.Success || !int.TryParse(item.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int track) || track is < 0 or > 255 ||
                    !long.TryParse(item.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long tick) ||
                    !Enum.TryParse(item.Groups[3].Value, false, out SmfEventKind kind) ||
                    !int.TryParse(item.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int channel) || channel is < 0 or > 15 ||
                    !int.TryParse(item.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int data1) || data1 < 0 || data1 > (kind is SmfEventKind.Meta or SmfEventKind.SystemExclusive ? 255 : 127) ||
                    !int.TryParse(item.Groups[6].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int data2) || data2 is < 0 or > 127 || item.Groups[8].Value.Length > 131070 || item.Groups[8].Value.Length % 2 != 0) continue;
                byte? meta = item.Groups[7].Value == "none" ? null : byte.TryParse(item.Groups[7].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte parsedMeta) ? parsedMeta : null;
                byte[] payload = Convert.FromHexString(item.Groups[8].Value);
                events.Add((track, new SmfEvent(tick, kind, channel, data1, data2, meta, payload)));
                if (events.Count > 1_000_000) throw new AmpleException("AMP5504", "The module MIDI event timeline exceeds its event limit.");
            }
            long initialTempo = Math.Clamp(60_000_000_000L / tempoMilli, 1, 0xFFFFFF);
            SortedDictionary<long, int> tempos = new() { [0] = (int)initialTempo };
            foreach (SmfEvent item in events.Select(x => x.Event).Where(e => e.Kind == SmfEventKind.Meta && e.MetaType == 0x51 && e.Payload.Length == 3))
            {
                int micros = (item.Payload[0] << 16) | (item.Payload[1] << 8) | item.Payload[2];
                if (micros > 0) tempos[item.Tick] = micros;
            }
            string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
            modules[instance] = new ModuleMidiSource(name, instance, relative, hash, ppq, events, [.. tempos.Select(entry => new SmfTempo(entry.Key, entry.Value))]);
        }
        return modules;
    }

    /// <summary>The module MIDI a SoundFont block of a module plays, as the build gives it to the renderer; null for any other block (Z83: the live twin reads the same).</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The block.</param>
    /// <param name="moduleSources">Unsaved module sources, or null.</param>
    /// <param name="timing">Where the take sits in the song (its rate and bar length are the twin's).</param>
    /// <param name="barCount">The bars of the take.</param>
    /// <returns>The data, or null.</returns>
    public static ModuleMidiTwin? ModuleMidiFor(string projectRoot, AmpleDocument doc, BlockNode block, IReadOnlyDictionary<string, string>? moduleSources, StreamTiming timing, int barCount)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(timing);
        if (block.Type != "gm") return null;
        long tempoMilli = (long)((doc.Project?.Tempo ?? 92) * 1000 + 0.5);
        Dictionary<string, ModuleMidiSource> modules = ReadMidiModules(projectRoot, doc, tempoMilli, moduleSources);
        if (FindMidiModule(block, modules) is not { } module) return null;
        if (timing.Song is { } clock)
        {
            if (timing.DeviceRate != timing.SongRate) return null;   // its take plays
            // the clock of the timing starts at the block's first bar
            long frames = clock.Frames(1, Math.Max(1, barCount));
            return new ModuleMidiTwin(module.Ppq, module.Tempos, PerformanceEvents(block, module, SongClockOf(doc), BlockTiming.Origin(block, doc), (int)Math.Min(int.MaxValue, frames)));
        }

        int samplesPerBar = timing.DeviceRate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * timing.DeviceRate / timing.SongRate);
        IReadOnlyList<MidiPerformanceEvent> events = PerformanceEvents(block, module, timing.DeviceRate, samplesPerBar, timing.FirstBar + BlockTiming.Origin(block, doc) - 1, Math.Max(1, barCount));
        return new ModuleMidiTwin(module.Ppq, module.Tempos, events);
    }

    private static ModuleMidiSource? FindMidiModule(BlockNode block, IReadOnlyDictionary<string, ModuleMidiSource> modules)
    {
        if (block.Type != "gm") return null;
        foreach (ModuleMidiSource module in modules.Values)
        {
            string prefix = module.Instance + "/";
            if (!block.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            Match instrument = Regex.Match(block.Name[prefix.Length..], @"^instrument-(\d{3})-gm-", RegexOptions.CultureInvariant);
            if (!instrument.Success || !int.TryParse(instrument.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int track) || track < 1) continue;
            return module;
        }
        return null;
    }

    private static IReadOnlyList<MidiPerformanceEvent> PerformanceEvents(BlockNode block, ModuleMidiSource module, int sampleRate, int samplesPerBar, int firstBar, int barCount)
    {
        Match instrument = Regex.Match(block.Name[(module.Instance.Length + 1)..], @"^instrument-(\d{3})-gm-", RegexOptions.CultureInvariant);
        int track = instrument.Success && int.TryParse(instrument.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int trackNumber) ? trackNumber - 1 : -1;
        int maximum = checked(samplesPerBar * barCount);
        MidiTempoTimeline timeline = new(module.Tempos);
        return [.. module.Events.Where(entry => entry.Track == track).Select(entry => entry.Event).Where(e => e.Kind is SmfEventKind.ControlChange or SmfEventKind.PitchBend or SmfEventKind.ChannelPressure or SmfEventKind.PolyphonicPressure)
            .Select(e => new MidiPerformanceEvent(timeline.Sample(e.Tick, module.Ppq, sampleRate, samplesPerBar, firstBar, maximum), e.Kind, e.Channel, e.Data1, e.Data2))
            .OrderBy(e => e.Sample)];
    }

    // the same events in a song with later tempos or meters: at their quarter notes on the clock of the song, from the bar the block starts at
    private static IReadOnlyList<MidiPerformanceEvent> PerformanceEvents(BlockNode block, ModuleMidiSource module, SongClock song, int origin, int maximum)
    {
        Match instrument = Regex.Match(block.Name[(module.Instance.Length + 1)..], @"^instrument-(\d{3})-gm-", RegexOptions.CultureInvariant);
        int track = instrument.Success && int.TryParse(instrument.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int trackNumber) ? trackNumber - 1 : -1;
        long from = song.BarStart(origin);
        return [.. module.Events.Where(entry => entry.Track == track).Select(entry => entry.Event)
            .Where(e => e.Kind is SmfEventKind.ControlChange or SmfEventKind.PitchBend or SmfEventKind.ChannelPressure or SmfEventKind.PolyphonicPressure)
            .Select(e => new MidiPerformanceEvent(
                (int)Math.Clamp(song.FrameOf(1, (long)((Int128)e.Tick * 1_000_000 / Math.Max(1, module.Ppq))) - from, 0, maximum), e.Kind, e.Channel, e.Data1, e.Data2))
            .OrderBy(e => e.Sample)];
    }

    internal static int MidiSampleAtTick(long tick, int ppq, IReadOnlyList<SmfTempo> tempos, int sampleRate, int samplesPerBar, int firstBar, int maximumSamples)
    {
        return new MidiTempoTimeline(tempos).Sample(tick, ppq, sampleRate, samplesPerBar, firstBar, maximumSamples);
    }

    /// <summary>
    /// <c>sing auto</c> on an ai-voice block: the voice sings as long as the linked lyrics file needs, from the start of the block to the end of the last line
    /// (the last line is given as many bars as the one before it, 2 when it is the only one). The block is copied with the number in place of the word, so the plan holds the real length.
    /// </summary>
    /// <summary>When one bus of the song has solo on, every other bus is muted (the mute is put on the copy that is built, the song text stays as written).</summary>
    internal static BlockNode ApplyBusSolo(BlockNode block, AmpleDocument doc)
    {
        static bool Is(BlockNode b, string name, string value) => b.Type == "bus" && b.Parameters.Any(p => p.Name == name && p.Value.Trim().Trim('"') == value);
        if (block.Type != "bus" || Is(block, "solo", "on") || !doc.Blocks.Any(b => Is(b, "solo", "on"))) return block;
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Where(p => p.Name != "mute"));
        copy.Parameters.Add(new Parameter("mute", "on", 0));
        return copy;
    }

    private BlockNode ResolveSing(BlockNode block, AmpleDocument doc)
    {
        Parameter? sing = block.Parameters.FirstOrDefault(p => p.Name == "sing");
        if (block.Type != "ai-voice" || sing is null || !sing.Value.Trim().Trim('"').Equals("auto", StringComparison.OrdinalIgnoreCase) || projectRoot is null)
        {
            return block;
        }

        BlockNode? words = doc.Blocks.FirstOrDefault(b => b.Name == block.Froms.Where(f => !f.Disabled).FirstOrDefault(f => f.Input == "lyrics")?.Block);
        if (words is null || BuiltInRenderers.LyricsFile(projectRoot, words) is not { } file)
        {
            return block;
        }

        List<double> bars = [];
        foreach (string line in File.ReadAllLines(file))
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, @"^\[bar\s+([\d.]+)\]", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bar))
            {
                bars.Add(bar);
            }
        }

        if (bars.Count == 0)
        {
            return block;
        }

        bars.Sort();
        double gap = bars.Count > 1 ? Math.Max(1, bars[^1] - bars[^2]) : 2;
        int start = 1;
        int length = Math.Max(1, (int)Math.Ceiling(bars[^1] + gap - start));

        // The words set a second limit: about four syllables a second plus a short breath per line, so a short text is not stretched over a long block
        // (ACE fills all the time it is given and leaves the rest empty or repeats sounds).
        int syllables = 0;
        int lines = 0;
        foreach (string line in File.ReadAllLines(file))
        {
            string spoken = System.Text.RegularExpressions.Regex.Replace(line, @"\[[^\]]*\]", " ", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            int count = System.Text.RegularExpressions.Regex.Count(spoken, @"[aeiouyAEIOUY]+", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
            if (count > 0)
            {
                syllables += count;
                lines++;
            }
        }

        double barSeconds = 240.0 / (doc.Project?.Tempo > 0 ? doc.Project.Tempo : 120.0);
        double singing = ((syllables / 4.0) + (lines * 0.6)) * 1.15;
        int estimate = Math.Max(1, (int)Math.Ceiling(singing / barSeconds));
        if (SongPlaces.Changes(doc.Project))
        {
            // the bars that the words take from where the block starts
            int at = FirstBarOf(doc, block);
            estimate = Math.Max(1, (int)Math.Ceiling(SongPlaces.BarsAt(doc.Project, SongPlaces.SecondsAt(doc.Project, at) + singing) - at));
        }

        length = Math.Min(length, estimate);
        BlockNode copy = block.CopyHeader();
        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Select(p => p.Name == "sing" ? p with { Value = length.ToString(CultureInfo.InvariantCulture) } : p));
        return copy;
    }

    /// <summary>
    /// Whether the new reading of the bends is heard in a midi-clip or sequencer (<see cref="TiedBends"/>): it holds a bent note over a bar line, or a midi-clip holds any bent
    /// note in bars that are not four quarters. Then, and only then, its plan says so.
    /// </summary>
    /// <param name="block">The block as it is built.</param>
    /// <param name="doc">The song.</param>
    /// <param name="bars">The bars of the block, for a midi-clip.</param>
    /// <param name="projectRoot">The project folder.</param>
    internal static bool JoinsABend(BlockNode block, AmpleDocument doc, ClipBars bars, string? projectRoot)
    {
        if (!TiedBends.Types.Contains(block.Type)) return false;
        int version = AmpleVersions.OfBlock(block, AmpleVersions.Of(doc));
        if (!TiedBends.Joins(block, version)) return false;
        if (block.Type == "sequencer")
        {
            // song-clock-ok: a sequencer reads its rows with the tempo of the composition line, as the build of it does
            string tempo = (doc.Project?.Tempo ?? 120).ToString("0.###", CultureInfo.InvariantCulture);
            // song-clock-ok: the bars of its rows are those of the composition line (SequencerMeter)
            return SequencerBends.Has(projectRoot, block, tempo, SequencerMeter.BarOf(block, AmpleVersions.Of(doc), doc.Project?.BeatsPerBar ?? 4.0), version) == true;
        }

        string notes = block.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value.Trim().Trim('"') ?? string.Empty;
        if (!notes.Contains("bend=", StringComparison.Ordinal)) return false;
        string? own = block.Parameters.FirstOrDefault(p => p.Name == "ppq")?.Value;
        int ppq = int.TryParse(own, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) ? ticks : StructuredMidiNotes.MicrobeatsPerBeat;
        return StructuredMidiNotes.TryParse(notes, ppq, out IReadOnlyList<StructuredMidiNote> read, bars)
            && ((bars.Same && bars.FirstBeats != 4 && read.Any(n => n.Bend != 0)) || TiedBends.Parts(read, bars.Start).Count > 0);
    }

    // the same for the ties of a gm channel; the rows are counted in the bars of the composition line. A song with other bars later, and a playlist that is too long, are not worked
    // out: the take is named after the word then
    private static bool SequencerTiesDiffer(BlockNode block, AmpleDocument doc, string? projectRoot)
    {
        if (!SongClock.Of(doc.Project, FullRate).IsConstant) return true;
        int version = AmpleVersions.Of(doc);
        string tempo = (doc.Project?.Tempo ?? 120).ToString("0.###", CultureInfo.InvariantCulture);   // song-clock-ok: a song with one tempo
        // song-clock-ok: a song with one meter
        return SequencerTies.Differ(projectRoot, block, tempo, SequencerMeter.BarOf(block, version, doc.Project?.BeatsPerBar ?? 4.0), AmpleVersions.OfBlock(block, version)) != false;
    }

    // the value a parameter has in the identity of a take: "-3 dB" and "-3" sound the same, so they name the same take
    private static string IdentityValue(string type, Parameter parameter)
    {
        string? unit = BlockUnits.UnitOf(type, parameter.Name);
        string value = UnitValues.Bare(UnitValues.Normalize(parameter.Identity, unit), unit);
        return type != "speech" && HasFractionalLevel(type, parameter with { Value = UnitValues.Normalize(parameter.Value, unit) }) ? value + " (decimals)" : value;
    }

    // levels with a decimal part were cut off or rounded before; the mark (Fine.HasFraction) makes such a take again, and no other take

    private static bool HasFractionalLevel(string type, Parameter parameter) =>
        (type == "sequencer" || parameter.Name is "gain" or "left_gain" or "right_gain" or "gains" or "levels" || Decibels.Is(type, parameter.Name) || Fine.Is(type, parameter.Name)
            || parameter.Name is "attack" or "decay" or "release" or "sustain" or "mix" or "keyFilter"
            or "humanize" or "lfo_depth" or "detune" or "depth" or "strength" or "gate" or "semitones" or "pan" or "swing" or "stagger" or "range"
            or "patterns" or "pattern" or "beat-A" or "beat-B" or "cutoff" or "resonance" or "speed")
        && Fine.HasFraction(parameter.Value);   // one rule with AMP2100: .5 and -.25 count too

    /// <summary>The identity of a block's source for caching: type, name, class and version, parts, parameters, connections. The flags (bake, lock, refresh) and layout are not part of it, so baking a block does not change its key.</summary>
    public static string Fingerprint(BlockNode b)
    {
        b = BlockTiming.Local(b);
        string parts = string.Join(',',
            b.Parts
            .Select(p => $"{p.At}:{p.Length}:{p.Name}"));
        string parameters = string.Join('\n',
            ClipChords.Identity(b, ClipLevels.Identity(b, Vst3Host.Identity(b)))
            // the plan says these where they are heard (JoinsABend, fileStart); the word the step writes into an old song changes no key
            .Where(p => !TiedBends.IsLine(b.Type, p.Name) && !FileStart.IsLine(b.Type, p.Name) && !EchoRing.IsLine(b.Type, p.Name)
                && !TailBars.IsLine(b.Type, p.Name) && !SoundWords.IsLine(b.Type, p.Name))
            .Select(p => p.Name + "=" + IdentityValue(b.Type, p)));
        string froms = string.Join('\n',
            b.Froms
            .Where(f => !f.Disabled)
            .Select(f => $"{f.Block}.{f.Output}>{f.Input}"));
        string text = $"{b.Type}\n{b.Name}\n{b.Class}@{b.Version}\n{parts}\n{parameters}\n{froms}";
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The bars of a song: the last bar of what says or holds a length, else 8.</summary>
    /// <param name="blocks">The blocks.</param>
    /// <param name="inferred">What is known of the length of a block without one (<see cref="InferredBars"/>), or null.</param>
    /// <returns>The bars.</returns>
    internal static int SongBars(IEnumerable<BlockNode> blocks, Func<BlockNode, int?>? inferred)
    {
        int bars = 0;
        foreach (BlockNode b in blocks.Where(b => !b.Skipped))
        {
            // a placement, a bars parameter, or (a sequencer that is not placed) the end of its playlist
            int? end = b.Parts.Count > 0 ? b.Parts.Max(p => p.At + p.Length - 1) : b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double n } ? (int)n : inferred?.Invoke(b)
                ?? (OpenLength.Word.Types.Contains(b.Type) ? b.AutoBars : null);   // a clip or a drum song longer than 8 bars (OpenLength)
            bars = Math.Max(bars, end ?? 0);
        }

        return bars == 0 ? 8 : bars;
    }

    /// <summary>
    /// What a block needs before it can be built: its connections, the controls it reads and the links of its choke group (<see cref="ChokeGroup.Links"/>:
    /// the notes of the samplers whose cuts names its group). Every place of the build that orders, waits for or reads inputs uses this one list.
    /// </summary>
    internal static IEnumerable<FromLine> Needs(BlockNode block, IEnumerable<BlockNode> blocks) => block.Dependencies().Concat(ChokeGroup.Links(block, blocks));

    private static HashSet<string> Needed(List<BlockNode> blocks, string only)
    {
        HashSet<string> set = [];
        void Walk(string name)
        {
            if (set.Add(name))
            {
                foreach (FromLine f in blocks.FirstOrDefault(b => b.Name == name) is { } named ? Needs(named, blocks) : [])
                {
                    Walk(f.Block);
                }
            }
        }

        Walk(only);
        return set;
    }

    private static List<List<BlockNode>> Levels(List<BlockNode> blocks)
    {
        Dictionary<string, int> depth = [];
        int Depth(BlockNode b, HashSet<string> path)
        {
            if (depth.TryGetValue(b.Name, out int d))
            {
                return d;
            }

            if (!path.Add(b.Name))
            {
                throw new AmpleException("AMP5250", $"The blocks form a cycle at '{b.Name}'.");
            }

            int value = Needs(b, blocks).Where(f => !f.Disabled).Select(f => blocks.FirstOrDefault(x => x.Name == f.Block)).OfType<BlockNode>().Select(x => Depth(x, path) + 1).DefaultIfEmpty(0).Max();
            path.Remove(b.Name);
            return depth[b.Name] = value;
        }

        foreach (BlockNode b in blocks)
        {
            Depth(b, []);
        }

        return [.. blocks.GroupBy(b => depth[b.Name]).OrderBy(g => g.Key).Select(g => g.ToList())];
    }

    /// <summary>The takes of one build that are written behind it (plan D step 6), and the room in the writer's queue.</summary>
    private sealed class BuildWrites(int room)
    {
        private readonly List<(string Block, Task<(Exception? Error, double Seconds)> Write)> writes = [];

        /// <summary>Gets the room: a block waits for it before its take goes to the writer.</summary>
        public SemaphoreSlim Room { get; } = new(Math.Max(1, room));

        /// <summary>Follows one write: the room and the held output bytes are given back when it ends, however it ends.</summary>
        public void Add(string block, PendingCommit pending, Action done)
        {
            async Task<(Exception?, double)> FollowAsync()
            {
                try
                {
                    await pending.Written.ConfigureAwait(false);
                    return (null, pending.WriteSeconds);
                }
                catch (Exception ex)
                {
                    return (ex, 0);
                }
                finally
                {
                    done();
                    Room.Release();
                }
            }

            lock (writes) writes.Add((block, FollowAsync()));
        }

        /// <summary>Gets the write of a block, or null when it has none (its take was written at once, or it made none).</summary>
        /// <param name="block">The block.</param>
        /// <returns>The write.</returns>
        public Task<(Exception? Error, double Seconds)>? Of(string block)
        {
            lock (writes) return writes.Where(w => w.Block == block).Select(w => w.Write).FirstOrDefault();
        }

        /// <summary>Gets every write, in the order the takes were rendered.</summary>
        public (string Block, Task<(Exception? Error, double Seconds)> Write)[] All()
        {
            lock (writes) return [.. writes];
        }
    }

    private sealed class ConcurrentDictionaryLike
    {
        private readonly Dictionary<string, BlockResult> map = [];

        public void Set(BlockResult r)
        {
            lock (map)
            {
                map[r.Block] = r;
            }
        }

        public BlockResult? Get(string name)
        {
            lock (map)
            {
                return map.GetValueOrDefault(name);
            }
        }
    }
}
