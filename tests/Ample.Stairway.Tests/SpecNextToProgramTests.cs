using System.IO;

namespace Ample.Stairway.Tests;

/// <summary>A published Studio carries spec/ next to the program; a repo build still resolves the repo root.</summary>
public sealed class SpecNextToProgramTests
{
    [Fact]
    public void Publish_copies_spec_next_to_the_program()
    {
        string root = StudioSession.FindAmpleRoot();
        string project = File.ReadAllText(Path.Combine(root, "src", "Ample.Stairway", "Ample.Stairway.csproj"));
        Assert.Contains("<Content Include=\"../../spec/**\" LinkBase=\"spec\" CopyToOutputDirectory=\"Never\" CopyToPublishDirectory=\"PreserveNewest\"", project, StringComparison.Ordinal);
    }

    [Fact]
    public void A_repo_build_resolves_the_repo_root_not_bin()
    {
        string root = StudioSession.FindAmpleRoot();
        Assert.True(Directory.Exists(Path.Combine(root, "docs")), root);
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "spec", "version.json")), "a build must not copy spec/ next to the dll");
    }
}
