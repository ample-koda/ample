using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of every parameter that follows a curve in the build (<see cref="CurvesAreFollowedTests"/>): with a moving curve, the Studio either makes no
/// twin (the block plays its take) or a twin that follows the curve. An exact twin gives the build's samples (after its look-ahead); an approximation at least
/// differs from both flat curves, so it does not read the curve as one value. Added when the browser was found reading most curves as their default
/// (plan/findings.md, 2026-12-21).
/// </summary>
public sealed class LiveCurvesAreTheBuildTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Frames = 2 * Rate;

    private static float Sample(double hz, double phase, int i)
    {
        double low = 0.5 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase) * i / Frames; // sample-math-ok: test input
        double high = 0.1 * Math.Sin((2 * Math.PI * 6300.7 * i / Rate) + phase); // sample-math-ok: test input
        return (float)(low + high + 3e-6);
    }

    // on the 16-bit path the input is on whole 16-bit steps, so the build and the twin turn it into the same integers
    private static float[] Input(double phase, bool floats) =>
        [.. Enumerable.Range(0, Frames).Select(i => floats ? Sample(220.3, phase, i) : (float)(Math.Round(Sample(220.3, phase, i) * 32768.0) / 32768.0))];

    // the template's example with one line for the parameter (any line it had is taken out), as CurvesAreFollowedTests writes it
    private static BlockNode Block(string type, string parameter, string value)
    {
        BlockNode example = FloatEveryEffectTests.ExampleBlock(type);
        string[] lines = FloatEveryEffectTests.ExampleText(type).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int header = Array.FindIndex(lines, l => Regex.IsMatch(l, "^\\s*" + Regex.Escape(type) + "\\s+" + Regex.Escape(example.Name) + "\\b"));
        int close = Array.FindIndex(lines, header + 1, l => l.Trim() == "}");
        List<string> body = [.. lines[(header + 1)..close].Where(l => !Regex.IsMatch(l, "^\\s*" + Regex.Escape(parameter) + "\\s"))];
        body.Add("  " + parameter + " " + value);
        return Parser.Parse(string.Join('\n', lines[..(header + 1)].Concat(body).Concat(lines[close..])), EngineRig.Spec).Blocks.First(b => b.Type == type);
    }

    // the build with the main input only (a twin made without a key gets none either)
    private static async Task<(float[] L, float[] R)> BuildAsync(BlockNode block, int version, bool floats)
    {
        TemplateSpec spec = EngineRig.Spec.Templates[block.Type];
        string port = spec.Inputs.First(p => p.Type == "audio").Name;
        Dictionary<string, byte[]> inputs = new() { [port] = FloatTake.Encode(Input(0, floats), Input(1, floats), Rate) };
        RenderRequest request = new(block, spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        (float[] l, float[] r, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "audio" or "out" or "master").Data);
        return (l, r);
    }

    private static Func<string, string> Reader(BlockNode block) =>
        name => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    // the twin's output for the whole input in buffers of 512, as floats; the float path when the build keeps a float take, else 16-bit steps
    private static (float[] L, float[] R, int Latency) Live(IStreamingEffect twin, bool floats)
    {
        float[] l = Input(0, floats), r = Input(1, floats);
        float[] outL = new float[Frames], outR = new float[Frames];
        bool asFloat = floats && twin is IFloatStreamingEffect f && f.TakesFloat(true);
        for (int at = 0; at < Frames; at += 512)
        {
            int n = Math.Min(512, Frames - at);
            if (asFloat)
            {
                float[] buffer = new float[n * 2];
                for (int i = 0; i < n; i++) (buffer[2 * i], buffer[(2 * i) + 1]) = (l[at + i], r[at + i]);
                ((IFloatStreamingEffect)twin).ProcessFloat(buffer, n, at);
                for (int i = 0; i < n; i++) (outL[at + i], outR[at + i]) = (buffer[2 * i], buffer[(2 * i) + 1]);
            }
            else
            {
                int[] buffer = new int[n * 2];
                for (int i = 0; i < n; i++)
                {
                    buffer[2 * i] = (int)Math.Clamp(Math.Round(l[at + i] * 32768.0), short.MinValue, short.MaxValue);
                    buffer[(2 * i) + 1] = (int)Math.Clamp(Math.Round(r[at + i] * 32768.0), short.MinValue, short.MaxValue);
                }

                twin.Process(buffer, n, at);
                for (int i = 0; i < n; i++)
                {
                    outL[at + i] = Math.Clamp(buffer[2 * i], short.MinValue, short.MaxValue) / 32768f;
                    outR[at + i] = Math.Clamp(buffer[(2 * i) + 1], short.MinValue, short.MaxValue) / 32768f;
                }
            }
        }

        return (outL, outR, twin.LatencyFrames);
    }

    private static int FirstDiff(float[] built, float[] live, int latency)
    {
        for (int i = 0; i + latency < Frames && i < built.Length; i++)
        {
            if (BitConverter.SingleToInt32Bits(built[i]) != BitConverter.SingleToInt32Bits(live[i + latency])) return i;
        }

        return -1;
    }

    public static TheoryData<string> Cases() => CurvesAreFollowedTests.Cases();

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_live_twin_follows_the_curve_or_the_block_plays_its_take(string id)
    {
        string type = id[..id.IndexOf('.', StringComparison.Ordinal)];
        string parameter = id[(type.Length + 1)..id.IndexOf('/', StringComparison.Ordinal)];
        (_, int version, bool floats) = CurvesAreFollowedTests.Paths.Single(p => id.EndsWith("/" + p.Name, StringComparison.Ordinal));
        TemplateParameterSpec p = EngineRig.Spec.Templates[type].ParameterSpecs[parameter];
        double low = p.Min!.Value + (0.2 * (p.Max!.Value - p.Min.Value)), high = p.Max.Value - (0.2 * (p.Max.Value - p.Min.Value));
        string unit = p.Unit is { Length: > 0 } u ? " " + u : "";
        string Curve(double a, double b) => FormattableString.Invariant($"auto(0s:{a:0.###}, 2s:{b:0.###})");
        StreamTiming timing = new(1, Frames, Rate, Rate, 4, version, floats, floats);
        BlockNode rising;
        try
        {
            rising = Block(type, parameter, Curve(low, high));
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return;   // the value is outside what this version takes: CurvesAreFollowedTests narrows the range; the build refuses it here
        }

        IStreamingEffect? twin = StreamingEffects.Create(type, Reader(rising), Rate, 2, false, timing);
        if (twin is null)
        {
            output.WriteLine(id + ": no twin, plays the take");
            return;
        }

        (float[] builtL, float[] builtR) = await BuildAsync(rising, version, floats);
        (float[] liveL, float[] liveR, int latency) = Live(twin, floats);
        int diff = Math.Max(FirstDiff(builtL, liveL, latency), FirstDiff(builtR, liveR, latency));
        if (twin.Exact)
        {
            string flatSays = string.Empty;
            if (diff >= 0)
            {
                // the same twin with a flat value: when that differs from the build too, the gap is not the curve's
                BlockNode flatBlock = Block(type, parameter, FormattableString.Invariant($"{low:0.###}") + unit);
                IStreamingEffect? flatTwin = StreamingEffects.Create(type, Reader(flatBlock), Rate, 2, false, timing);
                (float[] fbL, float[] fbR) = await BuildAsync(flatBlock, version, floats);
                if (flatTwin is not null)
                {
                    (float[] flL, float[] flR, int flLatency) = Live(flatTwin, floats);
                    int flatDiff = Math.Max(FirstDiff(fbL, flL, flLatency), FirstDiff(fbR, flR, flLatency));
                    flatSays = flatDiff < 0 ? " (with a flat value it is the build)" : $" (with a flat value it differs too, first at frame {flatDiff})";
                }
            }

            Assert.True(diff < 0, $"{id}: the exact twin ({twin.GetType().Name}) differs from the build first at frame {diff} with {Curve(low, high)}{flatSays}");
            output.WriteLine(id + ": exact twin, the build");
            return;
        }

        // an approximation is not the build; it must at least not read the curve as one value
        foreach (double flat in new[] { low, high })
        {
            IStreamingEffect? flatTwin = StreamingEffects.Create(type, Reader(Block(type, parameter, FormattableString.Invariant($"{flat:0.###}") + unit)), Rate, 2, false, timing);
            if (flatTwin is null) continue;
            (float[] fl, _, _) = Live(flatTwin, floats);
            Assert.False(fl.AsSpan().SequenceEqual(liveL), $"{id}: the approximate twin plays {Curve(low, high)} as the flat value {flat}");
        }

        output.WriteLine(id + ": approximate twin, follows the curve");
    }
}
