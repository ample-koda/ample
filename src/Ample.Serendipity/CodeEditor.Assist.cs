using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>
/// The language help of the source editor (plan: native source editor): IntelliSense (Ctrl+Space and while typing), help on hover, parameter help in a helper call,
/// go to definition (F12, Ctrl+click), find all references (Shift+F12, with the uses marked), rename (F2), quick actions (Ctrl+.), format (Shift+Alt+F) and a right-click menu.
/// The answers come from <see cref="SongLanguage"/>; anything that may parse runs off the UI thread, and only the newest request is shown.
/// </summary>
public sealed partial class CodeEditor
{
    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly Brush PopupBack = Frozen(0x25, 0x25, 0x26);
    private static readonly Brush PopupLine = Frozen(0x45, 0x45, 0x45);
    private static readonly Brush MutedText = Frozen(0x9D, 0x9D, 0x9D);
    private readonly ReferenceMarks referenceMarks = new();
    private CompletionWindow? completion;
    private Popup? assistPopup;
    private Popup? signaturePopup;
    private long completionVersion;
    private long hoverVersion;

    /// <summary>Gets or sets the shown keys of a command for the menu (the window sets it to the person's own keys).</summary>
    public static Func<string, string> KeysText { get; set; } = id => KeyMap.KeysOf(null, id);

    /// <summary>Gets or sets the language help; null for a file without one (a text file), which then has no IntelliSense.</summary>
    public SongLanguage? Assist { get; set; }

    /// <summary>Raised when the help changes the whole text (rename, quick action, format): the document applies it as one change that can be undone.</summary>
    public event Action<string, string>? TextReplaced;

    /// <summary>Raised when a definition is in another file of the project (an imported component).</summary>
    public event Action<CodeTarget>? OpenElsewhere;

    /// <summary>Raised when the person ignores a warning or a note for this session (the song is not changed).</summary>
    public event Action<Diagnostic>? IgnoreRequested;

    /// <summary>Raised when the person asks to show the problems that were ignored for this session again.</summary>
    public event Action? ShowIgnoredRequested;

    /// <summary>Raised when the person asks what <c>ample check</c> would print for this text.</summary>
    public event Action? CheckOutputRequested;

    /// <summary>The person asks Koda about the text that is selected (or the line the caret is on).</summary>
    public event Action? AskKodaRequested;

    /// <summary>Gets or sets what the document offers for a line (1 first) among the quick actions: making the computed notes of a clip editable.</summary>
    public Func<int, IReadOnlyList<(string Title, Action Run)>>? ClipNoteActions { get; set; }

    /// <summary>Raised when the person asks for the piano roll of the block at a line (1 first).</summary>
    public event Action<int>? OpenRollRequested;

    /// <summary>Gets or sets the menu item that opens the notes of the block at a line (1 first): Open in Piano Roll, Open in Patterns View for drums, or null (none).</summary>
    public Func<int, string?>? NotesEditorAt { get; set; }

    /// <summary>Gets or sets how many problems are ignored for this session (the menu shows "Show ignored (n)").</summary>
    public int IgnoredCount { get; set; }

    private IReadOnlyList<Diagnostic> shownDiagnostics = [];

    // the warnings and notes of some lines (an error is never suppressed or hidden)
    private List<Diagnostic> QuietProblems(int first, int last) =>
        [.. shownDiagnostics.Where(d => d.Severity != Severity.Error && d.Line >= first && d.Line <= last)];

    private void SuppressHere(int line, IReadOnlyList<Diagnostic> problems)
    {
        List<string> codes = [.. problems.Select(d => d.Code).Distinct(StringComparer.Ordinal)];
        if (SourceDiagnostics.SuppressHere(editor.Text, line, codes) is not { } written) return;
        TextReplaced?.Invoke(written, "Written as a comment: " + string.Join(", ", codes) + " is ignored here (Undo takes it back).");
    }

    /// <summary>Raised with a line for the status bar.</summary>
    public event Action<string>? AssistStatus;

    /// <summary>
    /// Gets or sets the question asked before a checked migration is written (the text before, the text after): it gives the text to write, or null to keep
    /// the song as it is. The song document asks it with the dialog of the sound changes (<see cref="MigrationSoundWindow"/>); null writes at once.
    /// </summary>
    public Func<string, string, Task<string?>>? ConfirmMigration { get; set; }

    /// <summary>Gets whether the completion list is open (for a test).</summary>
    public bool CompletionOpen => completion is not null;

    /// <summary>Runs a command of the editor (from the key map); false when the command is not one of the editor's.</summary>
    /// <param name="id">The command id.</param>
    /// <returns>True when it was the editor's.</returns>
    public bool RunCommand(string id)
    {
        switch (id)
        {
            case "complete": OpenCompletion(explicitly: true); return true;
            case "go-definition": GoToDefinition(); return true;
            case "find-references": FindReferences(); return true;
            case "rename": StartRename(); return true;
            case "quick-actions" or "quick-actions-alt": ShowActions(); return true;
            case "format": FormatDocument(); return true;
            case "show-on-board": FollowLink(editor.CaretOffset); return true;
            case "roll-at-caret": OpenRollRequested?.Invoke(Caret().Line); return true;
            case "suppress-here" or "ignore-session":
                {
                    (int line, _) = Caret();
                    List<Diagnostic> quiet = QuietProblems(line, line);
                    if (quiet.Count == 0) { AssistStatus?.Invoke("No warning or note on this line."); return true; }
                    if (id == "suppress-here") SuppressHere(line, quiet);
                    else foreach (Diagnostic d in quiet) IgnoreRequested?.Invoke(d);
                    return true;
                }

            case "show-ignored": ShowIgnoredRequested?.Invoke(); return true;
            case "check-output": CheckOutputRequested?.Invoke(); return true;
            default: return false;
        }
    }

    private void InstallAssist()
    {
        TextArea area = editor.TextArea;
        System.Windows.Automation.AutomationProperties.SetName(area, "Source editor");   // for a screen reader and the UI tests
        area.TextEntered += OnTextEntered;
        area.TextView.BackgroundRenderers.Add(referenceMarks);
        editor.Document.Changed += (_, _) =>
        {
            if (referenceMarks.Marks.Count == 0) return;
            referenceMarks.Marks = [];   // the marks were about the text before
            area.TextView.InvalidateLayer(KnownLayer.Background);
        };
        area.Caret.PositionChanged += (_, _) => CloseSignatureIfMoved();
        area.PreviewMouseRightButtonDown += (_, e) =>
        {
            // as in Visual Studio: a right click moves the caret to the word, unless it is inside the selection
            if (OffsetAt(e.GetPosition(area.TextView)) is not { } offset) return;
            if (editor.SelectionLength > 0 && offset >= editor.SelectionStart && offset <= editor.SelectionStart + editor.SelectionLength) return;
            editor.CaretOffset = offset;
            editor.Select(offset, 0);
        };
        area.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || Assist is null || OffsetAt(e.GetPosition(area.TextView)) is not { } offset) return;
            int clickedLine = editor.Document.GetLineByOffset(offset).LineNumber;
            string clickedText = editor.Document.GetText(editor.Document.GetLineByOffset(offset));
            if (NoteLineEditRequested is not null && (IsNoteLine(clickedText) || IsFadeLine(clickedText)))
            {
                NoteLineEditRequested(clickedLine);   // plan I3: Ctrl+click on a melody or chords line opens the melody editor
                e.Handled = true;
                return;
            }

            editor.CaretOffset = offset;   // Ctrl+click follows the name: a block shows on the board, a helper or a component goes to its declaration
            FollowLink(offset);
            e.Handled = true;
        };
        area.TextView.BackgroundRenderers.Add(linkUnderlines);
        area.PreviewKeyDown += (_, e) => { if (e.Key is Key.LeftCtrl or Key.RightCtrl) ShowLinks(); };
        area.PreviewKeyUp += (_, e) => { if (e.Key is Key.LeftCtrl or Key.RightCtrl) HideLinks(); };
        area.LostKeyboardFocus += (_, _) => HideLinks();
        area.TextView.MouseMove += (_, e) =>
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && !linksShown) ShowLinks();
            else if (!ctrl && linksShown) HideLinks();
            UpdateLinkHover(ctrl ? OffsetAt(e.GetPosition(area.TextView)) : null);
        };
        area.TextView.MouseLeave += (_, _) => UpdateLinkHover(null);
        ContextMenu menu = new() { FontFamily = UiFont, FontSize = 12 };   // the menu in the font of the Studio, not of the code
        editor.ContextMenu = menu;
        editor.ContextMenuOpening += (_, e) =>
        {
            // the editor opens the menu itself: WPF's own opening puts it at the mouse, over the line (VM check of #2184)
            e.Handled = true;
            Point? click = e.CursorLeft >= 0 && e.OriginalSource is UIElement from
                ? from.TranslatePoint(new Point(e.CursorLeft, e.CursorTop), editor.TextArea.TextView)
                : null;
            OpenContextMenu(menu, click);
        };
    }

    /// <summary>Opens the right-click menu for a click in the text view (or for the caret when <paramref name="click"/> is null).</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="click">The click in the text view, or null from the keyboard.</param>
    internal void OpenContextMenu(ContextMenu menu, Point? click)
    {
        TextView view = editor.TextArea.TextView;
        if (click is { } at && view.GetPosition(at + view.ScrollOffset) is { } pos
            && !editor.TextArea.Selection.Contains(editor.Document.GetOffset(pos.Location)))
        {
            editor.TextArea.Caret.Position = pos;   // a right click outside the selection moves the caret there, so the menu is about that line
        }

        int line = editor.TextArea.Caret.Line;
        if (view.GetVisualLine(line) is null) editor.ScrollToLine(line);
        menu.IsOpen = false;
        FillContextMenu(menu);
        ThingMenu.Arrange(menu, "source-editor");
        PlaceContextMenu(menu, line, click);
        menu.IsOpen = true;
    }

    /// <summary>
    /// Puts the right-click menu where <see cref="TipPlacement"/> puts every popup of the editor: under the line, else above it, else the side
    /// with more room, capped and scrolling. The room is the work area of the screen the line is on; all in the text view's DIPs.
    /// </summary>
    /// <param name="menu">The menu, filled.</param>
    /// <param name="line">The line (1-based).</param>
    /// <param name="click">Where the click was in the text view, or null for the caret.</param>
    /// <returns>The rect the menu takes, in the text view's coordinates, or null when the line is not shown.</returns>
    internal Rect? PlaceContextMenu(ContextMenu menu, int line, Point? click)
    {
        TextView view = editor.TextArea.TextView;
        menu.ClearValue(FrameworkElement.MaxHeightProperty);
        menu.PlacementTarget = view;
        menu.Placement = PlacementMode.MousePoint;
        view.EnsureVisualLines();
        if (line < 1 || line > editor.Document.LineCount || PresentationSource.FromVisual(view) is null || view.GetVisualLine(line) is not { } visual) return null;
        double top = visual.VisualTop - view.ScrollOffset.Y;
        Rect avoid = new(0, top, view.ActualWidth, visual.Height);
        double x = click?.X ?? editor.TextArea.Caret.CalculateCaretRectangle().Left - view.ScrollOffset.X;
        Rect room = WorkAreaInView(view, new Point(Math.Clamp(x, 0, view.ActualWidth), top + (visual.Height / 2)));
        menu.ApplyTemplate();
        menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        (double left, double y, double height) = MenuPlace(avoid, menu.DesiredSize, room, x);
        if (height < menu.DesiredSize.Height) menu.MaxHeight = height;
        menu.Placement = PlacementMode.Relative;
        menu.HorizontalOffset = left;
        menu.VerticalOffset = y;
        return new Rect(left, y, menu.DesiredSize.Width, height);
    }

    // the work area of the screen a point of the view is on, in the view's coordinates (the screen's own, also when the window is taller than it)
    internal static Rect WorkAreaInView(Visual view, Point at)
    {
        Point device = view.PointToScreen(at);
        IntPtr monitor = MonitorFromPoint(new NativePoint { X = (int)device.X, Y = (int)device.Y }, 2);   // MONITOR_DEFAULTTONEAREST
        NativeMonitorInfo info = new() { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            Rect dip = SystemParameters.WorkArea;
            Matrix toDevice = PresentationSource.FromVisual(view)!.CompositionTarget.TransformToDevice;
            info.Work = new NativeRect
            {
                Left = (int)(dip.Left * toDevice.M11),
                Top = (int)(dip.Top * toDevice.M22),
                Right = (int)(dip.Right * toDevice.M11),
                Bottom = (int)(dip.Bottom * toDevice.M22),
            };
        }

        return new Rect(view.PointFromScreen(new Point(info.Work.Left, info.Work.Top)), view.PointFromScreen(new Point(info.Work.Right, info.Work.Bottom)));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeMonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref NativeMonitorInfo info);

    /// <summary>
    /// Where the menu goes for a line: the rule of every popup (<see cref="TipPlacement"/>, through <see cref="TipCallers.Menu"/>): under the line when it
    /// fits, else above it, else on the side with more room, capped to that room less the 8 px edge (the menu scrolls). The left edge is at the click.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="size">The size the menu wants.</param>
    /// <param name="area">The work area, in the same coordinates.</param>
    /// <param name="x">The clicked place.</param>
    /// <returns>The left, the top and the height.</returns>
    internal static (double Left, double Top, double Height) MenuPlace(Rect line, Size size, Rect area, double x)
    {
        TipPlace place = TipCallers.Menu(size.Width, size.Height, line.Top, line.Bottom, new TipBox(x, line.Top, x + 1, line.Bottom),
            new TipBox(area.Left, area.Top, area.Right, area.Bottom));
        return (place.Left, place.Top, place.MaxHeight ?? size.Height);
    }

    private int? OffsetAt(Point point)
    {
        TextView view = editor.TextArea.TextView;
        TextViewPosition? pos = view.GetPosition(point + view.ScrollOffset);
        return pos is null ? null : editor.Document.GetOffset(pos.Value.Location);
    }

    internal void FillContextMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        bool language = Assist is not null;
        MenuItem Item(string header, string id, Action run, bool enabled = true)
        {
            MenuItem item = new() { Header = header, InputGestureText = KeysText(id), IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
            return item;
        }

        // the quick actions of the caret's line first, as in Alt+Enter (fixes, line actions, the views of a notes line)
        List<QuickItem> quick = QuickActionItems(out _);
        if (quick.Count > 0)
        {
            // the section header carries the keys; the item further down is left out, so quick actions are in the menu once
            menu.Items.Add(new MenuItem { Header = "Quick actions", InputGestureText = KeysText("quick-actions"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
            AddQuickItems(menu, quick);

            menu.Items.Add(new Separator());
            Edit("Cut", "Ctrl+X", ApplicationCommands.Cut);
            Edit("Copy", "Ctrl+C", ApplicationCommands.Copy);
            Edit("Paste", "Ctrl+V", ApplicationCommands.Paste);
            menu.Items.Add(new Separator());
        }

        Item("Go to Definition", "go-definition", GoToDefinition, language);
        Item("Find All References", "find-references", FindReferences, language);
        Item("Show Block on the Board", "show-on-board", () => FollowLink(editor.CaretOffset), language);
        if ((NotesEditorAt is null ? "Open in Piano Roll" : NotesEditorAt(Caret().Line)) is { } notesEditor)
        {
            Item(notesEditor, "roll-at-caret", () => OpenRollRequested?.Invoke(Caret().Line), language);
        }

        Item("Rename…", "rename", StartRename, language && !IsReadOnly);
        if (quick.Count == 0) Item("Quick Actions…", "quick-actions", ShowActions, language && !IsReadOnly);
        Item("Show Suggestions", "complete", () => OpenCompletion(explicitly: true), language && !IsReadOnly);
        menu.Items.Add(new Separator());
        Item("Format Document", "format", FormatDocument, language && !IsReadOnly);
        (int caretLine, _) = Caret();
        List<Diagnostic> quiet = QuietProblems(caretLine, caretLine);
        string codes = string.Join(", ", quiet.Select(d => d.Code).Distinct(StringComparer.Ordinal));
        Item(quiet.Count > 0 ? "Suppress " + codes + " here" : "Suppress here", "suppress-here", () => SuppressHere(caretLine, quiet), quiet.Count > 0 && !IsReadOnly);
        Item(quiet.Count > 0 ? "Ignore " + codes + " this session" : "Ignore this session", "ignore-session", () => { foreach (Diagnostic d in quiet) IgnoreRequested?.Invoke(d); }, quiet.Count > 0);
        Item(IgnoredCount > 0 ? $"Show ignored ({IgnoredCount})" : "Show ignored", "show-ignored", () => ShowIgnoredRequested?.Invoke(), IgnoredCount > 0);
        Item("What ample check would print…", "check-output", () => CheckOutputRequested?.Invoke(), language);
        Item("Find and Replace", "find-replace", () => ShowReplace(editor.SelectedText), !IsReadOnly);
        Item("Insert File…", "insert-file", InsertFile, CanInsertFile);   // G4: a project path at the cursor
        Item(BreakpointHeader(caretLine), "debug-breakpoint", () => ToggleBreakpoint(caretLine), CanHoldBreakpoints);   // CodeEditor.Breakpoints.cs
        Item("Breakpoint Condition…", "debug-breakpoint-condition", () => EditCondition(caretLine), CanHoldBreakpoints);
        MenuItem askKoda = new() { Header = "Ask Koda about this" };
        askKoda.Click += (_, _) => AskKodaRequested?.Invoke();
        menu.Items.Add(askKoda);
        menu.Items.Add(new Separator());
        if (quick.Count == 0)
        {
            Edit("Cut", "Ctrl+X", ApplicationCommands.Cut);
            Edit("Copy", "Ctrl+C", ApplicationCommands.Copy);
            Edit("Paste", "Ctrl+V", ApplicationCommands.Paste);
        }

        Edit("Select All", "Ctrl+A", ApplicationCommands.SelectAll);
        MenuItem Edit(string header, string keys, RoutedUICommand command)
        {
            MenuItem item = new() { Header = header, InputGestureText = keys, Command = command, CommandTarget = editor.TextArea };
            menu.Items.Add(item);
            return item;
        }
    }

    // ---- IntelliSense ----

    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (Assist is null || IsReadOnly || e.Text.Length != 1) return;
        char typed = e.Text[0];
        if (typed is '(' or ',') { ShowSignature(); return; }
        if (typed == ')') { CloseSignature(); return; }
        if (completion is not null) return;   // the open list filters itself
        int caret = editor.CaretOffset;
        char before = caret >= 2 ? editor.Document.GetCharAt(caret - 2) : ' ';
        // a new word, or the part after a dot (a block's output), opens the list
        bool startsWord = (char.IsLetter(typed) || typed == '_') && !(char.IsLetterOrDigit(before) || before is '_' or '-' or '.');
        if (startsWord || typed == '.') OpenCompletion(explicitly: false);
    }

    private async void OpenCompletion(bool explicitly)
    {
        if (Assist is not { } language || IsReadOnly) return;
        string text = editor.Text;
        TextLocation at = editor.Document.GetLocation(editor.CaretOffset);
        long mine = ++completionVersion;
        (IReadOnlyList<CodeCompletion> items, int wordStart) found;
        try
        {
            found = await Task.Run(() => language.Complete(text, at.Line, at.Column));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            if (explicitly) AssistStatus?.Invoke("No suggestions: " + ex.Message);
            return;
        }

        if (mine != completionVersion || completion is not null) return;
        DocumentLine line = editor.Document.GetLineByNumber(Math.Min(at.Line, editor.Document.LineCount));
        int startOffset = line.Offset + Math.Clamp(found.wordStart - 1, 0, line.Length);
        if (editor.Document.GetLineByOffset(editor.CaretOffset).LineNumber != at.Line || editor.CaretOffset < startOffset) return;   // the caret left the place meanwhile
        List<ICompletionData> first = [];
        if (explicitly) AddFirstLines(startOffset, first);
        if (found.items.Count == 0 && first.Count == 0)
        {
            if (explicitly) AssistStatus?.Invoke("No suggestions here.");
            return;
        }

        CompletionWindow window = new(editor.TextArea)
        {
            StartOffset = startOffset,
            EndOffset = editor.CaretOffset,
            CloseWhenCaretAtBeginning = !explicitly,
            Background = PopupBack,
            BorderBrush = PopupLine,
            BorderThickness = new Thickness(1),
            MinWidth = 280,
        };
        System.Windows.Automation.AutomationProperties.SetName(window, "Suggestions");
        ListBox box = window.CompletionList.ListBox;
        box.Background = PopupBack;
        box.Foreground = TextBrush;
        box.BorderThickness = new Thickness(0);
        System.Windows.Automation.AutomationProperties.SetName(box, "Suggestions list");
        foreach (ICompletionData top in first) window.CompletionList.CompletionData.Add(top);
        foreach (CodeCompletion item in found.items) window.CompletionList.CompletionData.Add(new CompletionData(item));
        completion = window;
        window.Closed += (_, _) => { if (ReferenceEquals(completion, window)) completion = null; };
        window.Show();
        string typedSoFar = editor.Document.GetText(startOffset, editor.CaretOffset - startOffset);
        if (typedSoFar.Length > 0) window.CompletionList.SelectItem(typedSoFar);
        if (!explicitly && box.Items.Count == 0) window.Close();
    }

    /// <summary>Gives lines that stand at the top of the list of Ctrl+Space. Does nothing where no part of the editor has one.</summary>
    partial void AddFirstLines(int startOffset, List<ICompletionData> lines);

    /// <summary>One line of the completion list: the label, a muted kind on the right, and the detail as its tooltip.</summary>
    private sealed class CompletionData(CodeCompletion item) : ICompletionData
    {
        public ImageSource? Image => null;

        public string Text => item.Label;

        public object Content
        {
            get
            {
                DockPanel row = new() { LastChildFill = true };
                TextBlock kind = new() { Text = KindName(item.Kind), Foreground = MutedText, Margin = new Thickness(16, 0, 0, 0), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(kind, Dock.Right);
                row.Children.Add(kind);
                row.Children.Add(new TextBlock { Text = item.Label, Foreground = TextBrush });
                return row;
            }
        }

        public object Description => item.Detail;

        public double Priority => item.Kind is "parameter" or "block" ? 1 : 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            string newline = TextUtilities.GetNewLineFromDocument(textArea.Document, textArea.Document.GetLineByOffset(completionSegment.Offset).LineNumber);
            textArea.Document.Replace(completionSegment, item.Insert.Replace("\n", newline, StringComparison.Ordinal));
        }

        private static string KindName(string kind) => kind switch
        {
            "block-type" => "block type",
            "block" => "block",
            "parameter" => "parameter",
            "output" => "output",
            "input" => "input",
            "lane" => "lane",
            "keyword" => "keyword",
            "class" => "component",
            _ => kind,
        };
    }

    // ---- parameter help of a helper call ----

    private int signatureLine;
    private readonly VersionGate signatures = new();

    /// <summary>Gets the parameter help that is open, or null (for tests).</summary>
    internal Popup? SignatureShown => signaturePopup;

    /// <summary>Gets or sets a step after the call is read and before it is shown (a test moves the caret there).</summary>
    internal Action? AfterSignatureRead { get; set; }

    private void ShowSignature() => _ = ShowSignatureAsync();

    // the call is read from a parse of the whole song: on the thread pool, so "(" or "," in a big song does not stall typing
    internal async Task ShowSignatureAsync()
    {
        if (Assist is not { } language) return;
        string source = editor.Text;
        int from = editor.CaretOffset;
        TextLocation at = editor.Document.GetLocation(from);
        long mine = signatures.Next();
        (string Label, IReadOnlyList<string> Parameters, int Active, string Documentation)? found;
        try
        {
            found = await Task.Run(() => language.Signature(source, at.Line, at.Column));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            found = null;
        }

        AfterSignatureRead?.Invoke();
        int caret = editor.CaretOffset;
        bool stale = !signatures.Owns(mine) || caret < from || editor.Document.GetLocation(caret).Line != at.Line;
        if (stale) return;   // a newer "(", a ")" or Escape, or the caret left the call meanwhile
        if (found is not { } call)
        {
            HideSignature();
            return;
        }

        TextBlock text = new() { Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 };
        string label = call.Label;
        string? active = call.Active >= 0 && call.Active < call.Parameters.Count ? call.Parameters[call.Active] : null;
        int bold = active is null ? -1 : label.IndexOf(active, StringComparison.Ordinal);
        if (bold < 0) text.Inlines.Add(label);
        else
        {
            text.Inlines.Add(label[..bold]);
            text.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run(active)));
            text.Inlines.Add(label[(bold + active!.Length)..]);
        }

        if (call.Documentation.Length > 0) text.Inlines.Add(new System.Windows.Documents.Run("\n" + SongLanguage.Plain(call.Documentation)) { Foreground = MutedText });
        HideSignature();
        signatureLine = at.Line;
        signaturePopup = PopupAtCaret(text, "Parameter help");
    }

    private void CloseSignatureIfMoved()
    {
        if (signaturePopup is null) return;
        if (editor.Document.GetLocation(editor.CaretOffset).Line != signatureLine) CloseSignature();
    }

    private void CloseSignature()
    {
        signatures.Next();   // a help still being read is not shown after this
        HideSignature();
    }

    private void HideSignature()
    {
        if (signaturePopup is null) return;
        signaturePopup.IsOpen = false;
        signaturePopup = null;
    }

    // ---- go to definition, references, rename, actions, format ----

    private (int Line, int Col) Caret()
    {
        TextLocation at = editor.Document.GetLocation(editor.CaretOffset);
        return (at.Line, at.Column);
    }

    private void GoToDefinition()
    {
        if (Assist is not { } language) return;
        (int line, int col) = Caret();
        if (language.Definition(editor.Text, line, col) is not { } target)
        {
            AssistStatus?.Invoke("No definition found for the word at the caret.");
            return;
        }

        if (target.File is not null) OpenElsewhere?.Invoke(target);
        else SelectTarget(target);
    }

    /// <summary>Selects a place of this text and brings it into view.</summary>
    /// <param name="target">The place.</param>
    public void SelectTarget(CodeTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Line < 1 || target.Line > editor.Document.LineCount) return;
        DocumentLine line = editor.Document.GetLineByNumber(target.Line);
        int start = line.Offset + Math.Clamp(target.Col - 1, 0, line.Length);
        int end = line.Offset + Math.Clamp(target.EndCol - 1, start - line.Offset, line.Length);
        editor.Select(start, end - start);
        editor.CaretOffset = start;
        editor.ScrollTo(target.Line, target.Col);
        editor.TextArea.Focus();
    }

    private void FindReferences()
    {
        if (Assist is not { } language) return;
        (int line, int col) = Caret();
        IReadOnlyList<CodeTarget> found = language.References(editor.Text, line, col);
        if (found.Count == 0)
        {
            AssistStatus?.Invoke("No references: the caret is not on a block or helper name.");
            return;
        }

        referenceMarks.Marks = [.. found.Select(t => Segment(t))];
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        string name = editor.Document.GetText(referenceMarks.Marks[0].Offset, referenceMarks.Marks[0].Length);
        ListBox list = new() { Background = PopupBack, Foreground = TextBrush, BorderThickness = new Thickness(0), MaxHeight = 320, MinWidth = 360 };
        System.Windows.Automation.AutomationProperties.SetName(list, "References");
        foreach (CodeTarget target in found)
        {
            string lineText = editor.Document.GetText(editor.Document.GetLineByNumber(target.Line)).Trim();
            list.Items.Add(new ListBoxItem { Content = $"{target.Line}: {lineText}", Tag = target, Foreground = TextBrush });
        }

        StackPanel content = new();
        content.Children.Add(new TextBlock
        {
            Text = found.Count == 1 ? $"1 reference to {name}" : $"{found.Count} references to {name}",
            Foreground = MutedText,
            Margin = new Thickness(4, 2, 4, 4),
        });
        content.Children.Add(list);
        void Jump()
        {
            if (list.SelectedItem is ListBoxItem { Tag: CodeTarget target })
            {
                ClosePopup();
                SelectTarget(target);
            }
        }

        list.MouseDoubleClick += (_, _) => Jump();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Jump(); e.Handled = true; }
            else if (e.Key == Key.Escape) { ClosePopup(); editor.TextArea.Focus(); e.Handled = true; }
        };
        ClosePopup();
        assistPopup = PopupAtCaret(content, "References popup", staysOpen: false);
        list.SelectedIndex = 0;
        list.Focus();
        AssistStatus?.Invoke($"{found.Count} reference(s) to {name}: Enter or a double click goes there, Esc closes.");
    }

    private ISegment Segment(CodeTarget target)
    {
        DocumentLine line = editor.Document.GetLineByNumber(Math.Clamp(target.Line, 1, editor.Document.LineCount));
        int start = line.Offset + Math.Clamp(target.Col - 1, 0, line.Length);
        int end = line.Offset + Math.Clamp(target.EndCol - 1, start - line.Offset, line.Length);
        return new TextSegment { StartOffset = start, EndOffset = end };
    }

    private void StartRename()
    {
        if (Assist is not { } language || IsReadOnly) return;
        (int line, int col) = Caret();
        if (language.RenameTarget(editor.Text, line, col) is not { } target)
        {
            AssistStatus?.Invoke("Nothing to rename: the caret is not on a block or helper name.");
            return;
        }

        TextBox box = new() { Text = target.Name, MinWidth = 220, Margin = new Thickness(4) };
        System.Windows.Automation.AutomationProperties.SetName(box, "New name");
        TextBlock hint = new() { Text = "Enter renames every use, Esc cancels", Foreground = MutedText, Margin = new Thickness(4, 0, 4, 4), FontSize = 11 };
        StackPanel content = new();
        content.Children.Add(box);
        content.Children.Add(hint);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { ClosePopup(); editor.TextArea.Focus(); e.Handled = true; return; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            string newName = box.Text.Trim();
            if (newName == target.Name) { ClosePopup(); editor.TextArea.Focus(); return; }
            (string? renamed, string? error) = language.Rename(editor.Text, line, col, newName);
            if (renamed is null)
            {
                hint.Text = error ?? "The name cannot be used.";
                hint.Foreground = Frozen(0xF4, 0x87, 0x71);
                return;
            }

            ClosePopup();
            TextReplaced?.Invoke(renamed, $"Renamed {target.Name} to {newName}.");
            editor.TextArea.Focus();
        };
        ClosePopup();
        assistPopup = PopupAtCaret(content, "Rename popup", staysOpen: false);
        box.Focus();
        box.SelectAll();
    }

    /// <summary>
    /// The quick actions of the caret's line (or the selected lines): the fixes and refactors of the language help, the line actions (<see cref="LineActions"/>:
    /// expand or collapse notes, split a line) and the views of a notes line (fold, note hints). Alt+Enter, Ctrl+. and the top of the right-click menu show this list.
    /// </summary>
    /// <param name="quiet">Receives the warnings and notes of those lines (they can be suppressed or ignored).</param>
    /// <returns>The items in order.</returns>
    internal List<QuickItem> QuickActionItems(out List<Diagnostic> quiet)
    {
        quiet = [];
        List<QuickItem> items = [];
        if (Assist is not { } language || IsReadOnly) return items;
        (int line, _) = Caret();
        int first = line, last = line;
        if (editor.SelectionLength > 0)
        {
            first = editor.Document.GetLocation(editor.SelectionStart).Line;
            last = editor.Document.GetLocation(editor.SelectionStart + editor.SelectionLength).Line;
        }

        TextLocation caretAt = editor.Document.GetLocation(editor.CaretOffset);
        foreach (CodeAction action in language.Actions(editor.Text, first, last, editor.SelectionLength == 0 ? caretAt.Column : 0))
        {
            items.Add(new QuickItem(action.Title, () => RunAction(action), action.Preferred, action.AutoFix));
        }

        foreach ((string title, Action run) in NoteViewActions(line)) items.Add(new QuickItem(title, run, false, false));
        foreach ((string title, Action run) in ClipNoteActions?.Invoke(line) ?? []) items.Add(new QuickItem(title, run, false, false));
        quiet = QuietProblems(first, last);
        return items;
    }

    /// <summary>
    /// Puts quick actions into a menu in their order. One autofix is an item of its own, as before; more than one go into a submenu
    /// "Auto fixes available (N)" at the place of the first one, so each still runs its own edit. Suggestions and the other actions stay items.
    /// </summary>
    /// <param name="menu">The menu (the Alt+Enter list or the right-click menu).</param>
    /// <param name="items">The actions.</param>
    internal static void AddQuickItems(ItemsControl menu, IReadOnlyList<QuickItem> items)
    {
        int autos = QuickItem.AutoFixCount(items);
        MenuItem? group = null;
        foreach (QuickItem quick in items)
        {
            MenuItem item = new() { Header = quick.Title, FontWeight = quick.Preferred ? FontWeights.SemiBold : FontWeights.Normal };
            System.Windows.Automation.AutomationProperties.SetName(item, quick.Title);
            Action run = quick.Run;
            item.Click += (_, _) => run();
            if (quick.AutoFix && autos > 1)
            {
                if (group is null)
                {
                    group = new MenuItem { Header = QuickItem.GroupTitle(autos) };
                    System.Windows.Automation.AutomationProperties.SetName(group, QuickItem.GroupTitle(autos));
                    menu.Items.Add(group);
                }

                group.Items.Add(item);
            }
            else
            {
                menu.Items.Add(item);
            }
        }
    }

    private void RunAction(CodeAction action)
    {
        if (!MayRun(action.Items, action.Question, editor.TextArea.Caret.Line, action.Id == "synth.sections")) return;
        if (action.Check is { } check)
        {
            RunChecked(action.Title, check);
            return;
        }

        TextReplaced?.Invoke(action.NewText, action.Title + ".");
    }

    // a migration is checked when it is chosen (the parse of the migrated song is left out while typing): off the UI thread, then made only when the check
    // passed and the text is still the one it was checked for
    private async void RunChecked(string title, Func<(Fix? Fix, string? Reason)> check)
    {
        string before = editor.Text;
        AssistStatus?.Invoke("Checking the migration\u2026");
        (Fix? Fix, string? Reason) found;
        try
        {
            found = await Task.Run(check);
        }
        catch (InvalidOperationException e)
        {
            found = (null, e.Message);
        }

        if (!string.Equals(editor.Text, before, StringComparison.Ordinal))
        {
            AssistStatus?.Invoke("The text changed during the check: nothing was migrated.");
            return;
        }

        if (found.Fix is not { } fix || SongLanguage.ApplyFix(before, fix) is not { } fixedText)
        {
            AssistStatus?.Invoke(found.Reason ?? "No migration for this text.");
            return;
        }

        if (ConfirmMigration is { } confirm)
        {
            string? chosen = await confirm(before, fixedText);
            if (chosen is null)
            {
                AssistStatus?.Invoke("Not migrated.");
                return;
            }

            if (!string.Equals(editor.Text, before, StringComparison.Ordinal))
            {
                AssistStatus?.Invoke("The text changed: nothing was migrated.");
                return;
            }

            fixedText = chosen;
        }

        TextReplaced?.Invoke(fixedText, title + ".");
    }

    private void ShowActions()
    {
        if (Assist is null || IsReadOnly) return;
        List<QuickItem> actions = QuickActionItems(out List<Diagnostic> quiet);
        if (actions.Count == 0 && quiet.Count == 0)
        {
            AssistStatus?.Invoke("No quick actions");
            return;
        }

        // under the caret's line, else above it (WPF flips Bottom to above when there is no room): the list never covers the line it is about
        Rect caret = editor.TextArea.Caret.CalculateCaretRectangle();
        Vector scroll = editor.TextArea.TextView.ScrollOffset;
        ContextMenu menu = new()
        {
            PlacementTarget = editor.TextArea.TextView,
            Placement = PlacementMode.Bottom,
            PlacementRectangle = new Rect(caret.Left - scroll.X, caret.Top - scroll.Y, Math.Max(1, caret.Width), caret.Height),
            FontFamily = UiFont,
            FontSize = 12,
        };
        System.Windows.Automation.AutomationProperties.SetName(menu, "Quick actions");
        AddQuickItems(menu, actions);

        // a warning or a note can be suppressed in the song (a comment) or only hidden for this session, as in the web source editor
        if (quiet.Count > 0 && actions.Count > 0) menu.Items.Add(new Separator());
        foreach (IGrouping<int, Diagnostic> onLine in quiet.GroupBy(d => d.Line))
        {
            List<Diagnostic> here = [.. onLine];
            string codes = string.Join(", ", here.Select(d => d.Code).Distinct(StringComparer.Ordinal));
            MenuItem suppress = new() { Header = "Suppress " + codes + " here (# ample-ignore)" };
            suppress.Click += (_, _) => SuppressHere(onLine.Key, here);
            menu.Items.Add(suppress);
            MenuItem ignore = new() { Header = "Ignore " + codes + " this session" };
            ignore.Click += (_, _) => { foreach (Diagnostic d in here) IgnoreRequested?.Invoke(d); };
            menu.Items.Add(ignore);
        }

        quickMenu = menu;
        FocusFirstWhenOpen(menu);
        ThingMenu.Open(menu, "plain");
    }

    /// <summary>
    /// Puts the keyboard on the first item of a list opened by a key (Alt+Enter, Ctrl+., a button of the problem popup), so the arrows walk it from the top and
    /// the right arrow opens the submenu of the autofixes; WPF opens such a menu with no item focused.
    /// </summary>
    /// <param name="menu">The list, before it opens.</param>
    internal static void FocusFirstWhenOpen(ContextMenu menu)
    {
        menu.Opened += (_, _) =>
        {
            if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled) is { } first)
            {
                menu.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => first.Focus());
            }
        };
    }

    /// <summary>Gets the quick-action list that was opened last (for a test and the pictures).</summary>
    internal ContextMenu? quickMenu;

    private void FormatDocument()
    {
        if (Assist is not { } language || IsReadOnly) return;
        string text = editor.Text;
        string formatted;
        try
        {
            formatted = language.Format(text);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            AssistStatus?.Invoke("The document could not be formatted: " + ex.Message);
            return;
        }

        if (string.Equals(formatted, text, StringComparison.Ordinal)) AssistStatus?.Invoke("The document is already formatted.");
        else TextReplaced?.Invoke(formatted, "Formatted the document.");
    }

    // a small popup under the caret, in the colours of the editor
    private Popup PopupAtCaret(UIElement content, string name, bool staysOpen = true)
    {
        Rect caret = editor.TextArea.Caret.CalculateCaretRectangle();
        Vector scroll = editor.TextArea.TextView.ScrollOffset;
        Border frame = new() { Child = content, Background = PopupBack, BorderBrush = PopupLine, BorderThickness = new Thickness(1), Padding = new Thickness(2) };
        // below the caret's line, else above it, else the side with more room, capped: never over the line (TipPlacement, the rule of every popup)
        TextView view = editor.TextArea.TextView;
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        TipBox at = new(caret.Left - scroll.X, caret.Top - scroll.Y, caret.Right - scroll.X + 1, caret.Bottom - scroll.Y);
        TipPlace place = TipCallers.Caret(frame.DesiredSize.Width, frame.DesiredSize.Height, at.Top, at.Bottom, at,
            new TipBox(0, 0, Math.Max(view.ActualWidth, 1), Math.Max(view.ActualHeight, 1)));
        if (place.MaxHeight is { } tall) frame.MaxHeight = tall;
        if (place.MaxWidth is { } wide) frame.MaxWidth = wide;
        Popup popup = new()
        {
            Child = frame,
            PlacementTarget = view,
            Placement = PlacementMode.Relative,
            HorizontalOffset = place.Left,
            VerticalOffset = place.Top,
            StaysOpen = staysOpen,
            AllowsTransparency = true,
        };
        System.Windows.Automation.AutomationProperties.SetName(frame, name);
        popup.IsOpen = true;
        return popup;
    }

    private void ClosePopup()
    {
        if (assistPopup is null) return;
        assistPopup.IsOpen = false;
        assistPopup = null;
    }

    // ---- Ctrl held: the names a click can follow are underlined (A1), and a click on a block name shows it on the board (A2) ----

    private readonly LinkUnderlines linkUnderlines = new();
    private bool linksShown;
    private long linksVersion;
    private (string Text, IReadOnlyList<(CodeTarget At, string Kind, string Name)> Names)? linkCache;
    private (int Start, int End)? hoveredLink;

    /// <summary>Raised when a Ctrl+click on a block name asks to show that block on the board.</summary>
    public event Action<string>? ShowOnBoardRequested;

    /// <summary>
    /// Raised with the line (1-based) when a Ctrl+click lands on a <c>melody</c> or <c>chords</c> line (the melody editor, plan I3) or on a value that is a fade
    /// (the fade editor, plan I6).
    /// </summary>
    public event Action<int>? NoteLineEditRequested;

    /// <summary>Whether a line holds a parameter whose value is a fade (<c>gain fadeout(33, 4)</c>).</summary>
    /// <param name="line">The text of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsFadeLine(string line)
    {
        string[] words = (line ?? string.Empty).Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 2 && Ample.Audio.Engine.Fades.Is(words[1]);
    }

    /// <summary>Whether a line of a song is a <c>melody</c> or <c>chords</c> line (its first word).</summary>
    /// <param name="line">The text of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsNoteLine(string line)
    {
        string first = (line ?? string.Empty).TrimStart().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return first is "melody" or "chords";
    }

    /// <summary>Gets whether the names a click can follow are underlined now (Ctrl is held; for a test).</summary>
    public bool LinksShown => linksShown;

    private async void ShowLinks()
    {
        if (Assist is not { } language || linksShown) return;
        linksShown = true;
        string text = editor.Text;
        long mine = ++linksVersion;
        IReadOnlyList<(CodeTarget At, string Kind, string Name)> names;
        if (linkCache is { } known && string.Equals(known.Text, text, StringComparison.Ordinal)) names = known.Names;
        else
        {
            try
            {
                names = await Task.Run(() => language.ClickableNames(text));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                return;
            }

            linkCache = (text, names);
        }

        if (mine != linksVersion || !linksShown || !string.Equals(editor.Text, text, StringComparison.Ordinal)) return;   // Ctrl let go, or the text changed meanwhile
        linkUnderlines.Marks = [.. names.Select(n => Segment(n.At))];
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>Underlines the clickable names at once, as if Ctrl were held (a picture run).</summary>
    internal void ShowLinksForPicture()
    {
        if (Assist is not { } language) return;
        linksShown = true;
        linkUnderlines.Marks = [.. language.ClickableNames(editor.Text).Select(n => Segment(n.At))];
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    private void HideLinks()
    {
        linksVersion++;
        if (!linksShown) return;
        linksShown = false;
        linkUnderlines.Marks = [];
        editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        UpdateLinkHover(null);
    }

    // while Ctrl is held over a name: a hand and a tip that says what a click does
    private void UpdateLinkHover(int? offset)
    {
        (CodeTarget At, string Kind, string Name)? link = offset is { } o && linkCache is { } cache && string.Equals(cache.Text, editor.Text, StringComparison.Ordinal)
            ? cache.Names.Select(n => ((CodeTarget At, string Kind, string Name)?)n).FirstOrDefault(n => Contains(n!.Value.At, o))
            : null;
        (int, int)? span = link is { } l ? (Segment(l.At).Offset, Segment(l.At).EndOffset) : null;
        if (span == hoveredLink) return;
        hoveredLink = span;
        editor.TextArea.TextView.Cursor = link is null ? null : Cursors.Hand;
        CloseToolTip();
        if (link is not { } shown) return;
        string what = shown.Kind == "block" ? "Ctrl+click: show " + shown.Name + " on the board" : "Ctrl+click: go to the declaration of " + shown.Name;
        ShowTip(new TextBlock { Text = what }, Segment(shown.At).Offset, name: "Link");
    }

    private bool Contains(CodeTarget at, int offset)
    {
        ISegment s = Segment(at);
        return offset >= s.Offset && offset <= s.EndOffset;
    }

    // a Ctrl+click: a block name shows the block on the board; a helper, a component or anything else goes to its declaration in the text
    private void FollowLink(int offset)
    {
        if (Assist is not { } language) return;
        TextLocation at = editor.Document.GetLocation(offset);
        (CodeTarget At, string Kind, string Name)? link = language.ClickableNames(editor.Text)
            .Select(n => ((CodeTarget At, string Kind, string Name)?)n)
            .FirstOrDefault(n => n!.Value.At.Line == at.Line && at.Column >= n.Value.At.Col && at.Column <= n.Value.At.EndCol);
        if (link is { Kind: "block" } block) ShowOnBoardRequested?.Invoke(block.Name);
        else GoToDefinition();
    }

    /// <summary>Draws a thin underline under the names a Ctrl+click can follow.</summary>
    private sealed class LinkUnderlines : IBackgroundRenderer
    {
        private static readonly Pen Line = MakePen();

        public IReadOnlyList<ISegment> Marks { get; set; } = [];

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            foreach (ISegment segment in Marks)
            {
                foreach (Rect r in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    drawingContext.DrawLine(Line, new Point(r.Left, r.Bottom - 1), new Point(r.Right, r.Bottom - 1));
                }
            }
        }

        private static Pen MakePen()
        {
            Pen pen = new(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)), 1);
            pen.Freeze();
            return pen;
        }
    }

    // ---- what is wrong: the box of a problem (a double click on it in the Error List) ----

    /// <summary>
    /// Shows a box at the line of a problem: what kind it is, its code, the whole message and its hint, and what can be done (its fix, suppress it here, ignore it this session).
    /// The box closes with Esc or a click elsewhere.
    /// </summary>
    /// <param name="d">The problem.</param>
    public void ShowProblemTip(Diagnostic d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (d.Line >= 1 && d.Line <= editor.Document.LineCount)
        {
            DocumentLine line = editor.Document.GetLineByNumber(d.Line);
            editor.CaretOffset = line.Offset + Math.Clamp(d.Col - 1, 0, line.Length);
            editor.ScrollTo(d.Line, Math.Max(1, d.Col));
        }

        string kind = d.Severity switch { Severity.Error => "Error", Severity.Warning => "Warning", _ => "Note" };
        StackPanel content = new() { MaxWidth = 560, Margin = new Thickness(6, 4, 6, 4) };
        TextBlock head = new() { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        head.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run(kind)));
        head.Inlines.Add(new System.Windows.Documents.Run("  " + d.Code + "  line " + d.Line.ToString(System.Globalization.CultureInfo.CurrentCulture)) { Foreground = MutedText });
        content.Children.Add(head);
        TextBlock message = new() { Text = d.Message, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        System.Windows.Automation.AutomationProperties.SetName(message, "Problem message");
        content.Children.Add(message);
        if (!string.IsNullOrWhiteSpace(d.Hint))
        {
            content.Children.Add(new TextBlock { Text = d.Hint, Foreground = MutedText, FontFamily = UiFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        }

        WrapPanel actions = new() { Margin = new Thickness(0, 8, 0, 0) };
        Button Action(string caption, Action run)
        {
            Button b = new() { Content = caption, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0), FontFamily = UiFont, FontSize = 12 };
            System.Windows.Automation.AutomationProperties.SetName(b, caption);
            b.Click += (_, _) =>
            {
                ClosePopup();
                run();
                editor.TextArea.Focus();
            };
            actions.Children.Add(b);
            return b;
        }

        // the fixes of the problem, each with its own edit: one autofix is a button, more than one sit behind "Auto fixes available (N)"; a suggestion is a button
        List<Fix> fixes = IsReadOnly ? [] : [.. new[] { d.Fix }.OfType<Fix>().Concat(d.Alternatives ?? [])];
        void ApplyOne(Fix chosen)
        {
            if (chosen.Unchecked && Assist?.MigrationFix is { } migrate)
            {
                string text = editor.Text;
                RunChecked(chosen.Label, () => migrate(text));
                return;
            }

            if (SongLanguage.ApplyFix(editor.Text, chosen) is { } fixedText) TextReplaced?.Invoke(fixedText, chosen.Label + ".");
            else AssistStatus?.Invoke("The fix no longer fits the text: the problem is checked again.");
        }

        int autos = fixes.Count(f => !f.Risky);
        Button? group = null;
        foreach (Fix one in fixes)
        {
            Fix chosen = one;
            if (chosen.Risky || autos < 2)
            {
                Action(chosen.Label, () => ApplyOne(chosen));
                continue;
            }

            if (group is not null) continue;
            List<Fix> autoFixes = [.. fixes.Where(f => !f.Risky)];
            string title = QuickItem.GroupTitle(autos) + " \u25B8";
            group = new Button { Content = title, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0), FontFamily = UiFont, FontSize = 12 };
            System.Windows.Automation.AutomationProperties.SetName(group, QuickItem.GroupTitle(autos));
            Button anchor = group;
            group.Click += (_, _) =>
            {
                ContextMenu list = new() { PlacementTarget = anchor, Placement = PlacementMode.Bottom, FontFamily = UiFont, FontSize = 12 };
                foreach (Fix f in autoFixes)
                {
                    Fix picked = f;
                    MenuItem item = new() { Header = picked.Label };
                    System.Windows.Automation.AutomationProperties.SetName(item, picked.Label);
                    item.Click += (_, _) =>
                    {
                        ClosePopup();
                        ApplyOne(picked);
                        editor.TextArea.Focus();
                    };
                    list.Items.Add(item);
                }

                FocusFirstWhenOpen(list);
                list.IsOpen = true;
            };
            actions.Children.Add(group);
        }

        if (d.Severity != Severity.Error)
        {
            if (!IsReadOnly) Action("Suppress here", () => SuppressHere(d.Line, [d]));
            Action("Ignore this session", () => IgnoreRequested?.Invoke(d));
        }

        Action("Close", () => { });
        content.Children.Add(actions);
        ClosePopup();
        assistPopup = PopupAtCaret(content, "Problem details", staysOpen: false);
        content.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            ClosePopup();
            editor.TextArea.Focus();
            e.Handled = true;
        };
    }

    /// <summary>Gets the content of the open popup of the editor (a picture run draws it), or null.</summary>
    internal FrameworkElement? OpenPopupContent => assistPopup?.Child as FrameworkElement;

    // ---- help on hover ----

    private async void ShowHoverAsync(int offset, string? problem)
    {
        long mine = ++hoverVersion;
        DocTipContent? help = null;
        ValueDetail? detail = null;
        if (Assist is { } language)
        {
            TextLocation at = editor.Document.GetLocation(offset);
            string text = editor.Text;
            try
            {
                (help, detail) = await Task.Run(() => (language.HoverTip(text, at.Line, at.Column), language.ValueDetail(text, at.Line, at.Column)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
                help = null;
            }
        }

        if (mine != hoverVersion) return;   // the mouse moved on meanwhile
        if (problem is null && help is null) return;
        ShowTip(DocTipView(problem, help), offset, detail is null ? null : () => ValueDetailView(detail));
    }

    // the tooltip of a word as the web doc tip draws it: the problem there, the kind of the thing as a badge, code blocks, lists, and code and bold inside the lines
    private static FrameworkElement DocTipView(string? problem, DocTipContent? help)
    {
        StackPanel panel = new() { MaxWidth = 600 };
        System.Windows.Automation.AutomationProperties.SetName(panel, "Help");
        if (problem is not null)
        {
            panel.Children.Add(new TextBlock { Text = problem, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Margin = new Thickness(0, 0, 0, help is null ? 0 : 8) });
        }

        if (help is null) return panel;
        if (help.Title is { } title)
        {
            // a block type or a block: the title with the kind and version on the right, the name of the block under it
            DockPanel head = new() { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
            if (help.Badge is { } kind)
            {
                Border chip = Chip(kind, MutedText);
                chip.Margin = new Thickness(12, 1, 0, 0);
                chip.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(chip, Dock.Right);
                head.Children.Add(chip);
            }

            head.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(head);
            if (help.Name is { } named)
            {
                panel.Children.Add(new TextBlock { Text = named, FontFamily = CodeFont, FontSize = 12, Foreground = Frozen(0x9C, 0xDC, 0xFE), Margin = new Thickness(0, 0, 0, 4) });
            }

            panel.Children.Add(new Border { Height = 1, Background = PopupLine, Margin = new Thickness(0, 4, 0, 6) });
        }
        else if (help.Badge is { } badge)
        {
            Border tag = new()
            {
                Child = new TextBlock { Text = badge, FontSize = 11, Foreground = MutedText },
                BorderBrush = PopupLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 0, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 4),
            };
            panel.Children.Add(tag);
        }

        foreach (DocBlock block in help.Blocks)
        {
            if (block.Kind == "code")
            {
                panel.Children.Add(new Border
                {
                    Background = Frozen(0x1B, 0x1B, 0x1C),
                    Padding = new Thickness(6, 4, 6, 4),
                    Margin = new Thickness(0, 2, 0, 4),
                    Child = new TextBlock { Text = block.Text, FontFamily = CodeFont, FontSize = 12, Foreground = Frozen(0x9C, 0xDC, 0xFE), TextWrapping = TextWrapping.Wrap },
                });
            }
            else if (block.Kind == "list")
            {
                foreach (IReadOnlyList<DocPart> item in block.Items)
                {
                    TextBlock line = Line(item);
                    line.Inlines.InsertBefore(line.Inlines.FirstInline, new System.Windows.Documents.Run("•  ") { Foreground = MutedText });
                    line.Margin = new Thickness(6, 1, 0, 1);
                    panel.Children.Add(line);
                }
            }
            else
            {
                TextBlock line = Line(block.Parts);
                line.Margin = new Thickness(0, 2, 0, 2);
                panel.Children.Add(line);
            }
        }

        if (help.Facts is { Count: > 0 } facts)
        {
            // inputs, outputs and parameters: a label column and the items as chips that wrap
            Grid rows = new() { Margin = new Thickness(0, 8, 0, 0) };
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foreach (DocFact fact in facts)
            {
                rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock label = new() { Text = fact.Label, Foreground = MutedText, FontSize = 11.5, Margin = new Thickness(0, 3, 10, 0) };
                Grid.SetRow(label, rows.RowDefinitions.Count - 1);
                rows.Children.Add(label);
                WrapPanel items = new() { Margin = new Thickness(0, 0, 0, 2) };
                foreach (string item in fact.Items) items.Children.Add(Chip(item, Frozen(0xD7, 0xBA, 0x7D), code: true));
                Grid.SetRow(items, rows.RowDefinitions.Count - 1);
                Grid.SetColumn(items, 1);
                rows.Children.Add(items);
            }

            panel.Children.Add(rows);
        }

        return panel;

        static Border Chip(string text, Brush foreground, bool code = false) => new()
        {
            Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = foreground, FontFamily = code ? CodeFont : UiFont },
            Background = Frozen(0x2D, 0x2D, 0x30),
            BorderBrush = PopupLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(5, 0, 5, 1),
            Margin = new Thickness(0, 1, 4, 2),
        };

        static TextBlock Line(IReadOnlyList<DocPart> parts)
        {
            TextBlock text = new() { TextWrapping = TextWrapping.Wrap, Foreground = TextBrush };
            foreach (DocPart part in parts)
            {
                if (part.Code) text.Inlines.Add(new System.Windows.Documents.Run(part.Text) { FontFamily = CodeFont, Background = Frozen(0x33, 0x33, 0x37), Foreground = Frozen(0xD7, 0xBA, 0x7D) });
                else if (part.Bold) text.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run(part.Text)));
                else text.Inlines.Add(new System.Windows.Documents.Run(part.Text));
            }

            if (text.Inlines.Count == 0) text.Inlines.Add(new System.Windows.Documents.Run(string.Empty));
            return text;
        }
    }

    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    /// <summary>The help tooltip of the first word that has help, in a tooltip-like frame (a picture run).</summary>
    internal FrameworkElement? HelpForPicture()
    {
        if (Assist is not { } language) return null;
        string[] lines = LineDiff.Lines(editor.Text);
        for (int l = 1; l <= lines.Length; l++)
        {
            for (int c = 1; c <= lines[l - 1].Length; c++)
            {
                bool wantBlock = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_BLOCKTIP") == "1";
                if (language.HoverTip(editor.Text, l, c) is { Badge: not null } help
                    && (wantBlock ? help.Name is not null : help.Title is null && help.Blocks.Any(b => b.Kind is "code" or "list")))
                {
                    Border frame = new() { Child = DocTipView(null, help), Background = PopupBack, BorderBrush = PopupLine, BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8) };
                    System.Windows.Documents.TextElement.SetFontFamily(frame, UiFont);
                    System.Windows.Documents.TextElement.SetFontSize(frame, 12.5);
                    return frame;
                }
            }
        }

        return null;
    }

    /// <summary>The line with a piece of text and the popup of the value at its start, grown into its details, as the hover draws it (a picture run).</summary>
    /// <param name="needle">The text whose first character the pointer is on.</param>
    internal FrameworkElement? ValueTipForPicture(string needle)
    {
        int offset = editor.Text.IndexOf(needle, StringComparison.Ordinal);
        if (Assist is not { } language || offset < 0) return null;
        TextLocation at = editor.Document.GetLocation(offset);
        if (language.HoverTip(editor.Text, at.Line, at.Column) is not { } help) return null;
        ValueDetail? detail = language.ValueDetail(editor.Text, at.Line, at.Column);   // grown into its details, as after the delay
        Border frame = new()
        {
            Child = detail is null ? DocTipView(null, help) : ValueDetailView(detail),
            Background = PopupBack,
            BorderBrush = PopupLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
        };
        System.Windows.Documents.TextElement.SetFontFamily(frame, UiFont);
        System.Windows.Documents.TextElement.SetFontSize(frame, 12.5);
        string line = LineDiff.Lines(editor.Text)[at.Line - 1];
        TextBlock code = new() { Text = line, FontFamily = CodeFont, FontSize = 13, Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 0, 0, 6) };
        StackPanel both = new() { Background = editor.Background, Margin = new Thickness(0) };
        both.Children.Add(code);
        both.Children.Add(frame);
        return new Border { Child = both, Background = editor.Background, Padding = new Thickness(12) };
    }

    /// <summary>Marks the uses of a name (after Find All References) with a soft background.</summary>
    private sealed class ReferenceMarks : IBackgroundRenderer
    {
        private static readonly Brush Mark = MakeMark();

        public IReadOnlyList<ISegment> Marks { get; set; } = [];

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            foreach (ISegment segment in Marks)
            {
                foreach (Rect r in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment)) drawingContext.DrawRectangle(Mark, null, r);
            }
        }

        private static Brush MakeMark()
        {
            SolidColorBrush brush = new(StudioTheme.Argb(0x50, 0x6E, 0x6E, 0x9A));
            brush.Freeze();
            return brush;
        }
    }
}
