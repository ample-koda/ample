using System.Buffers.Binary;
using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Segments;

/// <summary>What a recording of checkpoints did (plan/pulse/segments-on-demand.md, T1b with Build).</summary>
/// <param name="Recorded">True when the walk ran; false when the build was not one a Pulse seek can use (a range, one block, a preview, a failed block).</param>
/// <param name="Reason">Why nothing was recorded (empty when something was).</param>
/// <param name="Blocks">The blocks that save a state at the bar lines.</param>
/// <param name="Bars">The bars (one block, one bar line) the walk took.</param>
/// <param name="Seconds">The wall time of the walk.</param>
/// <param name="Failed">The blocks the walk gave up on (a shape the twins cannot save).</param>
/// <param name="Disk">The counters of the store after the walk.</param>
/// <param name="BytesOnDisk">The bytes the store takes on disk after the walk.</param>
public sealed record CheckpointRecord(bool Recorded, string Reason, int Blocks, int Bars, double Seconds, IReadOnlyList<string> Failed, CheckpointDiskStats Disk, long BytesOnDisk);

/// <summary>
/// Makes the checkpoints of a built song and keeps them on disk (<see cref="CheckpointDisk"/>) for the Pulse planner. The Build renderers are not the streaming twins that the planner restores
/// (a state saved by the twin is the only one the twin can take back), so the recording is the planner's own background walk, persisted: it takes the saved state of every instrument and
/// effect bar by bar from bar 0 to the end, with the twins, and writes the transitions and the checkpoint bars. It reads the finished takes (the notes, the control takes) and
/// writes nothing into the bank, so Build's takes and master are the bytes they were without it.
/// </summary>
public static class CheckpointRecorder
{
    /// <summary>Gets the default most bytes of the checkpoint store of a project.</summary>
    public const long DefaultBudgetBytes = 4L << 30;

    /// <summary>Gets the folder a project's checkpoints live in (its private cache folder).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The folder.</returns>
    public static string FolderOf(string projectRoot) => CheckpointDisk.FolderOf(projectRoot);

    /// <summary>Records the checkpoints of a finished build.</summary>
    /// <param name="bank">The bank the build's takes are in.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="doc">The song.</param>
    /// <param name="report">The finished build.</param>
    /// <param name="lanes">How many threads walk at once (0: the cores, at most 4).</param>
    /// <param name="budgetBytes">The most bytes the store may take (0: <see cref="DefaultBudgetBytes"/>).</param>
    /// <param name="folder">Where the store lives (the host's choice; null: the project's private cache folder).</param>
    /// <param name="spacing">How many bars apart the states are kept (the nearest one at or before a seek is the start of it).</param>
    /// <param name="cancel">Stops the walk between bars (what was finished stays).</param>
    /// <returns>What was done.</returns>
    public static CheckpointRecord Record(
        Takebank bank, SpecData spec, string projectRoot, AmpleDocument doc, BuildReport report, int lanes = 0, long budgetBytes = 0, string? folder = null,
        int spacing = 2, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(report);
        CheckpointDisk disk = new(folder ?? FolderOf(projectRoot), budgetBytes > 0 ? budgetBytes : DefaultBudgetBytes);
        if (report.MasterTakeId is null) return Skipped("the build has no master take", disk);
        if (report.Blocks.Any(b => b.Status is "failed" or "cancelled" or "skipped")) return Skipped("a block of the build did not finish", disk);
        if (SongPlaces.Changes(doc.Project)) return Skipped("the song changes its tempo or meter, so Pulse plays the takes of the build", disk);
        Stopwatch watch = Stopwatch.StartNew();
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        foreach (BlockResult b in report.Blocks.Where(b => b.TakeId is not null))
        {
            TakeRecord take = bank.GetTake(b.TakeId!);
            if (take.Data.FirstOrDefault(d => d.Role == "notes") is { } data) notes[b.Block] = ReadAll(bank, data.DataId);
        }

        int bar = BuildEngine.Clock(doc).SamplesPerBar;
        long frames = FramesOf(bank, bank.GetTake(report.MasterTakeId).Data[0].DataId);
        int bars = (int)((frames + bar - 1) / bar);
        SegmentPlanner first = new(spec, doc, notes, bars, SegmentPlanner.FromStart, PlannerStart.Checkpoint, new PlannerCheckpoints(), null, new StateLedger()) { ProjectRoot = projectRoot };
        Dictionary<string, byte[]> controls = first.FollowControls();
        foreach (BlockNode curve in doc.Blocks.Where(b => b.Type == "curve"))
        {
            if (report.Blocks.FirstOrDefault(b => b.Block == curve.Name)?.TakeId is not { } id) continue;
            foreach (TakeDataRef data in bank.GetTake(id).Data.Where(d => d.Role == "level")) controls["~" + curve.Name + "." + data.Role] = ReadAll(bank, data.DataId);
        }

        SegmentStore store = new(1L << 29, bar, maxSegmentBars: 1);
        StateLedger ledger = new() { Spacing = Math.Max(1, spacing), Dense = 1, MaxStateBytes = 256L << 20 };
        SegmentPlanner planner = new(spec, doc, notes, bars, SegmentPlanner.FromStart, PlannerStart.Checkpoint, new PlannerCheckpoints(), store, ledger)
        {
            ProjectRoot = projectRoot,
            Controls = controls,
            Disk = disk,
        };
        int count = lanes > 0 ? lanes : Math.Clamp(Environment.ProcessorCount, 1, 4);
        Exception? failure = null;
        Thread[] threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            SegmentPlanner lane = i == 0 ? planner : planner.Fork();
            threads[i] = new Thread(() =>
            {
                try
                {
                    while (lane.WalkOne(null, cancel)) Thread.Yield();
                }
                catch (Exception e) when (e is OperationCanceledException or CheckpointMismatchException)
                {
                    Interlocked.CompareExchange(ref failure, e, null);
                }
            })
            { IsBackground = true, Name = "checkpoint-recorder-" + i };
            threads[i].Start();
        }

        foreach (Thread t in threads) t.Join();
        disk.Flush();
        if (failure is CheckpointMismatchException) throw failure;
        return new CheckpointRecord(
            failure is null, failure is null ? string.Empty : "stopped", planner.WalkBlocks, planner.WalkedBars, watch.Elapsed.TotalSeconds,
            [.. planner.WalkFailed], disk.Stats(), disk.BytesOnDisk());
    }

    private static CheckpointRecord Skipped(string reason, CheckpointDisk disk) => new(false, reason, 0, 0, 0, [], disk.Stats(), disk.BytesOnDisk());

    private static byte[] ReadAll(Takebank bank, string dataId)
    {
        using Stream stream = bank.OpenData(dataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // the frames of a WAV in the bank (16 bit): the planner's bars are counted from the master take the way every Pulse caller counts them
    private static long FramesOf(Takebank bank, string dataId)
    {
        using Stream stream = bank.OpenData(dataId);
        byte[] head = new byte[12];
        stream.ReadExactly(head);
        byte[] chunk = new byte[8], skip = new byte[4096];
        int channels = 2;
        while (stream.Read(chunk, 0, 8) == 8)
        {
            string id = System.Text.Encoding.ASCII.GetString(chunk, 0, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(chunk.AsSpan(4));
            if (id == "data") return size / (2L * channels);
            int keep = id == "fmt " ? Math.Min(size, 16) : 0;
            byte[] body = new byte[keep];
            stream.ReadExactly(body);
            if (keep >= 4) channels = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(2));
            for (long left = size - keep; left > 0;)
            {
                int n = stream.Read(skip, 0, (int)Math.Min(skip.Length, left));
                if (n <= 0) throw new InvalidDataException("the master take ends inside a chunk");
                left -= n;
            }
        }

        throw new InvalidDataException("the master take has no data chunk");
    }
}
