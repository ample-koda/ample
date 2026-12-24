using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The reverb and the mix curve without their whole-song copies (plan D step 10, piece 2). The bytes are pinned by <see cref="FloatPathPinTests"/>;
/// these tests hold the rest: what a plain reverb on a float take may allocate, and a mix curve whose wet arrays are shared.
/// </summary>
public sealed class ReverbCopiesTests
{
    private const int Rate = 44100;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_plain_reverb_on_a_float_take_allocates_little_more_than_its_output(bool stereo)
    {
        const int Frames = 20 * Rate;
        float[] left = new float[Frames], right = new float[Frames];
        for (int i = 0; i < Frames; i++)
        {
            left[i] = (float)(0.3 * (((i * 7919 % 1000) / 1000.0) - 0.5));
            right[i] = -left[i];
        }

        byte[] input = FloatTake.Encode(left, stereo ? right : null, Rate);
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb b {\n  size 70\n  decay 60\n  mix 40 %\n}\n\n"
            + "master out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates["reverb"];
        RenderRequest request = new(block, spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, FloatEveryEffectTests.Inputs(spec, input, input), 0,
            FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = 4,
            FloatTakes = true,
            FloatAll = true,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.Single(r => r.BlockType == "reverb");
        long before = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        long output = outputs[0].Data.Length;

        // before step 10 it was about 8 times the output (the input decoded twice, the feed, the wet, the result and the encoded take)
        Assert.True(allocated < output + (output / 4), $"{allocated} bytes allocated for {output} bytes of output");
    }

    // the rate of an input is read from its header now (plan D step 10): a take at another rate than the song is still resampled, one at the song's rate is not
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_take_at_another_rate_is_still_resampled(bool floatTake)
    {
        const int Frames = Rate / 2;
        short[] samples = [.. Enumerable.Range(0, Frames).Select(i => (short)((i * 7919 % 2000) - 1000))];
        byte[] Take(int rate, int frames) => floatTake
            ? FloatTake.Encode([.. samples.Take(frames).Select(s => s / 32768f)], null, rate)
            : Wav.Encode(samples.AsSpan(0, frames), rate);
        int half = await OutputBytesAsync(Take(Rate / 2, Frames / 2), floatTake);
        int whole = await OutputBytesAsync(Take(Rate, Frames), floatTake);
        int unresampled = await OutputBytesAsync(Take(Rate, Frames / 2), floatTake);
        Assert.Equal(whole, half);
        Assert.NotEqual(unresampled, half);
    }

    private static async Task<int> OutputBytesAsync(byte[] input, bool floatTake)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nreverb b {\n  mix 40 %\n}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates["reverb"];
        RenderRequest request = new(block, spec, Rate, Rate / 2, 1, 1, new HashSet<int> { 1 }, FloatEveryEffectTests.Inputs(spec, input, input), 0,
            FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = floatTake ? 4 : 1,
            FloatTakes = floatTake,
            FloatAll = floatTake,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None);
        return outputs[0].Data.Length;
    }

    [Fact]
    public void A_mix_curve_whose_wet_arrays_are_shared_blends_into_new_arrays()
    {
        double[] dry = [1000, -2000, 3000, -4000], wet = [10, 20, 30, 40];
        int[] mix = [0, 2500, 5000, 10000];
        double[] Expected(double[] d, double[] w) => [.. w.Select((v, k) => (d[k] * (10000 - mix[k]) / 10000.0) + (v * mix[k] / 10000.0))];
        double[] want = Expected(dry, wet);

        double[][] shared = AudioEffects.BlendInPlace([dry, dry], [wet, wet], mix);
        Assert.Equal(want, shared[0]);
        Assert.Equal(want, shared[1]);
        Assert.Equal([10, 20, 30, 40], wet);

        double[] dryCopy = [.. dry];
        double[][] onDry = AudioEffects.BlendInPlace([dry], [dry], mix);
        Assert.Equal(Expected(dryCopy, dryCopy), onDry[0]);
        Assert.Equal(dryCopy, dry);

        double[] own = [.. wet];
        double[][] inPlace = AudioEffects.BlendInPlace([dry], [own], mix);
        Assert.Same(own, inPlace[0]);
        Assert.Equal(want, own);
    }
}
