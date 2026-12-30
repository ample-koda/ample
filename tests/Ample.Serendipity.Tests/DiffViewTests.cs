using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity.Tests;

/// <summary>The view of a comparison: it opens at the first difference, also sideways, both sides scroll together, F7 goes through the changes, and a big one does not hold the window.</summary>
public sealed class DiffViewTests
{
    private static readonly string Filler = string.Concat(Enumerable.Range(1, 120).Select(i => $"line {i}\n"));
    private static readonly string Pattern = "  pattern kick " + string.Concat(Enumerable.Repeat("x...", 100)) + "clap ";

    [Fact]
    public void It_opens_at_the_first_difference_of_a_line_that_is_wider_than_the_view() => Check(() =>
    {
        DiffView view = Shown(new(("Before", Filler + Pattern + "....\n" + Filler), ("Now", Filler + Pattern + "x...\n" + Filler)), unified: false);
        WpfThread.PumpUntil(() => Across(view, 0) > 0 && Top(view, 0) > 0, 0, what: "the first change in sight");
        foreach (CodeEditor pane in view.Panes)
        {
            TextView text = pane.Editor.TextArea.TextView;
            double x = DiffBands.XOf(text.GetOrConstructVisualLine(text.Document.GetLineByNumber(121)), Pattern.Length) - text.ScrollOffset.X;
            Assert.InRange(x, 0, text.ActualWidth - 10);   // the step that changed, not only its line
            double y = text.GetVisualTopByDocumentLine(121) - text.ScrollOffset.Y;
            Assert.InRange(y, 0, text.ActualHeight - text.DefaultLineHeight);
        }

        Assert.Equal("1 line changed", view.Summary);
        Assert.Equal(121, view.Line);
        DialogParts.Picture(Window.GetWindow(view), "diff-far-right");
    });

    [Fact]
    public void Both_sides_scroll_together_and_stay_level() => Check(() =>
    {
        // the new side has twenty lines more in the middle and one long line that the old side has not
        string added = string.Concat(Enumerable.Range(1, 20).Select(i => $"new {i}\n")) + Pattern + "\n";
        DiffView view = Shown(new(("Before", Filler + Filler), ("Now", Filler + added + Filler)), unified: false);
        WpfThread.PumpUntil(() => Top(view, 0) > 0, 0, what: "the first change in sight");
        for (int from = 0; from < 2; from++)
        {
            double wanted = 200 + (from * 800);
            view.Panes[from].Editor.ScrollToVerticalOffset(wanted);
            WpfThread.PumpUntil(() => Math.Abs(Top(view, 0) - wanted) < 1 && Math.Abs(Top(view, 1) - wanted) < 1, 0, what: "both sides at " + wanted);
        }

        // line 1 of the second part stands beside itself, though it has another number on each side
        string[] level = [.. view.Panes.Select(p => p.Editor.Document.GetText(p.Editor.Document.GetLineByNumber(142)))];
        Assert.Equal(["line 1", "line 1"], level);

        // a side with short lines stops at its end and does not pull the other one back
        view.Step(1);
        view.Step(-1);
        view.Panes[1].Editor.ScrollToLine(141);
        WpfThread.PumpUntil(() => view.Panes[1].Editor.ExtentWidth > 2000, 0, what: "the long line is measured");
        view.Panes[1].Editor.ScrollToHorizontalOffset(1500);
        WpfThread.PumpUntil(() => Across(view, 1) >= 1499, 300, what: "the long side scrolled");
        Assert.InRange(Across(view, 1), 1499, 1501);
    });

    [Fact]
    public void F7_goes_through_the_changes_in_both_views() => Check(() =>
    {
        string[] lines = [.. Enumerable.Range(1, 200).Select(i => $"line {i}")], other = [.. lines];
        (other[9], other[99], other[179]) = ("line ten", "line hundred", "line 180!");
        DiffView view = Shown(new(("Before", string.Join('\n', lines)), ("Now", string.Join('\n', other))), unified: false);
        Assert.Equal(10, view.Line);
        Assert.False(Find(view, "Previous change").IsEnabled);
        Assert.True(view.TakeKey(Key.F7, ModifierKeys.None));
        Assert.Equal(100, view.Line);
        Find(view, "Next change").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(180, view.Line);
        Assert.False(Find(view, "Next change").IsEnabled);
        Assert.False(view.Step(1));   // the last one: it stays
        Assert.Equal(180, view.Line);
        WpfThread.PumpUntil(() => Top(view, 0) > 170 * view.Panes[0].Editor.TextArea.TextView.DefaultLineHeight, 0, what: "the last change in sight");
        Assert.True(view.TakeKey(Key.F7, ModifierKeys.Shift));
        Assert.Equal(100, view.Line);
        Assert.False(view.TakeKey(Key.F7, ModifierKeys.Control));
        Assert.False(view.TakeKey(Key.F8, ModifierKeys.None));

        // a click in the text is where the next step starts
        view.Panes[1].Editor.TextArea.Caret.Line = 150;
        view.Step(1);
        Assert.Equal(180, view.Line);
        view.Step(-1);

        // the same change stays in sight in the unified view, where the old and the new line are below each other
        Press(view, "Unified");
        Assert.True(view.IsUnified);
        Assert.Equal(101, view.Line);
        Assert.True(view.Step(1));
        Assert.Equal(182, view.Line);
    });

    [Fact]
    public void The_gaps_are_not_copied() => Check(() =>
    {
        DiffView view = Shown(new(("Before", "a\nb\n"), ("Now", "a\nnew\nb\n")), unified: false);
        CodeEditor old = view.Panes[0];
        old.Editor.SelectAll();
        Assert.Equal("a\n\nb", old.Editor.SelectedText);
        Assert.Equal("a\nb", old.CopyWithoutGaps());
        view.Panes[1].Editor.SelectAll();
        Assert.Null(view.Panes[1].CopyWithoutGaps());   // no gap: the usual copy
    });

    [Fact]
    public void The_characters_that_differ_are_drawn_stronger_than_the_rest_of_the_line() => Check(() =>
    {
        const string Before = "# Agjpqy ÉÅ\ndrums d {\n  kick x...x...x...x...\n  snare ....x.......x...\n  level 3\n}\n";
        string after = Before.Replace("x...x...x...x", "x...x.x.x...x").Replace("  level 3", "  # louder\n  level 5");
        DiffView view = Shown(new(("The newest checkpoint", Before), ("Now", after)), unified: false);
        WpfThread.PumpUntil(() => true, 300);
        DialogParts.Picture(Window.GetWindow(view), "diff-side-by-side");
        TextView text = view.Panes[1].Editor.TextArea.TextView;
        System.Windows.Media.Imaging.RenderTargetBitmap picture = new((int)text.ActualWidth, (int)text.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(text);
        double row = text.GetVisualTopByDocumentLine(3) - text.ScrollOffset.Y + 2;   // above the letters: the background alone
        VisualLine line = text.GetOrConstructVisualLine(text.Document.GetLineByNumber(3));
        uint At(int character)
        {
            uint[] pixel = new uint[1];
            picture.CopyPixels(new Int32Rect((int)(DiffBands.XOf(line, character) + 3), (int)row, 1, 1), pixel, 4, 0);
            return pixel[0];
        }

        int changed = "  kick x...x.".Length;
        Assert.NotEqual(At(changed), At(changed - 1));
        Assert.Equal(At(changed - 1), At(changed + 1));
        Press(view, "Unified");
        WpfThread.PumpUntil(() => true, 300);
        DialogParts.Picture(Window.GetWindow(view), "diff-unified");
    });

    [Fact]
    public void A_line_that_goes_on_below_itself_is_marked_only_where_it_differs() => Check(() =>
    {
        string before = "a {\n  notes " + string.Join(' ', Enumerable.Repeat("C4:1/32", 40)) + " C4:1/4\n}\n", after = before.Replace("C4:1/4", "E4:1/4");
        DiffView view = Shown(new DiffView(("Before", before), ("Now", after)) { WrapLines = true }, unified: false);
        TextView text = view.Panes[1].Editor.TextArea.TextView;
        VisualLine line = text.GetOrConstructVisualLine(text.Document.GetLineByNumber(2));
        Assert.True(line.TextLines.Count > 1, "the line is wrapped");
        Assert.Equal(0, text.ScrollOffset.X);   // its start is in sight
        int length = line.FirstDocumentLine.Length;
        Rect mark = Assert.Single(DiffBands.PiecesOf(line, length - 6, 1));
        Assert.Equal(line.VisualTop + line.Height, mark.Bottom, 1.0);
        Assert.InRange(mark.Width, 2, 20);
        Assert.Equal(line.TextLines.Count, DiffBands.PiecesOf(line, 0, length).Count);
        Assert.Equal(2, Assert.Single(DiffBands.PiecesOf(line, length, 0)).Width);
    });

    [Fact]
    public void Nothing_is_folded_in_a_comparison() => Check(() =>
    {
        const string Song = "mixer m {\n  level 1\n}\n";
        DiffView view = Shown(new(("Before", Song), ("Now", Song.Replace('1', '2'))), unified: false);
        Assert.Empty(view.Panes[0].Foldings.AllFoldings);
        Assert.Single(new CodeEditor { Text = Song }.Foldings.AllFoldings);
    });

    [Fact]
    public void A_big_comparison_is_worked_out_in_the_background() => Check(() =>
    {
        string before = string.Concat(Enumerable.Range(1, 3000).Select(i => $"old line {i} of a long song\n"));
        string after = string.Concat(Enumerable.Range(1, 3000).Select(i => $"new line {i} of a long song\n"));
        DiffView view = Shown(new(("Before", before), ("Now", after)), unified: false);
        Assert.Equal("Comparing...", view.Summary);   // the window has it already
        Assert.Null(view.Count);
        Assert.False(view.Step(1));
        WpfThread.PumpUntil(() => view.Count is not null, 0, what: "the comparison");
        Assert.Equal("3000 lines changed", view.Summary);
        Assert.Equal(2, view.Panes.Count);
    });

    [Fact]
    public void Only_other_line_ends_are_said() => Check(() =>
        Assert.Equal("Only the ends of the lines differ", Shown(new(("Before", "a\r\nb\r\n"), ("Now", "a\nb\n")), unified: false).Summary));

    [Fact]
    public void A_question_with_two_texts_takes_F7_while_its_button_has_the_focus() => Check(() =>
    {
        DiffView.PreferUnified = false;
        ChoiceDialog dialog = new("Restore", "Agjpqy ÉÅ", ["Restore", "Cancel"], ("Before", "a\nb\nc\n"), ("Now", "x\nb\ny\n")) { ShowInTaskbar = false, ShowActivated = false };
        dialog.Show();
        DiffView view = DialogParts.All<DiffView>(dialog).Single();
        Assert.Equal(1, view.Line);
        Button answer = DialogParts.All<Button>(dialog).Single(b => b.Content as string == "Cancel");
        answer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(answer)!, 0, Key.F7) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Assert.Equal(3, view.Line);
        dialog.Close();
    });

    private static void Check(Action body) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        bool was = DiffView.PreferUnified;
        try
        {
            body();
        }
        finally
        {
            DiffView.PreferUnified = was;
        }
    });

    private static DiffView Shown(DiffView view, bool unified)
    {
        Press(view, unified ? "Unified" : "Side by side");
        new Window { Content = view, Width = 900, Height = 500, ShowInTaskbar = false, ShowActivated = false }.Show();
        view.UpdateLayout();
        return view;
    }

    private static double Top(DiffView view, int pane) => view.Panes[pane].Editor.TextArea.TextView.ScrollOffset.Y;

    private static double Across(DiffView view, int pane) => view.Panes[pane].Editor.TextArea.TextView.ScrollOffset.X;

    private static ButtonBase Find(DiffView view, string name) =>
        LogicalTreeHelper.GetChildren(view).OfType<WrapPanel>().Single().Children.OfType<ButtonBase>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);

    private static void Press(DiffView view, string name) => Find(view, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}
