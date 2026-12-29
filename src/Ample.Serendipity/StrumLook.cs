using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>How the strum editor looks: metal and light in AMPLE Metal, flat in the other themes.</summary>
internal static class StrumLook
{
    private static readonly Brush FlatLoud = EffectPlot.Paint(0x5F, 0xB3, 0xFF), FlatSoft = EffectPlot.Paint(0x09, 0x47, 0x71);
    private static readonly Brush FlatRest = EffectPlot.Paint(0x2D, 0x2D, 0x30), FlatBeat = EffectPlot.Paint(0x3A, 0x3A, 0x40);
    private static readonly Brush FlatInk = EffectPlot.Paint(0xF1, 0xF1, 0xF1), FlatDark = EffectPlot.Paint(0x1E, 0x1E, 0x1E), FlatDim = EffectPlot.Paint(0x9D, 0x9D, 0x9D);
    private static readonly Pen FlatNow = StaticFrozen.Of(new Pen(EffectPlot.Paint(0x4E, 0xC9, 0xB0), 2)), FlatFocus = StaticFrozen.Of(new Pen(FlatInk, 1));
    private static readonly Pen MetalNow = StudioMaterials.Line(StudioMaterials.Cyan, 2), MetalFocus = StudioMaterials.Line(StudioMaterials.LightInk, 1);

    /// <summary>The well of a beat outside AMPLE Metal.</summary>
    internal static readonly Brush WellBack = EffectPlot.Paint(0x25, 0x25, 0x26);

    /// <summary>The field of the chosen section outside AMPLE Metal.</summary>
    internal static readonly Brush ChosenBack = FlatSoft;

    /// <summary>The outline of a part outside AMPLE Metal.</summary>
    internal static readonly Pen Rim = StaticFrozen.Of(new Pen(EffectPlot.Paint(0x3F, 0x3F, 0x46), 1));

    /// <summary>Gets the ink of a text on the plate.</summary>
    internal static Brush Ink => StudioMaterials.On ? StudioMaterials.LightInkBrush : FlatInk;

    /// <summary>Gets the ink of a quiet text.</summary>
    internal static Brush Dim => StudioMaterials.On ? StudioMaterials.DimInkBrush : FlatDim;

    /// <summary>Gets the ring of the step that sounds.</summary>
    internal static Pen Now => StudioMaterials.On ? MetalNow : FlatNow;

    /// <summary>Gets the ring of the key that has the keyboard.</summary>
    internal static Pen Focus => StudioMaterials.On ? MetalFocus : FlatFocus;

    /// <summary>The line of a string that rings on.</summary>
    /// <param name="colour">The colour of the block.</param>
    internal static Brush Ring(Color? colour) => StudioMaterials.On ? StudioMaterials.Solid(StudioMaterials.Mix(Of(colour), StudioMaterials.DarkInk, 0.25)) : FlatLoud;

    /// <summary>The colour of a block without a group.</summary>
    /// <param name="colour">Its own colour, or null.</param>
    internal static Color Of(Color? colour) => colour ?? StudioMaterials.Pink;

    /// <summary>Draws a key and gives the ink that reads on it.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="r">The place.</param>
    /// <param name="colour">The colour of the block.</param>
    /// <param name="lit">Whether a stroke is on it.</param>
    /// <param name="soft">Whether that stroke is soft.</param>
    /// <param name="beat">Whether the key stands in an odd beat.</param>
    internal static Brush Key(DrawingContext dc, Rect r, Color? colour, bool lit, bool soft, bool beat)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Step(dc, r, lit ? StudioMaterials.StepLight(Of(colour), soft ? 4 : 9) : null, beat);
            return lit ? StudioMaterials.DarkInkBrush : StudioMaterials.LightInkBrush;
        }

        dc.DrawRoundedRectangle(!lit ? beat ? FlatBeat : FlatRest : soft ? FlatSoft : FlatLoud, Rim, r, 3, 3);
        return lit && !soft ? FlatDark : FlatInk;
    }

    /// <summary>Draws the sign of a stroke: an arrow down or up, a cross for a mute, a line for a string that rings on.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="stroke">The letter.</param>
    /// <param name="centre">The centre.</param>
    /// <param name="size">The height of the sign.</param>
    /// <param name="ink">The ink.</param>
    internal static void Stroke(DrawingContext dc, char stroke, Point centre, double size, Brush ink)
    {
        Pen pen = new(ink, Math.Max(1.4, size * 0.12)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        double half = size / 2, wing = size * 0.32;
        Point At(double x, double y) => new(centre.X + x, centre.Y + y);
        switch (stroke)
        {
            case 'D' or 'd' or 'U' or 'u':
                double tip = stroke is 'D' or 'd' ? half : -half, back = stroke is 'D' or 'd' ? -wing : wing;
                dc.DrawLine(pen, At(0, -tip), At(0, tip));
                dc.DrawLine(pen, At(-wing, tip + back), At(0, tip));
                dc.DrawLine(pen, At(wing, tip + back), At(0, tip));
                break;
            case 'x':
                double arm = size * 0.33;
                dc.DrawLine(pen, At(-arm, -arm), At(arm, arm));
                dc.DrawLine(pen, At(arm, -arm), At(-arm, arm));
                break;
            default:
                dc.DrawLine(pen, At(-half * 0.8, 0), At(half * 0.8, 0));
                break;
        }
    }
}

/// <summary>The sign of a stroke on a key of the editor, in the ink of that key.</summary>
internal sealed class StrokeSign : FrameworkElement
{
    private readonly char stroke;

    /// <summary>Initializes a new instance of the <see cref="StrokeSign"/> class.</summary>
    /// <param name="stroke">The letter.</param>
    public StrokeSign(char stroke)
    {
        this.stroke = stroke;
        (Width, Height) = (12, 16);
        Margin = new Thickness(0, 0, 6, 0);
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext) =>
        StrumLook.Stroke(drawingContext, stroke, new Point(Width / 2, Height / 2), stroke is 'd' or 'u' ? 9 : 13, TextElement.GetForeground(this) ?? StrumLook.Ink);
}

/// <summary>The metal plate the strokes, the sections and the steps lie on, with a screw in each corner; a quiet field in the other themes.</summary>
internal sealed class StrumPlate : Decorator
{
    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        Rect r = new(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1));
        if (r.Width < 24 || r.Height < 24) return;
        if (!StudioMaterials.On)
        {
            drawingContext.DrawRoundedRectangle(StrumLook.WellBack, StrumLook.Rim, r, 3, 3);
            return;
        }

        StudioMaterials.Plate(drawingContext, r, StudioMaterials.StripFace(null));
        foreach (Point corner in (Point[])[new(r.Left + 9, r.Top + 9), new(r.Right - 9, r.Top + 9), new(r.Left + 9, r.Bottom - 9), new(r.Right - 9, r.Bottom - 9)])
        {
            StudioMaterials.Screw(drawingContext, corner);
        }
    }
}

/// <summary>The dark glass behind a text of the editor.</summary>
internal sealed class StrumGlass : Decorator
{
    /// <summary>Initializes a new instance of the <see cref="StrumGlass"/> class.</summary>
    /// <param name="line">The text.</param>
    public StrumGlass(TextBlock line)
    {
        ArgumentNullException.ThrowIfNull(line);
        (line.FontFamily, line.FontSize, line.VerticalAlignment, line.TextTrimming) = (new FontFamily("Consolas"), 13, VerticalAlignment.Center, TextTrimming.CharacterEllipsis);
        (line.FontWeight, line.Foreground) = StudioMaterials.On ? (FontWeights.SemiBold, StudioMaterials.CyanBrush) : (FontWeights.Normal, StrumLook.Ink);
        line.Margin = new Thickness(10, 0, 10, 0);
        Child = line;
        Height = 28;
        SnapsToDevicePixels = true;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        Rect r = new(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1));
        if (StudioMaterials.On) StudioMaterials.Display(drawingContext, r);
        else drawingContext.DrawRoundedRectangle(StrumLook.WellBack, StrumLook.Rim, r, 3, 3);
    }
}
