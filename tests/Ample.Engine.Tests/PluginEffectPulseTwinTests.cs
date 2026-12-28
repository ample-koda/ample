using System.Collections.Concurrent;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Engine.Pulse;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The plugin effect twin reaches the Pulse paths (batch 1): the facts of the execution policy and the segment planner pass the project and the block to the hook of
/// <see cref="StreamingEffects"/>. Without a project folder the hook has nothing to run a program from, so the block plays its take. The hook and the extended types are
/// process-wide: the tests share a collection, and <see cref="StreamingEffects.Extend"/> has no undo (the type stays added for the process).
/// </summary>
[Collection("Plugin effect hook (process-wide)")]
public sealed class PluginEffectPulseTwinTests
{
    private const int Rate = 16000;

    private sealed class PassThrough : IFloatStreamingEffect
    {
        public static int Frames { get; set; }

        public bool GivesFloat => true;

        public bool TakesFloat(bool inputFloat) => inputFloat;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame) => Frames += frames;

        public string BlockType => "plugin-effect";

        public bool Exact => false;

        public int LatencyFrames => 768;

        public void Process(Span<int> interleaved, int frames) => Frames += frames;   // the sound passes by

        public void Reset()
        {
            // no state
        }
    }

    private static void WithHook(Action body, List<EffectHost> seen)
    {
        var old = StreamingEffects.ExtendedTwin;
        IReadOnlyDictionary<string, string> oldLabels = StreamingEffects.ExtendedLabels;   // the labels are process-wide: put them back, or the capability matrix sees the test twin
        StreamingEffects.Extend(new Dictionary<string, string> { ["plugin-effect"] = "a test twin" });
        StreamingEffects.ExtendedTwin = (_, _, _, _, host) =>
        {
            seen.Add(host);
            return new PassThrough();
        };
        try
        {
            body();
        }
        finally
        {
            StreamingEffects.ExtendedTwin = old;
            StreamingEffects.Extend(oldLabels);
        }
    }

    private static BlockNode Block()
    {
        BlockNode block = new() { Type = "plugin-effect", Name = "verb" };
        block.Parameters.Add(new Parameter("plugin", "vendor.verb", 0));
        return block;
    }

    // Fails on main: StreamingBlockFacts has no projectRoot and Create has no host, so the hook is never asked and the block has no twin.
    [Fact]
    public void The_facts_give_a_plugin_effect_a_twin_with_a_project_folder_and_none_without_one()
    {
        BlockNode block = Block();
        TemplateSpec template = EngineRig.Spec.Templates["plugin-effect"];
        List<EffectHost> seen = [];
        WithHook(() =>
        {
            TwinFact with = new StreamingBlockFacts(Rate, projectRoot: Path.GetTempPath()).TwinOf(block, template)!;
            Assert.True(with.Exists);
            Assert.Equal(768, with.LatencyFrames);
            Assert.Equal(Path.GetTempPath(), seen.Single().ProjectRoot);
            Assert.Same(block, seen.Single().Block);

            seen.Clear();
            Assert.False(new StreamingBlockFacts(Rate).TwinOf(block, template)!.Exists);
            Assert.False(new StreamingBlockFacts(Rate, projectRoot: string.Empty).TwinOf(block, template)!.Exists);
            Assert.Empty(seen);   // no folder: the hook is not even asked
        }, seen);
    }

    // Fails on main: EffectTwinOf does not exist, and Twin passed no host, so the planner never gave a plugin effect a twin.
    [Fact]
    public void The_segment_planner_gives_a_plugin_effect_a_twin_with_a_project_folder_and_none_without_one()
    {
        const string Song = "composition \"x\" { ample 3  tempo 120 }\n\nsynth s at 1 for 2 {\n  wave sine\n}\n\n"
            + "plugin-effect verb {\n  plugin \"vendor.verb\"\n  from s.audio -> audio\n}\n\nmaster m {\n  from verb.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(Song);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        List<EffectHost> seen = [];
        WithHook(() =>
        {
            SegmentPlanner with = new(EngineRig.Spec, doc, notes, 2, long.MaxValue / 4) { ProjectRoot = Path.GetTempPath() };
            Assert.NotNull(with.EffectTwinOf(with.Block("verb")));
            Assert.Equal(Path.GetTempPath(), seen.Single().ProjectRoot);
            Assert.Equal("verb", seen.Single().Block.Name);

            seen.Clear();
            SegmentPlanner without = new(EngineRig.Spec, doc, notes, 2, long.MaxValue / 4);
            Assert.Null(without.EffectTwinOf(without.Block("verb")));
            Assert.Empty(seen);
        }, seen);
    }

    private const string PluginSong = "composition \"x\" { ample 4  tempo 120 }\n\nsynth s at 1 for 2 {\n  wave sine\n}\n\n"
        + "plugin-effect verb {\n  plugin \"vendor.verb\"\n  from s.audio -> audio\n}\n\nmaster m {\n  from verb.audio -> audio\n}\n";

    // the plugin runs in real time beside the sound: quick works ahead of it, so the block plays its take, as it did when quick built every take of a float song
    [Fact]
    public void Quick_does_not_play_a_plugin_live_in_a_song_that_is_float_everywhere()
    {
        PassThrough.Frames = 0;
        ConcurrentQueue<string> log = new();
        WithHook(() =>
        {
            using EngineRig rig = EngineRig.CreateAsync().GetAwaiter().GetResult();
            // no plugin is installed here, so the take itself cannot be made and the open says so: what counts is that the block asked for its take
            AmpleException said = Assert.Throws<AmpleException>(() => PulseSession.OpenAsync(
                rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(PluginSong), rig.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Quick }, log.Enqueue)
                .GetAwaiter().GetResult());
            Assert.Contains("verb: ", said.Message, StringComparison.Ordinal);
            Assert.Contains("Pulse: 1 of 2 float blocks play live, 0 have their take", log);   // the synth, not the plugin
            Assert.Equal(0, PassThrough.Frames);
        }, []);
    }

    [Fact]
    public void A_planner_knows_when_a_plugin_plays_live_in_it()
    {
        AmpleDocument doc = EngineRig.Parse(PluginSong), plain = EngineRig.Parse(PluginSong.Replace("plugin-effect verb {\n  plugin \"vendor.verb\"", "reverb verb {", StringComparison.Ordinal));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        WithHook(() =>
        {
            Assert.True(new SegmentPlanner(EngineRig.Spec, doc, notes, 2, long.MaxValue / 4).HasLivePlugins);
            Assert.False(new SegmentPlanner(EngineRig.Spec, plain, notes, 2, long.MaxValue / 4).HasLivePlugins);
            Dictionary<string, short[][]> takes = new(StringComparer.Ordinal) { ["verb"] = [new short[1]] };
            Assert.False(new SegmentPlanner(EngineRig.Spec, doc, notes, 2, long.MaxValue / 4) { Takes = takes }.HasLivePlugins);
        }, []);
        Assert.False(new SegmentPlanner(EngineRig.Spec, doc, notes, 2, long.MaxValue / 4).HasLivePlugins);   // no program gives it a live form
    }
}
