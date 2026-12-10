using System.Diagnostics;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

// An edit while Fuse plays is read off the UI thread; a result that is older than the chain, the newest edit or the text is never applied.
public sealed class FuseEditOffThreadTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void An_edit_read_off_the_UI_thread_is_applied_only_to_its_chain_its_text_and_as_the_newest()
    {
        Assert.True(FuseChainHost.EditCurrent(3, 3, 7, 7, "song a", "song a"));
        Assert.False(FuseChainHost.EditCurrent(3, 3, 6, 7, "song a", "song a"));   // a newer key asked for a read
        Assert.False(FuseChainHost.EditCurrent(3, 4, 7, 7, "song a", "song a"));   // a stop or another chain came
        Assert.False(FuseChainHost.EditCurrent(3, 3, 7, 7, "song a", "song b"));   // the text changed while it was read
    }

    [Fact]
    public void A_dragged_instance_draft_is_applied_only_to_its_chain_and_the_text_it_was_made_on()
    {
        Assert.True(FuseChainHost.DraftCurrent(5, 5, "song a", "song a"));
        Assert.False(FuseChainHost.DraftCurrent(5, 6, "song a", "song a"));   // the chain changed
        Assert.False(FuseChainHost.DraftCurrent(5, 5, "song a", "song b"));   // an edit was written meanwhile
    }

    // the numbers of the PR: what an edit and a drag move cost the UI thread on a big song (11-Transcendence, 3,582 lines), before and after
    [BigSongFact]
    public async Task The_cost_of_an_edit_on_a_big_song_is_measured()
    {
        string root = RepoRoot();
        string text = await File.ReadAllTextAsync(Path.Combine(root, "music", "beyond-perception", "transcendence", "11-Transcendence.amplet"));
        string folder = Path.Combine(Path.GetTempPath(), "ample-editcost-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), root);
            double parse = Median(() => session.Parse(text)), play = Median(() => session.ParseForPlay(text));
            AmpleDocument parsed = session.ParseForPlay(text);
            string master = parsed.Blocks.First(b => b.Type == "master" && !b.Skipped).Name;
            FusePlan? plan = FuseChainHost.PlayedPlan(parsed, session.Spec, master, new(44100, 0), FuseSettings.Current)?.Plan;
            double edit = plan is null
                ? double.NaN
                : Median(() => FuseChainHost.EditOf(parsed, session.Spec, plan, FuseChainHost.UpstreamOf(parsed, plan), new(44100, 0), FuseSettings.Current));
            output.WriteLine($"{text.Split('\n').Length} lines, {parsed.Blocks.Count} blocks (median of 5, ms)");
            output.WriteLine($"Parse {parse:0.0}, ParseForPlay {play:0.0}, EditOf {edit:0.0}");
            output.WriteLine($"edit, UI thread per key: before {play + edit:0.0} (parse + plan), after {edit:0.0} once per pause of 200 ms (the parse runs off the UI thread)");
            output.WriteLine($"instance drag, UI thread per move: before {parse + (2 * play):0.0} (Parse + 2 x ParseForPlay), after about 0 (the written song is kept; "
                + "one ParseForPlay off the UI thread, at most 24 a second)");
            Assert.True(play > 0 && parse > 0);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static double Median(Func<object?> work)
    {
        _ = work();   // warm
        double[] ms = new double[5];
        for (int i = 0; i < ms.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            _ = work();
            ms[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(ms);
        return ms[2];
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }
}

/// <summary>A measurement on the big song 11-Transcendence: that song is not in every copy of the sources, so the test is skipped where it is missing.</summary>
public sealed class BigSongFactAttribute : FactAttribute
{
    /// <summary>The big song, relative to the repository root.</summary>
    public static readonly string Song = Path.Combine("music", "beyond-perception", "transcendence", "11-Transcendence.amplet");

    /// <summary>Initializes a new instance of the <see cref="BigSongFactAttribute"/> class.</summary>
    public BigSongFactAttribute()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        if (dir is null || !File.Exists(Path.Combine(dir, Song))) Skip = "the big song is not in this copy of the sources";
    }
}
