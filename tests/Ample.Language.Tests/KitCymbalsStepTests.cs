namespace Ample.Language.Tests;

/// <summary>
/// A kit line without a name plays the name of the song's ample N (spec/drum-kits.json byAmple): an ample 1 block is carried to ample 2 with the name
/// it played (classic) written out, wherever it names a table kit (kit, fallback, the folders of map), and the migration writes the same.
/// </summary>
public sealed class KitCymbalsStepTests
{
    private static string Song(int version, string block) => $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n\n{block}";

    private static BlockNode Built(int version, string block) => AmpleVersions.ForBuild(Parser.Parse(Song(version, block), Corpus.Spec)).Blocks.Single();

    private static string Value(BlockNode b, string name) => b.Parameters.Single(p => p.Name == name).Value;

    [Theory]
    [InlineData("ample-circuit", "ample-circuit classic")]
    [InlineData("808", "808 classic")]
    [InlineData("909", "909 classic")]
    [InlineData("chip", "chip")]
    [InlineData("\"808\"", "\"808 classic\"")]
    [InlineData("808 modern", "808 modern")]
    [InlineData("808 { crash modern }", "808 classic { crash modern }")]
    [InlineData("samples/808", "samples/808")]
    [InlineData("pack:big-rusty", "pack:big-rusty")]
    [InlineData("ample-legacy-v0.1.32", "ample-legacy-v0.1.32")]
    public void An_ample_1_drums_block_writes_the_name_of_its_kit(string kit, string expected)
    {
        string block = $"drums d at 1 for 1 {{\n  kit {kit}\n  pattern \"crash:x... ride:..x.\"\n}}\n";
        Assert.Equal(expected, Value(Built(1, block), "kit"));
        // ample 2 reads the quotes around a whole value as no part of it; the 909 has another default from ample 4 (KitDefaults)
        foreach (int ample in new[] { 2, 3 }) Assert.Equal(kit == "909" ? "909 modern" : kit.Trim('"'), Value(Built(ample, block), "kit"));
        Assert.Equal(kit.Trim('"'), Value(Built(4, block), "kit"));
    }

    [Fact]
    public void Fallback_and_the_folders_of_map_are_written_out_too()
    {
        string block = "drums d at 1 for 1 {\n  kit samples/mine\n  fallback 909\n  map \"crash:808/crash; ride:samples/x/ride; hat:chip/hat\"\n  pattern \"crash:x...\"\n}\n";
        BlockNode b = Built(1, block);
        Assert.Equal("909 classic", Value(b, "fallback"));
        Assert.Equal("\"crash:808 classic/crash; ride:samples/x/ride; hat:chip/hat\"", Value(b, "map"));
        Assert.Equal("samples/mine", Value(b, "kit"));
    }

    [Fact]
    public void A_drum_voice_block_without_sections_is_carried_and_one_with_sections_is_ample_2()
    {
        Assert.Equal("808 classic", Value(Built(1, "drum-voice k at 1 for 1 {\n  kit 808\n  pattern \"crash:x...\"\n}\n"), "kit"));
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        string sections = "drum-voice k at 1 for 1 {\n  kit 808\n  voice kick {\n    preset 808-kick\n  }\n  pattern \"crash:x...\"\n}\n";
        Assert.Equal("808", Value(Built(1, sections), "kit"));
    }

    [Fact]
    public void The_migration_writes_the_name_of_the_kit()
    {
        string text = Song(1, "drums d at 1 for 1 {\n  kit 909\n  pattern \"crash:x... ride:..x.\"\n}\n");
        string migrated = AmpleMigration.Plan(text, Corpus.Spec, to: 2).Text;
        Assert.Contains("ample 2", migrated, StringComparison.Ordinal);
        Assert.Contains("  kit 909 classic\n", migrated, StringComparison.Ordinal);
        Assert.Equal(migrated, AmpleMigration.Plan(migrated, Corpus.Spec, to: 2).Text);
    }

    [Fact]
    public void A_kit_line_with_a_name_and_a_version_in_braces_is_a_parameter()
    {
        BlockNode b = Built(2, "drums d at 1 for 1 {\n  kit 808 modern { version 2  crash classic { version 1 } }\n  pattern \"crash:x...\"\n}\n");
        Assert.Equal("808 modern { version 2  crash classic { version 1 } }", Value(b, "kit"));
        Assert.Empty(b.Sections);
        Assert.DoesNotContain(Parser.Parse(Song(2, "drums d at 1 for 1 {\n  kit 808 { version 1 }\n  pattern \"crash:x...\"\n}\n"), Corpus.Spec).Diagnostics,
            d => d.Severity == Severity.Error);
    }
}
