using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace Ample.Serendipity;

/// <summary>
/// The song text editor of the Studio: AvalonEdit dressed like the Visual Studio 2022 dark editor, with AMPLE colouring,
/// brace folding, a search panel (Ctrl+F) and squiggles for diagnostics. Its surface follows <see cref="TextBox"/> where the window uses it.
/// </summary>
public sealed partial class CodeEditor : ContentControl
{
    private static readonly Brush BackgroundBrush = Frozen(0x1E, 0x1E, 0x1E);
    private static readonly Brush TextBrush = Frozen(0xDC, 0xDC, 0xDC);
    private static readonly Brush CurrentLineBrush = Frozen(0x28, 0x28, 0x28);
    private static readonly Brush SelectionBrush = Frozen(0x26, 0x4F, 0x78);
    private static readonly Brush CaretBrush = Frozen(0xAE, 0xAF, 0xAD);

    private readonly TextEditor editor;
    private readonly FoldingManager foldingManager;
    private readonly DispatcherTimer foldingTimer;
    private readonly CommentStates commentStates = new();
    private readonly DiagnosticRenderer diagnosticRenderer;

    /// <summary>Creates the editor.</summary>
    public CodeEditor()
    {
        Focusable = false;
        IsTabStop = false;

        editor = new TextEditor
        {
            Background = BackgroundBrush,
            Foreground = TextBrush,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            WordWrap = false,
            ShowLineNumbers = false, // our own margin draws them (current line brighter)
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
        };

        TextEditorOptions options = editor.Options;
        options.ConvertTabsToSpaces = true;
        options.IndentationSize = 2;
        options.HighlightCurrentLine = true;
        options.EnableHyperlinks = false;
        options.EnableEmailHyperlinks = false;
        options.EnableRectangularSelection = true;
        options.AllowScrollBelowDocument = false;

        TextArea area = editor.TextArea;
        TextView view = area.TextView;
        // a big paste is a moment of its own for Redux (plan/native-studio-redux.md R-04): the change that follows at once is that paste
        DataObject.AddPastingHandler(area, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is string pasted && PasteLines(pasted) > PasteStepLines)
            {
                SetPendingStep(ReduxKind.Paste, "Pasted " + PasteLines(pasted) + " lines");
            }
        });
        area.SelectionBrush = SelectionBrush;
        area.SelectionForeground = null; // keep the syntax colours inside a selection, like VS
        area.SelectionBorder = null;
        area.SelectionCornerRadius = 0;
        area.Caret.CaretBrush = CaretBrush;
        view.CurrentLineBackground = CurrentLineBrush;
        view.CurrentLineBorder = FrozenPen(CurrentLineBrush, 1); // same colour as the fill: no visible border

        // Folded text box and the folding margin in VS colours (the brushes inherit down to the margin).
        FoldingElementGenerator.TextBrush = Frozen(0x85, 0x85, 0x85);
        editor.SetValue(FoldingMargin.FoldingMarkerBrushProperty, Frozen(0xA5, 0xA5, 0xA5));
        editor.SetValue(FoldingMargin.FoldingMarkerBackgroundBrushProperty, BackgroundBrush);
        editor.SetValue(FoldingMargin.SelectedFoldingMarkerBrushProperty, Frozen(0xDC, 0xDC, 0xDC));
        editor.SetValue(FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty, BackgroundBrush);

        // Line numbers first, then the folding margin (FoldingManager.Install appends it).
        area.LeftMargins.Insert(0, new VsLineNumberMargin(area));

        view.LineTransformers.Add(new AmpleColorizer(commentStates, () => Language));
        diagnosticRenderer = new DiagnosticRenderer(editor.Document);
        view.BackgroundRenderers.Add(diagnosticRenderer);

        foldingManager = FoldingManager.Install(area);

        // binds Ctrl+F, F3, Shift+F3, Escape; the dark look of the panel is the SearchPanel style in App.xaml
        SearchPanel search = SearchPanel.Install(editor);
        var marker = new SolidColorBrush(StudioTheme.Argb(0x60, 0x00, 0x7A, 0xCC)); // a translucent accent over the matches
        marker.Freeze();
        search.MarkerBrush = marker;

        editor.Document.Changed += (_, change) =>
        {
            if (commentStates.Recompute(editor.Document, change)) view.Redraw();   // from the changed line until the old states come back, not the whole song
        };
        editor.TextChanged += (_, _) =>
        {
            foldingTimer!.Stop();
            foldingTimer.Start();
            TextChanged?.Invoke(this, EventArgs.Empty);
        };

        foldingTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        foldingTimer.Tick += (_, _) =>
        {
            foldingTimer.Stop();
            UpdateFoldings();
        };

        view.MouseHover += OnMouseHover;
        view.MouseHoverStopped += (_, _) =>
        {
            hoverVersion++;   // a help that is still being made is not shown any more
            CloseTipSoon();   // the popup stays while the pointer is on its token or inside it
        };
        view.VisualLinesChanged += (_, _) => CloseToolTip();
        editor.TextArea.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && TipShown is not null) { CloseTip(); e.Handled = true; }
        };
        Unloaded += (_, _) =>
        {
            foldingTimer.Stop();
            CloseToolTip();
        };

        Grid host = new();
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Border bar = BuildReplaceBar();
        Grid.SetRow(editor, 1);
        host.Children.Add(bar);
        host.Children.Add(editor);
        Content = host;
        InstallAssist();
        InstallBreakpoints();   // the breakpoint gutter, the waiting line of a Debug build and drops of project files (CodeEditor.Breakpoints.cs)
        InstallNoteLines();   // the gutter of the line actions, the note hints and the folded notes lines (CodeEditor.NoteLines.cs)
    }

    /// <summary>Raised after every change of the text (typing, undo, or a set of <see cref="Text"/>).</summary>
    public event EventHandler? TextChanged;

    /// <summary>A paste of more lines than this is its own Redux step.</summary>
    public const int PasteStepLines = 5;

    private (ReduxKind Kind, string Description)? pendingStep;

    /// <summary>Counts the lines of a pasted text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number of lines.</returns>
    public static int PasteLines(string text) => string.IsNullOrEmpty(text) ? 0 : LineDiff.Lines(text.TrimEnd('\r', '\n')).Length;

    /// <summary>Takes the Redux moment that the next change of the text belongs to (a big paste, a replace all), or null for plain typing.</summary>
    /// <returns>The kind and the description, once.</returns>
    public (ReduxKind Kind, string Description)? TakePendingStep()
    {
        (ReduxKind Kind, string Description)? step = pendingStep;
        pendingStep = null;
        return step;
    }

    // the change runs at once after this; if it never comes (a paste refused by a read-only editor), the mark goes at the next idle moment
    private void SetPendingStep(ReduxKind kind, string description)
    {
        pendingStep = (kind, description);
        Dispatcher.BeginInvoke(() => pendingStep = null, System.Windows.Threading.DispatcherPriority.Background);
    }

    private TextBox findBox = new();
    private TextBox replaceBox = new();
    private CheckBox caseBox = new();
    private TextBlock replaceCount = new();
    private Border replaceBar = new();

    /// <summary>Opens the find and replace bar (Ctrl+H) with the selected text, if any, as what to find.</summary>
    /// <param name="selected">The text selected in the editor.</param>
    public void ShowReplace(string selected)
    {
        replaceBar.Visibility = Visibility.Visible;
        if (selected.Length > 0 && !selected.Contains('\n', StringComparison.Ordinal)) findBox.Text = selected;
        findBox.Focus();
        findBox.SelectAll();
    }

    private void HideReplace()
    {
        replaceBar.Visibility = Visibility.Collapsed;
        editor.TextArea.Focus();
    }

    private Border BuildReplaceBar()
    {
        findBox = new TextBox { Width = 190, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Find" };
        replaceBox = new TextBox { Width = 190, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Replace with" };
        caseBox = new CheckBox { Content = "Match case", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        replaceCount = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = 0.7 };
        System.Windows.Automation.AutomationProperties.SetName(findBox, "Find");
        System.Windows.Automation.AutomationProperties.SetName(replaceBox, "Replace with");
        Button Make(string text, Action action)
        {
            Button b = new() { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(10, 2, 10, 2) };
            b.Click += (_, _) => action();
            return b;
        }

        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 5, 8, 5) };
        UIElement[] parts =
        [
            findBox, replaceBox, caseBox,
            Make("Next", FindNextMatch), Make("Replace", ReplaceOne), Make("Replace all", ReplaceEverything), Make("Close", HideReplace),
            replaceCount,
        ];
        foreach (UIElement part in parts) row.Children.Add(part);
        findBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { FindNextMatch(); e.Handled = true; }
            else if (e.Key == Key.Escape) { HideReplace(); e.Handled = true; }
        };
        replaceBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { ReplaceOne(); e.Handled = true; }
            else if (e.Key == Key.Escape) { HideReplace(); e.Handled = true; }
        };
        replaceBar = new Border { Child = row, Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 0, 0, 1) };
        replaceBar.SetResourceReference(Border.BackgroundProperty, "Chrome");
        replaceBar.SetResourceReference(Border.BorderBrushProperty, "Line");
        return replaceBar;
    }

    private void FindNextMatch()
    {
        int at = TextReplace.FindNext(editor.Text, findBox.Text, editor.SelectionStart + editor.SelectionLength, caseBox.IsChecked == true);
        replaceCount.Text = at < 0 ? "Not found" : string.Empty;
        if (at < 0) return;
        editor.Select(at, findBox.Text.Length);
        editor.ScrollTo(editor.Document.GetLineByOffset(at).LineNumber, 0);
    }

    private void ReplaceOne()
    {
        if (IsReadOnly) { replaceCount.Text = "This file is read only"; return; }
        StringComparison comparison = caseBox.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (findBox.Text.Length > 0 && string.Equals(editor.SelectedText, findBox.Text, comparison)) editor.Document.Replace(editor.SelectionStart, editor.SelectionLength, replaceBox.Text);
        FindNextMatch();
    }

    private void ReplaceEverything()
    {
        if (IsReadOnly) { replaceCount.Text = "This file is read only"; return; }
        IReadOnlyList<int> matches = TextReplace.Matches(editor.Text, findBox.Text, caseBox.IsChecked == true);
        if (matches.Count == 0) { replaceCount.Text = "Not found"; return; }
        // one group of changes from the back to the front: the offsets stay right, and it is one undo step of the document and one text change for the song
        SetPendingStep(ReduxKind.ReplaceAll, $"Replaced {findBox.Text} with {replaceBox.Text} ({matches.Count})");
        editor.Document.BeginUpdate();
        try
        {
            for (int i = matches.Count - 1; i >= 0; i--) editor.Document.Replace(matches[i], findBox.Text.Length, replaceBox.Text);
        }
        finally
        {
            editor.Document.EndUpdate();
        }

        replaceCount.Text = matches.Count == 1 ? "1 replaced" : matches.Count + " replaced";
    }

    /// <summary>Gets the text editor inside (for the few things the wrapper does not give).</summary>
    public TextEditor Editor => editor;

    private DiffLineBands? diffBands;
    private DiffGutter? diffGutter;

    /// <summary>Marks lines of a comparison: a coloured band behind the line and a mark in a narrow margin (the first call adds them).</summary>
    /// <param name="marks">The kind of each marked line, by 1-based line number.</param>
    /// <summary>Where the selected text starts, as a small box in the coordinates of this control (null without a selection or when it is scrolled away): the end of a line of Koda.</summary>
    public Rect? SelectionRect()
    {
        if (editor.SelectionLength == 0 || !editor.IsVisible) return null;
        TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        ICSharpCode.AvalonEdit.Document.TextLocation start = editor.Document.GetLocation(editor.SelectionStart);
        Point top = view.GetVisualPosition(new TextViewPosition(start), VisualYPosition.LineTop) - view.ScrollOffset;
        Point bottom = view.GetVisualPosition(new TextViewPosition(start), VisualYPosition.LineBottom) - view.ScrollOffset;
        if (bottom.Y < 0 || top.Y > view.ActualHeight) return null;
        Point a = view.TranslatePoint(top, this);
        Point b = view.TranslatePoint(new Point(top.X + 60, bottom.Y), this);
        return new Rect(a, b);
    }

    public void SetLineMarks(IReadOnlyDictionary<int, DiffKind> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        if (diffBands is null || diffGutter is null)
        {
            diffBands = new DiffLineBands();
            diffGutter = new DiffGutter();
            editor.TextArea.TextView.BackgroundRenderers.Add(diffBands);
            editor.TextArea.LeftMargins.Insert(0, diffGutter);
        }

        diffBands.Marks = marks;
        diffGutter.Marks = marks;
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        diffGutter.InvalidateVisual();
    }

    /// <summary>Applies the editor settings of the person (font size, word wrap).</summary>
    /// <param name="settings">The settings.</param>
    public void ApplySettings(EditorSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        editor.FontSize = settings.FontSize;
        editor.WordWrap = settings.WordWrap;
        editor.Options.IndentationSize = settings.IndentSize;
        editor.Options.ConvertTabsToSpaces = settings.TabsToSpaces;
        HoverDetailsDelay = settings.HoverDetailsDelay;
        NoteHints = settings.NoteHints;
        FoldWideNotes = settings.FoldWideNotes;
        ExpandAskAbove = settings.ExpandAskAbove;
    }

    /// <summary>Gets or sets the whole text. Setting it clears the undo history and the diagnostics.</summary>
    public string Text
    {
        get => editor.Text;
        set
        {
            diagnosticRenderer.Clear();
            editor.Text = value ?? string.Empty;
            commentStates.Recompute(editor.Document);
            editor.TextArea.TextView.Redraw();
            foldingTimer.Stop();
            UpdateFoldings();
        }
    }

    /// <summary>Changes the text by replacing only the part that differs, so the caret, the foldings and the colouring of the rest stay (a whole new text resets them).</summary>
    /// <param name="next">The whole new text.</param>
    public void ReplaceChanged(string next)
    {
        (int start, int length, string insert) = ChangedSpan.Of(editor.Text, next ?? string.Empty);
        if (length == 0 && insert.Length == 0) return;
        editor.Document.Replace(start, length, insert);
    }

    /// <summary>Gets or sets the colouring of the text (V3): AMPLE, or the tags of a lyrics file. Setting it redraws the text.</summary>
    public new TextLanguage Language
    {
        get => language;
        set
        {
            if (language == value) return;
            language = value;
            editor.TextArea.TextView.Redraw();
        }
    }

    private TextLanguage language = TextLanguage.Ample;

    /// <summary>Gets or sets whether the text can be edited.</summary>
    public bool IsReadOnly
    {
        get => editor.IsReadOnly;
        set => editor.IsReadOnly = value;
    }

    /// <summary>Gets or sets the caret as a character offset (0-based, clamped to the text).</summary>
    public int CaretIndex
    {
        get => editor.CaretOffset;
        set => editor.CaretOffset = Math.Clamp(value, 0, editor.Document.TextLength);
    }

    /// <summary>Gets where the person is in the text: the caret and the scroll, with the view of the document it belongs to.</summary>
    /// <param name="view">The view of the document.</param>
    /// <returns>The place.</returns>
    public DocumentPlace PlaceOf(int view) => new(editor.CaretOffset, editor.VerticalOffset, editor.HorizontalOffset, view);

    /// <summary>Puts the caret and the scroll back (a reopened tab); the scroll waits until the text has been laid out.</summary>
    /// <param name="place">The place.</param>
    public void ShowPlace(DocumentPlace place)
    {
        DocumentPlace clean = place.Clean();
        CaretIndex = clean.Caret;
        void Scroll() => _ = Dispatcher.InvokeAsync(() =>
        {
            editor.ScrollToVerticalOffset(clean.Top);
            editor.ScrollToHorizontalOffset(clean.Left);
        }, DispatcherPriority.Loaded);
        if (editor.IsLoaded)
        {
            Scroll();
            return;
        }

        RoutedEventHandler? once = null;
        once = (_, _) =>
        {
            editor.Loaded -= once;
            Scroll();
        };
        editor.Loaded += once;   // the Source view of a song that opens on its Blocks view is laid out only when it is first shown
    }

    /// <summary>Gets the number of lines (an empty text has one line).</summary>
    public int LineCount => editor.Document.LineCount;

    /// <summary>Gets the offset of the first character of a 0-based line, or -1 when the line does not exist.</summary>
    public int GetCharacterIndexFromLineIndex(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= editor.Document.LineCount) return -1;
        return editor.Document.GetLineByNumber(lineIndex + 1).Offset;
    }

    /// <summary>Scrolls so that a 0-based line is visible (clamped to the text).</summary>
    public void ScrollToLine(int lineIndex)
    {
        int line = Math.Clamp(lineIndex + 1, 1, editor.Document.LineCount);
        editor.ScrollToLine(line);
    }

    /// <summary>Selects a range of characters, like <see cref="TextBox.Select(int, int)"/>.</summary>
    public void Select(int start, int length)
    {
        int total = editor.Document.TextLength;
        start = Math.Clamp(start, 0, total);
        length = Math.Clamp(length, 0, total - start);
        editor.Select(start, length);
    }

    /// <summary>Moves the keyboard focus into the text.</summary>
    public new bool Focus()
    {
        bool focused = editor.TextArea.Focus();
        Keyboard.Focus(editor.TextArea);
        return focused || editor.TextArea.IsKeyboardFocusWithin;
    }

    /// <summary>Draws squiggles for the diagnostics (red for errors, yellow for warnings, grey dots for info); replaces the previous set.</summary>
    public void ShowDiagnostics(IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        CloseToolTip();
        diagnosticRenderer.Set(editor.Document, diagnostics);
        shownDiagnostics = diagnostics;   // the quick actions and the menu offer to suppress or ignore these
        editor.TextArea.TextView.InvalidateLayer(diagnosticRenderer.Layer);
    }

    /// <summary>Gets the foldings of the text (tests read which are folded).</summary>
    internal FoldingManager Foldings => foldingManager;

    private void UpdateFoldings()
    {
        foldingManager.UpdateFoldings(BraceFolding.Create(editor.Document), -1);
    }

    private void OnMouseHover(object sender, MouseEventArgs e)
    {
        if (HoverAt(e.GetPosition(editor.TextArea.TextView))) e.Handled = true;
    }

    /// <summary>The hover of the text view at a point of it (the pointer's place; a test calls it with the place of an element).</summary>
    /// <returns>True when a popup is on its way.</returns>
    internal bool HoverAt(Point point)
    {
        TextView view = editor.TextArea.TextView;
        // an element of a line with a tip of its own (the fold chip of a notes line: "Unfold line") keeps its tip alone. The hover event comes from the
        // text view itself, so the element under the pointer is found by a hit test, not from the event's source
        if (HasOwnTip(view.InputHitTest(point) as DependencyObject, view)) return false;
        TextViewPosition? pos = view.GetPositionFloor(point + view.ScrollOffset);
        if (pos is null) return false;
        int offset = editor.Document.GetOffset(pos.Value.Location);
        string? text = diagnosticRenderer.DescribeAt(offset);
        if (Assist is not null)
        {
            ShowHoverAsync(offset, text);   // the problem and the help of the word together
            return true;
        }

        if (text is null) return false;

        ShowTip(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 }, offset, name: "Problem");
        return true;
    }

    private void CloseToolTip() => CloseTip();

    // whether the element under the pointer, or one around it inside the text view, shows a tip of its own (an element of a line, such as a fold chip)
    internal static bool HasOwnTip(DependencyObject? at, TextView view)
    {
        for (DependencyObject? d = at; d is not null && d != view; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement { ToolTip: not null }) return true;
        }

        return false;
    }

    internal static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    internal static Pen FrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    /// <summary>Whether each line starts inside a block comment, kept for the whole document.</summary>
    internal sealed class CommentStates
    {
        private readonly List<AmpleToken> scratch = new();
        private int[] starts = { 0, 0 };   // per line: bit 0 = starts in a block comment, the rest = the open parentheses of a call that goes on

        /// <summary>The lines tokenized so far (for the tests: an edit tokenizes from its line until the state is the old one again).</summary>
        internal long LinesTokenized { get; private set; }

        /// <summary>Whether the 1-based line starts inside a block comment.</summary>
        public bool StartsInComment(int lineNumber) => lineNumber >= 1 && lineNumber < starts.Length && (starts[lineNumber] & 1) != 0;

        /// <summary>The number of parentheses still open where the 1-based line starts (a call that goes over several lines).</summary>
        public int StartDepth(int lineNumber) => lineNumber >= 1 && lineNumber < starts.Length ? starts[lineNumber] >> 1 : 0;

        /// <summary>Recomputes the states of the whole document; returns true when a line may need new colours.</summary>
        public bool Recompute(TextDocument document)
        {
            var next = new int[document.LineCount + 1];
            int state = 0;
            bool any = false;
            foreach (DocumentLine line in document.Lines)
            {
                next[line.LineNumber] = state;
                any |= state != 0;
                state = Tokenize(document, line, state);
            }

            bool hadAny = starts.Any(s => s != 0);
            bool changed = (any || hadAny) && !next.AsSpan().SequenceEqual(starts);
            starts = next;
            return changed;
        }

        /// <summary>
        /// Recomputes the states after one change: the lines before it keep theirs (a state depends only on the text above), and the lines from the changed one on are
        /// tokenized until a line after the change starts in the state it had before; the rest move with the line count. Returns true when a line outside the changed
        /// ones starts in another state (it needs new colours).
        /// </summary>
        public bool Recompute(TextDocument document, DocumentChangeEventArgs change)
        {
            int inserted = Newlines(change.InsertedText), removed = Newlines(change.RemovedText), delta = inserted - removed;
            if (starts.Length - 1 + delta != document.LineCount || change.Offset > document.TextLength) return Recompute(document);
            int first = document.GetLineByOffset(change.Offset).LineNumber, lastChanged = first + inserted;
            int[] old = starts;
            var next = new int[document.LineCount + 1];
            Array.Copy(old, next, first + 1);
            bool changed = false;
            DocumentLine? line = document.GetLineByNumber(first);
            int state = next[first];
            while (line is not null)
            {
                state = Tokenize(document, line, state);
                int below = line.LineNumber + 1;
                if (below > document.LineCount) break;
                next[below] = state;
                if (below > lastChanged)
                {
                    int before = old[below - delta];
                    if (before == state)
                    {
                        Array.Copy(old, below - delta, next, below, old.Length - (below - delta));   // from here on every line is as before, moved by the change
                        break;
                    }

                    changed = true;
                }

                line = line.NextLine;
            }

            starts = next;
            return changed;
        }

        private int Tokenize(TextDocument document, DocumentLine line, int state)
        {
            LinesTokenized++;
            bool inComment = AmpleSyntax.TokenizeLine(document.GetText(line), (state & 1) != 0, scratch, state >> 1, out int depth);
            return (depth << 1) | (inComment ? 1 : 0);
        }

        private static int Newlines(ITextSource? text)
        {
            if (text is null) return 0;
            int count = 0;
            string s = text.Text;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\n' || (s[i] == '\r' && (i + 1 == s.Length || s[i + 1] != '\n'))) count++;
            }

            return count;
        }
    }

    /// <summary>Colours the AMPLE tokens of each line.</summary>
    private sealed class AmpleColorizer : DocumentColorizingTransformer
    {
        private static readonly Brush CommentBrush = Frozen(0x6A, 0x99, 0x55);
        private static readonly Brush StringBrush = Frozen(0xCE, 0x91, 0x78);
        private static readonly Brush NumberBrush = Frozen(0xB5, 0xCE, 0xA8);
        private static readonly Brush TypeBrush = Frozen(0x4E, 0xC9, 0xB0);
        private static readonly Brush KeywordBrush = Frozen(0x56, 0x9C, 0xD6);
        private static readonly Brush PunctuationBrush = Frozen(0xD4, 0xD4, 0xD4);
        private static readonly Brush ParameterBrush = Frozen(0x9C, 0xDC, 0xFE);
        private static readonly Brush FunctionBrush = Frozen(0xDC, 0xDC, 0xAA);   // VS dark: a function; new in this palette
        private static readonly Brush UserFunctionBrush = Frozen(0xD7, 0xBA, 0x7D);   // a helper of the song: a darker gold of the same family
        private static readonly Brush OperatorBrush = Frozen(0xC5, 0x86, 0xC0);   // VS dark: control flow; the pipe and the ranges

        private readonly CommentStates states;
        private readonly List<AmpleToken> tokens = new();

        private readonly Func<TextLanguage> language;

        public AmpleColorizer(CommentStates states, Func<TextLanguage> language)
        {
            this.states = states;
            this.language = language;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0) return;
            string text = CurrentContext.Document.GetText(line);
            if (language() == TextLanguage.Lyrics) TextLanguages.TokenizeLyricsLine(text, tokens);   // V3: a lyrics file colours its tags only
            else AmpleSyntax.TokenizeLine(text, states.StartsInComment(line.LineNumber), tokens, states.StartDepth(line.LineNumber), out _);
            foreach (AmpleToken token in tokens)
            {
                Brush? brush = token.Kind switch
                {
                    AmpleTokenKind.Comment => CommentBrush,
                    AmpleTokenKind.String => StringBrush,
                    AmpleTokenKind.Number or AmpleTokenKind.Variable => NumberBrush,   // the web editor gives numbers and variables the same colour
                    AmpleTokenKind.Keyword => KeywordBrush,
                    AmpleTokenKind.BlockType => TypeBrush,
                    AmpleTokenKind.Parameter or AmpleTokenKind.Property => ParameterBrush,
                    AmpleTokenKind.Function => FunctionBrush,
                    AmpleTokenKind.UserFunction => UserFunctionBrush,
                    AmpleTokenKind.Operator => OperatorBrush,
                    AmpleTokenKind.Brace or AmpleTokenKind.Arrow => PunctuationBrush,
                    _ => null,
                };
                int start = token.Start;
                int end = Math.Min(token.Start + token.Length, line.Length);
                if (brush is null || end <= start) continue;
                ChangeLinePart(line.Offset + start, line.Offset + end, element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }
    }

    /// <summary>Folds every <c>{ ... }</c> that spans more than one line (braces in strings and comments do not count).</summary>
    private static class BraceFolding
    {
        public static IEnumerable<NewFolding> Create(TextDocument document)
        {
            var result = new List<NewFolding>();
            var open = new Stack<int>();
            var tokens = new List<AmpleToken>();
            bool inComment = false;
            int blobEnd = 0;
            foreach (DocumentLine line in document.Lines)
            {
                if (line.LineNumber <= blobEnd) continue;
                if (!inComment && BlobFold(document, line) is { } blob)
                {
                    result.Add(blob.Fold);
                    blobEnd = blob.LastLine;
                    continue;
                }

                inComment = AmpleSyntax.TokenizeLine(document.GetText(line), inComment, tokens);
                foreach (AmpleToken token in tokens)
                {
                    if (token.Kind != AmpleTokenKind.Brace) continue;
                    int offset = line.Offset + token.Start;
                    if (document.GetCharAt(offset) == '{')
                    {
                        open.Push(offset);
                    }
                    else if (open.Count > 0)
                    {
                        int start = open.Pop();
                        if (document.GetLineByOffset(start).LineNumber != line.LineNumber)
                        {
                            result.Add(new NewFolding(start, offset + 1) { Name = "{...}" });
                        }
                    }
                }
            }

            result.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
            return result;
        }
    }

    /// <summary>Gets the fold of a <c>blob "id" { ... }</c> block that starts on a line (bytes a song carries, closed by default), or null; its lines are not tokenized.</summary>
    /// <param name="document">The text.</param>
    /// <param name="line">The line that may be the header.</param>
    /// <returns>The fold and the number of the closing line.</returns>
    internal static (NewFolding Fold, int LastLine)? BlobFold(TextDocument document, DocumentLine line)
    {
        string head = document.GetText(line.Offset, line.Length).Trim();
        if (!head.StartsWith("blob \"", StringComparison.Ordinal) || !head.EndsWith('{')) return null;
        long characters = 0;
        for (DocumentLine next = line.NextLine; next is not null; next = next.NextLine)
        {
            string text = document.GetText(next.Offset, next.Length).Trim();
            if (text != "}")
            {
                characters += text.Length;
                continue;
            }

            int open = line.Offset + document.GetText(line.Offset, line.Length).LastIndexOf('{');
            long bytes = characters * 3 / 4;
            string size = bytes >= 1024 ? (bytes / 1024) + " KB" : bytes + " bytes";
            int close = next.Offset + document.GetText(next.Offset, next.Length).IndexOf('}');
            return (new NewFolding(open, close + 1) { Name = "{ metadata blob: content hidden, " + size + " }", DefaultClosed = true }, next.LineNumber);
        }

        return null;
    }

    /// <summary>A text range with a diagnostic; it moves with edits until the next <see cref="ShowDiagnostics"/>.</summary>
    private sealed class DiagnosticSegment : TextSegment
    {
        public DiagnosticSegment(Diagnostic diagnostic) => Diagnostic = diagnostic;

        public Diagnostic Diagnostic { get; }
    }

    /// <summary>Draws VS-style squiggles under the diagnostic ranges.</summary>
    private sealed class DiagnosticRenderer : IBackgroundRenderer
    {
        private static readonly Pen ErrorPen = FrozenPen(Frozen(0xF1, 0x4C, 0x4C), 1);
        private static readonly Pen WarningPen = FrozenPen(Frozen(0xCC, 0xA7, 0x00), 1);
        private static readonly Pen InfoPen = FrozenPen(Frozen(0x75, 0x75, 0x75), 1);

        private readonly TextSegmentCollection<DiagnosticSegment> segments;

        public DiagnosticRenderer(TextDocument document) => segments = new TextSegmentCollection<DiagnosticSegment>(document);

        public KnownLayer Layer => KnownLayer.Caret; // above the text and the selection, like VS

        public void Clear() => segments.Clear();

        public void Set(TextDocument document, IReadOnlyList<Diagnostic> diagnostics)
        {
            segments.Clear();
            foreach (Diagnostic d in diagnostics)
            {
                if (document.LineCount == 0) break;
                int lineNumber = Math.Clamp(d.Line, 1, document.LineCount);
                DocumentLine line = document.GetLineByNumber(lineNumber);
                string text = document.GetText(line);
                int start = IndexOfCodePoint(text, d.Col);
                int end = IndexOfCodePoint(text, d.EndCol);
                if (end <= start)
                {
                    // No width: mark the word at the column, or one character, so the squiggle is visible.
                    end = start;
                    while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                    if (end == start && end < text.Length) end++;
                }

                segments.Add(new DiagnosticSegment(d) { StartOffset = line.Offset + start, Length = end - start });
            }
        }

        /// <summary>The tooltip text of the diagnostics under an offset ("Code: Message", one per line), or null.</summary>
        public string? DescribeAt(int offset)
        {
            var found = segments.FindSegmentsContaining(offset);
            if (found.Count == 0) return null;
            var sb = new StringBuilder();
            foreach (DiagnosticSegment segment in found.OrderBy(f => f.Diagnostic.Severity))
            {
                Diagnostic d = segment.Diagnostic;
                if (sb.Length > 0) sb.AppendLine();
                sb.Append(d.Code).Append(": ").Append(d.Message);
                if (!string.IsNullOrEmpty(d.Hint)) sb.AppendLine().Append("    ").Append(d.Hint);
            }

            return sb.ToString();
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (segments.Count == 0 || !textView.VisualLinesValid) return;
            var visualLines = textView.VisualLines;
            if (visualLines.Count == 0) return;
            int viewStart = visualLines[0].FirstDocumentLine.Offset;
            int viewEnd = visualLines[^1].LastDocumentLine.EndOffset;

            foreach (DiagnosticSegment segment in segments.FindOverlappingSegments(viewStart, viewEnd - viewStart))
            {
                Pen pen = segment.Diagnostic.Severity switch
                {
                    Severity.Error => ErrorPen,
                    Severity.Warning => WarningPen,
                    _ => InfoPen,
                };

                bool drewAny = false;
                foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    DrawSquiggle(drawingContext, pen, rect.Left, rect.Right, rect.Bottom - 1);
                    drewAny = true;
                }

                if (!drewAny)
                {
                    // An empty range (an empty line, the end of the text): a short squiggle at its place.
                    TextLocation location = textView.Document.GetLocation(segment.StartOffset);
                    Point p = textView.GetVisualPosition(new TextViewPosition(location), VisualYPosition.LineBottom);
                    p -= textView.ScrollOffset;
                    DrawSquiggle(drawingContext, pen, p.X, p.X + 8, p.Y - 1);
                }
            }
        }

        private static void DrawSquiggle(DrawingContext dc, Pen pen, double left, double right, double y)
        {
            if (right - left < 4) right = left + 4;
            var geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(left, y), false, false);
                bool up = true;
                for (double x = left + 2; x <= right; x += 2)
                {
                    ctx.LineTo(new Point(x, up ? y - 2 : y), true, false);
                    up = !up;
                }
            }

            geometry.Freeze();
            dc.DrawGeometry(null, pen, geometry);
        }

        /// <summary>The UTF-16 index of a 1-based column counted in code points, clamped to the line.</summary>
        private static int IndexOfCodePoint(string text, int col)
        {
            int index = 0;
            for (int cp = 1; cp < col && index < text.Length; cp++)
            {
                index += char.IsSurrogatePair(text, index) ? 2 : 1;
            }

            return Math.Min(index, text.Length);
        }
    }

    /// <summary>Line numbers like VS: grey, the caret's line brighter, right-aligned with a gap before the folding margin.</summary>
    private sealed class VsLineNumberMargin : AbstractMargin
    {
        private static readonly Brush NumberBrush = Frozen(0x85, 0x85, 0x85);
        private static readonly Brush CurrentNumberBrush = Frozen(0xC6, 0xC6, 0xC6);
        private const double LeftPad = 12;
        private const double RightPad = 6;

        private readonly TextArea area;
        private int measuredDigits;

        public VsLineNumberMargin(TextArea area)
        {
            this.area = area;
            area.Caret.PositionChanged += (_, _) => InvalidateVisual();
        }

        protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
        {
            if (oldTextView != null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView != null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
            InvalidateVisual();
        }

        private int Digits => Math.Max(3, (Document?.LineCount ?? 1).ToString(CultureInfo.InvariantCulture).Length);

        protected override Size MeasureOverride(Size availableSize)
        {
            int digits = Digits;
            measuredDigits = digits;
            FormattedText sample = Format(new string('9', digits), NumberBrush);
            return new Size(LeftPad + sample.Width + RightPad, 0);
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            TextView? view = TextView;
            if (view is null || !view.VisualLinesValid) return;
            int caretLine = area.Caret.Line;
            double right = RenderSize.Width - RightPad;
            foreach (VisualLine line in view.VisualLines)
            {
                int number = line.FirstDocumentLine.LineNumber;
                FormattedText text = Format(number.ToString(CultureInfo.InvariantCulture), number == caretLine ? CurrentNumberBrush : NumberBrush);
                double y = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop) - view.VerticalOffset;
                drawingContext.DrawText(text, new Point(right - text.Width, y));
            }
        }

        private FormattedText Format(string text, Brush brush)
        {
            var typeface = new Typeface(
                TextBlock.GetFontFamily(this), TextBlock.GetFontStyle(this), TextBlock.GetFontWeight(this), TextBlock.GetFontStretch(this));
            return new FormattedText(
                text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, TextBlock.GetFontSize(this), brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        private void OnVisualLinesChanged(object? sender, EventArgs e)
        {
            if (Digits != measuredDigits) InvalidateMeasure(); // 999 -> 1000 lines: the margin grows
            InvalidateVisual();
        }
    }
}
