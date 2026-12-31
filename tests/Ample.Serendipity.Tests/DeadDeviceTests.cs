using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>A device that asks for no buffer any more is let go. The provider of <see cref="StudioAudioOutput.AttachForTests"/> stands for the device: a test reads it or not.</summary>
public sealed class DeadDeviceTests : IDisposable
{
    private const double Tick = 0.1;

    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private readonly AudioMix mix = new(48000, 2);
    private readonly IWaveProvider device;
    private readonly byte[] buffer = new byte[480 * 2 * sizeof(float)];

    public DeadDeviceTests()
    {
        device = output.AttachForTests(mix);
        output.Add(new Silent());   // it plays
    }

    public void Dispose() => output.Dispose();

    [Fact]
    public void A_device_that_is_open_and_never_played_is_not_judged()
    {
        using StudioAudioOutput open = StudioAudioOutput.ForTests();
        open.AttachForTests(new AudioMix(48000, 2));
        for (int i = 0; i < 30; i++) Assert.False(open.LetGoOfDeadDevice(i * Tick));
        Assert.True(open.IsOpen);
    }

    [Fact]
    public async Task A_look_never_waits_for_a_device_that_is_being_opened()
    {
        using ManualResetEventSlim held = new(), done = new();
        Task opening = Task.Run(() => output.WhileGateHeld(() =>
        {
            held.Set();
            done.Wait(TimeSpan.FromSeconds(5));   // test-pattern-ok: the longest a look that waits keeps this row
        }));
        held.Wait();
        Task<int> looks = Task.Run(() => Looks(0, 2, asks: false));
        bool came = await Task.WhenAny(looks, Task.Delay(TimeSpan.FromSeconds(3))) == looks;   // test-pattern-ok: a look that waits for the gate would hang here
        done.Set();
        await opening;
        Assert.True(came);
        Assert.Equal(0, await looks);
        Assert.Equal(1, Looks(2, 2, asks: false));   // and it is judged again once it can be
    }

    [Fact]
    public void A_device_that_asks_again_before_it_is_let_go_stays()
    {
        output.Judged = () => device.Read(buffer, 0, buffer.Length);
        Assert.Equal(0, Looks(0, 1.5, asks: false));
        Assert.True(output.IsOpen);
    }

    [Fact]
    public void A_player_with_a_watch_of_its_own_is_left_to_it_and_ends_the_song_when_it_gives_up()
    {
        using StudioAudioOutput watched = StudioAudioOutput.ForTests();
        using Watched player = new();
        watched.AttachForTests(new AudioMix(48000, 2), player);
        watched.Add(new Silent());
        for (int i = 0; i < 30; i++) Assert.False(watched.LetGoOfDeadDevice(i * Tick));
        watched.Opening = () => throw new InvalidOperationException("no device");
        watched.ReopenOrGiveUp(player);
        Assert.False(watched.IsOpen);
        Assert.True(watched.LetGoOfDeadDevice(3));
        Assert.False(watched.LetGoOfDeadDevice(3 + Tick));
    }

    [Fact]
    public void A_device_that_stops_asking_is_let_go_after_a_second_and_once()
    {
        Silent held = new();
        output.Add(held);
        Assert.Equal(0, Looks(0, 2, asks: true));
        Assert.False(output.IsUnread(held));
        Assert.Equal(0, Looks(2, 0.9, asks: false));
        Assert.Equal(1, Looks(2.9, 3, asks: false));
        Assert.False(output.IsOpen);
        Assert.True(output.IsUnread(held));   // a held key is let go by this
    }

    [Fact]
    public void A_device_that_asks_stays_however_long_the_sound_waits()
    {
        Assert.Equal(0, Looks(0, 10, asks: true));
        Assert.True(output.IsOpen);
    }

    [Fact]
    public void A_computer_that_slept_is_not_a_device_that_went_away()
    {
        Assert.Equal(0, Looks(0, 0.5, asks: true));
        Assert.False(output.LetGoOfDeadDevice(30));   // no look and no buffer for half a minute
        Assert.Equal(0, Looks(30 + Tick, 0.8, asks: false));
        Assert.Equal(0, Looks(31, 2, asks: true));
        Assert.True(output.IsOpen);
    }

    // looks every tick, as the screen does; how often the device was let go
    private int Looks(double from, double seconds, bool asks)
    {
        int let = 0;
        for (int i = 0; i < (int)Math.Round(seconds / Tick); i++)
        {
            if (asks) device.Read(buffer, 0, buffer.Length);
            if (output.LetGoOfDeadDevice(from + (i * Tick))) let++;
        }

        return let;
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void A_song_under_a_failed_reopen_ends_though_a_device_is_open_again_unless_another_song_started(bool anotherStarted, int ends)
    {
        using StudioAudioOutput watched = StudioAudioOutput.ForTests();
        using Watched player = new(), next = new();
        watched.AttachForTests(new AudioMix(48000, 2), player);
        watched.Add(new Silent());
        watched.Opening = () => throw new InvalidOperationException("no device");
        watched.ReopenOrGiveUp(player);
        watched.AttachForTests(new AudioMix(44100, 2), next);   // the live keys open the new default at once
        if (anotherStarted) watched.Add(new Silent());
        int told = 0;
        for (int i = 0; i < 3; i++) told += watched.LetGoOfDeadDevice(i * Tick) ? 1 : 0;
        Assert.Equal(ends, told);
    }

    [Fact]
    public void A_failed_reopen_with_no_song_on_it_ends_nothing_later()
    {
        using StudioAudioOutput watched = StudioAudioOutput.ForTests();
        using Watched player = new();
        watched.AttachForTests(new AudioMix(48000, 2), player);
        watched.Opening = () => throw new InvalidOperationException("no device");
        watched.ReopenOrGiveUp(player);
        Assert.False(watched.IsOpen);
        Assert.False(watched.LetGoOfDeadDevice(0));
    }

    private sealed class Watched : IOutputWithOwnWatch
    {
        public event EventHandler<StoppedEventArgs>? PlaybackStopped { add { } remove { } }

        public PlaybackState PlaybackState { get; private set; }

        public WaveFormat OutputWaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public float Volume { get; set; } = 1;

        public void Init(IWaveProvider waveProvider)
        {
        }

        public void Play() => PlaybackState = PlaybackState.Playing;

        public void Pause() => PlaybackState = PlaybackState.Paused;

        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Dispose()
        {
        }
    }

    private sealed class Silent : IAudioVoice
    {
        public string Name => "held";

        public bool Render(Span<float> interleaved, int frames) => true;
    }
}
