using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>
/// Two texts compared: side by side (the old text left, the new right) or unified (one column, the lines of both in order), with the syntax colours of the editor and the lines
/// that are only on one side marked. The colours are violet for "only in the old text" and blue-green for "only in the new text": a difference is not a mistake, so no red and green.
/// </summary>
public sealed class DiffView : DockPanel
{
    private static bool unifiedChosen;   // the last choice is kept for this run of the Studio

    /// <summary>Gets or sets whether a new comparison starts in the unified view (the last choice of this run).</summary>
    public static bool PreferUnified
    {
        get => unifiedChosen;
        set => unifiedChosen = value;
    }

    private readonly (string Caption, string Text) left;
    private readonly (string Caption, string Text) right;
    private readonly List<DiffLine> diff;
    private readonly Border body = new();
    private readonly ToggleButton sideBySide = new() { Content = "Side by side", Padding = new Thickness(10, 2, 10, 2) };
    private readonly ToggleButton unified = new() { Content = "Unified", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(4, 0, 0, 0) };

    /// <summary>Initializes a new instance of the <see cref="DiffView"/> class.</summary>
    /// <param name="left">The old text and its caption.</param>
    /// <param name="right">The new text and its caption.</param>
    public DiffView((string Caption, string Text) left, (string Caption, string Text) right)
    {
        this.left = left;
        this.right = right;
        diff = LineDiff.Compute(left.Text, right.Text);
        LastChildFill = true;
        System.Windows.Automation.AutomationProperties.SetName(sideBySide, "Side by side");
        System.Windows.Automation.AutomationProperties.SetName(unified, "Unified");
        sideBySide.Click += (_, _) => Show(unifiedView: false);
        unified.Click += (_, _) => Show(unifiedView: true);
        int changed = diff.Count(d => d.Kind != DiffKind.Same);
        WrapPanel bar = new() { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(sideBySide);
        bar.Children.Add(unified);
        bar.Children.Add(Legend(DiffColours.OldMark, "only in " + LowerFirst(left.Caption)));
        bar.Children.Add(Legend(DiffColours.NewMark, "only in " + LowerFirst(right.Caption)));
        string count = changed == 1 ? "1 line differs" : $"{changed} lines differ";
        bar.Children.Add(new TextBlock { Text = count, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Opacity = 0.7 });
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Children.Add(body);
        Show(unifiedChosen);
    }

    /// <summary>Gets whether the unified view shows now.</summary>
    public bool IsUnified => unified.IsChecked == true;

    private static StackPanel Legend(Brush mark, string text)
    {
        StackPanel item = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        item.Children.Add(new Border { Width = 12, Height = 12, Background = mark, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        item.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return item;
    }

    private void Show(bool unifiedView)
    {
        unifiedChosen = unifiedView;
        unified.IsChecked = unifiedView;
        sideBySide.IsChecked = !unifiedView;
        if (unifiedView)
        {
            Dictionary<int, DiffKind> marks = [];
            for (int i = 0; i < diff.Count; i++)
            {
                if (diff[i].Kind != DiffKind.Same) marks[i + 1] = diff[i].Kind;
            }

            body.Child = Pane(left.Caption + " and " + LowerFirst(right.Caption), string.Join("\n", diff.Select(d => d.Text)), marks, marks.Keys.DefaultIfEmpty(1).Min());
            return;
        }

        Dictionary<int, DiffKind> oldMarks = [], newMarks = [];
        foreach (DiffLine line in diff)
        {
            if (line.Kind == DiffKind.Old) oldMarks[line.OldNumber] = DiffKind.Old;
            else if (line.Kind == DiffKind.New) newMarks[line.NewNumber] = DiffKind.New;
        }

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        (int oldLine, int newLine) = FirstChange(diff);
        DockPanel oldPane = Pane(left.Caption, left.Text, oldMarks, oldLine), newPane = Pane(right.Caption, right.Text, newMarks, newLine);
        SetColumn(oldPane, 0);
        SetColumn(newPane, 2);
        grid.Children.Add(oldPane);
        grid.Children.Add(newPane);
        body.Child = grid;
    }

    // "The file as saved" reads "the file as saved" inside a sentence; "AR-18" keeps its capitals
    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static void SetColumn(UIElement element, int column) => Grid.SetColumn(element, column);

    /// <summary>The line of each side where the first change is, so that both sides open at the same place, also the one that has no mark of its own.</summary>
    /// <param name="diff">The lines of the comparison.</param>
    /// <returns>The line numbers from 1; the first lines when nothing differs.</returns>
    internal static (int Old, int New) FirstChange(IReadOnlyList<DiffLine> diff)
    {
        int same = 0;
        while (same < diff.Count && diff[same].Kind == DiffKind.Same) same++;
        return same == diff.Count ? (1, 1) : (same + 1, same + 1);   // up to there both sides have the same lines
    }

    // opens at a line, with a few lines of context above it
    private static DockPanel Pane(string caption, string text, IReadOnlyDictionary<int, DiffKind> marks, int line)
    {
        DockPanel pane = new();
        TextBlock head = new() { Text = caption, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        SetDock(head, Dock.Top);
        pane.Children.Add(head);
        CodeEditor editor = new() { Text = text, IsReadOnly = true };
        editor.SetLineMarks(marks);
        if (line > 1) editor.Loaded += (_, _) => editor.Editor.ScrollTo(Math.Clamp(line - 3, 1, editor.Editor.Document.LineCount), 0);
        System.Windows.Automation.AutomationProperties.SetName(editor, caption);
        pane.Children.Add(editor);
        return pane;
    }
}

/// <summary>The colours of a comparison: not red and green (a difference is not a mistake).</summary>
internal static class DiffColours
{
    public static readonly Brush OldBand = Frozen(StudioTheme.Argb(0x48, 0x8A, 0x63, 0xD2));   // violet: only in the old text
    public static readonly Brush NewBand = Frozen(StudioTheme.Argb(0x48, 0x2B, 0x9C, 0xB0));   // blue-green: only in the new text
    public static readonly Brush OldMark = Frozen(StudioTheme.Rgb(0x8A, 0x63, 0xD2));
    public static readonly Brush NewMark = Frozen(StudioTheme.Rgb(0x2B, 0x9C, 0xB0));

    private static SolidColorBrush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Colours the background of the lines that are only on one side of a comparison.</summary>
internal sealed class DiffLineBands : IBackgroundRenderer
{
    public IReadOnlyDictionary<int, DiffKind> Marks { get; set; } = new Dictionary<int, DiffKind>();

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        foreach (VisualLine line in textView.VisualLines)
        {
            if (!Marks.TryGetValue(line.FirstDocumentLine.LineNumber, out DiffKind kind) || kind == DiffKind.Same) continue;
            double top = line.VisualTop - textView.ScrollOffset.Y;
            drawingContext.DrawRectangle(kind == DiffKind.Old ? DiffColours.OldBand : DiffColours.NewBand, null, new Rect(0, top, textView.ActualWidth, line.Height));
        }
    }
}

/// <summary>A narrow margin with a mark for each line that is only on one side: "-" for the old text, "+" for the new one.</summary>
internal sealed class DiffGutter : AbstractMargin
{
    public IReadOnlyDictionary<int, DiffKind> Marks { get; set; } = new Dictionary<int, DiffKind>();

    protected override Size MeasureOverride(Size availableSize) => new(14, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        if (oldTextView is not null) oldTextView.VisualLinesChanged -= Redraw;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) newTextView.VisualLinesChanged += Redraw;
    }

    private void Redraw(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        TextView? view = TextView;
        if (view is null || !view.VisualLinesValid) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (VisualLine line in view.VisualLines)
        {
            if (!Marks.TryGetValue(line.FirstDocumentLine.LineNumber, out DiffKind kind) || kind == DiffKind.Same) continue;
            FormattedText mark = new(kind == DiffKind.Old ? "-" : "+", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12,
                kind == DiffKind.Old ? DiffColours.OldMark : DiffColours.NewMark, dpi);
            drawingContext.DrawText(mark, new Point(3, line.VisualTop - view.ScrollOffset.Y));
        }
    }
}
