using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The app folder is the folder next to the program: a build copies spec, docs, web, plugins and content there, a publish carries spec.</summary>
public sealed class SpecNextToProgramTests
{
    [Fact]
    public void Publish_copies_spec_next_to_the_program()
    {
        string project = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "Ample.Serendipity.csproj"));
        Assert.Contains("<Content Include=\"../../spec/**\" LinkBase=\"spec\" CopyToOutputDirectory=\"Never\" CopyToPublishDirectory=\"PreserveNewest\"", project, StringComparison.Ordinal);
    }

    [Fact]
    public void A_build_carries_the_app_folders_next_to_the_program_and_the_studio_uses_them()
    {
        string root = StudioSession.FindAmpleRoot();
        Assert.Equal(Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        foreach (string part in new[] { "spec", "docs", "web", "plugins", "content" }) Assert.True(Directory.Exists(Path.Combine(root, part)), part);
        Assert.True(File.Exists(Path.Combine(root, "spec", "version.json")));
    }
}
