using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Z79: a send lasts as long as the longest of its inputs, as a mixer does, not 8 bars.</summary>
public sealed class BlockTimingSendTests
{
    private const string Song =
        "composition \"s\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip a at 1 for 2 {\n  notes 1:0:1:60:100\n}\n\n"
        + "midi-clip b at 1 for 3 {\n  notes 1:0:1:62:100\n}\n\n"
        + "send fx {\n  from a.notes -> audio1\n  from b.notes -> audio2\n}\n";

    [Fact]
    public void A_send_is_as_long_as_its_longest_input()
    {
        AmpleDocument doc = Parser.Parse(Song, EngineRig.Spec);
        BlockNode send = doc.Blocks.First(b => b.Type == "send");
        Assert.Equal(2, doc.Blocks.Count(b => b.Parts.Count > 0));   // the two clips are known blocks with parts
        Assert.Equal(3, BlockTiming.Bars(send, doc, []));
    }
}
