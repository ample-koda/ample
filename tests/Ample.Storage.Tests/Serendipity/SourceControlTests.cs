using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Serendipity;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Core.Tests.Serendipity;

/// <summary>Source control as a choice per project: kept in the project, what this computer keeps, when it counts as off, and what the AMPLE system answers.</summary>
public sealed class SourceControlTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-source-control-").FullName;
    private readonly PhysicalFileSystem fs = new();
    private readonly FakeClock clock = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private readonly SemaphoreSlim slot = new(1, 1);
    private readonly SourceControlChoices choices;
    private readonly string root;

    public SourceControlTests()
    {
        root = Path.Combine(folder, "proj");
        choices = new SourceControlChoices(Home);
        Directory.CreateDirectory(Path.Combine(root, ProjectLayout.AmpleFolder));
    }

    private string Home => Path.Combine(folder, "home");

    private string StateFile => Path.Combine(root, ProjectLayout.AmpleFolder, SourceControlFile.FileName);

    private string Settings => Path.Combine(Home, "settings.json");

    private SourceControlProject Project => new(fs, clock, root, LockAsync, () => null, false);

    public void Dispose()
    {
        slot.Dispose();
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Every_project_starts_off_and_a_choice_counts_for_that_folder_only()
    {
        Assert.Equal(new SourceControlChoice("off", true), choices.Read(root));
        Assert.False(File.Exists(Settings));   // asking writes nothing
        choices.Write(root, "ample", false);
        Assert.Equal(new SourceControlChoice("ample", false, Confirmed: "ample"), new SourceControlChoices(Home).Read(root + Path.DirectorySeparatorChar));
        Assert.Equal("off", choices.Read(root + "2").Provider);
        Assert.Equal("off", choices.Read(Path.Combine(root, "inside")).Provider);
        Assert.Equal("off", choices.Read(folder).Provider);
        choices.Write(root, "off", null);
        Assert.Equal(new SourceControlChoice("off", false), choices.Read(root));
        SourceControlFile.Write(root, "ample");
        Assert.Equal(new SourceControlChoice("ample", false, Confirmed: "ample"), choices.Read(root));   // what this computer kept is there the next time
    }

    [Fact]
    public void The_file_keeps_what_others_wrote_and_has_the_shape_of_the_system_user_settings()
    {
        Directory.CreateDirectory(Home);
        string key = System.Text.Json.JsonSerializer.Serialize(root);
        File.WriteAllText(Settings, $$"""{ "packsFolder": "/packs", "defaults": { "a": "b" }, "projects": { {{key}}: { "assistant.codexOwnTools": "on" }, "/other": { "x": "y" } } }""");
        choices.Write(root, "ample", true);
        choices.WriteForNewProjects("ample");
        System.Text.Json.Nodes.JsonNode file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Settings))!;
        Assert.Equal("/packs", (string?)file["packsFolder"]);
        Assert.Equal("b", (string?)file["defaults"]!["a"]);
        Assert.Equal("ample", (string?)file["defaults"]!["sourceControl.newProjects"]);
        Assert.Equal("y", (string?)file["projects"]!["/other"]!["x"]);
        Assert.Equal("on", (string?)file["projects"]![root]!["assistant.codexOwnTools"]);
        Assert.Equal("ample", (string?)file["projects"]![root]!["sourceControl.confirmed"]);
        Assert.Equal("on", (string?)file["projects"]![root]!["sourceControl.checkpointOnSaveAll"]);
        Assert.Equal("ample", choices.ForNewProjects(SourceControlProviders.Shipped)?.Id);

        AmpleHome.WriteSettings(Home, AmpleHome.ReadSettings(Home) with { PacksFolder = "/new" });   // the packs window writes the same file
        Assert.Equal("ample", choices.Read(root).Provider);
        Assert.Equal("/new", AmpleHome.ReadSettings(Home).PacksFolder);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("{ \"projects\": [] }")]
    [InlineData("{ \"defaults\": 1 }")]
    [InlineData("{ \"projects\": { \"/x\": \"on\" } }")]
    [InlineData("{ \"projects\": {}, \"projects\": {} }")]
    public void Choices_of_this_computer_that_cannot_be_read_do_nothing_by_themselves_and_are_never_written_over(string text)
    {
        SourceControlFile.Write(root, "ample");
        Directory.CreateDirectory(Home);
        File.WriteAllText(Settings, text);
        SourceControlState state = SourceControlProviders.Shipped.StateOf(choices.Read(root), Project);
        Assert.True(state.IsOn);   // that is in the project
        Assert.False(state.CheckpointOnSaveAll);
        SourceControlFile.Write(root, "off");
        Assert.Throws<IOException>(() => choices.Write(root, "ample", true));
        Assert.Equal(text, File.ReadAllText(Settings));
        Assert.Equal("off", SourceControlFile.Read(root).Provider);   // the project is written last
        Assert.Null(choices.ForNewProjects(SourceControlProviders.Shipped));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("\"ample\"")]
    [InlineData("{ \"provider\": \"ample\" }")]
    [InlineData("{ \"format\": \"1\", \"provider\": \"ample\" }")]
    [InlineData("{ \"format\": 0, \"provider\": \"ample\" }")]
    [InlineData("{ \"format\": 99999999999999999999, \"provider\": \"ample\" }")]
    [InlineData("{ \"format\": 1 }")]
    [InlineData("{ \"format\": 1, \"provider\": true }")]
    [InlineData("{ \"format\": 1, \"provider\": \"\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"C:/tools/git.exe\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"Ample\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"ample\\u0000\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"\\ud800\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"off\", \"provider\": \"ample\" }")]
    [InlineData("{ \"format\": 1, \"provider\": \"ample\" } { }")]
    [InlineData("{ \"format\": 1, \"provider\": \"ample\", \"x\": [[[[[[1]]]]]] }")]
    public void A_state_file_that_is_not_what_AMPLE_writes_means_off_with_the_reason(string text)
    {
        File.WriteAllText(StateFile, text);
        SourceControlState state = SourceControlProviders.Shipped.StateOf(choices.Read(root), Project);
        Assert.False(state.IsOn);
        Assert.True(state.CanTurnOn);
        Assert.Contains(".ample/source-control.json of this project cannot be used", state.Reason);
        Assert.Equal(text, File.ReadAllText(StateFile));   // looking changes nothing
        choices.Write(root, "ample", null);
        Assert.Equal("ample", choices.Read(root).Provider);
    }

    [Fact]
    public void A_state_file_too_big_or_newer_or_with_more_in_it()
    {
        File.WriteAllText(StateFile, """{ "format": 1, "provider": "ample" }""" + new string(' ', SourceControlFile.MaxBytes));
        Assert.Contains("a size no such file has", SourceControlFile.Read(root).Problem);
        File.WriteAllText(StateFile, """{ "format": 2, "provider": "ample" }""");
        SourceControlState newer = SourceControlProviders.Shipped.StateOf(choices.Read(root), Project);
        Assert.Contains("a newer AMPLE wrote it", newer.Reason);
        Assert.False(newer.IsOn);
        Assert.False(newer.CanTurnOn);   // it is not written over
        File.WriteAllText(StateFile, """{ "format": 1, "provider": "ample", "program": "/bin/sh", "checkpointOnSaveAll": false }""");
        Assert.Equal(new SourceControlFileState("ample"), SourceControlFile.Read(root));   // the rest is not looked at
        Assert.True(choices.Read(root).CheckpointOnSaveAll);
    }

    [UnixFact]
    public void A_link_in_the_place_of_the_state_is_not_followed()
    {
        string outside = Path.Combine(folder, "outside.json"), text = """{ "format": 1, "provider": "ample" }""";
        File.WriteAllText(outside, text);
        File.CreateSymbolicLink(StateFile, outside);
        Refused(root);
        Assert.Equal(text, File.ReadAllText(outside));

        string other = Path.Combine(folder, "other"), elsewhere = Path.Combine(folder, "elsewhere");
        Directory.CreateDirectory(other);
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, SourceControlFile.FileName), text);
        Directory.CreateSymbolicLink(Path.Combine(other, ProjectLayout.AmpleFolder), elsewhere);
        Refused(other);
        Assert.Single(Directory.GetFiles(elsewhere));

        void Refused(string project)
        {
            SourceControlFileState state = SourceControlFile.Read(project);
            Assert.Equal("off", state.Provider);
            Assert.Contains("there is a link in its place", state.Problem);
            Assert.False(state.CanReplace);
            Assert.Throws<IOException>(() => SourceControlFile.Write(project, "off"));
        }
    }

    [Fact]
    public void On_or_off_goes_along_when_the_folder_is_moved_or_copied_and_the_preference_of_this_computer_stays()
    {
        choices.Write(root, "ample", false);
        string moved = Path.Combine(folder, "moved");
        Directory.Move(root, moved);
        Assert.True(SourceControlProviders.Shipped.StateOf(choices.Read(moved), Project with { Root = moved }).IsOn);
        Assert.True(choices.Read(moved).CheckpointOnSaveAll);
        choices.Write(moved, "off", null);
        string copy = Path.Combine(folder, "copy");
        Directory.CreateDirectory(Path.Combine(copy, ProjectLayout.AmpleFolder));
        File.Copy(Path.Combine(moved, ProjectLayout.AmpleFolder, SourceControlFile.FileName), Path.Combine(copy, ProjectLayout.AmpleFolder, SourceControlFile.FileName));
        Assert.False(SourceControlProviders.Shipped.StateOf(choices.Read(copy), Project with { Root = copy }).IsOn);
    }

    [Fact]
    public void Another_system_than_that_of_AMPLE_is_off_until_it_was_turned_on_for_this_project_on_this_computer()
    {
        SourceControlProviders both = new([new AmpleSourceControl(), new FakeSourceControl()]);
        SourceControlFile.Write(root, "fake");   // as a project from someone else says it
        SourceControlState state = both.StateOf(choices.Read(root), Project);
        Assert.False(state.IsOn);
        Assert.True(state.CanTurnOn);
        Assert.Contains("uses Fake system", state.Reason);
        choices.Write(root, "fake", null);
        Assert.True(both.StateOf(choices.Read(root), Project).IsOn);
        string moved = Path.Combine(folder, "moved");
        Directory.Move(root, moved);
        Assert.False(both.StateOf(choices.Read(moved), Project).IsOn);
        choices.Write(moved, "ample", null);
        SourceControlFile.Write(moved, "fake");
        Assert.False(both.StateOf(choices.Read(moved), Project).IsOn);   // a yes to one system is no yes to another
    }

    [Fact]
    public async Task On_without_a_history_reads_as_empty_makes_nothing_and_the_first_checkpoint_has_its_name()
    {
        await MakeAsync();
        SourceControlFile.Write(root, "ample");
        ISourceControl control = new AmpleSourceControl().Open(Project);
        string[] before = Everything();
        Assert.Empty((await control.ReadHistoryAsync()).Nodes);
        Assert.Equal([new("song.amplet", WorkingChangeKind.Added)], await control.WorkingChangesAsync());
        Assert.Null(await control.SavedTextAsync("song.amplet"));
        Assert.Contains("no history yet", (await Assert.ThrowsAsync<AmpleException>(() => control.PeekAsync("garage"))).Message);
        Assert.Equal(before, Everything());
        Assert.True(await control.CheckpointAsync("begin"));
        Assert.Equal("begin", Assert.Single((await control.ReadHistoryAsync()).Nodes).Message);
        Assert.False(await control.CheckpointAsync("again"));
    }

    [Fact]
    public async Task Reading_a_history_changes_no_file_and_one_that_needs_repair_is_not_touched()
    {
        await MakeAsync();
        await new AmpleSourceControl().SetUpAsync(Project, "first");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        ISourceControl control = new AmpleSourceControl().Open(Project);
        string[] before = Everything();
        await control.ReadHistoryAsync();
        await control.WorkingChangesAsync();
        await control.PeekAsync("garage");
        Assert.Equal(before, Everything());

        using (Microsoft.Data.Sqlite.SqliteConnection c = new($"Data Source={HistoryFile};Pooling=False"))
        {
            c.Open();
            using Microsoft.Data.Sqlite.SqliteCommand drop = c.CreateCommand();
            drop.CommandText = "DROP TABLE h_tombstones";   // as an older AMPLE left it
            drop.ExecuteNonQuery();
        }

        before = Everything();
        Assert.Contains("from an older AMPLE", (await Assert.ThrowsAsync<AmpleException>(() => control.ReadHistoryAsync())).Message);
        Assert.Equal(before, Everything());
        Assert.False(await control.CheckpointAsync("repair"));
        Assert.Single((await control.ReadHistoryAsync()).Nodes);
    }

    // every file of the project with a hash of what is in it; not the two files SQLite keeps next to a database while it is read (a backup leaves them out too)
    private string[] Everything() => [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Where(f => !f.EndsWith("-shm", StringComparison.Ordinal) && !f.EndsWith("-wal", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
        .Select(f => Path.GetRelativePath(root, f) + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))))];

    [Fact]
    public void A_default_for_all_projects_turns_nothing_on()
    {
        Directory.CreateDirectory(Home);
        File.WriteAllText(Settings, """{ "defaults": { "sourceControl.provider": "ample", "sourceControl.newProjects": "ample" } }""");
        Assert.Equal("off", choices.Read(root).Provider);
    }

    [Fact]
    public void My_default_decides_about_Save_all_until_the_project_has_its_own_and_confirms_no_system()
    {
        Directory.CreateDirectory(Home);
        File.WriteAllText(Settings, """{ "defaults": { "sourceControl.checkpointOnSaveAll": "off", "sourceControl.confirmed": "fake", "sourceControl.newProjects": "gone" } }""");
        SourceControlFile.Write(root, "fake");
        Assert.Equal(new SourceControlChoice("fake", false), choices.Read(root));
        choices.WriteSaveAll(root, true);
        Assert.Equal(new SourceControlChoice("fake", true), choices.Read(root));
        Assert.Null(choices.ForNewProjects(SourceControlProviders.Shipped));   // a system this program does not have
    }

    [Fact]
    public void Only_a_system_that_is_known_and_can_be_used_is_on()
    {
        FakeSourceControl other = new();
        SourceControlProviders both = new([new AmpleSourceControl(), other]);
        Assert.Equal(["ample"], SourceControlProviders.Shipped.All.Select(p => p.Id));   // nothing that is not there yet is shown

        SourceControlState on = both.StateOf(new SourceControlChoice("ample", false), Project);
        Assert.True(on.IsOn);
        Assert.False(on.CheckpointOnSaveAll);
        Assert.True(on.Has(SourceControlFeatures.Promote | SourceControlFeatures.Tags));
        Assert.False(on.Has(SourceControlFeatures.PartialCommit));

        SourceControlState fake = both.StateOf(new SourceControlChoice("fake", true, Confirmed: "fake"), Project);
        Assert.Same(other, fake.Provider);
        Assert.True(fake.Has(SourceControlFeatures.PartialCommit));
        Assert.False(fake.Has(SourceControlFeatures.Promote));

        SourceControlState unknown = SourceControlProviders.Shipped.StateOf(new SourceControlChoice("fake", true, Confirmed: "fake"), Project);
        Assert.False(unknown.IsOn);
        Assert.True(unknown.CanTurnOn);
        Assert.Contains("\"fake\"", unknown.Reason);
        Assert.False(unknown.Has(SourceControlFeatures.None));

        SourceControlState server = both.StateOf(new SourceControlChoice("ample", true), Project with { OnServer = true });
        Assert.False(server.IsOn);
        Assert.False(server.CanTurnOn);
        Assert.Contains("on a server", server.Reason);

        other.Why = "the program is missing";
        Assert.Equal("the program is missing", both.StateOf(new SourceControlChoice("fake", true, Confirmed: "fake"), Project).Reason);
        Assert.Equal(SourceControlState.Off(), both.StateOf(new SourceControlChoice("off", true), Project));
    }

    [Fact]
    public async Task The_plan_changes_nothing_and_the_set_up_names_the_first_revision_once()
    {
        await MakeAsync();
        AmpleSourceControl ample = new();
        Write("beat.wav", "x");
        SourceControlPlan plan = await ample.PlanSetupAsync(Project);
        Assert.Equal(["song.amplet"], plan.Files);
        Assert.False(plan.HasHistory);
        Assert.Equal("garage", plan.Branch);
        Assert.False(File.Exists(HistoryFile));

        await ample.SetUpAsync(Project, "My first");
        HistorySnapshot made = await ample.Open(Project).ReadHistoryAsync();
        Assert.Equal("My first", Assert.Single(made.Nodes).Message);

        Write("song.amplet", "two");
        await ample.SetUpAsync(Project, "again");   // a history that is there stays as it is
        SourceControlPlan later = await ample.PlanSetupAsync(Project);
        Assert.Equal(1, later.Revisions);
        Assert.Equal(["garage", "studio"], later.Branches);
        Assert.True((await ample.Open(Project).ReadHistoryAsync()).Dirty);
    }

    [Fact]
    public async Task The_changed_files_are_the_ones_that_differ_from_the_newest_revision_of_this_branch()
    {
        await MakeAsync();
        Write("gone.txt", "gone");
        Write("same.txt", "same");
        ISourceControl control = new AmpleSourceControl().Open(Project);
        await control.CheckpointAsync("start");
        Assert.Empty(await control.WorkingChangesAsync());
        Write("song.amplet", "two");
        Write("sub/new.md", "new");
        Write("sound.wav", "not kept");
        File.Delete(Path.Combine(root, "gone.txt"));
        Assert.Equal(
            [new("gone.txt", WorkingChangeKind.Deleted), new("song.amplet", WorkingChangeKind.Modified), new("sub/new.md", WorkingChangeKind.Added)],
            await control.WorkingChangesAsync());
        Assert.Equal("one", await control.SavedTextAsync("song.amplet"));
        Assert.Equal("gone", await control.SavedTextAsync("gone.txt"));
        Assert.Null(await control.SavedTextAsync("sub/new.md"));
        await control.CheckpointAsync("second");
        Assert.Empty(await control.WorkingChangesAsync());
        Assert.Equal("two", await control.SavedTextAsync("song.amplet"));
        await control.GoAsync("studio");
        Assert.Equal("one", await control.SavedTextAsync("song.amplet"));   // the newest of the branch that is open
    }

    private string HistoryFile => Path.Combine(root, ProjectLayout.AmpleFolder, "history.db");

    private async Task MakeAsync()
    {
        using (await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), root, "proj", null)) { }
        Write("song.amplet", "one");
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        await slot.WaitAsync(cancellationToken);
        return new Release(slot);
    }

    private sealed class Release(SemaphoreSlim slot) : IDisposable
    {
        public void Dispose() => slot.Release();
    }
}
