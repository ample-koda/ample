using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The transport clock (W14) and the input monitor (W37).</summary>
[Collection("Studio transport (process-wide clock)")]
public sealed class FuseClockTests
{
    [Fact]
    public void The_grid_goes_along_when_the_song_plays_other_frames_than_the_device()
    {
        try
        {
            StudioTransport.Start(1000, 400);
            StudioTransport.Shift(1500, 50, 1.25);   // the buffer up to 1500 played 50 frames more; from there on 5 frames of the song for 4 of the device
            Assert.Equal(550, StudioTransport.TakeFrameAt(1500));
            Assert.Equal(1050, StudioTransport.TakeFrameAt(1900));
            Assert.Equal(1700, StudioTransport.NextBarLine(1500));   // bar line 800 is 250 frames of the song on: 200 of the device
            StudioTransport.Start(1000, 400);
            Assert.Equal(1800, StudioTransport.NextBarLine(1500));
        }
        finally
        {
            StudioTransport.Stop();
        }
    }

    private sealed class Ones : IAudioVoice
    {
        public string Name => "ones";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int i = 0; i < frames * 2; i++) interleaved[i] += 1f;
            return true;
        }
    }

    [Fact]
    public void A_voice_comes_in_on_the_very_frame_of_the_bar_line()
    {
        StudioTransport.Start(1000, 4800);
        try
        {
            long line = StudioTransport.NextBarLine(6001);
            Assert.Equal(10600, line);   // 1000 + 2 bars
            Assert.Equal(9600, StudioTransport.TakeFrameAt(line));
            QuantizedStart voice = new(new Ones(), line, 2);
            float[] buffer = new float[2 * 480];
            voice.BufferStartsAt(10560);   // the bar line falls 40 frames into this buffer
            voice.Render(buffer, 480);
            Assert.All(buffer[..80], v => Assert.Equal(0f, v));
            Assert.All(buffer[80..], v => Assert.Equal(1f, v));
            Array.Clear(buffer);
            voice.BufferStartsAt(9000);   // a buffer before it stays silent
            voice.Render(buffer, 480);
            Assert.All(buffer, v => Assert.Equal(0f, v));
        }
        finally
        {
            StudioTransport.Stop();
        }

        Assert.False(StudioTransport.Running);
        Assert.Equal(123, StudioTransport.NextBarLine(123));   // no grid: now
    }

    private sealed class Level(float value) : IAudioVoice
    {
        public string Name => "level";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int i = 0; i < frames * 2; i++) interleaved[i] += value;
            return true;
        }
    }

    [Fact]
    public void An_old_chain_plays_until_the_very_frame_the_new_one_comes_in()
    {
        // Z44: the hand-over of two chains in the real mix: the old one to the frame, the new one from it, in the middle of a buffer, never both, never neither
        AudioMix mix = new(48000, 2);
        QuantizedStart old = new(new Level(0.1f), QuantizedStart.Now, 2), next = new(new Level(0.2f), 1000, 2);
        mix.Add(old);
        float[] buffer = new float[2 * 480];
        mix.Render(buffer, 480);   // frames 0-479: the old one alone
        Assert.All(buffer, v => Assert.Equal(0.1f, v, 5));
        old.StopAt(1000);
        mix.Add(next);
        mix.Render(buffer, 480);   // 480-959
        Assert.All(buffer, v => Assert.Equal(0.1f, v, 5));
        mix.Render(buffer, 480);   // 960-1439: the hand-over at 1000, 40 frames in
        Assert.All(buffer[..80], v => Assert.Equal(0.1f, v, 5));
        Assert.All(buffer[80..], v => Assert.Equal(0.2f, v, 5));
        mix.Render(buffer, 480);
        Assert.All(buffer, v => Assert.Equal(0.2f, v, 5));   // the old one has ended
    }

    private sealed class Broken : IAudioVoice
    {
        public string Name => "broken";

        public bool Render(Span<float> interleaved, int frames) => throw new NotSupportedException("a voice that fails in a way the old filter did not catch");
    }

    [Fact]
    public void A_voice_that_fails_is_silenced_and_the_others_play_on()
    {
        // Z70: whatever a voice throws, the mix silences it; the output and the other voices go on
        AudioMix mix = new(48000, 2);
        mix.Add(new Broken());
        mix.Add(new Level(0.1f));
        float[] buffer = new float[2 * 480];
        mix.Render(buffer, 480);
        Assert.All(buffer, v => Assert.Equal(0.1f, v, 5));
    }

    [Fact]
    public void A_note_held_over_the_loop_end_is_split_and_the_laps_are_layers()
    {
        // Z46: a loop of 4 beats (96000 frames, 24000 a beat); laps add their notes on the same beats
        (long, int, int)[] played =
        [
            (84000, 60, 100),   // beat 3.5 of the first lap, held over the loop's end
            (12000, 60, 0),     // let go at beat 0.5 of the next lap
            (24000, 64, 90),    // a note of the second lap
            (48000, 64, 0),
        ];
        IReadOnlyList<ToolNote> notes = FuseRecording.ToNotes(played, 24000, 96000, loopFrames: 96000);
        Assert.Equal([new ToolNote(0, 0.5, 60, 100), new ToolNote(1, 1, 64, 90), new ToolNote(3.5, 0.5, 60, 100)], notes);
    }

    [Fact]
    public void The_monitor_waits_for_its_delay_and_then_plays_the_input()
    {
        InputMonitor monitor = new(2, 48000, leadMs: 1);   // a delay of 48 frames
        float[] input = [.. Enumerable.Range(0, 96).Select(i => (float)i)];   // 96 mono frames
        float[] output = new float[2 * 32];
        monitor.Write(input.AsSpan(0, 20), 1);
        monitor.Render(output, 32);
        Assert.All(output, v => Assert.Equal(0f, v));   // the delay is not filled yet
        monitor.Write(input.AsSpan(20), 1);
        monitor.Render(output, 32);
        Assert.Equal(48f, output[0]);   // 96 written, 48 kept back: it plays from frame 48, on both channels
        Assert.Equal(48f, output[1]);
        Assert.Equal(79f, output[62]);
    }
}
