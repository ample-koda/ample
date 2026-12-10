using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The recessed well of the transport bar parts: a gradient with a dark border, a shade along the top edge for depth and a faint light line at the bottom,
/// made of nested borders (no effects: they cost render time).
/// </summary>
internal static class Well
{
    /// <summary>Puts content in a well.</summary>
    /// <param name="content">The content.</param>
    /// <param name="back">The key of the background brush.</param>
    /// <param name="shade">The key of the top shade brush.</param>
    /// <param name="shadeHeight">The height of the shade in px.</param>
    /// <param name="radius">The corner radius.</param>
    /// <param name="padding">The padding around the content.</param>
    /// <returns>The well.</returns>
    public static Border Around(UIElement content, string back, string shade, double shadeHeight, double radius, Thickness padding)
    {
        Border top = new() { Height = shadeHeight, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, CornerRadius = new CornerRadius(radius, radius, 0, 0) };
        top.SetResourceReference(Border.BackgroundProperty, shade);
        Border inner = new() { BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(radius), Padding = padding, Child = content };
        inner.SetResourceReference(Border.BorderBrushProperty, "BarInnerLine");
        Border well = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), SnapsToDevicePixels = true, Child = new Grid { Children = { inner, top } } };
        well.SetResourceReference(Border.BackgroundProperty, back);
        well.SetResourceReference(Border.BorderBrushProperty, "BarWellBorder");
        return well;
    }
}
