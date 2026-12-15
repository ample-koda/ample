namespace Ample.Language.Tests;

/// <summary>
/// Owner 2026-12-14: a component or module file must state its ample version on a line of its own, as a song does (AMP1118). The first fix writes
/// <c>ample 1</c>, the version such a file was read as until now (sound stays); the second writes the current version (sound may change; owner 2026-12-15).
/// </summary>
public sealed class FileVersionTests
{
    private const string Component = "component koda.t.twice version 1.0.0 current {\n  id \"t.twice\"\n  input Notes notes\n  output Notes notes\n  notes = notes\n}\n";

    private static AmpleDocument Check(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false, ComponentFile = true });

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        int last = fix.EndLine > 0 ? fix.EndLine : fix.Line;
        string head = lines[fix.Line - 1][..(fix.Col - 1)], tail = lines[last - 1][(fix.EndCol - 1)..];
        return string.Join('\n', [.. lines[..(fix.Line - 1)], head + fix.Text + tail, .. lines[last..]]);
    }

    [Fact]
    public void A_component_file_without_a_version_is_an_error_whose_first_fix_keeps_the_sound()
    {
        // the migration (sound stays) first, the current version alone second with its warning in the title
        Diagnostic e = Assert.Single(Check(Component).Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal(Severity.Error, e.Severity);
        Assert.Equal($"No ample version: write it on a line of its own ({AmpleVersions.Stated}).", e.Message);
        Assert.Equal($"Migrate to {AmpleVersions.Stated} (sound stays)", e.Fix!.Label);
        Assert.Equal(AmpleVersions.Stated + "\n" + Component, Apply(Component, e.Fix));   // a Notes component makes no block of its own: only the line
        Fix now = Assert.Single(e.Alternatives!);
        Assert.Equal($"Add {AmpleVersions.Stated} (sound may change)", now.Label);
        Assert.Equal(AmpleVersions.Stated + "\n" + Component, Apply(Component, now));
        Assert.DoesNotContain(Check(Apply(Component, now)).Diagnostics, d => d.Code == "AMP1118");
        Assert.DoesNotContain(Check(Apply(Component, e.Fix)).Diagnostics, d => d.Code == "AMP1118");
    }

    private const string Squeeze =
        "/** squeeze */\ncomponent koda.fx.squeeze version 1.0.0 current {\n  id \"t.squeeze\"\n  input audio: Audio\n  output audio: Audio\n"
        + "  process {\n    emit audio\n      |> compressor(ratio=40)\n      |> reverb(size=30%)\n  }\n}\n";

    [Fact]
    public void An_audio_component_file_is_migrated_by_writing_what_the_steps_change_into_its_calls()
    {
        Diagnostic e = Assert.Single(Check(Squeeze).Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal($"Migrate to {AmpleVersions.Stated} (sound stays)", e.Fix!.Label);
        Assert.Equal($"Add {AmpleVersions.Stated} (sound may change)", Assert.Single(e.Alternatives!).Label);
        string migrated = Apply(Squeeze, e.Fix);
        Assert.Equal(ComponentFileMigration.Plan(Squeeze, Corpus.Spec).Text, migrated);
        Assert.Equal(AmpleVersions.Current, AmpleVersions.OfFile(migrated));
        Assert.Contains("ratio=20", migrated, StringComparison.Ordinal);   // ample 1 cut 40 to the limit of the compressor
        Assert.Contains("|> reverb(size=30%)", migrated.Replace("size=30%, math=\"" + MathReading.Legacy + "\"", "size=30%", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(Check(migrated).Diagnostics, d => d.Code == "AMP1118");
        // migrated once: nothing more to write, and the file is not changed by a second run
        Assert.Equal(migrated, ComponentFileMigration.Plan(migrated, Corpus.Spec).Text);
        Assert.Empty(ComponentFileMigration.Plan(migrated, Corpus.Spec).Changes);
    }

    [Fact]
    public void A_migration_that_cannot_keep_the_sound_is_refused_and_the_first_fix_then_writes_ample_1()
    {
        // two calls of one processor in a statement: the steps cannot be told apart in the text
        string twice = Squeeze.Replace("|> reverb(size=30%)", "|> compressor(ratio=50)", StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => ComponentFileMigration.Plan(twice, Corpus.Spec));
        Diagnostic e = Assert.Single(Check(twice).Diagnostics, d => d.Code == "AMP1118");
        Assert.Equal("Add ample 1 (sound stays)", e.Fix!.Label);
        Assert.Equal($"Add {AmpleVersions.Stated} (sound may change)", Assert.Single(e.Alternatives!).Label);
    }

    private static SealState SealOf(string text)
    {
        ComponentDefinition d = Assert.Single(Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Components);
        return ComponentHashing.Check(d, ComponentHashing.DependenciesOf(d, Corpus.Spec, () => [])).State;
    }

    [Fact]
    public void A_sealed_component_keeps_its_seal_block_and_the_seal_is_invalid_after_the_migration()
    {
        // the migration never seals again or removes the seal: it writes the file, says so, and the seal no longer matches (Invalid, as for any edited component)
        Assert.False(ComponentFileMigration.Plan(Squeeze, Corpus.Spec).Sealed);
        ComponentEditResult sealedResult = ComponentEdits.Seal(Squeeze, "koda.fx.squeeze", null, Corpus.Spec);
        Assert.True(sealedResult.Ok, sealedResult.Message);
        Assert.Equal(SealState.Valid, SealOf(sealedResult.Text));
        ComponentMigrationPlan plan = ComponentFileMigration.Plan(sealedResult.Text, Corpus.Spec);
        Assert.True(plan.Sealed);
        Assert.Contains("seal", plan.Text[plan.Text.IndexOf("process", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Equal(SealState.Invalid, SealOf(plan.Text));
    }

    [Theory]
    [InlineData("ample 1\n")]
    [InlineData("ample 3\n")]
    public void A_component_file_with_a_version_line_is_not_flagged(string head)
    {
        Assert.DoesNotContain(Check(head + Component).Diagnostics, d => d.Code == "AMP1118");
    }

    [Fact]
    public void A_song_or_a_module_body_is_not_checked_as_a_component_file()
    {
        // only the checks of a component file on its own set ComponentFile; a song keeps its own rule (the composition line)
        Assert.DoesNotContain(Parser.Parse(Component, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Diagnostics, d => d.Code == "AMP1118");
    }

    [Fact]
    public void A_module_file_without_a_version_has_the_problem_and_one_with_it_does_not()
    {
        const string module = "module m version 1.0\noutput audio d.audio\ndrums d {\n}\n";
        Assert.Contains(ModuleDefinition.Parse(module).Problems, p => p.StartsWith("No ample version", StringComparison.Ordinal));
        Assert.DoesNotContain(ModuleDefinition.Parse("ample 1\n" + module).Problems, p => p.StartsWith("No ample version", StringComparison.Ordinal));
        Assert.Equal(2, ModuleDefinition.Parse("ample 2\n" + module).Ample);
    }
}
