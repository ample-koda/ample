using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>A move of a just-written file tries again while another process holds it.</summary>
public sealed class SafeFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-safefile-" + Guid.NewGuid().ToString("N"));

    public SafeFileTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_file_held_for_a_moment_is_moved_once_it_is_free()
    {
        string from = Path.Combine(folder, "a.tmp"), to = Path.Combine(folder, "a.json");
        File.WriteAllText(from, "new");
        File.WriteAllText(to, "old");
        FileStream? holder = new(from, FileMode.Open, FileAccess.Read, FileShare.Read);   // another process reads the new file
        int pauses = 0;
        SafeFile.MoveOver(from, to, _ =>
        {
            pauses++;
            if (pauses == 2) { holder?.Dispose(); holder = null; }   // it lets go after the second pause
        });
        Assert.Equal(2, pauses);
        Assert.Equal("new", File.ReadAllText(to));
        Assert.False(File.Exists(from));
    }

    [Fact]
    public void A_file_that_stays_held_fails_after_the_last_try()
    {
        string from = Path.Combine(folder, "b.tmp"), to = Path.Combine(folder, "b.json");
        File.WriteAllText(from, "new");
        using FileStream holder = new(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        int pauses = 0;
        Assert.ThrowsAny<IOException>(() => SafeFile.MoveOver(from, to, _ => pauses++));
        Assert.Equal(SafeFile.Tries - 1, pauses);
    }
}
