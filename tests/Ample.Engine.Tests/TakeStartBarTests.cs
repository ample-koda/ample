using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Where the take of a block starts on the song (BuildEngine.TakeStartBar), the rule the arrangement of the Studio reads its clip waveforms with:
/// a placed block is made from its first part, a block on the song's time from bar 1.
/// </summary>
public sealed class TakeStartBarTests
{
    private const string Song =
        "composition \"s\" { ample 2 tempo 120 master-seed 1 }\n\n"
        + "midi-clip hook at 13 for 8 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 13 for 8 {\n  from hook.notes -> notes\n}\n\n"
        + "synth pads at 1 for 32 {\n  from hook.notes -> notes\n}\n\n"
        + "synth twice at 5 for 4, 13 for 4 {\n  from hook.notes -> notes\n}\n\n"
        + "synth follower {\n  from hook.notes -> notes\n}\n\n"
        + "delay echo {\n  from lead.audio -> audio\n}\n\n"
        + "delay tail at 17 for 4 {\n  from lead.audio -> audio\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n  from pads.audio -> audio2\n  from twice.audio -> audio3\n  from echo.audio -> audio4\n  from tail.audio -> audio5\n}\n\n"
        + "reverb late at 9 for 4 {\n  from mix.audio -> audio\n}\n\n"
        + "master out {\n  from late.audio -> audio\n}\n";

    [Theory]
    [InlineData("lead", 13)]      // placed at bar 13: its take starts there
    [InlineData("pads", 1)]       // placed at bar 1
    [InlineData("twice", 5)]      // two parts: one take from the first part, the second part 8 bars into it
    [InlineData("hook", 13)]
    [InlineData("follower", 13)]  // not placed: the origin of the clip that feeds it
    [InlineData("echo", 13)]      // an effect after a placed synth keeps its origin
    [InlineData("tail", 17)]      // a placed effect reads its input moved to its own placement (InputShift): made from bar 17
    [InlineData("mix", 1)]        // a timeline block runs on the song's time
    [InlineData("late", 1)]       // placed, but fed by a mixer: on the song's time
    public void A_take_starts_at_the_origin_of_its_block_unless_it_runs_on_the_songs_time(string block, int bar)
    {
        AmpleDocument doc = Parser.Parse(Song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(bar, BuildEngine.TakeStartBar(doc, doc.Blocks.Single(b => b.Name == block)));
    }
}
