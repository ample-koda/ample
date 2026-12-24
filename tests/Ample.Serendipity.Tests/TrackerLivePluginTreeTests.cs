using System.IO;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

[CollectionDefinition("Tracker plugins (process-wide host)", DisableParallelization = true)]
public sealed class TrackerPluginsRunAlone;

/// <summary>A tracker whose plugins play live in the tree of Fuse, Jam and Pulse: the mark of the Studio, the thread that calls the plugin, and the take when it cannot.</summary>
[Collection("Tracker plugins (process-wide host)")]
public sealed class TrackerLivePluginTreeTests : IAsyncLifetime, IDisposable
{
    private const string Song = """
        composition "tracker plugin" { ample 4  tempo 125  master-seed 7 }

        tracker t {
          file trackers/plug.ampletracker
        }

        volume out {
          gain -3 dB
          from t.audio -> audio
        }

        master final {
          from out.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-tracker-plugin-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private FakeTrackerPlugins? fake;

    public async Task InitializeAsync()
    {
        string project = Path.Combine(folder, "project");
        session = await StudioSession.OpenAsync(project, global::Ample.Testing.RepoRoot.Folder);
        TrackerSongs.CopyTo(project, "plug");
        fake = new FakeTrackerPlugins();   // after the session, which may put the plugins of the computer there
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        fake?.Dispose();
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private async Task<FuseChainVoice> VoiceAsync(TrackerLiveRacks? racks, List<Stream> opened)
    {
        AmpleDocument parsed = session!.Parse(Song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "out", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        FuseChainHost.ShareTrackers(new TrackerTileTable { Racks = racks });
        return (await FuseChainHost.SubVoiceAsync(session, session.FirstSong, Song, parsed, plan, rate, 2, opened))!;
    }

    private static void Retire(FuseChainVoice voice, List<Stream> opened)
    {
        voice.RetireAll();
        foreach (Stream s in opened) s.Dispose();
    }

    [Fact]
    [Trait("Tracker", "G-09")]
    public async Task The_tree_plays_the_plugin_and_the_block_has_the_mark_of_an_approximation()
    {
        using TrackerLiveRacks racks = new();
        List<Stream> opened = [];
        FuseChainVoice voice = await VoiceAsync(racks, opened);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.Equal(["t"], voice.NearInstruments());
            Dictionary<string, FuseKind> states = new(StringComparer.Ordinal) { ["t"] = FuseKind.Realtime, ["out"] = FuseKind.Realtime, ["other"] = FuseKind.Cached };
            Dictionary<string, FuseKind> marked = FuseChainHost.NearInstruments(states, voice.NearInstruments());
            Assert.Equal((FuseKind.Approximation, FuseKind.Realtime, FuseKind.Cached), (marked["t"], marked["out"], marked["other"]));

            int[] got = new int[2 * 441];
            int peak = 0;
            for (int k = 0; k < 2 * TrackerSongs.Row / 441; k++)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the plugin did not play ahead");
                voice.Pull(got, 441);
                foreach (int v in got) peak = Math.Max(peak, Math.Abs(v));
            }

            Assert.True(peak > 0);
            FakeTrackerPlugins.Rack rack = Assert.Single(fake!.Live);
            Assert.Contains(rack.Sent, e => e.Kind == TrackerPluginEventKind.NoteOn && e.A == 60);
            Assert.Equal(0, rack.Together);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            Retire(voice, opened);
        }
    }

    [Fact]
    [Trait("Tracker", "G-13")]
    public async Task Without_running_plugins_the_tree_plays_the_take_and_says_why()
    {
        BlockNode block = session!.Parse(Song).Blocks.Single(b => b.Name == "t");
        string root = session.ProjectRoot;
        List<Stream> opened = [];
        FuseChainVoice voice = await VoiceAsync(null, opened);
        try
        {
            Assert.Empty(voice.NearInstruments());
            Assert.Empty(fake!.Live);
        }
        finally
        {
            Retire(voice, opened);
        }

        using TrackerLiveRacks racks = new(), closed = new() { Allows = static _ => false };
        Assert.Contains("keep their own state", FuseChainHost.WhyTrackerTake(block, root, null), StringComparison.Ordinal);
        Assert.Contains("approximations are off", FuseChainHost.WhyTrackerTake(block, root, closed), StringComparison.Ordinal);
        fake.Missing = ["Slot 1 wants the plugin \"Test tone\"; Approve it in the Studio."];
        Assert.Contains("Approve it", FuseChainHost.WhyTrackerTake(block, root, racks), StringComparison.Ordinal);
        Assert.Contains("approximate", FuseCapabilities.TrackerNote, StringComparison.Ordinal);
    }
}
