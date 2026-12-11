using System.Text;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Server.Lite;
using Ample.Storage.Takes;

namespace Ample.Server.Tests;

/// <summary>The shared, short-lived block cache of Remix builds (LiteBuildCache): reuse by exact plan id, expiry, size cap, parallel use, and a cache that is broken is never a build error.</summary>
public sealed class LiteBuildCacheTests : IDisposable
{
    private const string Song = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "midi-clip m at 1 for 1 {\n  notes 1:0:1:60:100 1:1:1:64:100\n}\n\n"
        + "synth s at 1 for 1 {\n  from m.notes -> notes\n}\n\n"
        + "master out {\n  from s.audio -> audio\n}\n";
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-cache-" + Guid.NewGuid().ToString("N"));
    private readonly SpecData spec = Ample.Docs.SpecRoot.At(FindRoot()).LoadSpecData();

    private string Cache => LiteBuildCache.CacheFolder(home);

    public void Dispose()
    {
        try
        {
            Directory.Delete(home, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temp folder that is still open is left to the system
        }
    }

    [Fact]
    public async Task A_second_build_reuses_the_blocks_of_the_first_also_for_another_visitor()
    {
        (LiteBuildResult first, List<string> firstLog) = await Build(Song, "a.amplet");
        Assert.True(first.Ok, string.Join("; ", first.Diagnostics.Select(d => d.Message)));
        Assert.DoesNotContain(firstLog, l => l.EndsWith(": cached.", StringComparison.Ordinal));
        (LiteBuildResult second, List<string> secondLog) = await Build(Song, "b.amplet");
        Assert.True(second.Ok);
        Assert.Contains("s: cached.", secondLog);
        Assert.Contains("m: cached.", secondLog);
    }

    [Fact]
    public async Task The_data_of_every_cached_take_is_on_disk_and_counted_as_it_is()
    {
        await Build(Song, "a.amplet");
        long onDisk = Directory.EnumerateFiles(Path.Combine(Cache, ".ample", "data"), "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
        long counted = await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync();
        Assert.True(onDisk > 0);
        Assert.True(counted >= onDisk * 9 / 10, $"counted {counted}, on disk {onDisk}");
    }

    private static string BigSong(int voices)
    {
        StringBuilder text = new("composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\n");
        for (int i = 0; i < voices; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"midi-clip m{i} at 1 for 1 {{\n  notes 1:0:1:{40 + i}:100\n}}\n\nsynth s{i} at 1 for 1 {{\n  from m{i}.notes -> notes\n}}\n\n");
        }

        text.Append("mixer mix {\n");
        for (int i = 0; i < voices; i++) text.Append(System.Globalization.CultureInfo.InvariantCulture, $"  from s{i}.audio -> audio{i + 1}\n");
        text.Append("}\n\nmaster out {\n  from mix.audio -> audio\n}\n");
        return text.ToString();
    }

    [Fact]
    public async Task A_cancelled_build_keeps_the_finished_blocks_with_their_data()
    {
        string song = BigSong(12);
        using CancellationTokenSource cancel = new();
        int rendered = 0;
        void Told(string text, double fraction)
        {
            if (text.EndsWith(": rendered.", StringComparison.Ordinal) && Interlocked.Increment(ref rendered) == 3) cancel.Cancel();
        }

        // the cancel may come after the last block was queued, so a build that still ends is fine too: either way what finished is kept
        try
        {
            await LiteBuilder.BuildAsync(spec, home, "a.amplet",
            [new LiteFile("a.amplet", Encoding.UTF8.GetBytes(song))], LiteLimits.Default, new LiteOutputs(), cancel.Token, Told, null, Cache);
        }
        catch (OperationCanceledException)
        {
            // the stop that was asked for
        }

        long counted = await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync();
        long onDisk = Directory.EnumerateFiles(Path.Combine(Cache, ".ample", "data"), "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
        Assert.True(counted > 0, "nothing was kept");
        Assert.True(onDisk > 0 && counted >= onDisk * 9 / 10, $"counted {counted}, on disk {onDisk}");
        (LiteBuildResult second, List<string> log) = await Build(song, "b.amplet");
        Assert.True(second.Ok, string.Join("; ", second.Diagnostics.Select(d => d.Message)));
        // every block that was told as rendered before the stop is in the bank and so in the cache; how many more the stop let finish depends on timing, so no fixed count
        int kept = Volatile.Read(ref rendered);
        Assert.True(kept >= 3, $"the stop came after {kept} blocks");
        Assert.True(log.Count(l => l.EndsWith(": cached.", StringComparison.Ordinal)) >= kept, string.Join(" / ", log));
    }

    [Fact]
    public async Task Other_inputs_do_not_hit()
    {
        await Build(Song, "a.amplet");
        (_, List<string> log) = await Build(Song.Replace("1:0:1:60:100", "1:0:1:62:100", StringComparison.Ordinal), "a.amplet");
        Assert.DoesNotContain("m: cached.", log);
    }

    [Fact]
    public async Task A_build_without_a_cache_folder_is_unchanged()
    {
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "a.amplet", [new LiteFile("a.amplet", Encoding.UTF8.GetBytes(Song))], LiteLimits.Default,
            new LiteOutputs(), CancellationToken.None);
        Assert.True(result.Ok);
        Assert.False(Directory.Exists(LiteBuildCache.Root(home)));
    }

    [Fact]
    public async Task Entries_expire_fifteen_minutes_after_their_last_use()
    {
        await Build(Song, "a.amplet");
        Assert.NotNull(await new LiteBuildCache(Cache, LiteLimits.Default, () => DateTime.UtcNow.AddMinutes(14)).OpenForReadAsync());
        LiteBuildCache late = new(Cache, LiteLimits.Default, () => DateTime.UtcNow.AddMinutes(16));
        Assert.Null(await late.OpenForReadAsync());
        Assert.Equal(0, await late.TotalBytesAsync());
        (_, List<string> log) = await Build(Song, "a.amplet");
        Assert.DoesNotContain("s: cached.", log);
        // the same song again: the takes that were evicted and made again must be usable (their take ids are the same as before)
        (_, List<string> third) = await Build(Song, "a.amplet");
        Assert.Contains("s: cached.", third);
    }

    [Fact]
    public async Task The_cache_never_holds_more_than_its_total_and_the_oldest_go_first()
    {
        LiteLimits limits = LiteLimits.Default with { CacheTotalMegabytes = 1 };
        DateTime clock = DateTime.UtcNow;
        LiteBuildCache cache = new(Cache, limits, () => clock);
        List<string> plans = [];
        for (int i = 0; i < 3; i++)
        {
            Takebank single = NewSource(out string folder);
            plans.Add(await Put(single, "take" + i, 400_000));
            Assert.Equal(1, await cache.StoreAsync(single, CancellationToken.None));
            Assert.True(await cache.TotalBytesAsync() <= 1024 * 1024);
            clock = clock.AddMinutes(3);   // older than a build can last, so the older entries may go
        }

        Takebank? read = await cache.OpenForReadAsync();
        Assert.NotNull(read);
        string[] kept = [.. read.ListTakes().Where(t => !t.Tombstoned).Select(t => t.PlanId)];
        Assert.Equal(2, kept.Length);   // three of 400 KB do not fit in 1 MB
        Assert.DoesNotContain(plans[0], kept);
        Assert.Contains(plans[2], kept);
    }

    [Fact]
    public async Task A_take_that_was_evicted_and_made_again_is_found_again()
    {
        DateTime clock = DateTime.UtcNow;
        LiteBuildCache cache = new(Cache, LiteLimits.Default, () => clock);
        Takebank first = NewSource(out _);
        string plan = await PutFixed(first, "x");
        await cache.StoreAsync(first, CancellationToken.None);
        clock = clock.AddMinutes(10);
        Takebank other = NewSource(out _);
        await PutFixed(other, "y");
        await cache.StoreAsync(other, CancellationToken.None);
        clock = clock.AddMinutes(6);
        Assert.NotNull(await cache.OpenForReadAsync());   // x is 16 minutes old and goes, y stays
        Takebank again = NewSource(out _);
        Assert.Equal(plan, await PutFixed(again, "x"));
        Assert.Equal(1, await cache.StoreAsync(again, CancellationToken.None));
        Takebank? read = await cache.OpenForReadAsync();
        Assert.NotNull(read);
        Assert.NotNull(read.FindTakeForPlan(plan));
    }

    [Fact]
    public async Task A_take_that_does_not_fit_is_not_written()
    {
        Takebank bank = NewSource(out _);
        await Put(bank, "big", 2 * 1024 * 1024);
        LiteBuildCache cache = new(Cache, LiteLimits.Default with { CacheTotalMegabytes = 1 });
        Assert.Equal(0, await cache.StoreAsync(bank, CancellationToken.None));
        Assert.Equal(0, await cache.TotalBytesAsync());
    }

    [Fact]
    public async Task Parallel_builds_leave_a_cache_that_still_works()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Build(Song, "p" + i + ".amplet")));
        (LiteBuildResult result, List<string> log) = await Build(Song, "z.amplet");
        Assert.True(result.Ok);
        Assert.Contains("s: cached.", log);
        Assert.True(await new LiteBuildCache(Cache, LiteLimits.Default).TotalBytesAsync() > 0);
    }

    [Fact]
    public async Task A_damaged_or_missing_cache_is_only_a_miss()
    {
        await Build(Song, "a.amplet");
        await File.WriteAllTextAsync(Path.Combine(Cache, "index.json"), "{ not json");
        (LiteBuildResult result, List<string> log) = await Build(Song, "a.amplet");
        Assert.True(result.Ok);
        Assert.DoesNotContain("s: cached.", log);
        File.Delete(Path.Combine(Cache, ".ample", "history.db"));
        (LiteBuildResult again, _) = await Build(Song, "a.amplet");
        Assert.True(again.Ok);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/lite-cache/shared")]
    [InlineData("C:\\x\\shared")]
    public void A_folder_that_is_not_the_cache_is_refused(string path)
    {
        Assert.False(LiteBuildCache.IsCacheFolder(path));
        Assert.Throws<ArgumentException>(() => new LiteBuildCache(path, LiteLimits.Default));
    }

    [Fact]
    public void Only_the_shared_folder_inside_lite_cache_is_a_cache_folder()
    {
        Assert.True(LiteBuildCache.IsCacheFolder(Cache));
        Assert.False(LiteBuildCache.IsCacheFolder(Path.Combine(home, "other", "shared")));
        Assert.False(LiteBuildCache.IsCacheFolder(Path.Combine(home, "lite-cache", "shared2")));
    }

    [Fact]
    public async Task An_index_with_an_id_that_is_not_hex_is_refused_and_the_cache_cleared()
    {
        await Build(Song, "a.amplet");
        await File.WriteAllTextAsync(Path.Combine(Cache, "index.json"), "{\"entries\":[{\"plan\":\"../../x\",\"take\":\"sha256:ab\",\"used\":1,\"bytes\":1}]}");
        Assert.Null(await new LiteBuildCache(Cache, LiteLimits.Default).OpenForReadAsync());
        Assert.False(Directory.Exists(Cache));
    }

    private async Task<(LiteBuildResult Result, List<string> Log)> Build(string song, string name)
    {
        List<string> log = [];
        object gate = new();
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, name, [new LiteFile(name, Encoding.UTF8.GetBytes(song))], LiteLimits.Default, new LiteOutputs(),
            CancellationToken.None, (t, _) => { lock (gate) log.Add(t); }, null, Cache);
        return (result, log);
    }

    private Takebank NewSource(out string folder)
    {
        folder = Path.Combine(home, "src-" + Guid.NewGuid().ToString("N"));
        return Takebank.Open(new PhysicalFileSystem(), new SystemClock(), folder);
    }

    private static async Task<string> Put(Takebank bank, string name, int bytes)
    {
        PlanRecord plan = new(Guid.NewGuid(), "block:" + name, name, "src", [], [], 1, "test", "1", "{}", "{\"n\":\"" + name + Guid.NewGuid().ToString("N") + "\"}", "bake", null);
        TakeTicket ticket = await bank.BeginAsync(plan);
        byte[] data = new byte[bytes];
        new Random(name.GetHashCode(StringComparison.Ordinal)).NextBytes(data);
        TakeRecord take = await ticket.CommitAsync([("audio", new MemoryStream(data))]);
        return take.PlanId;
    }

    private static async Task<string> PutFixed(Takebank bank, string name)
    {
        PlanRecord plan = new(LiteBuildCache.CachedProjectId, "block:" + name, name, "src", [], [], 1, "test", "1", "{}", "{}", "bake", null);
        TakeTicket ticket = await bank.BeginAsync(plan);
        byte[] data = new byte[50_000];
        new Random(name.GetHashCode(StringComparison.Ordinal)).NextBytes(data);
        return (await ticket.CommitAsync([("audio", new MemoryStream(data))])).PlanId;
    }

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("AMPLE root not found.");
    }
}
