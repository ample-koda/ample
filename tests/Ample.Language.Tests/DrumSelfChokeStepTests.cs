namespace Ample.Language.Tests;

/// <summary>
/// A drum voice that names itself in choke (crash:crash) cuts its own sound in ample 2. A kit skipped that name before, while the built-in sound of 0.1.32
/// cut it, so the ample 1 step leaves the name out of a kit's choke and keeps it for the old sound.
/// </summary>
public sealed class DrumSelfChokeStepTests
{
    private static string Song(string version, string lines) =>
        $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\ndrums d at 1 for 4 {{\n{lines}  pattern crash:x.x. hat:..x.\n}}\n";

    private static string? Choke(string version, string lines) =>
        AmpleVersions.ForBuild(Parser.Parse(Song(version, lines), Corpus.Spec)).Blocks.Single(b => b.Name == "d").Parameters
            .SingleOrDefault(p => p.Name == "choke")?.Value;

    [Theory]
    [InlineData("crash:crash", "\"\"")]
    [InlineData("crash:crash,hat", "crash:hat")]
    [InlineData("Crash:CRASH,hat", "Crash:hat")]
    [InlineData("\"open:hat; crash:crash\"", "\"open:hat\"")]
    [InlineData("\"open:hat,open; crash:ride\"", "\"open:hat; crash:ride\"")]
    [InlineData("open:hat", "open:hat")]
    [InlineData("nothing", "nothing")]
    [InlineData("", "")]
    public void The_self_names_are_left_out_and_everything_else_stays(string written, string expected) =>
        Assert.Equal(expected, DrumChoke.WithoutSelf(written));

    [Theory]
    [InlineData("  kit 808\n")]
    [InlineData("  kit samples/kit\n")]
    [InlineData("  set samples/kit\n")]
    [InlineData("  kit ample-legacy-v0.1.32\n  set samples/kit\n")]
    public void An_ample_1_kit_drops_the_self_name(string kit) =>
        Assert.Equal("crash:hat", Choke("1", kit + "  choke crash:crash,hat\n"));

    [Theory]
    [InlineData("")]
    [InlineData("  kit ample-legacy-v0.1.32\n")]
    [InlineData("  kit builtin\n")]
    [InlineData("  kit kit/tape\n")]
    public void The_old_sound_of_ample_1_keeps_its_self_cut(string kit) =>
        Assert.Equal("crash:crash,hat", Choke("1", kit + "  choke crash:crash,hat\n"));

    [Fact]
    public void Ample_2_keeps_the_self_name_in_a_kit() =>
        Assert.Equal("crash:crash,hat", Choke("2", "  kit samples/kit\n  choke crash:crash,hat\n"));

    [Fact]
    public void The_migration_writes_the_rule_without_the_self_name()
    {
        string old = Song("1", "  kit samples/kit\n  choke crash:crash,hat\n");
        string migrated = AmpleMigration.Plan(old, Corpus.Spec, to: 2).Text;
        Assert.Contains("  choke crash:hat\n", migrated, StringComparison.Ordinal);
        Assert.Contains("ample 2", migrated, StringComparison.Ordinal);
    }
}
