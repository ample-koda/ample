using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Backup;
using Ample.Storage.History;
using Ample.Storage.Package;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;
using Microsoft.Data.Sqlite;

namespace Ample.Core.Tests;

/// <summary>
/// Frozen samples of every format AMPLE keeps on disk (issue 2520): a project folder with its takebank (two takes) and a history archive, an
/// export archive (.ample) of it and an .ampletx package, made once by this code and checked in under fixtures/formats/v&lt;N&gt;. Every run opens
/// them with the current code and fails on any difference, so a change that can no longer read an old file is seen the day it is made.
/// To make a new set after a format bump: AMPLE_UPDATE_FORMAT_FIXTURES=1 and run The_samples_are_made_by_the_current_code; the old set stays.
/// </summary>
[Collection("Format fixtures (process-wide environment variable)")]
public sealed class FormatFixtureTests
{
    private const string UpdateVariable = "AMPLE_UPDATE_FORMAT_FIXTURES";
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private static string Formats => Path.Combine(RepoRoot.Folder, "tests", "Ample.Storage.Tests", "fixtures", "formats");

    /// <summary>The version this code writes of each format; a fixture set of exactly these versions must exist.</summary>
    private static Dictionary<string, int> Current() => new(StringComparer.Ordinal)
    {
        ["project"] = ProjectLayout.CurrentFormatVersion,
        ["takebank"] = TakeDatabase.SchemaVersion,
        ["archive"] = Archive.FormatVersion,
        ["ampletx"] = AmpleTx.FormatVersion,
        ["historyArchive"] = HistoryArchive.FormatVersion,
    };

    private static string SetName(Dictionary<string, int> versions) => "v" + string.Join("-", versions.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Value));

    private static IEnumerable<string> Sets() => Directory.EnumerateDirectories(Formats).Order(StringComparer.Ordinal);

    public static TheoryData<string> AllSets()
    {
        TheoryData<string> sets = [];
        foreach (string set in Sets()) sets.Add(Path.GetFileName(set));
        return sets;
    }

    private sealed record Expected(Dictionary<string, int> Versions, string Release, string Made, List<ExpectedTake> Takes, string ArchivedBlob, string ArchivedText,
        int ArchiveEntries, List<ExpectedEntry> Package);

    private sealed record ExpectedTake(string TakeId, string Block, List<string> DataIds);

    private sealed record ExpectedEntry(string Path, string Role, string Sha256);

    private static Expected Read(string set) => JsonSerializer.Deserialize<Expected>(File.ReadAllText(Path.Combine(Formats, set, "expected.json")))!;

    [Fact]
    public void A_sample_set_exists_for_the_versions_this_code_writes()
    {
        // a bump of a format version without its sample fails here: make the new set with AMPLE_UPDATE_FORMAT_FIXTURES=1 and keep the old one
        Dictionary<string, int> now = Current();
        string name = SetName(now);
        Assert.True(Directory.Exists(Path.Combine(Formats, name)), $"no frozen sample set {name} for the current format versions; see FormatFixtureTests");
        Assert.Equal(now, Read(name).Versions);
    }

    [Theory]
    [MemberData(nameof(AllSets))]
    public async Task A_frozen_project_opens_and_its_takes_and_archived_history_read_back(string set)
    {
        Expected expected = Read(set);
        string root = Copy(Path.Combine(Formats, set, "project"));
        try
        {
            using (OpenProject project = await ProjectStore.OpenAsync(new PhysicalFileSystem(), new SystemClock(), root))
            {
                Assert.Equal("history test", project.Manifest.Name);   // the name the sample was made with
            }

            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), root);
            Takebank reader = Takebank.OpenReadOnly(new PhysicalFileSystem(), new SystemClock(), root);
            Assert.Equal(expected.Takes.Count, bank.ListTakes().Count);
            foreach (ExpectedTake take in expected.Takes)
            {
                TakeRecord got = reader.GetTake(take.TakeId);
                Assert.Equal(take.DataIds, got.Data.Select(d => d.DataId));
                foreach (string id in take.DataIds)
                {
                    using Stream data = bank.OpenData(id);
                    Assert.Equal(id, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(data)));   // the bytes are the ones the id names
                }
            }

            string copy = HistoryArchive.Find(root, expected.ArchivedBlob) ?? throw new FileNotFoundException("the archived blob is gone", expected.ArchivedBlob);
            Assert.Equal(expected.ArchivedText, File.ReadAllText(copy));
        }
        finally
        {
            Remove(root);
        }
    }

    // Opening is not all: a history made by an older AMPLE must also take what today's code writes into it (a table that came later is made at the open; a column or
    // a new meaning of one in a table that is there would fail here).
    [Theory]
    [MemberData(nameof(AllSets))]
    public async Task A_frozen_history_takes_a_checkpoint_a_new_branch_a_go_a_merge_and_a_restore(string set)
    {
        string root = Copy(Path.Combine(Formats, set, "project"));
        try
        {
            PhysicalFileSystem fs = new();
            SystemClock clock = new();
            using OpenProject project = await ProjectStore.OpenAsync(fs, clock, root);
            using Ample.Storage.BlackBox.Journal journal = await Ample.Storage.BlackBox.Journal.OpenAsync(fs, clock, root, project.Manifest.Id.ToString("D"));
            Ample.Storage.BlackBox.CommandBus bus = new(journal, new Ample.Storage.BlackBox.CommandContext(fs, root, clock), "test");
            Takebank bank = Takebank.Open(fs, clock, root);
            HistoryService history = await HistoryService.OpenAsync(fs, clock, root, bank, bus);
            int before = history.AllNodes().Count;
            string open = history.CurrentLine;
            string song = Path.Combine(root, "song.amplet");
            string old = await File.ReadAllTextAsync(song);

            await File.WriteAllTextAsync(song, old + "// mine\n");
            NodeInfo mine = await history.CheckpointAsync("mine") ?? throw new InvalidOperationException("no checkpoint");
            await history.ForkAsync("idea-of-today");
            await history.GoAsync("idea-of-today");
            await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "of the idea\n");
            await history.CheckpointAsync("idea");
            await history.GoAsync(open);
            Assert.False(File.Exists(Path.Combine(root, "notes.txt")));
            MergeSides sides = await history.ReadMergeAsync("idea-of-today");
            await history.MergeAsync(sides, new Dictionary<string, string> { ["song.amplet"] = old + "// mine\n", ["notes.txt"] = "of the idea\n" });
            Assert.Equal("of the idea\n", await File.ReadAllTextAsync(Path.Combine(root, "notes.txt")));
            await history.RestoreRevisionAsync(mine.NodeId);
            Assert.False(File.Exists(Path.Combine(root, "notes.txt")));
            Assert.Equal(old + "// mine\n", await File.ReadAllTextAsync(song));

            SqliteConnection.ClearAllPools();
            HistoryService again = await HistoryService.OpenAsync(fs, clock, root, bank, bus);   // as the next start reads it
            Assert.Equal(before + 4, again.AllNodes().Count);   // mine, idea, the merge, the restore
            Assert.False(await again.IsDirtyAsync());
        }
        finally
        {
            Remove(root);
        }
    }

    [Theory]
    [MemberData(nameof(AllSets))]
    public void A_frozen_export_archive_reads_and_imports(string set)
    {
        Expected expected = Read(set);
        string file = Path.Combine(Formats, set, "project.ample");
        BackupManifest manifest = Archive.ReadManifest(file);
        Assert.Equal(expected.Versions["archive"], manifest.Format);
        Assert.Equal(expected.ArchiveEntries, manifest.Entries.Count);
        string folder = Path.Combine(Path.GetTempPath(), "ample-fixture-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            BackupManifest imported = Archive.Import(file, folder, newId: false);   // the import checks every file against its hash
            Assert.Equal(manifest.Entries.Count, imported.Entries.Count);
            Assert.True(File.Exists(Path.Combine(folder, "song.amplet")));
        }
        finally
        {
            Remove(folder);
        }
    }

    [Theory]
    [MemberData(nameof(AllSets))]
    public void A_frozen_package_opens_and_every_entry_has_its_bytes(string set)
    {
        Expected expected = Read(set);
        TxPackage package = TxPackage.Open(Path.Combine(Formats, set, "package.ampletx"));
        Assert.Equal(expected.Versions["ampletx"], package.Version);
        Assert.Equal(expected.Package.Select(e => (e.Path, e.Role)), package.Entries.Select(e => (e.Path, e.Role)));
        foreach (TxEntry entry in package.Entries)
        {
            byte[] bytes = entry.Encoding == "text" ? Encoding.UTF8.GetBytes(package.ReadText(entry)) : package.ReadBytes(entry);
            Assert.Equal(expected.Package.Single(e => e.Path == entry.Path).Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
    }

    [Fact]
    public async Task The_samples_are_made_by_the_current_code()
    {
        // writes a new set only when asked (AMPLE_UPDATE_FORMAT_FIXTURES=1); otherwise it checks that the current set is the one this code would name
        string name = SetName(Current());
        if (Environment.GetEnvironmentVariable(UpdateVariable) != "1")
        {
            Assert.Contains(name, Sets().Select(Path.GetFileName));
            return;   // test-pattern-ok: the writer of the fixtures runs only on request; the check above runs always
        }

        string target = Path.Combine(Formats, name);
        Assert.False(Directory.Exists(target), $"{target} exists: a frozen set is never made again");
        await MakeAsync(target);
    }

    private static async Task MakeAsync(string target)
    {
        HistoryRig r = await HistoryRig.CreateAsync(("song.amplet", "composition \"sample\" { ample 3  tempo 100  master-seed 7 }\n"));
        string blob;
        List<ExpectedTake> takes = [];
        string stage = Path.Combine(Path.GetTempPath(), "ample-fixture-stage-" + Guid.NewGuid().ToString("N"));
        using (r)
        {
            // a dropped line and a clean-up: the clean-up writes the history archive before it removes the blob
            await r.History.ForkAsync("experiment");
            await r.History.GoAsync("experiment");
            r.Write("song.amplet", "composition \"sample\" { ample 3  tempo 120  master-seed 7 }\n");
            await r.History.CheckpointAsync("experiment work");
            await r.History.GoAsync("garage");
            DropLineAct drop = new(r.History, "experiment");
            await drop.RunAsync(r.Journal, r.Context, "user", drop.Acceptance, "done");
            blob = r.History.PlanCleanup().Blobs.Single();
            CleanupAct cleanup = new(r.History);
            await cleanup.RunAsync(r.Journal, r.Context, "user", cleanup.Acceptance, "reclaim");

            foreach ((string block, string sound) in new[] { ("drums", "a short drum take"), ("bass", "a short bass take") })
            {
                TakeRecord take = await (await r.Bank.BeginAsync(TakeFixtures.Plan(block))).CommitAsync([("audio", TakeFixtures.Bytes(sound))]);
                takes.Add(new(take.TakeId, block, [.. take.Data.Select(d => d.DataId)]));
            }

            CopyTree(r.Root, stage, all: true);   // the rig deletes its folder when it is closed; its databases are made whole below
        }

        try
        {
            string archived = File.ReadAllText(HistoryArchive.Find(stage, blob)!);
            SqliteConnection.ClearAllPools();
            foreach (string db in Directory.EnumerateFiles(Path.Combine(stage, ".ample"), "*.db", SearchOption.AllDirectories))
            {
                // one file without a write-ahead log beside it, so the sample is complete as checked in
                using SqliteConnection c = new($"Data Source={db};Pooling=False");
                c.Open();
                using SqliteCommand cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode = DELETE;";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "PRAGMA journal_mode;";
                Assert.Equal("delete", cmd.ExecuteScalar() as string);
            }

            Directory.CreateDirectory(target);
            CopyTree(stage, Path.Combine(target, "project"), all: false);
            ProjectManifest m = ProjectFile.Parse(File.ReadAllText(Path.Combine(stage, ".ample", "project.json")));
            BackupManifest exported = Archive.Export(stage, m.Id, m.Name, Path.Combine(target, "project.ample"), includeTakes: true, new SystemClock());

            List<TxSource> sources =
            [
                new("song.amplet", AmpleTx.Roles.Source, "text/plain", "song.amplet", "song.amplet", Text: File.ReadAllText(Path.Combine(stage, "song.amplet"))),
                new("samples/hit.bin", AmpleTx.Roles.Derived, "application/octet-stream", "hit.bin", "samples/hit.bin", Bytes: [0, 1, 2, 3, 250, 251, 252, 253]),
            ];
            string package = Path.Combine(target, "package.ampletx");
            TxWriter.Write(package, "full", new JsonObject { ["project"] = "format sample" }, sources);
            List<ExpectedEntry> entries = [];
            TxPackage read = TxPackage.Open(package);
            foreach (TxEntry e in read.Entries)
            {
                byte[] bytes = e.Encoding == "text" ? Encoding.UTF8.GetBytes(read.ReadText(e)) : read.ReadBytes(e);
                entries.Add(new(e.Path, e.Role, Convert.ToHexStringLower(SHA256.HashData(bytes))));
            }

            string release = typeof(Takebank).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            Expected expected = new(Current(), release, DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), takes, blob, archived,
                exported.Entries.Count, entries);
            File.WriteAllText(Path.Combine(target, "expected.json"), JsonSerializer.Serialize(expected, Pretty) + "\n");
        }
        finally
        {
            Remove(stage);
        }
    }

    private static void CopyTree(string from, string to, bool all = false)
    {
        foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        }

        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            string relative = Path.GetRelativePath(from, file).Replace('\\', '/');
            if (relative.StartsWith(".ample/locks/", StringComparison.Ordinal)) continue;   // the lock of a running AMPLE is never part of a sample
            bool log = name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal);
            if (log && !all) continue;   // the staging copy keeps the logs, so the checkpoint below makes each database whole
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }

    private static string Copy(string from)
    {
        string to = Path.Combine(Path.GetTempPath(), "ample-fixture-" + Guid.NewGuid().ToString("N"));
        CopyTree(from, to);
        return to;
    }

    private static void Remove(string folder)
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // a file still open on Windows must not fail the run
        }
    }
}

[CollectionDefinition("Format fixtures (process-wide environment variable)", DisableParallelization = true)]
public sealed class FormatFixtureGroup
{
}
