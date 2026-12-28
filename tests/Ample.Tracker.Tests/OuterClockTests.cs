using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>The tempo of the song around a module: the same whole numbers as web/lib/test/tracker-outer-clock.test.mjs.</summary>
public class OuterClockTests
{
    private static readonly TrackerTempoPoint[] Map = [new(0, 0), new(22050, 22050), new(44100, 66151), new(1 << 25, (1 << 25) + 7)];

    [Theory]
    [InlineData(0, 0)]
    [InlineData(22049, 22049)]
    [InlineData(22051, 22052)]
    [InlineData(33333, 44616)]
    [InlineData(44100, 66151)]
    [InlineData(50000, 72047)]
    [InlineData(100000000, 99956297)]
    public void A_place_of_the_steady_time_has_its_frame(long steady, long frame) => Assert.Equal(frame, new OuterClock([.. Map]).At(steady));

    [Fact]
    public void A_pitch_that_goes_along_with_the_map_is_that_of_a_tape_at_the_tempo_of_the_place()
    {
        Assert.Equal(1, new OuterClock([.. Map]).RatioAt(22049));
        Assert.Equal(22050 / 44101.0, new OuterClock([.. Map]).RatioAt(22050));

        // half the tempo from the start is the same as both factors at a half: that oracle does not know the map
        TrackerPlayOptions slow = Songs.Options() with { TempoMap = [new(0, 0), new(1 << 25, 1 << 26)] };
        int heard = 0;
        foreach (string name in Songs.Names)
        {
            float[] mapped = Next(slow with { TempoMapMovesPitch = true });
            Songs.Same(Next(Songs.Options() with { TempoFactor = new Rational(1, 2), PitchFactor = new Rational(1, 2) }), mapped, name);
            if (!Next(slow).AsSpan().SequenceEqual(mapped)) heard++;

            float[] Next(TrackerPlayOptions options) => Songs.Next(new TrackerPlayer(Songs.Plan(name, options)), 40_000);
        }

        Assert.True(heard > 0, "it is heard");
    }

    /// <summary>The state holds what both clocks have saved up: the part of a frame of the modern tempo and the place in the steady time.</summary>
    /// <param name="modern">Whether the module has the modern tempo, whose ticks save a part of a frame.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_ticks_of_OpenMPT_the_rows_follow_the_map_and_a_state_goes_on(bool modern)
    {
        TrackerPlayOptions cut = Songs.Options() with { Ticks = TrackerTicks.OpenMpt, TempoFactor = new Rational(137, 125) };
        foreach (string name in Songs.Names)
        {
            TrackerModule module = Songs.Module(name);
            if (modern) module = module with { Profile = module.Profile with { Tempo = TempoMode.Modern } };
            TrackerPlan moved = Songs.Plan(module, cut with { TempoMap = [.. Map] });
            OuterClock map = new([.. Map]);
            foreach ((TrackerRowTime a, TrackerRowTime b) in TrackerTimeline.Rows(Songs.Plan(module, cut), CancellationToken.None).Zip(TrackerTimeline.Rows(moved, CancellationToken.None)))
            {
                Assert.InRange(b.Frame - map.At(a.Frame), -1, 1);
            }

            TrackerPlayer first = new(moved), second = new(moved);
            Songs.Next(first, 30_000);
            second.RestoreState(first.SaveState());
            Songs.Same(Songs.Next(first, 20_000), Songs.Next(second, 20_000), name);
            Assert.Equal(first.SaveState(), second.SaveState());
        }
    }

    [Fact]
    public void Points_that_do_not_rise_are_no_map()
    {
        Assert.True(OuterClock.IsPossible([]));
        Assert.True(OuterClock.IsPossible([.. Map]));
        Assert.False(OuterClock.IsPossible([new(0, 0)]));
        Assert.False(OuterClock.IsPossible([new(1, 0), new(2, 2)]));
        Assert.False(OuterClock.IsPossible([new(0, 0), new(2, 0)]));
        Assert.False(OuterClock.IsPossible([new(0, 0), new((1 << 26) + 1, 5)]));
    }
}
