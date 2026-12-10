using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The physical block (STK) through its renderer, as a song gives it its options.</summary>
public sealed class PhysicalBlockTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    private const string Notes = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":100},"
        + "{\"bar\":1,\"pitch\":64,\"beat\":1,\"beats\":2,\"velocity\":80},{\"bar\":2,\"pitch\":67,\"beat\":0,\"beats\":1,\"velocity\":120}]}";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static async Task<StereoBuffer> Physical(string lines)
    {
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nphysical b {\n" + lines + "}\n";
        BlockNode block = Parse(song).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates[PhysicalRenderer.Type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(Notes) }, 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == PhysicalRenderer.Type).RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(outputs.Single(o => o.Role == "audio").Data).Buffer;
    }

    [Theory]
    [InlineData("clarinet")]
    [InlineData("stifkarp")]
    [InlineData("shakers")]
    public async Task Every_default_written_out_gives_the_same_bytes_as_none(string model)
    {
        string all = string.Concat(EngineRig.Spec.Templates[PhysicalRenderer.Type].Parameters
            .Where(p => p.Key != "model").Select(p => $"  {p.Key} {p.Value}\n"));
        StereoBuffer bare = await Physical($"  model {model}\n"), written = await Physical($"  model {model}\n" + all);
        Assert.Equal(bare.Left, written.Left);
        Assert.Equal(bare.Left, bare.Right);
        Assert.Contains(bare.Left, v => v != 0);
    }

    [Fact]
    public async Task The_gain_and_the_off_switch_are_read()
    {
        StereoBuffer zero = await Physical("  model stifkarp\n"), up = await Physical("  model stifkarp\n  gain -6 dB\n"), off = await Physical("  enabled off\n");
        // -6 dB: +6 dB would clip the loudest sample at full scale
        int loud = Array.IndexOf(zero.Left, zero.Left.MaxBy(Math.Abs));
        Assert.Equal(zero.Left[loud] * Math.Pow(10, -6 / 20.0), up.Left[loud], 1.0);
        Assert.All(off.Left, v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task A_pressure_curve_of_zero_keeps_the_clarinet_silent()
    {
        StereoBuffer b = await Physical("  model clarinet\n  pressure auto(1:0, 3:0)\n");
        Assert.All(b.Left, v => Assert.Equal(0, v));
    }
}
