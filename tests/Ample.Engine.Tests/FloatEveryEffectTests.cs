using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// One check for every effect that the table marks float in ample 3 (<see cref="TakePrecision.FloatNative"/>): with the block from its template's example,
/// a float input gives a float take that keeps values between two 16-bit steps, and the same block in an ample 2 song gives a 16-bit take.
/// A new entry in the table is checked without a new test (plan/float-ample4, "tool" step).
/// </summary>
public sealed class FloatEveryEffectTests
{
    private const int Rate = 44100, Frames = 10 * Rate;   // ten seconds: the chop example cuts slices up to 8.6 s

    public static TheoryData<string> Types()
    {
        TheoryData<string> data = [];
        foreach (string type in TypeNames()) data.Add(type);
        return data;
    }

    // plugin-effect needs a plugin host, which a test process has not: its float path is checked by the plugin tests
    internal static IEnumerable<string> TypeNames() =>
        TakePrecision.FloatNative.Where(t => t != "plugin-effect" && EngineRig.Spec.Templates.TryGetValue(t, out TemplateSpec? s) && s.Inputs.Any(i => i.Type == "audio"));

    // a sine at -12 dBFS at a frequency with no whole cycle per buffer, plus an offset far below one 16-bit step
    private static float[] Input(double hz, double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (float)((0.25 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + 3e-6))]; // sample-math-ok: test input

    /// <summary>The audio inputs by the name the engine reads: the first one gets the main sound, the others the key.</summary>
    internal static Dictionary<string, byte[]> Inputs(TemplateSpec spec, byte[] main, byte[] key)
    {
        Dictionary<string, byte[]> inputs = [];
        foreach (PortSpec port in spec.Inputs.Where(p => p.Type == "audio")) inputs.TryAdd(port.Name, inputs.Count == 0 ? main : key);   // SpecData keeps the internal name (master: mix)
        return inputs;
    }

    /// <summary>
    /// A project folder that holds <c>probe.wav</c>, a noise burst made by a fixed formula (as ParameterSweepTests): convolution reads its impulse response from
    /// this file, so the tests need no sound pack (a pack impulse response such as "room" is not on a fresh checkout).
    /// </summary>
    internal static readonly Lazy<string> ProjectFolder = new(() =>
    {
        // one folder per test process: two runs at once (two worktrees, two CI groups on one runner) never write the same probe.wav
        string root = Path.Combine(Path.GetTempPath(), "ample-float-every-effect-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        uint state = 12345;
        short[] burst = new short[Rate / 4];
        for (int i = 0; i < burst.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            burst[i] = (short)(((int)(state >> 17) - 16384) >> (i * 8 / burst.Length));
        }

        File.WriteAllBytes(Path.Combine(root, "probe.wav"), Wav.Encode(burst, Rate));
        return root;
    });

    internal static BlockNode ExampleBlock(string type) => Parser.Parse(ExampleText(type), EngineRig.Spec).Blocks.First(b => b.Type == type);

    /// <summary>The template's example, with the convolution reading probe.wav instead of a pack.</summary>
    internal static string ExampleText(string type)
    {
        string path = Path.Combine(Ample.Testing.RepoRoot.Folder, "spec", "templates", type + ".json");
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
        string example = json.RootElement.GetProperty("example").GetString() ?? throw new InvalidOperationException(type + " has no example");
        // the example names a pack impulse response; the test brings its own file instead
        if (type == "convolution")
        {
            example = example.Replace("  ir room\n", "  file \"probe.wav\"\n", StringComparison.Ordinal);
            // a changed example in convolution.json must not fall back to the pack without a word
            if (!example.Contains("file \"probe.wav\"", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("the convolution example no longer names \"ir room\": update the swap to probe.wav");
            }
        }
        return example;
    }

    private static async Task<byte[]> RenderAsync(string type, FloatMode mode)
    {
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        byte[] main = FloatTake.Encode(Input(220.3, 0), Input(220.3, 1), Rate), key = FloatTake.Encode(Input(331.7, 2), Input(331.7, 3), Rate);
        Dictionary<string, byte[]> inputs = Inputs(spec, main, key);
        RenderRequest request = new(ExampleBlock(type), spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, ProjectFolder.Value)
        {
            AmpleVersion = mode == FloatMode.All ? 4 : 3,
            FloatTakes = mode != FloatMode.None,
            FloatAll = mode == FloatMode.All,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role is "audio" or "out" or "master").Data;   // an effect names its take by its port ("out"), the master by its own
    }

    [Theory]
    [MemberData(nameof(Types))]
    [Trait("Speed", "Slow")]
    public async Task An_ample_3_effect_keeps_values_between_two_16_bit_steps(string type)
    {
        byte[] four = await RenderAsync(type, FloatMode.All);
        Assert.True(FloatTake.Is(four), type + " gave a 16-bit take in ample 3");
        (float[] left, float[] right, _, _) = FloatTake.Decode(four);
        int between = left.Concat(right).Count(v => v != 0 && Math.Abs((v * 32768.0) - Math.Round(v * 32768.0)) > 1e-3);
        Assert.True(between > Frames / 10, type + ": only " + between + " samples lie between two 16-bit steps");
    }

    [Theory]
    [MemberData(nameof(Types))]
    [Trait("Speed", "Slow")]
    public async Task The_same_effect_in_an_ample_2_song_gives_a_16_bit_take(string type)
    {
        byte[] three = await RenderAsync(type, FloatMode.None);
        Assert.False(FloatTake.Is(three), type + " gave a float take in an ample 2 song without takes float");
    }
}

/// <summary>
/// The live twin of every effect that the table marks float in ample 3: it reads floats (<see cref="Ample.Audio.Streaming.IFloatStreamingEffect"/>) and gives the
/// samples of the build's float take, bit for bit when it says it is exact and within -80 dBFS otherwise. A twin without a float path fails here with its type;
/// an effect that has no twin at all (it plays from its take) is left out, as it is in the live chain.
/// </summary>
public sealed class FloatEveryTwinTests
{
    private const int Rate = 44100, Frames = 10 * Rate, Chunk = 441;

    // a keyed twin (vocoder, talkbox) gets its key from the chain, not from one buffer: FuseSpectralTwinTests compares those
    public static TheoryData<string> TwinTypes()
    {
        TheoryData<string> data = [];
        foreach (string type in FloatEveryEffectTests.TypeNames().Where(t => EngineRig.Spec.Templates[t].Inputs.Count(p => p.Type == "audio") == 1)) data.Add(type);
        return data;
    }

    private static float[] Input(double hz, double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (float)((0.25 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + 3e-6))]; // sample-math-ok: test input

    [Theory]
    [MemberData(nameof(TwinTypes))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_of_an_ample_3_effect_gives_the_floats_of_its_take(string type)
    {
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        BlockNode block = FloatEveryEffectTests.ExampleBlock(type);
        float[] left = Input(220.3, 0), right = Input(220.3, 1);
        Dictionary<string, byte[]> inputs = FloatEveryEffectTests.Inputs(spec, FloatTake.Encode(left, right, Rate), FloatTake.Encode(left, right, Rate));
        RenderRequest request = new(block, spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = 3,
            FloatTakes = true,
            FloatAll = true,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        (float[] takeLeft, float[] takeRight, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "audio" or "out" or "master").Data);

        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value
            ?? Ample.Audio.Streaming.StreamingEffects.PresetText(block, name) ?? spec.Parameters.GetValueOrDefault(name) ?? string.Empty;
        Ample.Audio.Streaming.StreamTiming timing = new(1, Frames, Rate, Rate, 4, 4, true, true);
        Ample.Audio.Streaming.IStreamingEffect? twin = Ample.Audio.Streaming.StreamingEffects.Create(type, Text, Rate, 2, timing: timing);
        if (twin is null)
        {
            Assert.NotNull(Ample.Audio.Streaming.StreamingEffects.TakeReason(type, Text));   // no twin: the live chain plays the take, and says why
            return;   // test-pattern-ok: a block without a twin has nothing live to compare
        }

        Ample.Audio.Streaming.IFloatStreamingEffect floats = Assert.IsAssignableFrom<Ample.Audio.Streaming.IFloatStreamingEffect>(twin);
        Assert.True(floats.TakesFloat(true), type + ": the twin does not take floats in ample 3");

        float[] live = new float[Frames * 2];
        for (int i = 0; i < Frames; i++) { live[2 * i] = left[i]; live[(2 * i) + 1] = right[i]; }
        for (int at = 0; at < Frames; at += Chunk) floats.ProcessFloat(live.AsSpan(2 * at, 2 * Chunk), Chunk, at);
        int late = twin.LatencyFrames;
        double worst = 0;
        for (int i = 0; i + late < Frames; i++)
        {
            worst = Math.Max(worst, Math.Abs(live[2 * (i + late)] - takeLeft[i]));
            worst = Math.Max(worst, Math.Abs(live[(2 * (i + late)) + 1] - takeRight[i]));
        }

        Assert.True(twin.Exact ? worst == 0 : worst < 1e-4, type + ": live and take differ by up to " + worst + (twin.Exact ? " (the twin says it is exact)" : string.Empty));
    }
}
