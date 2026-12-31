using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Storage.BlackBox;

namespace Ample.Serendipity;

/// <summary>
/// AMPLE Redux as a tab of the document area (plan/native-studio-redux.md, R-06): the newest records of the black box of the project, a filter by group, "only this file", a text search
/// (an AR number finds exactly its record) and older pages on request. Reading happens off the UI thread, a page at a time (at most 200 records), and only the newest request is shown.
/// </summary>
public sealed class ReduxView : DockPanel
{
    /// <summary>The number of records one page reads.</summary>
    public const int PageSize = 200;

    private const string RowTemplate = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <Grid Height="22">
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width="92" /><ColumnDefinition Width="128" /><ColumnDefinition Width="130" /><ColumnDefinition Width="180" /><ColumnDefinition Width="*" />
            </Grid.ColumnDefinitions>
            <TextBlock Grid.Column="0" Text="{Binding ArId}" Foreground="#75BEFF" VerticalAlignment="Center" />
            <TextBlock Grid.Column="1" Text="{Binding When}" Foreground="#9D9D9D" VerticalAlignment="Center" />
            <TextBlock Grid.Column="2" Text="{Binding Kind}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" />
            <TextBlock Grid.Column="3" Text="{Binding Path}" Foreground="#C8C8C8" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" />
            <TextBlock Grid.Column="4" Text="{Binding Description}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" />
          </Grid>
        </DataTemplate>
        """;

    private readonly Func<long, Func<JournalRecord, bool>, CancellationToken, Task<IReadOnlyList<JournalRecord>>> readPage;
    private readonly ComboBox filter = new() { Width = 175, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ToggleButton onlyFile = new() { Content = "Only this file", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
    private readonly FindField search = new() { Width = 180, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Controls.PathTextBlock count = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Button older = new() { Content = "Show older records", Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer typed = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Button revision = new() { Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly List<Row> rows = [];
    private CancellationTokenSource? reading;
    private long generation;
    private string? currentFile;
    private readonly Func<ReduxEntry, CancellationToken, Task<(ReduxVersion? Version, string? Problem)>>? rebuild;
    private readonly Action<ReduxEntry, string, string>? restore;
    private readonly Border preview = new() { Padding = new Thickness(8), BorderThickness = new Thickness(0, 1, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? previewing;
    private readonly TextBlock size = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), Opacity = 0.75 };

    /// <summary>Raised when the person asks for a cleanup (the window previews it and asks before anything goes).</summary>
    public event Action? CleanupRequested;

    /// <summary>Reads the size of the black box and its budget, or null when the view has no source for it.</summary>
    public Func<CancellationToken, Task<(long Bytes, long Budget)>>? ReadSize { get; init; }

    /// <summary>Initializes a new instance of the <see cref="ReduxView"/> class.</summary>
    /// <param name="readPage">Reads a page: the newest records before a sequence number (long.MaxValue for the newest) that match, at most <see cref="PageSize"/>.</param>
    /// <param name="rebuild">Rebuilds the text of the file before and after a step, or says why it cannot (null: no preview).</param>
    /// <param name="restore">Puts a text back into its file as one new change that can be undone (the line, the text, what to call the change).</param>
    public ReduxView(
        Func<long, Func<JournalRecord, bool>, CancellationToken, Task<IReadOnlyList<JournalRecord>>> readPage,
        Func<ReduxEntry, CancellationToken, Task<(ReduxVersion? Version, string? Problem)>>? rebuild = null,
        Action<ReduxEntry, string, string>? restore = null)
    {
        this.readPage = readPage ?? throw new ArgumentNullException(nameof(readPage));
        this.rebuild = rebuild;
        this.restore = restore;
        preview.SetResourceReference(Border.BorderBrushProperty, "Line");
        list.SelectionChanged += (_, _) =>
        {
            RefreshRevision();
            ShowPreview(list.SelectedItem is Row picked ? picked.Entry : null);
        };
        revision.Click += (_, _) =>
        {
            if (revision.Tag is string node) RevisionRequested?.Invoke(node);
        };
        SetResourceReference(BackgroundProperty, "Panel");
        LastChildFill = true;
        foreach ((ReduxFilter value, string label) in Filters) filter.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        filter.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(filter, "Redux filter");
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Redux");
        System.Windows.Automation.AutomationProperties.SetName(list, "Redux records");
        System.Windows.Automation.AutomationProperties.SetName(onlyFile, "Only this file");
        filter.SelectionChanged += (_, _) => Reload();
        onlyFile.Click += (_, _) => Reload();
        search.TextChanged += (_, _) =>
        {
            typed.Stop();
            typed.Start();
        };
        typed.Tick += (_, _) =>
        {
            typed.Stop();
            Reload();
        };
        Button refresh = new() { Content = "Refresh", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 8, 0) };
        refresh.Click += (_, _) => Reload();
        older.Click += (_, _) => Load(more: true);
        list.ItemTemplate = (DataTemplate)XamlReader.Parse(StudioTheme.InTheme(RowTemplate));
        list.SetResourceReference(Control.ForegroundProperty, "Text");
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && list.SelectedItem is Row row)
            {
                Clipboard.SetText(row.ArId);   // the person copies the AR number to name the record elsewhere
                e.Handled = true;
            }
        };

        WrapPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 2) };   // a narrow tab wraps the bar instead of hiding its end
        foreach (FrameworkElement part in new FrameworkElement[] { filter, onlyFile, search }) part.Margin = new Thickness(0, 0, 8, 4);
        bar.Children.Add(filter);
        bar.Children.Add(onlyFile);
        bar.Children.Add(new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        bar.Children.Add(search);
        bar.Children.Add(refresh);
        bar.Children.Add(count);
        bar.Children.Add(size);
        Button cleanup = new() { Content = "Clean up…", Padding = new Thickness(8, 2, 8, 2) };
        System.Windows.Automation.AutomationProperties.SetName(cleanup, "Clean up Redux");
        cleanup.Click += (_, _) => CleanupRequested?.Invoke();
        bar.Children.Add(cleanup);
        bar.Children.Add(revision);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Grid head = new() { Margin = new Thickness(13, 0, 8, 2) };
        string[] heads = ["AR", "When", "Kind", "File", "What"];
        double[] widths = [92, 128, 130, 180];
        for (int i = 0; i < heads.Length; i++)
        {
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = i < widths.Length ? new GridLength(widths[i]) : new GridLength(1, GridUnitType.Star) });
            TextBlock cell = new() { Text = heads[i], FontWeight = FontWeights.SemiBold, Opacity = 0.8 };
            Grid.SetColumn(cell, i);
            head.Children.Add(cell);
        }

        SetDock(head, Dock.Top);
        Children.Add(head);
        SetDock(preview, Dock.Bottom);
        Children.Add(preview);
        SetDock(older, Dock.Bottom);
        Children.Add(older);
        Children.Add(list);
        UpdateOnlyFile();
    }

    /// <summary>The groups of the filter, as the list shows them.</summary>
    public static IReadOnlyList<(ReduxFilter Value, string Label)> Filters { get; } =
    [
        (ReduxFilter.All, "Everything"),
        (ReduxFilter.Moments, "Moments (saves, builds, pastes…)"),
        (ReduxFilter.Steps, "Typing and edits"),
        (ReduxFilter.UndoRedo, "Undo and redo"),
        (ReduxFilter.Other, "Other parts of AMPLE"),
    ];

    /// <summary>Gets the lines shown now (for a test).</summary>
    public IReadOnlyList<ReduxEntry> Shown => [.. rows.Select(r => r.Entry)];

    /// <summary>Gets the project-relative path of the file "only this file" is about, or null.</summary>
    public string? CurrentFile => currentFile;

    /// <summary>Tells the view which file is active (for "only this file"); the list reads again when that filter is on.</summary>
    /// <param name="relativePath">The project-relative path, or null when no file is active.</param>
    public void SetCurrentFile(string? relativePath)
    {
        if (string.Equals(currentFile, relativePath, StringComparison.Ordinal)) return;
        currentFile = relativePath;
        UpdateOnlyFile();
        if (onlyFile.IsChecked == true) Reload();
    }

    private bool selectFirst;

    /// <summary>Shows one record (the AMPLE Redux record of a revision, asked for in the history graph): the filters are cleared and it is searched by its number.</summary>
    /// <param name="sequence">The number of the record.</param>
    public void ShowRecord(long sequence)
    {
        filter.SelectedIndex = 0;
        onlyFile.IsChecked = false;
        search.Text = ReduxRecordReference.Compact(sequence);
        typed.Stop();   // this read is the one for the text that was just set
        selectFirst = true;
        Reload();
    }

    /// <summary>Gets or sets what finds the revision a record belongs to: the one it made, or else the first one made after it; null when there is none.</summary>
    public Func<long, (string NodeId, bool Exact)?>? RevisionOf { get; set; }

    /// <summary>Raised when the person asks for the revision of the chosen record.</summary>
    public event Action<string>? RevisionRequested;

    /// <summary>Works out again which revision the chosen record belongs to (after the history changed).</summary>
    public void RefreshRevision()
    {
        (string NodeId, bool Exact)? found = (list.SelectedItem as Row)?.Entry is { } entry ? RevisionOf?.Invoke(entry.Seq) : null;
        revision.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        if (found is not { } at) return;
        revision.Tag = at.NodeId;
        string id = HistoryModel.ShortId(at.NodeId);
        revision.Content = at.Exact ? "Show checkpoint " + id : $"Show checkpoint {id} (the next one)";
        revision.ToolTip = at.Exact ? "The checkpoint this record made, in the history graph" : "The first checkpoint that was made after this step, in the history graph";
        System.Windows.Automation.AutomationProperties.SetName(revision, "Show checkpoint " + id);
    }

    /// <summary>Selects the newest line when the next read lands (a picture run).</summary>
    public void SelectFirstWhenRead() => selectFirst = true;

    /// <summary>Turns "only this file" on (Edit > History of this file).</summary>
    public void OnlyCurrentFile()
    {
        if (currentFile is not null) onlyFile.IsChecked = true;
    }

    /// <summary>Reads the newest page again with the filters as they are.</summary>
    public void Reload() => Load(more: false);

    private void UpdateOnlyFile()
    {
        onlyFile.IsEnabled = currentFile is not null;
        onlyFile.ToolTip = currentFile is null ? "Open a file to show only its records" : "Only the records of " + currentFile;
        if (currentFile is null) onlyFile.IsChecked = false;
    }

    private async void Load(bool more)
    {
        reading?.Cancel();
        CancellationTokenSource mine = new();
        reading = mine;
        long ticket = ++generation;
        ReduxFilter group = filter.SelectedItem is ComboBoxItem { Tag: ReduxFilter f } ? f : ReduxFilter.All;
        string words = search.Text;
        string? file = onlyFile.IsChecked == true ? currentFile : null;
        long before = more && rows.Count > 0 ? rows[^1].Entry.Seq : long.MaxValue;
        count.Text = "Reading the black box…";
        older.IsEnabled = false;
        IReadOnlyList<JournalRecord> page;
        try
        {
            page = await readPage(before, r => Wanted(ReduxEntry.From(r), group, words, file), mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or System.IO.InvalidDataException)
        {
            if (ticket == generation) count.Text = "The black box could not be read: " + ex.Message;
            return;
        }

        if (ticket != generation) return;   // a newer request has started: this answer is about other filters
        if (!more)
        {
            rows.Clear();
            list.Items.Clear();
        }

        foreach (JournalRecord record in page)
        {
            Row row = new(ReduxEntry.From(record));
            rows.Add(row);
            list.Items.Add(row);
        }

        if (selectFirst && rows.Count > 0)
        {
            selectFirst = false;
            list.SelectedIndex = 0;
        }

        older.Visibility = page.Count >= PageSize ? Visibility.Visible : Visibility.Collapsed;
        if (!more && ReadSize is { } readSize)
        {
            try
            {
                (long bytes, long budget) = await readSize(mine.Token);
                if (ticket == generation)
                {
                    size.Text = ReduxCleanup.SizeLine(bytes, budget);
                    size.Foreground = ReduxCleanup.Warns(bytes, budget) ? new SolidColorBrush(StudioTheme.Rgb(0xCC, 0xA7, 0x00)) : null;
                    if (size.Foreground is null) size.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // the size is a hint: the list stands without it
            }
        }

        older.IsEnabled = true;
        count.Text = rows.Count == 1 ? "1 record" : rows.Count.ToString(CultureInfo.CurrentCulture) + " records" + (page.Count >= PageSize ? " (older ones on request)" : string.Empty);
    }

    /// <summary>Gets whether a preview is shown (for a test).</summary>
    public bool PreviewShown => preview.Visibility == Visibility.Visible;

    // a line about a file: rebuild its text before and after (off the UI thread), show the change and offer to restore either text as one new step
    private async void ShowPreview(ReduxEntry? entry)
    {
        previewing?.Cancel();
        if (entry is null || rebuild is null || entry.StudioKind is null || entry.Path.Length == 0)
        {
            preview.Visibility = Visibility.Collapsed;
            return;
        }

        CancellationTokenSource mine = new();
        previewing = mine;
        preview.Visibility = Visibility.Visible;
        preview.Child = new TextBlock { Text = "Rebuilding " + entry.Path + " at " + entry.ArId + "…", Opacity = 0.75 };
        (ReduxVersion? version, string? problem) found;
        try
        {
            found = await rebuild(entry, mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            found = (null, ex.Message);
        }

        if (!ReferenceEquals(previewing, mine)) return;   // another line was chosen meanwhile
        if (found.version is not { } version)
        {
            preview.Child = new TextBlock { Text = found.problem ?? "This step cannot be rebuilt.", TextWrapping = TextWrapping.Wrap };
            return;
        }

        DockPanel panel = new() { Height = 300 };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(RestoreButton("Restore the text after this step", entry, version.After, entry.ArId + " (after)"));
        if (version.Before is { } before) buttons.Children.Add(RestoreButton("Restore the text before this step", entry, before, entry.ArId + " (before)"));
        const string Hint = "A restore is one new change of the file: Undo takes it back.";
        buttons.Children.Add(new TextBlock { Text = Hint, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new DiffView(("Before " + entry.ArId, version.Before ?? string.Empty), ("After " + entry.ArId, version.After)));
        preview.Child = panel;
    }

    private Button RestoreButton(string caption, ReduxEntry entry, string text, string label)
    {
        Button button = new() { Content = caption, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0), IsEnabled = restore is not null };
        System.Windows.Automation.AutomationProperties.SetName(button, caption);
        button.Click += (_, _) => restore?.Invoke(entry, text, label);
        return button;
    }

    /// <summary>The one rule of what the view shows: the group, the file and the search together. A record that repeats another one is found by its number only.</summary>
    /// <param name="entry">The line.</param>
    /// <param name="group">The group.</param>
    /// <param name="words">The search.</param>
    /// <param name="file">The file, or null for all.</param>
    /// <returns>True when it is shown.</returns>
    public static bool Wanted(ReduxEntry entry, ReduxFilter group, string? words, string? file) =>
        entry is not null && entry.IsIn(group) && entry.IsAbout(file) && entry.Matches(words)
        && (!entry.Repeats || ReduxRecordReference.TryParse((words ?? string.Empty).Trim(), out _));

    // what one line of the list binds to
    private sealed class Row(ReduxEntry entry)
    {
        public ReduxEntry Entry { get; } = entry;

        public string ArId => Entry.ArId;

        public string When => Entry.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        public string Kind => Entry.Kind;

        public string Path => Entry.Path;

        public string Description => Entry.Description;
    }
}
