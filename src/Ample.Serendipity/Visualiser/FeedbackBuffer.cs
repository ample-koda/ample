using System.Runtime.InteropServices;

namespace Ample.Serendipity;

/// <summary>
/// The canvas of the feedback and the display made from it. Each frame, in this order: <see cref="Step"/> draws the old canvas into the new one through the warp mesh (with the
/// decay, a small constant taken off so the darks reach black, the darkening of the still centre and a fine noise); the strokes are added on top with <see cref="Stamp"/> (additive,
/// saturating) and <see cref="StampTextured"/> (a shape filled with the old canvas); then <see cref="Composite"/> makes the display from the canvas, with bloom from a blurred copy,
/// an echo and a brighter look. The display is not written back, so none of it feeds the next frame. The warp is worked out on a coarse grid and filled in with bilinear steps.
/// Every buffer is made once per size; a frame allocates nothing but the few small objects of the parallel loops.
/// </summary>
public sealed class FeedbackBuffer
{
    /// <summary>The cells of the warp grid across.</summary>
    public const int Cols = 48;

    /// <summary>The cells of the warp grid down.</summary>
    public const int Rows = 27;

    private const int Stripes = 16;

    private static readonly byte[] SquareRoot = MakeSquareRoot();

    private readonly Action<int> stepWork;
    private readonly Action<int> compositeWork;
    private readonly int[] matrix = new int[9];
    private byte[] front = [];
    private byte[] back = [];
    private byte[] display = [];
    private byte[] blurA = [];   // a quarter of the size
    private byte[] blurB = [];   // an eighth
    private byte[] blurTemp = [];
    private float[] nodes = [];   // per node: x and y of the red, green and blue lookups
    private float[] nodeKeep = [];

    /// <summary>Gets or sets the per-point motion of the warp grid (null for none); a scene may give one.</summary>
    public IWarpVertexFunction? Vertex { get; set; }
    // per node: the factor that darkens the still centre
    private int[] colCell = [];
    private float[] colFrac = [];
    private int width, height, quarterW, quarterH, eighthW, eighthH;
    private float unit, centreX, centreY;
    private bool chroma;
    private WarpParams warp;
    private CompositeParams comp;
    private int echoMix, bloomThreshold256, bloomGain256, overbright256;

    /// <summary>Initializes a new instance of the <see cref="FeedbackBuffer"/> class.</summary>
    public FeedbackBuffer()
    {
        stepWork = StepStripe;
        compositeWork = CompositeStripe;
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width => width;

    /// <summary>Gets the height in pixels.</summary>
    public int Height => height;

    /// <summary>Gets the canvas (BGRA, rows from the top).</summary>
    public byte[] Pixels => front;

    /// <summary>Gets the display made by <see cref="Composite"/> (BGRA, alpha 255).</summary>
    public byte[] Display => display;

    /// <summary>Gets the stride in bytes.</summary>
    public int Stride => width * 4;

    /// <summary>The size of the canvas for a window: at least a long side of <paramref name="minLongSide"/> or half the window, whichever is larger, and never more than the window.</summary>
    /// <param name="windowWidth">The width of the window in pixels.</param>
    /// <param name="windowHeight">The height of the window in pixels.</param>
    /// <param name="minLongSide">The long side that is wanted at least (the quality knob; the display tunes it).</param>
    /// <returns>The width and the height (multiples of 8, at least 64).</returns>
    public static (int Width, int Height) SizeFor(double windowWidth, double windowHeight, int minLongSide = 960)
    {
        double longWindow = Math.Max(1.0, Math.Max(windowWidth, windowHeight));
        double wanted = Math.Max(minLongSide, longWindow / 2);
        double scale = Math.Min(1.0, wanted / longWindow);
        int w = Math.Max(64, ((int)Math.Round(windowWidth * scale)) & ~7);
        int h = Math.Max(64, ((int)Math.Round(windowHeight * scale)) & ~7);
        return (w, h);
    }

    /// <summary>Makes the buffers for a size (nothing happens when the size is the same).</summary>
    /// <param name="w">The width.</param>
    /// <param name="h">The height.</param>
    /// <param name="keepPicture">Carries the old canvas over to the new size (scaled) instead of starting black.</param>
    public void Resize(int w, int h, bool keepPicture = false)
    {
        if (w == width && h == height) return;
        byte[] oldPicture = keepPicture ? front : [];
        int oldW = width, oldH = height;
        width = Math.Max(16, w);
        height = Math.Max(16, h);
        front = new byte[width * height * 4];
        back = new byte[width * height * 4];
        display = new byte[width * height * 4];
        quarterW = Math.Max(2, width / 4);
        quarterH = Math.Max(2, height / 4);
        eighthW = Math.Max(2, quarterW / 2);
        eighthH = Math.Max(2, quarterH / 2);
        blurA = new byte[quarterW * quarterH * 4];
        blurB = new byte[eighthW * eighthH * 4];
        blurTemp = new byte[quarterW * quarterH * 4];
        nodes = new float[(Cols + 1) * (Rows + 1) * 6];
        nodeKeep = new float[(Cols + 1) * (Rows + 1)];
        colCell = new int[width];
        colFrac = new float[width];
        unit = Math.Min(width, height) / 2f;
        centreX = (width - 1) / 2f;
        centreY = (height - 1) / 2f;
        for (int x = 0; x < width; x++)
        {
            float f = x * Cols / (float)(width - 1);
            int cell = Math.Min(Cols - 1, (int)f);
            colCell[x] = cell;
            colFrac[x] = f - cell;
        }

        if (oldPicture.Length > 0 && oldW > 1 && oldH > 1)
        {
            ReadOnlySpan<uint> from = MemoryMarshal.Cast<byte, uint>(oldPicture);
            Span<uint> into = MemoryMarshal.Cast<byte, uint>(front);
            for (int y = 0; y < height; y++)
            {
                float sy = y * (oldH - 1.001f) / (height - 1);
                for (int x = 0; x < width; x++) into[(y * width) + x] = Pixel(from, oldW, oldH, x * (oldW - 1.001f) / (width - 1), sy) | 0xFF000000u;
            }
        }
    }

    /// <summary>Makes the canvas and the display black.</summary>
    public void Clear()
    {
        Array.Clear(front);
        Array.Clear(back);
        for (int i = 3; i < display.Length; i += 4) display[i] = 255;
        Array.Clear(blurA);
        Array.Clear(blurB);
    }

    /// <summary>The average brightness of the canvas, 0..1 (read at a sample of the pixels).</summary>
    /// <returns>The brightness.</returns>
    public float AverageLuma() => Luma(front);

    /// <summary>The average brightness of the display, 0..1.</summary>
    /// <returns>The brightness.</returns>
    public float DisplayLuma() => Luma(display);

    /// <summary>The share of the display that is almost black (all three channels under 6), 0..1.</summary>
    /// <returns>The share.</returns>
    public float DisplayBlackShare()
    {
        if (display.Length == 0) return 1f;
        int black = 0, count = 0;
        for (int i = 0; i + 3 < display.Length; i += 4 * 13)
        {
            count++;
            if (display[i] < 6 && display[i + 1] < 6 && display[i + 2] < 6) black++;
        }

        return count == 0 ? 1f : black / (float)count;
    }

    /// <summary>Draws the old canvas into the new one through a warp, with the decay, the darkened centre and the noise.</summary>
    /// <param name="p">The warp.</param>
    public void Step(in WarpParams p)
    {
        if (front.Length == 0) return;
        warp = p;
        chroma = p.Chroma > 0.0005f;
        FillNodes();
        FeedbackColour.Matrix(p.Hue, p.Decay, matrix);
        Parallel.For(0, Stripes, stepWork);
        (front, back) = (back, front);   // front is the new canvas, back keeps the old one for the textured shapes
    }

    /// <summary>Makes the display from the canvas: the blurred copies, the echo, the overbright and the bloom. The canvas is not changed.</summary>
    /// <param name="p">The display pass.</param>
    public void Composite(in CompositeParams p)
    {
        if (front.Length == 0) return;
        comp = p;
        echoMix = (int)(Math.Clamp(p.EchoAlpha, 0f, 1f) * 256);
        overbright256 = (int)(Math.Clamp(p.Overbright, 0f, 4f) * 256);
        bloomThreshold256 = (int)(Math.Clamp(p.BloomThreshold, 0f, 1f) * 255);
        bloomGain256 = (int)(Math.Clamp(p.BloomGain, 0f, 8f) * 256);
        bool soft = echoMix > 0 || bloomGain256 > 0;
        if (soft)
        {
            Downsample(front, width, height, blurA, quarterW, quarterH);   // a quarter size: a cheap blur on its own
            Smooth(blurA, blurTemp, quarterW, quarterH);
            if (bloomGain256 > 0)
            {
                Downsample(blurA, quarterW, quarterH, blurB, eighthW, eighthH);   // the second blur is made from the first
                Smooth(blurB, blurTemp, eighthW, eighthH);
            }

            BuildSoft();
        }

        Parallel.For(0, Stripes, compositeWork);
    }

    /// <summary>Adds a round-capped line (a zero-length line is a disc) with a soft edge and a glow to the canvas, additive and saturating.</summary>
    /// <param name="x0">The start x in pixels.</param>
    /// <param name="y0">The start y.</param>
    /// <param name="x1">The end x.</param>
    /// <param name="y1">The end y.</param>
    /// <param name="half">Half the width in pixels.</param>
    /// <param name="r">The red, 0..1.</param>
    /// <param name="g">The green.</param>
    /// <param name="b">The blue.</param>
    /// <param name="alpha">The strength, 0..1.</param>
    /// <param name="normal">Lays the colour over what is there instead of adding light.</param>
    public void Stamp(float x0, float y0, float x1, float y1, float half, float r, float g, float b, float alpha, bool normal = false)
    {
        if (front.Length == 0 || alpha <= 0.004f) return;
        half = Math.Max(0.8f, half);
        float reach = (half * 3.6f) + 1.5f;
        int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - reach)), maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, x1) + reach));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - reach)), maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, y1) + reach));
        float dx = x1 - x0, dy = y1 - y0, len2 = (dx * dx) + (dy * dy);
        float glowReach = half * 3.6f;
        float slope = MathF.Abs(dy) < 1e-3f ? 0f : dx / dy;
        float hx = reach * MathF.Sqrt(1f + (slope * slope)) + 1f;
        float yLow = Math.Min(y0, y1), yHigh = Math.Max(y0, y1);
        for (int y = minY; y <= maxY; y++)
        {
            int row = y * width * 4;
            int xa = minX, xb = maxX;
            if (MathF.Abs(dy) >= reach)
            {
                // only the part of the row that the line can touch (a long diagonal line would otherwise cost its whole bounding box)
                float yc = Math.Clamp(y, yLow, yHigh);
                float xc = x0 + ((yc - y0) * slope);
                xa = Math.Max(minX, (int)Math.Floor(xc - hx));
                xb = Math.Min(maxX, (int)Math.Ceiling(xc + hx));
            }

            for (int x = xa; x <= xb; x++)
            {
                float t = len2 < 1e-6f ? 0f : Math.Clamp((((x - x0) * dx) + ((y - y0) * dy)) / len2, 0f, 1f);
                float ex = x - (x0 + (t * dx)), ey = y - (y0 + (t * dy));
                float d = MathF.Sqrt((ex * ex) + (ey * ey));
                float core = d <= half ? 1f : Math.Max(0f, 1f - (d - half));
                float glow = 0.24f * Math.Max(0f, 1f - (d / glowReach));
                float k = alpha * (core + glow) * 255f;
                if (k < 1f) continue;
                int at = row + (x * 4);
                if (normal)
                {
                    float over = Math.Min(1f, k / 255f);
                    front[at] = (byte)(front[at] + (((b * 255f) - front[at]) * over));
                    front[at + 1] = (byte)(front[at + 1] + (((g * 255f) - front[at + 1]) * over));
                    front[at + 2] = (byte)(front[at + 2] + (((r * 255f) - front[at + 2]) * over));
                    continue;
                }

                front[at] = Screen(front[at], (int)(b * k));
                front[at + 1] = Screen(front[at + 1], (int)(g * k));
                front[at + 2] = Screen(front[at + 2], (int)(r * k));
            }
        }
    }

    /// <summary>Adds a regular polygon that is filled with the old canvas, zoomed and turned about the centre of the picture
    /// (a recursion: the shape contains a smaller, turned copy of the picture).</summary>
    /// <param name="cx">The x of the middle of the shape in pixels.</param>
    /// <param name="cy">The y.</param>
    /// <param name="radius">The radius in pixels.</param>
    /// <param name="sides">The number of sides (3 or more).</param>
    /// <param name="turn">The turn of the shape in radians.</param>
    /// <param name="zoom">How many times larger the old picture is shown inside the shape (below 1 it is smaller).</param>
    /// <param name="picTurn">The turn of the old picture inside the shape in radians.</param>
    /// <param name="alpha">The strength, 0..1.</param>
    public void StampTextured(float cx, float cy, float radius, int sides, float turn, float zoom, float picTurn, float alpha)
    {
        if (front.Length == 0 || back.Length == 0 || alpha <= 0.01f || radius < 2f) return;
        sides = Math.Clamp(sides, 3, 12);
        int minX = Math.Max(0, (int)(cx - radius)), maxX = Math.Min(width - 2, (int)(cx + radius));
        int minY = Math.Max(0, (int)(cy - radius)), maxY = Math.Min(height - 2, (int)(cy + radius));
        float inner = radius * MathF.Cos(MathF.PI / sides);
        Span<float> nx = stackalloc float[12], ny = stackalloc float[12];
        for (int k = 0; k < sides; k++)
        {
            float a = turn + ((k + 0.5f) * 2f * MathF.PI / sides);
            nx[k] = MathF.Cos(a);
            ny[k] = MathF.Sin(a);
        }

        float c = MathF.Cos(picTurn), s = MathF.Sin(picTurn);
        float z = zoom < 0.05f ? 1f : zoom;
        int gain = (int)(Math.Clamp(alpha, 0f, 1f) * 256);
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                float px = x - cx, py = y - cy;
                float depth = float.MaxValue;   // how far inside the polygon: the smallest margin to any edge
                for (int k = 0; k < sides; k++)
                {
                    float margin = inner - ((px * nx[k]) + (py * ny[k]));
                    if (margin < depth) depth = margin;
                }

                if (depth <= 0f) continue;
                float edge = Math.Min(1f, depth / 3f);   // a soft edge
                // the old picture, seen from the centre of the picture, turned and zoomed
                float qx = (x - centreX) / z, qy = (y - centreY) / z;
                float sx = centreX + ((qx * c) - (qy * s)), sy = centreY + ((qx * s) + (qy * c));
                if (!(sx >= 0f && sy >= 0f && sx < width - 1 && sy < height - 1)) continue;
                Sample3(back, sx, sy, out int sb, out int sg, out int sr);
                int k256 = (int)(gain * edge);
                int at = ((y * width) + x) * 4;
                front[at] = Screen(front[at], (sb * k256) >> 8);
                front[at + 1] = Screen(front[at + 1], (sg * k256) >> 8);
                front[at + 2] = Screen(front[at + 2], (sr * k256) >> 8);
            }
        }
    }

    /// <summary>Adds light to a value so that it climbs towards white without ever clipping hard: the more is there, the less one more addition changes (a "screen" mix).</summary>
    /// <param name="old">The value that is there, 0..255.</param>
    /// <param name="add">The light that is added, 0 or more.</param>
    /// <returns>The new value.</returns>
    public static byte Screen(int old, int add)
    {
        int a = Math.Clamp(add, 0, 255);
        return (byte)(old + (((255 - old) * a) / 255));
    }

    private static byte[] MakeSquareRoot()
    {
        byte[] lut = new byte[256];
        for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Round(Math.Sqrt(i / 255.0) * 255);
        return lut;
    }

    private static float Luma(byte[] buffer)
    {
        if (buffer.Length == 0) return 0f;
        long sum = 0;
        int count = 0;
        for (int i = 0; i + 3 < buffer.Length; i += 4 * 37)
        {
            sum += buffer[i] + buffer[i + 1] + buffer[i + 2];
            count++;
        }

        return count == 0 ? 0f : sum / (3f * 255f * count);
    }

    // averages blocks of the source into the smaller picture (a box filter on the way down)
    private static void Downsample(byte[] src, int sw, int sh, byte[] dst, int dw, int dh)
    {
        Parallel.For(0, dh, y =>
        {
            int y0 = y * sh / dh, y1 = Math.Max(y0 + 1, (y + 1) * sh / dh);
            for (int x = 0; x < dw; x++)
            {
                int x0 = x * sw / dw, x1 = Math.Max(x0 + 1, (x + 1) * sw / dw);
                int b = 0, g = 0, r = 0, n = 0;
                for (int yy = y0; yy < y1; yy++)
                {
                    int at = ((yy * sw) + x0) * 4;
                    for (int xx = x0; xx < x1; xx++, at += 4)
                    {
                        b += src[at];
                        g += src[at + 1];
                        r += src[at + 2];
                        n++;
                    }
                }

                int o = ((y * dw) + x) * 4;
                dst[o] = (byte)(b / n);
                dst[o + 1] = (byte)(g / n);
                dst[o + 2] = (byte)(r / n);
            }
        });
    }

    // a small blur (1 2 1 across, then down)
    private static void Smooth(byte[] image, byte[] temp, int w, int h)
    {
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int xl = Math.Max(0, x - 1), xr = Math.Min(w - 1, x + 1);
                int o = ((y * w) + x) * 4, l = ((y * w) + xl) * 4, r = ((y * w) + xr) * 4;
                for (int ch = 0; ch < 3; ch++) temp[o + ch] = (byte)((image[l + ch] + (2 * image[o + ch]) + image[r + ch]) >> 2);
            }
        }

        for (int y = 0; y < h; y++)
        {
            int yu = Math.Max(0, y - 1), yd = Math.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int o = ((y * w) + x) * 4, u = ((yu * w) + x) * 4, d = ((yd * w) + x) * 4;
                for (int ch = 0; ch < 3; ch++) image[o + ch] = (byte)((temp[u + ch] + (2 * temp[o + ch]) + temp[d + ch]) >> 2);
            }
        }
    }

    // the vertex function of a scene moves the place that a grid point looks up: an extra move, zoom and turn about the centre of the picture
    private static (float X, float Y) Moved(IWarpVertexFunction f, float nx, float ny, float gx, float gy)
    {
        float dx = 0f, dy = 0f, zoom = 1f, rotation = 0f;
        f.Apply(nx, ny, MathF.Sqrt((nx * nx) + (ny * ny)), MathF.Atan2(ny, nx), ref dx, ref dy, ref zoom, ref rotation);
        if (zoom is > 0.0001f and not 1f || rotation != 0f)
        {
            float c = MathF.Cos(rotation), s = MathF.Sin(rotation), z = zoom > 0.0001f ? zoom : 1f;
            (gx, gy) = (((gx * c) - (gy * s)) / z, ((gx * s) + (gy * c)) / z);
        }

        return (gx + dx, gy + dy);
    }

    private void FillNodes()
    {
        IWarpVertexFunction? vertex = Vertex;
        WarpParams red = warp, blue = warp;
        red.Zoom *= 1f + warp.Chroma;
        blue.Zoom *= 1f - warp.Chroma;
        int at = 0;
        for (int j = 0; j <= Rows; j++)
        {
            float ny = ((j * (height - 1) / (float)Rows) - centreY) / unit;
            for (int i = 0; i <= Cols; i++)
            {
                float nx = ((i * (width - 1) / (float)Cols) - centreX) / unit;
                (float gx, float gy) = FeedbackWarp.Source(nx, ny, warp);
                if (vertex is not null) (gx, gy) = Moved(vertex, nx, ny, gx, gy);
                nodes[at + 2] = (gx * unit) + centreX;
                nodes[at + 3] = (gy * unit) + centreY;
                float ddx = (gx - nx) * unit, ddy = (gy - ny) * unit;
                nodeKeep[at / 6] = FeedbackDrive.CentreDarken(MathF.Sqrt((ddx * ddx) + (ddy * ddy)) / width);
                if (chroma)
                {
                    (float rx, float ry) = FeedbackWarp.Source(nx, ny, red);
                    (float bx, float by) = FeedbackWarp.Source(nx, ny, blue);
                    nodes[at] = (rx * unit) + centreX;
                    nodes[at + 1] = (ry * unit) + centreY;
                    nodes[at + 4] = (bx * unit) + centreX;
                    nodes[at + 5] = (by * unit) + centreY;
                }

                at += 6;
            }
        }
    }

    private void StepStripe(int stripe)
    {
        int y0 = stripe * height / Stripes, y1 = (stripe + 1) * height / Stripes;
        Span<float> line = stackalloc float[(Cols + 1) * 6];
        Span<float> keepLine = stackalloc float[Cols + 1];
        int floor = warp.Floor;
        float noiseAmp = warp.Noise;
        ReadOnlySpan<uint> old = MemoryMarshal.Cast<byte, uint>(front);
        Span<uint> into = MemoryMarshal.Cast<byte, uint>(back);
        int m0 = matrix[0], m1 = matrix[1], m2 = matrix[2], m3 = matrix[3], m4 = matrix[4], m5 = matrix[5], m6 = matrix[6], m7 = matrix[7], m8 = matrix[8];
        for (int y = y0; y < y1; y++)
        {
            float fr = y * Rows / (float)(height - 1);
            int cell = Math.Min(Rows - 1, (int)fr);
            float fy = fr - cell;
            int top = cell * (Cols + 1) * 6, bottom = top + ((Cols + 1) * 6);
            for (int i = 0; i <= Cols; i++)
            {
                int n = i * 6;
                for (int k = 0; k < 6; k++)
                {
                    if (!chroma && k != 2 && k != 3) continue;
                    line[n + k] = nodes[top + n + k] + ((nodes[bottom + n + k] - nodes[top + n + k]) * fy);
                }

                int kn = (cell * (Cols + 1)) + i;
                keepLine[i] = nodeKeep[kn] + ((nodeKeep[kn + Cols + 1] - nodeKeep[kn]) * fy);
            }

            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int c = colCell[x] * 6;
                float fx = colFrac[x];
                float gx = line[c + 2] + ((line[c + 8] - line[c + 2]) * fx), gy = line[c + 3] + ((line[c + 9] - line[c + 3]) * fx);
                // the picture hardly moves at the centre of the zoom: darken it there so that it does not white out
                int keep = (int)((keepLine[colCell[x]] + ((keepLine[colCell[x] + 1] - keepLine[colCell[x]]) * fx)) * 256);
                int noise = 0;
                if (noiseAmp > 0f)
                {
                    uint h = (uint)((x * 73856093) ^ (y * 19349663) ^ (warp.Seed * 83492791));
                    h ^= h >> 13;
                    h *= 1274126177u;
                    h ^= h >> 16;
                    noise = (int)(((h & 255) - 127.5f) * (noiseAmp / 127.5f));
                    gx += (((h >> 8) & 255) / 255f) - 0.5f;   // the lookup is shaken a little too: a fine texture
                    gy += (((h >> 16) & 255) / 255f) - 0.5f;
                }

                int r, g, b;
                if (chroma)
                {
                    float rx = line[c] + ((line[c + 6] - line[c]) * fx), ry = line[c + 1] + ((line[c + 7] - line[c + 1]) * fx);
                    float bx = line[c + 4] + ((line[c + 10] - line[c + 4]) * fx), by = line[c + 5] + ((line[c + 11] - line[c + 5]) * fx);
                    r = (int)((LaneAt(old, width, height, rx, ry, 0) >> 16) & 0xFF);
                    g = (int)(LaneAt(old, width, height, gx, gy, 8) & 0xFF);
                    b = (int)(LaneAt(old, width, height, bx, by, 0) & 0xFF);
                }
                else
                {
                    uint px = Pixel(old, width, height, gx, gy);
                    b = (int)(px & 0xFF);
                    g = (int)((px >> 8) & 0xFF);
                    r = (int)((px >> 16) & 0xFF);
                }

                int nb = ((((m6 * r) + (m7 * g) + (m8 * b)) >> 8) * keep >> 8) - floor + noise;
                int ng = ((((m3 * r) + (m4 * g) + (m5 * b)) >> 8) * keep >> 8) - floor + noise;
                int nr = ((((m0 * r) + (m1 * g) + (m2 * b)) >> 8) * keep >> 8) - floor + noise;
                into[row + x] = 0xFF000000u | ((uint)Math.Clamp(nr, 0, 255) << 16) | ((uint)Math.Clamp(ng, 0, 255) << 8) | (uint)Math.Clamp(nb, 0, 255);
            }
        }
    }

    // the soft layer at a quarter of the size: the echo (a zoomed, perhaps flipped copy of the blurred picture) and the glow (what is above the threshold in the two blurs)
    private void BuildSoft()
    {
        ReadOnlySpan<uint> wide = MemoryMarshal.Cast<byte, uint>(blurB);
        Span<uint> into = MemoryMarshal.Cast<byte, uint>(blurTemp);
        ReadOnlySpan<uint> near = MemoryMarshal.Cast<byte, uint>(blurA);
        bool echo = echoMix > 0, bloom = bloomGain256 > 0;
        int echoGain = (echoMix * overbright256) >> 8;   // the echo is also shown overbright
        for (int y = 0; y < quarterH; y++)
        {
            float v = y / (float)(quarterH - 1);
            for (int x = 0; x < quarterW; x++)
            {
                float u = x / (float)(quarterW - 1);
                int b = 0, g = 0, r = 0;
                uint close = near[(y * quarterW) + x];
                if (echo)
                {
                    (float eu, float ev) = FeedbackComposite.EchoUv(u, v, comp.EchoZoom, comp.EchoFlip);
                    uint e = Pixel(near, quarterW, quarterH, eu * (quarterW - 1), ev * (quarterH - 1));
                    b = (int)(e & 0xFF) * echoGain >> 8;
                    g = (int)((e >> 8) & 0xFF) * echoGain >> 8;
                    r = (int)((e >> 16) & 0xFF) * echoGain >> 8;
                }

                if (bloom)
                {
                    uint far = SmallPixel(wide, eighthW, eighthH, (x + 0.5f) / quarterW, (y + 0.5f) / quarterH);
                    b += BloomAdd(((int)(close & 0xFF) * 2 + (int)(far & 0xFF)) / 3);
                    g += BloomAdd(((int)((close >> 8) & 0xFF) * 2 + (int)((far >> 8) & 0xFF)) / 3);
                    r += BloomAdd(((int)((close >> 16) & 0xFF) * 2 + (int)((far >> 16) & 0xFF)) / 3);
                }

                into[(y * quarterW) + x] = ((uint)Math.Min(255, r) << 16) | ((uint)Math.Min(255, g) << 8) | (uint)Math.Min(255, b);
            }
        }
    }

    private void CompositeStripe(int stripe)
    {
        int y0 = stripe * height / Stripes, y1 = (stripe + 1) * height / Stripes;
        bool soft = echoMix > 0 || bloomGain256 > 0;
        ReadOnlySpan<uint> canvas = MemoryMarshal.Cast<byte, uint>(front);
        ReadOnlySpan<uint> layer = MemoryMarshal.Cast<byte, uint>(blurTemp);
        Span<uint> output = MemoryMarshal.Cast<byte, uint>(display);
        bool brighten = comp.Brighten, solarize = comp.Solarize;
        int baseGain = ((256 - echoMix) * overbright256) >> 8;   // what stays of the canvas itself when the echo takes its share
        for (int y = y0; y < y1; y++)
        {
            float v = y / (float)(height - 1);
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                uint px = canvas[row + x];
                int b = (int)(px & 0xFF) * baseGain >> 8, g = (int)((px >> 8) & 0xFF) * baseGain >> 8, r = (int)((px >> 16) & 0xFF) * baseGain >> 8;
                if (soft)
                {
                    uint l = SmallPixel(layer, quarterW, quarterH, x / (float)(width - 1), v);
                    b += (int)(l & 0xFF);
                    g += (int)((l >> 8) & 0xFF);
                    r += (int)((l >> 16) & 0xFF);
                }

                b = Math.Min(255, b);
                g = Math.Min(255, g);
                r = Math.Min(255, r);
                if (brighten)
                {
                    b = SquareRoot[b];
                    g = SquareRoot[g];
                    r = SquareRoot[r];
                }

                if (solarize)
                {
                    b = b < 128 ? b * 2 : (255 - b) * 2;
                    g = g < 128 ? g * 2 : (255 - g) * 2;
                    r = r < 128 ? r * 2 : (255 - r) * 2;
                }

                output[row + x] = 0xFF000000u | ((uint)Math.Min(255, r) << 16) | ((uint)Math.Min(255, g) << 8) | (uint)Math.Min(255, b);
            }
        }
    }

    private int BloomAdd(int blur) => blur <= bloomThreshold256 ? 0 : ((blur - bloomThreshold256) * bloomGain256) >> 8;

    // a small picture at a place given as a fraction of its width and height (the edge is held)
    private static uint SmallPixel(ReadOnlySpan<uint> image, int w, int h, float u, float v)
    {
        float sx = Math.Clamp((u * w) - 0.5f, 0f, w - 1.001f), sy = Math.Clamp((v * h) - 0.5f, 0f, h - 1.001f);
        return Pixel(image, w, h, sx, sy);
    }

    // a picture at a place, bilinear, the three colour channels at once (black outside the picture): two lerps with the red and blue together and the green on its own,
    // each lerp on two 16-bit lanes of one 32-bit number
    private static uint Pixel(ReadOnlySpan<uint> image, int w, int h, float sx, float sy)
    {
        if (!(sx >= 0f && sy >= 0f && sx < w - 1 && sy < h - 1)) return 0;
        int x0 = (int)sx, y0 = (int)sy;
        int fx = (int)((sx - x0) * 256f), fy = (int)((sy - y0) * 256f);
        int at = (y0 * w) + x0;
        return Lane(image, at, w, fx, fy, 0) | (Lane(image, at, w, fx, fy, 8) << 8);
    }

    // one pair of lanes (shift 0: red and blue; shift 8: green) at a place; the result is in the lanes 0x00FF00FF
    private static uint LaneAt(ReadOnlySpan<uint> image, int w, int h, float sx, float sy, int shift)
    {
        if (!(sx >= 0f && sy >= 0f && sx < w - 1 && sy < h - 1)) return 0;
        int x0 = (int)sx, y0 = (int)sy;
        return Lane(image, (y0 * w) + x0, w, (int)((sx - x0) * 256f), (int)((sy - y0) * 256f), shift);
    }

    private static uint Lane(ReadOnlySpan<uint> image, int at, int w, int fx, int fy, int shift)
    {
        uint a = (image[at] >> shift) & 0x00FF00FFu, b = (image[at + 1] >> shift) & 0x00FF00FFu;
        uint c = (image[at + w] >> shift) & 0x00FF00FFu, d = (image[at + w + 1] >> shift) & 0x00FF00FFu;
        uint top = (((a * (uint)(256 - fx)) + (b * (uint)fx)) >> 8) & 0x00FF00FFu;
        uint bottom = (((c * (uint)(256 - fx)) + (d * (uint)fx)) >> 8) & 0x00FF00FFu;
        return (((top * (uint)(256 - fy)) + (bottom * (uint)fy)) >> 8) & 0x00FF00FFu;
    }

    private static int Bilinear(byte[] image, int at, int down, int fx, int fy, int channel)
    {
        int top = (image[at + channel] * (256 - fx)) + (image[at + 4 + channel] * fx);
        int bottom = (image[at + down + channel] * (256 - fx)) + (image[at + down + 4 + channel] * fx);
        return ((top * (256 - fy)) + (bottom * fy)) >> 16;
    }

    // the three channels of a picture at a place, bilinear (black outside the picture)
    private void Sample3(byte[] image, float sx, float sy, out int b, out int g, out int r)
    {
        if (!(sx >= 0f && sy >= 0f && sx < width - 1 && sy < height - 1))
        {
            b = g = r = 0;
            return;
        }

        int x0 = (int)sx, y0 = (int)sy;
        int fx = (int)((sx - x0) * 256f), fy = (int)((sy - y0) * 256f);
        int at = ((y0 * width) + x0) * 4, down = width * 4;
        b = Bilinear(image, at, down, fx, fy, 0);
        g = Bilinear(image, at, down, fx, fy, 1);
        r = Bilinear(image, at, down, fx, fy, 2);
    }

    // one channel of the old canvas at a place
    private int Sample(float sx, float sy, int channel)
    {
        if (!(sx >= 0f && sy >= 0f && sx < width - 1 && sy < height - 1)) return 0;
        int x0 = (int)sx, y0 = (int)sy;
        int fx = (int)((sx - x0) * 256f), fy = (int)((sy - y0) * 256f);
        return Bilinear(front, ((y0 * width) + x0) * 4, width * 4, fx, fy, channel);
    }
}
