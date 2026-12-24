using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A take with no effect after it has no ring: only the feeder thread reads it ahead. A thread that may wait must not hear silence when that thread is late
/// (PulseModeTests was red now and then on a loaded PC, at a multiple of the 512 frames of a chunk).
/// </summary>
public sealed class TakeWaitTests
{
    private const int Rate = 44100, Frames = 150_000;   // more than three times what a take keeps ahead (48 chunks of 512)

    private static short At(int frame, int step) => (short)(((frame * step) % 20011) + 1);

    // a take the feeder leaves alone: what it reads ahead once is all there is, unless the reader does it
    private static TakeStream Held(int step)
    {
        byte[] bytes = new byte[Frames * 4];
        for (int f = 0; f < Frames; f++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(f * 4), At(f, step));
            BitConverter.TryWriteBytes(bytes.AsSpan((f * 4) + 2), At(f, step));
        }

        return new TakeStream(new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(Rate, 16, 2)), Rate, 2) { FedByBranch = true };
    }

    private static MixSource Mix(params TakeStream[] takes)
    {
        BlockNode mixer = new() { Type = "mixer", Name = "blend" };
        mixer.Parameters.Add(new Parameter("gains", string.Join(' ', takes.Select(_ => "-12")), 0));
        return new MixSource(mixer, Enumerable.Range(0, takes.Length).ToDictionary(i => "in" + (i + 1), i => new FuseChainVoice(takes[i], [])));
    }

    [Fact]
    public void A_thread_that_may_wait_reads_a_take_itself_when_the_feeder_is_late()
    {
        using TakeStream one = Held(3), two = Held(7), alone = Held(3), other = Held(7);
        FuseChainVoice sum = new(Mix(one, two), []), first = new(Mix(alone), []), second = new(Mix(other), []);
        bool was = FuseWorkers.BeginWait();
        try
        {
            int[] both = new int[882], a = new int[882], b = new int[882];
            for (int at = 0; at + 441 <= Frames; at += 441)
            {
                Assert.Equal((441, 441, 441), (sum.Pull(both, 441), first.Pull(a, 441), second.Pull(b, 441)));
                for (int f = 0; f < 441; f++)
                {
                    // -12 dB is 8231 of 32768: worked out from the take itself, so a frame that is late or missing shows
                    int left = At(at + f, 3) * 8231 / 32768, right = At(at + f, 7) * 8231 / 32768;
                    Assert.True(Math.Abs(a[2 * f] - left) <= 1 && Math.Abs(b[2 * f] - right) <= 1, $"one take at {at + f}: {a[2 * f]} for {left}, {b[2 * f]} for {right}");
                    Assert.True(Math.Abs(both[2 * f] - left - right) <= 2, $"the sum at {at + f}: {both[2 * f]} for {left + right}");
                }
            }
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }
    }

    // a disk that takes 0.6 s for one read of another thread than the one that made it (a virtual machine on a busy server): longer than a worker waits
    private sealed class SlowFile(byte[] bytes, int slowFrom) : MemoryStream(bytes)
    {
        private readonly int maker = Environment.CurrentManagedThreadId;
        private int reads;
        private int slowed;

        public bool WasSlow => Volatile.Read(ref slowed) == 1;

        public override int Read(byte[] buffer, int offset, int count)
        {
            Wait();
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            Wait();
            return base.Read(buffer);
        }

        private void Wait()
        {
            if (Interlocked.Increment(ref reads) < slowFrom || Environment.CurrentManagedThreadId == maker || Interlocked.Exchange(ref slowed, 1) == 1) return;
            Thread.Sleep(600);   // test-pattern-ok: it is the slow disk; a slower machine only makes the wait that is tested longer
        }
    }

    // a branch with an effect has a ring that a worker fills: the worker reads the file, and the thread that waits for the ring must not hear the time that takes as silence
    [Fact]
    public void A_thread_that_may_wait_hears_no_silence_while_a_worker_reads_a_slow_file()
    {
        byte[] bytes = new byte[Frames * 4];
        for (int f = 0; f < Frames; f++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(f * 4), At(f, 3));
            BitConverter.TryWriteBytes(bytes.AsSpan((f * 4) + 2), At(f, 3));
        }

        using SlowFile file = new(bytes, 60);
        using FuseWorkers pool = new(1, interactive: false);
        using TakeStream take = new(new RawSourceWaveStream(file, new WaveFormat(Rate, 16, 2)), Rate, 2);
        Ample.Audio.Streaming.IStreamingEffect same = Ample.Audio.Streaming.StreamingEffects.Create("volume", name => name == "gain" ? "0" : string.Empty, Rate, 2)!;
        FuseBranch ring = new(new FuseChainVoice(take, [("level", same, new BlockMeter())]), pool, 4096);
        bool was = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[882];
            for (int at = 0; at + 441 <= Frames; at += 441)
            {
                if (!file.WasSlow) SpinWait.SpinUntil(() => file.WasSlow || ring.FillShare > 0.8, 5000);   // the worker reads the file, not this thread
                ring.Read(got, 441);
                for (int f = 0; f < 441; f++) Assert.True(got[2 * f] == At(at + f, 3), $"frame {at + f}: {got[2 * f]} for {At(at + f, 3)}");
            }
        }
        finally
        {
            FuseWorkers.EndWait(was);
            ring.RetireAll();
        }

        Assert.True(file.WasSlow, "no read was slow: the test says nothing");
        Assert.Equal(0, ring.Underruns);
    }

    // the audio thread never reads a file and never waits: it hears a gap, and the take is in its place again after it
    [Fact]
    public void The_audio_thread_hears_a_gap_and_the_take_comes_back_in_its_place()
    {
        using TakeStream take = Held(3);
        FuseChainVoice voice = new(take, []);
        take.Pump();
        int[] got = new int[882];
        int at = 0;
        for (; at < 48 * 512; at += 441) voice.Pull(got, 441);
        Assert.Equal(0, voice.Pull(got, 441) - 441);
        Assert.All(got, s => Assert.Equal(0, s));
        at += 441;
        take.Pump();
        voice.Pull(got, 441);
        Assert.Equal(At(at, 3), got[0]);
        Assert.Equal(At(at + 440, 3), got[880]);
    }
}
