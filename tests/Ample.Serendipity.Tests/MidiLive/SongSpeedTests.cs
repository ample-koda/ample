using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// M25 LK9 and LK6: what stands between the song and the output. A mix without a device at 48000 Hz with a speed of its own, buffers of 480 frames, and a song
/// whose every sample is known.
/// </summary>
public sealed class SongSpeedTests
{
    private const int Rate = 48000;
    private const int Buffer = 480;

    [Fact]
    public void Without_a_clock_that_is_followed_the_song_goes_to_the_mix_untouched()
    {
        Song song = new(Sine);
        float[] heard = Play(song, new SongSpeed(), 20);
        for (int i = 0; i < heard.Length; i++) Assert.Equal(AudioMix.Safety(Sine(i)), heard[i]);
        Assert.All(song.Asked, n => Assert.Equal(Buffer, n));   // it is asked for the buffers of the device, nothing else
    }

    [Fact]
    public void At_exactly_its_own_speed_every_sample_is_the_same_while_a_clock_is_followed()
    {
        SongSpeed speed = new();
        speed.Follow();
        float[] heard = Play(new Song(Sine), speed, 100);
        Assert.False(speed.Engaged);
        for (int i = 0; i < heard.Length; i++) Assert.Equal(AudioMix.Safety(Sine(i)), heard[i]);
    }

    [Theory]
    [InlineData(1.05)]
    [InlineData(0.95)]
    [InlineData(2)]
    [InlineData(0.5)]
    public void Another_speed_plays_other_frames_at_the_same_pitch_without_a_click(double to)
    {
        SongSpeed speed = new();
        speed.Follow();
        Song song = new(Sine);
        AudioMix mix = new(Rate, 1, 0, speed);
        mix.Add(song);
        Render(mix, 20);
        speed.Set(to);
        long before = song.Given;
        float[] heard = Render(mix, 1000);   // ten seconds
        Assert.True(speed.Engaged);
        Assert.Equal((480_000 * to) + (Rate * 0.030), song.Given - before, 1.0);   // and the 30 ms the stretch reads ahead, once
        // a sine of 440 goes up through zero 440 times a second
        int ups = Enumerable.Range(1, heard.Length - 1).Count(i => heard[i - 1] < 0 && heard[i] >= 0);
        Assert.InRange(ups, 4380, 4420);
        // the steepest step of the sine is 0.5 * 2 pi * 440 / 48000 = 0.0288; a crossfade of two places that look alike adds little
        for (int i = 1; i < heard.Length; i++) Assert.InRange(Math.Abs(heard[i] - heard[i - 1]), 0, 0.05);
    }

    [Fact]
    public void What_is_heard_stays_within_12_ms_of_its_place()
    {
        SongStretch stretch = new(Rate, 1);
        float[] made = new float[Buffer], source = new float[Math.Max(Buffer * 2, stretch.Lead)];   // the lead goes in at once
        long at = 0;
        void Feed(int n)
        {
            for (int i = 0; i < n; i++) source[i] = Sine(at++);
            stretch.Write(source.AsSpan(0, n), n);
        }

        for (int i = 0; i < 20; i++)
        {
            Feed(Buffer);
            stretch.Pass(source.AsSpan(0, 0), 0);
        }

        Feed(stretch.Lead);
        for (int b = 0; b < 3000; b++)
        {
            Feed(504);   // 1.05 times 480
            stretch.Read(made, Buffer, 504);
            Assert.InRange(Math.Abs(stretch.Off), 0, 0.012 * Rate);
        }

        Assert.InRange(stretch.Splices, 70, 160);   // 1.5 seconds more in 30 seconds, 10 to 20 ms at a time
    }

    [Fact]
    public void Back_at_its_own_speed_every_sample_is_a_sample_of_the_song_again()
    {
        SongSpeed speed = new();
        speed.Follow();
        AudioMix mix = new(Rate, 1, 0, speed);
        mix.Add(new Song(i => (float)((i % 100_003) / 200_000.0)));   // every sample tells its own number
        Render(mix, 20);
        speed.Set(1.05);
        Render(mix, 200);
        speed.Release();
        Render(mix, 10);
        float[] heard = Render(mix, 50);
        double[] numbers = [.. heard.Select(v => Math.Round(v * 200_000.0, 1))];
        for (int i = 1; i < numbers.Length; i++) Assert.Equal((numbers[i - 1] + 1) % 100_003, numbers[i], 0.2);
    }

    [Fact]
    public void The_song_starts_on_the_very_frame_of_the_click()
    {
        const long zero = 24_123;
        SongSpeed speed = new();
        speed.Hold();
        AudioMix mix = new(Rate, 1, 0, speed);
        Song song = new(_ => 0.5f);
        mix.Add(song);
        float[] held = Render(mix, 10);
        Assert.All(held, v => Assert.Equal(0, v));
        Assert.Equal(0, song.Given);
        Assert.True(speed.HeldReady);
        speed.StartAt(zero);
        float[] heard = Render(mix, 60);
        Assert.Equal(zero - held.Length, Array.FindIndex(heard, v => v != 0));

        // one beat is counted at 120: a click on the frame 24000 before it and one on it (a click begins with a sample of 0)
        AudioMix clicks = new(Rate, 1, 0, new SongSpeed());
        clicks.Add(new ClickVoice(Rate, 1, 120, 4, 3, double.PositiveInfinity, () => 0, 1000, zero, 4));
        float[] click = Render(clicks, 70);
        Assert.Equal(124, Array.FindIndex(click, v => v != 0));
        Assert.Equal(zero + 1, Array.FindIndex(click, (int)zero - 1000, v => v != 0));
    }

    [Fact]
    public void A_song_that_is_not_ready_says_so_and_a_start_that_never_comes_does_not_keep_it_silent()
    {
        SongSpeed speed = new();
        speed.Hold();
        AudioMix mix = new(Rate, 1, 0, speed);
        Song song = new(_ => 0.5f) { Ready = false };
        mix.Add(song);
        Render(mix, 1);
        Assert.False(speed.HeldReady);
        song.Ready = true;
        Render(mix, 1);
        Assert.True(speed.HeldReady);
        Render(mix, 3010);   // 30.1 seconds
        Assert.True(song.Given > 0);
    }

    [Fact]
    public void A_preview_keeps_its_own_speed()
    {
        SongSpeed speed = new();
        speed.Follow();
        AudioMix mix = new(Rate, 1, 0, speed);
        Song song = new(Sine), preview = new(Sine) { IsSong = false };
        mix.Add(song);
        mix.Add(preview);
        Render(mix, 20);
        speed.Set(2);
        Render(mix, 100);
        Assert.Equal(120 * Buffer, preview.Given);
        Assert.True(song.Given > 200 * Buffer);
    }

    [Fact]
    public void The_place_is_what_leaves_the_mix_also_just_after_the_loop_came_round()
    {
        SongSpeed speed = new();
        Assert.Equal(5, speed.PlaceOf(5));
        speed.Follow();
        AudioMix mix = new(Rate, 1, 0, speed);
        mix.Add(new Song(Sine));
        Render(mix, 20);
        speed.Set(1.05);
        Render(mix, 1);
        Assert.Equal(4.97, speed.PlaceOf(5), 6);
        Assert.Equal(7.99, speed.PlaceOf(4.02, (4, 8)), 6);
    }

    [Fact]
    public void The_stretch_allocates_nothing_while_it_plays()
    {
        SongSpeed speed = new();
        speed.Follow();
        AudioMix mix = new(Rate, 2, 0, speed);
        Song song = new(Sine) { Channels = 2, Remembers = false };
        mix.Add(song);
        float[] buffer = new float[2 * Buffer];
        for (int i = 0; i < 20; i++) mix.Render(buffer, Buffer);
        speed.Set(1.07);
        for (int i = 0; i < 200; i++) mix.Render(buffer, Buffer);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 500; i++) mix.Render(buffer, Buffer);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static float Sine(long i) => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / Rate));

    private static float[] Play(Song song, SongSpeed speed, int buffers)
    {
        AudioMix mix = new(Rate, 1, 0, speed);
        mix.Add(song);
        return Render(mix, buffers);
    }

    private static float[] Render(AudioMix mix, int buffers)
    {
        float[] all = new float[buffers * Buffer];
        for (int b = 0; b < buffers; b++) mix.Render(all.AsSpan(b * Buffer, Buffer), Buffer);
        return all;
    }

    private sealed class Song(Func<long, float> sample) : IAudioVoice, ISongVoice, IPreparedVoice
    {
        public string Name => "song";

        public bool IsSong { get; init; } = true;

        public bool Ready { get; set; } = true;

        public int Channels { get; init; } = 1;

        public bool Remembers { get; init; } = true;

        public long Given { get; private set; }

        public List<int> Asked { get; } = [];

        public bool Prepare() => Ready;

        public bool Render(Span<float> interleaved, int frames)
        {
            if (Remembers) Asked.Add(frames);
            for (int f = 0; f < frames; f++)
            {
                float v = sample(Given++);
                for (int c = 0; c < Channels; c++) interleaved[(f * Channels) + c] += v;
            }

            return true;
        }
    }
}
