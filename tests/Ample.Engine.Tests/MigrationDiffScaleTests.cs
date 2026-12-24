using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The line diff of a migration is exact for a long song: a line a step adds is one added line, and the lines around it never change.</summary>
public sealed class MigrationDiffScaleTests
{
    private static string Block(int n, bool spaced) =>
        $"volume v{n} {{\n  gain {(spaced ? "auto (1:-30,3:0)" : "-3")}\n  from bass.audio -> audio\n}}\n\n";

    private static string Song(int blocks, params int[] spacedAt) =>
        "composition \"r\" {\n  ample 3\n  tempo 120\n}\nmidi-clip chords at 1 for 3 {\n  chords Am F\n}\nbass bass at 1 for 3 {\n  from chords.notes -> notes\n}\n"
        + string.Concat(Enumerable.Range(0, blocks).Select(i => Block(i, spacedAt.Contains(i))));

    [Fact]
    public void Two_distant_insertions_in_a_long_song_change_only_their_own_lines()
    {
        string old = Song(2000, 10, 1900);
        Assert.True(old.Split('\n').Length > 10_000);
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec);
        string[] before = old.Split('\n'), after = plan.Text.Split('\n');
        Assert.DoesNotContain(plan.Changes, c => c.Kind != LineChangeKind.Added);   // nothing else is reported as changed, whatever other steps add
        Assert.Equal(before.Length + plan.Changes.Count, after.Length);
        List<LineChange> curve = [.. plan.Changes.Where(c => c.After.Contains("curve-calls", StringComparison.Ordinal))];
        Assert.Equal(2, curve.Count);
        Assert.All(curve, c => Assert.StartsWith("  curve-calls", c.After, StringComparison.Ordinal));   // the indentation is kept
        Assert.Equal(["v10", "v1900"], plan.Choices.Select(c => c.Block));
    }

    [Fact]
    public void The_edits_of_each_block_are_told_apart_in_a_long_song()
    {
        string old = Song(2000, 10, 1900);
        List<ChoiceDiff> edits = [.. AmpleMigration.ChoiceDiffs(old, EngineRig.Spec).Where(e => e.Step.Key == "AmpleVersions.CurveCallSpaceFrom")];
        Assert.Equal(["v10", "v1900"], edits.Select(e => e.Block));
        foreach (ChoiceDiff edit in edits)
        {
            LineChange keep = Assert.Single(edit.Keep), take = Assert.Single(edit.New);
            Assert.Equal(LineChangeKind.Added, keep.Kind);
            Assert.Equal(LineChangeKind.Changed, take.Kind);
            Assert.Equal("  gain auto (1:-30,3:0)", take.Before);
            Assert.Equal("  gain auto(1:-30,3:0)", take.After);
        }

        Assert.NotEqual(edits[0].Keep[0].Line, edits[1].Keep[0].Line);
    }

    [Fact]
    public void An_empty_line_is_a_line_and_an_absent_line_is_none()
    {
        string old = Song(3, 1);
        SongMigrationPlan plan = AmpleMigration.Plan(old, EngineRig.Spec);
        LineChange added = Assert.Single(plan.Changes, c => c.After.Contains("curve-calls", StringComparison.Ordinal));
        Assert.True(added.HasAfter);
        Assert.False(added.HasBefore);
        LineChange emptyAdded = new(5, string.Empty, string.Empty) { Kind = LineChangeKind.Added };
        Assert.True(emptyAdded.HasAfter);
        Assert.False(emptyAdded.HasBefore);
    }
}
