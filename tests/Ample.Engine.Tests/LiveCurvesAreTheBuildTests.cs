using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of every parameter that follows a curve in the build (<see cref="CurvesAreFollowedTests"/>): with a moving curve the Studio makes a twin that
/// follows the curve, or the parameter is in the fixed list of those that still play their take. An exact twin gives the build's samples (after its
/// look-ahead); an approximation at least differs from both flat curves, so it does not read the curve as one value. Added when the browser was found reading
/// most curves as their default (plan/findings.md, 2026-12-21).
/// </summary>
public sealed class LiveCurvesAreTheBuildTests(ITestOutputHelper output)
{
    private const int Rate = LiveTwinRig.Rate, Frames = 2 * Rate;

    /// <summary>
    /// The parameters whose curve still plays the take, each with its reason. The list is fixed: a parameter that starts to play its take fails the test, and so
    /// does one that is named here and plays live now.
    /// </summary>
    private static readonly Dictionary<string, string> PlaysTake = new(StringComparer.Ordinal)
    {
        ["scratch.depth"] = "the live scratch reads one depth for the whole song",
        ["scratch.mix"] = "the live scratch reads one mix for the whole song",
    };

    private static float Sample(double hz, double phase, int i)
    {
        double low = 0.5 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase) * i / Frames; // sample-math-ok: test input
        double high = 0.1 * Math.Sin((2 * Math.PI * 6300.7 * i / Rate) + phase); // sample-math-ok: test input
        return (float)(low + high + 3e-6);
    }

    // on the 16-bit path the input is on whole 16-bit steps, so the build and the twin turn it into the same integers
    private static float[] Input(double hz, double phase, bool floats) =>
        [.. Enumerable.Range(0, Frames).Select(i => floats ? Sample(hz, phase, i) : (float)(Math.Round(Sample(hz, phase, i) * 32768.0) / 32768.0))];

    // the main sound, and a voice for the block that cannot be built without one
    private static LiveTwinRig.Sound SoundOf(string type, bool floats)
    {
        LiveTwinRig.Sound sound = new(Input(220.3, 0, floats), Input(220.3, 1, floats));
        return type == "vocoder" ? sound with { KeyLeft = Input(140.7, 2, floats), KeyRight = Input(140.7, 3, floats) } : sound;
    }

    // the template's example with one line for the parameter (any line it had is taken out), as CurvesAreFollowedTests writes it
    private static BlockNode Block(string type, string parameter, string value)
    {
        BlockNode example = FloatEveryEffectTests.ExampleBlock(type);
        string[] lines = FloatEveryEffectTests.ExampleText(type).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int header = Array.FindIndex(lines, l => Regex.IsMatch(l, "^\\s*" + Regex.Escape(type) + "\\s+" + Regex.Escape(example.Name) + "\\b"));
        int close = Array.FindIndex(lines, header + 1, l => l.Trim() == "}");
        List<string> body = [.. lines[(header + 1)..close].Where(l => !Regex.IsMatch(l, "^\\s*" + Regex.Escape(parameter) + "\\s"))];
        if (type == "convolution")
        {
            // the response of the example is so long that the block plays its take for that, whatever moves: a short one shows what a curve does
            body.RemoveAll(l => l.TrimStart().StartsWith("length ", StringComparison.Ordinal));
            body.Add("  length 0.3 s");
        }

        body.Add("  " + parameter + " " + value);
        return Parser.Parse(string.Join('\n', lines[..(header + 1)].Concat(body).Concat(lines[close..])), EngineRig.Spec).Blocks.First(b => b.Type == type);
    }

    public static TheoryData<string> Cases() => CurvesAreFollowedTests.Cases();

    private sealed record Heard(bool Live, bool Exact, float[] Left, string? Differs, double Worst = 0);

    private static async Task<Heard> HearAsync(BlockNode block, int version, bool floats)
    {
        if (block.Type == "macro") return await HearMacroAsync(block, version, floats);
        LiveTwinRig.Sound sound = SoundOf(block.Type, floats);
        LiveTwinRig.Place at = new(version, floats, Frames, 1);
        if (LiveTwinRig.Twin(block, at, sound) is not { } twin) return new Heard(false, false, [], null);
        int late = twin.LatencyFrames;
        float[] left = new float[Frames], right = new float[Frames];   // the last frames of the take, as many as the look-ahead, are not compared
        LiveTwinRig.Play(twin, floats, sound, 0, Frames, [512], left, right);
        (float[] Left, float[] Right) built = await LiveTwinRig.BuildAsync(block, at, sound);
        return new Heard(true, twin.Exact, left, LiveTwinRig.Differs(built, left, right, 0, late), LiveTwinRig.Worst(built, left, right, 0, late));
    }

    // a macro makes its sound itself: its twin is an instrument that plays the notes of a clip
    private static async Task<Heard> HearMacroAsync(BlockNode block, int version, bool floats)
    {
        byte[] notes = """
            {"notes":[{"bar":1,"beat":0,"beats":3,"pitch":48,"velocity":100},{"bar":1,"beat":1.5,"beats":2,"pitch":60,"velocity":90}]}
            """u8.ToArray();
        LiveTwinRig.Place at = new(version, floats, Frames, 1);
        TemplateSpec spec = EngineRig.Spec.Templates[block.Type];
        if (StreamingInstruments.Create(block, spec, notes, at.Timing, 1, 0, string.Empty) is not { } twin) return new Heard(false, false, [], null);
        RenderRequest request = new(block, spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["notes"] = notes }, 0, string.Empty)
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        (float[] builtLeft, float[] builtRight, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "audio" or "out").Data);
        float[] left = new float[Frames], right = new float[Frames];
        for (int from = 0; from < Frames; from += 512)
        {
            int n = Math.Min(512, Frames - from);
            float[] sound = new float[2 * n];
            if (floats && twin is IFloatInstrument { GivesFloat: true } made) made.RenderFloat(sound, n, 2);
            else
            {
                int[] steps = new int[2 * n];
                twin.Render(steps, n, 2);
                sound = [.. steps.Select(v => v / 32768f)];
            }

            for (int i = 0; i < n; i++) (left[from + i], right[from + i]) = (sound[2 * i], sound[(2 * i) + 1]);
        }

        Assert.Contains(left, v => v != 0);
        return new Heard(true, true, left, LiveTwinRig.Differs((builtLeft, builtRight), left, right, 0, 0));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_live_twin_follows_the_curve_or_the_list_says_why_the_take_plays(string id)
    {
        string type = id[..id.IndexOf('.', StringComparison.Ordinal)];
        string name = id[..id.IndexOf('/', StringComparison.Ordinal)], parameter = name[(type.Length + 1)..];
        (_, int version, bool floats) = CurvesAreFollowedTests.Paths.Single(p => id.EndsWith("/" + p.Name, StringComparison.Ordinal));
        TemplateParameterSpec p = EngineRig.Spec.Templates[type].ParameterSpecs[parameter];
        double low = p.Min!.Value + (0.2 * (p.Max!.Value - p.Min.Value)), high = p.Max.Value - (0.2 * (p.Max.Value - p.Min.Value));
        string unit = p.Unit is { Length: > 0 } u ? " " + u : "";
        string curve = FormattableString.Invariant($"auto(0s:{low:0.###}, 2s:{high:0.###})");
        Heard heard = await HearAsync(Block(type, parameter, curve), version, floats);
        string said = !heard.Live ? "plays its take"
            : heard.Differs is null ? "is the build"
            : heard.Exact ? $"says it is the build and is not (largest distance {heard.Worst:0.0000000}): {heard.Differs}"
            : "is near the build";
        output.WriteLine($"{id}: {said}");
        if (PlaysTake.TryGetValue(name, out string? why))
        {
            Assert.False(heard.Live, $"{id} plays live now ({said}): take it out of PlaysTake ({why})");
            return;   // test-pattern-ok: the list says why nothing plays live here
        }

        Assert.True(heard.Live, $"{id} with {curve} plays its take: give it a live form, or name it in PlaysTake with the reason");
        if (heard.Exact)
        {
            Assert.True(heard.Differs is null, $"{id} with {curve}: the exact twin is not the build, {heard.Differs}");
            return;
        }

        // an approximation is not the build; it must at least not read the curve as one value
        foreach (double flat in new[] { low, high })
        {
            Heard still = await HearAsync(Block(type, parameter, FormattableString.Invariant($"{flat:0.###}") + unit), version, floats);
            Assert.True(!still.Live || !still.Left.AsSpan().SequenceEqual(heard.Left), $"{id}: the approximate twin plays {curve} as the flat value {flat}");
        }
    }

    [Fact]
    public void The_list_names_only_parameters_that_are_tested()
    {
        HashSet<string> tested = [.. ((IEnumerable<object[]>)Cases()).Select(row => ((string)row[0]).Split('/')[0])];
        Assert.All(PlaysTake.Keys, name => Assert.Contains(name, tested));
        Assert.All(PlaysTake.Values, why => Assert.True(why.Length > 20, why));
    }
}
