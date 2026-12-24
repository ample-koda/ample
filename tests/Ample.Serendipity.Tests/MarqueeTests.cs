namespace Ample.Serendipity.Tests;

/// <summary>The info line of the hint panel: its scroll timing with a fake clock, its colours by mode, and the tempo of the display.</summary>
public sealed class MarqueeTests
{
    private static MarqueeMachine Machine() => new() { WaitMs = 2000, EdgeMs = 1500, Speed = 30 };

    [Fact]
    public void A_text_that_fits_stands_still()
    {
        MarqueeMachine m = Machine();
        m.Advance(10_000, 0);
        Assert.Equal(MarqueePhase.Still, m.Phase);
        Assert.Equal(0, m.Offset);
    }

    [Fact]
    public void A_long_text_waits_scrolls_out_rests_at_the_edge_and_scrolls_back()
    {
        MarqueeMachine m = Machine();
        m.Advance(0, 60);
        Assert.Equal(MarqueePhase.Wait, m.Phase);
        m.Advance(1999, 60);
        Assert.Equal(MarqueePhase.Wait, m.Phase);
        Assert.Equal(0, m.Offset);
        m.Advance(1, 60);
        Assert.Equal(MarqueePhase.Out, m.Phase);
        m.Advance(1000, 60);   // 30 px a second
        Assert.Equal(MarqueePhase.Out, m.Phase);
        Assert.Equal(30, m.Offset, 6);
        m.Advance(1000, 60);   // the end
        Assert.Equal(MarqueePhase.Edge, m.Phase);
        Assert.Equal(60, m.Offset, 6);
        m.Advance(1499, 60);
        Assert.Equal(MarqueePhase.Edge, m.Phase);
        Assert.Equal(60, m.Offset, 6);   // it rests 1.5 s at the end
        m.Advance(1, 60);
        Assert.Equal(MarqueePhase.Back, m.Phase);
        m.Advance(2000, 60);
        Assert.Equal(MarqueePhase.Wait, m.Phase);
        Assert.Equal(0, m.Offset, 6);
    }

    [Fact]
    public void One_long_step_goes_through_every_phase()
    {
        MarqueeMachine m = Machine();
        m.Advance(0, 60);
        m.Advance(2000 + 2000 + 1500 + 1000, 60);   // wait, out, edge, a half of the way back
        Assert.Equal(MarqueePhase.Back, m.Phase);
        Assert.Equal(30, m.Offset, 6);
    }

    [Fact]
    public void A_text_that_becomes_short_stops_and_a_reset_starts_over()
    {
        MarqueeMachine m = Machine();
        m.Advance(0, 60);
        m.Advance(3000, 60);
        Assert.True(m.Offset > 0);
        m.Advance(16, 0);
        Assert.Equal(MarqueePhase.Still, m.Phase);
        Assert.Equal(0, m.Offset);
        m.Advance(0, 60);
        m.Advance(3000, 60);
        m.Reset();
        Assert.Equal(0, m.Offset);
        m.Advance(1, 60);
        Assert.Equal(MarqueePhase.Wait, m.Phase);
    }

    [Fact]
    public void Each_mode_has_its_own_colour_resource()
    {
        Assert.Equal("BarInfoBuild", HintPanel.ColorKey(PlayMode.Build));
        Assert.Equal("BarInfoFuse", HintPanel.ColorKey(PlayMode.Fuse));
        Assert.Equal("BarInfoPulse", HintPanel.ColorKey(PlayMode.Pulse));
    }

    [Fact]
    public void The_display_shows_the_meter_of_the_song_it_is_given_and_leaves_the_tempo_to_its_own_box()
    {
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new() { TempoBeside = true };   // the bar of the main window has a box for the tempo
            Assert.DoesNotContain("BPM", lcd.SubText, StringComparison.Ordinal);
            lcd.SetSong(104, 4, 4);
            Assert.EndsWith(" · 4/4", lcd.SubText, StringComparison.Ordinal);
            lcd.SetSong(104, 3, 4);
            Assert.EndsWith(" · 3/4", lcd.SubText, StringComparison.Ordinal);
            Assert.DoesNotContain("BPM", lcd.SubText, StringComparison.Ordinal);
        });
    }
}
