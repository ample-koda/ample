using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The row of the main menu in the title bar (owner, 2026-12-08: option 1). The menus sit on one line; when they do not fit, they fold from the right
/// into the » menu at the end of the row (the item marked <see cref="BarFold.IsOverflowProperty"/>), and the first item (the AMPLE badge) never folds.
/// Nothing wraps to a second line. Which menus fold depends on the width only, so a width gives one layout and the row does not flicker.
/// </summary>
public sealed class MenuFold : Panel
{
    private readonly List<UIElement> folded = [];

    /// <summary>Initializes a new instance of the <see cref="MenuFold"/> class.</summary>
    public MenuFold() => ClipToBounds = true;

    /// <summary>Gets the menus that are in the » menu now, from left to right.</summary>
    public IReadOnlyList<UIElement> Folded => folded;

    /// <summary>How many menus fold: the fewest, taken from the right, so the rest and the » item fit.</summary>
    /// <param name="widths">The width of each menu, from left to right (the first never folds).</param>
    /// <param name="moreWidth">The width of the » item.</param>
    /// <param name="room">The width of the row.</param>
    /// <returns>The number of menus that fold, from the right.</returns>
    public static int Count(IReadOnlyList<double> widths, double moreWidth, double room)
    {
        ArgumentNullException.ThrowIfNull(widths);
        double all = widths.Sum();
        if (all <= room + 0.5) return 0;
        int fold = 0;
        while (fold < widths.Count - 1)
        {
            fold++;
            all -= widths[widths.Count - fold];
            if (all + moreWidth <= room + 0.5) break;
        }

        return fold;
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        Size free = new(double.PositiveInfinity, availableSize.Height);
        List<UIElement> menus = [];
        UIElement? more = null;
        double height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(free);
            height = Math.Max(height, child.DesiredSize.Height);
            if (BarFold.GetIsOverflow(child)) more = child;
            else if (child.Visibility != Visibility.Collapsed) menus.Add(child);
        }

        double[] widths = [.. menus.Select(m => m.DesiredSize.Width)];
        double moreWidth = more?.DesiredSize.Width ?? 0;
        int count = double.IsInfinity(availableSize.Width) ? 0 : Count(widths, moreWidth, availableSize.Width);
        folded.Clear();
        folded.AddRange(menus.Skip(menus.Count - count));
        double used = widths.Take(menus.Count - count).Sum() + (count > 0 ? moreWidth : 0);
        return new Size(double.IsInfinity(availableSize.Width) ? used : Math.Min(used, availableSize.Width), height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = 0;
        UIElement? more = null;
        foreach (UIElement child in InternalChildren)
        {
            if (BarFold.GetIsOverflow(child))
            {
                more = child;
                continue;
            }

            if (child.Visibility == Visibility.Collapsed || folded.Contains(child))
            {
                child.Arrange(new Rect(-100_000, 0, child.DesiredSize.Width, finalSize.Height));   // outside the row: clipped, never drawn
                continue;
            }

            child.Arrange(new Rect(left, 0, child.DesiredSize.Width, finalSize.Height));
            left += child.DesiredSize.Width;
        }

        more?.Arrange(folded.Count > 0 ? new Rect(left, 0, more.DesiredSize.Width, finalSize.Height) : new Rect(-100_000, 0, 0, finalSize.Height));
        return finalSize;
    }
}

/// <summary>
/// The » menu of the title bar: a submenu per folded menu with the same items, which do what the items themselves do (the same Click handlers on the
/// same item, the same command). Nothing is copied but the text: a click goes to the original item.
/// </summary>
public static class MenuMirror
{
    /// <summary>Fills the » item with the folded menus.</summary>
    /// <param name="more">The » item.</param>
    /// <param name="folded">The folded menus, from left to right.</param>
    public static void Fill(MenuItem more, IEnumerable<UIElement> folded)
    {
        ArgumentNullException.ThrowIfNull(more);
        ArgumentNullException.ThrowIfNull(folded);
        more.Items.Clear();
        foreach (MenuItem menu in folded.OfType<MenuItem>())
        {
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, menu));   // a menu that fills or checks its items when it opens does so now
            more.Items.Add(Mirror(menu));
        }
    }

    /// <summary>A second menu bar with the same menus (a song window): the badge and the menus fold into » as in the first.</summary>
    /// <param name="menu">The main menu.</param>
    /// <returns>The bar.</returns>
    public static Menu Bar(Menu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        MenuFold? row = null;
        Menu bar = new() { Background = System.Windows.Media.Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Padding = menu.Padding, ItemsPanel = menu.ItemsPanel };
        System.Windows.Automation.AutomationProperties.SetName(bar, "Song window menus");
        foreach (MenuItem item in menu.Items.OfType<MenuItem>())
        {
            MenuItem copy = BarFold.GetIsOverflow(item) ? new() { Header = item.Header, ToolTip = item.ToolTip, Items = { new Separator() } } : Mirror(item);
            copy.Padding = item.Padding;
            System.Windows.Automation.AutomationProperties.SetName(copy, AutomationName(item));
            if (item.Header is Image badge) copy.Header = new Image { Source = badge.Source, Height = 22, Stretch = badge.Stretch };
            if (BarFold.GetIsOverflow(item))
            {
                BarFold.SetIsOverflow(copy, true);
                copy.SubmenuOpened += (_, e) =>
                {
                    row ??= System.Windows.Media.VisualTreeHelper.GetParent(copy) as MenuFold;
                    if (ReferenceEquals(e.OriginalSource, copy) && row is not null) Fill(copy, row.Folded);
                };
            }

            bar.Items.Add(copy);
        }

        return bar;
    }

    /// <summary>
    /// The access key of a folded menu (Alt+H while Help is in ») opens » with that menu open inside it, so the key works at every width. The key goes to
    /// the » item instead of the folded item, which lies outside the row and would open its menu at the edge of the screen.
    /// </summary>
    /// <param name="menu">The main menu.</param>
    /// <param name="more">The » item.</param>
    /// <param name="folded">The menus folded now.</param>
    public static void RouteAccessKeys(Menu menu, MenuItem more, Func<IReadOnlyList<UIElement>> folded)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(more);
        ArgumentNullException.ThrowIfNull(folded);
        MenuItem? wanted = null;
        foreach (MenuItem item in menu.Items.OfType<MenuItem>().Where(i => !ReferenceEquals(i, more)))
        {
            // handledEventsToo: the item's own class handler marks the key handled before an instance handler runs
            item.AddHandler(System.Windows.Input.AccessKeyManager.AccessKeyPressedEvent, new System.Windows.Input.AccessKeyPressedEventHandler((_, e) =>
            {
                if (!folded().Contains(item)) return;
                wanted = item;
                e.Target = more;
            }), true);
        }

        // after the » menu filled (its own SubmenuOpened handler runs first): open the copy of the menu the key named
        more.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, more) || wanted is not { } item) return;
            wanted = null;
            if (OpenedCopy(more, folded(), item) is { } copy)
            {
                more.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
                {
                    copy.IsSubmenuOpen = true;
                    copy.Focus();
                });
            }
        };
    }

    /// <summary>The item of the » menu that stands for a folded menu (the » menu holds one per folded menu, in their order).</summary>
    /// <param name="more">The » item, filled.</param>
    /// <param name="folded">The menus folded now.</param>
    /// <param name="item">The folded menu.</param>
    /// <returns>Its item in »; null when it is not folded.</returns>
    public static MenuItem? OpenedCopy(MenuItem more, IReadOnlyList<UIElement> folded, MenuItem item)
    {
        ArgumentNullException.ThrowIfNull(more);
        ArgumentNullException.ThrowIfNull(folded);
        int at = folded.OfType<MenuItem>().ToList().IndexOf(item);
        return at >= 0 && at < more.Items.Count ? more.Items[at] as MenuItem : null;
    }

    /// <summary>A copy of a menu item that does what the item does.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The copy, with copies of its items.</returns>
    public static MenuItem Mirror(MenuItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        MenuItem copy = new()
        {
            Header = item.Header is string text ? text : AutomationName(item),
            InputGestureText = item.InputGestureText,
            IsCheckable = item.IsCheckable,
            IsChecked = item.IsChecked,
            IsEnabled = CanPress(item),
            Visibility = item.Visibility,   // an item that is hidden in its menu is hidden here too
            ToolTip = item.ToolTip,
        };
        Hint.SetText(copy, Hint.GetText(item));
        if (item.Items.Count > 0)
        {
            copy.SubmenuOpened += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, copy)) return;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, item));
                copy.Items.Clear();
                foreach (object child in item.Items) copy.Items.Add(child is MenuItem sub ? Mirror(sub) : new Separator());
            };
            foreach (object child in item.Items) copy.Items.Add(child is MenuItem sub ? Mirror(sub) : new Separator());
        }
        else
        {
            copy.Click += (_, _) => Press(item);
        }

        return copy;
    }

    /// <summary>Does what a click on a menu item does: a checkable item flips, its Click handlers run, then its command.</summary>
    /// <param name="item">The item.</param>
    public static void Press(MenuItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Visibility != Visibility.Visible || !CanPress(item)) return;
        if (item.IsCheckable) item.IsChecked = !item.IsChecked;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        if (item.Command is not { } command || !CanRun(item)) return;
        if (command is System.Windows.Input.RoutedCommand routed) routed.Execute(item.CommandParameter, Target(item));
        else command.Execute(item.CommandParameter);
    }

    // an item with a command asks the command (its IsEnabled may lag while its menu is closed), unless the Studio switched the item off itself (an older state is shown)
    private static bool CanPress(MenuItem item) => item.Command is null ? item.IsEnabled : item.ReadLocalValue(UIElement.IsEnabledProperty) is not false && CanRun(item);

    // whether the command of an item can run now, asked where a click on the item would ask it
    private static bool CanRun(MenuItem item) => item.Command switch
    {
        null => item.IsEnabled,
        System.Windows.Input.RoutedCommand routed => routed.CanExecute(item.CommandParameter, Target(item)),
        { } command => command.CanExecute(item.CommandParameter),
    };

    // a routed command goes where a click on the item sends it: the focused element of the window (the menu keeps no focus), else the window
    private static IInputElement Target(MenuItem item)
    {
        Window? window = WindowOf(item);
        return item.CommandTarget ?? (window is null ? null : System.Windows.Input.FocusManager.GetFocusedElement(window)) ?? (IInputElement?)window ?? item;
    }

    private static Window? WindowOf(DependencyObject item)
    {
        for (DependencyObject? at = item; at is not null; at = LogicalTreeHelper.GetParent(at) ?? (at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : null))
        {
            if (at is Window window) return window;
        }

        return null;
    }

    private static string AutomationName(MenuItem item) =>
        System.Windows.Automation.AutomationProperties.GetName(item) is { Length: > 0 } name ? name : item.Header?.ToString() ?? string.Empty;
}
