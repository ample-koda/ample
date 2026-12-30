using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>The editor as one side of a comparison (<see cref="DiffView"/>): read-only, with the lines and the characters that differ marked, and gaps that keep both sides level.</summary>
public sealed partial class CodeEditor
{
    private DiffSide? comparison;

    /// <summary>Shows a side of a comparison instead of a text of its own.</summary>
    /// <param name="side">The side.</param>
    internal void ShowComparison(DiffSide side)
    {
        ArgumentNullException.ThrowIfNull(side);
        bool first = comparison is null;
        comparison = side;
        IsReadOnly = true;
        Text = side.Text;
        if (!first) return;
        editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Visible;   // both sides have it, so both are as high
        editor.TextArea.TextView.BackgroundRenderers.Add(new DiffBands(() => comparison));
        editor.Options.HighlightCurrentLine = false;   // it would lie over the colour of the very change the view goes to
        // breakpoints, folds and the actions on a line belong to a text that is edited: they would only take room here
        foreach (UIElement margin in editor.TextArea.LeftMargins.Where(m => m is not VsLineNumberMargin)) margin.Visibility = Visibility.Collapsed;
        editor.TextArea.LeftMargins.Insert(0, new DiffGutter(() => comparison));
        DataObject.AddCopyingHandler(editor.TextArea, (_, e) =>
        {
            if (CopyWithoutGaps() is not { } text) return;
            e.DataObject.SetData(DataFormats.UnicodeText, text);
            e.DataObject.SetData(DataFormats.Text, text);
        });
    }

    /// <summary>The selected text without the gaps, which are no lines of the text; null when no gap is in it (the usual copy is right then).</summary>
    /// <returns>The text, or null.</returns>
    internal string? CopyWithoutGaps()
    {
        if (comparison is not { } side || editor.SelectionLength == 0 || editor.TextArea.Selection is RectangleSelection) return null;
        int start = editor.SelectionStart, end = start + editor.SelectionLength;
        StringBuilder text = new();
        bool gaps = false;
        for (DocumentLine? line = editor.Document.GetLineByOffset(start); line is not null && line.Offset <= end; line = line.NextLine)
        {
            if (side.Lines.ElementAtOrDefault(line.LineNumber - 1)?.Kind == DiffKind.Gap)
            {
                gaps = true;
                continue;
            }

            int from = Math.Max(start, line.Offset), to = Math.Min(end, line.Offset + line.TotalLength);
            if (to > from) text.Append(editor.Document.GetText(from, to - from));
        }

        return gaps ? text.ToString() : null;
    }

    // the number a line has in its own text: a comparison has gaps, and its lines can come from two texts; 0 is a line without a number
    private int NumberOf(int line) => comparison is not { } side ? line : side.Lines.ElementAtOrDefault(line - 1)?.Number ?? 0;
}

/// <summary>The colours of a comparison: not red and green (a difference is not a mistake).</summary>
internal static class DiffColours
{
    public static readonly Brush OldBand = Frozen(StudioTheme.Argb(0x30, 0x8A, 0x63, 0xD2));   // violet: the old text
    public static readonly Brush NewBand = Frozen(StudioTheme.Argb(0x30, 0x2B, 0x9C, 0xB0));   // blue-green: the new text
    public static readonly Brush OldPiece = Frozen(StudioTheme.Argb(0xA0, 0x8A, 0x63, 0xD2));
    public static readonly Brush NewPiece = Frozen(StudioTheme.Argb(0xA0, 0x2B, 0x9C, 0xB0));
    public static readonly Brush OldMark = Frozen(StudioTheme.Rgb(0x8A, 0x63, 0xD2));
    public static readonly Brush NewMark = Frozen(StudioTheme.Rgb(0x2B, 0x9C, 0xB0));
    public static readonly Brush Gap = Frozen(StudioTheme.Argb(0x1C, 0xA0, 0xA0, 0xA0));

    private static SolidColorBrush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Colours the background of the lines that differ, stronger behind the characters that do.</summary>
/// <param name="side">Gives what the editor shows.</param>
internal sealed class DiffBands(Func<DiffSide?> side) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (side() is not { } shown) return;
        foreach (VisualLine line in textView.VisualLines)
        {
            if (shown.Lines.ElementAtOrDefault(line.FirstDocumentLine.LineNumber - 1) is not { Kind: not DiffKind.Same } marked) continue;
            double top = line.VisualTop - textView.ScrollOffset.Y;
            Brush band = marked.Kind switch { DiffKind.Gap => DiffColours.Gap, DiffKind.Old => DiffColours.OldBand, _ => DiffColours.NewBand };
            drawingContext.DrawRectangle(band, null, new Rect(0, top, textView.ActualWidth, line.Height));
            Brush piece = marked.Kind == DiffKind.Old ? DiffColours.OldPiece : DiffColours.NewPiece;
            foreach (Rect at in marked.Spans.SelectMany(s => PiecesOf(line, s.Start, s.Length)))
            {
                double left = at.Left - textView.ScrollOffset.X, right = at.Right - textView.ScrollOffset.X, up = at.Top - textView.ScrollOffset.Y;
                if (right < 0 || left > textView.ActualWidth) continue;
                drawingContext.DrawRectangle(piece, null, new Rect(new Point(Math.Max(0, left), up), new Point(Math.Min(textView.ActualWidth, right), up + at.Height)));
            }
        }
    }

    /// <summary>Where characters of a line stand: one piece, or one on each row when the line goes on below itself.</summary>
    /// <param name="line">The line.</param>
    /// <param name="start">The first character, from 0.</param>
    /// <param name="length">How many characters; with none, a thin piece where the other line has more.</param>
    /// <returns>The places in the text, in device-independent units.</returns>
    public static IReadOnlyList<Rect> PiecesOf(VisualLine line, int start, int length)
    {
        int last = line.LastDocumentLine.EndOffset - line.FirstDocumentLine.Offset;
        int from = line.GetVisualColumn(Math.Clamp(start, 0, last)), to = line.GetVisualColumn(Math.Clamp(start + length, 0, last));
        List<Rect> found = [];
        foreach (System.Windows.Media.TextFormatting.TextLine row in line.TextLines)
        {
            int first = line.GetTextLineVisualStartColumn(row), end = first + row.Length;
            bool lastRow = ReferenceEquals(row, line.TextLines[^1]);
            if (from >= end && !lastRow) continue;
            if (found.Count > 0 && to <= first) break;
            double left = line.GetTextLineVisualXPosition(row, Math.Max(from, first)), right = line.GetTextLineVisualXPosition(row, Math.Min(to, end));
            found.Add(new Rect(left, line.GetTextLineVisualYPosition(row, VisualYPosition.LineTop), Math.Max(2, right - left), row.Height));
            if (to <= end) break;
        }

        return found;
    }

    /// <summary>Where a character of a line begins, from the left of the text.</summary>
    /// <param name="line">The line.</param>
    /// <param name="character">The character, from 0.</param>
    /// <returns>The place in device-independent units.</returns>
    public static double XOf(VisualLine line, int character)
    {
        int length = line.LastDocumentLine.EndOffset - line.FirstDocumentLine.Offset;
        return line.GetVisualPosition(line.GetVisualColumn(Math.Clamp(character, 0, length)), VisualYPosition.LineTop).X;
    }
}

/// <summary>A narrow margin with a mark for each line that differs: "-" for the old text, "+" for the new one.</summary>
/// <param name="side">Gives what the editor shows.</param>
internal sealed class DiffGutter(Func<DiffSide?> side) : AbstractMargin
{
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
        if (TextView is not { VisualLinesValid: true } view || side() is not { } shown) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (VisualLine line in view.VisualLines)
        {
            DiffKind? kind = shown.Lines.ElementAtOrDefault(line.FirstDocumentLine.LineNumber - 1)?.Kind;
            if (kind is not (DiffKind.Old or DiffKind.New)) continue;
            Brush brush = kind == DiffKind.Old ? DiffColours.OldMark : DiffColours.NewMark;
            FormattedText mark = new(kind == DiffKind.Old ? "-" : "+", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, brush, dpi);
            drawingContext.DrawText(mark, new Point(3, line.VisualTop - view.ScrollOffset.Y));
        }
    }
}
