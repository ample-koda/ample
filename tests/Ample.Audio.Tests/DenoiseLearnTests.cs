using Ample.Audio.Engine;
using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>A noise floor that is learnt ahead (<see cref="DenoiseInput.Learn"/>) is the one a twin would have learnt itself.</summary>
public sealed class DenoiseLearnTests
{
    private const int Rate = 44100;

    [Theory]
    [InlineData("", "")]
    [InlineData("math", "ample-legacy-v0.2.2")]
    [InlineData("noise", "start 0.2 s")]   // another floor than the one that was learnt ahead
    public void A_twin_of_a_floor_that_was_learnt_ahead_sounds_the_same_to_the_bit(string name, string value)
    {
        System.Random random = new(5);
        float[] take = [.. Enumerable.Range(0, Rate).Select(i => (float)(((random.NextDouble() - 0.5) * 0.02) + (i > Rate / 2 ? 0.3 * Math.Sin(i * 0.05) : 0)))];
        string Turned(string n) => n == name ? value : string.Empty;
        DenoiseInput ahead = new([take], Rate);
        ahead.Learn(_ => string.Empty, FloatMode.All);
        Assert.Equal(Play(new DenoiseInput([take], Rate), take, Turned), Play(ahead, take, Turned));
    }

    private static float[] Play(DenoiseInput input, float[] take, Func<string, string> text)
    {
        IStreamingEffect twin = StreamingEffects.Denoise(text, input, 1);
        short[] steps = [.. take.Select(v => FloatTake.Round(v))];
        int[] sound = [.. steps.Select(v => (int)v)];
        for (int at = 0; at + 441 <= sound.Length; at += 441) twin.Process(sound.AsSpan(at, 441), 441, at);
        return [.. sound.Select(v => (float)v)];
    }
}
