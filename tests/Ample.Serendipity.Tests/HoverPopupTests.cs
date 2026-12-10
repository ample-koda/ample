using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The hover popup of the source editor (owner rules 2026-12-08): it never covers the hovered line or token, also on the last visible line and at the right edge;
/// it grows into the details of a value with Play and Loop; Play says why it cannot play; closing it stops what it plays.
/// </summary>
public sealed class HoverPopupTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static readonly string Song = "composition \"p\" { ample 2  tempo 120  master-seed 3 }\n\nmidi-clip lead at 1 for 4 {\n  notes 1:0:1:45:100\n}\n\n"
        + "transpose up {\n  from lead.notes -> notes\n  semitones 12\n}\n\npiano keys {\n  from up.notes -> notes\n}\n\n"
        + string.Concat(Enumerable.Range(1, 40).Select(i => $"# filler {i}\n"))
        + "midi-clip lead2 at 1 for 4 {\n  notes 2:0:1:47:100\n}\n\nmidi-clip lead3 at 1 for 4 {\n  notes "
        + string.Join(' ', Enumerable.Range(0, 16).Select(i => $"3:{i % 4}:1:{50 + i}:90")) + "\n}\n";

    // the note hints and the folds of wide notes lines (notes-expand) are off, as in the web tests: they move the text the placement cases measure
    private static (CodeEditor Editor, Window Window) Editor(double width, bool noteView = false)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)), HoverDetailsDelay = 0, FoldWideNotes = noteView, NoteHints = noteView };
        Window win = new() { Width = width, Height = 320, Content = editor };
        win.Show();
        editor.Text = Song;
        win.UpdateLayout();
        return (editor, win);
    }

    // the popup of the value at a piece of text, grown into its details, with its box and the token's box in the text view
    private static (TipBox Popup, TipBox Token, string Side) Open(CodeEditor editor, string needle)
    {
        Assert.True(editor.OpenValueTipAt(needle), needle);
        editor.ExpandTip();
        WpfThread.PumpUntil(() => editor.TipBoxShown is { } b && b.Right > b.Left, leastMs: 50);
        TipBox popup = editor.TipBoxShown!.Value, token = editor.TipTokenBox!.Value;
        string side = popup.Top >= token.Bottom ? "below" : popup.Bottom <= token.Top ? "above" : "beside";
        return (popup, token, side);
    }

    private static void NotOnTheLineOrToken(TipBox popup, TipBox token, string side, string where)
    {
        Assert.False(popup.Overlaps(token with { Left = token.Left - 8, Right = token.Right + 8 }), $"{where}: the popup {popup} covers the token {token}");
        if (side != "beside") Assert.False(popup.Overlaps(new TipBox(-10000, token.Top, 10000, token.Bottom)), $"{where}: the popup {popup} covers the line {token}");
        TipBox[] steps = [token with { Top = token.Top - 16, Bottom = token.Top }, token with { Top = token.Bottom, Bottom = token.Bottom + 16 },
            token with { Left = token.Left - 8, Right = token.Left }, token with { Left = token.Right, Right = token.Right + 8 }];
        Assert.True(steps.Any(s => !popup.Overlaps(s)), $"{where}: no way off the token");
    }

    [Fact]
    public void The_popup_of_a_value_stays_off_the_hovered_line_at_the_top_the_last_visible_line_and_the_right_edge()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(520);
            editor.ValuePlayStart = (_, _, _) => { };   // Play can play (the picture shows it)
            try
            {
                (TipBox popup, TipBox token, string side) = Open(editor, "45:100");
                Assert.Equal("below", side);
                NotOnTheLineOrToken(popup, token, side, "first note");
                Shot(editor, "studio-note-details.png");

                // the line of 2:0:1:47:100 as the last visible line: there is no room below it
                var view = editor.Editor.TextArea.TextView;
                int line = Song.Split('\n').ToList().FindIndex(l => l.Contains("47:100", StringComparison.Ordinal)) + 1;
                double lineHeight = view.DefaultLineHeight;
                editor.Editor.ScrollToVerticalOffset(((line - 1) * lineHeight) - view.ActualHeight + lineHeight + 20);
                win.UpdateLayout();
                if (view.GetVisualLine(line) is { } shown)   // the line's bottom on the bottom of the view, whatever else changed the scroll
                {
                    editor.Editor.ScrollToVerticalOffset(shown.VisualTop + shown.Height - view.ActualHeight + 1);
                    win.UpdateLayout();
                }
                (popup, token, side) = Open(editor, "47:100");
                Assert.True(token.Bottom >= view.ActualHeight - (2 * lineHeight) - 1, $"the note is on the last visible line: {token}, view {view.ActualHeight}");
                Assert.NotEqual("below", side);
                NotOnTheLineOrToken(popup, token, side, "last visible line");
                Shot(editor, "studio-last-line.png");

                // the last note of a long line, at the right edge
                (popup, token, side) = Open(editor, "65:90");
                NotOnTheLineOrToken(popup, token, side, "right edge");
            }
            finally
            {
                editor.CloseTip();
                win.Close();
            }
        });
    }

    // a picture of the editor with the popup where it is shown, when AMPLE_HOVER_SHOTS names a folder (the pictures of the pull request)
    private static void Shot(CodeEditor editor, string name)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_HOVER_SHOTS") is not { Length: > 0 } folder || editor.TipShown?.Child is not FrameworkElement frame) return;
        static RenderTargetBitmap Bitmap(FrameworkElement e)
        {
            RenderTargetBitmap b = new(Math.Max(1, (int)e.ActualWidth), Math.Max(1, (int)e.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            b.Render(e);
            return b;
        }

        Point at = editor.Editor.TextArea.TextView.TranslatePoint(new Point(editor.TipShown.HorizontalOffset, editor.TipShown.VerticalOffset), editor);
        DrawingVisual both = new();
        using (DrawingContext dc = both.RenderOpen())
        {
            dc.DrawImage(Bitmap(editor), new Rect(0, 0, editor.ActualWidth, editor.ActualHeight));
            dc.DrawImage(Bitmap(frame), new Rect(at.X, at.Y, frame.ActualWidth, frame.ActualHeight));
        }

        RenderTargetBitmap shot = new(Math.Max(1, (int)editor.ActualWidth), Math.Max(1, (int)editor.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        shot.Render(both);
        PngBitmapEncoder png = new();
        png.Frames.Add(BitmapFrame.Create(shot));
        Directory.CreateDirectory(folder);
        using FileStream file = File.Create(Path.Combine(folder, name));
        png.Save(file);
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> match)
        where T : DependencyObject
    {
        if (root is T t && match(t)) return t;
        int count = root is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(root) : 0;
        for (int i = 0; i < count; i++)
        {
            if (Find(VisualTreeHelper.GetChild(root, i), match) is { } found) return found;
        }

        return null;
    }

    [Fact]
    public void The_details_of_a_note_have_rows_and_Play_and_closing_the_popup_stops_what_it_plays()
    {
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(900);
            int started = 0, stopped = 0;
            ValuePlay? heard = null;
            editor.ValuePlayStart = (play, _, _) => { started++; heard = play; };
            editor.ValuePlayStop = () => stopped++;
            try
            {
                Open(editor, "45:100");
                FrameworkElement frame = (FrameworkElement)editor.TipShown!.Child;
                Assert.NotNull(Find<TextBlock>(frame, t => t.Text == "A2 · MIDI 45"));
                Assert.NotNull(Find<TextBlock>(frame, t => t.Text == "100 of 127"));
                Button play = Find<Button>(frame, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play")!;
                Assert.True(play.IsEnabled);
                ((IInvokeProvider)new ButtonAutomationPeer(play).GetPattern(PatternInterface.Invoke)!).Invoke();
                WpfThread.PumpUntil(() => started == 1, leastMs: 0);
                Assert.Equal(45, heard?.Pitch);
                editor.CloseTip();
                Assert.Equal(1, stopped);

                // a note that no instrument plays: Play stays, the fallback tone plays it (owner, 2026-12-08)
                Open(editor, "47:100");
                FrameworkElement alone = (FrameworkElement)editor.TipShown!.Child;
                Assert.NotNull(Find<TextBlock>(alone, t => t.Text == "lead2 → tone (no instrument, fallback)"));
                Assert.True(Find<Button>(alone, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play")!.IsEnabled);
                editor.CloseTip();

                editor.ValuePlayBlocked = (_, _) => "The song has errors";   // nothing can sound
                Open(editor, "45:100");
                Button blocked = Find<Button>((FrameworkElement)editor.TipShown!.Child, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Play")!;
                Assert.False(blocked.IsEnabled);
                Assert.Equal("The song has errors", blocked.ToolTip);
            }
            finally
            {
                editor.CloseTip();
                win.Close();
            }
        });
    }

    [Fact]
    public void The_tip_of_a_fold_chip_never_enters_its_line_at_the_top_and_on_the_last_visible_line()
    {
        // the VM measured the "Unfold line" tip 2-3 px inside its line: it was placed by the chip, which is shorter than the line (owner rule: never over the line)
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(900, noteView: true);
            ICSharpCode.AvalonEdit.Rendering.TextView view = editor.Editor.TextArea.TextView;
            try
            {
                ChipTipOffItsLine(editor, view, 4, "top line");

                int line = Song.Split('\n').ToList().FindIndex(l => l.Contains("47:100", StringComparison.Ordinal)) + 1;
                editor.Editor.ScrollToVerticalOffset((line - 1) * view.DefaultLineHeight);
                win.UpdateLayout();
                if (view.GetVisualLine(line) is { } shown)   // the line's bottom on the bottom of the view
                {
                    editor.Editor.ScrollToVerticalOffset(shown.VisualTop + shown.Height - view.ActualHeight + 1);
                    win.UpdateLayout();
                }

                ChipTipOffItsLine(editor, view, line, "last visible line");
            }
            finally
            {
                win.Close();
            }
        });
    }

    // folds a notes line, opens the tip of its chip as the tooltip service does (IsOpen) and checks, on the screen, that the tip and the line do not overlap
    private static void ChipTipOffItsLine(CodeEditor editor, ICSharpCode.AvalonEdit.Rendering.TextView view, int line, string where)
    {
        editor.ToggleNotesFold(line);
        view.UpdateLayout();
        WpfThread.PumpUntil(() => Find<FrameworkElement>(view, f => f.ToolTip is ToolTip) is { ActualWidth: > 0 }, leastMs: 50);
        FrameworkElement chip = Find<FrameworkElement>(view, f => f.ToolTip is ToolTip)!;
        ToolTip tip = (ToolTip)chip.ToolTip;
        tip.IsOpen = true;
        try
        {
            WpfThread.PumpUntil(() => tip.IsOpen && tip.ActualHeight > 0, leastMs: 100);
            double tipTop = tip.PointToScreen(default).Y, tipBottom = tip.PointToScreen(new Point(0, tip.ActualHeight)).Y;
            VisualLine visual = view.GetVisualLine(line)!;
            double lineTop = view.PointToScreen(new Point(0, visual.VisualTop - view.VerticalOffset)).Y;
            double lineBottom = view.PointToScreen(new Point(0, visual.VisualTop - view.VerticalOffset + visual.Height)).Y;
            Assert.False(tipTop < lineBottom && lineTop < tipBottom, $"{where}: the tip {tipTop}-{tipBottom} enters the line {lineTop}-{lineBottom}");
        }
        finally
        {
            tip.IsOpen = false;
            editor.ToggleNotesFold(line);
        }
    }

    [Fact]
    public void A_folded_notes_line_keeps_its_own_tip_and_the_value_hover_stays_away()
    {
        // the fold chip of notes-expand (#2187) has the tip "Unfold line"; the hover of a value must not open on top of it (not two tips at once)
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(900, noteView: true);
            try
            {
                // with the hints after the notes, the hover of a note still opens below its line and off it
                (TipBox popup, TipBox token, string side) = Open(editor, "45:100");
                Assert.Equal("below", side);
                NotOnTheLineOrToken(popup, token, side, "note with hints");
                editor.CloseTip();

                // the hover itself (the path of the pointer, CodeEditor.HoverAt) over the fold chip of the folded line 4: only the chip's own tip
                ICSharpCode.AvalonEdit.Rendering.TextView view = editor.Editor.TextArea.TextView;
                editor.ToggleNotesFold(4);
                win.UpdateLayout();
                WpfThread.PumpUntil(() => Find<FrameworkElement>(view, f => f.ToolTip is ToolTip { Content: "Unfold line" }) is { ActualWidth: > 0 }, leastMs: 50);
                FrameworkElement chip = Find<FrameworkElement>(view, f => f.ToolTip is ToolTip { Content: "Unfold line" })!;
                Point middle = chip.TranslatePoint(new Point(chip.ActualWidth / 2, chip.ActualHeight / 2), view);
                Assert.False(editor.HoverAt(middle));
                WpfThread.PumpUntil(() => true, leastMs: 400);   // time for a popup that would be on its way (the help is made on the pool)
                Assert.Null(editor.TipShown);

                // the same place without the fold has the note under it: the hover opens there (so the chip is what kept it away)
                editor.ToggleNotesFold(4);
                win.UpdateLayout();
                Assert.True(editor.HoverAt(middle));
                WpfThread.PumpUntil(() => editor.TipShown is not null, leastMs: 0);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void Escape_of_the_window_stops_a_Loop_of_the_popup_wherever_the_focus_is()
    {
        // the VM check of #2185: Loop clicked, then Escape, and the loop went on. The window's PreviewKeyDown (MainWindow.GlobalKeys, which is
        // DragEscape.Route) runs before the editor sees the key, and the focus need not be in the text at all.
        WpfThread.Run(() =>
        {
            (CodeEditor editor, Window win) = Editor(900);
            int started = 0, stopped = 0, shortcut = 0;
            editor.ValuePlayStart = (_, _, _) => started++;
            editor.ValuePlayStop = () => stopped++;
            win.PreviewKeyDown += (_, e) => { if (DragEscape.Route(e.Key, Mouse.Captured, () => { shortcut++; return true; })) e.Handled = true; };
            try
            {
                Open(editor, "45:100");
                FrameworkElement frame = (FrameworkElement)editor.TipShown!.Child;
                System.Windows.Controls.Primitives.ToggleButton loop = Find<System.Windows.Controls.Primitives.ToggleButton>(
                    frame, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Loop")!;
                Assert.False(loop.Focusable);   // a click on Loop leaves the keyboard where it was
                loop.IsChecked = true;   // what a mouse click does: check, then Click
                loop.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                WpfThread.PumpUntil(() => started == 1, leastMs: 0);

                // the key comes to the window, not to the text area (the focus is elsewhere)
                KeyEventArgs esc = new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                win.RaiseEvent(esc);
                Assert.True(esc.Handled);
                Assert.Equal(1, stopped);
                Assert.Null(editor.TipShown);
                Assert.Equal(0, shortcut);   // the global stop does not also run

                // with nothing playing the window's own Escape still runs
                win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Assert.Equal(1, shortcut);
            }
            finally
            {
                editor.CloseTip();
                win.Close();
            }
        });
    }
}
