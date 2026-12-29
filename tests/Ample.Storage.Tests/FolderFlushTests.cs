using Ample.Audio.IO;

namespace Ample.Storage.Tests;

/// <summary>The names in a folder really go to the disk. .NET cannot open a folder, so a flush through its own calls did nothing and nobody saw it.</summary>
public sealed class FolderFlushTests
{
    [Fact]
    public void A_folder_is_flushed_on_linux_and_macos_and_one_that_is_not_there_is_no_error()
    {
        if (OperatingSystem.IsWindows())
        {
            new PhysicalFileSystem().FlushDirectory(Path.GetTempPath());   // NTFS keeps the names in its own journal: nothing to do, and no error
            return;
        }

        string folder = Directory.CreateTempSubdirectory("ample-flush-\u00e9 ").FullName;
        try
        {
            Assert.True(PhysicalFileSystem.FlushFolder(folder));
        }
        finally
        {
            Directory.Delete(folder);
        }

        Assert.False(PhysicalFileSystem.FlushFolder(folder));
        new PhysicalFileSystem().FlushDirectory(folder);
    }
}
