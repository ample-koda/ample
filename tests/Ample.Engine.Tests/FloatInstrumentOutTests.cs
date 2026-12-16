using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The float end of the instruments and the master in ample 3 (plan/float-ample4/INSTRUMENTS.md): the sum divided by 32768 with no round, clip or limit,
/// and the 16-bit bytes of ample 2 unchanged. The renderer tests need the table moves of INSTRUMENTS.md (click, silence, basskit in FloatNative).
/// </summary>
public sealed class FloatInstrumentOutTests
{
    private const int Rate = 44100;

    private static RenderRequest Request(string type, int length, int version, bool all, Dictionary<string, byte[]>? inputs = null)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        return new RenderRequest(block, EngineRig.Spec.Templates[type], Rate, length, 1, 1, new HashSet<int> { 1 }, inputs ?? [], 0, Path.GetTempPath())
        { AmpleVersion = version, FloatTakes = all, FloatAll = all };
    }

    private static async Task<byte[]> AudioAsync(RenderRequest r) =>
        (await BuiltInRenderers.All.Single(x => x.BlockType == r.Block.Type).RenderAsync(r, CancellationToken.None)).First(o => o.Role is "audio" or "out").Data;

    [Fact]
    public void A_sum_over_full_scale_stays_above_one_in_the_float_take()
    {
        byte[] take = InstrumentOut.Encode([40000, -50000, 100], null, 3, Rate, "hard", true, CancellationToken.None);
        float[] left = FloatTake.Decode(take).Left;
        Assert.Equal(40000 / 32768f, left[0]);
        Assert.Equal(-50000 / 32768f, left[1]);
        Assert.Equal(100 / 32768f, left[2]);
    }

    [Fact]
    public void The_same_sum_in_a_16_bit_song_is_clipped_to_full_scale()
    {
        byte[] take = InstrumentOut.Encode([40000, -50000, 100], null, 3, Rate, "hard", false, CancellationToken.None);
        Assert.False(FloatTake.Is(take));
        short[] left = Wav.Decode(take).Samples;
        Assert.Equal(short.MaxValue, left[0]);
        Assert.Equal(short.MinValue, left[1]);
    }

    [Theory]
    [InlineData(1L, 0)]
    [InlineData(70000L, 0)]
    [InlineData(65536L, 16384)]
    [InlineData(-98304L, 49152)]
    public void A_gained_sum_is_the_sum_times_the_Q15_gain_over_32768_twice(long sum, int gain)
    {
        double expected = gain == 0 ? sum / 32768.0 : sum * (double)gain / 32768.0 / 32768.0;
        Assert.Equal((float)expected, InstrumentOut.Gained(sum, gain));
    }

    [Fact]
    public void The_end_fade_gains_run_from_one_to_zero_and_the_float_fade_keeps_fractions()
    {
        Assert.Equal(32768, EndDeclick.GainOf(0, 100));
        Assert.Equal(0, EndDeclick.GainOf(99, 100));
        double[] buffer = new double[4410];
        Array.Fill(buffer, 1.5);
        EndDeclick.ApplyFloat(buffer, buffer.Length, Rate);
        int fade = EndDeclick.FadeOf(buffer.Length, Rate);
        Assert.Equal(1.5, buffer[buffer.Length - fade - 1]);
        Assert.Equal(1.5 * EndDeclick.GainOf(1, fade) / 32768.0, buffer[buffer.Length - fade + 1]);
        Assert.NotEqual(Math.Floor(buffer[buffer.Length - fade + 1]), buffer[buffer.Length - fade + 1]);
        Assert.Equal(0.0, buffer[^1]);
    }

    [Fact]
    public void The_float_fade_leaves_a_silent_end_alone()
    {
        double[] buffer = new double[4410];
        buffer[10] = 1000;
        EndDeclick.ApplyFloat(buffer, buffer.Length, Rate);
        Assert.Equal(1000, buffer[10]);
    }

    [Fact]
    public void The_master_tail_cuts_a_float_take_where_it_is_quiet_and_keeps_it_float()
    {
        float[] left = new float[Rate * 4];
        for (int i = 0; i < Rate; i++) left[i] = 0.25f * MathF.Sin(i * 0.05f);
        byte[] take = FloatTake.Encode(left, null, Rate);
        byte[] cut = MasterTail.Cut(take, Rate / 2);
        Assert.True(FloatTake.Is(cut));
        float[] kept = FloatTake.Decode(cut).Left;
        Assert.True(kept.Length < left.Length);
        Assert.True(kept.Length >= Rate / 2);
    }

    [Fact]
    public void A_value_far_below_one_16_bit_step_counts_as_quiet_in_EndFloat_and_a_step_does_not()
    {
        float[] faint = new float[Rate * 2];
        Array.Fill(faint, 1e-7f);
        Assert.Equal(1000, MasterTail.EndFloat([faint], 1000, Rate));
        float[] loud = new float[Rate * 2];
        Array.Fill(loud, 0.01f);
        Assert.Equal(loud.Length, MasterTail.EndFloat([loud], 1000, Rate));
    }

    [Fact]
    public void The_float_master_keeps_values_between_16_bit_steps_and_limits_to_the_ceiling()
    {
        float[] mix = new float[Rate];
        for (int i = 0; i < mix.Length; i++) mix[i] = 0.3f * MathF.Sin(i * 0.03f) * 0.99f + 1e-6f;
        mix[5000] = 3f;
        float[] got = FloatTake.Decode(FloatMaster.RenderFloat(FloatTake.Encode(mix, null, Rate), -100)).Left;
        Assert.True(got.Max(Math.Abs) <= (float)FloatMaster.Ceiling(-100) + 1e-6f);
        Assert.Contains(got, v => v != 0 && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 0.01f);
    }

    [Fact]
    public void A_bass_hit_gives_the_integer_step_in_16_bit_and_its_fraction_in_float()
    {
        // a beat of 499 frames and a level of 30001: with 500 and 32768 every envelope step is whole and no fraction can show
        BassHit a = new(0, 499, FixedAudio.Increment(45, Rate), 0, 499, 30001, 45), b = new(0, 499, FixedAudio.Increment(45, Rate), 0, 499, 30001, 45);
        bool fraction = false;
        for (int i = 0; i < 499; i++)
        {
            int whole = a.Step();
            double wide = b.StepWide();
            Assert.True(Math.Abs(wide - whole) < 2.0, $"step {i}: {wide} against {whole}");   // two truncations in 16 bit: the envelope and the product
            fraction |= wide != Math.Floor(wide);
        }

        Assert.True(fraction);
    }

    [Fact]
    public void A_float_loudness_reading_equals_the_16_bit_one_for_whole_steps_and_sees_a_value_under_one_step()
    {
        short[] pcm = [.. Enumerable.Range(0, Rate * 2).Select(i => (short)Math.Round(8000 * Math.Sin(i * 0.05)))];
        float[] floats = [.. pcm.Select(v => v / 32768f)];
        LoudnessMeter a = new(1, Rate), b = new(1, Rate);
        a.Add([pcm], pcm.Length);
        b.Add([floats], floats.Length);
        Assert.Equal(a.IntegratedLufs, b.IntegratedLufs);
        Assert.Equal(a.SamplePeak, b.SamplePeak);
        LoudnessMeter faint = new(1, Rate);
        faint.Add([[.. Enumerable.Repeat(0.00001f, Rate)]], Rate);
        Assert.True(faint.SamplePeakExact > 0.3 && faint.SamplePeakExact < 0.4);
    }

    [Fact]
    public void A_float_final_keeps_fractions_through_the_fades()
    {
        float[] side = [.. Enumerable.Repeat(0.5f, Rate * 4)];
        FinalSpec spec = new("f", 1, 1, 0.5, 0, "wav");
        (float[] l, _) = FinalsStore.CutFloat(side, side, Rate, 120, spec);
        Assert.Equal(Rate * 2, l.Length);
        Assert.Equal(0f, l[0]);
        Assert.InRange(l[100], 0.0001f, 0.5f);
    }

    [Fact]
    public async Task Silence_is_a_float_take_in_ample_3_and_the_old_16_bit_bytes_before()
    {
        byte[] four = await AudioAsync(Request("silence", Rate, 4, true));
        byte[] three = await AudioAsync(Request("silence", Rate, 3, false));
        Assert.True(FloatTake.Is(four));
        Assert.False(FloatTake.Is(three));
        Assert.All(FloatTake.Decode(four).Left, v => Assert.Equal(0f, v));
    }

    [Fact]
    public async Task Click_bursts_fall_without_an_integer_step_in_ample_3_and_with_it_in_ample_2()
    {
        byte[] four = await AudioAsync(Request("click", Rate, 4, true));
        byte[] three = await AudioAsync(Request("click", Rate, 3, false));
        Assert.True(FloatTake.Is(four));
        Assert.False(FloatTake.Is(three));
        float[] f = FloatTake.Decode(four).Left;
        short[] s = Wav.Decode(three).Samples;
        Assert.Contains(f, v => v != 0 && Math.Abs(v * 32768f - MathF.Round(v * 32768f)) > 0.01f);
        Assert.Equal(f.Length, s.Length);
        for (int i = 0; i < 200; i++) Assert.True(Math.Abs((f[i] * 32768.0) - s[i]) < 1.0, $"frame {i}: {f[i] * 32768.0} against {s[i]}");
    }
}
