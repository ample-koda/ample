using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>M13: a save of the Studio itself is not the work of another program.</summary>
public sealed class DiskWritesTests
{
    [Fact]
    public async Task A_save_that_the_text_went_on_from_is_known_as_a_save_of_the_studio()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-diskwrites-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            string song = Path.Combine(project, "t.amplet");
            const string opened = "# opened\n", saved = "# saved by a build\n", open = "# a click later\n";
            await session.SaveFileAsync(song, saved);
            string disk = await File.ReadAllTextAsync(song);
            Assert.False(session.Writes.Writing(song));
            Assert.Equal(DiskState.ChangedDirty, DiskConflicts.Decide(disk, opened, open, dirty: true, ignored: null));   // what the window asked about before
            string known = session.Writes.Take(song) ?? opened;
            Assert.Equal(DiskState.Same, DiskConflicts.Decide(disk, known, open, dirty: true, ignored: null));
            Assert.Null(session.Writes.Take(song));   // once: a program that puts this text back later is asked about
            Assert.Equal(DiskState.ChangedDirty, DiskConflicts.Decide("# git\n", known, open, dirty: true, ignored: null));
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_file_is_being_written_until_the_last_writer_is_done_and_a_failed_write_says_nothing()
    {
        DiskWrites writes = new();
        string file = Path.Combine(Path.GetTempPath(), "a.amplet");
        writes.Begin(file);
        writes.Begin(file);
        writes.End(file, "one");
        Assert.True(writes.Writing(file));
        writes.End(file, null);
        Assert.False(writes.Writing(file));
        Assert.Equal("one", writes.Take(file));
    }
}
