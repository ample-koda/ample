using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>An Accept with moves that fails, or that the server does not live to end, leaves the files and the references as they were.</summary>
public sealed class AcceptMovesTests : IAsyncLifetime
{
    private const string Kick = "sounds/kick.wav";
    private static readonly string[] Folders = ["sounds", "drums", "parts", "old"];
    private readonly string top = Directory.CreateTempSubdirectory("ample-accept-moves-").FullName;
    private ProjectSession session = null!;
    private AiTask task = null!;
    private Dictionary<string, string> start = [];

    private string Root => Path.Combine(top, "live");

    public static TheoryData<string> Places => new(
        "before the move of " + Kick,
        "after the move of " + Kick,
        "after the references in other.amplet",
        "before the move of parts",
        "after the move of parts",
        "after the references in parts/inner.amplet",
        string.Empty);

    public async Task InitializeAsync()
    {
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Root, "moves", null, CancellationToken.None))
        {
            _ = made;
        }

        await OpenAsync();
        Put(Root, Kick, "the kick");
        Put(Root, "parts/loop.wav", "the loop");
        Put(Root, "a-old.txt", "before");
        Put(Root, "other.amplet", Song("other", Kick, "parts/loop.wav"));
        Put(Root, "parts/inner.amplet", Song("inner", Kick, "parts/loop.wav"));
        start = Files();
        task = new AiTask
        {
            Request = new AiTaskRequest("modify-file", "file", "x", "song.amplet", "song.amplet", null, null, null, null),
            Workspace = Path.Combine(top, "work"),
            SkipBuildRequested = true,
            SessionId = new AssistantSessionStore(Root).Create("moves", archiveConversation: false).Id,
        };
        foreach ((string path, string text) in start.Where(f => !f.Key.EndsWith(".wav", StringComparison.Ordinal)))
        {
            task.Baseline[path] = text;
            Put(task.ProjectDir, path, text);
        }

        Put(task.ProjectDir, "a-old.txt", "after");
        Put(task.ProjectDir, "extra.amplet", Song("extra", Kick, "parts/loop.wav"));   // Accept writes it, and then its references follow the moves
        Assert.True(task.TryAddMove(new AiMove { From = Kick, To = "drums/kick.wav", Approved = true }));
        Assert.True(task.TryAddMove(new AiMove { From = "parts", To = "old/parts", IsDir = true, Approved = true }));
        session.Ai.Adopt(task);
        await session.Ai.BuildProposalAsync(task);
        task.Status = "ready";
        Assert.Equal(["a-old.txt", "extra.amplet"], task.Changes.Select(c => c.Path).Order(StringComparer.Ordinal));
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        Directory.Delete(top, recursive: true);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task A_failure_at_any_place_puts_the_files_and_the_references_back(string at)
    {
        session.Ai.AcceptWrites = place => _ = place == at ? throw new IOException("the disk is full") : 0;
        await Assert.ThrowsAsync<IOException>(AcceptAsync);
        Assert.Equal(start, Files());
        Assert.All(task.Moves, m => Assert.False(m.Applied));
        Assert.False(task.Applying);
        await AcceptAndUndoAsync();
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task After_a_stop_at_any_place_the_files_and_the_references_are_back_and_the_proposal_can_be_accepted_again(string at)
    {
        await StopAsync(at);
        await OpenAsync();
        task = session.Ai.GetTask(task.Id);
        Assert.Equal(start, Files());
        Assert.False(task.Applying);
        Assert.All(task.Moves, m => Assert.False(m.Applied));
        Assert.Equal(2, task.Moves.Count);
        task.Status = "ready";
        await AcceptAndUndoAsync();
    }

    [Fact]
    public async Task What_somebody_wrote_in_a_song_after_the_stop_stays_and_its_references_go_back()
    {
        await StopAsync(string.Empty);
        Put(Root, "other.amplet", Files()["other.amplet"] + "# work of the person\n");
        await OpenAsync();
        _ = session.Ai.GetTask(task.Id);
        start["other.amplet"] += "# work of the person\n";
        Assert.Equal(start, Files());
    }

    [Fact]
    public async Task A_file_that_somebody_put_at_the_old_place_after_the_stop_is_not_overwritten()
    {
        await StopAsync(string.Empty);
        Put(Root, Kick, "another kick");
        await OpenAsync();
        AiTask back = session.Ai.GetTask(task.Id);
        Dictionary<string, string> now = Files();
        Assert.Equal("another kick", now[Kick]);
        Assert.Equal("the kick", now["drums/kick.wav"]);
        Assert.Equal(Song("other", "drums/kick.wav", "parts/loop.wav"), now["other.amplet"]);   // the other move is taken back
        Assert.Contains(back.Log, l => l.Kind == "warn" && l.Text.Contains(Kick, StringComparison.Ordinal) && l.Text.Contains("both places", StringComparison.Ordinal));
    }

    // 0.4.0 and older saved a task without its moves
    [Fact]
    public async Task A_record_of_an_older_version_without_moves_still_opens()
    {
        new AssistantSessionStore(Root).SaveTask(task);
        await session.DisposeAsync();
        string file = Assert.Single(Directory.GetFiles(Path.Combine(Root, ".ample", "ai"), task.Id + ".json", SearchOption.AllDirectories));
        JsonObject record = JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject();
        Assert.True(record.Remove("Moves") && record.Remove("Moving"));
        byte[] older = Encoding.UTF8.GetBytes(record.ToJsonString());
        await File.WriteAllBytesAsync(file, older);
        OwnTaskStore.Settle(Root, task.SessionId!, task.Id, older);
        await OpenAsync();
        AiTask back = session.Ai.GetTask(task.Id);
        Assert.False(back.ReadOnly);
        Assert.Empty(back.Moves);
        Assert.Equal(["a-old.txt", "extra.amplet"], back.Changes.Select(c => c.Path).Order(StringComparer.Ordinal));
        Assert.Equal(start, Files());
    }

    private static string Song(string name, string first, string second) =>
        $"project {name}\nimport-audio one at 1 for 1 {{\n  file {first}\n}}\nimport-audio two at 2 for 1 {{\n  file {second}\n}}\n";

    private static void Put(string folder, string rel, string text)
    {
        string full = Path.Combine(folder, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, new UTF8Encoding(false));
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private async Task OpenAsync() => session = await ProjectSession.OpenAsync(
        new ServerOptions(Root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")), new EventBus(), CancellationToken.None);

    private Task AcceptAsync() => session.Ai.AcceptAsync(task.Id, true, null, CancellationToken.None);

    // the files of the person: everything but the folder of AMPLE and the project file
    private Dictionary<string, string> Files() => Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
        .Where(f => f.StartsWith("sounds/", StringComparison.Ordinal) || f.StartsWith("drums/", StringComparison.Ordinal) || f.Contains("parts/", StringComparison.Ordinal)
            || (!f.Contains('/', StringComparison.Ordinal) && (f.EndsWith(".txt", StringComparison.Ordinal) || f.EndsWith(".amplet", StringComparison.Ordinal))))
        .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Root, f)), StringComparer.Ordinal);

    // the disk as it is at that place, with what is known about our own records, comes back after the session is gone: that is what a stopped server leaves
    private async Task StopAsync(string at)
    {
        string kept = Path.Combine(top, "kept"), records = Path.Combine(Root, ".ample", "ai");
        string own = Path.Combine(AmpleHome.DefaultPath(), "ai-own-tasks", ProjectAccessStore.KeyOf(Root));
        Dictionary<string, string>? files = null;
        session.Ai.AcceptWrites = place =>
        {
            if (place != at) return;
            files = Files();
            Copy(records, Path.Combine(kept, "ai"));
            Copy(own, Path.Combine(kept, "own"));
            throw new IOException("stands for the stop");
        };
        await Assert.ThrowsAsync<IOException>(AcceptAsync);
        Assert.NotNull(files);
        await session.DisposeAsync();
        foreach (string file in Files().Keys) File.Delete(Path.Combine(Root, file));
        foreach (string folder in Folders.Select(f => Path.Combine(Root, f)).Where(Directory.Exists)) Directory.Delete(folder, true);
        foreach ((string path, string text) in files) Put(Root, path, text);
        Copy(Path.Combine(kept, "ai"), records);
        Copy(Path.Combine(kept, "own"), own);
    }

    // the whole of it, with a restart before the Undo: the moves are kept with the task
    private async Task AcceptAndUndoAsync()
    {
        session.Ai.AcceptWrites = null;
        await AcceptAsync();
        Dictionary<string, string> made = Files();
        Assert.Equal(["a-old.txt", "drums/kick.wav", "extra.amplet", "old/parts/inner.amplet", "old/parts/loop.wav", "other.amplet"], made.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Song("extra", "drums/kick.wav", "old/parts/loop.wav"), made["extra.amplet"]);
        Assert.Equal(Song("inner", "drums/kick.wav", "old/parts/loop.wav"), made["old/parts/inner.amplet"]);
        await session.DisposeAsync();
        await OpenAsync();
        await session.Ai.UndoAsync(task.Id, CancellationToken.None);
        Assert.Equal(start, Files());
    }
}
