using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>
/// A song whose tempo or meter changes later (<see cref="SongTimeline"/>) in the segment modes. Its bars have no one length, and the planner works out its keys, its state
/// passes and its placements from one. Such a song is always ample 4, where every block keeps a float take and the session plays those takes anyway, so only the master
/// was left to make: here the master is a take too. Build makes what changed (every other take is found in the takebank), and the segments are cuts of that one sound on a
/// grid of equal cells, which need not be the bars of the song. What is heard is therefore Build's, sample for sample, at every place.
/// </summary>
public sealed partial class PulseSession
{
    /// <summary>What the log says of a song that plays this way.</summary>
    public const string MappedLine = "Pulse: the tempo or the meter of the song changes later, so it is built first and plays from its takes";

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
        BuildReport made = await engine.BuildAsync(doc, new BuildOptions("bake") { OnlyBlocks = [master] }, token).ConfigureAwait(false);
        BlockResult result = made.Blocks.FirstOrDefault(b => b.Block == master && b.TakeId is not null) ?? throw new InvalidOperationException(
            made.Blocks.FirstOrDefault(b => b.Status is "failed") is { } failed ? $"{failed.Block}: {failed.Message}" : $"{master}: the song could not be made");
        // the song's own master is the take the report names: the build cuts the tail of a master with tail on, and its block keeps the take before that cut
        bool ofSong = doc.Blocks.LastOrDefault(b => b.Type == "master")?.Name == master;
        TakeRecord take = bank.GetTake((ofSong ? made.MasterTakeId : null) ?? result.TakeId!);
        TakeDataRef sound = take.Data.FirstOrDefault(d => d.Role is "master" or "audio" or "mix" or "out") ?? throw new InvalidOperationException($"{master}: its take has no sound");
        byte[] wav = ReadAll(bank, sound.DataId);
        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { [master] = ChannelAudio.IsStereo(wav) ? [both.Left, both.Right] : [both.Left] };
        Dictionary<string, float[][]> floats = new(StringComparer.Ordinal);
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, bool stereo, int _) = FloatTake.Decode(wav);
            floats[master] = stereo ? [left, right] : [left];
        }

        token.ThrowIfCancellationRequested();
        int cell = BuildEngine.Clock(doc).SamplesPerBar;   // the first tempo and meter: any length would do
        long length = both.Left.LongLength;
        int cells = (int)Math.Max(1, (length + cell - 1) / cell);
        CheckpointDisk disk = new(options.CheckpointFolder ?? Path.Combine(projectRoot, ".ample", "pulse-state"), options.CheckpointBytes ?? 8L << 30);
        // no segment is kept on disk: the take in the takebank holds the same frames
        SegmentStore store = new(2L << 30, cell, maxSegmentBars: 1, disk: null);
        SegmentPlanner planner = new(spec, OneTake(doc, master, cells), new Dictionary<string, byte[]>(StringComparer.Ordinal), cells, long.MaxValue / 4,
            PlannerStart.Checkpoint, new PlannerCheckpoints(), store, new StateLedger())
        {
            ProjectRoot = projectRoot,
            Takes = takes,
            FloatPlays = new HashSet<string>(StringComparer.Ordinal) { master },
            FloatMixes = floats,
        };
        return new PulseSession(planner, store, disk, master, new(StringComparer.Ordinal) { master }, options, null, null, log, length);
    }

    // the song as the planner sees it: one block that plays a take over a whole number of cells, at one tempo
    private static AmpleDocument OneTake(AmpleDocument doc, string master, int cells)
    {
        BlockNode block = new() { Type = "speech", Name = master, RawName = master, Line = doc.Blocks.First(b => b.Name == master).Line };   // the type whose rendering plays
        block.Parts.Add(new Part(1, cells, string.Empty));
        AmpleDocument one = doc.WithBlocksOf([block]);
        return doc.Project is { } project ? one.WithProject(project with { Timeline = null }) : one;
    }
}
