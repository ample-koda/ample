using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The width 2.0: the side signal beyond 200 %, with exact values.</summary>
public sealed class WidthTwoTests
{
    private const int Rate = 8000;

    private static string Song(string body) =>
        "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nwidth w {\n" + body + "}\n\nmaster out {\n  from w.audio -> audio\n}\n";

    private static AmpleDocument Parse(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(Song(body), EngineRig.Spec);
    }

    private static async Task<StereoBuffer> Render(string body)
    {
        short[] left = [3000, -3000, 0, 20000], right = [1000, -1000, 0, -20000];
        RenderRequest request = new(Parse(body).Blocks.Single(b => b.Name == "w"), EngineRig.Spec.Templates["width"], Rate, 4, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "width").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    [Fact]
    public async Task The_side_is_scaled_and_the_middle_stays()
    {
        StereoBuffer wide = await Render("  image { width 400 }\n");
        Assert.Equal(new short[] { 6000, -6000, 0, short.MaxValue }, wide.Left);
        Assert.Equal(new short[] { -2000, 2000, 0, short.MinValue }, wide.Right);
        StereoBuffer same = await Render("  image { width 100 % }\n");
        Assert.Equal(new short[] { 3000, -3000, 0, 20000 }, same.Left);
        await Assert.ThrowsAsync<AmpleException>(() => Render("  image { width 2000 }\n"));
    }

    [Fact]
    public async Task The_middle_and_side_levels_scale_each_part()
    {
        StereoBuffer half = await Render("  image { mid 50 }\n");
        Assert.Equal(new short[] { 2000, -2000, 0, 20000 }, half.Left);
        Assert.Equal(new short[] { 0, 0, 0, -20000 }, half.Right);
        StereoBuffer mono = await Render("  image { side 0 }\n");
        Assert.Equal(new short[] { 2000, -2000, 0, 0 }, mono.Left);
        Assert.Equal(mono.Left, mono.Right);
        StereoBuffer twice = await Render("  image { width 200  side 50 }\n");
        Assert.Equal(new short[] { 3000, -3000, 0, 20000 }, twice.Left);
    }

    [Fact]
    public async Task Mono_below_takes_the_side_out_of_the_lows()
    {
        // the first frame: two one-poles of the side (1000) at 1000 Hz and 8 kHz leave 703.996 of it
        StereoBuffer cut = await Render("  image { mono-below 1000 Hz }\n");
        Assert.Equal(2704, cut.Left[0]);
        Assert.Equal(1296, cut.Right[0]);
        StereoBuffer off = await Render("  image { mono-below 0 Hz }\n");
        Assert.Equal(3000, off.Left[0]);
        await Assert.ThrowsAsync<AmpleException>(() => Render("  image { mono-below 5000 Hz }\n"));
    }

    [Fact]
    public void The_language_names_the_old_option()
    {
        Assert.DoesNotContain(Parse("  image { width 400 }\n").Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(Parse("  width 150\n  image { width 400 }\n").Diagnostics, d => d.Code == "AMP2106");
        Assert.DoesNotContain(Parse("  width 150\n").Diagnostics, d => d.Severity == Severity.Error);
    }
}
