using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The length of an unplaced block that reads a file (<see cref="IFileDurationPlanner"/>, plan/tracker B3): Build, the planner of Pulse and the one definition
/// (<see cref="BuildEngine.EffectiveBars"/>) give the same bars, with the files of the project.
/// </summary>
[Trait("Category", "Engine")]
public sealed class FileDurationTests
{
    private const int Bar = 88_200;   // 120 bpm in 4/4 at 44.1 kHz

    // the playlist ends at bar 12: neither the default of 8 nor the length of a song that is placed
    private const string Sequence = "sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead 1:1:1:60:100\n"
        + "playlist\n  clip p track=1 at=1 for=4\n  clip p track=1 at=11 for=2\n";

    private const string Header = "composition \"t\" { ample 4  tempo 120  master-seed 7 }\n";

    private static void Write(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        File.WriteAllText(Path.Combine(root, "sequences", "long.ampleseq"), Sequence);
    }

    private static SegmentPlanner Planner(AmpleDocument doc, string root, int songBars) =>
        new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), songBars, 0) { ProjectRoot = root };

    [Fact]
    [Trait("Tracker", "D-07")]
    public async Task An_unplaced_sequencer_from_a_file_has_the_same_bars_in_the_build_and_in_the_planner()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig.ProjectRoot);
        AmpleDocument doc = EngineRig.Parse(Header + "sequencer s {\n  file \"sequences/long.ampleseq\"\n}\nmaster m {\n  from s.audio -> audio\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "s");

        Assert.Equal(12, BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(rig.ProjectRoot, null), EngineRig.Spec));
        Assert.Equal(12, rig.Engine.SongBars(doc));
        Assert.Equal(12L * Bar, Planner(doc, rig.ProjectRoot, 12).Length("s"));

        // without files the answer is the default and never an exception: a planner may have no folder
        Assert.Equal(8, BuildEngine.EffectiveBars(block, doc, BuildFiles.None, EngineRig.Spec));
        Assert.Equal(8, BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(string.Empty, null), EngineRig.Spec));

        // without the templates it once answered 8 bars too, and Fuse passed those of a document that has none
        Assert.Null(doc.Spec);
        Assert.Throws<ArgumentNullException>(() => BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(rig.ProjectRoot, null), doc.Spec!));
        Assert.Equal(8L * Bar, Planner(doc, string.Empty, 8).Length("s"));
    }

    [Fact]
    [Trait("Tracker", "D-08")]
    public async Task A_send_and_an_effect_behind_a_file_are_as_long_in_the_planner_as_in_the_build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig.ProjectRoot);
        AmpleDocument doc = EngineRig.Parse(Header + "sequencer s {\n  file \"sequences/long.ampleseq\"\n}\nsend fx {\n  from s.audio -> audio1\n}\n"
            + "volume v {\n  from s.audio -> audio\n  gain -3 dB\n}\nmixer mix {\n  from fx.through -> audio1\n  from v.audio -> audio2\n}\nmaster m {\n  from mix.audio -> audio\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        SegmentPlanner planner = Planner(doc, rig.ProjectRoot, 12);
        foreach (string name in new[] { "fx", "v" })
        {
            BlockNode block = doc.Blocks.Single(b => b.Name == name);
            Assert.Equal(12, BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(rig.ProjectRoot, null), EngineRig.Spec));
            Assert.Equal(12L * Bar, planner.Length(name));
        }
    }

    [Fact]
    public async Task A_placement_and_a_bars_parameter_win_over_the_file()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig.ProjectRoot);
        BuildFiles files = BuildFiles.Of(rig.ProjectRoot, null);
        foreach ((string head, int bars) in new[] { ("sequencer s at 3 for 5 {\n", 5), ("sequencer s {\n  bars 3\n", 3) })
        {
            AmpleDocument doc = EngineRig.Parse(Header + head + "  file \"sequences/long.ampleseq\"\n}\n");
            Assert.Equal(bars, BuildEngine.EffectiveBars(doc.Blocks.Single(b => b.Name == "s"), doc, files, EngineRig.Spec));
        }
    }

    [Theory]
    [InlineData("../outside.ampleseq")]           // leads out of the project: refused by EngineFiles
    [InlineData(".ample/x.ampleseq")]             // the private folder
    [InlineData("sequences/missing.ampleseq")]
    [InlineData("sequences/broken.ampleseq")]
    public async Task A_file_that_cannot_be_read_leaves_the_ordinary_rule_and_does_not_throw(string file)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig.ProjectRoot);
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "sequences", "broken.ampleseq"), "this is no sequence\n");
        AmpleDocument doc = EngineRig.Parse(Header + "sequencer s {\n  file \"" + file + "\"\n}\n");
        Assert.Equal(8, BuildEngine.EffectiveBars(doc.Blocks.Single(b => b.Name == "s"), doc, BuildFiles.Of(rig.ProjectRoot, null), EngineRig.Spec));
    }

    [Theory]
    [InlineData(120.0)]
    [InlineData(93.7)]
    [InlineData(1000.0)]
    public void The_playlist_comes_back_in_whole_bars_at_every_tempo(double tempo)
    {
        IFileDurationPlanner planner = (IFileDurationPlanner)BuiltInRenderers.All.First(r => r.BlockType == "sequencer");
        AmpleDocument doc = EngineRig.Parse(Header + "sequencer s {\n  file \"a\"\n}\n");
        BlockClock clock = new(44_100, (int)(44_100 * 240.0 / tempo), 4, (long)(tempo * 1000), 4);
        BuildFiles files = new(string.Empty, null, _ => Sequence, _ => null);
        long frames = planner.PlannedFrames(doc.Blocks.Single(), EngineRig.Spec.Templates["sequencer"], files, clock, CancellationToken.None)!.Value;
        Assert.Equal(12, (long)Math.Ceiling(frames / (double)clock.SamplesPerBar));
    }

    [Fact]
    public void A_cancelled_question_stops_before_it_reads()
    {
        IFileDurationPlanner planner = (IFileDurationPlanner)BuiltInRenderers.All.First(r => r.BlockType == "sequencer");
        AmpleDocument doc = EngineRig.Parse(Header + "sequencer s {\n  file \"a\"\n}\n");
        BuildFiles files = new(string.Empty, null, _ => throw new InvalidOperationException("read"), _ => null);
        Assert.Throws<OperationCanceledException>(() =>
            planner.PlannedFrames(doc.Blocks.Single(), EngineRig.Spec.Templates["sequencer"], files, new BlockClock(44_100, 88_200, 4, 120_000, 4), new CancellationToken(true)));
    }
}
