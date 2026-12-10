using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>What the llama shows: the MIDI pitch it sings (null when quiet), the vowel (0 a .. 1 u), the mouth (0 closed .. 1 open), the level and the vibrato (0..1).</summary>
/// <param name="Pitch">The pitch, or null.</param>
/// <param name="Vowel">The vowel.</param>
/// <param name="Mouth">The mouth.</param>
/// <param name="Level">The level.</param>
/// <param name="Vibrato">The vibrato.</param>
public sealed record LlamaState(int? Pitch, double Vowel = 0.5, double Mouth = 0.6, double Level = 0, double Vibrato = 0.3)
{
    /// <summary>Gets whether it sings (a pitch and a level above silence).</summary>
    public bool Singing => Pitch is not null && Level > 0.02;
}

/// <summary>
/// The Delay Llama as the web draws it (plan/native-studio-gaps.md S2, web/app/llama-art.js): the holy llama sitting cross-legged with its hooves in prayer, prayer beads,
/// headphones and a tuft, in one of the colour schemes. The neck stretches with the pitch, the mouth takes the shape of the vowel and opens with mouth and level, the
/// ears wobble with the vibrato. Drawn in the picture's own units (200 wide, 316 high from y -56); the caller scales it. Pure drawing: nothing here plays.
/// </summary>
public static class LlamaArt
{
    /// <summary>The width of the picture in its own units.</summary>
    public const double Width = 200;

    /// <summary>The height of the picture in its own units.</summary>
    public const double Height = 316;

    private const double Top = -56;
    private const double HeadDrop = 14;
    private const double NeckBase = 170;
    private static readonly double[] MouthWidth = [17, 16, 19, 11, 8];
    private static readonly double[] MouthHeight = [15, 10, 5, 14, 10];
    private static readonly Dictionary<string, Scheme> Cache = new(StringComparer.Ordinal);

    /// <summary>Gets or sets whether the llamas stand on four legs instead of sitting (the chosen pose, the same for every llama).</summary>
    public static bool PreferStanding { get; set; }

    /// <summary>The colour schemes, in the order of the web.</summary>
    public static IReadOnlyList<string> Schemes { get; } = ["cream", "koda", "saffron", "neon", "lime", "trans", "mocha"];

    private static readonly Dictionary<string, string> Tables = new(StringComparer.Ordinal)
    {
        ["cream"] = "fffaf0 ead8bd fff4e2 f6e2c6 dcc6a6 6b4f3a 4a3426 5a4232 e8823a c9662a f7a1a8 fff6e8 1d2430 f08a2c 2b2420 2de2ff ff4fd8 -",
        ["koda"] = "ffffff e6eef5 ffffff eef4f8 d5e2ec 0b0f14 1b2530 26323f 2de2ff 9ff7ff ff9ec7 f6fbff 0b0f14 ffd166 0b0f14 9ff7ff 2de2ff -",
        ["saffron"] = "fff1cf f2c879 fff3d6 f7dca4 e5b562 6e2a1c 5a2318 6e2a1c 8b2635 b33a3a f39a7a fff6de 3a1410 ff7a2f 2a120c ffb347 ff4f6d -",
        ["neon"] = "b9a6ff 7a63d9 cbbcff a995f2 6a55c4 14102b 14102b 221a44 2de2ff ff4fd8 ff6fd8 d8ccff 0b0f14 2de2ff 14102b 2de2ff ff4fd8 ff4fd8",
        ["lime"] = "fbfff2 e3eccf fdfff6 eef5dc d3dfba 24331a 1f2a16 2b3a1f 9cf04f 2de2ff f7a1a8 fbfff4 0b0f14 9cf04f 16200f 9cf04f 2de2ff 9cf04f",
        ["trans"] = "c4f0ff 5bcefa f5a9b8 ffffff 8fdcf9 1a2a4a 1a2a4a 243a63 f5a9b8 5bcefa ff7fa8 ffffff 0b0f14 f5a9b8 1a2a4a f5a9b8 5bcefa ff8fb5",
        ["mocha"] = "c99f78 9c6f4b f3dfc6 e9cfae 8a5f3e 3b2416 2a1a10 3b2416 2de2ff ff4fd8 f29a8a e7c9a4 1d2430 ffd166 1c120b 2de2ff ff4fd8 -",
    };

    /// <summary>The scheme a name stands for (an unknown name is trans, as in the web).</summary>
    /// <param name="name">The name.</param>
    /// <returns>The known name.</returns>
    public static string Known(string? name) => name is not null && Tables.ContainsKey(name) ? name : "trans";

    /// <summary>The colour of the glow round a llama of a scheme, or null for a scheme without one.</summary>
    /// <param name="scheme">The scheme.</param>
    /// <returns>The colour.</returns>
    public static Color? GlowOf(string? scheme) => SchemeOf(scheme).Glow;

    /// <summary>The width of the mouth along the vowel (a e i o u), fully open.</summary>
    /// <param name="vowel">The vowel (0..1).</param>
    /// <returns>The width in picture units.</returns>
    public static double MouthWidthAt(double vowel) => Along(MouthWidth, vowel);

    /// <summary>The height of the mouth along the vowel, fully open.</summary>
    /// <param name="vowel">The vowel (0..1).</param>
    /// <returns>The height in picture units.</returns>
    public static double MouthHeightAt(double vowel) => Along(MouthHeight, vowel);

    /// <summary>How far the neck stretches (0..1) for a pitch: from about C3 to C6, a little when quiet.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The stretch.</returns>
    public static double Stretch(LlamaState state) => state is { Singing: true, Pitch: { } p } ? Math.Clamp((p - 48) / 36.0, 0, 1) : 0.15;

    /// <summary>Draws the llama into a box.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="box">The box (the llama keeps its proportions and stands at the bottom in the middle).</param>
    /// <param name="state">What it shows.</param>
    /// <param name="scheme">The colour scheme.</param>
    /// <param name="seconds">The time, for the slow sway and the ears.</param>
    /// <param name="standing">On four legs, or null for the chosen pose.</param>
    public static void Draw(DrawingContext dc, Rect box, LlamaState state, string? scheme = "trans", double seconds = 0.3, bool? standing = null)
    {
        ArgumentNullException.ThrowIfNull(dc);
        ArgumentNullException.ThrowIfNull(state);
        Scheme c = SchemeOf(scheme);
        double k = Math.Min(box.Width / Width, box.Height / Height);
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, box.X + ((box.Width - (Width * k)) / 2), box.Y + (box.Height - (Height * k)) - (Top * k)));
        bool singing = state.Singing;
        Pen line = c.Pen(2);
        if (c.Glow is { } glow)
        {
            Color inner = c.Glow2 ?? glow;
            RadialGradientBrush aura = new(
                [new GradientStop(Alpha(glow, 0x66), 0), new GradientStop(Alpha(inner, 0x33), 0.55), new GradientStop(Colors.Transparent, 0.78)]);
            dc.DrawEllipse(aura, null, new Point(100, 110), 150, 170);
        }

        // the stage light under it
        RadialGradientBrush stage = new(
            [new GradientStop(Alpha(c.NeonA, 0x8C), 0), new GradientStop(Alpha(c.NeonB, 0x2E), 0.6), new GradientStop(Colors.Transparent, 1)]);
        dc.PushOpacity(singing ? 0.55 + (state.Level * 0.45) : 0.4);
        dc.DrawEllipse(stage, null, new Point(124, 254), 86, 12);
        dc.Pop();

        bool up = standing ?? PreferStanding;
        double neckBase = up ? 186 : NeckBase;
        if (up) DrawStandingBody(dc, c);
        else DrawSittingBody(dc, c);

        // the neck and the head: the head rises with the pitch and sways slowly
        double lift = (-Stretch(state) * 46) + (Math.Sin(seconds * 2 * Math.PI * 0.22) * 1.6);
        double tilt = Math.Sin(seconds * 2 * Math.PI * 0.12) * (singing ? 4 : 5);
        double top = 96 + lift;
        string neck = string.Create(
            CultureInfo.InvariantCulture,
            $"M83 {top:0.##} C80 {top + 30:0.##} 78 {neckBase - 24} 75 {neckBase} L125 {neckBase} C122 {neckBase - 24} 120 {top + 30:0.##} 117 {top:0.##} Z");
        dc.DrawGeometry(c.NeckFill, line, Geometry.Parse(neck));
        foreach ((double x, double y, double r) in new[] { (82.0, neckBase - 4, 12.0), (100, neckBase, 13), (118, neckBase - 4, 12) }) dc.DrawEllipse(c.WoolFill, line, new Point(x, y), r, r);

        if (!up) DrawPrayer(dc, c);   // the beads and the arms in prayer belong to the holy llama only

        dc.PushTransform(new TranslateTransform(0, lift + HeadDrop));
        dc.PushTransform(new RotateTransform(tilt, 100, 84));
        DrawHead(dc, c, state, seconds, !up);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static void DrawSittingBody(DrawingContext dc, Scheme c)
    {
        Pen line = c.Pen(2);
        dc.DrawGeometry(c.WoolFill, line, Geometry.Parse("M150 232 C176 236 186 222 196 214 C200 226 188 246 160 246 Z"));   // the tail
        dc.DrawEllipse(c.WoolFill, line, new Point(100, 236), 74, 17);   // the crossed hind legs
        dc.DrawGeometry(null, line, Geometry.Parse("M38 236 C60 222 90 226 104 242"));
        dc.DrawGeometry(null, line, Geometry.Parse("M162 236 C140 222 110 226 96 242"));
        dc.DrawGeometry(c.Brush(c.Hoof), c.Pen(1.5), Geometry.Parse("M30 230 q-10 4 -8 12 q8 4 14 -2 Z"));
        dc.DrawGeometry(c.Brush(c.Hoof), c.Pen(1.5), Geometry.Parse("M170 230 q10 4 8 12 q-8 4 -14 -2 Z"));
        dc.DrawEllipse(c.WoolFill, line, new Point(100, 196), 40, 42);
        foreach ((double x, double y, double r) in new[] { (66.0, 176.0, 10.0), (134, 176, 10), (64, 200, 9), (136, 200, 9) }) dc.DrawEllipse(c.WoolFill, line, new Point(x, y), r, r);
        dc.DrawEllipse(c.WoolFill, null, new Point(100, 200), 34, 36);
        dc.PushOpacity(0.85);
        dc.DrawEllipse(c.Brush(c.Tummy), null, new Point(100, 206), 20, 24);
        dc.Pop();
    }

    // on four legs, seen from the side and a little from the front, with a saddle blanket (web pose "stand")
    private static void DrawStandingBody(DrawingContext dc, Scheme c)
    {
        Pen line = c.Pen(2);
        foreach ((double x, bool back) in new[] { (86.0, false), (104, true), (150, false), (168, true) })
        {
            string leg = string.Create(CultureInfo.InvariantCulture, $"M{x - 6} 206 L{x - 5} 246 Q{x} 250 {x + 5} 246 L{x + 6} 206 Z");
            string hoof = string.Create(CultureInfo.InvariantCulture, $"M{x - 6} 246 Q{x} 254 {x + 6} 246 L{x + 6} 250 Q{x} 256 {x - 6} 250 Z");
            dc.DrawGeometry(c.Brush(back ? c.Tan : c.Wool), line, Geometry.Parse(leg));
            dc.DrawGeometry(c.Brush(c.Hoof), c.Pen(1.5), Geometry.Parse(hoof));
        }

        dc.DrawEllipse(c.WoolFill, line, new Point(128, 192), 62, 30);
        foreach ((double x, double y, double r) in new[]
            { (80.0, 176.0, 13.0), (98, 168, 14), (118, 165, 15), (138, 165, 15), (158, 168, 14), (176, 178, 12), (96, 214, 11), (118, 218, 11), (140, 218, 11), (162, 212, 10) })
        {
            dc.DrawEllipse(c.WoolFill, line, new Point(x, y), r, r);
        }

        dc.DrawEllipse(c.WoolFill, null, new Point(128, 194), 56, 24);
        foreach ((double x, double y, double r) in new[] { (190.0, 182.0, 9.0), (196, 174, 8), (194, 190, 7) }) dc.DrawEllipse(c.WoolFill, line, new Point(x, y), r, r);
        dc.DrawGeometry(c.NeonFill, line, Geometry.Parse("M112 168 Q132 160 152 168 L156 196 Q132 204 108 196 Z"));   // the saddle blanket
        dc.PushOpacity(0.8);
        dc.DrawGeometry(null, new Pen(Brushes.White, 2.5), Geometry.Parse("M110 186 Q132 194 154 186"));
        dc.Pop();
        Pen tassel = new(c.Brush(c.NeonB), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        foreach (double x in new[] { 114.0, 126, 138, 150 })
        {
            dc.DrawGeometry(null, tassel, Geometry.Parse(string.Create(CultureInfo.InvariantCulture, $"M{x} 198 l3 7 l3 -7")));
        }
    }

    private static void DrawPrayer(DrawingContext dc, Scheme c)
    {
        // the prayer beads round the neck and a pendant in the neon of AMPLE
        for (int b = 0; b <= 14; b++)
        {
            double a = Math.PI * b / 14;
            dc.DrawEllipse(c.Brush(b % 2 == 1 ? c.Bead : c.Bead2), c.Pen(1), new Point(100 - (Math.Cos(a) * 26), NeckBase - 2 + (Math.Sin(a) * 22)), 3.4, 3.4);
        }

        dc.DrawGeometry(c.NeonFill, c.Pen(1.5), Geometry.Parse(string.Create(CultureInfo.InvariantCulture, $"M100 {NeckBase + 22} l7 10 l-7 10 l-7 -10 Z")));

        // the arms folded in prayer, the hooves together in front of the chest
        foreach ((double x0, double elbow) in new[] { (70.0, 62.0), (130, 138) })
        {
            string arm = string.Create(CultureInfo.InvariantCulture, $"M{x0} 178 C{elbow} 204 {elbow + (x0 < 100 ? 20 : -20)} 218 {(x0 < 100 ? 97 : 103)} 206");
            Geometry g = Geometry.Parse(arm);
            dc.DrawGeometry(null, new Pen(c.Brush(c.Line), 15) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
            dc.DrawGeometry(null, new Pen(c.Brush(c.Tan), 11) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }

        dc.DrawGeometry(c.Brush(c.Hoof), c.Pen(1.5), Geometry.Parse("M100 208 C92 206 92 190 96 182 C98 179 100 180 100 183 Z"));
        dc.DrawGeometry(c.Brush(c.Hoof2), c.Pen(1.5), Geometry.Parse("M100 208 C108 206 108 190 104 182 C102 179 100 180 100 183 Z"));
    }

    private static void DrawHead(DrawingContext dc, Scheme c, LlamaState state, double seconds, bool flowers)
    {
        Pen line = c.Pen(2);
        bool singing = state.Singing;
        double wobble = (singing ? 3 + (state.Vibrato * 7) : 2.5) * Math.Sin(seconds * 2 * Math.PI * (singing ? 5.5 * 0.6 : 0.3));
        foreach ((double x, double angle) in new[] { (74.0, -28 + wobble), (126, 28 - wobble) })
        {
            dc.PushTransform(new TranslateTransform(x, 32));
            dc.PushTransform(new RotateTransform(angle));
            dc.DrawEllipse(c.Brush(c.Wool), line, new Point(0, 0), 7, 20);
            dc.Pop();
            dc.Pop();
        }

        foreach ((double x, double y, double r) in new[] { (86.0, 30.0, 11.0), (100, 25, 13), (114, 30, 11), (93, 38, 10), (107, 38, 10) }) dc.DrawEllipse(c.WoolFill, line, new Point(x, y), r, r);
        dc.DrawEllipse(c.Brush(c.Face), line, new Point(100, 62), 30, 30);
        dc.DrawEllipse(c.Brush(c.Snout), line, new Point(100, 84), 22, 17);
        dc.PushOpacity(0.75);
        dc.DrawEllipse(c.Brush(c.Cheek), null, new Point(76, 73), 7.5, 5);
        dc.DrawEllipse(c.Brush(c.Cheek), null, new Point(124, 73), 7.5, 5);
        dc.Pop();
        bool blissful = singing && state.Level > 0.15;   // it sings with its eyes closed in bliss
        foreach (double x in new[] { 86.0, 114 })
        {
            if (blissful)
            {
                Pen lash = new(c.Brush(c.Line), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, lash, Geometry.Parse(string.Create(CultureInfo.InvariantCulture, $"M{x - 7} 57 Q{x} 63 {x + 7} 57")));
                continue;
            }

            dc.DrawEllipse(Brushes.White, c.Pen(1.8), new Point(x, 57), 7.5, 8);
            dc.DrawEllipse(c.Brush(c.Pupil), null, new Point(x, 59), 4.4, 4.4);
            dc.DrawEllipse(Brushes.White, null, new Point(x + 1.6, 57.4), 1.5, 1.5);
            double low = 48 + (0.42 * 18);   // a soft, heavy upper lid: calm
            string lid = string.Create(CultureInfo.InvariantCulture, $"M{x - 9} 47 L{x + 9} 47 L{x + 9} {low - 4:0.#} Q{x} {low + 2:0.#} {x - 9} {low - 4:0.#} Z");
            dc.DrawGeometry(c.Brush(c.Face), c.Pen(1.8), Geometry.Parse(lid));
        }

        dc.DrawGeometry(null, c.Pen(1.8), Geometry.Parse("M94 78 q3 2 6 0 q3 2 6 0"));   // the nose
        // the flowers in the tuft of the holy llama
        foreach ((double x, double y) in flowers ? new[] { (80.0, 30.0), (121, 34) } : [])
        {
            for (int p = 0; p < 5; p++)
            {
                double a = p / 5.0 * 2 * Math.PI;
                dc.DrawEllipse(c.Brush(c.Flower), c.Pen(1), new Point(x + (Math.Cos(a) * 3.6), y + (Math.Sin(a) * 3.6)), 2.8, 2.8);
            }

            dc.DrawEllipse(c.Brush(Color.FromRgb(0xFF, 0xD3, 0x4D)), null, new Point(x, y), 2, 2);
        }

        // headphones: it is a musician
        Geometry band = Geometry.Parse("M70 58 C68 14 132 14 130 58");
        dc.DrawGeometry(null, new Pen(c.Brush(c.Phones), 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, band);
        dc.DrawGeometry(null, new Pen(c.NeonFill, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, band);
        foreach (double x in new[] { 64.0, 126 }) dc.DrawRoundedRectangle(c.NeonFill, new Pen(c.Brush(c.Phones), 2), new Rect(x, 48, 11, 20), 5, 5);

        if (!singing)
        {
            dc.DrawGeometry(null, new Pen(c.Brush(c.Line), 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M92 90 Q100 96 108 90"));   // a content smile
            return;
        }

        // the mouth: the vowel gives the shape, mouth and level how far it opens
        double open = Math.Max(0.08, Math.Min(1, state.Mouth * (0.4 + (state.Level * 0.9))));
        double w = MouthWidthAt(state.Vowel) * (0.7 + (open * 0.4)), h = Math.Max(1.5, MouthHeightAt(state.Vowel) * open);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x5A, 0x2B, 0x2B)), line, new Point(100, 90 + (h * 0.4)), w, h);
        if (h > 4) dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE7, 0x7F, 0x86)), null, new Point(100, 90 + (h * 0.9)), w * 0.55, h * 0.35);
        dc.DrawRoundedRectangle(Brushes.White, c.Pen(1), new Rect(95.5, 86, 4, 6), 1, 1);
        dc.DrawRoundedRectangle(Brushes.White, c.Pen(1), new Rect(100.5, 86, 4, 6), 1, 1);
    }

    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static double Along(double[] table, double vowel)
    {
        double p = Math.Clamp(vowel, 0, 1) * 4;
        int i = Math.Min(3, (int)Math.Floor(p));
        return table[i] + ((table[i + 1] - table[i]) * (p - i));
    }

    private static Scheme SchemeOf(string? name)
    {
        string known = Known(name);
        lock (Cache)
        {
            if (!Cache.TryGetValue(known, out Scheme? scheme)) Cache[known] = scheme = new Scheme(Tables[known]);
            return scheme;
        }
    }

    /// <summary>The colours of a scheme and the frozen brushes made from them.</summary>
    private sealed class Scheme
    {
        private readonly Dictionary<Color, SolidColorBrush> brushes = [];

        public Scheme(string table)
        {
            Color[] c = [.. table.Split(' ').Take(17).Select(Hex)];
            (WoolLight, Wool, Face, Snout, Tan, Line, Hoof, Hoof2, Bead, Bead2, Cheek, Tummy, Phones, Flower, Pupil, NeonA, NeonB) =
                (c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8], c[9], c[10], c[11], c[12], c[13], c[14], c[15], c[16]);
            string glow = table.Split(' ')[17];
            Glow = glow == "-" ? null : Hex(glow);
            Glow2 = Glow is not null && table.Contains("5bcefa ff8fb5", StringComparison.Ordinal) ? Hex("5bcefa") : null;   // trans: a pink glow inside a blue one
            WoolFill = Frozen(new RadialGradientBrush(WoolLight, Wool) { GradientOrigin = new Point(0.45, 0.35), Center = new Point(0.45, 0.35), RadiusX = 0.7, RadiusY = 0.7 });
            NeckFill = Frozen(new LinearGradientBrush([new GradientStop(Wool, 0), new GradientStop(WoolLight, 0.45), new GradientStop(Wool, 1)], 0));
            NeonFill = Frozen(new LinearGradientBrush(NeonA, NeonB, 45));
        }

        public Color WoolLight { get; }

        public Color Wool { get; }

        public Color Face { get; }

        public Color Snout { get; }

        public Color Tan { get; }

        public Color Line { get; }

        public Color Hoof { get; }

        public Color Hoof2 { get; }

        public Color Bead { get; }

        public Color Bead2 { get; }

        public Color Cheek { get; }

        public Color Tummy { get; }

        public Color Phones { get; }

        public Color Flower { get; }

        public Color Pupil { get; }

        public Color NeonA { get; }

        public Color NeonB { get; }

        public Color? Glow { get; }

        public Color? Glow2 { get; }

        public Brush WoolFill { get; }

        public Brush NeckFill { get; }

        public Brush NeonFill { get; }

        public Brush Brush(Color color)
        {
            lock (brushes)
            {
                if (!brushes.TryGetValue(color, out SolidColorBrush? b)) brushes[color] = b = Frozen(new SolidColorBrush(color));
                return b;
            }
        }

        public Pen Pen(double width) => new(Brush(Line), width) { LineJoin = PenLineJoin.Round };

        private static Color Hex(string hex) => Color.FromRgb(
            byte.Parse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

        private static T Frozen<T>(T f)
            where T : Freezable
        {
            f.Freeze();
            return f;
        }
    }
}
