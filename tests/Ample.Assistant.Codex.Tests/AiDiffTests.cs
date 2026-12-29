namespace Ample.Assistant.Codex.Tests;

/// <summary>The three-way merge both Studios use to put a proposal on top of what a person typed.</summary>
public sealed class AiDiffTests
{
    private const string Start = "a\nb\nc\nd\ne\n";

    [Theory]
    [InlineData(Start, "A\nb\nc\nd\ne\n", "a\nb\nc\nd\nE\n", "A\nb\nc\nd\nE\n")]   // each changed another line
    [InlineData(Start, Start, "a\nX\nc\nd\ne\n", "a\nX\nc\nd\ne\n")]   // only the proposal
    [InlineData(Start, "a\nX\nc\nd\ne\n", Start, "a\nX\nc\nd\ne\n")]   // only the person
    [InlineData(Start, "a\nX\nc\nd\ne\n", "a\nX\nc\nd\ne\n", "a\nX\nc\nd\ne\n")]   // both the same
    [InlineData(Start, "A\nb\nc\nd\ne", "a\nb\nc\nd\ne\nf\n", "A\nb\nc\nd\ne\nf")]   // a line at the end; no line end after it, as the person has it
    [InlineData(Start, "a\nX\nc\nd\ne\n", "a\nY\nc\nd\ne\n", null)]
    [InlineData("a\nb\nc", "A\nb\nc", "a\nb\nC", "A\nb\nC")]   // no line end at the end stays so
    [InlineData("a\nb\nc", "A\nb\nc", "a\nb\nC\n", "A\nb\nC\n")]   // the proposal ends its last line
    public void A_change_goes_on_top_of_what_the_person_changed(string start, string mine, string theirs, string? merged) =>
        Assert.Equal(merged, AiDiff.MergeInto(start, mine, theirs));

    [Fact]
    public void The_text_of_the_person_keeps_its_line_ends()
    {
        Assert.Equal("A\r\nb\r\nC\r\n", AiDiff.MergeInto("a\r\nb\r\nc\r\n", "A\r\nb\r\nc\r\n", "a\nb\nC\n"));
        Assert.Equal("a\r\nb\r\nc\r\n", AiDiff.MergeInto("a\r\nb\r\nc\r\n", "a\r\nb\r\nc\r\n", "a\nb\nc\n"));   // only other line ends: nothing changes
    }

    [Fact]
    public void Two_big_texts_with_nothing_in_common_are_compared_without_taking_the_memory()
    {
        string[] a = [.. Enumerable.Range(0, 20000).Select(i => "a" + i)], b = [.. Enumerable.Range(0, 20000).Select(i => "b" + i)];
        long before = GC.GetAllocatedBytesForCurrentThread();
        List<(int A, int B)> matches = AiDiff.Matches(["first", .. a, "last"], ["first", .. b, "last"]);
        Assert.Equal([(0, 0), (20001, 20001)], matches);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 200_000_000);   // every step whole was 320 KB, 1.3 GB in all
    }

    [Fact]
    public void The_matches_are_a_longest_common_run_of_lines()
    {
        Random random = new(5);
        for (int round = 0; round < 200; round++)
        {
            string[] a = [.. Enumerable.Range(0, random.Next(12)).Select(_ => "" + (char)('a' + random.Next(4)))];
            string[] b = [.. Enumerable.Range(0, random.Next(12)).Select(_ => "" + (char)('a' + random.Next(4)))];
            List<(int A, int B)> matches = AiDiff.Matches(a, b);
            Assert.All(matches, m => Assert.Equal(a[m.A], b[m.B]));
            Assert.All(matches.Zip(matches.Skip(1)), p => Assert.True(p.First.A < p.Second.A && p.First.B < p.Second.B));
            Assert.Equal(Longest(a, b), matches.Count);
        }
    }

    private static int Longest(string[] a, string[] b)
    {
        int[,] length = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
        {
            for (int j = b.Length - 1; j >= 0; j--) length[i, j] = a[i] == b[j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
        }

        return length[0, 0];
    }
}
