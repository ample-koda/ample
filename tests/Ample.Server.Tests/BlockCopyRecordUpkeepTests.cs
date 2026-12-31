using System.Collections;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>
/// How long a kept copy lives. A record holds the whole song of the copy, so it is not kept longer than it can be used: one day. It went only when a ninth copy
/// pushed it out, so the song of somebody who copied once stayed in AMPLE's folder for good.
/// </summary>
public sealed class BlockCopyRecordUpkeepTests : IDisposable
{
    private static readonly string[] Blocks = ["hit"];
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string home = Directory.CreateTempSubdirectory("ample-copy-upkeep-").FullName;

    private string Place => BlockCopyRecords.FolderOf(home);

    public void Dispose()
    {
        BlockCopyRecords.Remove = File.Delete;
        Directory.Delete(home, recursive: true);
    }

    private string Keep(DateTimeOffset at, string text = "text") => BlockCopyRecords.Keep(home, home, "p", text, "the song", Blocks, at);

    private static string IdOf(string line) => BlockCopyRecords.Split(line + "x").Id!;

    [Fact]
    public void A_copy_that_is_too_old_to_paste_goes_at_the_next_copy()
    {
        string old = IdOf(Keep(Start));
        string fresh = IdOf(Keep(Start.AddHours(25)));
        Assert.Equal([fresh + ".json"], Directory.GetFiles(Place).Select(Path.GetFileName));
        Assert.NotEqual(old, fresh);
    }

    [Fact]
    public void A_copy_that_is_too_old_goes_when_it_is_asked_for()
    {
        string id = IdOf(Keep(Start));
        Assert.NotNull(BlockCopyRecords.Find(home, id, "text", Start.AddHours(23)));
        Assert.Null(BlockCopyRecords.Find(home, id, "text", Start.AddHours(25)));
        Assert.Empty(Directory.GetFiles(Place));
    }

    [Fact]
    public void The_upkeep_at_the_start_takes_what_is_too_old_and_leaves_what_is_not()
    {
        Keep(Start);
        string fresh = IdOf(Keep(Start.AddHours(2)));
        string half = Path.Combine(Place, new string('1', 32) + ".json.0123456789ab" + Ample.Audio.IO.AtomicFile.TempSuffix);
        string now = Path.Combine(Place, new string('2', 32) + ".json.0123456789ab" + Ample.Audio.IO.AtomicFile.TempSuffix);
        File.WriteAllText(half, "half a song");
        File.SetLastWriteTimeUtc(half, Start.UtcDateTime);
        File.WriteAllText(now, "another AMPLE writes this now");
        File.SetLastWriteTimeUtc(now, Start.AddHours(25).UtcDateTime);

        BlockCopyRecords.Tidy(home, Start.AddHours(25));
        Assert.Equal(new[] { fresh + ".json", Path.GetFileName(now) }.Order(), Directory.GetFiles(Place).Select(Path.GetFileName).Order());
        BlockCopyRecords.Tidy(Path.Combine(home, "no such home"), Start);   // nothing to tidy is no error
    }

    [Fact]
    public void A_copy_that_another_AMPLE_just_kept_is_not_pushed_out()
    {
        for (int i = 0; i < BlockCopyRecords.Most; i++) Keep(Start.AddMinutes(i));
        string other = Path.Combine(Place, new string('a', 32) + ".json");   // written by another program, a moment after ours by its clock
        File.Copy(Directory.GetFiles(Place)[0], other);
        File.SetLastWriteTimeUtc(other, Start.AddMinutes(30).UtcDateTime);
        Keep(Start.AddMinutes(20));
        Assert.True(File.Exists(other));
        Assert.Equal(BlockCopyRecords.Most, Directory.GetFiles(Place).Length);
    }

    [Fact]
    public void An_old_copy_that_cannot_be_removed_does_not_cost_the_new_one()
    {
        Keep(Start);
        BlockCopyRecords.Remove = file =>
        {
            if (file.StartsWith(home, StringComparison.Ordinal)) throw new IOException("in use");
            File.Delete(file);
        };
        string line = Keep(Start.AddHours(25));
        Assert.StartsWith("# ample-copy ", line, StringComparison.Ordinal);
        Assert.NotNull(BlockCopyRecords.Find(home, IdOf(line), "text", Start.AddHours(25)));
    }

    [Fact]
    public void A_copy_that_could_not_be_written_leaves_no_half_file()
    {
        Assert.Equal(string.Empty, BlockCopyRecords.Keep(home, home, "p", "text", "the song", new Failing(), Start));
        Assert.Empty(Directory.GetFiles(Place));
    }

    // Pins: the upkeep removed every old file in the folder, whatever its name.
    [Fact]
    public void An_old_file_that_is_not_a_record_stays()
    {
        Keep(Start);
        string[] strays = ["notes.txt", "song.json", new string('a', 31) + ".json", new string('A', 32) + ".json", "x.tmp"];
        foreach (string stray in strays)
        {
            File.WriteAllText(Path.Combine(Place, stray), "a person put this here");
            File.SetLastWriteTimeUtc(Path.Combine(Place, stray), Start.UtcDateTime);
        }

        BlockCopyRecords.Tidy(home, Start.AddDays(3));
        Assert.Equal(strays.Order(), Directory.GetFiles(Place).Select(Path.GetFileName).Order());
    }

    // Pins: where the folder was a link to another folder, the upkeep removed the old files of that folder, and a copy set its mode.
    [Fact]
    public void A_folder_that_is_a_link_is_left_alone_and_no_copy_is_kept_through_it()
    {
        string elsewhere = Path.Combine(home, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        string theirs = Path.Combine(elsewhere, new string('b', 32) + ".json");
        File.WriteAllText(theirs, "{}");
        File.SetLastWriteTimeUtc(theirs, Start.UtcDateTime);
        Directory.CreateSymbolicLink(Place, elsewhere);

        BlockCopyRecords.Tidy(home, Start.AddDays(3));
        Assert.True(File.Exists(theirs));
        Assert.Equal(string.Empty, Keep(Start.AddDays(3)));   // the copy still pastes as text
        Assert.Equal([theirs], Directory.GetFiles(elsewhere));
        Assert.Null(BlockCopyRecords.Find(home, new string('b', 32), "text", Start));
    }

    [Fact]
    public async Task A_server_that_starts_takes_the_copies_that_are_too_old()
    {
        Keep(DateTimeOffset.UtcNow.AddDays(-2));
        string project = Path.Combine(home, "project");
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), project, "project", null, CancellationToken.None))
        {
        }

        await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(project, RepoRoot.Folder, LibraryHome: home));
        Assert.Empty(Directory.GetFiles(Place));
    }

    [LinuxFact("the mode of a folder")]
    public void A_folder_that_was_there_with_a_wider_mode_becomes_the_owners_alone()
    {
#pragma warning disable CA1416 // the attribute skips it where there is no file mode
        UnixFileMode alone = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(Place, alone | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        Keep(Start);
        Assert.Equal(alone, File.GetUnixFileMode(Place));
#pragma warning restore CA1416
    }

    private sealed class Failing : IReadOnlyList<string>
    {
        public int Count => 1;

        public string this[int index] => throw new IOException("the disk is full");

        public IEnumerator<string> GetEnumerator() => throw new IOException("the disk is full");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
