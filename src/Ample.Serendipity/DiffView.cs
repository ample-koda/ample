using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>
/// Two texts compared: side by side (the old text left, the new right; both scroll together and gaps keep them level) or unified (one column, the lines of both in order),
/// with the syntax colours of the editor. The lines that differ are marked, and stronger the characters that do. The colours are violet for the old text and blue-green for
/// the new one: a difference is not a mistake, so no red and green. F7 and Shift+F7 go to the next and the previous change. A big comparison is worked out in the background.
/// </summary>
public sealed class DiffView : DockPanel
{
    private const int LinesAbove = 3;          // what stays in sight above a change
    private const int SmallText = 60_000;      // characters of both texts together
    private const long SmallMiddle = 2_000_000; // old lines times new lines: below both a comparison takes a few milliseconds
    private static bool unifiedChosen;   // the last choice is kept for this run of the Studio

    /// <summary>Gets or sets whether a new comparison starts in the unified view (the last choice of this run).</summary>
    public static bool PreferUnified
    {
        get => unifiedChosen;
        set => unifiedChosen = value;
    }

    private readonly (string Caption, string Text) left;
    private readonly (string Caption, string Text) right;
    private readonly Border body = new();
    private readonly ToggleButton sideBySide = new() { Content = "Side by side", Padding = new Thickness(10, 2, 10, 2) };
    private readonly ToggleButton unified = new() { Content = "Unified", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(4, 0, 0, 0) };
    private readonly Button previous = NeonParts.Small("↑", "Previous change", "Previous change (Shift+F7)");
    private readonly Button next = NeonParts.Small("↓", "Next change", "Next change (F7)");
    private readonly Controls.PathTextBlock count = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Opacity = 0.7 };
    private readonly List<CodeEditor> panes = [];
    private readonly bool wrapLines;
    private DiffTable? table;
    private int line = 1;        // where the person is, in the lines of the view
    private bool following;      // one side moves the other now

    /// <summary>Initializes a new instance of the <see cref="DiffView"/> class.</summary>
    /// <param name="left">The old text and its caption.</param>
    /// <param name="right">The new text and its caption.</param>
    public DiffView((string Caption, string Text) left, (string Caption, string Text) right)
    {
        this.left = left;
        this.right = right;
        LastChildFill = true;
        AutomationProperties.SetName(sideBySide, "Side by side");
        AutomationProperties.SetName(unified, "Unified");
        sideBySide.Click += (_, _) => Show(unifiedView: false);
        unified.Click += (_, _) => Show(unifiedView: true);
        previous.Click += (_, _) => Step(-1);
        next.Click += (_, _) => Step(1);
        previous.Margin = new Thickness(14, 0, 4, 0);
        WrapPanel bar = new() { Margin = new Thickness(0, 0, 0, 6) };
        foreach (UIElement part in new UIElement[] { sideBySide, unified, previous, next, Legend(DiffColours.OldMark, left.Caption), Legend(DiffColours.NewMark, right.Caption), count })
        {
            bar.Children.Add(part);
        }

        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Children.Add(body);
        PreviewKeyDown += (_, e) => e.Handled = e.Handled || TakeKey(e.Key, Keyboard.Modifiers);
        if (IsSmall(left.Text, right.Text)) Fill(DiffTable.Of(left.Text, right.Text));
        else FillLater();
    }

    /// <summary>Gets whether the unified view shows now.</summary>
    public bool IsUnified => unified.IsChecked == true;

    /// <summary>Gets how many lines differ, or null while the comparison is worked out.</summary>
    public DiffCount? Count => table?.Count;

    /// <summary>Gets what is said about the lines that differ.</summary>
    public string Summary => count.Text;

    /// <summary>Gets the text views: the old and the new one, or the unified one.</summary>
    internal IReadOnlyList<CodeEditor> Panes => panes;

    /// <summary>Gets the line of the view where the last step went to, or where the person clicked.</summary>
    internal int Line => line;

    /// <summary>Goes to the next or the previous change.</summary>
    /// <param name="direction">1 for the next one, -1 for the previous one.</param>
    /// <returns>False when there is none there.</returns>
    public bool Step(int direction)
    {
        if (Neighbour(direction) is not { } block) return false;
        GoTo(block);
        return true;
    }

    /// <summary>Takes F7 and Shift+F7.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <returns>True when the key belongs to the comparison.</returns>
    public bool TakeKey(Key key, ModifierKeys modifiers)
    {
        if (key != Key.F7 || modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        Step(modifiers == ModifierKeys.Shift ? -1 : 1);
        return true;
    }

    private static bool IsSmall(string before, string after)
    {
        if (before.Length + after.Length > SmallText) return false;
        return (before.AsSpan().Count('\n') + 1L) * (after.AsSpan().Count('\n') + 1L) <= SmallMiddle;
    }

    private static StackPanel Legend(Brush mark, string text)
    {
        StackPanel item = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        item.Children.Add(new Border { Width = 12, Height = 12, Background = mark, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        item.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return item;
    }

    private async void FillLater()
    {
        count.Text = "Comparing...";
        (sideBySide.IsChecked, unified.IsChecked) = (!unifiedChosen, unifiedChosen);
        (previous.IsEnabled, next.IsEnabled) = (false, false);
        try
        {
            (string before, string after) = (left.Text, right.Text);
            Fill(await Task.Run(() => DiffTable.Of(before, after)));
        }
        catch (Exception ex) when (ex is OutOfMemoryException or InvalidOperationException)
        {
            count.Text = "The texts could not be compared: " + ex.Message;
        }
    }

    /// <summary>Gets or sets a value indicating whether a long line goes on below itself, so its start stays in sight (set when the view is made).</summary>
    public bool WrapLines
    {
        get => wrapLines;
        init
        {
            wrapLines = value;
            foreach (CodeEditor pane in panes) pane.Editor.WordWrap = value;
        }
    }

    private void Fill(DiffTable made)
    {
        table = made;
        count.Text = made.OnlyLineEnds ? "Only the ends of the lines differ" : made.Count.Text;
        Show(unifiedChosen);
    }

    private void Show(bool unifiedView)
    {
        unifiedChosen = unifiedView;
        unified.IsChecked = unifiedView;
        sideBySide.IsChecked = !unifiedView;
        if (table is not { } shown) return;   // the last choice counts when it is ready
        int at = panes.Count == 0 ? 0 : CurrentBlock();
        panes.Clear();
        if (unifiedView)
        {
            body.Child = Pane(left.Caption + " and " + LowerFirst(right.Caption), shown.Unified);
        }
        else
        {
            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            DockPanel oldPane = Pane(left.Caption, shown.Old), newPane = Pane(right.Caption, shown.New);
            Grid.SetColumn(oldPane, 0);
            Grid.SetColumn(newPane, 2);
            grid.Children.Add(oldPane);
            grid.Children.Add(newPane);
            Follow(panes[0], panes[1]);
            Follow(panes[1], panes[0]);
            body.Child = grid;
        }

        line = 1;
        if (Blocks.Count > 0) GoTo(Blocks[Math.Min(at, Blocks.Count - 1)]);   // both views have the same changes in the same order
        else ShowSteps();
    }

    private IReadOnlyList<DiffBlock> Blocks => (table is not { } shown ? null : IsUnified ? shown.Unified : shown.Old)?.Blocks ?? [];

    // the change the person is at, or the last one above that place (the panes are still those of the view that goes away)
    private int CurrentBlock()
    {
        IReadOnlyList<DiffBlock> shown = (panes.Count == 1 ? table!.Unified : table!.Old).Blocks;
        int at = 0;
        while (at + 1 < shown.Count && shown[at + 1].First <= line) at++;
        return at;
    }

    private DiffBlock? Neighbour(int direction)
    {
        IReadOnlyList<DiffBlock> blocks = Blocks;
        for (int i = direction > 0 ? 0 : blocks.Count - 1; i >= 0 && i < blocks.Count; i += direction)
        {
            if (direction > 0 ? blocks[i].First > line : blocks[i].First < line) return blocks[i];
        }

        return null;
    }

    private void ShowSteps() => (previous.IsEnabled, next.IsEnabled) = (Neighbour(-1) is not null, Neighbour(1) is not null);

    // "The file as saved" reads "the file as saved" inside a sentence; "AR-18" keeps its capitals
    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private DockPanel Pane(string caption, DiffSide side)
    {
        DockPanel pane = new();
        TextBlock head = new() { Text = caption, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        SetDock(head, Dock.Top);
        pane.Children.Add(head);
        CodeEditor editor = new();
        editor.ShowComparison(side);
        editor.Editor.WordWrap = wrapLines;
        editor.Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (following) return;
            line = editor.Editor.TextArea.Caret.Line;
            ShowSteps();
        };
        AutomationProperties.SetName(editor, caption);
        pane.Children.Add(editor);
        panes.Add(editor);
        return pane;
    }

    // what one side scrolls, the other does too. A side that cannot go as far (its lines are shorter) stops at its end and does not pull the first one back
    private void Follow(CodeEditor from, CodeEditor to)
    {
        TextView view = from.Editor.TextArea.TextView;
        view.ScrollOffsetChanged += (_, _) =>
        {
            if (following) return;
            Vector wanted = to.Editor.TextArea.TextView.ScrollOffset, now = view.ScrollOffset;
            IScrollInfo extent = view;
            bool level = Math.Abs(now.Y - Math.Min(wanted.Y, Math.Max(0, extent.ExtentHeight - extent.ViewportHeight))) < 0.5;
            bool even = Math.Abs(now.X - Math.Min(wanted.X, Math.Max(0, extent.ExtentWidth - extent.ViewportWidth))) < 0.5;
            if (level && even) return;
            following = true;
            try
            {
                Scroll(to, level ? wanted.Y : now.Y, even ? wanted.X : now.X);
            }
            finally
            {
                following = false;
            }
        };
    }

    private static void Scroll(CodeEditor pane, double top, double across)
    {
        IScrollInfo view = pane.Editor.TextArea.TextView;
        view.SetVerticalOffset(top);
        view.SetHorizontalOffset(across);
    }

    // puts the caret on the first difference of a change, and the change in sight: below a few lines of what is around it, and sideways when the line goes on past the view
    private void GoTo(DiffBlock block)
    {
        line = block.First;
        following = true;
        try
        {
            foreach (CodeEditor pane in panes)
            {
                DocumentLine at = pane.Editor.Document.GetLineByNumber(Math.Clamp(block.First, 1, pane.Editor.Document.LineCount));
                pane.CaretIndex = at.Offset + Math.Min(block.Column, at.Length);
            }
        }
        finally
        {
            following = false;
        }

        ShowSteps();
        if (panes.Count > 0 && panes.All(p => p.Editor.TextArea.TextView.ActualWidth > 0 && p.IsLoaded)) BringIntoView(block);
        else BringIntoViewLater(block);
    }

    private void BringIntoViewLater(DiffBlock block)
    {
        CodeEditor waited = panes[0];
        void Once(object sender, RoutedEventArgs e)
        {
            waited.Loaded -= Once;
            Dispatcher.BeginInvoke(
                () =>
                {
                    if (panes.Contains(waited) && line == block.First) BringIntoView(block);   // the view was not changed meanwhile
                },
                DispatcherPriority.Loaded);
        }

        if (waited.IsLoaded) Once(waited, new RoutedEventArgs());
        else waited.Loaded += Once;
    }

    private void BringIntoView(DiffBlock block)
    {
        double? top = null;
        double across = 0;
        foreach (TextView view in panes.Select(p => p.Editor.TextArea.TextView))
        {
            if (view.ActualWidth <= 0 || view.Document is not { } text) return;   // not laid out: a tab at the back
            DocumentLine at = text.GetLineByNumber(Math.Clamp(block.First, 1, text.LineCount));
            VisualLine drawn = view.GetOrConstructVisualLine(at);
            double y = view.GetVisualTopByDocumentLine(at.LineNumber), x = DiffBands.XOf(drawn, block.Column), row = view.DefaultLineHeight;
            bool inSight = y >= view.ScrollOffset.Y + row && y + (2 * row) <= view.ScrollOffset.Y + view.ActualHeight;
            top ??= inSight ? view.ScrollOffset.Y : Math.Max(0, y - (LinesAbove * row));
            if (x > view.ActualWidth - 60) across = Math.Max(across, x - (view.ActualWidth / 3));   // otherwise the start of the line is in sight too
        }

        following = true;
        try
        {
            foreach (CodeEditor pane in panes) Scroll(pane, top ?? 0, across);
        }
        finally
        {
            following = false;
        }
    }
}
