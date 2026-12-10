using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

// review of #2084: a device that is closing keeps its audio thread running until it stopped (tens to hundreds of ms); in that time the clock must not
// run on and the old thread must not write into what the next master owns (the scope, the DJ recording, the headphone cue)
public sealed class AudioCloseWindowTests
{
    private const int Frames = 512;

    private static void Pull(IWaveProvider provider, float[] into)
    {
        byte[] bytes = new byte[into.Length * 4];
        Assert.Equal(bytes.Length, provider.Read(bytes, 0, bytes.Length));
        Buffer.BlockCopy(bytes, 0, into, 0, bytes.Length);
    }

    [Fact]
    public void A_restart_while_the_old_device_stops_starts_where_the_clock_stood_at_the_stop()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        using ManualResetEventSlim stopping = new(false), stopped = new(false);
        output.BeforeLetGo = () =>
        {
            stopping.Set();
            stopped.Wait(TimeSpan.FromSeconds(10));   // a device that is slow to stop
        };
        AudioMix first = new(48000, 2);
        IWaveProvider old = output.AttachForTests(first);
        float[] buffer = new float[Frames * 2];
        Pull(old, buffer);
        Pull(old, buffer);
        output.CloseForTests();   // the stop of the last voice
        long origin = output.FramesPlayed;   // where the transport puts the start of the next play
        Assert.True(stopping.Wait(TimeSpan.FromSeconds(10)), "the device was not let go");
        try
        {
            Pull(old, buffer);   // the old device's thread still runs
            Pull(old, buffer);
            Assert.Equal(origin, output.FramesPlayed);   // the next mix starts at FramesPlayed: it must be the origin
        }
        finally
        {
            stopped.Set();
        }

        Assert.Equal(2 * Frames, origin);
    }

    [Fact]
    public void A_closed_mix_renders_silence_and_writes_nothing_the_next_master_owns()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        using ManualResetEventSlim stopped = new(false);
        output.BeforeLetGo = () => stopped.Wait(TimeSpan.FromSeconds(10));
        AudioMix first = new(48000, 2);
        IWaveProvider old = output.AttachForTests(first);
        float[] buffer = new float[Frames * 2];
        Pull(old, buffer);
        output.Cue.Reset(48000);
        output.Cue.Listening = true;
        Pull(old, buffer);
        long written = output.Cue.Written;
        float[] scope = new float[1024];
        output.Recent(scope);
        long mixed = first.FramesMixed;
        output.CloseForTests();
        try
        {
            AudioMix next = new(48000, 2, output.FramesPlayed);
            IWaveProvider now = output.AttachForTests(next);   // the next master
            Array.Fill(buffer, 0.5f);
            Pull(old, buffer);   // the old thread, after the close
            Assert.All(buffer, v => Assert.Equal(0f, v));
            Assert.Equal(mixed, first.FramesMixed);
            Assert.Equal(written, output.Cue.Written);   // the cue ring has one writer: the master that plays
            float[] after = new float[1024];
            output.Recent(after);
            Assert.Equal(scope, after);
            Pull(now, buffer);
            Assert.Equal(written + Frames, output.Cue.Written);
        }
        finally
        {
            stopped.Set();
        }
    }
}
