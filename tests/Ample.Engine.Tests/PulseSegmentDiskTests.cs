using Ample.Audio.IO;
using Ample.Audio.Random;
using Ample.Engine.Engine;
using Ample.Storage.Takes;
using Ample.Testing;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 4 step 3 of plan/pulse/segments-on-demand.md (20.2a): exact segments persist as one take-bank blob each. A new store over the same bank finds them again, identical bars share
/// one blob, a damaged or missing blob is made again and never served, the disk budget evicts the least recently used, and the take bank's own clean-ups leave the blobs alone.
/// </summary>
public sealed class PulseSegmentDiskTests(ITestOutputHelper output)
{
    private const long Bar = 30_000;   // 120 KB stereo: above the packing threshold of the bank, so the packed path is the one that is tested
    private const int Rate = 44100;

    private static short[][] Noise(long frames, int seed)
    {
        short[][] x = [new short[frames], new short[frames]];
        uint s = (uint)(seed * 2654435761u) | 1;
        for (long i = 0; i < frames; i++)
        {
            for (int c = 0; c < 2; c++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                x[c][i] = (short)(s >> 16);
            }
        }

        return x;
    }

    private static Takebank Reopen(EngineRig rig) => Takebank.Open(new PhysicalFileSystem(), new FakeClock(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)), rig.ProjectRoot);

    private static (SegmentStore Store, TakebankSegmentDisk Disk) Tier(Takebank bank, long diskBudget = 1L << 30, int rate = Rate)
    {
        TakebankSegmentDisk disk = new(bank, rate, diskBudget);
        return (new SegmentStore(1L << 30, Bar, 8, SegmentEviction.LeastRecentlyUsed, disk), disk);
    }

    private static string BlobPath(EngineRig rig, string dataId)
    {
        string hex = dataId["sha256:".Length..];
        return Path.Combine(rig.ProjectRoot, ".ample", "data", hex[..2], hex);
    }

    private static SegmentMade Make(short[][] samples, ref int calls)
    {
        calls++;
        return new SegmentMade(samples, samples[0].LongLength, true);
    }

    private static void AssertSame(short[][] expected, short[][] got)
    {
        Assert.Equal(expected.Length, got.Length);
        for (int c = 0; c < expected.Length; c++) Assert.True(expected[c].AsSpan().SequenceEqual(got[c]), "channel " + c + " differs");
    }

    [WindowsFact("an exclusive open blocks other readers on Windows only")]
    public async Task A_read_that_fails_for_now_keeps_the_segment_and_its_file()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 7);
        (_, TakebankSegmentDisk disk) = Tier(rig.Bank);
        disk.Store("k", 0, Bar, audio);
        string path = BlobPath(rig, rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("k"), 0, Bar)!.DataId);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(disk.TryLoad("k", 0, Bar, out _));
        }

        Assert.True(File.Exists(path));
        Assert.True(disk.TryLoad("k", 0, Bar, out short[][] got));
        AssertSame(audio, got);
        Assert.Equal(0, disk.Stats().Corrupt);
    }

    // the key covers every Ample assembly the engine reaches, also the ones the twins call into (review of #2715)
    [Fact]
    public void The_segment_build_covers_the_code_the_twins_call_into()
    {
        string[] names = [.. EngineBuild.SegmentAssemblies.Select(a => a.GetName().Name!)];
        foreach (string needed in (string[])["Ample.Engine", "Ample.Audio", "Ample.Language", "Ample.Math", "Ample.Speech", "Ample.Storage", "Ample.Core.Abstractions"])
        {
            Assert.Contains(needed, names);
        }

        Assert.All(names, n => Assert.StartsWith("Ample.", n, StringComparison.Ordinal));
    }

    // a segment kept on disk by another build of the engine is not served: the code that made it may sound different now (#2515 finding)
    [Fact]
    public async Task A_segment_kept_by_another_engine_build_is_not_served()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 3);
        try
        {
            EngineBuild.Override = "build-a";
            (_, TakebankSegmentDisk disk) = Tier(rig.Bank);
            disk.Store("k", 0, Bar, audio);
            Assert.True(disk.TryLoad("k", 0, Bar, out _));
            EngineBuild.Override = "build-b";
            Assert.False(disk.TryLoad("k", 0, Bar, out _));
            Assert.Empty(disk.Ranges("k", 0, Bar));
            EngineBuild.Override = "build-a";
            Assert.True(disk.TryLoad("k", 0, Bar, out short[][] again));
            AssertSame(audio, again);
        }
        finally
        {
            EngineBuild.Override = null;
        }
    }

    [Fact]
    public async Task A_new_store_over_the_same_bank_finds_the_segment_on_disk_and_does_not_make_it()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 1);
        int made = 0;
        (SegmentStore first, _) = Tier(rig.Bank);
        AssertSame(audio, first.GetOrMake("k", 0, Bar, () => { made++; return new SegmentMade(audio, Bar, true); }));
        Assert.Equal(1, made);
        Assert.True(rig.Bank.IsPackedData(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("k"), 0, Bar)!.DataId), "the blob is packed by the bank");

        (SegmentStore second, TakebankSegmentDisk disk) = Tier(Reopen(rig));   // a restart: nothing in memory, the index is in the bank
        short[][] got = second.GetOrMake("k", 0, Bar, () => { made++; return new SegmentMade(Noise(Bar, 99), Bar, true); });
        Assert.Equal(1, made);
        AssertSame(audio, got);
        SegmentDiskStats d = disk.Stats();
        Assert.Equal(1, d.Hits);
        Assert.Equal(0, d.Corrupt);
        Assert.Equal(1, second.Stats().Segments);   // it was published to memory: the next read is a memory hit
        second.GetOrMake("k", 0, Bar, () => { made++; return new SegmentMade(audio, Bar, true); });
        Assert.Equal(1, disk.Stats().Hits);
    }

    [Fact]
    public async Task Identical_bars_under_different_keys_are_one_blob_and_counted_once()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 2);
        (SegmentStore store, TakebankSegmentDisk disk) = Tier(rig.Bank);
        int calls = 0;
        store.GetOrMake("a", 0, Bar, () => Make(audio, ref calls));
        store.GetOrMake("b", Bar, 2 * Bar, () => Make(audio, ref calls));
        SegmentDiskStats d = disk.Stats();
        Assert.Equal(2, d.Segments);
        Assert.Equal(2, d.Writes);
        Assert.Equal(1, d.Dedups);
        Assert.Equal(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("a"), 0, Bar)!.DataId, rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("b"), Bar, 2 * Bar)!.DataId);
        Assert.Equal(d.BytesWritten, d.BytesOnDisk);
        Assert.Single(Directory.GetFiles(Path.Combine(rig.ProjectRoot, ".ample", "data"), "*", SearchOption.AllDirectories));
    }

    public enum Damage
    {
        FlippedByte,
        Truncated,
        Deleted,
        AnotherValidSegment,
    }

    [Theory]
    [InlineData(Damage.FlippedByte)]
    [InlineData(Damage.Truncated)]
    [InlineData(Damage.Deleted)]
    [InlineData(Damage.AnotherValidSegment)]
    public async Task A_damaged_or_missing_blob_is_made_again_and_never_served(Damage damage)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 3), other = Noise(Bar, 4);
        int made = 0;
        (SegmentStore first, _) = Tier(rig.Bank);
        first.GetOrMake("k", 0, Bar, () => Make(audio, ref made));
        first.GetOrMake("other", 0, Bar, () => Make(other, ref made));
        string id = rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("k"), 0, Bar)!.DataId;
        string path = BlobPath(rig, id);
        switch (damage)
        {
            case Damage.FlippedByte:
                byte[] bytes = File.ReadAllBytes(path);
                bytes[bytes.Length / 2] ^= 0x55;
                File.WriteAllBytes(path, bytes);
                break;
            case Damage.Truncated:
                File.WriteAllBytes(path, File.ReadAllBytes(path)[..1000]);
                break;
            case Damage.Deleted:
                File.Delete(path);
                break;
            case Damage.AnotherValidSegment:
                File.Copy(BlobPath(rig, rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("other"), 0, Bar)!.DataId), path, overwrite: true);
                break;
        }

        (SegmentStore second, TakebankSegmentDisk disk) = Tier(Reopen(rig));
        short[][] got = second.GetOrMake("k", 0, Bar, () => Make(audio, ref made));
        AssertSame(audio, got);
        Assert.Equal(3, made);
        Assert.Equal(1, disk.Stats().Corrupt);
        Assert.Equal(0, disk.Stats().Hits);

        // the repair wrote a good blob: a third store reads it from disk
        (SegmentStore third, TakebankSegmentDisk disk3) = Tier(Reopen(rig));
        AssertSame(audio, third.GetOrMake("k", 0, Bar, () => Make(Noise(Bar, 77), ref made)));
        Assert.Equal(3, made);
        Assert.Equal(1, disk3.Stats().Hits);
    }

    [Fact]
    public async Task A_blob_written_at_another_rate_is_not_served()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[][] audio = Noise(Bar, 5);
        int made = 0;
        Tier(rig.Bank, rate: 48000).Store.GetOrMake("k", 0, Bar, () => Make(audio, ref made));
        (SegmentStore second, TakebankSegmentDisk disk) = Tier(Reopen(rig));
        AssertSame(audio, second.GetOrMake("k", 0, Bar, () => Make(audio, ref made)));
        Assert.Equal(2, made);
        Assert.Equal(1, disk.Stats().Corrupt);
    }

    [Fact]
    public async Task The_disk_budget_evicts_the_least_recently_used_segment_and_frees_its_file()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        int made = 0;
        (SegmentStore probe, TakebankSegmentDisk probeDisk) = Tier(rig.Bank);
        probe.GetOrMake("probe", 0, Bar, () => Make(Noise(Bar, 100), ref made));
        long one = probeDisk.Stats().BytesOnDisk;
        probe.Invalidate("probe");
        Assert.Equal(0, probeDisk.Stats().BytesOnDisk);

        long budget = (long)(one * 2.5);
        (SegmentStore store, TakebankSegmentDisk disk) = Tier(rig.Bank, budget);
        store.GetOrMake("a", 0, Bar, () => Make(Noise(Bar, 1), ref made));
        store.GetOrMake("b", 0, Bar, () => Make(Noise(Bar, 2), ref made));
        (SegmentStore fresh, _) = Tier(rig.Bank, budget);   // empty memory, same bank object: its notes of use are the ones the trim reads
        fresh.GetOrMake("a", 0, Bar, () => Make(Noise(Bar, 1), ref made));   // reads a from disk: a is now newer than b
        store.GetOrMake("c", 0, Bar, () => Make(Noise(Bar, 3), ref made));
        SegmentDiskStats d = disk.Stats();
        Assert.True(d.BytesOnDisk <= budget, $"{d.BytesOnDisk} over {budget}");
        Assert.Equal(2, d.Segments);
        Assert.Equal(1, d.Evictions);
        Assert.True(d.BytesEvicted >= one * 0.9);
        Assert.Null(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("b"), 0, Bar));
        Assert.NotNull(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("a"), 0, Bar));
        Assert.NotNull(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("c"), 0, Bar));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(rig.ProjectRoot, ".ample", "data"), "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task A_segment_bigger_than_the_whole_disk_budget_stays_in_memory_only()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        int made = 0;
        (SegmentStore store, TakebankSegmentDisk disk) = Tier(rig.Bank, 1000);
        AssertSame(Noise(Bar, 6), store.GetOrMake("k", 0, Bar, () => Make(Noise(Bar, 6), ref made)));
        Assert.Equal(1, disk.Stats().TooLarge);
        Assert.Equal(0, disk.Stats().Segments);
    }

    [Fact]
    public async Task The_take_bank_cleanups_leave_a_blob_that_a_segment_owns()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        int made = 0;
        short[][] audio = Noise(Bar, 7);
        (SegmentStore store, _) = Tier(rig.Bank);
        store.GetOrMake("k", 0, Bar, () => Make(audio, ref made));
        string id = rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("k"), 0, Bar)!.DataId;

        Assert.DoesNotContain(rig.Bank.FindOrphans(), o => o.DataId == id);
        Assert.Equal(0, rig.Bank.QuarantineOrphans());
        rig.Bank.RemoveData(id);
        rig.Bank.RemoveDataOfDroppedTakes(id, null);
        Assert.True(rig.Bank.DataExists(id));

        // the same content is also the data of a take that is then dropped: the segment still owns it
        byte[] wav = TakebankSegmentDisk.Encode(audio, Rate);
        TakeRecord take = await (await rig.Bank.BeginAsync(Plan())).CommitAsync([("audio", new MemoryStream(wav))]);
        Assert.Equal(id, take.Data[0].DataId);
        rig.Bank.Tombstone(take.TakeId, "test");
        rig.Bank.RemoveDataOfDroppedTakes(id, null);
        Assert.True(rig.Bank.DataExists(id));
        (SegmentStore second, TakebankSegmentDisk disk) = Tier(Reopen(rig));
        AssertSame(audio, second.GetOrMake("k", 0, Bar, () => Make(Noise(Bar, 8), ref made)));
        Assert.Equal(1, made);
        Assert.Equal(1, disk.Stats().Hits);
    }

    [Fact]
    public async Task Invalidating_a_key_frees_its_segments_on_disk_but_not_a_blob_another_segment_uses()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        int made = 0;
        short[][] shared = Noise(Bar, 9);
        (SegmentStore store, TakebankSegmentDisk disk) = Tier(rig.Bank);
        store.GetOrMake("a", 0, Bar, () => Make(shared, ref made));
        store.GetOrMake("b", 0, Bar, () => Make(shared, ref made));
        store.GetOrMake("a", Bar, 2 * Bar, () => Make(Noise(Bar, 10), ref made));
        store.Invalidate("a");
        Assert.Equal(1, disk.Stats().Segments);
        Assert.True(rig.Bank.DataExists(rig.Bank.FindSegment(TakebankSegmentDisk.BankKey("b"), 0, Bar)!.DataId));
        Assert.Single(Directory.GetFiles(Path.Combine(rig.ProjectRoot, ".ample", "data"), "*", SearchOption.AllDirectories));
        Assert.Equal(disk.Stats().BytesOnDisk, rig.Bank.RecountSegmentBytes());
    }

    [Fact]
    public async Task A_store_without_a_disk_tier_behaves_as_before()
    {
        SegmentStore store = new(1L << 30, Bar);
        int made = 0;
        short[][] audio = Noise(Bar, 11);
        AssertSame(audio, store.GetOrMake("k", 0, Bar, () => Make(audio, ref made)));
        AssertSame(audio, store.GetOrMake("k", 0, Bar, () => Make(audio, ref made)));
        Assert.Equal(1, made);
        Assert.Null(store.Stats().Disk);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Measured_cost_of_a_put_and_of_a_verified_read_of_one_two_second_bar()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        const long frames = 88_200;   // one 2 s bar at 44.1 kHz: 352,844 bytes as a WAV, the size of the probe of plan 20.2a
        List<double> put = [], get = [];
        TakebankSegmentDisk disk = new(rig.Bank, Rate, 1L << 30);
        short[][] last = [];
        for (int i = 0; i < 12; i++)
        {
            short[][] x = [new short[frames], new short[frames]];
            for (long f = 0; f < frames; f++)
            {
                double v = (Math.Sin(f * 0.031 * (i + 1)) * 9000) + (Math.Sin(f * 0.0071) * 6000) + ((((f * 2654435761L) >> 7) & 255) - 128);
                x[0][f] = (short)v;
                x[1][f] = (short)(v * 0.8);
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            disk.Store("k" + i, 0, frames, x);
            put.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            last = x;
        }

        for (int i = 0; i < 12; i++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Assert.True(disk.TryLoad("k" + i, 0, frames, out short[][] got));
            get.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            if (i == 11) AssertSame(last, got);
        }

        SegmentDiskStats d = disk.Stats();
        output.WriteLine($"put (new blob, pack, index, trim) p50 {put.Order().ElementAt(6):0.0} ms, max {put.Max():0.0} ms; "
            + $"get+decode+sha256+wav p50 {get.Order().ElementAt(6):0.00} ms, max {get.Max():0.00} ms; "
            + $"{d.Segments} segments, {d.BytesOnDisk / 1024.0 / d.Segments:0.0} KiB on disk each against {(44 + (frames * 4)) / 1024.0:0.0} KiB logical");
    }

    private static PlanRecord Plan() => new(
        Guid.Parse("01234567-89ab-7cde-8f01-23456789abcd"), "block-1", "voice lead", "sha256:" + new string('a', 64),
        [new PlanInput("data", "sha256:" + new string('b', 64), null)], [new PlanSeed("seed", 42)], RngVersion.Current, "acestep", "0.9", "{}", "{}", "bake", null);
}
