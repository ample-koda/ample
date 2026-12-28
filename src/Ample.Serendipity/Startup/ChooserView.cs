using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Startup;

/// <summary>
/// The recent projects: the arrows choose, Enter opens, Esc leaves, Delete takes a project whose folder is gone off the list. Whether a folder is there is looked up on the pool: a
/// network folder that does not answer holds nothing up.
/// </summary>
internal sealed class ChooserView : Grid
{
    private readonly ChooserModel model;
    private readonly StartInk ink;
    private readonly ListBox list = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button open = new() { Content = "Open" };
    private readonly CheckBox reopen = new() { Content = "Always reopen the last project" };
    private readonly TextBlock head = new() { FontSize = 24, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock none = new()
    {
        Text = "A project is a folder with your songs, samples and takes.",
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private bool showing;   // the list is filled: its choice is not the person's

    /// <summary>Initializes a new instance of the <see cref="ChooserView"/> class.</summary>
    /// <param name="model">The list.</param>
    /// <param name="ink">The colours.</param>
    internal ChooserView(ChooserModel model, StartInk ink)
    {
        (this.model, this.ink) = (model, ink);
        foreach (GridLength high in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) RowDefinitions.Add(new RowDefinition { Height = high });
        DockPanel top = new();
        SmallWord word = new(ink) { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(word, "AMPLE");
        DockPanel.SetDock(word, Dock.Right);
        top.Children.Add(word);
        top.Children.Add(head);
        AutomationProperties.SetName(list, "Recent projects");
        none.Foreground = ink.Muted;
        reopen.IsChecked = model.Reopen;
        reopen.Margin = new Thickness(0, 14, 0, 14);
        reopen.HorizontalAlignment = HorizontalAlignment.Left;
        reopen.Click += (_, _) => ReopenChanged?.Invoke(reopen.IsChecked == true);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button other = new() { Content = "Open another…" }, fresh = new() { Content = "New project…" };
        other.Click += (_, _) => OtherAsked?.Invoke();
        fresh.Click += (_, _) => Chosen?.Invoke(new ProjectChoice(ChoiceKind.New));
        open.Click += (_, _) => Open();
        foreach (Button button in new[] { other, fresh, open }) buttons.Children.Add(button);
        Place(top, 0);
        Place(list, 1);
        Place(none, 1);
        Place(reopen, 2);
        Place(buttons, 3);
        list.SelectionChanged += (_, _) =>
        {
            if (showing || list.SelectedIndex < 0) return;
            model.Choose(list.SelectedIndex);
            ShowOpen();
        };
        list.MouseDoubleClick += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is not null) Open();
        };
        PreviewKeyDown += Keys;
        Loaded += (_, _) => FocusFirst();
        Fill();
    }

    /// <summary>Raised when the person chose.</summary>
    internal event Action<ProjectChoice>? Chosen;

    /// <summary>Raised for a project that has to go off the list.</summary>
    internal event Action<string>? Removed;

    /// <summary>Raised when the checkbox changed.</summary>
    internal event Action<bool>? ReopenChanged;

    /// <summary>Raised to choose a folder; the window asks for it.</summary>
    internal event Action? OtherAsked;

    /// <summary>Looks up every folder on the pool and shows what comes back.</summary>
    /// <param name="exists">Whether a folder is there.</param>
    internal void Look(Func<string, bool> exists)
    {
        foreach (RecentRow row in model.Rows.Where(r => r.State == FolderState.Looking).ToList())
        {
            Task<bool> asked = Task.Run(() => exists(row.Folder));
            // fire-and-forget on purpose: a folder that cannot be asked counts as gone
            _ = asked.ContinueWith(   // fire-and-forget-ok: every end is shown in the row
                done => Dispatcher.BeginInvoke(() =>
                {
                    row.State = done.Status == TaskStatus.RanToCompletion && done.Result ? FolderState.There : FolderState.Gone;
                    Fill();
                }),
                TaskScheduler.Default);
        }
    }

    /// <summary>A project was chosen and loads: the others step back.</summary>
    internal void Wait()
    {
        IsHitTestVisible = false;
        foreach (UIElement part in Children) if (!ReferenceEquals(part, list) && GetRow(part) > 1) part.Opacity = 0.5;
        for (int i = 0; i < list.Items.Count; i++) if (i != model.At) ((ListBoxItem)list.Items[i]!).Opacity = 0.5;
    }

    /// <summary>Gives the keyboard to the chosen project, or to the first button.</summary>
    internal void FocusFirst()
    {
        if (model.Chosen is null) open.Focus();
        else ((ListBoxItem)list.Items[model.At]!).Focus();
    }

    private void Place(UIElement part, int row)
    {
        SetRow(part, row);
        Children.Add(part);
    }

    private void Fill()
    {
        bool any = model.Rows.Count > 0, hadKeys = list.IsKeyboardFocusWithin;
        showing = true;
        try
        {
            list.Items.Clear();
            foreach (RecentRow row in model.Rows) list.Items.Add(Item(row));
            list.SelectedIndex = model.At;
        }
        finally
        {
            showing = false;
        }

        head.Text = any ? "Choose a project" : "No recent projects";
        list.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        none.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ShowOpen();
        if (any) list.ScrollIntoView(list.Items[model.At]);
        if (hadKeys) FocusFirst();
    }

    private void ShowOpen()
    {
        bool any = model.Rows.Count > 0;
        open.Content = any ? "Open" : "Start with a first song";
        open.IsEnabled = !any || model.Opens is not null;
        open.SetResourceReference(StyleProperty, "Main");
    }

    private ListBoxItem Item(RecentRow row)
    {
        Grid cells = new();
        cells.ColumnDefinitions.Add(new ColumnDefinition());
        cells.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cells.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cells.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool gone = row.State == FolderState.Gone;
        void Text(string text, double size, int column, int line, bool quiet, bool bold = false)
        {
            TextBlock block = new()
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = quiet ? ink.Muted : ink.Text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(column == 0 ? 0 : 14, 0, 0, 0),
                ToolTip = column == 0 ? text : null,
            };
            SetColumn(block, column);
            SetRow(block, line);
            cells.Children.Add(block);
        }

        Text(row.Name, 16, 0, 0, gone, bold: true);
        Text(row.When, 14, 1, 0, true);
        Text(row.Line, 13.5, 0, 1, true);
        ListBoxItem item = new() { Content = cells };
        AutomationProperties.SetName(item, row.Spoken);
        if (!gone) return item;
        Button remove = new() { Content = "Remove", Margin = new Thickness(14, 0, 0, 0), FontSize = 14 };
        remove.SetResourceReference(StyleProperty, "LinkButton");
        AutomationProperties.SetName(remove, "Remove " + row.Name + " from the list");
        remove.Click += (_, _) => TakeOff(row);
        SetColumn(remove, 1);
        SetRow(remove, 1);
        cells.Children.Add(remove);
        return item;
    }

    private void TakeOff(RecentRow row)
    {
        if (!model.Remove(row)) return;
        Removed?.Invoke(row.Folder);
        Fill();
        FocusFirst();
    }

    private void Open()
    {
        if (model.Rows.Count == 0) Chosen?.Invoke(new ProjectChoice(ChoiceKind.FirstSong));
        else if (model.Opens is { } choice) Chosen?.Invoke(choice);
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when model.Rows.Count > 0:
                model.Choose(model.At + (e.Key == Key.Down ? 1 : -1));
                list.SelectedIndex = model.At;
                list.ScrollIntoView(list.Items[model.At]);
                FocusFirst();
                break;
            case Key.Enter when e.OriginalSource is not Button:
                Open();
                break;
            case Key.Delete when model.Chosen is { } row:
                TakeOff(row);
                break;
            case Key.Escape:
                Chosen?.Invoke(new ProjectChoice(ChoiceKind.None));
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}

/// <summary>The recent projects as a window over the main window (File, Project chooser; and the start without a splash).</summary>
internal sealed class ChooserWindow : StartFrameWindow
{
    /// <summary>Initializes a new instance of the <see cref="ChooserWindow"/> class.</summary>
    /// <param name="colours">The colours.</param>
    /// <param name="model">The list.</param>
    /// <param name="exists">Whether a folder is there.</param>
    internal ChooserWindow(StartColours colours, ChooserModel model, Func<string, bool>? exists = null)
        : base(colours)
    {
        Title = "Project chooser";
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        View = new ChooserView(model, Ink) { Margin = new Thickness(28, 22, 28, 22) };
        View.Chosen += choice =>
        {
            Choice = choice;
            Close();
        };
        View.OtherAsked += () =>
        {
            if (FolderQuestion.Ask(this) is not { } folder) return;
            Choice = new ProjectChoice(ChoiceKind.Open, folder);
            Close();
        };
        Content = View;
        View.Look(exists ?? Directory.Exists);
    }

    /// <summary>Gets the list.</summary>
    internal ChooserView View { get; }

    /// <summary>Gets what was chosen; nothing when the window was closed.</summary>
    internal ProjectChoice Choice { get; private set; } = new(ChoiceKind.None);
}

/// <summary>The question for a folder of Windows.</summary>
internal static class FolderQuestion
{
    /// <summary>Asks for a project folder.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>The folder, or null.</returns>
    internal static string? Ask(Window owner)
    {
        Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose an AMPLE project folder (a new folder becomes a project)" };
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }
}
