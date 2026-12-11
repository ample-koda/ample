using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The sfz section of a sampler takes a pack: path, found by the one pack resolver; nothing else decides where the file is.</summary>
public sealed class SamplerSfzPackTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    private static async Task<short[]> Render(string root, string sfzFile)
    {
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nsampler lead {\n  sfz { file " + sfzFile + " }\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
        object[] notes = [new { bar = 1, beat = 0, beats = 2, pitch = 60, velocity = 100 }];
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
        return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
    }

    private static string Project()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-sfz-pack-" + Guid.NewGuid().ToString("N"));
        string pack = Path.Combine(root, "audio-packs", "free", "tiny", "set");
        Directory.CreateDirectory(pack);
        short[] sound = [.. Enumerable.Range(0, Bar).Select(i => (short)(((i * 37 % 4000) - 2000) * 2))];
        File.WriteAllBytes(Path.Combine(pack, "a.wav"), Wav.Encode(sound, Rate));
        File.WriteAllText(Path.Combine(pack, "set.sfz"), "<region> sample=a.wav key=60\n");
        return root;
    }

    [Fact]
    public async Task A_pack_path_plays_the_sfz_file_of_an_installed_pack()
    {
        string root = Project();
        try
        {
            Assert.Contains(await Render(root, "pack:free/tiny/set/set.sfz"), x => x != 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("pack:../secret.sfz")]
    [InlineData("pack:free/../../secret.sfz")]
    [InlineData("pack:/etc/passwd")]
    [InlineData("pack:C:/secret.sfz")]
    [InlineData("pack:free/not-installed/x.sfz")]
    public async Task A_pack_path_that_leaves_the_pack_or_names_no_pack_is_refused(string path)
    {
        string root = Project();
        try
        {
            AmpleException error = await Assert.ThrowsAnyAsync<AmpleException>(() => Render(root, path));
            Assert.Contains("AMP53", error.DiagnosticCode, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("../secret.sfz")]
    [InlineData("/etc/passwd")]
    public async Task A_project_path_that_leaves_the_project_is_still_refused(string path)
    {
        string root = Project();
        try
        {
            await Assert.ThrowsAnyAsync<AmpleException>(() => Render(root, path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
