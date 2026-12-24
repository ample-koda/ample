using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A curve call with a space before its bracket (<c>gain auto (1:-3,5:-6)</c>) is the curve from ample 4; an ample 3 song plays it as it did (no curve, no error), and
/// its migration keeps that sound unless the new one is taken.
/// </summary>
public sealed class CurveCallSpaceTests
{
    private const string Curve = "auto(1:-30,3:0)";
    private const string Spaced = "auto (1:-30,3:0)";

    private static string Song(int version, string gain) =>
        $"composition \"r\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip chords at 1 for 3 {{\n  chords Am F\n}}\nbass bass at 1 for 3 {{\n  from chords.notes -> notes\n}}\n"
        + $"volume v {{\n{gain}  from bass.audio -> audio\n}}\nmaster master {{\n  from v.audio -> audio\n}}\n";

    private static async Task<string> Sha(EngineRig rig, string song)
    {
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", b.Block + ": " + b.Status));
        return rig.MasterSha(report);
    }

    [Fact]
    public async Task A_curve_with_a_space_plays_as_the_curve_in_ample_4()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string curve = await Sha(rig, Song(4, "  gain " + Curve + "\n"));
        Assert.Equal(curve, await Sha(rig, Song(4, "  gain " + Spaced + "\n")));
        Assert.Equal(curve, await Sha(rig, Song(4, "  gain auto \t  (1:-30,3:0)\n")));
        Assert.NotEqual(await Sha(rig, Song(4, string.Empty)), curve);   // the curve is heard
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_curve_with_a_space_plays_as_before_in_ample_3()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string spaced = await Sha(rig, Song(3, "  gain " + Spaced + "\n"));
        Assert.Equal(await Sha(rig, Song(3, string.Empty)), spaced);                         // ample 3: no curve, the default gain
        Assert.NotEqual(await Sha(rig, Song(3, "  gain " + Curve + "\n")), spaced);
        Assert.Equal(await Sha(rig, Song(2, string.Empty)), await Sha(rig, Song(2, "  gain " + Spaced + "\n")));   // and in the older versions
    }

    [Fact]
    public async Task The_migration_keeps_the_old_sound_and_shows_the_edit()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(3, "  gain " + Spaced + "\n");
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec);
        SoundChoice choice = Assert.Single(plan.Choices, c => c.Step.Title.StartsWith("A curve call", StringComparison.Ordinal));
        Assert.Equal("v", choice.Block);
        Assert.False(choice.NewSound);
        Assert.Contains("curve-calls ample-legacy-v0.3.0", plan.Text, StringComparison.Ordinal);
        Assert.Contains(plan.Changes, c => c.After.Contains("curve-calls ample-legacy-v0.3.0", StringComparison.Ordinal));   // a line of the diff the dialog and the CLI show
        Assert.Contains("gain " + Spaced, plan.Text, StringComparison.Ordinal);                                        // the value is as written
        Assert.Equal(await Sha(rig, old), await Sha(rig, plan.Text));
    }

    [Fact]
    public async Task The_migration_with_the_new_sound_writes_the_curve_without_the_space()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string old = Song(3, "  gain " + Spaced + "\n");
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec, newSound: b => b.Name == "v");
        Assert.True(Assert.Single(plan.Choices, c => c.Step.Title.StartsWith("A curve call", StringComparison.Ordinal)).NewSound);
        Assert.Contains("  gain " + Curve + "\n", plan.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("curve-calls", plan.Text, StringComparison.Ordinal);
        Assert.Contains(plan.Changes, c => c.Before.Contains(Spaced, StringComparison.Ordinal) && c.After.Contains(Curve, StringComparison.Ordinal));
        Assert.Equal(await Sha(rig, Song(4, "  gain " + Curve + "\n")), await Sha(rig, plan.Text));
    }

    [Fact]
    public void The_migration_window_lists_the_block_with_the_spaced_curve()
    {
        AmpleDocument doc = EngineRig.Parse(Song(3, "  gain " + Spaced + "\n"));
        (SoundChange change, SoundChangeHit hit) = Assert.Single(SoundChanges.Rows(doc, AmpleVersions.CurveCallSpaceFrom), r => r.Change.Key == "AmpleVersions.CurveCallSpaceFrom");
        Assert.Equal(SoundChangeKind.Choice, change.Kind);
        Assert.Equal("v", hit.Block);
        Assert.True(hit.Certain);
        Assert.Contains("gain", hit.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  gain " + Curve + "\n")]                                       // written without the space
    [InlineData("  gain -3\n")]                                                 // no curve
    [InlineData("  gain " + Spaced + "\n  curve-calls ample-legacy-v0.3.0\n")]  // keeps the old reading
    public void What_sounds_the_same_is_not_listed(string lines)
    {
        Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(Song(3, lines)), AmpleVersions.CurveCallSpaceFrom), r => r.Change.Key == "AmpleVersions.CurveCallSpaceFrom");
    }

    [Fact]
    public void The_text_change_of_the_choice_is_exact_for_both_choices()
    {
        string old = Song(3, "  gain " + Spaced + "\n");
        ChoiceDiff edit = Assert.Single(AmpleMigration.ChoiceDiffs(old, EngineRig.Spec), e => e.Step.Key == "AmpleVersions.CurveCallSpaceFrom");
        Assert.Equal("v", edit.Block);
        // keeping the old sound adds one line after the header of the block and changes nothing else
        LineChange added = Assert.Single(edit.Keep);
        Assert.Equal(string.Empty, added.Before);
        Assert.Equal("  curve-calls ample-legacy-v0.3.0", added.After);
        Assert.Equal(["   9 +   curve-calls ample-legacy-v0.3.0"], edit.Lines(false));
        // the new sound writes the call without the space on its own line
        LineChange changed = Assert.Single(edit.New);
        Assert.Equal("  gain " + Spaced, changed.Before);
        Assert.Equal("  gain " + Curve, changed.After);
        Assert.Equal(["   9 -   gain " + Spaced, "   9 +   gain " + Curve], edit.Lines(true));
    }

    [Fact]
    public void A_line_a_step_adds_is_one_added_line_in_the_plan_not_a_change_of_every_line_after_it()
    {
        SongMigrationPlan plan = AmpleMigration.Plan(Song(3, "  gain " + Spaced + "\n"), EngineRig.Spec);
        // the composition line (the version) and the added line: two changes
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains(plan.Changes, c => c.Before.Length == 0 && c.After == "  curve-calls ample-legacy-v0.3.0");
    }

    [Fact]
    public void Every_sound_choice_step_names_its_entry_in_the_registry()
    {
        Assert.All(AmpleVersions.Steps.Where(s => s.Choice), step => Assert.Contains(SoundChanges.All, c => c.Key == step.Key && c.Kind == SoundChangeKind.Choice));
    }
}
