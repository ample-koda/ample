using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Stairway;

/// <summary>
/// Debugging in the source editor (plan/native-studio-build-log.md BL6): a gutter left of the line numbers where a click sets or removes a breakpoint (a red dot,
/// like Visual Studio), the line where a Debug build waits (a yellow arrow and a yellow line), and breakpoints that follow the lines when the text changes. The
/// breakpoints live in one <see cref="BreakpointBook"/> of the window (never in the text); an editor shows the ones of its <see cref="BreakpointFile"/>.
/// A project file dropped on the text puts its project path there (as the song writes it).
/// </summary>
public sealed partial class CodeEditor
{
    private static readonly List<WeakReference<CodeEditor>> LiveEditors = [];
    private BreakpointBook? shownBook;
    private BreakpointMargin? breakpointMargin;
    private PausedLineRenderer? pausedRenderer;
    private string? breakpointText;   // the text the breakpoints of this editor belong to (they follow it when it changes)
    private int pausedLine;

    /// <summary>Gets or sets the breakpoints of the open project (the window sets it; null: no breakpoints can be set).</summary>
    public static BreakpointBook? Breakpoints { get; set; }

    /// <summary>
    /// Gets or sets how a dropped project file is written into the text (its project path, quoted when it has a space); null or a null result refuses the drop
    /// (a file outside the project).
    /// </summary>
    public static Func<string, string?>? FileDropText { get; set; }

    /// <summary>Gets or sets the folder the file dialog of "Insert File…" starts in (the open project), or null.</summary>
    public static string? InsertFileFolder { get; set; }

    /// <summary>Gets whether a project file can be inserted at the cursor now (an editable text and a project).</summary>
    public bool CanInsertFile => !IsReadOnly && FileDropText is not null;

    /// <summary>
    /// Insert File… (G4, the web's Insert file of the source editor): the person chooses a file and its project path is written at the cursor, the same text a drop
    /// writes; a file outside the project is refused. One change of the text, so Undo takes it back.
    /// </summary>
    public void InsertFile()
    {
        if (!CanInsertFile || FileDropText is not { } write) return;
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = "Insert a project file",
            Filter = "All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = InsertFileFolder ?? string.Empty,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (write(dialog.FileName) is not { Length: > 0 } text)
        {
            MessageBox.Show(Window.GetWindow(this)!, "Only a file inside the project (not in its private folder) can be inserted.", "Insert File", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int offset = editor.CaretOffset;
        editor.Document.Insert(offset, text);
        editor.CaretOffset = offset + text.Length;
        editor.TextArea.Focus();
    }

    /// <summary>Gets or sets the full path of the file this editor shows (its breakpoints); null for an editor that has none (a diff, a preview).</summary>
    public string? BreakpointFile
    {
        get => breakpointFile;
        set
        {
            breakpointFile = value;
            breakpointText = editor.Text;   // the text it shows now; the first text an opened file gets is not an edit (see FollowBreakpoints)
            breakpointMargin?.InvalidateVisual();
        }
    }

    private string? breakpointFile;

    /// <summary>Gets the line where a Debug build waits in this file, or 0.</summary>
    public int PausedLine => pausedLine;

    private bool CanHoldBreakpoints => Breakpoints is not null && BreakpointFile is not null;

    /// <summary>The editors that are on screen now (the window marks the waiting line in the one that shows its file).</summary>
    /// <returns>The editors.</returns>
    public static IReadOnlyList<CodeEditor> OnScreen()
    {
        List<CodeEditor> live = [];
        LiveEditors.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (WeakReference<CodeEditor> w in LiveEditors)
        {
            if (w.TryGetTarget(out CodeEditor? e)) live.Add(e);
        }

        return live;
    }

    /// <summary>Redraws the gutter of every editor on screen (the breakpoints of the project changed, or another project opened).</summary>
    public static void RefreshBreakpoints()
    {
        foreach (CodeEditor e in OnScreen()) e.SyncBook();
    }

    /// <summary>Gets where a Debug build waits now (its file and line), or null; an editor that comes on screen later shows it too.</summary>
    public static (string File, int Line)? PausedAt { get; private set; }

    /// <summary>Marks where a Debug build waits in every editor that shows that file (null: it waits nowhere any more).</summary>
    /// <param name="file">The full path, or null.</param>
    /// <param name="line">The 1-based line.</param>
    public static void ShowPaused(string? file, int line)
    {
        PausedAt = file is null || line < 1 ? null : (file, line);
        foreach (CodeEditor e in OnScreen()) e.ApplyPaused();
    }

    private void ApplyPaused() =>
        ShowPausedLine(PausedAt is { } at && BreakpointFile is { } mine && string.Equals(Path.GetFullPath(mine), Path.GetFullPath(at.File), StringComparison.OrdinalIgnoreCase)
            ? at.Line
            : 0);

    /// <summary>Shows where a Debug build waits: a line of this file, or 0 for none. The line is scrolled into view.</summary>
    /// <param name="line">The 1-based line, or 0.</param>
    public void ShowPausedLine(int line)
    {
        pausedLine = line > 0 && line <= editor.Document.LineCount ? line : 0;
        breakpointMargin?.InvalidateVisual();
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        if (pausedLine > 0) editor.ScrollTo(pausedLine, 1);
    }

    /// <summary>Sets or removes the breakpoint on the line of the caret (F9).</summary>
    public void ToggleBreakpointAtCaret() => ToggleBreakpoint(editor.Document.GetLocation(editor.CaretOffset).Line);

    /// <summary>The condition of the breakpoint on a line, or empty.</summary>
    /// <param name="line">The 1-based line.</param>
    /// <returns>The condition text.</returns>
    public string ConditionOf(int line) => Breakpoints is { } book && BreakpointFile is { } file ? book.ConditionAt(file, line) : string.Empty;

    /// <summary>Asks for the condition of the breakpoint on the line of the caret and sets it (empty text takes it away); a bad condition is refused with what is wrong.</summary>
    public void EditConditionAtCaret() => EditCondition(editor.Document.GetLocation(editor.CaretOffset).Line);

    private void EditCondition(int line)
    {
        if (Breakpoints is not { } book || BreakpointFile is not { } file || line < 1 || line > editor.Document.LineCount) return;
        string intro = $"Line {line}: stop only when this holds (for example i == 3, or kind == minor && n > 2). Empty means always.";
        string? answer = PromptDialog.Ask(Window.GetWindow(this), "Breakpoint condition", intro, book.ConditionAt(file, line), Ample.Language.DebugCondition.Check);
        if (answer is null) return;
        breakpointText ??= editor.Text;
        book.SetCondition(file, line, answer);
        breakpointMargin?.InvalidateVisual();
    }

    private string BreakpointHeader(int line) =>
        Breakpoints is { } book && BreakpointFile is { } file && book.LinesOf(file).Contains(line) ? "Remove Breakpoint" : "Insert Breakpoint";

    private void ToggleBreakpoint(int line)
    {
        if (Breakpoints is not { } book || BreakpointFile is not { } file || line < 1 || line > editor.Document.LineCount) return;
        breakpointText ??= editor.Text;
        book.Toggle(file, line);
        breakpointMargin?.InvalidateVisual();
    }

    private void InstallBreakpoints()
    {
        TextArea area = editor.TextArea;
        breakpointMargin = new BreakpointMargin(this);
        area.LeftMargins.Insert(0, breakpointMargin);   // left of the line numbers, as in Visual Studio
        pausedRenderer = new PausedLineRenderer(this);
        area.TextView.BackgroundRenderers.Add(pausedRenderer);
        editor.TextChanged += (_, _) => FollowBreakpoints();
        Loaded += (_, _) =>
        {
            LiveEditors.RemoveAll(w => !w.TryGetTarget(out CodeEditor? e) || ReferenceEquals(e, this));
            LiveEditors.Add(new WeakReference<CodeEditor>(this));
            SyncBook();
            ApplyPaused();
        };
        Unloaded += (_, _) => LiveEditors.RemoveAll(w => !w.TryGetTarget(out CodeEditor? e) || ReferenceEquals(e, this));
        area.AllowDrop = true;
        area.PreviewDragOver += (_, e) =>
        {
            if (!IsReadOnly && e.Data.GetDataPresent(DataFormats.FileDrop) && FileDropText is not null)
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        };
        area.PreviewDrop += (_, e) =>
        {
            if (IsReadOnly || FileDropText is not { } write || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
            e.Handled = true;
            if (write(files[0]) is not { Length: > 0 } text) return;
            int offset = OffsetAt(e.GetPosition(area.TextView)) ?? editor.CaretOffset;
            editor.Document.Insert(offset, text);
            editor.CaretOffset = offset + text.Length;
            area.Focus();
        };
    }

    // the book of the window may have been replaced (another project): redraw from it
    private void SyncBook()
    {
        shownBook = Breakpoints;
        breakpointText = editor.Text;
        breakpointMargin?.InvalidateVisual();
    }

    // the text changed (typing, undo, an edit of a view that writes the whole text): the breakpoints go where their lines went
    private void FollowBreakpoints()
    {
        string now = editor.Text;
        string? before = breakpointText;
        breakpointText = now;
        if (before is null || before.Length == 0 || Breakpoints is not { } book || BreakpointFile is not { } file) return;   // the first text of an opened file is not an edit
        IReadOnlyList<int> lines = book.LinesOf(file);
        if (lines.Count == 0) return;
        book.Follow(file, before, now);
        breakpointMargin?.InvalidateVisual();
    }

    private IReadOnlyList<int> ShownBreakpoints() =>
        shownBook is { } book && ReferenceEquals(book, Breakpoints) && BreakpointFile is { } file ? book.LinesOf(file) : [];

    /// <summary>The gutter of breakpoints: 16 pixels, a red dot per breakpoint, a yellow arrow on the waiting line; a click sets or removes one.</summary>
    private sealed class BreakpointMargin(CodeEditor owner) : AbstractMargin
    {
        private static readonly Brush DotBrush = Frozen(0xE5, 0x14, 0x00);
        private static readonly Brush ArrowBrush = Frozen(0xFF, 0xCC, 0x00);
        private static readonly Pen RingPen = new(Brushes.White, 1.2);
        private const double GutterWidth = 16;

        protected override Size MeasureOverride(Size availableSize) => new(GutterWidth, 0);

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);

        protected override void OnRender(DrawingContext drawingContext)
        {
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // the whole gutter takes clicks
            TextView? view = TextView;
            if (view is null || !view.VisualLinesValid) return;
            HashSet<int> marked = [.. owner.ShownBreakpoints()];
            foreach (VisualLine line in view.VisualLines)
            {
                int number = line.FirstDocumentLine.LineNumber;
                double top = line.VisualTop - view.VerticalOffset;
                double middle = top + (line.Height / 2);
                if (marked.Contains(number))
                {
                    drawingContext.DrawEllipse(DotBrush, null, new Point(GutterWidth / 2, middle), 5.5, 5.5);
                    if (owner.ConditionOf(number).Length > 0) drawingContext.DrawEllipse(null, RingPen, new Point(GutterWidth / 2, middle), 3, 3);   // a condition
                }
                if (number == owner.pausedLine)
                {
                    StreamGeometry arrow = new();
                    using (StreamGeometryContext g = arrow.Open())
                    {
                        g.BeginFigure(new Point(3, middle - 4), true, true);
                        g.LineTo(new Point(9, middle - 4), true, false);
                        g.LineTo(new Point(13, middle), true, false);
                        g.LineTo(new Point(9, middle + 4), true, false);
                        g.LineTo(new Point(3, middle + 4), true, false);
                    }

                    arrow.Freeze();
                    drawingContext.DrawGeometry(ArrowBrush, null, arrow);
                }
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            TextView? view = TextView;
            if (view is null || !view.VisualLinesValid) return;
            VisualLine? line = view.GetVisualLineFromVisualTop(e.GetPosition(view).Y + view.VerticalOffset);
            if (line is null) return;
            owner.ToggleBreakpoint(line.FirstDocumentLine.LineNumber);
            e.Handled = true;
        }

        protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
        {
            if (oldTextView != null) oldTextView.VisualLinesChanged -= Redraw;
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView != null) newTextView.VisualLinesChanged += Redraw;
            InvalidateVisual();
        }

        private void Redraw(object? sender, EventArgs e) => InvalidateVisual();
    }

    /// <summary>The yellow line where a Debug build waits.</summary>
    private sealed class PausedLineRenderer(CodeEditor owner) : IBackgroundRenderer
    {
        private static readonly Brush LineBrush = FrozenArgb(0x60, 0xFF, 0xCC, 0x00);

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (owner.pausedLine <= 0 || !textView.VisualLinesValid) return;
            foreach (VisualLine line in textView.VisualLines)
            {
                if (line.FirstDocumentLine.LineNumber != owner.pausedLine) continue;
                drawingContext.DrawRectangle(LineBrush, null, new Rect(0, line.VisualTop - textView.VerticalOffset, Math.Max(textView.ActualWidth, 1), line.Height));
            }
        }

        private static Brush FrozenArgb(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush brush = new(StudioTheme.Argb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
