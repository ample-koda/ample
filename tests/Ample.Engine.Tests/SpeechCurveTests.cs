using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves on the number parameters of the speech block (before: written, never heard). gain follows every sample; rate, pitch, pause and brightness are read where the speech starts, and in words mode at each word.</summary>
public sealed class SpeechCurveTests : IDisposable
{
    private const int Rate = 16000;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-speechcurve-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);

    private async Task<short[]> TextAsync(params (string Name, string Value)[] settings)
    {
        BlockNode block = new() { Type = "speech", Name = "voice" };
        block.Parameters.Add(new Parameter("text", "\"one two three\"", 0));
        foreach ((string name, string value) in settings)
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates["speech"], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]>(), 17, folder);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs[0].Data).Samples;
    }

    [Fact]
    public async Task A_curve_on_the_gain_fades_the_voice_in()
    {
        short[] flat = await TextAsync(("gain", "0"));
        short[] fade = await TextAsync(("gain", "auto(1:-40, 3:0)"));
        Assert.NotEqual(flat, fade);
        double early = Energy(fade, 2000, 3000) / Energy(flat, 2000, 3000), late = Energy(fade, 9000, 3000) / Energy(flat, 9000, 3000);
        Assert.True(early < 0.01, $"quiet at the start: {early}");
        Assert.True(late > 2 * early, $"louder later: {late} against {early}");
    }

    [Fact]
    public async Task A_curve_on_the_rate_is_read_where_the_speech_starts()
    {
        short[] slow = await TextAsync(("rate", "0.6"));
        short[] curved = await TextAsync(("rate", "auto(1:0.6, 3:2)"));
        short[] fast = await TextAsync(("rate", "2"));
        Assert.Equal(slow, curved);   // the speech starts at bar 1, where the curve says 0.6
        Assert.NotEqual(fast, curved);
    }

    [Fact]
    public async Task A_curve_on_the_rate_is_read_at_each_word_in_words_mode()
    {
        string notes = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":60,\"velocity\":127},{\"bar\":2,\"beat\":0,\"beats\":2,\"pitch\":60,\"velocity\":127}]}";
        async Task<short[]> WordsAsync(string rateText)
        {
            BlockNode block = new() { Type = "speech", Name = "voice" };
            block.Parameters.Add(new Parameter("mode", "words", 0));
            block.Parameters.Add(new Parameter("text", "\"hello world\"", 0));
            block.Parameters.Add(new Parameter("rate", rateText, 0));
            Dictionary<string, byte[]> inputs = new() { ["notes"] = Encoding.UTF8.GetBytes(notes) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["speech"], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 }, inputs, 17, folder);
            return Wav.Decode((await BuiltInRenderers.All.Single(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None))[0].Data).Samples;
        }

        short[] slowSlow = await WordsAsync("0.6");
        short[] fastFast = await WordsAsync("2");
        // the first word reads 0.6, the second word 2: the first word is as with 0.6 and the second as with 2
        short[] mixed = await WordsAsync("auto(1:0.6, 1.9:0.6, 2:2, 3:2)");
        int firstDiff = Enumerable.Range(0, Rate).FirstOrDefault(i => slowSlow[i] != mixed[i], -1);
        Assert.True(firstDiff < 0, $"the first word differs from sample {firstDiff}");
        Assert.Equal(fastFast.Skip(2 * Rate).Take(Rate).ToArray(), mixed.Skip(2 * Rate).Take(Rate).ToArray());
    }
}
