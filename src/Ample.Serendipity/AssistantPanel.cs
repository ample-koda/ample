using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The Assistant panel (plan/native-studio-gaps.md R1): a conversation with the assistant of the project, drawn like the Build Log next to it. The person writes what
/// they want (Ctrl+Enter sends), the assistant's steps and answers stream in below, a question of the assistant (run a command) waits for a decision, and a proposal
/// shows its files with their changes and a choice to accept or reject. It knows only <see cref="IAssistantBackend"/>, so another way of reaching an assistant
/// needs no change here. While a task is active the panel asks the backend every 400 ms (an in-memory read for Codex); the timer stops when it ends.
/// </summary>
public sealed partial class AssistantPanel : DockPanel
{
    private static readonly Brush Back = Solid(0x25, 0x25, 0x26);
    private static readonly Brush HoverBack = Solid(0x3E, 0x3E, 0x40);
    private static readonly Brush LineBrush = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush TextBrush = Solid(0xF1, 0xF1, 0xF1);
    private static readonly Brush Muted = Solid(0x9D, 0x9D, 0x9D);
    private static readonly Brush FieldBack = Solid(0x33, 0x33, 0x37);
    private static readonly Brush UserBack = Solid(0x2F, 0x3A, 0x4A);
    private static readonly Brush Accent = Solid(0x0E, 0x63, 0x9C);
    private static readonly Brush ErrorBrush = Solid(0xF4, 0x87, 0x71);
    private static readonly Brush WarningBrush = Solid(0xCC, 0xA7, 0x00);
    private static readonly Brush AddBrush = Solid(0x89, 0xD1, 0x85);
    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    private readonly TextBlock statusText = new()
    {
        Foreground = Muted,
        FontFamily = UiFont,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(6, 2, 4, 4),
    };
    private readonly DockPanel noticeRow = new() { LastChildFill = true };
    private readonly Button moreButton;
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroller;
    private readonly StackPanel approvals = new();
    private readonly StackPanel proposal = new();
    private readonly TextBox composer;
    private readonly Button sendButton;
    private readonly Button stopButton;
    private readonly Button signInButton;
    private readonly Border signInBar;
    private readonly TextBlock signInText = new() { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private AssistantSignIn? signingIn;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private IAssistantBackend? backend;
    private AssistantTask? task;
    private long seen;
    private bool ready;
    private bool polling;
    private bool working;
    private bool needsCheck;
    private readonly HashSet<string> left = new(StringComparer.Ordinal);   // the proposed files the person unticked
    private Button? acceptButton;
    private readonly Button riskButton;
    private readonly Button whoButton;
    private string who = "codex";
    private string risk = KodaRisk.Safe;
    private string startedRisk = KodaRisk.Safe;   // the state the conversation was started in (a change of the switch applies to the next one)
    private readonly HashSet<string> autoApplied = new(StringComparer.Ordinal);
    private readonly List<string> attachments = [];   // R1: the files attached to the next new request
    private readonly TextBlock attachedText = new() { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 8, 4) };

    /// <summary>The most lines of a conversation that stay on screen.</summary>
    public const int MaxRowsShown = 500;

    public AssistantPanel()
    {
        Background = Back;
        System.Windows.Automation.AutomationProperties.SetName(this, "Assistant");

        sendButton = IconButton("\uE74A", "Send to assistant", "Send (Ctrl+Enter)", Send);
        sendButton.Background = Accent;
        stopButton = IconButton("\uE71A", "Stop assistant", "Stop the assistant: nothing in the project changes", Stop);
        stopButton.Visibility = Visibility.Collapsed;
        signInButton = Button("Sign in", "Sign in to Codex with a code (nothing is typed here)", SignIn, primary: true);
        System.Windows.Automation.AutomationProperties.SetName(signInButton, "Sign in to Codex");
        signInButton.Visibility = Visibility.Collapsed;
        riskButton = Quiet(Button("draft", KodaRisk.Title, () => RiskRequested?.Invoke(KodaRisk.Next(risk))));
        System.Windows.Automation.AutomationProperties.SetAutomationId(riskButton, "AssistantRiskSwitch");
        PaintRisk();
        whoButton = Quiet(Button(WhoText("codex"), "Codex or Claude, and the settings of the assistant", ShowWho));
        System.Windows.Automation.AutomationProperties.SetName(whoButton, "Which assistant");

        // one line above: the list, the title, a new conversation, and the menu with everything else
        listButton = IconButton("\uE8FD", "Conversations", "Conversations of this project", ToggleList);
        Button newButton = IconButton("\uE710", "New assistant conversation", "New conversation", NewConversation);
        moreButton = IconButton("\uE712", "More", "What can be done with this conversation", ShowMore);
        DockPanel bar = new() { LastChildFill = true };
        SetDock(listButton, Dock.Left);
        SetDock(moreButton, Dock.Right);
        SetDock(newButton, Dock.Right);
        foreach (UIElement each in new UIElement[] { listButton, moreButton, newButton, titleText }) bar.Children.Add(each);
        SetDock(signInButton, Dock.Right);
        noticeRow.Children.Add(signInButton);
        noticeRow.Children.Add(statusText);
        StackPanel head = new();
        head.Children.Add(bar);
        head.Children.Add(noticeRow);
        Border toolbar = new() { Background = Back, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 2, 4, 2), Child = head };
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);

        StackPanel signInRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        signInRow.Children.Add(signInText);
        signInRow.Children.Add(Button("Copy code", "Copy the code to the clipboard", CopySignInCode));
        signInRow.Children.Add(Button("Open page", "Open the sign-in page in your browser", OpenSignInPage));
        signInRow.Children.Add(Button("Cancel", "Stop signing in", CancelSignIn));
        signInBar = new Border { Child = signInRow, Background = FieldBack, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Visibility = Visibility.Collapsed };
        SetDock(signInBar, Dock.Top);
        Children.Add(signInBar);

        composer = new TextBox
        {
            Background = Brushes.Transparent,   // the box around it is that of the whole row
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            BorderThickness = default,
            Padding = new Thickness(4, 4, 4, 4),
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = UiFont,
            FontSize = 13,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 30,
            MaxHeight = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "Write what you want: Ctrl+Enter sends",
        };
        System.Windows.Automation.AutomationProperties.SetName(composer, "Assistant message");
        composer.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                Send();
                e.Handled = true;
            }
        };
        Button attachButton = IconButton(
            "\uE723", "Attach files to the assistant request", "Attach files to the next request (pictures are shown to the assistant; nothing goes into the project)", Attach);
        BuildInput(attachButton);
        Border input = inputBox;
        SetDock(input, Dock.Bottom);
        talkSide.Children.Add(input);
        attachedText.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(attachedText, "Attached files");
        SetDock(attachedText, Dock.Bottom);
        talkSide.Children.Add(attachedText);

        proposal.Visibility = Visibility.Collapsed;
        approvals.Visibility = Visibility.Collapsed;
        StackPanel below = new();
        below.Children.Add(approvals);
        below.Children.Add(proposal);
        underRow.Child = below;
        SetDock(underRow, Dock.Bottom);
        talkSide.Children.Add(underRow);

        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = list,
            Padding = new Thickness(0, 4, 0, 4),
        };
        Grid shown = new();
        shown.Children.Add(scroller);
        shown.Children.Add(reader);
        talkSide.Children.Add(shown);
        BuildBody();
        timer.Tick += async (_, _) => await PollAsync();
        Unloaded += (_, _) => timer.Stop();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            CheckWhenShown();
            AskForList();
        };
        ShowStatus("The assistant is not connected.", false);
    }

    /// <summary>The proposal was accepted: files on the disk changed, and some changes belong in an open editor.</summary>
    public event Action<AssistantAccepted>? Accepted;

    /// <summary>A live change was undone: these files of the project are back as they were, and these edits take the open editors back.</summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<AssistantEdit>>? Reverted;

    /// <summary>The person pressed the draft / live switch: the state it asks for (the window asks the acknowledgement once and calls <see cref="SetRisk"/>).</summary>
    public event Action<string>? RiskRequested;

    /// <summary>Gets or sets the project folder (a live change is captured there before it is taken over, so Undo can bring it back).</summary>
    public string? ProjectRoot { get; set; }

    /// <summary>Gets draft, live or bare metal as the panel shows it.</summary>
    public string Risk => risk;

    /// <summary>Shows draft, live or bare metal on the switch; a new conversation starts in it.</summary>
    public void SetRisk(string value)
    {
        risk = KodaRisk.Normalize(value);
        PaintRisk();
    }

    private void PaintRisk()
    {
        if (riskButton.Content is TextBlock text)
        {
            text.Text = KodaRisk.Label(risk);
            text.Foreground = KodaRisk.IsBare(risk) ? Solid(0xFF, 0x7A, 0xD9) : KodaRisk.IsLive(risk) ? Solid(0xFF, 0x8F, 0x9C) : Muted;   // Koda's neon colours
        }

        System.Windows.Automation.AutomationProperties.SetName(riskButton, "Assistant mode: " + KodaRisk.Label(risk));
        Hint.Now(riskButton, KodaRisk.HintOf(risk));
    }

    /// <summary>The models the assistant offered (to keep for the list of choices in the settings).</summary>
    public event Action<IReadOnlyList<string>>? ModelsKnown;

    /// <summary>What the panel says in the status bar of the window (short lines).</summary>
    public event Action<string>? StatusChanged;

    /// <summary>The file in view, relative to the project, sent along with a request (or empty).</summary>
    public Func<string>? CurrentFile { get; set; }

    /// <summary>Gets whether the assistant works on a task (or waits for an answer) now.</summary>
    public bool Busy => task is { Active: true };

    /// <summary>The person chose an assistant in the menu of the panel: codex or claude (the window asks what has to be accepted, and calls <see cref="SetWho"/>).</summary>
    public event Action<string>? WhoRequested;

    /// <summary>The person wants the settings of the assistant.</summary>
    public event Action? SettingsRequested;

    /// <summary>Shows which assistant the panel talks to.</summary>
    /// <param name="provider">codex or claude.</param>
    public void SetWho(string provider)
    {
        who = provider;
        if (whoButton.Content is TextBlock text) text.Text = WhoText(who);
        System.Windows.Automation.AutomationProperties.SetName(whoButton, "Which assistant: " + NameOf(who));
    }

    private static string WhoText(string provider) => NameOf(provider) + " ▾";

    /// <summary>The menu of the assistants and the way to their settings.</summary>
    internal ContextMenu WhoMenu()
    {
        ContextMenu menu = new() { PlacementTarget = whoButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        foreach (string provider in new[] { "codex", "claude" })
        {
            string chosen = provider;
            MenuItem item = new() { Header = NameOf(chosen), IsCheckable = false, IsChecked = who == chosen, IsEnabled = who == chosen || !Busy };
            Hint.SetText(item, Busy && who != chosen ? "The assistant is working: stop it first" : "Talk to " + NameOf(chosen) + ", here and in Koda");
            item.Click += (_, _) => { if (who != chosen) WhoRequested?.Invoke(chosen); };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        MenuItem settings = new() { Header = "Assistant settings…" };
        Hint.SetText(settings, "The model, the reasoning effort and what the assistant may do");
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(settings);
        return menu;
    }

    private void ShowWho() => WhoMenu().IsOpen = true;

    /// <summary>The way to the assistant; setting it asks where it stands.</summary>
    public IAssistantBackend? Backend
    {
        get => backend;
        set
        {
            backend = value;
            needsCheck = true;
            continuing = null;
            CloseReader();
            Reset();
            AskForList();
            ShowStatus(value is null ? "The assistant is not connected." : value.Title + " is checked when you open this tab or send a request.", false);
            if (value is not null && IsVisible) CheckWhenShown();
        }
    }

    private void CheckWhenShown()
    {
        if (!needsCheck || backend is null) return;
        needsCheck = false;
        _ = RefreshStatusAsync();   // Codex is started only now, when the tab is looked at, never when a project opens
    }

    /// <summary>Asks the backend where it stands and shows the answer.</summary>
    public async Task RefreshStatusAsync()
    {
        if (backend is null)
        {
            ShowStatus("The assistant is not connected.", false);
            return;
        }

        ShowStatus("Checking " + backend.Title + "…", false);
        try
        {
            AssistantStatus status = await System.Threading.Tasks.Task.Run(() => backend.StatusAsync(CancellationToken.None));
            ShowStatus(status.Message, status.Ready);
            bool canSignIn = backend is IAssistantSignIn || backend is IAssistantTerminalSignIn { NeedsSignIn: true };
            signInButton.ToolTip = backend is IAssistantTerminalSignIn
                ? "Opens Claude's own sign-in in a terminal window (nothing is typed or kept here)"
                : "Sign in to Codex with a code (nothing is typed here)";
            signInButton.Visibility = !status.Ready && status.Reachable && canSignIn && signingIn is null ? Visibility.Visible : Visibility.Collapsed;
            ModelsKnown?.Invoke(status.Models);
        }
        catch (AssistantException exception)
        {
            ShowStatus(exception.Message, false);
        }
    }

    private async void SignIn()
    {
        if (backend is IAssistantTerminalSignIn terminal)
        {
            try
            {
                signInButton.Visibility = Visibility.Collapsed;
                ShowStatus("Sign in in the window that opened.", false);
                await System.Threading.Tasks.Task.Run(() => terminal.SignInInTerminalAsync(CancellationToken.None));
                await RefreshStatusAsync();
            }
            catch (AssistantException exception)
            {
                ShowStatus(exception.Message, false);
                signInButton.Visibility = Visibility.Visible;
            }

            return;
        }

        if (backend is not IAssistantSignIn signer || signingIn is not null) return;
        try
        {
            signInButton.Visibility = Visibility.Collapsed;
            AssistantSignIn started = await System.Threading.Tasks.Task.Run(() => signer.StartSignInAsync(CancellationToken.None));
            signingIn = started;
            signInText.Text = $"Open the sign-in page and type this code: {started.Code}";
            signInBar.Visibility = Visibility.Visible;
            bool ok = await started.Completed;
            signingIn = null;
            signInBar.Visibility = Visibility.Collapsed;
            await RefreshStatusAsync();
            if (!ok && !ready) ShowStatus("Signing in did not finish. Press Sign in to try again.", false);
        }
        catch (AssistantException exception)
        {
            signingIn = null;
            signInBar.Visibility = Visibility.Collapsed;
            ShowStatus(exception.Message, false);
            signInButton.Visibility = Visibility.Visible;
        }
    }

    private void CopySignInCode()
    {
        if (signingIn is not { } current) return;
        try
        {
            Clipboard.SetText(current.Code);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // the clipboard is held by another program: the code is on the screen to type
        }
    }

    private void OpenSignInPage()
    {
        // the address came from Codex: only an https address of the sign-in page of OpenAI is opened (the same rule as the backend's)
        if (signingIn is not { } current || !CodexSignIn.IsSignInAddress(current.Url)) return;
        // security-ok: UseShellExecute opens this one address after the check above, in the browser of the person
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(current.Url) { UseShellExecute = true });
    }

    private void CancelSignIn()
    {
        signingIn?.Cancel();
    }

    private void ShowStatus(string text, bool isReady)
    {
        ready = isReady;
        statusText.Text = text;
        statusText.Foreground = isReady ? Muted : WarningBrush;
        noticeRow.Visibility = isReady ? Visibility.Collapsed : Visibility.Visible;   // while all is well there is nothing to say
        System.Windows.Automation.AutomationProperties.SetHelpText(whoButton, text);   // a screen reader finds it there: the panel itself is no element for it
        sendButton.Opacity = isReady ? 1 : 0.5;
    }

    private void Send() => Follow(SendAsync());

    /// <summary>Sends what stands in the box: a new question, or a message to the conversation that is open.</summary>
    internal async System.Threading.Tasks.Task SendAsync()
    {
        string text = composer.Text.Trim();
        if (text.Length == 0 || backend is null || working) return;
        if (!ready)
        {
            await RefreshStatusAsync();
            if (!ready) return;
        }

        if (reading is { } read && (RowOf(read.Id) is not { CanResume: true } || !await ResumeAsync(read.Id))) return;   // a message to a conversation that rests goes on with it
        if (backend is null || working) return;
        IAssistantBackend way = backend;
        working = true;
        try
        {
            AssistantTask? current = task;
            if (current is { CanMessage: true })
            {
                composer.Clear();
                autoApplied.Remove(current.Id);   // live: the next proposal of the same conversation is taken over at once too
                IReadOnlyList<AssistantEditor>? open = Editors?.Invoke();
                AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.MessageAsync(current.Id, text, CancellationToken.None, open));
                if (!IsNow(way, current.Id)) return;
                Apply(next, includeNew: false);
                timer.Start();
            }
            else
            {
                composer.Clear();
                AssistantRecord? from = continuing;
                Reset();
                continuing = from;   // until it has started: a question that did not arrive still goes on with that conversation
                if (from is not null) AddRow(ContinuesLine(from));
                string file = CurrentFile?.Invoke() ?? string.Empty;
                startedRisk = risk;
                IReadOnlyList<string> attached = [.. attachments];
                AssistantRequest request = new(
                    from is null ? text : text + AssistantContinue.Note(from, ProjectRoot ?? string.Empty),
                    file,
                    Attachments: attached,
                    Editors: Editors?.Invoke(),
                    Said: from is null ? null : new AssistantSaid(text, From: from.Id));   // read here: the editors belong to this thread
                AssistantTask first = await System.Threading.Tasks.Task.Run(() => way.StartAsync(request, CancellationToken.None));
                if (!ReferenceEquals(way, backend)) return;   // another project was opened: its assistant ended what it was asked
                continuing = null;
                ClearAttachments();
                task = first;
                seen = 0;
                Apply(first, includeNew: true);
                timer.Start();
            }
        }
        catch (AssistantException exception)
        {
            if (!ReferenceEquals(way, backend)) return;
            AddRow(new AssistantLine(0, "error", exception.Message));
            if (composer.Text.Length == 0) composer.Text = text;   // it did not arrive: what was written is not lost
        }
        finally
        {
            working = false;
        }
    }

    // R1: attach files to the next new request; the choice is checked (count, size, links) before anything is copied
    private void Attach()
    {
        if (task is { CanMessage: true })
        {
            AddRow(new AssistantLine(0, "info", "Files are attached to a new request: press New first, then Attach."));
            return;
        }

        Microsoft.Win32.OpenFileDialog dialog = new() { Title = "Attach files to the request", Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        List<string> chosen = [.. attachments, .. dialog.FileNames.Where(f => !attachments.Contains(f, StringComparer.OrdinalIgnoreCase))];
        if (AssistantAttachments.Problem(chosen) is { } problem)
        {
            AddRow(new AssistantLine(0, "error", problem));
            return;
        }

        attachments.Clear();
        attachments.AddRange(chosen);
        attachedText.Text = "Attached: " + string.Join(", ", attachments.Select(System.IO.Path.GetFileName)) + " (they go with the next new request)";
        attachedText.Visibility = Visibility.Visible;
    }

    private void ClearAttachments()
    {
        attachments.Clear();
        attachedText.Visibility = Visibility.Collapsed;
    }

    private async void Stop()
    {
        if (backend is not { } way || task is not { } current) return;
        try
        {
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.StopAsync(current.Id, CancellationToken.None));
            if (IsNow(way, current.Id)) Apply(next, includeNew: true);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    /// <summary>Puts the panel at a new conversation; the one that rests stays in the list.</summary>
    internal void NewConversation()
    {
        if (task is { Active: true }) Stop();
        else Follow(LeaveAsync());
        continuing = null;
        CloseReader();
        Reset();
        if (!wide) listWanted = false;
        DrawList();
        composer.Focus();
    }

    private void Reset()
    {
        timer.Stop();
        task = null;
        seen = 0;
        list.Children.Clear();
        clipRows.Clear();
        StopSound();
        approvals.Children.Clear();
        approvals.Visibility = Visibility.Collapsed;
        proposal.Children.Clear();
        proposal.Visibility = Visibility.Collapsed;
        stopButton.Visibility = Visibility.Collapsed;
    }

    private async System.Threading.Tasks.Task PollAsync()
    {
        if (polling || backend is null || task is null) return;
        polling = true;
        try
        {
            string id = task.Id;
            long since = seen;
            IAssistantBackend way = backend;
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.GetAsync(id, since, CancellationToken.None));
            if (!IsNow(way, id)) return;
            Apply(next, includeNew: true);
            if (!next.Active) timer.Stop();
            if (!next.Active && KodaRisk.ShouldAutoApply(startedRisk, next) && autoApplied.Add(next.Id)) await ApplyLiveAsync(next);
        }
        catch (AssistantException exception)
        {
            timer.Stop();
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
        finally
        {
            polling = false;
        }
    }

    private FrameworkElement? liveRow;   // what the assistant is writing now; it becomes a line when it is done

    private void ShowLive(string text)
    {
        if (liveRow is not null) list.Children.Remove(liveRow);
        liveRow = null;
        if (text.Length == 0) return;
        liveRow = new TextBlock { Text = text, FontFamily = UiFont, FontSize = 12.5, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 3, 10, 3) };
        list.Children.Add(liveRow);
    }

    private readonly System.Media.SoundPlayer player = new();
    private string? sounding;   // the sound that was started last

    /// <summary>Gets or sets what plays a file; null for none (a test hears nothing).</summary>
    internal Action<string?>? Sound { get; set; }

    /// <summary>Stops the sound of the assistant. The Stop of the Studio does this too: this sound has an output of its own.</summary>
    public void StopSound()
    {
        if (sounding is null) return;
        sounding = null;
        Send(null);
    }

    private void Send(string? file)
    {
        if (Sound is { } other)
        {
            other(file);
            return;
        }

        player.Stop();
        if (file is null) return;
        player.SoundLocation = file;
        player.Play();
    }

    private readonly Dictionary<string, FrameworkElement> clipRows = new(StringComparer.OrdinalIgnoreCase);

    // a play button per presented sound; a sound that was taken back loses its button
    private void ShowClips(AssistantTask next)
    {
        IReadOnlyList<AssistantClip> clips = next.Clips ?? [];
        foreach (string gone in clipRows.Keys.Where(k => clips.All(c => c.File != k)).ToList())
        {
            list.Children.Remove(clipRows[gone]);
            clipRows.Remove(gone);
            if (string.Equals(gone, sounding, StringComparison.OrdinalIgnoreCase)) StopSound();   // its Stop button is gone too
        }

        foreach (AssistantClip clip in clips.Where(c => !clipRows.ContainsKey(c.File)))
        {
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 4) };
            row.Children.Add(Button("Play: " + clip.Label, "Play what the assistant made", () => PlayClip(clip.File), primary: true));
            row.Children.Add(Button("Stop sound", "Stop playing", StopSound));
            list.Children.Add(row);
            clipRows[clip.File] = row;
        }
    }

    private void PlayClip(string file)
    {
        try
        {
            sounding = file;
            Send(file);
        }
        catch (Exception exception) when (exception is System.IO.IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            AddRow(new AssistantLine(0, "error", "That sound cannot be played: " + exception.Message));
        }
    }

    private void Apply(AssistantTask next, bool includeNew)
    {
        ShowLive(string.Empty);
        bool atEnd = scroller.VerticalOffset >= scroller.ScrollableHeight - 2;
        bool other = task?.Id != next.Id || task.Status != next.Status || !ReferenceEquals(task, next) && task.Changes.Count != next.Changes.Count;
        task = next;
        if (includeNew)
        {
            atEnd |= next.Lines.Any(l => l.Seq > seen && l.Kind == "user");   // someone who reads back is left where they are
            foreach (AssistantLine line in next.Lines.Where(l => l.Seq > seen)) AddRow(line);
            if (next.Lines.Count > 0) seen = Math.Max(seen, next.Lines[^1].Seq);
        }

        stopButton.Visibility = next.Active ? Visibility.Visible : Visibility.Collapsed;
        StatusChanged?.Invoke(next.Status switch
        {
            "running" or "preparing" or "queued" => "The assistant is working…",
            "waiting-approval" => "The assistant waits for your answer.",
            "ready" => next.Changes.Count > 0 ? $"The assistant proposes changes to {next.Changes.Count} file(s)." : "The assistant has answered.",
            _ => string.Empty,
        });
        ShowClips(next);
        ShowLive(next.Live);
        ShowApprovals(next);
        ShowProposal(next);
        if (atEnd) scroller.ScrollToEnd();
        if (other) AskForList();
    }

    private void ShowApprovals(AssistantTask next)
    {
        approvals.Children.Clear();
        approvals.Visibility = next.Approvals.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (AssistantApproval ask in next.Approvals)
        {
            StackPanel box = new() { Margin = new Thickness(8, 4, 8, 4) };
            box.Children.Add(new TextBlock
            {
                Text = ask.CanProject
                ? "The assistant asks to write outside its copy:"
                : $"The assistant asks to run {Grammar.A(ask.Kind)}:",
                Foreground = WarningBrush,
                FontFamily = UiFont,
                FontSize = 12
            });
            box.Children.Add(new TextBlock { Text = ask.Summary, Foreground = TextBrush, FontFamily = CodeFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
            StackPanel buttons = new() { Orientation = Orientation.Horizontal };
            string id = ask.Id;
            buttons.Children.Add(Button("Allow once", "Let it do this once", () => Answer(id, "accept"), primary: true));
            buttons.Children.Add(Button("Allow for this task", "Let it do this for the rest of the task", () => Answer(id, "acceptForSession")));
            if (ask.CanProject) buttons.Children.Add(Button("Always for this project", "Remember it; take it back with Assistance > Assistant permissions", () => Answer(id, "acceptForProject")));
            buttons.Children.Add(Button("Deny", "Refuse: it goes on without", () => Answer(id, "decline")));
            box.Children.Add(buttons);
            approvals.Children.Add(new Border { Child = box, Background = FieldBack, BorderBrush = WarningBrush, BorderThickness = new Thickness(0, 1, 0, 0) });
        }
    }

    private async void Answer(string approval, string decision)
    {
        if (backend is null || task is null) return;
        string id = task.Id;
        IAssistantBackend way = backend;
        try
        {
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.AnswerAsync(id, approval, decision, CancellationToken.None));
            if (IsNow(way, id)) Apply(next, includeNew: true);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    private void ShowProposal(AssistantTask next)
    {
        proposal.Children.Clear();
        bool show = next.CanAccept && !(KodaRisk.IsLive(startedRisk) && !autoApplied.Contains(next.Id));   // live: taken over at once, what is left stays proposed
        proposal.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        proposal.Children.Add(new TextBlock
        {
            Text = $"Proposal: {next.Changes.Count} file(s). The project changes only when you accept.",
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 6, 8, 2),
        });
        left.IntersectWith(next.Changes.Select(c => c.Path));
        foreach (AssistantChange change in next.Changes) proposal.Children.Add(ChangeRow(change));
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 4) };
        Button accept = Button("Accept", "Take the ticked files over into the project", AcceptProposal, primary: true);
        System.Windows.Automation.AutomationProperties.SetName(accept, "Accept proposal");
        acceptButton = accept;
        UpdateAcceptLabel(next.Changes.Count);
        Button reject = Button("Reject", "Throw the proposal away", RejectProposal);
        System.Windows.Automation.AutomationProperties.SetName(reject, "Reject proposal");
        buttons.Children.Add(accept);
        buttons.Children.Add(reject);
        proposal.Children.Add(buttons);
    }

    private void UpdateAcceptLabel(int total)
    {
        if (acceptButton?.Content is TextBlock text) text.Text = left.Count == 0 ? "Accept" : $"Accept {total - left.Count} of {total}";
    }

    private const int MostDiffLines = 400;

    private FrameworkElement ChangeRow(AssistantChange change)
    {
        TextBlock head = new() { FontFamily = UiFont, FontSize = 12, Foreground = TextBrush, Cursor = Cursors.Hand };
        head.Inlines.Add(new Run(change.Status switch { "added" => "＋ ", "deleted" => "－ ", _ => "✎ " }) { Foreground = change.Status == "deleted" ? ErrorBrush : AddBrush });
        head.Inlines.Add(new Run(change.Path));
        head.Inlines.Add(new Run($"   +{change.Added} -{change.Removed}") { Foreground = Muted, FontFamily = CodeFont, FontSize = 11 });
        TextBlock diff = new() { FontFamily = CodeFont, FontSize = 11, Foreground = Muted, Margin = new Thickness(14, 2, 0, 2) };
        (IReadOnlyList<string> lines, int hidden) = change.FirstLines(MostDiffLines);
        foreach (string line in lines)
        {
            diff.Inlines.Add(new Run(line + "\n") { Foreground = line.StartsWith('+') ? AddBrush : line.StartsWith('-') ? ErrorBrush : Muted });
        }

        string? rest = hidden > 0 ? AssistantChange.NotShown(hidden) : null;
        if (rest is not null) diff.Inlines.Add(new Run(rest + "\n") { Foreground = TextBrush });

        ScrollViewer view = new()
        {
            Content = diff,
            MaxHeight = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed,
        };
        head.MouseLeftButtonUp += (_, _) => view.Visibility = view.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        head.ToolTip = "Click: show or hide what changes";
        CheckBox take = new()
        {
            IsChecked = !left.Contains(change.Path),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Take this file over when you accept",
        };
        System.Windows.Automation.AutomationProperties.SetName(take, "Take over " + change.Path);
        take.Checked += (_, _) => { left.Remove(change.Path); UpdateAcceptLabel(task?.Changes.Count ?? 0); };
        take.Unchecked += (_, _) => { left.Add(change.Path); UpdateAcceptLabel(task?.Changes.Count ?? 0); };
        DockPanel top = new() { LastChildFill = true };
        SetDock(take, Dock.Left);
        top.Children.Add(take);
        top.Children.Add(head);
        StackPanel inner = new();
        inner.Children.Add(top);
        inner.Children.Add(view);
        Border box = new() { Child = inner, Margin = new Thickness(8, 1, 8, 1), Background = Brushes.Transparent };   // a Border is in the automation tree (a panel is not)
        System.Windows.Automation.AutomationProperties.SetName(head, $"Change {change.Path}, +{change.Added} -{change.Removed}");   // a TextBlock has a peer, a Border has none
        return box;
    }

    /// <summary>Gets or sets the open files as their editors show them now.</summary>
    public Func<IReadOnlyList<AssistantEditor>>? Editors { get; set; }

    /// <summary>Gets or sets the question which text stays when the person and the assistant changed the same lines (true: the proposal).</summary>
    public Func<AssistantConflict, bool>? ChooseText { get; set; }

    private bool accepting;

    // whether this conversation is still the one in the panel: another project brings another assistant, and "New" another conversation
    private bool IsNow(IAssistantBackend way, string id) => ReferenceEquals(way, backend) && task?.Id == id;

    private async void AcceptProposal()
    {
        if (backend is not { } way || task is null || accepting) return;   // one yes: a second press does not take it over twice
        string id = task.Id;
        accepting = true;
        try
        {
            AssistantChange[] chosen = [.. task.Changes.Where(c => !left.Contains(c.Path))];   // as shown: other content is refused
            if (chosen.Length == 0)
            {
                AddRow(new AssistantLine(0, "error", "Tick at least one file to take over."));
                return;
            }

            AssistantAccepted done = await AssistantTaking.AcceptAsync(way, id, chosen, Editors, ChooseText);
            if (!ReferenceEquals(way, backend)) return;
            AddRow(new AssistantLine(0, done.Count > 0 ? "info" : "error", done.Message));
            if (done.Count > 0) Accepted?.Invoke(done);
            left.Clear();
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.GetAsync(id, long.MaxValue, CancellationToken.None));
            if (IsNow(way, id)) Apply(next, includeNew: false);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
        finally
        {
            accepting = false;
        }
    }

    // live and bare metal: the proposal is taken over at once through the same accept as the Accept button, and a row keeps the way back
    private async System.Threading.Tasks.Task ApplyLiveAsync(AssistantTask ready)
    {
        if (backend is not { } way || ProjectRoot is not { Length: > 0 } root) return;
        try
        {
            IReadOnlyList<AssistantEditor> open = Editors?.Invoke() ?? [];
            (AssistantAccepted done, LiveChange change) = await System.Threading.Tasks.Task.Run(() => LiveApply.AcceptAllAsync(way, ready, root, CancellationToken.None, open));
            if (!ReferenceEquals(way, backend)) return;
            AddRow(new AssistantLine(0, done.Count > 0 ? "info" : "error", "Done at once (" + KodaRisk.Label(startedRisk) + "): " + done.Message));
            if (done.Count > 0)
            {
                Accepted?.Invoke(done);
                AddUndoRow(change);
            }

            AssistantTask next = await System.Threading.Tasks.Task.Run(() => way.GetAsync(ready.Id, long.MaxValue, CancellationToken.None));
            if (IsNow(way, ready.Id)) Apply(next, includeNew: false);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    private void AddUndoRow(LiveChange change)
    {
        Button undo = Button("Undo", "Put the files back as they were before this live change", () => { }, primary: true);
        System.Windows.Automation.AutomationProperties.SetName(undo, "Undo live change");
        undo.Click += (_, _) =>
        {
            undo.IsEnabled = false;
            (IReadOnlyList<string> restored, IReadOnlyList<string> skipped) = change.Undo();
            AddRow(new AssistantLine(0, skipped.Count == 0 ? "info" : "error", LiveApply.UndoMessage([.. restored, .. change.Edits.Select(e => e.Path)], skipped)));
            if (restored.Count + change.Edits.Count > 0) Reverted?.Invoke(restored, change.Back());
        };
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 4) };
        row.Children.Add(new TextBlock
        {
            Text = $"Changed {change.Count} file(s) at once. ",
            Foreground = Muted,
            FontFamily = UiFont,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(undo);
        list.Children.Add(row);
        scroller.ScrollToEnd();
    }

    private async void RejectProposal()
    {
        if (backend is null || task is null) return;
        string id = task.Id;
        try
        {
            Apply(await System.Threading.Tasks.Task.Run(() => backend.RejectAsync(id, CancellationToken.None)), includeNew: true);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    private void AddRow(AssistantLine line)
    {
        Show(line, list);
        while (list.Children.Count > MaxRowsShown) list.Children.RemoveAt(0);   // R1: a long conversation keeps its newest lines on screen
    }

    // a text field that cannot be changed: the mouse selects in it, Ctrl+C copies
    private static Border LineView(AssistantLine line, Panel conversation)
    {
        System.Windows.Controls.Primitives.TextBoxBase text = line.Kind is "assistant" or "thinking" ? new MarkdownBox { Text = line.Text }
            : new TextBox { Text = line.Text, TextWrapping = TextWrapping.Wrap };
        Readable(text, line.Text, conversation);
        Brush? background = null;
        switch (line.Kind)
        {
            case "user":
                background = UserBack;
                break;
            case "thinking":
                text.Foreground = Muted;
                break;
            case "info":
                text.Foreground = Muted;
                text.FontStyle = FontStyles.Italic;
                break;
            case "approval":
                text.Foreground = WarningBrush;
                break;
            case "error":
                text.Foreground = ErrorBrush;
                break;
        }

        Border row = new()
        {
            Child = text,
            Tag = line.Text,
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, line.Kind == "user" ? 6 : 0, 0, 0),
            Background = background ?? Brushes.Transparent,
        };
        if (line.Kind == "thinking")   // a bubble of its own
        {
            (row.Background, row.CornerRadius, row.Margin, row.HorizontalAlignment) = (FieldBack, new CornerRadius(10), new Thickness(10, 4, 10, 4), HorizontalAlignment.Left);
            row.Padding = new Thickness(12, 6, 12, 6);
        }

        System.Windows.Automation.AutomationProperties.SetName(row, line.Text);
        return row;
    }

    // a text that is read, selected and copied, and never changed
    private static void Readable(System.Windows.Controls.Primitives.TextBoxBase text, string said, Panel conversation)
    {
        (text.IsReadOnly, text.IsReadOnlyCaretVisible, text.IsTabStop, text.IsUndoEnabled) = (true, false, false, false);
        (text.BorderThickness, text.Padding, text.Background) = (default, default, Brushes.Transparent);
        (text.FontFamily, text.FontSize, text.Foreground, text.SelectionBrush) = (UiFont, 12.5, TextBrush, Accent);
        text.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;   // the conversation scrolls
        text.RequestBringIntoView += (_, e) => e.Handled = e.TargetRect.IsEmpty;   // a click in a long answer does not scroll to its top
        ListMenu.Attach(text, _ =>
        [
            new("Copy", text.Copy, HasSelection(text)),
            new("Copy message", () => ListMenu.Copy(said)),
            new("Copy conversation", () => ListMenu.Copy(TextOf(conversation))),
        ]);
        System.Windows.Automation.AutomationProperties.SetName(text, said);
    }

    private static bool HasSelection(System.Windows.Controls.Primitives.TextBoxBase text) =>
        text is RichTextBox rich ? !rich.Selection.IsEmpty : text is TextBox { SelectionLength: > 0 };

    /// <summary>The lines of a conversation as text, with an empty line between them.</summary>
    internal static string TextOf(Panel conversation) =>
        string.Join(Environment.NewLine + Environment.NewLine, conversation.Children.OfType<Border>().Select(r => r.Tag).OfType<string>());

    /// <summary>A flat button (a real button, so a screen reader and the UI tests can press it).</summary>
    private static Button Button(string label, string tip, Action run, bool primary = false)
    {
        Button button = new()
        {
            Content = new TextBlock { Text = label, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12 },
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 0, 4, 0),
            Background = primary ? Accent : FieldBack,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Template = FlatTemplate(primary ? Solid(0x1A, 0x7F, 0xC4) : HoverBack),
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    // a button that is an icon: its name is for a screen reader and its tip for the pointer
    private static Button IconButton(string glyph, string name, string tip, Action run)
    {
        Button button = Button(glyph, tip, run);
        TextBlock icon = (TextBlock)button.Content;
        icon.FontFamily = IconFont;
        icon.FontSize = 14;
        icon.LineHeight = double.NaN;
        button.Background = Brushes.Transparent;
        button.Padding = new Thickness(7, 6, 7, 6);
        button.Margin = new Thickness(1, 0, 1, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    // a choice in words without a plate of its own
    private static Button Quiet(Button button)
    {
        button.Background = Brushes.Transparent;
        button.Padding = new Thickness(6, 4, 6, 5);
        button.Margin = default;
        button.VerticalAlignment = VerticalAlignment.Center;
        TextBlock text = (TextBlock)button.Content;
        text.Foreground = Muted;
        text.FontSize = 11.5;
        return button;
    }

    private static ControlTemplate FlatTemplate(Brush hover, bool stretch = false)
    {
        ControlTemplate template = new(typeof(Button));
        FrameworkElementFactory border = new(typeof(Border)) { Name = "face" };
        System.Windows.Data.RelativeSource parent = new(System.Windows.Data.RelativeSourceMode.TemplatedParent);
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = parent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = parent });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        FrameworkElementFactory content = new(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        template.VisualTree = border;
        Trigger over = new() { Property = IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "face"));
        template.Triggers.Add(over);
        return template;
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
