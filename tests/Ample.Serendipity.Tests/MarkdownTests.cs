using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Documents;

namespace Ample.Serendipity.Tests;

/// <summary>The Markdown of an answer: what is drawn, and what stays as it was written.</summary>
public sealed class MarkdownTests
{
    private static string Parts(string text) => string.Join("|", Markdown.Read(text).SelectMany(b => b.Parts)
        .Select(p => (p.Bold ? "b:" : string.Empty) + (p.Italic ? "i:" : string.Empty) + (p.Code ? "c:" : string.Empty) + p.Text));

    [Theory]
    [InlineData("All in `stereo_mix`, a limiter at **-2 dB**.", "All in |c:stereo_mix|, a limiter at |b:-2 dB|.")]
    [InlineData("**`gain`** is *very* loud", "b:c:gain| is |i:very| loud")]
    [InlineData("[song.amplet](song.amplet:3) and more", "song.amplet and more")]
    [InlineData("2 * 3 * 4 and my_long_name", "2 * 3 * 4 and my_long_name")]
    [InlineData("an open **mark and `another", "an open **mark and `another")]
    [InlineData("`a ** b` ** c", "c:a ** b| ** c")]
    [InlineData("first\nsecond", "first\nsecond")]
    public void Marks_are_drawn_and_what_is_no_mark_stays(string text, string parts) => Assert.Equal(parts, Parts(text));

    [Fact]
    public void Headings_lists_tables_and_code_are_blocks_of_their_own()
    {
        IReadOnlyList<MarkdownBlock> read = Markdown.Read("## Bass\nLow.\n- one\n  - two\n1. three\n```\n- no item\n```\n| a | b |\n|---|---|\nEnd");
        Assert.Equal(["h", "p", "item", "item", "item", "code", "code", "p"], read.Select(b => b.Kind));
        Assert.Equal([("•", 0), ("•", 1), ("1.", 0)], read.Where(b => b.Kind == "item").Select(b => (b.Mark, b.Level)));
        Assert.Equal("- no item", read[5].Parts[0].Text);
    }

    // a screen reader takes hold of the box once and reads it again after every answer
    [Fact]
    public void A_screen_reader_reads_the_answer_of_now() => WpfThread.Run(() =>
    {
        MarkdownBox box = new() { Text = "First." };
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(box);
        ITextProvider reader = (ITextProvider)peer.GetPattern(PatternInterface.Text);
        Assert.Equal("First.", reader.DocumentRange.GetText(-1).Trim());
        box.Text = "Set `gain` to **-2 dB**.";
        Assert.Equal("Set gain to -2 dB.", reader.DocumentRange.GetText(-1).Trim());
    });

    [Fact]
    public void Koda_and_the_Assistant_show_the_words_without_the_marks() => WpfThread.Run(() =>
    {
        const string answer = "All in `stereo_mix`, at **-2 dB**.\n\n- one";
        FlowDocument document = Markdown.Document(answer);
        Assert.Equal("All in stereo_mix, at -2 dB.\r\n•\tone", new TextRange(document.ContentStart, document.ContentEnd).Text.Trim());
    });
}
