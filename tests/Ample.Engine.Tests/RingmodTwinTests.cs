using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live ring mod: the phase of its tone is added up as in the build and kept at places through the song, so it is the build from the start and after a jump.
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
    public async Task The_twin_gives_the_take_from_the_start_and_after_a_jump(string preset, string frequency, int firstBar)
    {
        BlockNode block = frequency.Length > 0 ? Block(("preset", preset), ("frequency", frequency)) : Block(("preset", preset));
        float[] left = Input(220.3, 0), right = Input(220.3, 1);
        (float[] takeLeft, float[] takeRight) = await TakeAsync(block, left, right, firstBar);
        StreamTiming timing = new(firstBar, Frames, Rate, Rate, 4, 4, true, true);

        foreach (int from in new[] { 0, 30011 })
        {
            IFloatStreamingEffect twin = Assert.IsAssignableFrom<IFloatStreamingEffect>(
                StreamingEffects.Create("ringmod", n => Text(block, n), Rate, 2, timing: timing));
            Assert.True(twin.Exact);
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

            for (int i = from; i < Frames; i++)
            {
                if (live[2 * (i - from)] != takeLeft[i] || live[(2 * (i - from)) + 1] != takeRight[i]) Assert.Fail($"{preset} from {from}: frame {i} is not the take's");
            }
        }
    }

    // two notes that overlap, a gap, two at once, a note in a bar where the block is silent, and one held to the end
    private const string Notes = """
        {"notes":[{"bar":1,"beat":0.5,"beats":1,"pitch":57},{"bar":1,"beat":1,"beats":1.25,"pitch":64},{"bar":1,"beat":3,"beats":0.5,"pitch":45},
        {"bar":1,"beat":3,"beats":0.25,"pitch":69},{"bar":2,"beat":1,"beats":1,"pitch":72},{"bar":3,"beat":0.1,"beats":9,"pitch":50}]}
        """;

    [Theory]
    [InlineData(1, 3, "")]
    [InlineData(2, 2, "")]   // the tone runs from bar 1
    [InlineData(1, 3, "ratio=auto(1:0.5, 3:4)")]
    [InlineData(1, 3, "ratio=1.5;frequency=auto(1:200, 3:900);wobble_rate=5;wobble_depth=20")]   // between the notes the frequency plays
    public async Task A_tone_that_follows_notes_is_the_take(int firstBar, int bars, string more)
    {
        const int Bar = Rate;
        BlockNode block = Block([("follow", "notes"), .. more.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => (p[..p.IndexOf('=')], p[(p.IndexOf('=') + 1)..]))]);
        float[] sound = [.. Enumerable.Range(0, bars * Bar).Select(i => (float)(0.4 * Math.Sin(2 * Math.PI * 220.3 * i / Rate)))]; // sample-math-ok: test input
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(Notes);
        HashSet<int> active = [.. Enumerable.Range(firstBar, bars).Where(b => b != 2)];
        RenderRequest Request(int from, int count, Dictionary<string, byte[]> inputs) =>
            new(block, EngineRig.Spec.Templates["ringmod"], Rate, Bar, from, count, active, inputs, 0, Path.GetTempPath()) { AmpleVersion = 4, FloatTakes = true, FloatAll = true };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "ringmod").RenderAsync(
            Request(firstBar, bars, new() { ["in"] = FloatTake.Encode(sound, sound, Rate), ["notes"] = notes }), CancellationToken.None);
        (float[] take, _, _, _) = FloatTake.Decode(outputs.First(o => o.Role is "out" or "audio").Data);
        string held = StreamingEffects.HeldNotes(Request(1, firstBar - 1 + bars, new() { ["notes"] = notes }));

        foreach (int from in new[] { 0, Bar + 12345 })
        {
            IFloatStreamingEffect twin = Assert.IsAssignableFrom<IFloatStreamingEffect>(StreamingEffects.Create(
                "ringmod", n => n == StreamingEffects.RingNotes ? held : Text(block, n), Rate, 2, timing: new StreamTiming(firstBar, Bar, Rate, Rate, 4, 4, true, true)));
            float[] live = [.. sound.Skip(from).SelectMany(v => new[] { v, v })];
            for (int at = from; at < sound.Length; at += 441)
            {
                int n = Math.Min(441, sound.Length - at);
                twin.ProcessFloat(live.AsSpan(2 * (at - from), 2 * n), n, at);
            }

            Assert.Equal(take[from..], live.Where((_, i) => i % 2 == 0));
        }
    }

    [Theory]
    [InlineData("none", "follow", "notes")]   // the reader gives no notes
    [InlineData("none", "mix", "fadein(2)")]
    public void Notes_or_a_fade_play_the_take_with_a_reason(string preset, string name = "", string value = "")
    {
        BlockNode block = name.Length > 0 ? Block(("preset", preset), (name, value)) : Block(("preset", preset));
        StreamTiming timing = new(1, Frames, Rate, Rate, 4, 4, true, true);
        Assert.Null(StreamingEffects.Create("ringmod", n => Text(block, n), Rate, 2, timing: timing));
        Assert.Contains("plays from its take", StreamingEffects.TakeReason("ringmod", n => Text(block, n)), StringComparison.Ordinal);
    }
}
