using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

// perf review: what the UI reads every frame (the place of a preview, the audio clock, the peak) never waits for the audio thread or for a device that opens
public sealed class AudioLockFreeReadTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task The_place_of_a_preview_is_read_and_a_seek_asked_while_the_audio_thread_reads()
    {
        using BlockingReader inner = new(new WaveFormat(44100, 16, 2), seconds: 10);
        object gate = new();
        PlaybackStream stream = new(inner, gate);
        Task<int> reading = Task.Run(() => stream.Read(new byte[4096], 0, 4096));   // the audio thread, held inside the read (the lock is taken)
        Assert.True(inner.Entered.Wait(Limit), "the read did not start");
        try
        {
            Task<TimeSpan> ui = Task.Run(() =>
            {
                stream.SeekTo(TimeSpan.FromSeconds(3));
                return stream.Played;
            });
            Assert.Same(ui, await Task.WhenAny(ui, Task.Delay(Limit)));   // else the UI waited for the audio thread
            Assert.Equal(TimeSpan.FromSeconds(3), await ui);   // the seek that is asked is the place until it is applied
        }
        finally
        {
            inner.Release.Set();
        }

        Assert.Equal(4096, await reading.WaitAsync(Limit));
        Assert.Equal(4096, stream.Read(new byte[4096], 0, 4096));   // the next read applies the seek
        Assert.InRange(stream.Played.TotalSeconds, 3.0, 3.1);
        Assert.Equal(TimeSpan.FromSeconds(10), stream.Total);
    }

    [Fact]
    public void The_clock_the_peak_and_the_format_of_the_output_are_read_while_its_gate_is_held()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        bool done = false;
        output.WhileGateHeld(() =>
        {
            // a device that opens or closes holds the gate for tens to hundreds of ms; a frame of the UI must not wait for it
            Task reads = Task.Run(() => (output.FramesPlayed, output.Peak, output.SampleRate, output.Channels, output.OpenDeviceId));
            done = reads.Wait(Limit);   // a wait inside the held gate is the point of the test (no await can run under a lock)
            output.Volume = 0.5f;
        });
        Assert.True(done, "a per-frame read waited for the gate of the output");
        Assert.Equal(0.5f, output.Volume);
    }

    [Fact]
    public void The_device_gets_its_buffer_while_the_gate_of_the_output_is_held()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        IWaveProvider device = output.AttachForTests(new AudioMix(48000, 2));
        int got = 0;
        output.WhileGateHeld(() =>
        {
            Task<int> read = Task.Run(() => device.Read(new byte[4096], 0, 4096));
            got = read.Wait(Limit) ? read.Result : -1;   // as above
        });
        Assert.Equal(4096, got);
    }

    // a WAV reader stand-in whose first read waits until the test lets it go
    private sealed class BlockingReader(WaveFormat format, int seconds) : WaveStream
    {
        private long position;

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public override WaveFormat WaveFormat => format;

        public override long Length => (long)format.AverageBytesPerSecond * seconds;

        public override long Position
        {
            get => Interlocked.Read(ref position);
            set => Interlocked.Exchange(ref position, Math.Clamp(value - (value % format.BlockAlign), 0, Length));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!Entered.IsSet)
            {
                Entered.Set();
                Release.Wait();
            }

            int n = (int)Math.Min(count, Length - Position);
            Array.Clear(buffer, offset, n);
            Position += n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Entered.Dispose();
                Release.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
