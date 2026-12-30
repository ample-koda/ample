using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// A fade or a control on a value of an effect: the live twin does what the build does. The build follows a fade on a mix and a control on a value that takes one;
/// on every other value a fade is no curve at all (the value is its standard one) and of a control only the first number is read (AMP2295).
/// </summary>
public sealed class LiveFadesAndControlsTests(ITestOutputHelper output)
{
    // the last bit of a float: the build blends whole arrays, the twin one frame at a time
    private const double LastBit = 1.3e-7;

    /// <summary>The values that play the take with a fade or a control, each with its reason. A value that starts to, or stops, fails.</summary>
    private static readonly Dictionary<string, string> PlaysTake = new(StringComparer.Ordinal)
    {
        ["autotune.amount"] = "the live autotune reads one amount and refuses every text that is no number",
        ["galactic.mix"] = "the live galactic refuses every text that is no number",
        ["granular.density"] = "the live granular refuses every text that is no number",
        ["granular.grain"] = "the live granular refuses every text that is no number",
        ["granular.scatter"] = "the live granular refuses every text that is no number",
        ["orbitkick.mix"] = "the live orbitkick refuses every text that is no number",
    };

    /// <summary>What the build refuses: such a song does not build, so there is nothing to compare.</summary>
    private static readonly HashSet<string> Refused = new(StringComparer.Ordinal)
    {
        "fade compressor.threshold", "fade filter.cutoff", "fade filter.resonance", "fade pan.pan", "fade pitch.semitones", "fade ringmod.frequency", "fade stretch.speed",
        "control compressor.makeup",
    };

    /// <summary>Every value of an effect that follows a curve, takes a control or is a mix, with a fade and with a control.</summary>
    public static TheoryData<string, string> Cases()
    {
        TheoryData<string, string> data = [];
        foreach (string type in FloatEveryEffectTests.TypeNames().Where(t => t != "macro").Order(StringComparer.Ordinal))
        {
            foreach (TemplateParameterSpec p in EngineRig.Spec.Templates[type].ParameterSpecs.Values
                .Where(p => p.Follows is { Length: > 0 } || p.Automatable || p.Name == "mix"))
            {
                foreach ((string path, _, _) in CurvesAreFollowedTests.Paths)
                {
                    data.Add("fade", type + "." + p.Name + "/" + path);
                    data.Add("control", type + "." + p.Name + "/" + path);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_fade_or_a_control_is_live_what_it_is_in_the_build(string kind, string id)
    {
        string name = id[..id.IndexOf('/', StringComparison.Ordinal)], type = name[..name.IndexOf('.', StringComparison.Ordinal)], parameter = name[(type.Length + 1)..];
        (_, int version, bool floats) = CurvesAreFollowedTests.Paths.Single(p => id.EndsWith("/" + p.Name, StringComparison.Ordinal));
        TemplateParameterSpec p = EngineRig.Spec.Templates[type].ParameterSpecs[parameter];
        double least = p.Min ?? -12, most = p.Max ?? 12, low = least + (0.2 * (most - least)), high = most - (0.2 * (most - least));

        // a value that takes a control gets the points the engine works out (one per millisecond); any other keeps the text of the song
        bool bound = kind == "control" && p.Automatable;
        string value = kind == "fade" ? "fadein(1, 1.5s)" : bound ? ControlBinding.Prefix + parameter : string.Create(CultureInfo.InvariantCulture, $"{low:0.##} + 3 * env.level");
        (long Sample, int Value)[] points = [.. Enumerable.Range(0, 2001).Select(i => ((long)i * LiveCurvesAreTheBuildTests.Rate / 1000, (int)(low + ((high - low) * i / 2000))))];
        using IDisposable use = ControlBinding.Use(new Dictionary<string, IReadOnlyList<(long Sample, int Value)>> { [ControlBinding.Prefix + parameter] = points });
        BlockNode block = LiveCurvesAreTheBuildTests.Block(type, parameter, "1");
        int at = block.Parameters.FindIndex(q => q.Name == parameter);
        block.Parameters[at] = block.Parameters[at] with { Value = value };

        if (Refused.Contains(kind + " " + name))
        {
            LiveTwinRig.Place place = new(version, floats, LiveCurvesAreTheBuildTests.Frames, 1);
            await Assert.ThrowsAsync<AmpleException>(() => LiveTwinRig.BuildAsync(block, place, LiveCurvesAreTheBuildTests.SoundOf(type, floats)));
            return;   // test-pattern-ok: the build refuses the song, so nothing is compared
        }

        LiveCurvesAreTheBuildTests.Heard heard = await LiveCurvesAreTheBuildTests.HearAsync(block, version, floats);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{kind} {id}: live {heard.Live}, exact {heard.Exact}, largest distance {heard.Worst:0.0E+0}"));
        if (PlaysTake.TryGetValue(name, out string? why) && (kind == "fade" || bound))
        {
            Assert.False(heard.Live, $"{kind} {id} plays live now: take it out of PlaysTake ({why})");
            return;   // test-pattern-ok: the list says why nothing plays live here
        }

        Assert.True(heard.Live, $"{kind} {id} with {value} plays its take");
        if (heard.Exact) Assert.True(heard.Worst <= (floats ? LastBit : 0), $"{kind} {id} with {value} is not the build: {heard.Differs}");
    }

    // the blocks with sections read their values through other readers; a fade that is not whole is no curve either where the build does not follow one
    [Theory]
    [InlineData("compressor", "  threshold -26 dB\n  ratio {0}\n  output {{ mix 50 }}\n")]
    [InlineData("compressor", "  threshold -26 dB\n  release {0}\n  detector {{ lookahead 2 ms }}\n")]
    [InlineData("eq", "  low {{ gain {0}  hz 180 Hz }}\n  high {{ gain 5 dB }}\n")]
    [InlineData("eq", "  mid {{ gain 6 dB  hz {0} }}\n")]
    [InlineData("limiter", "  ceiling -6 dB\n  input {{ gain {0} }}\n")]
    [InlineData("limiter", "  ceiling -6 dB\n  input {{ gain 9 dB }}\n  output {{ mix {0} }}\n")]
    [InlineData("gate", "  threshold -26 dB\n  hold {0}\n  detector {{ mode rms }}\n")]
    [InlineData("chorus", "  depth {0}\n  voices {{ count 2 }}\n")]
    [InlineData("delay", "  time {0}\n  echo {{ mode pingpong }}\n")]
    [InlineData("delay", "  time 37 ms\n  feedback {0}\n  echo {{ mode pingpong }}\n")]
    [InlineData("reverb", "  size 80 %\n  decay {0}\n  room {{ type spring }}\n")]
    [InlineData("peq", "  band 1 {{ hz 500 Hz  gain {0} }}\n  band 2 {{ hz 3000 Hz  gain 5 dB }}\n")]
    [InlineData("peq", "  band 1 {{ hz {0}  gain 6 dB }}\n")]
    [InlineData("peq", "  phase {{ mode linear  quality low  follow-curves on }}\n  band 1 {{ hz 500 Hz  gain {0} }}\n  band 2 {{ hz 3000 Hz  gain 5 dB }}\n")]
    [InlineData("filter", "  model ladder\n  type lowpass\n  cutoff 900 Hz\n  drive {0}\n")]
    [InlineData("filter", "  model clean\n  type peak\n  gain {0}\n")]
    [InlineData("compressor", "  threshold {0}\n  output {{ mix 50 }}\n")]
    [InlineData("peq", "  phase {{ mode linear  quality low  follow-curves on }}\n  band 1 {{ hz 500 Hz  gain {0} }}\n  band 2 {{ hz 3000 Hz  gain 5 dB }}\n", "fadein(1)")]
    [InlineData("chorus", "  depth {0}\n  voices {{ count 2 }}\n", "fadein(1)")]
    [InlineData("delay", "  time {0}\n  echo {{ mode pingpong }}\n", "fadein(1)")]
    [InlineData("compressor", "  threshold {0}\n  output {{ mix 50 }}\n", "fadein(1)")]
    [InlineData("width", "  width {0}\n", "fadein(4)")]
    [InlineData("distortion", "  drive {0}\n", "fadein(4)")]
    [InlineData("tremolo", "  shape sine\n  rate {0}\n")]
    [InlineData("tremolo", "  mode autopan\n  shape sine\n  rate {0}\n  width 80\n")]
    [InlineData("ringmod", "  frequency 300 Hz\n  mix {0}\n", "fadein(2)")]
    [InlineData("volume", "  left_gain {0}\n", "fadein(4)")]
    public async Task A_block_with_sections_reads_a_fade_as_the_build_reads_it(string type, string lines, string fade = "fadein(1, 1)")
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string body = string.Format(CultureInfo.InvariantCulture, lines, fade);
        BlockNode block = Parser.Parse($"composition \"x\" {{ ample 4  tempo 120  master-seed 7 }}\n\n{type} b {{\n{body}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        LiveCurvesAreTheBuildTests.Heard heard = await LiveCurvesAreTheBuildTests.HearAsync(block, 4, true);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"live {heard.Live}, exact {heard.Exact}, largest distance {heard.Worst:0.0E+0}"));
        Assert.True(heard.Live, $"{type} plays its take");
        Assert.True(heard.Exact);
        Assert.InRange(heard.Worst, 0, LastBit);
    }

    [Fact]
    public void The_lists_name_only_values_that_are_tested()
    {
        HashSet<string> tested = [.. ((IEnumerable<object[]>)Cases()).Select(row => ((string)row[1]).Split('/')[0])];
        Assert.All(PlaysTake.Keys.Concat(Refused.Select(r => r.Split(' ')[1])), name => Assert.Contains(name, tested));
    }
}
