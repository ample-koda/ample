using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// An icon of the transport bar (BarIcons.xaml): a geometry in a 24 x 24 box, drawn at the size of the element. With <see cref="Fill"/> it is filled
/// (Play, Stop, Rec); without, it is stroked 2 wide with round ends in the text colour it inherits, as the mock's <c>currentColor</c> (the toggles, the views).
/// </summary>
public sealed class BarGlyph : FrameworkElement
{
    /// <summary>The geometry, in a 24 x 24 box.</summary>
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(BarGlyph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The fill; null strokes the geometry in <see cref="Foreground"/>.</summary>
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(BarGlyph), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The colour of a stroked icon: the text colour of the button it is in.</summary>
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(
            typeof(BarGlyph),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Initializes a new instance of the <see cref="BarGlyph"/> class, 16 x 16.</summary>
    public BarGlyph()
    {
        Width = 16;
        Height = 16;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
    }

    /// <summary>Gets or sets the geometry.</summary>
    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Gets or sets the fill (null: stroked).</summary>
    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Gets or sets the colour of the stroke.</summary>
    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Data is not { } data) return;
        double scale = Math.Min(ActualWidth, ActualHeight) / 24;
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        if (Fill is { } fill) drawingContext.DrawGeometry(fill, null, data);
        else drawingContext.DrawGeometry(null, new Pen(Foreground, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, data);
        drawingContext.Pop();
    }
}
