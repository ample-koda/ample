using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Security finding 160: the sandbox of Codex may make a link in the working folder of its task, and the server follows a link with its own rights. The tools of
/// a task read and write nothing through one. The links here are made as Codex would: in the working copy, by a file or by a folder, also in the place of the
/// folder <c>project</c> itself.
/// </summary>
public sealed class AiTaskLinkTests : IAsyncLifetime
{
    private const string Secret = "midi-clip geheim at 1 for 1 {\n  notes 1:0:1:60:100\n}\n";
    private readonly string top = Directory.CreateTempSubdirectory("ample-task-links-").FullName;
    private ProjectSession session = null!;
    private AiTask task = null!;

    private string Project => Path.Combine(top, "live");

    private string Outside => Path.Combine(top, "outside");

    public async Task InitializeAsync()
    {
        using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Project, "links", null, CancellationToken.None))
        {
            _ = project;
        }

        session = await ProjectSession.OpenAsync(new ServerOptions(Project, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")), new EventBus(), CancellationToken.None);
        task = new() { Request = new AiTaskRequest("modify-file", "file", "x", "song.amplet", "song.amplet", null, null, null, null), Workspace = Path.Combine(top, "work") };
        Directory.CreateDirectory(task.ProjectDir);
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Path.Combine(Outside, "secret.amplet"), Secret);
        File.WriteAllText(Path.Combine(Outside, "only-outside.txt"), "outside");
        FieldInfo tokens = typeof(AiService).GetField("ContextTokens", BindingFlags.NonPublic | BindingFlags.Static)!;
        ((ConcurrentDictionary<string, AiTask>)tokens.GetValue(null)!)[task.ContextToken] = task;
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        DeleteFolderLinks(new DirectoryInfo(top));
        Directory.Delete(top, recursive: true);
    }

    // a recursive delete is refused at a junction (Windows), so the links go first, and only the links
    private static void DeleteFolderLinks(DirectoryInfo folder)
    {
        foreach (DirectoryInfo each in folder.GetDirectories())
        {
            if (each.LinkTarget is null) DeleteFolderLinks(each);
            else each.Delete();
        }
    }

    private static JsonElement Body(object value) => JsonSerializer.SerializeToElement(value);

    private static object[] Add(string text) => [new { op = "create", text }];

    private string Seen() => string.Join('|', Directory.EnumerateFiles(Outside).Order().Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f)));

    private void FileLink(string name, string target) => File.CreateSymbolicLink(Path.Combine(task.ProjectDir, name), target);

    // a folder link that a race may refuse: an IOException then, as the file system gives (TestLinks.Folder fails the test, which on another thread ends the run)
    private static void LinkOrThrow(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) Directory.CreateSymbolicLink(link, target);
        else if (!Junction.TryCreate(link, target)) throw new IOException("no junction at " + link);
    }

    [FileLinkFact]
    public void A_file_of_the_proposal_that_is_a_link_is_not_read()
    {
        FileLink("song.amplet", Path.Combine(Outside, "secret.amplet"));
        Assert.Null(AiService.ProposalText(task.ContextToken, "song.amplet"));
    }

    [Fact]
    public void A_file_of_the_proposal_in_a_folder_that_is_a_link_is_not_read()
    {
        TestLinks.Folder(Path.Combine(task.ProjectDir, "map"), Outside);
        Assert.Null(AiService.ProposalText(task.ContextToken, "map/secret.amplet"));
        Assert.Null(AiService.ProposalText(task.ContextToken, "project/map/secret.amplet"));
    }

    [Fact]
    public void The_private_folder_is_not_read_at_any_depth()
    {
        foreach (string folder in new[] { ".ample", "sub/.ample" })
        {
            Directory.CreateDirectory(Path.Combine(task.ProjectDir, folder));
            File.WriteAllText(Path.Combine(task.ProjectDir, folder, "a.txt"), "private");
            Assert.Null(AiService.ProposalText(task.ContextToken, folder + "/a.txt"));
            Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => session.Ai.Edit(task.ContextToken, Body(new { path = folder + "/b.txt", edits = Add("x") }))).DiagnosticCode);
        }
    }

    [FileLinkFact]
    public void An_edit_writes_nothing_through_a_link_to_a_file()
    {
        FileLink("link.amplet", Path.Combine(Outside, "secret.amplet"));   // a file that exists
        FileLink("new.amplet", Path.Combine(Outside, "made.amplet"));      // a file that does not exist yet
        EditIsRefused("link.amplet");
        EditIsRefused("new.amplet");
    }

    [Theory]
    [InlineData("map/secret.amplet")]
    [InlineData("map/other.amplet")]
    [InlineData("map/deep/er.amplet")]
    public void An_edit_writes_nothing_through_a_link_to_a_folder(string path)
    {
        TestLinks.Folder(Path.Combine(task.ProjectDir, "map"), Outside);
        EditIsRefused(path);
    }

    private void EditIsRefused(string path)
    {
        string before = Seen();
        object[] edits = path is "link.amplet" or "map/secret.amplet" ? [new { op = "replace", old = "geheim", @new = "changed" }] : Add("# changed");
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => session.Ai.Edit(task.ContextToken, Body(new { path, edits }))).DiagnosticCode);
        Assert.Equal(before, Seen());
        Assert.False(Directory.Exists(Path.Combine(Outside, "deep")));
    }

    [Fact]
    public void A_project_folder_that_is_a_link_itself_is_refused_by_every_tool_that_takes_a_path()
    {
        Directory.Delete(task.ProjectDir);
        TestLinks.Folder(task.ProjectDir, Outside);
        string before = Seen();
        string token = task.ContextToken;
        Assert.Null(AiService.ProposalText(token, "secret.amplet"));
        Assert.Throws<AmpleException>(() => session.Ai.Edit(token, Body(new { path = "secret.amplet", edits = Add("x") })));
        Assert.Throws<AmpleException>(() => AiService.CopyFile(token, Body(new { source = "secret.amplet", destination = "copy.amplet" }), Project));
        Assert.Throws<AmpleException>(() => AiService.MoveFile(token, Body(new { source = "secret.amplet", destination = "moved.amplet" })));
        Assert.Throws<AmpleException>(() => session.Ai.ComponentsTool(token, "secret.amplet"));
        Assert.Throws<AmpleException>(() => session.Ai.StagedBinaries(task));
        Assert.Equal(before, Seen());
    }

    [Fact]
    public void An_imported_score_is_not_written_through_a_link()
    {
        File.WriteAllBytes(Path.Combine(Project, "tune.mid"), [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8, 0, 0, 0, 12, 0, 0x90, 60, 100, 96, 0x80, 60, 0, 0, 0xFF, 0x2F, 0]);
        TestLinks.Folder(Path.Combine(task.ProjectDir, "map"), Outside);
        string before = Seen();
        Assert.Throws<AmpleException>(() => session.Ai.ImportScore(task.ContextToken, Body(new { path = "tune.mid", @out = "map/tune.ampleseq" })));
        Assert.Equal(before, Seen());
        Assert.True(session.Ai.ImportScore(task.ContextToken, Body(new { path = "tune.mid", @out = "seq/tune.ampleseq" }))["ok"]!.GetValue<bool>());
    }

    [Fact]
    public void An_ordinary_edit_of_an_old_and_a_new_file_works()
    {
        File.WriteAllText(Path.Combine(Project, "song.amplet"), Secret);
        File.WriteAllText(Path.Combine(task.ProjectDir, "song.amplet"), Secret);
        session.Ai.Edit(task.ContextToken, Body(new { path = "song.amplet", edits = new[] { new { op = "replace", old = "geheim", @new = "open" } } }));
        session.Ai.Edit(task.ContextToken, Body(new { path = "notes/deep/a.md", edits = Add("text") }));
        Assert.Contains("open", AiService.ProposalText(task.ContextToken, "song.amplet"), StringComparison.Ordinal);
        Assert.Contains("text", AiService.ProposalText(task.ContextToken, "notes/deep/a.md"), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(task.ProjectDir, "*" + AtomicFile.TempSuffix, SearchOption.AllDirectories));
    }

    private void SwapForALink(string folder)
    {
        Directory.Move(Path.Combine(task.ProjectDir, folder), Path.Combine(task.ProjectDir, folder + "-old"));
        TestLinks.Folder(Path.Combine(task.ProjectDir, folder), Outside);
    }

    [Fact]
    public void A_folder_swapped_for_a_link_after_the_check_is_not_read()
    {
        Directory.CreateDirectory(Path.Combine(task.ProjectDir, "map"));
        string full = TaskFiles.InProject(task, "map/secret.amplet");
        SwapForALink("map");
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Open(task, full)).DiagnosticCode);
    }

    [Fact]
    public void A_folder_swapped_for_a_link_between_the_check_and_the_new_file_is_not_written()
    {
        string full = TaskFiles.InProject(task, "map/secret.amplet"), before = Seen();
        Directory.CreateDirectory(Path.Combine(task.ProjectDir, "map"));
        TaskFiles.BeforeUse = () => SwapForALink("map");
        try { Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.WriteText(task, full, "changed")).DiagnosticCode); }
        finally { TaskFiles.BeforeUse = null; }
        Assert.Equal(before, Seen());
    }

    [Fact]
    public void A_folder_swapped_for_a_link_while_the_text_is_written_changes_nothing_outside()
    {
        string full = TaskFiles.InProject(task, "map/secret.amplet"), before = Seen();
        Directory.CreateDirectory(Path.Combine(task.ProjectDir, "map"));
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps a folder that is held in its place: the swap itself fails, and the text lands where it belongs
            Exception? kept = null;
            using SwapStream held = new(() => kept = Record.Exception(() => SwapForALink("map")));
            TaskFiles.Write(task, full, held, overwrite: true);
            Assert.True(kept is IOException or UnauthorizedAccessException, "the held folder was moved: " + kept);
            Assert.Equal("text", TaskFiles.ReadText(task, full));
            Assert.False(Directory.Exists(Path.Combine(task.ProjectDir, "map-old")));
        }
        else
        {
            using SwapStream source = new(() => SwapForALink("map"));
            // it lands in the folder that was held, and the caller hears that this is not the folder at that path any more
            Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Write(task, full, source, overwrite: true)).DiagnosticCode);
        }

        Assert.Equal(before, Seen());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_swapped_between_the_check_and_the_use_gives_nothing_from_outside(bool putBack)
    {
        string folder = Path.Combine(task.ProjectDir, "map");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "secret.amplet"), "mine");
        string full = TaskFiles.InProject(task, "map/secret.amplet"), before = Seen();

        AfterASwap(() => Assert.Equal("mine", TaskFiles.ReadText(task, full)), refused: !putBack);
        AfterASwap(() => TaskFiles.WriteText(task, full, "mine too"), refused: !putBack);
        AfterASwap(() => Assert.Equal(putBack ? [full] : [], TaskFiles.ProjectFiles(task)), refused: false);
        Assert.Equal(putBack ? "mine too" : "mine", File.ReadAllText(full));

        void AfterASwap(Action use, bool refused)
        {
            int swaps = 0;
            TaskFiles.BeforeUse = () =>
            {
                if (swaps++ > 0) return;
                SwapForALink("map");
                if (putBack) PutBack();
            };
            try
            {
                if (refused) Assert.Equal("AMP5458", Assert.Throws<AmpleException>(use).DiagnosticCode);
                else use();
            }
            finally { TaskFiles.BeforeUse = null; }

            Assert.True(swaps > 0, "the folder was never swapped");
            if (!putBack) PutBack();
            Assert.Equal(before, Seen());
        }

        void PutBack()
        {
            Directory.Delete(folder);
            Directory.Move(folder + "-old", folder);
        }
    }

    [Fact]
    public void A_folder_that_another_thread_swaps_and_puts_back_never_gives_a_file_from_outside()
    {
        const int Rounds = 200;
        TimeSpan limit = TimeSpan.FromSeconds(30);
        string real = Path.Combine(task.ProjectDir, "map");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "secret.amplet"), "mine");
        string full = TaskFiles.InProject(task, "map/secret.amplet"), before = Seen();
        using CancellationTokenSource stop = new();
        using Barrier step = new(2);
        int swaps = 0;
        Exception? last = null;
        // two steps in every round, each beside one use of the folder: it becomes the link, and it comes back. A step is tried again until it is done, so a use
        // that holds the folder delays it and cannot skip it, and the second use always starts while the link is there.
        Thread codex = new(() =>
        {
            try
            {
                while (swaps < Rounds)
                {
                    Step(() => ToTheLink(real));
                    Step(() => Back(real, linkedMs: swaps % 4));
                    swaps++;
                }
            }
            catch (OperationCanceledException) { /* the test has ended */ }
            catch (Exception ex) { last = ex; /* the count is short then, and the test says why */ }
        })
        { IsBackground = true };
        codex.Start();
        bool ended;
        try
        {
            for (int i = 0; i < Rounds * 2; i++)
            {
                Assert.True(step.SignalAndWait(limit), $"step {i} was not done in {limit.TotalSeconds} s: {last}");
                UseTheFolder(full);
            }

            ended = codex.Join(limit);
        }
        finally
        {
            stop.Cancel();
            codex.Join(limit);
        }

        Assert.True(ended, $"the thread that swaps did not end in {limit.TotalSeconds} s: {last}");
        Assert.True(swaps == Rounds, $"{swaps} of {Rounds} swaps: {last}");
        Assert.Equal(before, Seen());

        void Step(Action change)
        {
            step.SignalAndWait(stop.Token);
            while (true)
            {
                stop.Token.ThrowIfCancellationRequested();
                try
                {
                    change();
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { last = ex; /* Windows keeps a held folder in its place */ }
            }
        }
    }

    private void UseTheFolder(string full)
    {
        try { Assert.Equal("mine", TaskFiles.ReadText(task, full) ?? "mine"); }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException) { /* refused, or not there at that moment */ }

        try { TaskFiles.WriteText(task, full, "mine"); }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException) { /* refused */ }

        try { Assert.DoesNotContain(TaskFiles.ProjectFiles(task), f => Path.GetFileName(f) == "only-outside.txt"); }
        catch (AmpleException ex) { Assert.Equal("AMP5458", ex.DiagnosticCode); /* the folder went while it was listed; no other error may get out */ }
    }

    // goes on from what an earlier try left: a write may have made the folder again after it was moved away
    private void ToTheLink(string real)
    {
        if (!Directory.Exists(real + "-old")) Directory.Move(real, real + "-old");
        else if (Directory.Exists(real)) Directory.Delete(real, recursive: true);
        LinkOrThrow(real, Outside);
    }

    private static void Back(string real, int linkedMs)
    {
        Thread.Sleep(linkedMs);   // test-pattern-ok: moves the change through the use beside it; no result waits for it
        // the link, or the folder a write made in its place
        if (Directory.Exists(real)) Directory.Delete(real, recursive: new DirectoryInfo(real).LinkTarget is null);
        Directory.Move(real + "-old", real);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_that_cannot_be_listed_is_refused_and_never_left_out(bool denied)
    {
        string[] folders = [Path.Combine(task.ProjectDir, "one"), Path.Combine(task.ProjectDir, "two")];
        foreach (string folder in folders)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "a.txt"), "mine");
        }

        // the walk knows both folders when it is in the first one; then they go, or Windows denies the access to one that is being replaced
        TaskFiles.BeforeUse = () =>
        {
            if (denied) throw new UnauthorizedAccessException();
            foreach (string folder in folders.Where(Directory.Exists)) Directory.Delete(folder, recursive: true);
        };
        try
        {
            Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.ProjectFiles(task)).DiagnosticCode);
        }
        finally { TaskFiles.BeforeUse = null; }
    }

    [Fact]
    public void The_tools_that_read_a_song_or_a_sound_do_not_follow_a_folder_swapped_after_the_check()
    {
        const string Song = "ample 3\nproject \"x\" { tempo 120 }\nmidi-clip eigen at 1 for 1 {\n  notes 1:0:1:60:100\n}\n";
        File.WriteAllBytes(Path.Combine(Outside, "a.wav"), Ample.Audio.Engine.Wav.Encode(new short[4410], 44100));
        string token = task.ContextToken;
        Action[] tools =
        [
            () => session.Ai.LintArrangement(token, "map/secret.amplet"),
            () => session.Ai.ComponentsTool(token, "map/secret.amplet"),
            () => session.Ai.ResolveNotes(token, Body(new { path = "map/secret.amplet", clip = "geheim" })),
            () => AiService.MoveFile(token, Body(new { source = "map/secret.amplet", destination = "moved.amplet" })),
            () => AiService.MoveFile(token, Body(new { source = "song.amplet", destination = "map/moved.amplet" })),
            () => AiService.AnalyzeAudio(token, "map/a.wav"),
            () => AiService.SampleSetAdd(token, Body(new { source = "map/a.wav", destination = "samples/x/c4.wav" })),
        ];
        string before = Seen();
        for (int i = 0; i < tools.Length; i++)
        {
            DeleteFolderLinks(new DirectoryInfo(task.ProjectDir));
            Directory.Delete(task.ProjectDir, recursive: true);
            Directory.CreateDirectory(Path.Combine(task.ProjectDir, "map"));
            File.WriteAllText(Path.Combine(task.ProjectDir, "song.amplet"), Song);
            File.WriteAllText(Path.Combine(task.ProjectDir, "map", "secret.amplet"), Song);
            File.Copy(Path.Combine(Outside, "a.wav"), Path.Combine(task.ProjectDir, "map", "a.wav"));
            bool swapped = false;
            TaskFiles.BeforeUse = () =>
            {
                if (!swapped) SwapForALink("map");
                swapped = true;
            };
            try
            {
                Assert.Equal("AMP5458", Assert.Throws<AmpleException>(tools[i]).DiagnosticCode);
            }
            finally { TaskFiles.BeforeUse = null; }

            Assert.True(swapped, "tool " + i + " did not go through TaskFiles");
            Assert.Equal(before, Seen());
        }

        Assert.Empty(Directory.EnumerateDirectories(top, "*.private"));
    }

    [FileLinkFact]
    public void A_song_is_parsed_with_the_files_it_names_from_the_copy()
    {
        File.WriteAllText(Path.Combine(Outside, "parts.amplec"), "component tik version 1.0.0 { title \"Tik\" }\n");
        File.WriteAllText(Path.Combine(task.ProjectDir, "parts.amplec"), "component tik version 1.0.0 { title \"Tik\" }\n");
        File.WriteAllText(Path.Combine(task.ProjectDir, "song.amplet"), "ample 3\nproject \"x\" { tempo 120 }\nimport \"parts\"\n");
        Assert.Contains("tik", session.Ai.ComponentsTool(task.ContextToken, "song.amplet")["components"]!.ToJsonString(), StringComparison.Ordinal);
        File.Delete(Path.Combine(task.ProjectDir, "parts.amplec"));
        FileLink("parts.amplec", Path.Combine(Outside, "parts.amplec"));
        Assert.DoesNotContain("tik", session.Ai.ComponentsTool(task.ContextToken, "song.amplet")["components"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(top, "*.private"));
    }

    [Fact]
    public void A_pipe_or_a_folder_in_the_place_of_a_file_is_refused_and_holds_nothing_up()
    {
        Directory.CreateDirectory(Path.Combine(task.ProjectDir, "folder"));
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Open(task, TaskFiles.InProject(task, "folder"))).DiagnosticCode);
        TestLinks.Folder(Path.Combine(task.ProjectDir, "map"), Outside);
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Open(task, Path.Combine(task.ProjectDir, "map"))).DiagnosticCode);
        Assert.Empty(TaskFiles.ProjectFiles(task));
        if (OperatingSystem.IsWindows()) return;   // test-pattern-ok: a named pipe in a folder exists on Unix only; the folder above is checked on every system
        string pipe = Path.Combine(task.ProjectDir, "pipe.txt");
        using (System.Diagnostics.Process made = System.Diagnostics.Process.Start("mkfifo", [pipe])) made.WaitForExit();
        Assert.Equal("AMP5458", Assert.Throws<AmpleException>(() => TaskFiles.Open(task, pipe)).DiagnosticCode);
        Assert.Empty(TaskFiles.ProjectFiles(task));
    }

    [Fact]
    public void Without_overwrite_an_existing_file_stays_and_nothing_is_left_behind()
    {
        string full = TaskFiles.InProject(task, "a.txt");
        TaskFiles.WriteText(task, full, "first", overwrite: false);
        Assert.ThrowsAny<IOException>(() => TaskFiles.WriteText(task, full, "second", overwrite: false));
        Assert.Equal("first", TaskFiles.ProjectText(task, "a.txt"));
        Assert.Equal(["a.txt"], Directory.EnumerateFileSystemEntries(task.ProjectDir).Select(Path.GetFileName));
    }

    [Fact]
    public void A_path_of_more_than_260_characters_is_written_and_read()
    {
        string relative = string.Join('/', Enumerable.Repeat(new string('d', 40), 8)) + "/a.txt";
        string full = TaskFiles.InProject(task, relative);
        TaskFiles.WriteText(task, full, "far");
        Assert.Equal("far", TaskFiles.ReadText(task, full));
    }

    [FileLinkFact]
    public void A_link_in_the_place_of_the_file_is_replaced_and_not_written_through()
    {
        string full = TaskFiles.InProject(task, "a.txt"), before = Seen();
        FileLink("a.txt", Path.Combine(Outside, "secret.amplet"));
        TaskFiles.WriteText(task, full, "mine");
        Assert.Equal(before, Seen());
        Assert.Equal("mine", TaskFiles.ProjectText(task, "a.txt"));
    }

    [Fact]
    public void A_downloaded_file_is_not_written_through_a_link_in_the_working_folder()
    {
        TestLinks.Folder(Path.Combine(task.Workspace, "assets"), Outside);
        Assert.Throws<AmpleException>(() => TaskFiles.InWork(task, "assets/web/a.png"));
    }

    /// <summary>Gives four bytes and swaps a folder while they are read.</summary>
    private sealed class SwapStream(Action swap) : MemoryStream("text"u8.ToArray())
    {
        private bool done;

        public override void CopyTo(Stream destination, int bufferSize)
        {
            if (!done) swap();
            done = true;
            base.CopyTo(destination, bufferSize);
        }
    }
}
