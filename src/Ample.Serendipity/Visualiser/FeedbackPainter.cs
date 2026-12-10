namespace Ample.Serendipity;

/// <summary>Chooses the size of the canvas from the time that a frame takes: when the step is slow the canvas gets smaller (down to a floor),
/// when there is time to spare it grows back to its start.</summary>
public sealed class FeedbackQuality
{
    /// <summary>The smallest long side of the canvas.</summary>
    public const int FloorLongSide = 480;

    private readonly int start;
    private double average;
    private int frames;

    /// <summary>Initializes a new instance of the <see cref="FeedbackQuality"/> class.</summary>
    /// <param name="start">The long side to start with and to grow back to.</param>
    /// <param name="budgetMs">The milliseconds that the step and the display together may take.</param>
    public FeedbackQuality(int start = 960, double budgetMs = 12)
    {
        this.start = Math.Max(FloorLongSide, start);
        LongSide = this.start;
        BudgetMs = budgetMs;
    }

    /// <summary>Gets the long side that the canvas should have now.</summary>
    public int LongSide { get; private set; }

    /// <summary>Gets the milliseconds that a frame of the feedback may take.</summary>
    public double BudgetMs { get; }

    /// <summary>Takes a measured frame time; every half second it decides to shrink, to grow or to stay.</summary>
    /// <param name="milliseconds">The time that the feedback took for this frame.</param>
    public void Observe(double milliseconds)
    {
        average = frames == 0 ? milliseconds : average + ((milliseconds - average) * 0.1);
        if (++frames % 30 != 0) return;
        if (average > BudgetMs * 1.15) LongSide = Math.Max(FloorLongSide, (int)(LongSide * 0.85) & ~7);
        else if (average < BudgetMs * 0.5 && LongSide < start) LongSide = Math.Min(start, ((int)(LongSide * 1.1) + 8) & ~7);
    }
}

/// <summary>
/// One frame of the feedback canvas, in the order that matters: warp the old canvas into the new one (with the decay), draw into the new canvas, all additive: the strokes of the
/// scene, the sparks, the hits on their way, the coloured borders around the edge, a grid of dashes that show the motion and a shape that is filled with the old canvas;
/// then make the display (overbright, echo, bloom), which is not written back.
/// </summary>
public static class FeedbackPainter
{
    /// <summary>How much of a stroke's own strength goes into the canvas: the canvas adds up (it is additive and it lasts), so each frame adds a part.</summary>
    public const float StrokeGain = 0.5f;

    /// <summary>Draws one frame.</summary>
    /// <param name="fb">The canvas.</param>
    /// <param name="marks">The strokes of the scene (or of the morph).</param>
    /// <param name="r">The recipe of the scene (or the mix of two).</param>
    /// <param name="e">The stage.</param>
    public static void Paint(FeedbackBuffer fb, Mark[] marks, in FeedbackRecipe r, VisualiserEngine e) => Paint(fb, marks, new SceneLook { Recipe = r }, e);

    /// <summary>Draws one frame from the look of a scene (the recipe, and the warp, composite and vertex function when the scene gives them).</summary>
    /// <param name="fb">The canvas.</param>
    /// <param name="marks">The draw list of the scene (or of the morph).</param>
    /// <param name="look">The look of the scene (or the mix of two).</param>
    /// <param name="e">The stage.</param>
    public static void Paint(FeedbackBuffer fb, Mark[] marks, in SceneLook look, VisualiserEngine e)
    {
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(e);
        FeedbackRecipe r = look.Recipe;
        FeedbackSignals sig = e.Signals;
        double time = e.Wall;
        WarpParams p = look.HasWarp ? look.Warp : FeedbackDrive.Compute(r, sig, e.Dt, time);
        fb.Vertex = look.Vertex;
        p.Decay = Math.Min(0.99f, FeedbackDrive.KeepBright(p.Decay, fb.AverageLuma()));
        fb.Step(p);
        int w = fb.Width, h = fb.Height;
        float unit = Math.Min(w, h) / 2f, cx = (w - 1) / 2f, cy = (h - 1) / 2f;
        float inject = Math.Clamp(r.Inject, 0f, 1f);
        float gain = inject * StrokeGain;
        foreach (Mark m in marks)
        {
            float alpha = m.Alpha * gain;
            if (alpha < 0.01f || m.Layer == DrawLayer.Overlay) continue;
            fb.Stamp(cx + (m.X0 * unit), cy + (m.Y0 * unit), cx + (m.X1 * unit), cy + (m.Y1 * unit), m.Width * unit * 0.5f, m.R, m.G, m.B, alpha, m.Blend == DrawBlend.Normal);
        }

        foreach (Spark s in e.Sparks)
        {
            if (s.Life <= 0) continue;
            float a = Math.Clamp(s.Life / Math.Max(0.01f, s.Span), 0, 1) * gain;
            Stamp(fb, StemPalette.Lighten(s.Colour, 0.5), cx + (s.X * unit), cy + (s.Y * unit), cx + (s.X * unit), cy + (s.Y * unit), s.Size * unit, a);
        }

        foreach (Incoming hit in e.Incoming)
        {
            if (!e.IncomingPlace(hit, out double hx, out double hy, out double tau)) continue;
            float a = (float)Math.Clamp(1.2 - tau, 0.15, 1.0) * gain;
            float px = cx + ((float)hx * unit), py = cy + ((float)hy * unit);
            Stamp(fb, StemPalette.Lighten(e.Stems[hit.Stem].Colour, 0.4), px, py, px, py, (0.008f + (0.012f * hit.Strength)) * unit, a);
        }

        if (r.Border > 0.01f && inject > 0.01f) Borders(fb, r.Border * inject, sig, time);
        if (r.Dashes > 0.01f && inject > 0.01f) Dashes(fb, r.Dashes * inject, p, time, w, h);
        if (r.Tile > 0.01f && inject > 0.01f)
        {
            float radius = unit * 0.3f * (1f + (0.5f * sig.BassAtt) + (0.4f * sig.Kick));
            fb.StampTextured(cx, cy, radius, r.TileSides, (float)(time * 0.4), r.TileZoom, r.TileTurn + (float)(time * 0.2), r.Tile * inject * 0.12f);
        }

        fb.Composite(look.HasComposite ? look.Composite : FeedbackDrive.Composite(r, sig));
    }

    private static void Stamp(FeedbackBuffer fb, uint rgb, float x0, float y0, float x1, float y1, float half, float alpha) =>
        fb.Stamp(x0, y0, x1, y1, half, ((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    // thin coloured borders at the edge and a little inside it: the warp pulls them inwards, so the whole picture fills with colour even when the music is quiet
    private static void Borders(FeedbackBuffer fb, float strength, in FeedbackSignals sig, double time)
    {
        int w = fb.Width, h = fb.Height;
        float half = Math.Max(1.4f, h * 0.0035f);
        float alpha = Math.Clamp(strength * 0.7f * (0.5f + (0.5f * sig.Energy) + (0.3f * sig.Kick)), 0f, 1f);
        uint outer = FeedbackColour.Spectrum((time * 0.045) + 0.05), inner = FeedbackColour.Spectrum((time * 0.045) + 0.55);
        Frame(fb, 1.5f, w, h, half, outer, alpha);
        Frame(fb, Math.Min(w, h) * 0.05f, w, h, half, inner, alpha * 0.8f);
    }

    private static void Frame(FeedbackBuffer fb, float inset, int w, int h, float half, uint rgb, float alpha)
    {
        float l = inset, t = inset, rr = w - 1 - inset, b = h - 1 - inset;
        Stamp(fb, rgb, l, t, rr, t, half, alpha);
        Stamp(fb, rgb, rr, t, rr, b, half, alpha);
        Stamp(fb, rgb, rr, b, l, b, half, alpha);
        Stamp(fb, rgb, l, b, l, t, half, alpha);
    }

    // a grid of short dashes that lie along the way the warp moves the picture
    private static void Dashes(FeedbackBuffer fb, float strength, in WarpParams p, double time, int w, int h)
    {
        float unit = Math.Min(w, h) / 2f, cx = (w - 1) / 2f, cy = (h - 1) / 2f;
        float aspect = w / (float)h;
        const int cols = 14, rows = 8;
        for (int j = 0; j < rows; j++)
        {
            for (int i = 0; i < cols; i++)
            {
                float nx = (((i + 0.5f) / cols) - 0.5f) * 2f * aspect, ny = (((j + 0.5f) / rows) - 0.5f) * 2f;
                (float sx, float sy) = FeedbackWarp.Source(nx, ny, p);
                float vx = (nx - sx) * 35f, vy = (ny - sy) * 35f;
                float len = MathF.Sqrt((vx * vx) + (vy * vy));
                if (len > 0.14f)
                {
                    vx *= 0.14f / len;
                    vy *= 0.14f / len;
                }

                uint c = FeedbackColour.Spectrum((i / (double)cols) + (j * 0.07) + (time * 0.1));
                Stamp(fb, c, cx + (nx * unit), cy + (ny * unit), cx + ((nx + vx) * unit), cy + ((ny + vy) * unit), Math.Max(1.1f, h * 0.0025f), strength * 0.55f);
            }
        }
    }
}
