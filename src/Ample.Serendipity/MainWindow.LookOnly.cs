using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvalonDock.Controls;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>The content of the look-only tab: a document of an older state. It is no document of the project, so no list of open files, save or close question sees it.</summary>
internal sealed class LookOnlyPage : ContentControl
{
    /// <summary>Initializes a new instance of the <see cref="LookOnlyPage"/> class.</summary>
    public LookOnlyPage()
    {
        Focusable = false;
        AutomationProperties.SetName(this, "Older checkpoint, read-only");
    }
}

/// <summary>
/// Look only (the web's <c>enterPeek</c>): a revision opens read-only in a tab of its own, read with the files of that revision, and the panels show it. The open
/// documents stay as they are behind it, switched off; Exit preview switches them on again, so nothing of their unsaved text can be lost. What may still run is in
/// <see cref="LookOnlyRules"/>.
/// </summary>
public partial class MainWindow
{
    private readonly VersionGate lookOpens = new();
    private Look? look;

    /// <summary>Gets a value indicating whether an older state is shown instead of the project.</summary>
    internal bool LookOnly => look is not null;

    /// <summary>Gets the open project, or null.</summary>
    internal StudioSession? OpenSession => session;

    /// <summary>Gets the document of the older state, or null.</summary>
    internal IStudioDocument? LookOnlyDocument => look?.Document;

    /// <summary>Opens a state read-only.</summary>
    /// <param name="reference">A revision, or <c>line:NAME</c> or <c>tag:NAME</c>.</param>
    internal void EnterLookOnly(string reference) => RunHistory(() => EnterLookOnlyAsync(reference));

    /// <summary>Opens a state read-only.</summary>
    /// <param name="reference">A revision, or <c>line:NAME</c> or <c>tag:NAME</c>.</param>
    /// <returns>When it is shown, or given up.</returns>
    internal async Task EnterLookOnlyAsync(string reference)
    {
        if (NoHistoryHere() || session is not { } current) return;
        long mine = lookOpens.Next();
        IReadOnlyDictionary<string, string> files;
        string samples;
        using (BeginBusy("Reading " + HistoryModel.ShortId(reference) + "…"))
        {
            files = await Task.Run(() => current.PeekAsync(reference));
            samples = await SamplesOfLookAsync(current, reference);
        }

        if (!lookOpens.Owns(mine) || !ReferenceEquals(session, current)) return;   // another state was asked for, the preview was left, or the project changed
        string? open = look?.Path ?? ((ActiveSong ?? lastSong) is { } song ? current.RelativePath(song.Path) : null);
        IReadOnlyList<string> songs = HistoryModel.PeekSongs(files.Keys.Where(p => LookOnlyRules.CanShow(p, files[p])), open);
        if (songs.Count == 0)
        {
            Say("That checkpoint has no song.");
            return;
        }

        string path = songs[0];
        if (path != open && songs.Count > 1)
        {
            string intro = open is null ? "Which song of that checkpoint do you want to look at?" : $"{open} is not in that checkpoint. Which of its songs do you want to look at?";
            if (new HistoryPickDialog("Look only", intro, "Look at it", [.. songs.Select(s => (s, s))]).Ask(this) is not { } picked) return;
            if (!lookOpens.Owns(mine) || !ReferenceEquals(session, current)) return;
            path = picked;
        }

        StartLook(current, NodeOfReference(reference), files, path, samples);
    }

    // the state can be looked at without knowing its samples
    private static async Task<string> SamplesOfLookAsync(StudioSession current, string reference)
    {
        try
        {
            return HistoryModel.SamplesText(await Task.Run(() => current.SampleChangesAsync(reference)), 8);
        }
        catch (Exception ex) when (HistoryFlows.Expected(ex))
        {
            return string.Empty;
        }
    }

    /// <summary>Goes back to the project: the open documents are switched on again exactly as they were left.</summary>
    internal void LeaveLookOnly()
    {
        lookOpens.Next();   // a state that is still being read does not open any more
        if (look is not { } was) return;
        look = null;
        StartLookSound(was.Document);
        was.Document?.Close();
        foreach (UIElement element in was.SwitchedOff) element.IsEnabled = true;
        ShowLookOnPanels();
        foreach (MenuItem item in was.MenuItems) item.IsEnabled = true;
        MainMenu.RemoveHandler(MenuItem.SubmenuOpenedEvent, was.MenuOpened);
        LookBanner.Visibility = Visibility.Collapsed;
        ExitPreviewItem.IsEnabled = false;
        if (was.Item.Parent is not null) was.Item.Close();
        was.Session.Dispose();
        if (was.Back is { } back && ItemOf(back) is { } tab)
        {
            tab.IsSelected = true;
            tab.IsActive = true;
            activeDocument = back;
        }

        historyGraph?.LookAt(null);
        RefreshTransport();
        ShowActive();
        Status.Text = "Back in the project. Nothing changed.";
    }

    // the one refusal of everything that would write or build; true when it was refused
    private bool RefusedInLook(string what)
    {
        if (look is null) return false;
        Say($"Not done ({what}): {StudioSession.LookOnlyRefusal}");
        return true;
    }

    private string NodeOfReference(string reference) => reference switch
    {
        _ when reference.StartsWith("line:", StringComparison.Ordinal) => historyModel?.HeadOf(reference[5..]) ?? reference,
        _ when reference.StartsWith("tag:", StringComparison.Ordinal) => historyModel?.History.Tags.FirstOrDefault(t => t.Name == reference[4..])?.NodeId ?? reference,
        _ => reference,
    };

    private void StartLook(StudioSession current, string nodeId, IReadOnlyDictionary<string, string> files, string path, string samples)
    {
        LookBannerSamples.Text = samples;
        LookBannerSamples.Visibility = samples.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        StudioSession revision = current.AtRevision(files);
        if (look is { } shown)
        {
            StudioSession before = shown.Session;
            (shown.Session, shown.NodeId, shown.Files) = (revision, nodeId, files);
            ShowLookFile(shown, path);
            before.Dispose();
        }
        else
        {
            activeDocument?.FlushRedux();   // leaving a document ends what was typed in it
            (activeDocument as SongDocument)?.StopRollPreview();
            LookOnlyPage page = new();
            LayoutDocument item = new() { ContentId = "look-only", Content = page };
            Look next = new(revision, nodeId, files, item, page, ActiveDocument);
            look = next;
            SwitchOff(next);
            ShowLookFile(next, path);
            item.Closed += (_, _) => { if (ReferenceEquals(look, next)) LeaveLookOnly(); };
            PlaceItem(item);
        }

        historyGraph?.LookAt(nodeId);
        RefreshTransport();
        Status.Text = $"You are looking at {LookName(nodeId)}, read-only.";
    }

    // the documents of the project, the panels that change it and the windows that belong to a song: off, and remembered so that only these come on again
    private void SwitchOff(Look next)
    {
        IEnumerable<UIElement> elements =
        [
            .. OpenDocuments().OfType<UIElement>(),
            Explorer, Toolbox, TemplatesView, AssistantView, KodaHelper, RecordButton,
            .. OwnedWindows.OfType<Window>().Where(w => w is not LayoutFloatingWindowControl and not VisualiserWindow).Select(w => w.Content).OfType<UIElement>(),
        ];
        foreach (UIElement element in elements)
        {
            if (!element.IsEnabled) continue;
            element.IsEnabled = false;
            next.SwitchedOff.Add(element);
        }

        // » holds copies: they follow the items of the menus themselves
        foreach (MenuItem top in MainMenu.Items.OfType<MenuItem>().Where(m => !ReferenceEquals(m, MenuMore))) SwitchOffItems(next, MenuName(top), top);
        // a menu that opens sets some of its items on again (its own handler runs first)
        next.MenuOpened = (_, e) =>
        {
            for (DependencyObject? at = e.OriginalSource as DependencyObject; at is not null; at = LogicalTreeHelper.GetParent(at))
            {
                if (at is MenuItem { Parent: Menu } top && !ReferenceEquals(top, MenuMore)) SwitchOffItems(next, MenuName(top), top);
            }
        };
        MainMenu.AddHandler(MenuItem.SubmenuOpenedEvent, next.MenuOpened, handledEventsToo: true);
        if (takes.IsOn) takes.Stop();   // it waits as a take; nothing is recorded into an older state
        Dispatcher.BeginInvoke(ShowLookOnPanels);
    }

    private static string MenuName(MenuItem top) => top.Header as string ?? AutomationProperties.GetName(top);

    private static void SwitchOffItems(Look next, string menu, MenuItem parent)
    {
        foreach (MenuItem item in parent.Items.OfType<MenuItem>())
        {
            // a submenu is as open as what is in it
            if (item.Items.OfType<MenuItem>().Any() && !LookOnlyRules.Closes(menu, item.Header as string))
            {
                SwitchOffItems(next, menu, item);
                if (item.Items.OfType<MenuItem>().Any(i => i.IsEnabled)) continue;
            }
            else if (LookOnlyRules.AllowsMenu(menu, item.Header as string, item.Tag as string)) continue;
            if (item.Command is null && !item.IsEnabled) continue;   // off already, for a reason of its own
            item.IsEnabled = false;
            if (!next.MenuItems.Contains(item)) next.MenuItems.Add(item);
        }
    }

    // shows one file of the state in the tab; the file before it closes
    private void ShowLookFile(Look shown, string path)
    {
        if (!shown.Files.TryGetValue(path, out string? text) || !LookOnlyRules.CanShow(path, text))
        {
            Say(path + " is not a text of that checkpoint.");
            return;
        }

        IStudioDocument? before = shown.Document;
        string full = Path.Combine(shown.Session.ProjectRoot, path.Replace('/', Path.DirectorySeparatorChar));   // security-ok: a name for the tab; nothing is read or written there
        IStudioDocument doc = string.Equals(Path.GetExtension(path), ".amplet", StringComparison.OrdinalIgnoreCase)
            ? LookSong(shown.Session, full, text)
            : LookText(shown.Session, full, text);
        doc.StatusChanged += line => Status.Text = line;
        doc.ApplyEditorSettings(settings.Editor);
        shown.Path = path;
        shown.Document = doc;
        shown.Page.Content = doc;
        shown.Item.Title = Path.GetFileName(path) + " · " + LookName(shown.NodeId) + " (read-only)";
        shown.Item.ToolTip = path + " as it was at " + LookName(shown.NodeId);
        StartLookSound(before);
        before?.Close();
        ShowLookBanner(shown);
        ShowActive();
    }

    private SongDocument LookSong(StudioSession revision, string full, string text)
    {
        SongDocument song = new(revision, full, text);
        song.ApplyControls(settings.Controls);
        song.ShowWaveforms(settings.Appearance.BlockWaveforms);
        song.ShowClipWaveforms(settings.Appearance.ClipWaveforms);
        song.ShowPlaylistTab(settings.Appearance.PlaylistTab);
        if ((look?.Document as SongDocument ?? lastSong) is { } beside) song.StandWhere(beside);
        song.SongOfNow = OpenDocuments().OfType<SongDocument>().FirstOrDefault(d => string.Equals(d.Path, full, StringComparison.OrdinalIgnoreCase));
        song.Checked += found =>
        {
            if (!ReferenceEquals(ActiveDocument, song)) return;
            ErrorList.Show(found);
            Properties.ShowChecked(song.SelectedNode, song.Parsed?.Spec ?? revision.Spec, song);
            ShowLcdSong(song);
        };
        song.SelectionChanged += _ => { if (ReferenceEquals(ActiveDocument, song)) ShowProperties(); };
        song.ViewShown += _ => { if (ReferenceEquals(ActiveDocument, song)) SyncViewButtons(); };
        song.EditRefused += () => { if (ReferenceEquals(ActiveDocument, song)) ShowProperties(); };   // a knob that was turned shows the value of the song again
        song.BlockPlayRequested += (_, _) => RefusedInLook("Play a block");
        song.PreviewPlayRequested += (_, _) => RefusedInLook("Play a preview");
        song.PortListenRequested += (_, _, _) => RefusedInLook("Listen to a block");
        song.ControlsWindowRequested += _ => RefusedInLook("Open the controls of a block");
        song.TypeDropped += (_, _) => RefusedInLook("Add a block");
        song.OpenFileAt += target =>
        {
            if (target.File is not null) OpenInLook(target.File, target.Line, target.Col);
        };
        song.OpenRequested += path => OpenInLook(revision.RelativePath(path), 1, 1);
        return song;
    }

    private TextFileDocument LookText(StudioSession revision, string full, string text)
    {
        TextFileDocument doc = new(revision, full, text);
        doc.Checked += found => { if (ReferenceEquals(ActiveDocument, doc)) ErrorList.Show(found); };
        return doc;
    }

    // a file the shown song names (an imported component, a sequence): as it was in that state
    private void OpenInLook(string relative, int line, int column)
    {
        if (look is not { } shown) return;
        string path = relative.Replace('\\', '/');
        ShowLookFile(shown, path);
        if (shown.Path == path) shown.Document?.GoToLine(line, column);
    }

    // a checkpoint by its message; its id only when it has none or is not in the history that was read
    private string LookName(string nodeId)
    {
        string message = historyModel?.Node(nodeId)?.Message.Trim() ?? string.Empty;
        return message.Length == 0 ? HistoryModel.ShortId(nodeId) : message.Length > 40 ? message[..39] + "…" : message;
    }

    private void ShowLookBanner(Look shown)
    {
        OutlineNode? node = historyModel?.Node(shown.NodeId);
        string branch = historyModel?.LineOf(shown.NodeId) is { } line ? $", branch {line}" : string.Empty;
        LookBannerText.Text = $"Read-only: {LookName(shown.NodeId)}{branch}. Nothing can change here.";
        LookBannerText.ToolTip = node is null ? null : $"{node.Message}\n{HistoryModel.ShortId(shown.NodeId)}  {HistoryModel.TimeText(node.At)}";
        settingLookFiles = true;
        try
        {
            LookBannerFiles.ItemsSource = shown.Files.Where(f => LookOnlyRules.CanShow(f.Key, f.Value)).Select(f => f.Key)
                .OrderByDescending(p => p.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            LookBannerFiles.SelectedItem = shown.Path;
        }
        finally
        {
            settingLookFiles = false;
        }

        ShowLookSides(shown);
        LookBanner.Visibility = Visibility.Visible;
        ExitPreviewItem.IsEnabled = true;
    }

    private bool settingLookFiles;   // the list of the banner is being filled: not a choice of the person

    private void LookBannerFileChosen(object sender, SelectionChangedEventArgs e)
    {
        if (settingLookFiles || look is not { } shown || LookBannerFiles.SelectedItem is not string path || path == shown.Path) return;
        ShowLookFile(shown, path);
    }

    // a tab of the project was chosen while an older state is shown: the state stays in front until the preview is left
    private void BackToLook()
    {
        if (look is not { } shown) return;
        Status.Text = "The documents of the project wait behind the preview: choose Exit preview to go back to them.";
        Dispatcher.BeginInvoke(() => { if (ReferenceEquals(look, shown)) shown.Item.IsActive = true; });
    }

    private async Task ChooseLookOnlyAsync()
    {
        if (NoHistoryHere()) return;
        await RefreshHistoryAsync();
        if (historyModel is not { } model)
        {
            Say(historyWhy ?? "There is no history yet: make a checkpoint first.");
            return;
        }

        IReadOnlyList<(string, string)> rows = [.. model.CompareRefs(null, null).Select(r => (r.Reference, r.Label))];
        if (new HistoryPickDialog("Look only", "Which checkpoint do you want to look at? It opens read-only; your work stays as it is.", "Look at it", rows).Ask(this) is { } reference)
        {
            await EnterLookOnlyAsync(reference);
        }
    }

    // what is shown, and what was switched off for it
    private sealed class Look(StudioSession session, string nodeId, IReadOnlyDictionary<string, string> files, LayoutDocument item, LookOnlyPage page, IStudioDocument? back)
    {
        public StudioSession Session { get; set; } = session;

        public string NodeId { get; set; } = nodeId;

        public IReadOnlyDictionary<string, string> Files { get; set; } = files;

        public LayoutDocument Item { get; } = item;

        public LookOnlyPage Page { get; } = page;

        public IStudioDocument? Back { get; } = back;

        public string Path { get; set; } = string.Empty;

        public IStudioDocument? Document { get; set; }

        public List<UIElement> SwitchedOff { get; } = [];

        public List<MenuItem> MenuItems { get; } = [];

        public RoutedEventHandler MenuOpened { get; set; } = (_, _) => { };
    }
}
