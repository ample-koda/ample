using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>#2553: a block that throws while it is planned (before its render) fails alone; the build still returns a report.</summary>
[Trait("Category", "Engine")]
public sealed class PlanStageFailureTests
{
    private const string Song = "composition \"plan\" { ample 2  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "gm play at 1 for 2 {\n  file \"big.sf2\"\n  from chords.notes -> notes\n}\n"
        + "bass bass at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "master master {\n  from play.audio -> audio\n}\n";

    [Fact]
    public async Task A_soundfont_over_the_size_limit_fails_its_block_and_the_others_still_build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        // a sparse file: over the 512 MiB limit of the plan stage without writing it
        using (FileStream big = File.Create(Path.Combine(rig.ProjectRoot, "big.sf2")))
        {
            big.SetLength((512L * 1024 * 1024) + 1);
        }

        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song));

        Dictionary<string, BlockResult> blocks = report.Blocks.ToDictionary(b => b.Block, StringComparer.Ordinal);
        Assert.Equal("failed", blocks["play"].Status);
        Assert.StartsWith("AMP5311: ", blocks["play"].Message!, StringComparison.Ordinal);
        Assert.Contains("512 MiB", blocks["play"].Message!, StringComparison.Ordinal);
        Assert.Equal("rendered", blocks["chords"].Status);
        Assert.Equal("rendered", blocks["bass"].Status);
        Assert.Equal("failed", blocks["master"].Status);
        Assert.Contains("'play'", blocks["master"].Message!, StringComparison.Ordinal);
    }
}

/// <summary>#2553: a midi block without the General MIDI pack fails alone (AMP5311); the build still returns a report.</summary>
[Trait("Category", "Engine")]
[Collection("PackFolders")]
public sealed class PlanStageMissingPackTests : IDisposable
{
    private const string Song = "composition \"plan\" { ample 2  tempo 120  master-seed 7 }\n"
        + "midi source {\n  file \"one.mid\"\n}\n"
        + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
        + "bass bass at 1 for 2 {\n  from chords.notes -> notes\n}\n"
        + "master master {\n  from source.audio -> audio\n}\n";

    private readonly string? home = Environment.GetEnvironmentVariable("AMPLE_HOME");
    private readonly string? packs = Environment.GetEnvironmentVariable("AMPLE_PACKS");
    private readonly string empty = Directory.CreateTempSubdirectory("ample-no-packs-").FullName;

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", home);
        Environment.SetEnvironmentVariable("AMPLE_PACKS", packs);
        Directory.Delete(empty, recursive: true);
    }

    [Fact]
    public async Task A_midi_block_without_the_general_midi_pack_fails_alone_and_the_others_still_build()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", empty);
        Environment.SetEnvironmentVariable("AMPLE_PACKS", empty);
        using EngineRig rig = await EngineRig.CreateAsync();
        byte[] body = [0, 0x90, 60, 96, 96, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "one.mid"),
            [0x4d, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, 0x4d, 0x54, 0x72, 0x6b, 0, 0, 0, (byte)body.Length, .. body]);

        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song));

        Dictionary<string, BlockResult> blocks = report.Blocks.ToDictionary(b => b.Block, StringComparer.Ordinal);
        Assert.Equal("failed", blocks["source"].Status);
        Assert.StartsWith("AMP5311: The General MIDI soundfont pack is not installed", blocks["source"].Message!, StringComparison.Ordinal);
        Assert.Equal("rendered", blocks["chords"].Status);
        Assert.Equal("rendered", blocks["bass"].Status);
        Assert.Equal("failed", blocks["master"].Status);
        Assert.Contains("'source'", blocks["master"].Message!, StringComparison.Ordinal);
    }
}
