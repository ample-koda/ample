using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// A cell whose child never makes its window wider: it asks for no width, takes the width it is given, and the child (a text with
/// <c>TextTrimming</c>) ends in an ellipsis when there is too little room.
/// </summary>
public sealed class ShrinkCell : Decorator
{
    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return default;
        Child.Measure(new Size(double.PositiveInfinity, constraint.Height));
        return new Size(0, Child.DesiredSize.Height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        // no second Measure here: another desired width would invalidate this cell again, and layout would never end
        Child?.Arrange(new Rect(0, 0, arrangeSize.Width, arrangeSize.Height));
        return arrangeSize;
    }
}
