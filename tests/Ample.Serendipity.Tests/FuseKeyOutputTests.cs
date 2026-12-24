using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>A key input (a sidechain) names an output of a block, and the live chain plays that output, as the build does.</summary>
public sealed class FuseKeyOutputTests
{
    private static readonly SpecData Spec = SpecRoot.At(RepoRoot.Folder).LoadSpecData();

    private static FusePlan KeyOf(string key)
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"key\" { ample 3  tempo 120  master-seed 1 }\n\nsequencer drum {\n}\n\nsynth lead {\n}\n\nvolume soft {\n  gain -3 dB\n  from drum.lane3 -> audio\n}\n\n"
            + $"compressor duck {{\n  from lead.audio -> audio\n  from {key} -> key\n}}\n\nmaster out {{\n  from duck.audio -> audio\n}}\n", Spec);
        return FusePlan.For(doc, Spec, "duck")!.Keys!["duck"];
    }

    [Theory]
    [InlineData("lane2", "lane2")]
    [InlineData("lane7", "lane7")]
    [InlineData("audio", "mix")]   // the name of the main sound inside the engine
    public void The_key_plays_the_output_that_its_line_names(string output, string plays)
    {
        FusePlan key = KeyOf("drum." + output);
        Assert.Equal(("drum", plays), (key.Source, key.SourceOutput));
    }

    [Fact]
    public void Behind_a_live_block_the_key_plays_what_that_block_reads()
    {
        FusePlan key = KeyOf("soft.audio");
        Assert.Equal(["soft"], key.Live);
        Assert.Equal(("drum", "lane3"), (key.Source, key.SourceOutput));
    }
}
