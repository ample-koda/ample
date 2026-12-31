using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>What a denoise needs of its take is made while it is measured, not when its twin is made: that happens on the window.</summary>
public sealed class DenoiseMeasureTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-denoise-measure-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [InlineData(4, "", true, true)]
    [InlineData(4, "  math ample-legacy-v0.2.2\n", true, false)]
    [InlineData(2, "  math ample-legacy-v0.2.2\n", false, false)]   // 16-bit takes
    public async Task After_the_measuring_the_floor_of_a_denoise_is_there(int ample, string math, bool floats, bool exact)
    {
        string song = "composition \"d\" { ample " + ample + "  tempo 120  master-seed 7 }\n\nmidi-clip phrase {\n  melody C4:1/4 E4:1/4\n  bars 1\n}\n\n"
            + "synth source {\n  wave triangle\n  from phrase.notes -> notes\n}\n\ndenoise cleanup {\n" + math + "  from source.audio -> audio\n}\n\n"
            + "master out {\n  tail off\n  from cleanup.audio -> audio\n}\n";
        using StudioSession session = await StudioSession.OpenAsync(folder, global::Ample.Testing.RepoRoot.Folder);
        string path = Path.Combine(folder, "denoise.amplet");
        await File.WriteAllTextAsync(path, song);
        AmpleDocument parsed = session.Parse(song);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "cleanup")!;
        Dictionary<string, Ample.Audio.Streaming.NormalizeAnalysis> found = (await FuseChainHost.AnalysesAsync(session, path, song, parsed, plan))!;
        Assert.True(found["cleanup"].Denoise!.IsLearnt(floats, exact), "the twin would learn it on the window");
    }
}
