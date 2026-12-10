using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The build side of the ignored-option rule (owner decision, 2026-12-10): an option that the checker now reports as a warning
/// must not change the render. Each case renders the block with the ignored line and without it, and the hashes must be equal.
/// </summary>
public sealed class IgnoredOptionBuildTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    private static readonly short[] Sample = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static object Note(double beats, int velocity = 127) => new { bar = 1, beat = 0, beats, pitch = 60, velocity };

    // a sampler 2.0 song (composition ample 2) with one file; body is the block's lines
    private static async Task<string> SamplerHash(string body, object[]? choke = null)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-ignored-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(Sample, Rate));
            string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\n"
                + "sampler lead {\n  from m.notes -> notes\n  file hit.wav\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
            BlockNode block = Parse(text).Blocks.Single(b => b.Name == "lead");
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal)
            {
                ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = new[] { Note(1) } }),
            };
            if (choke is not null) inputs["choke"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = choke });
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Hash((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_flat_release_next_to_sections_renders_as_if_it_were_not_written()
    {
        string sections = "  play { }\n  amp { release 5 ms }\n";
        Assert.Equal(await SamplerHash(sections), await SamplerHash("  release 30 ms\n" + sections));
    }

    [Fact]
    public async Task A_play_section_beside_zones_renders_as_if_it_were_not_written()
    {
        string zones = "  zone 1 { file hit.wav }\n";
        Assert.Equal(await SamplerHash(zones), await SamplerHash("  play { reverse on  start 10 ms }\n" + zones));
    }

    [Fact]
    public async Task A_choke_link_on_a_sampler_without_sections_renders_as_if_it_were_not_written()
    {
        object[] cut = [new { bar = 1, beat = 0.5, beats = 0.5, pitch = 42, velocity = 100 }];
        Assert.Equal(await SamplerHash(""), await SamplerHash("", cut));
    }

    private static async Task<string> FilterHash(string body, string head = "filter f")
    {
        short[] left = [3000, -3000, 0, 20000, 9000, -9000, 500, 0], right = [1000, -1000, 0, -20000, 4000, -4000, 0, 0];
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\n" + head + " {\n" + body + "}\n\nmaster out {\n  from f.audio -> audio\n}\n";
        BlockNode block = Parse(text).Blocks.Single(b => b.Name == "f");
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, left.Length, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "filter");
        return Hash((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data);
    }

    [Fact]
    public async Task A_2_0_word_in_a_filter_without_a_model_renders_as_if_it_were_not_written()
    {
        string plain = "  type lowpass\n  cutoff 1000 Hz\n";
        Assert.Equal(await FilterHash(plain), await FilterHash(plain + "  drive 20 %\n"));
    }

    [Fact]
    public async Task A_model_in_a_block_pinned_to_1_x_renders_as_if_it_were_not_written()
    {
        string plain = "  type lowpass\n  cutoff 1000 Hz\n";
        const string pinned = "filter f pinned@1.1";
        Assert.Equal(await FilterHash(plain, pinned), await FilterHash("  model clean\n" + plain, pinned));
    }

    private static async Task<StereoBuffer> WidthRender(string body)
    {
        short[] left = [3000, -3000, 0, 20000], right = [1000, -1000, 0, -20000];
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nwidth w {\n" + body + "}\n\nmaster out {\n  from w.audio -> audio\n}\n";
        RenderRequest request = new(Parse(text).Blocks.Single(b => b.Name == "w"), EngineRig.Spec.Templates["width"], Rate, 4, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = StereoWav.Encode(new StereoBuffer(left, right), Rate) }, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(r => r.BlockType == "width").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return StereoWav.Decode(audio).Buffer;
    }

    [Fact]
    public async Task A_flat_width_beside_an_image_section_renders_as_if_it_were_not_written()
    {
        StereoBuffer without = await WidthRender("  image { width 400 }\n");
        StereoBuffer with = await WidthRender("  width 150\n  image { width 400 }\n");
        Assert.Equal(without.Left, with.Left);
        Assert.Equal(without.Right, with.Right);
    }

    private const string Nectar = "  nectar { wet 0.25 }\n";

    private static async Task<string> ReverbHash(string body)
    {
        short[] impulse = new short[Rate];
        impulse[0] = 10000;
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";
        BlockNode block = Parse(text).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(impulse, Rate) }, 1, Path.GetTempPath());
        return Hash((await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data);
    }

    [Fact]
    public async Task A_flat_mix_beside_the_nectar_model_renders_as_if_it_were_not_written()
    {
        string model = "  room { model nectar }\n" + Nectar;
        Assert.Equal(await ReverbHash(model), await ReverbHash("  mix 30 %\n" + model));
    }

    [Fact]
    public async Task A_nectar_section_without_the_nectar_model_renders_as_if_it_were_not_written()
    {
        string room = "  room { time 1 s }\n";
        Assert.Equal(await ReverbHash(room), await ReverbHash(Nectar + room));
    }
}
