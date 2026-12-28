using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The list of patterns beside the Playlist (AMPLE Metal): a click chooses what is drawn, a double click opens it, and the menu names and colours it.</summary>
internal sealed class PatternsPanel : DockPanel
{
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private IReadOnlyList<PatternItem> items = [];
    private bool filling;
    private (Point At, PatternItem Item)? press;

    /// <summary>Initializes a new instance of the <see cref="PatternsPanel"/> class.</summary>
    public PatternsPanel()
    {
        LastChildFill = true;
        Background = StudioMaterials.RowBack;
        TextBlock title = new() { Text = "Patterns", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 6, 8, 6), Foreground = StudioMaterials.LightInkBrush };
        Button plus = new() { Content = "+", ToolTip = "New pattern", Width = 22, Height = 22, Padding = new Thickness(0), Margin = new Thickness(0, 4, 6, 4) };
        AutomationProperties.SetName(plus, "New pattern");
        plus.Click += (_, _) => NewRequested?.Invoke();
        DockPanel head = new() { LastChildFill = true };
        SetDock(plus, Dock.Right);
        head.Children.Add(plus);
        head.Children.Add(title);
        SetDock(head, Dock.Top);
        Children.Add(head);
        list.Background = StudioMaterials.RowBack;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(list, "Patterns");
        AutomationProperties.SetName(this, "Patterns of the song");
        list.SelectionChanged += (_, _) =>
        {
            if (!filling && Chosen is { } item) ItemChosen?.Invoke(item);
        };
        list.PreviewMouseLeftButtonDown += (_, e) => press = Under(e.OriginalSource) is { } item ? (e.GetPosition(this), item) : null;
        list.PreviewMouseLeftButtonUp += (_, _) => press = null;
        list.PreviewMouseMove += (_, e) =>
        {
            // a pattern is dragged to the tracks
            if (press is not { } held || e.LeftButton != MouseButtonState.Pressed) return;
            Vector moved = e.GetPosition(this) - held.At;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            press = null;
            DragDrop.DoDragDrop(list, new DataObject(typeof(PatternItem), held.Item), DragDropEffects.Copy);
        };
        list.MouseDoubleClick += (_, e) =>
        {
            if (Under(e.OriginalSource) is { } item) Opened?.Invoke(item);
        };
        list.PreviewMouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (Under(e.OriginalSource) is not { } item)
            {
                MenuItem more = new() { Header = "New pattern..." };
                more.Click += (_, _) => NewRequested?.Invoke();
                new ContextMenu { PlacementTarget = list, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, Items = { more }, IsOpen = true }.Focus();
                return;
            }

            list.SelectedIndex = items.ToList().IndexOf(item);
            MenuRequested?.Invoke(item);
        };
        list.KeyDown += (_, e) =>
        {
            if (Chosen is not { } item || e.Key is not (Key.Enter or Key.F2 or Key.Apps or Key.Delete)) return;
            if (e.Key == Key.Enter) Opened?.Invoke(item);
            else if (e.Key == Key.F2) StyleRequested?.Invoke(item);
            else if (e.Key == Key.Delete) DeleteRequested?.Invoke(item);
            else MenuRequested?.Invoke(item);
            e.Handled = true;
        };
        Children.Add(list);
    }

    /// <summary>A pattern was chosen to draw with.</summary>
    public event Action<PatternItem>? ItemChosen;

    /// <summary>A pattern is opened.</summary>
    public event Action<PatternItem>? Opened;

    /// <summary>The name and the colour of a pattern are asked for.</summary>
    public event Action<PatternItem>? StyleRequested;

    /// <summary>A new pattern is asked for.</summary>
    public event Action? NewRequested;

    /// <summary>A pattern is to go.</summary>
    public event Action<PatternItem>? DeleteRequested;

    /// <summary>The menu of a pattern is asked for.</summary>
    public event Action<PatternItem>? MenuRequested;

    /// <summary>Gets the chosen pattern, or null.</summary>
    public PatternItem? Chosen => list.SelectedIndex >= 0 && list.SelectedIndex < items.Count ? items[list.SelectedIndex] : null;

    /// <summary>Shows the patterns of a song; the chosen one stays chosen.</summary>
    /// <param name="shown">The patterns.</param>
    /// <param name="colourOf">Gives the colour of one.</param>
    public void Show(IReadOnlyList<PatternItem> shown, Func<PatternItem, Color> colourOf)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(colourOf);
        PatternItem? before = Chosen;
        filling = true;
        try
        {
            items = shown;
            list.Items.Clear();
            foreach (PatternItem item in shown) list.Items.Add(Row(item, colourOf(item)));
            if (before is not null) Choose(before.Source, before.Pattern);
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>Chooses a pattern without telling it.</summary>
    /// <param name="source">The block that is heard.</param>
    /// <param name="pattern">Its pattern, or null.</param>
    public void Choose(string source, string? pattern)
    {
        bool was = filling;
        filling = true;
        try
        {
            list.SelectedIndex = items.ToList().FindIndex(i => i.Source == source && i.Pattern == pattern);
        }
        finally
        {
            filling = was;
        }
    }

    private PatternItem? Under(object source)
    {
        DependencyObject? at = source as DependencyObject;
        while (at is Visual and not ListBoxItem) at = VisualTreeHelper.GetParent(at);
        return at is ListBoxItem row && list.ItemContainerGenerator.IndexFromContainer(row) is >= 0 and int index && index < items.Count ? items[index] : null;
    }

    private static ListBoxItem Row(PatternItem item, Color colour)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(item.Kind == PatternKind.Drums ? 14 : 0, 0, 0, 0) };
        row.Children.Add(new Border { Width = 10, Height = 14, CornerRadius = new CornerRadius(2), Background = StudioMaterials.Solid(colour), Margin = new Thickness(0, 1, 6, 1) });
        row.Children.Add(new TextBlock { Text = item.Name, Foreground = StudioMaterials.LightInkBrush, VerticalAlignment = VerticalAlignment.Center });
        if (item.Kind == PatternKind.Sequence)
        {
            row.Children.Add(new TextBlock
            {
                Text = item.Block,
                Foreground = StudioMaterials.DimInkBrush,
                FontSize = 10.5,
                Opacity = 0.75,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        ListBoxItem made = new() { Content = row, Padding = new Thickness(6, 3, 6, 3), ToolTip = item.Said };
        AutomationProperties.SetName(made, item.Said);
        return made;
    }
}
