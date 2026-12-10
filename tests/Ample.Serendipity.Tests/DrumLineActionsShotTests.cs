using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pictures of a drum pattern in the editor (hints, folded, expanded, the right-click menu where it opens) at 100, 125 and 150 %, from the Studio's own
/// visuals (written only when AMPLE_SHOTS_DIR is set).
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class DrumLineActionsShotTests
{
    private const string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n# Agjpqy ÉÅ\ndrums d {\n  kit ample-circuit\n"
        + "  pattern kick:x.......x.......@l-2 snare:....x.......x... hat:x.x.x.x.x.x.x.x.\n}\n\n# last line: Agjpqy ÉÅ\n";

    private const int PatternLine = 6;

    [Fact]
    public void The_drum_views_are_drawn_whole()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Exception? failed = null;
        WpfThread.Run(() => { try { Shoot(dir); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static void Shoot(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (double scale in new[] { 1.0, 1.25, 1.5 })
        {
            string tag = $"{scale * 100:0}";
            NoteLinesShotTests.Shot(Song, 900, (editor, _) => NoteLinesShotTests.Save(editor, scale, Path.Combine(dir, $"drums-expand-studio-hints-{tag}.png")));
            NoteLinesShotTests.Shot(Song, 900, (editor, _) =>
            {
                editor.ToggleNotesFold(PatternLine);
                editor.Editor.TextArea.TextView.UpdateLayout();
                NoteLinesShotTests.Save(editor, scale, Path.Combine(dir, $"drums-expand-studio-folded-{tag}.png"));
            });
            NoteLinesShotTests.Shot(Song, 900, (editor, _) =>
            {
                editor.TextReplaced += (t, _) => editor.Text = t;
                Assert.True(editor.RunLineAction("drums.expand", PatternLine));
                editor.Editor.TextArea.TextView.UpdateLayout();
                NoteLinesShotTests.Save(editor, scale, Path.Combine(dir, $"drums-expand-studio-expanded-{tag}.png"));
            });
            NoteLinesShotTests.Shot(Song, 900, (editor, _) =>
            {
                // the right-click menu drawn where it opens: under the pattern line
                editor.Editor.TextArea.Caret.Line = PatternLine;
                ContextMenu menu = new() { FontSize = 12 };
                editor.FillContextMenu(menu);
                Rect placed = editor.PlaceContextMenu(menu, PatternLine, new Point(40, 10))!.Value;
                menu.IsOpen = true;
                WpfThread.PumpUntil(() => menu.IsLoaded && menu.ActualWidth > 0, leastMs: 0, limitMs: 5000);
                Point at = editor.Editor.TextArea.TextView.TranslatePoint(placed.TopLeft, editor);
                NoteLinesShotTests.SaveWith(editor, menu, at, scale, Path.Combine(dir, $"drums-expand-studio-right-click-{tag}.png"));
                menu.IsOpen = false;
            });
        }
    }
}
