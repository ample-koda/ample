using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>A song folder copied into a project without its own .ample/project.json: the build names the project folder it took and the song's folder.</summary>
public sealed class ProjectFileBuildTests
{
    [Fact]
    public async Task A_build_of_a_copied_folder_without_project_json_says_where_the_file_is_and_which_folder_is_the_project()
    {
        string root = Directory.CreateTempSubdirectory("ample-amp5350-build-").FullName;
        string copy = Path.Combine(root, "copied-song");
        try
        {
            using OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "engine");
            Directory.CreateDirectory(Path.Combine(copy, "samples"));
            await File.WriteAllBytesAsync(Path.Combine(copy, "samples", "loop.wav"), Wav.Encode(new short[4410], 44100));
            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            const string Song = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\n\nimport-audio loop at 1 for 1 {\n  file samples/loop.wav\n}\n\n"
                + "master out {\n  from loop.audio -> audio\n}\n";

            BuildReport report = await new BuildEngine(bank, EngineRig.Spec, project.Manifest.Id, root) { ShowProjectPaths = true }
                .BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: null) { SongFolder = copy });
            string message = Assert.Single(report.Blocks, b => b.Block == "loop").Message ?? string.Empty;
            Assert.Contains($"is not in the project folder {root}.", message, StringComparison.Ordinal);
            Assert.Contains($"It is in the song's folder {copy}, which has no .ample/project.json", message, StringComparison.Ordinal);

            // an engine without the switch (Lite, a server others reach) names no folder
            BuildReport hidden = await new BuildEngine(bank, EngineRig.Spec, project.Manifest.Id, root)
                .BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: null) { SongFolder = copy });
            string short_ = Assert.Single(hidden.Blocks, b => b.Block == "loop").Message ?? string.Empty;
            Assert.EndsWith("is not in the project.", short_, StringComparison.Ordinal);
            Assert.DoesNotContain(root, short_, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(root, true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task A_guitar_whose_set_folder_is_in_the_copied_song_folder_gets_the_same_hint()
    {
        string root = Directory.CreateTempSubdirectory("ample-amp5350-set-").FullName;
        string copy = Path.Combine(root, "copied-song");
        try
        {
            using OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "engine");
            Directory.CreateDirectory(Path.Combine(copy, "samples", "my-keys"));
            await File.WriteAllBytesAsync(Path.Combine(copy, "samples", "my-keys", "c4.wav"), Wav.Encode(new short[4410], 44100));
            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            const string Song = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\n\nmidi-clip chords at 1 for 1 {\n  chords C\n}\n\n"
                + "guitar keys at 1 for 1 {\n  set samples/my-keys\n  from chords.notes -> notes\n}\n\nmaster out {\n  from keys.audio -> audio\n}\n";

            BuildReport report = await new BuildEngine(bank, EngineRig.Spec, project.Manifest.Id, root) { ShowProjectPaths = true }
                .BuildAsync(EngineRig.Parse(Song), new BuildOptions(ExtraRenderers: null) { SongFolder = copy });
            // the sample set goes through SampledInstruments.Set (a piano with a missing folder plays its built-in sound instead)
            string message = Assert.Single(report.Blocks, b => b.Block == "keys").Message ?? string.Empty;
            Assert.Contains("The sample folder 'samples/my-keys'", message, StringComparison.Ordinal);
            Assert.Contains($"is not in the project folder {root}.", message, StringComparison.Ordinal);
            Assert.Contains($"It is in the song's folder {copy}, which has no .ample/project.json", message, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(root, true); }
            catch (IOException) { }
        }
    }
}
