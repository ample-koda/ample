using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The live Delay Llama voice (plan S3): it is silent until a note, sings at once, ends after its release, mixes into the buffer and never allocates.</summary>
public sealed class LlamaStreamTests
{
    private const int Rate = 48000;

    private static double Energy(LlamaStream s, int frames)
    {
        float[] l = new float[frames], r = new float[frames];
        s.Render(l, r);
        return l.Sum(x => (double)x * x) + r.Sum(x => (double)x * x);
    }

    [Fact]
    public void It_is_silent_without_a_note_sings_after_one_and_is_quiet_again_after_the_release()
    {
        LlamaStream s = new(Rate);
        Assert.Equal(0, Energy(s, 4800));
        s.NoteOn(57, 100);
        Assert.True(Energy(s, 4800) > 1, "a note sings within the first 100 ms");
        s.NoteOff(57);
        Energy(s, Rate);   // the release is 180 ms, the leveler settles
        Assert.True(Energy(s, 4800) < 1e-6);
        Assert.Equal(0, s.Held);
    }

    [Fact]
    public void A_second_note_is_legato_and_letting_it_go_returns_to_the_first()
    {
        LlamaStream s = new(Rate);
        s.NoteOn(57, 100);
        s.NoteOn(64, 100);
        Assert.Equal(2, s.Held);
        s.NoteOff(64);
        Assert.Equal(1, s.Held);
        Assert.True(Energy(s, 4800) > 1);   // still singing the first note
        s.AllOff();
        Assert.Equal(0, s.Held);
    }

    [Fact]
    public void The_formants_go_through_the_vowel_points()
    {
        Assert.Equal(800, LlamaStream.Formant(0, 0), 6);   // a
        Assert.Equal(280, LlamaStream.Formant(0, 1), 6);   // u
        Assert.Equal(2000, LlamaStream.Formant(1, 0.25), 6);   // e
    }

    [Fact]
    public void The_instrument_mixes_into_the_buffer_takes_notes_from_the_queue_and_does_not_allocate()
    {
        LlamaVoice voice = new(Rate, 2);
        float[] buffer = new float[960 * 2];
        Array.Fill(buffer, 0.25f);
        Assert.True(voice.Render(buffer, 960));
        Assert.All(buffer, x => Assert.Equal(0.25f, x));   // silent: what was there stays (it adds, never overwrites)
        voice.NoteOn(60, 100, 480);
        voice.Render(buffer, 960);
        Assert.Equal(0.25f, buffer[0]);   // the note starts at its frame offset, not before
        Assert.Contains(buffer.Skip(960), x => Math.Abs(x - 0.25f) > 1e-4);
        for (int i = 0; i < 20; i++) voice.Render(buffer, 960);   // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) voice.Render(buffer, 960);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        voice.End();
        Assert.False(voice.Render(buffer, 960));
    }

    [Fact]
    public void The_settings_come_from_the_block_and_a_knob_changes_one_of_them()
    {
        Dictionary<string, string> block = new() { ["vowel"] = "u", ["mouth"] = "auto(1:0, 2:100)", ["glide"] = "120 ms", ["unison"] = "9", ["gain"] = "-12 dB" };
        LlamaSettings s = LlamaSettings.From(n => block.GetValueOrDefault(n), AmpleVersions.Current);
        Assert.Equal((1.0, 0.6, 120.0, 7, -12.0), (s.Vowel, s.Mouth, s.GlideMs, s.Unison, s.GainDb));   // a curve gives the default, the unison is held at 7
        Assert.Equal(0.4, LlamaVoice.With(s, "breath", 40).Breath, 6);
        Assert.Equal(s, LlamaVoice.With(s, "nothing", 1));
    }

    // the limit follows the block's version and its own line, as the build (LlamaLimit.IsLegacy), and the live voice plays the build's output stage
    [Fact]
    public void The_live_voice_bends_loud_peaks_with_the_knee_in_ample_2_and_keeps_them_under_the_ceiling_in_ample_3()
    {
        Dictionary<string, string> loud = new() { ["voice"] = "50", ["mouth"] = "100", ["gain"] = "12 dB" };
        Assert.True(LlamaSettings.From(n => loud.GetValueOrDefault(n), 2).Knee);
        Assert.False(LlamaSettings.From(n => loud.GetValueOrDefault(n), 3).Knee);
        Assert.False(LlamaSettings.From(n => n == "limit" ? "clean" : loud.GetValueOrDefault(n), 2).Knee);
        Assert.True(LlamaSettings.From(n => n == "limit" ? LlamaLimit.Legacy : loud.GetValueOrDefault(n), 3).Knee);

        double Peak(int version)
        {
            LlamaStream s = new(Rate);
            s.Apply(LlamaSettings.From(n => loud.GetValueOrDefault(n), version));
            s.NoteOn(96, 127);
            float[] l = new float[Rate], r = new float[Rate];
            s.Render(l, r);
            return Math.Max(l.Max(Math.Abs), r.Max(Math.Abs));
        }

        double knee = Peak(2), clean = Peak(3);
        Assert.True(knee > Ample.Audio.Engine.DelayLlama.OutputStage.Ceiling, $"the knee lets a loud peak pass the ceiling ({knee})");
        Assert.True(clean <= Ample.Audio.Engine.DelayLlama.OutputStage.Ceiling + 1e-6, $"the clean limit holds the ceiling ({clean})");
    }
}
