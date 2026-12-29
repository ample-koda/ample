using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>
/// A song whose tempo or meter changes later (<see cref="SongTimeline"/>) in the segment modes. Such a song is always ample 4, where every block keeps a float take and the
/// session plays those takes, as it does in an ample 4 song of one tempo; what is worked out while it plays is the master. Its bars have no one length, so its segments lie on a
/// grid of equal cells: the input of the master is its take, laid at its place on the clock of the song, and the master reads its bars from that clock
/// (<see cref="SegmentPlanner.Song"/>). What is heard is Build's, sample for sample, at every place. A master that cannot play live there is a take itself.
/// </summary>
public sealed partial class PulseSession
{
    /// <summary>What the log says of a song that plays this way.</summary>
    public const string MappedLine = "Pulse: the tempo or the meter of the song changes later: its blocks play from their takes and the master follows the clock of the song";

    /// <summary>Whether a song has later tempos or meters, so its segments are cuts of the built master.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>True for such a song.</returns>
    public static bool IsMapped(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return !BuildEngine.SongClockOf(doc).IsConstant;
    }

    private static async Task<PulseSession> OpenMappedAsync(
        BuildEngine engine, Takebank bank, SpecData spec, AmpleDocument doc, string projectRoot, PulseOptions options, string master, Action<string>? log, CancellationToken token)
    {
        log?.Invoke(MappedLine);
        if (await OpenClockAsync(engine, bank, spec, doc, projectRoot, options, master, log, token).ConfigureAwait(false) is { } live) return live;
        log?.Invoke($"Pulse: {master} cannot play live here, so it is built first");
        BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = [master] }, token).ConfigureAwait(false);
        BlockResult result = made.Blocks.FirstOrDefault(b => b.Block == master && b.TakeId is not null) ?? throw new InvalidOperationException(
            made.Blocks.FirstOrDefault(b => b.Status is "failed") is { } failed ? $"{failed.Block}: {failed.Message}" : $"{master}: the song could not be made");
        // the song's own master is the take the report names: the build cuts the tail of a master with tail on, and its block keeps the take before that cut
        bool ofSong = doc.Blocks.LastOrDefault(b => b.Type == "master")?.Name == master;
        TakeRecord take = bank.GetTake((ofSong ? made.MasterTakeId : null) ?? result.TakeId!);
        TakeDataRef sound = take.Data.FirstOrDefault(d => d.Role is "master" or "audio" or "mix" or "out") ?? throw new InvalidOperationException($"{master}: its take has no sound");
        byte[] wav = ReadAll(bank, sound.DataId);
        (Dictionary<string, short[][]> takes, Dictionary<string, float[][]> floats) = Sound(master, wav, 0);
        token.ThrowIfCancellationRequested();
        int cell = BuildEngine.Clock(doc).SamplesPerBar;   // the first tempo and meter: any length would do
        long length = takes[master][0].LongLength;
        int cells = (int)Math.Max(1, (length + cell - 1) / cell);
        CheckpointDisk disk = new(options.CheckpointFolder ?? Path.Combine(projectRoot, ".ample", "pulse-state"), options.CheckpointBytes ?? 8L << 30);
        // no segment is kept on disk: the take in the takebank holds the same frames
        SegmentStore store = new(2L << 30, cell, maxSegmentBars: 1, disk: null);
        SegmentPlanner planner = new(spec, OneTake(doc, [TakeBlock(doc, master, cells)]), new Dictionary<string, byte[]>(StringComparer.Ordinal), cells, long.MaxValue / 4,
            PlannerStart.Checkpoint, new PlannerCheckpoints(), store, new StateLedger())
        {
            ProjectRoot = projectRoot,
            Takes = takes,
            FloatPlays = new HashSet<string>(StringComparer.Ordinal) { master },
            FloatMixes = floats,
        };
        return new PulseSession(planner, store, disk, master, new(StringComparer.Ordinal) { master }, options, null, null, log, length);
    }

    // the master live over the take of its input, or null when its shape has no live form in a song with later tempos
    private static async Task<PulseSession?> OpenClockAsync(
        BuildEngine engine, Takebank bank, SpecData spec, AmpleDocument doc, string projectRoot, PulseOptions options, string master, Action<string>? log, CancellationToken token)
    {
        BlockNode node = doc.Blocks.First(b => b.Name == master);
        FromLine[] inputs = [.. node.Froms.Where(f => !f.Disabled)];
        if (inputs.Length != 1 || !RenderClock.PlaysLive(node) || doc.Blocks.FirstOrDefault(b => b.Name == inputs[0].Block) is not { Skipped: false } heard) return null;
        BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = [heard.Name] }, token).ConfigureAwait(false);
        BlockResult result = made.Blocks.FirstOrDefault(b => b.Block == heard.Name && b.TakeId is not null) ?? throw new InvalidOperationException(
            made.Blocks.FirstOrDefault(b => b.Status is "failed") is { } failed ? $"{failed.Block}: {failed.Message}" : $"{heard.Name}: the block could not be made");
        TakeRecord take = bank.GetTake(result.TakeId!);
        bool main = inputs[0].Output is "audio" or "mix" or "out";
        TakeDataRef? sound = take.Data.FirstOrDefault(d => d.Role == inputs[0].Output) ?? (main ? take.Data.FirstOrDefault(d => d.Role is "audio" or "mix" or "out") : null);
        if (sound is null) return null;

        SongClock clock = BuildEngine.SongClockOf(doc);
        int bars = engine.SongBars(doc);
        long? songEnd = TailMaster(doc) == master ? clock.BarStart(bars + 1) : null;
        if (songEnd is not null) bars += MasterTail.Bars(clock, bars);   // tail on: Build makes the song and the tail bars, and cuts where it is quiet
        long length = clock.BarStart(bars + 1);
        int placed = BuildEngine.PlacedAt(doc, spec, node, inputs[0]);
        (Dictionary<string, short[][]> takes, Dictionary<string, float[][]> floats) = Sound(heard.Name, ReadAll(bank, sound.DataId), placed > 0 ? clock.BarStart(placed) : 0);
        token.ThrowIfCancellationRequested();
        int cell = BuildEngine.Clock(doc).SamplesPerBar;   // any length would do: the segments are cells, not bars
        int cells = (int)Math.Max(1, (length + cell - 1) / cell);
        CheckpointDisk disk = new(options.CheckpointFolder ?? Path.Combine(projectRoot, ".ample", "pulse-state"), options.CheckpointBytes ?? 8L << 30);
        // nothing is kept on disk: a master costs little, and a key of such a song would have to name its clock in every store
        SegmentStore store = new(2L << 30, cell, maxSegmentBars: 1, disk: null);
        SegmentPlanner planner = new(spec, OneTake(doc, [TakeBlock(doc, heard.Name, cells, "mixer"), node]), new Dictionary<string, byte[]>(StringComparer.Ordinal), cells, long.MaxValue / 4,
            PlannerStart.Checkpoint, new PlannerCheckpoints(), store, new StateLedger())
        {
            ProjectRoot = projectRoot,
            Song = (clock, bars),
            LearnStates = true,
            AheadThreads = options.Threads(PulseCores.Physical, PulseCores.Logical) is { Threads: > 1 } ahead ? ahead.Threads : 0,
            Takes = takes,
            FloatPlays = new HashSet<string>(StringComparer.Ordinal) { heard.Name },
            FloatMixes = floats,
        };
        log?.Invoke($"Pulse: {heard.Name} plays from its take (a song with later tempos), {master} plays live");
        return new PulseSession(planner, store, disk, master, new(StringComparer.Ordinal) { heard.Name, master }, options, songEnd, null, log, length);
    }

    // the sound of a take as the planner reads it (rounded, and as floats when it has them), from a frame of the song on
    private static (Dictionary<string, short[][]> Takes, Dictionary<string, float[][]> Floats) Sound(string name, byte[] wav, long at)
    {
        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { [name] = ChannelAudio.IsStereo(wav) ? [At(both.Left), At(both.Right)] : [At(both.Left)] };
        Dictionary<string, float[][]> floats = new(StringComparer.Ordinal);
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, bool stereo, int _) = FloatTake.Decode(wav);
            floats[name] = stereo ? [At(left), At(right)] : [At(left)];
        }

        return (takes, floats);

        T[] At<T>(T[] frames)
        {
            if (at == 0) return frames;
            T[] later = new T[at + frames.LongLength];
            frames.CopyTo(later, at);
            return later;
        }
    }

    // a block that plays a take over a whole number of cells: a master is spoken for by a type whose rendering plays, what the master hears by a sum that has its take
    private static BlockNode TakeBlock(AmpleDocument doc, string name, int cells, string type = "speech")
    {
        BlockNode block = new() { Type = type, Name = name, RawName = name, Line = doc.Blocks.First(b => b.Name == name).Line };
        block.Parts.Add(new Part(1, cells, string.Empty));
        return block;
    }

    // the song as the planner sees it: these blocks, at one tempo (SegmentPlanner.Song gives the clock)
    private static AmpleDocument OneTake(AmpleDocument doc, IReadOnlyList<BlockNode> blocks)
    {
        AmpleDocument one = doc.WithBlocksOf([.. blocks]);
        return doc.Project is { } project ? one.WithProject(project with { Timeline = null }) : one;
    }
}
