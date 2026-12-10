namespace Ample.Serendipity.Tests;

/// <summary>The frame loop (UI-LAG), the glow's reading of the music, and the play bar interpolation.</summary>
public sealed class UiFrameLoopTests
{
    private const long Frame60 = TimeSpan.TicksPerSecond / 60;

    [Fact]
    public void Frame_callbacks_run_every_frame_and_the_data_tick_runs_at_24_hz()
    {
        long now = 0;
        UiFrameLoop loop = new(() => now);
        int frames = 0, data = 0;
        loop.OnFrame(() => frames++);
        loop.OnData(() => data++);
        for (int i = 0; i < 600; i++)   // ten seconds of 60 fps frames
        {
            loop.Frame();
            now += Frame60;
        }

        Assert.Equal(600, frames);
        Assert.InRange(data, (UiFrameLoop.DataHz * 10) - 3, (UiFrameLoop.DataHz * 10) + 3);   // 24 a second on average, though a frame is 16.7 ms and the interval 41.7 ms
        Assert.Equal(24, UiFrameLoop.DataHz);
    }

    [Fact]
    public void A_data_tick_that_uses_its_budget_leaves_the_rest_for_the_next_tick_and_none_is_starved()
    {
        long now = 0;
        UiFrameLoop loop = new(() => now);
        List<string> ran = [];
        loop.OnData(() => { ran.Add("a"); now += TimeSpan.TicksPerMillisecond * 9; });   // a slow step: the budget of 8 ms is gone after it
        loop.OnData(() => ran.Add("b"));
        loop.OnData(() => ran.Add("c"));
        loop.Frame();   // first tick: a runs, the budget is used, b and c wait
        Assert.Equal(["a"], ran);
        Assert.Equal(2, loop.Deferred);
        now += UiFrameLoop.DataInterval.Ticks;
        loop.Frame();   // the next tick starts with b, not with a
        Assert.Equal(["a", "b", "c"], ran.Take(3));
        Assert.Equal(2, loop.DataTicks);
    }

    [Fact]
    public void The_loop_is_off_until_it_is_started_and_stops_again()
    {
        UiFrameLoop loop = new();
        PlayClock clock = new(loop);
        Assert.False(clock.IsEnabled);
        clock.Start();
        Assert.True(clock.IsEnabled);
        clock.Stop();
        Assert.False(clock.IsEnabled);
    }

    [Theory]
    [InlineData(0.0, 120, 4, 0, 0.0, true)]
    [InlineData(0.25, 120, 4, 0, 0.5, true)]      // half a beat in: at 120 bpm a beat is 0.5 s
    [InlineData(0.5, 120, 4, 1, 0.0, false)]
    [InlineData(2.0, 120, 4, 4, 0.0, true)]       // the first beat of the second bar
    [InlineData(3.0, 120, 3, 6, 0.0, true)]       // in 3/4: beats 0, 3, 6 open a bar
    [InlineData(1.0, 60, 4, 1, 0.0, false)]
    public void The_beat_phase_follows_the_transport(double seconds, double tempo, double perBar, long index, double phase, bool onBar)
    {
        GlowMusic.BeatPosition beat = GlowMusic.At(seconds, tempo, perBar);
        Assert.Equal(index, beat.BeatIndex);
        Assert.Equal(phase, beat.Phase, 6);
        Assert.Equal(onBar, beat.OnBar);
    }

    [Fact]
    public void The_level_rises_quickly_falls_slowly_and_stays_inside_zero_and_one()
    {
        double level = 0;
        level = GlowMusic.Smooth(level, 1.0);
        Assert.True(level > 0.5, "a hit lifts it at once");
        double high = level;
        for (int i = 0; i < 5; i++) level = GlowMusic.Smooth(level, 0.0);
        Assert.True(level < high && level > high * 0.5, "it falls, but not at once");
        Assert.Equal(0, GlowMusic.Smooth(0, double.NaN));
        Assert.Equal(1, GlowMusic.Smooth(1, 5.0));
        Assert.True(GlowMusic.FireOpacity(0) < GlowMusic.FireOpacity(0.5) && GlowMusic.FireOpacity(0.5) < GlowMusic.FireOpacity(1));
        Assert.InRange(GlowMusic.FireOpacity(1), 0.9, 1.0);
        Assert.True(GlowMusic.SwellTop(true) > GlowMusic.SwellTop(false), "the first beat of a bar swells more");
    }

    [Fact]
    public void The_play_bar_moves_between_reports_never_back_and_not_past_the_cap_and_follows_a_seek()
    {
        PlayheadInterpolator playhead = new();
        Assert.Equal(1.0, playhead.Now(1.0, 10.0));
        Assert.Equal(1.05, playhead.Now(1.0, 10.05), 6);                              // carried on between reports
        Assert.Equal(1.0 + PlayheadInterpolator.MaxAhead, playhead.Now(1.0, 11.0), 6);   // not past the cap when the clock stalls
        Assert.True(playhead.Now(1.02, 11.01) >= 1.0 + PlayheadInterpolator.MaxAhead);   // a late report never takes the bar back
        Assert.Equal(0.5, playhead.Now(0.5, 11.02));                                  // a seek or a loop: it goes where the clock says
    }
}
