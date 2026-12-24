using System.Text;
using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>Reading a file that somebody else can save at any moment: the reader never keeps the writer out, and the writer never keeps the reader out.</summary>
public sealed class AtomicFileSharedReadTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-shared-read-").FullName;

    private string Path1 => Path.Combine(folder, "a.json");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void A_file_can_be_saved_and_deleted_while_it_is_read()
    {
        File.WriteAllText(Path1, "old");
        using (FileStream reader = AtomicFile.OpenShared(Path1))
        {
            File.WriteAllText(Path1, "new");   // as an editor saves: in place
        }

        Assert.Equal("new", AtomicFile.ReadShared(Path1));
        using (FileStream reader = AtomicFile.OpenShared(Path1)) File.Delete(Path1);
        Assert.False(File.Exists(Path1));
    }

    [Fact]
    public async Task A_file_that_is_being_written_can_be_read()
    {
        using FileStream writer = new(Path1, FileMode.Create, FileAccess.Write, FileShare.Read);
        writer.Write("half"u8);
        writer.Flush();
        Assert.Equal("half", AtomicFile.ReadShared(Path1));
        Assert.Equal("half", await AtomicFile.ReadSharedAsync(Path1));
    }

    [Fact]
    public void A_program_that_holds_the_file_for_itself_is_waited_for_and_not_without_end()
    {
        File.WriteAllText(Path1, "whole");
        FileStream holder = new(Path1, FileMode.Open, FileAccess.Read, FileShare.None);
        List<int> pauses = [];
        using (AtomicFile.OpenShared(Path1, ms =>
        {
            pauses.Add(ms);
            if (pauses.Count == 2) holder.Dispose();
        }))
        {
            Assert.Equal([2, 8], pauses);
        }

        pauses.Clear();
        using (holder = new FileStream(Path1, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => AtomicFile.OpenShared(Path1, pauses.Add).Dispose());
            Assert.Equal([2, 8, 18, 32], pauses);
        }

        pauses.Clear();
        Assert.Throws<FileNotFoundException>(() => AtomicFile.OpenShared(Path1 + "x", pauses.Add).Dispose());
        Assert.Empty(pauses);
    }

    [Theory]
    [InlineData("utf-8", true)]
    [InlineData("utf-8", false)]
    [InlineData("utf-16", true)]
    public void The_text_is_the_one_ReadAllText_gives(string encoding, bool mark)
    {
        Encoding written = encoding == "utf-8" ? new UTF8Encoding(mark) : Encoding.Unicode;
        File.WriteAllText(Path1, "{ \"name\": \"Fée É\" }\r\n", written);
        Assert.Equal(File.ReadAllText(Path1), AtomicFile.ReadShared(Path1));
    }
}
