using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The badge of a block that is not heard follows the severity of the song's message for it, and its hint names that message (Z17).</summary>
public sealed class BlockBadgesTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static AmpleDocument Song(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    // the worst of what the badge of the one block counts: its errors and warnings, and its not-heard messages on the header line
    private static Severity Worst(AmpleDocument doc, IEnumerable<Diagnostic> shown)
    {
        BlockNode r = Assert.Single(doc.Blocks);
        bool Mine(Diagnostic d) => d.Line >= r.Line + 1 && d.Line <= r.CloseLine + 1;
        return shown.Where(d => Mine(d) && (d.Severity != Severity.Info || d.Code is "L001" or "L007")).Min(d => d.Severity);
    }

    [Fact]
    public void The_badge_of_a_parsed_song_follows_its_not_heard_messages_and_names_them()
    {
        AmpleDocument doc = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic l001 = Assert.Single(doc.Diagnostics, d => d.Code == "L001");
        Severity worst = Worst(doc, doc.Diagnostics);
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
        Assert.Equal("i", BlockBadges.Mark(badge));
        Assert.Equal("L001: " + l001.Message, badge.Text);
    }

    [Fact]
    public void A_message_ignored_for_the_session_is_not_on_the_badge()
    {
        AmpleDocument doc = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic[] shown = [.. doc.Diagnostics.Where(d => d.Code != "L007")];   // what the Error List shows after L007 was ignored
        BlockGraph graph = BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, shown);
        Assert.DoesNotContain("L007", graph.Badges["r"].Text, StringComparison.Ordinal);
        Assert.Equal(Worst(doc, shown), graph.Badges["r"].Severity);
    }

    [Fact]
    public void A_message_of_another_block_with_the_name_in_its_text_is_not_matched()
    {
        AmpleDocument parsed = Song("reverb r {\n  mix 25\n}\n");
        Diagnostic other = new("L007", Severity.Error, 1, 1, 2, "\"r\" makes audio but never reaches the master.", string.Empty, null, null);   // the name, not the line
        Assert.Equal(BlockBadges.NotHeard, BlockBadges.For(parsed.Blocks, [other], ["r"])["r"].Text);
    }

    [Theory]
    [InlineData(Severity.Warning, "1")]
    [InlineData(Severity.Error, "1")]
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
        Assert.Equal(mark, BlockBadges.Mark(badge));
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

    // a song of three blocks; lines (1-based): 3 header of a, 4 body, 5 close, 6 empty, 7 header of b, 8 body, 9 close
    private const string Three = "reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 30\n}\n\nmaster m {\n  from a.audio\n  from b.audio\n}\n";

    private static Diagnostic Said(string code, Severity severity, int line) => new(code, severity, line, 1, 2, code + " said", string.Empty, null, null);

    [Fact]
    public void An_error_in_the_body_of_a_block_marks_that_card_red_with_its_count_and_message()
    {
        AmpleDocument doc = Song(Three);
        BlockNode b = doc.Blocks.Single(x => x.Name == "b");
        Diagnostic[] said = [Said("AMP1126", Severity.Error, b.Line + 2), Said("AMP5501", Severity.Error, b.CloseLine + 1)];
        IReadOnlyDictionary<string, BlockBadge> badges = BlockBadges.For(doc.Blocks, said, []);
        BlockBadge badge = Assert.Single(badges).Value;
        Assert.Equal("b", Assert.Single(badges).Key);
        Assert.Equal(Severity.Error, badge.Severity);
        Assert.Equal((2, 0), (badge.Errors, badge.Warnings));
        Assert.Equal("2", BlockBadges.Mark(badge));
        Assert.Equal("2 errors", badge.Summary);
        Assert.Equal("2 errors\nAMP1126: AMP1126 said\nAMP5501: AMP5501 said", badge.Text);
    }

    [Fact]
    public void A_warning_gives_an_amber_badge_and_an_error_wins_over_it()
    {
        AmpleDocument doc = Song(Three);
        BlockNode a = doc.Blocks.Single(x => x.Name == "a");
        BlockBadge warned = BlockBadges.For(doc.Blocks, [Said("W1", Severity.Warning, a.Line + 2)], [])["a"];
        Assert.Equal((Severity.Warning, 0, 1, "1", "1 warning"), (warned.Severity, warned.Errors, warned.Warnings, BlockBadges.Mark(warned), warned.Summary));
        Diagnostic[] both = [Said("W1", Severity.Warning, a.Line + 2), Said("E1", Severity.Error, a.Line + 2), Said("W2", Severity.Warning, a.Line + 1)];
        BlockBadge mixed = BlockBadges.For(doc.Blocks, both, [])["a"];
        Assert.Equal((Severity.Error, 1, 2, "1"), (mixed.Severity, mixed.Errors, mixed.Warnings, BlockBadges.Mark(mixed)));
        Assert.StartsWith("1 error, 2 warnings\nE1: ", mixed.Text, StringComparison.Ordinal);
        Assert.Equal("9+", BlockBadges.Mark(new BlockBadge(Severity.Warning, "x", 0, 12)));
    }

    [Fact]
    public void A_block_without_errors_or_warnings_has_no_badge_and_information_alone_gives_none()
    {
        AmpleDocument doc = Song(Three);
        BlockNode a = doc.Blocks.Single(x => x.Name == "a");
        Assert.Empty(BlockBadges.For(doc.Blocks, [], []));
        Assert.Empty(BlockBadges.For(doc.Blocks, [Said("I1", Severity.Info, a.Line + 2)], []));
    }

    [Fact]
    public void A_message_on_the_header_line_is_the_blocks_and_one_between_blocks_or_above_them_is_nobodys()
    {
        AmpleDocument doc = Song(Three);
        BlockNode a = doc.Blocks.Single(x => x.Name == "a"), b = doc.Blocks.Single(x => x.Name == "b");
        Assert.Equal(b.CloseLine + 2, Assert.Single(doc.Blocks, x => x.Line > b.Line).Line);   // one empty line between b and m
        Diagnostic header = Said("H", Severity.Warning, b.Line + 1);
        Diagnostic between = Said("X", Severity.Error, a.CloseLine + 2);   // the empty line after a's brace
        Diagnostic above = Said("Y", Severity.Error, 1);   // the composition line
        IReadOnlyDictionary<string, BlockBadge> badges = BlockBadges.For(doc.Blocks, [header, between, above], []);
        Assert.Equal(["b"], badges.Keys);
        Assert.Equal(1, badges["b"].Warnings);
        BlockNode[] byLine = [.. doc.Blocks.OrderBy(x => x.Line)];
        Assert.Same(b, BlockBadges.Owner(byLine, b.Line + 1));
        Assert.Same(b, BlockBadges.Owner(byLine, b.CloseLine + 1));
        Assert.Null(BlockBadges.Owner(byLine, b.CloseLine + 2));
        Assert.Null(BlockBadges.Owner(byLine, a.Line));   // the line above a's header
    }

    [Fact]
    public void A_block_that_is_not_closed_owns_the_lines_up_to_the_next_header()
    {
        BlockNode open = new() { Name = "open", Line = 2, CloseLine = -1 };
        BlockNode next = new() { Name = "next", Line = 10, CloseLine = 12 };
        Assert.Same(open, BlockBadges.Owner([open, next], 10));
        Assert.Same(next, BlockBadges.Owner([open, next], 11));
    }

    [Fact]
    public void A_parsed_song_with_too_many_oscillators_marks_the_synth_card_with_the_error()
    {
        AmpleDocument doc = Song("synth s {\n  osc 1 { wave saw }\n  osc 2 { wave saw }\n  osc 3 { wave saw }\n}\n");
        Diagnostic[] said = [Said("AMP1126", Severity.Error, doc.Blocks.Single().Line + 4)];   // the line of osc 3, as the limit check says it
        BlockGraph graph = BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, said);
        Assert.Equal(1, graph.Badges["s"].Errors);
        Assert.Contains("AMP1126: AMP1126 said", graph.Badges["s"].Text, StringComparison.Ordinal);
    }
}
