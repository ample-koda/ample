using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The built-in kits of the drums block: every kit plays, a block without kit is ample-circuit, pack:big-rusty is the installed pack folder.</summary>
[Collection("PackFolders")]
public sealed class DrumKitsTests : IDisposable
{
    private const int Rate = 44100;
    private const int SamplesPerBar = Rate * 2;
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-drum-kits-" + Guid.NewGuid().ToString("N"));
    private readonly string? packs = Environment.GetEnvironmentVariable("AMPLE_PACKS");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PACKS", packs);
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private async Task<short[]> Render(string pattern, params (string Name, string Value)[] more)
    {
        Directory.CreateDirectory(root);
        BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
        block.Parameters.Add(new Parameter("pattern", pattern, 1));
        foreach ((string name, string value) in more) block.Parameters.Add(new Parameter(name, value, 1));
        RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, SamplesPerBar, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, root, null, null);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.First(o => o.Role == "audio").Data).Samples;
    }

    [Fact]
    public async Task No_kit_is_ample_circuit_and_the_legacy_name_is_the_old_sound()
    {
        const string grid = "kick:x...x... snare:....x... hat:x.x.x.x.";
        short[] none = await Render(grid), circuit = await Render(grid, ("kit", "ample-circuit")), legacy = await Render(grid, ("kit", "ample-legacy-v0.1.32"));
        Assert.Equal(none, circuit);
        Assert.NotEqual(none, legacy);
        Assert.Equal(legacy, await Render(grid, ("kit", "builtin")));
    }

    [Theory]
    [InlineData("808")]
    [InlineData("909")]
    [InlineData("chip")]
    public async Task Every_kit_plays_every_voice_and_differs_from_the_others(string kit)
    {
        string[] voices = ["kick", "snare", "clap", "rim", "hat", "open", "tom", "lowtom", "hightom", "crash", "ride", "pedal"];
        foreach (string voice in voices) Assert.Contains(await Render(voice + ":x...............", ("kit", kit)), s => s != 0);
        Assert.NotEqual(await Render("kick:x...", ("kit", kit)), await Render("kick:x...", ("kit", "ample-circuit")));
    }

    [Fact]
    public async Task A_voice_name_the_kit_does_not_have_plays_as_the_voice_it_means()
    {
        Assert.Equal(await Render("hat:x...............", ("kit", "909")), await Render("pedal:x...............", ("kit", "909")));
        Assert.Equal(await Render("open:x...............", ("kit", "909")), await Render("oh:x...............", ("kit", "909")));
    }

    [Fact]
    public async Task The_Big_Rusty_kit_is_the_installed_pack_folder_with_its_gain_applied_at_render_time()
    {
        string packFolder = Path.Combine(root, "packs");
        string kit = Path.Combine(packFolder, "free", "big-rusty-drums", "kit");
        Directory.CreateDirectory(kit);
        short[] tone = [.. Enumerable.Range(0, Rate / 4).Select(i => (short)(((i * 7 % 2000) - 1000) * (Rate / 4 - i) / (Rate / 4)))];
        File.WriteAllBytes(Path.Combine(kit, "kick.wav"), Wav.Encode(tone, Rate));
        Environment.SetEnvironmentVariable("AMPLE_PACKS", packFolder);
        string plainFolder = Path.Combine(root, "samples", "rusty");
        Directory.CreateDirectory(plainFolder);
        File.Copy(Path.Combine(kit, "kick.wav"), Path.Combine(plainFolder, "kick.wav"));
        double raw = (await Render("kick:x...............", ("kit", "samples/rusty"))).Max(s => (int)s);
        double played = (await Render("kick:x...............", ("kit", "pack:big-rusty"))).Max(s => (int)s);
        Assert.InRange(played / raw, 4.2, 4.7);   // 13 dB, applied when it plays: the pack files and an old install need nothing
        File.WriteAllText(Path.Combine(kit, "set.json"), "{ \"gain\": 6 }");
        double named = (await Render("kick:x...............", ("kit", "pack:big-rusty"))).Max(s => (int)s);
        Assert.InRange(named / raw, 1.9, 2.1);   // a gain named in the set.json of the pack wins
    }

    [Fact]
    public async Task A_built_in_kit_can_be_the_fallback_or_the_source_of_one_voice_of_a_sample_kit()
    {
        string kit = Path.Combine(root, "samples", "kit");
        Directory.CreateDirectory(kit);
        short[] tone = [.. Enumerable.Range(0, Rate / 4).Select(i => (short)(((i * 7 % 2000) - 1000) * (Rate / 4 - i) / (Rate / 4)))];
        File.WriteAllBytes(Path.Combine(kit, "kick.wav"), Wav.Encode(tone, Rate));
        short[] without = await Render("kick:x...x... snare:....x...", ("kit", "samples/kit"), ("map", "snare:808/snare"));
        short[] fallback = await Render("kick:x...x... snare:....x...", ("kit", "samples/kit"), ("fallback", "909"));
        short[] direct = await Render("snare:....x...", ("kit", "808"));
        Assert.Contains(without, s => s != 0);
        Assert.NotEqual(without, fallback);   // the 808 snare and the 909 snare
        Assert.Contains(fallback.Skip(Rate / 2 * 2), s => s != 0);
        Assert.Contains(direct, s => s != 0);
    }
}
