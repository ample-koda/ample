namespace Ample.Serendipity.Screens;

/// <summary>
/// A picture of one bit per pixel, of any size, and the shapes to draw in it. What falls outside is left out. Nothing allocates after the constructor, except
/// <see cref="Rows"/>. The twin of web/lib/pixel-canvas.mjs; both are held to spec-tests/twins/device-screens.json.
/// </summary>
public sealed class PixelCanvas
{
    /// <summary>The largest side.</summary>
    public const int Most = 1024;

    private static readonly byte[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    // sin of 0 to 90 degrees, times 1024: whole numbers, so that every machine draws the same circle
    private static readonly int[] Sines =
    [
        0, 18, 36, 54, 71, 89, 107, 125, 143, 160, 178, 195, 213, 230, 248, 265, 282, 299, 316, 333, 350, 367, 384, 400, 416, 433, 449, 465, 481, 496, 512, 527, 543,
        558, 573, 587, 602, 616, 630, 644, 658, 672, 685, 698, 711, 724, 737, 749, 761, 773, 784, 796, 807, 818, 828, 839, 849, 859, 868, 878, 887, 896, 904, 912, 920,
        928, 935, 943, 949, 956, 962, 968, 974, 979, 984, 989, 994, 998, 1002, 1005, 1008, 1011, 1014, 1016, 1018, 1020, 1022, 1023, 1023, 1024, 1024,
    ];

    private readonly byte[] cells;

    /// <summary>Initializes a new instance of the <see cref="PixelCanvas"/> class, all dark.</summary>
    /// <param name="width">The pixels of a row.</param>
    /// <param name="height">The rows.</param>
    public PixelCanvas(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, Most);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, Most);
        (Width, Height) = (width, height);
        cells = new byte[width * height];
    }

    /// <summary>Gets the pixels of a row.</summary>
    public int Width { get; }

    /// <summary>Gets the rows.</summary>
    public int Height { get; }

    /// <summary>Gets the pixels, row by row: 1 is lit, 0 is dark.</summary>
    public ReadOnlySpan<byte> Cells => cells;

    /// <summary>Makes every pixel dark.</summary>
    public void Clear() => Array.Clear(cells);

    /// <summary>Takes the picture of another canvas of the same size.</summary>
    /// <param name="other">The other.</param>
    public void CopyFrom(PixelCanvas other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("The canvas has another size.", nameof(other));
        other.cells.AsSpan().CopyTo(cells);
    }

    /// <summary>Whether another canvas shows the same.</summary>
    /// <param name="other">The other.</param>
    /// <returns>True for the same size and pixels.</returns>
    public bool Same(PixelCanvas other) => other is not null && other.Width == Width && cells.AsSpan().SequenceEqual(other.cells);

    /// <summary>One pixel.</summary>
    /// <param name="x">Its column.</param>
    /// <param name="y">Its row.</param>
    /// <returns>True when it is lit; outside the canvas nothing is.</returns>
    public bool At(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && cells[(y * Width) + x] != 0;

    /// <summary>Lights or darkens a pixel.</summary>
    /// <param name="x">Its column.</param>
    /// <param name="y">Its row.</param>
    /// <param name="on">Lit.</param>
    public void Set(int x, int y, bool on = true)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height) cells[(y * Width) + x] = on ? (byte)1 : (byte)0;
    }

    /// <summary>Fills a rectangle.</summary>
    /// <param name="x">The left.</param>
    /// <param name="y">The top.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="on">Lit.</param>
    public void Fill(int x, int y, int width, int height, bool on = true)
    {
        int left = Math.Max(0, x), right = Math.Min(Width, x + width);
        if (right <= left) return;
        for (int row = Math.Max(0, y); row < Math.Min(Height, y + height); row++) cells.AsSpan((row * Width) + left, right - left).Fill(on ? (byte)1 : (byte)0);
    }

    /// <summary>The outline of a rectangle.</summary>
    /// <param name="x">The left.</param>
    /// <param name="y">The top.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    public void Frame(int x, int y, int width, int height)
    {
        Fill(x, y, width, 1);
        Fill(x, y + height - 1, width, 1);
        Fill(x, y, 1, height);
        Fill(x + width - 1, y, 1, height);
    }

    /// <summary>Turns lit into dark and dark into lit.</summary>
    /// <param name="x">The left.</param>
    /// <param name="y">The top.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    public void Invert(int x, int y, int width, int height)
    {
        for (int row = Math.Max(0, y); row < Math.Min(Height, y + height); row++)
        {
            for (int column = Math.Max(0, x); column < Math.Min(Width, x + width); column++) cells[(row * Width) + column] ^= 1;
        }
    }

    /// <summary>A grey rectangle: of every sixteen pixels, <paramref name="level"/> are lit.</summary>
    /// <param name="x">The left.</param>
    /// <param name="y">The top.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="level">0 for dark to 16 for lit.</param>
    public void Dither(int x, int y, int width, int height, int level)
    {
        for (int row = Math.Max(0, y); row < Math.Min(Height, y + height); row++)
        {
            for (int column = Math.Max(0, x); column < Math.Min(Width, x + width); column++)
            {
                if (Bayer[((row & 3) * 4) + (column & 3)] < level) cells[(row * Width) + column] = 1;
            }
        }
    }

    /// <summary>A round spot: 1 is a pixel, 2 is two by two, 3 is a cross, more is a disc of an odd width.</summary>
    /// <param name="x">The middle.</param>
    /// <param name="y">The middle row.</param>
    /// <param name="size">The width in pixels.</param>
    /// <param name="on">Lit.</param>
    public void Spot(int x, int y, int size, bool on = true)
    {
        if (size <= 2)
        {
            Fill(x, y, size, size, on);
            return;
        }

        int half = size / 2, far = (size * size) - 1;   // in half pixels: (2dx)^2 + (2dy)^2 < size^2 - 1
        for (int dy = -half; dy <= half; dy++)
        {
            for (int dx = -half; dx <= half; dx++) if (4 * ((dx * dx) + (dy * dy)) < far) Set(x + dx, y + dy, on);
        }
    }

    /// <summary>A line of round spots.</summary>
    /// <param name="x0">The start.</param>
    /// <param name="y0">The row of the start.</param>
    /// <param name="x1">The end.</param>
    /// <param name="y1">The row of the end.</param>
    /// <param name="size">How thick.</param>
    /// <param name="on">Lit.</param>
    public void Line(int x0, int y0, int x1, int y1, int size = 1, bool on = true)
    {
        int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, error = dx + dy;
        for (int left = dx - dy; left >= 0; left--)
        {
            Spot(x0, y0, size, on);
            if (x0 == x1 && y0 == y1) return;
            int twice = 2 * error;
            if (twice >= dy)
            {
                error += dy;
                x0 += sx;
            }

            if (twice <= dx)
            {
                error += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>A part of a circle, clockwise; 0 degrees is up.</summary>
    /// <param name="x">The middle.</param>
    /// <param name="y">The middle row.</param>
    /// <param name="radius">The radius.</param>
    /// <param name="size">How thick.</param>
    /// <param name="from">The first degree.</param>
    /// <param name="to">The last degree.</param>
    public void Arc(int x, int y, int radius, int size, int from, int to)
    {
        for (int degree = from; degree <= to; degree++) Spot(x + Around(degree, radius), y - Around(degree + 90, radius), size);
    }

    /// <summary>The sine of a whole degree times a length, rounded.</summary>
    /// <param name="degree">The degree.</param>
    /// <param name="length">The length.</param>
    /// <returns>Whole pixels.</returns>
    public static int Around(int degree, int length)
    {
        int turn = ((degree % 360) + 360) % 360, half = turn % 180, sine = Sines[half <= 90 ? half : 180 - half];
        int size = ((sine * length) + 512) >> 10;
        return turn >= 180 ? -size : size;
    }

    /// <summary>The sine of a degree, on a straight line between two whole ones: the same number on every machine.</summary>
    /// <param name="degree">The degree.</param>
    /// <returns>-1 to 1.</returns>
    public static double Sine(double degree)
    {
        double turn = ((degree % 360) + 360) % 360, half = turn % 180, place = half <= 90 ? half : 180 - half;
        int low = (int)Math.Floor(place);
        double size = (Sines[low] + ((Sines[Math.Min(90, low + 1)] - Sines[low]) * (place - low))) / 1024;
        return turn >= 180 ? -size : size;
    }

    /// <summary>A number for the whole picture (FNV-1a over the pixels, row by row).</summary>
    /// <returns>32 bits.</returns>
    public uint Hash()
    {
        uint hash = 2166136261;
        foreach (byte cell in cells) hash = (hash ^ cell) * 16777619;
        return hash;
    }

    /// <summary>The picture as text: a line per row, # for lit and . for dark.</summary>
    /// <returns>The rows.</returns>
    public string[] Rows() => [.. Enumerable.Range(0, Height).Select(y => string.Create(Width, (this, y), static (row, at) =>
    {
        for (int x = 0; x < row.Length; x++) row[x] = at.Item1.At(x, at.y) ? '#' : '.';
    }))];
}
