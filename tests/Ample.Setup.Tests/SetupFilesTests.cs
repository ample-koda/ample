using System.Security.Cryptography;

namespace Ample.Setup.Tests;

/// <summary>
/// What the elevated copy of the wizard puts into Program Files (security finding 179, SA-18): its source folder can be written by every program of the person,
/// so only a file with the checksum inside the wizard is copied.
/// </summary>
public sealed class SetupFilesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-setup-files-").FullName;

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void A_file_of_the_list_is_copied_and_what_else_lies_there_is_not_in_the_list()
    {
        SetupFiles files = SetupFiles.Parse(Put("spec/a.json", "one") + Put("spec/sub/b.json", "two") + Put("docs/c.md", "three"));
        Put("spec/planted.dll", "not of AMPLE");
        Assert.Equal(["spec/a.json", "spec/sub/b.json"], files.In("spec"));
        string target = Path.Combine(root, "out", "b.json");
        files.Copy(root, "spec/sub/b.json", target);
        Assert.Equal("two", File.ReadAllText(target));
        Assert.Throws<InvalidDataException>(() => files.Copy(root, "spec/planted.dll", target));
    }

    [Fact]
    public void A_file_that_was_replaced_is_refused_before_anything_is_written()
    {
        SetupFiles files = SetupFiles.Parse(Put("spec/a.json", "one") + Put("spec/b.json", "two"));
        File.WriteAllText(Path.Combine(root, "spec", "b.json"), "TWO");
        InvalidDataException refused = Assert.Throws<InvalidDataException>(() => files.Read(root, "spec/b.json"));
        Assert.Contains("spec/b.json", refused.Message, StringComparison.Ordinal);
        string target = Path.Combine(root, "out", "b.json");
        Assert.Throws<InvalidDataException>(() => files.Copy(root, "spec/b.json", target));
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../x")]
    [InlineData("a/.. /x")]
    [InlineData("/x")]
    [InlineData("C:/x")]
    [InlineData("a\\x")]
    [InlineData("a//x")]
    [InlineData("")]
    public void A_list_with_a_path_that_leaves_the_folder_is_refused(string path) =>
        Assert.Throws<InvalidDataException>(() => SetupFiles.Parse(new string('a', 64) + "  1  " + path + "\n"));

    [Fact]
    public void A_line_without_a_checksum_is_refused_and_an_empty_line_is_not()
    {
        Assert.Throws<InvalidDataException>(() => SetupFiles.Parse(new string('g', 64) + "  1  spec/a\n"));
        Assert.Throws<InvalidDataException>(() => SetupFiles.Parse("spec/a\n"));
        Assert.True(SetupFiles.Parse(new string('A', 64) + "  1  spec/a\r\n\r\n").Has("SPEC/A"));
        foreach (string length in new[] { "", "-1", "+1", "x", "99999999999", "536870913" })
        {
            Assert.Throws<InvalidDataException>(() => SetupFiles.Parse(new string('a', 64) + "  " + length + "  spec/a\n"));
        }

        Assert.Throws<InvalidDataException>(() => SetupFiles.Parse(new string('a', 64) + "  spec/a\n"));   // the older form, without a length
        Assert.Throws<InvalidDataException>(() => SetupFiles.Parse(new string('a', 64) + "  1  a\n" + new string('a', 64) + "  1  A\n"));
    }

    [Fact]
    public void A_file_of_another_length_is_refused_before_it_is_read()
    {
        SetupFiles files = SetupFiles.Parse(Put("spec/a.json", "one"));
        using (FileStream huge = File.OpenWrite(Path.Combine(root, "spec", "a.json"))) huge.SetLength(3L << 30);   // does not fit in an array: reading it all would fail otherwise
        Assert.Contains("its length differs", Assert.Throws<InvalidDataException>(() => files.Read(root, "spec/a.json")).Message, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(root, "spec", "a.json"), "o");
        Assert.Contains("its length differs", Assert.Throws<InvalidDataException>(() => files.Read(root, "spec/a.json")).Message, StringComparison.Ordinal);
    }

    /// <summary>The content behind the link is right here, and it is still refused.</summary>
    [Fact]
    public void A_file_in_a_folder_that_is_a_link_is_refused()
    {
        SetupFiles files = SetupFiles.Parse(Put("spec/sub/a.json", "one"));
        Directory.Move(Path.Combine(root, "spec", "sub"), Path.Combine(root, "elsewhere"));
        TestLinks.Folder(Path.Combine(root, "spec", "sub"), Path.Combine(root, "elsewhere"));
        try { Assert.Contains("is a link", Assert.Throws<InvalidDataException>(() => files.Read(root, "spec/sub/a.json")).Message, StringComparison.Ordinal); }
        finally { Directory.Delete(Path.Combine(root, "spec", "sub")); }
    }

    [Fact]
    public void A_file_that_is_there_already_is_never_written_into()
    {
        SetupFiles files = SetupFiles.Parse(Put("spec/a.json", "one"));
        string target = Path.Combine(root, "target");
        File.WriteAllText(target, "other");
        Assert.Throws<IOException>(() => files.Copy(root, "spec/a.json", target));
        Assert.Equal("other", File.ReadAllText(target));
    }

    [Fact]
    public void A_wizard_without_a_list_copies_nothing() => Assert.Null(SetupFiles.Embedded());

    // makes a file and gives its line of the list
    private string Put(string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(full))) + "  " + new FileInfo(full).Length + "  " + path + "\n";
    }
}
