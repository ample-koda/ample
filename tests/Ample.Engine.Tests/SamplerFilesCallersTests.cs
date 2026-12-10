using Ample.Audio.Engine;
using Ample.Engine.Library;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Every place that lists the files of a block (bundles, the file watch, exports) sees the SFZ of a sampler section, its include and its WAV.</summary>
[Trait("Category", "Bundles")]
public sealed class SamplerFilesCallersTests
{
    private const string Song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nsampler pad at 1 for 1 {\n  sfz { file samples/pad.sfz }\n}\n";

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        short[] tone = new short[2000];
        for (int i = 0; i < tone.Length; i++) tone[i] = (short)(8000 * Math.Sin(i * 0.05));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", "a.wav"), Wav.Encode(tone, 44100));
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "samples", "inc.sfz"), "<group> volume=-6" + Environment.NewLine);
        string region = "<region> sample=a.wav lokey=0 hikey=127 pitch_keycenter=60";
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "samples", "pad.sfz"), "#include \"inc.sfz\"" + Environment.NewLine + region + Environment.NewLine);
        return rig;
    }

    private static AmpleDocument Parse()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(Song);
    }

    [Fact]
    public async Task The_file_watch_stamp_sees_the_sfz_its_include_and_its_wav_only_when_the_spec_is_passed()
    {
        using EngineRig rig = await RigAsync();
        AmpleDocument doc = Parse();
        BlockNode pad = doc.Blocks.Single();
        Assert.Empty(BlockFiles.Of(rig.ProjectRoot, null, doc, pad));
        IReadOnlyList<string> files = BlockFiles.Of(rig.ProjectRoot, null, doc, pad, null, EngineRig.Spec);
        Assert.Equal(["a.wav", "inc.sfz", "pad.sfz"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        string before = BlockFiles.Stamp(files);
        File.AppendAllText(Path.Combine(rig.ProjectRoot, "samples", "inc.sfz"), "# changed" + Environment.NewLine);
        Assert.NotEqual(before, BlockFiles.Stamp(BlockFiles.Of(rig.ProjectRoot, null, doc, pad, null, EngineRig.Spec)));
    }

    [Fact]
    public async Task A_bundle_carries_the_sfz_its_include_and_its_wav()
    {
        using EngineRig rig = await RigAsync();
        AmpleDocument doc = Parse();
        string home = Directory.CreateTempSubdirectory("ample-bundles-").FullName;
        BundleInfo info = Bundles.Save(home, rig.ProjectRoot, null, doc, EngineRig.Spec, ["pad"], "Pad", "an sfz", _ => 0UL, _ => null, "2026-12-06T10:00:00Z");
        Assert.Equal(["samples/a.wav", "samples/inc.sfz", "samples/pad.sfz"], info.Files.Select(f => f.Path).Order(StringComparer.Ordinal));
    }
}
