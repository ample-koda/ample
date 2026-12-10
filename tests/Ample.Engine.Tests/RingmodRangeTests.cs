using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A range build of a ring mod (a preview of bar 2) gives the same samples as those bars of the full build (review of NT8): the carrier runs on the song clock.</summary>
public sealed class RingmodRangeTests
{
    private const int Rate = 16000;

    private static async Task<short[]> Render(Dictionary<string, string> parameters, short[] input, int firstBar, int bars, string? notes = null)
    {
        BlockNode block = new() { Type = "ringmod", Name = "rm" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(input, Rate) };
        if (notes is not null) inputs["notes"] = Encoding.UTF8.GetBytes(notes);
        HashSet<int> active = [.. Enumerable.Range(1, 4)];
        RenderRequest request = new(block, EngineRig.Spec.Templates["ringmod"], Rate, Rate, firstBar, bars, active, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "ringmod").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    private static short[] Signal(int frames) => [.. Enumerable.Range(0, frames).Select(i => (short)(8000 + (i % 97 * 30)))];

    private const string FollowNotes =
        "{\"notes\":[{\"bar\":1,\"beat\":0.5,\"beats\":5,\"pitch\":57},{\"bar\":2,\"beat\":2,\"beats\":1,\"pitch\":64},"
        + "{\"bar\":3,\"beat\":0,\"beats\":2,\"pitch\":60}]}";

    public static TheoryData<string, string, string> Cases => new()
    {
        { "wobble", "frequency=100.3 Hz;wobble_rate=0.7 Hz;wobble_depth=50 %", string.Empty },
        { "curve", "frequency=auto(1:100, 3:900)", string.Empty },
        { "follow notes", "frequency=100.3 Hz;follow=notes", FollowNotes },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_range_build_gives_the_samples_of_the_full_build(string what, string settings, string notes)
    {
        Dictionary<string, string> parameters = settings.Split(';').Select(s => s.Split('=')).ToDictionary(p => p[0], p => p[1]);
        short[] input = Signal(3 * Rate);
        short[] full = await Render(parameters, input, 1, 3, notes.Length > 0 ? notes : null);
        short[] range = await Render(parameters, input[(2 * Rate)..], 3, 1, notes.Length > 0 ? notes : null);
        Assert.True(full[(2 * Rate)..].SequenceEqual(range), $"{what}: the range build of bar 3 differs from the full build");
    }
}
