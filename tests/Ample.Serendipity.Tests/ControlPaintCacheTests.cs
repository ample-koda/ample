using System.Windows.Media;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>The brushes and pens the controls ask for on every draw are made once and frozen.</summary>
public sealed class ControlPaintCacheTests
{
    [Fact]
    public void A_colour_gives_the_same_frozen_brush_every_time()
    {
        Color accent = Color.FromRgb(0x12, 0x34, 0x56);
        Assert.Same(ControlPaint.Solid(accent), ControlPaint.Solid(accent));
        Assert.Same(ControlPaint.Glow(accent), ControlPaint.Glow(accent));
        Assert.True(ControlPaint.Solid(accent).IsFrozen);
        Assert.True(ControlPaint.Glow(accent).IsFrozen);
        Assert.NotSame(ControlPaint.Solid(accent), ControlPaint.Solid(Color.FromRgb(1, 2, 3)));
    }

    [Fact]
    public void A_brush_and_width_give_the_same_frozen_pen_every_time()
    {
        Brush brush = ControlPaint.Solid(Color.FromRgb(0xAA, 0xBB, 0xCC));
        Assert.Same(ControlPaint.Line(brush, 2), ControlPaint.Line(brush, 2));
        Assert.True(ControlPaint.Line(brush, 2).IsFrozen);
        Assert.NotSame(ControlPaint.Line(brush, 2), ControlPaint.Line(brush, 3));
    }
}
