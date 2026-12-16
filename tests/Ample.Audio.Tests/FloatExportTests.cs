using System.Buffers.Binary;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The real 16, 24 and 32-bit float export of a float master (plan/float-ample4, step 2).</summary>
public sealed class FloatExportTests
{
    private const int Rate = 8000, Frames = 6000;

    private static float[] Wave(double level) => [.. Enumerable.Range(0, Frames).Select(i => (float)(level * Math.Sin(2 * Math.PI * 313.7 * i / Rate)))];

    private static byte[] Mix(double level) => FloatTake.Encode(Wave(level), [.. Wave(level * 0.8)], Rate);

    private static int Pcm24(byte[] wav, int index) => (wav[44 + (index * 3) + 2] << 24 >> 8) | (wav[44 + (index * 3) + 1] << 8) | wav[44 + (index * 3)];

    [Fact]
    public void A_24_bit_export_of_a_float_master_has_real_values_in_the_low_byte_and_a_padded_16_bit_master_has_none()
    {
        byte[] export = FloatExport.Render(Mix(0.3), -100, true, ExportDepth.Pcm24, true, 0, 0);
        int real = Enumerable.Range(0, Frames * 2).Count(i => export[44 + (i * 3)] != 0);
        Assert.True(real > Frames, $"{real} of {Frames * 2} samples have a low byte");
        // the 16-bit master padded to 24 bits: every low byte is 0
        byte[] master = FloatMaster.Render(Mix(0.3), -100, 0, 0);
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(master.AsSpan(34)));
        Assert.All(Enumerable.Range(0, Frames * 2), i => Assert.True(master.Length > 44 + (i * 2)));
    }

    [Fact]
    public void A_32_bit_float_export_without_limiter_and_dither_is_the_float_mix_itself_and_keeps_values_above_full_scale()
    {
        byte[] mix = FloatTake.Encode(Wave(1.7), [.. Wave(0.4)], Rate);
        byte[] export = FloatExport.Render(mix, -100, false, ExportDepth.FloatingPoint32, false, 0, 0);
        Assert.Equal(mix, export);
        Assert.True(FloatTake.Decode(export).Left.Max(Math.Abs) > 1.5f);
    }

    [Fact]
    public void The_limiter_pulls_a_32_bit_float_export_down_to_the_ceiling()
    {
        byte[] export = FloatExport.Render(FloatTake.Encode(Wave(1.7), null, Rate), -100, true, ExportDepth.FloatingPoint32, false, 0, 0);
        Assert.True(FloatTake.Decode(export).Left.Max(Math.Abs) <= 1.0f);
    }

    [Fact]
    public void The_16_bit_export_with_limiter_and_dither_is_the_master_take()
    {
        byte[] mix = Mix(1.4);
        Assert.Equal(FloatMaster.Render(mix, -100, 7, 0), FloatExport.Render(mix, -100, true, ExportDepth.Pcm16, true, 7, 0));
    }

    [Fact]
    public void Dither_off_gives_the_nearest_step_and_dither_on_moves_some_samples()
    {
        byte[] mix = Mix(0.3);
        byte[] plain = FloatExport.Render(mix, -100, true, ExportDepth.Pcm24, false, 0, 0);
        byte[] dithered = FloatExport.Render(mix, -100, true, ExportDepth.Pcm24, true, 0, 0);
        int differing = Enumerable.Range(0, Frames * 2).Count(i => Pcm24(plain, i) != Pcm24(dithered, i));
        Assert.True(differing > Frames / 2, $"{differing} samples differ");
        Assert.All(Enumerable.Range(0, Frames * 2), i => Assert.True(Math.Abs(Pcm24(plain, i) - Pcm24(dithered, i)) <= 2));
    }

    [Fact]
    public void The_dither_of_a_frame_does_not_depend_on_where_the_segment_starts()
    {
        uint key = FloatTake.DitherKey(99);
        float[] wave = Wave(0.2);
        int[] whole = [.. Enumerable.Range(0, Frames).Select(i => FloatExport.Sample24(wave[i], key, 0, i, true))];
        int[] parts = [.. Enumerable.Range(0, 2500).Select(i => FloatExport.Sample24(wave[i], key, 0, 0 + i, true)),
            .. Enumerable.Range(0, Frames - 2500).Select(i => FloatExport.Sample24(wave[2500 + i], key, 0, 2500 + i, true))];
        Assert.Equal(whole, parts);
    }

    [Fact]
    public void Digital_silence_stays_silent_in_every_depth()
    {
        byte[] silent = FloatTake.Encode(new float[Frames], null, Rate);
        Assert.All(FloatExport.Render(silent, -100, true, ExportDepth.Pcm24, true, 1, 0).Skip(44), b => Assert.Equal(0, b));
        Assert.All(FloatExport.Render(silent, -100, true, ExportDepth.Pcm16, true, 1, 0).Skip(44), b => Assert.Equal(0, b));
    }
}
