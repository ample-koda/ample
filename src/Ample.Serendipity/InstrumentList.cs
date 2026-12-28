using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A block in the list of instruments.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Type">Its type.</param>
/// <param name="Why">Why the keys cannot play it, or null when they can.</param>
internal sealed record KeysInstrument(string Name, string Type, string? Why = null);

/// <summary>
/// The instruments the keys can play: the blocks of the song with their type, the one of now marked, and the own sound of the keyboard as the last row. It keeps no
/// choice of its own: a click is told, and <see cref="Show"/> says what is chosen. The arrow keys, Home and End go through the rows, Enter chooses.
/// A block the keys cannot play is grey: it is reached as the others are and says why, and it cannot be chosen.
/// </summary>
internal sealed class InstrumentList : ScrollViewer
{
    /// <summary>The words of the last row.</summary>
    public const string Own = "Own sound…";

    private readonly StackPanel rows = new();
    private string shown = "?";

    /// <summary>Initializes a new instance of the <see cref="InstrumentList"/> class.</summary>
    public InstrumentList()
    {
        (MaxHeight, Focusable, Content) = (260, false, rows);
        (VerticalScrollBarVisibility, HorizontalScrollBarVisibility) = (ScrollBarVisibility.Auto, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(this, "Instruments");
        KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Once);
        PreviewKeyDown += (_, e) => e.Handled = Move(e.OriginalSource, e.Key);
    }

    /// <summary>Raised with the name of the block that was clicked, or null for the own sound.</summary>
    public event Action<string?>? Chosen;

    /// <summary>Gets the row that was brought into view last because it became the current one.</summary>
    internal string? InView { get; private set; }

    /// <summary>Gets the rows: the words, and whether it is the one of now.</summary>
    internal IReadOnlyList<(string Text, bool Current)> Rows => [.. Buttons.Select(b => (AutomationProperties.GetName(b), IsCurrent(b)))];

    /// <summary>Gets the grey rows: the words, and what a screen reader says about them.</summary>
    internal IReadOnlyList<(string Text, string Why)> Grey =>
        [.. Buttons.Where(b => AutomationProperties.GetHelpText(b).Length > 0).Select(b => (AutomationProperties.GetName(b), AutomationProperties.GetHelpText(b)))];

    /// <summary>Gets the words of the row that was given the focus last, whether Windows let it have it or not (a window that is not in front).</summary>
    internal string? Given { get; private set; }

    /// <summary>Gets the words of the row that has the focus, or null.</summary>
    internal string? Focused => Buttons.FirstOrDefault(b => b.IsFocused) is { } row ? AutomationProperties.GetName(row) : null;

    /// <summary>Gets the line for a song without instruments, or an empty text.</summary>
    internal string EmptyText => rows.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? string.Empty;

    private IEnumerable<Button> Buttons => rows.Children.OfType<Button>();

    /// <summary>Shows the instruments; the same ones again change nothing.</summary>
    /// <param name="blocks">The blocks, in the order of the song.</param>
    /// <param name="current">The block that plays, or null for the own sound.</param>
    /// <param name="own">The name of the own sound.</param>
    /// <param name="isMarked">False while the keys play from a sound set: none of these rows is the one of now.</param>
    public void Show(IReadOnlyList<KeysInstrument> blocks, string? current, string own, bool isMarked = true)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        bool isBlock = blocks.Any(b => b.Name == current && b.Why is null);   // for one that cannot be played the own sound is heard
        string now = string.Join('\n', blocks.Select(b => b.Name + " " + b.Type + " " + b.Why)) + "\n\n" + (isBlock ? current : string.Empty) + "\n" + own + "\n" + isMarked;
        if (now == shown) return;
        shown = now;
        object? focused = Buttons.FirstOrDefault(b => b.IsFocused)?.Tag, before = Buttons.FirstOrDefault(IsCurrent)?.Tag;
        rows.Children.Clear();
        if (blocks.Count == 0)
        {
            TextBlock none = NeonParts.Label("No instruments", "Muted", 12);
            none.Margin = new Thickness(8, 4, 8, 4);
            rows.Children.Add(none);
        }

        foreach (KeysInstrument b in blocks) rows.Children.Add(Row(b.Name, $"{b.Name} ({b.Type})", $"{b.Name} ({b.Type})", isMarked && isBlock && b.Name == current, b.Why));
        rows.Children.Add(Row(string.Empty, Own, "General MIDI: " + own, isMarked && !isBlock));
        Button? marked = Buttons.FirstOrDefault(IsCurrent);
        // a button of a device goes through the list: it is followed, unless somebody walked to another row with the arrow keys
        bool moved = !Equals(marked?.Tag, before) && (focused is null || Equals(focused, before));
        if (moved && marked is not null)
        {
            InView = AutomationProperties.GetName(marked);
            // fire-and-forget-ok: it only scrolls, and the window reports what fails in its queue
            _ = Dispatcher.InvokeAsync(() => marked.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);   // after the new rows have a place
        }

        if (focused is not null && moved && marked is not null) Give(marked);
        else if (focused is not null) Give(Buttons.FirstOrDefault(b => Equals(b.Tag, focused)) ?? Buttons.First());   // the row went with the block: the keys stay in the list
    }

    /// <summary>Gives the row of now the focus.</summary>
    public void FocusCurrent() => Give(Buttons.FirstOrDefault(IsCurrent) ?? Buttons.First());

    private void Give(Button row)
    {
        Given = AutomationProperties.GetName(row);
        row.Focus();
        row.BringIntoView();
    }

    private static bool IsCurrent(Button row) => AutomationProperties.GetItemStatus(row) == "Current";

    private Button Row(string block, string text, string tip, bool current, string? why = null)
    {
        TextBlock mark = NeonParts.Label(current ? "✓" : string.Empty, "Accent", 12, bold: true), words = NeonParts.Label(text, why is null ? "Text" : "Muted", 12, bold: current);
        mark.Width = 18;
        DockPanel face = new();
        DockPanel.SetDock(mark, Dock.Left);
        face.Children.Add(mark);
        face.Children.Add(words);
        Button row = new()
        {
            Content = face,
            Tag = block,
            ToolTip = why ?? tip,
            Padding = new Thickness(6, 4, 8, 4),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            MaxWidth = 420,
        };
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(row, text);
        AutomationProperties.SetItemStatus(row, current ? "Current" : why is null ? string.Empty : "Cannot be played");
        AutomationProperties.SetHelpText(row, why ?? string.Empty);
        if (why is null) row.Click += (_, _) => Chosen?.Invoke(block.Length > 0 ? block : null);
        return row;
    }

    private bool Move(object from, Key key)
    {
        List<Button> all = [.. Buttons];
        int at = all.FindIndex(b => ReferenceEquals(b, from));
        int? wanted = key switch { Key.Down => at + 1, Key.Up => at - 1, Key.Home => 0, Key.End => all.Count - 1, _ => null };
        if (wanted is not { } to) return false;
        Give(all[Math.Clamp(to, 0, all.Count - 1)]);
        return true;
    }
}
