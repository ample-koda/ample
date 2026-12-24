using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The built-in cat (miauw): it meows the notes, gives the same bytes again, and reads the names of the plugin it came from.</summary>
public sealed class MiauwTests : IDisposable
{
    private const int Rate = 22050;
    private const int Bar = Rate * 2;   // 120 BPM
    private const string Melody = """
        {"notes":[{"bar":1,"beat":0,"beats":1,"pitch":72,"velocity":100},{"bar":1,"beat":1,"beats":1,"pitch":69,"velocity":100},
        {"bar":1,"beat":2,"beats":2,"pitch":72,"velocity":110}]}
        """;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-miauw-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private async Task<byte[]> RenderAsync(Dictionary<string, string> parameters, string notes = Melody)
    {
        BlockNode block = new() { Type = "miauw", Name = "cat" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = new() { ["notes"] = System.Text.Encoding.UTF8.GetBytes(notes) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["miauw"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, folder);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "miauw").RenderAsync(request, CancellationToken.None);
        return Assert.Single(outputs).Data;
    }

    private static double Peak(byte[] wav)
    {
        short max = 0;
        for (int i = 44; i + 1 < wav.Length; i += 2) max = Math.Max(max, (short)Math.Min(short.MaxValue, Math.Abs((int)BitConverter.ToInt16(wav, i))));
        return max / 32767.0;
    }

    [Fact]
    public async Task The_cat_meows_the_notes_and_gives_the_same_bytes_again()
    {
        byte[] first = await RenderAsync([]);
        Assert.InRange(Peak(first), 0.05, 1.0);
        Assert.Equal(first, await RenderAsync([]));
        Assert.Equal(0, Peak(await RenderAsync([], """{"notes":[]}""")));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Names_are_the_numbers_of_the_plugin_and_off_is_silence()
    {
        Assert.Equal(await RenderAsync(new() { ["voice"] = "1" }), await RenderAsync(new() { ["voice"] = "Milo" }));
        Assert.Equal(await RenderAsync(new() { ["say"] = "4" }), await RenderAsync(new() { ["say"] = "bruno" }));
        Assert.Equal(await RenderAsync(new() { ["poly"] = "0" }), await RenderAsync(new() { ["poly"] = "off" }));
        Assert.Equal(await RenderAsync(new() { ["voice"] = "2" }), await RenderAsync(new() { ["voice"] = "Luna" }));
        Assert.Equal(await RenderAsync(new() { ["voice"] = "milo" }), await RenderAsync(new() { ["voice"] = "Milo" }));
        Assert.Equal(await RenderAsync(new() { ["say"] = "0" }), await RenderAsync(new() { ["say"] = "nothing" }));
        Assert.Equal(await RenderAsync(new() { ["say"] = "2" }), await RenderAsync(new() { ["say"] = "Milo" }));
        Assert.NotEqual(await RenderAsync(new() { ["voice"] = "Milo" }), await RenderAsync(new() { ["voice"] = "Luna" }));
        Assert.NotEqual(await RenderAsync([]), await RenderAsync(new() { ["say"] = "Molly" }));
        Assert.Equal(0, Peak(await RenderAsync(new() { ["enabled"] = "off" })));
    }

    [Fact]
    public void The_template_has_every_parameter_the_cat_reads()
    {
        HashSet<string> names = [.. EngineRig.Spec.Templates["miauw"].Parameters.Keys];
        Assert.Subset(names, Miauw.Parameters.ToHashSet());
    }
}
