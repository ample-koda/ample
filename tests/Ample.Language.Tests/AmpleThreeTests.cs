namespace Ample.Language.Tests;

/// <summary>AMPLE 3 (owner, 2026-12-13): the version bump, the steps from ample 2 (also for blocks with sections) and the first step, the delay-llama limit.</summary>
public sealed class AmpleThreeTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";
    private const string Llama = "midi-clip n at 1 for 1 {\n  bars 1\n  notes 1:0:4:84:127\n}\n\ndelay-llama v at 1 for 1 {\n  gain -6 dB\n  from n.notes -> notes\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static BlockNode Block(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name);

    [Fact]
    public void Stamp_writes_the_current_version()
    {
        Assert.Equal("ample " + AmpleVersions.Current, AmpleVersions.Stated);
        Assert.Equal($"composition \"x\" {{ ample {AmpleVersions.Current}  tempo 100  master-seed 1 }}", AmpleMigration.Stamp("composition \"x\" { ample 2  tempo 100  master-seed 1 }"));
    }

    [Fact]
    public void A_block_with_sections_reads_as_at_least_ample_2_and_else_as_its_song()
    {
        const string Distortion = "distortion d at 1 for 1 {\n  saturation { model ample }\n  drive 40\n}\n";
        Assert.Equal(2, AmpleVersions.OfBlock(Block(Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + Distortion), "d"), 1));
        Assert.Equal(2, AmpleVersions.OfBlock(Block(Parse(Head2 + Distortion), "d"), 2));
        Assert.Equal(3, AmpleVersions.OfBlock(Block(Parse(Head3 + Distortion), "d"), 3));
        Assert.Equal(2, AmpleVersions.OfBlock(Block(Parse(Head2 + Llama), "v"), 2));
    }

    [Fact]
    public void A_step_from_ample_2_reaches_a_block_with_sections_and_a_step_from_ample_1_does_not()
    {
        HashSet<string> types = new(StringComparer.Ordinal) { "distortion" };
        static BlockNode Add(BlockNode b, string name) => AmpleVersions.WithParameters(b, [.. b.Parameters, new Parameter(name, "x", b.Line)]);
        UpgradeStep[] steps = [new(1, "one", types, b => Add(b, "from-one")), new(2, "two", types, b => Add(b, "from-two"))];
        BlockNode sections = Block(Parse(Head2 + "distortion d at 1 for 1 {\n  saturation { model ample }\n}\n"), "d");
        BlockNode flat = Block(Parse(Head2 + "distortion d at 1 for 1 {\n  drive 40\n}\n"), "d");

        BlockNode fromOne = AmpleVersions.UpgradeBlock(sections, 1, steps);
        Assert.DoesNotContain(fromOne.Parameters, p => p.Name == "from-one");
        Assert.Contains(fromOne.Parameters, p => p.Name == "from-two");
        Assert.Contains(AmpleVersions.UpgradeBlock(flat, 1, steps).Parameters, p => p.Name == "from-one");

        // the whole song: an ample 2 song with sections carried by ForBuild with the step from 2
        AmpleDocument built = AmpleVersions.ForBuild(Parse(Head2 + "distortion d at 1 for 1 {\n  saturation { model ample }\n}\n"), steps);
        Assert.Contains(Block(built, "d").Parameters, p => p.Name == "from-two");
    }

    [Theory]
    [InlineData(null, 1, true)]
    [InlineData(null, 2, true)]
    [InlineData(null, 3, false)]
    [InlineData("clean", 2, false)]
    [InlineData("\"clean\"", 1, false)]
    [InlineData("ample-legacy-v0.2.2", 3, true)]
    [InlineData("ample-legacy-v0.2.2  # the old sound", 3, true)]
    [InlineData("clean\t# c", 2, false)]
    public void The_limit_of_a_llama_follows_its_line_else_its_version(string? written, int version, bool knee) =>
        Assert.Equal(knee, LlamaLimit.IsLegacy(written, version));

    [Fact]
    public void An_ample_2_llama_plays_the_knee_and_an_ample_3_llama_is_clean()
    {
        AmpleDocument two = Parse(Head2 + Llama), three = Parse(Head3 + Llama);
        Assert.True(LlamaLimit.IsLegacy(Block(two, "v"), AmpleVersions.Of(two)));
        Assert.False(LlamaLimit.IsLegacy(Block(three, "v"), AmpleVersions.Of(three)));
        // carried for the build: the step writes the word, so the reading does not depend on the song line any more
        AmpleDocument built = AmpleVersions.ForBuild(two);
        Assert.Equal(LlamaLimit.Legacy, Block(built, "v").Parameters.Single(p => p.Name == "limit").Value);
        Assert.True(LlamaLimit.IsLegacy(Block(built, "v"), AmpleVersions.Current));
    }

    [Fact]
    public void Migrating_an_ample_2_song_writes_the_knee_into_every_llama_also_one_that_is_off_and_keeps_a_written_limit()
    {
        string text = Head2 + Llama
            + "\ndelay-llama off at 1 for 1 {\n  enabled off\n  from n.notes -> notes\n}\n"
            + "\ndelay-llama set at 1 for 1 {\n  limit clean\n  from n.notes -> notes\n}\n";
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3 (the llama knee)
        Assert.Equal(2, plan.From);
        Assert.Equal(3, plan.To);
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(3, after.Project!.Ample);
        Assert.Equal(LlamaLimit.Legacy, Block(after, "v").Parameters.Single(p => p.Name == "limit").Value);
        Assert.Equal(LlamaLimit.Legacy, Block(after, "off").Parameters.Single(p => p.Name == "limit").Value);   // switched on again, it keeps the knee
        Assert.Equal("clean", Block(after, "set").Parameters.Single(p => p.Name == "limit").Value);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        // the same sound: every llama reads the same limit before and after
        AmpleDocument before = Parse(text);
        foreach (string name in new[] { "v", "off", "set" })
        {
            Assert.Equal(LlamaLimit.IsLegacy(Block(before, name), 2), LlamaLimit.IsLegacy(Block(after, name), 3));
        }
    }

    [Fact]
    public void An_ample_2_song_with_a_llama_gets_the_note_with_the_migration_and_one_without_gets_nothing()
    {
        Diagnostic note = Assert.Single(Parse(Head2 + Llama).Diagnostics, d => d.Code == "AMP1150");
        Assert.Equal(Severity.Info, note.Severity);
        Assert.Equal("Migrate to ample " + AmpleVersions.Current, note.Fix!.Label);
        Assert.Contains("limit " + LlamaLimit.Legacy, note.Fix.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(Head2 + "midi-clip n at 1 for 1 {\n  bars 1\n}\n").Diagnostics, d => d.Code is "AMP1150" or "AMP1133" or "AMP1118");
        Assert.DoesNotContain(Parse(Head3 + Llama).Diagnostics, d => d.Code is "AMP1150" or "AMP1133" or "AMP1118");
        Assert.Single(Parse("composition \"x\" { ample 1  tempo 100  master-seed 1 }\n").Diagnostics, d => d.Code == "AMP1133");
    }

    [Fact]
    public void The_writing_note_of_an_ample_2_song_names_the_llama_step()
    {
        string note = AmpleVersions.WritingNote(Head2 + Llama)!;
        Assert.Contains("The song is ample 2; the current version is " + AmpleVersions.Current, note, StringComparison.Ordinal);
        Assert.Contains("delay-llama", note, StringComparison.Ordinal);
        Assert.DoesNotContain("delay-llama", AmpleVersions.WritingNote(Head3 + Llama) ?? string.Empty, StringComparison.Ordinal);   // an ample 3 song has no llama step left
    }
}
