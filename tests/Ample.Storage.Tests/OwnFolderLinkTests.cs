using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Tests.Common;

namespace Ample.Core.Tests;

/// <summary>
/// Security finding 185: a received project whose own <c>.ample</c>, or a folder in it, is a link to a place outside is not opened, read or written before the person accepted that place on
/// this computer. The links are junctions on Windows and symbolic links elsewhere.
/// </summary>
public sealed class OwnFolderLinkTests : IDisposable
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();
    private readonly string folder = ProjectPath.Physical(Directory.CreateTempSubdirectory("ample-own-link-").FullName);
    private readonly string root;
    private readonly string outside;
    private readonly List<string> links = [];

    public OwnFolderLinkTests()
    {
        root = Path.Combine(folder, "project");
        outside = Path.Combine(folder, "outside");
        Directory.CreateDirectory(outside);
    }

    public void Dispose()
    {
        foreach (string link in links.Where(Directory.Exists)) Directory.Delete(link);   // the link itself, first: what it leads to stays
        Directory.Delete(folder, true);
    }

    private async Task MakeAsync()
    {
        using (await ProjectStore.CreateAsync(Fs, Clock, new GuidV7Generator(), root, "p", null))
        {
        }

        Takebank.Open(Fs, Clock, root);   // the folders and the database, as a project that was used has them
    }

    // the folder goes out of the project, with what is in it, and a link stands in its place
    private void Link(string relative, string? target = null)
    {
        string link = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)), to = target ?? Path.Combine(outside, "there");
        if (target is null)
        {
            if (Directory.Exists(link)) Directory.Move(link, to);
            else Directory.CreateDirectory(to);
        }

        TestLinks.Folder(link, to);
        links.Add(link);
    }

    private static Dictionary<string, (long, DateTime)> State(string place) => Directory.EnumerateFileSystemEntries(place, "*", SearchOption.AllDirectories)
        .ToDictionary(f => f, f => (File.Exists(f) ? new FileInfo(f).Length : -1, File.Exists(f) ? File.GetLastWriteTimeUtc(f) : default));

    private async Task RefusedAsync(string link)
    {
        Dictionary<string, (long, DateTime)> before = State(outside);
        Func<Task>[] ways =
        [
            async () => (await ProjectStore.OpenAsync(Fs, Clock, root)).Dispose(),
            async () => (await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: true)).Dispose(),
            async () => (await ProjectStore.CreateAsync(Fs, Clock, new GuidV7Generator(), root, "again", null)).Dispose(),
            async () => (await InstanceLock.AcquireAsync(Fs, Clock, root)).Dispose(),
        ];
        foreach (Func<Task> way in ways)
        {
            AmpleException refused = await Assert.ThrowsAsync<AmpleException>(way);
            Assert.Equal("AMP5613", refused.DiagnosticCode);
            Assert.Contains($"--accept {link} ", refused.Message, StringComparison.Ordinal);
        }

        Assert.True(StorageFolders.HasOwnToAccept(root));
        Assert.Equal(before, State(outside));
    }

    [Theory]
    [InlineData(".ample")]
    [InlineData(".ample/data")]
    [InlineData(".ample/takes")]
    [InlineData(".ample/locks")]
    [InlineData(".ample/tmp")]
    [InlineData(".ample/backups")]
    [InlineData(".ample/ai")]
    [InlineData(".ample/data/ab")]
    [InlineData(".ample/takes/plans")]
    public async Task A_project_with_a_link_of_its_own_opens_only_after_a_yes(string link)
    {
        await MakeAsync();
        Link(link);
        await RefusedAsync(link);

        StorageFolder asked = Assert.Single(StorageFolders.List(root));
        Assert.Equal((link, StorageFolderUse.Pending), (asked.Path, asked.Use));
        Assert.Equal([StorageFolders.Own], asked.For);
        Assert.Equal(Path.Combine(outside, "there"), asked.Leads);

        StorageFolders.Decide(root, [new StorageFolderChoice(link, StorageFolderUse.Project)]);   // "no" keeps it shut
        await RefusedAsync(link);
        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(link, StorageFolderUse.Replace, outside)])).DiagnosticCode);

        StorageFolders.Decide(root, [new StorageFolderChoice(link, StorageFolderUse.Accept)]);
        Assert.False(StorageFolders.HasOwnToAccept(root));
        Assert.False(StorageFolders.HasPending(root));
        using (await ProjectStore.OpenAsync(Fs, Clock, root))
        {
            Takebank bank = Takebank.Open(Fs, Clock, root);
            Assert.True(bank.DataExists(await bank.PutDataAsync(new MemoryStream([1, 2, 3]))));
        }
    }

    [Fact]
    public async Task A_yes_holds_for_the_place_and_not_for_the_name()
    {
        await MakeAsync();
        Link(".ample/data");
        StorageFolders.Decide(root, [new StorageFolderChoice(".ample/data", StorageFolderUse.Accept)]);
        using (await ProjectStore.OpenAsync(Fs, Clock, root))
        {
        }

        string other = Path.Combine(outside, "other");
        Directory.CreateDirectory(other);
        Directory.Delete(links[0]);
        links.Clear();
        Link(".ample/data", other);
        await RefusedAsync(".ample/data");
    }

    [Theory]
    [InlineData(".ample")]
    [InlineData(".ample/data")]
    [InlineData(".ample/takes")]
    public async Task What_reads_takes_or_the_journal_without_opening_the_project_is_refused_too(string link)
    {
        await MakeAsync();
        Link(link);
        Dictionary<string, (long, DateTime)> before = State(outside);
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => Takebank.Open(Fs, Clock, root)).DiagnosticCode);
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => Takebank.OpenReadOnly(Fs, Clock, root)).DiagnosticCode);
        Assert.Equal("AMP5613", (await Assert.ThrowsAsync<AmpleException>(async () => await Journal.OpenAsync(Fs, Clock, root, "id"))).DiagnosticCode);
        Assert.Equal(before, State(outside));
    }

    [Fact]
    public async Task A_backup_and_a_restore_in_place_do_not_follow_such_a_link()
    {
        await MakeAsync();
        await File.WriteAllTextAsync(Path.Combine(root, "song.amplet"), "a");
        BackupStore store = new(Path.Combine(folder, "backups"), Clock);
        string id = store.Create(root, Guid.NewGuid(), "p").Id;
        await File.WriteAllTextAsync(Path.Combine(root, "later.amplet"), "b");   // a restore moves this one to .ample/tmp
        Link(".ample/tmp");
        Dictionary<string, (long, DateTime)> before = State(outside);
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => store.Create(root, Guid.NewGuid(), "p")).DiagnosticCode);
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => store.PlanRestoreInPlace(id, root)).DiagnosticCode);
        Assert.Equal(before, State(outside));
        Assert.True(File.Exists(Path.Combine(root, "later.amplet")));
    }

    [Fact]
    public async Task A_folder_that_holds_only_a_link_gets_no_project_behind_it()
    {
        Directory.CreateDirectory(root);
        Link(".ample");
        await RefusedAsync(".ample");
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(outside, "there")));
    }

    [Fact]
    public async Task Behind_an_accepted_ample_folder_another_link_asks_for_itself_and_the_options_are_read_only_then()
    {
        await MakeAsync();
        string named = Path.Combine(folder, "named"), second = Path.Combine(folder, "second");
        Directory.CreateDirectory(named);
        Directory.CreateDirectory(second);
        await File.WriteAllTextAsync(Path.Combine(root, ".ample", "storage.json"), System.Text.Json.JsonSerializer.Serialize(new { dataPath = named }));
        Link(".ample");
        Directory.Delete(Path.Combine(outside, "there", "tmp"), true);
        TestLinks.Folder(Path.Combine(outside, "there", "tmp"), second);
        links.Insert(0, Path.Combine(outside, "there", "tmp"));

        Assert.Equal([".ample"], StorageFolders.List(root).Select(f => f.Path));
        StorageFolders.Decide(root, [new StorageFolderChoice(".ample", StorageFolderUse.Accept)]);
        Assert.Equal([".ample/tmp", named], StorageFolders.List(root).Where(f => f.Use == StorageFolderUse.Pending).Select(f => f.Path));
        await RefusedAsync(".ample/tmp");
    }

    [Fact]
    public async Task A_link_that_stays_in_the_project_and_a_project_behind_a_link_need_no_answer()
    {
        await MakeAsync();
        string inside = Path.Combine(root, "my-takes");
        Directory.CreateDirectory(inside);
        Directory.Delete(Path.Combine(root, ".ample", "data"), true);
        Link(".ample/data", inside);
        string way = Path.Combine(folder, "way");
        TestLinks.Folder(way, root);
        links.Add(way);
        foreach (string project in new[] { root, way })
        {
            Assert.False(StorageFolders.HasOwnToAccept(project));
            Assert.Empty(StorageFolders.List(project));
            using (await ProjectStore.OpenAsync(Fs, Clock, project))
            {
            }
        }
    }

    [SkippableOnWindowsFact]
    public async Task A_database_that_is_a_link_is_not_opened()
    {
        await MakeAsync();
        string own = Path.Combine(root, ".ample", "history.db"), theirs = Path.Combine(outside, "their.db");
        File.Move(own, theirs);
        File.CreateSymbolicLink(own, theirs);
        await RefusedAsync(".ample/history.db");
    }

    [SkippableOnWindowsFact]
    public async Task A_small_file_that_is_a_link_is_left_to_its_writer()
    {
        await MakeAsync();
        string theirs = Path.Combine(outside, "their.txt");
        await File.WriteAllTextAsync(theirs, "theirs");
        File.CreateSymbolicLink(Path.Combine(root, ".ample", "ui-state.json"), theirs);
        Assert.False(StorageFolders.HasOwnToAccept(root));   // PrivateFile replaces it, and never writes through it
        PrivateFile.ReplaceText(root, Path.Combine(root, ".ample", "ui-state.json"), "ours");
        Assert.Equal("theirs", await File.ReadAllTextAsync(theirs));
    }
}

/// <summary>A test with a link to a file: on Windows that needs a special right, so it runs elsewhere.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SkippableOnWindowsFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="SkippableOnWindowsFactAttribute"/> class.</summary>
    public SkippableOnWindowsFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "A link to a file needs a special right on Windows";
    }
}
