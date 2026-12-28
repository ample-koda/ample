using Ample.Storage.Projects;

namespace Ample.Storage.Tests;

/// <summary>A folder is a project when it has .ample/project.json; a .ample folder with only a cache is not (#3154).</summary>
public sealed class ProjectAboveTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-above-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void A_folder_with_only_a_cache_is_no_project_and_the_real_project_above_it_is_found()
    {
        string project = Path.Combine(folder, "project"), cache = Path.Combine(project, "sub");
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, ".ample", "project.json"), "{}");
        Directory.CreateDirectory(Path.Combine(cache, ".ample", "plugin-toolprints"));
        Directory.CreateDirectory(Path.Combine(cache, "song"));
        Assert.Equal(project, ProjectLayout.ProjectAbove(Path.Combine(cache, "song")));
    }

    [Fact]
    public void Without_a_project_file_anywhere_there_is_no_project()
    {
        string cache = Path.Combine(folder, "cacheonly");
        Directory.CreateDirectory(Path.Combine(cache, ".ample", "plugin-toolprints"));
        Directory.CreateDirectory(Path.Combine(cache, "song"));
        Assert.Null(ProjectLayout.ProjectAbove(Path.Combine(cache, "song")));
    }
}
