using System.IO;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The shared output layer of Fuse (plan/native-studio-fuse.md 3): the read-ahead take stream, the loop on the exact frame (Z4), the seamless swap at a boundary (Z3)
/// and the mix with its safety stage (Z2). The sounds are ramps whose sample value names their frame, so every test can say which frame was heard.
/// </summary>
public sealed class FusePlaybackTests
{
    private const int Rate = 48000;

    /// <summary>A mono float WAV whose frame f has the value offset + f / scale.</summary>
    internal static WaveFileReader Ramp(int frames, float offset = 0f, int rate = Rate)
    {
        MemoryStream bytes = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), WaveFormat.CreateIeeeFloatWaveFormat(rate, 1)))
        {
            float[] samples = new float[frames];
            for (int f = 0; f < frames; f++) samples[f] = offset + (f / 1_000_000f);
            writer.WriteSamples(samples, 0, samples.Length);
        }

        bytes.Position = 0;
        return new WaveFileReader(bytes);
    }

    private static int FrameOf(float value, float offset = 0f) => (int)Math.Round((value - offset) * 1_000_000f);

    /// <summary>Reads like the audio thread, pumping the feeder in between so the test does not depend on the feeder thread's timing.</summary>
    private static float[] ReadStream(TakeStream s, int frames)
    {
        float[] got = new float[frames * s.Channels];
        int done = 0;
        for (int guard = 0; done < frames && guard < 10_000; guard++)
        {
            s.Pump();
            done += s.ReadAdd(got.AsSpan(done * s.Channels), Math.Min(256, frames - done));
        }

        return got;
    }

    private static float[] RenderVoice(TakeVoice v, TakeStream[] feed, int frames, int slice = 480)
    {
        float[] got = new float[frames];
        for (int done = 0; done < frames; done += slice)
        {
            foreach (TakeStream s in feed) s.Pump();
            int n = Math.Min(slice, frames - done);
            v.Render(got.AsSpan(done, n), n);
        }

        return got;
    }

    [Fact]
    public void A_take_stream_gives_every_frame_in_order_and_says_where_it_is()
    {
        using TakeStream s = new(Ramp(20_000), Rate, 1);
        float[] got = ReadStream(s, 5_000);
        for (int f = 0; f < got.Length; f++) Assert.Equal(f, FrameOf(got[f]));
        Assert.Equal(5_000, s.PlayedFrame);
        Assert.Equal(20_000, s.LengthFrames);
    }

    [Fact]
    public void A_loop_wraps_on_its_exact_frame_in_the_stream()
    {
        using TakeStream s = new(Ramp(20_000), Rate, 1);
        s.SetLoop(1_000, 3_000);   // starts outside the loop: it jumps to its start
        float[] got = ReadStream(s, 5_000);
        for (int f = 0; f < got.Length; f++) Assert.Equal(1_000 + (f % 2_000), FrameOf(got[f]));
    }

    [Fact]
    public void A_seek_drops_what_was_read_ahead_before_it()
    {
        using TakeStream s = new(Ramp(40_000), Rate, 1);
        ReadStream(s, 1_000);
        s.Pump();
        s.Seek(30_000);
        Assert.Equal(30_000, s.PlayedFrame);   // the position shows the seek at once
        float[] got = ReadStream(s, 600);
        Assert.Equal(30_000, FrameOf(got[0]));
        Assert.Equal(30_599, FrameOf(got[599]));
    }

    [Fact]
    public void A_stream_at_another_rate_is_resampled_to_the_output()
    {
        using TakeStream s = new(Ramp(44_100, rate: 44_100), Rate, 2);
        Assert.Equal(48_000, s.LengthFrames);
        float[] got = ReadStream(s, 4_800);
        Assert.Equal(got[2000], got[2001]);   // mono to both channels
        Assert.InRange(FrameOf(got[2 * 4_000]), 3_670 - 40, 3_675 + 40);   // frame 4000 at 48 kHz is frame 3675 at 44.1 kHz (plus the resampler's delay)
    }

    [Fact]
    public void A_swap_takes_over_on_the_boundary_frame_and_keeps_the_place()
    {
        using TakeStream first = new(Ramp(96_000), Rate, 1);
        using TakeStream second = new(Ramp(96_000, offset: 0.5f), Rate, 1);
        TakeVoice voice = new(first) { Playing = true };
        RenderVoice(voice, [first], 4_800);
        second.Seek(9_600);
        voice.SwapTo(second, 9_600, 240);
        float[] got = RenderVoice(voice, [first, second], 9_600);   // frames 4800 to 14400
        int boundary = 9_600 - 4_800;
        Assert.Equal(9_599, FrameOf(got[boundary - 1]));   // the old take up to the boundary
        Assert.Equal(9_600 + 240, FrameOf(got[boundary + 240], 0.5f));   // the new take after the fade, at the same place
        Assert.Equal(14_399, FrameOf(got[^1], 0.5f));
        Assert.Equal(1, voice.Swaps);
        Assert.False(voice.Swapping);
    }

    [Fact]
    public void The_crossfade_keeps_the_power_and_has_no_step()
    {
        using TakeStream first = new(Ramp(96_000), Rate, 1);
        using TakeStream second = new(Ramp(96_000, offset: 0.5f), Rate, 1);
        TakeVoice voice = new(first) { Playing = true };
        RenderVoice(voice, [first], 480);
        second.Seek(4_800);
        voice.SwapTo(second, 4_800, 480);
        float[] got = RenderVoice(voice, [first, second], 9_600, slice: 128);
        for (int i = 1; i < got.Length; i++) Assert.True(Math.Abs(got[i] - got[i - 1]) < 0.01f, $"a step of {got[i] - got[i - 1]} at {i}");
    }

    [Fact]
    public void A_swap_whose_boundary_passed_moves_on_instead_of_jumping()
    {
        using TakeStream first = new(Ramp(96_000), Rate, 1);
        using TakeStream second = new(Ramp(96_000, offset: 0.5f), Rate, 1);
        TakeVoice voice = new(first) { Playing = true };
        RenderVoice(voice, [first], 9_600);
        second.Seek(4_800);
        voice.SwapTo(second, 4_800, 240);   // already played past it
        float[] got = RenderVoice(voice, [first, second], 19_200);
        Assert.Equal(1, voice.Swaps);
        int jumps = 0;   // the ramp moves by one step per frame except inside the one crossfade
        for (int i = 1; i < got.Length; i++) if (Math.Abs(got[i] - got[i - 1] - 1e-6f) > 1e-4f) jumps++;
        Assert.InRange(jumps, 1, 260);

        Assert.Equal(9_600 + 19_199, FrameOf(got[^1], 0.5f));
    }

    [Fact]
    public void A_swap_whose_boundary_passed_while_the_new_take_was_already_ready_moves_on_too()
    {
        using TakeStream first = new(Ramp(96_000), Rate, 1);
        using TakeStream second = new(Ramp(96_000, offset: 0.5f), Rate, 1);
        TakeVoice voice = new(first) { Playing = true };
        RenderVoice(voice, [first], 9_600);
        second.Seek(4_800);
        for (int guard = 0; guard < 100 && !second.ReadyNow(); guard++) second.Pump();   // ready on the boundary frame before the voice looks at it
        Assert.Equal(4_800, second.NextFrame());
        voice.SwapTo(second, 4_800, 240);   // already played past it
        float[] got = RenderVoice(voice, [first, second], 19_200);
        Assert.Equal(1, voice.Swaps);
        Assert.Equal(9_600 + 19_199, FrameOf(got[^1], 0.5f));
    }

    [Theory]
    [InlineData(9_600)]   // the lead after the position (4,800 + 150 ms) lies past the end of the loop: the old take wraps before it
    [InlineData(48_000)]  // a long loop: the new take must still come in at the loop return, not 150 ms after the request
    [InlineData(48_100)]  // the end of the loop lies inside a buffer, as with most tempos
    [InlineData(91_241)]  // a bar at 116 BPM
    public void A_swap_at_the_loop_return_waits_for_the_loop_to_come_round(int loopEnd)
    {
        using TakeStream first = new(Ramp(96_000), Rate, 1);
        using TakeStream second = new(Ramp(96_000, offset: 0.5f), Rate, 1);
        TakeVoice voice = new(first) { Playing = true };
        voice.SetLoop(0, loopEnd);
        RenderVoice(voice, [first], 4_800);   // played into the loop
        second.SetLoop(0, loopEnd);
        second.Seek(0);
        for (int guard = 0; guard < 100 && !second.ReadyNow(); guard++) second.Pump();   // ready on the boundary frame, which is the loop start
        voice.SwapTo(second, 0, 240);   // the loop return: the old take is past it
        float[] got = RenderVoice(voice, [first, second], loopEnd + 2_000);
        Assert.Equal(1, voice.Swaps);
        int wrap = -1;   // the loop return of the old take: its ramp falls back to the loop start (it rises by one step per frame otherwise)
        for (int i = 1; i < got.Length && wrap < 0; i++) if (got[i] < got[i - 1] - 1e-4f) wrap = i;
        Assert.True(wrap > 0, "the old take never came round");
        int firstOfNew = Array.FindIndex(got, v => v >= 0.5f);   // the first frame that is (at least partly) the new take; the crossfade is 240 frames
        Assert.InRange(firstOfNew, wrap, wrap + 240);   // not 150 ms after the request: at the loop return
        Assert.Equal(got.Length - 1 - wrap, FrameOf(got[^1], 0.5f));   // the new take played from its frame 0 at the loop return
    }

    [Fact]
    public void A_loop_on_the_voice_wraps_on_the_audio_clock()
    {
        using TakeStream s = new(Ramp(96_000), Rate, 1);
        TakeVoice voice = new(s);
        s.Pump();   // a ring full of chunks from before the loop (the feeder thread may do this first under load): they must make room
        voice.SetLoop(2_000, 4_000);
        voice.Render(new float[16], 16);   // paused: the request is taken, the stream reads ahead from the loop start
        voice.Playing = true;
        float[] got = RenderVoice(voice, [s], 6_000, slice: 333);
        for (int f = 0; f < got.Length; f++) Assert.Equal(2_000 + (f % 2_000), FrameOf(got[f]));
    }

    [Theory]
    [InlineData(1_000, 96_000, 4_800, 0, 0, 96_000)]   // the next bar line after the lead
    [InlineData(95_000, 96_000, 4_800, 0, 0, 192_000)]
    [InlineData(100_000, 96_000, 4_800, 96_000, 192_000, 96_000)]   // the next bar line is the loop's end: the loop start
    [InlineData(1_000, 0, 4_800, 0, 0, 5_800)]   // no bars: right after the lead
    public void The_swap_boundary_is_the_next_bar_line_inside_the_loop(long at, double perBar, long lead, long from, long to, long expected) =>
        Assert.Equal(expected, TakeVoice.NextBoundary(at, perBar, lead, from, to));

    [Fact]
    public void The_mix_adds_voices_holds_the_sum_and_drops_an_ended_one()
    {
        AudioMix mix = new(Rate, 2);
        Constant a = new(0.7f, 3), b = new(0.7f, 1_000);
        mix.Add(a);
        mix.Add(b);
        mix.Add(b);   // twice is once
        Assert.Equal(2, mix.Count);
        float[] buffer = new float[64];
        mix.Render(buffer, 32);
        Assert.True(buffer.All(v => v is > 0.9f and < 1f));   // 1.4 is held under full scale
        mix.Render(buffer, 32);
        mix.Render(buffer, 32);
        mix.Render(buffer, 32);   // a has ended after three buffers
        Assert.Equal(0.7f, buffer[0], 3);
        Assert.False(mix.Contains(a));
        Assert.Equal(128, mix.FramesMixed);
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(0.9f, 0.9f)]
    [InlineData(-3f, -0.9954545f)]
    [InlineData(100f, 0.9999f)]
    public void The_safety_stage_is_linear_and_then_never_reaches_full_scale(float x, float expected) => Assert.Equal(expected, AudioMix.Safety(x), 3);

    [Fact]
    public void The_realtime_queue_drops_when_full_and_keeps_the_order()
    {
        RealtimeQueue<int> q = new(4);
        for (int i = 0; i < 6; i++) q.TryWrite(i);
        Assert.Equal(2, q.Dropped);
        List<int> got = [];
        while (q.TryRead(out int v)) got.Add(v);
        Assert.Equal([0, 1, 2, 3], got);
    }

    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(3.24, "0:03.2")]
    [InlineData(75.5, "1:15.5")]
    public void The_preview_clock_reads_like_the_web(double seconds, string expected) => Assert.Equal(expected, FilePreviewWindow.Clock(seconds));

    [Fact]
    public void The_preview_reads_the_waveform_of_a_sound_and_knows_sound_files()
    {
        using WaveFileReader ramp = Ramp(48_000);
        WavePeaks peaks = SoundFiles.Peaks(ramp, 100, CancellationToken.None);
        Assert.Equal(100, peaks.Columns);
        Assert.Equal(1.0, peaks.Seconds, 3);
        Assert.Equal(0.047999f, peaks.Max[99], 5);   // the ramp rises: the last column holds its last frame
        Assert.True(SoundFiles.IsSound("a/b/Groove.WAV") && SoundFiles.IsSound("x.mp3") && !SoundFiles.IsSound("song.amplet"));
    }

    [Fact]
    public void A_loop_that_starts_in_the_song_counts_as_a_lap_not_a_jump()
    {
        // Z60: the wrap of a loop from bar 3 to bar 5 is a lap: the effects ring on and nothing warms up (no silence), as a lap of the whole take
        using TakeStream source = new(Ramp(8_000), Rate, 1, "lap");
        source.SetLoop(2_000, 4_000);
        Resets fx = new();
        FuseChainVoice voice = new(source, [("fx", fx, new BlockMeter())]) { WarmUpFrames = 1_000 };
        voice.SeekTo(2_000);
        int before = fx.Count;
        int[] buffer = new int[480];
        int heard = 0;
        for (int i = 0; i < 20; i++)
        {
            for (int guard = 0; guard < 1000 && source.Contiguous() == 0; guard++) source.Pump();
            heard += voice.Pull(buffer, 480);
        }

        Assert.Equal(before, fx.Count);   // two laps: no effect was cleared
        Assert.Equal(20 * 480, heard);   // and every frame was heard
    }

    private sealed class Resets : Ample.Audio.Streaming.IStreamingEffect
    {
        public int Count { get; private set; }

        public string BlockType => "resets";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset() => Count++;
    }

    private sealed class Constant(float value, int buffers) : IAudioVoice
    {
        private int left = buffers;

        public string Name => "constant";

        public bool Render(Span<float> interleaved, int frames)
        {
            if (left-- <= 0) return false;
            for (int i = 0; i < interleaved.Length; i++) interleaved[i] += value;
            return true;
        }
    }
}
