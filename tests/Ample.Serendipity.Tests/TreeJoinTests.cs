using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The join of two live trees and of two branches of one tree: a short crossfade, so that a turned knob gives no click where the two differ, and nothing where
/// they are equal. No device: the voices are a held tone.
/// </summary>
public sealed class TreeJoinTests
{
    private const int Rate = 48000, Fade = Rate / 100, Line = 5000, Frames = 9000;

    // 110 Hz: at the join the wave is not at zero, and its own steps are small
    private static double Wave(long frame, double gain) => gain * Math.Sin((2 * Math.PI * 110 * frame / Rate) + 1);

    private static double OwnStep(double gain) => gain * 2 * Math.PI * 110 / Rate;

    [Theory]
    [InlineData(64)]
    [InlineData(480)]
    [InlineData(4096)]
    public void A_tree_that_is_followed_by_an_equal_one_sounds_as_one(int buffer)
    {
        float[] heard = Join(0.5, 0.5, buffer, Fade);
        for (int f = 0; f < Frames; f++) Assert.Equal(Wave(f, 0.5), heard[f * 2], 0.000001);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(480)]
    [InlineData(4096)]
    public void A_tree_with_another_gain_comes_in_without_a_step(int buffer)
    {
        const double Before = 0.5, After = 0.1;
        double most = OwnStep(Before) + ((Before - After) / Fade);
        Assert.True(Largest(Join(Before, After, buffer, 0)) > 4 * most, "the tones do not differ at the join: this test proves nothing");
        float[] heard = Join(Before, After, buffer, Fade);
        Assert.True(Largest(heard) <= most * 1.01, $"a step of {Largest(heard)} where the sound itself makes at most {most}");
        Assert.Equal(Wave(Line - 1, Before), heard[(Line - 1) * 2], 0.00001);   // nothing changes before the line
        Assert.Equal(Wave(Line + Fade, After), heard[(Line + Fade) * 2], 0.00001);   // and after the fade the new one is alone
    }

    // a tree that began at Play was asked in pieces of 256 frames for as long as it played: more work, and a gap was counted once per piece
    [Fact]
    public void A_voice_is_asked_for_whole_buffers_where_nothing_fades()
    {
        List<int> asked = [];
        QuantizedStart played = new(new Asked(asked), QuantizedStart.Now, 2);
        float[] buffer = new float[2 * 1764];
        Assert.True(At(played, 0, buffer, 1764));
        Assert.Equal(1764, Assert.Single(asked));

        asked.Clear();
        QuantizedStart joined = new(new Asked(asked), 1000, 2) { FadeInFrames = Fade };
        Assert.True(At(joined, 1000, buffer, Fade));   // it rises here, in pieces
        Assert.Equal(Fade, asked.Sum());
        asked.Clear();
        Assert.True(At(joined, 1000 + Fade, buffer, 1764));
        Assert.Equal(1764, Assert.Single(asked));
    }

    private sealed class Asked(List<int> frames) : IAudioVoice
    {
        public string Name => "asked";

        public bool Render(Span<float> interleaved, int count)
        {
            frames.Add(count);
            return true;
        }
    }

    [Fact]
    public void The_old_tree_ends_after_the_fade()
    {
        QuantizedStart old = new(new Tone(0.5), QuantizedStart.Now, 2);
        old.StopAt(1000, Fade);
        float[] buffer = new float[2 * 500];
        for (long at = 0; at < 1000; at += 500) Assert.True(At(old, at, buffer, 500));
        Assert.False(At(old, 1000, buffer, 500));   // the fade is over inside this buffer
        Assert.False(At(old, 1500, buffer, 500));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(512)]
    public void A_branch_that_is_followed_by_an_equal_one_sounds_as_one(int pull)
    {
        int[] heard = Swapped(new ToneInput(0.5), new ToneInput(0.5), pull, 0);
        for (int f = 0; f < Frames; f++) Assert.Equal((int)Math.Round(Wave(f, 0.5) * 32767), heard[f * 2]);
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(512, 0)]
    [InlineData(512, 960)]
    public void A_branch_that_sounds_fades_out_under_the_one_that_comes_in(int pull, int fade)
    {
        const double Before = 0.5, After = 0.1;
        int[] heard = Swapped(new ToneInput(Before), new ToneInput(After), pull, fade);
        double most = (OwnStep(Before) + ((Before - After) / Fade)) * 32767;
        int largest = 0;
        for (int f = 1; f < Frames; f++) largest = Math.Max(largest, Math.Abs(heard[f * 2] - heard[(f - 1) * 2]));
        Assert.True(largest <= most + 2, $"a step of {largest} where the sound itself makes at most {most}");
    }

    // the last frame before the line is 0 in both channels: one look at that frame took the tone for silence
    [Fact]
    public void A_tone_that_goes_through_zero_at_the_line_is_not_silence()
    {
        int[] heard = Swapped(new ToneInput(0.5, zeroAt: Line - 1), new ToneInput(0.1), 512, 0);
        double old = Wave(Line, 0.5) * 32767;
        Assert.Equal(old, heard[Line * 2], 1.0);   // the fade begins at the old one
    }

    // most branches that come in replace a silent stand-in: their first note keeps its attack
    [Fact]
    public void A_branch_that_comes_after_silence_is_full_at_once()
    {
        int[] heard = Swapped(new ToneInput(0), new ToneInput(0.5), 512, 0);
        for (int f = Line; f < Frames; f++) Assert.Equal((int)Math.Round(Wave(f, 0.5) * 32767), heard[f * 2]);
    }

    // the tail of a reverb in floats is never exactly 0, and it took the attack of the note that came in
    [Theory]
    [InlineData(0.4f / 32768, true)]
    [InlineData(-0f, true)]
    [InlineData(0.01f, false)]
    public void In_floats_less_than_half_a_step_of_16_bits_is_silence(float before, bool silent)
    {
        SwapInput swap = new(new FuseChainVoice(new FloatInput(before), []));
        Assert.True(swap.GiveFloat());
        FuseChainVoice next = new(new FloatInput(0.5f), []);
        Assert.True(swap.ComeIn(next, 100, 0, join: true));
        int[] got = new int[2 * 200];
        Assert.Equal(100, swap.Pull(got, 200));
        Assert.Equal(200, swap.Pull(got, 200));
        Assert.Equal(silent ? 0.5f : before, BitConverter.Int32BitsToSingle(got[0]));
    }

    // the lap of a clip that ends where the next begins has nothing after it: no fade there
    [Fact]
    public void A_branch_that_is_not_joined_is_full_at_once()
    {
        int[] heard = Swapped(new ToneInput(0.5), new ToneInput(0.1), 512, 0, join: false);
        Assert.Equal((int)Math.Round(Wave(Line, 0.1) * 32767), heard[Line * 2]);
    }

    [Fact]
    public void The_old_branch_is_held_until_its_fade_is_over_and_a_jump_ends_the_fade()
    {
        FuseChainVoice old = new(new ToneInput(0.5), []);
        SwapInput swap = new(old);
        Assert.True(swap.ComeIn(new FuseChainVoice(new ToneInput(0.1), []), 100, 0, join: true));
        int[] got = new int[2 * 200];
        Assert.Equal(100, swap.Pull(got, 200));
        Assert.True(swap.Plays(old));
        swap.Pull(got, 50);
        Assert.NotSame(old, swap.Current);
        Assert.True(swap.Plays(old), "whoever retires it would take it away while it is heard");
        swap.SeekTo(4000);
        Assert.False(swap.Plays(old));
        swap.Pull(got, 1);
        Assert.Equal((int)Math.Round(Wave(4000, 0.1) * 32767), got[0]);
    }

    private static float[] Join(double before, double after, int buffer, int fade)
    {
        QuantizedStart old = new(new Tone(before), QuantizedStart.Now, 2);
        QuantizedStart next = new(new Tone(after, Line), Line, 2) { FadeInFrames = fade };
        old.StopAt(Line, fade);
        float[] heard = new float[Frames * 2];
        for (int at = 0; at < Frames; at += buffer)
        {
            int n = Math.Min(buffer, Frames - at);
            Span<float> part = heard.AsSpan(at * 2, n * 2);
            old.BufferStartsAt(at);
            next.BufferStartsAt(at);
            old.Render(part, n);
            next.Render(part, n);
        }

        return heard;
    }

    private static bool At(QuantizedStart voice, long at, float[] buffer, int frames)
    {
        voice.BufferStartsAt(at);
        return voice.Render(buffer, frames);
    }

    private static double Largest(float[] heard)
    {
        double most = 0;
        for (int f = 1; f < heard.Length / 2; f++) most = Math.Max(most, Math.Abs(heard[f * 2] - heard[(f - 1) * 2]));
        return most;
    }

    private static int[] Swapped(ToneInput before, ToneInput after, int pull, int fade, bool join = true)
    {
        SwapInput swap = new(new FuseChainVoice(before, []));
        Assert.True(swap.ComeIn(new FuseChainVoice(after, []), Line, fade, join));
        int[] heard = new int[Frames * 2];
        for (int at = 0; at < Frames;) at += swap.Pull(heard.AsSpan(at * 2), Math.Min(pull, Frames - at));
        return heard;
    }

    private sealed class Tone(double gain, long from = 0) : IAudioVoice
    {
        private long at = from;

        public string Name => "tone";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++, at++)
            {
                interleaved[f * 2] += (float)Wave(at, gain);
                interleaved[(f * 2) + 1] += (float)Wave(at, gain);
            }

            return true;
        }
    }

    private sealed class FloatInput(float level) : IFuseInput
    {
        private long at;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 4096;

        public long NextFrame() => at;

        public bool GiveFloat() => true;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(BitConverter.SingleToInt32Bits(level));
            at += frames;
            return frames;
        }

        public void SeekTo(long frame) => at = frame;

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }
    }

    private sealed class ToneInput(double gain, long zeroAt = -1) : IFuseInput
    {
        private long at;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 4096;

        public long NextFrame() => at;

        public int Pull(Span<int> into, int frames)
        {
            for (int f = 0; f < frames; f++, at++) into[f * 2] = into[(f * 2) + 1] = at == zeroAt ? 0 : (int)Math.Round(Wave(at, gain) * 32767);
            return frames;
        }

        public void SeekTo(long frame) => at = frame;

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }
    }
}
