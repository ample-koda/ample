using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The folder of the Studio's own files was called stairway, and before that studio-app: the newest is taken over once under the new name, and nothing a person set is lost or hidden.</summary>
public sealed class StudioFolderTests : IDisposable
{
    private static readonly StudioFolder.Hooks Calm = new(() => false, Directory.Move, null);
    private static readonly StudioFolder.Hooks MoveFails = new(() => false, (_, _) => throw new IOException("in use"), null);
    private readonly string local = Path.Combine(Path.GetTempPath(), "serendipity-folder-" + Guid.NewGuid().ToString("N"));

    public StudioFolderTests() => Directory.CreateDirectory(Path.Combine(local, "ample"));

    public void Dispose()
    {
        // a recursive delete stops at a junction (UnauthorizedAccessException): the junction is taken away on its own first, which leaves its target alone
        string link = Path.Combine(Earlier, "linked");
        if (Directory.Exists(link) && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(link, recursive: false);
        try { Directory.Delete(local, recursive: true); }
        catch (IOException) { /* a test left a file open; the temporary folder stays */ }
    }

    private string Earlier => Path.Combine(local, "ample", "stairway");

    private string Oldest => Path.Combine(local, "ample", "studio-app");

    private string Current => StudioFolder.Of(local);

    private static void Fill(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "recovery", "abc"));
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"a\":1}");
        File.WriteAllText(Path.Combine(folder, "recovery", "abc", "draft.txt"), "draft");
    }

    [Fact]
    public void The_new_folder_is_ample_serendipity_under_the_local_application_data()
    {
        Assert.Equal(Path.Combine(local, "ample", "serendipity"), StudioFolder.Of(local));
        Assert.Equal(["stairway", "studio-app"], StudioFolder.EarlierNames);   // newest first: both are read for the migration, for good
    }

    [Fact]
    public void A_studio_app_folder_of_someone_who_never_ran_stairway_moves_to_the_new_folder_in_one_step()
    {
        Fill(Oldest);
        MigrationReport report = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.Moved, Current, null), (report.Result, report.Folder, report.Notice));
        Assert.False(Directory.Exists(Oldest));
        Assert.False(Directory.Exists(Earlier));
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "draft.txt")));
        Assert.Equal(FolderMigration.None, StudioFolder.Migrate(local, Calm).Result);   // once
    }

    [Fact]
    public void With_stairway_and_studio_app_the_newest_is_taken_over_and_studio_app_is_left_as_it_is()
    {
        Fill(Oldest);
        File.WriteAllText(Path.Combine(Oldest, "stairway-migrated.txt"), "copied by an earlier release");   // the copy studio-app -> stairway of an earlier release
        Fill(Earlier);
        File.WriteAllText(Path.Combine(Earlier, "settings.json"), "{\"stairway\":1}");
        MigrationReport report = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.Moved, Current), (report.Result, report.Folder));
        Assert.Equal("{\"stairway\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Oldest, "settings.json")));   // never deleted, never changed

        MigrationReport later = StudioFolder.Migrate(local, Calm);   // studio-app still there, with the marker of its copy: expected, nothing to say
        Assert.Equal((FolderMigration.BothExist, Current, null), (later.Result, later.Folder, later.Notice));
    }

    [Fact]
    public void A_copy_from_stairway_leaves_the_new_marker_and_never_deletes_the_settings_or_the_recovery_drafts()
    {
        Fill(Earlier);
        MigrationReport copied = StudioFolder.Migrate(local, MoveFails);
        Assert.Equal(FolderMigration.Copied, copied.Result);
        Assert.True(File.Exists(Path.Combine(Earlier, "serendipity-migrated.txt")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Earlier, "settings.json")));
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Earlier, "recovery", "abc", "draft.txt")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "draft.txt")));
    }

    [Fact]
    public void A_running_stairway_keeps_its_folder_and_this_run_reads_the_settings_there()
    {
        Fill(Earlier);
        MigrationReport report = StudioFolder.Migrate(local, new StudioFolder.Hooks(() => true, Directory.Move, null));   // Ample.Stairway.exe of an earlier release runs
        Assert.Equal((FolderMigration.Failed, Earlier), (report.Result, report.Folder));   // the fallback: the old folder, read as it is
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(report.Folder, "settings.json")));
        Assert.False(Directory.Exists(Current));
        report.Lease?.Dispose();
        MigrationReport next = StudioFolder.Migrate(local, Calm);   // the next start takes it over
        Assert.Equal((FolderMigration.Moved, Current), (next.Result, next.Folder));
    }

    [Fact]
    public void Nothing_happens_when_there_is_no_earlier_folder()
    {
        MigrationReport report = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.None, Current, null), (report.Result, report.Folder, report.Notice));
        Assert.False(Directory.Exists(Current));
    }

    [Fact]
    public void The_earlier_folder_is_moved_with_everything_in_it_and_nothing_is_said_about_it()
    {
        Fill(Earlier);
        MigrationReport report = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.Moved, Current, null), (report.Result, report.Folder, report.Notice));
        Assert.False(Directory.Exists(Earlier));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "draft.txt")));
        Assert.Equal(FolderMigration.None, StudioFolder.Migrate(local, Calm).Result);   // once
    }

    [Fact]
    public void When_both_folders_exist_nothing_is_touched_and_the_person_is_told_where_the_earlier_one_is()
    {
        Fill(Earlier);
        Directory.CreateDirectory(Current);
        File.WriteAllText(Path.Combine(Current, "settings.json"), "{\"new\":1}");
        MigrationReport report = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.BothExist, Current), (report.Result, report.Folder));
        Assert.Contains(Earlier, report.Notice, StringComparison.Ordinal);
        Assert.Equal("{\"new\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Earlier, "settings.json")));
    }

    [Fact]
    public void A_copy_keeps_the_earlier_folder_whole_and_leaves_a_note_so_the_two_folders_are_expected_later()
    {
        Fill(Earlier);
        MigrationReport copied = StudioFolder.Migrate(local, MoveFails);
        Assert.Equal((FolderMigration.Copied, Current), (copied.Result, copied.Folder));
        Assert.Contains(Earlier, copied.Notice, StringComparison.Ordinal);
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "draft.txt")));
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Earlier, "recovery", "abc", "draft.txt")));   // nothing was deleted
        Assert.True(File.Exists(Path.Combine(Earlier, StudioFolder.MarkerName)));
        Assert.False(Directory.Exists(Current + ".migrating"));

        MigrationReport later = StudioFolder.Migrate(local, Calm);   // the next start: both folders, as expected
        Assert.Equal((FolderMigration.BothExist, null), (later.Result, later.Notice));
    }

    [Fact]
    public void A_link_in_the_earlier_folder_is_not_followed_not_copied_and_not_removed()
    {
        Fill(Earlier);
        string outside = Path.Combine(local, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "other.txt"), "somebody else's file");
        string link = Path.Combine(Earlier, "linked");
        TestLinks.Folder(link, outside);   // a junction on Windows, a symbolic link elsewhere (#2523)

        MigrationReport report = StudioFolder.Migrate(local, MoveFails);
        Assert.Equal(FolderMigration.Copied, report.Result);
        Assert.Contains("link", report.Notice, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Current, "linked")));   // not copied, not followed
        Assert.True(Directory.Exists(link));                                // still where it was
        Assert.Equal("somebody else's file", File.ReadAllText(Path.Combine(outside, "other.txt")));   // and its target was never touched
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Earlier, "recovery", "abc", "draft.txt")));
    }

    [Fact]
    public void A_failed_migration_uses_the_earlier_folder_so_nothing_is_split_and_the_next_start_takes_it_over()
    {
        Fill(Earlier);
        FileStream held = new(Path.Combine(Earlier, "settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        MigrationReport failedRun;
        try
        {
            MigrationReport failed = failedRun = StudioFolder.Migrate(local, Calm);
            Assert.Equal((FolderMigration.Failed, Earlier), (failed.Result, failed.Folder));   // the earlier folder is the one in use
            Assert.Contains("next time", failed.Notice, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Current));
            Assert.False(Directory.Exists(Current + ".migrating"));
            File.WriteAllText(Path.Combine(failed.Folder, "recovery", "abc", "newer.txt"), "saved after the failure");   // what Serendipity does while it runs
        }
        finally
        {
            held.Dispose();
        }

        failedRun.Lease?.Dispose();   // the first Serendipity ends
        MigrationReport next = StudioFolder.Migrate(local, Calm);   // the lock is gone: the second start moves it, with what was saved meanwhile
        Assert.Equal((FolderMigration.Moved, Current), (next.Result, next.Folder));
        Assert.Equal("saved after the failure", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "newer.txt")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
    }

    [Fact]
    public void An_earlier_studio_that_still_runs_stops_the_migration_until_it_is_closed()
    {
        Fill(Earlier);
        StudioFolder.Hooks running = new(() => true, Directory.Move, null);
        MigrationReport blocked = StudioFolder.Migrate(local, running);
        Assert.Equal((FolderMigration.Failed, Earlier), (blocked.Result, blocked.Folder));
        Assert.Contains("still runs", blocked.Notice, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Earlier));
        Assert.False(Directory.Exists(Current));
        blocked.Lease?.Dispose();
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);
    }

    [Fact]
    public void A_file_that_changes_while_it_is_copied_is_not_a_consistent_copy_and_leaves_everything_as_it_was()
    {
        Fill(Earlier);
        StudioFolder.Hooks writer = new(() => false, (_, _) => throw new IOException("in use"),
            () => File.WriteAllText(Path.Combine(Earlier, "settings.json"), "{\"a\":2,\"written\":\"while copying\"}"));   // an earlier Studio saves in the middle
        MigrationReport report = StudioFolder.Migrate(local, writer);
        Assert.Equal((FolderMigration.Failed, Earlier), (report.Result, report.Folder));
        Assert.Contains("changed while it was copied", report.Notice, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Current));
        Assert.False(Directory.Exists(Current + ".migrating"));
        Assert.Contains("while copying", File.ReadAllText(Path.Combine(Earlier, "settings.json")), StringComparison.Ordinal);
        report.Lease?.Dispose();
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);   // when it is quiet, the next start moves the newer file
        Assert.Contains("while copying", File.ReadAllText(Path.Combine(Current, "settings.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_serendipity_that_stays_in_the_earlier_folder_keeps_every_other_start_out_of_it_until_it_lets_go()
    {
        Fill(Earlier);
        FileStream held = new(Path.Combine(Earlier, "settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        MigrationReport a;
        try { a = StudioFolder.Migrate(local, Calm); }   // A starts, cannot take the folder over, and works in the earlier one
        finally { held.Dispose(); }   // the cause of the failure is gone, A is still running
        Assert.Equal((FolderMigration.Failed, Earlier), (a.Result, a.Folder));
        Assert.NotNull(a.Lease);

        File.WriteAllText(Path.Combine(Earlier, "recovery", "abc", "from-a-1.txt"), "A saves");
        MigrationReport b = StudioFolder.Migrate(local, Calm);   // B starts: the folder is free of locks, but A uses it
        Assert.Equal((FolderMigration.Failed, Earlier), (b.Result, b.Folder));
        Assert.Contains("still using", b.Notice, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Current));
        File.WriteAllText(Path.Combine(Earlier, "recovery", "abc", "from-a-2.txt"), "A saves again, where it always saved");   // nothing moved under A

        a.Lease!.Dispose();   // A ends; B still works in the earlier folder
        MigrationReport c = StudioFolder.Migrate(local, Calm);
        Assert.Equal(FolderMigration.Failed, c.Result);
        Assert.False(Directory.Exists(Current));

        b.Lease!.Dispose();   // B ends too
        c.Lease?.Dispose();
        MigrationReport d = StudioFolder.Migrate(local, Calm);   // the next start takes it over, with everything that A saved
        Assert.Equal((FolderMigration.Moved, Current), (d.Result, d.Folder));
        Assert.Equal("A saves", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "from-a-1.txt")));
        Assert.Equal("A saves again, where it always saved", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "from-a-2.txt")));
        Assert.False(Directory.Exists(Earlier));
    }

    [Fact]
    public void A_lease_file_that_a_process_left_behind_is_no_lease_and_is_cleaned_up()
    {
        Fill(Earlier);
        Directory.CreateDirectory(FolderLease.FolderOf(local));
        string stale = Path.Combine(FolderLease.FolderOf(local), "left-behind.lease");
        File.WriteAllText(stale, string.Empty);   // what a crash leaves: a file that nobody holds open
        Assert.False(FolderLease.InUse(local));
        Assert.False(File.Exists(stale));
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);
    }

    [PwshFact("the other process is a PowerShell 7 script that holds a file")]
    public void A_lease_held_by_another_process_keeps_the_folder_and_ends_with_that_process()
    {
        Fill(Earlier);
        string path = Path.Combine(FolderLease.FolderOf(local), "other-process.lease");
        Directory.CreateDirectory(FolderLease.FolderOf(local));
        using (System.Diagnostics.Process? child = HoldInAnotherProcess(
            "param($path)", "$f = [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None')", "'held'", path))
        {
            Assert.NotNull(child);   // PwshFact checked that PowerShell 7 can start
            try
            {
                Assert.Equal("held", child.StandardOutput.ReadLine());
                MigrationReport other = StudioFolder.Migrate(local, Calm);
                Assert.Equal((FolderMigration.Failed, Earlier), (other.Result, other.Folder));
                Assert.Contains("still using", other.Notice, StringComparison.Ordinal);
                other.Lease?.Dispose();
                Assert.True(Directory.Exists(Earlier));
            }
            finally
            {
                child.Kill(entireProcessTree: true);   // the process ends without letting go
                child.WaitForExit();
            }
        }

        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);   // the system closed its file: the next start takes the folder
    }

    [Fact]
    public void A_start_that_cannot_make_a_lease_file_is_still_marked_and_no_later_start_moves_the_folder_under_it()
    {
        Fill(Earlier);
        File.WriteAllText(FolderLease.FolderOf(local), "a file where the lease folder should be");   // no lease file can be made
        MigrationReport a = StudioFolder.Migrate(local, new StudioFolder.Hooks(() => true, Directory.Move, null));   // an earlier Studio runs: A stays in the earlier folder
        Assert.Equal((FolderMigration.Failed, Earlier), (a.Result, a.Folder));
        Assert.NotNull(a.Lease);   // the marker stands in for the file
        Assert.DoesNotContain("could not mark", a.Notice, StringComparison.Ordinal);
        Assert.True(FolderLease.InUse(local));

        MigrationReport b = StudioFolder.Migrate(local, Calm);   // B finds no other program by name (a renamed program), the folder is free of locks, but A uses it
        Assert.Equal((FolderMigration.Failed, Earlier), (b.Result, b.Folder));
        Assert.Contains("still using", b.Notice, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Earlier));
        Assert.False(Directory.Exists(Current));

        a.Lease!.Dispose();
        b.Lease!.Dispose();
        Assert.False(FolderLease.InUse(local));   // the marker is gone with its holders
        File.Delete(FolderLease.FolderOf(local));
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(Current, "settings.json")));
    }

    [PwshFact("the other process is a PowerShell 7 script that holds a file")]
    public void A_marker_held_by_another_process_keeps_the_folder_and_ends_with_that_process()
    {
        Fill(Earlier);
        File.WriteAllText(FolderLease.FolderOf(local), "a file where the lease folder should be");
        using (System.Diagnostics.Process? child = HoldInAnotherProcess(
            "param($name)", "$e = [Threading.EventWaitHandle]::new($false, 'ManualReset', $name)", "'held'", FolderLease.MarkerNames(local)[0]))
        {
            Assert.NotNull(child);   // PwshFact checked that PowerShell 7 can start
            try
            {
                Assert.Equal("held", child.StandardOutput.ReadLine());
                MigrationReport other = StudioFolder.Migrate(local, Calm);
                Assert.Equal((FolderMigration.Failed, Earlier), (other.Result, other.Folder));
                Assert.Contains("still using", other.Notice, StringComparison.Ordinal);
                other.Lease?.Dispose();
                Assert.True(Directory.Exists(Earlier));
            }
            finally
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
            }
        }

        File.Delete(FolderLease.FolderOf(local));
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);   // the system closed its marker
    }

    [Fact]
    public void There_is_no_limit_to_the_instances_that_work_in_the_earlier_folder_and_the_last_one_still_counts()
    {
        Fill(Earlier);
        List<FolderLease> held = [];
        for (int i = 0; i < 12; i++) held.Add(FolderLease.Acquire(local)!);   // a dozen Serendipity instances work in the earlier folder
        Assert.DoesNotContain(null, held);
        for (int i = 0; i < 11; i++) held[i].Dispose();   // all but the last one end
        MigrationReport blocked = StudioFolder.Migrate(local, Calm);   // a start now: the one that stayed is still using the folder
        Assert.Equal((FolderMigration.Failed, Earlier), (blocked.Result, blocked.Folder));
        Assert.True(Directory.Exists(Earlier));
        Assert.False(Directory.Exists(Current));
        blocked.Lease?.Dispose();
        held[11].Dispose();
        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);
    }

    [Fact]
    public void A_start_that_gives_up_waiting_while_a_copy_runs_is_seen_by_the_copy_which_then_leaves_the_earlier_folder_alone()
    {
        Fill(Earlier);
        MigrationReport? waiter = null;
        StudioFolder.Hooks copying = new(() => false, (_, _) => throw new IOException("in use"), null)
        {
            // B starts after A's copy was checked and before A makes it the folder; B waits for A's turn, gives up, takes its lease and writes
            BeforeCommit = () =>
            {
                waiter = OtherInstance();
                File.WriteAllText(Path.Combine(Earlier, "recovery", "abc", "from-b.txt"), "B saves after A's last check");
            },
        };
        MigrationReport a = StudioFolder.Migrate(local, copying);
        Assert.NotNull(waiter);
        Assert.Equal((FolderMigration.Failed, Earlier), (waiter!.Result, waiter.Folder));   // B works in the earlier folder, under a lease
        Assert.Equal((FolderMigration.Failed, Earlier), (a.Result, a.Folder));              // A saw the lease: it did not make the copy the folder
        Assert.Contains("while it was copied", a.Notice, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Current));
        Assert.False(Directory.Exists(Current + ".migrating"));
        Assert.Equal("B saves after A's last check", File.ReadAllText(Path.Combine(Earlier, "recovery", "abc", "from-b.txt")));   // nothing was lost or split

        a.Lease!.Dispose();
        waiter.Lease!.Dispose();
        MigrationReport next = StudioFolder.Migrate(local, Calm);
        Assert.Equal((FolderMigration.Moved, Current), (next.Result, next.Folder));
        Assert.Equal("B saves after A's last check", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "from-b.txt")));
    }

    [Fact]
    public void A_start_that_gives_up_waiting_after_the_copy_became_the_folder_uses_the_new_folder_and_takes_no_lease()
    {
        Fill(Earlier);
        MigrationReport? waiter = null;
        StudioFolder.Hooks copying = new(() => false, (_, _) => throw new IOException("in use"), null)
        {
            AfterCommit = () => waiter = OtherInstance(),
        };
        MigrationReport a = StudioFolder.Migrate(local, copying);
        Assert.Equal((FolderMigration.Copied, Current), (a.Result, a.Folder));
        Assert.NotNull(waiter);
        Assert.Equal((FolderMigration.BothExist, Current), (waiter!.Result, waiter.Folder));   // B and A work in the same, new folder
        Assert.Null(waiter.Lease);
        Assert.False(FolderLease.InUse(local));
    }

    [PwshFact("the other process is a PowerShell 7 script that holds a file")]
    public void A_migration_held_by_another_process_past_the_timeout_leaves_a_late_start_in_the_earlier_folder_under_a_lease()
    {
        Fill(Earlier);
        using (System.Diagnostics.Process? child = HoldInAnotherProcess(
            "param($name)", "$m = [Threading.Mutex]::new($false, $name); $null = $m.WaitOne(0)", "'held'", StudioFolder.TurnName(local)))
        {
            Assert.NotNull(child);   // PwshFact checked that PowerShell 7 can start
            try
            {
                Assert.Equal("held", child.StandardOutput.ReadLine());   // the other Serendipity is in the middle of taking the folder over
                MigrationReport late = StudioFolder.Migrate(local, new StudioFolder.Hooks(() => false, Directory.Move, null) { TurnTimeout = TimeSpan.FromMilliseconds(200) });
                Assert.Equal((FolderMigration.Failed, Earlier), (late.Result, late.Folder));
                Assert.NotNull(late.Lease);
                Assert.True(FolderLease.InUse(local));   // the other one will see it before it moves anything
                late.Lease!.Dispose();
            }
            finally
            {
                child.Kill(entireProcessTree: true);
                child.WaitForExit();
            }
        }

        Assert.Equal(FolderMigration.Moved, StudioFolder.Migrate(local, Calm).Result);   // the holder ended (its mutex is abandoned): the next start goes on
    }

    // another Serendipity that starts while one is taking the folder over and gives up waiting after a moment; it runs on a thread of its own (a mutex is not a lock to the thread that owns it)
    private MigrationReport OtherInstance()
    {
        MigrationReport? report = null;
        Thread thread = new(() => report = StudioFolder.Migrate(local, new StudioFolder.Hooks(() => false, Directory.Move, null) { TurnTimeout = TimeSpan.FromMilliseconds(100) }));
        thread.Start();   // a real thread: a task that is waited for may run on the waiting thread, which owns the mutex
        thread.Join();
        return report!;
    }

    // starts a PowerShell 7 that runs the given lines, writes one line to its output, and then waits; null when there is none (the caller returns: the case cannot be made here)
    private System.Diagnostics.Process? HoldInAnotherProcess(string parameter, string hold, string line, string argument)
    {
        string script = Path.Combine(local, "hold-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(script, string.Join(Environment.NewLine, parameter, hold, line, "[Console]::Out.Flush()", "Start-Sleep -Seconds 600"));
        System.Diagnostics.ProcessStartInfo info = new("pwsh") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string item in new[] { "-NoProfile", "-NonInteractive", "-File", script, argument }) info.ArgumentList.Add(item);
        try { return System.Diagnostics.Process.Start(info); }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    [Fact]
    public async Task Two_instances_that_start_together_take_turns_and_one_takes_the_folder_over()
    {
        Fill(Earlier);
        using ManualResetEventSlim go = new(false);
        Task<MigrationReport> Run() => Task.Run(() => { go.Wait(); return StudioFolder.Migrate(local, MoveFails); });
        Task<MigrationReport>[] both = [Run(), Run()];
        go.Set();
        MigrationReport[] reports = await Task.WhenAll(both);
        Assert.Equal(1, reports.Count(r => r.Result == FolderMigration.Copied));
        Assert.DoesNotContain(reports, r => r.Result == FolderMigration.Failed);
        Assert.Equal("draft", File.ReadAllText(Path.Combine(Current, "recovery", "abc", "draft.txt")));
        Assert.False(Directory.Exists(Current + ".migrating"));
    }
}
