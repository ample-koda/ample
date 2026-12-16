using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>An ample 1 song with a choice word its template does not take plays as 0.1.32 read it and as its migration writes it (issue 1837, spec/old-choices.json).</summary>
public sealed class OldChoicesRenderTests
{
    private static string Song(int version, string fade) =>
        $"composition \"c\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for 2 {{\n  chords Am F\n}}\nbass bass at 1 for 2 {{\n  from chords.notes -> notes\n}}\n"
        + $"fade f {{\n{fade}  start 1\n  length 2\n  from bass.audio -> audio\n}}\nmaster master {{\n  from f.audio -> audio\n}}\n";

    [Fact]
    public async Task An_unknown_fade_direction_plays_out_in_ample_1_as_its_migration()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(1, "  direction inn\n  shape linear\n");
        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old));
        Assert.All(played.Blocks, b => Assert.Equal("rendered", b.Status));
        string sha = rig.MasterSha(played);
        Assert.Equal(sha, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, "  direction out\n  shape lin\n")))));
        Assert.Equal(sha, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(AmpleMigration.Plan(old, EngineRig.Spec).Text))));
        Assert.NotEqual(sha, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(Song(2, "  direction in\n  shape lin\n")))));   // the test can tell
    }

    // master: what the migration writes in the master (tail off: an ample 1 song ends at its last bar, #2282); bass: what it writes in the bass
    private static string CutSong(int version, string enabled, string master = "", string bass = "") =>
        $"composition \"c\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip chords at 1 for 2 {{\n  chords Am F\n}}\nbass bass at 1 for 2 {{\n{bass}  from chords.notes -> notes\n}}\n"
        + $"cut c {{\n  enabled {enabled}\n  start 0.5\n  end 1.5\n  from bass.audio -> audio\n}}\n"
        + $"master master {{\n{master}  from c.audio -> audio\n}}\n";

    private const string TailOff = "  tail off\n";

    // the step to ample 3 writes math ample-legacy-v0.2.2 into the block (the old song keeps the platform maths, #2515); an added line goes right after the header,
    // so the line of the later step comes first (the master has none, #2790)
    private static readonly string LegacyMath = "  math " + MathReading.Legacy + "\n";

    // review of #2021 (Q1): 0.1.32 compared enabled with its quotes, so a cut with enabled "off" played on; the migration writes enabled on
    [Fact]
    public async Task A_quoted_off_of_a_cut_plays_on_in_ample_1_as_its_migration()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = CutSong(1, "\"off\"");
        BuildReport played = await rig.Engine.BuildAsync(EngineRig.Parse(old));
        Assert.All(played.Blocks, b => Assert.Equal("rendered", b.Status));
        string sha = rig.MasterSha(played);
        Assert.Equal(sha, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(CutSong(2, "on", TailOff)))));
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Equal(CutSong(AmpleVersions.Current, "on", TailOff, LegacyMath), migrated);
        Assert.NotEqual(sha, rig.MasterSha(await rig.Engine.BuildAsync(EngineRig.Parse(CutSong(2, "off")))));   // the test can tell
        // a plain off was off in 0.1.32 too
        Assert.Equal(CutSong(2, "off", TailOff), AmpleMigration.Plan(CutSong(1, "off"), EngineRig.Spec, to: 2).Text);
    }

    // review of #2021 (Q1): 0.1.32 did not read enabled of a map, so map enabled off played on; ample 1 keeps that and the migration writes enabled on
    [Fact]
    public void Map_enabled_off_is_on_in_ample_1_and_its_migration()
    {
        const string head = "composition \"c\" {{ ample {0}  tempo 120  master-seed 7 }}\n";
        string Song(int version, string enabled) => string.Format(System.Globalization.CultureInfo.InvariantCulture, head, version)
            + $"map m {{\n  enabled {enabled}\n  out_low 0\n  out_high 1\n}}\n";
        BlockNode built = AmpleVersions.ForBuild(EngineRig.Parse(Song(1, "off"))).Blocks.Single(b => b.Name == "m");
        Assert.Equal("on", built.Parameters.Single(p => p.Name == "enabled").Value);
        Assert.Equal(Song(2, "on"), AmpleMigration.Plan(Song(1, "off"), EngineRig.Spec, to: 2).Text);
        Assert.Equal(Song(2, "on"), AmpleMigration.Plan(Song(1, "on"), EngineRig.Spec, to: 2).Text);
    }
}
