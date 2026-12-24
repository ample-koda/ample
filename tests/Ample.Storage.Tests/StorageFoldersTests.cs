using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>SA-05: a folder outside the project that a project names counts only after the person decided about it on this computer.</summary>
public sealed class StorageFoldersTests : IDisposable
{
    private readonly string folder = ProjectPath.Physical(Directory.CreateTempSubdirectory("ample-folders-").FullName);   // macOS: the temp folder is behind a link
    private readonly string root;
    private readonly List<string> links = [];

    public StorageFoldersTests()
    {
        root = Path.Combine(folder, "project");
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
    }

    public void Dispose()
    {
        foreach (string link in links.Where(Directory.Exists)) Directory.Delete(link);   // the link itself, first: what it leads to stays
        Directory.Delete(folder, true);
    }

    private string Outside(string name)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>The options as someone else wrote them: the file itself, not a save of this person.</summary>
    private void Received(object options) =>
        File.WriteAllText(Path.Combine(root, ".ample", "storage.json"), System.Text.Json.JsonSerializer.Serialize(options));

    private StorageFolder Only() => Assert.Single(StorageFolders.List(root));

    [Fact]
    public void Every_folder_outside_a_received_project_is_left_out_until_it_is_accepted()
    {
        string takes = Outside("takes"), archive = Outside("archive"), from = Outside("from"), extra = Outside("extra");
        Received(new { dataPath = takes, archivePath = archive, movingFrom = new[] { from }, extraRoots = new[] { new { path = extra, capGb = 5 } } });

        StorageSettings s = StorageSettings.Load(root);
        Assert.Null(s.DataPath);
        Assert.Null(s.ArchivePath);
        Assert.Empty(s.MovingFrom);
        Assert.Empty(s.ExtraRoots);
        Assert.True(StorageFolders.HasPending(root));
        Assert.Equal(["takes", "archive", "extra", "moving"], StorageFolders.List(root).SelectMany(f => f.For));

        StorageFolders.Decide(root, [.. StorageFolders.List(root).Select(f => new StorageFolderChoice(f.Path, StorageFolderUse.Accept))]);
        s = StorageSettings.Load(root);
        Assert.Equal(takes, s.DataPath);
        Assert.Equal(archive, s.ArchivePath);
        Assert.Equal([from], s.MovingFrom);
        Assert.Equal([new DataRoot(extra, 5)], s.ExtraRoots);
        Assert.False(StorageFolders.HasPending(root));
    }

    [Fact]
    public async Task Takes_stay_inside_the_project_while_nobody_accepted_the_folder()
    {
        string victim = Outside("victim");
        string project = Path.Combine(folder, "real");
        PhysicalFileSystem fs = new();
        SystemClock clock = new();
        using (await ProjectStore.CreateAsync(fs, clock, new GuidV7Generator(), project, "p", null))
        {
        }

        File.WriteAllText(Path.Combine(project, ".ample", "storage.json"), System.Text.Json.JsonSerializer.Serialize(new { dataPath = victim }));
        Takebank bank = Takebank.Open(fs, clock, project);
        string id = await bank.PutDataAsync(new MemoryStream([1, 2, 3, 4]));
        Assert.True(bank.DataExists(id));
        Assert.Empty(Directory.EnumerateFileSystemEntries(victim));

        StorageFolders.Decide(project, [new StorageFolderChoice(victim, StorageFolderUse.Accept)]);
        Assert.True(bank.DataExists(id));   // what stayed in the project is still found
        string second = await bank.PutDataAsync(new MemoryStream([5, 6, 7, 8]));
        Assert.True(bank.DataExists(second));
        Assert.Single(Directory.EnumerateFiles(victim, "*", SearchOption.AllDirectories), f => Path.GetFileName(f) == second["sha256:".Length..]);
    }

    [Fact]
    public void A_folder_can_be_replaced_and_the_file_of_the_project_stays_as_it_was()
    {
        string theirs = Path.Combine(folder, "their-disk", "takes"), mine = Path.Combine(folder, "mine", "takes");
        Received(new { dataPath = theirs, softLimitGb = 7 });
        string before = File.ReadAllText(Path.Combine(root, ".ample", "storage.json"));
        Assert.False(Only().Exists);

        StorageFolders.Decide(root, [new StorageFolderChoice(theirs, StorageFolderUse.Replace, mine)]);
        Assert.Equal(mine, StorageSettings.Load(root).DataPath);
        Assert.True(Directory.Exists(mine));
        Assert.False(Directory.Exists(theirs));
        Assert.Equal(before, File.ReadAllText(Path.Combine(root, ".ample", "storage.json")));

        // another option is saved over the options of the project, not over the replaced ones
        (StorageSettings.LoadProject(root) with { KeepMinutes = 3 }).Save(root);
        Assert.Equal(theirs, StorageSettings.LoadProject(root).DataPath);
        Assert.Equal(mine, StorageSettings.Load(root).DataPath);
    }

    [Fact]
    public void Staying_inside_the_project_is_a_decision_and_can_be_changed()
    {
        string takes = Outside("takes");
        Received(new { dataPath = takes });
        StorageFolders.Decide(root, [new StorageFolderChoice(takes, StorageFolderUse.Project)]);
        Assert.Null(StorageSettings.Load(root).DataPath);
        Assert.False(StorageFolders.HasPending(root));
        StorageFolders.Decide(root, [new StorageFolderChoice(takes, StorageFolderUse.Accept)]);
        Assert.Equal(takes, StorageSettings.Load(root).DataPath);
    }

    [Fact]
    public void Saving_an_option_accepts_what_the_person_adds_and_never_what_the_project_brought()
    {
        string theirs = Outside("theirs"), mine = Outside("mine");
        Received(new { dataPath = theirs });
        (StorageSettings.LoadProject(root) with { KeepMinutes = 5, ArchivePath = mine }).Save(root);
        Assert.Equal(mine, StorageSettings.Load(root).ArchivePath);
        Assert.Null(StorageSettings.Load(root).DataPath);
        Assert.Equal(theirs, Only(f => f.Use == StorageFolderUse.Pending).Path);
    }

    private StorageFolder Only(Func<StorageFolder, bool> which) => Assert.Single(StorageFolders.List(root), f => which(f));

    [Fact]
    public void A_decision_holds_for_one_project_and_one_folder()
    {
        string takes = Outside("takes"), other = Path.Combine(folder, "copy");
        Received(new { dataPath = takes });
        StorageFolders.Decide(root, [new StorageFolderChoice(takes, StorageFolderUse.Accept)]);
        Directory.CreateDirectory(Path.Combine(other, ".ample"));
        File.Copy(Path.Combine(root, ".ample", "storage.json"), Path.Combine(other, ".ample", "storage.json"));
        Assert.True(StorageFolders.HasPending(other));

        Received(new { dataPath = Outside("elsewhere") });
        Assert.True(StorageFolders.HasPending(root));
        Assert.Null(StorageSettings.Load(root).DataPath);
    }

    [Theory]
    [InlineData(@"\\evil.example\share\takes")]
    [InlineData("//evil.example/share/takes")]
    [InlineData("//evil.example/share")]
    [InlineData(@"\\evil.example\share")]
    [InlineData(@"\\?\UNC\evil.example\share")]
    [InlineData(@"\/evil.example/share")]
    public void A_network_folder_is_asked_about_and_never_looked_at(string path)
    {
        Received(new { dataPath = path });
        StorageFolder f = Only();
        Assert.True(f.Network);
        Assert.Null(f.Exists);   // looking is signing in, on Windows
        Assert.Equal(StorageFolderUse.Pending, f.Use);
        Assert.Null(StorageSettings.Load(root).DataPath);
    }

    [UnixFact]
    public void A_folder_of_a_windows_computer_cannot_be_accepted_here_but_can_be_replaced()
    {
        Received(new { dataPath = @"D:\takes", extraRoots = new[] { new { path = @"E:\more", capGb = 2 } } });
        Assert.Equal([@"D:\takes", @"E:\more"], StorageFolders.List(root).Select(f => f.Path));
        Assert.All(StorageFolders.List(root), f => Assert.Contains("another kind of computer", f.Refused, StringComparison.Ordinal));
        AmpleException no = Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(@"D:\takes", StorageFolderUse.Accept)]));
        Assert.Equal("AMP5603", no.DiagnosticCode);
        string mine = Path.Combine(folder, "mine");
        StorageFolders.Decide(root, [new StorageFolderChoice(@"E:\more", StorageFolderUse.Replace, mine)]);
        Assert.Equal([new DataRoot(mine, 2)], StorageSettings.Load(root).ExtraRoots);
        Assert.False(Directory.Exists(Path.Combine(root, @"D:\takes")));
    }

    [Theory]
    [InlineData("system")]
    [InlineData("root")]
    [InlineData("private")]
    public void A_system_folder_a_drive_root_and_a_private_folder_are_refused_also_as_the_replacement(string kind)
    {
        string drive = Path.GetPathRoot(folder)!;
        string system = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : "/etc";
        string path = kind switch { "system" => Path.Combine(system, "takes"), "root" => drive, _ => Path.Combine(folder, "other", ".ample", "data") };
        Received(new { dataPath = path });
        Assert.NotNull(Only().Refused);
        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(path, StorageFolderUse.Accept)])).DiagnosticCode);
        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(path, StorageFolderUse.Replace, path)])).DiagnosticCode);
        Assert.True(StorageFolders.HasPending(root));
    }

    /// <summary>A share is a folder somebody made for this; a whole drive is not, however it is written (Windows: the root of a share is a "drive root").</summary>
    [WindowsTheory("the root of a share")]
    [InlineData(@"\\nas.invalid\takes", true)]
    [InlineData(@"\\nas.invalid\takes\", true)]
    [InlineData(@"//nas.invalid/takes", true)]
    [InlineData(@"\\?\UNC\nas.invalid\takes", false)]   // only the plain spelling
    [InlineData(@"\\nas.invalid\takes\song", true)]
    [InlineData(@"\\nas.invalid", false)]
    [InlineData(@"\\nas.invalid\C$", false)]
    [InlineData(@"\\nas.invalid\d$\", false)]
    [InlineData(@"\\?\UNC\nas.invalid\c$", false)]
    [InlineData(@"\\nas.invalid\ADMIN$", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"\\?\C:\", false)]
    [InlineData(@"\\.\C:\", false)]
    [InlineData(@"\\?\C:\Windows\takes", false)]
    [InlineData(@"\\.\C:\Windows\takes", false)]
    [InlineData(@"//?/C:/Windows/takes", false)]
    public void A_whole_share_can_be_accepted_and_a_whole_drive_cannot(string path, bool possible)
    {
        Received(new { dataPath = path });
        Assert.Equal(possible, Only().Refused is null);
        if (path[0] is not 'C') Assert.Equal((true, null), (Only().Network, Only().Exists));   // not looked at before the answer
        StorageFolderChoice yes = new(path, StorageFolderUse.Accept);
        if (possible) StorageFolders.Decide(root, [yes]);
        else Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [yes])).DiagnosticCode);
        Assert.Equal(possible, StorageSettings.Load(root).DataPath is not null);   // nothing here looks at the other computer
    }

    [Fact]
    public void Folders_inside_the_project_need_no_question_but_a_link_out_of_it_does()
    {
        Received(new { dataPath = Path.Combine(root, "big-takes"), archivePath = "old-takes" });
        Assert.Empty(StorageFolders.List(root));
        Assert.Equal(Path.Combine(root, "big-takes"), StorageSettings.Load(root).DataPath);
        Assert.Equal(Path.Combine(root, "old-takes"), StorageSettings.Load(root).ArchivePath);

        Received(new { dataPath = "../sibling" });
        Assert.Single(StorageFolders.List(root));
        Assert.Null(StorageSettings.Load(root).DataPath);
    }

    [UnixFact]
    public void A_link_inside_the_project_that_leads_out_of_it_is_asked_about()
    {
        Directory.CreateSymbolicLink(Path.Combine(root, "big-takes"), Outside("victim"));
        Received(new { dataPath = "big-takes/x" });
        Assert.Equal(StorageFolderUse.Pending, Only().Use);
        Assert.Null(StorageSettings.Load(root).DataPath);
    }

    /// <summary>A link to another folder, inside the project or at a whole path: a junction on Windows, which needs no rights.</summary>
    private string Link(string name, string target)
    {
        string link = Path.Combine(root, name);
        links.Add(link);
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(link, target));
        else Directory.CreateSymbolicLink(link, target);
        return link;
    }

    [Fact]
    public void The_question_says_where_a_link_leads_and_the_answer_holds_for_that_place_only()
    {
        string first = Outside("first"), second = Outside("second"), link = Link("takes", first);
        Received(new { dataPath = "takes" });
        Assert.Equal(first, Only().Leads);
        Assert.True(Only().Exists);
        Assert.Equal(StorageFolderUse.Pending, Only().Use);

        StorageFolders.Decide(root, [new StorageFolderChoice("takes", StorageFolderUse.Accept)]);
        Assert.Equal(first, StorageSettings.Load(root).DataPath);

        Directory.Delete(link);
        Link("takes", second);
        Assert.NotEqual(second, StorageSettings.Load(root).DataPath);   // never the new place without a question
        Assert.Equal(StorageFolderUse.Pending, Only().Use);
        Assert.True(StorageFolders.HasPending(root));
        Assert.Equal(second, Only().Leads);
    }

    [Theory]
    [InlineData(StorageFolderUse.Accept)]
    [InlineData(StorageFolderUse.Replace)]
    public void A_decided_folder_that_becomes_a_link_is_asked_about_also_after_it_was_used(StorageFolderUse use)
    {
        string named = Outside("named"), used = use == StorageFolderUse.Accept ? named : Outside("mine"), elsewhere = Outside("elsewhere");
        Received(new { dataPath = named, archivePath = named, movingFrom = new[] { named } });
        StorageFolders.Decide(root, [new StorageFolderChoice(named, use, use == StorageFolderUse.Replace ? used : null)]);
        Assert.Equal(used, StorageSettings.Load(root).DataPath);
        Assert.Equal(used, StorageSettings.Load(root).DataPath);   // what was worked out before is used again

        Directory.Delete(used);
        Link(Path.Combine("..", Path.GetFileName(used)), elsewhere);
        StorageSettings s = StorageSettings.Load(root);
        Assert.Null(s.DataPath);
        Assert.Null(s.ArchivePath);
        Assert.Empty(s.MovingFrom);
        Assert.True(StorageFolders.HasPending(root));
        Assert.Equal(StorageFolderUse.Pending, Only().Use);
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => StorageFolders.EnsureDecided(root)).DiagnosticCode);

        links.ForEach(Directory.Delete);
        links.Clear();
        Directory.CreateDirectory(used);
        Assert.Equal(used, StorageSettings.Load(root).DataPath);   // the place is back, and so is the answer
    }

    [Fact]
    public void An_accepted_link_that_leads_elsewhere_counts_no_more_also_after_it_was_used()
    {
        string first = Outside("first"), second = Outside("second"), link = Link("takes", first);
        Received(new { dataPath = "takes" });
        StorageFolders.Decide(root, [new StorageFolderChoice("takes", StorageFolderUse.Accept)]);
        Assert.Equal(first, StorageSettings.Load(root).DataPath);

        Directory.Delete(link);
        links.Remove(link);
        Link("takes", second);
        Assert.Null(StorageSettings.Load(root).DataPath);   // not the old place either: the question is open
        Assert.True(StorageFolders.HasPending(root));
    }

    [Fact]
    public void A_folder_inside_the_project_that_becomes_a_link_is_asked_about()
    {
        Directory.CreateDirectory(Path.Combine(root, "takes"));
        Received(new { dataPath = "takes" });
        Assert.Equal(Path.Combine(root, "takes"), StorageSettings.Load(root).DataPath);

        Directory.Delete(Path.Combine(root, "takes"));
        Link("takes", Outside("first"));
        Assert.Null(StorageSettings.Load(root).DataPath);
        Assert.True(StorageFolders.HasPending(root));
    }

    [Theory]
    [InlineData("system")]
    [InlineData("private")]
    public void A_link_cannot_hide_a_folder_that_is_refused(string kind)
    {
        string bad = kind == "private" ? Outside(Path.Combine("other", ".ample", "data"))
            : OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : "/etc";
        Directory.CreateDirectory(Path.Combine(root, "in"));
        Link("in/one", bad);
        string far = Outside("far");
        Link(Path.Combine(far, "two"), bad);
        foreach (string path in new[] { "in/one", Path.Combine(far, "two") })
        {
            Received(new { dataPath = path });
            Assert.Contains("link", Only().Refused, StringComparison.Ordinal);
            Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(path, StorageFolderUse.Accept)])).DiagnosticCode);
        }

        Received(new { dataPath = "../else" });
        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(
            () => StorageFolders.Decide(root, [new StorageFolderChoice("../else", StorageFolderUse.Replace, Path.Combine(far, "two"))])).DiagnosticCode);
    }

    /// <summary>
    /// A link to another computer is read and never followed, also behind a second link and with a folder after it. The name does not exist (.invalid), so
    /// following it would give "not there" and not "not looked at".
    /// </summary>
    [NetworkLinkFact]
    public void A_link_to_another_computer_is_not_followed()
    {
        const string far = @"\\ample-test.invalid\takes";
        string direct = Path.Combine(root, "direct"), chain = Path.Combine(root, "chain");
        Directory.CreateSymbolicLink(direct, far);
        Link("chain", direct);
        foreach (string path in new[] { "direct", "direct/song", "chain", "chain/song", chain })
        {
            Received(new { dataPath = path });
            StorageFolder f = Only();
            Assert.True(f.Network);
            Assert.Null(f.Exists);
            Assert.StartsWith(far, f.Leads, StringComparison.OrdinalIgnoreCase);
            Assert.Null(StorageSettings.Load(root).DataPath);
        }
    }

    [Fact]
    public void Decisions_are_checked_together_so_a_bad_one_keeps_none()
    {
        string takes = Outside("takes");
        Received(new { dataPath = takes });
        AmpleException unknown = Assert.Throws<AmpleException>(() => StorageFolders.Decide(
            root, [new StorageFolderChoice(takes, StorageFolderUse.Accept), new StorageFolderChoice(Outside("not-named"), StorageFolderUse.Accept)]));
        Assert.Equal("AMP5613", unknown.DiagnosticCode);
        Assert.True(StorageFolders.HasPending(root));
        Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => StorageFolders.EnsureDecided(root)).DiagnosticCode);
    }

    [Theory]
    [InlineData(@"\??\UNC\evil\share")]
    [InlineData("/??/UNC/evil/share")]
    [InlineData(@"\\?\UNC\evil\share")]
    [InlineData("//?/UNC/evil/share")]
    [InlineData(@"\\.\UNC\evil\share")]
    [InlineData("//./UNC/evil/share")]
    [InlineData(@"\??\C:\windows")]
    [InlineData(@"\\?\C:\windows")]
    public void A_device_spelling_is_not_looked_at_and_can_never_be_used(string path)
    {
        Received(new { archivePath = path });
        StorageFolder named = Only();
        Assert.True(named.Network);
        Assert.Null(named.Exists);   // null: nobody looked, because looking at a share signs in there on Windows
        Assert.Contains("device path", named.Refused, StringComparison.Ordinal);
        Assert.Null(StorageSettings.Load(root).ArchivePath);

        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(path, StorageFolderUse.Accept)])).DiagnosticCode);
        Assert.Equal("AMP5603", Assert.Throws<AmpleException>(() => StorageFolders.Decide(root, [new StorageFolderChoice(path, StorageFolderUse.Replace, path)])).DiagnosticCode);
        Assert.Equal(StorageFolderUse.Pending, Only().Use);
    }

    [Theory]
    [InlineData(StorageFolderUse.Pending)]
    [InlineData(StorageFolderUse.Project)]
    [InlineData(StorageFolderUse.Accept)]
    public void A_folder_that_comes_back_a_little_different_keeps_what_was_decided(StorageFolderUse decided)
    {
        // a yes holds for the place, and on Linux "archive/ " is another place than "archive"
        string archive = Outside("archive"), theirs = archive + (decided == StorageFolderUse.Accept ? "/" : "/ ");
        Received(new { archivePath = theirs });
        if (decided != StorageFolderUse.Pending) StorageFolders.Decide(root, [new StorageFolderChoice(theirs, decided)]);

        (StorageSettings.LoadProject(root) with { SoftLimitGb = 3, ArchivePath = archive }).Save(root);

        Assert.Equal(archive, Only().Path);
        Assert.Equal(decided, Only().Use);
        Assert.Equal(decided == StorageFolderUse.Accept, StorageSettings.Load(root).ArchivePath is not null);
    }

    [Theory]
    [InlineData(StorageFolderUse.Pending, " ")]
    [InlineData(StorageFolderUse.Project, " ")]
    [InlineData(StorageFolderUse.Pending, "/")]
    [InlineData(StorageFolderUse.Project, "/")]
    public void A_whole_share_that_was_not_accepted_does_not_come_back_with_another_option(StorageFolderUse decided, string end)
    {
        const string share = "//nas.invalid/takes";
        Received(new { dataPath = share + end });
        if (decided != StorageFolderUse.Pending) StorageFolders.Decide(root, [new StorageFolderChoice(share + end, decided)]);

        (StorageSettings.LoadProject(root) with { SoftLimitGb = 3, DataPath = share }).Save(root);

        Assert.Equal((share, decided, true, null), (Only().Path, Only().Use, Only().Network, Only().Exists));
        Assert.Null(StorageSettings.Load(root).DataPath);
    }

    [Theory]
    [InlineData("/a/b", "/a/b", true)]
    [InlineData("/a/b ", "/a/b", true)]
    [InlineData("\n/a/b/\r\n", "/a/b", true)]
    [InlineData("\uFEFF/a/b\u200B", "/a/b", true)]
    [InlineData("/a/b//", "/a/b", true)]
    [InlineData("/", "/", true)]
    [InlineData("/a/b c", "/a/bc", false)]
    [InlineData("/a/b/c", "/a/b", false)]
    [InlineData("/a/b", null, false)]
    public void Two_texts_are_one_folder_only_when_their_ends_differ(string a, string? b, bool same)
    {
        Assert.Equal(same, StorageFolders.IsSame(a, b));
        Assert.Equal(same, StorageFolders.IsSame(b, a));
    }
}

/// <summary>A test that needs a symbolic link to a network path: Windows only, and with the right to make links (developer mode).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NetworkLinkFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Can = new(() =>
    {
        string folder = Directory.CreateTempSubdirectory("ample-can-link-").FullName;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(folder, "a"), folder);
            Directory.Delete(Path.Combine(folder, "a"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            Directory.Delete(folder);
        }
    });

    /// <summary>Initializes a new instance of the <see cref="NetworkLinkFactAttribute"/> class.</summary>
    public NetworkLinkFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Not on Windows: a link to a network path";
        else if (!Can.Value) Skip = "This Windows user may not make symbolic links";
    }
}
