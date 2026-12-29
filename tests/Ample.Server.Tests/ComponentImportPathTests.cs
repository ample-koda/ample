
namespace Ample.Server.Tests;

/// <summary>
/// Security finding 170: the text of an import is never a path outside the project. The component library asked the time of, and read, whatever an import named
/// (an absolute path, a climb, on Windows a network path), and a package took a file behind a link along.
/// </summary>
public sealed class ComponentImportPathTests : IDisposable
{
    private readonly string parent = Directory.CreateTempSubdirectory("ample-import-path-").FullName;
    private readonly string root;
    private readonly string outside;

    public ComponentImportPathTests()
    {
        root = Path.Combine(parent, "project");
        outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(Path.Combine(root, "components"));
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        Directory.CreateDirectory(outside);
        // the file outside names a next import: when that name shows in the stamp, the file was read
        File.WriteAllText(Path.Combine(outside, "secret.amplec"), "import \"components/was-read.amplec\"\n");
        File.WriteAllText(Path.Combine(root, ".ample", "private.amplec"), "import \"components/was-read.amplec\"\n");
    }

    public void Dispose()
    {
        // a recursive delete stops at a junction (UnauthorizedAccessException), so the link goes first; what it leads to stays
        string link = Path.Combine(root, "shared");
        if (Directory.Exists(link)) Directory.Delete(link, false);
        try { Directory.Delete(parent, true); } catch (IOException) { /* a locked file must not fail the run */ }
    }

    private string Stamp(string import)
    {
        File.WriteAllText(Path.Combine(root, "components", "a.amplec"), $"import \"{import}\"\n");
        return ComponentLibrary.DependencyStamp(root, "components/a.amplec");
    }

    [Fact]
    public void An_import_outside_the_project_counts_as_missing_and_is_not_read()
    {
        string[] spellings =
        [
            Path.Combine(outside, "secret.amplec").Replace('\\', '/'), "../outside/secret.amplec", "components/../../outside/secret.amplec",
            ".ample/private.amplec", "//127.0.0.1/share/secret.amplec",
        ];
        foreach (string import in spellings)
        {
            string stamp = Stamp(import);
            Assert.Contains(import + "=missing", stamp, StringComparison.Ordinal);
            Assert.DoesNotContain("was-read", stamp, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_import_inside_the_project_is_still_followed()
    {
        File.WriteAllText(Path.Combine(root, "components", "b.amplec"), "import \"components/c.amplec\"\n");
        string stamp = Stamp("components/b.amplec");
        Assert.DoesNotContain("components/b.amplec=missing", stamp, StringComparison.Ordinal);
        Assert.Contains("components/c.amplec=missing", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void A_package_takes_no_component_from_outside_the_project_or_through_a_link()
    {
        File.WriteAllText(Path.Combine(root, "components", "a.amplec"), "\n");
        using Ample.Engine.Modules.ModuleService modules = new(root, (Ample.Storage.Library.Library?)null);
        Assert.Null(modules.ComponentFile("../outside/secret.amplec"));
        Assert.Null(modules.ComponentFile(Path.Combine(outside, "secret.amplec")));
        Assert.Null(modules.ComponentFile(".ample/private.amplec"));
        Assert.NotNull(modules.ComponentFile("components/a.amplec"));
        TestLinks.Folder(Path.Combine(root, "shared"), outside);
        Assert.Null(modules.ComponentFile("shared/secret.amplec"));
        Assert.Contains("shared/secret.amplec=missing", Stamp("shared/secret.amplec"), StringComparison.Ordinal);
    }
}
