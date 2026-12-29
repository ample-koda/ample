namespace Ample.Serendipity.Screens;

// The splashes besides the logo: nine to choose from and nine easter eggs. Each is a function of the time: the same moment is the same picture. Only additions,
// multiplications, divisions, roots and the sines of the canvas are used, so every machine draws the same pixels. The twin of web/lib/device-splashes.mjs, line by line;
// both are held to spec-tests/twins/device-screens.json.
public sealed partial class ScreenPainter
{
    // when the picture of each stops moving, in milliseconds
    private static readonly int[] Moves = [SplashMoves, 2100, 2100, 1500, 2150, 1550, 1750, 1400, 1950, 2200, 2350, 2350, 1500, 2450, 1550, 2350, 2350, 2350, 2350];

    private static readonly int[] Lefts = [26, 136, 254, 342, 436], Rights = [102, 220, 312, 398, 478];
    private static readonly string[] Word = ["A", "M", "P", "L", "E"], Digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];
    private static readonly string[] Reel = ["K", "O", "D", "A", "5", "9", "1", "7", "3"];
    private static readonly bool[] Black = [true, true, false, true, true, true, false];   // whether a white key has a black one on its right, from C on
    private static readonly int[] Flicker = [2, 0, 1, 2, 0, 2];   // a letter that takes light: 2 on, 1 a thin line, 0 off, 50 ms each

    // a gecko that sits: # lit, o dark
    private static readonly string[] Sitting =
    [
        "............#####.........", "..........#########.......", ".........###########......", ".........####ooo#####.....",
        "........####ooooo#####....", "........####o##oo######...", "........####o##oo####o##..", "........#####ooo########..",
        "........#################.", ".........#####o#######oo..", ".........######ooooooo#...", "..........###########.....",
        ".........#########........", "........########..........", ".......###o#####...#.#....", "......#########.#.###.#...",
        ".###..#####o#######.......", "##.##.##o########.........", "#..##.#########...........", "#.##..####ooo###..........",
        "##...####o###o###.........", ".##########o######........", "..#######.####o#####......", "....####..#.#.#.#.#.#.....",
    ];

    private static readonly int[] Curl = [5, 14, 2, 18, 2, 21, 4, 23, 6, 21, 5, 19];   // the end of its tail above the shell: x, and how far above the ground

    // the word as one line for the scope: x, y and 1 where the line only goes to the next letter
    private static readonly int[] One =
    [
        26, 138, 0, 64, 36, 0, 102, 138, 0, 136, 138, 1, 136, 36, 0, 178, 102, 0, 220, 36, 0, 220, 138, 0, 254, 138, 1, 254, 36, 0, 286, 36, 0, 304, 44, 0,
        312, 62, 0, 304, 80, 0, 286, 88, 0, 254, 88, 0, 254, 138, 0, 342, 138, 1, 342, 36, 0, 342, 138, 0, 398, 138, 0, 436, 138, 1, 436, 36, 0, 478, 36, 0,
        436, 36, 0, 436, 87, 0, 468, 87, 0, 436, 87, 0, 436, 138, 0, 478, 138, 0, 519, 138, 1,
    ];

    private static readonly (double X, double Y, bool Link)[] Points = Trace();

    private PixelCanvas mask = new(1, 1);   // what is laid over the picture, or left out of it
    private PixelCanvas row = new(1, 1);    // one line of text
    private ScreenModel said = new();       // the three lines of this picture

    private enum Comes
    {
        AtOnce,
        Typed,
        FromBelow,
        AsDust,
    }

    private enum Eyes
    {
        Open,
        Shut,
        Happy,
        Wink,
        Peek,
    }

    /// <summary>When the picture of a splash stops moving.</summary>
    /// <param name="look">The splash.</param>
    /// <returns>The milliseconds from its start.</returns>
    public static int MovesOf(SplashLook look) => Moves[(int)look];

    private int Wide => canvas.Width - 16;

    private Spot Home => new(8, 0, Wide);

    private int LineGap => Math.Max(0, (canvas.Height - 64) / 2 / 2);   // a higher screen has room between the lines

    private int TextTop => canvas.Height - 32 - (2 * LineGap);   // the first row of the version

    private int Ground => TextTop - 5;   // the row Koda and the letters stand on

    private static int Floor(double value) => (int)Math.Floor(value);

    private static double Part(double t, double from, double ms) => Math.Clamp((t - from) / ms, 0, 1);

    private static double Mix(double a, double b, double p) => a + ((b - a) * p);

    private static double Slows(double p)
    {
        double q = 1 - p;
        return 1 - (q * q * q);
    }

    private static double Swings(double p)
    {
        double q = 2 - (2 * p);
        return p < 0.5 ? 4 * p * p * p : 1 - (q * q * q / 2);
    }

    // goes a little too far and comes back
    private static double Jumps(double p)
    {
        double q = p - 1;
        return 1 + (2.7 * q * q * q) + (1.7 * q * q);
    }

    private static double Lift(double degrees) => Math.Abs(PixelCanvas.Sine(degrees));

    // a number from 0 to 1 that belongs to n: the same in both runtimes
    private static double Chance(int n)
    {
        unchecked
        {
            uint h = (uint)(n + 1) * 0x9e3779b1;
            h = (h ^ (h >> 15)) * 0x85ebca6b;
            return (h ^ (h >> 13)) / 4294967296.0;
        }
    }

    private static (double X, double Y, bool Link)[] Trace()
    {
        List<(double X, double Y, bool Link)> made = [(0, 138, true)];
        for (int i = 0; i < One.Length; i += 3)
        {
            (double ax, double ay, _) = made[^1];
            double dx = One[i] - ax, dy = One[i + 1] - ay;
            int n = Math.Max(1, Whole(Math.Sqrt((dx * dx) + (dy * dy)) / 9));
            for (int s = 1; s <= n; s++) made.Add((ax + (dx * s / n), ay + (dy * s / n), i == 0 || One[i + 2] == 1));
        }

        return [.. made];
    }

    private void Splash(SplashLook look, ScreenModel model, double t)
    {
        if (t < MovesOf(look)) ChangesIn(0);
        if (mask.Width != canvas.Width || mask.Height != canvas.Height) (mask, row) = (new(canvas.Width, canvas.Height), new(canvas.Width, canvas.Height));
        mask.Clear();
        said = model;
        switch (look)
        {
            case SplashLook.Cables: Cables(t); break;
            case SplashLook.Steps: Steps(t); break;
            case SplashLook.Falling: Falling(t); break;
            case SplashLook.Line: OneLine(t); break;
            case SplashLook.Cassette: Cassette(t); break;
            case SplashLook.Fill: Fill(t); break;
            case SplashLook.Voltage: Voltage(t); break;
            case SplashLook.Grains: Grains(t); break;
            case SplashLook.Hop: Hop(t); break;
            case SplashLook.Night: Night(t); break;
            case SplashLook.Birthday: Birthday(t); break;
            case SplashLook.Hundredth: Hundredth(t, model.Count); break;
            case SplashLook.Dance: Dance(t); break;
            case SplashLook.Run: Run(t); break;
            case SplashLook.Serendipity: Lasso(t); break;
            case SplashLook.Always: Endless(t); break;
            case SplashLook.Hatch: Hatch(t); break;
            case SplashLook.Balloons: Balloons(t); break;
        }
    }

    private static void Stroke(PixelCanvas on, int[] points, Spot at, int size, bool lit = true)
    {
        for (int i = 0; i + 3 < points.Length; i += 2)
        {
            on.Line(at.X + at.Of(points[i]), at.Y + at.Of(points[i + 1]), at.X + at.Of(points[i + 2]), at.Y + at.Of(points[i + 3]), size, lit);
        }
    }

    private static void Letter(PixelCanvas on, int i, Spot at, int size, bool lit = true)
    {
        foreach (int[] points in Letters[i]) Stroke(on, points, at, size, lit);
    }

    private static void Letter(PixelCanvas on, int i, Spot at) => Letter(on, i, at, at.Thick);

    private static void Crossbar(PixelCanvas on, Spot at)
    {
        if (at.Wide < 100) return;   // smaller, the wave is only a spot
        Stroke(on, Wave, at, at.Thick + 3, false);
        Stroke(on, Wave, at, 2);
    }

    private static void Note(PixelCanvas on, Spot at)
    {
        on.Spot(at.X + at.Of(512), at.Y + at.Of(44), Math.Max(4, at.Of(18)));
        Stroke(on, Flag, at, 1);
    }

    private static void Whole(PixelCanvas on, Spot at)
    {
        for (int i = 0; i < 5; i++) Letter(on, i, at);
        Crossbar(on, at);
        Note(on, at);
    }

    private int PutOn(PixelCanvas on, int x, int y, string text, PixelSize size, int most = int.MaxValue, bool lit = true) =>
        PixelFont.Draw(on, x, y, Shape(text), size, most, lit);

    // the three lines at the bottom, on the rows the logo has them
    private void Say(PixelCanvas on, double t, int from, int every, Comes how)
    {
        int width = canvas.Width, height = canvas.Height, most = width - 4;
        for (int i = 0; i < 3; i++)
        {
            string text = i == 0 ? said.Title : i == 1 ? said.Name : said.Value;
            PixelSize size = i == 1 ? Medium : Small;
            int since = from + (i * every), y = i == 0 ? TextTop : i == 1 ? height - (said.Title.Length > 0 ? 22 + LineGap : 27) : height - 10;
            if (t < since || text.Length == 0) continue;
            int room = Math.Min(most, Width(text, size)), x = Math.Max(2, (width - room) / 2);
            if (how is Comes.AtOnce or Comes.FromBelow)
            {
                PutOn(on, x, how == Comes.AtOnce ? y : y + Whole((1 - Slows(Part(t, since, 200))) * 14), text, size, most);
                continue;
            }

            row.Clear();
            PutOn(row, x, y, text, size, most);
            int shown = x + Whole(Part(t, since, 220) * room);
            double dust = Part(t, since, 260);
            for (int py = Math.Max(0, y - 4); py < Math.Min(height, y + 14); py++)
            {
                for (int px = 0; px < width; px++)
                {
                    if (row.At(px, py) && (how == Comes.Typed ? px < shown : Chance((py * width) + px) <= dust)) on.Set(px, py);
                }
            }
        }
    }

    private void InTheMiddle(int y, string text, PixelSize size, int most)
    {
        if (text.Length > 0) Put((canvas.Width - Math.Min(most, Width(text, size))) / 2, y, text, size, most);
    }

    // slope: how much it leans, as the sine of its angle
    private static void Ellipse(PixelCanvas on, int x, int y, double rx, double ry, double slope, bool lit = true)
    {
        double across = Math.Sqrt(1 - (slope * slope));
        int most = (int)Math.Ceiling(Math.Max(rx, ry));
        for (int dy = -most; dy <= most; dy++)
        {
            for (int dx = -most; dx <= most; dx++)
            {
                double u = ((dx * across) + (dy * slope)) / rx, v = ((dy * across) - (dx * slope)) / ry;
                if ((u * u) + (v * v) <= 1) on.Set(x + dx, y + dy, lit);
            }
        }
    }

    // Koda, an eighth note of 24 by 27. x: the middle of the head, y: the row under it; squash 0 to 1; side 1, or -1 for the stem on the left
    private static void Koda(PixelCanvas on, int x, int y, Eyes eyes, double squash = 0, int side = 1, double lean = 0)
    {
        double high = 7 - (squash * 2), broad = 9 + (squash * 1.5);
        int cy = Whole(y - high - 1), tip = Whole(y - high - 20 + (squash * 3)), stem = x + (8 * side), off = Whole(lean * side);
        on.Line(stem, cy - 2, stem + off, tip, 2);
        on.Line(stem + off, tip, stem + off + (6 * side), tip + 6, 2);
        on.Line(stem + off + (6 * side), tip + 6, stem + off + (5 * side), tip + 11, 1);
        Ellipse(on, x, cy, broad, high, -0.2955 * side);
        Eye(on, x - 4, cy - 1, eyes == Eyes.Wink ? Eyes.Happy : eyes == Eyes.Peek ? Eyes.Shut : eyes, side);
        Eye(on, x + 3, cy - 2, eyes is Eyes.Wink or Eyes.Peek ? Eyes.Open : eyes, side);
        if (squash >= 0.8) return;
        on.Fill(x - 1, cy + 4, 3, 1, false);
        if (eyes == Eyes.Shut) return;
        on.Set(x - 2, cy + 3, false);
        on.Set(x + 2, cy + 3, false);
    }

    private static void Eye(PixelCanvas on, int x, int y, Eyes look, int side)
    {
        switch (look)
        {
            case Eyes.Shut:
                on.Fill(x - 1, y + 1, 4, 1, false);
                break;
            case Eyes.Happy:
                on.Set(x - 1, y + 1, false);
                on.Fill(x, y, 2, 1, false);
                on.Set(x + 2, y + 1, false);
                break;
            default:
                on.Fill(x - 1, y - 1, 3, 4, false);
                on.Set(x + side, y - 1);
                break;
        }
    }

    // what is on the mask gets a dark edge on the canvas, above a row, so that it stands apart
    private void Outline(int size, int below)
    {
        for (int y = 0; y < below; y++)
        {
            for (int x = 0; x < canvas.Width; x++)
            {
                if (mask.At(x, y)) canvas.Fill(x - size, y - size, (2 * size) + 1, Math.Min((2 * size) + 1, below - y + size), false);
            }
        }
    }

    private void Lay(int below)
    {
        for (int y = 0; y < below; y++)
        {
            for (int x = 0; x < canvas.Width; x++) if (mask.At(x, y)) canvas.Set(x, y);
        }
    }

    private void Cable(int ax, int ay, int bx, int by, double sag)
    {
        int px = ax, py = ay;
        for (int s = 1; s <= 12; s++)
        {
            double p = s / 12.0;
            int x = Whole(Mix(ax, bx, p)), y = Whole(Mix(ay, by, p) + (sag * 4 * p * (1 - p)));
            canvas.Line(px, py, x, y, 2);
            (px, py) = (x, y);
        }
    }

    private void Cables(double t)
    {
        int box = Floor((canvas.Width - 28) / 5.0), x0 = (canvas.Width - (5 * box) - 24) / 2, foot = 2 + box, step = box + 6;
        int leaves = Whole(box * 0.7), enters = Whole(box * 0.3);
        for (int i = 0; i < 4; i++)
        {
            int since = 100 + (i * 230), from = x0 + (i * step) + leaves, to = x0 + ((i + 1) * step) + enters;
            if (t < since - 60) continue;
            double p = Part(t, since, 230), bend = Swings(p);
            int x = Whole(Mix(to + 26, to, bend) + (PixelCanvas.Sine((t * 0.52) + (i * 57)) * 5 * (1 - p))), y = Whole(Mix(canvas.Height + 4, foot, bend));
            Cable(from, foot, x, y, Mix(26, 5, bend));
            if (p < 1) canvas.Fill(x - 2, y - 2, 5, 7);
        }

        int signal = t is >= 1150 and < 2050 ? Floor((t - 1150) / 90) % 5 : -1;   // goes through the chain two times
        for (int i = 0; i < 5; i++)
        {
            int since = 100 + (i * 230), x = x0 + (i * step);
            double age = t - since;
            bool lit = age >= 0 && i != signal;
            if (lit)
            {
                canvas.Fill(x + 1, 2, box - 2, box);
                canvas.Fill(x, 3, box, box - 2);
            }
            else
            {
                canvas.Fill(x, 2, box, box, false);
                canvas.Frame(x, 2, box, box);
            }

            if (age >= 0) Put(x + ((box - Width(Word[i], Large)) / 2), 2 + ((box - 14) / 2), Word[i], Large, int.MaxValue, !lit);
            if (i == 0 || age is < 0 or >= 160) continue;
            int far = 4 + Floor(age / 25), sx = x + enters, sy = foot + 3;
            for (int turn = 0; turn < 360; turn += 45) canvas.Fill(sx + PixelCanvas.Around(turn, far), sy - PixelCanvas.Around(turn + 90, far), 2, 2);
        }

        Say(canvas, t, 1080, 90, Comes.Typed);
    }

    private void Steps(double t)
    {
        int width = canvas.Width, cell = Math.Max(1, width / 30), x0 = (width - (29 * cell)) / 2;
        double first = Part(t, 80, 1000);
        int now = Floor(t < 1250 ? first * 30 : (t - 1250) / 25);
        PutOn(mask, 0, 0, Product.Brand, Small);
        for (int x = 0; x < 29; x++)
        {
            for (int y = 0; y < 7; y++)
            {
                int px = x0 + (x * cell), py = 2 + (y * cell), since = now - x, big = since is >= 0 and < 3 ? 1 : 0;
                if (mask.At(x, y) && (t >= 1080 || since >= 0)) canvas.Fill(px - big, py - big, cell - 1 + (2 * big), cell - 1 + (2 * big));
                else if (t < 2000) canvas.Set(px + 1, py + 1);
            }
        }

        if (now is >= 0 and < 29) canvas.Fill(x0 + (now * cell), 2, 2, (7 * cell) + 2);
        if (t < 1080)
        {
            int broad = width / 16, top = canvas.Height - 14, on = Floor(first * 16);   // the sixteen lights of the steps
            for (int i = 0; i < 16; i++)
            {
                int x = ((width - (16 * broad)) / 2) + (i * broad);
                if (i == on)
                {
                    canvas.Fill(x, top - 2, broad - 1, 11);
                    continue;
                }

                canvas.Frame(x, top, broad - 1, 7);
                if (i % 4 == 0) canvas.Dither(x, top, broad - 1, 7, 6);
            }
        }

        Say(canvas, t, 1100, 120, Comes.AtOnce);
    }

    private void Falling(double t)
    {
        const int High = 18;
        int height = canvas.Height, key = canvas.Width / 16, n = 0, hit = 0;
        int y0 = height - High + Whole(Part(t, 1080, 200) * Part(t, 1080, 200) * (High + 2));
        Spot home = Home;
        for (int i = 0; i < 5; i++) Letter(mask, i, home);
        for (int i = 0; i < 5; i++)
        {
            int right = 10 + home.Of(Rights[i]);
            for (int x = 6 + home.Of(Lefts[i]); x <= right; x += 4, n++)
            {
                int end = Math.Min(x + 4, right + 1), from = height, to = -1;
                double since = 40 + (n * 21) + (Chance(n) * 130), p = Part(t, since, 300), age = t - since - 300;
                for (int y = 0; y < height; y++)
                {
                    for (int px = x; px < end; px++)
                    {
                        if (!mask.At(px, y)) continue;
                        from = Math.Min(from, y);
                        to = y;
                    }
                }

                if (to < 0 || t < since) continue;
                if (p < 1)
                {
                    canvas.Fill(x, from + Whole(((p * p) - 1) * (to + 4)), 3, to - from + 1);
                    continue;
                }

                if (age < 130) hit |= 1 << Math.Clamp(x / Math.Max(1, key), 0, 15);
                for (int y = from; y <= to; y++)
                {
                    for (int px = x; px < end; px++) if (mask.At(px, y)) canvas.Set(px, y - (age < 60 ? 2 : 0));
                }
            }
        }

        if (t < 1290) Keys(key, y0, High, hit);
        if (t >= 1100)
        {
            Crossbar(canvas, home);
            Note(canvas, home with { Y = t < 1200 ? -2 : 0 });
        }

        Say(canvas, t, 1150, 70, Comes.FromBelow);
    }

    private void Keys(int key, int top, int high, int hit)
    {
        for (int i = 0; i < 16; i++)
        {
            int x = i * key;
            canvas.Fill(x, top, key - 1, high);
            if ((hit & (1 << i)) != 0)
            {
                canvas.Fill(x + 1, top + 1, key - 3, high - 2, false);
                canvas.Dither(x + 1, top + 8, key - 3, high - 9, 8);
            }

            if (Black[i % 7] && i < 15) canvas.Fill(x + key - 3, top, 5, 10, false);
        }
    }

    private void OneLine(double t)
    {
        int width = canvas.Width, height = canvas.Height, n = Points.Length, mid = height / 2, px = 0, py = 0;
        double grow = Slows(Part(t, 80, 400)), beam = Part(t, 0, 250) * width;
        Spot home = Home;
        if (t < 1150)
        {
            for (int x = 0; x < width; x += 4) canvas.Set(x, mid);
            for (int x = 0; x < width; x += 16) for (int y = 0; y < height; y += 4) canvas.Set(x, y);
        }

        for (int i = 0; i < n; i++)
        {
            (double tx, double ty, bool link) = Points[i];
            double f = i / (double)(n - 1), p = Swings(Part(t, 480 + (f * 330), 330)), wx = f * (width - 1), swell = PixelCanvas.Sine((f * 286) + (t * 0.22));
            double wy = mid - (PixelCanvas.Sine((f * 1260) - (t * 0.76)) * grow * height * 0.4 * (0.45 + (0.55 * swell * swell)));
            int x = Whole(Mix(wx, 8 + (tx * home.Wide / 560), p)), y = Whole(Mix(wy, ty * home.Wide / 560, p));
            int size = link && p > 0.5 ? 1 : p < 0.9 ? 2 : home.Thick;
            if (i > 0 && wx <= beam && !(link && t >= 1180)) canvas.Line(px, py, x, y, size);
            (px, py) = (x, y);
        }

        if (t < 250) canvas.Spot(Whole(beam), mid, 7);
        if (t >= 1180)
        {
            Crossbar(canvas, home);
            Note(canvas, home);
            double left = 1 - Part(t, 1180, 900);   // the rest of the wave dies out along the bottom
            for (int x = 0; x < width && left > 0; x++) canvas.Set(x, Whole(height - 1 - ((1 + PixelCanvas.Sine((x * 9.5) - (t * 0.72))) * 1.4 * left)));
        }

        Say(canvas, t, 1100, 60, Comes.AsDust);
    }

    private void TapeReel(int x, int y, double turn, int full)
    {
        Ellipse(canvas, x, y, 11, 11, 0);
        Ellipse(canvas, x, y, 10, 10, 0, false);
        for (int d = 0; d < full; d++)
        {
            for (int a = d % 2; a < 72; a += 2) canvas.Set(x + PixelCanvas.Around(a * 5, 9 - d), y - PixelCanvas.Around((a * 5) + 90, 9 - d));
        }

        canvas.Spot(x, y, 9);
        canvas.Spot(x, y, 5, false);
        for (int i = 0; i < 3; i++)
        {
            int a = Whole((i * 120) - turn), b = a + 90;
            canvas.Fill(x + PixelCanvas.Around(a, 4) - 1, y - PixelCanvas.Around(b, 4) - 1, 2, 2, false);
            canvas.Line(x + PixelCanvas.Around(a, 6), y - PixelCanvas.Around(b, 6), x + PixelCanvas.Around(a, 9), y - PixelCanvas.Around(b, 9));
        }
    }

    private void Cassette(double t)
    {
        int width = canvas.Width, height = canvas.Height;
        Spot at = new(0, -2, Whole(Wide * 0.8));
        int far = at.Wide + 24, x0 = (width - at.Of(545)) / 2;
        double p = Part(t, 0, 1500), run = Slows(p) * far * 4;
        for (int i = 0; i < 6; i++)
        {
            Spot one = at with { X = Whole(x0 + (i * far) - run) };
            if (one.X > -far && one.X < width) Whole(canvas, one);
        }

        canvas.Fill(0, 0, 5, height, false);
        canvas.Fill(width - 5, 0, 5, height, false);
        canvas.Fill(2, 0, width - 4, 1);
        canvas.Fill(2, height - 1, width - 4, 1);
        canvas.Fill(0, 2, 1, height - 4);
        canvas.Fill(width - 1, 2, 1, height - 4);
        for (int x = 1; x < width; x += Math.Max(1, width - 3))
        {
            canvas.Set(x, 1);
            canvas.Set(x, height - 2);
        }

        int under = at.Of(138) + 1, more = (height - 64) / 2 / 2, y = under + 5 + ((height - 64) / 2 / 3);
        canvas.Fill(4, under + 1, width - 8, 1);
        TapeReel(17, under + 14 + more, run * 2.4, 4 - Whole(p * 3));
        TapeReel(width - 18, under + 14 + more, run * 2.4, 1 + Whole(p * 3));
        if (t < 950)
        {
            double level = Math.Clamp(0.55 + (0.4 * PixelCanvas.Sine(t * 0.95) * PixelCanvas.Sine((t * 1.55) + 90)), 0, 1);   // the level of the two sides
            int most = width - 66;
            canvas.Frame(31, y - 2, width - 62, 14);
            canvas.Fill(33, y, Whole(level * most), 4);
            canvas.Fill(33, y + 6, Whole(level * (0.7 + (0.3 * PixelCanvas.Sine(t * 1.27))) * most), 4);
            return;
        }

        InTheMiddle(y, said.Name, Medium, width - 60);
        if (t >= 1100) InTheMiddle(height - 22 - more, said.Title, Small, width - 60);
        if (t >= 1250) InTheMiddle(height - 11, said.Value, Small, width - 8);
    }

    private void Fill(double t)
    {
        int width = canvas.Width, height = canvas.Height;
        double down = Part(t, 900, 800), slosh = t < 850 ? 5 : 6 * (1 - down) * (1 - down);
        double level = t < 900 ? Mix(height + 6, -8, Swings(Part(t, 0, 850))) : Mix(-8, TextTop - 2, Slows(down));
        Whole(mask, Home);
        Say(mask, 1, 0, 0, Comes.AtOnce);   // the words are in it from the start
        for (int x = 0; x < width; x++)
        {
            double y0 = level + (PixelCanvas.Sine((x * 4.4) + (t * 0.6)) * slosh) + (PixelCanvas.Sine((x * 9.5) - (t * 0.82)) * slosh * 0.35);
            for (int y = 0; y < height; y++) canvas.Set(x, y, y >= y0 ? !mask.At(x, y) : t >= 850 && mask.At(x, y));
        }

        for (int i = 0; i < 9 && t < 1000; i++)
        {
            double life = (t / 700) + Chance(i);   // air in it
            int y = Whole(height - ((life - Math.Floor(life)) * height));
            int x = Whole((Chance(i + 40) * width) + (PixelCanvas.Sine((t * 0.48) + (i * 57)) * 2));
            if (y > level + 8) canvas.Spot(x, y, 3 + Floor(Chance(i + 80) * 2), false);
        }
    }

    private void Bolt(int x0, int y0, int x1, int y1, int seed, int size)
    {
        int px = x0, py = y0;
        for (int i = 1; i <= 7; i++)
        {
            double p = i / 7.0;
            int wild = i == 7 ? 0 : 9;
            int x = Whole(Mix(x0, x1, p) + ((Chance((seed * 31) + i) - 0.5) * 2 * wild)), y = Whole(Mix(y0, y1, p) + ((Chance((seed * 57) + i) - 0.5) * wild));
            canvas.Line(px, py, x, y, size);
            if (i < 7 && Chance((seed * 13) + i) > 0.6)
            {
                canvas.Line(x, y, x + Whole((Chance(seed + (i * 7)) - 0.5) * 22), y + 3 + Whole(Chance((seed * 3) + i) * 9));
            }

            (px, py) = (x, y);
        }
    }

    private void Voltage(double t)
    {
        int width = canvas.Width, height = canvas.Height, seed = Floor(t / 50);
        Spot home = Home;
        int size = home.Thick;
        bool all = t >= 1100;
        for (int i = 0; i < 5; i++) if (LightOf(t, i) == 2) Letter(mask, i, home, size + (all ? 5 : 7));
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++) if (mask.At(x, y) && ((x + (y * 2)) & 3) == 0) canvas.Set(x, y);
        }

        for (int i = 0; i < 5; i++)
        {
            int light = LightOf(t, i);
            if (light == 0) continue;
            Letter(canvas, i, home, size + 2, false);
            Letter(canvas, i, home, light == 1 ? 1 : size);
        }

        for (int i = 0; i < 5; i++)
        {
            double age = t - 120 - (i * 190);
            if (age is < -100 or >= 150) continue;
            Bolt(i % 2 == 1 ? width - 7 : 6, height - 6, 8 + home.Of((Lefts[i] + Rights[i]) / 2.0), home.Of(140) + 3, seed + (i * 9), age >= 0 ? 2 : 1);
        }

        for (int i = 0; i < 2 && t < 1070; i++)
        {
            int x = i == 0 ? 6 : width - 7;
            canvas.Fill(x - 4, height - 6, 9, 6);
            canvas.Spot(x, height - 8, 7);
        }

        if (all)
        {
            Crossbar(canvas, home);
            if (t is < 1150 or >= 1200) Note(canvas, home);
        }

        if (t is >= 880 and < 930) canvas.Invert(0, 0, width, height);   // one flash in the whole splash
        Say(canvas, t, 1120, 100, Comes.AtOnce);
    }

    private static int LightOf(double t, int i)
    {
        double age = t - 120 - (i * 190);
        return age < 0 ? 0 : age < 260 ? Flicker[Floor(age / 50)] : 2;
    }

    private void Grains(double t)
    {
        int width = canvas.Width, height = canvas.Height, n = 0;
        Whole(mask, Home);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!mask.At(x, y)) continue;
                int i = n++;
                double p = Swings(Part(t, 330 + ((double)x / width * 330) + (Chance(i) * 120), 520));
                if (Chance(i + 5000) > t / 260) continue;   // the cloud gets thicker
                double r = 8 + (Math.Sqrt(Chance(i + 9000)) * width * 0.46), turn = (Chance(i + 3000) * 360) + (t * 0.22) + (3438 / r) + (r * 3.2);
                double cx = (width / 2.0) + (PixelCanvas.Sine(turn + 90) * r), cy = (height / 2.0) + (PixelCanvas.Sine(turn) * r * 0.42);
                canvas.Set(Whole(Mix(cx, x, p)), Whole(Mix(cy, y, p)));
            }
        }

        if (t is >= 1330 and < 1930)
        {
            int from = Whole(Mix(-10, width + 20 + height, Part(t, 1330, 600)));   // a glint
            for (int y = 0; y < TextTop - 2; y++) for (int x = from - y; x < from - y + 6; x++) if (mask.At(x, y)) canvas.Set(x, y, false);
        }

        Say(canvas, t, 1060, 80, Comes.AsDust);
    }

    private void Hop(double t)
    {
        const int OneHop = 190;
        int ground = Ground, last = canvas.Width - 18;
        Spot at = new(0, 0, Whole(Wide * 0.82));
        double q = Math.Clamp((t - 80) / OneHop, 0, 6), age = t - 80 - (OneHop * 6);
        int i = Floor(q), stand = ground - 1 - at.Of(138);
        double f = q - i;
        for (int l = 0; l < 5; l++)
        {
            double p = Part(t, 80 + (OneHop * (l + 1)), 220);
            if (p > 0) Letter(mask, l, at with { Y = stand + Whole((1 - Jumps(p)) * 20) });
        }

        Lay(ground + 1);
        mask.Clear();
        if (i < 6)
        {
            int x = Whole(Mix(SpotOf(at, i - 1, last), SpotOf(at, i, last), f)), y = Whole(ground - (Lift(f * 180) * (i == 5 ? 6 : 9)));
            Koda(mask, x, y, Eyes.Open, f < 0.15 && i > 0 ? 1 : 0);
        }
        else
        {
            Koda(mask, last, ground - (age is > 500 and < 700 ? 3 : 0), age is > 450 and < 900 ? Eyes.Wink : Eyes.Open, age < 80 ? 1 : 0);
        }

        Outline(2, ground + 1);   // Koda jumps in front of the word
        Lay(ground + 1);
        canvas.Fill(0, ground + 1, canvas.Width, 1);
        Say(canvas, t, 1130, 80, Comes.FromBelow);
    }

    // where Koda lands: on each letter, and then beside the word
    private static int SpotOf(Spot at, int i, int last) => i < 0 ? -14 : i > 4 ? last : at.Of((Lefts[i] + Rights[i]) / 2.0);

    private void Night(double t)
    {
        int width = canvas.Width, ground = Ground, turn = Floor(Math.Min(t, 2300) / 200);
        Spot at = new(0, 0, Whole(Wide * 0.72));
        at = at with { X = 41 - at.Of(26), Y = ground - at.Of(138) };
        double breath = t < 2300 ? (1 - PixelCanvas.Sine((t * 0.174) + 90)) / 2 : 0;
        bool awake = t is > 1350 and < 1750;
        for (int i = 0; i < 16; i++)
        {
            int x = 30 + Whole(Chance(i) * (width - 60)), y = Whole(Chance(i + 50) * 9);
            if ((turn + i) % 5 != 0)
            {
                canvas.Set(x, y);
            }
            else if (i % 3 == 0)
            {
                canvas.Fill(x - 1, y, 3, 1);
                canvas.Fill(x, y - 1, 1, 3);
            }
        }

        for (int i = 0; i < 5; i++) if (t >= 250 + (i * 110)) Letter(canvas, i, at);
        int moon = Whole(Mix(20, 7, Slows(Part(t, 0, 800))));
        Ellipse(canvas, width - 9, moon, 6, 6, 0);
        Ellipse(canvas, width - 12, moon - 2, 5, 5, 0, false);
        canvas.Fill(0, ground + 2, width, 1);
        Koda(canvas, 14, ground + 1, awake ? Eyes.Peek : Eyes.Shut, breath * 0.7);
        for (int i = 0; i < (t < 2300 ? 2 : 1) && !awake; i++)
        {
            double up = t < 2300 ? (t / 1100) + (i / 2.0) : 0.55, p = up - Math.Floor(up);
            Put(31 + Whole(p * 8), ground - 11 - Whole(p * 12), "z", Small);
        }

        Say(canvas, t, 850, 120, Comes.AsDust);
    }

    private void Birthday(double t)
    {
        const int Middle = 19;   // of the cake
        int width = canvas.Width, ground = Ground, y = ground + Whole((1 - Jumps(Part(t, 0, 380))) * 40);
        Spot at = new(0, 0, Whole(Wide * 0.74));
        at = at with { X = width - 5 - at.Of(478), Y = ground - at.Of(138) };
        for (int i = 0; i < 5; i++)
        {
            double p = Part(t, 250 + (i * 110), 260);
            if (p > 0) Letter(canvas, i, at with { Y = at.Y - Whole((1 - Jumps(p)) * 24) });
        }

        canvas.Fill(Middle - 17, y + 1, 35, 1);
        canvas.Fill(Middle - 14, y - 8, 29, 9);
        for (int i = 0; i < 29; i += 4) canvas.Fill(Middle - 14 + i, y - 5, 2, 2, false);
        canvas.Fill(Middle - 9, y - 15, 19, 6);
        canvas.Dither(Middle - 9, y - 9, 19, 1, 8);
        canvas.Fill(Middle - 1, y - 21, 2, 6);
        if (t is < 1500 or >= 1950)
        {
            int f = t < 2300 ? Floor(t / 100) % 2 : 0;   // the candle goes out and comes back
            canvas.Spot(Middle - 1 + f, y - 25, 3);
            canvas.Fill(Middle - 1 + f, y - 28, 1, 2);
            canvas.Set(Middle - 1, y - 23);
        }
        else
        {
            for (int i = 0; i < 6; i++) canvas.Set(Middle + Whole(PixelCanvas.Sine((i * 57) + ((t - 1500) * 0.76)) * 2), y - 23 - i);
        }

        for (int i = 0; i < 34 && t < 2300; i++)
        {
            double age = t - (Chance(i) * 900);   // notes and paper
            if (age < 0) continue;
            int fy = Whole(age / 26 * (0.6 + (Chance(i + 9) * 0.6))), fx = Whole((Chance(i + 70) * width) + (PixelCanvas.Sine((age * 0.41) + (i * 57)) * 4));
            canvas.Fill(fx, fy, 2, i % 3 != 0 && (Floor(t / 100) + i) % 2 != 0 ? 1 : 2);
            if (i % 3 == 0) canvas.Fill(fx + 1, fy - 3, 1, 3);
        }

        Say(canvas, t, 950, 120, Comes.AtOnce);
    }

    private void Hundredth(double t, int count)
    {
        int width = canvas.Width, box = Floor((width - 18) / 5.0), x0 = (width - (5 * box) - 8) / 2, high = 27 + (Math.Max(0, canvas.Height - 64) / 3);
        int start = Math.Clamp(count, 0, 99999), power = 10000;
        for (int i = 0; i < 5; i++, power /= 10)
        {
            int a = 7 + i, z = a + 5 + i, x = x0 + (i * (box + 2));   // the places of the digit and of the letter on this drum
            double place = Mix(Slows(Part(t, 0, 420 + (i * 60))) * a, z, Swings(Part(t, 860, 320 + (i * 60))));
            for (int j = Math.Max(0, Floor(place) - 1); j <= Math.Min(z, Floor(place) + 2); j++)
            {
                string sign = j == z ? Word[i] : j == a ? Digits[start / Math.Max(1, power) % 10] : j < a ? Digits[((j * 3) + i) % 10] : Reel[(j - a - 1 + i) % 9];
                Put(x + ((box - Width(sign, Large)) / 2), Whole(1 + ((high - 14) / 2.0) + ((j - place) * 24)), sign, Large);
            }
        }

        canvas.Fill(0, high + 1, width, canvas.Height, false);
        bool blink = t is >= 660 and < 860 && Floor(t / 80) % 2 == 1;
        for (int i = 0; i < 5; i++)
        {
            int x = x0 + (i * (box + 2));
            canvas.Frame(x, 0, box, high + 1);
            if (blink) canvas.Invert(x + 2, 2, box - 4, high - 3);
            if (t >= 1450) canvas.Invert(x + 1, 1, box - 2, high - 1);
        }

        if (t >= 960) Say(canvas, t, 1080, 80, Comes.Typed);
        else if (t >= 380) Put((width - Width("starts", Large)) / 2, canvas.Height - 24 - LineGap, "starts", Large);
    }

    private void Dance(double t)
    {
        int width = canvas.Width, ground = Ground, mid = width / 2, drop = Whole(Mix(-14, 4, Slows(Part(t, 0, 300))));
        Spot at = new(0, 0, Whole(Wide * 0.72));
        at = at with { X = (width - at.Of(504)) / 2, Y = ground - at.Of(138) };
        bool still = t >= 2400;
        double beat = t * 0.48;   // 180 degrees a beat
        for (int i = 0; i < 6 && !still; i++)
        {
            double across = PixelCanvas.Sine((t * 0.136) + (i * 60) + 90), down = Lift((t * 0.136) + (i * 60));   // the rays of the ball
            for (int r = 9; r < width * 0.6; r += 2)
            {
                int x = Whole(mid + (across * r * 1.3)), y = Whole(drop + 3 + (down * r * 0.6));
                if (y >= ground) continue;
                canvas.Set(x, y);
                if (r > 30) canvas.Set(x + 2, y + 1);
            }
        }

        for (int i = 0; i < 5; i++)
        {
            if (t < 100 + (i * 60)) continue;
            Spot one = at with { Y = at.Y - (still ? 0 : Whole(Lift(beat - (i * 36)) * 5)) };
            Letter(canvas, i, one, one.Thick + 3, false);
            Letter(canvas, i, one);
        }

        canvas.Fill(mid, 0, 1, Math.Max(0, drop - 5));
        canvas.Spot(mid, drop, 11);
        int turn = still ? 0 : Floor(t / 90);
        for (int y = -4; y <= 4; y += 2) for (int x = -4; x <= 4; x++) if ((x + y + turn + 40) % 3 == 0) canvas.Set(mid + x, drop + y, false);
        double sway = still ? 0 : PixelCanvas.Sine(beat * 2), jump = still ? 0 : Lift(beat) * 4, low = !still && jump < 0.8 ? 0.8 : 0;
        Koda(mask, 11 + Whole(sway * 2), ground + 1 - Whole(jump), Eyes.Happy, low, -1, sway * 3);
        Koda(mask, width - 12 + Whole(sway * 2), ground + 1 - Whole(jump), Eyes.Happy, low, 1, sway * 3);
        Outline(1, ground + 2);
        Lay(ground + 2);
        canvas.Fill(0, ground + 2, width, 1);
        Say(canvas, t, 700, 120, Comes.AtOnce);
    }

    private void Run(double t)
    {
        const double Speed = 0.19;
        int width = canvas.Width, floor = canvas.Height - 5, y = floor, sink = Whole(Part(t, 1180, 200) * Part(t, 1180, 200) * 40);
        Spot home = Home;
        for (int i = 0; i < 5; i++)
        {
            double p = (t - LetterAt(i) + 105) / 210;
            if (p is >= 0 and < 1) y = floor - Whole(Lift(p * 180) * 13);
        }

        if (t < 1430) Peaks(t, floor, sink, Speed);
        for (int i = 0; i < 5; i++)
        {
            double age = t - LetterAt(i), p = Swings(Part(age, 0, 210));
            if (p >= 1)
            {
                Letter(canvas, i, home);
                continue;
            }

            int high = floor - 33, x = Whole(age < 0 ? 26 - (age * Speed) : Mix(26, 8 + home.Of(Lefts[i]), p));
            int top = Whole(age < 0 ? high + (PixelCanvas.Sine((t * 0.64) + (i * 57)) * 1.5) : Mix(high, home.Of(36), p));
            if (x >= width) continue;
            canvas.Fill(x - 1, top - 1, Width(Word[i], Large) + 2, 16, false);
            Put(x, top, Word[i], Large);
        }

        if (t >= 1210)
        {
            Crossbar(canvas, home);
            Note(canvas, home);
        }

        if (t < 1430)
        {
            double q = Part(t, 1120, 300);
            Koda(mask, Whole(Mix(20, width + 24, q * q)), y - (y == floor ? Floor(t / 70) % 2 : 0), Eyes.Open, 0, 1, -2);
            Outline(2, floor + 1);
            Lay(floor + 1);
        }

        Say(canvas, t, 1210, 45, Comes.FromBelow);
    }

    // when Koda reaches a letter
    private static int LetterAt(int i) => 220 + (i * 190);

    private void Peaks(double t, int floor, int sink, double speed)
    {
        int gone = Floor(t * speed);
        for (int x = 0; x < canvas.Width; x++)
        {
            canvas.Set(x, floor + 1 + sink);
            if ((x + gone) % 9 < 3) canvas.Set(x, floor + 3 + sink);
        }

        for (int i = 0; i < 5; i++)
        {
            int x = Whole(20 + ((LetterAt(i) - t) * speed));
            for (int d = -5; d <= 5; d++)
            {
                int up = Whole((6 - Math.Abs(d)) * (d % 2 != 0 ? 0.7 : 1.5));
                canvas.Fill(x + d, floor + 1 - up + sink, 1, up);
            }
        }
    }

    // the words of a day, above the three lines, beside or under the picture: typed or as dust
    private void Words(double t, string text, PixelSize size, int x, int y, int since, Comes how)
    {
        if (t < since) return;
        int width = canvas.Width, height = canvas.Height, shown = x + Whole(Part(t, since, 300) * Width(text, size));
        double dust = Part(t, since, 300);
        row.Clear();
        PutOn(row, x, y, text, size, width - 1 - x);
        for (int py = Math.Max(0, y - 6); py < Math.Min(height, y + 20); py++)
        {
            for (int px = 0; px < width; px++)
            {
                if (row.At(px, py) && (how == Comes.Typed ? px < shown : Chance((py * width) + px) <= dust)) canvas.Set(px, py);
            }
        }
    }

    // the outline of an ellipse; lean: how many rows its right side is lower
    private void Ring(double x, double y, double rx, double ry, double lean)
    {
        int px = Whole(x + rx), py = Whole(y + lean);
        for (int a = 15; a <= 360; a += 15)
        {
            int nx = Whole(x + (PixelCanvas.Sine(a + 90) * rx)), ny = Whole(y + (PixelCanvas.Sine(a) * ry) + (PixelCanvas.Sine(a + 90) * lean));
            canvas.Line(px, py, nx, ny);
            (px, py) = (nx, ny);
        }
    }

    // a gecko that sits and looks to the right. x: its left side, y: its first row; rows: how many of its rows
    private static void Gecko(PixelCanvas on, int x, int y, bool shut, int rows)
    {
        for (int j = 0; j < rows; j++)
        {
            for (int i = 0; i < Sitting[j].Length; i++) if (Sitting[j][i] != '.') on.Set(x + i, y + j, Sitting[j][i] == '#');
        }

        if (!shut) return;
        on.Fill(x + 12, y + 3, 5, 5);
        on.Fill(x + 12, y + 6, 5, 1, false);
    }

    // Koda with a hat throws a lasso around the word; a cactus before the sun
    private void Lasso(double t)
    {
        const string Said = "Serendipity";
        int width = canvas.Width, height = canvas.Height, down = Whole((1 - Swings(Part(t, 700, 300))) * 20), foot = TextTop - 2 + down, ty = TextTop - 14;
        int mid = (width + 6) / 2, sx = width - 14, sy = Whole(Mix(-4, 11, Slows(Part(t, 0, 900)))) + down;
        bool jump = t is >= 1650 and < 2150, pull = t is >= 800 and < 900;
        Ellipse(canvas, sx, sy, 11.3, 11.3, 0);
        for (int i = 0; i < 4; i++) canvas.Fill(sx - 12, sy + 1 + (i * 3), 25, 1, false);
        Cactus(width - 9, foot);
        canvas.Fill(0, foot, 29, 1);
        canvas.Fill(width - 24, foot, 24, 1);

        PixelSize size = ty >= 24 ? Large : Medium;
        int high = size == Large ? 14 : 10, broad = Width(Product.Brand, size), my = Whole((ty - 4) / 2.0), lx = mid - (broad / 2);
        for (int i = 0; i < 5; i++)
        {
            double p = Part(t, 250 + (i * 80), 260);   // the letters fall, and shake when the rope is pulled
            int shakes = t is >= 1150 and < 1400 ? Whole(PixelCanvas.Sine(((t - 1150) * 1.4) + (i * 60))) : 0;
            if (p > 0) Put(lx, my - (high / 2) + down - Whole((1 - Jumps(p)) * 30) + shakes, Word[i], size);
            lx += Width(Word[i], size) + (size == Large ? 2 : 1);
        }

        if (t >= 300) Rope(t, foot, mid, my + down, broad / 2, high / 2);
        int kx = Whole(Mix(-20, 17, Slows(Part(t, 0, 300)))), hat = foot - 13 + (pull ? 1 : 0) - (jump ? 2 : 0);
        mask.Clear();
        Koda(mask, kx, foot + 1, jump ? Eyes.Wink : Eyes.Open, pull ? 0.6 : 0, -1);
        mask.Fill(kx - 8, hat - 1, 18, 2);
        mask.Fill(kx - 10, hat - 2, 3, 2);
        mask.Fill(kx + 9, hat - 2, 3, 2);
        mask.Fill(kx - 4, hat - 7, 10, 6);
        mask.Fill(kx, hat - 7, 2, 1, false);
        mask.Fill(kx - 4, hat - 3, 10, 1, false);
        Outline(1, height);
        Lay(height);
        Words(t, Said, Medium, (width + 6 - Width(Said, Medium)) / 2, ty, 1000, Comes.Typed);
        Say(canvas, t, 1050, 80, Comes.FromBelow);
    }

    private void Cactus(int x, int foot)
    {
        mask.Fill(x - 2, foot - 19, 5, 19);
        mask.Fill(x - 1, foot - 20, 3, 1);
        mask.Fill(x - 7, foot - 9, 5, 3);
        mask.Fill(x - 7, foot - 14, 3, 6);
        mask.Fill(x + 3, foot - 12, 4, 3);
        mask.Fill(x + 4, foot - 17, 3, 6);
        Outline(1, canvas.Height);
        Lay(canvas.Height);
        for (int i = 0; i < 5; i++) canvas.Set(x, foot - 17 + (i * 3), false);
    }

    // the rope turns above the hat and then flies around the word: its middle, and half its width and height
    private void Rope(double t, int foot, int mid, int level, int halfWide, int halfHigh)
    {
        double q = Part(t, 800, 300), fly = Swings(q), arc = Lift(fly * 180), turn = t * 0.9;
        double rx = Mix(13 + (PixelCanvas.Sine(turn * 0.7) * 2), halfWide + 7, fly), ry = Mix(4, halfHigh + 3, fly);
        double x = Mix(27 + (PixelCanvas.Sine(turn) * 4), mid, fly), y = Mix(foot - 33 + (PixelCanvas.Sine(turn + 90) * 2), level, fly) - (Lift(q * 180) * 4);
        Ring(x, y, rx, ry, PixelCanvas.Sine(turn) * 3 * (1 - fly));
        int hand = foot - 11, to = Whole(x - (rx * fly)), end = Whole(y + (ry * (1 - fly))), px = 28, py = hand;
        for (int s = 1; s <= 8; s++)
        {
            double p = s / 8.0;
            int nx = Whole(Mix(28, to, p)), ny = Whole(Mix(hand, end, p) + (20 * p * (1 - p) * arc));
            canvas.Line(px, py, nx, ny);
            (px, py) = (nx, ny);
        }
    }

    // a record whose grooves become a line without an end
    private void Endless(double t)
    {
        const string Said = "Always";
        int width = canvas.Width, height = canvas.Height, top = TextTop, broad = Width(Said, Large), tx = width - 2 - broad, ty = (top / 2) - 4;
        int r = (Math.Min(width, height) / 2) - 3;
        double p = Swings(Part(t, 600, 500)), grow = Slows(Part(t, 0, 300)), turn = t * 0.36, a = (tx - 9) / 2.0, b = Math.Min((top / 2.0) - 3, a * 0.5);
        double cx = Mix(width / 2, 3 + a, p), cy = Mix(height / 2, (top / 2) - 1, p);
        for (int i = 0; i < 4; i++)
        {
            int px = 0, py = 0;
            for (int d = 0; d <= 360; d += 6)
            {
                int x = Whole(cx + (PixelCanvas.Sine(d + 90) * Mix((r - (i * 3)) * grow, a - (i * 0.6), p)));
                int y = Whole(cy + Mix(PixelCanvas.Sine(d) * (r - (i * 3)) * grow, PixelCanvas.Sine(2 * d) * (b - (i * 0.6)), p));
                bool gap = p < 1 && (((d - turn - (i * 14)) % 180) + 180) % 180 < 40;   // the light on it turns
                if (d > 0 && !gap) canvas.Line(px, py, x, y, p < 0.8 ? 1 : 2);
                (px, py) = (x, y);
            }
        }

        if (p >= 1 && t < 2300)
        {
            int x = Whole(cx + (PixelCanvas.Sine(turn + 90) * (a - 1))), y = Whole(cy + (PixelCanvas.Sine(2 * turn) * (b - 1)));   // a bead that goes round and round
            canvas.Spot(x, y, 9, false);
            canvas.Spot(x, y, 5);
        }

        int label = Width(Product.Brand, Small);
        double q = Swings(Part(t, 650, 400));   // the label of the record goes above the words
        int lx = Whole(Mix((width - label) / 2, tx + ((broad - label) / 2), q)), ly = Whole(Mix((height / 2) - 3, ty - 10, q));
        if (q <= 0) Ring(width / 2, height / 2, 17 * grow, 17 * grow, 0);
        if (t >= 200)
        {
            canvas.Fill(lx - 1, ly - 1, label + 2, 9, false);
            Put(lx, ly, Product.Brand, Small);
        }

        Words(t, Said, Large, tx, ty, 900, Comes.AsDust);
        Say(canvas, t, 1050, 80, Comes.AsDust);
    }

    // a half of the egg of 23 by 29, with teeth on its edge
    private static void Shell(PixelCanvas on, int x, int y, bool upper)
    {
        for (int dy = -15; dy <= 15; dy++)
        {
            for (int dx = -12; dx <= 12; dx++)
            {
                int tooth = 2 - Math.Abs(((dx + 40) % 8) - 4);
                if ((dx * dx * 225) + (dy * dy * 144) < 32400 && (upper ? dy < tooth : dy >= tooth)) on.Set(x + dx, y + dy);
            }
        }

        for (int i = 0; i < 5; i++)
        {
            int dx = Whole((Chance(i + 20) - 0.5) * 15.6), dy = Whole((i - 2) * 5.7);
            if (upper ? dy < -3 : dy > 3) on.Fill(x + dx, y + dy, 2, 2, false);
        }
    }

    // open: how wide its wings are, 0 to 1
    private static void Butterfly(PixelCanvas on, int x, int y, double open)
    {
        int far = Whole(2 + (open * 3));
        for (int side = -1; side <= 1; side += 2)
        {
            Ellipse(on, x + (side * far), y - 2, 1 + (open * 2.4), 3.4, 0);
            Ellipse(on, x + (side * (far - 1)), y + 3, 1 + (open * 1.4), 2.4, 0);
            if (open > 0.6) on.Fill(x + (side * far), y - 3, 1, 2, false);
            on.Line(x, y - 4, x + (2 * side), y - 7);
        }

        on.Fill(x - 1, y - 4, 3, 10, false);
        on.Fill(x, y - 4, 1, 9);
    }

    // a gecko out of an egg, and the letters and a butterfly with it
    private void Hatch(double t)
    {
        const int Opens = 560;
        int width = canvas.Width, height = canvas.Height, top = TextTop, down = top - 2 + Whole((1 - Swings(Part(t, 700, 300))) * 16), egg = down - 15 + Whole((1 - Jumps(Part(t, 0, 260))) * 50);
        Spot at = new(0, 0, Whole((width - 54) * 1.22));
        int x0 = 32 - at.Of(26), y0 = down - ((top + at.Of(102)) / 2) - at.Of(36);
        for (int i = 0; i < 5; i++)
        {
            double p = Part(t, Opens + (i * 80), 330);   // the letters jump out of it
            if (p <= 0.3) continue;
            int x = Whole(Mix(14 - at.Of((Lefts[i] + Rights[i]) / 2.0), x0, Slows(p))), y = y0 - Whole(Lift(p * 180) * 12) + Whole((1 - p) * 10);
            Letter(canvas, i, at with { X = x, Y = y });
        }

        if (t < Opens)
        {
            int x = 14 + Whole(PixelCanvas.Sine(t * 1.8) * Part(t, 200, 200) * 2), torn = Whole(Part(t, 300, 220) * 24) - 12;
            Shell(canvas, x, egg, true);
            Shell(canvas, x, egg, false);
            for (int dx = -12; dx <= torn && t >= 300; dx++) canvas.Fill(x + dx, egg + 1 - Math.Abs(((dx + 40) % 8) - 4), 1, 2, false);
        }
        else
        {
            Hatched(t, t - Opens, down, egg);
        }

        double f = Part(t, Opens + 250, 650);
        bool flies = t < 2300;
        if (f > 0)
        {
            int x = Whole(Mix(14, width - 11, Slows(f)));
            int y = Whole(Mix(down - 20, 9, f) + (Lift(f * 180) * 26)) + (flies ? Whole(PixelCanvas.Sine(t * 0.3)) : 0);
            mask.Clear();
            Butterfly(mask, x, y, flies ? 0.15 + (0.85 * Lift(t * 0.55)) : 1);
            Outline(1, height);
            Lay(height);
        }

        Say(canvas, t, 1050, 80, Comes.FromBelow);
    }

    // the gecko in the open egg; age: the time since it opened
    private void Hatched(double t, double age, int foot, int egg)
    {
        double q = Part(age, 0, 400);
        Gecko(canvas, 1, foot - 28 + Whole((1 - Jumps(Part(age, 0, 350))) * 22), t is >= 1700 and < 1850, 16);
        for (int i = 0; i + 3 < Curl.Length; i += 2) canvas.Line(Curl[i], foot - Curl[i + 1], Curl[i + 2], foot - Curl[i + 3]);
        Shell(mask, 14, foot - 15, false);
        Outline(1, canvas.Height);
        Lay(canvas.Height);
        for (int x = 9; x < 20; x += 10)
        {
            canvas.Fill(x, foot - 17, 5, 4, false);   // its hands on the edge
            canvas.Fill(x + 1, foot - 17, 3, 3);
        }

        if (q < 1) Shell(canvas, 14, egg - Whole(q * 70), true);   // the other half flies off
        for (int a = 0; a < 360 && age < 300; a += 30)
        {
            double r = 14 + (age / 14);
            canvas.Fill(Whole(14 + (PixelCanvas.Sine(a + 90) * r)), Whole(egg + (PixelCanvas.Sine(a) * r)), 2, 2);
        }
    }

    // the gecko with a paper hat and a balloon for every letter
    private void Balloons(double t)
    {
        int width = canvas.Width, height = canvas.Height, top = TextTop, down = Whole((1 - Swings(Part(t, 750, 300))) * 26), pitch = Floor((width - 32) / 5.0), rest = 6 + ((top - 18) / 2) + down;
        double sway = t < 2300 ? 1 - (Part(t, 1000, 800) * 0.6) : 0;
        int y = top - 25 + down + Whole((1 - Slows(Part(t, 0, 400))) * 60) - Whole(Lift(Part(t, 400, 300) * 180) * 6);
        int px = 24, py = y + 13;   // the cord goes from its hand up and along the balloons
        for (int i = 0; i < 5; i++)
        {
            int since = 250 + (i * 100), bx = 32 + (pitch / 2) + (i * pitch) + Whole(PixelCanvas.Sine((t * 0.25) + (i * 70)) * sway);
            if (t < since) break;
            int by = Whole(Mix(height + 10, rest - (i * down * 0.1) + (PixelCanvas.Sine((t * 0.2) + (i * 90)) * sway), Slows(Part(t, since, 500))));
            if (i == 0)
            {
                canvas.Line(px, py, 27, by + 9);
                (px, py) = (27, by + 9);
            }

            canvas.Line(px, py, bx, by + 8);
            (px, py) = (bx, by + 8);
            Ellipse(canvas, bx, by, 6.3, 6.4, 0);
            canvas.Fill(bx - 1, by + 7, 3, 1);
            Put(bx - (Width(Word[i], Small) / 2), by - 3, Word[i], Small, int.MaxValue, false);
        }

        Gecko(mask, 0, y, t is >= 1700 and < 1850, Sitting.Length);
        Outline(1, height);
        Lay(height);
        if (t >= 480)
        {
            double fall = Part(t, 480, 220);
            int hat = y + 1 - Whole((1 - (fall * fall)) * 40);   // the hat falls on its head
            mask.Clear();
            for (int i = 0; i < 6; i++) mask.Fill(14 - ((i + 1) / 2), hat - 5 + i, (2 * ((i + 1) / 2)) + 1, 1);
            mask.Fill(13, hat - 8, 3, 3);
            Outline(1, height);
            Lay(height);
            canvas.Line(13, hat, 16, hat - 3, 1, false);
        }

        Say(canvas, t, 1050, 80, Comes.FromBelow);
    }

    /// <summary>Where the logo is drawn: its top left, and how wide its 560 units are.</summary>
    private readonly record struct Spot(int X, int Y, int Wide)
    {
        /// <summary>Gets how thick its letters are.</summary>
        public int Thick => Math.Max(3, Of(15));

        /// <summary>A distance in the logo.</summary>
        /// <param name="units">In its own units.</param>
        /// <returns>In pixels.</returns>
        public int Of(double units) => (int)Math.Floor((units * Wide / 560) + 0.5);
    }
}
