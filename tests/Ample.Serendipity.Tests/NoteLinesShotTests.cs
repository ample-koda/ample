using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Pictures of notes one to a line in the editor (hints, a folded line, an expanded block, the quick actions of Alt+Enter and of the right-click menu, the
/// question of a big expand) at 100, 125 and 150 %, from the Studio's own visuals (written only when AMPLE_SHOTS_DIR is set).
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class NoteLinesShotTests
{
    private static readonly SpecData Spec = LoadSpec();

    private const string Head = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n# Agjpqy ÉÅ\n";

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static string Clip(int count) =>
        "midi-clip lead {\n  notes " + string.Join(' ', Enumerable.Range(0, count).Select(i => $"{1 + (i / 4)}:{i % 4}:1:{43 + (i % 3 * 2)}:{100 - (i % 4 * 6)}"))
        + $"\n  bars {1 + ((count - 1) / 4)}\n}}\n";

    [Fact]
    public void The_notes_views_are_drawn_whole()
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

            // the hints after every note of a short line, and a chip with descenders and accents alone
            Shot(Head + Clip(4), 900, (editor, _) => Save(editor, scale, Path.Combine(dir, $"notes-expand-studio-hints-{tag}.png")));
            Save(CodeEditor.Chip("Agjpqy ÉÅ · 1 beat · v100", 13 * 0.75, "x"), scale, Path.Combine(dir, $"notes-expand-studio-chip-{tag}.png"));

            // a line wider than the editor: folded to its summary
            Shot(Head + Clip(16), 520, (editor, _) => Save(editor, scale, Path.Combine(dir, $"notes-expand-studio-fold-{tag}.png")));

            // the block after Expand notes, with - in the gutter
            Shot(Head + Clip(4), 900, (editor, _) =>
            {
                string text = editor.Text;
                editor.TextReplaced += (t, _) => editor.Text = t;
                Assert.True(editor.RunLineAction("notes.expand", LineOf(text, "notes ")));
                editor.Editor.TextArea.TextView.UpdateLayout();
                Save(editor, scale, Path.Combine(dir, $"notes-expand-studio-expanded-{tag}.png"));
            });

            // Alt+Enter on the notes line: the list opens under the line
            Shot(Head + Clip(4), 900, (editor, win) =>
            {
                editor.Editor.CaretOffset = editor.Editor.Document.GetLineByNumber(LineOf(editor.Text, "notes ")).Offset + 4;
                Assert.True(editor.RunCommand("quick-actions-alt"));
                ContextMenu menu = editor.quickMenu!;
                WpfThread.PumpUntil(() => menu.IsLoaded && menu.ActualWidth > 0, leastMs: 0, limitMs: 5000);
                Rect caret = editor.Editor.TextArea.Caret.CalculateCaretRectangle();
                Point at = editor.Editor.TextArea.TextView.TranslatePoint(new Point(caret.Left, caret.Bottom), editor);
                SaveWith(editor, menu, at, scale, Path.Combine(dir, $"notes-expand-studio-alt-enter-{tag}.png"));
                menu.IsOpen = false;
            });

            // the right-click menu of the notes line: Quick actions on top
            Shot(Head + Clip(4), 900, (editor, _) =>
            {
                editor.Editor.CaretOffset = editor.Editor.Document.GetLineByNumber(LineOf(editor.Text, "notes ")).Offset + 4;
                ContextMenu menu = new() { FontSize = 12 };
                editor.FillContextMenu(menu);
                menu.PlacementTarget = editor;
                menu.IsOpen = true;
                WpfThread.PumpUntil(() => menu.IsLoaded && menu.ActualWidth > 0, leastMs: 0, limitMs: 5000);
                Save(menu, scale, Path.Combine(dir, $"notes-expand-studio-right-click-{tag}.png"));
                menu.IsOpen = false;
            });

            // the question before a big expand
            string question = LineActions.At(Head + Clip(40), LineOf(Head + Clip(40), "notes ") - 1).First(a => a.Id == "notes.expand").Question!;
            ChoiceDialog dialog = new("Expand notes", question, ["Expand", "Cancel"], null, null, StudioMessageKind.Question, 1);
            dialog.Show();
            dialog.UpdateLayout();
            try
            {
                Save(dialog, scale, Path.Combine(dir, $"notes-expand-studio-ask-{tag}.png"));
            }
            finally
            {
                dialog.Close();
            }
        }
    }

    private static int LineOf(string text, string part) => text[..text.IndexOf(part, StringComparison.Ordinal)].Count(c => c == '\n') + 1;

    internal static void Shot(string text, double width, Action<CodeEditor, Window> body)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)) };
        Window win = new() { Width = width, Height = 300, Content = editor };
        win.Show();
        try
        {
            editor.Text = text;
            win.UpdateLayout();
            body(editor, win);
        }
        finally
        {
            win.Close();
        }
    }

    private static RenderTargetBitmap Render(FrameworkElement element, double scale)
    {
        element.UpdateLayout();
        FrameworkElement size = element is Window && VisualTreeHelper.GetChild(element, 0) is FrameworkElement root ? root : element;   // a window: its template root (the client area)
        RenderTargetBitmap bmp = new((int)Math.Ceiling(size.ActualWidth * scale), (int)Math.Ceiling(size.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(element);
        return bmp;
    }

    internal static void Save(FrameworkElement element, double scale, string path)
    {
        if (element.ActualWidth <= 0)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
        }

        Write(Render(element, scale), path);
    }

    // the editor with the list drawn where it opens (a popup is a window of its own)
    internal static void SaveWith(FrameworkElement editor, FrameworkElement menu, Point at, double scale, string path)
    {
        RenderTargetBitmap back = Render(editor, scale);
        RenderTargetBitmap front = Render(menu, scale);
        DrawingVisual visual = new();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(back, new Rect(0, 0, editor.ActualWidth, editor.ActualHeight));
            dc.DrawImage(front, new Rect(at.X, at.Y, menu.ActualWidth, menu.ActualHeight));
        }

        double height = Math.Max(editor.ActualHeight, at.Y + menu.ActualHeight);
        RenderTargetBitmap all = new((int)Math.Ceiling(editor.ActualWidth * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        all.Render(visual);
        Write(all, path);
    }

    private static void Write(BitmapSource bmp, string path)
    {
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using FileStream file = File.Create(path);
        png.Save(file);
    }
}
