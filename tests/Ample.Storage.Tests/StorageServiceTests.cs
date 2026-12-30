using Ample.Audio.IO;
using Ample.Storage.Takes;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The protection rules and the clean-up of the takebank.</summary>
[Trait("Category", "Takebank")]
[Collection("Working directory")]
public sealed class StorageServiceTests
{
    private static readonly DateTimeOffset Later = new(2026, 10, 3, 9, 0, 0, TimeSpan.Zero);

    private static StorageService Service(string root, Takebank bank, DateTimeOffset? now = null) =>
        new(bank, root, Path.Combine(root, ".ample", "history.db"), new FakeClock(now ?? Later));

    private static async Task<string> MakeAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan(block, settings));
        TakeRecord take = await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))]);
        return take.TakeId;
    }

    [Fact]
    public async Task The_current_take_of_a_block_is_protected_and_older_ones_are_reclaimable()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await MakeAsync(bank, "block:melody", "{\"v\":1}", "sound one");
            await MakeAsync(bank, "block:melody", "{\"v\":2}", "sound two");
            await MakeAsync(bank, "block:drums", "{\"v\":1}", "sound three");
            IReadOnlyList<StorageTake> takes = Service(root, bank).Classify();
            Assert.Equal(3, takes.Count);
            Assert.Equal(2, takes.Count(t => t.Protected));
            Assert.Single(takes, t => !t.Protected && t.Reason == "superseded");
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_take_named_in_a_source_a_recent_take_and_a_shared_blob_are_never_cleaned_up()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string old = await MakeAsync(bank, "block:melody", "{\"v\":1}", "old sound");
            string newer = await MakeAsync(bank, "block:melody", "{\"v\":2}", "new sound");
            string sameBytes = await MakeAsync(bank, "block:melody", "{\"v\":3}", "old sound");
            IReadOnlyList<StorageTake> before = Service(root, bank).Classify();
            string[] victims = [.. before.Where(t => !t.Protected).Select(t => t.TakeId)];
            Assert.Equal(2, victims.Length);
            Assert.All(victims, v => Assert.True(v == old || v == newer || v == sameBytes));

            // naming the victim in a source (a baked or pinned take) protects it
            File.WriteAllText(Path.Combine(root, "song.amplet"), "# baked: " + string.Join(" ", victims) + "\n");
            Assert.All(Service(root, bank).Classify(), t => Assert.True(t.Protected));

            // inside the keep window the take just before the current one is protected, an older one is not
            File.Delete(Path.Combine(root, "song.amplet"));
            IReadOnlyList<StorageTake> fresh = Service(root, bank, new DateTimeOffset(2026, 10, 2, 9, 5, 0, TimeSpan.Zero)).Classify();
            Assert.Equal(["current", "recent", "superseded"], fresh.Select(t => t.Reason).Order(StringComparer.Ordinal));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    [Trait("Tracker", "P-10")]
    public async Task A_clean_up_leaves_modules_and_their_samples_alone_and_keeps_a_take_that_a_tracker_text_names()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await MakeAsync(bank, "block:t", "{\"v\":1}", "sound one");
            await MakeAsync(bank, "block:t", "{\"v\":2}", "sound two");
            string victim = Assert.Single(Service(root, bank).Plan().TakeIds);
            string trackers = Path.Combine(root, "trackers"), samples = Path.Combine(trackers, "samples");
            Directory.CreateDirectory(samples);
            string text = Path.Combine(trackers, "tune.ampletracker");
            File.WriteAllText(text, "tracker 1\n# made from " + victim + "\n");
            Assert.Empty(Service(root, bank).Plan().TakeIds);

            File.WriteAllText(text, "tracker 1\n");
            byte[] module = [73, 77, 80, 77, 1, 2, 3];
            File.WriteAllBytes(Path.Combine(trackers, "tune.it"), module);
            File.WriteAllBytes(Path.Combine(samples, "kick.wav"), module);
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Assert.Equal(victim, Assert.Single(plan.TakeIds));   // the plan has takes only, never a file of the project
            await service.RunAsync(plan, null, CancellationToken.None);
            Assert.Equal(module, File.ReadAllBytes(Path.Combine(trackers, "tune.it")));
            Assert.Equal(module, File.ReadAllBytes(Path.Combine(samples, "kick.wav")));
            Assert.Equal("tracker 1\n", File.ReadAllText(text));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public void Takes_of_the_last_fifteen_minutes_are_protected_by_default_and_the_setting_round_trips()
    {
        Assert.Equal(15, StorageSettings.Default.KeepMinutes);
        string root = Path.Combine(Path.GetTempPath(), "ample-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        try
        {
            Assert.Equal(15, StorageSettings.Load(root).KeepMinutes);   // no file: the default
            foreach (int minutes in new[] { 0, 15, 60, 240 })
            {
                (StorageSettings.Default with { KeepMinutes = minutes }).Save(root);
                Assert.Equal(minutes, StorageSettings.Load(root).KeepMinutes);
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task A_take_twenty_minutes_old_is_reclaimable_and_one_of_ten_minutes_is_recent()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();   // the takes are made at 09:00 on 2026-10-02
        try
        {
            await MakeAsync(bank, "block:melody", "{\"v\":1}", "sound one");
            await MakeAsync(bank, "block:melody", "{\"v\":2}", "sound two");
            IReadOnlyList<StorageTake> old = Service(root, bank, new DateTimeOffset(2026, 10, 2, 9, 20, 0, TimeSpan.Zero)).Classify();
            Assert.Single(old, t => !t.Protected && t.Reason == "superseded");
            IReadOnlyList<StorageTake> fresh = Service(root, bank, new DateTimeOffset(2026, 10, 2, 9, 10, 0, TimeSpan.Zero)).Classify();
            Assert.All(fresh, t => Assert.True(t.Protected));
            Assert.Contains(fresh, t => t.Reason == "recent");
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public void The_free_space_is_read_from_the_drive_of_the_data_folder_not_from_the_working_folder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-drive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            (long freeAbsolute, long totalAbsolute) = StorageService.DriveSpace(root, Path.Combine(root, "data"));
            Assert.True(totalAbsolute > 0 && freeAbsolute > 0, "a folder that does not exist yet is read at its parent");
            string previous = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = Path.GetPathRoot(Path.GetFullPath(Environment.SystemDirectory.Length > 0 ? Environment.SystemDirectory : root))!;
                (long freeRelative, long totalRelative) = StorageService.DriveSpace(root, Path.Combine("sub", "data"));   // relative: from the project folder
                Assert.Equal(totalAbsolute, totalRelative);
                Assert.True(freeRelative > 0);
            }
            finally
            {
                Environment.CurrentDirectory = previous;
            }

            Assert.Equal((0L, 0L), StorageService.DriveSpace(root, "bad" + (char)0 + "name"));   // a path that cannot be read: no numbers, no exception
            (long freeDeep, long totalDeep) = StorageService.DriveSpace(root, Path.Combine("a", "b", "c", "d"));
            Assert.True(freeDeep == freeAbsolute || Math.Abs(freeDeep - freeAbsolute) < totalDeep, "the drive is found through folders that do not exist");
            if (OperatingSystem.IsWindows()) Assert.Equal((0L, 0L), StorageService.DriveSpace(root, "Q:\\no-such-drive\\data"));   // unknown drive: no numbers (a file name on Linux)
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_relative_data_folder_is_read_from_the_project_folder_not_from_the_working_folder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-rel-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(Path.GetTempPath(), "ample-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        Directory.CreateDirectory(Path.Combine(other, "sub"));
        string previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = other;
            string found = StorageService.ExistingFolder(root, Path.Combine("sub", "data"));
            Assert.Equal(Path.GetFullPath(Path.Combine(root, "sub")), found);   // the project's sub, the nearest existing parent; not the working folder's sub
        }
        finally
        {
            Environment.CurrentDirectory = previous;
            Directory.Delete(root, true);
            Directory.Delete(other, true);
        }
    }

    [SecondVolumeFact]
    public void A_folder_behind_a_junction_in_the_middle_of_the_path_reports_the_volume_it_is_on()
    {
        (DriveInfo here, DriveInfo there, string target) = SecondVolumeFactAttribute.Find()!.Value;
        string temp = Path.GetFullPath(Path.GetTempPath());
        string root = Path.Combine(temp, "ample-junction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string link = Path.Combine(root, "link");
        try
        {
            Assert.True(Junction.TryCreate(link, target), "a junction could not be made");
            // the data folder is a child of the link, so the folder itself is no link: only the call on the folder follows the junction in the middle
            string inside = Directory.EnumerateDirectories(link).FirstOrDefault() ?? link;
            string asked = Path.GetRelativePath(root, inside);
            (long free, long total) = StorageService.DriveSpace(root, asked);
            Assert.True(total > 0);
            Assert.Equal(there.TotalSize, total);   // the volume of the target, not of the project folder
            Assert.NotEqual(here.TotalSize, total);
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);   // the link only, never the target
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task The_lines_of_a_plan_add_up_to_the_bytes_it_frees_also_when_a_kept_take_shares_the_data()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await MakeAsync(bank, "block:melody", "{\"v\":1}", "the same sound");
            await MakeAsync(bank, "block:melody", "{\"v\":2}", "the same sound");
            await MakeAsync(bank, "block:melody", "{\"v\":3}", "another sound");
            StorageCleanPlan plan = Service(root, bank).Plan();
            Assert.Equal(plan.Bytes, plan.ByReason.Sum(l => l.Bytes));
            Assert.Equal(plan.Bytes, plan.ByBlock.Sum(l => l.Bytes));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_clean_up_tombstones_the_take_removes_only_its_own_data_and_can_be_cancelled()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string old = await MakeAsync(bank, "block:melody", "{\"v\":1}", "the old sound");
            string current = await MakeAsync(bank, "block:melody", "{\"v\":2}", "the current sound");
            StorageService service = Service(root, bank);
            StorageCleanPlan plan = service.Plan();
            Assert.Single(plan.TakeIds);
            Assert.True(plan.Bytes > 0);
            string victim = plan.TakeIds[0];
            string survivor = victim == old ? current : old;

            StorageProgress result = await service.RunAsync(plan, null, CancellationToken.None);
            Assert.Equal(plan.Bytes, result.Bytes);
            Assert.True(bank.GetTake(victim).Tombstoned);
            Assert.False(bank.GetTake(survivor).Tombstoned);
            Assert.All(bank.GetTake(survivor).Data, d => Assert.True(bank.DataExists(d.DataId)));
            Assert.All(bank.GetTake(victim).Data, d => Assert.False(bank.DataExists(d.DataId)));
            Assert.Empty(await bank.VerifyAsync(survivor));

            // a second plan has nothing left to do, and a cancelled run does nothing
            Assert.Empty(service.Plan().TakeIds);
            using CancellationTokenSource cancelled = new();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await service.RunAsync(plan, null, cancelled.Token));
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    private static async Task<string> MakeForAsync(Takebank bank, string block, string settings, string sound)
    {
        TakeTicket ticket = await bank.BeginAsync(TakeFixtures.Plan("block:" + block, settings) with { BlockPath = block });
        TakeRecord take = await ticket.CommitAsync([("audio", TakeFixtures.Bytes(sound))]);
        return take.TakeId;
    }

    [Fact]
    public async Task Clearing_a_song_removes_its_current_takes_but_not_other_songs_or_baked_takes()
    {
        // Tools > Clear the takes of this song (owner, 2026-11-27): the current take of the song's blocks goes too, a take named in a source stays
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            string melody = await MakeForAsync(bank, "melody", "{\"v\":1}", "melody sound");
            string drums = await MakeForAsync(bank, "drums", "{\"v\":1}", "drums sound");
            string baked = await MakeForAsync(bank, "pad", "{\"v\":1}", "pad sound");
            string other = await MakeForAsync(bank, "other", "{\"v\":1}", "the other song");
            File.WriteAllText(Path.Combine(root, "song.amplet"), "# baked: " + baked + "\n");
            HashSet<string> song = new(StringComparer.Ordinal) { "melody", "drums", "pad" };
            StorageService service = Service(root, bank);
            Assert.Empty(service.Plan().TakeIds);   // the ordinary clean-up keeps every current take

            StorageCleanPlan plan = service.PlanSong(song);
            Assert.Equal(new[] { drums, melody }.Order(StringComparer.Ordinal), plan.TakeIds);
            Assert.True(plan.Bytes > 0);
            StorageProgress done = await service.RunSongAsync(plan, song, null, CancellationToken.None);
            Assert.Equal(plan.Bytes, done.Bytes);
            Assert.True(bank.GetTake(melody).Tombstoned);
            Assert.True(bank.GetTake(drums).Tombstoned);
            Assert.False(bank.GetTake(baked).Tombstoned);   // baked: named in a source
            Assert.False(bank.GetTake(other).Tombstoned);   // a block of another song
            Assert.All(bank.GetTake(other).Data, d => Assert.True(bank.DataExists(d.DataId)));
            Assert.Empty(service.PlanSong(song).TakeIds);

            // made again (the same plan, the same sound, so the same id): the take is there again and the build cache finds it
            Assert.Equal(melody, await MakeForAsync(bank, "melody", "{\"v\":1}", "melody sound"));
            Assert.False(bank.GetTake(melody).Tombstoned);
            Assert.Equal(melody, bank.FindTakeForPlan(bank.GetTake(melody).PlanId)?.TakeId);
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task The_overview_adds_up_and_the_settings_have_defaults_and_can_be_saved()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        try
        {
            await MakeAsync(bank, "block:melody", "{\"v\":1}", new string((char)120, 4000));
            await MakeAsync(bank, "block:melody", "{\"v\":2}", new string((char)121, 4000));
            StorageService service = Service(root, bank);
            StorageOverview overview = service.Overview();
            Assert.Equal(2, overview.Takes);
            Assert.True(overview.ReclaimableBytes > 0);
            Assert.Equal(overview.DataBytes, overview.ProtectedBytes + overview.ReclaimableBytes);
            Assert.Equal(10, overview.SoftLimitGb);
            Assert.False(overview.OverLimit);

            new StorageSettings(0.000001, 1, 60, null, null, "wav", false).Save(root);
            StorageSettings read = StorageSettings.Load(root);
            Assert.Equal(1, read.KeepSuperseded);
            Assert.Equal("wav", read.Intermediates);
            Assert.False(read.SilenceRuns);
            Assert.True(service.Overview().OverLimit);
            Assert.Empty(service.Plan().TakeIds);   // one older take is kept now
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task A_move_takes_only_files_named_like_data_and_leaves_malformed_names_where_they_are()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string other = Path.Combine(Directory.CreateTempSubdirectory("ample-other-").FullName, "takes");
        try
        {
            string a = await MakeAsync(bank, "block:melody", "{\"v\":1}", new string((char)97, 5000));
            string hex = bank.GetTake(a).Data[0].DataId["sha256:".Length..];
            string folder = Path.Combine(root, ".ample", "data", hex[..2]);
            List<string> stay = [Path.Combine(folder, hex[..63]), Path.Combine(folder, hex + ".bak"), Path.Combine(root, ".ample", "data", "zz", hex)];
            if (!OperatingSystem.IsWindows()) stay.Add(Path.Combine(folder, hex + "\n"));   // a name with a line break needs a file system that allows one: the end anchor must not let it through
            foreach (string path in stay)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                try { File.WriteAllText(path, "not data"); }
                catch (IOException) { /* a name this file system cannot hold cannot be taken either */ }
            }

            StorageProgress moved = await Service(root, bank).MoveAsync(other, null, CancellationToken.None);
            Assert.Equal(1, moved.Done);   // the one well-formed file
            string[] taken = [.. Directory.GetFiles(other, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Select(n => n!)];
            Assert.Equal([hex], taken);
            foreach (string path in stay.Where(File.Exists)) Assert.Equal("not data", File.ReadAllText(path));   // untouched and not copied
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(other)!, true);
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task The_takebank_can_move_to_another_folder_and_back_and_data_is_found_while_it_moves()
    {
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();
        string other = Path.Combine(Directory.CreateTempSubdirectory("ample-other-").FullName, "takes");
        try
        {
            string a = await MakeAsync(bank, "block:melody", "{\"v\":1}", new string((char)97, 5000));
            string dataA = bank.GetTake(a).Data[0].DataId;
            StorageService service = Service(root, bank);
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(root, ".ample", "data"), "*", SearchOption.AllDirectories));
            StorageProgress moved = await service.MoveAsync(other, null, CancellationToken.None);
            Assert.True(moved.Done >= 1, $"done {moved.Done} of {moved.Total}");
            Assert.Empty(Directory.GetFiles(Path.Combine(root, ".ample", "data"), "*", SearchOption.AllDirectories));
            Assert.True(bank.DataExists(dataA));
            Assert.Empty(await bank.VerifyAsync(a));

            // new data goes to the new place
            string b = await MakeAsync(bank, "block:drums", "{\"v\":1}", new string((char)98, 5000));
            // #2531: was Assert.Single(... .Where(_ => false).DefaultIfEmpty("none")), true whatever the folder held
            string projectData = Path.Combine(root, ".ample", "data");
            Assert.Empty(Directory.Exists(projectData) ? Directory.GetFiles(projectData, "*", SearchOption.AllDirectories) : []);
            Assert.Equal(2, Directory.GetFiles(other, "*", SearchOption.AllDirectories).Length);
            Assert.Empty(await bank.VerifyAsync(b));

            // and back into the project
            await service.MoveAsync(null, null, CancellationToken.None);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(root, ".ample", "data"), "*", SearchOption.AllDirectories).Length);
            Assert.Empty(Directory.GetFiles(other, "*", SearchOption.AllDirectories));
            Assert.Null(StorageSettings.Load(root).DataPath);
            Assert.Empty(await bank.VerifyAsync(a));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(other)!, true);
            TakeFixtures.Cleanup(root);
        }
    }

    [Fact]
    public async Task Right_after_several_builds_only_the_current_and_the_previous_take_of_a_block_stay()
    {
        // a fresh project built four times in ten minutes: the keep window must not protect every take (it kept a whole 969 MB takebank)
        (string root, Takebank bank) = await TakeFixtures.NewBankAsync();   // the takes are made at 09:00 on 2026-10-02
        try
        {
            List<string> ids = [];
            for (int v = 1; v <= 4; v++) ids.Add(await MakeAsync(bank, "block:melody", "{\"v\":" + v + "}", "sound " + v));
            IReadOnlyList<StorageTake> takes = Service(root, bank, new DateTimeOffset(2026, 10, 2, 9, 10, 0, TimeSpan.Zero)).Classify();
            Assert.Equal(2, takes.Count(t => t.Protected));
            Assert.Equal(["current", "recent"], takes.Where(t => t.Protected).Select(t => t.Reason).Order(StringComparer.Ordinal));
            Assert.Equal(2, takes.Count(t => !t.Protected && t.Reason == "superseded"));
            Assert.Equal(4, ids.Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            TakeFixtures.Cleanup(root);
        }
    }
}
