using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A kit a drums block names that cannot be found plays silence and is reported (AMP1129); it never becomes a built-in sound. Built-in spellings keep their sound.</summary>
[Collection("PackFolders")]
public sealed class MissingKitTests : IDisposable
{
    private const int Rate = 44100;
    private const int SamplesPerBar = Rate * 2;
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-missing-kit-" + Guid.NewGuid().ToString("N"));
    private readonly string? packs = Environment.GetEnvironmentVariable("AMPLE_PACKS");

    public MissingKitTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PACKS", packs);
        Directory.Delete(root, true);
    }

    private static BlockNode Drums(string? kit, string pattern = "kick:x...x...", params (string Name, string Value)[] more)
    {
        BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
        block.Parameters.Add(new Parameter("pattern", pattern, 1));
        if (kit is not null) block.Parameters.Add(new Parameter("kit", kit, 1));
        foreach ((string name, string value) in more) block.Parameters.Add(new Parameter(name, value, 1));
        return block;
    }

    private async Task<(short[] Samples, string Warnings)> Render(string? kit, string pattern = "kick:x...x...", params (string Name, string Value)[] more)
    {
        BlockNode block = Drums(kit, pattern, more);
        RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, SamplesPerBar, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 7, root, null, null);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None);
        string warnings = outputs.FirstOrDefault(o => o.Role == "warnings") is { } w ? System.Text.Encoding.UTF8.GetString(w.Data) : string.Empty;
        return (Wav.Decode(outputs.First(o => o.Role == "audio").Data).Samples, warnings);
    }

    private static IReadOnlyList<Diagnostic> Check(string? projectRoot, string kit) => Parser.Parse(
        $"composition \"x\" {{ ample 1  tempo 100  master-seed 1 }}\n\ndrums d at 1 for 1 {{\n  kit {kit}\n  pattern kick:x...\n}}\n",
        EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(projectRoot, blocks, lines) }).Diagnostics;

    [Theory]
    [InlineData("samples/nope")]
    [InlineData("pack:free/not-installed/kit")]
    [InlineData("nope")]
    public async Task A_kit_that_cannot_be_found_plays_silence_with_a_warning(string kit)
    {
        Environment.SetEnvironmentVariable("AMPLE_PACKS", Path.Combine(root, "no-packs"));
        Directory.CreateDirectory(Path.Combine(root, "samples", "empty"));   // a folder without WAV files is not a kit either
        (short[] samples, string warnings) = await Render(kit);
        Assert.All(samples, s => Assert.Equal(0, s));
        Assert.Contains("AMP1129", warnings, StringComparison.Ordinal);
        Assert.Contains(kit, warnings, StringComparison.Ordinal);
        Diagnostic found = Assert.Single(Check(root, kit), d => d.Code == "AMP1129");
        Assert.Equal(Severity.Warning, found.Severity);
        Assert.Equal(4, found.Line);
    }

    [Fact]
    public async Task A_folder_without_wav_files_is_not_a_kit()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples", "empty"));
        (short[] samples, _) = await Render("samples/empty");
        Assert.All(samples, s => Assert.Equal(0, s));
        Assert.Contains(Check(root, "samples/empty"), d => d.Code == "AMP1129");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ample-circuit")]
    [InlineData("808")]
    [InlineData("909")]
    [InlineData("chip")]
    [InlineData("ample-legacy-v0.1.32")]
    [InlineData("builtin")]
    [InlineData("kit/tape")]
    [Trait("Speed", "Slow")]
    public async Task The_built_in_spellings_keep_their_sound_and_give_no_warning(string? kit)
    {
        (short[] samples, string warnings) = await Render(kit);
        Assert.Contains(samples, s => s != 0);
        Assert.DoesNotContain("AMP1129", warnings, StringComparison.Ordinal);
        if (kit is not null)
        {
            Assert.DoesNotContain(Check(root, kit), d => d.Code == "AMP1129");
            Assert.DoesNotContain(Check(null, kit), d => d.Code == "AMP1129");
        }
    }

    [Fact]
    public void Without_a_project_a_project_folder_is_missing_and_an_installed_pack_is_found()
    {
        string packFolder = Path.Combine(root, "packs"), kit = Path.Combine(packFolder, "free", "big-rusty-drums", "kit");
        Directory.CreateDirectory(kit);
        File.WriteAllBytes(Path.Combine(kit, "kick.wav"), Wav.Encode([.. Enumerable.Range(0, 2000).Select(i => (short)(i % 100))], Rate));
        Environment.SetEnvironmentVariable("AMPLE_PACKS", packFolder);
        Diagnostic none = Assert.Single(Check(null, "samples/kit"), d => d.Code == "AMP1129");
        Assert.Contains("no project", none.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(null, "pack:big-rusty"), d => d.Code == "AMP1129");
        Assert.Equal(DrumKits.RustyFolder, SampleSet.FolderOf(null, null, Drums("pack:big-rusty")));
        Assert.Null(SampleSet.FolderOf(null, null, Drums("samples/kit")));
        Assert.Null(DrumKits.MissingKit(Drums("pack:big-rusty"), null, null));
        Assert.Equal("samples/kit", DrumKits.MissingKit(Drums("samples/kit"), null, null));
    }

    [Fact]
    public void An_uninstalled_pack_without_a_project_is_reported()
    {
        Environment.SetEnvironmentVariable("AMPLE_PACKS", Path.Combine(root, "no-packs"));
        Diagnostic found = Assert.Single(Check(null, "pack:free/not-installed/kit"), d => d.Code == "AMP1129");
        Assert.Contains("not installed", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_folder_named_kit_tape_wins_over_the_old_sound_and_without_it_the_old_sound_plays()
    {
        (short[] old, string oldWarnings) = await Render("kit/tape");
        Assert.Contains(old, s => s != 0);
        Assert.DoesNotContain("AMP1129", oldWarnings, StringComparison.Ordinal);
        Assert.Equal((await Render("builtin")).Samples, old);
        string kit = Path.Combine(root, "kit", "tape");
        Directory.CreateDirectory(kit);
        File.WriteAllBytes(Path.Combine(kit, "kick.wav"), Wav.Encode([.. Enumerable.Range(0, Rate / 4).Select(i => (short)((i * 13 % 3000) - 1500))], Rate));
        (short[] folder, string warnings) = await Render("kit/tape");
        Assert.Contains(folder, s => s != 0);
        Assert.NotEqual(old, folder);   // the folder of the project plays, as it did before kits had names
        Assert.DoesNotContain("AMP1129", warnings, StringComparison.Ordinal);
        Assert.Equal((await Render("builtin")).Samples, old);   // builtin has no slash: never a folder
    }

    private void Kit(string name, params string[] voices)
    {
        string folder = Path.Combine(root, "samples", name);
        Directory.CreateDirectory(folder);
        foreach (string voice in voices) File.WriteAllBytes(Path.Combine(folder, voice + ".wav"), Wav.Encode([.. Enumerable.Range(0, Rate / 8).Select(i => (short)((i * 11 % 4000) - 2000))], Rate));
    }

    [Fact]
    public async Task A_folder_of_map_that_is_not_found_plays_silence_for_that_lane_with_a_warning()
    {
        Kit("kit", "kick", "snare");
        (short[] both, _) = await Render("samples/kit", "kick:x....... snare:....x...");
        (short[] mapped, string warnings) = await Render("samples/kit", "kick:x....... snare:....x...", ("map", "snare:samples/gone/snare"));
        Assert.Contains("AMP1129", warnings, StringComparison.Ordinal);
        Assert.Contains("samples/gone", warnings, StringComparison.Ordinal);
        Assert.Contains(mapped, s => s != 0);   // the kick still plays
        Assert.NotEqual(both, mapped);
        (short[] kickOnly, _) = await Render("samples/kit", "kick:x.......");
        Assert.Equal(kickOnly, mapped);   // the mapped lane adds nothing
        Diagnostic found = Assert.Single(PreflightOf("samples/kit", "snare:samples/gone/snare", null), d => d.Code == "AMP1129");
        Assert.Equal(Severity.Warning, found.Severity);
    }

    [Fact]
    public async Task A_fallback_that_is_not_found_plays_silence_for_the_lanes_the_kit_lacks()
    {
        Kit("kit", "kick");
        (short[] samples, string warnings) = await Render("samples/kit", "kick:x....... snare:....x...", ("fallback", "samples/gone"));
        Assert.Contains("AMP1129", warnings, StringComparison.Ordinal);
        (short[] kickOnly, _) = await Render("samples/kit", "kick:x.......");
        Assert.Equal(kickOnly, samples);
        IReadOnlyList<Diagnostic> found = PreflightOf("samples/kit", null, "samples/gone");
        Assert.Contains(found, d => d.Code == "AMP1129" && d.Severity == Severity.Warning);
        Assert.DoesNotContain(found, d => d.Severity == Severity.Error);   // the lane is silent, the block does not fail
    }

    [Fact]
    public void A_built_in_kit_in_map_or_fallback_is_found()
    {
        Kit("kit", "kick");
        Assert.DoesNotContain(PreflightOf("samples/kit", "snare:808/snare", "909"), d => d.Code == "AMP1129");
    }

    private IReadOnlyList<Diagnostic> PreflightOf(string kit, string? map, string? fallback)
    {
        List<string> song = ["composition \"x\" { ample 1  tempo 100  master-seed 1 }", string.Empty, "drums d at 1 for 1 {", "  kit " + kit, "  pattern kick:x... snare:...."];
        if (map is not null) song.Add("  map " + map);
        if (fallback is not null) song.Add("  fallback " + fallback);
        song.Add("}");
        return Parser.Parse(string.Join('\n', song) + "\n", EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(root, blocks, lines) }).Diagnostics;
    }

    [Fact]
    public async Task A_drum_voice_file_that_is_not_there_plays_silence_and_one_that_is_there_plays()
    {
        (short[] gone, string warnings) = await Render("drums/gone.ampledrum", "kick:x...");
        Assert.All(gone, s => Assert.Equal(0, s));
        Assert.Contains("AMP1129", warnings, StringComparison.Ordinal);
        Assert.Contains(Check(root, "drums/gone.ampledrum"), d => d.Code == "AMP1129");
        Directory.CreateDirectory(Path.Combine(root, "drums"));
        File.WriteAllText(Path.Combine(root, "drums", "mine.ampledrum"), "voice kick { preset 808-kick }");
        (short[] there, string none) = await Render("drums/mine.ampledrum", "kick:x...");
        Assert.Contains(there, s => s != 0);
        Assert.DoesNotContain("AMP1129", none, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(root, "drums/mine.ampledrum"), d => d.Code == "AMP1129");
    }
}
