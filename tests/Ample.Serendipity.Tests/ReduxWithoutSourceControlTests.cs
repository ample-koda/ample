using System.Windows.Controls;
using Ample.Storage.History;
using AvalonDock.Layout;
using Microsoft.Data.Sqlite;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// AMPLE Redux and undo are not source control: in the real main window, with source control off, typing, undo, redo, the Redux tab, rebuilding a step, restoring a text,
/// Save all and opening the project again all work, and none of it makes a history.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class ReduxWithoutSourceControlTests
{
    private const string Typed = "# typed by the test\n";

    [Fact]
    public void Redux_works_fully_and_no_history_appears() => Check(
        rig =>
        {
            Assert.False(rig.Session.SourceControl.IsOn);
            UseEverything(rig);
            // .ample/history.db itself may be there: the takes of the builds are in the same file. There is no history in it.
            Assert.Empty(HistoryTables(rig.File(".ample/history.db")));
        },
        sourceControl: false,
        history: false);

    [Fact]
    public void Redux_works_fully_beside_a_history_that_is_kept_and_does_not_grow() => Check(
        rig =>
        {
            string[] before = Revisions(rig);
            Assert.Equal(["second", "first snapshot"], before.Select(r => r.Split('|')[1]));
            UseEverything(rig);
            Assert.Equal(before, Revisions(rig));
        },
        sourceControl: false);

    private static void UseEverything(MainWindowRig rig)
    {
        MainWindow window = rig.Window;
        SongDocument song = rig.Song;

        // typing in the editor, as keys do it (after the first check of the opened text: until then typing is no step of Undo); undo and redo
        WpfThread.PumpUntil(() => song.ViewsAreCurrent, 0);
        song.SourceEditor.Editor.CaretOffset = 0;
        song.SourceEditor.Editor.TextArea.PerformTextInput(Typed);
        string after = song.Text;
        Assert.Contains("typed by the test", after);
        song.Undo();
        Assert.Equal(Two, song.Text);
        song.Redo();
        Assert.Equal(after, song.Text);

        // Save all through its command: it saves, and makes no checkpoint
        MainWindow.SaveAllCommand.Execute(null, window);
        WpfThread.PumpUntil(() => !song.Dirty, 0);
        Assert.Equal(after, System.IO.File.ReadAllText(rig.File("song.amplet")));

        // the Redux tab shows the steps; the step that typed is rebuilt and the text before it is put back
        ReduxView redux = OpenRedux(window);
        WpfThread.PumpUntil(() => TypedStep(redux) >= 0, 0);
        ListBox list = DialogParts.Named<ListBox>(redux, "Redux records");
        list.SelectedIndex = TypedStep(redux);
        WpfThread.PumpUntil(() => RestoreBefore(redux) is not null, 0);
        rig.Expect("Restore song.amplet", d => DialogParts.Invoke(DialogParts.All<Button>(d).Single(b => b.Content as string == "Restore")));
        DialogParts.Invoke(RestoreBefore(redux)!);
        WpfThread.PumpUntil(() => song.Text == Two, 0);
        song.Undo();
        Assert.Equal(after, song.Text);
        song.Redo();
        Do(song.SaveAsync());

        // closed and opened again: the text and the steps are there
        Do(window.OpenProjectAsync(rig.Session.ProjectRoot));
        WpfThread.PumpUntil(() => window.OpenDocuments().OfType<SongDocument>().Any(), 0);
        Assert.NotSame(song, rig.Song);
        Assert.Equal(Two, rig.Song.Text);
        ReduxView again = OpenRedux(window);
        WpfThread.PumpUntil(() => TypedStep(again) >= 0, 0);
        Assert.False(rig.Session.SourceControl.IsOn);
    }

    private static ReduxView OpenRedux(MainWindow window)
    {
        MainWindow.ReduxCommand.Execute(null, window);
        ReduxView? view = null;
        WpfThread.PumpUntil(() => (view = window.Dock.Layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).OfType<ReduxView>().FirstOrDefault()) is not null, 0);
        return view!;
    }

    // the step that put the text in: its line says what was typed
    private static int TypedStep(ReduxView view) => view.Shown.ToList().FindIndex(e => e.Path == "song.amplet" && e.StudioKind == ReduxKind.Typing);

    private static Button? RestoreBefore(ReduxView view) => DialogParts.All<Button>(view).SingleOrDefault(b => b.Content as string == "Restore the text before this step");

    // the tables of the history start with h_; the first snapshot makes them
    private static List<string> HistoryTables(string file)
    {
        List<string> found = [];
        if (!System.IO.File.Exists(file)) return found;
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'h!_%' ESCAPE '!'";
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read()) found.Add(reader.GetString(0));
        return found;
    }

    private static string[] Revisions(MainWindowRig rig) => [.. HistoryPeek.Newest(rig.Session.ProjectRoot, 100).Select(r => $"{r.NodeId}|{r.Message}")];
}
