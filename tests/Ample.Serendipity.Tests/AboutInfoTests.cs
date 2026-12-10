namespace Ample.Serendipity.Tests;

/// <summary>The About dialog shows the same facts as the web's About, and Copy details copies them.</summary>
public sealed class AboutInfoTests
{
    [Fact]
    public void The_rows_are_the_web_facts_in_order()
    {
        string[] labels = [.. AboutInfo.Rows("1.1").Select(r => r.Label)];
        Assert.Equal(["Version", "Built", "Studio started", "Runtime", "System", "Language spec", "This Studio"], labels);
        Assert.Equal("1.1", AboutInfo.Rows("1.1").Single(r => r.Label == "Language spec").Value);
        Assert.Equal("no project open", AboutInfo.Rows(null).Single(r => r.Label == "Language spec").Value);
    }

    [Fact]
    public void Copy_details_has_one_line_per_row()
    {
        IReadOnlyList<(string Label, string Value)> rows = AboutInfo.Rows("1.1");
        string[] lines = AboutInfo.CopyText(rows).Split(Environment.NewLine);
        Assert.Equal(rows.Count, lines.Length);
        Assert.StartsWith("Version: ", lines[0], StringComparison.Ordinal);
    }
}
