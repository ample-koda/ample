using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Core.Tests;

/// <summary>A project with other texts in a folder of its own: the assistant and an older checkpoint build in one.</summary>
public sealed class ProjectStageTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-stage-test-").FullName;

    private string Source => Path.Combine(folder, "project");

    private string Stage => Path.Combine(folder, "stage");

    public ProjectStageTests()
    {
        Directory.CreateDirectory(Stage);
        Write("project/song.amplet", "now");
        Write("project/samples/kick.wav", "kick");
        Write("project/lib/part.amplec", "part now");
        Write("project/lib/newer.amplec", "newer");
        Write("project/lib/bass.wav", "bass");
        Write("project/exports/mix.wav", "mix");
        Write("project/.ample/project.json", "{}");
    }

    public void Dispose()
    {
        if (Directory.Exists(Stage)) ProjectStage.Delete(Stage);
        LinkWalk.DeleteTree(folder);
    }

    [Fact]
    public void The_texts_are_the_given_ones_the_samples_those_of_the_project_and_the_project_stays_as_it_was()
    {
        ProjectStage.Make(Source, Stage, new Dictionary<string, string> { ["song.amplet"] = "then", ["lib/part.amplec"] = "part then" }, new HashSet<string> { "lib/newer.amplec" }, exports: true);
        Assert.Equal("then", Read("stage/song.amplet"));
        Assert.Equal("part then", Read("stage/lib/part.amplec"));
        Assert.False(File.Exists(Path.Combine(Stage, "lib", "newer.amplec")));
        Assert.Equal("bass", Read("stage/lib/bass.wav"));
        Assert.Equal("mix", Read("stage/exports/mix.wav"));
        Assert.Equal("kick", File.ReadAllText(EngineFiles.Resolve(Stage, "samples/kick.wav")));   // through the link, as a build reads it
        Assert.False(Directory.Exists(Path.Combine(Stage, ".ample")));
        ProjectStage.Delete(Stage);
        Assert.False(Directory.Exists(Stage));
        Assert.Equal("now", Read("project/song.amplet"));
        Assert.Equal("part now", Read("project/lib/part.amplec"));
        Assert.Equal("kick", Read("project/samples/kick.wav"));
    }

    [Theory]
    [InlineData("../out.amplet")]
    [InlineData("lib/../../out.amplet")]
    [InlineData("..\\out.amplet")]
    [InlineData("C:/Windows/Temp/ample-out.amplet")]
    [InlineData("/tmp/ample-out.amplet")]
    [InlineData(".ample/project.json")]
    [InlineData("lib/../.AMPLE/project.json")]
    public void A_path_that_leads_out_is_refused_before_anything_is_written(string path)
    {
        Assert.Throws<AmpleException>(() => ProjectStage.Make(Source, Stage, new Dictionary<string, string> { ["song.amplet"] = "then", [path] = "x" }));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Stage));
        Assert.False(File.Exists(Path.Combine(folder, "out.amplet")));
    }

    [Theory]
    [InlineData("away")]
    [InlineData("project/.ample")]
    public void What_a_link_that_leads_out_of_the_project_points_to_is_not_copied(string target)
    {
        Write(target + "/secret.wav", "secret");
        Assert.True(Junction.TryCreate(Path.Combine(Source, "linked"), Path.Combine(folder, target.Replace('/', Path.DirectorySeparatorChar))) || !OperatingSystem.IsWindows());
        if (!OperatingSystem.IsWindows() && !Directory.Exists(Path.Combine(Source, "linked"))) Directory.CreateSymbolicLink(Path.Combine(Source, "linked"), Path.Combine(folder, target));
        ProjectStage.Make(Source, Stage, new Dictionary<string, string> { ["linked/song.amplet"] = "then" });   // a text there: the folder is made and not linked
        Assert.Equal(["song.amplet"], Directory.EnumerateFileSystemEntries(Path.Combine(Stage, "linked")).Select(Path.GetFileName));
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(folder, path));
}
