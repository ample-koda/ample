using System.Text.Json.Nodes;
using Ample.Audio.Streaming;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A plugin effect measured for the look-ahead budget and then made for the chain: one plugin start, the measuring twin ended, and the latency the twin reports in the
/// total of <see cref="FuseBudget.Fit"/>. The hook stands in for the plugin catalog (no plugin is installed here); it makes the twin as the real hook does: through the
/// session of the project, keyed by block and plugin.
/// </summary>
[Collection("Plugin effect hook (process-wide)")]
public sealed class PluginEffectBudgetTests
{
    private const int Rate = 48000;
    private const int PluginLatency = 480;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song = """
        composition "budget" { ample 1  tempo 120  master-seed 7 }

        midi-clip a at 1 for 2 {
          notes 1:0:1:60:100 2:0:1:64:100
        }

        synth one {
          from a.notes -> notes
        }

        plugin-effect verb {
          plugin "vendor.verb"
          from one.audio -> audio
        }
        """;

    private sealed class CountingBlocks : IPluginEffectBlocks
    {
        public int Latency { get; init; } = PluginLatency;

        public bool GivesItsKey { get; init; }

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public int AuxCount { get; init; }

        public int AuxBuses => AuxCount;

        public bool Disposed { get; private set; }

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => Task.FromResult(new float[frames * 2]);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken) =>
            Task.FromResult(GivesItsKey && key is not null ? (float[])key.Clone() : new float[frames * 2]);

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose() => Disposed = true;
    }

    private sealed class Rig : IDisposable
    {
        public int Starts;
        public int Aux = 1;   // the plugin has the main output and out2
        public CountingBlocks? Plugin;
        public List<PluginLiveEffect> Made { get; } = [];

        public void Dispose()
        {
            Plugin?.Dispose();
            GC.SuppressFinalize(this);
        }

        private PluginLiveSession SessionFor(EffectHost host)
        {
            PluginSessionKey key = new(host.ProjectRoot, host.Block.Name, "vendor.verb", "1.0", "in:2,out:2");
            return PluginLiveSessions.For(host.ProjectRoot).Acquire(key, () =>
            {
                Interlocked.Increment(ref Starts);
                return Plugin = new CountingBlocks { AuxCount = Aux };
            });
        }

        public PluginLiveEffect Hook(Func<string, string> text, int rate, StreamTiming? timing, bool keyed, EffectHost host)
        {
            PluginLiveEffect made = new(SessionFor(host), false);
            lock (Made) Made.Add(made);
            return made;
        }

        // as the real hook: a plugin that has no such output gives no twin
        public PluginLiveEffect? AuxHook(Func<string, string> text, int rate, StreamTiming? timing, bool keyed, EffectHost host, string output)
        {
            PluginLiveSession session = SessionFor(host);
            if (PluginLiveEffect.BusOf(output) is not { } bus || session.AuxBuses < bus) return null;
            PluginLiveEffect made = new(session, false, output: output);
            lock (Made) Made.Add(made);
            return made;
        }
    }

    private static void Run(Action<Rig, string> body)
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-effect-budget-" + Guid.NewGuid().ToString("N"));
        using Rig rig = new();
        var old = StreamingEffects.ExtendedTwin;
        IReadOnlyDictionary<string, string> oldLabels = StreamingEffects.ExtendedLabels;   // the labels are process-wide: put them back, or the capability matrix sees the test twin
        var oldAux = StreamingEffects.ExtendedAuxTwin;
        StreamingEffects.Extend(new Dictionary<string, string> { ["plugin-effect"] = "a test twin" });
        StreamingEffects.ExtendedTwin = rig.Hook;
        StreamingEffects.ExtendedAuxTwin = rig.AuxHook;
        try
        {
            body(rig, root);
        }
        finally
        {
            StreamingEffects.ExtendedTwin = old;
            StreamingEffects.Extend(oldLabels);
            StreamingEffects.ExtendedAuxTwin = oldAux;
            PluginLiveSessions.Forget(root);
            foreach (PluginLiveEffect effect in rig.Made) effect.Dispose();
        }
    }

    private static AmpleDocument Parse()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static FuseFit Plan(AmpleDocument doc, string root) =>
        FuseChainHost.PlayedPlan(
            doc, Spec, "verb", new FuseChainHost.Played(Rate, 0) { ProjectRoot = root }, new FuseSettings { MaxLatencyMs = 1000 })!;

    // Regression test: the registry already gave the second asker the first one's session. It pins that the measuring twin and the twin of the chain share one start.
    [Fact]
    public void A_plugin_effect_measured_for_the_budget_and_then_made_for_the_chain_starts_the_plugin_once()
    {
        Run((rig, root) =>
        {
            AmpleDocument doc = Parse();
            Plan(doc, root);
            BlockNode block = doc.Blocks.Single(b => b.Name == "verb");
            IStreamingEffect? twin = StreamingEffects.Create(
                "plugin-effect", _ => string.Empty, Rate, 2, timing: FusePlan.TimingOf(doc, Rate), host: new EffectHost(root, block));
            Assert.NotNull(twin);
            Assert.Equal(1, rig.Starts);
        });
    }

    // Fails on main: the twins made to measure (FuseBudget.Strategies) and to ask whether a twin exists (FuseChain) were dropped without being ended.
    [Fact]
    public void A_twin_made_only_to_measure_is_ended_and_the_plugin_keeps_running_until_the_project_lets_go()
    {
        Run((rig, root) =>
        {
            Plan(Parse(), root);
            Assert.NotEmpty(rig.Made);
            Assert.All(rig.Made, m => Assert.True(m.Stopped));
            Assert.Equal(1, rig.Starts);
            Assert.False(rig.Plugin!.Disposed);   // borrowed: ending the twin never ends the plugin
            PluginLiveSessions.Forget(root);
            Assert.True(rig.Plugin.Disposed);
        });
    }

    // Fails on main: MakeTwin passed no host, so the chain never reached the hook; and the plan had no project folder (FusePolicy.ProjectRoot).
    [Fact]
    public void The_chain_and_the_plan_pass_the_project_folder_to_the_effect_twin_and_without_one_the_take_plays()
    {
        Run((rig, root) =>
        {
            AmpleDocument doc = Parse();
            BlockNode node = doc.Blocks.Single(b => b.Name == "verb");
            FusePlan plan = Plan(doc, root).Plan;
            Func<string, string> values = FuseParameters.Of(node, Spec, songVersion: AmpleVersions.Of(doc));
            StreamTiming timing = FusePlan.TimingOf(doc, Rate);
            Dictionary<string, NormalizeAnalysis> none = [];

            IStreamingEffect? with = FuseChainHost.MakeEffect(Spec, node, values, Rate, 2, false, timing, false, plan, none, "auto", root);
            IStreamingEffect? without = FuseChainHost.MakeEffect(Spec, node, values, Rate, 2, false, timing, false, plan, none);

            Assert.IsType<PluginLiveEffect>(with);
            Assert.Null(without);
            FusePlan bare = FuseChainHost.PlayedPlan(
                doc, Spec, "verb", new FuseChainHost.Played(Rate, 0), new FuseSettings { MaxLatencyMs = 1000 })!.Plan;
            Assert.DoesNotContain("verb", bare.Live);   // no folder: no twin, so the block is not live in the plan
            Assert.Equal(1, rig.Starts);
        });
    }

    private static FusePlan PlanAfter(string output, string root)
    {
        AmpleDocument doc = Parser.Parse(
            Song + $"\n\nvolume after {{\n  from verb.{output} -> audio\n}}\n", Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return FuseChainHost.PlayedPlan(
            doc, Spec, "after", new FuseChainHost.Played(Rate, 0) { ProjectRoot = root }, new FuseSettings { MaxLatencyMs = 1000 })!.Plan;
    }

    private const string KeySong = Song + """

        midi-clip b at 1 for 2 {
          notes 1:0:1:36:100
        }

        synth beat {
          from b.notes -> notes
        }

        plugin-effect ducked {
          plugin "vendor.verb"
          from one.audio -> audio
          from beat.audio -> key
        }
        """;

    // PLA-22: the key counted as a second sound input, so the block played its take and a turned knob was heard only after a build
    [Fact]
    public void A_plugin_effect_with_a_connected_key_is_live_and_its_key_runs_beside_it()
    {
        Run((_, root) =>
        {
            AmpleDocument doc = Parser.Parse(KeySong, Spec, new ParseOptions { RequireProjectLine = false });
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            FusePlan plan = FuseChainHost.PlayedPlan(
                doc, Spec, "ducked", new FuseChainHost.Played(Rate, 0) { ProjectRoot = root }, new FuseSettings { MaxLatencyMs = 1000 })!.Plan;
            Assert.True(string.IsNullOrEmpty(plan.Why), plan.Why);
            Assert.Equal(["ducked"], plan.Live);
            Assert.Equal("one", plan.Source);
            Assert.Equal("beat", plan.Keys!["ducked"].Source);
        });
    }

    // a key is no way for the sound of a keyboard: the block plays the sound that comes in, with a silent key
    [Fact]
    public void The_keys_of_a_keyboard_do_not_go_through_the_key_of_a_plugin_effect()
    {
        AmpleDocument doc = Parser.Parse(KeySong, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.Null(Ample.Serendipity.MidiLive.LiveSong.Of(doc, Spec, "beat", 0, Rate));
        AmpleDocument way = Ample.Serendipity.MidiLive.LiveSong.Of(doc, Spec, "one", 0, Rate)!.Value.Song;
        FromLine key = way.Blocks.Single(b => b.Name == "ducked").Froms.Single(f => f.Input == "key");
        Assert.Equal("silence", way.Blocks.Single(b => b.Name == key.Block).Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_chain_gives_the_plugin_the_sound_of_its_key(bool floats)
    {
        using CountingBlocks plugin = new() { Latency = 0, GivesItsKey = true };
        using PluginLiveSession session = new(new PluginSessionKey("song", "ducked", "vendor.verb", "1.0", "in:2,out:2"), plugin);
        using PluginLiveEffect effect = new(session, floats);
        FuseChainVoice voice = new(Steady(1000), [("ducked", effect, new BlockMeter())], keys: new Dictionary<string, FuseChainVoice> { ["ducked"] = new(Steady(4000), []) });
        int[] into = new int[512];
        bool was = FuseWorkers.BeginWait();
        try
        {
            for (int pull = 1; pull <= 12; pull++)
            {
                Assert.Equal(256, voice.Pull(into, 256));
                long made = pull * 256;
                Assert.True(System.Threading.SpinWait.SpinUntil(() => effect.ProducedFrames >= made, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");
            }
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }

        Assert.All(into, v => Assert.Equal(4000, v));   // what the plugin heard as its key, and not the 1000 of its input
    }

    private static TakeStream Steady(short value)
    {
        byte[] bytes = new byte[Rate * 4];
        for (int i = 0; i < bytes.Length; i += 2) BitConverter.TryWriteBytes(bytes.AsSpan(i), value);
        return new TakeStream(new NAudio.Wave.RawSourceWaveStream(new System.IO.MemoryStream(bytes), new NAudio.Wave.WaveFormat(Rate, 16, 2)), Rate, 2) { FedByBranch = true };
    }

    // Fails without the aux readers: the chain stopped at the plugin whenever a link read out2 (the take played). A reader of the bus is a twin on the one plugin.
    [Fact]
    public void A_link_from_an_extra_output_of_a_plugin_effect_the_plugin_has_is_live_through_a_reader_twin()
    {
        Run((rig, root) =>
        {
            FusePlan extra = PlanAfter("out2", root);
            Assert.Contains("verb", extra.Live);
            Assert.Contains("after", extra.Live);
            Assert.Equal("out2", extra.OutputOf("verb"));
            Assert.True(string.IsNullOrEmpty(extra.Why), extra.Why);
            Assert.Equal(1, rig.Starts);   // the plugin of the block starts once, whatever outputs are read
        });
    }

    // Fails without the bus check: a plugin with the main output and out2 has no out5, so that link plays the take and says which output is missing.
    [Fact]
    public void A_link_from_an_output_the_plugin_does_not_have_plays_the_take_and_says_why()
    {
        Run((rig, root) =>
        {
            FusePlan extra = PlanAfter("out5", root);
            Assert.DoesNotContain("verb", extra.Live);
            Assert.Equal("verb", extra.Source);
            Assert.Contains("out5", extra.Why, StringComparison.Ordinal);
            Assert.Contains("2 output bus", extra.Why, StringComparison.Ordinal);
            Assert.Contains("plays from its take", extra.Why, StringComparison.Ordinal);
            // the instrument keeps its refusal (PlaysOutput): aux buses of an instrument are not part of this change
            Assert.False(StreamingInstruments.PlaysOutput("plugin-instrument", "out2"));
            Assert.True(StreamingInstruments.PlaysOutput("plugin-instrument", "audio"));
            Assert.Null(StreamingEffects.Create(
                "plugin-effect", _ => string.Empty, Rate, 2, output: "out3", host: new EffectHost(root, Parse().Blocks.Single(b => b.Name == "verb"))));
        });
    }

    // Fails when the hook is missing: without a twin that reads an extra output the take plays, as before.
    [Fact]
    public void Without_a_reader_hook_an_extra_output_plays_its_take()
    {
        Run((rig, root) =>
        {
            StreamingEffects.ExtendedAuxTwin = null;
            FusePlan extra = PlanAfter("out2", root);
            Assert.DoesNotContain("verb", extra.Live);
            Assert.False(string.IsNullOrEmpty(extra.Why));
        });
    }

    // Fails when Install leaves out the reader hook: the real program would then never make a twin for out2.
    [Fact]
    public void Install_sets_the_reader_hook_next_to_the_main_twin()
    {
        var old = StreamingEffects.ExtendedTwin;
        var oldAux = StreamingEffects.ExtendedAuxTwin;
        IReadOnlyDictionary<string, string> oldLabels = StreamingEffects.ExtendedLabels;   // process-wide: put them back, or the capability matrix sees the label
        try
        {
            StreamingEffects.ExtendedAuxTwin = null;
            PluginEffectTwins.Install();
            Assert.NotNull(StreamingEffects.ExtendedAuxTwin);
            Assert.Contains("out2", StreamingEffects.ExtendedLabels["plugin-effect"], StringComparison.Ordinal);
        }
        finally
        {
            StreamingEffects.ExtendedTwin = old;
            StreamingEffects.ExtendedAuxTwin = oldAux;
            StreamingEffects.Extend(oldLabels);
        }
    }

    // Regression test: the main output keeps its twin (the rule above must not take it away).
    [Fact]
    public void A_link_from_the_main_output_of_a_plugin_effect_still_gets_the_twin()
    {
        Run((rig, root) =>
        {
            FusePlan main = PlanAfter("audio", root);
            Assert.Contains("verb", main.Live);
        });
    }

    // Pins the rule the Studio's project switch calls (MainWindow.OpenProjectAsync): closing a project ends its plugin and leaves another project's session alone.
    // The window itself is not reached here. A regression test of Forget; the call in the window is what is new (not testable without the window).
    [Fact]
    public void Closing_a_project_ends_its_plugin_and_leaves_the_session_of_another_open_project()
    {
        Run((rig, root) =>
        {
            string other = root + "-other";
            using CountingBlocks otherPlugin = new();
            PluginSessionKey key = new(other, "verb", "vendor.verb", "1.0", "in:2,out:2");
            PluginLiveSessions.For(other).Acquire(key, () => otherPlugin);
            Plan(Parse(), root);
            Assert.False(rig.Plugin!.Disposed);

            PluginLiveSessions.Forget(root);

            Assert.True(rig.Plugin.Disposed);
            Assert.False(otherPlugin.Disposed);
            Assert.Equal(1, PluginLiveSessions.For(other).Count);
            PluginLiveSessions.Forget(other);
            Assert.True(otherPlugin.Disposed);
        });
    }

    // Regression test: Fit already reads twin.LatencyFrames. It pins that the plugin's latency plus the live buffer (3 blocks of 256) is in the total.
    [Fact]
    public void The_latency_a_plugin_effect_twin_reports_is_in_the_total_of_the_fit()
    {
        Run((_, root) =>
        {
            FuseFit fit = Plan(Parse(), root);
            Assert.Contains("verb", fit.Plan.Live);
            Assert.Equal(PluginLatency + (PluginLiveEffect.JitterBlocks * PluginLiveEffect.Block), fit.Frames);
        });
    }

    // Fails on main: FuseReasons.Of gave the old words ("has no live twin") for a plugin effect. Pins that the reason of a block whose plugin is not installed is
    // the one sentence of PluginEffectLiveRules, the one the desktop status line uses.
    [Fact]
    public void The_reason_a_plugin_effect_plays_its_take_is_the_sentence_of_the_live_rules()
    {
        BlockNode block = Parse().Blocks.First(b => b.Name == "verb");

        string reason = FuseReasons.Of(Spec, block, AmpleVersions.Current);

        Assert.Equal("verb the plugin vendor.verb is not installed, its take plays", reason);
    }

    // Fails on main: nothing told the Build Log that a plugin stopped or came back. One line for the stop and one for the restart, whichever twin plays it.
    [Fact]
    public async System.Threading.Tasks.Task A_plugin_that_stops_and_comes_back_writes_one_line_each_to_the_build_log()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "plugin-log-" + Guid.NewGuid().ToString("N"));
        BuildLog log = new();
        Func<string, string, BuildRun?>? before = FuseChainHost.OpenLog;
        FuseChainHost.OpenLog = (block, kind) => log.Begin(block, kind, DateTimeOffset.UtcNow);
        try
        {
            Assert.Equal(root, FuseChainHost.WatchPlugins(root));
            FuseChainHost.WatchPlugins(root);   // asked again on the next play: still one subscription
            PluginLiveSession session = PluginLiveSessions.For(root).Acquire(
                new PluginSessionKey(root, "verb", "vendor.verb", "1.0", "in:2,out:2"), () => new BreaksOnce());

            await Assert.ThrowsAsync<System.IO.IOException>(
                () => session.ProcessAsync(16, [], new float[32], null, System.Threading.CancellationToken.None));
            Assert.True(await session.TryRestartAsync(System.Threading.CancellationToken.None));

            // each line opens its own run, and a run starts with its heading line ("Fuse: verb, time"): only the lines of the plugin count
            string[] lines = [.. log.LinesAfter(0).Where(l => l.Level != "header").Select(l => l.Text)];
            Assert.Equal(["plugin stopped: the pipe closed", "plugin restarted"], lines);
        }
        finally
        {
            FuseChainHost.OpenLog = before;
            PluginLiveSessions.Forget(root);
        }
    }

    private sealed class BreaksOnce : IPluginEffectBlocks
    {
        private int calls;

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public System.Threading.Tasks.Task<float[]> ProcessAsync(int frames, JsonArray events, System.Threading.CancellationToken cancellationToken) =>
            ProcessAsync(frames, events, null, null, cancellationToken);

        public System.Threading.Tasks.Task<float[]> ProcessAsync(
            int frames, JsonArray events, float[]? input, float[]? key, System.Threading.CancellationToken cancellationToken) =>
            System.Threading.Interlocked.Increment(ref calls) == 1
                ? throw new System.IO.IOException("the pipe closed")
                : System.Threading.Tasks.Task.FromResult(new float[frames * 2]);

        public System.Threading.Tasks.Task ResetAsync(System.Threading.CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;

        public void Dispose()
        {
            // nothing to end
        }
    }
}
