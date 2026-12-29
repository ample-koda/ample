using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The folders of tests that had a project open.</summary>
internal static class TestFolders
{
    /// <summary>
    /// Removes a folder whose project was just closed. A session writes its last Redux steps in the background after it is closed, and holds the lock of the project
    /// until then: the folder is removed once it is free. One that is still held after ten seconds fails the test, because then something did not let go.
    /// </summary>
    /// <param name="folder">The folder; it may be gone already.</param>
    public static void DeleteWhenFree(string folder)
    {
        for (int left = 100; Directory.Exists(folder); left--)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception held) when (left > 0 && held is (IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(100);   // test-pattern-ok: Windows does not say when a file is let go; it is asked again, at most ten seconds
            }
        }
    }
}
