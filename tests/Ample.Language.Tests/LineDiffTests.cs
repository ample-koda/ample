namespace Ample.Language.Tests;

/// <summary>The line diff of a migration keeps the longest common subsequence of lines, whatever the texts (review of #3065).</summary>
public sealed class LineDiffTests
{
    private static int Lcs(string[] a, string[] b)
    {
        int[,] t = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
        {
            for (int j = b.Length - 1; j >= 0; j--) t[i, j] = a[i] == b[j] ? t[i + 1, j + 1] + 1 : Math.Max(t[i + 1, j], t[i, j + 1]);
        }

        return t[0, 0];
    }

    [Fact]
    public void The_lines_that_stay_are_a_longest_common_subsequence_for_random_texts()
    {
        Random random = new(20261222);
        for (int round = 0; round < 400; round++)
        {
            int alphabet = 1 + random.Next(6);
            string[] a = [.. Enumerable.Range(0, random.Next(40)).Select(_ => "l" + random.Next(alphabet))], b = [.. Enumerable.Range(0, random.Next(40)).Select(_ => "l" + random.Next(alphabet))];
            List<(int Old, int New)> common = LineDiff.Common(a, b);
            Assert.Equal(Lcs(a, b), common.Count);
            Assert.All(common, p => Assert.Equal(a[p.Old], b[p.New]));
            Assert.Equal(common.OrderBy(p => p.Old).ToList(), common);
            Assert.Equal(common.Select(p => p.New).Order().ToList(), common.Select(p => p.New).ToList());
            Assert.Equal(common.Count, common.Select(p => p.Old).Distinct().Count());
        }
    }

    [Fact]
    public void A_text_of_a_hundred_thousand_lines_with_three_edits_is_diffed_without_a_table()
    {
        string[] a = [.. Enumerable.Range(0, 100_000).Select(i => "line " + i)];
        List<string> b = [.. a];
        b.Insert(50_000, "added");
        b.RemoveAt(20_000);
        b[90_000] = "changed";
        List<(int Old, int New)> common = LineDiff.Common(a, [.. b]);
        Assert.Equal(a.Length - 2, common.Count);   // one removed, one changed; the insertion is not in a
    }
}
