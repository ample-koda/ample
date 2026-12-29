using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A thing Koda was pointed at: what it is, and where it is drawn (so the line of Koda ends on exactly this thing).</summary>
/// <param name="Item">What it is.</param>
/// <param name="Owner">The element it is drawn in.</param>
/// <param name="Bounds">Where it is in <paramref name="Owner"/> now, or null while it is out of sight.</param>
public sealed record KodaPick(KodaItem Item, UIElement Owner, Func<Rect?> Bounds)
{
    /// <summary>Gets what the view does when the person points Koda at this thing (it selects it), or null.</summary>
    public Action? Choose { get; init; }

    /// <summary>Gets what the thing is at this moment, when that changes while Koda looks at it (a level, the value of a control), or null.</summary>
    public Func<KodaItem?>? Now { get; init; }

    /// <summary>Gets the thing as it is now: what a question says. Another thing in the same place is never taken for it.</summary>
    public KodaItem Current => Now?.Invoke() is { } now && now.Key == Item.Key ? now : Item;

    /// <summary>Gets whether the thing itself is still there (the block is in the song, the text is as it was); null: until the person lets go of it.</summary>
    public Func<bool>? Alive { get; init; }

    /// <summary>
    /// Gets whether Koda still looks at a real thing. The thing counts, not the element that drew it: a row that a panel made again, or a view that is not in
    /// front, hides the line (<see cref="In"/>) but the thing stays in the question until it is let go of.
    /// </summary>
    public bool Lives => Alive?.Invoke() ?? true;

    /// <summary>Where the thing is in another element of the same window, or null while it is out of sight or in another window.</summary>
    /// <param name="layer">The element whose coordinates are wanted.</param>
    public Rect? In(Visual layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        try
        {
            return Owner.IsVisible && Bounds() is { } box && !ScrolledAway(box) ? Owner.TransformToVisual(layer).TransformBounds(box) : null;
        }
        catch (InvalidOperationException)
        {
            return null;   // not in the same window (a document that was dragged out)
        }
    }

    // a row or a step that is scrolled out of its list is out of sight, although it still has a place in the window
    private bool ScrolledAway(Rect box)
    {
        for (DependencyObject? o = VisualTreeHelper.GetParent(Owner); o is not null; o = VisualTreeHelper.GetParent(o))
        {
            if (o is ScrollContentPresenter page && !Owner.TransformToAncestor(page).TransformBounds(box).IntersectsWith(new Rect(page.RenderSize))) return true;
        }

        return false;
    }
}

/// <summary>A view that draws its things itself (the board, the arrangement, the piano roll, the mixer) tells Koda what is at a point of it.</summary>
public interface IKodaTarget
{
    /// <summary>The thing at a point of this view, or null when Koda can say nothing about that place.</summary>
    /// <param name="at">The point, in the coordinates of the view.</param>
    KodaPick? KodaAt(Point at);
}

/// <summary>
/// What Koda can be pointed at, for every view at once. From the point under the pointer it goes up the tree of the window: the first element that says what it
/// is (an <see cref="IKodaTarget"/>, or an element with <see cref="ItemProperty"/>) is taken. When no element on the way says so, the nearest one with a name
/// for a screen reader, or with a tip, is taken as a part of its panel: every named control of the Studio can be asked about without a line of code for it.
/// </summary>
public static class KodaTargets
{
    /// <summary>What an element is for Koda: a function that gives the thing now (a row of a list, a field of a panel), or null when there is nothing.</summary>
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.RegisterAttached("Item", typeof(Func<KodaItem?>), typeof(KodaTargets), new PropertyMetadata(null));

    /// <summary>The name of a panel or a window for Koda ("the mixer"): the parts in it are said to be in it.</summary>
    public static readonly DependencyProperty AreaProperty = DependencyProperty.RegisterAttached("Area", typeof(string), typeof(KodaTargets), new PropertyMetadata(null));

    /// <summary>Says what an element is for Koda.</summary>
    /// <param name="element">The element.</param>
    /// <param name="item">What it is now.</param>
    public static void SetItem(DependencyObject element, Func<KodaItem?>? item)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ItemProperty, item);
    }

    /// <summary>Gets what an element is for Koda.</summary>
    /// <param name="element">The element.</param>
    public static Func<KodaItem?>? GetItem(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (Func<KodaItem?>?)element.GetValue(ItemProperty);
    }

    /// <summary>Names a panel for Koda.</summary>
    /// <param name="element">The panel.</param>
    /// <param name="area">Its name in a sentence ("the mixer").</param>
    public static void SetArea(DependencyObject element, string? area)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(AreaProperty, area);
    }

    /// <summary>Gets the name of a panel for Koda.</summary>
    /// <param name="element">The panel.</param>
    public static string? GetArea(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(AreaProperty);
    }

    /// <summary>The thing at a point of a window (or of any element), or null when nothing there has a name.</summary>
    /// <param name="root">The element the point is in.</param>
    /// <param name="at">The point.</param>
    /// <param name="skip">An element whose own parts are never taken (Koda itself), or null.</param>
    public static KodaPick? At(UIElement root, Point at, DependencyObject? skip = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        DependencyObject? hit = null;
        VisualTreeHelper.HitTest(
            root,
            o => o is UIElement { Visibility: not Visibility.Visible } || ReferenceEquals(o, skip) ? HitTestFilterBehavior.ContinueSkipSelfAndChildren
                : o is UIElement { IsHitTestVisible: false } ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
            r =>
            {
                hit = r.VisualHit;
                return HitTestResultBehavior.Stop;
            },
            new PointHitTestParameters(at));
        return hit is null ? null : From(hit, root, at);
    }

    /// <summary>The thing an element is, or is a part of: the element itself first, then the elements around it.</summary>
    /// <param name="start">The element under the pointer.</param>
    /// <param name="root">The element <paramref name="at"/> is measured in.</param>
    /// <param name="at">The point, for a view that draws its things itself.</param>
    public static KodaPick? From(DependencyObject start, UIElement root, Point at)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(root);
        FrameworkElement? named = null;
        for (DependencyObject? o = start; o is not null; o = Parent(o))
        {
            if (o is IKodaTarget view && o is UIElement drawn && PointIn(root, drawn, at) is { } inside && view.KodaAt(inside) is { } pick) return pick;
            if (o is UIElement element && GetItem(o) is { } say && say() is { } item) return new KodaPick(item, element, () => new Rect(element.RenderSize)) { Now = say };
            if (o is FrameworkElement control && LearnSpot.Of(o) is { Target: { Block.Length: > 0, Name.Length: > 0 } } spot)
            {
                // a knob, a slider or a switch of a block, wherever it stands: the field it writes, with the value it shows
                KodaItem Turned() => KodaItems.Field(spot.Target.Block, string.Empty, spot.Target.Name, spot.Text ?? string.Empty);
                return new KodaPick(Turned(), control, () => new Rect(control.RenderSize)) { Now = Turned };
            }

            if (named is null && o is FrameworkElement f && NameOf(f).Length > 0) named = f;
        }

        if (named is null) return null;
        FrameworkElement part = named;
        return new KodaPick(PartOf(part), part, () => new Rect(part.RenderSize)) { Now = () => PartOf(part) };
    }

    /// <summary>A named control as a thing for Koda: its name, its tip, its value and the panel it is in.</summary>
    /// <param name="element">The control.</param>
    public static KodaItem PartOf(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        string name = NameOf(element);
        string tip = TipOf(element);
        string help = AutomationProperties.GetHelpText(element);
        string value = element switch
        {
            System.Windows.Controls.Primitives.ToggleButton { IsChecked: { } on } => on ? "on" : "off",
            System.Windows.Controls.Primitives.RangeBase range => range.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            ComboBox { SelectedItem: { } chosen } => TextOf(chosen),
            TextBox box when KodaItems.MayTellValue(name) && KodaItems.MayTellValue(tip) => box.Text,   // never a secret
            _ => string.Empty,
        };
        string hint = tip.Length > 0 && tip != name ? tip : help != name ? help : string.Empty;
        if (!element.IsEnabled) hint = (hint.TrimEnd('.') + ". It cannot be used now.").TrimStart('.', ' ');
        return KodaItems.Part(AreaOf(element), name, hint, value, id: AutomationProperties.GetAutomationId(element));
    }

    /// <summary>The panel or window an element is in, as a sentence part ("the Mixer panel", "the main window").</summary>
    /// <param name="element">The element.</param>
    public static string AreaOf(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        for (DependencyObject? o = element; o is not null; o = Parent(o))
        {
            if (GetArea(o) is { Length: > 0 } area) return area;
            if (o is AvalonDock.Controls.LayoutAnchorableControl { Model.Title: { Length: > 0 } pane }) return $"the {pane} panel";
            if (o is Menu or ContextMenu) return "the menu";
            if (o is ToolBar or ToolBarTray) return "the toolbar";
            if (o is Window { Title: { Length: > 0 } title } w) return ReferenceEquals(w, Application.Current?.MainWindow) ? "the main window" : $"the window {title}";
        }

        return "the Studio";
    }

    private static Point? PointIn(UIElement root, UIElement target, Point at)
    {
        try
        {
            return ReferenceEquals(root, target) ? at : root.TransformToDescendant(target)?.Transform(at);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static DependencyObject? Parent(DependencyObject o) =>
        (o is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(o) : null) ?? LogicalTreeHelper.GetParent(o);

    private static string TextOf(object? content) => content switch
    {
        null => string.Empty,
        string s => s,
        TextBlock t => t.Text,
        ContentControl { Content: { } inner } => TextOf(inner),
        FrameworkElement => string.Empty,
        _ => content.ToString() ?? string.Empty,
    };

    private static string TipOf(FrameworkElement element) => element.ToolTip switch
    {
        string s => s,
        ToolTip { Content: string s } => s,
        _ => string.Empty,
    };

    // what a person would call the control: its name for a screen reader, the text on it, or else its tip
    private static string NameOf(FrameworkElement element)
    {
        if (AutomationProperties.GetName(element) is { Length: > 0 } name) return name;
        string text = element switch
        {
            System.Windows.Controls.Primitives.ButtonBase b => TextOf(b.Content),
            MenuItem m => TextOf(m.Header).Replace("_", string.Empty, StringComparison.Ordinal),
            HeaderedContentControl h => TextOf(h.Header),
            _ => string.Empty,
        };
        return text.Trim().Length > 0 ? text.Trim() : TipOf(element).Trim();
    }
}
