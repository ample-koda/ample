using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live ring mod (plan/findings.md 2026-12-16): only an approximation (its tone's phase is added up from the start of the block in the build, which a jump
/// cannot repeat bit for bit), and without one the live chain plays the take and says why.
/// </summary>
public sealed class RingmodTwinTests
{
    private const int Rate = 44100, Frames = 2 * Rate;

    private static float[] Input(double hz, double phase) =>
        [.. Enumerable.Range(0, Frames).Select(i => (float)((0.25 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + 3e-6))]; // sample-math-ok: test input

    private static async Task<(float[] Left, float[] Right)> TakeAsync(BlockNode block, float[] left, float[] right, int firstBar)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates["ringmod"], Rate, Frames, firstBar, 1, new HashSet<int> { firstBar },
            new Dictionary<string, byte[]> { ["in"] = FloatTake.Encode(left, right, Rate) }, 0, Path.GetTempPath())
        {
            AmpleVersion = 3,
            FloatTakes = true,
            FloatAll = true,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "ringmod").RenderAsync(request, CancellationToken.None);
        (float[] l, float[] r, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "out" or "audio").Data);
        return (l, r);
    }

    private static BlockNode Block(params (string Name, string Value)[] values)
    {
        BlockNode block = new() { Type = "ringmod", Name = "robot" };
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private static string Text(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty;

    [Theory]
    [InlineData("robot", "", 1)]
    [InlineData("none", "113.7 Hz", 3)]
    [InlineData("radio", "", 2)]
    public async Task The_approximation_gives_the_take_from_the_start_and_after_a_jump(string preset, string frequency, int firstBar)
    {
        BlockNode block = frequency.Length > 0 ? Block(("preset", preset), ("frequency", frequency)) : Block(("preset", preset));
        float[] left = Input(220.3, 0), right = Input(220.3, 1);
        (float[] takeLeft, float[] takeRight) = await TakeAsync(block, left, right, firstBar);
        StreamTiming timing = new(firstBar, Frames, Rate, Rate, 4, 4, true, true);

        Assert.Null(StreamingEffects.Create("ringmod", n => Text(block, n), Rate, 2, timing: timing));   // exact: it plays its take
        Assert.NotNull(StreamingEffects.TakeReason("ringmod", n => Text(block, n)));
        foreach (int from in new[] { 0, 30011 })
        {
            IFloatStreamingEffect twin = Assert.IsAssignableFrom<IFloatStreamingEffect>(
                StreamingEffects.Create("ringmod", n => Text(block, n), Rate, 2, timing: timing, approximate: true));
            Assert.False(twin.Exact);
            float[] live = new float[(Frames - from) * 2];
            for (int i = from; i < Frames; i++)
            {
                live[2 * (i - from)] = left[i];
                live[(2 * (i - from)) + 1] = right[i];
            }

            for (int at = from; at < Frames; at += 441)
            {
                int n = Math.Min(441, Frames - at);
                twin.ProcessFloat(live.AsSpan(2 * (at - from), 2 * n), n, at);
            }

            double worst = 0;
            for (int i = from; i < Frames; i++)
            {
                worst = Math.Max(worst, Math.Abs(live[2 * (i - from)] - takeLeft[i]));
                worst = Math.Max(worst, Math.Abs(live[(2 * (i - from)) + 1] - takeRight[i]));
            }

            Assert.True(worst < 1e-6, $"{preset} from {from}: live and take differ by up to {worst}");
        }
    }

    [Theory]
    [InlineData("alien")]   // a wobble
    [InlineData("none", "follow", "notes")]
    [InlineData("none", "mix", "auto(1:0, 2:100)")]
    public void A_wobble_notes_or_a_curve_have_no_approximation(string preset, string name = "", string value = "")
    {
        BlockNode block = name.Length > 0 ? Block(("preset", preset), (name, value)) : Block(("preset", preset));
        StreamTiming timing = new(1, Frames, Rate, Rate, 4, 4, true, true);
        Assert.Null(StreamingEffects.Create("ringmod", n => Text(block, n), Rate, 2, timing: timing, approximate: true));
    }
}
