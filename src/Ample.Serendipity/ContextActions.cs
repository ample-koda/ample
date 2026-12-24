using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>The shared context menu of the cards: a long press (500 ms, a thin bar fills at the bottom) or a right click opens the same menu. Nothing depends on hover.</summary>
public static class ContextActions
{
    /// <summary>Wraps an element so that a long press or a right click opens a menu.</summary>
    /// <param name="target">The element.</param>
    /// <param name="items">The menu items (id, text) when the menu opens.</param>
    /// <param name="run">Called with the id of the chosen item.</param>
    /// <param name="more">Adds lines of its own at the end of the menu (MIDI Learn), or null.</param>
    /// <returns>The wrapper to put in the layout in place of the element.</returns>
    public static FrameworkElement Attach(
        FrameworkElement target, Func<IReadOnlyList<(string Id, string Text)>> items, Action<string> run, Action<ContextMenu>? more = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        Grid host = new();
        System.Windows.Shapes.Rectangle fill = new() { Height = 3, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Width = 0, IsHitTestVisible = false };
        fill.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
        host.Children.Add(target);
        host.Children.Add(fill);
        LongPressTracker press = new();
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        void Open()
        {
            ContextMenu menu = new() { PlacementTarget = host, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach ((string id, string text) in items())
            {
                MenuItem item = new() { Header = id == "help" ? new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 } : text, MinHeight = 40, IsEnabled = id != "help" };
                item.Click += (_, _) => run(id);
                menu.Items.Add(item);
            }

            more?.Invoke(menu);
            menu.IsOpen = true;
        }

        void Stop()
        {
            press.Cancel();
            timer.Stop();
            fill.Width = 0;
        }

        timer.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalMilliseconds;
            fill.Width = host.ActualWidth * press.Progress(now);
            if (!press.Due(now)) return;
            Stop();
            Open();
        };
        host.PreviewMouseLeftButtonDown += (_, e) =>
        {
            Point p = e.GetPosition(host);
            press.Start(p.X, p.Y, clock.Elapsed.TotalMilliseconds);
            timer.Start();
        };
        host.PreviewMouseMove += (_, e) =>
        {
            Point p = e.GetPosition(host);
            if (!press.Move(p.X, p.Y)) Stop();
        };
        host.PreviewMouseLeftButtonUp += (_, _) => Stop();
        host.MouseLeave += (_, _) => Stop();
        host.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (more is not null && System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift)) return;   // the control learns at once
            // a knob has the menu of every control (ControlMenu): that one opens there, this one beside it
            for (DependencyObject? at = e.OriginalSource as DependencyObject; at is not null && at != host; at = at is Visual ? VisualTreeHelper.GetParent(at) : null)
            {
                if (at is KnobControl { ContextMenu: not null }) return;
            }

            e.Handled = true;
            Open();
        };
        return host;
    }
}
