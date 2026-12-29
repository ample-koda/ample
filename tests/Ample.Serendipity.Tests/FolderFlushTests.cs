using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>On Windows: a folder can be opened and flushed there. What is on the disk after a power cut is not tested.</summary>
public sealed class FolderFlushTests
{
    [Fact]
    public void Windows_flushes_the_names_in_a_folder()
    {
        string folder = Directory.CreateTempSubdirectory("ample-flush-").FullName;
        try
        {
            Assert.Equal((FolderFlushed.Done, 0), (FolderFlush.Try(folder, out int error), error));
        }
        finally
        {
            Directory.Delete(folder);
        }

        Assert.Equal(FolderFlushed.Failed, FolderFlush.Try(folder, out _));
    }
}
