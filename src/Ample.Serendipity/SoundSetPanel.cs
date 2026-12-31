using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>
/// The sound sets in the Instrument menu of the Keyboard panel: the set that is chosen with its instruments, and "From another song…" with a search, the last used,
/// the favourites, the open songs and the songs of the project. Songs are read off the window's thread; a song that cannot be read is a grey row with a short reason.
/// </summary>
internal sealed class SoundSetPanel : StackPanel
{
    /// <summary>The words of the button that opens the list.</summary>
    public const string Browse = "From another song…";

    private readonly SoundSetHost host;
    private readonly Action done;
    private readonly StackPanel active = new();
    private readonly StackPanel changes = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 2, 0, 2) };
    private readonly Button browse;
    private readonly StackPanel list = new() { Visibility = Visibility.Collapsed };
    private readonly FindField search = new() { MinWidth = 260, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel results = new();
    private readonly Dictionary<string, SoundSet> opened = new(StringComparer.OrdinalIgnoreCase);   // the songs whose instruments are shown, read
    private readonly Dictionary<string, string> problems = new(StringComparer.OrdinalIgnoreCase);   // the songs that could not be read, and why
    private IReadOnlyList<SetEntry> rows = [];
    private CancellationTokenSource? reading;
    private long ticket;

    /// <summary>Initializes a new instance of the <see cref="SoundSetPanel"/> class.</summary>
    /// <param name="host">What it needs from the Studio.</param>
    /// <param name="done">Closes the menu after a choice.</param>
    public SoundSetPanel(SoundSetHost host, Action done)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.done = done ?? throw new ArgumentNullException(nameof(done));
        browse = new Button { Content = Browse, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(browse, Browse);
        AutomationProperties.SetName(search, "Search songs and instruments");
        search.ToolTip = "Search songs, instruments and types";
        browse.Click += (_, _) => ToggleBrowse();
        search.TextChanged += (_, _) => Show();
        list.Children.Add(search);
        list.Children.Add(results);
        Children.Add(active);
        Children.Add(browse);
        Children.Add(list);
        // the state lives as long as the window: the panel listens only while it is shown
        Loaded += (_, _) =>
        {
            host.State.Changed -= Refresh;
            host.State.Changed += Refresh;
            host.State.Edited -= ShowChanges;
            host.State.Edited += ShowChanges;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            host.State.Changed -= Refresh;
            host.State.Edited -= ShowChanges;
            Stop();
        };
        Refresh();
    }

    /// <summary>Gets the words of the rows of the chosen set: the instrument, with a check mark at the one that plays.</summary>
    internal IReadOnlyList<string> ActiveRows => [.. active.Children.OfType<Button>().Select(AutomationProperties.GetName)];

    /// <summary>Gets the words of the rows of the list that is open.</summary>
    internal IReadOnlyList<string> ListRows => [.. results.Children.OfType<FrameworkElement>().Select(NameOf)];

    /// <summary>Gets a value indicating whether the list of songs is open.</summary>
    internal bool IsBrowsing => list.Visibility == Visibility.Visible;

    /// <summary>The menu opens: the list of songs is closed and its search empty, so the first click on the button opens it.</summary>
    internal void Begin()
    {
        Stop();
        list.Visibility = Visibility.Collapsed;
        search.Text = string.Empty;
        Refresh();
    }

    /// <summary>Opens or closes the list of songs; opened, it is read again.</summary>
    internal void ToggleBrowse()
    {
        bool open = list.Visibility != Visibility.Visible;
        list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open)
        {
            Stop();
            return;
        }

        search.Focus();
        // fire-and-forget-ok: ReadRowsSafeAsync catches the cancel; a song that cannot be read is a grey row
        _ = ReadRowsSafeAsync();
    }

    /// <summary>Shows what is chosen now; called when the menu opens and when the choice changes.</summary>
    internal void Refresh()
    {
        active.Children.Clear();
        SoundSetState state = host.State;
        if (state.Set is not { } set) return;
        DockPanel head = new() { Margin = new Thickness(0, 6, 0, 2) };
        Button close = Small("✕", "Close the set", "Back to the song");
        close.Click += (_, _) =>
        {
            state.Close();
            done();
        };
        ToggleButton star = Star(set.Path);
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(star, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(star);
        head.Children.Add(NeonParts.Label(set.Name, "Text", 12, bold: true));
        active.Children.Add(head);
        foreach (SetInstrument i in set.Instruments) active.Children.Add(InstrumentRow(set, i, state.Block == i.Name));
        active.Children.Add(changes);
        ShowChanges();
    }

    /// <summary>Gets the words of the line about the values of the sound that plays: what differs from its song, or why a value cannot change; empty when there is nothing to say.</summary>
    internal string ChangesText => changes.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? string.Empty;

    // what differs from the song of the set, and a way back; or why the values of this sound cannot change
    private void ShowChanges()
    {
        changes.Children.Clear();
        SoundSetState state = host.State;
        if (state.Set is not { } set || state.Block is not { } block) return;
        string? why = set.Instruments.FirstOrDefault(i => i.Name == block)?.Type is { } type && type.StartsWith("plugin", StringComparison.Ordinal) ? "Values: a plugin keeps its own state" : null;
        string said = why ?? state.Said ?? (state.IsChanged ? $"{state.ChangedCount} {(state.ChangedCount == 1 ? "value" : "values")} changed" : string.Empty);
        if (said.Length == 0) return;
        changes.Children.Add(NeonParts.Label(said, why is null && state.IsChanged ? "Accent" : "Muted", 11));
        if (!state.IsChanged) return;
        Button reset = Small("Reset", "Reset values", $"Put the values of {set.Name} back");
        reset.Margin = new Thickness(8, 0, 0, 0);
        reset.Click += (_, _) => state.Reset();
        changes.Children.Add(reset);
    }

    private static string NameOf(FrameworkElement e) => AutomationProperties.GetName(e) is { Length: > 0 } name ? name : e is TextBlock t ? t.Text : string.Empty;

    private static Button Small(string text, string name, string tip)
    {
        Button button = NeonParts.Small(text, name, tip);
        button.MinHeight = 22;
        return button;
    }

    private ToggleButton Star(string path)
    {
        bool favourite = host.State.IsFavourite(path);
        ToggleButton star = new()
        {
            Content = favourite ? "★" : "☆",
            IsChecked = favourite,
            Padding = new Thickness(7, 1, 7, 1),
            Margin = new Thickness(0, 0, 4, 0),
        };
        star.SetResourceReference(StyleProperty, typeof(ToggleButton));
        star.ToolTip = "Keep this song as a favourite, in every project";
        AutomationProperties.SetName(star, "Favourite");
        star.Click += (_, _) =>
        {
            if (!host.State.SetFavourite(path, star.IsChecked == true)) star.IsChecked = host.State.IsFavourite(path);
            star.Content = star.IsChecked == true ? "★" : "☆";
        };
        return star;
    }

    private Button InstrumentRow(SoundSet set, SetInstrument i, bool current)
    {
        string text = $"{i.Name} ({i.Type})";
        TextBlock mark = NeonParts.Label(current ? "✓" : string.Empty, "Accent", 12, bold: true), words = NeonParts.Label(text, i.Why is null ? "Text" : "Muted", 12, bold: current);
        mark.Width = 18;
        DockPanel face = new();
        DockPanel.SetDock(mark, Dock.Left);
        face.Children.Add(mark);
        face.Children.Add(words);
        Button row = new()
        {
            Content = face,
            ToolTip = i.Why ?? text,
            Padding = new Thickness(6, 3, 8, 3),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(row, text);
        AutomationProperties.SetItemStatus(row, current ? "Current" : i.Why is null ? string.Empty : "Cannot be played");
        AutomationProperties.SetHelpText(row, i.Why ?? string.Empty);
        if (i.Why is null) row.Click += (_, _) => Choose(set, i.Name);
        return row;
    }

    private void Choose(SoundSet set, string block)
    {
        SetOwn own = host.Own();
        host.State.Choose(set, block, own.Path, own.Block);
        done();
    }

    private void Stop()
    {
        reading?.Cancel();
        reading = null;
        ticket++;
    }

    // a stop (the list closed, another read) cancels the task: that is not a fault
    private async Task ReadRowsSafeAsync()
    {
        try
        {
            await ReadRowsAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // stopped on purpose
        }
    }

    // the songs of the list are found and checked off the window's thread; the rows come back when they are known
    private async Task ReadRowsAsync()
    {
        Stop();
        CancellationTokenSource mine = reading = new CancellationTokenSource();
        long mineTicket = ticket;
        SetOwn own = host.Own();
        IReadOnlyList<(string Path, string Text)> open = host.OpenSongs();
        (string Path, string Block)[] last = [.. host.State.LastUsed.Select(c => (c.Path, c.Block))];
        string[] favourites = [.. host.State.Favourites];
        IReadOnlyList<SetEntry> found = await Task.Run(
            () => SoundSets.Rows(last, favourites, open.Select(o => o.Path), SoundSets.SongsOf(own.Root), own.Path, File.Exists), mine.Token).ConfigureAwait(true);
        if (mineTicket != ticket) return;
        rows = found;
        Show();
        if (own.Parse is not { } parse) return;
        string[] indexed = [.. found.Where(r => !r.Missing).Select(r => r.Path).Distinct(StringComparer.OrdinalIgnoreCase)];
        // the instruments of the songs are read one at a time, so a search finds them; the rows are drawn again when it is done
        await Task.Run(() => host.Index.Fill(indexed, own.Root, parse, mine.Token), mine.Token).ConfigureAwait(true);
        if (mineTicket == ticket) Show();
    }

    private void Show()
    {
        results.Children.Clear();
        IReadOnlyList<SetEntry> shown = SoundSets.Search(rows, search.Text, host.Index.Get);
        if (shown.Count == 0)
        {
            results.Children.Add(NeonParts.Label(rows.Count == 0 ? "No songs" : "No match", "Muted", 12));
            return;
        }

        string? group = null;
        foreach (SetEntry entry in shown)
        {
            if (entry.Group != group)
            {
                group = entry.Group;
                results.Children.Add(NeonParts.Heading(group));
            }

            results.Children.Add(SongRow(entry));
            if (opened.TryGetValue(entry.Path, out SoundSet? set) && entry.Block is null)
            {
                foreach (SetInstrument i in set.Instruments) results.Children.Add(Indented(InstrumentRow(set, i, host.State.Set?.Path == set.Path && host.State.Block == i.Name)));
            }
        }
    }

    private static FrameworkElement Indented(FrameworkElement row)
    {
        row.Margin = new Thickness(18, 0, 0, 0);
        return row;
    }

    private FrameworkElement SongRow(SetEntry entry)
    {
        string why = entry.Missing ? "Not found" : problems.GetValueOrDefault(entry.Path) ?? string.Empty;
        string text = why.Length > 0 ? $"{entry.Text} - {why}" : entry.Text;
        DockPanel row = new();
        AutomationProperties.SetName(row, text);
        if (entry.Missing || why.Length > 0)
        {
            Button remove = Small("Remove", "Remove " + entry.Name, "Forget this song");
            remove.Click += (_, _) => Remove(entry);
            DockPanel.SetDock(remove, Dock.Right);
            if (entry.Group is SoundSets.GroupFavourites or SoundSets.GroupLast) row.Children.Add(remove);
        }
        else if (entry.Block is null)
        {
            ToggleButton star = Star(entry.Path);
            DockPanel.SetDock(star, Dock.Right);
            row.Children.Add(star);
        }

        TextBlock words = NeonParts.Label(text, why.Length > 0 ? "Muted" : "Text", 12);
        Button song = new()
        {
            Content = words,
            Padding = new Thickness(6, 3, 8, 3),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            MaxWidth = 380,
        };
        AutomationProperties.SetName(song, text);
        song.ToolTip = UserFolderText.Shown(entry.Path);
        if (why.Length == 0) song.Click += (_, _) => _ = OpenAsync(entry);
        row.Children.Add(song);
        return row;
    }

    private void Remove(SetEntry entry)
    {
        host.State.SetFavourite(entry.Path, false);
        host.State.ForgetLast(entry.Path);
        rows = [.. rows.Where(r => !(r.Group == entry.Group && SoundSets.SamePath(r.Path, entry.Path)))];
        Show();
    }

    // a click on a song opens its instruments; on a row of the last used the instrument plays at once
    private async Task OpenAsync(SetEntry entry)
    {
        if (entry.Block is null && opened.Remove(entry.Path))
        {
            Show();
            return;
        }

        SetOwn own = host.Own();
        if (own.Parse is not { } parse)
        {
            problems[entry.Path] = "No song is open";
            Show();
            return;
        }

        string? text = host.OpenSongs().FirstOrDefault(o => SoundSets.SamePath(o.Path, entry.Path)).Text;
        long mine = ticket;
        SetLoad loaded = await Task.Run(() => SoundSets.Load(entry.Path, own.Root, parse, text, host.WhyNot)).ConfigureAwait(true);
        if (mine != ticket) return;
        if (loaded.Set is not { } set)
        {
            problems[entry.Path] = loaded.Problem ?? "Cannot be read";
            Show();
            return;
        }

        problems.Remove(entry.Path);
        if (entry.Block is { } block && set.Playable.Any(i => i.Name == block))
        {
            Choose(set, block);
            return;
        }

        if (entry.Block is { } gone) problems[entry.Path] = $"{gone} is not in it";
        else opened[entry.Path] = set;
        Show();
    }
}
