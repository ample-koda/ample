using System.IO;
using Ample.Storage.BlackBox;
using Ample.Storage.History;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The whole way of the acts that replace the files, on a real project with real open documents: unsaved work, drafts, the branch, and what every tab shows
/// afterwards. Only the questions are answered by the test.
/// </summary>
public sealed class OpenProjectFilesTests
{
    private const string One = "composition \"one\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Two = "composition \"two\" { ample 4  tempo 90  master-seed 1 }\n";
    private const string Edited = "composition \"edited\" { ample 4  tempo 70  master-seed 1 }\n";

    [Fact]
    public void Going_to_a_branch_shows_its_files_and_Undo_brings_the_unsaved_text_back() => Check(rig =>
    {
        SongDocument song = rig.Song("song.amplet", One);
        TextFileDocument notes = rig.Text("notes.txt", "first notes");
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("try", null));
        rig.Write("song.amplet", Two);
        song.RestoreText(Two, "typed");
        song.MarkSaved(Two);
        Do(rig.Session.CheckpointAsync("second"));
        song.RestoreText(Edited, "typed");
        Assert.True(song.Dirty);

        rig.Answer = UnsavedAnswer.Cancel;
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Equal(Edited, song.Text);
        Assert.Equal(Two, rig.Read("song.amplet"));
        Assert.Contains("song.amplet", rig.Asked[^1]);

        rig.Answer = UnsavedAnswer.Discard;
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Equal(One, rig.Read("song.amplet"));
        Assert.Equal(One, song.Text);
        Assert.False(song.Dirty);
        Assert.Equal("first notes", notes.Text);
        Assert.False(notes.Dirty);
        Assert.Equal(One, rig.Known[song]);   // the check for changes by other programs knows this text
        Assert.Equal(DiskState.Same, DiskConflicts.Decide(rig.Read("song.amplet")!, rig.Known[song], song.Text, song.Dirty, null));
        Assert.Equal("On try.", rig.Said[^1]);
        song.Undo();
        song.Undo();
        Assert.Equal(Edited, song.Text);
        Assert.True(song.Dirty);
        Do(rig.Session.Redux.FlushAsync(TimeSpan.FromSeconds(3)));
        Assert.Contains(Do(rig.Session.ReadReduxPageAsync(long.MaxValue, r => r.PayloadJson.Contains("Loaded the branch try", StringComparison.Ordinal), default)), _ => true);
    });

    [Fact]
    public void Revert_takes_the_recovery_draft_away_at_once() => Check(rig =>
    {
        foreach (IStudioDocument doc in new IStudioDocument[] { rig.Song("song.amplet", One), rig.Text("notes.txt", "first notes") })
        {
            string path = rig.Session.RelativePath(doc.Path);
            doc.RestoreText(Edited, "typed");
            Assert.True(doc.KeepDraft());
            Assert.Equal(Edited, rig.Session.Drafts.Load(path)!.Text);
            Assert.True(doc.Revert());
            Assert.Null(rig.Session.Drafts.Load(path));   // a Studio that ends now has nothing to offer the next time

            doc.RestoreText(Edited, "typed again");
            Assert.True(doc.KeepDraft());
            Assert.Equal(Edited, rig.Session.Drafts.Load(path)!.Text);
        }
    });

    [Fact]
    public void A_file_that_the_branch_does_not_hold_closes_its_tab_and_comes_back_with_the_branch() => Check(rig =>
    {
        rig.Song("song.amplet", One);
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("try", null));
        TextFileDocument extra = rig.Text("extra.txt", "only on garage");
        Do(rig.Session.CheckpointAsync("with extra"));
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Null(rig.Read("extra.txt"));
        Assert.DoesNotContain(extra, rig.Open);
        Assert.Contains("extra.txt", rig.Said[^1]);
        Assert.Empty(rig.Asked);
        Do(rig.Flows.GoToLineAsync("garage"));
        Assert.Equal("only on garage", rig.Read("extra.txt"));
    });

    [Fact]
    public void What_was_typed_during_the_switch_in_a_file_that_is_gone_stays_in_Redux_and_nothing_is_asked() => Check(rig =>
    {
        TextFileDocument extra = rig.Text("extra.txt", "only on garage");
        extra.RestoreText("typed while the files were replaced", "typed");
        File.Delete(extra.Path);
        Assert.Equal(["extra.txt"], Do(rig.Files.ReloadAsync("Loaded the branch try")));   // Close of the test refuses a document with changes
        Assert.Empty(rig.Open);
        Do(rig.Session.Redux.FlushAsync(TimeSpan.FromSeconds(3)));
        Assert.NotEmpty(Do(rig.Session.ReadReduxPageAsync(
            long.MaxValue, r => r.PayloadJson.Contains("typed while the files were replaced", StringComparison.Ordinal), default)));
    });

    [Fact]
    public void Save_first_writes_the_open_files_and_the_drafts_of_closed_ones() => Check(rig =>
    {
        SongDocument song = rig.Song("song.amplet", One);
        rig.Write("notes.txt", "first notes");
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("try", null));
        song.RestoreText(Two, "typed");
        rig.Session.Drafts.Save("notes.txt", "first notes", "notes of the draft", DateTimeOffset.UtcNow);
        rig.Answer = UnsavedAnswer.Save;
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Equal(One, song.Text);
        Assert.Empty(rig.Session.Drafts.All());
        Do(rig.Flows.GoToLineAsync("garage"));
        Assert.Equal(Two, song.Text);
        Assert.Equal("notes of the draft", rig.Read("notes.txt"));
    });

    [Fact]
    public void A_discarded_draft_keeps_its_text_in_Redux() => Check(rig =>
    {
        rig.Song("song.amplet", One);
        rig.Write("notes.txt", "first notes");
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("try", null));
        rig.Session.Drafts.Save("notes.txt", "older notes", "notes of the draft", DateTimeOffset.UtcNow);
        UnsavedItem item = Assert.Single(rig.Files.Unsaved());
        Assert.True(item.Conflict);
        rig.Answer = UnsavedAnswer.Discard;
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Empty(rig.Session.Drafts.All());
        Assert.Equal("first notes", rig.Read("notes.txt"));
        Do(rig.Session.Redux.FlushAsync(TimeSpan.FromSeconds(3)));
        IReadOnlyList<JournalRecord> kept = Do(rig.Session.ReadReduxPageAsync(
            long.MaxValue, r => r.PayloadJson.Contains("Discarded a recovery draft", StringComparison.Ordinal), default));
        Assert.Contains("the draft", Assert.Single(kept).PayloadJson);
    });

    [Fact]
    public void A_file_outside_the_project_is_left_alone() => Check(rig =>
    {
        rig.Song("song.amplet", One);
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("try", null));
        string outside = Path.Combine(rig.Folder, "outside.txt");
        File.WriteAllText(outside, "mine");
        TextFileDocument doc = new(rig.Session, outside, "mine");
        rig.Open.Add(doc);
        doc.RestoreText("mine, changed", "typed");
        Do(rig.Flows.GoToLineAsync("try"));
        Assert.Empty(rig.Asked);
        Assert.Equal("mine, changed", doc.Text);
        Assert.True(doc.Dirty);
        doc.MarkSaved(doc.Text);
    });

    [Fact]
    public void A_promote_on_studio_shows_the_files_of_garage() => Check(rig =>
    {
        SongDocument song = rig.Song("song.amplet", One);
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Flows.PromoteAsync());
        rig.Write("song.amplet", Two);
        song.RestoreText(Two, "typed");
        song.MarkSaved(Two);
        Do(rig.Session.CheckpointAsync("second"));
        Do(rig.Flows.GoToLineAsync("studio"));
        Assert.Equal(One, song.Text);
        Do(rig.Flows.PromoteAsync());
        Assert.Equal(Two, song.Text);
        Assert.False(song.Dirty);
        Assert.Equal("studio is now what garage was.", rig.Said[^1]);
    });

    [Fact]
    public void A_mirror_of_a_server_has_its_history_there() => Check(rig =>
    {
        rig.Session.Upstream = (_, _, _) => Task.CompletedTask;
        Do(rig.Flows.GoToLineAsync("studio"));
        Assert.Contains("This project is on a server", rig.Said[^1]);
        Assert.False(rig.Session.HasHistory);
        Assert.Contains("on a server", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => Do(rig.Session.CheckpointAsync("x"))).Message);
        Assert.False(rig.Session.SourceControl.CanTurnOn);
        rig.Session.Upstream = null;
    });

    private static void Check(Action<Rig> body) => WpfThread.Run(() =>
    {
        // what follows an await must come back to this thread, as in the window (WpfThread gives a check no context)
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        using Rig rig = new();
        body(rig);
    });

    // the work continues on this thread, as in the window: the message loop runs until it is done
    private static void Do(Task work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, 0);
        work.GetAwaiter().GetResult();
    }

    private static T Do<T>(Task<T> work)
    {
        Do((Task)work);
        return work.Result;
    }

    // a project with documents as the window holds them; the questions have fixed answers
    private sealed class Rig : IDisposable, IHistoryDesk
    {
        public Rig()
        {
            Folder = Directory.CreateTempSubdirectory("ample-open-").FullName;
            Session = Do(StudioSession.OpenAsync(Path.Combine(Folder, "project"), global::Ample.Testing.RepoRoot.Folder)).WithSourceControl(Path.Combine(Folder, "home"));
            Files = new OpenProjectFiles(Session)
            {
                Open = () => Open,
                Save = async doc =>
                {
                    await doc.SaveAsync();
                    return !doc.Dirty;
                },
                Close = doc =>
                {
                    Assert.False(doc.Dirty);   // a tab that closes here must not ask about saving
                    doc.Close();
                    Open.Remove(doc);
                    return Task.CompletedTask;
                },
                OpenFile = _ => Task.CompletedTask,
                Loaded = (doc, disk) => Known[doc] = disk,
            };
            Flows = new HistoryFlows(Session, this);
        }

        public string Folder { get; }

        public StudioSession Session { get; }

        public OpenProjectFiles Files { get; }

        public HistoryFlows Flows { get; }

        public List<IStudioDocument> Open { get; } = [];

        public Dictionary<IStudioDocument, string> Known { get; } = [];

        public List<string> Asked { get; } = [];

        public List<string> Said { get; } = [];

        public UnsavedAnswer Answer { get; set; }

        public bool LookOnly => false;

        public bool Current => true;

        public SongDocument Song(string path, string text) => Add(new SongDocument(Session, Write(path, text), text));

        public TextFileDocument Text(string path, string text) => Add(new TextFileDocument(Session, Write(path, text), text));

        public string Write(string path, string text)
        {
            string full = Path.Combine(Session.ProjectRoot, path);
            File.WriteAllText(full, text);
            return full;
        }

        public string? Read(string path) => Files.Read(path);

        public void Dispose()
        {
            foreach (IStudioDocument doc in Open) doc.Close();
            foreach (RecoveryDraft draft in Session.Drafts.All()) Session.Drafts.Delete(draft.Path);
            Session.Dispose();
            try { Directory.Delete(Folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }

        public void LeaveLookOnly()
        {
        }

        public void Say(string text, bool problem = false) => Said.Add(text);

        public IDisposable Busy(string text) => new MemoryStream();

        public IReadOnlyList<UnsavedItem> Unsaved() => Files.Unsaved();

        public Task<bool> SaveOpenAsync() => Files.SaveAsync();

        public void RevertOpen() => Files.Revert();

        public Task WriteDraftAsync(RecoveryDraft draft) => Files.WriteDraftAsync(draft);

        public void DiscardDraft(RecoveryDraft draft) => Files.DiscardDraft(draft);

        public Task OpenAsync(string path) => Task.CompletedTask;

        public void FilesWillChange() => Files.WillChange();

        public Task<IReadOnlyList<string>> ReloadAsync(string description) => Files.ReloadAsync(description);

        public UnsavedAnswer AskUnsaved(IReadOnlyList<UnsavedItem> items, string action)
        {
            Asked.Add(string.Join(", ", items.Select(i => i.Path)) + ": " + action);
            return Answer;
        }

        public DraftAnswer AskDraft(RecoveryDraft draft) => DraftAnswer.Cancel;

        public CheckpointChoice? AskCheckpoint(string branch) => null;

        public bool AskTagInstead(string name) => false;

        public string? AskBranch(IReadOnlyList<string> names) => null;

        public string? AskMainBranch(IReadOnlyList<string> names) => null;

        public bool AskRestore(string checkpoint, string branch) => false;

        public string? AskRename(string name, IReadOnlyList<string> taken) => null;

        public string? AskFork(string checkpoint, IReadOnlyList<string> taken) => null;

        public void ShowWhereItIs(string? from)
        {
        }

        public void SayWithUndo(string text, Func<Task> undo) => Say(text);

        public (string Name, string Reason)? AskTag(string checkpoint, IReadOnlyList<string> taken) => null;

        public string? AskTagTarget(HistoryTag tag, HistorySnapshot history) => null;

        public string? AskMergeBranch(IReadOnlyList<string> names, string into) => null;

        public IReadOnlySet<MergeChoice>? AskMerge(ProjectMerge merge) => null;

        public Ample.Language.AmpleDocument Parse(string text, IReadOnlyDictionary<string, string> files) => throw new NotSupportedException();

        public bool AskPromote(PromotePreview preview) => true;

        public Task<bool> DangerAsync(DangerRequest request) => Task.FromResult(false);

        private T Add<T>(T doc)
            where T : IStudioDocument
        {
            Open.Add(doc);
            return doc;
        }
    }
}
