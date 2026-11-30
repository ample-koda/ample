using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>A live effect must not care where the buffers are cut, and a seek (Reset) must make it start again as at the beginning.</summary>
public sealed class StreamingEffectBoundaryTests
{
    private const int Rate = 44100;
    private const int Frames = 6000;

    private static readonly string[] Names =
    [
        "volume", "pan", "width", "eq", "peq", "filter", "reverb", "delay", "chorus", "flanger", "phaser", "tremolo", "distortion", "bitcrusher",
        "compressor", "limiter", "gate", "deesser",
    ];

    public static TheoryData<string> Effects
    {
        get
        {
            TheoryData<string> data = [];
            foreach (string name in Names) data.Add(name);
            return data;
        }
    }

    // a deterministic sound with both channels different: a tone with a few loud bursts (so that a limiter, a gate or a compressor has something to do)
    private static int[] Source(int channels)
    {
        int[] samples = new int[Frames * channels];
        uint seed = 12345;
        for (int i = 0; i < Frames; i++)
        {
            seed = (seed * 1664525) + 1013904223;
            double burst = (i / 1500) % 2 == 1 ? 1.0 : 0.25;
            for (int c = 0; c < channels; c++)
            {
                double tone = Math.Sin(2 * Math.PI * (220 + (110 * c)) * i / Rate);
                double noise = (((seed >> 16) & 0x7fff) / 32768.0) - 0.5;
                samples[(i * channels) + c] = (int)(burst * ((tone * 18000) + (noise * 4000)));
            }
        }

        return samples;
    }

    private static IStreamingEffect? Make(string blockType, int channels) => StreamingEffects.Create(blockType, _ => string.Empty, Rate, channels);

    private static int[] Run(IStreamingEffect effect, int[] source, int channels, int[] cuts)
    {
        int[] output = (int[])source.Clone();
        int frame = 0, cut = 0;
        while (frame < Frames)
        {
            int count = Math.Min(cuts[cut++ % cuts.Length], Frames - frame);
            effect.Process(output.AsSpan(frame * channels, count * channels), count, frame);
            frame += count;
        }

        return output;
    }

    [Fact]
    public void Most_of_the_listed_blocks_have_a_live_twin_with_their_defaults_so_that_the_tests_below_compare_something()
    {
        string[] without = Names.Where(type => Make(type, 2) is null).ToArray();
        Assert.True(without.Length <= 3, "no live twin for the defaults of: " + string.Join(", ", without));
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void The_cut_of_the_buffers_does_not_change_the_sound(string blockType)
    {
        foreach (int channels in new[] { 1, 2 })
        {
            int[] source = Source(channels);
            IStreamingEffect? whole = Make(blockType, channels);
            if (whole is null) return;   // no live twin for the defaults of this block: nothing to compare
            int[] expected = Run(whole, source, channels, [Frames]);
            int[] uneven = Run(Make(blockType, channels)!, source, channels, [1, 7, 64, 255, 1000, 3]);
            int[] small = Run(Make(blockType, channels)!, source, channels, [128]);
            Assert.True(expected.AsSpan().SequenceEqual(uneven), $"{blockType} ({channels} channel): uneven buffers give another sound than one buffer");
            Assert.True(expected.AsSpan().SequenceEqual(small), $"{blockType} ({channels} channel): buffers of 128 frames give another sound than one buffer");
        }
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void After_a_reset_the_effect_starts_again_as_at_the_beginning(string blockType)
    {
        foreach (int channels in new[] { 1, 2 })
        {
            int[] source = Source(channels);
            IStreamingEffect? effect = Make(blockType, channels);
            if (effect is null) return;
            int[] first = Run(effect, source, channels, [512]);
            effect.Reset();
            int[] again = Run(effect, source, channels, [512]);
            Assert.True(first.AsSpan().SequenceEqual(again), $"{blockType} ({channels} channel): the sound after a reset is not the sound from the start");
        }
    }
}
