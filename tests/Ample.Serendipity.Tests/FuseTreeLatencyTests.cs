using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Latency over the live tree (plan/pulse W6, W33) and the runtime diagnostics (W12, W43): a key stays at the take frame of the sound it keys, the branches
/// of a live sum with different look-ahead stay in line, the tree's look-ahead counts its deepest branch, and a log line is written once per change.
/// The takes are ramps whose sample value names their frame, so a test can say which frame was heard.
/// </summary>
public sealed class FuseTreeLatencyTests
{
    private const int Rate = 48000;

    [Fact]
    public void A_key_after_a_look_ahead_stays_at_the_frame_of_the_sound_it_keys()
    {
        // W33: the stage before the keyed one delays the sound by 100 frames; the key must be delayed as much (left: the key, right: the sound)
        using TakeStream main = Ramp(), key = Ramp();
        FuseChainVoice keyVoice = new(key, []);
        FuseChainVoice voice = new(
            main,
            [("look", new Late(100), new BlockMeter()), ("probe", new KeyProbe(), new BlockMeter())],
            keys: new Dictionary<string, FuseChainVoice> { ["probe"] = keyVoice });
        int[] got = Render(voice, [main, key], 4800);
        for (int f = 0; f < 4800; f++) Assert.Equal(got[(2 * f) + 1], got[2 * f]);
        Assert.Equal(1000, got[(2 * 1000) + 1]);   // and the sound itself is at its take frame
    }

    [Fact]
    public void The_branches_of_a_live_sum_with_different_look_ahead_stay_in_line()
    {
        // W33: in1 has 100 frames of look-ahead, in2 none and is turned upside down; the sum of the same ramp is silence only when both are at one frame
        using TakeStream a = Ramp(), b = Ramp();
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("gains", "0 0", 0));
        MixSource mix = new(
            mixer,
            new Dictionary<string, FuseChainVoice>
            {
                ["in1"] = new(a, [("look", new Late(100), new BlockMeter())]),
                ["in2"] = new(b, [("flip", new Flip(), new BlockMeter())]),
            });
        FuseChainVoice top = new(mix, []);
        int[] got = Render(top, [a, b], 4800);
        Assert.All(got, s => Assert.Equal(0, s));
    }

    [Fact]
    public void The_look_ahead_of_a_tree_is_its_own_plus_its_deepest_branch()
    {
        // W6: 30 on top, 100 in a mixer input, 250 under a key in the other input: the deepest take is read 280 frames ahead
        using TakeStream a = Ramp(), b = Ramp(), k = Ramp();
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        FuseChainVoice keyVoice = new(k, [("slow", new Late(250), new BlockMeter())]);
        FuseChainVoice keyed = new(b, [("probe", new KeyProbe(), new BlockMeter())], keys: new Dictionary<string, FuseChainVoice> { ["probe"] = keyVoice });
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = new(a, [("look", new Late(100), new BlockMeter())]), ["in2"] = keyed });
        FuseChainVoice top = new(mix, [("top", new Late(30), new BlockMeter())]);
        Assert.Equal(30, top.LatencyFrames);
        Assert.Equal(280, top.TreeLatencyFrames);
    }

    [Fact]
    public void A_log_line_is_written_once_per_change_of_its_subject()
    {
        FuseDiagnostics d = new();
        Assert.True(d.Changed("tone", null, "tone: realtime"));
        Assert.False(d.Changed("tone", null, "tone: realtime"));   // the tree made again with the same state
        Assert.True(d.Changed("tone", null, "tone: an approximation"));
        Assert.True(d.Changed("echo", null, "echo: realtime"));
        Assert.True(d.Changed(null, "load", "24"));
        Assert.False(d.Changed(null, "load", "24"));   // still heavy, the same limit: nothing new
        Assert.True(d.Changed(null, "load", "18"));
        Assert.True(d.Changed(null, null, "Fuse: master - 0 frames"));
        Assert.False(d.Changed(null, null, "Fuse: master - 0 frames"));
        Assert.Equal(3, d.Repeats);
        d.Clear();
        Assert.True(d.Changed("tone", null, "tone: an approximation"));
    }

    [Fact]
    public void The_look_ahead_line_names_the_tree_the_device_and_the_limit()
    {
        Assert.Equal("Look-ahead 12 ms + 10 ms of the device, limit 100 ms.", FuseDiagnostics.LookAheadLine(12.4, 100, 10));
        Assert.Equal("Look-ahead 0 ms, limit 250 ms.", FuseDiagnostics.LookAheadLine(0, 250, 0));
    }

    [Fact]
    public void A_frame_delay_gives_its_input_back_later_and_starts_silent()
    {
        FrameDelay line = new(3, 1);
        int[] data = [1, 2, 3, 4, 5];
        line.Process(data, 5, 3);
        Assert.Equal([0, 0, 0, 1, 2], data);
        line.Clear();
        int[] again = [7, 8];
        line.Process(again, 2, 0);
        Assert.Equal([7, 8], again);
    }

    // a 16-bit stereo ramp: the sample of frame f is f (both channels), looped
    private static TakeStream Ramp(int frames = Rate)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[frames * 2];
            for (int f = 0; f < frames; f++) pcm[2 * f] = pcm[(2 * f) + 1] = (short)(f % 30000);
            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        TakeStream take = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "ramp");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    // pulls like the audio thread, pumping the feeders first, and gives the engine's integers back
    private static int[] Render(FuseChainVoice voice, TakeStream[] feed, int frames, int slice = 480)
    {
        float[] buffer = new float[frames * 2];
        for (int done = 0; done < frames; done += slice)
        {
            foreach (TakeStream s in feed) s.Pump();
            for (int guard = 0; guard < 100 && !voice.Ready(); guard++)
            {
                foreach (TakeStream s in feed) s.Pump();
            }

            int n = Math.Min(slice, frames - done);
            voice.Render(buffer.AsSpan(done * 2, n * 2), n);
        }

        return [.. buffer.Select(x => (int)Math.Round(x * 32768f))];
    }

    // a look-ahead of n frames: the sound comes out n frames later, as the limiter's twin
    private sealed class Late(int frames) : IStreamingEffect
    {
        private readonly FrameDelay line = new(frames, 2);

        public string BlockType => "late";

        public bool Exact => true;

        public int LatencyFrames => frames;

        public void Process(Span<int> interleaved, int n) => line.Process(interleaved, n, frames);

        public void Reset() => line.Clear();
    }

    // turns the sound upside down
    private sealed class Flip : IStreamingEffect
    {
        public string BlockType => "flip";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int n)
        {
            for (int i = 0; i < n * 2; i++) interleaved[i] = -interleaved[i];
        }

        public void Reset()
        {
        }
    }

    // writes the key into the left channel and leaves the sound in the right one
    private sealed class KeyProbe : IKeyedStreamingEffect
    {
        public string BlockType => "probe";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int n)
        {
        }

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int n, long takeFrame)
        {
            for (int f = 0; f < n; f++) interleaved[2 * f] = key[2 * f];
        }

        public void Reset()
        {
        }
    }
}
