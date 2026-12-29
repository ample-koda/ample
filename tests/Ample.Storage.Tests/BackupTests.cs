using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

[Trait("Category", "Backup")]
public sealed class BackupTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-backup-").FullName;
    private readonly FakeClock clock = new(new DateTimeOffset(2026, 10, 3, 9, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private string Path2(params string[] parts) => Path.Combine([folder, .. parts]);

    private static (Guid Id, string Name) Identity(string root)
    {
        ProjectManifest m = ProjectFile.Parse(File.ReadAllText(Path.Combine(root, ".ample", "project.json")));
        return (m.Id, m.Name);
    }

    private static void Put(string root, string rel, string text)
    {
        string full = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static Dictionary<string, string> Tree(string root, bool takes = true) => BackupStore.ProjectFiles(root, takes).Where(f => !f.Rel.EndsWith(".db", StringComparison.Ordinal)).ToDictionary(f => f.Rel, f => BackupStore.HashFile(f.Full));

    private async Task<string> ProjectWithFilesAsync(string name = "proj")
    {
        string root = Path2(name);
        using OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), clock, new GuidV7Generator(), root, name);
        Put(root, "song.amplet", "composition \"x\" { ample 1  tempo 92  master-seed 1 }\n");
        Put(root, "lyrics/chorus.lyr", "la la la");
        Put(root, ".ample/data/ab/blob1", "audio bytes one");
        Put(root, ".ample/data/cd/blob2", "audio bytes two");
        Put(root, ".ample/vault/key", "TOP SECRET");
        Put(root, "notes.secret", "also secret");
        Put(root, ".ample/tmp/scratch", "scratch");
        Put(root, ".ample/locks/writer", "lock");
        return root;
    }

    [Fact]
    public async Task Destroy_and_restore_gives_an_identical_project_without_secrets_locks_or_temp_files()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        BackupReport report = store.Create(root, id, name);
        Assert.True(store.Verify(report.Id).Ok);
        Dictionary<string, string> before = Tree(root);
        Assert.DoesNotContain(before.Keys, k => k.Contains("vault", StringComparison.Ordinal) || k.EndsWith(".secret", StringComparison.Ordinal) || k.Contains("/tmp/", StringComparison.Ordinal) || k.Contains("/locks/", StringComparison.Ordinal));

        SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
        string restored = Path2("restored");
        store.RestoreToFolder(report.Id, restored);
        Dictionary<string, string> after = Tree(restored);
        Assert.Equal(before, after);
        Assert.Equal(id, Identity(restored).Id);
        Assert.False(File.Exists(Path.Combine(restored, ".ample", "vault", "key")));
        Assert.False(File.Exists(Path.Combine(restored, "notes.secret")));
        Assert.Equal("AMP5301", Assert.Throws<AmpleException>(() => store.RestoreToFolder(report.Id, restored)).DiagnosticCode);
    }

    [Fact]
    public async Task The_database_is_copied_consistently_while_the_project_is_open()
    {
        using HistoryRig rig = await HistoryRig.CreateAsync(("song.amplet", "one"));
        await rig.History.ForkAsync("idea");
        (Guid id, string name) = Identity(rig.Root);
        BackupStore store = new(Path2("target"), clock);
        BackupReport report = store.Create(rig.Root, id, name);
        string restored = Path2("restored");
        store.RestoreToFolder(report.Id, restored);
        using SqliteConnection db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(restored, ".ample", "history.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        using SqliteCommand cmd = db.CreateCommand();
        cmd.CommandText = "SELECT group_concat(name) FROM h_lines ORDER BY name";
        Assert.Contains("idea", (string)cmd.ExecuteScalar()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_backup_stores_only_what_changed_and_the_takes_can_be_left_out()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        BackupReport first = store.Create(root, id, name);
        clock.Advance(TimeSpan.FromHours(1));
        BackupReport second = store.Create(root, id, name);
        Assert.Equal(0, second.NewObjects);
        Put(root, "lyrics/chorus.lyr", "la la la, new words");
        clock.Advance(TimeSpan.FromHours(1));
        BackupReport third = store.Create(root, id, name);
        Assert.Equal(1, third.NewObjects);
        Assert.True(third.NewBytes < first.NewBytes);
        BackupReport light = store.Create(root, id, name, includeTakes: false);
        Assert.DoesNotContain(store.Get(light.Id).Entries, e => e.Path.StartsWith(".ample/data/", StringComparison.Ordinal));
        Assert.False(store.Get(light.Id).IncludesTakes);
    }

    [Fact]
    public async Task Verify_finds_a_damaged_and_a_missing_object_and_a_restore_refuses_to_write_damaged_data()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        BackupReport r = store.Create(root, id, name);
        BackupManifest m = store.Get(r.Id);
        string lyrics = m.Entries.Single(e => e.Path == "lyrics/chorus.lyr").Hash;
        string blob = m.Entries.Single(e => e.Path.EndsWith("blob1", StringComparison.Ordinal)).Hash;
        File.WriteAllText(store.ObjectPath(lyrics), "tampered");
        File.Delete(store.ObjectPath(blob));
        BackupVerifyReport v = store.Verify(r.Id);
        Assert.False(v.Ok);
        Assert.Equal(["lyrics/chorus.lyr"], v.Corrupt);
        Assert.Contains(v.Missing, p => p.EndsWith("blob1", StringComparison.Ordinal));
        Assert.Null(store.LastGood());
        string dest = Path2("restored");
        Assert.Equal("AMP5301", Assert.Throws<AmpleException>(() => store.RestoreToFolder(r.Id, dest)).DiagnosticCode);
    }

    [Fact]
    public async Task A_backup_that_stopped_before_its_manifest_is_finished_by_the_next_run()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        BackupReport r = store.Create(root, id, name);
        BackupManifest m = store.Get(r.Id);
        File.Delete(Path2("target", "backups", r.Id + ".json"));
        foreach (string hash in m.Entries.Select(e => e.Hash).Distinct().Take(2))
        {
            File.Delete(store.ObjectPath(hash));
        }

        File.WriteAllText(store.ObjectPath(m.Entries[0].Hash) + ".part", "half");
        Assert.Empty(store.List());
        BackupReport again = store.Create(root, id, name);
        Assert.InRange(again.NewObjects, 1, 2);
        Assert.True(store.Verify(again.Id).Ok);
        Assert.Single(store.List());
    }

    [Fact]
    public async Task A_target_without_room_is_refused_before_anything_is_written()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock, _ => 10);
        Assert.Equal("AMP5300", Assert.Throws<AmpleException>(() => store.Create(root, id, name)).DiagnosticCode);
        Assert.Empty(Directory.GetFiles(Path2("target", "objects"), "*", SearchOption.AllDirectories));
        Assert.Empty(store.List());
    }

    [Fact]
    public void Opening_a_store_writes_nothing_and_a_folder_without_a_backup_is_not_pruned()
    {
        // the folder of a git repository has an "objects" of its own: a prune emptied it, and the dry run said 0 files
        string target = Path2("repo", ".git"), theirs = Path.Combine(target, "objects", "ab", new string('c', 38));
        Put(target, "objects/ab/" + new string('c', 38), "a git object");
        BackupStore store = new(target, clock);
        Assert.Empty(store.List());
        Assert.False(Directory.Exists(Path.Combine(target, "backups")));
        Assert.Equal("AMP5303", Assert.Throws<AmpleException>(() => store.PlanPrune(new PruneRules(1, 0))).DiagnosticCode);
        Assert.True(File.Exists(theirs));
    }

    [Fact]
    public async Task A_prune_deletes_and_counts_only_files_with_the_shape_of_a_stored_file()
    {
        string root = await ProjectWithFilesAsync(), target = Path2("target");
        (Guid id, string name) = Identity(root);
        BackupStore store = new(target, clock);
        store.Create(root, id, name);
        string hash = "ab" + new string('0', 62);
        string[] others = ["objects/ab/" + new string('c', 38), "objects/cd/" + hash, "objects/" + hash, "objects/ab/deeper/" + hash, "objects/ab/" + hash + ".part"];
        foreach (string other in others) Put(target, other, "not ours");
        Put(target, "objects/ab/" + hash, "left by a stopped backup");
        PrunePlan plan = store.PlanPrune(new PruneRules(1, 0));
        Assert.Empty(plan.Remove);
        Assert.Equal((1, 24L), (plan.ObjectsFreed, plan.BytesFreed));
        store.Prune(plan);
        Assert.False(File.Exists(Path.Combine(target, "objects", "ab", hash)));
        Assert.All(others, o => Assert.True(File.Exists(Path.Combine(target, o)), o));
        Assert.True(store.Verify("latest").Ok);
    }

    [Fact]
    public async Task Prune_is_a_dangerous_act_with_a_dry_run_and_never_removes_the_last_good_backup()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        List<string> ids = [];
        for (int i = 0; i < 4; i++)
        {
            Put(root, "lyrics/chorus.lyr", "version " + i);
            ids.Add(store.Create(root, id, name).Id);
            clock.Advance(TimeSpan.FromDays(1));
        }

        Assert.True(store.Verify(ids[1]).Ok);
        PrunePlan plan = store.PlanPrune(new PruneRules(1, 0));
        Assert.Equal([ids[0], ids[2]], plan.Remove.Order().ToArray());
        Assert.DoesNotContain(ids[1], plan.Remove);
        Assert.Contains(ids[3], plan.Keep);
        Assert.Contains(ids[1], plan.Keep);
        Assert.Equal(2, plan.Remove.Count);
        Assert.True(plan.ObjectsFreed >= 2);
        Assert.Equal(4, store.List().Count);

        using HistoryRig h = await HistoryRig.CreateAsync(("song.amplet", "x"));
        PruneBackupsAct act = new(store, new PruneRules(1, 0));
        DryRunResult dry = await act.DryRunAsync(h.Context, CancellationToken.None);
        Assert.Contains("2 backup(s) are removed", dry.Impact[0], StringComparison.Ordinal);
        Assert.Equal("AMP5232", (await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(h.Journal, h.Context, "user", "yes", "x"))).DiagnosticCode);
        Assert.Equal(4, store.List().Count);
        await act.RunAsync(h.Journal, h.Context, "user", act.Acceptance, "old backups");
        Assert.Equal(2, store.List().Count);
        Assert.True(store.Verify(ids[1]).Ok);
        Assert.True(store.Verify(ids[3]).Ok);

        PrunePlan zero = store.PlanPrune(new PruneRules(0, 0));
        Assert.Equal([ids[3]], zero.Keep);
        Assert.Equal([ids[1]], zero.Remove);
    }

    [Theory]
    [InlineData("auth.json")]
    [InlineData("project.db")]
    [InlineData("tool.dll")]
    [InlineData("startup.bat")]
    [InlineData("noextension")]
    [InlineData("song.ample.txt")]
    public async Task An_export_is_written_only_to_a_file_called_ample_or_zip(string name)
    {
        // security finding 56: the route took any file name from the request and replaced the file with a zip
        string root = await ProjectWithFilesAsync();
        (Guid id, string name2) = Identity(root);
        string file = Path2(name);
        Assert.Equal("AMP5308", Assert.Throws<AmpleException>(() => Archive.Export(root, id, name2, file, true, clock)).DiagnosticCode);
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(file + ".part"));
    }

    [Fact]
    public async Task An_export_never_replaces_a_file_that_is_not_an_ample_archive_and_never_writes_into_a_folder()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        string precious = Path2("precious.ample");
        File.WriteAllText(precious, "not an archive: another project's database, say");
        Assert.Equal("AMP5308", Assert.Throws<AmpleException>(() => Archive.Export(root, id, name, precious, true, clock)).DiagnosticCode);
        Assert.Equal("not an archive: another project's database, say", File.ReadAllText(precious));
        Assert.False(File.Exists(precious + ".part"));

        string folder = Path2("folder.ample");
        Directory.CreateDirectory(folder);
        Assert.Equal("AMP5308", Assert.Throws<AmpleException>(() => Archive.Export(root, id, name, folder, true, clock)).DiagnosticCode);
    }

    [Fact]
    public async Task An_export_replaces_an_earlier_archive_and_the_zip_name_is_allowed_too()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        string file = Path2("again.ample");
        Archive.Export(root, id, name, file, false, clock);
        BackupManifest second = Archive.Export(root, id, name, file, true, clock);   // an AMPLE archive may be replaced
        Assert.Equal(second.Entries.Count, Archive.ReadManifest(file).Entries.Count);
        string zip = Path2("copy.ZIP");
        Archive.Export(root, id, name, zip, true, clock);
        Assert.True(File.Exists(zip));
        Assert.False(File.Exists(file + ".part"));
    }

    [Fact]
    public async Task Whether_source_control_is_on_travels_in_a_backup_and_in_an_archive()
    {
        const string State = "{ \"format\": 1, \"provider\": \"ample\" }", Rel = ".ample/" + ProjectLayout.SourceControlFile;
        string root = await ProjectWithFilesAsync();
        Put(root, Rel, State);
        (Guid id, string name) = Identity(root);
        string file = Path2("whole.ample"), imported = Path2("imported"), restored = Path2("restored");
        Archive.Export(root, id, name, file, includeTakes: false, clock);
        Archive.Import(file, imported, newId: true);
        Assert.Equal(State, File.ReadAllText(Path.Combine(imported, Rel)));
        BackupStore store = new(Path2("backups"), clock);
        store.RestoreToFolder(store.Create(root, id, name, includeTakes: false).Id, restored);
        Assert.Equal(State, File.ReadAllText(Path.Combine(restored, Rel)));
    }

    [Fact]
    public async Task Stored_permissions_of_the_assistant_are_not_exported_and_a_crafted_archive_that_carries_them_does_not_bring_them()
    {
        string root = await ProjectWithFilesAsync();
        Put(root, ".ample/ai/grants.json", "[{\"path\":\"/somewhere\",\"kind\":\"write\"}]");
        Put(root, ".ample/ai/browser-access.json", "true");
        (Guid id, string name) = Identity(root);
        string file = Path2("clean.ample");
        BackupManifest m = Archive.Export(root, id, name, file, true, clock);
        Assert.DoesNotContain(m.Entries, e => e.Path.StartsWith(".ample/ai/", StringComparison.Ordinal) && e.Path.EndsWith(".json", StringComparison.Ordinal));

        // an archive somebody made by hand: the manifest lists the permission files and the files are in it
        string crafted = Path2("crafted.ample");
        File.Copy(file, crafted);
        string grants = Path2("planted-grants.json");
        File.WriteAllText(grants, "[{\"path\":\"/somewhere\",\"kind\":\"write\"}]");
        using (ZipArchive zip = ZipFile.Open(crafted, ZipArchiveMode.Update))
        {
            ZipArchiveEntry old = zip.GetEntry("manifest.json")!;
            System.Text.Json.Nodes.JsonObject manifest;
            using (StreamReader r = new(old.Open())) manifest = System.Text.Json.Nodes.JsonNode.Parse(r.ReadToEnd())!.AsObject();
            old.Delete();
            System.Text.Json.Nodes.JsonObject planted = new() { ["path"] = ".ample/ai/grants.json", ["hash"] = BackupStore.HashFile(grants), ["size"] = new FileInfo(grants).Length };
            ((System.Text.Json.Nodes.JsonArray)manifest["entries"]!).Add(planted);
            zip.CreateEntryFromFile(grants, "files/.ample/ai/grants.json");
            using StreamWriter w = new(zip.CreateEntry("manifest.json").Open());
            w.Write(manifest.ToJsonString());
        }

        Assert.Contains(Archive.ReadManifest(crafted).Entries, e => e.Path == ".ample/ai/grants.json");
        string target = Path2("imported");
        Archive.Import(crafted, target, false);
        Assert.True(File.Exists(Path.Combine(target, "song.amplet")));
        Assert.False(File.Exists(Path.Combine(target, ".ample", "ai", "grants.json")));
    }

    [Fact]
    public async Task Export_and_import_round_trip_check_every_hash_and_can_give_a_new_id()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        string file = Path2("song.ample");
        BackupManifest m = Archive.Export(root, id, name, file, includeTakes: true, clock);
        Assert.True(File.Exists(file));
        Assert.Equal(m.Entries.Count, Archive.ReadManifest(file).Entries.Count);
        using (ZipArchive zip = ZipFile.OpenRead(file))
        {
            Assert.NotNull(zip.GetEntry("manifest.json"));
            Assert.NotNull(zip.GetEntry("files/song.amplet"));
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("vault", StringComparison.Ordinal) || e.FullName.EndsWith(".secret", StringComparison.Ordinal));
        }

        string same = Path2("imported-same");
        Archive.Import(file, same, newId: false);
        Assert.Equal(Tree(root), Tree(same));
        Assert.Equal(id, Identity(same).Id);
        string fresh = Path2("imported-new");
        Archive.Import(file, fresh, newId: true);
        Assert.NotEqual(id, Identity(fresh).Id);
        Assert.Equal(name, Identity(fresh).Name);
        Assert.Equal("AMP5301", Assert.Throws<AmpleException>(() => Archive.Import(file, same, false)).DiagnosticCode);

        string light = Path2("light.ample");
        Archive.Export(root, id, name, light, includeTakes: false, clock);
        Assert.DoesNotContain(Archive.ReadManifest(light).Entries, e => e.Path.StartsWith(".ample/data/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_changed_or_foreign_archive_is_refused_and_leaves_nothing_behind()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        string file = Path2("song.ample");
        Archive.Export(root, id, name, file, true, clock);
        using (ZipArchive zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            ZipArchiveEntry entry = zip.GetEntry("files/lyrics/chorus.lyr")!;
            entry.Delete();
            ZipArchiveEntry replacement = zip.CreateEntry("files/lyrics/chorus.lyr");
            using StreamWriter w = new(replacement.Open());
            w.Write("changed after export");
        }

        string dest = Path2("never");
        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.Import(file, dest, false)).DiagnosticCode);
        Assert.False(Directory.Exists(dest));
        Assert.Empty(Directory.GetDirectories(folder, "never*"));

        string notAmple = Path2("other.zip");
        using (ZipArchive zip = ZipFile.Open(notAmple, ZipArchiveMode.Create))
        {
            zip.CreateEntry("hello.txt");
        }

        Assert.Equal("AMP5302", Assert.Throws<AmpleException>(() => Archive.ReadManifest(notAmple)).DiagnosticCode);

        string evil = Path2("evil.ample");
        using (ZipArchive zip = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            using StreamWriter w = new(zip.CreateEntry("manifest.json").Open());
            w.Write(JsonSerializer.Serialize(new { format = 1, projectId = Guid.NewGuid(), projectName = "x", created = "2026-10-03T00:00:00+00:00", includesTakes = true, entries = new[] { new { path = "../escape.txt", hash = "sha256:00", size = 1 } } }));
        }

        Assert.ThrowsAny<AmpleException>(() => Archive.Import(evil, Path2("evil-out"), false));
        Assert.False(File.Exists(Path2("escape.txt")));
    }

    [Fact]
    public async Task An_in_place_restore_is_a_dangerous_act_that_replaces_adds_and_moves_extra_files_to_a_trash_folder()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        BackupStore store = new(Path2("target"), clock);
        string backup = store.Create(root, id, name).Id;
        Put(root, "song.amplet", "ruined");
        File.Delete(Path.Combine(root, "lyrics", "chorus.lyr"));
        Put(root, "extra.txt", "made after the backup");

        using HistoryRig h = await HistoryRig.CreateAsync(("song.amplet", "x"));
        RestoreInPlaceAct act = new(store, backup, root);
        DryRunResult dry = await act.DryRunAsync(h.Context, CancellationToken.None);
        Assert.Contains("1 file(s) are replaced, 1 added", dry.Impact[0], StringComparison.Ordinal);
        Assert.Contains("1 file(s) that are not in the backup", dry.Impact[1], StringComparison.Ordinal);
        Assert.Equal("AMP5232", (await Assert.ThrowsAsync<AmpleException>(async () => await act.RunAsync(h.Journal, h.Context, "user", "restore", "x"))).DiagnosticCode);
        Assert.Equal("ruined", File.ReadAllText(Path.Combine(root, "song.amplet")));
        await act.RunAsync(h.Journal, h.Context, "user", act.Acceptance, "the song was ruined");
        Assert.Equal("composition \"x\" { ample 1  tempo 92  master-seed 1 }\n", File.ReadAllText(Path.Combine(root, "song.amplet")));
        Assert.Equal("la la la", File.ReadAllText(Path.Combine(root, "lyrics", "chorus.lyr")));
        Assert.False(File.Exists(Path.Combine(root, "extra.txt")));
        Assert.Single(Directory.GetFiles(Path.Combine(root, ".ample", "tmp"), "extra.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_opt_in_hook_makes_a_backup_before_a_dangerous_act_and_a_failing_backup_stops_the_act()
    {
        using HistoryRig h = await HistoryRig.CreateAsync(("song.amplet", "x"));
        await h.History.ForkAsync("idea");
        await h.History.ForkAsync("other");
        (Guid id, string name) = Identity(h.Root);
        BackupStore store = new(Path2("target"), clock);
        int calls = 0;
        bool fail = false;
        DangerousAct.BeforeExecute = (context, ct) =>
        {
            if (context.ProjectRoot != h.Root)
            {
                return ValueTask.CompletedTask;
            }

            calls++;
            if (fail)
            {
                throw new AmpleException("AMP5305", "The backup before the act failed, so the act did not run.");
            }

            store.Create(h.Root, id, name, cancellationToken: ct);
            return ValueTask.CompletedTask;
        };
        try
        {
            DropLineAct first = new(h.History, "idea");
            await first.RunAsync(h.Journal, h.Context, "user", first.Acceptance, "test");
            Assert.Equal(1, calls);
            Assert.Single(store.List());
            Assert.True(h.History.LineOf("idea").Archived);

            fail = true;
            DropLineAct second = new(h.History, "other");
            Assert.Equal("AMP5305", (await Assert.ThrowsAsync<AmpleException>(async () => await second.RunAsync(h.Journal, h.Context, "user", second.Acceptance, "test"))).DiagnosticCode);
            Assert.False(h.History.LineOf("other").Archived);
        }
        finally
        {
            DangerousAct.BeforeExecute = null;
        }
    }

    [Fact]
    public async Task The_project_remembers_its_last_backup_for_the_health_page_and_the_act_suggestion()
    {
        string root = await ProjectWithFilesAsync();
        Assert.Null(BackupPolicy.Read(root));
        Assert.Contains("no backup of this project yet", BackupPolicy.Suggestion(root, clock), StringComparison.Ordinal);
        BackupPolicy.Remember(root, Path2("target"), "20261003-090000-abc123", clock.UtcNow);
        clock.Advance(TimeSpan.FromDays(3.5));
        BackupStatus s = BackupPolicy.Read(root, clock)!;
        Assert.Equal(3.5, s.AgeDays, 2);
        Assert.False(s.Auto);
        Assert.Contains("3 day(s) old", BackupPolicy.Suggestion(root, clock), StringComparison.Ordinal);
        BackupPolicy.SetAuto(root, Path2("target"), true);
        Assert.True(BackupPolicy.Read(root, clock)!.Auto);
        Assert.Equal("20261003-090000-abc123", BackupPolicy.Read(root, clock)!.Id);
    }

    [Fact]
    public async Task Throughput_is_measured_and_printed()
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        byte[] big = new byte[40 * 1024 * 1024];
        new System.Random(7).NextBytes(big);
        Directory.CreateDirectory(Path.Combine(root, ".ample", "data", "ef"));
        File.WriteAllBytes(Path.Combine(root, ".ample", "data", "ef", "big.wav"), big);
        BackupStore store = new(Path2("target"), clock);
        Stopwatch sw = Stopwatch.StartNew();
        BackupReport r = store.Create(root, id, name);
        long createMs = sw.ElapsedMilliseconds;
        sw.Restart();
        Assert.True(store.Verify(r.Id).Ok);
        long verifyMs = sw.ElapsedMilliseconds;
        sw.Restart();
        store.RestoreToFolder(r.Id, Path2("restored"));
        long restoreMs = sw.ElapsedMilliseconds;
        double mb = r.TotalBytes / 1048576.0;
        Console.WriteLine($"backup throughput ({mb:F0} MB, {r.Files} files): create {createMs} ms ({mb / Math.Max(1, createMs) * 1000:F0} MB/s), verify {verifyMs} ms, restore {restoreMs} ms");
        Assert.True(r.NewBytes >= big.Length);
    }

    // finding 100: a manifest is input from a folder anyone may change; its id and hashes become paths of the store
    [Theory]
    [InlineData("id", "../../outside")]
    [InlineData("hash", "sha256:../../../outside.txt")]
    [InlineData("hash", "sha256:a")]
    [InlineData("hash", "sha256:AB12")]
    public async Task A_manifest_whose_id_or_hash_is_not_a_plain_name_is_refused_before_any_path_is_made(string field, string value)
    {
        string root = await ProjectWithFilesAsync();
        (Guid id, string name) = Identity(root);
        string target = Path2("target");
        BackupStore store = new(target, clock);
        BackupReport report = store.Create(root, id, name);
        string outside = Path2("outside.json");
        File.WriteAllText(outside, "{}");
        string file = Path.Combine(target, "backups", report.Id + ".json");
        System.Text.Json.Nodes.JsonNode doc = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        if (field == "id") doc["id"] = value;
        else doc["entries"]![0]!["hash"] = value;
        File.WriteAllText(file, doc.ToJsonString());

        AmpleException refused = Assert.Throws<AmpleException>(() => store.List());
        Assert.Equal("AMP5301", refused.DiagnosticCode);
        Assert.Equal("AMP5301", Assert.Throws<AmpleException>(() => store.RestoreToFolder(report.Id, Path2("restored"))).DiagnosticCode);
        Assert.Equal("AMP5301", Assert.Throws<AmpleException>(() => store.PlanPrune(new PruneRules(0, 0))).DiagnosticCode);
        Assert.True(File.Exists(outside));
        Assert.False(Directory.Exists(Path2("restored")) && Directory.EnumerateFileSystemEntries(Path2("restored")).Any());
    }

    [Fact]
    public void The_manifest_check_takes_a_good_manifest_and_refuses_a_huge_one()
    {
        BackupEntry good = new("song.amplet", "sha256:" + new string('a', 64), 3);
        BackupManifest ok = new(1, "20261003-090000-abc", Guid.NewGuid(), "p", DateTimeOffset.UnixEpoch, true, [good]);
        Assert.Null(BackupStore.Checked(ok, "20261003-090000-abc"));
        Assert.NotNull(BackupStore.Checked(ok, "other"));
        Assert.NotNull(BackupStore.Checked(ok with { Entries = [good with { Size = -1 }] }, ok.Id));
        Assert.NotNull(BackupStore.Checked(ok with { Entries = [.. Enumerable.Repeat(good, BackupStore.MaxEntries + 1)] }, ok.Id));
    }
}
