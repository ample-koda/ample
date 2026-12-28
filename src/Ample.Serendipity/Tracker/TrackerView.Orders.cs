using System.Collections.Immutable;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The order list: which pattern comes when.</summary>
public sealed partial class TrackerView
{
    private readonly ListBox orders = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0) };
    private readonly ComboBox sequences = new() { Margin = new Thickness(0, 0, 0, 4) };
    private bool showingOrders;
    private Point? pressedAt;

    private DockPanel OrderArea()
    {
        DockPanel area = new() { Margin = new Thickness(6, 4, 4, 4) };
        AutomationProperties.SetName(sequences, "Sequence");
        AutomationProperties.SetAutomationId(sequences, "TrackerSequence");
        AutomationProperties.SetName(orders, "Orders");
        AutomationProperties.SetAutomationId(orders, "TrackerOrders");
        sequences.SelectionChanged += (_, _) =>
        {
            if (!showingOrders && sequences.SelectedIndex >= 0) Controller.Do((g, m) => new TrackerGridStep((g with { Sequence = sequences.SelectedIndex, Order = 0 }).GoTo(m, 0, 0)));
        };
        WrapPanel tools = new() { Margin = new Thickness(0, 4, 0, 0) };
        tools.Children.Add(Tool("+", "Add an order", "Puts the pattern on screen in behind this order (Insert)", InsertOrder));
        tools.Children.Add(Tool("-", "Delete orders", "Takes the chosen orders out; their patterns stay (Delete)", DeleteOrders));
        tools.Children.Add(Tool("…", "Order menu", "Everything that changes the order list", () => OpenOrderMenu(orders)));
        DockPanel.SetDock(sequences, Dock.Top);
        DockPanel.SetDock(tools, Dock.Bottom);
        area.Children.Add(sequences);
        area.Children.Add(tools);
        area.Children.Add(orders);
        orders.AllowDrop = true;
        orders.MouseDoubleClick += (_, e) =>
        {
            if (OrderAt(e.OriginalSource) < 0) return;
            GoToOrder(orders.SelectedIndex);
            Start(PlayHereAsync());
            e.Handled = true;
        };
        orders.PreviewKeyDown += OrderKeys;
        orders.PreviewMouseLeftButtonDown += (_, e) => pressedAt = OrderAt(e.OriginalSource) >= 0 ? e.GetPosition(orders) : null;
        orders.PreviewMouseMove += DragOrder;
        orders.Drop += DropOrder;
        orders.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            OpenOrderMenu(orders);
        };
        orders.SelectionChanged += (_, _) =>
        {
            if (!showingOrders && orders.SelectedItems.Count == 1) GoToOrder(orders.SelectedIndex);
        };
        return area;
    }

    private void GoToOrder(int order)
    {
        if (order >= 0) Controller.Do((g, m) => new TrackerGridStep(g.GoTo(m, order, 0)));
    }

    private void ReadOrders()
    {
        if (Controller.Module is not { } module) return;
        TrackerGridModel g = Controller.Grid;
        showingOrders = true;
        try
        {
            sequences.ItemsSource = module.Sequences.Select((s, i) => $"{i + 1}  {(s.Name.Length > 0 ? s.Name : "Sequence")}").ToList();
            sequences.SelectedIndex = module.Sequences.Length == 0 ? -1 : g.Sequence;
            ImmutableArray<ushort> list = g.Sequence < module.Sequences.Length ? module.Sequences[g.Sequence].Orders : [];
            int[] chosen = [.. orders.SelectedItems.OfType<ListBoxItem>().Select(i => orders.Items.IndexOf(i))];
            orders.Items.Clear();
            for (int i = 0; i < list.Length; i++)
            {
                string line = WordOf(module, list[i]);
                ListBoxItem item = new() { Content = $"{TrackerCells.Two(i)}  {line}", Padding = new Thickness(4, 1, 4, 1) };
                AutomationProperties.SetName(item, $"Order {i}, {line}");
                orders.Items.Add(item);
            }

            foreach (int i in chosen.Where(i => i < list.Length)) ((ListBoxItem)orders.Items[i]).IsSelected = true;
        }
        finally
        {
            showingOrders = false;
        }

        ShowOrder();
    }

    private static string WordOf(TrackerModule module, ushort order) => order switch
    {
        TrackerSequence.Skip => "+++ skip",
        TrackerSequence.End => "--- end",
        _ when order < module.Patterns.Length && module.Patterns[order].Name is { Length: > 0 } name => $"{TrackerCells.Two(order)} {name}",
        _ => TrackerCells.Two(order),
    };

    private void ShowOrder()
    {
        int at = Controller.Grid.Order;
        if (Controller.Module is { } module && sequences.SelectedIndex != Controller.Grid.Sequence && Controller.Grid.Sequence < module.Sequences.Length)
        {
            ReadOrders();
            return;
        }

        if (showingOrders || at >= orders.Items.Count || at == orders.SelectedIndex || (orders.SelectedItems.Count > 1 && !Playing)) return;
        showingOrders = true;
        try
        {
            orders.SelectedIndex = at;
            orders.ScrollIntoView(orders.Items[at]);
        }
        finally
        {
            showingOrders = false;
        }
    }

    // the chosen orders as one run: the commands work on orders that follow each other
    private (int First, int Count) Chosen()
    {
        int[] at = [.. orders.SelectedItems.OfType<ListBoxItem>().Select(i => orders.Items.IndexOf(i)).Order()];
        return at.Length == 0 ? (Controller.Grid.Order, 1) : (at[0], at[^1] - at[0] + 1);
    }

    private void InsertOrder()
    {
        if (!Allowed()) return;
        // fire-and-forget-ok: the controller says in the status line what went wrong
        _ = Controller.Run((c, m) =>
        {
            int count = c.Grid.Sequence < m.Sequences.Length ? m.Sequences[c.Grid.Sequence].Orders.Length : 0;
            return (new TrackerEditCommand.OrderInsert(Math.Min(count, c.Grid.Order + 1), c.Grid.Pattern, c.Grid.Sequence), null);
        });
    }

    private void DeleteOrders()
    {
        if (!Allowed()) return;
        (int first, int count) = Chosen();
        // fire-and-forget-ok: the controller says in the status line what went wrong
        _ = Controller.Run((c, _) => (new TrackerEditCommand.OrderDelete(first, count, c.Grid.Sequence), null));
    }

    private void MoveOrders(int by)
    {
        if (!Allowed()) return;
        (int first, int count) = Chosen();
        int to = first + by;
        if (to < 0 || to + count > orders.Items.Count) return;
        // fire-and-forget-ok: the controller says in the status line what went wrong
        _ = MoveAsync(first, count, to);
    }

    private async Task MoveAsync(int first, int count, int to)
    {
        if (!await Controller.Run((c, _) => (new TrackerEditCommand.OrderMove(first, to, count, c.Grid.Sequence), null))) return;
        await Controller.Idle;
        showingOrders = true;
        try
        {
            orders.SelectedItems.Clear();
            for (int i = to; i < to + count && i < orders.Items.Count; i++) ((ListBoxItem)orders.Items[i]).IsSelected = true;
        }
        finally
        {
            showingOrders = false;
        }

        GoToOrder(to);
    }

    private void OrderKeys(object sender, KeyEventArgs e)
    {
        bool alt = Keyboard.Modifiers == ModifierKeys.Alt;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Insert: InsertOrder(); break;
            case Key.Delete: DeleteOrders(); break;
            case Key.Up when alt: MoveOrders(-1); break;
            case Key.Down when alt: MoveOrders(1); break;
            case Key.Enter:
                GoToOrder(orders.SelectedIndex);
                Grid.Focus();
                break;
            case Key.Apps: OpenOrderMenu(orders); break;
            default: return;
        }

        e.Handled = true;
    }

    private void OpenOrderMenu(UIElement at)
    {
        ContextMenu menu = new() { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        (int first, int count) = Chosen();
        Dictionary<string, string> counted = new(StringComparer.Ordinal) { ["count"] = TrackerCells.Number(count), ["to"] = TrackerCells.Number(first) };
        AddCommands(menu.Items, "Orders", counted, first);
        menu.Items.Add(new Separator());
        if (Host.SetBlock is { } set)
        {
            // where the block begins and ends is a matter of the song, not of the module
            menu.Items.Add(Item("Start the block here", () => set([("start", $"{first}:0")], "Start the tracker here")));
            menu.Items.Add(Item("End the block here", () => set([("stop", TrackerCells.Number(first + count))], "End the tracker here")));
            menu.Items.Add(Item("Play this sequence in the song", () => set([("subsong", TrackerCells.Number(Controller.Grid.Sequence))], "Choose the sequence")));
        }

        menu.Items.Add(Item("Play from this order", () =>
        {
            GoToOrder(first);
            Start(PlayHereAsync());
        }));
        ThingMenu.Open(menu, "plain");
    }

    private int OrderAt(object? source)
    {
        for (DependencyObject? at = source as DependencyObject; at is not null && !ReferenceEquals(at, orders); at = System.Windows.Media.VisualTreeHelper.GetParent(at))
        {
            if (at is ListBoxItem item) return orders.Items.IndexOf(item);
        }

        return -1;
    }

    private void DragOrder(object sender, MouseEventArgs e)
    {
        if (pressedAt is not { } from || e.LeftButton != MouseButtonState.Pressed || !Controller.Editable) return;
        Vector way = e.GetPosition(orders) - from;
        if (Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        pressedAt = null;
        (int first, int count) = Chosen();
        DragDrop.DoDragDrop(orders, new DataObject("ample-tracker-orders", new[] { first, count }), DragDropEffects.Move);
    }

    private void DropOrder(object sender, DragEventArgs e)
    {
        if (e.Data.GetData("ample-tracker-orders") is not int[] { Length: 2 } moved) return;
        int at = OrderAt(e.OriginalSource), to = at < 0 ? orders.Items.Count - moved[1] : at > moved[0] ? Math.Max(moved[0], at - moved[1] + 1) : at;
        e.Handled = true;
        if (to != moved[0] && Allowed()) _ = MoveAsync(moved[0], moved[1], Math.Clamp(to, 0, Math.Max(0, orders.Items.Count - moved[1])));
    }
}
