using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The row of the transport bar (owner, 2026-12-08: fold, never overflow). The zones sit side by side at their own widths, the left ones from the left and
/// the ones marked <see cref="DockRightProperty"/> from the right. When they do not fit, zones go into the » menu one by one by their
/// <see cref="FoldOrderProperty"/> (1 first: the hint panel, then the view buttons, the toggles, the audio meter and the master; owner, 2026-12-24); a zone with order 0 (the
/// transport, the position display, the master) never folds. The » button (<see cref="IsOverflowProperty"/>) shows only while something is folded that
/// has lines in its menu (<see cref="NoMenuProperty"/>). A folded
/// zone is laid out outside the row, which clips it, so nothing is cut or drawn past the edge. When the zones that never fold do not fit either (a narrow
/// window at 150 %), the parts marked <see cref="CompactProperty"/> (the names on Play, Stop, Rec and the modes, the level meter of the master) are hidden
/// until the row is wide again.
/// </summary>
public sealed class BarFold : Panel
{
    /// <summary>When a zone folds: 0 never, 1 first, higher later.</summary>
    public static readonly DependencyProperty FoldOrderProperty =
        DependencyProperty.RegisterAttached("FoldOrder", typeof(int), typeof(BarFold), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Whether a zone sits at the right end.</summary>
    public static readonly DependencyProperty DockRightProperty =
        DependencyProperty.RegisterAttached("DockRight", typeof(bool), typeof(BarFold), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    /// <summary>Whether a zone has nothing for the » menu (the hint panel): when only such zones are folded there is no » button.</summary>
    public static readonly DependencyProperty NoMenuProperty =
        DependencyProperty.RegisterAttached("NoMenu", typeof(bool), typeof(BarFold), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Whether a child is the » button.</summary>
    public static readonly DependencyProperty IsOverflowProperty =
        DependencyProperty.RegisterAttached("IsOverflow", typeof(bool), typeof(BarFold), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    /// <summary>Whether a part (a name next to an icon) is hidden when the row is too narrow even with every zone folded.</summary>
    public static readonly DependencyProperty CompactProperty =
        DependencyProperty.RegisterAttached("Compact", typeof(bool), typeof(BarFold), new FrameworkPropertyMetadata(false));

    /// <summary>The most width of a zone that grows with the room; 0 for one that keeps its own. Its least is its MinWidth, and that is what counts when zones fold.</summary>
    public static readonly DependencyProperty MostWidthProperty =
        DependencyProperty.RegisterAttached("MostWidth", typeof(double), typeof(BarFold), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    private readonly List<UIElement> folded = [];
    private readonly Dictionary<UIElement, Visibility> squeezed = [];
    private readonly Dictionary<UIElement, double> grown = [];   // the width of the zones that grow with the room
    private double wideNeed, lastUsed;

    /// <summary>Initializes a new instance of the <see cref="BarFold"/> class.</summary>
    public BarFold() => ClipToBounds = true;

    /// <summary>Raised after the zones that are folded changed.</summary>
    public event Action? FoldChanged;

    /// <summary>Gets or sets the room between two zones.</summary>
    public double Gap { get; set; } = 8;

    // the room between the zones: half of it while the names are hidden for room (the last step before the row would run past its edge)
    private double GapNow => squeezed.Count > 0 ? Gap / 2 : Gap;

    /// <summary>Gets whether the names marked <see cref="CompactProperty"/> are hidden now.</summary>
    public bool IsCompact => squeezed.Count > 0;

    /// <summary>Gets the zones that are in the » menu now, in the order they folded.</summary>
    public IReadOnlyList<UIElement> Folded => folded;

    /// <summary>Gets when a zone folds.</summary>
    /// <param name="element">The zone.</param>
    /// <returns>0 never, 1 first.</returns>
    public static int GetFoldOrder(DependencyObject element) => (int)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(FoldOrderProperty);

    /// <summary>Sets when a zone folds.</summary>
    /// <param name="element">The zone.</param>
    /// <param name="value">0 never, 1 first.</param>
    public static void SetFoldOrder(DependencyObject element, int value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(FoldOrderProperty, value);

    /// <summary>Gets whether a zone sits at the right end.</summary>
    /// <param name="element">The zone.</param>
    /// <returns>True at the right.</returns>
    public static bool GetDockRight(DependencyObject element) => (bool)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(DockRightProperty);

    /// <summary>Sets whether a zone sits at the right end.</summary>
    /// <param name="element">The zone.</param>
    /// <param name="value">True at the right.</param>
    public static void SetDockRight(DependencyObject element, bool value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(DockRightProperty, value);

    /// <summary>Gets whether a part is hidden when the row is too narrow.</summary>
    /// <param name="element">The part.</param>
    /// <returns>True when it may be hidden.</returns>
    public static bool GetCompact(DependencyObject element) => (bool)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(CompactProperty);

    /// <summary>Sets whether a part is hidden when the row is too narrow.</summary>
    /// <param name="element">The part.</param>
    /// <param name="value">True when it may be hidden.</param>
    public static void SetCompact(DependencyObject element, bool value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(CompactProperty, value);

    /// <summary>Gets a value indicating whether the » button shows.</summary>
    public bool HasMenu => folded.Any(z => !GetNoMenu(z));

    /// <summary>Gets whether a zone has nothing for the » menu.</summary>
    /// <param name="element">The zone.</param>
    /// <returns>True when it has not.</returns>
    public static bool GetNoMenu(DependencyObject element) => (bool)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(NoMenuProperty);

    /// <summary>Sets whether a zone has nothing for the » menu.</summary>
    /// <param name="element">The zone.</param>
    /// <param name="value">True when it has not.</param>
    public static void SetNoMenu(DependencyObject element, bool value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(NoMenuProperty, value);

    /// <summary>Gets whether a child is the » button.</summary>
    /// <param name="element">The child.</param>
    /// <returns>True for the » button.</returns>
    public static bool GetIsOverflow(DependencyObject element) => (bool)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(IsOverflowProperty);

    /// <summary>Sets whether a child is the » button.</summary>
    /// <param name="element">The child.</param>
    /// <param name="value">True for the » button.</param>
    public static void SetIsOverflow(DependencyObject element, bool value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(IsOverflowProperty, value);

    /// <summary>Gets the most width of a zone that grows with the room.</summary>
    /// <param name="element">The zone.</param>
    /// <returns>The width; 0 when it does not grow.</returns>
    public static double GetMostWidth(DependencyObject element) => (double)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(MostWidthProperty);

    /// <summary>Sets the most width of a zone that grows with the room.</summary>
    /// <param name="element">The zone.</param>
    /// <param name="value">The width; 0 when it does not grow.</param>
    public static void SetMostWidth(DependencyObject element, double value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(MostWidthProperty, value);

    /// <summary>How wide a zone that grows is: its least and half of the room that is left, so the row keeps air, up to its most.</summary>
    /// <param name="least">Its least width.</param>
    /// <param name="most">Its most width.</param>
    /// <param name="left">The room that the row has left.</param>
    /// <returns>The width.</returns>
    public static double Grown(double least, double most, double left) =>
        double.IsFinite(left) ? Math.Floor(Math.Min(Math.Max(least, most), least + (Math.Max(0, left) / 2))) : least;

    private static double LeastOf(UIElement zone) => GetMostWidth(zone) > 0 && zone is FrameworkElement f ? f.MinWidth : 0;

    /// <summary>
    /// Which zones fold for a width: zones fold by their order (1 first, ties from the right) until the rest and the » button fit; zones of order 0 never fold.
    /// </summary>
    /// <param name="widths">The width of each zone.</param>
    /// <param name="orders">The fold order of each zone.</param>
    /// <param name="overflowWidth">The width of the » button.</param>
    /// <param name="gap">The room between two zones.</param>
    /// <param name="room">The width of the row.</param>
    /// <param name="noMenu">Which zones need no » button when they fold, or null for none.</param>
    /// <returns>The indexes of the zones that fold, in the order they fold.</returns>
    public static IReadOnlyList<int> Choose(IReadOnlyList<double> widths, IReadOnlyList<int> orders, double overflowWidth, double gap, double room,
        IReadOnlyList<bool>? noMenu = null)
    {
        ArgumentNullException.ThrowIfNull(widths);
        ArgumentNullException.ThrowIfNull(orders);
        List<int> fold = [];
        int[] candidates = [.. Enumerable.Range(0, widths.Count).Where(i => orders[i] > 0).OrderBy(i => orders[i]).ThenByDescending(i => i)];
        foreach (int next in candidates.Prepend(-1))
        {
            if (next >= 0) fold.Add(next);
            double used = Used(widths, fold, gap) + (fold.Any(i => noMenu?[i] != true) ? overflowWidth + gap : 0);
            if (used <= room + 0.5) break;
        }

        return fold;
    }

    /// <summary>The width the shown zones take with the room between them.</summary>
    /// <param name="widths">The width of each zone.</param>
    /// <param name="fold">The zones that are folded.</param>
    /// <param name="gap">The room between two zones.</param>
    /// <returns>The width.</returns>
    public static double Used(IReadOnlyList<double> widths, IReadOnlyList<int> fold, double gap)
    {
        ArgumentNullException.ThrowIfNull(widths);
        ArgumentNullException.ThrowIfNull(fold);
        double sum = 0;
        int shown = 0;
        for (int i = 0; i < widths.Count; i++)
        {
            if (fold.Contains(i) || widths[i] <= 0) continue;
            sum += widths[i];
            shown++;
        }

        return sum + (Math.Max(0, shown - 1) * gap);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        // when even every zone folded is too wide, the names go (and the row is measured again); they come back only once the row is as wide as they
        // needed, so a hidden name does not come and go on every pass
        if (squeezed.Count > 0 && availableSize.Width + 0.5 >= wideNeed) Unsqueeze();
        Size size = MeasureRow(availableSize, out bool fits);
        if (fits || squeezed.Count > 0 || double.IsInfinity(availableSize.Width)) return size;
        wideNeed = lastUsed;
        foreach (UIElement part in CompactParts())
        {
            squeezed[part] = part.Visibility;
            part.Visibility = Visibility.Collapsed;
            Dirty(part);
        }

        Squeeze(squeezed.Count > 0);
        return squeezed.Count == 0 ? size : MeasureRow(availableSize, out _);
    }

    /// <summary>Shows or hides a part marked <see cref="CompactProperty"/>; while the names are hidden for room, the choice is kept for when they come back.</summary>
    /// <param name="part">The part.</param>
    /// <param name="shown">Whether it is shown.</param>
    public void SetShown(UIElement part, bool shown)
    {
        ArgumentNullException.ThrowIfNull(part);
        Visibility wanted = shown ? Visibility.Visible : Visibility.Collapsed;
        if (squeezed.ContainsKey(part)) squeezed[part] = wanted;
        else part.Visibility = wanted;
        InvalidateMeasure();
    }

    private void Unsqueeze()
    {
        foreach ((UIElement part, Visibility was) in squeezed)
        {
            part.Visibility = was;
            Dirty(part);
        }

        squeezed.Clear();
        Squeeze(false);
    }

    private void Squeeze(bool on)
    {
        foreach (IBarCompact zone in InternalChildren.OfType<IBarCompact>()) zone.Compact = on;
    }

    // a zone measured again with the same room keeps its old size unless every element between the part and the row is marked to be measured again
    private void Dirty(UIElement part)
    {
        for (DependencyObject? at = part; at is not null && !ReferenceEquals(at, this); at = System.Windows.Media.VisualTreeHelper.GetParent(at))
        {
            if (at is UIElement element) element.InvalidateMeasure();
        }
    }

    private IEnumerable<UIElement> CompactParts()
    {
        Stack<DependencyObject> open = new(InternalChildren.Cast<DependencyObject>());
        while (open.Count > 0)
        {
            DependencyObject node = open.Pop();
            if (node is UIElement part && GetCompact(part) && part.Visibility != Visibility.Collapsed) yield return part;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++) open.Push(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
        }
    }

    private Size MeasureRow(Size availableSize, out bool fits)
    {
        Size free = new(double.PositiveInfinity, availableSize.Height);
        List<UIElement> zones = [];
        UIElement? more = null;
        double height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(LeastOf(child) is > 0 and double least ? new Size(least, availableSize.Height) : free);
            height = Math.Max(height, child.DesiredSize.Height);
            if (GetIsOverflow(child)) more = child;
            else zones.Add(child);
        }

        double[] widths = [.. zones.Select(z => z.Visibility == Visibility.Collapsed ? 0 : z.DesiredSize.Width)];
        int[] orders = [.. zones.Select(GetFoldOrder)];
        bool[] noMenu = [.. zones.Select(GetNoMenu)];
        IReadOnlyList<int> fold = Choose(widths, orders, more?.DesiredSize.Width ?? 0, GapNow, availableSize.Width, noMenu);
        List<UIElement> now = [.. fold.Select(i => zones[i])];
        if (!now.SequenceEqual(folded))
        {
            folded.Clear();
            folded.AddRange(now);
            Dispatcher.BeginInvoke(() => FoldChanged?.Invoke());
        }

        double used = Used(widths, fold, GapNow) + (fold.Any(i => !noMenu[i]) ? (more?.DesiredSize.Width ?? 0) + GapNow : 0);
        fits = used <= availableSize.Width + 0.5;
        lastUsed = used;
        grown.Clear();
        double left = availableSize.Width - used;
        foreach (UIElement zone in zones.Where(z => LeastOf(z) > 0 && z.Visibility != Visibility.Collapsed && !folded.Contains(z)))
        {
            double wide = Grown(LeastOf(zone), GetMostWidth(zone), left);
            left -= wide - LeastOf(zone);
            zone.Measure(new Size(wide, availableSize.Height));
            grown[zone] = wide;
        }

        return new Size(double.IsInfinity(availableSize.Width) ? used : Math.Min(used, availableSize.Width), height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = 0, right = finalSize.Width;
        UIElement? more = InternalChildren.Cast<UIElement>().FirstOrDefault(GetIsOverflow);
        if (more is not null)
        {
            // the » button sits at the right end of the row while something is folded (the mock: after the views)
            if (HasMenu)
            {
                right -= more.DesiredSize.Width;
                more.Arrange(new Rect(right, 0, more.DesiredSize.Width, finalSize.Height));
                right -= GapNow;
            }
            else
            {
                more.Arrange(new Rect(-100_000, 0, 0, finalSize.Height));
            }
        }

        foreach (UIElement child in InternalChildren)
        {
            if (ReferenceEquals(child, more)) continue;

            double w = child.Visibility == Visibility.Collapsed ? 0 : grown.TryGetValue(child, out double wide) ? wide : child.DesiredSize.Width;
            if (folded.Contains(child) || w <= 0)
            {
                child.Arrange(new Rect(-100_000, 0, w, finalSize.Height));   // outside the row: clipped, never drawn
                continue;
            }

            if (GetDockRight(child))
            {
                right -= w;
                child.Arrange(new Rect(right, 0, w, finalSize.Height));
                right -= GapNow;
            }
            else
            {
                child.Arrange(new Rect(left, 0, w, finalSize.Height));
                left += w + GapNow;
            }
        }

        return finalSize;
    }

    /// <summary>The right edge of the last zone that is drawn, measured from the row's left (for the check that nothing runs past the row).</summary>
    /// <returns>The edge; 0 when nothing is drawn.</returns>
    public double DrawnRight()
    {
        double edge = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed || folded.Contains(child)) continue;
            if (GetIsOverflow(child) && !HasMenu) continue;
            Point at = child.TranslatePoint(new Point(child.RenderSize.Width, 0), this);
            edge = Math.Max(edge, at.X);
        }

        return edge;
    }
}
