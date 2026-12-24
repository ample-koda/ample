using System.Buffers.Binary;
using System.Security.Cryptography;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Plan 23 T1b with Build: Build records the checkpoints (the planner's walk, persisted) in the project's private cache, a cold Pulse planner starts a far seek from them, and
/// a file from disk is used only after its size, version, checksum and the hash of the state it holds were checked.
/// </summary>
public sealed class PulseBuildCheckpointTests(ITestOutputHelper output)
{
    private const int Bars = 24;
    private const long Budget = 256L << 20;

    private static string Song(string feedback = "35") => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"synth pad at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "filter f0 {\n  from pad.audio -> audio\n}\n"
        + $"delay d0 {{\n  time 250 ms\n  feedback {feedback} %\n  from f0.audio -> audio\n}}\n"
        + "reverb r0 {\n  from d0.audio -> audio\n}\n"
        + "master master {\n  limiter -3 dB\n  from r0.audio -> audio\n}\n";

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, BuildReport Report, Dictionary<string, byte[]> Notes, short[][] Want, int SongBars) : IDisposable
    {
        public string Folder => CheckpointRecorder.FolderOf(Rig.ProjectRoot);

        public void Dispose() => Rig.Dispose();

        public CheckpointDisk Disk() => new(Folder, Budget);

        public Planner Planner(CheckpointDisk? disk, StateLedger? ledger = null, string salt = "") =>
            new(EngineRig.Spec, Doc, Notes, SongBars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), ledger ?? new StateLedger())
            {
                Disk = disk,
                DiskSalt = salt,
            };
    }

    private static async Task<Made> MakeAsync(string song, bool record, EngineRig? rig = null)
    {
        rig ??= await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc, new BuildOptions { RecordCheckpoints = record, CheckpointLanes = 2 });
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] want = P.Take(rig, report, "master");
        return new Made(rig, doc, report, notes, want, (want[0].Length + P.Bar - 1) / P.Bar);
    }

    private static string[] StateFiles(Made m) => Directory.Exists(m.Folder) ? Directory.GetFiles(m.Folder, "*.ckp", SearchOption.AllDirectories) : [];

    // the range a far seek asks for: a bar near the end, so every block has a checkpoint before it (bar 16 of 24) and some bars to make after it
    private static (long A, long B) FarSeek() => ((19L * P.Bar) + 4321, (20L * P.Bar) + 99);

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_cold_planner_seeks_far_from_the_checkpoints_Build_recorded_and_is_Builds_take()
    {
        using Made m = await MakeAsync(Song(), record: true);
        Assert.True(m.Report.Checkpoints is { Recorded: true }, m.Report.Checkpoints?.Reason);
        output.WriteLine($"recorded: {m.Report.Checkpoints!.Blocks} blocks, {m.Report.Checkpoints.Bars} bars in {m.Report.Checkpoints.Seconds:0.0} s, "
            + $"{m.Report.Checkpoints.BytesOnDisk / 1024} KiB, {StateFiles(m).Length} state files");
        Assert.True(m.Report.Checkpoints.Blocks >= 4 && StateFiles(m).Length >= 8);
        (long a, long b) = FarSeek();

        CheckpointDisk disk = m.Disk();
        StateLedger ledger = new();
        Planner seek = m.Planner(disk, ledger);
        int differ = P.Differ(seek.Range("master", a, b), m.Want, a, b);
        output.WriteLine($"with the store: {differ} differ, {seek.DiskTransitions} transitions and {seek.DiskStates} states from disk, "
            + $"{seek.AdvancedBars.Count} bars rendered, {ledger.RecomputedBars} bars made again");
        Assert.Equal(0, differ);
        Assert.Equal(0, seek.EffectsApproximate);
        Assert.True(seek.DiskStates >= m.Report.Checkpoints.Blocks, "every block started from a state that was read from disk");
        Assert.True(seek.DiskTransitions >= 15 * m.Report.Checkpoints.Blocks, "its chain came from the recorded transitions");
        Assert.Empty(seek.AdvancedBars);   // no bar was rendered to find a hash
        Assert.True(ledger.RecomputedBars <= (long)m.Report.Checkpoints.Blocks * 8, "at most one spacing of bars per block was made again");
        Assert.True(disk.Stats().StateHits >= seek.DiskStates);
        Assert.True(seek.DiskFacts >= 1, "the synth was not made to learn its channels: the record of an earlier run said");

        // the same seek without the store renders every bar before it
        StateLedger none = new();
        Planner cold = m.Planner(null, none);
        Assert.Equal(0, P.Differ(cold.Range("master", a, b), m.Want, a, b));
        output.WriteLine($"without the store: {cold.AdvancedBars.Count} bars rendered");
        Assert.True(cold.AdvancedBars.Count >= 15 * m.Report.Checkpoints.Blocks);
        Assert.Equal(0, cold.DiskStates);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_edit_of_one_block_makes_only_that_block_and_what_follows_it_miss()
    {
        using Made m = await MakeAsync(Song(), record: true);
        // the same project, the same store, the delay's feedback changed: the pad and the filter before it keep their checkpoints
        using Made edited = await MakeAsync(Song("40"), record: false, rig: null);
        string folder = m.Folder;
        CheckpointDisk disk = new(folder, Budget);
        (long a, long b) = FarSeek();
        SegmentStore store = new(1L << 29, P.Bar, maxSegmentBars: 1);
        Planner seek = new(EngineRig.Spec, edited.Doc, edited.Notes, edited.SongBars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger())
        {
            Disk = disk,
        };
        Assert.Equal(0, P.Differ(seek.Range("master", a, b), edited.Want, a, b));
        string[] rendered = [.. seek.AdvancedBars.Select(x => x.Block).Distinct().Order(StringComparer.Ordinal)];
        output.WriteLine($"edited feedback: rendered blocks [{string.Join(", ", rendered)}], {seek.DiskTransitions} transitions from disk, {seek.DiskStates} states from disk");
        Assert.DoesNotContain("pad", rendered);
        Assert.DoesNotContain("f0", rendered);
        Assert.Contains("d0", rendered);   // the edited block misses
        Assert.Contains("r0", rendered);   // and so does what is fed by it
        Assert.True(seek.DiskTransitions >= 2 * 19, "the unchanged blocks were found");
        Assert.True(seek.DiskStates >= 2, "and started from their checkpoints");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_damaged_truncated_or_wrong_version_file_is_refused_and_the_state_is_made_again()
    {
        using Made m = await MakeAsync(Song(), record: true);
        string[] files = StateFiles(m);
        Assert.True(files.Length >= 8);
        // every file gets one of four damages: cut short, one byte changed, another version with a good checksum, the file of another state under this name
        for (int i = 0; i < files.Length; i++)
        {
            byte[] bytes = File.ReadAllBytes(files[i]);
            switch (i % 4)
            {
                case 0:
                    File.WriteAllBytes(files[i], bytes[..(bytes.Length / 2)]);
                    break;
                case 1:
                    bytes[bytes.Length / 2] ^= 0x55;
                    File.WriteAllBytes(files[i], bytes);
                    break;
                case 2:
                    BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), CheckpointDisk.FormatVersion + 1);
                    SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));
                    File.WriteAllBytes(files[i], bytes);
                    break;
                default:
                    File.WriteAllBytes(files[i], File.ReadAllBytes(files[(i + 1) % files.Length]));
                    break;
            }
        }

        (long a, long b) = FarSeek();
        CheckpointDisk disk = m.Disk();
        StateLedger ledger = new();
        Planner seek = m.Planner(disk, ledger);
        int differ = P.Differ(seek.Range("master", a, b), m.Want, a, b);
        CheckpointDiskStats stats = disk.Stats();
        output.WriteLine($"damaged: {differ} differ, {stats.Corrupt} files refused, {seek.DiskStates} states used, {ledger.RecomputedBars} bars made again");
        Assert.Equal(0, differ);
        Assert.True(stats.Corrupt >= 1, "a damaged file was seen and refused");
        Assert.True(ledger.RecomputedBars >= 1);

        // a refused file is gone and the state made again was written back as a good one
        int good = 0;
        foreach (string file in StateFiles(m))
        {
            if (disk.TryLoadState(Path.GetFileNameWithoutExtension(file), out _)) good++;
        }

        Assert.True(good >= 1, "the made-again states are on disk as good files");
    }

    [Fact]
    public void A_state_file_is_checked_before_it_is_looked_at()
    {
        string folder = Directory.CreateTempSubdirectory("ample-ckpt-").FullName;
        try
        {
            CheckpointDisk disk = new(folder, Budget);
            long[] state = [.. Enumerable.Range(0, 5000).Select(i => (long)i * 31)];
            string hash = StateLedger.HashOf(state);
            disk.StoreState(hash, state);
            string path = Directory.GetFiles(folder, "*.ckp", SearchOption.AllDirectories).Single();
            Assert.True(disk.TryLoadState(hash, out long[] back));
            Assert.Equal(state, back);

            byte[] good = File.ReadAllBytes(path);
            void Expect(string what, byte[] bytes)
            {
                File.WriteAllBytes(path, bytes);
                Assert.False(disk.TryLoadState(hash, out _), what);
                Assert.False(File.Exists(path), what + ": the file is removed");
            }

            Expect("empty", []);
            Expect("truncated", good[..(good.Length - 1)]);
            Expect("too short for a header", good[..20]);
            byte[] magic = [.. good];
            magic[0] ^= 1;
            Expect("another magic", magic);
            byte[] size = [.. good];
            BinaryPrimitives.WriteInt64LittleEndian(size.AsSpan(16), long.MaxValue / 2);   // a huge raw size must not be allocated
            SHA256.HashData(size.AsSpan(0, size.Length - 32), size.AsSpan(size.Length - 32));
            Expect("a raw size over the bound", size);
            byte[] raw = [.. good];
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(16), 8 * 4999L);   // a good checksum, a size that the packed bytes do not make
            SHA256.HashData(raw.AsSpan(0, raw.Length - 32), raw.AsSpan(raw.Length - 32));
            Expect("a raw size that the packed bytes do not fill", raw);

            // a good file under the name of another state: the hash of what it holds is not the name
            long[] other = [.. state.Select(v => v + 1)];
            string otherHash = StateLedger.HashOf(other);
            File.WriteAllBytes(path, CheckpointDisk.EncodeState(other));
            Assert.False(disk.TryLoadState(hash, out _));
            Assert.NotEqual(hash, otherHash);
            Assert.True(disk.Stats().Corrupt >= 6);

            // a name that is not a hash never reaches the file system
            Assert.False(disk.TryLoadState("../../../etc/passwd", out _));
            Assert.False(disk.TryLoadState(hash + "\n", out _));
            Assert.False(disk.TryLoadState(hash.ToLowerInvariant(), out _));
            int before = Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Length;
            disk.StoreState("../../x", state);
            disk.StoreState(hash + "\n", state);
            Assert.Equal(before, Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Length);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// A song that is closed and opened again at once: the Studio closes a session beside the new one, and here the last write of the closing one hangs. Every eighth bar was written when
    /// it was made, so the second open goes on from there: it makes the bars after the last of them again, never the song, and what the first one wrote late is found by the next.
    /// </summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_second_open_while_the_first_still_writes_makes_only_the_bars_after_the_last_checkpoint_again()
    {
        using Made m = await MakeAsync(Song(), record: false);
        (long a, long b) = FarSeek();
        CheckpointDisk closing = m.Disk();
        Planner first = m.Planner(closing);
        Assert.Equal(0, P.Differ(first.Range("master", a, b), m.Want, a, b));
        int blocks = first.AdvancedBars.Select(x => x.Block).Distinct().Count();

        using ManualResetEventSlim writes = new(), goOn = new();
        closing.BeforeGroupWrite = _ =>
        {
            writes.Set();
            goOn.Wait(TimeSpan.FromMinutes(2));
        };
        Task close = Task.Run(closing.Flush);
        Planner second;
        try
        {
            Assert.True(writes.Wait(TimeSpan.FromMinutes(1)), "nothing was left to write at the close: this test says nothing");
            second = m.Planner(m.Disk());
            Assert.Equal(0, P.Differ(second.Range("master", a, b), m.Want, a, b));
        }
        finally
        {
            goOn.Set();
        }

        await close;
        Planner third = m.Planner(m.Disk());
        Assert.Equal(0, P.Differ(third.Range("master", a, b), m.Want, a, b));
        output.WriteLine($"{blocks} blocks; bars made: first {first.AdvancedBars.Count}, second while the first writes {second.AdvancedBars.Count} "
            + $"(from bar {second.AdvancedBars.Select(x => x.Bar).DefaultIfEmpty(-1).Min()}, {second.DiskTransitions} transitions from disk), third {third.AdvancedBars.Count}");
        Assert.True(blocks >= 4);
        Assert.InRange(second.AdvancedBars.Count, 1, blocks * 7);   // the bars between two checkpoints, which are 8 bars apart
        Assert.All(second.AdvancedBars, x => Assert.True(x.Bar >= 15, $"{x.Block} was made again from bar {x.Bar}"));
        Assert.True(second.DiskTransitions >= 15 * blocks, "the bars before it came from the store");
        Assert.Empty(third.AdvancedBars);
    }

    // two lanes of a walk flush the same block at once: the one that took its records first must not write last over the newer records (they were lost for good:
    // the group no longer counted as dirty). The first writer waits in the hook until the second has written; with one write per group at a time the second
    // cannot, so the wait ends at its limit and the second writes after it
    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_flushes_of_one_block_at_once_keep_every_transition()
    {
        string folder = Directory.CreateTempSubdirectory("ample-ckpt-").FullName;
        try
        {
            string scope = new('A', 32), fingerprint = new('B', 32);
            CheckpointDisk disk = new(folder, Budget);
            using ManualResetEventSlim secondDone = new();
            int calls = 0;
            disk.BeforeGroupWrite = _ =>
            {
                if (Interlocked.Increment(ref calls) == 1) secondDone.Wait(TimeSpan.FromSeconds(1));
            };
            disk.RecordTransition(scope, fingerprint, "t1", new string('C', 32));
            Thread first = new(() => disk.Flush(scope, fingerprint));
            first.Start();
            SpinWait.SpinUntil(() => Volatile.Read(ref calls) == 1);
            disk.RecordTransition(scope, fingerprint, "t2", new string('D', 32));
            Thread second = new(() =>
            {
                disk.Flush(scope, fingerprint);
                secondDone.Set();
            });
            second.Start();
            first.Join();
            second.Join();
            disk.Flush();
            CheckpointDisk reader = new(folder, Budget);
            Assert.Equal(new string('C', 32), reader.TryTransition(scope, fingerprint, "t1"));
            Assert.Equal(new string('D', 32), reader.TryTransition(scope, fingerprint, "t2"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_transition_file_that_is_damaged_gives_nothing_and_the_disk_stays_in_its_budget()
    {
        string folder = Directory.CreateTempSubdirectory("ample-ckpt-").FullName;
        try
        {
            string scope = new('A', 32), fingerprint = new('B', 32);
            CheckpointDisk disk = new(folder, Budget);
            disk.RecordTransition(scope, fingerprint, "t1", new string('C', 32));
            disk.RecordTransition(scope, fingerprint, "t2", new string('D', 32));
            disk.Flush();
            Assert.Equal(new string('C', 32), new CheckpointDisk(folder, Budget).TryTransition(scope, fingerprint, "t1"));
            Assert.Null(new CheckpointDisk(folder, Budget).TryTransition(new string('E', 32), fingerprint, "t1"));   // another scope finds nothing
            string path = Directory.GetFiles(folder, "*.trn", SearchOption.AllDirectories).Single();
            byte[] good = File.ReadAllBytes(path);
            good[20] ^= 1;
            File.WriteAllBytes(path, good);
            CheckpointDisk reader = new(folder, Budget);
            Assert.Null(reader.TryTransition(scope, fingerprint, "t1"));
            Assert.Equal(1, reader.Stats().Corrupt);
            Assert.Null(reader.TryTransition(scope, "not a hash", "t1"));

            // the budget: the least recently used files go first
            string small = Directory.CreateTempSubdirectory("ample-ckpt-small-").FullName;
            try
            {
                CheckpointDisk tight = new(small, 60_000);
                for (int i = 0; i < 20; i++)
                {
                    long[] state = [.. Enumerable.Range(0, 2000).Select(k => (long)RandomNumberGenerator.GetInt32(int.MaxValue) * (i + 1))];
                    tight.StoreState(StateLedger.HashOf(state), state);
                }

                Assert.True(tight.BytesOnDisk() <= 60_000, $"{tight.BytesOnDisk()} bytes");
                Assert.True(tight.Stats().Evicted > 0);
            }
            finally
            {
                Directory.Delete(small, true);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // every transition file stays whole (the checksum is right) but names other states than the bars make: only the ledger's hash check can see it;
    // the record of the state at bar 0 ("init") is the one a lie is told about when initOnly is set, the one left alone when it is not
    private static void Lie(Made m, bool initOnly)
    {
        string initKey = Convert.ToHexString(SHA256.HashData("init"u8))[..32];
        string[] files = Directory.GetFiles(m.Folder, "*.trn", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            byte[] bytes = File.ReadAllBytes(file);
            int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
            for (int i = 0; i < count; i++)
            {
                bool isInit = Convert.ToHexString(bytes.AsSpan(16 + (32 * i), 16)) == initKey[..32];
                if (isInit == initOnly) RandomNumberGenerator.GetBytes(16).CopyTo(bytes, 16 + (32 * i) + 16);
            }

            SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));
            File.WriteAllBytes(file, bytes);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public async Task A_transition_file_that_lies_is_purged_and_the_chain_is_made_again(bool initOnly)
    {
        using Made m = await MakeAsync(Song(), record: true);
        Lie(m, initOnly);
        (long a, long b) = FarSeek();
        Planner seek = m.Planner(m.Disk());
        int differ = P.Differ(seek.Range("master", a, b), m.Want, a, b);   // no exception: the lie is found, purged, and the bars are made
        output.WriteLine($"lying {(initOnly ? "start states" : "transitions")}: {differ} differ, {seek.ChainRepairs} chains made again, {seek.DiskTransitions} transitions used from disk");
        Assert.Equal(0, differ);
        Assert.True(seek.ChainRepairs >= 1);

        // what was made again was written back: a later planner finds a true chain and repairs nothing
        Planner healed = m.Planner(m.Disk());
        Assert.Equal(0, P.Differ(healed.Range("master", a, b), m.Want, a, b));
        Assert.Equal(0, healed.ChainRepairs);
        // it reads the repair back from disk: as transitions, or as a state kept near the seek (which one depends on what the repair flushed first)
        Assert.True(healed.DiskTransitions + healed.DiskStates > 0, $"{healed.DiskTransitions} transitions and {healed.DiskStates} states from disk");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Another_scope_finds_nothing_of_what_a_run_recorded()
    {
        using Made m = await MakeAsync(Song(), record: true);
        (long a, long b) = FarSeek();
        Planner other = m.Planner(m.Disk(), null, salt: "another engine");
        Assert.Equal(0, P.Differ(other.Range("master", a, b), m.Want, a, b));
        Assert.Equal(0, other.DiskStates);
        Assert.Equal(0, other.DiskTransitions);
        Assert.True(other.AdvancedBars.Count > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Build_makes_the_same_takes_with_the_recording_on_and_off()
    {
        using Made off = await MakeAsync(Song(), record: false);
        using Made on = await MakeAsync(Song(), record: true);
        Assert.Null(off.Report.Checkpoints);
        Assert.True(on.Report.Checkpoints is { Recorded: true });
        Assert.Empty(StateFiles(off));
        Assert.NotEmpty(StateFiles(on));
        Assert.Equal(off.Report.Blocks.Count, on.Report.Blocks.Count);
        foreach (BlockResult block in off.Report.Blocks)
        {
            BlockResult twin = on.Report.Blocks.Single(b => b.Block == block.Block);
            Assert.Equal(block.Status, twin.Status);
            string[] x = [.. off.Rig.Bank.GetTake(block.TakeId!).Data.Select(d => d.Role + ":" + d.DataId).Order(StringComparer.Ordinal)];
            string[] y = [.. on.Rig.Bank.GetTake(twin.TakeId!).Data.Select(d => d.Role + ":" + d.DataId).Order(StringComparer.Ordinal)];
            Assert.Equal(x, y);   // the data id is the hash of the bytes: the same id is the same file
        }

        Assert.Equal(off.Rig.MasterSha(off.Report), on.Rig.MasterSha(on.Report));
        output.WriteLine($"{off.Report.Blocks.Count} blocks, every take has the same data ids; master sha {off.Rig.MasterSha(off.Report)[..16]}");
    }
}
