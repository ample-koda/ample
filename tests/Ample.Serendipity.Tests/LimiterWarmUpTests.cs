using Ample.Audio.Streaming;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A seek warms a chain up for as long as its blocks remember (W66). The master's limiter comes back from a gain reduction in about 300 ms; the compressor rule
/// gave it 180 ms, so after a loud place just before a seek the live master was 1 step off the build for some frames (2026-12-16).
/// </summary>
public sealed class LimiterWarmUpTests
{
    private const int Rate = 44100;

    [Theory]
    [InlineData("master")]
    [InlineData("limiter")]
    public void A_limiter_warmed_up_for_its_memory_is_the_one_that_played_from_the_start(string type)
    {
        string Text(string name) => string.Empty;
        int memory = StreamingEffects.MemoryOf(type, Text, Rate);
        int seek = Rate * 2;
        int[] signal = Signal(seek + Rate, seek - (Rate / 5));   // deep limiting until 200 ms before the place, then a sound under the ceiling
        int[] whole = Run(StreamingEffects.Create(type, Text, Rate, 2)!, signal, 0);
        int[] warmed = Run(StreamingEffects.Create(type, Text, Rate, 2)!, signal, seek - memory);
        for (int i = seek * 2; i < signal.Length; i++)
        {
            Assert.True(whole[i] == warmed[i], $"{type}: warmed up for {memory} frames, frame {i / 2} differs ({warmed[i]} instead of {whole[i]})");
        }
    }

    [Fact]
    public void The_master_remembers_longer_than_the_compressor_rule_gave_it()
    {
        Assert.True(StreamingEffects.MemoryOf("master", _ => string.Empty, Rate) > 180 * Rate / 1000);
    }

    // a saw far over the ceiling until `loudUntil`, then the same saw well under it
    private static int[] Signal(int frames, int loudUntil)
    {
        int[] s = new int[frames * 2];
        for (int f = 0; f < frames; f++)
        {
            int saw = ((f % 200) * 600) - 60000;
            int v = f < loudUntil ? Math.Clamp(saw * 8, -260000, 260000) : saw / 8;
            s[2 * f] = v;
            s[(2 * f) + 1] = v;
        }

        return s;
    }

    // the effect from frame `from` on (cold there), the output at the frames it was given; before `from` the output is zero
    private static int[] Run(IStreamingEffect effect, int[] signal, int from)
    {
        int[] output = new int[signal.Length];
        int[] chunk = new int[512 * 2];
        int frames = signal.Length / 2;
        for (int at = from; at < frames; at += 512)
        {
            int n = Math.Min(512, frames - at);
            signal.AsSpan(at * 2, n * 2).CopyTo(chunk);
            effect.Process(chunk.AsSpan(0, n * 2), n, at);
            chunk.AsSpan(0, n * 2).CopyTo(output.AsSpan(at * 2));
        }

        return output;
    }
}
