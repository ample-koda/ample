using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>An Accept that fails or is cut off takes back what it wrote, and never a file that somebody else made or worked in meanwhile.</summary>
public sealed class AcceptOwnershipTests : IAsyncLifetime
{
    private static readonly byte[] Sound = Wav.Encode(new short[4410], 44100), Other = Wav.Encode(new short[8820], 44100);
    private readonly string top = Directory.CreateTempSubdirectory("ample-accept-").FullName;
    private ProjectSession session = null!;
    private AiTask task = null!;

    private string Live(string rel) => Path.Combine(top, "live", rel);

    public async Task InitializeAsync()
    {
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Live(string.Empty), "accept", null, CancellationToken.None))
        {
            _ = made;
        }

        await OpenAsync();
        PutLive("a-old.txt", "before");
        PutLive("b-gone.txt", "goes with the proposal");
        task = NewTask();
        task.Baseline["a-old.txt"] = "before";
        task.Baseline["b-gone.txt"] = "goes with the proposal";
        Put("a-old.txt", "after"u8);
        Put("c-new.txt", "plays samples/one.wav and samples/two.wav"u8);
        Put("samples/one.wav", Sound);
        Put("samples/two.wav", Sound);
        session.Ai.Adopt(task);
        await session.Ai.BuildProposalAsync(task);
        task.Status = "ready";
        Assert.Equal(["a-old.txt", "b-gone.txt", "c-new.txt"], task.Changes.Select(c => c.Path).Order(StringComparer.Ordinal));
    }

    public async Task DisposeAsync()
    {
        await session.DisposeAsync();
        Directory.Delete(top, recursive: true);
    }

    private async Task OpenAsync() => session = await ProjectSession.OpenAsync(
        new ServerOptions(Live(string.Empty), global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")), new EventBus(), CancellationToken.None);

    private AiTask NewTask() => new()
    {
        Request = new AiTaskRequest("modify-file", "file", "x", "song.amplet", "song.amplet", null, null, null, null),
        Workspace = Path.Combine(top, "work"),
        SkipBuildRequested = true,
        SessionId = new AssistantSessionStore(Live(string.Empty)).Create("accept", archiveConversation: false).Id,
    };

    private void Put(string rel, ReadOnlySpan<byte> bytes) => Write(Path.Combine(task.ProjectDir, rel), bytes);

    private void PutLive(string rel, string text) => Write(Live(rel), Encoding.UTF8.GetBytes(text));

    private static void Write(string full, ReadOnlySpan<byte> bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes.ToArray());
    }

    private Task<JsonObject> AcceptAsync(bool whole, CancellationToken ct = default) => whole
        ? session.Ai.AcceptAsync(task.Id, true, null, ct)
        : session.Ai.AcceptSelectedAsync(task.Id, ["a-old.txt", "b-gone.txt", "c-new.txt"], string.Empty, null, false, ct);

    private string? Text(string rel) => File.Exists(Live(rel)) ? File.ReadAllText(Live(rel)) : null;

    private void NothingOfTheProposal()
    {
        Assert.Equal("before", Text("a-old.txt"));
        Assert.Equal("goes with the proposal", Text("b-gone.txt"));
        Assert.Null(Text("c-new.txt"));
        Assert.False(File.Exists(Live("samples/one.wav")));
        Assert.False(File.Exists(Live("samples/two.wav")));
    }

    // a second file of the proposal changes: "b2.txt", with these bytes on the disk
    private async Task ProposeAlsoAsync(byte[] live, bool removed)
    {
        Write(Live("b2.txt"), live);
        string text = await File.ReadAllTextAsync(Live("b2.txt"));
        task = NewTask();
        task.Workspace = Path.Combine(top, "work2");
        foreach ((string path, string before) in new[] { ("a-old.txt", "before"), ("b-gone.txt", "goes with the proposal"), ("b2.txt", text) }) task.Baseline[path] = before;
        Put("a-old.txt", "after"u8);
        Put("b-gone.txt", "goes with the proposal"u8);
        if (!removed) Put("b2.txt", "after too"u8);
        session.Ai.Adopt(task);
        await session.Ai.BuildProposalAsync(task);
        task.Status = "ready";
    }

    private static readonly byte[] Latin = [.. "caf"u8, 0xE9];

    [Fact]
    public async Task An_accept_that_would_write_over_a_file_that_is_not_utf8_writes_nothing_at_all()
    {
        await ProposeAlsoAsync(Latin, removed: false);

        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => session.Ai.AcceptAsync(task.Id, true, null, CancellationToken.None));

        Assert.Equal("AMP5257", refused.DiagnosticCode);
        Assert.Equal("before", Text("a-old.txt"));
        Assert.Equal(Latin, File.ReadAllBytes(Live("b2.txt")));
        // not written and taken back: the record holds no write of the first file
        Assert.DoesNotContain(await session.Journal.ReadAllAsync(CancellationToken.None), r => r.Kind == "file.write" && r.PayloadJson.Contains("a-old.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_proposal_that_only_removes_a_file_that_is_not_utf8_is_accepted()
    {
        await ProposeAlsoAsync(Latin, removed: true);

        await session.Ai.AcceptAsync(task.Id, true, null, CancellationToken.None);

        Assert.Equal("after", Text("a-old.txt"));
        Assert.False(File.Exists(Live("b2.txt")));
    }

    [Theory]
    [InlineData(true, "c-new.txt")]
    [InlineData(false, "c-new.txt")]
    [InlineData(true, "samples/two.wav")]
    [InlineData(false, "samples/two.wav")]
    [InlineData(true, "")]
    [InlineData(false, "")]
    public async Task A_failure_or_a_cancel_at_any_place_puts_everything_back_and_the_proposal_can_be_accepted_again(bool whole, string at)
    {
        using CancellationTokenSource stop = new();
        session.Ai.AcceptWrites = path =>
        {
            if (path != at) return;
            if (path.Length == 0) throw new IOException("the disk is full");
            stop.Cancel();
        };
        await Assert.ThrowsAnyAsync<Exception>(() => AcceptAsync(whole, stop.Token));
        NothingOfTheProposal();
        Assert.False(task.Applying);
        Assert.Empty(task.Undo);
        Assert.Empty(task.IncludedPaths);
        session.Ai.AcceptWrites = null;
        await AcceptAsync(whole);
        Assert.Equal("after", Text("a-old.txt"));
        Assert.Null(Text("b-gone.txt"));
        Assert.True(File.Exists(Live("samples/two.wav")));
        await session.Ai.UndoAsync(task.Id, CancellationToken.None);
        NothingOfTheProposal();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_another_program_makes_at_a_planned_place_stops_the_accept_and_stays(bool whole)
    {
        session.Ai.AcceptWrites = path =>
        {
            if (path == "samples/one.wav") Write(Live("samples/two.wav"), Other);
        };
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => AcceptAsync(whole));
        Assert.Equal("AMP5458", refused.DiagnosticCode);
        Assert.Equal(Other, await File.ReadAllBytesAsync(Live("samples/two.wav")));
        File.Delete(Live("samples/two.wav"));
        NothingOfTheProposal();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_text_that_changes_before_it_is_written_is_not_overwritten(bool whole)
    {
        session.Ai.AcceptWrites = path =>
        {
            if (path == "a-old.txt") PutLive(path, "work of the person");
        };
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => AcceptAsync(whole));
        Assert.Equal("AMP5456", refused.DiagnosticCode);
        Assert.Equal("work of the person", Text("a-old.txt"));
        PutLive("a-old.txt", "before");
        NothingOfTheProposal();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_somebody_did_with_a_written_file_before_the_failure_stays_and_is_named(bool whole)
    {
        session.Ai.AcceptWrites = path =>
        {
            if (path.Length > 0) return;
            PutLive("a-old.txt", "after, and more of the person");
            Write(Live("samples/one.wav"), Other);
            throw new IOException("the disk is full");
        };
        await Assert.ThrowsAsync<IOException>(() => AcceptAsync(whole));
        Assert.Equal("after, and more of the person", Text("a-old.txt"));
        Assert.Equal(Other, await File.ReadAllBytesAsync(Live("samples/one.wav")));
        Assert.Contains(task.Log, l => l.Kind == "warn" && l.Text.Contains("a-old.txt", StringComparison.Ordinal) && l.Text.Contains("samples/one.wav", StringComparison.Ordinal));
        Assert.Null(Text("c-new.txt"));
        Assert.False(File.Exists(Live("samples/two.wav")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_written_file_that_somebody_removed_before_the_failure_does_not_come_back(bool whole)
    {
        session.Ai.AcceptWrites = path =>
        {
            if (path.Length > 0) return;
            File.Delete(Live("a-old.txt"));
            throw new IOException("the disk is full");
        };
        await Assert.ThrowsAsync<IOException>(() => AcceptAsync(whole));
        Assert.Null(Text("a-old.txt"));
        Assert.Contains(task.Log, l => l.Kind == "warn" && l.Text.Contains("a-old.txt", StringComparison.Ordinal));
        PutLive("a-old.txt", "before");
        NothingOfTheProposal();   // a file that Accept itself removed does come back
    }

    [Fact]
    public async Task After_a_stop_a_written_file_that_somebody_removed_does_not_come_back()
    {
        task.Writing.Add(new AcceptWrite("a-old.txt", "before", AcceptRecovery.HashOfText("after"), false));
        task.Writing.Add(new AcceptWrite("b-gone.txt", "goes with the proposal", null, false));
        task.Applying = true;
        File.Delete(Live("a-old.txt"));
        File.Delete(Live("b-gone.txt"));
        await session.DisposeAsync();
        new AssistantSessionStore(Live(string.Empty)).SaveTask(task);
        await OpenAsync();
        Assert.Contains(session.Ai.GetTask(task.Id).Log, l => l.Text.StartsWith("Not put back", StringComparison.Ordinal) && l.Text.Contains("a-old.txt", StringComparison.Ordinal));
        Assert.Null(Text("a-old.txt"));
        Assert.Equal("goes with the proposal", Text("b-gone.txt"));
    }

    [Fact]
    public async Task A_failed_second_accept_keeps_what_the_first_one_wrote()
    {
        await session.Ai.AcceptSelectedAsync(task.Id, ["a-old.txt"], string.Empty, null, false, CancellationToken.None);
        session.Ai.AcceptWrites = path => _ = path.Length == 0 ? throw new IOException("the disk is full") : 0;
        await Assert.ThrowsAsync<IOException>(() => session.Ai.AcceptSelectedAsync(task.Id, ["c-new.txt"], string.Empty, null, false, CancellationToken.None));
        Assert.Equal("after", Text("a-old.txt"));
        Assert.Null(Text("c-new.txt"));
        Assert.Equal(["a-old.txt"], task.Undo.Keys);
        Assert.Equal(["a-old.txt"], task.AcceptedPaths);
        session.Ai.AcceptWrites = null;
        await session.Ai.UndoAsync(task.Id, CancellationToken.None);
        NothingOfTheProposal();
    }

    // the program stops after some files; it starts again, and somebody has been at work in between
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task After_a_stop_halfway_only_what_was_written_is_taken_back(bool whole, bool somebodyWorked)
    {
        AcceptWrite[] plan = [];
        bool saved = false;
        session.Ai.AcceptWrites = path =>
        {
            if (path != "samples/two.wav") return;
            AssistantTaskSnapshot record = Assert.Single(new AssistantSessionStore(Live(string.Empty)).SavedTasks(task.SessionId!));
            (saved, plan) = (record.Applying, record.Writing);
            throw new IOException("stands for the stop");
        };
        await Assert.ThrowsAsync<IOException>(() => AcceptAsync(whole));
        Assert.True(saved, "the task was not saved before the first write");
        Assert.Equal(5, plan.Length);
        await session.DisposeAsync();

        // the project as it was at the stop
        PutLive("a-old.txt", somebodyWorked ? "work of the person" : "after");
        File.Delete(Live("b-gone.txt"));
        PutLive("c-new.txt", "plays samples/one.wav and samples/two.wav");
        Write(Live("samples/one.wav"), Sound);
        if (somebodyWorked) Write(Live("samples/two.wav"), Other);
        task.Writing.AddRange(plan);
        task.Applying = true;
        new AssistantSessionStore(Live(string.Empty)).SaveTask(task);
        await OpenAsync();
        AiTask back = session.Ai.GetTask(task.Id);
        Assert.False(back.Applying);
        Assert.Empty(back.Writing);
        Assert.Equal(somebodyWorked, back.Log.Any(l => l.Text.StartsWith("Not put back", StringComparison.Ordinal)));
        if (somebodyWorked)
        {
            Assert.Equal("work of the person", Text("a-old.txt"));
            Assert.Equal(Other, await File.ReadAllBytesAsync(Live("samples/two.wav")));
            PutLive("a-old.txt", "before");
            File.Delete(Live("samples/two.wav"));
        }

        NothingOfTheProposal();
    }

    // 0.3.2 saved the texts from before and the paths, without what it wrote
    [Fact]
    public async Task A_record_of_an_older_version_takes_back_what_the_proposal_can_show_and_leaves_the_rest()
    {
        task.Applying = true;
        task.Undo["a-old.txt"] = "before";
        task.Undo["c-new.txt"] = null;
        task.IncludedPaths.Add("samples/two.wav");
        PutLive("a-old.txt", "after");
        PutLive("c-new.txt", "work of the person");
        Write(Live("samples/two.wav"), Other);
        await session.DisposeAsync();
        new AssistantSessionStore(Live(string.Empty)).SaveTask(task);
        await OpenAsync();
        AiTask back = session.Ai.GetTask(task.Id);
        Assert.False(back.Applying);
        Assert.Equal("before", Text("a-old.txt"));
        Assert.Equal("work of the person", Text("c-new.txt"));
        Assert.Equal(Other, await File.ReadAllBytesAsync(Live("samples/two.wav")));
    }
}
