using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>Builds of one project that run side by side: a plan is rendered once, builds of other plans run on, and nothing is left behind.</summary>
public sealed class PlanClaimsTests
{
    [Fact]
    public async Task The_same_plan_is_claimed_one_at_a_time_and_other_plans_run_on()
    {
        PlanClaims claims = new();
        IDisposable first = await claims.ClaimAsync("plan-a", CancellationToken.None);
        Task<IDisposable> second = claims.ClaimAsync("plan-a", CancellationToken.None).AsTask();
        using (await claims.ClaimAsync("plan-b", CancellationToken.None))
        {
            Assert.False(second.IsCompleted);   // it waits for the first claim of its plan, the other plan did not wait
        }

        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();
        Assert.Equal(0, claims.Count);
    }

    [Fact]
    public async Task A_cancelled_wait_leaves_nothing_behind()
    {
        PlanClaims claims = new();
        IDisposable held = await claims.ClaimAsync("plan-a", CancellationToken.None);
        using CancellationTokenSource stop = new();
        Task<IDisposable> waiting = claims.ClaimAsync("plan-a", stop.Token).AsTask();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(1, claims.Count);
        held.Dispose();
        held.Dispose();   // a second dispose does nothing
        Assert.Equal(0, claims.Count);
    }

    [Fact]
    public async Task Two_builds_of_one_song_side_by_side_render_each_plan_once_and_give_the_takes_of_a_build_alone()
    {
        string folder = Directory.CreateTempSubdirectory("ample-claims-").FullName;
        try
        {
            AmpleDocument doc = EngineRig.Parse(EngineRig.Hello);
            (int attempts, IReadOnlyList<string?> alone) = await BuildAsync(Path.Combine(folder, "alone"), doc, 1);
            (int together, IReadOnlyList<string?> both) = await BuildAsync(Path.Combine(folder, "together"), doc, 2);
            Assert.Equal(attempts, together);   // each plan was rendered once, not once per build
            Assert.Equal(alone.Count * 2, both.Count);
            Assert.All(both, id => Assert.NotNull(id));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // builds the song 'builds' times at once, each build with its own engine and takebank on one project, and all of them with one set of claims
    private static async Task<(int Attempts, IReadOnlyList<string?> Takes)> BuildAsync(string root, AmpleDocument doc, int builds)
    {
        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        using OpenProject project = await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), root, "claims");
        PlanClaims claims = new();
        List<Takebank> banks = [.. Enumerable.Range(0, builds).Select(_ => Takebank.Open(fs, clock, root))];
        BuildReport[] reports = await Task.WhenAll(banks.Select(bank =>
            new BuildEngine(bank, EngineRig.Spec, project.Manifest.Id, root).BuildAsync(doc, new BuildOptions { Claims = claims })));
        Assert.All(reports.SelectMany(r => r.Blocks), b => Assert.NotEqual("failed", b.Status));
        Assert.Equal(0, claims.Count);
        return (banks[0].ListAttempts().Count, [.. reports.SelectMany(r => r.Blocks.Select(b => b.TakeId))]);
    }
}
