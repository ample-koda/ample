using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>
/// A pad of the Perform screen (PF1): a button that draws itself: the name big, its icon or its image, its key, the badge of the truth (LIVE, TAKE, RENDER), and its state:
/// playing (filled, a glow, a ring that fills with the lap), queued (a dashed outline and the bars to go), render (a percent-less badge), cannot play (dimmed). It is a real
/// <see cref="Button"/> for UI Automation (Invoke, name, help text), only the drawing is its own. Drawn from a <see cref="PadView"/>; it changes nothing of the set.
/// </summary>
public sealed class PadButton : Button
{
    private static readonly Typeface Semibold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Plain = new("Segoe UI");
    private static readonly Typeface Symbols = new("Segoe UI Symbol");
    private PadView view = PadView.Idle;
    private uint color = 0xB14CFF;
    private string caption = string.Empty;
    private string sub = string.Empty;
    private string glyph = string.Empty;
    private ImageSource? image;
    private bool chosen;

    /// <summary>Initializes a new instance of the <see cref="PadButton"/> class.</summary>
    public PadButton()
    {
        MinWidth = 120;
        Height = 86;
        Margin = new Thickness(0, 0, 0, 10);
        Cursor = System.Windows.Input.Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        Template = new ControlTemplate(typeof(PadButton)) { VisualTree = new FrameworkElementFactory(typeof(Border)) };   // only the drawing below
        Background = Brushes.Transparent;
    }

    /// <summary>Gets the view the pad draws now.</summary>
    public PadView View => view;

    /// <summary>Sets what the pad shows.</summary>
    /// <param name="padCaption">The big name.</param>
    /// <param name="subText">The small line (its key and lap, or the reason it cannot play).</param>
    /// <param name="icon">The glyph of its icon, or empty.</param>
    /// <param name="thumbnail">A picture (a decoded thumbnail), or null.</param>
    /// <param name="rgb">The colour of the pad, 0xRRGGBB.</param>
    public void Look(string padCaption, string subText, string icon, ImageSource? thumbnail, uint rgb)
    {
        if (caption == padCaption && sub == subText && glyph == icon && ReferenceEquals(image, thumbnail) && color == rgb) return;
        caption = padCaption;
        sub = subText;
        glyph = icon;
        image = thumbnail;
        color = rgb;
        InvalidateVisual();
    }

    /// <summary>Shows the state of the pad (a redraw only when it changed enough to be seen).</summary>
    /// <param name="next">The state.</param>
    /// <param name="selected">Whether the pad is the one the inspector shows.</param>
    public void Show(PadView next, bool selected)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (next == view && selected == chosen) return;
        bool glowChange = next.Kind != view.Kind;
        view = next;
        chosen = selected;
        if (glowChange) Effect = next.Kind == PadKind.Playing ? PerformanceGlow.Of(color, 18, 0.75) : null;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;
        Color c = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        bool playing = view.Kind == PadKind.Playing, queued = view.Kind == PadKind.Queued, cannot = view.Kind == PadKind.Cannot;
        byte fill = playing ? (byte)120 : queued ? (byte)70 : (byte)44;
        Brush back = new SolidColorBrush(Color.FromArgb(cannot ? (byte)20 : fill, c.R, c.G, c.B));
        Pen edge = new(new SolidColorBrush(Color.FromArgb(playing ? (byte)255 : queued ? (byte)230 : (byte)110, c.R, c.G, c.B)), playing || chosen ? 2.2 : 1.3);
        if (queued) edge.DashStyle = DashStyles.Dash;
        if (chosen && !playing) edge = new Pen(PerformancePalette.Text, 1.8);
        Rect box = new(1, 1, w - 2, h - 2);
        dc.DrawRoundedRectangle(PerformancePalette.Panel, null, box, 12, 12);
        if (image is not null)
        {
            dc.PushClip(new RectangleGeometry(box, 12, 12));
            dc.DrawImage(image, new Rect(box.X, box.Y, box.Width, box.Height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 20, 11, 38)), null, box);
            dc.Pop();
        }

        dc.DrawRoundedRectangle(back, edge, box, 12, 12);
        double opacity = cannot ? 0.45 : 1;
        if (glyph.Length > 0 && image is null)
        {
            FormattedText icon = new(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, 16, new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), c.R, c.G, c.B)), 1.25);
            dc.DrawText(icon, new Point(12, 9));
        }

        FormattedText name = new(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Semibold, 17, PerformancePalette.Text, 1.25)
        {
            MaxTextWidth = Math.Max(20, w - 24),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        dc.DrawText(name, new Point(12, 34));
        FormattedText small = new(sub, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Plain, 11, PerformancePalette.Muted, 1.25)
        {
            MaxTextWidth = Math.Max(20, w - 60),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        dc.DrawText(small, new Point(12, 57));
        if (view.Badge.Length > 0 && !cannot) Badge(dc, view.Badge, w, c);
        if (playing)
        {
            Ring(dc, new Point(w - 25, h - 25), 11, view.Lap, c);
        }
        else if (queued)
        {
            FormattedText bars = new(view.BarsToGo.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Semibold, 24, new SolidColorBrush(c), 1.25);
            dc.DrawText(bars, new Point(w - 14 - bars.Width, h - 36));
        }
    }

    // the badge in the top right corner: LIVE in cyan, TAKE muted, RENDER in amber
    private static void Badge(DrawingContext dc, string text, double w, Color pad)
    {
        Brush ink = text == "LIVE" ? PerformancePalette.Cyan : text == "RENDER" ? PerformancePalette.Amber : PerformancePalette.Muted;
        FormattedText t = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Semibold, 9.5, ink, 1.25);
        double bw = t.Width + 12, x = w - bw - 10;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(60, pad.R, pad.G, pad.B)), new Pen(ink, 1), new Rect(x, 8, bw, 17), 3, 3);
        dc.DrawText(t, new Point(x + 6, 10));
    }

    // a ring that fills with the part of the lap that has played
    private static void Ring(DrawingContext dc, Point middle, double radius, double fraction, Color c)
    {
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)), 4), middle, radius, radius);
        if (fraction <= 0.002) return;
        double angle = Math.Min(fraction, 0.9999) * 2 * Math.PI;
        Point start = new(middle.X, middle.Y - radius);
        Point end = new(middle.X + (radius * Math.Sin(angle)), middle.Y - (radius * Math.Cos(angle)));
        StreamGeometry arc = new();
        using (StreamGeometryContext g = arc.Open())
        {
            g.BeginFigure(start, false, false);
            g.ArcTo(end, new Size(radius, radius), 0, angle > Math.PI, SweepDirection.Clockwise, true, false);
        }

        arc.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }
}
