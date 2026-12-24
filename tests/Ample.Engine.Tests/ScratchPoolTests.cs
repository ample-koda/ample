using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The scratch pool of the engine: its rules, and that the effects that use it write the same bytes with a pool full of old numbers as without any pool.</summary>
[Collection("Scratch pool (one static pool)")]
public sealed class ScratchPoolTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-pool-").FullName;

    public void Dispose()
    {
        ScratchPool.BudgetBytes = 512L * 1024 * 1024;
        ScratchPool.Clear();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, true); }
        catch (IOException) { /* a locked file on Windows must not fail the run */ }
    }

    [Fact]
    public void A_rented_array_is_at_least_as_long_as_asked_and_comes_back_for_the_next_renter()
    {
        ScratchPool.Clear();
        int[] first = ScratchPool.Rent<int>(100_000);
        Assert.True(first.Length >= 100_000);
        ScratchPool.Return(first);
        Assert.Same(first, ScratchPool.Rent<int>(99_000));   // nearly the same length shares the array
        Assert.NotSame(first, ScratchPool.Rent<int>(99_000));
    }

    [Fact]
    public void A_cleared_rent_is_all_zeros_and_an_ordinary_rent_may_hold_old_numbers()
    {
        ScratchPool.Clear();
        long[] dirty = ScratchPool.Rent<long>(1000);
        Array.Fill(dirty, 7L);
        ScratchPool.Return(dirty);
        long[] again = ScratchPool.Rent<long>(1000);
        Assert.Equal(7L, again[0]);   // not cleared: the caller writes before it reads
        ScratchPool.Return(again);
        long[] clean = ScratchPool.Rent<long>(1000, clear: true);
        Assert.All(clean.Take(1000), v => Assert.Equal(0L, v));
    }

    [Fact]
    public void The_budget_is_kept_and_what_did_not_fit_is_counted_once()
    {
        ScratchPool.Clear();
        ScratchPool.TakeOverflowBytes();
        ScratchPool.BudgetBytes = 1_000_000;
        int[] small = ScratchPool.Rent<int>(100_000);   // 400 KB (rounded to a 64 K step: 524 KB)
        int[] big = ScratchPool.Rent<int>(200_000);
        ScratchPool.Return(small);
        ScratchPool.Return(big);   // together over the budget: the second goes to the collector
        Assert.True(ScratchPool.RetainedBytes <= 1_000_000);
        long over = ScratchPool.TakeOverflowBytes();
        Assert.True(over > 0, "the build is told that the pool was too small");
        Assert.Equal(0, ScratchPool.TakeOverflowBytes());   // it is said once, then counting starts again
    }

    [Fact]
    public void A_pool_of_zero_bytes_keeps_nothing_and_still_serves()
    {
        ScratchPool.Clear();
        ScratchPool.BudgetBytes = 0;
        int[] one = ScratchPool.Rent<int>(5000);
        ScratchPool.Return(one);
        Assert.Equal(0, ScratchPool.RetainedBytes);
        Assert.NotSame(one, ScratchPool.Rent<int>(5000));
    }

    [Fact]
    public void Lengths_round_up_to_steps_and_small_ones_to_powers_of_two()
    {
        Assert.Equal(16, ScratchPool.SizeFor(1));
        Assert.Equal(1024, ScratchPool.SizeFor(1000));
        Assert.Equal(65536, ScratchPool.SizeFor(65536));
        Assert.Equal(131072, ScratchPool.SizeFor(65537));
    }

    // an effect rendered twice: with no pool at all, and with a pool whose arrays are full of old numbers; the bytes must be the same
    private async Task<short[]> RunAsync(string effect, string body, bool pooled)
    {
        ScratchPool.Clear();
        ScratchPool.BudgetBytes = pooled ? 512L * 1024 * 1024 : 0;
        if (pooled)
        {
            foreach (int length in Enumerable.Range(1, 16).Select(k => k * 65_536).Concat([1 << 10, 1 << 12, 1 << 14]))   // every size the pool serves for these songs: a rent finds an array full of old numbers
            {
                int[] ints = ScratchPool.Rent<int>(length);
                long[] longs = ScratchPool.Rent<long>(length);
                Array.Fill(ints, 123_456);
                Array.Fill(longs, -987_654_321L);
                ScratchPool.Return(ints);
                ScratchPool.Return(longs);
            }
        }

        string root = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "fx");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        BuildEngine engine = new(bank, EngineRig.Spec, p.Manifest.Id, root);
        string song = $"composition \"s\" {{ ample 1  tempo 120  master-seed 1 }}\nmidi-clip c {{\n  chords Am\n  bars 2\n}}\npiano pn pinned@2.0 at 1 for 2 {{\n  from c.notes -> notes\n}}\n{effect} fx at 1 for 2 {{\n  from pn.audio -> audio\n{body}}}\n";
        BuildReport report = await engine.BuildAsync(Parser.Parse(song, EngineRig.Spec));
        BlockResult result = report.Blocks.Single(b => b.Block == "fx");
        Assert.True(result.Status is "rendered" or "cached", result.Message);
        await using Stream data = bank.OpenData(bank.GetTake(result.TakeId!).Data[0].DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        return Wav.Decode(ms.ToArray()).Samples;
    }

    [Theory]
    [InlineData("reverb", "  size 60\n  decay 70\n  mix 40\n")]
    [InlineData("limiter", "  ceiling -6\n  lookahead 8\n")]
    [InlineData("delay", "  time 120\n  feedback 50\n  mix 40\n")]
    [InlineData("distortion", "  drive 18\n  tone 4000\n  mix 80\n")]
    [InlineData("eq", "  low 4\n  mid -3\n  high 5\n")]
    public async Task An_effect_gives_the_same_samples_with_a_pool_full_of_old_numbers_as_with_no_pool(string effect, string body)
    {
        short[] without = await RunAsync(effect, body, pooled: false);
        short[] with = await RunAsync(effect, body, pooled: true);
        Assert.Equal(without.Length, with.Length);
        Assert.True(without.AsSpan().SequenceEqual(with), effect + " differs with the pool");
        Assert.Contains(without, v => v != 0);   // the effect made sound (the comparison is not of silence)
    }

    // a whole song through a synth (mono, then panned: the stereo path) and a mixer or a bus; the take of one block, with and without the pool
    private async Task<short[]> RunSongAsync(string song, string block, bool pooled)
    {
        ScratchPool.Clear();
        ScratchPool.BudgetBytes = pooled ? 512L * 1024 * 1024 : 0;
        if (pooled)
        {
            foreach (int length in Enumerable.Range(1, 16).Select(k => k * 65_536).Concat([1 << 10, 1 << 12, 1 << 14]))
            {
                int[] ints = ScratchPool.Rent<int>(length);
                long[] longs = ScratchPool.Rent<long>(length);
                Array.Fill(ints, 123_456);
                Array.Fill(longs, -987_654_321L);
                ScratchPool.Return(ints);
                ScratchPool.Return(longs);
            }
        }

        string root = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "fx");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        BuildEngine engine = new(bank, EngineRig.Spec, p.Manifest.Id, root);
        BuildReport report = await engine.BuildAsync(Parser.Parse(song, EngineRig.Spec));
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.Status is "rendered" or "cached", result.Message);
        await using Stream data = bank.OpenData(bank.GetTake(result.TakeId!).Data[0].DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        byte[] bytes = ms.ToArray();
        return ChannelAudio.IsStereo(bytes) ? [.. StereoWav.Decode(bytes).Item1.Left, .. StereoWav.Decode(bytes).Item1.Right] : Wav.Decode(bytes).Samples;
    }

    [Theory]
    [InlineData("synth", "mixer", "")]
    [InlineData("synth", "mixer", "  pan l r\n")]
    [InlineData("synth", "bus", "  gain -6\n")]
    public async Task A_synth_and_a_mixer_or_bus_give_the_same_samples_with_a_pool_full_of_old_numbers_as_with_no_pool(string source, string sum, string mixerBody)
    {
        string song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n"
            + "midi-clip c {\n  notes 1:0:1:60:100 1:1:2:64:90 2:0:2:67:110\n  bars 2\n}\n"
            + $"{source} s1 at 1 for 2 {{\n  from c.notes -> notes\n  wave saw\n  cutoff 3000\n}}\n"
            + $"{source} s2 at 1 for 2 {{\n  from c.notes -> notes\n  wave square\n}}\n"
            + $"{sum} m at 1 for 2 {{\n  from s1.audio -> audio1\n  from s2.audio -> audio2\n{mixerBody}}}\n";
        foreach (string block in new[] { "s1", "m" })
        {
            short[] without = await RunSongAsync(song, block, pooled: false);
            short[] with = await RunSongAsync(song, block, pooled: true);
            Assert.Equal(without.Length, with.Length);
            Assert.True(without.AsSpan().SequenceEqual(with), block + " differs with the pool");
            Assert.Contains(without, v => v != 0);
        }
    }
    [Fact]
    public void A_lower_budget_lets_go_of_what_is_above_it_and_zero_empties_the_pool()
    {
        ScratchPool.BudgetBytes = 512L * 1024 * 1024;
        ScratchPool.Clear();
        int[][] arrays = [.. Enumerable.Range(0, 8).Select(_ => ScratchPool.Rent<int>(65_536))];
        foreach (int[] array in arrays) ScratchPool.Return(array);
        Assert.Equal(8L * 65_536 * 4, ScratchPool.RetainedBytes);
        ScratchPool.BudgetBytes = 3L * 65_536 * 4;
        Assert.True(ScratchPool.RetainedBytes <= 3L * 65_536 * 4);
        ScratchPool.BudgetBytes = 0;
        Assert.Equal(0, ScratchPool.RetainedBytes);
        (long hits, _, _) = ScratchPool.Counters;
        ScratchPool.Rent<int>(65_536);
        Assert.Equal(hits, ScratchPool.Counters.Hits);   // nothing is served from an empty pool
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Clear_while_other_threads_rent_and_return_keeps_the_count_of_held_bytes_right()
    {
        ScratchPool.BudgetBytes = 512L * 1024 * 1024;
        ScratchPool.Clear();
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(2));
        Task[] workers = [.. Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested) ScratchPool.Return(ScratchPool.Rent<long>(4096));
        }))];
        while (!stop.IsCancellationRequested) ScratchPool.Clear();
        await Task.WhenAll(workers);
        ScratchPool.Clear();
        Assert.Equal(0, ScratchPool.RetainedBytes);   // every array taken out was subtracted once: never below zero, nothing left over
    }

    [Fact]
    public void A_length_the_pool_cannot_serve_is_refused()
    {
        Assert.Equal(ScratchPool.MaxLength, ScratchPool.SizeFor(ScratchPool.MaxLength));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScratchPool.SizeFor(ScratchPool.MaxLength + 1));
    }
}
