using System.IO;

namespace Ample.Serendipity.Tests;

public sealed class TestFoldersTests
{
    [Fact]
    public async Task A_folder_goes_once_its_file_is_let_go()
    {
        string folder = Directory.CreateTempSubdirectory("ample-held-").FullName;
        FileStream held = new(Path.Combine(folder, "instance.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        Task free = Task.Run(async () =>
        {
            await Task.Delay(400);   // test-pattern-ok: the file must still be held at the first try; a slow machine only makes the wait longer
            await held.DisposeAsync();
        });
        TestFolders.DeleteWhenFree(folder);
        Assert.False(Directory.Exists(folder));
        await free;
        TestFolders.DeleteWhenFree(folder);   // one that is gone already is no fault
    }
}
