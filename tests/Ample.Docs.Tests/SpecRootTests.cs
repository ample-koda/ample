namespace Ample.Docs.Tests;

[Collection("Working directory")]
public sealed class SpecRootTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-specroot-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(temp, recursive: true);

    private string Folder(string name, bool spec, bool docs)
    {
        string dir = Path.Combine(temp, name);
        Directory.CreateDirectory(dir);
        if (spec) Directory.CreateDirectory(Path.Combine(dir, "spec"));
        if (docs) Directory.CreateDirectory(Path.Combine(dir, "docs"));
        return dir;
    }

    [Fact]
    public void The_folder_next_to_the_program_is_the_app_folder()
    {
        string program = Folder("installed", spec: true, docs: true);
        Assert.Equal(program, SpecRoot.NextTo(program).Path);
    }

    [Theory]
    [InlineData(false, false, "spec/")]
    [InlineData(true, false, "docs/")]
    [InlineData(false, true, "spec/")]
    public void A_missing_part_next_to_the_program_is_an_error_even_with_a_foreign_folder_above(bool spec, bool docs, string missing)
    {
        string foreign = Folder("checkout", spec: true, docs: true);
        string program = Directory.CreateDirectory(Path.Combine(foreign, "bin", "debug")).FullName;
        if (spec) Directory.CreateDirectory(Path.Combine(program, "spec"));
        if (docs) Directory.CreateDirectory(Path.Combine(program, "docs"));
        DirectoryNotFoundException error = Assert.Throws<DirectoryNotFoundException>(() => SpecRoot.NextTo(program));
        Assert.Contains("Incomplete install: " + missing + " is missing", error.Message);
        Assert.Contains("--app", error.Message);
    }

    [Fact]
    public void The_working_folder_is_never_searched()
    {
        string foreign = Folder("checkout", spec: true, docs: true);
        string inside = Directory.CreateDirectory(Path.Combine(foreign, "songs")).FullName;
        string before = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(inside);
            SpecRoot.Override = null;
            Assert.DoesNotContain(foreign, SpecRoot.Find().Path, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
        }
    }

    [Fact]
    public void An_explicit_root_is_the_one_given_whatever_is_next_to_the_program()
    {
        string program = Folder("installed", spec: true, docs: true);
        string other = Folder("other", spec: true, docs: true);
        Assert.Equal(other, SpecRoot.At(other).Path);
        Assert.NotEqual(program, SpecRoot.At(other).Path);
    }
}
