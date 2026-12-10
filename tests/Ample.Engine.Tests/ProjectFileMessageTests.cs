using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// AMP5350 for a file a block names that is not in the project: every block that reads a project file says which folder the build took as the
/// project, and when the file is in the song's own folder that has no .ample/project.json (a copied folder), it says so (ProjectFileMessages).
/// </summary>
public sealed class ProjectFileMessageTests : IDisposable
{
    private const int Rate = 44100, Bar = 88200;
    private readonly string work = Directory.CreateTempSubdirectory("ample-amp5350-").FullName;
    private readonly string project, copy;

    public ProjectFileMessageTests()
    {
        // a project folder, and a song folder copied into it without .ample/project.json: the build takes the project folder as the root
        project = Path.Combine(work, "project");
        copy = Path.Combine(project, "copy");
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, ".ample", "project.json"), "{}");
        byte[] wav = Wav.Encode(new short[4410], Rate);
        File.WriteAllBytes(Path.Combine(project, "hit.wav"), wav);
        Directory.CreateDirectory(Path.Combine(copy, "samples", "kit"));
        File.WriteAllBytes(Path.Combine(copy, "samples", "a.wav"), wav);
        File.WriteAllBytes(Path.Combine(copy, "samples", "r.wav"), wav);
        File.WriteAllBytes(Path.Combine(copy, "samples", "kit", "kick.wav"), wav);
        File.WriteAllText(Path.Combine(copy, "samples", "kit.sfz"), "<region> sample=kit/kick.wav\n");
    }

    /// <summary>Every renderer that refuses a project file, with the block that names it (the file exists in the copied song folder).</summary>
    public static TheoryData<string, string> Callers => new()
    {
        { "import-audio", "  file samples/a.wav\n" },
        { "ambience", "  file samples/a.wav\n" },
        { "sampler", "  file samples/a.wav\n" },
        { "sampler", "  zone 1 { file samples/a.wav }\n" },
        { "sampler", "  file hit.wav\n  mode hold\n  release-sample { file samples/r.wav }\n" },
        { "convolution", "  file samples/a.wav\n" },
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task A_file_next_to_the_song_in_a_folder_without_project_json_names_both_folders(string type, string body)
    {
        string message = await Refused(type, body, copy);
        Assert.Contains($"is not in the project folder {project}.", message, StringComparison.Ordinal);
        Assert.Contains($"It is in the song's folder {copy}, which has no .ample/project.json", message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task Lite_and_a_reachable_server_name_no_folder_the_Studio_names_the_project_folder(string type, string body)
    {
        // a build that may not show folders (Lite, a server others reach) names none, even when it knows the song's folder
        string lite = await Refused(type, body, copy, show: false);
        Assert.EndsWith("is not in the project.", lite, StringComparison.Ordinal);
        Assert.DoesNotContain(project, lite, StringComparison.OrdinalIgnoreCase);
        // the Studio knows no song folder: it names the project folder, without the hint
        string studio = await Refused(type, body, null);
        Assert.Contains($"is not in the project folder {project}.", studio, StringComparison.Ordinal);
        Assert.DoesNotContain("song's folder", studio, StringComparison.Ordinal);
        string elsewhere = await Refused(type, body.Replace("samples/", "missing/", StringComparison.Ordinal), copy);
        Assert.Contains($"is not in the project folder {project}.", elsewhere, StringComparison.Ordinal);
        Assert.DoesNotContain("song's folder", elsewhere, StringComparison.Ordinal);
    }

    [Fact]
    public void Sample_folders_and_sfz_sets_say_the_same()
    {
        foreach (string folder in new[] { "samples/kit", "samples/kit.sfz" })
        {
            string message = Message(() => SampleSet.Load(project, null, folder, Rate, where: new ProjectFileWhere(true, copy)));
            Assert.Contains($"is not in the project folder {project}.", message, StringComparison.Ordinal);
            Assert.Contains($"It is in the song's folder {copy}", message, StringComparison.Ordinal);
        }

        Assert.Equal("The sample folder 'samples/kit' is not in the project.", Message(() => SampleFolderFiles.List(project, null, "samples/kit")));
        Assert.Equal("The sample folder 'samples/kit' is not in the project.", Message(() => SampleSet.Load(project, null, "samples/kit", Rate, where: new ProjectFileWhere(false, copy))));
    }

    [Fact]
    public async Task A_song_folder_that_is_a_project_of_its_own_gets_no_hint()
    {
        Directory.CreateDirectory(Path.Combine(copy, ".ample"));
        File.WriteAllText(Path.Combine(copy, ".ample", "project.json"), "{}");
        string message = await Refused("import-audio", "  file samples/a.wav\n", copy);
        Assert.DoesNotContain("song's folder", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_that_leads_out_of_the_song_folder_gets_no_hint()
    {
        // a block never gets here with such a path (the engine refuses a path out of the project first, AMP5201), so the hint is asked directly
        File.WriteAllBytes(Path.Combine(work, "outside.wav"), Wav.Encode(new short[10], Rate));
        string message = ProjectFileMessages.NotInProject("The audio file '../../outside.wav'", "../../outside.wav", project, new ProjectFileWhere(true, copy)).Message;
        Assert.Contains($"is not in the project folder {project}.", message, StringComparison.Ordinal);
        Assert.DoesNotContain("song's folder", message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        try { Directory.Delete(work, true); }
        catch (IOException) { }
    }

    private async Task<string> Refused(string type, string body, string? songFolder, bool show = true)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n";
        AmpleDocument doc;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(song, EngineRig.Spec);
        Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal)
        {
            ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
            {
                ["notes"] = new object[] { new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100 } },
                ["controls"] = Array.Empty<object>(),
            }),
            ["in"] = StereoWav.Encode(new StereoBuffer(new short[Bar], new short[Bar]), Rate),
        };
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "b"), EngineRig.Spec.Templates[type], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, project)
        {
            SongFolder = songFolder,
            ShowProjectPaths = show,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == type);
        AmpleException ex = await Assert.ThrowsAsync<AmpleException>(async () => await renderer.RenderAsync(request, CancellationToken.None));
        Assert.Equal("AMP5350", ex.DiagnosticCode);
        return ex.Message;
    }

    private static string Message(Action read)
    {
        AmpleException ex = Assert.Throws<AmpleException>(read);
        Assert.Equal("AMP5350", ex.DiagnosticCode);
        return ex.Message;
    }
}
