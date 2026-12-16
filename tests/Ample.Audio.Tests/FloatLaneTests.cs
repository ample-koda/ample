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
