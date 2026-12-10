using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>Clips an element to its own box with rounded corners (the CSS overflow: hidden of a rounded box), so nothing inside is drawn past the corners.</summary>
public static class RoundClip
{
    /// <summary>The radius of the corners; 0 or less clips nothing.</summary>
    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.RegisterAttached("Radius", typeof(double), typeof(RoundClip), new FrameworkPropertyMetadata(0.0, Changed));

    /// <summary>Gets the radius.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The radius.</returns>
    public static double GetRadius(DependencyObject element) => (double)(element ?? throw new ArgumentNullException(nameof(element))).GetValue(RadiusProperty);

    /// <summary>Sets the radius.</summary>
    /// <param name="element">The element.</param>
    /// <param name="value">The radius.</param>
    public static void SetRadius(DependencyObject element, double value) => (element ?? throw new ArgumentNullException(nameof(element))).SetValue(RadiusProperty, value);

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.SizeChanged -= Resized;
        if ((double)e.NewValue <= 0)
        {
            element.ClearValue(UIElement.ClipProperty);
            return;
        }

        element.SizeChanged += Resized;
        Clip(element);
    }

    private static void Resized(object sender, SizeChangedEventArgs e) => Clip((FrameworkElement)sender);

    private static void Clip(FrameworkElement element)
    {
        double r = GetRadius(element);
        RectangleGeometry clip = new(new Rect(element.RenderSize), r, r);
        clip.Freeze();
        element.Clip = clip;
    }
}
