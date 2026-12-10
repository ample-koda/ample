using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The native builds read the control store of the project (plan/native-studio-gaps.md I8): a seed set in the Studio changes what is built, as on the web.</summary>
public sealed class ControlBuildTests
{
    private const string Song = "composition \"c\" { ample 1  tempo 120  master-seed 7 }\n\ndrums d at 1 for 1 {\n  pattern kick:x.x.x.x.x.x.x.x. hat:xxxxxxxxxxxxxxxx\n"
        + "  humanize 80\n}\n\nmaster out {\n  from d.audio -> audio\n}\n";

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public async Task A_seed_set_in_the_control_store_changes_the_native_build_of_the_block()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-control-" + Path.GetRandomFileName());
        string project = Path.Combine(folder, "project");
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
            File.WriteAllText(session.FirstSong, Song);
            (WaveSource? before, string message) = await session.BuildBlockAsync(session.FirstSong, Song, "d");
            Assert.True(before is not null, message);
            ControlSeeds seeds = new(session.ProjectRoot, session.Spec, 7);
            await seeds.ChangeAsync("d", "seed", "unlock");
            await seeds.ChangeAsync("d", "seed", "set", 123456789);
            Assert.Equal(123456789UL, (await seeds.SeedsAsync("d", ["seed"])).Single().Value);
            (WaveSource? after, string again) = await session.BuildBlockAsync(session.FirstSong, Song, "d");
            Assert.True(after is not null, again);
            Assert.NotEqual(before!.DataId, after!.DataId);   // the humanized hits follow the new seed
            (WaveSource? same, _) = await session.BuildBlockAsync(session.FirstSong, Song, "d");
            Assert.Equal(after.DataId, same!.DataId);   // and the same seed gives the same take again
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
