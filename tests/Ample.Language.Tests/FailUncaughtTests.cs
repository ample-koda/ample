namespace Ample.Language.Tests;

/// <summary>
/// From ample 4 a fail is not caught by a try in the process of an audio component (owner, 2026-12-21);
/// before it the fail is caught, with the warning AMP6023, and the migration writes a require.
/// </summary>
public sealed class FailUncaughtTests
{
    private const string Body = "  input audio: Audio\n  output audio: Audio\n  process {\n    try {\n      fail \"boom\"\n    } catch (e) {\n      warn e.message\n    }\n    emit audio\n  }\n}\n";

    private static string File(int ample, string body = Body) => $"ample {ample}\n\ncomponent koda.fx.test version 1.0.0 {{\n" + body;

    private static AudioGraph Graph(string text)
    {
        ComponentDefinition d = Assert.Single(Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false }).Components);
        return AudioGraphBuilder.Build(d, Corpus.Spec, new Dictionary<string, string>(StringComparer.Ordinal), 100);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Before_ample_4_the_fail_is_caught_and_the_build_says_so(int ample)
    {
        AudioGraph g = Graph(File(ample));
        Assert.DoesNotContain(g.Issues, i => i.Severity == Severity.Error);
        ComponentIssue warning = Assert.Single(g.Issues, i => i.Code == "AMP6023");
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Equal("boom", Assert.Single(g.Warnings).Message);
    }

    [Fact]
    public void From_ample_4_the_fail_is_not_caught()
    {
        AudioGraph g = Graph(File(4));
        Assert.Contains(g.Issues, i => i.Code == "AMP6002" && i.Severity == Severity.Error);
        Assert.DoesNotContain(g.Issues, i => i.Code == "AMP6023");
        Assert.Empty(g.Warnings);
    }

    [Fact]
    public void A_require_is_caught_in_every_version()
    {
        string body = Body.Replace("fail \"boom\"", "require false, \"boom\"", StringComparison.Ordinal);
        foreach (int ample in new[] { 3, 4 })
        {
            AudioGraph g = Graph(File(ample, body));
            Assert.DoesNotContain(g.Issues, i => i.Severity == Severity.Error);
            Assert.DoesNotContain(g.Issues, i => i.Code == "AMP6023");
            Assert.Equal("boom", Assert.Single(g.Warnings).Message);
        }
    }

    [Fact]
    public void The_migration_to_ample_4_writes_a_require_and_the_component_still_builds()
    {
        string old = File(3);
        string migrated = FailMigration.Rewrite(old, Corpus.Spec);
        Assert.Contains("require false, \"boom\"", migrated, StringComparison.Ordinal);
        Assert.DoesNotContain("fail \"boom\"", migrated, StringComparison.Ordinal);
        AudioGraph g = Graph(migrated.Replace("ample 3", "ample 4", StringComparison.Ordinal));
        Assert.DoesNotContain(g.Issues, i => i.Severity == Severity.Error);
        Assert.Equal("boom", Assert.Single(g.Warnings).Message);
    }

    [Fact]
    public void The_file_migration_carries_it_with_the_stamp()
    {
        ComponentMigrationPlan plan = ComponentFileMigration.Plan(File(3), Corpus.Spec);
        Assert.Contains("require false, \"boom\"", plan.Text, StringComparison.Ordinal);
        Assert.StartsWith("ample 4", plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fail_without_a_try_is_left_alone_by_the_migration()
    {
        string plain = File(3, Body.Replace("try {\n      fail \"boom\"\n    } catch (e) {\n      warn e.message\n    }", "fail \"boom\"", StringComparison.Ordinal));
        Assert.Equal(plain, FailMigration.Rewrite(plain, Corpus.Spec));
    }

    [Fact]
    public void A_fail_behind_a_branch_that_the_defaults_do_not_run_is_written_too()
    {
        string hidden = File(3, "  property special: Bool = false\n" + Body.Replace("fail \"boom\"", "if special {\n        fail \"boom\"\n      }", StringComparison.Ordinal));
        Assert.DoesNotContain("AMP6023", string.Join(' ', Graph(hidden).Issues.Select(i => i.Code)), StringComparison.Ordinal);
        string migrated = FailMigration.Rewrite(hidden, Corpus.Spec);
        Assert.Contains("require false, \"boom\"", migrated, StringComparison.Ordinal);
        Assert.DoesNotContain("fail \"boom\"", migrated, StringComparison.Ordinal);
    }

    [Fact]
    public void A_catch_that_reads_the_code_of_the_error_is_not_migrated()
    {
        string reads = File(3, Body.Replace("warn e.message", "warn e.code", StringComparison.Ordinal));
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => FailMigration.Rewrite(reads, Corpus.Spec));
        Assert.Contains("e.code", e.Message, StringComparison.Ordinal);
        Assert.Contains("AMP6005", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fail_in_a_block_the_migration_cannot_read_stops_it_instead_of_being_missed()
    {
        string loop = File(3, Body.Replace("fail \"boom\"", "for i in 0..3 {\n        fail \"boom\"\n      }", StringComparison.Ordinal));
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => FailMigration.Rewrite(loop, Corpus.Spec));
        Assert.Contains("Not migrated", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_process_that_cannot_be_read_and_has_a_try_stops_the_migration()
    {
        string broken = File(3, Body.Replace("emit audio", "emit audio |>", StringComparison.Ordinal));
        InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => FailMigration.Rewrite(broken, Corpus.Spec));
        Assert.Contains("cannot be read", e.Message, StringComparison.Ordinal);
    }
}
