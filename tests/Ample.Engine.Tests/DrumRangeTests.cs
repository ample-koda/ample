using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A range build of a drums block (the Studio preview of some bars) gives the same samples as the same bars of the full build: where a long grid is,
/// the song of patterns, the noise of a hat, the humanize, the tail of a hit from the bar before and a hit of the next bar that starts early.
/// </summary>
public sealed class DrumRangeTests : IDisposable
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-drum-range-" + Guid.NewGuid().ToString("N"));

    public DrumRangeTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
        File.WriteAllBytes(Path.Combine(root, "samples", "kit", "kick.wav"), Wav.Encode(Tone(Rate / 2, 7, 11), Rate));
        File.WriteAllBytes(Path.Combine(root, "samples", "kit", "hat.wav"), Wav.Encode(Tone(Rate / 4, 53, 5), Rate));
    }

    public void Dispose() => Directory.Delete(root, true);

    private static short[] Tone(int length, int step, int amp) => [.. Enumerable.Range(0, length).Select(i => (short)(((i * step % 2000) - 1000) * amp * (length - i) / length))];

    private async Task<short[]> Render(string pattern, int firstBar, int bars, params (string Name, string Value)[] more)
    {
        BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
        block.Parameters.Add(new Parameter("pattern", pattern, 1));
        foreach ((string name, string value) in more) block.Parameters.Add(new Parameter(name, value, 1));
        HashSet<int> active = [.. Enumerable.Range(1, 8)];   // the block plays in all eight bars of the song
        RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, Bar, firstBar, bars, active, new Dictionary<string, byte[]>(), 7, root);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.First(o => o.Role == "audio").Data).Samples;
    }

    private async Task AssertSameAsFull(string pattern, int firstBar, int bars, params (string Name, string Value)[] more)
    {
        short[] full = await Render(pattern, 1, 8, more);
        short[] part = await Render(pattern, firstBar, bars, more);
        Assert.Equal(full.Skip((firstBar - 1) * Bar).Take(bars * Bar), part);
    }

    [Theory]
    [InlineData("kick:x.x.x.x.x.x.x.x.x?50%........")]    // a grid of two bars with a chance
    [InlineData("kick:x.x.x.x.x.x.x.x.x.........")]      // the same without the chance
    [InlineData("kick:xxxxxxxx")]                         // a hit struck at the end of a bar rings on into the next one
    [InlineData("hat:x.x.x.x.x.x.x.x.")]                  // noise
    [InlineData("hat:x?50%x?50%x?50%x?50%x?50%x?50%x?50%x?50% snare:....x.......")]
    public async Task The_built_in_drums_of_a_range_are_the_bars_of_the_full_build(string pattern)
    {
        await AssertSameAsFull(pattern, 3, 2);
        await AssertSameAsFull(pattern, 5, 4, ("humanize", "60"));
    }

    [Fact]
    public async Task The_song_of_patterns_counts_from_the_first_bar_of_the_song_in_a_range()
    {
        await AssertSameAsFull("beat-A", 4, 2, ("song", "beat-A beat-B"));
    }

    [Theory]
    [InlineData("kick:x.x.x.x.x.x.x.x.x?50%........ hat:x?50%x.x.")]
    [InlineData("kick:x.x.x.x.x.x.x.x.x.........")]
    [InlineData("kick:xxxxxxxx")]
    public async Task The_kit_drums_of_a_range_are_the_bars_of_the_full_build(string pattern)
    {
        await AssertSameAsFull(pattern, 3, 2, ("kit", "samples/kit"));
        await AssertSameAsFull(pattern, 4, 3, ("kit", "samples/kit"), ("humanize", "70"));
    }
}
