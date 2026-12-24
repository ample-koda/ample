using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Audio.IO;
using AvalonDock.Controls;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The open files as AvalonDock documents: every file is a tab of the document area that can be dragged out into a window of its own and
/// back in, next to other tabs or on its own. Closing asks first when the file has changes.
/// </summary>
public partial class MainWindow
{
    private readonly HashSet<LayoutDocument> documentCloseConfirmed = [];   // documents whose close was already decided (the question was answered)
    private IStudioDocument? activeDocument;                         // the last document that had the focus (a tool panel with the focus does not change it)

    private List<LayoutDocument> DocumentItems() =>
        [.. Dock.Layout.Descendents().OfType<LayoutDocument>().Where(d => d.Content is IStudioDocument)];

    /// <summary>The assistant of a project: Codex, started by the Studio when the person looks at the panel (the work folders lie next to the settings, never in the project).</summary>
    private string providerInUse = "codex";

    /// <summary>Claude's two acceptances; the safe answer is the last.</summary>
    private bool AcknowledgeClaude(bool manual) => manual
        ? ChoiceDialog.Ask(this, "The Studio approves for you",
            "In manual mode Claude asks before each step. The Studio answers those questions itself: it approves what stays inside the copy "
            + "and refuses the rest. You do not see them.\n\nThat check is the Studio's own, not a sandbox.",
            ["Approve for me", "Cancel"]) == 0
        : ChoiceDialog.Ask(this, "Claude has no real sandbox",
            "Claude works on a copy of your project, and the Studio limits what it may do. That is not a sandbox: with the right prompts, "
            + "including instructions hidden in a file, a sample name or anything else it reads, Claude may be able to read or change things "
            + "outside the copy, anywhere your Windows account can. What it reads is sent to Anthropic.\n\n"
            + "You use Claude with your own Anthropic account or API key, under your own agreement with Anthropic: follow Anthropic's terms "
            + "and usage policy. Claude can be wrong or out of date; check what it tells you. AMPLE is not affiliated with or endorsed by "
            + "Anthropic.\n\nUse it only if you accept this.",
            ["I accept the risk", "Cancel"]) == 0;

    private bool AcknowledgeBrowser() => ChoiceDialog.Ask(
        this,
        "Claude uses your Chrome",
        "Claude can then read pages and click in your own Chrome, where you are signed in. A page can carry instructions that Claude follows, "
            + "and what it reads goes to Anthropic. The Claude in Chrome extension asks per site.\n\nUse it only if you accept this.",
        ["I accept", "Cancel"]) == 0;

    private ClaudeOptions ClaudeOptionsNow()
    {
        AssistantSettings chosen = settings.Assistant;
        return new ClaudeOptions(chosen.ClaudeModel, chosen.Effort.Length > 0 ? chosen.Effort : "low", chosen.ClaudeManual, chosen.ClaudeAccepted, chosen.ClaudeManualAccepted, chosen.ClaudeBrowser);
    }

    private void UseAssistant(string projectRoot)
    {
        if (AssistantView.Backend is IAsyncDisposable old) _ = old.DisposeAsync().AsTask();
        if (KodaHelper.Backend is IAsyncDisposable oldKoda) _ = oldKoda.DisposeAsync().AsTask();
        AssistantView.ProjectRoot = projectRoot;   // live changes are captured there, so Undo can bring them back
        KodaHelper.ProjectRoot = () => projectRoot;
        KodaHelper.Level = () => audio.CurrentPeak;
        // R3: pointed at exactly one block, Koda's neon follows that block; else the spectrum of the whole output
        KodaHelper.LinkedLevel = () => kodaPointed.Count == 1 && ActiveSong is { } song && song.Parsed?.Blocks.Any(b => b.Name == kodaPointed.First()) == true
            ? song.LitLevel(kodaPointed.First()) : null;
        float[] recent = new float[1024];
        KodaHelper.Spectrum = () =>
        {
            Playback.StudioAudioOutput.Shared.Recent(recent);
            return Playback.LiveSpectrum.Bands(recent, 48000);
        };
        if (PictureRun) return;
        string work = Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath) ?? Path.GetTempPath(), "assistant");
        Func<string, string[]> tools = copy => AssistantTools.CodexArguments(Environment.ProcessPath ?? string.Empty, copy, projectRoot);   // the Studio itself offers the AMPLE tools
        string mine = AssistantSessionStore.ProjectFolder(work, projectRoot);   // R1: each project keeps its own conversations, so a resume never mixes projects
        providerInUse = settings.Assistant.Provider;
        if (providerInUse == "claude")
        {
            Func<string, string> config = copy => ClaudeAssistantBackend.McpConfig(Environment.ProcessPath ?? string.Empty, copy, projectRoot);
            AssistantView.Backend = new ClaudeAssistantBackend(projectRoot, Path.Combine(mine, "claude"), ClaudeOptionsNow, config);
            KodaHelper.Backend = new ClaudeAssistantBackend(projectRoot, Path.Combine(mine, "claude-koda"), ClaudeOptionsNow, config);
            return;
        }

        AssistantView.Backend = new CodexAssistantBackend(projectRoot, mine, null, () => AssistantOptionsNow(work, projectRoot), tools) { Grants = GrantsNow() };
        // Koda has its own, so it can answer while the assistant works
        KodaHelper.Backend = new CodexAssistantBackend(projectRoot, Path.Combine(mine, "koda"), null, () => KodaOptionsNow(work, projectRoot), tools);
    }

    /// <summary>What Koda looks at: the selected block, or the selected text of the source, or the file in view.</summary>
    private KodaSubject KodaSubjectNow()
    {
        if (session is not { } open || ActiveDocument is not { } doc) return new KodaSubject(string.Empty, string.Empty, string.Empty);
        SongDocument? song = doc as SongDocument;
        return new KodaSubject(open.RelativePath(doc.Path), song?.SelectedNode?.Name ?? string.Empty, song?.SelectedSource ?? string.Empty);
    }

    private void ApplyKodaSetting()
    {
        ShowKodaItem.IsChecked = settings.Assistant.KodaOn;
        KodaHelper.SetShown(settings.Assistant.KodaOn && !PictureRun);
        KodaHelper.MoveTo(settings.Assistant.KodaX, settings.Assistant.KodaY);   // where the person put Koda
        KodaHelper.Restore(settings.Assistant.KodaAtEdge, settings.Assistant.KodaMuted);   // R3: muted and at the edge, as it was left
        ApplyRisk();
    }

    /// <summary>Draft, live or bare metal, as the settings hold it: Koda's pill, dot and look, and the switch of the Assistant panel.</summary>
    private void ApplyRisk()
    {
        KodaHelper.SetRisk(settings.Assistant.Risk);
        AssistantView.SetRisk(settings.Assistant.Risk);
    }

    /// <summary>The pill of Koda or the switch of the panel asks for a state: live and bare metal are acknowledged once, then the state is kept in the settings.</summary>
    private void ChooseRisk(string wanted)
    {
        string before = settings.Assistant.Risk;
        KodaRisk.Choose(settings.Assistant, wanted, AcknowledgeLive);
        ApplyRisk();
        if (before != settings.Assistant.Risk && !PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>The first-use acknowledgement of live and bare metal (asked once; the answer that changes nothing is the last).</summary>
    private bool AcknowledgeLive(string risk) =>
        ChoiceDialog.Ask(this, "Live changes: " + KodaRisk.Label(risk), KodaRisk.AcknowledgeText, ["I understand, turn it on", "Keep drafts"]) == 0;

    private void SetKoda(bool on)
    {
        settings.Assistant.KodaOn = on;
        ApplyKodaSetting();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void ToggleKodaClick(object sender, RoutedEventArgs e) => SetKoda(ShowKodaItem.IsChecked);

    private readonly HashSet<string> kodaPointed = new(StringComparer.Ordinal);   // what the person pointed Koda at (a drag from Koda), while it holds

    private Point? kodaAimAt;   // where the pointer is while Koda is aimed (window coordinates), for the line that follows it

    // the pointer moves while Koda is aimed: one line follows it until the aim ends (as the web's aim line)
    private void KodaAiming(Point? at)
    {
        bool started = kodaAimAt is null && at is not null;
        kodaAimAt = at;
        if (!started) return;
        KodaLines.Look(
            () => kodaAimAt is { } p ? new Rect(TranslatePoint(p, KodaLines), new Size(1, 1)) : null,
            () => kodaAimAt is not null);
    }

    // the document tab under a point of the window, or null (Koda can look at a whole file: the tab of a song)
    private (LayoutDocumentTabItem Tab, IStudioDocument Doc)? TabAt(Point inWindow)
    {
        if (InputHitTest(inWindow) is not DependencyObject hit) return null;
        for (DependencyObject? at = hit; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is LayoutDocumentTabItem { Model: LayoutDocument { Content: IStudioDocument doc } } tab) return (tab, doc);
        }

        return null;
    }

    // the person pointed Koda at a point of the window (Ctrl and drag from Koda, as on the web): what is there is selected and Koda looks at it; Ctrl+Shift adds
    private void KodaAimed(Point inWindow, bool add)
    {
        if (TabAt(inWindow) is { } tabbed)
        {
            // a tab: Koda looks at the whole file, which becomes the active one (a question then goes about the file)
            if (!add)
            {
                kodaPointed.Clear();
                KodaLines.Clear();
            }

            if (ItemOf(tabbed.Doc) is { } item) item.IsActive = true;
            string key = "file " + tabbed.Doc.Path;
            if (!kodaPointed.Add(key)) return;
            LayoutDocumentTabItem tab = tabbed.Tab;
            KodaLines.Look(
                () => tab.IsVisible ? tab.TransformToVisual(KodaLines).TransformBounds(new Rect(tab.RenderSize)) : null,
                () => kodaPointed.Contains(key));
            Status.Text = (add ? "Koda also looks at " : "Koda looks at ") + Path.GetFileName(tabbed.Doc.Path) + ". Ask Koda about it from its bubble.";
            return;
        }

        if (ActiveSong is not { } song || song.KodaAim(inWindow, this) is not { } what)
        {
            Status.Text = "Koda looks at a block on the board, a line in the Source view or the tab of a file: let go on one.";
            return;
        }

        if (!add)
        {
            kodaPointed.Clear();
            KodaLines.Clear();
        }

        if (!kodaPointed.Add(what)) return;
        bool line = what.StartsWith("line ", StringComparison.Ordinal);
        KodaLines.Look(() => song.KodaTarget(line ? string.Empty : what, line, KodaLines), () => kodaPointed.Contains(what) && ReferenceEquals(ActiveSong, song));
        Status.Text = (add ? "Koda also looks at " : "Koda looks at ") + what + ". Ask Koda about it from its bubble.";
    }

    /// <summary>A line from Koda to what Koda looks at (the block on the board or the selected text), for as long as the bubble is open.</summary>
    private void KodaLookAt(KodaSubject subject)
    {
        SongDocument? song = ActiveSong;
        if (song is null || (subject.Block.Length == 0 && subject.Selection.Length == 0)) return;
        KodaLines.Look(() => song.KodaTarget(subject.Block, subject.Selection.Length > 0, KodaLines), () => KodaHelper.BubbleOpen && ReferenceEquals(ActiveSong, song));
    }

    /// <summary>While Koda thinks, a short pink line glances at each block that a line of the assistant's work names.</summary>
    private void KodaGlance(string text)
    {
        if (ActiveSong is not { Parsed: { } parsed } song) return;
        foreach (string block in KodaStrand.NamedBlocks(text, parsed.Blocks.Select(b => b.Name)))
        {
            KodaLines.Glance(() => song.KodaTarget(block, false, KodaLines));
        }
    }

    /// <summary>"Ask Koda about this" in a context menu: Koda comes (when it was put away) and opens its bubble on what is in view.</summary>
    private void AskKodaNow()
    {
        if (!settings.Assistant.KodaOn) SetKoda(true);
        KodaHelper.OpenAndExplain();   // as the web: what the documentation and the song say first, a question to the model after it
    }

    /// <summary>A question from the menu of a tracker: Koda comes and is asked it, with the place in the pattern.</summary>
    private void AskKodaAbout(KodaSubject subject, string question, bool changes)
    {
        if (!settings.Assistant.KodaOn) SetKoda(true);
        KodaHelper.AskAbout(subject, question, changes);
        Activate();   // the tracker can be in a window of its own, in front of Koda
    }

    /// <summary>What the person chose for the assistant, read for every request: an own sign-in lives in a Codex home next to the work folders.</summary>
    /// <summary>Koda's options: those of the assistant, with Koda's own Codex home when the person chose that.</summary>
    private AssistantOptions KodaOptionsNow(string work, string project)
    {
        AssistantOptions options = AssistantOptionsNow(work, project) with { OwnTools = false };   // Koda is a small helper: the person's own tools stay with the assistant
        return settings.Assistant.KodaIdentity == AssistantSettings.IdentityOwn ? options with { CodexHome = Path.Combine(work, "koda-codex-home") } : options;
    }

    private async void SignKodaInClick(object sender, RoutedEventArgs e)
    {
        if (settings.Assistant.KodaIdentity != AssistantSettings.IdentityOwn)
        {
            ChoiceDialog.Ask(this, "Sign Koda in", "Koda uses the sign-in of the assistant. Choose Settings > Assistant > Koda's sign-in to give Koda one of its own.", ["Close"]);
            return;
        }

        if (KodaHelper.Backend is not IAssistantSignIn signer) return;
        try
        {
            AssistantSignIn started = await Task.Run(() => signer.StartSignInAsync(CancellationToken.None));
            // only an https address of the sign-in page of OpenAI is opened (the rule of the assistant panel)
            if (ChoiceDialog.Ask(this, "Sign Koda in", "Open the sign-in page and type this code: " + started.Code, ["Open page", "Cancel"]) != 0
                || !CodexSignIn.IsSignInAddress(started.Url))
            {
                started.Cancel();
                return;
            }

            // security-ok: UseShellExecute opens this one address after the check above, in the browser of the person
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(started.Url) { UseShellExecute = true });
            bool ok = await started.Completed;
            ChoiceDialog.Ask(this, "Sign Koda in", ok ? "Koda is signed in." : "Signing in did not finish.", ["Close"]);
        }
        catch (AssistantException exception)
        {
            ChoiceDialog.Ask(this, "Sign Koda in", exception.Message, ["Close"]);
        }
    }

    // R2: the permissions live in the person's settings; the list is replaced, never changed in place, because the assistant reads it from its own thread
    private AssistantGrants GrantsNow() => new(
        () => settings.Assistant.WriteOutside == AssistantSettings.OutsideNever,
        () => settings.Assistant.Grants,
        grant => Dispatcher.Invoke(() => KeepGrants([.. settings.Assistant.Grants, grant])));

    private void KeepGrants(List<AssistantGrant> grants)
    {
        settings.Assistant.Grants = grants;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void AssistantPermissionsClick(object sender, RoutedEventArgs e) =>
        new AssistantGrantsWindow(() => settings.Assistant.Grants, grant => KeepGrants([.. settings.Assistant.Grants.Where(g => g != grant)])) { Owner = this }.ShowDialog();

    private AssistantOptions AssistantOptionsNow(string work, string project)
    {
        AssistantSettings chosen = settings.Assistant;
        return new AssistantOptions(
            chosen.Mode,
            chosen.Model.Length > 0 ? chosen.Model : null,
            chosen.Effort.Length > 0 ? chosen.Effort : null,
            chosen.Identity == AssistantSettings.IdentityOwn ? Path.Combine(work, "codex-home") : null,
            chosen.Risk,
            SystemUserSettings.Resolve(AmpleHome.DefaultPath(), SystemUserSettings.CodexOwnTools, project).IsOn,   // read for every request
            chosen.Sessions == AssistantSettings.SessionsTogether);
    }

    /// <summary>The models Codex offered are kept for the list of choices in the settings.</summary>
    private void AssistantModelsKnown(IReadOnlyList<string> models)
    {
        if (models.Count == 0 || models.SequenceEqual(settings.Assistant.KnownModels)) return;
        settings.Assistant.KnownModels = [.. models];
        settings.Assistant.Normalize();
        AssistantSettingsLists.Known = settings.Assistant.KnownModels;
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
    }

    /// <summary>The files an accepted proposal wrote: the ones that are open show the new text at once (Undo brings the old text back).</summary>
    private void AssistantAccepted(IReadOnlyList<string> paths)
    {
        ShowChangedFiles(paths, "Accepted from the assistant (Undo brings the old text back).");
        Status.Text = $"The assistant's changes are in {paths.Count} file(s).";
    }

    /// <summary>A live change was undone: the files that are open show the old text again.</summary>
    private void LiveReverted(IReadOnlyList<string> paths)
    {
        ShowChangedFiles(paths, "The live change was undone.");
        Status.Text = $"The live change was undone in {paths.Count} file(s).";
    }

    private void ShowChangedFiles(IReadOnlyList<string> paths, string description)
    {
        if (session is not { } open) return;
        foreach (string relative in paths)
        {
            string full;
            try
            {
                full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), open.ProjectRoot, relative);
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                continue;
            }

            IStudioDocument? doc = OpenDocuments().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
            if (doc is null || !File.Exists(full)) continue;
            string fresh = File.ReadAllText(full);
            doc.RestoreText(fresh, description);
            diskKnown.AddOrUpdate(doc, fresh);   // the file was read on purpose: not a conflict
        }
    }

    internal IEnumerable<IStudioDocument> OpenDocuments() => DocumentItems().Select(d => (IStudioDocument)d.Content).ToList();

    private LayoutDocument? ItemOf(IStudioDocument doc) => DocumentItems().FirstOrDefault(d => ReferenceEquals(d.Content, doc));

    /// <summary>Gets the document that has the focus, or the last one that had it, or the last open one; null when none is open.</summary>
    private IStudioDocument? ActiveDocument => look?.Document is { } shown ? shown : activeDocument is { } active && ItemOf(active) is not null ? active : OpenDocuments().LastOrDefault();

    private static string TabTitle(IStudioDocument doc) => Path.GetFileName(doc.Path) + (doc.Dirty ? "*" : string.Empty);

    /// <summary>
    /// The menu of a document tab (right click): what the docking library offers (float, dock, close, close the others, close all) and what the Studio adds
    /// (copy the path, show the file in the Solution Explorer). The commands are the library's, so every close goes through the Studio's question about changes.
    /// </summary>
    private void BuildDocumentMenu()
    {
        ContextMenu menu = new();
        MenuItem Command(string header, Func<LayoutItem, ICommand?> command)
        {
            MenuItem item = new() { Header = header };
            item.Tag = command;
            menu.Items.Add(item);
            return item;
        }

        Command("Float", i => i.FloatCommand);
        Command("Dock as document", i => i.DockAsDocumentCommand);
        Command("Close", i => i.CloseCommand);
        Command("Close all but this", i => i.CloseAllButThisCommand);
        Command("Close all", i => i.CloseAllCommand);
        menu.Items.Add(new Separator());
        MenuItem revert = new() { Header = "Revert" };
        revert.Click += (_, _) => RevertDocument(TabOf(menu));
        menu.Items.Add(revert);
        MenuItem copy = new() { Header = "Copy full path" };
        copy.Click += (_, _) => { if (TabOf(menu) is { } doc) CopyPath(doc); };
        menu.Items.Add(copy);
        MenuItem reveal = new() { Header = "Show in Solution Explorer" };
        reveal.Click += (_, _) => { if (TabOf(menu) is { } doc) { ShowPanel("explorer"); Explorer.Reveal(doc.Path); } };
        menu.Items.Add(reveal);
        // the commands belong to the tab the menu was opened on: they are given to the items when it opens
        menu.Opened += (_, _) =>
        {
            LayoutItem? target = ItemOfMenu(menu);
            foreach (MenuItem item in menu.Items.OfType<MenuItem>().Where(i => i.Tag is Func<LayoutItem, ICommand?>))
            {
                ICommand? command = target is null ? null : ((Func<LayoutItem, ICommand?>)item.Tag)(target);
                item.Command = command;
                item.IsEnabled = command is not null && command.CanExecute(null);
            }
        };
        AddHeaderChoices(menu);
        Dock.DocumentContextMenu = menu;
    }

    // a right click on the title of a floating window opens the menu without a target: it then carries the tab itself
    private static LayoutItem? ItemOfMenu(ContextMenu menu) => ((menu.PlacementTarget as FrameworkElement)?.DataContext ?? menu.DataContext) switch
    {
        LayoutItem item => item,
        LayoutContent { } content => content.Root?.Manager?.GetLayoutItemFromModel(content),
        _ => null,
    };

    private static IStudioDocument? TabOf(ContextMenu menu) => (ItemOfMenu(menu)?.LayoutElement as LayoutDocument)?.Content as IStudioDocument;

    /// <summary>Puts the full path of a file on the clipboard (the clipboard can be in use by another program: that is said, not thrown).</summary>
    private void CopyPath(IStudioDocument doc)
    {
        try
        {
            Clipboard.SetText(doc.Path);
            Say("Copied the path of " + Path.GetFileName(doc.Path) + ".");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Say("The clipboard is in use by another program: try again.", ToastKind.Error);
        }
    }

    /// <summary>A click with the middle mouse button on a document tab closes it, through the same question as the close button.</summary>
    private void DockMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            KeepPreviewTabAt(source);   // a double click on a preview tab keeps it (H1)
            return;
        }

        if (e.ChangedButton != MouseButton.Middle) return;
        for (DependencyObject? at = source; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not LayoutDocumentTabItem tab) continue;
            if (tab.Model is LayoutDocument { Content: IStudioDocument } item)
            {
                e.Handled = true;
                RunClose(item);
            }

            return;
        }
    }

    /// <summary>Follows the focus: a document that gets it becomes the active one and the tool windows show it.</summary>
    private void ActiveContentChanged(object? sender, EventArgs e)
    {
        if (Dock.ActiveContent is IStudioDocument && LookOnly)
        {
            BackToLook();
            return;
        }

        if (Dock.ActiveContent is BranchesView or HistoryGraphView or CompareView) RunHistory(RefreshHistoryAsync);   // another program can have changed the history
        if (Dock.ActiveContent is not IStudioDocument doc || ReferenceEquals(doc, activeDocument)) return;
        activeDocument?.FlushRedux();   // leaving a document ends what was typed in it
        (activeDocument as SongDocument)?.StopRollPreview();   // and the Play of its roll
        activeDocument = doc;
        activation.Touch(doc.Path);   // the list of open files shows the one used last first (H3)
        ShowActive();
        WarmNotesWhenIdle(doc);
    }

    // the notes of the song that is chosen are made in the background once the window is idle, so Play in Pulse does not wait for them
    private void WarmNotesWhenIdle(IStudioDocument doc)
    {
        if (doc is SongDocument song) WarmNotesWhenIdle(song);
    }

    private readonly WarmGate warmGate = new();

    private void WarmNotesWhenIdle(SongDocument song) => Dispatcher.BeginInvoke(
        System.Windows.Threading.DispatcherPriority.ApplicationIdle,
        () =>
        {
            if (!ReferenceEquals(activeDocument, song)) return;   // another song was chosen meanwhile
            if (!warmGate.Ask(song, song.Text)) return;   // the same song and text again (a layout reset): its pass ran, and its status line must stay
            // fire-and-forget-ok: WarmNotes catches and traces every failure itself; Play makes the notes when this did not
            _ = FuseChainHost.Shared?.WarmNotes(song);
        });

    /// <summary>Shows or hides the icons in the tabs of the open files, as the settings say.</summary>
    private void ApplyTabIcons()
    {
        foreach (LayoutDocument item in DocumentItems())
        {
            item.IconSource = settings.Appearance.TabIcons ? FileIcons.ImageOf(((IStudioDocument)item.Content).Path) : null;
        }
    }

    /// <summary>Adds a document as a tab in the document area and makes it the active one.</summary>
    private ReduxView? reduxView;

    /// <summary>Opens AMPLE Redux as a tab of the document area (one tab; a second request selects it), for the open project.</summary>
    private void ShowRedux(bool onlyActiveFile = false)
    {
        if (session is not { } current)
        {
            Status.Text = "No project open";
            return;
        }

        LayoutDocument? item = Dock.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => d.Content is ReduxView);
        if (item is null || reduxView is null)
        {
            reduxView = new ReduxView((before, matches, token) => current.ReadReduxPageAsync(before, matches, token), (entry, token) => RebuildAsync(current, entry, token), RestoreFromRedux)
            {
                ReadSize = current.ReduxSizeAsync,
            };
            reduxView.CleanupRequested += () => _ = CleanupReduxAsync(current);
            LinkRedux(reduxView);   // the revision a step went into, and back (MainWindow.Branches.cs)
            item = new LayoutDocument { Title = "AMPLE Redux", ToolTip = "The black box of " + current.ProjectRoot, ContentId = "redux", Content = reduxView };
            PlaceItem(item);
        }

        reduxView.SetCurrentFile(ActiveDocument is { } doc ? current.RelativePath(doc.Path) : null);
        if (onlyActiveFile) reduxView.OnlyCurrentFile();
        item.IsSelected = true;
        item.IsActive = true;
        reduxView.Reload();
    }

    /// <summary>
    /// Rebuilds the text of a file at a Redux step: from the text now (the open editor's, with its typing flushed, or the file on disk) back through the steps of that file, page by page.
    /// </summary>
    private async Task<(ReduxVersion? Version, string? Problem)> RebuildAsync(StudioSession current, ReduxEntry entry, CancellationToken cancellationToken)
    {
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, entry.Path);   // a path from the journal is checked like any other
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
        {
            return (null, "This file cannot be rebuilt: " + ex.Message);   // a path that leaves the project (it threw past the preview before)
        }

        if (Ample.Audio.IO.ProjectPath.IsPrivate(entry.Path)) return (null, "This file is private to AMPLE.");
        IStudioDocument? open = OpenDocuments().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
        open?.FlushRedux();
        string textNow = open?.Text ?? (File.Exists(full) ? await File.ReadAllTextAsync(full, cancellationToken) : string.Empty);
        List<ReduxTextStep> steps = [];
        long before = long.MaxValue;
        for (int page = 0; page < 50; page++)   // at most 10,000 steps back
        {
            IReadOnlyList<Ample.Storage.BlackBox.JournalRecord> records = await current.ReadReduxPageAsync(
                before, r => r.Seq >= entry.Seq && r.Kind.StartsWith("studio.step.", StringComparison.Ordinal) && ReduxEntry.From(r).IsAbout(entry.Path), cancellationToken);
            steps.AddRange(records.Select(r => ReduxTextStep.From(r.Seq, r.PayloadJson)));
            if (records.Count < ReduxView.PageSize || records[^1].Seq <= entry.Seq) break;
            before = records[^1].Seq;
        }

        return await Task.Run(
            () =>
            {
                ReduxVersion? version = ReduxHistory.At(textNow, steps, entry.Seq, out string? problem);   // the walk over the steps runs off the UI thread
                return (version, problem);
            },
            cancellationToken);
    }

    /// <summary>Puts a text from Redux back into its file (opened when it is not) as one change that can be undone.</summary>
    private async void RestoreFromRedux(ReduxEntry entry, string text, string label)
    {
        if (session is not { } current) return;
        string full;
        try
        {
            full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), current.ProjectRoot, entry.Path);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or Ample.Core.Abstractions.AmpleException)
        {
            Status.Text = "This file cannot be restored: " + ex.Message;
            return;
        }

        IStudioDocument? doc = await OpenFileAsync(full);
        if (doc is null) return;
        if (!DryRunWindow.Confirm(this, DryRunPlan.ForRestore(entry.Path, doc.Text, text, label))) return;   // M12: the file and how many lines change
        doc.RestoreText(text, "Restored " + label + ".");
        Say("Restored " + System.IO.Path.GetFileName(full) + " as it was at " + label + " (Undo takes it back).");
    }

    /// <summary>
    /// Cleans up AMPLE Redux with the project's rules: an exact preview first (what becomes a summary, what goes, what can then no longer be restored, the sizes), then the person decides.
    /// The cleanup covers exactly what was previewed; when a record came in between, it asks to preview again.
    /// </summary>
    private async Task CleanupReduxAsync(StudioSession current)
    {
        (Ample.Storage.BlackBox.CompactionPreview preview, Ample.Storage.Projects.BlackBoxSettings rules) found;
        try
        {
            using (BeginBusy("Looking at what a cleanup would remove…", null)) found = await current.PreviewReduxCleanupAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            Status.Text = "AMPLE Redux could not be read: " + ex.Message;
            return;
        }

        if (!ReferenceEquals(current, session)) return;
        string text = ReduxCleanup.Describe(found.preview, found.rules);
        if (!ReduxCleanup.HasWork(found.preview))
        {
            ChoiceDialog.Ask(this, "Clean up AMPLE Redux", text, ["Close"]);
            return;
        }

        DryRunPlan dry = DryRunPlan.ForSummary("Clean up AMPLE Redux", text, found.preview.BytesBefore, found.preview.BytesAfter);
        if (!DryRunWindow.Confirm(this, dry)) return;   // M12: the one dry-run window, with the sizes
        try
        {
            Ample.Storage.BlackBox.CompactionResult result;
            using (BeginBusy("Cleaning up AMPLE Redux…", null)) result = await current.CleanupReduxAsync(found.preview.ThroughSequence, CancellationToken.None);
            Status.Text = $"Cleaned up AMPLE Redux: {result.Thinned} part(s) became summaries, {result.Deleted} old summary file(s) removed; now {ReduxCleanup.Size(result.TotalBytes)}.";
        }
        catch (Ample.Core.Abstractions.AmpleException ex) when (ex.DiagnosticCode == "AMP5285")
        {
            Status.Text = "AMPLE Redux changed after the preview; nothing was removed. Choose Clean up again to see the new preview.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            Status.Text = "The cleanup did not run: " + ex.Message;
        }

        reduxView?.Reload();
    }

    /// <summary>Closes the Redux tab (the project it reads is gone or another one is opened).</summary>
    private void CloseRedux()
    {
        foreach (LayoutDocument item in Dock.Layout.Descendents().OfType<LayoutDocument>().Where(d => d.Content is ReduxView).ToList()) item.Close();
        reduxView = null;
        CloseHistoryTabs();   // they show the history of that project
    }

    private void AddDocument(IStudioDocument doc, bool preview = false)
    {
        doc.DirtyChanged += () =>
        {
            if (doc.Dirty) KeepPreview(doc);   // an edit keeps a preview tab open (H1)
            if (ItemOf(doc) is { } item) item.Title = TabTitle(doc);
            ShowChanges();
            ReadChangesSoon();
        };
        WatchDisk(doc);   // M13: the text of the file as the Studio knows it, to see a change by another program
        LayoutDocument item = NewItem(doc);
        if (preview) MarkPreview(item);   // the preview tab before it is replaced (MainWindow.Preview.cs)
        PlaceItem(item);
        activeDocument = doc;
        activation.Touch(doc.Path);
        ShowActive();
        WarmNotesWhenIdle(doc);   // the tab-change event that follows sees this document active already and does nothing
    }

    private LayoutDocument NewItem(IStudioDocument doc)
    {
        LayoutDocument item = new() { Title = TabTitle(doc), ToolTip = doc.Path, ContentId = "doc:" + Guid.NewGuid().ToString("N"), Content = doc };
        // the docking library asks before it closes a document: the question (and a save) can take time, so it is answered afterwards
        item.IconSource = settings.Appearance.TabIcons ? FileIcons.ImageOf(doc.Path) : null;
        item.Closing += (_, e) =>
        {
            if (documentCloseConfirmed.Remove(item)) return;
            e.Cancel = true;
            RunClose(item);
        };
        return item;
    }

    private void PlaceItem(LayoutDocument item)
    {
        LayoutDocumentPane? pane = Dock.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
        if (pane is null)
        {
            pane = new LayoutDocumentPane();
            Dock.Layout.RootPanel.Children.Add(pane);
        }

        pane.Children.Add(item);
        item.IsSelected = true;
        item.IsActive = true;
    }

    /// <summary>Puts back the documents that a loaded layout does not have (a saved or default layout has none of this session's files).</summary>
    private void ReattachDocuments(IReadOnlyList<IStudioDocument> open, IStudioDocument? active)
    {
        foreach (IStudioDocument doc in open)
        {
            if (ItemOf(doc) is null) PlaceItem(NewItem(doc));
        }

        if (active is not null && ItemOf(active) is { } item)
        {
            item.IsSelected = true;
            item.IsActive = true;
            activeDocument = active;
            WarmNotesWhenIdle(active);
        }
    }

    /// <summary>Selects the tab of a file that is open already and returns its document, or null.</summary>
    private IStudioDocument? ShowOpen(string full)
    {
        foreach (LayoutDocument item in DocumentItems())
        {
            var doc = (IStudioDocument)item.Content;
            if (!string.Equals(doc.Path, full, StringComparison.OrdinalIgnoreCase)) continue;
            item.IsSelected = true;
            item.IsActive = true;
            activeDocument = doc;
            WarmNotesWhenIdle(doc);
            return doc;
        }

        return null;
    }

    /// <summary>Closes every document without asking (the person already decided about the changes).</summary>
    private void CloseAllDocuments()
    {
        LeaveLookOnly();
        foreach (LayoutDocument item in DocumentItems())
        {
            ((IStudioDocument)item.Content).Close();
            documentCloseConfirmed.Add(item);
            item.Close();
        }

        previewItem = null;
        activeDocument = null;
    }

    /// <summary>Closes a document in the background; a failure is shown in the status bar and written to the log instead of being lost with the task.</summary>
    private async void RunClose(LayoutDocument item)
    {
        try
        {
            await CloseDocumentAsync(item);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Say("Could not close the file: " + ex.Message, ToastKind.Error);
            File.AppendAllText(Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "errors.log"), $"{DateTime.Now:s} close failed: {ex}{Environment.NewLine}");
        }
    }

    /// <summary>Closes a document (asks first when the file has changes). Returns false when the person cancelled or the save failed.</summary>
    private async Task<bool> CloseDocumentAsync(LayoutDocument item, bool remember = true)
    {
        if (item.Content is not IStudioDocument doc) return true;
        if (RefusedInLook("Close a file of the project")) return false;
        if (!await SettleEditsAsync([doc])) return false;
        if (ItemOf(doc) is null) return true;   // closed meanwhile
        if (doc is SongDocument closing && !SettleTake(closing)) return false;   // before the changes: a take that is kept is one
        if (doc.Dirty)
        {
            // plan 101 and plan/native-studio-redux.md: a changed file is never thrown away without a trace
            int answer = ChoiceDialog.Ask(
                this,
                Product.Title,
                $"{Path.GetFileName(doc.Path)} has changes that are not saved. A draft can be kept and is offered again when the file is opened; closing without saving keeps the text in AMPLE Redux.",
                ["Save and close", "Keep a draft and close", "Close without saving", "Cancel"]);
            if (answer == 3) return false;
            if (answer == 0 && !await TrySaveCurrentAsync(doc)) return false;
            if (answer == 1 && !doc.KeepDraft())
            {
                Say("The draft could not be written, so the file stays open.", ToastKind.Error);
                return false;
            }

            if (answer == 2)
            {
                doc.DiscardChanges();
                if (session is { } open) await open.Redux.FlushAsync(TimeSpan.FromSeconds(3));   // the text is in the journal before it is gone from the window
            }
        }

        if (ItemOf(doc) is null) return true;   // closed meanwhile (a second click while the question was open)
        if (remember) NoteClosed(doc);   // Ctrl+Shift+T brings it back (MainWindow.Tabs.cs); a replaced preview tab does not come back
        doc.Close();
        builds.CancelFor(doc);
        if (ReferenceEquals(doc, playingSong))
        {
            StopAudio();
            playingSong = null;
            freeRegion = null;
            built?.Dispose();
            built = null;
            builtText = string.Empty;
        }

        documentCloseConfirmed.Add(item);
        item.Close();
        if (ReferenceEquals(item, previewItem)) previewItem = null;
        if (ReferenceEquals(doc, activeDocument)) activeDocument = null;
        if (ReferenceEquals(doc, lastSong)) lastSong = OpenDocuments().OfType<SongDocument>().LastOrDefault();
        ShowActive();
        await DropUntouchedAsync(doc.Path, doc.Text);   // a song that was made at once and never changed goes away again (MainWindow.SongCommands.cs)
        return true;
    }
}
