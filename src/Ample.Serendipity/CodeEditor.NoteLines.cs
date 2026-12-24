using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>
/// Notes lines in the source editor (plan notes-expand): a gutter with the controls of <see cref="LineActions.GutterAt"/> (fold, expand, collapse), a hint after
/// every note of a notes line (<c>A2 · 1 beat · v100</c>) and a folded notes line that shows its summary (<c>4 notes · G2–A2 · bars 1–2</c>). The hints and the
/// fold are a view: the text never changes. Expand and collapse go through the quick actions (<see cref="TextReplaced"/>, one change that can be undone).
/// </summary>
public sealed partial class CodeEditor
{
    private static readonly Brush HintBack = Frozen(0x2D, 0x2D, 0x30);
    private static readonly Brush HintText = Frozen(0x9D, 0x9D, 0x9D);
    private static readonly Brush GutterGlyph = Frozen(0xA5, 0xA5, 0xA5);
    private readonly Dictionary<DocumentLine, bool> noteFolds = [];   // the person's own choice per line; a line without one follows the width rule
    private NoteGutterMargin? noteMargin;
    private ITextSourceVersion? noteVersion;
    private string[] noteLines = [];
    private int noteAmple = AmpleVersions.Unstated;
    private bool noteHints = true;
    private bool foldWideNotes = true;
    private int expandAskAbove = NoteLines.AskAbove;

    /// <summary>Gets or sets what the Studio does when the person switches the note hints from the quick actions (it stores the setting and tells every editor).</summary>
    public static Action<bool>? NoteHintsChosen { get; set; }

    /// <summary>Gets or sets the question before a big expand (a test answers it); the default shows the Studio's question window.</summary>
    internal Func<string, bool>? AskLineAction { get; set; }

    /// <summary>Gets or sets whether a hint follows every note of a notes line.</summary>
    public bool NoteHints
    {
        get => noteHints;
        set
        {
            if (noteHints == value) return;
            noteHints = value;
            editor.TextArea.TextView.Redraw();
        }
    }

    /// <summary>Gets or sets whether a notes line wider than the editor is folded to its summary until the person unfolds it.</summary>
    public bool FoldWideNotes
    {
        get => foldWideNotes;
        set
        {
            if (foldWideNotes == value) return;
            foldWideNotes = value;
            editor.TextArea.TextView.Redraw();
            noteMargin?.InvalidateVisual();
        }
    }

    /// <summary>Gets or sets how many notes an expand writes without asking first.</summary>
    public int ExpandAskAbove
    {
        get => expandAskAbove;
        set => expandAskAbove = Math.Max(0, value);
    }

    private void InstallNoteLines()
    {
        TextArea area = editor.TextArea;
        noteMargin = new NoteGutterMargin(this);
        int numbers = area.LeftMargins.IndexOf(area.LeftMargins.OfType<VsLineNumberMargin>().FirstOrDefault()!);
        area.LeftMargins.Insert(numbers < 0 ? 0 : numbers + 1, noteMargin);   // right of the line numbers, left of the folding margin
        area.TextView.ElementGenerators.Add(new NotesGenerator(this));
        editor.Document.Changed += (_, _) =>
        {
            foreach (DocumentLine gone in noteFolds.Keys.Where(l => l.IsDeleted).ToList()) noteFolds.Remove(gone);
        };
    }

    // the lines of the text and its AMPLE version, split once per version of the document
    private string[] NoteTextLines()
    {
        ITextSourceVersion? now = editor.Document.Version;
        if (now is null || noteVersion is null || !now.BelongsToSameDocumentAs(noteVersion) || now.CompareAge(noteVersion) != 0)
        {
            string text = editor.Text;
            noteLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            noteAmple = AmpleVersions.OfText(text);
            noteVersion = now;
        }

        return noteLines;
    }

    /// <summary>The gutter controls of a line (1-based), as <see cref="LineActions"/> gives them.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>The controls.</returns>
    internal IReadOnlyList<GutterMark> GutterMarksOf(int line)
    {
        if (Assist is null || line < 1 || line > editor.Document.LineCount) return [];
        string[] lines = NoteTextLines();
        if (line > lines.Length) return [];
        LineContext context = new(lines, line - 1, noteAmple);
        return [.. LineActions.Providers.SelectMany(p => p.Gutter(context))];
    }

    // a notes line of a midi-clip (the lines the hints and the fold are about)
    private NotesLine? NotesOf(DocumentLine line)
    {
        if (Assist is null || line.Length > 200_000) return null;
        string[] lines = NoteTextLines();
        int index = line.LineNumber - 1;
        if (index >= lines.Length || NoteLines.ReadCompact(lines[index]) is not { } notes) return null;
        return LineActions.InMidiClip(lines, index) ? notes : null;
    }

    // a one-line pattern of a drums block: where its fold starts (column after "pattern "), the summary and the hints after the voices
    private (int From, string Fold, IReadOnlyList<(int Column, string Text)> Hints)? PatternOf(DocumentLine line)
    {
        if (Assist is null || line.Length > 200_000) return null;
        string[] lines = NoteTextLines();
        int index = line.LineNumber - 1;
        if (index >= lines.Length || DrumLineActions.FoldText(lines, index) is not { } fold) return null;
        return (lines[index].IndexOf("pattern", StringComparison.Ordinal) + "pattern ".Length, fold, DrumLineActions.Hints(lines, index));
    }

    // a line the view folds: a notes line of a midi-clip or a one-line drum pattern
    private bool Foldable(DocumentLine line) => NotesOf(line) is not null || PatternOf(line) is not null;

    /// <summary>Whether a line (1-based) is folded to its summary now.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>True when folded.</returns>
    internal bool IsNotesFolded(int line)
    {
        if (line < 1 || line > editor.Document.LineCount) return false;
        DocumentLine documentLine = editor.Document.GetLineByNumber(line);
        if (!Foldable(documentLine)) return false;
        if (noteFolds.TryGetValue(documentLine, out bool chosen)) return chosen;
        return foldWideNotes && !editor.WordWrap && WiderThanView(documentLine);
    }

    private bool WiderThanView(DocumentLine line)
    {
        TextView view = editor.TextArea.TextView;
        double width = view.ActualWidth;
        return width > 0 && line.Length * view.WideSpaceWidth > width;
    }

    /// <summary>Folds or unfolds a notes line (1-based); the text stays as it is.</summary>
    /// <param name="line">The line number.</param>
    internal void ToggleNotesFold(int line)
    {
        if (line < 1 || line > editor.Document.LineCount) return;
        DocumentLine documentLine = editor.Document.GetLineByNumber(line);
        if (!Foldable(documentLine)) return;
        noteFolds[documentLine] = !IsNotesFolded(line);
        editor.TextArea.TextView.Redraw(documentLine);
        noteMargin?.InvalidateVisual();
    }

    /// <summary>Runs a line action of a line (1-based) by its id, asking first when it writes more items than the limit; false when the line has no such action.</summary>
    /// <param name="id">The action id (<c>notes.expand</c>).</param>
    /// <param name="line">The line number.</param>
    /// <returns>True when the action was there (also when the person said no).</returns>
    internal bool RunLineAction(string id, int line)
    {
        if (IsReadOnly || line < 1 || line > editor.Document.LineCount) return false;
        string text = editor.Text;
        if (LineActions.At(text, line - 1).FirstOrDefault(a => a.Id == id) is not { } action) return false;
        if (!MayRun(action.Items, action.Question, line)) return true;
        TextReplaced?.Invoke(LineActions.Apply(text, action), action.Title + ".");
        return true;
    }

    // the question before a big expand: only when the action writes more items than the limit
    private bool MayRun(int items, string? question, int line, bool sections = false) =>
        items <= expandAskAbove || question is null || (AskLineAction?.Invoke(question) ?? AskBesideLine(question, line, sections));

    // the Studio's question window, put under the line it is about (or above it), never over it
    private bool AskBesideLine(string question, int line, bool sections) =>
        StudioMessage.Ask(null, sections ? "Make it a synth with sections" : "Expand notes", question, [sections ? "Make it" : "Expand", "Cancel"],
            StudioMessageKind.Question, 1, LineScreenRect(line)) == 0;

    /// <summary>The rect of a line (1-based) on the screen in DIPs, the width of the text view; null when it is not shown.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>The rect or null.</returns>
    internal Rect? LineScreenRect(int line)
    {
        TextView view = editor.TextArea.TextView;
        if (line < 1 || line > editor.Document.LineCount || !view.IsLoaded || PresentationSource.FromVisual(view) is not { } source) return null;
        view.EnsureVisualLines();
        if (view.GetVisualLine(line) is not { } visual) return null;
        double top = visual.VisualTop - view.ScrollOffset.Y;
        Point a = view.PointToScreen(new Point(0, top)), b = view.PointToScreen(new Point(view.ActualWidth, top + visual.Height));
        Matrix toDip = source.CompositionTarget.TransformFromDevice;
        return new Rect(toDip.Transform(a), toDip.Transform(b));
    }

    private void SwitchNoteHints()
    {
        NoteHints = !NoteHints;
        NoteHintsChosen?.Invoke(NoteHints);
        AssistStatus?.Invoke(NoteHints ? "Note hints on." : "Note hints off.");
    }

    // the view commands of the caret's line for the quick actions: fold or unfold a notes line, and the hints
    internal List<(string Title, Action Run)> NoteViewActions(int line)
    {
        List<(string, Action)> list = [];
        if (line < 1 || line > editor.Document.LineCount) return list;
        DocumentLine documentLine = editor.Document.GetLineByNumber(line);
        bool drums = PatternOf(documentLine) is not null;
        if (!drums && NotesOf(documentLine) is null) return list;
        list.Add((IsNotesFolded(line) ? "Unfold line" : "Fold line", () => ToggleNotesFold(line)));
        string what = drums ? "drum" : "note";
        list.Add((NoteHints ? $"Hide {what} hints" : $"Show {what} hints", SwitchNoteHints));
        return list;
    }

    internal static FrameworkElement Chip(string text, double size, string name)
    {
        TextBlock block = new()
        {
            Text = text,
            FontFamily = UiFont,
            FontSize = size,
            Foreground = HintText,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Border chip = new()
        {
            Child = block,
            Background = HintBack,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 0, 4, 0),   // the text box keeps its descent (g, j, p, q, y), so the chip stays inside the line height
            Margin = new Thickness(4, 0, 2, 0),
            Cursor = Cursors.Arrow,
        };
        System.Windows.Automation.AutomationProperties.SetName(chip, name);
        return chip;
    }

    /// <summary>The hints after the notes and the summary of a folded notes line, as elements of the line (the text itself is not touched).</summary>
    private sealed class NotesGenerator(CodeEditor owner) : VisualLineElementGenerator
    {
        private readonly List<(int Offset, int Length, string Text, bool Fold)> pieces = [];

        public override void StartGeneration(ITextRunConstructionContext context)
        {
            base.StartGeneration(context);
            pieces.Clear();
            DocumentLine line = context.VisualLine.FirstDocumentLine;
            if (owner.PatternOf(line) is { } pattern)
            {
                // a one-line drum pattern: its summary when folded, else a hint after each voice
                if (owner.IsNotesFolded(line.LineNumber)) pieces.Add((line.Offset + pattern.From, line.Length - pattern.From, "▸ " + pattern.Fold, true));
                else if (owner.NoteHints) pieces.AddRange(pattern.Hints.Select(h => (line.Offset + h.Column, 0, h.Text, false)));
                return;
            }

            if (owner.NotesOf(line) is not { } notes) return;
            if (owner.IsNotesFolded(line.LineNumber))
            {
                int from = notes.Words[0].Start - (notes.Quoted ? 1 : 0);
                string text = NoteLines.SummaryOf([.. notes.Words.Select(w => w.Entry)])?.ToString() ?? string.Empty;
                pieces.Add((line.Offset + from, line.Length - from, "▸ " + text, true));
                return;
            }

            if (!owner.NoteHints) return;
            foreach (NoteWord word in notes.Words) pieces.Add((line.Offset + word.Start + word.Text.Length, 0, NoteLines.Hint(word.Entry), false));
        }

        public override int GetFirstInterestedOffset(int startOffset)
        {
            foreach ((int offset, _, _, _) in pieces)
            {
                if (offset >= startOffset) return offset;
            }

            return -1;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            foreach ((int at, int length, string text, bool fold) in pieces)
            {
                if (at != offset) continue;
                double size = Math.Max(8, owner.editor.FontSize * 0.75);   // smaller than the code, so the line keeps its height
                FrameworkElement chip = Chip(text, size, fold ? "Folded notes" : "Note hint");   // the same names for drum patterns (UI tests find them)
                if (fold)
                {
                    int lineNumber = owner.editor.Document.GetLineByOffset(offset).LineNumber;
                    // placed by TipPlacement (TipCallers.FoldChip) with the whole line's box: the chip is shorter than the line, and a tip never enters the line
                    ToolTip tip = new() { Content = "Unfold line", PlacementTarget = owner.editor.TextArea.TextView, Placement = PlacementMode.Relative };
                    chip.ToolTip = tip;
                    chip.ToolTipOpening += (_, _) => owner.PlaceFoldTip(tip, chip, lineNumber);
                    tip.Opened += (_, _) => owner.PlaceFoldTip(tip, chip, lineNumber);   // again with its real size, also when it is opened without the service
                    chip.MouseLeftButtonDown += (_, e) =>
                    {
                        owner.ToggleNotesFold(lineNumber);
                        e.Handled = true;
                    };
                }

                return new InlineObjectElement(length, chip);
            }

            return null;
        }
    }

    /// <summary>Places the tip of a fold chip in the text view: the whole line is the line, the chip the token (<see cref="TipCallers.FoldChip"/>).</summary>
    /// <param name="tip">The tip, placed relative to the text view.</param>
    /// <param name="chip">The chip on the line.</param>
    /// <param name="line">The line number.</param>
    internal void PlaceFoldTip(ToolTip tip, FrameworkElement chip, int line)
    {
        TextView view = editor.TextArea.TextView;
        if (view.GetVisualLine(line) is not { } visual || !chip.IsDescendantOf(view)) return;
        double top = visual.VisualTop - view.VerticalOffset, left = chip.TranslatePoint(default, view).X;
        Size want = tip.IsOpen && tip.ActualHeight > 0 ? new Size(tip.ActualWidth, tip.ActualHeight) : Measured(tip);
        TipPlace place = TipCallers.FoldChip(want.Width, want.Height, top, top + visual.Height, new TipBox(left, top, left + chip.ActualWidth, top + visual.Height),
            new TipBox(0, 0, Math.Max(view.ActualWidth, 1), Math.Max(view.ActualHeight, 1)));
        tip.MaxHeight = place.MaxHeight ?? double.PositiveInfinity;
        tip.HorizontalOffset = place.Left;
        tip.VerticalOffset = place.Top;
    }

    // the size of a tip before it opens; a tip that does not measure yet gets a safe size, so it is still kept off the line
    private static Size Measured(ToolTip tip)
    {
        tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return tip.DesiredSize.Height >= 1 ? tip.DesiredSize : new Size(120, 26);
    }

    /// <summary>The gutter of the line actions: ▾ or ▸ folds a notes line, + expands it, - collapses an expanded block (column one: the view; column two: the text).</summary>
    internal sealed class NoteGutterMargin(CodeEditor owner) : AbstractMargin
    {
        internal const double Column = 13;
        private ToolTip? tip;
        private (int Line, int Column)? tipAt;

        protected override Size MeasureOverride(Size availableSize) => new(Column * 2, 0);

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);

        // the glyph of a control in its column: the fold shows where the line is now
        internal static (int Column, string Glyph) Place(GutterMark mark, bool folded) =>
            mark.Kind == "fold" ? (0, folded ? "▸" : "▾") : (1, mark.Glyph);

        protected override void OnRender(DrawingContext drawingContext)
        {
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // the whole gutter takes clicks
            TextView? view = TextView;
            if (view is null || !view.VisualLinesValid) return;
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            Typeface face = new(UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            foreach (VisualLine line in view.VisualLines)
            {
                int number = line.FirstDocumentLine.LineNumber;
                foreach (GutterMark mark in owner.GutterMarksOf(number))
                {
                    (int column, string glyph) = Place(mark, owner.IsNotesFolded(number));
                    FormattedText text = new(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, owner.editor.FontSize, GutterGlyph, dip);
                    double top = line.VisualTop - view.VerticalOffset + ((line.Height - text.Height) / 2);
                    drawingContext.DrawText(text, new Point((column * Column) + ((Column - text.Width) / 2), top));
                }
            }
        }

        private (int Line, GutterMark Mark, int Column)? MarkAt(Point point)
        {
            TextView? view = TextView;
            if (view is null || !view.VisualLinesValid) return null;
            VisualLine? line = view.GetVisualLineFromVisualTop(point.Y + view.VerticalOffset);
            if (line is null) return null;
            int number = line.FirstDocumentLine.LineNumber, column = point.X < Column ? 0 : 1;
            foreach (GutterMark mark in owner.GutterMarksOf(number))
            {
                if (Place(mark, false).Column == column) return (number, mark, column);
            }

            return null;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (MarkAt(e.GetPosition(this)) is not ({ } line, { } mark, _)) return;
            CloseTip();
            if (mark.Kind == "fold") owner.ToggleNotesFold(line);
            else if (mark.ActionId is { } id) owner.RunLineAction(id, line);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (MarkAt(e.GetPosition(this)) is not ({ } line, { } mark, int column))
            {
                CloseTip();
                return;
            }

            if (tipAt == (line, column)) return;
            CloseTip();
            TextView view = TextView!;
            VisualLine visual = view.GetVisualLine(line)!;
            string text = mark.Kind == "fold" && owner.IsNotesFolded(line) ? "Unfold line" : mark.Tooltip;
            // below the line, else above (WPF flips Bottom), from the gutter: a tip never covers the line it is about (owner rule)
            Rect place = new(column * Column, visual.VisualTop - view.VerticalOffset, Column, visual.Height);
            tip = new ToolTip { Content = text, PlacementTarget = this, Placement = PlacementMode.Bottom, PlacementRectangle = place };
            tip.IsOpen = true;
            tipAt = (line, column);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            CloseTip();
        }

        private void CloseTip()
        {
            if (tip is not null) tip.IsOpen = false;
            tip = null;
            tipAt = null;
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
}
