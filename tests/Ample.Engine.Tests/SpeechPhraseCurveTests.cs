using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>pitch_range and pause_scale follow curves per phrase: the text is split at . , ? ! ; : and line breaks and each phrase reads the curve where it starts (flite text mode).</summary>
public sealed class SpeechPhraseCurveTests : IDisposable
{
    private const int Rate = 16000;
    private const string Text = "\"Hello there, my good friend. How are you today, my dear. I am very well, thank you so much.\"";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-phrase-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private async Task<short[]> RenderAsync(string name, string value)
    {
        BlockNode block = new() { Type = "speech", Name = "voice" };
        block.Parameters.Add(new Parameter("engine", "flite", 0));
        block.Parameters.Add(new Parameter("text", Text, 0));
        block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates["speech"], Rate, Rate, 1, 14, Enumerable.Range(1, 14).ToHashSet(), new Dictionary<string, byte[]>(), 17, folder);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs[0].Data).Samples;
    }

    // the length of the speech without the silence after it
    private static int Spoken(short[] sound)
    {
        int last = sound.Length - 1;
        while (last > 0 && Math.Abs((int)sound[last]) < 200)
        {
            last--;
        }

        return last;
    }

    [Fact]
    public async Task A_rising_pause_scale_gives_longer_gaps_later()
    {
        int low = Spoken(await RenderAsync("pause_scale", "auto(1:0.2, 13:0.2)"));
        int rising = Spoken(await RenderAsync("pause_scale", "auto(1:0.2, 5:4)"));
        int high = Spoken(await RenderAsync("pause_scale", "auto(1:4, 13:4)"));
        Assert.True(rising > low + Rate / 5, $"the rising curve is longer than the low one: {rising} against {low}");
        Assert.True(rising < high, $"and shorter than the high one: {rising} against {high}");
        // the gaps grow: the same rise but later makes the speech shorter than an early rise
        int late = Spoken(await RenderAsync("pause_scale", "auto(1:0.2, 4:0.2, 5:4)"));
        Assert.True(late <= rising, $"a late rise {late} gives less pause than an early one {rising}");
    }

    // the spread (90th minus 10th percentile, in Hz) of the pitch of the voiced 30 ms frames between two samples, by autocorrelation
    private static double Spread(short[] sound, int from, int to)
    {
        List<double> pitches = [];
        int frame = Rate * 30 / 1000;
        for (int at = from; at + frame < to; at += frame / 2)
        {
            double energy = 0;
            for (int i = 0; i < frame; i++)
            {
                energy += (double)sound[at + i] * sound[at + i];
            }

            if (energy / frame < 1e5)
            {
                continue;
            }

            double best = 0;
            int bestLag = 0;
            for (int lag = Rate / 300; lag <= Rate / 60 && lag < frame; lag++)
            {
                double sum = 0;
                for (int i = 0; i + lag < frame; i++)
                {
                    sum += (double)sound[at + i] * sound[at + i + lag];
                }

                if (sum / energy > best)
                {
                    best = sum / energy;
                    bestLag = lag;
                }
            }

            if (best > 0.5)
            {
                pitches.Add((double)Rate / bestLag);
            }
        }

        pitches.Sort();
        return pitches.Count < 8 ? 0 : pitches[(int)(pitches.Count * 0.9)] - pitches[(int)(pitches.Count * 0.1)];
    }

    [Fact]
    public async Task A_rising_pitch_range_gives_a_wider_pitch_spread_in_the_last_phrase_than_in_the_first()
    {
        short[] sound = await RenderAsync("pitch_range", "auto(1:0, 5:100)");
        int spoken = Spoken(sound);
        double first = Spread(sound, 0, spoken / 3), last = Spread(sound, (2 * spoken) / 3, spoken);
        Assert.True(last > 1.5 * first + 5, $"spread of the last third {last} Hz against the first {first} Hz");
    }

    [Fact]
    public async Task A_rising_pause_scale_differs_from_the_fixed_value_and_a_curve_that_stays_put_is_the_split_text()
    {
        short[] rising = await RenderAsync("pause_scale", "auto(1:0.2, 13:4)");
        short[] flat = await RenderAsync("pause_scale", "1");
        short[] still = await RenderAsync("pause_scale", "auto(1:1, 13:1)");
        Assert.True(!flat.SequenceEqual(rising), $"flat {flat.Count(s => s != 0)} rising {rising.Count(s => s != 0)} still {still.Count(s => s != 0)} total {flat.Length}");
        Assert.NotEqual(rising, still);
        Assert.Equal(still, await RenderAsync("pause_scale", "auto(1:1, 5:1)"));
    }

    [Fact]
    public void The_text_is_split_into_phrases_at_the_marks_and_keeps_its_places()
    {
        List<(string Text, int From)> phrases = SpeechRenderer.Phrases("Hello there, my friend. How are you?\nFine!");
        Assert.Equal(["Hello there,", " my friend.", " How are you?\n", "Fine!"], phrases.Select(p => p.Text));
        Assert.Equal(["Hello there, my friend. How are you?\nFine!".IndexOf("Fine!", StringComparison.Ordinal)], [phrases[^1].From]);
    }
}
