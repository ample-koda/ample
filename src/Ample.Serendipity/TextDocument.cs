using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Tracker;

namespace Ample.Serendipity;

/// <summary>
/// Any other editable text file of a project (.amplec, .seq, .txt, .md, .json, .lrc) as a document tab: the code editor with the file's text and the
/// editor's own undo and redo. The class is not called TextDocument: that name would hide AvalonEdit's TextDocument, which CodeEditor uses unqualified.
/// </summary>
public sealed class TextFileDocument : UserControl, IStudioDocument
{
    /// <summary>The extensions (lower case, with the dot) that open as a text document.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".amplec", ".seq", ".ampleseq", ".ampletracker", ".txt", ".md", ".json", ".lrc", ".lyr", ".amplelrc",   // V3: a lyrics file opens as text too
    };

    private readonly CodeEditor editor;
    private readonly StudioSession session;
    private string savedText;
    private bool wasDirty;
    private readonly StepRecorder recorder;
    private readonly DraftKeeper draftKeeper;
    private readonly string relativePath;
    private readonly System.Windows.Threading.DispatcherTimer reduxIdle = new() { Interval = TimeSpan.FromSeconds(2) };
    private string reduxText;
    private long revision;

    /// <summary>Creates the document with the text read from its file.</summary>
    /// <param name="session">The open project (saves go through its black box journal).</param>
    /// <param name="path">The full path of the file.</param>
    /// <param name="text">The text of the file.</param>
    public TextFileDocument(StudioSession session, string path, string text)
    {
        this.session = session;
        Path = path;
        savedText = text;
        relativePath = session.RelativePath(path);
        recorder = new StepRecorder(relativePath, session.Redux.Record);
        draftKeeper = new DraftKeeper(session.Drafts, relativePath);
        reduxText = text;
        reduxIdle.Tick += (_, _) =>
        {
            FlushRedux();
            _ = draftKeeper.KeepLater(savedText, Text, Dirty);
        };
        IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false) FlushRedux(); };
        editor = new CodeEditor { BreakpointFile = path, Language = TextLanguages.Of(path) };   // the breakpoints of this file show in its gutter (BL6)
        editor.Text = text;   // setting the text clears the editor's undo history, so opening is not a step
        editor.TextChanged += (_, _) =>
        {
            NotifyDirty();
            string current = editor.Text;
            if (string.Equals(current, reduxText, StringComparison.Ordinal)) return;
            if (editor.TakePendingStep() is { } moment) recorder.Moment(moment.Kind, moment.Description, reduxText, current, ++revision);
            else recorder.Typed(reduxText, current, ++revision);   // the editor's own undo comes here as typing: a text file has no separate undo history for Redux
            reduxText = current;
            reduxIdle.Stop();
            reduxIdle.Start();
            if (Sequencer is not null && views?.SelectedIndex == 0)
            {
                Sequencer.Show(current);   // an edit, an undo or a redo shown in the sequencer is written to the file after a short pause
                sequenceSave.Stop();
                sequenceSave.Start();
            }

            if (componentFile)
            {
                checkTimer.Stop();   // a component file is checked after a short pause in the typing
                checkTimer.Start();
            }
        };
        Content = editor;
        if (IsSequence(path) && !session.ReadOnly)   // of an older state the text is shown: the sequencer plays and writes the file of now
        {
            // plan I1: a sequence opens in the sequencer workspace; the text stays the source (each edit is one change of this editor, so Undo takes it back)
            Sequencer = new SequencerView(session, path);
            views = new TabControl { Style = (System.Windows.Style)System.Windows.Application.Current.FindResource("DocumentViewTabs") };
            views.Items.Add(new TabItem { Header = "Sequencer", Content = Sequencer });
            views.Items.Add(new TabItem { Header = "Text", Content = editor });
            System.Windows.Automation.AutomationProperties.SetName(views, "Sequence views");
            System.Windows.Automation.AutomationProperties.SetName(editor, "Sequence text");
            views.SelectedIndex = 0;
            views.SelectionChanged += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, views) && views.SelectedIndex == 0) Sequencer.Show(editor.Text);
            };
            Sequencer.Edited += (next, description) => RestoreText(next, description);
            Sequencer.StatusChanged += line => StatusChanged?.Invoke(line);
            Sequencer.SaveBeforePlay = async () =>
            {
                try
                {
                    await WriteAsync(announce: false);
                    return !Dirty;
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    StatusChanged?.Invoke("Could not save " + System.IO.Path.GetFileName(Path) + ": " + ex.Message);
                    return false;
                }
            };
            sequenceSave.Tick += async (_, _) => await SaveSequenceAsync();   // a change made in the sequencer is written to the file after a short pause
            Sequencer.Show(text);
            Content = views;
        }

        if (IsTracker(path))
        {
            // a tracker opens in its own workspace; the text stays the source and each edit is one step of this editor's Undo
            Tracker = new Tracker.TrackerView(Serendipity.Tracker.TrackerHosts.OfFile(
                session, relativePath, () => editor.Text, (next, description) => RestoreText(next, description), Undo, Redo, line => GoToLine(line + 1, 1)));
            views = new TabControl { Style = (System.Windows.Style)System.Windows.Application.Current.FindResource("DocumentViewTabs") };
            views.Items.Add(new TabItem { Header = "Tracker", Content = Tracker });
            views.Items.Add(new TabItem { Header = "Text", Content = editor });
            System.Windows.Automation.AutomationProperties.SetName(views, "Tracker views");
            System.Windows.Automation.AutomationProperties.SetName(editor, "Tracker text");
            views.SelectedIndex = 0;
            Tracker.StatusChanged += line => StatusChanged?.Invoke(line);
            editor.TextChanged += (_, _) => Tracker.Controller.Refresh();
            editor.Assist = new SongLanguage(session.Spec, session.Parse, session.NoteOptions) { TrackerFile = relativePath.Replace('\\', '/') };
            editor.AssistStatus += line => StatusChanged?.Invoke(line);
            editor.TextReplaced += (next, description) => RestoreText(next, description);
            Tracker.Controller.Changed += ShowTrackerIssues;
            Content = views;
        }

        if (ComponentFileLanguage.IsComponentFile(path))
        {
            // plan A11: a component file gets the language help of the editor (IntelliSense, hover, go to definition, rename, quick actions) and its problems, as in the web
            componentFile = true;
            editor.Assist = new SongLanguage(
                session.Spec, t => ComponentFileLanguage.Parse(session, t), session.NoteOptions, null, ComponentFileLanguage.AttributeCompletions);
            editor.AssistStatus += line => StatusChanged?.Invoke(line);
            editor.TextReplaced += (next, description) => RestoreText(next, description);
            checkTimer.Tick += (_, _) =>
            {
                checkTimer.Stop();
                _ = CheckAsync();
            };
            _ = CheckAsync();
        }
        if (session.ReadOnly || FileSwitcher.IsGeneratedLock(relativePath))
        {
            editor.IsReadOnly = true;   // the generated lock is written by AMPLE only (as in the web Studio); an older state is only looked at
            IsReadOnly = true;
        }
    }

    /// <summary>Whether a path is a sequence file that opens in the sequencer workspace (.seq, .ampleseq).</summary>
    /// <param name="path">The path.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSequence(string path) =>
        System.IO.Path.GetExtension(path ?? string.Empty) is { } ext && (ext.Equals(".seq", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ampleseq", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a path is a tracker text.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for .ampletracker.</returns>
    public static bool IsTracker(string path) => string.Equals(System.IO.Path.GetExtension(path ?? string.Empty), ".ampletracker", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the tracker of a tracker text, or null for any other file.</summary>
    public Tracker.TrackerView? Tracker { get; }

    // what the reader of the core says about the text, in the Error List and under the lines
    private void ShowTrackerIssues()
    {
        if (closed || Tracker?.Controller.Document is not { } document) return;
        diagnostics = [.. document.Load.Issues.Select(i => TrackerDiagnostics.Of(i, document.LineOf(i), document.Load.Fill))];
        if (diagnostics.Count == 0 && document.Module is null) diagnostics = [TrackerDiagnostics.Unreadable(document.Load.Message ?? "The tracker text cannot be read.")];
        editor.ShowDiagnostics(diagnostics);
        Checked?.Invoke(diagnostics);
    }

    /// <summary>Gets the sequencer workspace of a sequence file, or null for any other file.</summary>
    public SequencerView? Sequencer { get; }

    /// <inheritdoc/>
    public DocumentPlace Place
    {
        get => editor.PlaceOf(ViewIndex);
        set
        {
            ViewIndex = value.View;
            editor.ShowPlace(value);
        }
    }

    /// <summary>Gets or sets the view that is shown: 0 the sequencer or the tracker, 1 the text (only those two have views).</summary>
    public int ViewIndex
    {
        get => views?.SelectedIndex ?? 0;
        set { if (views is not null) views.SelectedIndex = Math.Clamp(value, 0, views.Items.Count - 1); }
    }

    private readonly TabControl? views;
    private readonly DispatcherTimer sequenceSave = UiTurn.Rest(TimeSpan.FromMilliseconds(600));

    /// <summary>Gets whether the file is shown read-only (the generated lock, a file of an older state): typing and saving are refused.</summary>
    public bool IsReadOnly { get; }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => editor.Text;

    /// <inheritdoc/>
    public bool Dirty => editor.Text != savedText;

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics => diagnostics;

    /// <summary>Raised with the problems of a component file after each check (the window shows them in the Error List when the file is active).</summary>
    public event Action<IReadOnlyList<Diagnostic>>? Checked;

    private readonly bool componentFile;
    private readonly DispatcherTimer checkTimer = UiTurn.Rest(TimeSpan.FromMilliseconds(400));
    private IReadOnlyList<Diagnostic> diagnostics = Array.Empty<Diagnostic>();
    private long checkVersion;
    private bool closed;

    // reads the component file off the UI thread; only the newest check is shown
    private async Task CheckAsync()
    {
        long mine = ++checkVersion;
        string text = editor.Text;
        AmpleDocument doc;
        try
        {
            doc = await Task.Run(() => ComponentFileLanguage.Parse(session, text));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.IO.IOException)
        {
            StatusChanged?.Invoke("The component file could not be checked: " + ex.Message);
            return;
        }

        if (mine != checkVersion || closed) return;
        diagnostics = doc.Diagnostics;
        editor.ShowDiagnostics(diagnostics);
        editor.Assist?.Know(text, doc);
        Checked?.Invoke(diagnostics);
    }

    /// <inheritdoc/>
    public event Action? DirtyChanged;

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <inheritdoc/>
    public async Task SaveAsync()
    {
        if (IsReadOnly)
        {
            StatusChanged?.Invoke(session.ReadOnly ? StudioSession.LookOnlyRefusal : System.IO.Path.GetFileName(Path) + " is generated by AMPLE and read-only: it is not saved.");
            return;
        }

        await WriteAsync(announce: true);
    }

    /// <inheritdoc/>
    public void MarkSaved(string text)
    {
        savedText = text;
        NotifyDirty();
        _ = draftKeeper.KeepLater(savedText, editor.Text, Dirty);
    }

    /// <summary>Writes a change of the sequence that waits for its short pause at once: a build that starts now waits for it.</summary>
    internal void SaveSequenceNow()
    {
        if (sequenceSave.IsEnabled) session.Sequences.Follow(SaveSequenceAsync());
    }

    private async Task SaveSequenceAsync()
    {
        sequenceSave.Stop();
        if (closed || !Dirty) return;
        try
        {
            await WriteAsync(announce: false);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            StatusChanged?.Invoke("Could not save " + System.IO.Path.GetFileName(Path) + ": " + ex.Message);
        }
    }

    private async Task WriteAsync(bool announce)
    {
        if (IsReadOnly) return;
        FlushRedux();
        string text = editor.Text;
        await session.SaveFileAsync(Path, text);   // through the black box journal
        savedText = text;
        NotifyDirty();
        _ = draftKeeper.KeepLater(savedText, editor.Text, Dirty);
        if (announce) StatusChanged?.Invoke("Saved " + System.IO.Path.GetFileName(Path) + ".");
    }

    /// <inheritdoc/>
    public void Undo()
    {
        if (!editor.Editor.CanUndo) { StatusChanged?.Invoke("Nothing to undo."); return; }
        editor.Editor.Undo();
    }

    /// <inheritdoc/>
    public void Redo()
    {
        if (!editor.Editor.CanRedo) { StatusChanged?.Invoke("Nothing to redo."); return; }
        editor.Editor.Redo();
    }

    /// <inheritdoc/>
    public void ApplyEditorSettings(EditorSettings settings) => editor.ApplySettings(settings);

    /// <inheritdoc/>
    public void ApplyReduxSettings(ReduxSettings settings) => reduxIdle.Interval = TimeSpan.FromSeconds((settings ?? new ReduxSettings()).TypingPauseSeconds);

    /// <inheritdoc/>
    public void ShowReplace() => editor.ShowReplace(editor.Editor.SelectedText);

    /// <inheritdoc/>
    public bool RunEditorCommand(string id) => editor.RunCommand(id);   // a text file has no language help: the commands do nothing there

    /// <inheritdoc/>
    public void GoToLine(int line, int col)
    {
        if (Tracker is not null) ViewIndex = 1;   // a line is a place in the text
        Dispatcher.BeginInvoke(() =>
        {
            int at = Math.Clamp(line, 1, Math.Max(1, editor.LineCount));
            int start = editor.GetCharacterIndexFromLineIndex(at - 1);
            editor.Focus();
            editor.CaretIndex = Math.Min(editor.Text.Length, Math.Max(0, start) + Math.Max(0, col - 1));
            editor.ScrollToLine(at - 1);
        }, DispatcherPriority.Loaded);
    }

    /// <inheritdoc/>
    public void Close()
    {
        closed = true;
        checkTimer.Stop();
        sequenceSave.Stop();
        Sequencer?.StopPlaying();
        Tracker?.Close();
        FlushRedux();
    }

    /// <inheritdoc/>
    public void FlushRedux()
    {
        reduxIdle.Stop();
        recorder.FlushTyping();
    }

    /// <inheritdoc/>
    public bool KeepDraft()
    {
        FlushRedux();
        return draftKeeper.KeepNow(savedText, editor.Text, Dirty);
    }

    /// <inheritdoc/>
    public void DiscardChanges()
    {
        FlushRedux();
        if (Dirty) session.Redux.Record(new ReduxStep(ReduxKind.CloseWithChanges, relativePath, "Closed without saving",
            Guid.NewGuid().ToString("N"), revision, savedText, editor.Text, DateTimeOffset.UtcNow));
        draftKeeper.KeepNow(savedText, savedText, false);
    }

    /// <inheritdoc/>
    public void RestoreDraft(string text) => RestoreText(text, "Restored the recovery draft.");

    /// <inheritdoc/>
    public bool Revert()
    {
        if (!Dirty || IsReadOnly) return false;
        RestoreText(savedText, "Reverted to the saved text (Undo brings the changes back).");
        if (!Dirty) draftKeeper.KeepNow(savedText, savedText, false);   // now, and not after the pause: a Studio that ends in between must not offer the text again
        return true;
    }

    /// <inheritdoc/>
    public void RestoreText(string text, string description)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (session.ReadOnly) { StatusChanged?.Invoke(StudioSession.LookOnlyRefusal); return; }
        editor.ReplaceChanged(text);   // one change of the editor's own undo, only the changed part (the caret and the foldings stay)
        StatusChanged?.Invoke(description);
    }

    /// <inheritdoc/>
    public void DiscardDraft(RecoveryDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        session.Redux.Record(new ReduxStep(ReduxKind.Draft, relativePath, "Discarded a recovery draft", Guid.NewGuid().ToString("N"), revision, editor.Text, draft.Text, DateTimeOffset.UtcNow));
        draftKeeper.KeepNow(savedText, savedText, false);
    }

    private void NotifyDirty()
    {
        bool dirty = Dirty;
        if (dirty == wasDirty) return;
        wasDirty = dirty;
        DirtyChanged?.Invoke();
    }
}
