using System.Collections.Concurrent;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A driver that hangs or throws holds up neither the window nor the Studio (M25, LK8). Events, no sleeps.</summary>
public sealed class DeviceSenderTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Fact]
    public void While_a_message_hangs_the_window_goes_on_and_only_the_newest_of_a_light_is_sent()
    {
        using ManualResetEventSlim inside = new(), go = new(), done = new();
        ConcurrentQueue<string> sent = new();
        using DeviceSender sender = new(bytes =>
        {
            sent.Enqueue(Convert.ToHexString(bytes));
            inside.Set();
            go.Wait(Limit);
            if (bytes[0] == 0x9F) done.Set();
            return true;
        }, true);
        sender.Post([0xB6, 0x54, 0x01]);
        Assert.True(inside.Wait(Limit));
        sender.Post([0x90, 0x60, 0x05]);
        sender.Post([0x90, 0x61, 0x05]);
        sender.Post([0x90, 0x60, 0x07]);   // the same pad: this is the one that counts
        sender.Post([0x9F, 0x0C, 0x00]);
        go.Set();
        Assert.True(done.Wait(Limit));
        Assert.Equal(["B65401", "906105", "906007", "9F0C00"], sent);
    }

    [Fact]
    public void A_driver_that_does_not_return_does_not_hold_up_the_end()
    {
        using ManualResetEventSlim inside = new(), never = new();
        DeviceSender sender = new(_ =>
        {
            inside.Set();
            never.Wait(Limit);
            return true;
        }, true);
        sender.Post([0xB6, 0x54, 0x01]);
        Assert.True(inside.Wait(Limit));
        Thread end = new(sender.Dispose) { IsBackground = true };
        end.Start();
        Assert.True(end.Join(Limit / 2));   // before the driver is let go
        never.Set();
    }

    [Fact]
    public void Too_much_that_waits_means_that_the_device_takes_nothing()
    {
        using ManualResetEventSlim inside = new(), go = new();
        using DeviceSender sender = new(_ =>
        {
            inside.Set();
            go.Wait(Limit);
            return true;
        }, true);
        sender.Post([0xB6, 0x54, 0x01]);
        Assert.True(inside.Wait(Limit));
        for (int i = 0; i < DeviceSender.Most; i++) sender.Post([0xB6, 0x54, 0x01]);
        Assert.False(sender.Failed);
        sender.Post([0xB6, 0x54, 0x01]);
        Assert.True(sender.Failed);
        go.Set();
    }

    [Fact]
    public void An_exception_of_a_listener_only_stops_the_device()
    {
        DeviceSender sender = new(_ => throw new InvalidOperationException("the monitor"), false);
        sender.Post([0xB6, 0x54, 0x01]);
        Assert.True(sender.Failed);
    }

    [Fact]
    public void An_exception_on_the_thread_of_a_screen_makes_it_silent()
    {
        using ManualResetEventSlim silent = new();
        FramePump pump = new(new ThrowingScreen(), () => 0);
        pump.Wake += () =>
        {
            if (pump.Silent) silent.Set();
        };
        using ScreenThread thread = new(pump);
        pump.Show(new ScreenModel { Kind = ScreenKind.Splash, Title = "AMPLE" }, ScreenContent.Picture, new("AMPLE", string.Empty, string.Empty));
        Assert.True(silent.Wait(Limit));
        Assert.Equal("the cable", pump.Fault?.Message);
    }

    private sealed class ThrowingScreen : IScreenOutput
    {
        public event Action? Ready
        {
            add { }
            remove { }
        }

        public int Width => 128;

        public int Height => 64;

        public bool OwnText => false;

        public bool Answers => false;

        public bool Send(PixelCanvas frame) => throw new InvalidOperationException("the cable");

        public void Clear()
        {
        }
    }
}
