using Ample.Audio.IO;

namespace Ample.Server.Tests;

/// <summary>
/// The component routes read an import only from inside the project (security finding 57): a sibling folder whose name starts with the name of the
/// project folder, a path with .. and a junction that leads out used to pass the test of the text of the path.
/// </summary>
public sealed class ComponentContainmentTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-comp-" + Guid.NewGuid().ToString("N"));

    public ComponentContainmentTests()
    {
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(folder + "-x");   // starts with the name of the project folder
        File.WriteAllText(Path.Combine(folder, "inside.amplec"), "component inside {\n}\n");
        File.WriteAllText(Path.Combine(folder + "-x", "secret.amplec"), "component secret {\n}\n");
    }

    public void Dispose()
    {
        foreach (string link in new[] { Path.Combine(folder, "outside"), Path.Combine(folder, "inner") })
        {
            if (Directory.Exists(link)) Directory.Delete(link);   // the link only, not what it points at
        }

        foreach (string path in new[] { folder, folder + "-x" })
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void A_file_inside_the_project_is_found()
    {
        Assert.Equal(Path.Combine(Path.GetFullPath(folder), "inside.amplec"), ComponentsApi.SafeFull(folder, "inside.amplec"));
    }

    [Theory]
    [InlineData("../SIBLING/secret.amplec")]
    [InlineData("..\\SIBLING\\secret.amplec")]
    [InlineData("a/../../SIBLING/secret.amplec")]
    [InlineData("../../../../../../../../Windows/win.ini")]
    [InlineData(".ample/project.db")]
    [InlineData("./.ample/project.db")]
    [InlineData(".AMPLE/project.db")]
    public void A_path_that_leaves_the_project_or_names_the_private_folder_is_not_resolved(string pattern)
    {
        string target = pattern.Replace("SIBLING", Path.GetFileName(folder) + "-x", StringComparison.Ordinal);
        Assert.Null(ComponentsApi.SafeFull(folder, target));
    }

    [Fact]
    public void An_absolute_path_is_not_resolved()
    {
        Assert.Null(ComponentsApi.SafeFull(folder, Path.Combine(folder + "-x", "secret.amplec")));
    }

    [Fact]
    public void A_junction_in_the_project_that_leads_out_is_not_followed()
    {
        string link = Path.Combine(folder, "outside");
        if (!Junction.TryCreate(link, folder + "-x"))
        {
            return;   // no junction on this system: nothing to prove
        }

        Assert.Null(ComponentsApi.SafeFull(folder, "outside/secret.amplec"));
    }

    [Fact]
    public void A_link_in_the_project_that_leads_into_the_private_folder_is_not_followed()
    {
        // the text of the path names no private folder; only the link does (security finding 144)
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        File.WriteAllText(Path.Combine(folder, ".ample", "secret.amplec"), "component secret {\n}\n");
        string link = Path.Combine(folder, "inner");
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(link, Path.Combine(folder, ".ample")));
        else Directory.CreateSymbolicLink(link, Path.Combine(folder, ".ample"));

        Assert.Null(ComponentsApi.SafeFull(folder, "inner/secret.amplec"));
        Assert.Null(ComponentsApi.DiskReader(folder)("inner/secret.amplec"));
    }

    [Fact]
    public void A_normal_import_is_read_and_a_missing_or_outside_one_reads_as_missing()
    {
        Func<string, string?> read = ComponentsApi.DiskReader(folder);
        Assert.Equal("component inside {\n}\n", read("inside.amplec"));
        Assert.Null(read("missing.amplec"));
        Assert.Null(read("../" + Path.GetFileName(folder) + "-x/secret.amplec"));
    }

    [Fact]
    public void An_import_over_the_size_limit_reads_as_missing_and_one_at_the_limit_still_reads()
    {
        File.WriteAllText(Path.Combine(folder, "atlimit.amplec"), new string('a', (int)ProjectPath.MaxTextBytes));
        File.WriteAllText(Path.Combine(folder, "big.amplec"), new string('a', (int)ProjectPath.MaxTextBytes + 1));
        Func<string, string?> read = ComponentsApi.DiskReader(folder);
        Assert.Equal((int)ProjectPath.MaxTextBytes, read("atlimit.amplec")!.Length);
        Assert.Null(read("big.amplec"));
    }

    [Fact]
    public void A_stream_that_holds_more_than_its_length_said_is_cut_at_the_limit_while_it_is_read()
    {
        using MemoryStream grown = new(new byte[100]);
        Assert.Null(ProjectPath.ReadBoundedText(grown, 50));   // the length was checked before, the bytes are counted again
        using MemoryStream fits = new("hello"u8.ToArray());
        Assert.Equal("hello", ProjectPath.ReadBoundedText(fits, 5));
    }
}
