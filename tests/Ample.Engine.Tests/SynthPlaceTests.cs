using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// A jump of the synth without sections, in a song of four minutes. Its low pass is on unless it is written away, and the twin played the song from the start up to the
/// place for the state of it: 0.3 s at 2:00 and 0.5 s at 3:50 for one synth. It has to be the build's sound from the place on, to the last bit, after a short way.
/// </summary>
public sealed class SynthPlaceTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Bar = 88200, Bars = 120, Compared = 8192;   // 4 beats at 120: two seconds

    // 0:10, 2:00, 3:50, a place in a silence of 18 seconds, and one right after it
    private static readonly long[] Places = [(10L * Rate) + 37, 120L * Rate, (230L * Rate) + 511, 152L * Rate, 160L * Rate];

    // short and long notes that overlap in most bars, one that sounds across each of the first three places, glides, own low passes and releases; bars 72 to 80 are silent
    private static byte[] Notes(bool panned)
    {
        List<string> all = [];
        foreach (int bar in Enumerable.Range(1, Bars).Where(b => b is < 72 or > 80))
        {
            for (int i = 0; i < 4; i++)
            {
                int n = (bar * 4) + i;
                string when = string.Create(CultureInfo.InvariantCulture, $"\"bar\":{bar},\"beat\":{i * 0.9m},\"beats\":{0.3m + (n % 5 * 0.4m)}");
                int pan = panned ? (n * 37 % 160) - 80 : 0;
                string sound = $"\"pitch\":{36 + (n * 7 % 40)},\"velocity\":{60 + (n * 13 % 60)},\"pan\":{pan},\"fine\":{(n % 9) - 4},\"cut\":{(n % 3 == 0 ? 40 : 100)}";
                all.Add("{" + when + "," + sound + "}");
            }
        }

        foreach (int bar in new[] { 4, 59, 114 })
        {
            all.Add($"{{\"bar\":{bar},\"beat\":0,\"beats\":14,\"pitch\":43,\"velocity\":90,\"channel\":1}}");
            all.Add($"{{\"bar\":{bar + 1},\"beat\":2,\"beats\":8,\"pitch\":50,\"velocity\":90,\"channel\":1,\"slide\":true}}");
        }

        return Encoding.UTF8.GetBytes("{\"notes\":[" + string.Join(",", all) + "]}");
    }

    // what the way to a place stands on: no step puts two states in the other order, with the rounding of the code, for every coefficient there can be
    [Fact]
    public void A_step_of_the_low_pass_never_puts_two_states_in_the_other_order()
    {
        long most = AudioEffects.CoefficientCenti(2_000_000, 40_001);
        List<long> coefficients = [1, 2, 3, AudioEffects.CoefficientCenti(4000, 192_000), AudioEffects.CoefficientCenti(4000, Rate), most, 32767, 32768];
        for (long a = 5; a < 32768; a += 397) coefficients.Add(a);
        Random random = new(7);
        long checks = 0;
        foreach (long a in coefficients)
        {
            // every small state next to its neighbour, around an input of either sign: this is where rounding could turn them round
            foreach (long input in new long[] { -32768, -20000, -1, 0, 1, 20000, 32767 })
            {
                long before = StreamingInstruments.LowPassStep(input - 40_000, input, a);
                for (long state = input - 39_999; state <= input + 40_000; state++, checks++)
                {
                    long now = StreamingInstruments.LowPassStep(state, input, a);
                    if (now < before || now < Math.Min(state, input) || now > Math.Max(state, input)) Assert.Fail($"a {a}, input {input}, state {state}: {before} then {now}");
                    before = now;
                }
            }

            // a true state between the two furthest ones, over a sound of any size
            (long under, long state, long over) at = (-(1L << 32), random.NextInt64(int.MinValue, int.MaxValue), 1L << 32);
            for (int i = 0; i < 20_000; i++, checks++)
            {
                long input = i % 3 == 0 ? random.NextInt64(int.MinValue, int.MaxValue) : random.NextInt64(-32768, 32768);
                at = (StreamingInstruments.LowPassStep(at.under, input, a), StreamingInstruments.LowPassStep(at.state, input, a), StreamingInstruments.LowPassStep(at.over, input, a));
                if (at.under > at.state || at.state > at.over) Assert.Fail($"a {a}, step {i}: {at}");
            }
        }

        output.WriteLine($"{checks} steps, coefficients 1 to 32768");
    }

    [Theory]
    [InlineData("", false, 4)]                                                             // the default, 8000 Hz
    [InlineData("", true, 4)]
    [InlineData("", false, 1)]
    [InlineData("  cutoff 40 Hz\n", false, 4)]
    [InlineData("  cutoff 200 Hz\n  wave noise\n", true, 4)]
    [InlineData("  cutoff 18000 Hz\n  detune 12\n", false, 4)]
    [InlineData("  cutoff auto(1:60, 40:9000, 61:45, 116:2000)\n  gain auto(1:-12, 120:-3)\n", false, 4)]
    public Task After_a_jump_the_synth_gives_the_samples_of_the_build(string lines, bool panned, int version) =>
        CompareAsync(lines, Notes(panned), version, Places, elsewhere: true);

    // before the first note the state is 0, and far after the last one nothing changes any more: neither is a reason to walk through the silence
    [Theory]
    [InlineData("", 4)]
    [InlineData("", 1)]
    [InlineData("  cutoff 40 Hz\n", 4)]
    [InlineData("  cutoff 200 Hz\n  wave noise\n", 4)]
    public Task A_jump_into_a_long_silence_does_not_walk_through_it(string lines, int version)
    {
        byte[] notes = Encoding.UTF8.GetBytes(
            """{"notes":[{"bar":31,"beat":0,"beats":3,"pitch":48,"velocity":110},{"bar":31,"beat":1.5,"beats":2,"pitch":55,"velocity":90,"pan":-60}]}""");
        // long before the note, right before it, in it, right after it, and minutes after it
        return CompareAsync(lines, notes, version, [20L * Rate, (60L * Rate) - 100, (61L * Rate) + 9, 64L * Rate, 235L * Rate], elsewhere: false);
    }

    private async Task CompareAsync(string lines, byte[] notes, int version, long[] places, bool elsewhere)
    {
        bool floats = version >= 4;
        string wave = lines.Contains("wave", StringComparison.Ordinal) ? string.Empty : "  wave saw\n";
        string text = $"composition \"p\" {{ ample {version}  tempo 120  master-seed 7 }}\nsynth inst at 1 for {Bars} {{\n{wave}{lines}}}\n";
        BlockNode block = EngineRig.Parse(text).Blocks.Single(b => b.Name == "inst");
        TemplateSpec spec = EngineRig.Spec.Templates["synth"];
        RenderRequest request = new(
            block, spec, Rate, Bar, 1, Bars, Enumerable.Range(1, Bars).ToHashSet(), new Dictionary<string, byte[]> { ["notes"] = notes }, 1, string.Empty)
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "synth").RenderAsync(request, CancellationToken.None);
        (float[] left, float[] right, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "audio" or "out").Data);
        ISeekableInstrument twin = Assert.IsAssignableFrom<ISeekableInstrument>(
            StreamingInstruments.Create(block, spec, notes, new StreamTiming(1, Bar, Rate, Rate, 4, version, floats, floats), Bars, 1, string.Empty));

        List<string> wrong = [];
        float[] got = new float[2 * Compared];
        int[] whole = new int[2 * Compared];
        foreach (long place in places)
        {
            long since = Stopwatch.GetTimestamp();
            Assert.True(twin.SkipTo(place) || twin.WalkTo(place), "it cannot go there itself: the caller plays the song up to the place");
            double took = Stopwatch.GetElapsedTime(since).TotalMilliseconds;
            Assert.Equal(place, twin.Position);
            long walked = ((IWalked)twin).Walked;
            if (floats) ((IFloatInstrument)twin).RenderFloat(got, Compared, 2);
            else twin.Render(whole, Compared, 2);
            double most = 0;
            for (int i = 0; i < Compared; i++)
            {
                (float l, float r) = floats ? (got[2 * i], got[(2 * i) + 1]) : (whole[2 * i] / 32768f, whole[(2 * i) + 1] / 32768f);
                most = Math.Max(most, Math.Max(Math.Abs(l - left[place + i]), Math.Abs(r - right[place + i])));
            }

            string way = ((IWalked)twin).FromStart ? ", from the start" : string.Empty;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"{place / (double)Rate:0.0} s: {walked} frames played unheard in {took:0.0} ms{way}, difference {most * 32768:0.###} of a 16-bit step"));
            if (most > 0) wrong.Add($"{place}: differs by {most * 32768} steps");
            bool curved = lines.Contains("cutoff auto", StringComparison.Ordinal);   // a cutoff that moves is followed through a silence
            if (walked > (2 * Rate) + (curved ? 18L * Rate : 0)) wrong.Add($"{place}: {walked} frames played unheard");
        }

        // how far it goes back at other places, all over the song
        List<long> ways = [];
        int fromStart = 0;
        for (long place = 21L * Rate; elsewhere && place < (long)Bars * Bar; place += (7L * Rate) + 1013)
        {
            Assert.True(twin.WalkTo(place));
            ways.Add(((IWalked)twin).Walked);
            if (((IWalked)twin).FromStart) fromStart++;
        }

        ways.Sort();
        if (elsewhere) output.WriteLine($"{ways.Count} other places: {fromStart} from the start, frames played unheard {ways[0]} to {ways[^1]}, median {ways[ways.Count / 2]}");
        if (fromStart > 0) wrong.Add($"{fromStart} of {ways.Count} places are reached from the start only");
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.Contains(left, v => Math.Abs(v) > 0.01f);
    }
}
