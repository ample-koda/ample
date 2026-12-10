using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A pattern lane named after a file of the kit that is no known drum name (c0.wav, lane c0:x...) plays that file; a lane the kit lacks is a diagnostic, not a crash.</summary>
public sealed class DrumUnknownLaneTests : IDisposable
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-drum-lane-" + Guid.NewGuid().ToString("N"));

    public DrumUnknownLaneTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
        short[] tone = [.. Enumerable.Range(0, Rate / 2).Select(i => (short)(((i * 7 % 2000) - 1000) * 11 * (Rate / 2 - i) / (Rate / 2)))];
        File.WriteAllBytes(Path.Combine(root, "samples", "kit", "kick.wav"), Wav.Encode(tone, Rate));
        File.WriteAllBytes(Path.Combine(root, "samples", "kit", "c0.wav"), Wav.Encode(tone, Rate));
    }

    public void Dispose() => Directory.Delete(root, true);

    private async Task<short[]> Render(string pattern)
    {
        BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
        block.Parameters.Add(new Parameter("kit", "samples/kit", 1));
        block.Parameters.Add(new Parameter("pattern", pattern, 1));
        RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, root);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.First(o => o.Role == "audio").Data).Samples;
    }

    [Fact]
    public async Task A_lane_named_after_a_kit_file_plays_that_file()
    {
        Assert.Contains(await Render("c0:x..............."), s => s != 0);
    }

    [Fact]
    public async Task A_lane_the_kit_does_not_have_is_an_error_that_names_the_lane_and_the_voices()
    {
        AmpleException ex = await Assert.ThrowsAsync<AmpleException>(() => Render("zz9:x..............."));
        Assert.Contains("zz9", ex.Message);
        Assert.Contains("kick", ex.Message);
    }
}
