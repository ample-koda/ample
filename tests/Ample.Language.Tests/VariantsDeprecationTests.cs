namespace Ample.Language.Tests;

/// <summary>
/// The variants block builds nothing (a build has no renderer for it) and goes away with ample 4 (owner, 2026-12-17, plan/open-followups.md V1).
/// Every variants block gets the warning AMP2117 at its header line, in every ample version below 4. On main there is no such code.
/// </summary>
public sealed class VariantsDeprecationTests
{
    private const string Block = "variants candidates {\n  count 3\n  from source.audio -> block\n}\n\n";

    private const string Source = "synth source {\n  wave saw\n}\n\n";

    private static string Song(int version, string body) => $"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n{body}";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_variants_block_gives_one_warning_at_its_header_line_in_every_version_below_4(int version)
    {
        string text = Song(version, Source + Block);

        Diagnostic found = Assert.Single(Parser.Parse(text, Corpus.Spec).Diagnostics, d => d.Code == "AMP2117");

        Assert.Equal(Severity.Warning, found.Severity);
        Assert.Equal(Array.FindIndex(text.Split('\n'), l => l.StartsWith("variants ", StringComparison.Ordinal)) + 1, found.Line);
        Assert.Contains("deprecated", found.Message, StringComparison.Ordinal);
        Assert.Contains("ample 4", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_variants_blocks_give_two_warnings_one_each()
    {
        string text = Song(3, Source + Block + Block.Replace("candidates", "others", StringComparison.Ordinal));

        List<Diagnostic> found = [.. Parser.Parse(text, Corpus.Spec).Diagnostics.Where(d => d.Code == "AMP2117")];

        Assert.Equal(2, found.Count);
        Assert.NotEqual(found[0].Line, found[1].Line);
    }

    [Fact]
    public void A_song_without_a_variants_block_gives_no_such_warning()
    {
        Assert.DoesNotContain(Parser.Parse(Song(3, Source), Corpus.Spec).Diagnostics, d => d.Code == "AMP2117");
    }

    [Fact]
    public void The_code_is_a_warning_in_the_catalogue()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        using System.Text.Json.JsonDocument spec = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "spec", "diagnostics.json")));
        System.Text.Json.JsonElement entry = spec.RootElement.GetProperty("diagnostics").EnumerateArray()
            .Single(d => d.GetProperty("code").GetString() == "AMP2117");

        Assert.Equal("warning", entry.GetProperty("severity").GetString());
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("explanation").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("wrongExample").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("rightExample").GetString()));
    }
}
