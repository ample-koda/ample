using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The pure step that deletes the variants block for ample 4 (owner, 2026-12-17). It is not registered in <see cref="AmpleVersions.Steps"/> (there is no
/// ample 4 yet), so these tests call it directly. Every test fails on main: the function does not exist there.
/// </summary>
public sealed class VariantsBlockRemovalTests
{
    private const string Block = "variants candidates {\n  count 3\n  from source.audio -> block\n}\n\n";

    private const string Head = "composition \"t\" { ample 3  tempo 120  master-seed 1 }\n\nsynth source {\n  wave saw\n}\n\n";

    private static string TemplateExample()
    {
        string path = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec", "templates", "variants.json");
        using JsonDocument template = JsonDocument.Parse(File.ReadAllText(path));
        return template.RootElement.GetProperty("example").GetString()!;
    }

    [Fact]
    public void The_example_of_the_template_loses_its_block_and_the_master_reads_what_fed_it()
    {
        string example = TemplateExample();

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(example, "variants.amplet");

        Assert.Empty(reports);
        Assert.DoesNotContain("variants candidates", text, StringComparison.Ordinal);
        Assert.DoesNotContain("candidates", text, StringComparison.Ordinal);
        Assert.Contains("  from source.audio -> audio\n", text, StringComparison.Ordinal);
        Assert.Equal(example.Replace(Block, string.Empty, StringComparison.Ordinal).Replace("candidates.pick", "source.audio", StringComparison.Ordinal), text);
    }

    [Fact]
    public void Two_links_from_the_pick_are_both_connected_to_the_source_and_the_rest_of_the_line_stays()
    {
        string song = Head + Block + "mixer mix {\n  from candidates.pick -> audio1\n}\n\nmaster out {\n  tail off\n  from candidates.pick -> audio\n}\n";

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Empty(reports);
        Assert.Equal(Head + "mixer mix {\n  from source.audio -> audio1\n}\n\nmaster out {\n  tail off\n  from source.audio -> audio\n}\n", text);
    }

    [Fact]
    public void A_hash_inside_a_string_is_text_and_does_not_hide_the_closing_brace()
    {
        string song = Head + "variants candidates {\n  from source.audio -> block\n  label \"take #1\" }\n\nmixer mix {\n  from candidates.pick -> audio1\n}\n";

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Empty(reports);
        Assert.Equal(Head + "mixer mix {\n  from source.audio -> audio1\n}\n", text);
    }

    [Fact]
    public void A_real_comment_still_hides_a_brace_after_it()
    {
        string song = Head + "variants candidates {\n  from source.audio -> block  # } not the end\n}\n\nmixer mix {\n  from candidates.pick -> audio1\n}\n";

        (string text, _) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Equal(Head + "mixer mix {\n  from source.audio -> audio1\n}\n", text);
    }

    [Fact]
    public void A_link_that_names_the_block_without_its_output_is_connected_too()
    {
        string song = Head + Block + "master out {\n  from candidates -> audio\n}\n";

        (string text, _) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Equal(Head + "master out {\n  from source.audio -> audio\n}\n", text);
    }

    [Fact]
    public void A_block_with_no_input_is_deleted_and_each_pick_link_is_reported_by_file_and_line_and_left()
    {
        string song = Head + "variants candidates {\n  count 3\n}\n\nmixer mix {\n  from candidates.pick -> audio1\n}\n\nmaster out {\n  from candidates.pick -> audio\n}\n";

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song, "a.amplet");

        Assert.DoesNotContain("variants candidates", text, StringComparison.Ordinal);
        Assert.Equal(2, reports.Count);
        string[] lines = text.Split('\n');
        Assert.All(reports, r =>
        {
            Assert.Equal("a.amplet", r.File);
            Assert.Equal(r.Text, lines[r.Line - 1].Trim());   // the line in the returned text
            Assert.Contains("candidates.pick", r.Text, StringComparison.Ordinal);
        });
        Assert.Equal(Array.FindIndex(lines, l => l.EndsWith("-> audio1", StringComparison.Ordinal)) + 1, reports[0].Line);
        Assert.Equal(Array.FindIndex(lines, l => l.EndsWith("-> audio", StringComparison.Ordinal)) + 1, reports[1].Line);
        Assert.Equal(2, lines.Count(l => l.Contains("candidates.pick", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_song_without_a_variants_block_comes_back_unchanged_with_no_report()
    {
        string song = Head + "master out {\n  from source.audio -> audio\n}\n# a variants word in a comment\n";

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Same(song, text);
        Assert.Empty(reports);
    }

    [Fact]
    public void Line_endings_are_kept_and_a_block_on_one_line_is_deleted()
    {
        string song = (Head + "variants candidates { count 3 }\n\nmaster out {\n  from candidates.pick -> audio\n}\n").Replace("\n", "\r\n", StringComparison.Ordinal);

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.DoesNotContain("variants", text, StringComparison.Ordinal);
        Assert.Contains("\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Single(reports);   // no input: left and reported
    }

    [Fact]
    public void A_variants_block_that_reads_another_pick_follows_the_chain_in_either_order()
    {
        string song = Head + "variants first {\n  from source.audio -> block\n}\n\nvariants second {\n  from first.pick -> block\n}\n\nmaster out {\n  from second.pick -> audio\n}\n";

        (string text, IReadOnlyList<VariantsLinkReport> reports) = VariantsBlockRemoval.RemoveVariantsBlocks(song);

        Assert.Empty(reports);
        Assert.Equal(Head + "master out {\n  from source.audio -> audio\n}\n", text);
    }
}
