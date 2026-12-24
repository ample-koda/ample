using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The step that reads a spaced curve call as the curve (ample 4) and the steps that look at a curve (a delay or reverb that follows it, a distortion mix, a pitch or
/// stretch with an automated value) read the same block: the build, the migration, its check and the sound agree for every combination (review of #3065).
/// </summary>
public sealed class CurveCallStepInteractionTests
{
    // one effect of the chain: its type, its name, and the lines of its block with one spaced curve
    private static readonly (string Type, string Name, string Lines)[] Effects =
    [
        ("reverb", "rv", "  mix 40 %\n  size auto (1:20, 2:90)\n"),
        ("delay", "dl", "  mix 40 %\n  time auto (1:120, 2:300)\n  feedback auto (1:20, 2:60)\n"),
        ("distortion", "ds", "  mix auto (1:20, 2:90)\n"),
        ("pitch", "pt", "  semitones auto (0s:0, 2s:3)\n  method wsola\n"),
        ("stretch", "st", "  speed auto (0s:100, 2s:150)\n"),
    ];

    private static string Song(int version, Func<string, string> lines, params string[] only)
    {
        string text = $"composition \"x\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip chords at 1 for 3 {{\n  chords Am F\n}}\nbass bass at 1 for 3 {{\n  from chords.notes -> notes\n}}\n";
        string last = "bass";
        foreach ((string type, string name, string body) in Effects.Where(e => only.Length == 0 || only.Contains(e.Name)))
        {
            text += $"{type} {name} {{\n{lines(name + "\n" + body)}  from {last}.audio -> audio\n}}\n";
            last = name;
        }

        return text + $"master master {{\n  from {last}.audio -> audio\n}}\n";
    }

    private static string Spaced(string name) => name[(name.IndexOf('\n', StringComparison.Ordinal) + 1)..];

    private static string Unspaced(string name) => Spaced(name).Replace("auto (", "auto(", StringComparison.Ordinal);

    private static async Task<string> Sha(EngineRig rig, string song)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", b.Block + ": " + b.Status));
        return rig.MasterSha(report);
    }

    public static IEnumerable<object[]> Blocks => [.. Effects.Select(e => new object[] { e.Name }), [string.Empty]];

    [Theory]
    [MemberData(nameof(Blocks))]
    [Trait("Speed", "Slow")]
    public async Task The_default_migration_keeps_the_sound_of_ample_3_and_the_new_sound_is_the_sound_of_ample_4(string only)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string[] one = only.Length == 0 ? [] : [only];
        string old = Song(3, Spaced, one);
        string four = await Sha(rig, Song(4, Unspaced, one));
        Assert.Equal(four, await Sha(rig, Song(4, Spaced, one)));   // ample 4: with or without the space the same audio
        // keep: the migrated song plays what the ample 3 song played, and a second migration changes nothing
        SongMigrationPlan keep = AmpleMigration.Plan(old, EngineRig.Spec);
        Assert.Equal(await Sha(rig, old), await Sha(rig, keep.Text));
        Assert.Equal(keep.Text, AmpleMigration.Plan(keep.Text, EngineRig.Spec).Text);
        Assert.Contains("curve-calls ample-legacy-v0.3.0", keep.Text, StringComparison.Ordinal);
        // new: every block takes the new sound; the check of the migration passed (Plan throws when the song would sound different), and it is the ample 4 sound
        SongMigrationPlan take = AmpleMigration.Plan(old, EngineRig.Spec, newSound: _ => true);
        Assert.Equal(four, await Sha(rig, take.Text));
        Assert.DoesNotContain("curve-calls", take.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("auto (", take.Text, StringComparison.Ordinal);
        Assert.Equal(take.Text, AmpleMigration.Plan(take.Text, EngineRig.Spec).Text);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task One_block_takes_the_new_sound_and_the_others_keep_theirs()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(3, Spaced);
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec, newSound: b => b.Name == "rv");
        // what the author wants: rv written as the curve, every other block with its spaced text and the word that keeps ample 3
        string want = Song(4, name => name.StartsWith("rv\n", StringComparison.Ordinal) ? Unspaced(name) : Spaced(name) + "  curve-calls ample-legacy-v0.3.0\n");
        Assert.Equal(await Sha(rig, want), await Sha(rig, plan.Text));
        Assert.NotEqual(await Sha(rig, old), await Sha(rig, plan.Text));   // the reverb curve is heard
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Words_the_song_has_written_already_are_kept_and_only_the_missing_ones_are_added()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        // a block with the old word of its own: curves, takes and curve-calls written in ample 3 (curves only means something with a curve)
        string old = Song(3, name => name.StartsWith("rv\n", StringComparison.Ordinal) ? Spaced(name) + "  curve-calls ample-legacy-v0.3.0\n  curves ample-legacy-v0.3.0\n"
            : name.StartsWith("pt\n", StringComparison.Ordinal) ? Spaced(name) + "  takes ample-legacy-v0.3.0\n" : Spaced(name));
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec);
        Assert.Equal(await Sha(rig, old), await Sha(rig, plan.Text));
        Assert.Equal(1, plan.Text.Split("curves ample-legacy-v0.3.0").Length - 1);
        string pitch = plan.Text[plan.Text.IndexOf("pitch pt", StringComparison.Ordinal)..plan.Text.IndexOf("stretch st", StringComparison.Ordinal)];
        Assert.Equal(1, pitch.Split("takes ample-legacy-v0.3.0").Length - 1);   // its own word, not a second one
        Assert.Equal(2, plan.Text.Split("takes ample-legacy-v0.3.0").Length - 1);   // and the stretch, which said none, gets its word
        Assert.DoesNotContain(plan.Choices, c => c.Block == "rv" && c.Step.Key == "AmpleVersions.CurveCallSpaceFrom");   // nothing to choose: it keeps its word
        Assert.Equal(plan.Text, AmpleMigration.Plan(plan.Text, EngineRig.Spec).Text);
    }

    [Fact]
    public void The_choices_of_a_block_list_every_step_the_new_sound_changes()
    {
        // taking the new sound of the spaced curve also makes the curve a real one for the steps that follow a curve: the window lists those steps for that block too
        SongMigrationPlan plan = AmpleMigration.Plan(Song(3, Spaced, "rv", "ds", "pt"), EngineRig.Spec);
        foreach (string block in new[] { "rv", "ds", "pt" })
        {
            Assert.Contains(plan.Choices, c => c.Block == block && c.Step.Key == "AmpleVersions.CurveCallSpaceFrom");
        }

        Assert.Contains(plan.Choices, c => c.Block == "rv" && c.Step.Key == "RoomCurves.FollowsFrom");
        Assert.Contains(plan.Choices, c => c.Block == "ds" && c.Step.Key == "RoomCurves.FollowsFrom");
        Assert.Contains(plan.Choices, c => c.Block == "pt" && c.Step.Key == "AmpleVersions.FloatByTypeFrom");
    }

    private static string[] Lines(IEnumerable<LineChange> changes) => [.. changes.Select(c => $"{c.Line} {c.Kind} {c.Before} => {c.After}").Order(StringComparer.Ordinal)];

    // what the window shows for a block is what the migration writes: the lines of the choices of the block are the changed lines of its plan, for both choices
    private static void AssertPreviewsAreThePlan(string old)
    {
        IReadOnlyList<ChoiceDiff> previews = AmpleMigration.ChoiceDiffs(old, EngineRig.Spec);
        SongMigrationPlan keep = AmpleMigration.Plan(old, EngineRig.Spec);
        Assert.NotEmpty(previews);
        foreach (IGrouping<string, ChoiceDiff> block in previews.GroupBy(p => p.Block))
        {
            BlockNode node = EngineRig.Parse(old).Blocks.Single(b => b.Name == block.Key);
            bool Inside(LineChange c) => c.Line - 1 > node.Line && c.Line - 1 <= Math.Max(node.CloseLine, node.Line + 1);
            Assert.Equal(Lines(keep.Changes.Where(Inside)), Lines(block.SelectMany(p => p.Keep).Distinct()));
            SongMigrationPlan take = AmpleMigration.Plan(old, EngineRig.Spec, newSound: b => b.Name == block.Key);
            Assert.Equal(Lines(take.Changes.Where(Inside)), Lines(block.SelectMany(p => p.New).Distinct()));
        }
    }

    [Fact]
    public void The_previews_of_several_steps_on_one_block_are_the_lines_the_migration_writes_for_both_choices()
    {
        AssertPreviewsAreThePlan(Song(3, Spaced));
        AssertPreviewsAreThePlan(Song(3, name => Unspaced(name) + "  curve-calls ample-legacy-v0.3.0\n", "rv", "st"));   // the word is its own already
    }

    [Fact]
    public void The_preview_of_a_choice_after_an_older_step_is_a_line_of_the_migration()
    {
        // an ample 2 song: the older steps write their words first (the sets with a shifted octave, the takes, the maths); the choice of ample 4 reads the block after them
        string old = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 3 {\n  chords Am F\n}\n"
            + "bass b at 1 for 3 {\n  set pack:free/vsco-2-ce/violin-pizzicato\n  from chords.notes -> notes\n}\n"
            + "stretch st {\n  speed auto (0s:100, 2s:150)\n  from b.audio -> audio\n}\nmaster master {\n  from st.audio -> audio\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec);
        IReadOnlyList<ChoiceDiff> previews = AmpleMigration.ChoiceDiffs(old, EngineRig.Spec);
        Assert.NotEmpty(previews);
        foreach (LineChange line in previews.SelectMany(p => p.Keep))
        {
            Assert.Contains(plan.Text.Split('\n'), t => t == line.After);
        }
    }
}
