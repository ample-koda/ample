using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>One source with several screens: each its own size, pace and newest frame, and nothing at all without a screen.</summary>
public sealed class DisplayCenterTests
{
    private readonly FakeFeed feed = new();
    private readonly List<FramePump> pumps = [];
    private long clock;

    [Fact]
    public void Without_a_screen_nothing_is_read()
    {
        using DisplayCenter center = Make();
        center.Poll();
        center.Director.Splash("a", "b", "c");
        center.Director.Knob("a", "b", "c", 0.5, [], "d");
        Assert.Equal(0, feed.Asked);
        Assert.False(center.Active);
        FramePump pump = center.Add(new FakeScreen(128, 64));
        Assert.True(center.Active);
        int asked = feed.Asked;
        Assert.True(asked > 0);
        center.Remove(pump);
        center.Poll();
        Assert.Equal(asked, feed.Asked);
        Assert.False(center.Active);
    }

    [Fact]
    public void A_slow_screen_and_a_dead_one_hold_up_no_other()
    {
        using DisplayCenter center = Make();
        FakeScreen window = new(160, 80), slow = new(128, 64) { Answers = true, OwnText = true }, dead = new(128, 64) { Answers = true, OwnText = true };
        foreach (FakeScreen screen in new[] { window, slow, dead }) center.Add(screen);
        for (int i = 0; i < 40; i++)
        {
            clock += 50;
            feed.Beat = i;   // another picture every time
            center.Poll();
            foreach (FramePump pump in pumps) pump.Tick();
            if (i % 4 == 3) slow.Answer();   // every 200 ms
        }

        Assert.Equal(40, window.Frames.Count);
        Assert.InRange(slow.Frames.Count, 10, 11);
        Assert.Equal(20, dead.Frames.Count);   // 2 s on a clock of 100 ms: it may draw without a word
        Assert.Equal([false, false, true], pumps.Select(p => p.OnClock));
        PixelCanvas want = new(160, 80);
        new ScreenPainter().Draw(want, center.Director.Model, 0);
        Assert.True(want.Same(window.Frames[^1]));
    }

    [Fact]
    public void The_logo_waits_for_the_device_and_not_for_the_simulator()
    {
        using DisplayCenter center = Make();
        FakeScreen window = new(128, 64), device = new(128, 64) { Answers = true, OwnText = true };
        center.Add(window);
        center.Add(device);
        Turn();
        device.Answer();   // the resting screen
        center.Director.Splash("Version 1", "Connected", "Mini");
        for (int i = 0; i < 8; i++) Turn();   // the window has the logo; the device says nothing for 400 ms
        Assert.True(center.Director.SplashWaits);
        device.Answer();
        Turn();
        Assert.False(center.Director.SplashWaits);
        Assert.Equal(450, center.Director.Model.Since);   // the time of the answer, and not of the start (50) or of this look (500)

        void Turn()
        {
            clock += 50;
            center.Poll();
            foreach (FramePump pump in pumps) pump.Tick();
        }
    }

    [Fact]
    public void The_modes_decide_who_draws()
    {
        using DisplayCenter center = Make();
        FakeScreen window = new(128, 64), device = new(128, 64) { OwnText = true };
        center.Add(window);
        center.Add(device);
        Tick();
        Assert.Single(device.Frames);

        center.Mode = DisplayMode.Text;
        Tick();
        Assert.Equal(1, device.Cleared);   // the letters of the device
        PixelCanvas text = new(128, 64);
        new ScreenPainter().Text(text, "AMPLE", "bass", "120 BPM");
        Assert.True(text.Same(window.Frames[^1]));

        center.Mode = DisplayMode.Mixed;
        Tick();
        Assert.Single(device.Frames);   // at rest its own text
        center.Director.Knob("bass", "Drive", "3 dB", 0.3, [], "drive");
        Tick();
        Assert.Equal(2, device.Frames.Count);
        clock += ScreenDirector.MomentMs;
        center.Poll();
        Tick();
        Assert.Equal(2, device.Cleared);
    }

    [Fact]
    public void The_logo_moves_and_then_rests()
    {
        using DisplayCenter center = Make();
        FakeScreen window = new(128, 64);
        center.Add(window);
        pumps[0].Tick();
        center.Director.Splash("Serendipity", "Connected", "Mini");
        int before = window.Frames.Count;
        for (int i = 0; i < 13; i++)
        {
            clock += 50;
            Assert.NotEqual(-1, pumps[0].Tick());   // it asks to be called again without a change
        }

        Assert.True(window.Frames.Count - before >= 6, "the letters come one after another");
        for (int i = 0; i < 3; i++)
        {
            clock += 50;
            pumps[0].Tick();
        }

        Assert.Equal(-1, pumps[0].Tick());
    }

    private DisplayCenter Make() => new(feed, () => clock, pump =>
    {
        pumps.Add(pump);
        return new ByHand();
    });

    private void Tick()
    {
        clock += 100;
        foreach (FramePump pump in pumps) pump.Tick();
    }
}
