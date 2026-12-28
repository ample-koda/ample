using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// What an effect allocates for a long take beside the take itself (MEM-3): a limit in bytes a frame, so an array as long as the song that comes back fails here.
/// The bytes are counted on the thread of the renderer, not the size of the process, and with the pool off, so the numbers are the same in every run.
/// </summary>
[Collection("Scratch pool (one static pool)")]
public sealed class TakeMemoryTests : IDisposable
{
    private const int Rate = 44100;

    public void Dispose() => ScratchPool.BudgetBytes = 512L * 1024 * 1024;

    // before MEM-3, in bytes a frame beside the take: delay 16 to 48, reverb 56 in ample 1 (0 in ample 4 already), limiter 40 to 60, reverse 6 to 16
    [Theory]
    [InlineData("delay", "  time 250 ms\n  feedback 35 %\n", 1, false, 2)]   // a mono 16-bit take is decoded once
    [InlineData("delay", "  time 250 ms\n  feedback 35 %\n", 1, true, 0)]
    [InlineData("delay", "  time 250 ms\n  feedback 35 %\n", 4, false, 0)]
    [InlineData("delay", "  time 250 ms\n  feedback 35 %\n", 4, true, 0)]
    [InlineData("reverb", "  mix 40 %\n", 1, false, 0)]
    [InlineData("reverb", "  mix 40 %\n", 1, true, 0)]
    [InlineData("reverb", "  mix 40 %\n", 4, false, 0)]
    [InlineData("reverb", "  mix 40 %\n", 4, true, 0)]
    [InlineData("limiter", "  ceiling -6 dB\n", 1, false, 2)]
    [InlineData("limiter", "  ceiling -6 dB\n", 1, true, 0)]
    [InlineData("limiter", "  ceiling -6 dB\n", 4, false, 0)]
    [InlineData("limiter", "  ceiling -6 dB\n", 4, true, 0)]
    [InlineData("reverse", "", 1, false, 0)]
    [InlineData("reverse", "", 1, true, 0)]
    [InlineData("reverse", "", 4, false, 0)]
    [InlineData("reverse", "", 4, true, 0)]
    public async Task An_effect_allocates_its_take_and_no_more_than_this_a_frame(string type, string body, int ample, bool stereo, int perFrame)
    {
        const int Bars = 40, Frames = Bars * Rate;
        float[] x = new float[Frames];
        for (int i = 0; i < Frames; i++) x[i] = (i % 200 / 100f) - 1;
        short[] whole = [.. x.Select(v => (short)(v * 32000))];
        byte[] main = ample > 1 ? FloatTake.Encode(x, stereo ? x : null, Rate) : stereo ? StereoWav.Encode(new StereoBuffer(whole, whole), Rate) : Wav.Encode(whole, Rate);
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        Dictionary<string, byte[]> inputs = FloatEveryEffectTests.Inputs(spec, main, main);
        inputs.Remove("key");
        RenderRequest request = new(block, spec, Rate, Rate, 1, Bars, new HashSet<int>(Enumerable.Range(1, Bars)), inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = ample,
            FloatTakes = ample > 1,
            FloatAll = ample > 2,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.Single(r => r.BlockType == type);
        await renderer.RenderAsync(request, CancellationToken.None);   // the JIT
        ScratchPool.BudgetBytes = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        long beside = allocated - outputs.Select(o => o.Data).Distinct().Sum(d => (long)d.Length);
        Assert.True(beside < ((long)perFrame * Frames) + 500_000, $"{type}, ample {ample}: {beside / (double)Frames:0.0} bytes a frame beside the take");
    }
}
