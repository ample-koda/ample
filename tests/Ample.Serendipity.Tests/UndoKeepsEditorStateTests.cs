using System.IO;
using ICSharpCode.AvalonEdit.Folding;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Undo and Redo of a graphical edit (a pan the mixer writes) replace only the changed part of the source, as the edit itself does: the caret moves with
/// the edit only and a folded block stays folded (they went to line 1 and every block opened when the whole text was set again).
/// </summary>
[Collection(FlakyUnderLoad.Name)]
public sealed class UndoKeepsEditorStateTests
{
    private const string Song = "composition \"t\" { ample 1  tempo 100  master-seed 5 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "synth a {\n  from c.notes -> notes\n}\n\n"
        + "mixer mix {\n  from a.audio -> audio1\n}\n\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    // the folding of the block whose header starts with this text (a folding starts at its opening brace)
    private static FoldingSection Fold(SongDocument doc, string header)
    {
        int brace = doc.Text.IndexOf('{', doc.Text.IndexOf(header, StringComparison.Ordinal));
        return doc.SourceEditor.Foldings.AllFoldings.Single(f => f.StartOffset == brace);
    }

    [Fact]
    public async Task Undo_and_redo_of_a_mixer_write_keep_the_caret_and_the_folds()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-undo-state-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "undo.amplet"), Song);
            WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);

            Fold(doc, "midi-clip c").IsFolded = true;
            int Caret() => doc.SourceEditor.CaretIndex;
            int Master() => doc.Text.IndexOf("master master", StringComparison.Ordinal) + 3;
            doc.SourceEditor.CaretIndex = Master();

            doc.SetParameter("mix", "pan", "10");   // the mixer's write of a wheel turn
            string edited = doc.Text;
            Assert.Contains("pan 10", edited, StringComparison.Ordinal);
            Assert.Equal(Master(), Caret());
            Assert.True(Fold(doc, "midi-clip c").IsFolded);

            doc.Undo();
            Assert.Equal(Song, doc.Text);
            Assert.True(Fold(doc, "midi-clip c").IsFolded);   // the folded block stays folded
            Assert.Equal(Master(), Caret());   // moved back by the edit only, not to line 1

            doc.Redo();
            Assert.Equal(edited, doc.Text);
            Assert.Equal(Master(), Caret());
            Assert.True(Fold(doc, "midi-clip c").IsFolded);
        });
    }
}
