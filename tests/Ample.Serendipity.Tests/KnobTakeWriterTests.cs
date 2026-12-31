using Ample.Language;
using Ample.Serendipity.Tests.Twins;

namespace Ample.Serendipity.Tests;

/// <summary>The knobs of a take as curves in a song: what the shared cases of the twins (knob-take-writer.json) do not hold. Pure, so it runs without a window.</summary>
public sealed class KnobTakeWriterTests
{
    // the web has the same numbers in web/lib/test/knob-take-writer.test.mjs
    [Fact]
    public void A_hair_back_in_time_does_not_cut_the_turn_in_two()
    {
        const string Song = "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\nsynth lead {\n  cutoff 800 Hz\n}\n";
        KnobLane lane = new("lead", "cutoff", [new KnobPoint(0, 1000, 0), new KnobPoint(4, 3000, 0), new KnobPoint(3.9999, 3000, 0), new KnobPoint(8, 3000, 0)]);
        string made = KnobTakeWriter.Into(Song, new SongEditContext(TwinSong.Spec, t => Parser.Parse(t, TwinSong.Spec), () => new ParseOptions()), [lane]).Text;
        Assert.Contains("cutoff auto(1:1000, 1.99:1000, 2:3000, 3:3000)", made, StringComparison.Ordinal);
    }
}
