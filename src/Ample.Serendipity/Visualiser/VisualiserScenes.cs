namespace Ample.Serendipity;

/// <summary>
/// The scenes of the visualiser, as layouts of the same <see cref="VisualiserEngine.MarkCount"/> strokes (units: half the short side of the window, the centre is 0,0).
/// Because every scene is made of the same strokes, a change of scene is a morph: each stroke flows from its place in one scene to its place in the next, and
/// <see cref="Blend"/> does that. Scenes: 0 radial spectrum, 1 stem constellation, 2 ribbon (the future flows in from the right), 3 tunnel (rings arrive on their beat),
/// and the seven that live on the feedback (<see cref="Recipe"/>): 4 Undertow (a waveform ring in an endless swirling tunnel), 5 Prism bloom (a kaleidoscope), 6 Mirror lake
/// (a mirrored waveform and bars over rippling water), 7 Nova (starbursts and orbiting beads) 8 Lattice (a four-way mirrored grid of pulsing dots),
/// 9 Starlane (zoom streaks with a warm and a cool waveform) and 10 Twin tides (a warm and a cool waveform ring).
/// </summary>
public static class VisualiserScenes
{
    /// <summary>The names of the scenes.</summary>
    public static readonly string[] Names = ["Radial spectrum", "Stem constellation", "Ribbon", "Tunnel", "Undertow", "Prism bloom", "Mirror lake", "Nova", "Lattice", "Starlane", "Twin tides"];

    private static readonly FeedbackRecipe[] Recipes = MakeRecipes();

    private const int Spokes = 128;

    /// <summary>Fills the strokes of one scene.</summary>
    /// <param name="scene">The scene number.</param>
    /// <param name="e">The stage.</param>
    /// <param name="marks">The strokes (<see cref="VisualiserEngine.MarkCount"/> of them).</param>
    public static void Fill(int scene, VisualiserEngine e, Mark[] marks)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(marks);
        Array.Clear(marks);
        SceneRegistry.Get(scene).Draw(new SceneFrame(e), new DrawList(marks));   // every scene, built in or not, draws through the registry
    }

    /// <summary>Fills the strokes of a built-in scene (what the registry's built-in entries call).</summary>
    /// <param name="scene">The scene number.</param>
    /// <param name="e">The stage.</param>
    /// <param name="marks">The strokes, already cleared.</param>
    internal static void FillBuiltIn(int scene, VisualiserEngine e, Mark[] marks)
    {
        switch (((scene % Names.Length) + Names.Length) % Names.Length)
        {
            case 0: Radial(e, marks); break;
            case 1: Constellation(e, marks); break;
            case 2: Ribbon(e, marks); break;
            case 3: Tunnel(e, marks); break;
            case 4: Undertow(e, marks); break;
            case 5: Prism(e, marks); break;
            case 6: Lake(e, marks); break;
            case 7: Nova(e, marks); break;
            case 8: Lattice(e, marks); break;
            case 9: Starlane(e, marks); break;
            default: TwinTides(e, marks); break;
        }
    }

    /// <summary>Gets how the feedback behaves in a scene, with the trails choice of the settings applied (off: no feedback picture, the shapes only on top).</summary>
    /// <param name="scene">The scene number.</param>
    /// <param name="options">The settings.</param>
    /// <returns>The recipe.</returns>
    public static FeedbackRecipe Recipe(int scene, VisualiserSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        FeedbackRecipe r = Recipe(scene);
        if (options.TrailsFor(scene)) return r;
        r.Inject = 0f;
        r.Opacity = 0f;
        r.Crisp = 1f;
        return r;
    }

    /// <summary>Gets the look of a scene in this frame (its recipe with the trails choice applied, and its warp, composite and vertex function when it gives them).</summary>
    /// <param name="scene">The scene number.</param>
    /// <param name="e">The stage.</param>
    /// <param name="look">The look to fill.</param>
    internal static void Look(int scene, VisualiserEngine e, ref SceneLook look)
    {
        SceneRegistry.Get(scene).Look(new SceneFrame(e), ref look);
        if (e.Options.TrailsFor(scene)) return;
        look.Recipe.Inject = 0f;
        look.Recipe.Opacity = 0f;
        look.Recipe.Crisp = 1f;
    }

    /// <summary>Gets how the feedback behaves in a scene.</summary>
    /// <param name="scene">The scene number.</param>
    /// <returns>The recipe.</returns>
    public static FeedbackRecipe Recipe(int scene)
    {
        SceneLook look = default;
        SceneRegistry.Get(scene).Look(SceneFrame.None, ref look);
        return look.Recipe;
    }

    /// <summary>Gets the recipe of a built-in scene.</summary>
    /// <param name="scene">The scene number.</param>
    /// <returns>The recipe.</returns>
    internal static FeedbackRecipe BuiltInRecipe(int scene) => Recipes[((scene % Names.Length) + Names.Length) % Names.Length];

    /// <summary>
    /// Mixes two scenes into the strokes to draw: each stroke leaves its place a little after the one before it, so the change flows like a wave, and it takes a curved path.
    /// </summary>
    /// <param name="from">The scene that goes.</param>
    /// <param name="to">The scene that comes.</param>
    /// <param name="progress">The eased progress, 0..1.</param>
    /// <param name="into">The result.</param>
    public static void Blend(Mark[] from, Mark[] to, double progress, Mark[] into)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(into);
        int n = Math.Min(into.Length, Math.Min(from.Length, to.Length));
        for (int i = 0; i < n; i++)
        {
            double lag = 0.35 * i / Math.Max(1, n - 1);
            double raw = Math.Clamp(((progress * (1 + 0.35)) - lag) / 1.0, 0, 1);
            float t = (float)(raw * raw * (3 - (2 * raw)));
            Mark a = from[i], b = to[i];
            float dx = ((b.X0 + b.X1) - (a.X0 + a.X1)) / 2f, dy = ((b.Y0 + b.Y1) - (a.Y0 + a.Y1)) / 2f;
            float bow = (float)Math.Sin(Math.PI * t) * 0.22f;
            float ox = -dy * bow, oy = dx * bow;
            into[i] = new Mark
            {
                X0 = Lerp(a.X0, b.X0, t) + ox,
                Y0 = Lerp(a.Y0, b.Y0, t) + oy,
                X1 = Lerp(a.X1, b.X1, t) + ox,
                Y1 = Lerp(a.Y1, b.Y1, t) + oy,
                Width = Lerp(a.Width, b.Width, t),
                Alpha = Lerp(a.Alpha, b.Alpha, t),
                R = Lerp(a.R, b.R, t),
                G = Lerp(a.G, b.G, t),
                B = Lerp(a.B, b.B, t),
                Layer = t < 0.5f ? a.Layer : b.Layer,
                Blend = t < 0.5f ? a.Blend : b.Blend,
            };
        }
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    private static void Colour(ref Mark m, uint rgb, float lift = 0f)
    {
        m.R = Math.Min(1f, (((rgb >> 16) & 0xFF) / 255f) + lift);
        m.G = Math.Min(1f, (((rgb >> 8) & 0xFF) / 255f) + lift);
        m.B = Math.Min(1f, ((rgb & 0xFF) / 255f) + lift);
    }

    private static readonly StemState NoStem = new() { Name = "mix", Colour = 0x9B6BFF };

    // before the first frame there is no stem yet: a neutral one keeps every scene drawable
    private static StemState StemOf(VisualiserEngine e, int i, int count) =>
        e.Stems.Count == 0 ? NoStem : e.Stems[Math.Min(e.Stems.Count - 1, i * e.Stems.Count / count)];

    private static float Band(VisualiserEngine e, double x)
    {
        if (e.Bands is not { Length: > 0 } b) return 0f;
        double p = Math.Clamp(x, 0, 1) * (b.Length - 1);
        int i = (int)p;
        return b[i] + ((b[Math.Min(b.Length - 1, i + 1)] - b[i]) * (float)(p - i));
    }

    private static void Radial(VisualiserEngine e, Mark[] m)
    {
        float core = 0.3f + (0.05f * e.Buildup) + (0.02f * e.EnergyNow);
        for (int i = 0; i < Spokes; i++)
        {
            StemState s = StemOf(e, i, Spokes);
            double a = (2 * Math.PI * i / Spokes) - (Math.PI / 2);
            float band = Band(e, i < Spokes / 2 ? i / (Spokes / 2.0) : (Spokes - i) / (Spokes / 2.0));   // mirrored: the low end at the top
            float h = 0.03f + (0.4f * ((s.Level * (e.Bands is null ? 1f : 0.55f)) + (band * 0.45f))) + (0.08f * s.Flash);
            m[i] = new Mark
            {
                X0 = (float)Math.Cos(a) * core,
                Y0 = (float)Math.Sin(a) * core,
                X1 = (float)Math.Cos(a) * (core + h),
                Y1 = (float)Math.Sin(a) * (core + h),
                Width = 0.012f,
                Alpha = Math.Min(1f, 0.35f + (h * 1.6f)),
            };
            Colour(ref m[i], s.Colour, s.Flash * 0.3f);
        }

        float ring = Lerp(0.98f, core + 0.02f, e.RingProgress);   // the ring that closes in on the next hit
        for (int j = 0; j < 32; j++)
        {
            double a0 = 2 * Math.PI * j / 32, a1 = a0 + (2 * Math.PI / 32 * 0.8);
            m[Spokes + j] = new Mark
            {
                X0 = (float)Math.Cos(a0) * ring,
                Y0 = (float)Math.Sin(a0) * ring,
                X1 = (float)Math.Cos(a1) * ring,
                Y1 = (float)Math.Sin(a1) * ring,
                Width = 0.006f,
                Alpha = e.RingProgress > 0.02f ? 0.15f + (0.8f * e.RingProgress) : 0f,
            };
            Colour(ref m[Spokes + j], e.RingColour);
        }
    }

    private static void Constellation(VisualiserEngine e, Mark[] m)
    {
        int n = Math.Min(e.Stems.Count, VisualiserEngine.MaxStems);
        for (int k = 0; k < VisualiserEngine.MaxStems; k++)
        {
            bool real = k < n;
            StemState? s = real ? e.Stems[k] : null;
            (float x, float y) = real ? e.Anchor(k, n == 1 ? 0f : 0.55f) : (0f, 0f);
            float size = real ? 0.05f + (0.1f * s!.Level) + (0.04f * s.Flash) : 0f;
            m[Spokes + k] = new Mark { X0 = x, Y0 = y, X1 = x, Y1 = y, Width = size * 2, Alpha = real ? 0.55f + (0.45f * s!.Level) : 0f };
            if (real) Colour(ref m[Spokes + k], s!.Colour, s.Flash * 0.4f);
            for (int j = 0; j < 8; j++)
            {
                float radius = real ? Lerp(0.2f, size + 0.015f, s!.Anticipation) : 0f;   // the ring around an orb closes in just before its next hit
                double a0 = (2 * Math.PI * j / 8) + (e.Wall * 0.4), a1 = a0 + (2 * Math.PI / 8 * 0.7);
                m[(k * 8) + j] = new Mark
                {
                    X0 = x + ((float)Math.Cos(a0) * radius),
                    Y0 = y + ((float)Math.Sin(a0) * radius),
                    X1 = x + ((float)Math.Cos(a1) * radius),
                    Y1 = y + ((float)Math.Sin(a1) * radius),
                    Width = 0.006f,
                    Alpha = real ? 0.12f + (0.75f * s!.Anticipation) : 0f,
                };
                if (real) Colour(ref m[(k * 8) + j], s!.Colour, 0.2f);
            }

            (float lx, float ly) = (real ? x : 0f, real ? y : 0f);
            m[Spokes + 16 + k] = new Mark { X0 = 0, Y0 = 0, X1 = lx, Y1 = ly, Width = 0.003f, Alpha = real ? 0.06f + (0.3f * s!.Level) : 0f };
            if (real) Colour(ref m[Spokes + 16 + k], s!.Colour);
        }
    }

    private static (float X, float Y, float Energy) RibbonPoint(VisualiserEngine e, int i, int steps)
    {
        float f = i / (float)steps;
        float x = -0.9f + (1.8f * f);
        float energy = e.EnergyAt((f - 0.5) * 3.0);   // the middle is now; the right is the next 1.5 seconds
        float y = (float)Math.Sin((x * 14) + (e.Wall * 2.5)) * energy * 0.45f;
        return (x, y, energy);
    }

    private static void Ribbon(VisualiserEngine e, Mark[] m)
    {
        for (int i = 0; i < Spokes; i++)
        {
            (float x0, float y0, float en) = RibbonPoint(e, i, Spokes);
            (float x1, float y1, _) = RibbonPoint(e, i + 1, Spokes);
            StemState s = StemOf(e, i, Spokes);
            m[i] = new Mark { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Width = 0.008f + (0.03f * en), Alpha = 0.35f + (0.65f * en) };
            Colour(ref m[i], s.Colour, en * 0.2f);
        }

        for (int j = 0; j < 32; j++)
        {
            (float x0, float y0, float en) = RibbonPoint(e, j * 4, Spokes);
            (float x1, float y1, _) = RibbonPoint(e, (j * 4) + 4, Spokes);
            StemState s = StemOf(e, j, 32);
            m[Spokes + j] = new Mark { X0 = x0, Y0 = -y0 * 0.5f, X1 = x1, Y1 = -y1 * 0.5f, Width = 0.006f, Alpha = 0.15f + (0.3f * en) };
            Colour(ref m[Spokes + j], s.Colour);
        }
    }

    private static void Tunnel(VisualiserEngine e, Mark[] m)
    {
        const double grid = 0.125;
        long first = (long)Math.Floor(e.Clock / grid) + 1;
        for (int r = 0; r < 8; r++)
        {
            long ring = first + r;
            double tau = (ring * grid) - e.Clock;   // seconds until this ring reaches the viewer: what is drawn on it is what is heard then
            float energy = e.EnergyAt(tau);
            float near = (float)Math.Pow(1 - Math.Clamp(tau, 0, 1), 1.7);
            float radius = 0.08f + (0.9f * near);
            float fade = (float)(Math.Clamp((1 - tau) / 0.1, 0, 1) * Math.Clamp(tau / 0.08, 0, 1));
            int slot = (int)(((ring % 8) + 8) % 8);
            for (int s = 0; s < 16; s++)
            {
                double a0 = (2 * Math.PI * s / 16) + (ring * 0.09) + (e.Wall * 0.1), a1 = a0 + (2 * Math.PI / 16 * 0.85);
                int at = (slot * 16) + s;
                m[at] = new Mark
                {
                    X0 = (float)Math.Cos(a0) * radius,
                    Y0 = (float)Math.Sin(a0) * radius,
                    X1 = (float)Math.Cos(a1) * radius,
                    Y1 = (float)Math.Sin(a1) * radius,
                    Width = (0.004f + (0.025f * energy)) * (0.4f + radius),
                    Alpha = (0.12f + (0.88f * energy)) * (1 - (float)(tau * 0.5)) * fade,
                };
                Colour(ref m[at], StemOf(e, s, 16).Colour, energy * 0.25f);
            }
        }

        for (int i = 0; i < 32; i++)
        {
            double a = 2 * Math.PI * i / 32;
            float len = 0.06f + (0.3f * e.EnergyNow);
            m[Spokes + i] = new Mark
            {
                X0 = (float)Math.Cos(a) * 0.05f,
                Y0 = (float)Math.Sin(a) * 0.05f,
                X1 = (float)Math.Cos(a) * (0.05f + len),
                Y1 = (float)Math.Sin(a) * (0.05f + len),
                Width = 0.005f,
                Alpha = 0.15f + (0.4f * e.EnergyNow),
            };
            Colour(ref m[Spokes + i], StemOf(e, i, 32).Colour);
        }
    }
    private static FeedbackRecipe[] MakeRecipes()
    {
        // every recipe starts from a full picture: long persistence, additive strokes, a coloured border that the warp pulls inwards, an echo, bloom and an overbright display
        FeedbackRecipe full = new()
        {
            Inject = 1f,
            Opacity = 1f,
            Crisp = 0.4f,
            Decay = 0.975f,
            Overbright = 1.8f,
            EchoAlpha = 0.35f,
            EchoZoom = 1.04f,
            BloomThreshold = 0.4f,
            BloomGain = 0.9f,
            Noise = 3f,
            Border = 0.9f,
            ZoomExp = 1f,
            WarpFreq = 5f,
            WarpSpeed = 0.8f,
            TileSides = 5,
            TileZoom = 0.55f,
            Segments = 6,
        };
        FeedbackRecipe[] r = new FeedbackRecipe[Names.Length];
        // the four first scenes keep their sharp strokes on top and get the same full feedback underneath
        FeedbackRecipe soft = full;
        soft.Crisp = 1f;
        soft.Overbright = 1.7f;
        soft.ZoomRate = 1.6f;
        soft.KickZoom = 2f;
        soft.BuildZoom = 3f;
        soft.ImpactZoom = 3f;
        soft.ZoomExp = 1.1f;
        soft.Spin = 0.05f;
        soft.BassSpin = 0.3f;
        soft.Warp = 0.004f;
        soft.WarpMid = 0.008f;
        soft.HueRate = 0.12f;
        soft.HueEnergy = 0.4f;
        soft.Dashes = 0.3f;
        for (int i = 0; i < 4; i++) r[i] = soft;
        r[4] = full;
        r[4].ZoomRate = 1.5f;
        r[4].KickZoom = 3.5f;
        r[4].BassZoom = 1f;
        r[4].BuildZoom = 5f;
        r[4].ImpactZoom = 4f;
        r[4].ZoomExp = 1.15f;
        r[4].Spin = 0.1f;
        r[4].BassSpin = 0.9f;
        r[4].BuildSpin = 1.5f;
        r[4].Swirl = 0.12f;
        r[4].BassSwirl = 0.8f;
        r[4].SnareRipple = 0.02f;
        r[4].RippleFreq = 9f;
        r[4].RippleSpeed = 4f;
        r[4].Warp = 0.004f;
        r[4].WarpMid = 0.01f;
        r[4].CentreWander = 0.04f;
        r[4].HueRate = 0.35f;
        r[4].HueEnergy = 0.8f;
        r[4].Chroma = 0.004f;
        r[4].HighChroma = 0.012f;
        r[4].Tile = 0.5f;
        r[5] = full;
        r[5].Mirror = MirrorMode.Kaleidoscope;
        r[5].ZoomRate = 1.3f;
        r[5].KickZoom = 2.5f;
        r[5].BassZoom = 0.8f;
        r[5].BuildZoom = 3f;
        r[5].ImpactZoom = 3f;
        r[5].Spin = 0.25f;
        r[5].BassSpin = 0.7f;
        r[5].BuildSpin = 1.2f;
        r[5].Swirl = 0.1f;
        r[5].BassSwirl = 0.6f;
        r[5].SnareRipple = 0.035f;
        r[5].RippleFreq = 10f;
        r[5].RippleSpeed = 5f;
        r[5].HueRate = 0.5f;
        r[5].HueEnergy = 0.6f;
        r[5].Chroma = 0.003f;
        r[5].HighChroma = 0.01f;
        r[5].EchoFlip = EchoFlip.X;
        r[5].Tile = 0.4f;
        r[5].TileSides = 6;
        r[6] = full;
        r[6].Mirror = MirrorMode.Vertical;
        r[6].ZoomRate = 1.12f;
        r[6].KickZoom = 1.5f;
        r[6].BuildZoom = 2f;
        r[6].ImpactZoom = 2f;
        r[6].DriftY = -0.08f;
        r[6].BassSwirl = 0.2f;
        r[6].SnareRipple = 0.05f;
        r[6].RippleBase = 0.004f;
        r[6].RippleFreq = 12f;
        r[6].RippleSpeed = 3f;
        r[6].Warp = 0.008f;
        r[6].WarpMid = 0.01f;
        r[6].Wander = 0.04f;
        r[6].HueRate = 0.12f;
        r[6].HueEnergy = 0.4f;
        r[6].Chroma = 0.002f;
        r[6].HighChroma = 0.008f;
        r[6].EchoFlip = EchoFlip.Y;
        r[6].EchoAlpha = 0.4f;
        r[6].Dashes = 0.5f;
        r[6].Tile = 0.35f;
        r[6].TileSides = 4;
        r[7] = full;
        r[7].ZoomRate = 1.7f;
        r[7].KickZoom = 4.5f;
        r[7].BassZoom = 1f;
        r[7].BuildZoom = 4f;
        r[7].ImpactZoom = 5f;
        r[7].ZoomExp = 1.2f;
        r[7].Spin = 0.05f;
        r[7].BassSpin = 0.5f;
        r[7].BuildSpin = 1f;
        r[7].Swirl = 0.1f;
        r[7].BassSwirl = 1f;
        r[7].SnareRipple = 0.03f;
        r[7].RippleFreq = 8f;
        r[7].RippleSpeed = 6f;
        r[7].Wander = 0.05f;
        r[7].HueRate = 0.6f;
        r[7].HueEnergy = 1f;
        r[7].Chroma = 0.006f;
        r[7].HighChroma = 0.015f;
        r[7].EchoFlip = EchoFlip.XY;
        r[7].EchoAlpha = 0.3f;
        r[7].Dashes = 0.6f;
        r[7].Tile = 0.45f;
        r[7].TileSides = 3;
        r[8] = full;
        r[8].Mirror = MirrorMode.Quad;
        r[8].ZoomRate = 1.25f;
        r[8].KickZoom = 2.5f;
        r[8].BuildZoom = 3f;
        r[8].ImpactZoom = 3f;
        r[8].Spin = 0.08f;
        r[8].BassSpin = 0.4f;
        r[8].SnareRipple = 0.06f;
        r[8].RippleFreq = 11f;
        r[8].RippleSpeed = 4f;
        r[8].HueRate = 0.3f;
        r[8].HueEnergy = 0.5f;
        r[8].Chroma = 0.003f;
        r[8].HighChroma = 0.01f;
        r[8].EchoFlip = EchoFlip.X;
        r[8].Dashes = 0.4f;
        r[8].Tile = 0.4f;
        r[8].TileSides = 4;
        // the two that follow the look of radial zoom streaks with additive waveforms in two colours, an echo and bloom
        r[9] = full;
        r[9].Decay = 0.98f;
        r[9].ZoomRate = 1.9f;
        r[9].KickZoom = 3f;
        r[9].BassZoom = 1.2f;
        r[9].BuildZoom = 4f;
        r[9].ImpactZoom = 3f;
        r[9].ZoomExp = 1.25f;
        r[9].Spin = 0.04f;
        r[9].BassSpin = 0.3f;
        r[9].BuildSpin = 1f;
        r[9].Swirl = 0.05f;
        r[9].BassSwirl = 0.4f;
        r[9].SnareRipple = 0.02f;
        r[9].RippleFreq = 7f;
        r[9].RippleSpeed = 3f;
        r[9].Warp = 0.005f;
        r[9].WarpMid = 0.012f;
        r[9].CentreWander = 0.05f;
        r[9].HueRate = 0.05f;
        r[9].HueEnergy = 0.15f;
        r[9].Chroma = 0.004f;
        r[9].HighChroma = 0.01f;
        r[9].EchoAlpha = 0.35f;
        r[9].EchoZoom = 1.03f;
        r[9].BloomGain = 1.2f;
        r[9].BloomThreshold = 0.3f;
        r[9].Noise = 4f;
        r[9].Border = 1f;
        r[10] = full;
        r[10].ZoomRate = 1.45f;
        r[10].KickZoom = 3f;
        r[10].BassZoom = 1f;
        r[10].BuildZoom = 4f;
        r[10].ImpactZoom = 3f;
        r[10].ZoomExp = 1.1f;
        r[10].Spin = 0.15f;
        r[10].BassSpin = 0.6f;
        r[10].BuildSpin = 1.2f;
        r[10].Swirl = 0.15f;
        r[10].BassSwirl = 0.7f;
        r[10].SnareRipple = 0.03f;
        r[10].RippleFreq = 9f;
        r[10].RippleSpeed = 5f;
        r[10].Warp = 0.006f;
        r[10].WarpMid = 0.01f;
        r[10].CentreWander = 0.03f;
        r[10].HueRate = 0.1f;
        r[10].HueEnergy = 0.3f;
        r[10].Chroma = 0.005f;
        r[10].HighChroma = 0.012f;
        r[10].EchoFlip = EchoFlip.XY;
        r[10].EchoZoom = 1.06f;
        r[10].EchoAlpha = 0.4f;
        r[10].Tile = 0.5f;
        r[10].TileSides = 7;
        return r;
    }

    private static void Stroke(ref Mark m, float x0, float y0, float x1, float y1, float width, float alpha, uint rgb, float lift = 0f)
    {
        m.X0 = x0;
        m.Y0 = y0;
        m.X1 = x1;
        m.Y1 = y1;
        m.Width = width;
        m.Alpha = Math.Clamp(alpha, 0f, 1f);
        Colour(ref m, rgb, lift);
    }

    // a fixed number between 0 and 1 for a place in a scene (rays of different length that stay where they are)
    private static float Scatter(int i)
    {
        uint h = (uint)i * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return (h & 0xFFFF) / 65535f;
    }

    // a waveform ring in the middle of an endless swirling tunnel: the kick pushes the tunnel on, the bass turns it
    private static void Undertow(VisualiserEngine e, Mark[] m)
    {
        const int ring = 96;
        float kick = e.Signals.Kick, bass = e.Signals.Bass;
        float radius = 0.26f + (0.05f * bass) + (0.07f * e.Buildup);
        (float X, float Y) At(int i)
        {
            double a = (2 * Math.PI * (i % ring) / ring) - (Math.PI / 2);
            float r = radius + (0.2f * e.WaveAt((i % ring) / (double)ring)) + (0.06f * kick);
            return ((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
        }

        for (int i = 0; i < ring; i++)
        {
            (float x0, float y0) = At(i);
            (float x1, float y1) = At(i + 1);
            StemState s = StemOf(e, i, ring);
            Stroke(ref m[i], x0, y0, x1, y1, 0.012f + (0.014f * s.Level), 0.6f + (0.4f * s.Level), s.Colour, 0.15f + (0.3f * kick));
        }

        for (int j = 0; j < 32; j++)
        {
            double a = (2 * Math.PI * j / 32) + (e.Wall * 0.3);
            float len = 0.1f + (0.14f * kick) + (0.05f * e.EnergyNow);
            Stroke(ref m[ring + j], (float)Math.Cos(a) * 0.1f, (float)Math.Sin(a) * 0.1f, (float)Math.Cos(a) * (0.1f + len), (float)Math.Sin(a) * (0.1f + len), 0.007f,
                0.1f + (0.4f * kick), StemOf(e, j, 32).Colour, 0.3f);
        }

        for (int k = 0; k < 16; k++)
        {
            StemState s = StemOf(e, k, 16);
            double a = (e.Wall * (0.5 + (k * 0.07))) + (k * 0.9);
            float r = 0.55f + (0.12f * s.Level) + (0.1f * ((k % 3) - 1));
            float x = (float)Math.Cos(a) * r, y = (float)Math.Sin(a) * r;
            Stroke(ref m[ring + 32 + k], x, y, x, y, 0.03f + (0.05f * s.Level), 0.35f + (0.65f * s.Level), s.Colour, s.Flash * 0.4f);
        }
    }

    // a kaleidoscope: bars of the spectrum in six wedges, a many-sided shape that follows the waveform, and the stems orbiting round it
    private static void Prism(VisualiserEngine e, Mark[] m)
    {
        const int wedges = 6, bars = 16;
        float kick = e.Signals.Kick;
        for (int w = 0; w < wedges; w++)
        {
            for (int b = 0; b < bars; b++)
            {
                float spread = (b - ((bars - 1) / 2f)) / bars;
                double a = (w * 2 * Math.PI / wedges) + (spread * 2 * Math.PI / wedges * 0.9) + (e.Wall * 0.05);
                float f = Math.Abs(b - ((bars - 1) / 2f)) / ((bars - 1) / 2f);   // the low end in the middle of the wedge
                float h = 0.03f + (0.5f * e.SpectrumAt(f) * (0.7f + (0.3f * kick)));
                StemState s = StemOf(e, b, bars);
                Stroke(ref m[(w * bars) + b], (float)Math.Cos(a) * 0.12f, (float)Math.Sin(a) * 0.12f, (float)Math.Cos(a) * (0.12f + h), (float)Math.Sin(a) * (0.12f + h), 0.014f,
                    0.4f + (h * 1.2f), s.Colour, s.Flash * 0.3f);
            }
        }

        const int sides = 48, first = wedges * bars;
        (float X, float Y) Corner(int i)
        {
            double a = 2 * Math.PI * (i % sides) / sides;
            float r = 0.66f + (0.12f * e.WaveAt((i % sides) / (double)sides)) + (0.07f * kick);
            return ((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
        }

        for (int i = 0; i < sides; i++)
        {
            (float x0, float y0) = Corner(i);
            (float x1, float y1) = Corner(i + 1);
            Stroke(ref m[first + i], x0, y0, x1, y1, 0.008f + (0.012f * e.EnergyNow), 0.5f + (0.4f * e.EnergyNow), FeedbackColour.Spectrum((i / (double)sides) + (e.Wall * 0.05)), 0f);
        }

        for (int k = 0; k < 16; k++)
        {
            StemState s = StemOf(e, k, 16);
            double a = (2 * Math.PI * k / 16) + (e.Wall * 0.2);
            float x = (float)Math.Cos(a) * 0.86f, y = (float)Math.Sin(a) * 0.86f;
            Stroke(ref m[first + sides + k], x, y, x, y, 0.025f + (0.05f * s.Level) + (0.03f * s.Flash), 0.3f + (0.7f * s.Level), s.Colour, 0.2f);
        }
    }

    // the waveform runs across the screen and is mirrored on the water line; bars stand on it; the snare sends ripples through it
    private static void Lake(VisualiserEngine e, Mark[] m)
    {
        const int line = 64, bars = 32;
        float kick = e.Signals.Kick;
        for (int i = 0; i < line; i++)
        {
            float f0 = i / (float)line, f1 = (i + 1) / (float)line;
            float x0 = -1.7f + (3.4f * f0), x1 = -1.7f + (3.4f * f1);
            float y0 = e.WaveAt(f0) * (0.3f + (0.1f * kick)), y1 = e.WaveAt(f1) * (0.3f + (0.1f * kick));
            StemState s = StemOf(e, i, line);
            float w = 0.012f + (0.02f * e.EnergyNow);
            float a = 0.55f + (0.45f * s.Level);
            Stroke(ref m[i], x0, y0, x1, y1, w, a, s.Colour, 0.2f);
            Stroke(ref m[line + i], x0, -y0, x1, -y1, w, a * 0.6f, s.Colour, 0f);   // the reflection
        }

        for (int b = 0; b < bars; b++)
        {
            float f = (b + 0.5f) / bars;
            float x = -1.6f + (3.2f * f);
            float h = 0.03f + (0.5f * e.SpectrumAt(Math.Abs((f * 2) - 1)));
            StemState s = StemOf(e, b, bars);
            Stroke(ref m[(line * 2) + b], x, -h, x, h, 0.03f, 0.3f + (0.5f * s.Level) + (0.2f * s.Flash), s.Colour, s.Flash * 0.3f);
        }
    }

    // starbursts: rays leave the centre on each kick, the stems orbit as beads that leave trails, and a ring closes in on the next hit
    private static void Nova(VisualiserEngine e, Mark[] m)
    {
        float kick = e.Signals.Kick;
        for (int i = 0; i < 48; i++)
        {
            double a = (2 * Math.PI * i / 48) + (e.Wall * 0.15);
            float len = 0.04f + ((0.12f + (0.8f * kick) + (0.15f * e.Signals.Snare)) * (0.4f + (0.6f * Scatter(i))));
            uint colour = i % 2 == 0 ? StemOf(e, i / 2, 24).Colour : FeedbackColour.Spectrum((i / 48.0) + (e.Wall * 0.07));
            Stroke(ref m[i], (float)Math.Cos(a) * 0.08f, (float)Math.Sin(a) * 0.08f, (float)Math.Cos(a) * (0.08f + len), (float)Math.Sin(a) * (0.08f + len),
                0.007f + (0.012f * kick), 0.2f + (0.8f * kick), colour, 0.25f);
        }

        for (int k = 0; k < 16; k++)
        {
            StemState s = StemOf(e, k, 16);
            for (int j = 0; j < 3; j++)
            {
                double a = (e.Wall * (0.6 + (k * 0.17)) * (j % 2 == 0 ? 1 : -1)) + (k * 2 * Math.PI / 16) + (j * 2.1);
                float r = 0.3f + (0.14f * j) + (0.08f * s.Level);
                float x = (float)Math.Cos(a) * r, y = (float)Math.Sin(a) * r;
                Stroke(ref m[48 + (k * 3) + j], x, y, x, y, 0.02f + (0.04f * s.Level) + (0.04f * s.Flash), 0.35f + (0.65f * Math.Max(s.Level, s.Flash)), s.Colour, 0.3f * s.Flash);
            }
        }

        for (int j = 0; j < 32; j++)
        {
            double a = 2 * Math.PI * j / 32;
            float f = j < 16 ? j / 15f : (31 - j) / 15f;
            float h = 0.02f + (0.3f * e.SpectrumAt(f));
            Stroke(ref m[96 + j], (float)Math.Cos(a) * 0.82f, (float)Math.Sin(a) * 0.82f, (float)Math.Cos(a) * (0.82f + h), (float)Math.Sin(a) * (0.82f + h), 0.012f,
                0.3f + (h * 1.5f), FeedbackColour.Spectrum((j / 32.0) + 0.5 + (e.Wall * 0.04)), 0f);
        }

        float ring = Lerp(1.15f, 0.3f, e.RingProgress);
        for (int j = 0; j < 32; j++)
        {
            double a0 = 2 * Math.PI * j / 32, a1 = a0 + (2 * Math.PI / 32 * 0.8);
            Stroke(ref m[128 + j], (float)Math.Cos(a0) * ring, (float)Math.Sin(a0) * ring, (float)Math.Cos(a1) * ring, (float)Math.Sin(a1) * ring, 0.007f,
                e.RingProgress > 0.02f ? 0.15f + (0.8f * e.RingProgress) : 0f, e.RingColour);
        }
    }

    // a grid of dots that swell with the spectrum, joined by short bars, inside a ring of the waveform; the four-way mirror makes it a lattice
    private static void Lattice(VisualiserEngine e, Mark[] m)
    {
        const int n = 8;
        float kick = e.Signals.Kick;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                float x = -0.7f + (0.2f * i), y = -0.7f + (0.2f * j);
                float d = MathF.Sqrt((x * x) + (y * y)) / 1.0f;
                float spec = e.SpectrumAt(d);
                StemState s = StemOf(e, (j * n) + i, n * n);
                int at = (j * n) + i;
                Stroke(ref m[at], x, y, x, y, 0.025f + (0.08f * spec) + (0.04f * kick), 0.45f + (0.55f * spec), s.Colour, 0.15f + (0.3f * s.Flash));
                if (i < n - 1)
                {
                    Stroke(ref m[(n * n) + (j * (n - 1)) + i], x + 0.04f, y, x + 0.16f, y, 0.005f + (0.01f * spec), 0.12f + (0.5f * spec), s.Colour, 0f);
                }
            }
        }

        const int first = (n * n) + ((n - 1) * n), ring = 40;
        (float X, float Y) At(int i)
        {
            double a = 2 * Math.PI * (i % ring) / ring;
            float r = 0.92f + (0.1f * e.WaveAt((i % ring) / (double)ring)) + (0.04f * kick);
            return ((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
        }

        for (int i = 0; i < ring; i++)
        {
            (float x0, float y0) = At(i);
            (float x1, float y1) = At(i + 1);
            Stroke(ref m[first + i], x0, y0, x1, y1, 0.01f, 0.4f + (0.5f * e.EnergyNow), FeedbackColour.Spectrum((i / (double)ring) + (e.Wall * 0.06)), 0f);
        }
    }


    // two bright waveforms across the screen, a warm one and a cool one, thick and additive: the zoom turns them into streaks that run out from the centre
    private static void Starlane(VisualiserEngine e, Mark[] m)
    {
        const int line = 72;
        float kick = e.Signals.Kick;
        float amp = 0.3f + (0.2f * e.Signals.BassAtt) + (0.1f * kick);
        for (int i = 0; i < line; i++)
        {
            float f0 = i / (float)line, f1 = (i + 1) / (float)line;
            float x0 = -1.6f + (3.2f * f0), x1 = -1.6f + (3.2f * f1);
            float width = 0.012f + (0.016f * e.EnergyNow) + (0.012f * kick);
            float alpha = 0.55f + (0.45f * e.EnergyNow);
            uint warm = FeedbackColour.Spectrum(0.02 + (0.12 * f0));   // red to yellow
            uint cool = FeedbackColour.Spectrum(0.52 + (0.16 * f0));   // cyan to blue
            Stroke(ref m[i], x0, -0.13f + (e.WaveAt(f0) * amp), x1, -0.13f + (e.WaveAt(f1) * amp), width, alpha, warm, 0.15f);
            Stroke(ref m[line + i], x0, 0.13f - (e.WaveAt(1 - f0) * amp), x1, 0.13f - (e.WaveAt(1 - f1) * amp), width, alpha, cool, 0.15f);
        }

        for (int k = 0; k < 16; k++)
        {
            StemState s = StemOf(e, k, 16);
            double a = (e.Wall * (0.4 + (k * 0.05))) + (k * 0.8);
            float r = 0.5f + (0.15f * s.Level);
            float x = (float)Math.Cos(a) * r, y = (float)Math.Sin(a) * r * 0.7f;
            Stroke(ref m[(line * 2) + k], x, y, x, y, 0.03f + (0.06f * s.Level) + (0.04f * s.Flash), 0.4f + (0.6f * Math.Max(s.Level, s.Flash)), k % 2 == 0 ? 0xFFB040u : 0x40C0FFu, 0.2f);
        }
    }

    // a warm ring and a cool ring of the waveform, one inside the other, with rays between them that follow the spectrum
    private static void TwinTides(VisualiserEngine e, Mark[] m)
    {
        const int ring = 64;
        float kick = e.Signals.Kick;
        (float X, float Y) At(int i, float radius, float depth, float shift)
        {
            double a = (2 * Math.PI * (i % ring) / ring) + shift;
            float r = radius + (depth * e.WaveAt(((i + (int)(shift * 10)) % ring) / (double)ring)) + (0.05f * kick);
            return ((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
        }

        float turn = (float)(e.Wall * 0.2);
        for (int i = 0; i < ring; i++)
        {
            (float x0, float y0) = At(i, 0.36f, 0.16f, turn);
            (float x1, float y1) = At(i + 1, 0.36f, 0.16f, turn);
            Stroke(ref m[i], x0, y0, x1, y1, 0.02f + (0.025f * e.EnergyNow), 0.6f + (0.4f * e.EnergyNow), FeedbackColour.Spectrum(0.04 + (0.1 * Math.Abs((i / (double)ring) - 0.5))), 0.15f);
            (float u0, float v0) = At(i, 0.6f, 0.1f, -turn);
            (float u1, float v1) = At(i + 1, 0.6f, 0.1f, -turn);
            Stroke(ref m[ring + i], u0, v0, u1, v1, 0.02f + (0.025f * e.EnergyNow), 0.6f + (0.4f * e.EnergyNow), FeedbackColour.Spectrum(0.55 + (0.1 * Math.Abs((i / (double)ring) - 0.5))), 0.15f);
        }

        for (int j = 0; j < 32; j++)
        {
            double a = (2 * Math.PI * j / 32) + (e.Wall * 0.1);
            float f = j < 16 ? j / 15f : (31 - j) / 15f;
            float r0 = 0.36f + 0.16f, r1 = r0 + 0.02f + (0.25f * e.SpectrumAt(f));
            Stroke(ref m[(ring * 2) + j], (float)Math.Cos(a) * r0, (float)Math.Sin(a) * r0, (float)Math.Cos(a) * r1, (float)Math.Sin(a) * r1, 0.012f,
                0.3f + (0.7f * e.SpectrumAt(f)), j % 2 == 0 ? 0xFFC060u : 0x60D0FFu, 0.1f);
        }
    }
}
