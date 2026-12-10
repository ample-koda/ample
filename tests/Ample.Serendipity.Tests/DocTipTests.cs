namespace Ample.Serendipity.Tests;

/// <summary>The help of a hover read into blocks with a kind badge, as the web doc tip shows it.</summary>
public sealed class DocTipTests
{
    [Fact]
    public void Code_blocks_lists_and_paragraphs_with_code_and_bold_are_read_as_the_web_reads_them()
    {
        string markdown = "```ample\nhelper swing(Int amount) -> Notes\n```\nMoves every **second** note by `amount` ticks.\n\n- `amount`: how far\n- **default** 0";
        IReadOnlyList<DocBlock> blocks = DocTip.Blocks(markdown);
        Assert.Equal(["code", "p", "list"], blocks.Select(b => b.Kind));
        Assert.Equal("helper swing(Int amount) -> Notes", blocks[0].Text);
        Assert.Equal([new DocPart("Moves every "), new DocPart("second", Bold: true), new DocPart(" note by "), new DocPart("amount", Code: true), new DocPart(" ticks.")],
            blocks[1].Parts);
        Assert.Equal(2, blocks[2].Items.Count);
        Assert.Equal(new DocPart("amount", Code: true), blocks[2].Items[0][0]);
    }

    [Theory]
    [InlineData("helper (pure)", "helper (pure)", 0)]
    [InlineData("Built in.", "Built in", 0)]
    [InlineData("dynamic helper: reads the clock", "dynamic helper", 1)]
    [InlineData("constant", "constant", 0)]
    public void The_kind_of_the_thing_becomes_a_badge(string kindLine, string badge, int rest)
    {
        DocTipContent content = DocTip.Read("```\nx\n```\n" + kindLine);
        Assert.Equal(badge, content.Badge);
        Assert.Equal(1 + rest, content.Blocks.Count);
    }

    [Fact]
    public void A_paragraph_that_only_starts_like_a_kind_is_not_a_badge()
    {
        DocTipContent content = DocTip.Read("constant values never change during a build.");
        Assert.Null(content.Badge);
        Assert.Single(content.Blocks);
    }

    private static readonly Ample.Language.TemplateSpec Filter = new("filter", "Filter", "effect", "1.0", false, null,
        [new("audio", "audio", true), new("render", "render", false), new("in", "audio", false)],
        [new("audio", "audio", true)],
        new Dictionary<string, string> { ["type"] = "lowpass", ["cutoff"] = "1000" }, new Dictionary<string, Ample.Language.TemplateParameterSpec>(),
        "Removes the highs (**lowpass**) of a sound.");

    [Fact]
    public void The_one_line_help_of_a_block_becomes_a_title_a_badge_and_rows_of_ports_and_parameters()
    {
        string markdown = "kc_filter3: Filter (filter, version 1.0). Removes the highs (**lowpass**) of a sound. Inputs: audio:audio. Outputs: audio:audio."
            + "\n\nShapes the kick.";
        DocTipContent? tip = DocTip.ForBlockType(markdown, new Dictionary<string, Ample.Language.TemplateSpec> { ["filter"] = Filter });
        Assert.NotNull(tip);
        Assert.Equal(("Filter", "kc_filter3", "filter 1.0"), (tip!.Title, tip.Name, tip.Badge));
        Assert.Equal(["Removes the highs (", "lowpass", ") of a sound."], tip.Blocks[0].Parts.Select(p => p.Text));
        Assert.Equal("Shapes the kick.", tip.Blocks[1].Parts[0].Text);
        Assert.Equal(["Inputs", "Outputs", "Parameters"], tip.Facts!.Select(f => f.Label));
        Assert.Equal(["audio", "render", "in (audio)"], tip.Facts![0].Items);
        Assert.Equal(["type lowpass", "cutoff 1000"], tip.Facts[2].Items);
        // the block type alone (no name), and help that is not about a block type
        Assert.Null(DocTip.ForBlockType("Filter (filter, version 1.0). Removes. Inputs: none. Outputs: none.", new Dictionary<string, Ample.Language.TemplateSpec> { ["filter"] = Filter })!.Name);
        Assert.Null(DocTip.ForBlockType("constant", new Dictionary<string, Ample.Language.TemplateSpec> { ["filter"] = Filter }));
        Assert.Null(DocTip.ForBlockType("Other (filter, version 1.0). x", new Dictionary<string, Ample.Language.TemplateSpec> { ["filter"] = Filter }));
    }
}
