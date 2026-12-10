using System.IO;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Z110 and Z111, the edges of reading ahead: a bare take on the audio thread that has not read far enough keeps its time (it gives silence and skips as
/// many frames when they come); a ring counts only the frames of the place it was asked for last; a ring knows the source of its chain for the hot set.
/// </summary>
public sealed class PulseRingEdgeTests
{
    private const int Rate = 44100;

    [Fact]
    public void A_bare_take_that_has_not_read_ahead_gives_silence_and_keeps_its_time()
    {
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;   // the feeder leaves it alone: the test reads ahead for it
        take.Pump();
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        int ahead = take.Available * TakeStream.ChunkFrames;   // Available counts chunks
        int[] got = new int[ahead * 2];
        Assert.Equal(ahead, voice.Pull(got, ahead));   // what was read ahead
        Assert.Equal(Value(ahead - 1), got[(ahead - 1) * 2]);
        int[] gap = new int[1000 * 2];
        Assert.Equal(1000, voice.Pull(gap, 1000));   // the audio thread does not wait: silence, counted as frames
        Assert.All(gap, s => Assert.Equal(0, s));
        Assert.Equal(1000, input.Padded);
        take.Pump();
        int[] after = new int[500 * 2];
        Assert.Equal(500, voice.Pull(after, 500));
        Assert.Equal(Value(ahead + 1000), after[0]);   // in time: the frames of the gap were skipped
        Assert.Equal(Value(ahead + 1499), after[499 * 2]);
    }

    [Fact]
    public void A_test_that_plays_the_audio_thread_waits_for_the_whole_pull_not_only_for_Ready()
    {
        // FuseTimeTwinTests failed now and then under load: it waited for Ready (one frame there) and pulled 480, which ran into a chunk the feeder had
        // not read yet and got silence (Z110), so the effects heard a gap. ChainWait.Holds waits for the frames of the whole pull.
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;
        take.Pump();
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        int chunks = take.Available;
        int[] got = new int[chunks * TakeStream.ChunkFrames * 2];
        int read = ((chunks - 1) * TakeStream.ChunkFrames) + 500;
        Assert.Equal(read, voice.Pull(got, read));   // 12 frames of the last chunk are left
        Assert.True(voice.Ready());
        Assert.False(ChainWait.Holds(voice, 480));
        Assert.True(ChainWait.Holds(voice, 12));
        int[] pull = new int[480 * 2];
        Assert.Equal(480, voice.Pull(pull, 480));   // what a pull after Ready alone gives: the rest is silence
        Assert.Equal(468, input.Padded);
        take.Pump();
        Assert.True(ChainWait.Holds(voice, 480));
    }

    [Fact]
    public void A_take_after_a_seek_waits_for_its_frames_instead_of_giving_silence()
    {
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        voice.SeekTo(20000);
        int[] got = new int[512 * 2];
        Assert.Equal(0, voice.Pull(got, 512));   // nothing read since the seek: the chain waits (a warm-up needs the real frames)
        Assert.Equal(0, input.Padded);
        take.Pump();
        Assert.Equal(512, voice.Pull(got, 512));
        Assert.Equal(Value(20000), got[0]);
    }

    [Fact]
    public void A_ring_does_not_count_the_frames_of_before_a_seek_as_filled()
    {
        using FuseWorkers pool = new(0);
        Counting source = new();
        FuseChainVoice chain = new(source, [("pass", new Keep(), new BlockMeter())]);
        FuseBranch ring = new(chain, pool, 512);
        try
        {
            source.During = () => ring.SeekTo(5000);   // the reader asks for another place while the writer pulls the old one
            Assert.True(ring.TryFill());   // a chunk of the old place is written after the seek
            source.During = null;
            Assert.True(ring.TryFill());   // the worker moves the chain; the ring holds only the stale chunk
            Assert.True(ring.Filling, "a ring that holds only frames of before the seek is still filling");
            Assert.True(ring.FillUp(2000), "the ring did not fill at the new place");
            int[] got = new int[100 * 2];
            Assert.Equal(100, ring.Read(got, 100));
            Assert.Equal(5000, got[0]);   // the new place
        }
        finally
        {
            ring.RetireAll();
        }
    }

    [Fact]
    public void A_ring_is_hot_when_the_source_of_its_chain_is_being_edited()
    {
        using FuseWorkers pool = new(0);
        FuseChainVoice chain = new(new Counting(), [("tone", new Keep(), new BlockMeter())]) { SourceBlock = "lead" };
        FuseBranch ring = new(chain, pool, 4096);
        try
        {
            Assert.Contains("lead", ring.Blocks);
            Assert.Equal(1, FuseBranch.MarkHot([ring], ["lead"]));
            Assert.True(ring.Hot);
        }
        finally
        {
            ring.RetireAll();
        }
    }

    private static int Value(long frame) => (int)(frame % 20000) - 10000;

    // a take whose frame f carries Value(f) in both channels, looping over its length
    private static TakeStream Ramp(int frames)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[frames * 2];
            for (int f = 0; f < frames; f++) pcm[2 * f] = pcm[(2 * f) + 1] = (short)Value(f);
            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        TakeStream take = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "ramp");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    // an input whose frame f carries f in both channels; it can run something while it is pulled
    private sealed class Counting : IFuseInput
    {
        private long frame;

        public Action? During { get; set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            During?.Invoke();
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = (int)(frame + f);
            frame += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    private sealed class Keep : Ample.Audio.Streaming.IStreamingEffect
    {
        public string BlockType => "keep";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }
}
