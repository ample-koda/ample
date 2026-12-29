using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// A view that draws its own rows with a vertical scroll bar at its right side. The bar stands beside the rows only, not beside the ruler. Its room is always kept, so the width of the view
/// does not change when the rows start or stop to fit. A view with bars (<see cref="IBarScroll"/>) also gets a horizontal bar under it, only while the song does not fit.
/// </summary>
internal sealed class RowScrollBar : DockPanel
{
    /// <summary>The width of the bar, as in the style of every scroll bar.</summary>
    public const double BarWidth = 12;

    private readonly IRowScroll view;
    private bool following;

    private RowScrollBar(FrameworkElement element, IRowScroll view)
    {
        this.view = view;
        LastChildFill = true;
        SetResourceReference(BackgroundProperty, "Panel");
        Bar = new ScrollBar { Orientation = Orientation.Vertical, Width = BarWidth };
        AutomationProperties.SetName(Bar, "Vertical scroll bar");
        if (view is IBarScroll bars)
        {
            Across = new ScrollBar { Orientation = Orientation.Horizontal, Height = BarWidth, Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(Across, "Horizontal scroll bar");
            SetDock(Across, Dock.Bottom);
            Children.Add(Across);
            Across.ValueChanged += (_, e) => { if (!following) bars.ScrollBarsTo(e.NewValue); };
            bars.BarsMoved += () => FollowBars(Across, bars);
            FollowBars(Across, bars);
        }

        SetDock(Bar, Dock.Right);
        Children.Add(Bar);
        Children.Add(element);
        Bar.ValueChanged += (_, e) => { if (!following) view.ScrollRows(e.NewValue); };
        Bar.MouseWheel += Wheel;
        view.RowsMoved += Follow;
        Follow();
    }

    /// <summary>Gets the bar.</summary>
    internal ScrollBar Bar { get; }

    /// <summary>Gets the horizontal bar, or null for a view that has no bars to scroll.</summary>
    internal ScrollBar? Across { get; }

    /// <summary>Puts a scroll bar beside a view.</summary>
    /// <typeparam name="TView">The kind of view.</typeparam>
    /// <param name="view">The view; it must have no parent yet.</param>
    /// <returns>The view with its bar.</returns>
    public static RowScrollBar Beside<TView>(TView view)
        where TView : FrameworkElement, IRowScroll => new(view, view);

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        RowScroll rows = view.Rows;
        view.ScrollRows(rows.At - (e.Delta / 120.0 * rows.Step));
        e.Handled = true;
    }

    private void FollowBars(ScrollBar across, IBarScroll from)
    {
        BarScroll bars = from.Bars;
        following = true;
        try
        {
            across.Maximum = bars.Most;
            across.ViewportSize = bars.Shown;
            across.SmallChange = 1;
            across.LargeChange = Math.Max(1, bars.Shown - 1);
            across.Value = bars.At;
        }
        finally
        {
            following = false;
        }

        across.Margin = new Thickness(from.BarsLeft, 0, BarWidth, 0);   // under the bars only, not under the names
        across.Visibility = bars.Most > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Follow()
    {
        RowScroll rows = view.Rows;
        following = true;   // the bar limits its value to its range: that is no scroll of the person
        try
        {
            Bar.Maximum = rows.Most;
            Bar.ViewportSize = rows.Shown;
            Bar.SmallChange = rows.Step;
            Bar.LargeChange = Math.Max(rows.Step, rows.Shown - rows.Step);
            Bar.Value = rows.At;
        }
        finally
        {
            following = false;
        }

        Bar.Margin = new Thickness(0, rows.Above, 0, rows.Below);
        Bar.Visibility = rows.Most > 0 ? Visibility.Visible : Visibility.Hidden;
    }
}
