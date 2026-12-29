using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The panels left of the open files have their tabs in one strip on the left edge, read from top to bottom, as Visual Studio can show them: five names fit there whole, where a
/// row under a narrow pane cuts them off. It follows the place of a pane, not its panels: a pane that is dragged to the left gets the strip, one that leaves it gets its row back.
/// </summary>
internal static class SideTabs
{
    /// <summary>Follows the layout of a docking manager, now and after every panel that comes, goes or moves.</summary>
    /// <param name="dock">The docking manager.</param>
    public static void Follow(DockingManager dock)
    {
        ArgumentNullException.ThrowIfNull(dock);
        ResourceDictionary look = new() { Source = new Uri("/Ample.Serendipity;component/SideTabs.xaml", UriKind.Relative) };
        LayoutRoot? followed = null;
        bool asked = false;

        void Ask(object? sender, EventArgs e)
        {
            if (asked) return;
            asked = true;   // a layout that loads adds many panels: they are one pass
            dock.Dispatcher.BeginInvoke(() =>
            {
                asked = false;
                dock.UpdateLayout();   // the panes of a layout that was just loaded are not drawn before this, and nothing asks again
                Apply(dock, look);
            }, DispatcherPriority.Loaded);
        }

        void Changed(object? sender, LayoutElementEventArgs e) => Ask(sender, e);

        void Root(object? sender, EventArgs e)
        {
            if (followed is not null)
            {
                followed.ElementAdded -= Changed;
                followed.ElementRemoved -= Changed;
            }

            followed = dock.Layout;
            followed.ElementAdded += Changed;
            followed.ElementRemoved += Changed;
            Ask(sender, e);
        }

        dock.LayoutChanged += Root;
        dock.Loaded += (sender, e) => Ask(sender, e);
        Root(dock, EventArgs.Empty);
    }

    /// <summary>Tells whether a pane is docked left of the open files.</summary>
    /// <param name="pane">The pane.</param>
    /// <returns>True in the main window, left of the documents; false below or above them, on their right, or in a window of its own.</returns>
    public static bool IsLeft(ILayoutElement pane)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ILayoutElement below = pane;
        for (ILayoutContainer? around = pane.Parent; around is not null; below = around, around = around.Parent)
        {
            List<ILayoutElement> parts = [.. around.Children];
            int files = parts.FindIndex(HoldsFiles);
            if (files >= 0) return around is ILayoutOrientableGroup { Orientation: Orientation.Horizontal } && parts.IndexOf(below) < files;
        }

        return false;
    }

    private static bool HoldsFiles(ILayoutElement part) => part is LayoutDocumentPane || (part is ILayoutContainer inside && inside.Descendents().OfType<LayoutDocumentPane>().Any());

    private static void Apply(DockingManager dock, ResourceDictionary look)
    {
        if (StudioMaterials.On) DressEdges(dock);
        foreach (LayoutAnchorablePaneControl pane in Panes(dock))
        {
            if (pane.Model is not { } model) continue;
            if (StudioMaterials.On)
            {
                // AMPLE Metal has the names of the panels under them, at the left and at the right as in the middle
                if (!ReferenceEquals(pane.ItemContainerStyle, look["UnderTab"]))
                {
                    pane.ItemContainerStyle = (Style)look["UnderTab"];
                    pane.Template = (ControlTemplate)look["UnderTabsPane"];
                    pane.ApplyTemplate();   // the strip gets its metal below
                }
                if (Inside<AnchorablePaneTabPanel>(pane) is { } names) names.Background = StudioMaterials.TabStrip;
                continue;
            }

            bool left = IsLeft(model);
            if (left == (pane.TabStripPlacement == Dock.Left)) continue;
            if (left)
            {
                pane.TabStripPlacement = Dock.Left;
                pane.ItemContainerStyle = (Style)look["SideTab"];
                pane.Template = (ControlTemplate)look["SideTabsPane"];
            }
            else
            {
                // back to what the docking theme says
                pane.ClearValue(Control.TemplateProperty);
                pane.ClearValue(ItemsControl.ItemContainerStyleProperty);
                pane.ClearValue(TabControl.TabStripPlacementProperty);
            }
        }
    }

    // the strips of the hidden panels along the edges; a strip without a panel has no size
    private static void DressEdges(DockingManager dock)
    {
        foreach (LayoutAnchorSideControl? side in new[] { dock.LeftSidePanel, dock.RightSidePanel, dock.TopSidePanel, dock.BottomSidePanel })
        {
            if (side is null || Inside<StackPanel>(side) is not { } names) continue;
            // the plate is made for a low strip: a tall one would show it again and again
            names.Background = side == dock.TopSidePanel || side == dock.BottomSidePanel ? StudioMaterials.TabStrip : StudioMaterials.QuietBack;
        }
    }

    private static T? Inside<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? Inside<T>(child)) is { } found) return found;
        }

        return null;
    }

    // the panes under the docking manager; what is inside a pane (a big board) is not walked
    private static IEnumerable<LayoutAnchorablePaneControl> Panes(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is LayoutAnchorablePaneControl pane) yield return pane;
            else if (child is not LayoutDocumentPaneControl)
            {
                foreach (LayoutAnchorablePaneControl inner in Panes(child)) yield return inner;
            }
        }
    }
}

/// <summary>
/// The strip of <see cref="SideTabs"/>: every tab under the one before it, as long as its name. When the pane is too low for all of them the rest starts a second column, so a
/// name is never cut off. It is the tab panel of the docking library, which turns a tab that is dragged out into a window of its own.
/// </summary>
internal sealed class SideTabPanel : AnchorablePaneTabPanel
{
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement tab in InternalChildren) tab.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Rect all = default;
        foreach ((UIElement _, Rect place) in Places(availableSize.Height)) all.Union(place);
        return all.Size;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach ((UIElement tab, Rect place) in Places(finalSize.Height)) tab.Arrange(place);
        return finalSize;
    }

    private IEnumerable<(UIElement Tab, Rect Place)> Places(double height)
    {
        UIElement[] tabs = [.. InternalChildren.OfType<UIElement>().Where(t => t.Visibility != Visibility.Collapsed)];
        double width = tabs.Length == 0 ? 0 : tabs.Max(t => t.DesiredSize.Width);
        double left = 0;
        double top = 0;
        foreach (UIElement tab in tabs)
        {
            double length = tab.DesiredSize.Height;
            if (top > 0 && top + length > height + 0.5) (left, top) = (left + width, 0);
            yield return (tab, new Rect(left, top, width, length));
            top += length;
        }
    }
}

/// <summary>
/// The names under a pane of AMPLE Metal, next to each other. What does not fit in the width goes to a next row, so a name is never cut off; only one that is wider than the
/// whole pane is. It is the tab panel of the docking library, which turns a tab that is dragged out into a window of its own.
/// </summary>
internal sealed class UnderTabPanel : AnchorablePaneTabPanel
{
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement tab in InternalChildren) tab.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        Rect all = default;
        foreach ((UIElement _, Rect place) in Places(availableSize.Width)) all.Union(place);
        return all.Size;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach ((UIElement tab, Rect place) in Places(finalSize.Width)) tab.Arrange(place);
        return finalSize;
    }

    private IEnumerable<(UIElement Tab, Rect Place)> Places(double width)
    {
        double left = 0;
        double top = 0;
        double row = 0;
        foreach (UIElement tab in InternalChildren.OfType<UIElement>().Where(t => t.Visibility != Visibility.Collapsed))
        {
            Size size = tab.DesiredSize;
            if (left > 0 && left + size.Width > width + 0.5) (left, top, row) = (0, top + row, 0);
            yield return (tab, new Rect(left, top, size.Width, size.Height));
            left += size.Width;
            row = Math.Max(row, size.Height);
        }
    }
}
