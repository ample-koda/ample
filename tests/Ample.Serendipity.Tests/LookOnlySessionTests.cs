using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>A session of a revision: every text comes from the revision, and nothing is written or built.</summary>
public sealed class LookOnlySessionTests
{
    private const string Head = "composition \"look\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Song = Head + "import \"fx\"\n\nmidi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\ndemo.fx.twice twice at 2 for 3 {\n  from theme.notes -> source\n}\n";

    [Fact]
    public void A_song_of_a_revision_is_read_with_the_files_of_that_revision_and_nothing_can_change_it() => Check((session, folder) =>
    {
        File.WriteAllText(Path.Combine(folder, "fx.amplec"), Component("repeats"));   // the project as it is now
        string path = Path.Combine(folder, "song.amplet");
        File.WriteAllText(path, Head);
        using StudioSession then = session.AtRevision(new Dictionary<string, string> { ["song.amplet"] = Song, ["fx.amplec"] = Component("copies") });
        Assert.True(then.ReadOnly);
        Assert.False(session.ReadOnly);
        SongDocument song = new(then, path, Song);
        List<string> said = [];
        int refused = 0;
        song.StatusChanged += said.Add;
        song.EditRefused += () => refused++;
        WpfThread.PumpUntil(() => song.Parsed is not null && !song.IsChecking, 0);
        Assert.Contains(song.Parsed!.Spec!.Templates["demo.fx.twice"].Parameters, p => p.Key == "copies");
        Assert.DoesNotContain(song.Diagnostics, d => d.Severity == Ample.Language.Severity.Error);

        song.AddBlock("synth");
        song.SetSongTempo("90");
        song.RestoreText(Head, "typed");
        song.Undo();
        song.Redo();
        Do(song.SaveAsync());
        Assert.Equal(Song, song.Text);
        Assert.False(song.Dirty);
        Assert.True(refused >= 2, "a control that moved is told to show the song again");
        Assert.Contains(said, s => s.Contains(StudioSession.LookOnlyRefusal, StringComparison.Ordinal));
        Assert.Equal(Head, File.ReadAllText(path));
        Assert.Throws<InvalidOperationException>(() => Do(then.SaveFileAsync(path, Song)));
        Assert.Equal(Head, File.ReadAllText(path));
        song.Close();
    });

    [Fact]
    public void A_revision_has_no_drafts_and_no_steps_of_its_own() => Check((session, _) =>
    {
        session.Drafts.Save("song.amplet", Head, "work in progress", DateTimeOffset.UtcNow);
        using StudioSession then = session.AtRevision(new Dictionary<string, string> { ["song.amplet"] = Song });
        Assert.Empty(then.Drafts.All());
        Assert.NotEqual(session.Drafts.Folder, then.Drafts.Folder);
        Assert.Single(session.Drafts.All());
        session.Drafts.Delete("song.amplet");
    });

    [Fact]
    public void A_text_and_a_component_of_a_revision_are_read_only_too() => Check((session, folder) =>
    {
        using StudioSession then = session.AtRevision(new Dictionary<string, string> { ["fx.amplec"] = Component("copies"), ["song.amplet"] = Song });
        TextFileDocument doc = new(then, Path.Combine(folder, "fx.amplec"), Component("copies"));
        doc.RestoreText("other", "typed");
        Assert.Equal(Component("copies"), doc.Text);
        Assert.False(doc.Dirty);
        Do(doc.SaveAsync());
        Assert.False(File.Exists(Path.Combine(folder, "fx.amplec")));
        doc.Close();
    });

    private static string Component(string property) =>
        $"component demo.fx.twice version 1.0.0 {{\n  id \"com.demo.twice\"\n  input source: Notes\n  property {property}: Int = 2\n  output notes: Notes\n  process {{\n"
        + $"    for i in 0..{property} {{\n      emit source |> shift(i * 1bar)\n    }}\n  }}\n}}\n";

    private static void Check(Action<StudioSession, string> body) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string folder = Directory.CreateTempSubdirectory("ample-look-").FullName;
        try
        {
            string project = Path.Combine(folder, "project");
            Task<StudioSession> opening = StudioSession.OpenAsync(project, global::Ample.Testing.RepoRoot.Folder);
            Do(opening);
            using StudioSession session = opening.Result;
            body(session, project);
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }
    });

    private static void Do(Task work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, 0);
        work.GetAwaiter().GetResult();
    }
}
