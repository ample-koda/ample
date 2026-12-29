using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <content>
/// The conversations of the project, of the panel and of Koda: a column beside the conversation when the panel is wide, a page of its own when it is narrow. A row
/// opens to read and starts nothing. A conversation of the panel that rests goes on with Resume; any other one goes on as a new conversation that is told what was
/// said. What a conversation may do never comes from here: it is worked out by the assistant when it goes on.
/// </content>
public sealed partial class AssistantPanel
{
    /// <summary>From this width the list stands beside the conversation.</summary>
    internal const double WideFrom = 640;

    /// <summary>The usual width of the list.</summary>
    internal const double UsualListWidth = 260;

    private readonly StackPanel rowsPanel = new() { Margin = new Thickness(0, 2, 0, 6) };
    private readonly DockPanel listSide = new() { Background = Back };
    private readonly DockPanel talkSide = new() { LastChildFill = true };
    private readonly GridSplitter listSplitter = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Background = LineBrush, KeyboardIncrement = 20, Focusable = true };
    private readonly ColumnDefinition listColumn = new() { Width = new GridLength(0) };
    private readonly ColumnDefinition splitColumn = new() { Width = new GridLength(0) };
    private readonly ColumnDefinition talkColumn = new() { Width = new GridLength(1, GridUnitType.Star) };
    private readonly StackPanel readHead = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border readAct = new();
    private readonly StackPanel readLines = new();
    private readonly DockPanel reader = new() { Visibility = Visibility.Collapsed };
    private readonly Button listButton;
    private readonly TextBlock titleText = new()
    {
        Foreground = TextBrush,
        FontFamily = UiFont,
        FontSize = 12.5,
        FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 2, 6, 3),
    };
    private readonly Grid inputRow = new();
    private readonly StackPanel choices = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 0, 3, 3) };
    private readonly Border inputBox = new()
    {
        Background = FieldBack,
        BorderBrush = LineBrush,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Margin = new Thickness(8, 6, 8, 8),
    };
    private readonly Border underRow = new();
    private IReadOnlyList<ConversationRow> rows = [];
    private IReadOnlyList<ConversationRow> drawn = [];
    private string drawnOpen = string.Empty;
    private string filter = "all";
    private bool? listWanted;   // null: as the width says
    private bool wide;
    private bool listAsked;
    private int listTicket;
    private AssistantRecord? reading;
    private AssistantRecord? continuing;   // the next question starts a conversation that goes on with this one
    private AssistantConversationHost? conversations;

    /// <summary>The person made the list wider or narrower.</summary>
    public event Action<double>? ListSized;

    /// <summary>Gets or sets the width of the list beside the conversation.</summary>
    public double ListWidth { get; set; } = UsualListWidth;

    /// <summary>Gets or sets the question that can only be answered yes or no: the title, the text and the word for yes (a test answers itself).</summary>
    internal Func<string, string, string, bool>? Confirm { get; set; }

    /// <summary>Gets or sets the question for a name: the name now and the check (a test answers itself).</summary>
    internal Func<string, Func<string?, string?>, string?>? AskName { get; set; }

    /// <summary>Gets or sets where the conversations are kept, or null for none.</summary>
    public AssistantConversationHost? Conversations
    {
        get => conversations;
        set
        {
            if (conversations is { } old) old.Journal.Changed -= JournalChanged;
            conversations = value;
            if (value is not null) value.Journal.Changed += JournalChanged;
            rows = [];
            CloseReader();
            DrawList();
            if (IsVisible) AskForList();
        }
    }

    /// <summary>Gets the rows as they are shown (for a test).</summary>
    internal IReadOnlyList<ConversationRow> Rows => [.. rows.Where(Passes)];

    /// <summary>Gets the conversation that is open to read, or null (for a test).</summary>
    internal AssistantRecord? Reading => reading;

    /// <summary>Gets the task of the conversation in the panel, or null (for a test).</summary>
    internal AssistantTask? Current => task;

    /// <summary>Gets whether a message can be written now (for a test).</summary>
    internal bool CanWrite => composer.IsEnabled;

    /// <summary>Gets or sets what stands in the box (for a test).</summary>
    internal string Draft { get => composer.Text; set => composer.Text = value; }

    /// <summary>Gets the texts at the head of the conversation that is open to read (for a test).</summary>
    internal IReadOnlyList<string> ReadHead => [.. TextsIn(readHead), .. readAct.Child is Button { Content: TextBlock act } ? (string[])[act.Text] : []];

    /// <summary>Gets the title above the conversation (for a test).</summary>
    internal string TitleShown => titleText.Text;

    private static IEnumerable<string> TextsIn(Panel panel)
    {
        foreach (UIElement child in panel.Children)
        {
            if (child is TextBlock { Text.Length: > 0 } text) yield return text.Text;
            else if (child is Button { Content: TextBlock label }) yield return label.Text;
            else if (child is Panel inner)
            {
                foreach (string deeper in TextsIn(inner)) yield return deeper;
            }
        }
    }

    private static string NameOf(string provider) => ConversationRow.NameOf(provider);

    // puts the parts of the panel in their places (once)
    private void BuildBody()
    {
        AutomationProperties.SetName(listSide, "Conversations");
        listSide.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = rowsPanel });

        DockPanel headLine = new() { LastChildFill = true, Margin = new Thickness(10, 5, 10, 5) };
        SetDock(readAct, Dock.Right);
        headLine.Children.Add(readAct);
        headLine.Children.Add(readHead);
        Border head = new() { Child = headLine, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1) };
        SetDock(head, Dock.Top);
        reader.Children.Add(head);
        reader.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = readLines });

        Grid body = new();
        body.ColumnDefinitions.Add(listColumn);
        body.ColumnDefinitions.Add(splitColumn);
        body.ColumnDefinitions.Add(talkColumn);
        Grid.SetColumn(listSplitter, 1);
        Grid.SetColumn(talkSide, 2);
        AutomationProperties.SetName(listSplitter, "Width of the conversations");
        listSplitter.DragCompleted += (_, _) => KeepWidth();
        listSplitter.KeyUp += (_, _) => KeepWidth();
        body.Children.Add(listSide);
        body.Children.Add(listSplitter);
        body.Children.Add(talkSide);
        Children.Add(body);
        SizeChanged += (_, e) =>
        {
            bool now = e.NewSize.Width >= WideFrom;
            if (now != wide) listWanted = null;
            wide = now;
            ShapeInput();
            Place();
        };
        Place();
    }

    // the box for a message: in a wide panel all on one line, in a narrow one the choices under the text
    private void BuildInput(Button attach)
    {
        foreach (UIElement each in new UIElement[] { attach, whoButton, riskButton }) choices.Children.Add(each);
        StackPanel go = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 3, 3) };
        go.Children.Add(stopButton);
        go.Children.Add(sendButton);
        Grid.SetColumn(go, 2);
        inputRow.Children.Add(composer);
        inputRow.Children.Add(choices);
        inputRow.Children.Add(go);
        inputRow.ColumnDefinitions.Add(new ColumnDefinition());
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.RowDefinitions.Add(new RowDefinition());
        inputRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inputBox.Child = inputRow;
        ShapeInput();
    }

    private void ShapeInput()
    {
        Grid.SetColumnSpan(composer, wide ? 1 : 3);
        Grid.SetColumn(choices, wide ? 1 : 0);
        Grid.SetRow(choices, wide ? 0 : 1);
        Grid.SetRowSpan(choices, 1);
        choices.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(inputRow.Children[2], wide ? 0 : 1);
    }

    private void KeepWidth()
    {
        if (listColumn.ActualWidth < 1) return;
        ListWidth = Math.Round(listColumn.ActualWidth);
        ListSized?.Invoke(ListWidth);
    }

    private bool ListShown => conversations is not null && (listWanted ?? (wide && rows.Count > 0));

    private void Place()
    {
        bool show = ListShown, page = show && !wide;
        listSide.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        listSplitter.Visibility = show && wide ? Visibility.Visible : Visibility.Collapsed;
        talkSide.Visibility = page ? Visibility.Collapsed : Visibility.Visible;
        listColumn.MinWidth = show && wide ? 180 : 0;
        listColumn.MaxWidth = show && wide ? Math.Max(180, ActualWidth - 320) : double.PositiveInfinity;
        listColumn.Width = page ? new GridLength(1, GridUnitType.Star) : new GridLength(show ? Math.Clamp(ListWidth, 180, 600) : 0);
        splitColumn.Width = new GridLength(show && wide ? 5 : 0);
        talkColumn.Width = page ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        listButton.Visibility = conversations is null ? Visibility.Collapsed : Visibility.Visible;
        if (listButton.Content is TextBlock icon) icon.Text = page ? "\uE72B" : "\uE8FD";
        listButton.Background = show && !page ? FieldBack : Brushes.Transparent;
        string title = page ? "Conversations" : reading?.Title ?? RowOf(task?.Id ?? string.Empty)?.Title ?? (task is null ? "New conversation" : AssistantJournal.OneLine(task.Prompt));
        titleText.Text = (!page && reading is { Koda: true } ? "♪ " : string.Empty) + title;
        titleText.ToolTip = title;
        listButton.ToolTip = page ? "Back to the conversation" : "Conversations of this project";
        AutomationProperties.SetName(listButton, page ? "Back to the conversation" : "Conversations");
    }

    private void ToggleList()
    {
        listWanted = !ListShown;
        Place();
        if (ListShown) AskForList();
    }

    /// <summary>Shows the list, or the conversation only (for a test and for the window).</summary>
    /// <param name="show">Whether the list shows.</param>
    internal void ShowList(bool show)
    {
        listWanted = show;
        Place();
    }

    /// <summary>Shows the conversations of the panel, of Koda, or all of them.</summary>
    /// <param name="which">"all", "assistant" or "koda".</param>
    internal void Filter(string which)
    {
        filter = which;
        DrawList();
    }

    private bool Passes(ConversationRow row) => filter switch { "assistant" => !row.Koda, "koda" => row.Koda, _ => true };

    // written on any thread; many writes in a row are one look
    private void JournalChanged()
    {
        if (listAsked) return;
        listAsked = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                listAsked = false;
                if (IsVisible) AskForList();
            },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    // fire-and-forget-ok: what can fail while reading gives an empty list
    private void AskForList() => _ = RefreshListAsync();

    /// <summary>Reads the conversations again and shows them; an answer that comes after a newer question, or for another project, is dropped.</summary>
    internal async System.Threading.Tasks.Task RefreshListAsync()
    {
        if (conversations is not { } host) return;
        int mine = ++listTicket;
        IAssistantSessions? own = backend as IAssistantSessions;
        (IReadOnlyList<AssistantRecord> records, IReadOnlyList<AssistantStanding> standing) = await System.Threading.Tasks.Task.Run(() =>
            (host.Journal.Load(), (IReadOnlyList<AssistantStanding>)[.. own?.Standing() ?? [], .. host.Koda()]));
        if (mine != listTicket || !ReferenceEquals(host, conversations)) return;
        rows = ConversationRow.All(records, standing, who, DateTime.Now);
        DrawList();
        if (reading is not { } open) return;
        if (records.FirstOrDefault(r => r.Id == open.Id) is not { } now) CloseReader();
        else ShowReader(now, again: now.Lines.Count == open.Lines.Count && now.Updated == open.Updated);
    }

    private void DrawList()
    {
        Place();
        IReadOnlyList<ConversationRow> shown = Rows;
        string open = reading?.Id ?? task?.Id ?? string.Empty;
        if (shown.SequenceEqual(drawn) && open == drawnOpen && rowsPanel.Children.Count > 0) return;   // the rows stay the same ones while nothing changed: a press is not lost
        (drawn, drawnOpen) = (shown, open);
        rowsPanel.Children.Clear();
        foreach (ConversationRow row in shown) rowsPanel.Children.Add(RowView(row, row.Id == open));
        if (shown.Count > 0) return;
        rowsPanel.Children.Add(new TextBlock
        {
            Text = filter switch { "koda" => "No conversations of Koda", "assistant" => "No conversations of the panel", _ => "No conversations" },
            Foreground = Muted,
            FontFamily = UiFont,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(10, 6, 10, 6),
        });
    }

    private Border RowView(ConversationRow row, bool open)
    {
        StackPanel words = new();
        words.Children.Add(new TextBlock { Text = (row.Koda ? "♪ " : string.Empty) + row.Title, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock
        {
            Text = row.Detail,
            Foreground = row.Tone switch
            {
                ConversationTone.Works => TextBrush,
                ConversationTone.Asks => WarningBrush,
                ConversationTone.Proposes => AddBrush,
                ConversationTone.Failed => ErrorBrush,
                _ => Muted,
            },
            FontFamily = UiFont,
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 0),
        });
        Button face = new()
        {
            Content = words,
            Background = open ? UserBack : Brushes.Transparent,
            Padding = new Thickness(8, 5, 4, 6),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.Hand,
            Template = FlatTemplate(HoverBack, stretch: true),
            ToolTip = row.Exact,
        };
        AutomationProperties.SetName(face, string.Join(", ", new[] { row.Title, row.Word, row.Koda ? "Koda" : null, row.When, open ? "open" : null }.Where(p => p is not null)));
        face.Click += (_, _) => Follow(OpenConversationAsync(row.Id));
        Button more = IconButton("\uE712", "Actions for " + row.Title, "What can be done with this conversation", () => { });
        more.VerticalAlignment = VerticalAlignment.Top;
        ((TextBlock)more.Content).Foreground = Muted;
        more.Click += (_, _) =>
        {
            ContextMenu menu = RowMenu(row);
            menu.PlacementTarget = more;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        DockPanel line = new() { LastChildFill = true };
        SetDock(more, Dock.Right);
        line.Children.Add(more);
        line.Children.Add(face);
        Border box = new() { Child = line, BorderBrush = open ? Accent : Brushes.Transparent, BorderThickness = new Thickness(3, 0, 0, 0), Margin = new Thickness(0, 0, 0, 1) };
        box.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            ContextMenu menu = RowMenu(row);
            menu.PlacementTarget = box;
            menu.IsOpen = true;
        };
        box.ContextMenu = new ContextMenu();   // so the menu key asks for one; the menu itself is made for the row as it is then
        return box;
    }

    /// <summary>Why a conversation cannot go on in the panel now, or null.</summary>
    private string? NotHere(ConversationRow row) => row.Works ? (row.Koda ? "Koda is working on it" : "The assistant is working on it")
        : row.Undecided && row.Held ? "Decide on its proposal first" : Busy ? "The assistant is working: stop it first" : null;

    /// <summary>The menu of a row.</summary>
    /// <param name="row">The conversation.</param>
    internal ContextMenu RowMenu(ConversationRow row)
    {
        ContextMenu menu = new();
        MenuItem Add(ItemsControl to, string header, string tip, Func<System.Threading.Tasks.Task> run, string? off = null)
        {
            MenuItem item = new() { Header = header, IsEnabled = off is null };
            Hint.SetText(item, off ?? tip);
            item.Click += (_, _) => Follow(run());
            to.Items.Add(item);
            return item;
        }

        if (reading?.Id != row.Id && task?.Id != row.Id) Add(menu, "Open", "Read this conversation", () => OpenConversationAsync(row.Id));
        if (row is { Koda: true, Held: true, Undecided: true })
        {
            if (conversations?.ShowInKoda is not null) Add(menu, "Show in Koda", "Koda offers this draft again", () => ShowInKodaAsync(row.Id));
            Add(menu, "Drop draft…", "Throw the draft away; the project does not change", () => DropDraftAsync(row));
        }

        if (row.CanResume) Add(menu, "Resume", "Go on in this conversation, with its proposal", () => ResumeAsync(row.Id), Busy ? "The assistant is working: stop it first" : null);
        MenuItem go = new() { Header = "Continue" };
        Add(go, "Here", "A new conversation here that knows what was said", () => ContinueHereAsync(row.Id), NotHere(row));
        Add(go, "With Koda", "Koda goes on with what was said", () => ContinueWithKodaAsync(row.Id),
            conversations?.ContinueInKoda is null ? "Koda is switched off" : row.Works ? "The assistant is working on it" : null);
        menu.Items.Add(go);
        menu.Items.Add(new Separator());
        Add(menu, "Rename…", "Give this conversation a name", () => RenameAsync(row.Id));
        Add(menu, "Delete…", "Remove this conversation", () => DeleteAsync(row.Id), row.Works ? "Stop it first" : null);
        return menu;
    }

    /// <summary>The menu above the conversation: what can be done with it, which ones the list shows, and the settings.</summary>
    internal ContextMenu MoreMenu()
    {
        ContextMenu menu = RowOf(reading?.Id ?? task?.Id ?? string.Empty) is { } row ? RowMenu(row) : new ContextMenu();
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        MenuItem show = new() { Header = "Show in the list" };
        foreach ((string key, string label) in new[] { ("all", "All conversations"), ("assistant", "Only the Assistant"), ("koda", "Only Koda") })
        {
            string mine = key;
            MenuItem item = new() { Header = label, IsChecked = filter == key };
            item.Click += (_, _) => Filter(mine);
            show.Items.Add(item);
        }

        MenuItem settings = new() { Header = "Assistant settings…" };
        Hint.SetText(settings, "The model, the reasoning effort and what the assistant may do");
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(show);
        menu.Items.Add(settings);
        return menu;
    }

    private void ShowMore()
    {
        ContextMenu menu = MoreMenu();
        menu.PlacementTarget = moreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private ConversationRow? RowOf(string id) => rows.FirstOrDefault(r => r.Id == id);

    private async System.Threading.Tasks.Task<AssistantRecord?> FindAsync(string id)
    {
        if (conversations is not { } host) return null;
        AssistantRecord? found = await System.Threading.Tasks.Task.Run(() => host.Journal.Find(id));
        if (!ReferenceEquals(host, conversations)) return null;   // another project meanwhile
        if (found is null) await RefreshListAsync();
        return found;
    }

    /// <summary>Opens a conversation to read; the one in the panel comes back as it is. Nothing is started for it.</summary>
    /// <param name="id">The task id.</param>
    internal async System.Threading.Tasks.Task OpenConversationAsync(string id)
    {
        if (!wide) listWanted = false;
        if (task?.Id == id)
        {
            CloseReader();
            DrawList();
            return;
        }

        if (await FindAsync(id) is not { } record) return;
        if (RowOf(id) is null) await RefreshListAsync();   // asked for from Koda before the list was read
        ShowReader(record, again: false);
        DrawList();
    }

    private void ShowReader(AssistantRecord record, bool again)
    {
        reading = record;
        ConversationRow? row = RowOf(record.Id);
        readHead.Children.Clear();
        readAct.Child = null;
        TextBlock Say(string text, Brush brush, double size = 12)
        {
            TextBlock line = new() { Text = text, Foreground = brush, FontFamily = UiFont, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 2) };
            readHead.Children.Add(line);
            return line;
        }

        if (row is not null) Say(row.Detail, Muted, 11.5);
        if (record.Looked.Count > 0) Say("Looked at: " + string.Join(", ", record.Looked), Muted, 11.5);
        if (record.From.Length > 0) Say($"Continues \"{RowOf(record.From)?.Title ?? "a conversation that is gone"}\"", Muted, 11.5);
        if (row is not null) ReadAction(row, Say);
        if (!again)
        {
            readLines.Children.Clear();
            foreach (AssistantLine line in record.Lines.TakeLast(MaxRowsShown)) Show(line, readLines);
        }

        reader.Visibility = Visibility.Visible;
        scroller.Visibility = underRow.Visibility = Visibility.Collapsed;
        composer.IsEnabled = sendButton.IsEnabled = row is { CanResume: true };
        inputBox.Opacity = composer.IsEnabled ? 1 : 0.5;
        composer.ToolTip = composer.IsEnabled ? "Write what you want: Ctrl+Enter sends and goes on with this conversation" : "Read only. Continue here to go on.";
        Place();
    }

    // one button at most: what this conversation asks for; the rest is in the menu
    private void ReadAction(ConversationRow row, Func<string, Brush, double, TextBlock> say)
    {
        void Add(string label, string tip, Func<System.Threading.Tasks.Task> run)
        {
            Button button = Button(label, tip, () => Follow(run()), primary: true);
            button.Margin = new Thickness(8, 0, 0, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
            readAct.Child = button;
        }

        if (row is { Koda: true, Held: true, Undecided: true })
        {
            say($"Koda's draft is not decided: {row.Proposed} {(row.Proposed == 1 ? "file" : "files")}.", WarningBrush, 12);
            if (conversations?.ShowInKoda is not null) Add("Show in Koda", "Koda offers this draft again", () => ShowInKodaAsync(row.Id));
        }
        else if (row.CanResume)
        {
            if (!Busy) Add("Resume", "Go on in this conversation, with its proposal", () => ResumeAsync(row.Id));
        }
        else if (NotHere(row) is null)
        {
            Add("Continue here", "A new conversation here that knows what was said", () => ContinueHereAsync(row.Id));
        }
    }

    private void CloseReader()
    {
        reading = null;
        readHead.Children.Clear();
        readAct.Child = null;
        readLines.Children.Clear();
        reader.Visibility = Visibility.Collapsed;
        scroller.Visibility = underRow.Visibility = Visibility.Visible;
        composer.IsEnabled = sendButton.IsEnabled = true;
        inputBox.Opacity = 1;
        composer.ToolTip = "Write what you want: Ctrl+Enter sends";
        Place();
    }

    // the conversation in the panel that rests lets go of its process; it stays in the list and goes on with Resume
    private System.Threading.Tasks.Task LeaveAsync()
    {
        if (task is not { Active: false, Status: "ready" } rests || backend is not IAssistantSessions sessions) return System.Threading.Tasks.Task.CompletedTask;
        string id = rests.Id;
        return System.Threading.Tasks.Task.Run(() => sessions.PauseAsync(id));
    }

    /// <summary>Goes on in a conversation of the panel that rests.</summary>
    /// <param name="id">The task id.</param>
    /// <returns>True when it takes messages again.</returns>
    internal async System.Threading.Tasks.Task<bool> ResumeAsync(string id)
    {
        if (working || Busy || backend is not IAssistantSessions sessions) return false;
        IAssistantBackend way = backend;
        working = true;
        try
        {
            await LeaveAsync();
            if (!ReferenceEquals(way, backend)) return false;
            CloseReader();
            Reset();
            startedRisk = KodaRisk.Safe;   // what it proposes is shown and waits for a yes, whatever the switch said when it began
            if (!wide) listWanted = false;
            AssistantTask resumed = await System.Threading.Tasks.Task.Run(() => sessions.ResumeAsync(id, CancellationToken.None));
            if (!ReferenceEquals(way, backend)) return false;
            task = resumed;
            seen = 0;
            Apply(resumed, includeNew: true);
            return resumed.Status == "ready";
        }
        catch (AssistantException exception)
        {
            if (ReferenceEquals(way, backend)) AddRow(new AssistantLine(0, "error", exception.Message));
            return false;
        }
        finally
        {
            working = false;
            Place();
            await RefreshListAsync();
        }
    }

    /// <summary>A new conversation in the panel that is told what was said in another one. That one stays as it is; what the new one may do is what the settings say now.</summary>
    /// <param name="id">The conversation it goes on with.</param>
    internal async System.Threading.Tasks.Task ContinueHereAsync(string id)
    {
        await RefreshListAsync();   // how it stands now, not when the menu was opened
        if (working || RowOf(id) is not { } row || NotHere(row) is not null || await FindAsync(id) is not { } record || !MayGoTo(record)) return;
        await LeaveAsync();
        CloseReader();
        Reset();
        continuing = record;
        AddRow(ContinuesLine(record));
        if (!wide) listWanted = false;
        DrawList();
        composer.Focus();
    }

    private static AssistantLine ContinuesLine(AssistantRecord record) => new(0, "info", $"Continues \"{record.Title}\". The assistant gets what was said, not its files.");

    // the text of one company's assistant goes to that of another only after a yes, once per project
    private bool MayGoTo(AssistantRecord record)
    {
        if (conversations is not { } host || host.Journal.MayGo(record.Provider, who)) return true;
        string from = NameOf(record.Provider), to = NameOf(who), company = who == "claude" ? "Anthropic" : "OpenAI";
        if (!Sure("Continue with " + to, $"The text of this conversation with {from} goes to {to} ({company}). This is asked once for this project.", "Continue")) return false;
        host.Journal.LetGo(record.Provider, who);
        return true;
    }

    internal async System.Threading.Tasks.Task ContinueWithKodaAsync(string id)
    {
        if (conversations?.ContinueInKoda is not { } koda || await FindAsync(id) is not { } record || !MayGoTo(record)) return;
        if (koda(record) is { } why) StatusChanged?.Invoke(why);
    }

    private async System.Threading.Tasks.Task ShowInKodaAsync(string id)
    {
        if (conversations?.ShowInKoda is not { } show) return;
        if (await show(id) is { } why) StatusChanged?.Invoke(why);
        await RefreshListAsync();
    }

    private async System.Threading.Tasks.Task DropDraftAsync(ConversationRow row)
    {
        if (conversations?.DropInKoda is not { } drop) return;
        if (!Sure("Drop draft", $"Drop Koda's draft of {row.Proposed} {(row.Proposed == 1 ? "file" : "files")}? The project does not change.", "Drop")) return;
        await drop(row.Id);
        await RefreshListAsync();
    }

    internal async System.Threading.Tasks.Task RenameAsync(string id)
    {
        if (conversations is not { } host || await FindAsync(id) is not { } record) return;
        string? name = AskName is { } ask ? ask(record.Title, Check)
            : Window.GetWindow(this) is { } owner ? PromptDialog.Ask(owner, "Rename conversation", "Name", record.Title, Check) : null;
        if (name is null) return;
        if (await System.Threading.Tasks.Task.Run(() => host.Journal.Rename(id, name)) is { } refused) AddRow(new AssistantLine(0, "error", refused));
        await RefreshListAsync();

        static string? Check(string? typed) => AssistantJournal.OneLine(typed).Length == 0 ? "Give the conversation a name." : null;
    }

    internal async System.Threading.Tasks.Task DeleteAsync(string id)
    {
        await RefreshListAsync();
        if (conversations is not { } host || RowOf(id) is not { Works: false } row || await FindAsync(id) is not { } record) return;
        string more = row.Undecided ? $" Its proposal of {row.Proposed} {(row.Proposed == 1 ? "file" : "files")} is thrown away." : string.Empty;
        if (!Sure("Delete conversation", $"Delete \"{row.Title}\"? This cannot be undone.{more}", "Delete")) return;
        IAssistantBackend? way = backend;
        try
        {
            if (!row.Mine)
            {
                if (await System.Threading.Tasks.Task.Run(() => host.Forget?.Invoke(record)) is { } why)
                {
                    StatusChanged?.Invoke(why);
                    return;
                }
            }
            else if (row.Held && row.Koda)
            {
                if (host.DropInKoda is { } drop) await drop(id);
            }
            else if (row.Held && way is not null)
            {
                await System.Threading.Tasks.Task.Run(() => way.RejectAsync(id, CancellationToken.None));
            }
        }
        catch (AssistantException)
        {
            // it ended already
        }

        await System.Threading.Tasks.Task.Run(() => host.Journal.Delete(id));
        if (!ReferenceEquals(host, conversations)) return;
        if (reading?.Id == id) CloseReader();
        if (task?.Id == id) Reset();
        await RefreshListAsync();
    }

    private bool Sure(string title, string text, string yes) =>
        Confirm is { } confirm ? confirm(title, text, yes) : Window.GetWindow(this) is { } owner && ChoiceDialog.Ask(owner, title, text, [yes, "Cancel"]) == 0;

    // what a button or a menu starts: something nobody expected is said in the status bar and never ends the Studio
    private async void Follow(System.Threading.Tasks.Task work)
    {
        try
        {
            await work;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StatusChanged?.Invoke("That did not work: " + exception.Message);
        }
    }
}
