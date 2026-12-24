using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>Replacing a file that somebody has open for a moment: Windows refuses it, so it is tried again, with a limit.</summary>
public sealed class AtomicFileMoveTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-move-over-").FullName;

    private string Old => Path.Combine(folder, "a.json");

    private string New => Path.Combine(folder, "a.json.new");

    public AtomicFileMoveTests()
    {
        File.WriteAllText(Old, "old");
        File.WriteAllText(New, "new");
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    [InlineData(false)]   // a reader has the old file: "access is denied"
    [InlineData(true)]    // a scanner has the new file: "used by another process"
    public void A_file_that_is_open_for_a_moment_is_replaced_once_it_is_closed(bool holdsNew)
    {
        FileStream? holder = new(holdsNew ? New : Old, FileMode.Open, FileAccess.Read, FileShare.Read);
        List<int> pauses = [];
        AtomicFile.MoveOver(New, Old, ms =>
        {
            pauses.Add(ms);
            if (pauses.Count == 3) holder.Dispose();
        });
        holder.Dispose();
        Assert.Equal(OperatingSystem.IsWindows() ? [2, 8, 18] : [], pauses);   // elsewhere an open file can be replaced
        Assert.Equal("new", File.ReadAllText(Old));
        Assert.False(File.Exists(New));
    }

    [Fact]
    public void A_file_that_stays_open_gives_the_error_of_the_system_after_the_last_try_and_nothing_is_lost()
    {
        if (!OperatingSystem.IsWindows()) return;   // test-pattern-ok: an open file can be replaced on Linux and macOS, so nothing fails there
        using FileStream holder = new(Old, FileMode.Open, FileAccess.Read, FileShare.Read);
        int waited = 0, pauses = 0;
        Assert.Throws<UnauthorizedAccessException>(() => AtomicFile.MoveOver(New, Old, ms =>
        {
            pauses++;
            waited += ms;
        }));
        Assert.Equal(AtomicFile.Tries - 1, pauses);
        Assert.InRange(waited, 300, 700);
        Assert.Equal("new", File.ReadAllText(New));

        Assert.Throws<UnauthorizedAccessException>(() => AtomicFile.ReplaceText(Old, "newer"));   // with the real pauses
        Assert.Equal("old", File.ReadAllText(Old));
        Assert.Equal(["a.json", "a.json.new"], Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order());   // no temporary file is left
    }

    [Fact]
    public void What_waiting_cannot_help_fails_at_once()
    {
        string place = Path.Combine(folder, "folder");
        Directory.CreateDirectory(place);
        AssertNoWait(() => AtomicFile.MoveOver(New, place, NoPause));
        AssertNoWait(() => AtomicFile.MoveOver(Path.Combine(folder, "gone"), Old, NoPause));
        AssertNoWait(() => AtomicFile.WriteNew(Old, "newer"u8, overwrite: false));
        Assert.Equal("old", File.ReadAllText(Old));

        static void NoPause(int ms) => Assert.Fail("it waited " + ms + " ms");

        static void AssertNoWait(Action move)
        {
            Exception? error = Record.Exception(move);
            Assert.True(error is IOException or UnauthorizedAccessException, "" + error);
        }
    }
}
