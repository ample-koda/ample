using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Removing one clip (a part of a block's placement) from the arrangement changes only that part of the header, and never the last one.</summary>
public sealed class TimelineEditsTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static string Song(string header) =>
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + header + " {\n  notes 1:0:1:60:96\n}\n";

    private static string? Remove(string header, int part)
    {
        string text = Song(header);
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        (string? next, string? error) = TimelineEdits.WithoutPart(doc, text, "c", part);
        return next is null ? "ERROR: " + error : next.Split('\n')[2];
    }

    [Theory]
    [InlineData("midi-clip c at 1 for 2, 5 for 2, 9 for 4", 0, "midi-clip c at 5 for 2, 9 for 4 {")]
    [InlineData("midi-clip c at 1 for 2, 5 for 2, 9 for 4", 1, "midi-clip c at 1 for 2, 9 for 4 {")]
    [InlineData("midi-clip c at 1 for 2, 5 for 2, 9 for 4", 2, "midi-clip c at 1 for 2, 5 for 2 {")]
    [InlineData("midi-clip c at 1 for 2 as verse, 5 for auto as chorus", 0, "midi-clip c at 5 for auto as chorus {")]
    [InlineData("midi-clip c at 1 for 2 as verse, 5 for auto as chorus", 1, "midi-clip c at 1 for 2 as verse {")]
    public void A_part_goes_with_its_name_and_one_comma(string header, int part, string expected) => Assert.Equal(expected, Remove(header, part));

    [Fact]
    public void The_last_part_of_a_block_is_never_removed()
    {
        Assert.StartsWith("ERROR: ", Remove("midi-clip c at 1 for 2", 0));
    }

    [Fact]
    public void A_part_that_is_not_there_is_refused()
    {
        Assert.StartsWith("ERROR: ", Remove("midi-clip c at 1 for 2, 5 for 2", 2));
        Assert.StartsWith("ERROR: ", Remove("midi-clip c at 1 for 2, 5 for 2", -1));
    }

    [Fact]
    public void The_result_still_parses_with_the_parts_that_are_left()
    {
        string text = Song("midi-clip c at 1 for 2 as verse, 5 for 2 as chorus, 9 for 4");
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        string next = TimelineEdits.WithoutPart(doc, text, "c", 1).Text!;
        BlockNode block = Parser.Parse(next, Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == "c");
        Assert.Equal([(1, 2, "verse"), (9, 4, "")], block.Parts.Select(p => (p.At, p.Length, p.Name)));
    }
}
