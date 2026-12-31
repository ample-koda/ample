using System.IO;
using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What throws while a buffer for the sound card is filled never reaches the output, and is told once. The test is the device: no sound card is opened.
/// </summary>
[Collection(MeasuredAlone.Name)]   // it listens to every fault that is told
public sealed class SoundCardFaultTests : IDisposable
{
    private readonly List<string> told = [];
    private readonly Action<string, Exception>? before = LiveFault.Told;
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private readonly AudioMix mix = new(48000, 2);
    private readonly IWaveProvider device;
    private readonly byte[] buffer = new byte[480 * 2 * sizeof(float)];

    public SoundCardFaultTests()
    {
        LiveFault.Told = (what, fault) => { lock (told) told.Add(what + ": " + fault.Message); };
        device = output.AttachForTests(mix);
    }

    public void Dispose()
    {
        LiveFault.Told = before;
        output.Dispose();
    }

    [Fact]
    public void A_voice_that_throws_is_told_once_and_the_others_play_on()
    {
        mix.Add(new Tone(0.25f));
        mix.Add(new Tone(0.25f, fails: true));
        for (int i = 0; i < 5; i++) Assert.True(Heard());
        Says("A sound is silent until the next Play: this voice fails");
    }

    [Fact]
    public void What_throws_behind_the_mix_does_not_take_the_sound_away()
    {
        mix.Add(new Tone(0.25f));
        output.Filling = after => { if (after) throw new InvalidOperationException("the recording fails"); };
        for (int i = 0; i < 5; i++) Assert.True(Heard());
        Assert.Equal(5 * 480, mix.FramesMixed);
        Says("The recording, the headphones or the meters miss a part of the sound: the recording fails");
    }

    [Fact]
    public void A_mix_that_throws_gives_silence_with_a_clock_that_stands_still_and_plays_on_when_it_can()
    {
        mix.Add(new Tone(0.25f));
        bool fails = true;
        output.Filling = after => { if (!after && fails) throw new InvalidOperationException("the mix fails"); };
        for (int i = 0; i < 5; i++) Assert.False(Heard());
        Assert.Equal(0, mix.FramesMixed);
        Assert.False(output.SongSilent);   // a moment is no reason to stop
        for (int i = 0; i < 100; i++) Heard();
        Assert.True(output.SongSilent);
        Assert.Equal("the mix fails", output.SongFault?.Message);
        fails = false;
        Assert.True(Heard());
        Assert.False(output.SongSilent);
        Says("A short part of the sound was lost: the mix fails");
    }

    // a second of faults that is spread over a longer time is no reason to stop the song
    [Fact]
    public void A_mix_that_throws_now_and_then_does_not_stop_the_song()
    {
        mix.Add(new Tone(0.25f));
        int buffers = 0;
        output.Filling = after => { if (!after && ++buffers % 10 != 0) throw new InvalidOperationException("the mix fails"); };
        for (int i = 0; i < 300; i++)
        {
            Heard();
            Assert.False(output.SongSilent);
        }
    }

    // a part that was lost is silence of the same length in the recording: a gap would make the rest come too early
    [Fact]
    public void A_recording_keeps_its_time_and_counts_what_was_lost()
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-lost-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            using Performance.MasterRecorder recorder = Performance.MasterRecorder.Start(file, 48000, 2)!;
            output.Tap = recorder;
            mix.Add(new Tone(0.25f));
            int at = 0;
            output.Filling = after =>
            {
                if (at is 3 or 4 && !after) throw new InvalidOperationException("the mix fails");
                if (at == 6 && after) throw new InvalidOperationException("the meters fail");
            };
            for (; at < 10; at++) Heard();
            output.Tap = null;
            Assert.Equal((10 * 480, 0), recorder.Stop());
            Assert.Equal(2 * 480, recorder.Silenced);
            using WaveFileReader read = new(file);
            float[] sound = new float[10 * 480 * 2];
            Assert.Equal(sound.Length, read.ToSampleProvider().Read(sound, 0, sound.Length));
            for (int i = 0; i < sound.Length; i++) Assert.Equal(i / (480 * 2) is 3 or 4 ? 0f : 0.25f, sound[i], 0.001f);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // the transport stops on this: it said "playing" for a song that was silent for good
    [Fact]
    public void A_song_that_throws_counts_as_silent_until_a_song_comes_in()
    {
        Tone bad = new(0.25f, fails: true, song: true);
        mix.Add(bad);
        Assert.False(output.SongSilent);
        Heard();
        Assert.True(output.SongSilent);
        Assert.Equal("this voice fails", output.SongFault?.Message);
        mix.Add(new Tone(0.25f));   // a click or a key is not the song
        Assert.True(output.SongSilent);
        mix.Remove(bad);
        Assert.False(output.SongSilent);
        Says("The song is silent until the next Play: this voice fails");
    }

    // while a tree is made again the old one and the new one are both in the mix: the window stopped the new one for a fault of the old one
    [Fact]
    public void A_song_that_throws_beside_another_song_stops_nothing()
    {
        mix.Add(new Tone(0.25f, song: true));
        mix.Add(new Tone(0.25f, fails: true, song: true));
        Assert.True(Heard());
        Assert.False(output.SongSilent);
        Says("A short part of the sound was lost: this voice fails");
    }

    // the new tree throws in its first buffer, while the old one still fades out: the window went on saying that it plays
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_song_that_threw_beside_another_counts_when_that_one_ends(bool clickCame)
    {
        Tone leaves = new(0.25f, song: true, buffers: 2), bad = new(0.25f, fails: true, song: true);
        mix.Add(leaves);
        mix.Add(bad);
        Assert.True(Heard());
        Assert.False(output.SongSilent);
        if (clickCame) mix.Add(new Tone(0.25f));   // the list of voices is made again: the fault stays
        Heard();
        Assert.True(output.SongSilent);
        Assert.Equal("this voice fails", output.SongFault?.Message);
        mix.Remove(leaves);   // the old one is taken out a moment later
        Assert.True(output.SongSilent);
        mix.Add(new Tone(0.25f, song: true));
        Assert.False(output.SongSilent);
    }

    [Fact]
    public void The_same_fault_is_told_again_after_a_new_Play()
    {
        for (int play = 1; play <= 2; play++)
        {
            Tone bad = new(0.25f, fails: true, song: true);
            mix.Add(bad);
            Heard();
            Assert.True(SpinWait.SpinUntil(() => { lock (told) return told.Count == play; }, 10_000), $"play {play}: nobody was told");
            mix.Remove(bad);
        }
    }

    private bool Heard()
    {
        Array.Fill(buffer, (byte)1);
        Assert.Equal(buffer.Length, device.Read(buffer, 0, buffer.Length));
        return buffer.Any(b => b != 0);
    }

    // told from another thread than the one of the sound card
    private void Says(string line)
    {
        Assert.True(SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 10_000), "nobody was told");
        lock (told) Assert.Equal([line], told);
    }

    private sealed class Tone(float level, bool fails = false, bool song = false, int buffers = int.MaxValue) : IAudioVoice, Ample.Serendipity.MidiLive.ISongVoice
    {
        private int left = buffers;

        public bool IsSong => song;

        public string Name => "tone";

        public bool Render(Span<float> interleaved, int frames)
        {
            if (fails) throw new InvalidOperationException("this voice fails");
            foreach (ref float v in interleaved) v += level;
            return --left > 0;
        }
    }
}
