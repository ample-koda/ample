using System.IO;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>The file the Studio is started with: what Windows hands over when a person opens a tracker file in Explorer.</summary>
public sealed class StudioStartTests : IDisposable
{
    private readonly string work = Directory.CreateTempSubdirectory("ample-start-").FullName;

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Theory]
    [Trait("Tracker", "P-08")]
    [InlineData("trackers/tune.ampletracker", true)]
    [InlineData("trackers/deep/TUNE.IT", false)]
    [InlineData("tune.mptm", false)]
    public void A_tracker_file_in_a_project_opens_with_its_project(string path, bool text)
    {
        string project = Path.Combine(work, "song");
        Write(Path.Combine(project, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        string file = Write(Path.Combine([project, .. path.Split('/')]));
        StudioStart start = Assert.IsType<StudioStart>(StudioStart.Of([file]));
        Assert.Equal((file, project, text), (start.File, start.Project, start.IsText));
    }

    [Fact]
    public void A_file_outside_a_project_has_no_project() => Assert.Null(StudioStart.Of([Write(Path.Combine(work, "loose.xm"))])!.Project);

    [Fact]
    public void Anything_else_is_a_plain_start()
    {
        string module = Write(Path.Combine(work, "a.it")), song = Write(Path.Combine(work, "a.amplet"));
        Assert.Null(StudioStart.Of([]));
        Assert.Null(StudioStart.Of([module, module]));
        Assert.Null(StudioStart.Of(["--safe"]));
        Assert.Null(StudioStart.Of([song]));
        Assert.Null(StudioStart.Of([Path.Combine(work, "gone.it")]));
    }

    [Fact]
    public void A_file_in_the_private_folder_of_a_project_is_not_opened()
    {
        Write(Path.Combine(work, "song", ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        Assert.Null(StudioStart.Of([Write(Path.Combine(work, "song", ProjectLayout.AmpleFolder, "tmp", "a.it"))]));
    }

    private static string Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }
}
