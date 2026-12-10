using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The badge of a block that is not heard follows the severity of the song's message for it, and its hint names that message (Z17).</summary>
public sealed class BlockBadgesTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Song(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    [Fact]
    public void The_badge_of_a_parsed_song_follows_its_not_heard_messages_and_names_them()
    {
        AmpleDocument doc = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic l001 = Assert.Single(doc.Diagnostics, d => d.Code == "L001");
        Severity worst = doc.Diagnostics.Where(d => d.Code is "L001" or "L007").Min(d => d.Severity);
        BlockGraph graph = BlockGraph.From(doc, Spec);
        Assert.Contains("r", graph.UnconnectedBlocks);
        BlockBadge badge = graph.Badges["r"];
        Assert.Equal(worst, badge.Severity);
        Assert.Contains("L001: " + l001.Message, badge.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_an_information_message_gives_an_information_badge_and_not_the_amber_mark()
    {
        AmpleDocument parsed = Song("reverb r {\n  mix 25\n}\n");
        BlockNode r = Assert.Single(parsed.Blocks);
        Diagnostic l001 = new("L001", Severity.Info, r.Line + 1, 1, 2, "The output of \"r\" is not used by any block.", string.Empty, null, null);
        BlockBadge badge = BlockBadges.For(parsed.Blocks, [l001], ["r"])["r"];
        Assert.Equal(Severity.Info, badge.Severity);   // the Error List has no warning: no amber "!"
        Assert.Equal("i", BlockBadges.Mark(badge.Severity));
        Assert.Equal("L001: " + l001.Message, badge.Text);
    }

    [Fact]
    public void A_message_ignored_for_the_session_is_not_on_the_badge()
    {
        AmpleDocument doc = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic[] shown = [.. doc.Diagnostics.Where(d => d.Code != "L007")];   // what the Error List shows after L007 was ignored
        BlockGraph graph = BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, shown);
        Assert.DoesNotContain("L007", graph.Badges["r"].Text, StringComparison.Ordinal);
        Assert.Equal(shown.Where(d => d.Code == "L001").Min(d => d.Severity), graph.Badges["r"].Severity);
    }

    [Fact]
    public void A_message_of_another_block_with_the_name_in_its_text_is_not_matched()
    {
        AmpleDocument parsed = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic other = new("L007", Severity.Error, 1, 1, 2, "\"r\" makes audio but never reaches the master.", string.Empty, null, null);   // the name, not the line
        Assert.Equal(BlockBadges.NotHeard, BlockBadges.For(parsed.Blocks, [other], ["r"])["r"].Text);
    }

    [Theory]
    [InlineData(Severity.Warning, "!")]
    [InlineData(Severity.Error, "!")]
    [InlineData(Severity.Info, "i")]
    public void The_badge_takes_the_severity_the_song_gives_the_message(Severity severity, string mark)
    {
        AmpleDocument parsed = Song("reverb r {\n  mix 25\n}\n");
        BlockNode r = Assert.Single(parsed.Blocks);
        AmpleDocument doc = new()
        {
            Blocks = parsed.Blocks,
            Diagnostics = [new Diagnostic("L001", severity, r.Line + 1, 1, 2, "The output of \"r\" is not used by any block.", string.Empty, null, null)],
        };
        BlockBadge badge = BlockBadges.For(doc.Blocks, doc.Diagnostics, ["r"])["r"];
        Assert.Equal(severity, badge.Severity);
        Assert.Equal(mark, BlockBadges.Mark(badge.Severity));
    }

    [Fact]
    public void Without_a_message_for_the_block_the_badge_is_information_with_the_plain_hint()
    {
        AmpleDocument parsed = Song("reverb r {\n  mix 25\n}\n");
        AmpleDocument doc = new()
        {
            Blocks = parsed.Blocks,
            Diagnostics = [new Diagnostic("L001", Severity.Warning, 999, 1, 2, "another block", string.Empty, null, null)],   // a message on another line
        };
        BlockBadge badge = BlockBadges.For(doc.Blocks, doc.Diagnostics, ["r"])["r"];
        Assert.Equal(Severity.Info, badge.Severity);
        Assert.Equal(BlockBadges.NotHeard, badge.Text);
    }

    [Fact]
    public void The_inside_of_a_group_keeps_the_badges_of_its_blocks()
    {
        BlockGraph graph = BlockGraph.From(Song("reverb r {\n  mix 25\n}\n\nreverb s {\n  mix 30\n}\n"), Spec);
        BlockGraph inside = graph.Only(new HashSet<string>(["r"], StringComparer.Ordinal));
        Assert.True(inside.Badges.ContainsKey("r"));
        Assert.False(inside.Badges.ContainsKey("s"));
    }
}
