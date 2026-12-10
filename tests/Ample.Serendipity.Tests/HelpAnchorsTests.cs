using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>Q2: the help anchors of the Studio: codes and block types map to anchors of the help page, and only those are opened.</summary>
public sealed class HelpAnchorsTests
{
    [Theory]
    [InlineData("AMP5351", "AMP5351")]
    [InlineData("AMP0001", "AMP0001")]
    [InlineData("AMP535", null)]
    [InlineData("AMP53510", null)]
    [InlineData("amp5351", null)]
    [InlineData("AMP5351\n", null)]
    [InlineData("AMP5351#x", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_code_has_an_anchor_only_when_it_is_a_code(string? code, string? expected) => Assert.Equal(expected, HelpAnchors.ForCode(code));

    [Theory]
    [InlineData("midi-clip", "template-midi-clip")]
    [InlineData("Reverb", "template-reverb")]
    [InlineData("synth", "template-synth")]
    [InlineData("a/b", null)]
    [InlineData("../x", null)]
    [InlineData("x y", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_block_type_has_the_anchor_of_its_manual(string? type, string? expected) => Assert.Equal(expected, HelpAnchors.ForBlock(type));

    [Fact]
    public void A_code_is_found_in_a_line_and_only_anchors_of_ours_are_opened()
    {
        Assert.Equal((7, "AMP5351"), HelpAnchors.FindCode("space: AMP5351: gain is not a number"));
        Assert.Null(HelpAnchors.FindCode("space: rendered"));

        string root = Path.Combine(Path.GetTempPath(), "ample-help-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "docs", "help"));
            Assert.Null(HelpAnchors.Url(root, "AMP5351"));   // no help file: nothing to open
            File.WriteAllText(Path.Combine(root, "docs", "help", "help.html"), "<html></html>");
            string? url = HelpAnchors.Url(root, "AMP5351");
            Assert.NotNull(url);
            Assert.StartsWith("file:///", url, StringComparison.Ordinal);
            Assert.EndsWith("/docs/help/help.html#AMP5351", url, StringComparison.Ordinal);

            List<string> launched = [];
            Assert.True(HelpAnchors.Open(root, "template-midi-clip", u => { launched.Add(u); return true; }));
            Assert.Single(launched);
            foreach (string bad in new[] { "C:/Windows/System32/calc.exe", "https://example.com", "AMP5351/../x", "javascript:alert(1)", "template-", "x" })
            {
                Assert.False(HelpAnchors.Open(root, bad, u => { launched.Add(u); return true; }));
            }

            Assert.Single(launched);   // nothing but the one anchor went to the launcher
            Assert.False(HelpAnchors.Open(null, "AMP5351", u => true));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
