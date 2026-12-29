using Ample.Audio.IO;

namespace Ample.Storage.Tests;

/// <summary>The names in a folder really go to the disk, and a failure is told. .NET cannot open a folder, so a flush through its own calls did nothing and nobody saw it.</summary>
public sealed class FolderFlushTests
{
    [Fact]
    public void A_folder_is_flushed_and_one_that_is_not_there_is_a_failure()
    {
        string folder = Directory.CreateTempSubdirectory("ample-flush-\u00e9 ").FullName;
        try
        {
            Assert.Equal((FolderFlushed.Done, 0), (FolderFlush.Try(folder, out int error), error));
            FolderFlush.Need(folder);
        }
        finally
        {
            Directory.Delete(folder);
        }

        Assert.Equal(FolderFlushed.Failed, FolderFlush.Try(folder, out _));
        Assert.Contains("on the disk", Assert.Throws<IOException>(() => FolderFlush.Need(folder)).Message, StringComparison.Ordinal);
        new PhysicalFileSystem().FlushDirectory(folder);   // best effort: no error
    }

    [LinuxFact]
    public void A_file_system_that_cannot_flush_a_folder_is_no_failure()
    {
        Assert.Equal(FolderFlushed.Unsupported, FolderFlush.Try("/proc", out _));
        FolderFlush.Need("/proc");
    }

    private sealed class LinuxFactAttribute : FactAttribute
    {
        public LinuxFactAttribute()
        {
            if (!OperatingSystem.IsLinux()) Skip = "/proc is only there on Linux.";
        }
    }
}
