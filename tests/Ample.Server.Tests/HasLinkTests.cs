namespace Ample.Server.Tests;

public sealed class HasLinkTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-haslink-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_file_inside_the_root_is_not_a_link_and_a_path_outside_it_is_refused()
    {
        string file = Path.Combine(root, "a", "b.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        Assert.False(AiService.HasLink(root, file));
        Assert.False(AiService.HasLink(root + Path.DirectorySeparatorChar, file));
        Assert.True(AiService.HasLink(root, Path.Combine(root, "..", "elsewhere.txt")));
        Assert.True(AiService.HasLink(Path.Combine(root, "a"), file.Replace("b.txt", "../c.txt", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_symlink_on_the_way_is_a_link()
    {
        string real = Directory.CreateDirectory(Path.Combine(root, "real")).FullName;
        File.WriteAllText(Path.Combine(real, "f.txt"), "x");
        string link = Path.Combine(root, "link");
        try { Directory.CreateSymbolicLink(link, real); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        Assert.True(AiService.HasLink(root, Path.Combine(link, "f.txt")));
    }
}
