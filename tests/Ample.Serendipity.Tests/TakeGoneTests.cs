using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A take that cannot be read any more (its file is gone) gives silence and keeps its place, so the sum it plays in goes on: it gave no frames at all, and the whole sum was silent, or was
/// made one frame at a time on the thread that plays.
/// </summary>
public sealed class TakeGoneTests
{
    private const int Rate = 44100, Frames = 150_000, Buffer = 441;

    private static short At(long frame) => (short)(((frame * 3) % 20011) + 1);

    private static byte[] Bytes()
    {
        byte[] bytes = new byte[Frames * 4];
        for (int f = 0; f < Frames; f++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(f * 4), At(f));
            BitConverter.TryWriteBytes(bytes.AsSpan((f * 4) + 2), At(f));
        }

        return bytes;
    }

    private static TakeStream Take(int failsAt = int.MaxValue)
    {
        TakeStream take = new(new Failing(new MemoryStream(Bytes()), failsAt * 4L), Rate, 2);
        take.SetLoop(0, Frames);
        return take;
    }

    private static MixSource Mix(FuseWorkers? pool, params TakeStream[] takes)
    {
        BlockNode mixer = new() { Type = "mixer", Name = "blend" };
        mixer.Parameters.Add(new Parameter("gains", string.Join(' ', takes.Select(_ => "-12")), 0));
        IStreamingEffect Same() => StreamingEffects.Create("volume", name => name == "gain" ? "0" : string.Empty, Rate, 2)!;
        Dictionary<string, FuseChainVoice> inputs = [];
        foreach (TakeStream t in takes) inputs["in" + (inputs.Count + 1)] = new(t, pool is null ? [] : [("level", Same(), new BlockMeter())]);
        return new MixSource(mixer, inputs, workers: pool);
    }

    // the test is faster than the sound card: a buffer waits until a worker made it
    private static bool IsAhead(FuseChainVoice sum)
    {
        sum.Input.ReadyNow();
        return sum.Ready() && ((MixSource)sum.Input).Rings.All(r => r is null || (r.HeldFrames >= Buffer && !r.Seeking));
    }

    [Theory]
    [InlineData(false, false, 0, 0)]        // it fails at its first read
    [InlineData(false, false, 0, 60_000)]   // and after a jump
    [InlineData(false, false, 30_000, 0)]   // it fails while it plays
    [InlineData(false, false, 30_000, 60_000)]
    [InlineData(true, false, 0, 0)]         // in a ring that a worker fills
    [InlineData(true, false, 0, 60_000)]
    [InlineData(true, false, 30_000, 0)]
    [InlineData(true, false, 30_000, 60_000)]
    [InlineData(false, true, 0, 0)]         // read by a thread that may wait
    [InlineData(false, true, 30_000, 60_000)]
    public void A_take_that_is_gone_is_silent_and_the_one_beside_it_is_heard_in_time(bool ring, bool waits, int failsAt, int jump)
    {
        using FuseWorkers? pool = ring ? new(2, interactive: false) : null;
        foreach (bool goneFirst in new[] { true, false })
        {
            using TakeStream good = Take(), gone = Take(failsAt);
            FuseChainVoice sum = new(Mix(pool, goneFirst ? [gone, good] : [good, gone]), []);
            bool was = waits && FuseWorkers.BeginWait();
            try
            {
                Assert.True(SpinWait.SpinUntil(() => gone.IsClosed || failsAt > 0, 10_000), "the take did not fail");
                if (jump > 0) sum.SeekTo(jump);
                int[] sound = new int[Buffer * 2];
                long at = jump;
                // over the end of the loop too: the place of the silent one goes round with the other
                for (int i = 0; i < (Frames / Buffer) + 50; i++)
                {
                    if (!waits) Assert.True(SpinWait.SpinUntil(() => IsAhead(sum), 10_000), $"the sum is not ready at {at}");
                    Array.Clear(sound);
                    int got = 0, pulls = 0;
                    while (got < Buffer && pulls++ < 200)
                    {
                        int n = sum.Pull(sound.AsSpan(got * 2), Buffer - got);
                        if (n == 0) Thread.Sleep(1);   // test-pattern-ok: the feeder is given a moment to read; what is asserted is the sound, not the time
                        got += n;
                    }

                    Assert.Equal(Buffer, got);
                    for (int f = 0; f < Buffer; f++)
                    {
                        long frame = (at + f) % Frames;
                        int one = At(frame) * 8231 / 32768, heard = sound[2 * f];   // -12 dB
                        bool both = failsAt > 0 && Math.Abs(heard - (2 * one)) <= 2;   // what the other had read before it failed
                        Assert.True(Math.Abs(heard - one) <= 1 || both, $"frame {frame} (the gone one {(goneFirst ? "first" : "second")}): {heard} for {one}");
                    }

                    at += Buffer;
                }
            }
            finally
            {
                if (waits) FuseWorkers.EndWait(was);
                sum.Input.RetireAll();
            }
        }
    }

    // a mix with a silent take does as many runs as one without: not one per frame
    [Theory]
    [InlineData(0)]
    [InlineData(60_000)]
    public void A_take_that_is_gone_gives_a_run_and_its_place_and_not_one_frame(int jump)
    {
        using TakeStream gone = Take(0);
        TakeInput input = new(gone);
        Assert.True(SpinWait.SpinUntil(() => gone.IsClosed, 10_000));
        if (jump > 0) input.SeekTo(jump);
        Assert.Equal((jump, TakeStream.ChunkFrames), (input.NextFrame(), input.Contiguous()));
        int[] sound = [.. Enumerable.Repeat(5, 200)];
        Assert.Equal(100, input.Pull(sound, 100));
        Assert.All(sound, v => Assert.Equal(0, v));
        Assert.Equal(jump + 100, input.NextFrame());
        input.SeekTo(Frames - 10);
        Assert.Equal((Frames - 10, 10), (input.NextFrame(), input.Contiguous()));
        Assert.Equal(10, input.Pull(sound, 100));   // a run ends where the loop does
        Assert.Equal(0, input.NextFrame());
    }

    // a take without a loop ends at its length, also when a run of silence is longer than what is left
    [Fact]
    public void A_take_without_a_loop_that_is_gone_gives_as_many_frames_as_it_is_long()
    {
        using TakeStream gone = new(new Failing(new MemoryStream(new byte[1000 * 4]), 0), Rate, 2);
        TakeInput input = new(gone);
        Assert.True(SpinWait.SpinUntil(() => gone.IsClosed, 10_000));
        input.SeekTo(100);
        int[] sound = new int[700 * 2];
        int frames = 0, got;
        while (input.Contiguous() is var run and > 0)
        {
            Assert.InRange(run, 1, 900 - frames);
            Assert.InRange(got = input.Pull(sound, 700), 1, 900 - frames);
            frames += got;
        }

        Assert.Equal((900, 0), (frames, input.Pull(sound, 700)));
    }

    // the feeder is in the middle of a read when the take is let go of: what it read then comes after the silence began
    [Fact]
    public void A_chunk_that_comes_after_the_take_is_gone_does_not_play_and_the_place_goes_on()
    {
        using ManualResetEventSlim reading = new(false), go = new(false);
        using TakeStream gone = new(new Failing(new MemoryStream(Bytes()), int.MaxValue) { Before = () => { reading.Set(); go.Wait(10_000); } }, Rate, 2);
        gone.SetLoop(0, Frames);
        TakeInput input = new(gone);
        Assert.True(reading.Wait(10_000));
        gone.Retire();
        int[] sound = new int[200];
        Assert.Equal(100, input.Pull(sound, 100));
        go.Set();
        Assert.True(SpinWait.SpinUntil(() => gone.IsClosed, 10_000));
        Assert.True(gone.Contiguous() > 0, "no late chunk: the test shows nothing");
        Assert.Equal((100, TakeStream.ChunkFrames), (input.NextFrame(), input.Contiguous()));
        Assert.Equal(100, input.Pull(sound, 100));
        Assert.All(sound, v => Assert.Equal(0, v));
        Assert.Equal(200, input.NextFrame());
    }

    // a slow disk that then fails: the frames that were given as silence are owed, and the take never gives them
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_take_that_is_late_and_then_gone_owes_nothing_and_goes_on_or_ends(bool loop)
    {
        const int failsAt = 2048;
        using ManualResetEventSlim fail = new(false);
        Stream bytes = new MemoryStream(Bytes());
        using TakeStream take = new(new Failing(bytes, failsAt * 4L) { Before = () => { if (bytes.Position >= failsAt * 4L) fail.Wait(10_000); } }, Rate, 2);
        if (loop) take.SetLoop(0, Frames);
        TakeInput input = new(take);
        Assert.True(SpinWait.SpinUntil(() => take.Available * TakeStream.ChunkFrames >= failsAt, 10_000));
        int[] sound = new int[1000 * 2];
        for (int i = 0; i < 3; i++) Assert.Equal(1000, input.Pull(sound, 1000));   // 952 of them are late
        Assert.Equal(3000 - failsAt, input.Padded);
        fail.Set();
        Assert.True(SpinWait.SpinUntil(() => take.IsClosed, 10_000));
        Assert.Equal((3000, TakeStream.ChunkFrames), (input.NextFrame(), input.Contiguous()));
        bool was = FuseWorkers.BeginWait();
        try
        {
            Assert.Equal(1000, input.Pull(sound, 1000));   // a thread that may wait gets its frames too
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }

        long given = 4000;
        while (given < Frames && input.Pull(sound, 1000) is var got and > 0) given += got;
        Assert.Equal(Frames, given);
        Assert.Equal(loop ? TakeStream.ChunkFrames : 0, input.Contiguous());
        Assert.Equal(3000 - failsAt, input.Padded);   // no silence of the gone take counts as late
    }

    // in a sum a take that is late right after a jump gives silence at once and counts it; when it is let go of then, its place is behind that silence and not back at the jump
    [Fact]
    public void A_take_beside_others_that_is_late_after_a_jump_and_then_gone_keeps_its_place()
    {
        using ManualResetEventSlim reading = new(false), go = new(false);
        using TakeStream take = new(new Failing(new MemoryStream(Bytes()), 0) { Before = () => { reading.Set(); go.Wait(10_000); } }, Rate, 2);
        take.SetLoop(0, Frames);
        TakeInput input = new(take) { Beside = true };
        Assert.True(reading.Wait(10_000));
        input.SeekTo(60_000);
        int[] sound = new int[1000 * 2];
        for (int i = 0; i < 3; i++) Assert.Equal(1000, input.Pull(sound, 1000));
        Assert.Equal((63_000, 3000), (input.NextFrame(), input.Padded));
        go.Set();
        Assert.True(SpinWait.SpinUntil(() => take.IsClosed, 10_000));
        Assert.Equal((63_000, TakeStream.ChunkFrames), (input.NextFrame(), input.Contiguous()));
        Assert.Equal(1000, input.Pull(sound, 1000));
        Assert.Equal((64_000, 3000), (input.NextFrame(), input.Padded));
    }

    // a file that fails from a byte on
    private sealed class Failing(Stream bytes, long from) : WaveStream
    {
        public Action? Before { get; init; }

        public override WaveFormat WaveFormat { get; } = new(Rate, 16, 2);

        public override long Length => bytes.Length;

        public override long Position
        {
            get => bytes.Position;
            set => bytes.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Before?.Invoke();
            return bytes.Position >= from ? throw new IOException("the file is gone") : bytes.Read(buffer, offset, (int)Math.Min(count, from - bytes.Position));
        }
    }
}
