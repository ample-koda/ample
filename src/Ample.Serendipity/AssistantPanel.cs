using System.IO;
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
public sealed class AssistantPanel : DockPanel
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
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    private readonly TextBlock statusText = new()
    {
        Foreground = Muted,
        FontFamily = UiFont,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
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
    private string risk = KodaRisk.Safe;
    private string startedRisk = KodaRisk.Safe;   // the state the conversation was started in (a change of the switch applies to the next one)
    private readonly HashSet<string> autoApplied = new(StringComparer.Ordinal);
    private readonly List<string> attachments = [];   // R1: the files attached to the next new request
    private readonly TextBlock attachedText = new() { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 8, 4) };
    private readonly Button earlierButton;

    /// <summary>The most lines of a conversation that stay on screen.</summary>
    public const int MaxRowsShown = 500;

    public AssistantPanel()
    {
        Background = Back;
        System.Windows.Automation.AutomationProperties.SetName(this, "Assistant");

        sendButton = Button("Send", "Send to the assistant (Ctrl+Enter)", Send, primary: true);
        System.Windows.Automation.AutomationProperties.SetName(sendButton, "Send to assistant");
        stopButton = Button("Stop", "Stop the assistant: nothing in the project changes", Stop);
        System.Windows.Automation.AutomationProperties.SetName(stopButton, "Stop assistant");
        stopButton.Visibility = Visibility.Collapsed;
        Button newButton = Button("New", "Start a new conversation", NewConversation);
        System.Windows.Automation.AutomationProperties.SetName(newButton, "New assistant conversation");
        signInButton = Button("Sign in", "Sign in to Codex with a code (nothing is typed here)", SignIn, primary: true);
        System.Windows.Automation.AutomationProperties.SetName(signInButton, "Sign in to Codex");
        signInButton.Visibility = Visibility.Collapsed;

        riskButton = Button("Changes: draft", KodaRisk.Title, () => RiskRequested?.Invoke(KodaRisk.Next(risk)));
        System.Windows.Automation.AutomationProperties.SetAutomationId(riskButton, "AssistantRiskSwitch");
        SetDock(riskButton, Dock.Right);
        PaintRisk();

        earlierButton = Button("Earlier", "Conversations of an earlier run of the Studio: resume one", ShowEarlier);
        System.Windows.Automation.AutomationProperties.SetName(earlierButton, "Earlier assistant conversations");
        earlierButton.Visibility = Visibility.Collapsed;
        SetDock(earlierButton, Dock.Right);

        DockPanel bar = new() { LastChildFill = true };
        bar.Children.Add(riskButton);
        bar.Children.Add(earlierButton);
        SetDock(newButton, Dock.Right);
        SetDock(stopButton, Dock.Right);
        SetDock(signInButton, Dock.Right);
        bar.Children.Add(newButton);
        bar.Children.Add(stopButton);
        bar.Children.Add(signInButton);
        bar.Children.Add(statusText);
        Border toolbar = new() { Background = Back, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 4, 6, 4), Child = bar };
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
            Background = FieldBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 6, 4),
            FontFamily = UiFont,
            FontSize = 13,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 56,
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
        DockPanel input = new() { LastChildFill = true, Margin = new Thickness(8, 6, 8, 8) };
        SetDock(sendButton, Dock.Right);
        sendButton.VerticalAlignment = VerticalAlignment.Bottom;
        sendButton.Margin = new Thickness(6, 0, 0, 0);
        Button attachButton = Button("Attach", "Attach files to the next request (pictures are shown to the assistant; nothing goes into the project)", Attach);
        System.Windows.Automation.AutomationProperties.SetName(attachButton, "Attach files to the assistant request");
        SetDock(attachButton, Dock.Right);
        attachButton.VerticalAlignment = VerticalAlignment.Bottom;
        attachButton.Margin = new Thickness(6, 0, 0, 0);
        input.Children.Add(sendButton);
        input.Children.Add(attachButton);
        input.Children.Add(composer);
        SetDock(input, Dock.Bottom);
        Children.Add(input);
        attachedText.Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(attachedText, "Attached files");
        SetDock(attachedText, Dock.Bottom);
        Children.Add(attachedText);

        proposal.Visibility = Visibility.Collapsed;
        approvals.Visibility = Visibility.Collapsed;
        StackPanel below = new();
        below.Children.Add(approvals);
        below.Children.Add(proposal);
        SetDock(below, Dock.Bottom);
        Children.Add(below);

        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = list,
            Padding = new Thickness(0, 4, 0, 4),
        };
        Children.Add(scroller);
        timer.Tick += async (_, _) => await PollAsync();
        Unloaded += (_, _) => timer.Stop();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) CheckWhenShown();
        };
        ShowStatus("The assistant is not connected.", false);
    }

    /// <summary>The proposal was accepted: these files of the project changed on disk.</summary>
    public event Action<IReadOnlyList<string>>? Accepted;

    /// <summary>A live change was undone: these files of the project are back as they were.</summary>
    public event Action<IReadOnlyList<string>>? Reverted;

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
            text.Text = "Changes: " + KodaRisk.Label(risk);
            text.Foreground = KodaRisk.IsBare(risk) ? Solid(0xFF, 0x7A, 0xD9) : KodaRisk.IsLive(risk) ? Solid(0xFF, 0x8F, 0x9C) : TextBrush;   // Koda's neon colours
        }

        System.Windows.Automation.AutomationProperties.SetName(riskButton, "Assistant mode: " + KodaRisk.Label(risk));
    }

    /// <summary>The models the assistant offered (to keep for the list of choices in the settings).</summary>
    public event Action<IReadOnlyList<string>>? ModelsKnown;

    /// <summary>What the panel says in the status bar of the window (short lines).</summary>
    public event Action<string>? StatusChanged;

    /// <summary>The file in view, relative to the project, sent along with a request (or empty).</summary>
    public Func<string>? CurrentFile { get; set; }

    /// <summary>Gets whether the assistant works on a task (or waits for an answer) now.</summary>
    public bool Busy => task is { Active: true };

    /// <summary>The way to the assistant; setting it asks where it stands.</summary>
    public IAssistantBackend? Backend
    {
        get => backend;
        set
        {
            backend = value;
            needsCheck = true;
            Reset();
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
            ShowEarlierButton();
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
        if (signingIn is not { } current || !CodexAssistantBackend.IsSignInAddress(current.Url)) return;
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
        statusText.ToolTip = text;
        sendButton.Opacity = isReady ? 1 : 0.5;
    }

    private async void Send()
    {
        string text = composer.Text.Trim();
        if (text.Length == 0 || backend is null || working) return;
        if (!ready)
        {
            await RefreshStatusAsync();
            if (!ready) return;
        }

        working = true;
        try
        {
            AssistantTask? current = task;
            if (current is { CanMessage: true })
            {
                composer.Clear();
                autoApplied.Remove(current.Id);   // live: the next proposal of the same conversation is taken over at once too
                AssistantTask next = await System.Threading.Tasks.Task.Run(() => backend.MessageAsync(current.Id, text, CancellationToken.None));
                Apply(next, includeNew: false);
                timer.Start();
            }
            else
            {
                composer.Clear();
                Reset();
                string file = CurrentFile?.Invoke() ?? string.Empty;
                startedRisk = risk;
                IReadOnlyList<string> attached = [.. attachments];
                AssistantTask first = await System.Threading.Tasks.Task.Run(() => backend.StartAsync(new AssistantRequest(text, file, Attachments: attached), CancellationToken.None));
                ClearAttachments();
                task = first;
                seen = 0;
                Apply(first, includeNew: true);
                timer.Start();
            }
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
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

    // R1: the button shows when the backend kept conversations of an earlier run
    private void ShowEarlierButton()
    {
        int count = backend is IAssistantSessions sessions ? sessions.Saved().Count : 0;
        earlierButton.Content = count == 0 ? "Earlier" : $"Earlier ({count})";
        earlierButton.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowEarlier()
    {
        if (backend is not IAssistantSessions sessions) return;
        ContextMenu menu = new() { PlacementTarget = earlierButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (AssistantTask saved in sessions.Saved())
        {
            string title = saved.Prompt.Length > 60 ? saved.Prompt[..60] + "…" : saved.Prompt;
            MenuItem item = new() { Header = title + (saved.Changes.Count > 0 ? $" ({saved.Changes.Count} proposed)" : string.Empty) };
            string id = saved.Id;
            item.Click += async (_, _) => await ResumeAsync(sessions, id);
            menu.Items.Add(item);
        }

        menu.IsOpen = menu.Items.Count > 0;
    }

    private async System.Threading.Tasks.Task ResumeAsync(IAssistantSessions sessions, string id)
    {
        if (working || task is { Active: true }) return;
        working = true;
        try
        {
            Reset();
            AssistantTask resumed = await System.Threading.Tasks.Task.Run(() => sessions.ResumeAsync(id, CancellationToken.None));
            task = resumed;
            seen = 0;
            Apply(resumed, includeNew: true);
            ShowEarlierButton();
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
        finally
        {
            working = false;
        }
    }

    private async void Stop()
    {
        if (backend is null || task is null) return;
        try
        {
            Apply(await System.Threading.Tasks.Task.Run(() => backend.StopAsync(task.Id, CancellationToken.None)), includeNew: true);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    private void NewConversation()
    {
        if (task is { Active: true }) Stop();
        Reset();
        composer.Focus();
    }

    private void Reset()
    {
        timer.Stop();
        task = null;
        seen = 0;
        list.Children.Clear();
        clipRows.Clear();
        player.Stop();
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
            AssistantTask next = await System.Threading.Tasks.Task.Run(() => backend.GetAsync(id, since, CancellationToken.None));
            if (task is null || task.Id != id) return;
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
    private readonly Dictionary<string, FrameworkElement> clipRows = new(StringComparer.OrdinalIgnoreCase);

    // a play button per presented sound; a sound that was taken back loses its button
    private void ShowClips(AssistantTask next)
    {
        IReadOnlyList<AssistantClip> clips = next.Clips ?? [];
        foreach (string gone in clipRows.Keys.Where(k => clips.All(c => c.File != k)).ToList())
        {
            list.Children.Remove(clipRows[gone]);
            clipRows.Remove(gone);
        }

        foreach (AssistantClip clip in clips.Where(c => !clipRows.ContainsKey(c.File)))
        {
            StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 4) };
            row.Children.Add(Button("Play: " + clip.Label, "Play what the assistant made", () => PlayClip(clip.File), primary: true));
            row.Children.Add(Button("Stop sound", "Stop playing", player.Stop));
            list.Children.Add(row);
            clipRows[clip.File] = row;
        }
    }

    private void PlayClip(string file)
    {
        try
        {
            player.Stop();
            player.SoundLocation = file;
            player.Play();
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
        task = next;
        if (includeNew)
        {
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
        if (atEnd || includeNew) scroller.ScrollToEnd();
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
            if (ask.CanProject) buttons.Children.Add(Button("Always for this project", "Remember it; take it back with View > Assistant permissions", () => Answer(id, "acceptForProject")));
            buttons.Children.Add(Button("Deny", "Refuse: it goes on without", () => Answer(id, "decline")));
            box.Children.Add(buttons);
            approvals.Children.Add(new Border { Child = box, Background = FieldBack, BorderBrush = WarningBrush, BorderThickness = new Thickness(0, 1, 0, 0) });
        }
    }

    private async void Answer(string approval, string decision)
    {
        if (backend is null || task is null) return;
        string id = task.Id;
        try
        {
            Apply(await System.Threading.Tasks.Task.Run(() => backend.AnswerAsync(id, approval, decision, CancellationToken.None)), includeNew: true);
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

    private FrameworkElement ChangeRow(AssistantChange change)
    {
        TextBlock head = new() { FontFamily = UiFont, FontSize = 12, Foreground = TextBrush, Cursor = Cursors.Hand };
        head.Inlines.Add(new Run(change.Status switch { "added" => "＋ ", "deleted" => "－ ", _ => "✎ " }) { Foreground = change.Status == "deleted" ? ErrorBrush : AddBrush });
        head.Inlines.Add(new Run(change.Path));
        head.Inlines.Add(new Run($"   +{change.Added} -{change.Removed}") { Foreground = Muted, FontFamily = CodeFont, FontSize = 11 });
        TextBlock diff = new() { FontFamily = CodeFont, FontSize = 11, Foreground = Muted, Margin = new Thickness(14, 2, 0, 2) };
        foreach (string line in change.Diff.Split('\n').Take(400))
        {
            diff.Inlines.Add(new Run(line.TrimEnd('\r') + "\n") { Foreground = line.StartsWith('+') ? AddBrush : line.StartsWith('-') ? ErrorBrush : Muted });
        }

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

    private async void AcceptProposal()
    {
        if (backend is null || task is null) return;
        string id = task.Id;
        try
        {
            string[] chosen = [.. task.Changes.Select(c => c.Path).Where(p => !left.Contains(p))];
            if (chosen.Length == 0)
            {
                AddRow(new AssistantLine(0, "error", "Tick at least one file to take over."));
                return;
            }

            AssistantAccepted done = await System.Threading.Tasks.Task.Run(() => backend.AcceptAsync(id, chosen, CancellationToken.None));
            AddRow(new AssistantLine(0, done.Paths.Count > 0 ? "info" : "error", done.Message));
            if (done.Paths.Count > 0) Accepted?.Invoke(done.Paths);
            left.Clear();
            Apply(await System.Threading.Tasks.Task.Run(() => backend.GetAsync(id, long.MaxValue, CancellationToken.None)), includeNew: false);
        }
        catch (AssistantException exception)
        {
            AddRow(new AssistantLine(0, "error", exception.Message));
        }
    }

    // live and bare metal: the proposal is taken over at once through the same accept as the Accept button, and a row keeps the way back
    private async System.Threading.Tasks.Task ApplyLiveAsync(AssistantTask ready)
    {
        if (backend is not { } way || ProjectRoot is not { Length: > 0 } root) return;
        try
        {
            (AssistantAccepted done, LiveChange change) = await System.Threading.Tasks.Task.Run(() => LiveApply.AcceptAllAsync(way, ready, root, CancellationToken.None));
            AddRow(new AssistantLine(0, done.Paths.Count > 0 ? "info" : "error", "Done at once (" + KodaRisk.Label(startedRisk) + "): " + done.Message));
            if (done.Paths.Count > 0)
            {
                Accepted?.Invoke(done.Paths);
                AddUndoRow(change);
            }

            Apply(await System.Threading.Tasks.Task.Run(() => way.GetAsync(ready.Id, long.MaxValue, CancellationToken.None)), includeNew: false);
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
            AddRow(new AssistantLine(0, skipped.Count == 0 ? "info" : "error", LiveApply.UndoMessage(restored, skipped)));
            if (restored.Count > 0) Reverted?.Invoke(restored);
        };
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 4) };
        row.Children.Add(new TextBlock
        {
            Text = $"Changed {change.Paths.Count} file(s) at once. ",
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
        TextBlock text = new() { FontFamily = UiFont, FontSize = 12.5, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, Text = line.Text };
        Brush? background = null;
        switch (line.Kind)
        {
            case "user":
                background = UserBack;
                break;
            case "command" or "tool":
                text.FontFamily = CodeFont;
                text.FontSize = 11.5;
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

        Border row = new() { Child = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, line.Kind == "user" ? 6 : 0, 0, 0), Background = background ?? Brushes.Transparent };
        System.Windows.Automation.AutomationProperties.SetName(row, line.Text);
        list.Children.Add(row);
        while (list.Children.Count > MaxRowsShown) list.Children.RemoveAt(0);   // R1: a long conversation keeps its newest lines on screen
    }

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

    private static ControlTemplate FlatTemplate(Brush hover)
    {
        ControlTemplate template = new(typeof(Button));
        FrameworkElementFactory border = new(typeof(Border)) { Name = "face" };
        System.Windows.Data.RelativeSource parent = new(System.Windows.Data.RelativeSourceMode.TemplatedParent);
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = parent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = parent });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        FrameworkElementFactory content = new(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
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
