using System.Windows;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity;

/// <summary>
/// The row of the tabs of the views of a song. In AMPLE Metal the tab with <see cref="FirstProperty"/> stands in front of the others, whatever its number is; the other themes keep the row of the
/// base class.
/// </summary>
public sealed class ViewTabPanel : TabPanel
{
    /// <summary>Whether a tab stands in front.</summary>
    public static readonly DependencyProperty FirstProperty =
        DependencyProperty.RegisterAttached("First", typeof(bool), typeof(ViewTabPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    /// <summary>Gets whether a tab stands in front.</summary>
    /// <param name="element">The tab.</param>
    /// <returns>True when it does.</returns>
    public static bool GetFirst(DependencyObject element) => (bool)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(FirstProperty);

    /// <summary>Sets whether a tab stands in front.</summary>
    /// <param name="element">The tab.</param>
    /// <param name="value">True when it does.</param>
    public static void SetFirst(DependencyObject element, bool value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(FirstProperty, value);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        if (!StudioMaterials.On) return base.MeasureOverride(constraint);
        double wide = 0, high = 0;
        foreach (UIElement tab in InternalChildren)
        {
            tab.Measure(new Size(double.PositiveInfinity, constraint.Height));
            wide += tab.DesiredSize.Width;
            high = Math.Max(high, tab.DesiredSize.Height);
        }

        return new Size(Math.Min(wide, constraint.Width), high);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        if (!StudioMaterials.On) return base.ArrangeOverride(arrangeSize);
        double x = 0;
        foreach (UIElement tab in InternalChildren.Cast<UIElement>().OrderBy(t => GetFirst(t) ? 0 : 1))
        {
            double wide = Math.Min(tab.DesiredSize.Width, Math.Max(0, arrangeSize.Width - x));   // a narrow song cuts the last tab, never the first
            tab.Arrange(new Rect(x, 0, wide, arrangeSize.Height));
            x += wide;
        }

        return arrangeSize;
    }
}
