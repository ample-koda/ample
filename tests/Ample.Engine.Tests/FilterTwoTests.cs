using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The filter block 2.0 (plan instrument-depth ID03): a block with a model gives exactly the voice-engine filter on its input; a block without one is the 1.x
/// filter, byte for byte; the language table of models is the engine's.</summary>
public sealed class FilterTwoTests
{
    private const int Rate = 16000;

    private static async Task<short[]> Render(string settings, short[] input, int firstBar = 1, int bars = 1)
    {
        BlockNode block = new() { Type = "filter", Name = "f" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, Rate, firstBar, bars, new HashSet<int>([.. Enumerable.Range(1, 8)]), inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    private static short[] Signal(int frames) => [.. Enumerable.Range(0, frames).Select(i => (short)((i * 7919 % 20000) - 10000))];

    private static short[] Direct(FilterSpec spec, short[] input, Func<int, double> cutoff)
    {
        Filters filter = new(spec, Rate);
        return [.. input.Select((x, i) => (short)Math.Clamp(Math.Round(filter.Process(x / 32768.0, cutoff(i)) * 32768), short.MinValue, short.MaxValue))];
    }

    [Theory]
    [InlineData("model=clean;type=peak;cutoff=1000 Hz;gain=6 dB;resonance=30 %", "peak", "clean", 12, 1000.0, 30.0, 0.0, 6.0, 0.0)]
    [InlineData("model=ladder;type=lowpass;slope=24;cutoff=700 Hz;resonance=60 %;drive=40 %", "lowpass", "ladder", 24, 700.0, 60.0, 40.0, 0.0, 0.0)]
    [InlineData("model=diode;type=bandpass;cutoff=500 Hz", "bandpass", "diode", 12, 500.0, 0.0, 0.0, 0.0, 0.0)]
    [InlineData("model=clean;type=formant;vowel=2.5;resonance=50 %", "formant", "clean", 12, 1000.0, 50.0, 0.0, 0.0, 2.5)]
    [InlineData("model=clean;type=comb-;cutoff=300 Hz;resonance=70 %", "comb-", "clean", 12, 300.0, 70.0, 0.0, 0.0, 0.0)]
    public async Task A_filter_with_a_model_is_the_voice_engine_filter(string settings, string type, string model, int slope, double cutoff, double resonance, double drive, double gain, double vowel)
    {
        short[] input = Signal(Rate);
        FilterSpec spec = new(type, model, slope, cutoff, resonance, drive, gain, Vowel: vowel);
        Assert.Equal(Direct(spec, input, _ => cutoff), await Render(settings, input));
    }

    [Fact]
    public async Task An_automated_cutoff_an_lfo_and_an_automated_resonance_move_the_2_0_filter()
    {
        short[] input = Signal(2 * Rate);
        short[] still = await Render("model=ladder;cutoff=200 Hz;resonance=50 %", input, 1, 2);
        Assert.NotEqual(still, await Render("model=ladder;cutoff=auto(1:200, 3:4000);resonance=50 %", input, 1, 2));
        Assert.NotEqual(still, await Render("model=ladder;cutoff=200 Hz;lfo_rate=1/4;lfo_depth=2 oct;resonance=50 %", input, 1, 2));
        Assert.NotEqual(still, await Render("model=ladder;cutoff=200 Hz;resonance=auto(1:0, 3:90)", input, 1, 2));

        // a steady cutoff of 200 Hz is the voice filter at 200 Hz: the automation path only changes the curve
        Assert.Equal(Direct(new FilterSpec(Model: "ladder", Cutoff: 200, Resonance: 50), input, _ => 200), still);
    }

    [Fact]
    public async Task A_filter_without_a_model_is_the_1x_filter()
    {
        short[] input = Signal(Rate);
        short[] plain = await Render("type=lowpass;cutoff=800 Hz;resonance=40 %", input);
        short[] withEmptyModel = await Render("type=lowpass;cutoff=800 Hz;resonance=40 %;model=", input);
        Assert.Equal(plain, withEmptyModel);
        Assert.NotEqual(plain, await Render("model=clean;type=lowpass;cutoff=800 Hz;resonance=40 %", input));
    }

    [Fact]
    public void The_language_table_of_models_is_the_engine_table()
    {
        foreach (string model in FilterSpec.Models)
        {
            foreach (string type in FilterSpec.Types)
            {
                Assert.Equal(Filters.Takes(model, type), FilterVersions.ModelTypes[model].Contains(type));
            }
        }

        Assert.Equal(FilterSpec.Models, FilterVersions.ModelTypes.Keys);
    }
}
