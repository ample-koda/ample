using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Typed text is a step of Undo whenever it is typed: also before the first check of a song that was just opened, right after an Undo and right after an edit of the
/// Studio. It went by whether a check waited, so those keys had no step: Undo took the change before them too, and a Redo threw them away.
/// </summary>
public sealed class UndoOfTypingTests
{
    private const string Song = "composition \"t\" { ample 1  tempo 100  master-seed 5 }\n\nmixer mix {\n  pan 0\n}\n";

    [Fact]
    public Task Text_typed_before_the_first_check_is_undone() => CheckAsync((doc, _) =>
    {
        Assert.True(doc.IsChecking);
        Type(doc, "a");
        Type(doc, "b");
        Assert.True(doc.IsChecking);   // the first check has not ended
        doc.Undo();
        Assert.Equal(Song, doc.Text);
        doc.Redo();
        Assert.Equal(Song + "ab", doc.Text);
    });

    [Fact]
    public Task Text_typed_right_after_an_undo_is_its_own_step_and_a_redo_does_not_take_it_away() => CheckAsync((doc, checkedNow) =>
    {
        checkedNow();
        Type(doc, "a");
        checkedNow();
        Type(doc, "b");
        checkedNow();
        doc.Undo();
        Assert.Equal(Song + "a", doc.Text);
        Type(doc, "x");   // no check ran in between
        Type(doc, "y");
        doc.Redo();
        Assert.Equal(Song + "axy", doc.Text);
        doc.Undo();
        Assert.Equal(Song + "a", doc.Text);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task Text_typed_right_after_an_edit_of_the_studio_is_its_own_step() => CheckAsync((doc, checkedNow) =>
    {
        checkedNow();
        doc.SetParameter("mix", "pan", "10");
        string edited = doc.Text;
        Assert.NotEqual(Song, edited);
        Type(doc, "x");
        doc.Undo();
        Assert.Equal(edited, doc.Text);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task Text_typed_around_an_edit_of_the_studio_without_a_pause_is_two_steps() => CheckAsync((doc, checkedNow) =>
    {
        checkedNow();
        Type(doc, "a");
        doc.SetParameter("mix", "pan", "10");
        string edited = doc.Text;
        Type(doc, "b");
        doc.Undo();
        Assert.Equal(edited, doc.Text);
        doc.Undo();
        Assert.Equal(Song + "a", doc.Text);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task An_edit_of_the_studio_before_the_first_check_is_undone() => CheckAsync((doc, _) =>
    {
        doc.SetParameter("mix", "pan", "10");
        Assert.NotEqual(Song, doc.Text);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task An_edit_taken_back_while_the_views_fill_leaves_no_view_half_filled() => CheckAsync((doc, checkedNow) =>
    {
        int filled = 0, stopped = 0;
        doc.Checked += _ => filled++;
        doc.BeforeBoard += () =>
        {
            if (stopped++ > 0) return;
            doc.Dispatcher.BeginInvoke(() => { doc.SetParameter("mix", "pan", "10"); doc.Undo(); });   // comes before the check goes on with the views
        };
        checkedNow();
        Assert.Equal(Song, doc.Text);
        Assert.True(stopped > 1 && filled > 0, "the check of the same text did not fill the views that the edit had stopped");
    });

    [Fact]
    public Task Typing_without_a_pause_stays_one_step_and_a_pause_starts_the_next() => CheckAsync((doc, checkedNow) =>
    {
        checkedNow();
        foreach (string key in (string[])["a", "b", "c"]) Type(doc, key);
        checkedNow();
        foreach (string key in (string[])["d", "e"]) Type(doc, key);
        doc.Undo();
        Assert.Equal(Song + "abc", doc.Text);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
        doc.Undo();   // nothing is left
        Assert.Equal(Song, doc.Text);
    });

    private static void Type(SongDocument doc, string text) => doc.SourceEditor.Editor.Document.Insert(doc.SourceEditor.Editor.Document.TextLength, text);

    // the messages of the thread (the checks among them) run only in checkedNow, so what is typed between two of those comes without a pause
    private static async Task CheckAsync(Action<SongDocument, Action> check)
    {
        string folder = Directory.CreateTempSubdirectory("ample-undo-typing-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            WpfThread.Run(() =>
            {
                // as in the Studio: the check goes on with the views on this thread
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                SongDocument doc = new(session, Path.Combine(folder, "project", "undo.amplet"), Song);
                Action checkedNow = () => WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
                check(doc, checkedNow);
                checkedNow();   // nothing of the last check is left when the session closes
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a draft or a step of Redux is still being written */ }
        }
    }
}
