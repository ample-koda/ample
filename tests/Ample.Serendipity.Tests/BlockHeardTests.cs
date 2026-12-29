using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A block of notes that is played on its own is heard through the instrument that reads it.</summary>
public sealed class BlockHeardTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 4 {\n  notes 1:0:1:60:90\n}\n"
        + "transpose up {\n  semitones 12\n  from n.notes -> notes\n}\nsynth lead at 1 for 4 {\n  from up.notes -> notes\n}\n"
        + "midi-clip alone at 1 for 4 {\n  notes 1:0:1:60:90\n}\nmaster out {\n  from lead.audio -> audio\n}\n";

    [Theory]
    [InlineData("n", "lead")]
    [InlineData("up", "lead")]
    [InlineData("lead", "lead")]
    [InlineData("out", "out")]
    [InlineData("alone", null)]
    [InlineData("unknown", "unknown")]
    public void The_block_that_sounds(string asked, string? heard)
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        Assert.Equal(heard, BlockHeard.Of(Parser.Parse(Song, spec), spec, asked));
    }
}
