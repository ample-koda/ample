using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Audio.Tests;

/// <summary>Float samples carried as bit patterns in integer buffers (the live chain and the segment planner), and the per-block float answer.</summary>
public sealed class FloatLaneTests
{
    [Fact]
    public void Widen_then_round_gives_the_16_bit_samples_back()
    {
        int[] samples = [0, 1, -1, 32767, -32768, 12345];
        int[] copy = [.. samples];
        FloatLane.Widen(copy);
        Assert.Equal(1f / 32768f, FloatLane.As(copy)[1]);
        FloatLane.Round(copy);
        Assert.Equal(samples, copy);
    }

    /// <summary>The edges of the rounding: halves and their neighbours, zeros of both signs, subnormals, the ends of 16 bits, over full scale, infinities and NaNs.</summary>
    private static List<float> Edges()
    {
        List<float> edges =
        [
            0f, -0f, float.Epsilon, -float.Epsilon, BitConverter.Int32BitsToSingle(0x007FFFFF), BitConverter.Int32BitsToSingle(0x00800000),
            1f, -1f, 2f, -2f, float.MaxValue, float.MinValue, float.PositiveInfinity, float.NegativeInfinity, float.NaN,
            BitConverter.Int32BitsToSingle(0x7F800001), BitConverter.Int32BitsToSingle(unchecked((int)0xFFFFFFFF)),
        ];
        for (int step = -32770; step <= 32770; step++)
        {
            float half = (step + 0.5f) / 32768f;
            edges.AddRange([step / 32768f, half, MathF.BitDecrement(half), MathF.BitIncrement(half)]);
        }

        return edges;
    }

    private static int[] Bits(IEnumerable<float> values) => [.. values.Select(BitConverter.SingleToInt32Bits)];

    // the first sample that is not what the one-sample rule gives, or null
    private static string? Differs(int[] bits)
    {
        int[] made = [.. bits];
        FloatLane.Round(made);
        for (int i = 0; i < bits.Length; i++)
        {
            int asked = FloatTake.Round(BitConverter.Int32BitsToSingle(bits[i]));
            if (made[i] != asked) return $"0x{bits[i]:X8} at {i}: {made[i]}, not {asked}";
        }

        return null;
    }

    [Fact]
    public void Round_gives_what_FloatTake_gives_at_every_edge()
    {
        Assert.Null(Differs(Bits(Edges())));
    }

    [Fact]
    public void Round_gives_what_FloatTake_gives_over_the_whole_range_of_floats()
    {
        // one float in 2003 (a prime, so every low bit is met), over all 2^32 bit patterns
        int[] bits = new int[(int)((1L << 32) / 2003)];
        for (int i = 0; i < bits.Length; i++) bits[i] = unchecked((int)(i * 2003L));
        Assert.Null(Differs(bits));
    }

    [Fact]
    public void Round_and_Widen_do_every_length_and_nothing_outside_it()
    {
        int[] edges = Bits(Edges().Take(17).Concat([0.3f, -0.3f, 0.5f / 32768, -0.5f / 32768, 1.5f / 32768, -2.5f / 32768])), steps = [.. Enumerable.Range(-20, 41)];
        for (int length = 0; length <= 40; length++)
        {
            int[] made = new int[length + 2], wide = new int[length + 2];
            for (int i = 0; i < made.Length; i++) (made[i], wide[i]) = (edges[i % edges.Length], steps[i % steps.Length] * 1638);
            int[] before = [.. made], narrow = [.. wide];
            FloatLane.Round(made.AsSpan(1, length));
            FloatLane.Widen(wide.AsSpan(1, length));
            for (int i = 0; i < made.Length; i++)
            {
                bool inside = i > 0 && i <= length;
                Assert.Equal(inside ? FloatTake.Round(BitConverter.Int32BitsToSingle(before[i])) : before[i], made[i]);
                Assert.Equal(inside ? BitConverter.SingleToInt32Bits(narrow[i] / 32768f) : narrow[i], wide[i]);
            }
        }
    }

    [Fact]
    public void Widen_gives_the_same_floats_as_a_division()
    {
        int[] steps = [.. Enumerable.Range(-70000, 140001), int.MinValue, int.MaxValue, 16777217, -16777219], wide = [.. steps];
        FloatLane.Widen(wide);
        Assert.Equal(steps.Select(s => BitConverter.SingleToInt32Bits(s / 32768f)), wide);
    }

    /// <summary>All 2^32 floats, some 15 s on four threads: asked for with AMPLE_ALL_FLOATS=1.</summary>
    [AllFloatsFact]
    [Trait("Speed", "Slow")]
    public void Round_gives_what_FloatTake_gives_for_every_float()
    {
        const int Part = 1 << 20;
        string?[] found = new string?[1 << 12];
        Parallel.For(0, found.Length, part =>
        {
            int[] bits = new int[Part];
            for (int i = 0; i < Part; i++) bits[i] = unchecked((int)(((long)part * Part) + i));
            found[part] = Differs(bits);
        });
        Assert.All(found, Assert.Null);
    }

    private sealed class AllFloatsFactAttribute : FactAttribute
    {
        public AllFloatsFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("AMPLE_ALL_FLOATS") != "1") Skip = "all 2^32 floats: asked for with AMPLE_ALL_FLOATS=1";
        }
    }

    [Fact]
    public void Fill_writes_the_frames_of_a_take_as_floats_and_silence_outside_it()
    {
        float[][] mix = [[1.5f, 2.5f, 3.5f], [-1f, -2f, -3f]];
        int[] buffer = new int[2 * 4];
        FloatLane.Fill(mix, -1, buffer);
        Assert.Equal([0f, 0f, 1.5f, -1f, 2.5f, -2f, 3.5f, -3f], FloatLane.As(buffer).ToArray());
        int[] mono = new int[2 * 2];
        FloatLane.Fill([[0.25f]], 0, mono);
        Assert.Equal([0.25f, 0.25f, 0f, 0f], FloatLane.As(mono).ToArray());
    }

    [Theory]
    [InlineData("volume", "", FloatMode.All, true)]
    [InlineData("volume", "16", FloatMode.All, false)]
    [InlineData("volume", "", FloatMode.None, false)]
    [InlineData("eq", "", FloatMode.All, true)]
    [InlineData("eq", "", FloatMode.Legacy, false)]
    [InlineData("compressor", "float", FloatMode.All, true)]
    [InlineData("choir", "float", FloatMode.All, false)]
    public void A_block_keeps_a_float_take_by_its_type_the_song_and_its_own_takes_word(string type, string takes, FloatMode mode, bool expected)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        if (takes.Length > 0) block.Parameters.Add(new Parameter("takes", takes, 0));
        Assert.Equal(expected, TakePrecision.MakesFloat(block, mode));
    }
}
