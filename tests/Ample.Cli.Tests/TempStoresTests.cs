using System.Globalization;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Cli.Tests;

/// <summary>The temp stores of CLI builds: the sweep of what a killed build left, the claims, and the free-space check (plan/takebank step 2).</summary>
public sealed class TempStoresTests : IDisposable
{
    private const long Gb = 1L << 30;
    private static readonly DateTime Now = new(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc);
    private readonly string temp = Directory.CreateTempSubdirectory("ample-tempstores-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { }
    }

    private string Store(string kind, DateTime changed)
    {
        string folder = Path.Combine(temp, $"ample-{kind}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(folder, ".ample", "data"));
        File.WriteAllBytes(Path.Combine(folder, ".ample", "data", "take.bin"), new byte[1000]);
        Directory.SetLastWriteTimeUtc(folder, changed);
        return folder;
    }

    private static void Link(string link, string target)
    {
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(link, target), "the junction could not be made");
        else Directory.CreateSymbolicLink(link, target);
    }

    [Fact]
    public void A_stopped_builds_folders_go_and_running_young_or_foreign_ones_stay()
    {
        string stale = Store("cache", Now.AddHours(-13));
        string staleStage = Store("stage", Now.AddDays(-3));
        File.WriteAllText(TempStores.ClaimOf(staleStage), "5");   // left by a process that died on a system without delete-on-close
        string young = Store("cache", Now.AddHours(-1));
        string running = Store("cache", Now.AddDays(-2));
        string foreign = Path.Combine(temp, "ample-cache-not-a-guid");
        Directory.CreateDirectory(foreign);
        Directory.SetLastWriteTimeUtc(foreign, Now.AddDays(-5));
        using FileStream claim = TempStores.Claim(running);
        Directory.SetLastWriteTimeUtc(running, Now.AddDays(-2));

        (int folders, long bytes) = TempStores.Sweep(temp, Now, TempStores.StaleAfter);

        Assert.Equal(2, folders);
        Assert.Equal(2000, bytes);
        Assert.False(Directory.Exists(stale));
        Assert.False(Directory.Exists(staleStage));
        Assert.False(File.Exists(TempStores.ClaimOf(staleStage)));
        Assert.True(Directory.Exists(young));
        Assert.True(Directory.Exists(running));
        Assert.True(Directory.Exists(foreign));
    }

    [Fact]
    public void The_sweep_removes_a_link_in_a_stage_and_never_what_it_points_to()
    {
        string outside = Path.Combine(temp, "songs");
        Directory.CreateDirectory(Path.Combine(outside, "samples"));
        File.WriteAllText(Path.Combine(outside, "samples", "kick.txt"), "keep me");
        string stage = Store("stage", Now);
        Link(Path.Combine(stage, "samples"), Path.Combine(outside, "samples"));
        Directory.SetLastWriteTimeUtc(stage, Now.AddDays(-1));

        Assert.Equal(1, TempStores.Sweep(temp, Now, TempStores.StaleAfter).Folders);

        Assert.False(Directory.Exists(stage));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(outside, "samples", "kick.txt")));
    }

    [Fact]
    public void A_claim_is_held_while_open_and_gone_when_closed()
    {
        string folder = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        FileStream claim = TempStores.Claim(folder);
        Assert.True(TempStores.IsHeld(TempStores.ClaimOf(folder)));
        // Windows refuses to delete a file that is open; Unix deletes it, so there the claim is shown by its lock: an exclusive open fails.
        Assert.Throws<IOException>(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                File.Delete(TempStores.ClaimOf(folder));
            }
            else
            {
                using FileStream exclusive = new(TempStores.ClaimOf(folder), FileMode.Open, FileAccess.Read, FileShare.None);
            }
        });
        claim.Dispose();
        Assert.False(TempStores.IsHeld(TempStores.ClaimOf(folder)));
        Assert.False(File.Exists(TempStores.ClaimOf(folder)));
    }

    [Fact]
    public void A_build_that_fits_reserves_its_bytes_in_its_claim()
    {
        string mine = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        using FileStream claim = TempStores.Claim(mine);
        TempStores.CheckSpace(temp, mine, 3 * Gb, claim, _ => 12 * Gb);
        using FileStream read = new(TempStores.ClaimOf(mine), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.Equal((3 * Gb).ToString(CultureInfo.InvariantCulture), new StreamReader(read).ReadToEnd());
    }

    [Fact]
    public void The_room_another_running_build_still_needs_counts_and_a_stopped_ones_does_not()
    {
        string other = Store("cache", Now);
        using FileStream otherClaim = TempStores.Claim(other);
        TempStores.CheckSpace(temp, other, 10 * Gb, otherClaim, _ => 100 * Gb);
        string stopped = Store("cache", Now);
        File.WriteAllText(TempStores.ClaimOf(stopped), (50 * Gb).ToString(CultureInfo.InvariantCulture));
        string mine = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        using FileStream claim = TempStores.Claim(mine);

        // 12 GB free, of which the other build still needs 10 GB less the 1000 bytes it wrote: 3 GB (plus a fifth) does not fit
        AmpleException refused = Assert.Throws<AmpleException>(() => TempStores.CheckSpace(temp, mine, 3 * Gb, claim, _ => 12 * Gb));
        Assert.Equal("AMP5497", refused.DiagnosticCode);
        Assert.Contains("12.0 GB free, of which other running builds still need 10.0 GB", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, new FileInfo(TempStores.ClaimOf(mine)).Length);

        // 1 GB does fit in what is left
        TempStores.CheckSpace(temp, mine, 1 * Gb, claim, _ => 12 * Gb);
    }

    [Fact]
    public async Task Two_builds_that_check_at_once_count_each_other()
    {
        string a = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        string b = Path.Combine(temp, $"ample-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        using FileStream claimA = TempStores.Claim(a);
        using FileStream claimB = TempStores.Claim(b);
        using ManualResetEventSlim bothAsked = new();
        int asked = 0;
        // each build counts the others, then asks for the free space; the first to ask waits (up to 2 s) for the other to ask too. With the count and
        // the reservation in one step under the gate the other cannot count before the first has reserved, so the wait runs out and the second sees
        // the first's reservation; without the gate both counted nothing and both would fit.
        long Free(string _)
        {
            if (Interlocked.Increment(ref asked) == 2) bothAsked.Set();
            else bothAsked.Wait(TimeSpan.FromSeconds(2));
            return 10 * Gb;
        }

        Exception? Check(string store, FileStream claim)
        {
            try
            {
                TempStores.CheckSpace(temp, store, 5 * Gb, claim, Free);
                return null;
            }
            catch (AmpleException ex)
            {
                return ex;
            }
        }

        Task<Exception?> first = Task.Factory.StartNew(() => Check(a, claimA), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Task<Exception?> second = Task.Factory.StartNew(() => Check(b, claimB), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Exception?[] results = await Task.WhenAll(first, second);

        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r is AmpleException { DiagnosticCode: "AMP5497" });
    }
}
