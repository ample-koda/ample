using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A closed group card adds up the badges of its blocks, and the hint of a badge goes beside its card, never over it.</summary>
public sealed class BoardGroupBadgesTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "reverb s {\n  mix 25\n}\n\nreverb hook {\n  mix 30\n}\n\nreverb calm {\n  mix 35\n}\n\nreverb out {\n  mix 40\n}\n";

    private const string Master = "\nmaster m {\n  from s.audio -> audio\n  from hook.audio -> audio\n  from calm.audio -> audio\n  from out.audio -> audio\n}\n";

    // connected: every block feeds the master, so none is "not heard"; else all four are
    private static (AmpleDocument Doc, BlockGraph Graph) Board(Func<AmpleDocument, Diagnostic[]> said, bool connected = true)
    {
        AmpleDocument doc = Parser.Parse(Song + (connected ? Master : string.Empty), Spec, new ParseOptions { RequireProjectLine = false });
        return (doc, BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, said(doc)));
    }

    private static int Body(AmpleDocument doc, string block) => doc.Blocks.Single(b => b.Name == block).Line + 2;

    private static Diagnostic D(string code, Severity severity, int line) => new(code, severity, line, 1, 2, code + " said", string.Empty, null, null);

    [Fact]
    public void A_closed_group_adds_up_the_errors_and_warnings_of_its_blocks_and_names_them()
    {
        (AmpleDocument doc, BlockGraph graph) = Board(
            d => [D("AMP1126", Severity.Error, Body(d, "s")), D("AMP5501", Severity.Error, Body(d, "hook")), D("W1", Severity.Warning, Body(d, "hook"))],
            connected: false);
        BlockGraph shown = BlockGroups.Shown(graph, [new BoardGroup("g1", "Lead", ["s", "hook", "calm"])], null);
        BlockBadge group = shown.Badges["g1"];
        Assert.Equal((Severity.Error, 2, 1, "2"), (group.Severity, group.Errors, group.Warnings, BlockBadges.Mark(group)));
        Assert.Equal("2 errors, 1 warning\ns: 1 error\nhook: 1 error, 1 warning\nAMP1126: AMP1126 said\nAMP5501: AMP5501 said\nW1: W1 said", group.Text);
        Assert.False(shown.Badges.ContainsKey("s"));   // the blocks are inside the closed card
        Assert.Equal(doc.Blocks.Count - 3 + 1, shown.Nodes.Count);
    }

    [Fact]
    public void A_group_with_only_warnings_is_amber_and_one_with_only_unheard_blocks_shows_the_i()
    {
        (_, BlockGraph warned) = Board(d => [D("W1", Severity.Warning, Body(d, "s"))]);
        BlockBadge amber = BlockGroups.Shown(warned, [new BoardGroup("g1", "Lead", ["s", "hook"])], null).Badges["g1"];
        Assert.Equal((Severity.Warning, "1", "1 warning\ns: 1 warning\nW1: W1 said"), (amber.Severity, BlockBadges.Mark(amber), amber.Text));
        (_, BlockGraph quiet) = Board(_ => [], connected: false);
        BlockBadge info = BlockGroups.Shown(quiet, [new BoardGroup("g1", "Lead", ["s", "hook"])], null).Badges["g1"];
        Assert.Equal((Severity.Info, "i"), (info.Severity, BlockBadges.Mark(info)));
        Assert.Equal($"s: {BlockBadges.NotHeard}\nhook: {BlockBadges.NotHeard}", info.Text);
        (_, BlockGraph clean) = Board(_ => []);
        Assert.False(BlockGroups.Shown(clean, [new BoardGroup("g1", "Lead", ["s", "hook"])], null).Badges.ContainsKey("g1"));
    }

    [Fact]
    public void An_open_group_shows_the_badges_of_its_own_cards_and_nothing_extra()
    {
        (_, BlockGraph graph) = Board(d => [D("E1", Severity.Error, Body(d, "s"))]);
        BlockGraph inside = BlockGroups.Shown(graph, [new BoardGroup("g1", "Lead", ["s", "hook"])], "g1");
        Assert.Equal(["s"], inside.Badges.Keys);
    }

    [Fact]
    public void The_hint_of_a_group_holds_at_most_twelve_lines()
    {
        (_, BlockGraph graph) = Board(d => [.. Enumerable.Range(0, 20).Select(i => D("E" + i, Severity.Error, Body(d, "s")))]);
        BlockBadge group = BlockGroups.Shown(graph, [new BoardGroup("g1", "Lead", ["s"])], null).Badges["g1"];
        string[] lines = group.Text.Split('\n');
        Assert.Equal(BlockBadges.GroupHintLines, lines.Length);
        Assert.Equal("…", lines[^1]);
        Assert.Equal(("20 errors", "9+"), (lines[0], BlockBadges.Mark(group)));
    }

    public static TheoryData<string, double, double> Places => new()
    {
        { "right", 100, 100 },      // room on the right
        { "left", 700, 100 },       // the card at the right edge of the view
        { "below", 300, 40 },       // no room on either side in a narrow view: under the card
        { "above", 300, 420 },      // no room on the sides or under it: over the top of the card
        { "right", 100, 560 },      // at the bottom edge: still beside the card, moved up into the view
        { "left", 700, -40 },       // partly above the view
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void The_hint_goes_beside_the_card_and_never_over_it(string side, double x, double y)
    {
        Size hint = new(300, 120);
        bool narrow = side is "below" or "above";
        Size view = narrow ? new Size(720, 600) : new Size(1000, 600);
        Rect card = narrow ? new Rect(x, y, 300, 140) : new Rect(x, y, 260, 140);
        if (narrow) card = new Rect(250, y, 300, 140);   // 250 + 300 + 8 + 300 > 720 and 250 - 8 - 300 < 2: no side fits
        Rect place = BlockGraphView.HintPlace(card, hint, view);
        Assert.False(place.IntersectsWith(card), $"{side}: the hint {place} lies over the card {card}");
        Assert.Equal(hint, place.Size);
        string got = place.Left >= card.Right ? "right" : place.Right <= card.Left ? "left" : place.Top >= card.Bottom ? "below" : "above";
        Assert.Equal(side, got);
        if (side is "right" or "left")
        {
            Assert.InRange(place.Top, 2, view.Height - hint.Height - 2);   // moved into the view
        }
    }

    [Fact]
    public void Without_room_anywhere_the_hint_goes_under_the_card_and_still_not_over_it()
    {
        Rect card = new(10, 10, 700, 560);
        Rect place = BlockGraphView.HintPlace(card, new Size(300, 120), new Size(720, 600));
        Assert.False(place.IntersectsWith(card));
        Assert.Equal(card.Bottom + 8, place.Top);
    }
}
