using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Fuse planner over real songs (plan/pulse W5): for every block of the valid conformance songs and the effect demos, <see cref="FusePlan.For"/> gives a
/// plan without throwing, and every step of the plan follows a link of the song (the source feeds the first live block, each live block the next, a key and
/// a mix input are the blocks the song links there). So the planner walks the build's own dependency order and adds no edge of its own.
/// </summary>
public sealed class FusePlannerSongsTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-planner-" + Guid.NewGuid().ToString("N"));
    private static readonly string[] Folders = ["spec-tests/valid", "docs/clientside-preview/demo/effects", "docs/clientside-preview/demo/instruments"];
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void Every_plan_of_every_song_follows_the_links_of_the_song()
    {
        string root = RepoRoot();
        string[] songs = [.. Folders
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*.amplet")).Order(StringComparer.Ordinal)];
        Assert.True(songs.Length > 40, "the song folders moved");
        int plans = 0, live = 0;
        foreach (string path in songs)
        {
            AmpleDocument doc = session!.Parse(File.ReadAllText(path));
            foreach (BlockNode block in doc.Blocks.Where(b => !b.Skipped))
            {
                FusePlan? plan = FusePlan.For(doc, session.Spec, block.Name);
                Assert.NotNull(plan);
                Check(doc, plan!, Path.GetFileName(path));
                plans++;
                live += plan!.AllLive().Count();
            }
        }

        Assert.True(plans > 100 && live > 20, $"{plans} plans, {live} live blocks: the songs no longer exercise the planner");
    }

    private static void Check(AmpleDocument doc, FusePlan plan, string song)
    {
        bool Links(string to, string from) => doc.Blocks.First(b => b.Name == to).Froms.Any(f => !f.Disabled && f.Block == from);
        string below = plan.Source;
        foreach (string block in plan.Live)
        {
            Assert.True(Links(block, below), $"{song}: {block} is live after {below}, which does not feed it");
            below = block;
        }

        Assert.Equal(plan.Target, below);   // the walk ends at the block that is listened to
        foreach ((string keyed, FusePlan key) in plan.Keys ?? new Dictionary<string, FusePlan>())
        {
            Assert.True(Links(keyed, key.Target), $"{song}: the key of {keyed} is {key.Target}, which is not linked to it");
            Check(doc, key, song);
        }

        foreach ((string port, FusePlan input) in plan.Inputs ?? new Dictionary<string, FusePlan>())
        {
            Assert.True(Links(plan.Source, input.Target), $"{song}: {port} of {plan.Source} is {input.Target}, which is not linked to it");
            Check(doc, input, song);
        }
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}
