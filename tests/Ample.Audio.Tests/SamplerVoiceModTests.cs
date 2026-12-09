using Ample.Audio.Engine;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// The matrix of a sampler 2.0 note (twin: web/lib/test/voice-sampler-mod.test.mjs): the depth of an LFO comes from the matrix of the frame before, as in the
/// synth 2.0, and the loop over the frames makes no garbage per frame. The expected values come from the definitions, not from the other runtime.
/// </summary>
public sealed class SamplerVoiceModTests
{
    private const int Rate = 8000;

    private static readonly short[] Level = [.. Enumerable.Repeat((short)16000, 4000)];

    private static SamplerVoiceSpec Spec(params ModSlot[] mods)
    {
        LfoSpec?[] lfos = new LfoSpec?[8];
        lfos[0] = new LfoSpec("sine", 5);
        return new([], new EnvDef?[8], lfos, mods);
    }

    private static short[] Shape(SamplerVoiceSpec spec) => SamplerVoice.Shape(Level, spec, Rate, 60, 100, long.MaxValue, 0, 120, 4);

    [Fact]
    public void An_lfo_at_depth_zero_moves_nothing_from_the_second_frame_on()
    {
        // amp.level spans 48 dB: the LFO alone moves the level by up to 12 dB; lfo1.depth 1 - 1 = 0 silences it (the first frame still has depth 1)
        short[] moving = Shape(Spec(new ModSlot("lfo1", "amp.level", 0.25)));
        Assert.True(moving.Max() - moving.Min() > 10000, $"the LFO alone moves the level: {moving.Min()}..{moving.Max()}");
        short[] still = Shape(Spec(new ModSlot("lfo1", "amp.level", 0.25), new ModSlot("constant", "lfo1.depth", -1)));
        for (int i = 1; i < still.Length; i++) Assert.True(still[i] == 16000, $"frame {i}: {still[i]}");
    }

    [Fact]
    public void An_lfo_at_half_depth_moves_half_as_far()
    {
        // depth 1 - 0.5 = 0.5: the offset of amp.level halves, so the level in dB moves half as far from 0 dB (a source is clipped at 1, so a depth above 1 cannot double it)
        short[] once = Shape(Spec(new ModSlot("lfo1", "amp.level", 0.1)));
        short[] half = Shape(Spec(new ModSlot("lfo1", "amp.level", 0.1), new ModSlot("constant", "lfo1.depth", -0.5)));
        for (int i = 1; i < once.Length; i += 97)
        {
            double db1 = 20 * Math.Log10(once[i] / 16000.0), db2 = 20 * Math.Log10(half[i] / 16000.0);
            Assert.True(Math.Abs(db2 - (0.5 * db1)) < 0.01, $"frame {i}: {db1:F4} dB and {db2:F4} dB");
        }
    }

    [Fact]
    public void A_note_makes_no_garbage_per_frame()
    {
        SamplerVoiceSpec spec = Spec(new ModSlot("lfo1", "amp.level", 0.1), new ModSlot("constant", "lfo1.depth", -0.5));
        Shape(spec);
        short[] longer = [.. Enumerable.Repeat((short)16000, 44100)];
        long before = GC.GetAllocatedBytesForCurrentThread();
        SamplerVoice.Shape(longer, spec, 44100, 60, 100, long.MaxValue, 0, 120, 4);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        // the result is 88,200 bytes; what is made once per note is a few kB; a per-frame allocation of 8 bytes would add 352,800
        Assert.True(used < 88_200 + 64_000, $"{used} bytes for a note of 44,100 frames");
    }
}
