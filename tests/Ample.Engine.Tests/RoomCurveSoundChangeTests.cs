using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The migration window lists a delay or reverb with a curve on a float take (it follows the curve from ample 4), and leaves out what sounds the same: a 16-bit
/// song (its path always followed), a block without a curve and a block that writes its own word.
/// </summary>
public sealed class RoomCurveSoundChangeTests
{
    private static AmpleDocument Song(string songTakes, string lines) =>
        EngineRig.Parse("composition \"room\" { ample 3" + songTakes + "  tempo 120  master-seed 7 }\n"
            + "synth s {\n  wave saw\n}\n"
            + "reverb fx {\n  mix 40 %\n" + lines + "  from s.audio -> audio\n}\n"
            + "master final {\n  from fx.audio -> audio\n}\n");

    private static IEnumerable<(SoundChange Change, SoundChangeHit Hit)> Rows(AmpleDocument doc) =>
        SoundChanges.Rows(doc, RoomCurves.FollowsFrom).Where(r => r.Change.Key == "RoomCurves.FollowsFrom");

    [Fact]
    public void A_reverb_with_a_curve_on_a_float_take_is_listed()
    {
        (SoundChange _, SoundChangeHit hit) = Assert.Single(Rows(Song("", "  size auto(1:20, 2:90)\n")));
        Assert.Equal("fx", hit.Block);
        Assert.True(hit.Certain);
        Assert.Contains("size and decay", hit.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_distortion_with_a_mix_curve_on_a_float_take_is_listed()
    {
        AmpleDocument doc = EngineRig.Parse("composition \"room\" { ample 3  tempo 120  master-seed 7 }\n"
            + "synth s {\n  wave saw\n}\n"
            + "distortion fx {\n  mix auto(1:20, 2:90)\n  from s.audio -> audio\n}\n"
            + "master final {\n  from fx.audio -> audio\n}\n");
        (SoundChange _, SoundChangeHit hit) = Assert.Single(Rows(doc));
        Assert.Equal("fx", hit.Block);
        Assert.Contains("its mix", hit.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  takes 16", "  size auto(1:20, 2:90)\n")]   // the 16-bit path followed the curve in ample 3 already
    [InlineData("", "  size 70\n")]                            // no curve
    [InlineData("", "  size auto(1:20, 2:90)\n  curves ample-legacy-v0.3.0\n")]   // keeps the old reading
    [InlineData("", "  size auto(1:20, 2:90)\n  curves follow\n")]                // followed in ample 3 already
    public void What_sounds_the_same_is_not_listed(string songTakes, string lines)
    {
        Assert.Empty(Rows(Song(songTakes, lines)));
    }
}
