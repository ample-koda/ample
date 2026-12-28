using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Every parameter that its template says follows a curve (<c>"follows"</c>) is followed in every path of the effects: the 16-bit path (an ample 3 song
/// without float takes) and the float path (ample 4). A rising or a falling curve must give samples that neither flat curve over the same values gives; a path that ignores
/// the curve plays the same value for both. The list comes from the templates, so a new parameter or a new effect is checked without a new case.
/// It was added after the float path of a delay and a reverb ignored their curves for a release (plan/findings.md, 2026-12-20).
/// </summary>
public sealed class CurvesAreFollowedTests
{
    private const int Rate = 44100, Frames = 2 * Rate;

    /// <summary>The paths an effect renders by; a new path is added here (the scan below fails on a version switch it does not know).</summary>
    public static readonly (string Name, int Version, bool Float)[] Paths = [("16-bit", 3, false), ("float", 4, true)];

    /// <summary>
    /// A parameter whose value changes nothing in its template's example (a gate that is always open, a band that is off): no path can be judged there.
    /// A listed parameter whose value does change the sound fails, so the list cannot hide a parameter that became testable.
    /// </summary>
    private static readonly Dictionary<string, string> Inert = new(StringComparer.Ordinal)
    {
        ["compressor.knee"] = "the example has no reduction db mode, where the knee works",
        ["filter.drive"] = "a filter 2.0 value; the example is a filter 1.x lowpass",
        ["filter.gain"] = "a filter 2.0 value of a peak or a shelf; the example is a filter 1.x lowpass",
        ["filter.vowel"] = "a filter 2.0 formant value; the example is a filter 1.x lowpass",
        ["gate.hold"] = "the swelling input never drops below the example's threshold, so the gate never holds",
        ["gate.release"] = "the swelling input never drops below the example's threshold, so the gate never closes",
        ["limiter.release"] = "the input stays under the example's ceiling, so the gain never has to come back",
        ["peq.band4_gain"] = "band 4 of the example is a notch, which has no gain",
        ["peq.band5_hz"] = "band 5 is left out of the example (gain 0 dB)",
        ["peq.band5_q"] = "band 5 is left out of the example (gain 0 dB)",
        ["peq.band6_hz"] = "band 6 is left out of the example (gain 0 dB)",
        ["peq.band6_q"] = "band 6 is left out of the example (gain 0 dB)",
        ["ringmod.ratio"] = "only with follow notes; the example uses a preset",
        ["ringmod.wobble_depth"] = "the example's preset sets no wobble",
        ["ringmod.wobble_rate"] = "the example's preset sets no wobble",
        ["tremolo.phase"] = "the example is a gate pattern synced to 1/16",
        ["tremolo.rate"] = "ignored when sync is on; the example syncs to 1/16",
        ["tremolo.width"] = "only for autopan; the example is a gate",
    };

    /// <summary>A parameter that is known not to follow its curve in a path, with the reason; the list only shrinks.</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
    };

    public static TheoryData<string> Cases()
    {
        TheoryData<string> data = [];
        foreach (string type in FloatEveryEffectTests.TypeNames().Order(StringComparer.Ordinal))
        {
            foreach (TemplateParameterSpec p in EngineRig.Spec.Templates[type].ParameterSpecs.Values.Where(p => p.Follows is { Length: > 0 }))
            {
                foreach ((string path, _, _) in Paths) data.Add(type + "." + p.Name + "/" + path);
            }
        }

        return data;
    }

    // a tone that swells from silence (a gate or a compressor crosses its threshold) and a high tone (a de-esser has work)
    private static float[] Input(double hz, double phase) => [.. Enumerable.Range(0, Frames).Select(i => Sample(hz, phase, i))];

    private static float Sample(double hz, double phase, int i)
    {
        double low = 0.5 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase) * i / Frames; // sample-math-ok: test input
        double high = 0.1 * Math.Sin((2 * Math.PI * 6300.7 * i / Rate) + phase); // sample-math-ok: test input
        return (float)(low + high + 3e-6);
    }

    // the template's example with one line for the parameter (any line it had is taken out)
    private static BlockNode Block(string type, string parameter, string value)
    {
        BlockNode example = FloatEveryEffectTests.ExampleBlock(type);
        string text = FloatEveryEffectTests.ExampleText(type);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int header = Array.FindIndex(lines, l => Regex.IsMatch(l, "^\\s*" + Regex.Escape(type) + "\\s+" + Regex.Escape(example.Name) + "\\b"));
        int close = Array.FindIndex(lines, header + 1, l => l.Trim() == "}");
        if (header < 0 || close < 0) throw new InvalidOperationException(type + ": the example has no block of more than one line");
        List<string> body = [.. lines[(header + 1)..close].Where(l => !Regex.IsMatch(l, "^\\s*" + Regex.Escape(parameter) + "\\s"))];
        body.Add("  " + parameter + " " + value);
        string song = string.Join('\n', lines[..(header + 1)].Concat(body).Concat(lines[close..]));
        return Parser.Parse(song, EngineRig.Spec).Blocks.First(b => b.Type == type);
    }

    private static async Task<byte[]> RenderAsync(string type, string parameter, string value, int version, bool floats)
    {
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        byte[] main = FloatTake.Encode(Input(220.3, 0), Input(220.3, 1), Rate), key = FloatTake.Encode(Input(331.7, 2), Input(331.7, 3), Rate);
        RenderRequest request = new(Block(type, parameter, value), spec, Rate, Frames, 1, 1, new HashSet<int> { 1 },
            FloatEveryEffectTests.Inputs(spec, main, key), 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out" or "master").Data;
    }

    /// <summary>
    /// The switches of a render request that choose how a block renders. A new switch is a new path (a new precision, a new engine), and its curves must be
    /// checked too: this test fails until the switch is named here, as a path in <see cref="Paths"/> or with the reason it is not one.
    /// </summary>
    private static readonly Dictionary<string, string> Switches = new(StringComparer.Ordinal)
    {
        ["FloatTakes"] = "a path: the 16-bit and float rows of Paths",
        ["FloatAll"] = "a path: the float row of Paths",
        ["ShowProjectPaths"] = "not a path: the text of an error",
        ["ForceRender"] = "not a path: skips the take cache, renders the same",
        ["FloatMode"] = "not a path of its own: worked out from FloatTakes, FloatAll and the block's takes word",
        ["FreeOnSong"] = "not a path: where a free LFO counts from, in the same render (FreePhaseTests)",
        ["FloatRuleVersion"] = "not a path of its own: worked out from AmpleVersion and the block",
    };

    [Fact]
    public void Every_switch_of_a_render_request_is_a_known_path_or_says_why_it_is_not()
    {
        string[] found = [.. typeof(RenderRequest).GetProperties()
            .Where(p => p.PropertyType == typeof(bool) || Regex.IsMatch(p.Name, "Float|Precision|Bits|Double|Path|Engine", RegexOptions.IgnoreCase))
            .Where(p => p.Name != nameof(RenderRequest.ProjectRoot))
            .Select(p => p.Name).Order(StringComparer.Ordinal)];
        string[] missing = [.. found.Where(n => !Switches.ContainsKey(n))];
        Assert.True(missing.Length == 0, "new switches of RenderRequest: " + string.Join(", ", missing)
            + ". If one chooses another way to render, add it to CurvesAreFollowedTests.Paths; else name it in Switches with the reason");
        Assert.All(Switches.Keys, k => Assert.Contains(k, found));
    }

    // a fifth and four fifths into the template's range; a block whose version takes a narrower range says so (outside A to B), and the test takes that
    private static async Task<(double Low, double High)> RangeAsync(string type, string parameter, double min, double max, string? unit, int version, bool floats)
    {
        for (int tries = 0; ; tries++)
        {
            (double low, double high) = (min + (0.2 * (max - min)), max - (0.2 * (max - min)));
            try
            {
                foreach (double v in new[] { low, high })
                {
                    await RenderAsync(type, parameter, FormattableString.Invariant($"{v:0.###}") + (unit is { Length: > 0 } ? " " + unit : ""), version, floats);
                }

                return (low, high);
            }
            catch (Ample.Core.Abstractions.AmpleException e) when (tries == 0 && Regex.Match(e.Message, "outside (-?[0-9.]+) to (-?[0-9.]+)") is { Success: true } m)
            {
                (min, max) = (double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Speed", "Slow")]
    public async Task A_curve_on_the_parameter_changes_the_sound_in_every_path(string id)
    {
        string type = id[..id.IndexOf('.', StringComparison.Ordinal)];
        string parameter = id[(type.Length + 1)..id.IndexOf('/', StringComparison.Ordinal)];
        (_, int version, bool floats) = Paths.Single(p => id.EndsWith("/" + p.Name, StringComparison.Ordinal));
        TemplateParameterSpec p = EngineRig.Spec.Templates[type].ParameterSpecs[parameter];
        Assert.True(p.Min is not null && p.Max is not null, id + " follows a curve but has no range in its template");
        (double low, double high) = await RangeAsync(type, parameter, p.Min!.Value, p.Max!.Value, p.Unit, version, floats);
        string at = (Frames / (double)Rate).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s";
        string unit = p.Unit is { Length: > 0 } u ? " " + u : "";
        byte[] lowFixed = await RenderAsync(type, parameter, FormattableString.Invariant($"{low:0.###}") + unit, version, floats);
        byte[] highFixed = await RenderAsync(type, parameter, FormattableString.Invariant($"{high:0.###}") + unit, version, floats);
        bool fixedMatters = !lowFixed.AsSpan().SequenceEqual(highFixed);
        bool listed = Inert.TryGetValue(type + "." + parameter, out string? inertWhy);
        if (!fixedMatters)
        {
            Assert.True(listed, id + ": " + low + " and " + high + " give the same samples in the template's example, so a curve cannot be judged here;"
                + " give the example what the parameter needs, or name it in Inert with the reason");
            return;
        }

        Assert.False(listed, id + " is named in Inert (" + inertWhy + ") but its value changes the sound now: take it out of Inert");
        // a path that plays the default, the first or the last value of the curve gives the samples of one of the two flat curves, rising and falling;
        // a curve that is followed differs from both in at least one direction (a gate whose threshold rises under a swelling tone stays open all along)
        string? gap;
        try
        {
            gap = await GapAsync(type, parameter, low, high, at, version, floats);
        }
        catch (Ample.Core.Abstractions.AmpleException e)
        {
            gap = "the curve is refused: " + e.Message;
        }

        if (Known.TryGetValue(id, out string? why))
        {
            Assert.True(gap is not null, id + " follows its curve now: take it out of Known (" + why + ")");
        }
        else
        {
            Assert.True(gap is null, id + ": " + gap + ", while " + low + " and " + high + " differ, so this path does not follow the curve");
        }
    }

    // null when a rising or a falling curve gives samples that neither flat curve gives; else what each curve gave
    private static async Task<string?> GapAsync(string type, string parameter, double low, double high, string at, int version, bool floats)
    {
        string flatLow = FormattableString.Invariant($"auto(0s:{low:0.###}, {at}:{low:0.###})");
        string flatHigh = FormattableString.Invariant($"auto(0s:{high:0.###}, {at}:{high:0.###})");
        byte[] lowFlat = await RenderAsync(type, parameter, flatLow, version, floats), highFlat = await RenderAsync(type, parameter, flatHigh, version, floats);
        List<string> seen = [];
        foreach (string curve in new[] { FormattableString.Invariant($"auto(0s:{low:0.###}, {at}:{high:0.###})"), FormattableString.Invariant($"auto(0s:{high:0.###}, {at}:{low:0.###})") })
        {
            byte[] got = await RenderAsync(type, parameter, curve, version, floats);
            bool likeLow = got.AsSpan().SequenceEqual(lowFlat), likeHigh = got.AsSpan().SequenceEqual(highFlat);
            if (!likeLow && !likeHigh) return null;
            seen.Add(curve + " gives the samples of " + (likeLow ? flatLow : flatHigh));
        }

        return string.Join("; ", seen);
    }
}
