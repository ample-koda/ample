namespace Ample.Serendipity;

/// <summary>What a stem does in the music, by its name: it decides which stem drives the zoom (low), the ripple (snare) and the colour shift (high).</summary>
public enum StemRole
{
    /// <summary>No known role.</summary>
    Other,

    /// <summary>Kick, bass and other low sounds.</summary>
    Low,

    /// <summary>Snare, clap and other short mid sounds.</summary>
    Snare,

    /// <summary>Hats, cymbals and other high sounds.</summary>
    High,
}

/// <summary>Finds the role of a stem from its name.</summary>
public static class StemRoles
{
    private static readonly string[] LowWords = ["kick", "bass", "sub", "808", "drum", "bd"];
    private static readonly string[] SnareWords = ["snare", "clap", "rim", "snap"];
    private static readonly string[] HighWords = ["hat", "hh", "cymbal", "shaker", "tamb", "ride", "perc"];

    /// <summary>Gets the role of a stem.</summary>
    /// <param name="name">The stem name.</param>
    /// <returns>The role.</returns>
    public static StemRole Classify(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string n = name.ToLowerInvariant();
        if (SnareWords.Any(n.Contains)) return StemRole.Snare;
        if (HighWords.Any(n.Contains)) return StemRole.High;
        if (LowWords.Any(n.Contains)) return StemRole.Low;
        return StemRole.Other;
    }
}

/// <summary>The few numbers of the music that drive the feedback, all 0..1, worked out by the engine each frame (the look-ahead is in <see cref="Buildup"/> and <see cref="Bleed"/>).</summary>
public struct FeedbackSignals
{
    /// <summary>The flash of the low stems: a short thump on each kick or bass hit.</summary>
    public float Kick;

    /// <summary>The smoothed level of the low stems.</summary>
    public float Bass;

    /// <summary>The flash of the snare-like stems.</summary>
    public float Snare;

    /// <summary>The level of the high stems.</summary>
    public float High;

    /// <summary>The level of the middle (the stems that are neither low nor high; the middle bands).</summary>
    public float Mid;

    /// <summary>The level of the highs (high stems, the top bands).</summary>
    public float Treble;

    /// <summary>The slow version of <see cref="Bass"/> (it follows over about a second): it moves the picture steadily where the fast one thumps.</summary>
    public float BassAtt;

    /// <summary>The slow version of <see cref="Mid"/>.</summary>
    public float MidAtt;

    /// <summary>The slow version of <see cref="Treble"/>.</summary>
    public float TrebleAtt;

    /// <summary>The overall energy now.</summary>
    public float Energy;

    /// <summary>The swell that builds before a big rise, seen ahead in the take.</summary>
    public float Buildup;

    /// <summary>How far the next section has bled in (the last beat before a section change).</summary>
    public float Bleed;

    /// <summary>A pulse that starts when a new section starts and fades in about a second and a half.</summary>
    public float Impact;
}

/// <summary>How the echo copy of the picture is flipped.</summary>
public enum EchoFlip
{
    /// <summary>Not flipped.</summary>
    None,

    /// <summary>Left to right.</summary>
    X,

    /// <summary>Top to bottom.</summary>
    Y,

    /// <summary>Both.</summary>
    XY,
}

/// <summary>What the display pass does with the canvas (the canvas itself is not changed by it).</summary>
public struct CompositeParams
{
    /// <summary>The brightness factor (about 1.8 to 2.0 gives the glowing look).</summary>
    public float Overbright;

    /// <summary>The alpha of the echo, 0..1.</summary>
    public float EchoAlpha;

    /// <summary>The zoom of the echo.</summary>
    public float EchoZoom;

    /// <summary>The flip of the echo.</summary>
    public EchoFlip EchoFlip;

    /// <summary>The level above which the blur adds light, 0..1.</summary>
    public float BloomThreshold;

    /// <summary>The strength of that light.</summary>
    public float BloomGain;

    /// <summary>Lifts the darks.</summary>
    public bool Brighten;

    /// <summary>Solarizes.</summary>
    public bool Solarize;

    /// <summary>Gets the display pass that changes nothing.</summary>
    public static CompositeParams Plain => new() { Overbright = 1f, EchoZoom = 1f };
}

/// <summary>How the feedback is mirrored.</summary>
public enum MirrorMode
{
    /// <summary>No symmetry.</summary>
    None,

    /// <summary>The left half is the mirror of the right half.</summary>
    Horizontal,

    /// <summary>The top half is the mirror of the bottom half.</summary>
    Vertical,

    /// <summary>All four quarters are the same.</summary>
    Quad,

    /// <summary>A kaleidoscope with a number of wedges.</summary>
    Kaleidoscope,
}

/// <summary>
/// How one scene lets the feedback behave: the rates are per second (so the look does not depend on the frame rate) and each one has a base and a part that the music adds.
/// Two recipes can be mixed (<see cref="Lerp"/>), which is what happens during a scene morph.
/// </summary>
public struct FeedbackRecipe
{
    /// <summary>How much of the strokes goes into the feedback buffer, 0..1.</summary>
    public float Inject;

    /// <summary>How visible the feedback layer is, 0..1.</summary>
    public float Opacity;

    /// <summary>How visible the sharp strokes drawn over the feedback are, 0..1.</summary>
    public float Crisp;

    /// <summary>The fraction that stays of the picture after one frame at 60 frames a second.</summary>
    public float Decay;

    /// <summary>The zoom per second (above 1 the picture flows outwards, below 1 inwards), without music.</summary>
    public float ZoomRate;

    /// <summary>The zoom per second that a full kick adds.</summary>
    public float KickZoom;

    /// <summary>The zoom per second that a full build-up adds.</summary>
    public float BuildZoom;

    /// <summary>The zoom per second that a section change adds.</summary>
    public float ImpactZoom;

    /// <summary>The rotation in radians per second without music.</summary>
    public float Spin;

    /// <summary>The rotation per second that a full bass adds.</summary>
    public float BassSpin;

    /// <summary>The rotation per second that a full build-up adds.</summary>
    public float BuildSpin;

    /// <summary>The extra turn in radians per second at the centre (falling to nothing at the edge), without music.</summary>
    public float Swirl;

    /// <summary>The extra turn at the centre that a full bass adds.</summary>
    public float BassSwirl;

    /// <summary>The height of the wave that runs out from the centre on a snare, in half short sides.</summary>
    public float SnareRipple;

    /// <summary>The ripple that is always there.</summary>
    public float RippleBase;

    /// <summary>The number of radians of the ripple per half short side (keep it below 14: the warp grid is coarse).</summary>
    public float RippleFreq;

    /// <summary>The speed of the ripple in radians per second.</summary>
    public float RippleSpeed;

    /// <summary>The slow drift, in half short sides per second.</summary>
    public float DriftX, DriftY;

    /// <summary>How far the drift wanders to and fro (half short sides per second).</summary>
    public float Wander;

    /// <summary>The hue turn in radians per second.</summary>
    public float HueRate;

    /// <summary>The hue turn that a full energy adds.</summary>
    public float HueEnergy;

    /// <summary>The chromatic shift (the red and blue layers zoom a little apart), 0..0.03.</summary>
    public float Chroma;

    /// <summary>The chromatic shift that the high stems add.</summary>
    public float HighChroma;

    /// <summary>The symmetry.</summary>
    public MirrorMode Mirror;

    /// <summary>The number of wedges of the kaleidoscope.</summary>
    public int Segments;

    /// <summary>How much the zoom differs between the centre and the edge (1: the same; above 1 the edge zooms more than the centre).</summary>
    public float ZoomExp;

    /// <summary>The height of the smooth wave field that bends the picture (half short sides).</summary>
    public float Warp;

    /// <summary>The height that the middle adds to <see cref="Warp"/>.</summary>
    public float WarpMid;

    /// <summary>The radians of the wave field per half short side.</summary>
    public float WarpFreq;

    /// <summary>The speed of the wave field in radians per second.</summary>
    public float WarpSpeed;

    /// <summary>The zoom per second that the slow bass adds.</summary>
    public float BassZoom;

    /// <summary>How far the centre of the zoom and the turn wanders, in half short sides.</summary>
    public float CentreWander;

    /// <summary>The noise that is added to every pixel each frame (grey levels, a fine texture that also keeps the dark from banding).</summary>
    public float Noise;

    /// <summary>The coloured border around the edge of the picture, 0..1 (the warp pulls it inwards, so the whole picture fills with colour).</summary>
    public float Border;

    /// <summary>The grid of dashes that show where the warp moves the picture, 0..1.</summary>
    public float Dashes;

    /// <summary>The shape that is filled with the old picture, zoomed and turned (a recursion), 0..1 (0: none).</summary>
    public float Tile;

    /// <summary>The sides of that shape.</summary>
    public int TileSides;

    /// <summary>The zoom of the old picture inside the shape.</summary>
    public float TileZoom;

    /// <summary>The turn of the old picture inside the shape, in radians.</summary>
    public float TileTurn;

    /// <summary>The overbright factor of the display (the picture is not changed, only shown brighter).</summary>
    public float Overbright;

    /// <summary>The alpha of the echo (a second copy of the picture, zoomed and perhaps flipped), 0..1.</summary>
    public float EchoAlpha;

    /// <summary>The zoom of the echo (1..1.1).</summary>
    public float EchoZoom;

    /// <summary>The flip of the echo.</summary>
    public EchoFlip EchoFlip;

    /// <summary>The level (0..1) above which the blurred picture glows.</summary>
    public float BloomThreshold;

    /// <summary>The strength of the glow.</summary>
    public float BloomGain;

    /// <summary>Lifts the darks of the display (a square root), 0 or 1.</summary>
    public float Brighten;

    /// <summary>Solarizes the display, 0 or 1 (a rare flourish).</summary>
    public float Solarize;

    /// <summary>Mixes two recipes (the symmetry is the one of the nearest).</summary>
    /// <param name="a">The recipe at 0.</param>
    /// <param name="b">The recipe at 1.</param>
    /// <param name="t">The mix, 0..1.</param>
    /// <returns>The mix.</returns>
    public static FeedbackRecipe Lerp(in FeedbackRecipe a, in FeedbackRecipe b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        FeedbackRecipe n = t < 0.5f ? a : b;   // the symmetry cannot be halfway
        n.Inject = L(a.Inject, b.Inject, t);
        n.Opacity = L(a.Opacity, b.Opacity, t);
        n.Crisp = L(a.Crisp, b.Crisp, t);
        n.Decay = L(a.Decay, b.Decay, t);
        n.ZoomRate = L(a.ZoomRate, b.ZoomRate, t);
        n.KickZoom = L(a.KickZoom, b.KickZoom, t);
        n.BuildZoom = L(a.BuildZoom, b.BuildZoom, t);
        n.ImpactZoom = L(a.ImpactZoom, b.ImpactZoom, t);
        n.Spin = L(a.Spin, b.Spin, t);
        n.BassSpin = L(a.BassSpin, b.BassSpin, t);
        n.BuildSpin = L(a.BuildSpin, b.BuildSpin, t);
        n.Swirl = L(a.Swirl, b.Swirl, t);
        n.BassSwirl = L(a.BassSwirl, b.BassSwirl, t);
        n.SnareRipple = L(a.SnareRipple, b.SnareRipple, t);
        n.RippleBase = L(a.RippleBase, b.RippleBase, t);
        n.RippleFreq = L(a.RippleFreq, b.RippleFreq, t);
        n.RippleSpeed = L(a.RippleSpeed, b.RippleSpeed, t);
        n.DriftX = L(a.DriftX, b.DriftX, t);
        n.DriftY = L(a.DriftY, b.DriftY, t);
        n.Wander = L(a.Wander, b.Wander, t);
        n.HueRate = L(a.HueRate, b.HueRate, t);
        n.HueEnergy = L(a.HueEnergy, b.HueEnergy, t);
        n.Chroma = L(a.Chroma, b.Chroma, t);
        n.HighChroma = L(a.HighChroma, b.HighChroma, t);
        n.ZoomExp = L(a.ZoomExp, b.ZoomExp, t);
        n.Warp = L(a.Warp, b.Warp, t);
        n.WarpMid = L(a.WarpMid, b.WarpMid, t);
        n.WarpFreq = L(a.WarpFreq, b.WarpFreq, t);
        n.WarpSpeed = L(a.WarpSpeed, b.WarpSpeed, t);
        n.BassZoom = L(a.BassZoom, b.BassZoom, t);
        n.CentreWander = L(a.CentreWander, b.CentreWander, t);
        n.Noise = L(a.Noise, b.Noise, t);
        n.Border = L(a.Border, b.Border, t);
        n.Dashes = L(a.Dashes, b.Dashes, t);
        n.Tile = L(a.Tile, b.Tile, t);
        n.TileSides = (t < 0.5f ? a : b).TileSides;
        n.TileZoom = L(a.TileZoom, b.TileZoom, t);
        n.TileTurn = L(a.TileTurn, b.TileTurn, t);
        n.Overbright = L(a.Overbright, b.Overbright, t);
        n.EchoAlpha = L(a.EchoAlpha, b.EchoAlpha, t);
        n.EchoZoom = L(a.EchoZoom, b.EchoZoom, t);
        n.EchoFlip = (t < 0.5f ? a : b).EchoFlip;
        n.BloomThreshold = L(a.BloomThreshold, b.BloomThreshold, t);
        n.BloomGain = L(a.BloomGain, b.BloomGain, t);
        n.Brighten = L(a.Brighten, b.Brighten, t);
        n.Solarize = L(a.Solarize, b.Solarize, t);
        return n;
    }

    private static float L(float a, float b, float t) => a + ((b - a) * t);
}

/// <summary>The warp of one frame: where each pixel of the new picture takes its colour from in the old one (see <see cref="FeedbackWarp.Source"/>). Coordinates are in half short sides.</summary>
public struct WarpParams
{
    /// <summary>The zoom of this frame (above 1: the picture grows).</summary>
    public float Zoom;

    /// <summary>The rotation of this frame in radians.</summary>
    public float Rotation;

    /// <summary>The extra turn at the centre in radians.</summary>
    public float Swirl;

    /// <summary>The height of the ripple.</summary>
    public float RippleAmp;

    /// <summary>The radians of the ripple per unit of radius.</summary>
    public float RippleFreq;

    /// <summary>The phase of the ripple.</summary>
    public float RipplePhase;

    /// <summary>The shift of this frame.</summary>
    public float DriftX, DriftY;

    /// <summary>What stays of the picture, 0..1.</summary>
    public float Decay;

    /// <summary>The hue turn of this frame in radians.</summary>
    public float Hue;

    /// <summary>The chromatic shift.</summary>
    public float Chroma;

    /// <summary>The symmetry.</summary>
    public MirrorMode Mirror;

    /// <summary>The wedges of the kaleidoscope.</summary>
    public int Segments;

    /// <summary>The centre of the zoom and the turn, in half short sides.</summary>
    public float CentreX, CentreY;

    /// <summary>How much the zoom differs between the centre and the edge (1: the same).</summary>
    public float ZoomExp;

    /// <summary>The stretch (1: none) across and down.</summary>
    public float StretchX, StretchY;

    /// <summary>The height of the smooth wave field, its radians per unit and its phase.</summary>
    public float Warp, WarpFreq, WarpPhase;

    /// <summary>The grey levels that are taken off every frame, so that the darks really reach black.</summary>
    public int Floor;

    /// <summary>The noise that is added each frame, in grey levels.</summary>
    public float Noise;

    /// <summary>A number that changes every frame (it seeds the noise).</summary>
    public int Seed;

    /// <summary>Gets the warp that changes nothing.</summary>
    public static WarpParams Identity => new() { Zoom = 1f, Decay = 1f, Segments = 6, ZoomExp = 1f, StretchX = 1f, StretchY = 1f };
}

/// <summary>The warp maths and the way the signals of the music drive it (pure: no window, no pixels).</summary>
public static class FeedbackDrive
{
    /// <summary>Works out the warp of one frame from a recipe and the music.</summary>
    /// <param name="r">The recipe.</param>
    /// <param name="s">The signals.</param>
    /// <param name="dt">Seconds since the last frame.</param>
    /// <param name="time">The clock of the stage in seconds.</param>
    /// <returns>The warp.</returns>
    public static WarpParams Compute(in FeedbackRecipe r, in FeedbackSignals s, double dt, double time)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        // the build-up and the bleed are what the look-ahead saw coming: the warp starts to swell before the drop, then the kick and the section change hit on top of it
        float ahead = Math.Clamp(s.Buildup + (0.6f * s.Bleed), 0f, 1.2f);
        double zoomRate = r.ZoomRate + (r.KickZoom * s.Kick) + (r.BassZoom * s.BassAtt) + (r.BuildZoom * ahead) + (r.ImpactZoom * s.Impact);
        double spin = r.Spin + (r.BassSpin * s.Bass) + (r.BuildSpin * ahead);
        double wander = r.Wander * Math.Sin(time * 0.37);
        double wander2 = r.Wander * Math.Cos(time * 0.29);
        return new WarpParams
        {
            Zoom = (float)Math.Pow(Math.Max(0.05, zoomRate), dt),
            Rotation = (float)(spin * dt),
            Swirl = (float)((r.Swirl + (r.BassSwirl * s.Bass) + (0.5f * r.BassSwirl * ahead)) * dt),
            RippleAmp = r.RippleBase + (r.SnareRipple * s.Snare),
            RippleFreq = Math.Min(14f, r.RippleFreq),
            RipplePhase = (float)(time * r.RippleSpeed),
            DriftX = (float)((r.DriftX + wander) * dt),
            DriftY = (float)((r.DriftY + wander2) * dt),
            Decay = (float)Math.Pow(Math.Clamp(r.Decay, 0.0, 0.999), dt * 60),
            Hue = (float)((r.HueRate + (r.HueEnergy * s.Energy)) * dt),
            Chroma = Math.Clamp(r.Chroma + (r.HighChroma * s.High), 0f, 0.03f),
            Mirror = r.Mirror,
            Segments = Math.Clamp(r.Segments, 2, 16),
            CentreX = (float)(r.CentreWander * Math.Sin((time * 0.23) + (s.TrebleAtt * 2))),
            CentreY = (float)(r.CentreWander * Math.Cos((time * 0.31) + (s.MidAtt * 2))),
            ZoomExp = r.ZoomExp <= 0.01f ? 1f : r.ZoomExp,
            StretchX = 1f + (0.02f * s.MidAtt * (float)Math.Sin(time * 0.5)),
            StretchY = 1f - (0.02f * s.MidAtt * (float)Math.Sin(time * 0.5)),
            Warp = r.Warp + (r.WarpMid * s.Mid),
            WarpFreq = Math.Min(10f, r.WarpFreq),
            WarpPhase = (float)(time * r.WarpSpeed),
            Floor = 1,
            Noise = r.Noise,
            Seed = (int)(time * 997) & 0xFFFFFF,
        };
    }

    /// <summary>Works out the display pass of one frame from a recipe and the music (a little more light on the bass and the highs).</summary>
    /// <param name="r">The recipe.</param>
    /// <param name="s">The signals.</param>
    /// <returns>The display pass.</returns>
    public static CompositeParams Composite(in FeedbackRecipe r, in FeedbackSignals s) => new()
    {
        Overbright = r.Overbright <= 0.01f ? 1f : r.Overbright,
        EchoAlpha = Math.Clamp(r.EchoAlpha, 0f, 0.9f),
        EchoZoom = r.EchoZoom <= 0.01f ? 1f : Math.Clamp(r.EchoZoom, 1f, 1.3f),
        EchoFlip = r.EchoFlip,
        BloomThreshold = Math.Clamp(r.BloomThreshold, 0f, 0.95f),
        BloomGain = r.BloomGain * (1f + (0.5f * s.Kick) + (0.4f * s.Buildup)),
        Brighten = r.Brighten > 0.5f,
        Solarize = r.Solarize > 0.5f,
    };

    /// <summary>One value after the decay: the value times the decay, less a small constant, so that dark values really reach zero and no haze stays.</summary>
    /// <param name="value">The value, 0..255.</param>
    /// <param name="decay">The decay (0.97 to 0.985).</param>
    /// <param name="floor">The levels that are taken off.</param>
    /// <returns>The new value.</returns>
    public static float Fade(float value, float decay, float floor) => Math.Max(0f, (value * decay) - floor);

    /// <summary>The factor that darkens the picture where it hardly moves (the centre of the zoom), so that the centre does not white out.</summary>
    /// <param name="displacement">How far the picture moves there, as a fraction of its width.</param>
    /// <returns>The factor, 0.97 to 1.</returns>
    public static float CentreDarken(float displacement) => 0.97f + (0.03f * Math.Clamp(displacement * 200f, 0f, 1f));

    /// <summary>
    /// Keeps the picture from going black or white: when the average brightness is low the trails last longer, when it is high they fade faster. Without this a quiet
    /// part of a song would drain the picture empty.
    /// </summary>
    /// <param name="decay">The decay the recipe asks.</param>
    /// <param name="luma">The average brightness of the picture now, 0..1.</param>
    /// <returns>The decay to use.</returns>
    public static float KeepBright(float decay, float luma)
    {
        if (luma < 0.2f) return decay + ((0.985f - decay) * Math.Clamp(1f - (luma / 0.2f), 0f, 1f) * 0.9f);
        if (luma > 0.4f) return decay - (Math.Clamp((luma - 0.4f) / 0.25f, 0f, 1f) * 0.12f);
        return decay;
    }
}

/// <summary>The warp of the picture: where a point of the new picture comes from.</summary>
public static class FeedbackWarp
{
    /// <summary>Folds a point into the symmetry (the new picture is the mirror image of one part of itself).</summary>
    /// <param name="x">The x, in half short sides from the centre.</param>
    /// <param name="y">The y.</param>
    /// <param name="mode">The symmetry.</param>
    /// <param name="segments">The wedges of the kaleidoscope.</param>
    /// <returns>The folded point.</returns>
    public static (float X, float Y) Fold(float x, float y, MirrorMode mode, int segments)
    {
        switch (mode)
        {
            case MirrorMode.Horizontal: return (Math.Abs(x), y);
            case MirrorMode.Vertical: return (x, Math.Abs(y));
            case MirrorMode.Quad: return (Math.Abs(x), Math.Abs(y));
            case MirrorMode.Kaleidoscope:
                {
                    double seg = 2 * Math.PI / Math.Max(2, segments);
                    double r = Math.Sqrt((x * x) + (y * y));
                    double a = Math.Atan2(y, x);
                    double t = a - (seg * Math.Floor(a / seg));   // 0..seg inside the wedge
                    double f = Math.Abs(t - (seg / 2));   // a triangle: both halves of a wedge are mirrors, and it is continuous
                    return ((float)(r * Math.Cos(f)), (float)(r * Math.Sin(f)));
                }

            default: return (x, y);
        }
    }

    /// <summary>The place in the old picture that a point of the new picture takes its colour from.</summary>
    /// <param name="x">The x of the new point, in half short sides from the centre.</param>
    /// <param name="y">The y.</param>
    /// <param name="p">The warp.</param>
    /// <returns>The place in the old picture.</returns>
    public static (float X, float Y) Source(float x, float y, in WarpParams p)
    {
        (x, y) = Fold(x, y, p.Mirror, p.Segments);
        x -= p.CentreX;
        y -= p.CentreY;
        float r = MathF.Sqrt((x * x) + (y * y));
        float turn = p.Rotation + (p.Swirl * Math.Max(0f, 1f - (r * 0.8f)));   // the turn is strongest at the centre: a whirlpool
        float c = MathF.Cos(turn), s = MathF.Sin(turn);
        float zoom = (p.ZoomExp is > 0.999f and < 1.001f) || p.ZoomExp == 0f ? p.Zoom : MathF.Pow(p.Zoom, MathF.Pow(p.ZoomExp, (Math.Min(r, 1.4f) / 0.7f) - 1f));
        float sx = ((x * c) - (y * s)) / (zoom * (p.StretchX == 0f ? 1f : p.StretchX));
        float sy = ((x * s) + (y * c)) / (zoom * (p.StretchY == 0f ? 1f : p.StretchY));
        if (p.RippleAmp != 0f && r > 1e-4f)
        {
            float d = p.RippleAmp * MathF.Sin((r * p.RippleFreq) - p.RipplePhase) * Math.Max(0f, 1f - (r * 0.35f));
            sx += x / r * d;
            sy += y / r * d;
        }

        if (p.Warp != 0f)
        {
            // a smooth field of waves that bends the whole picture a little
            sx += p.Warp * MathF.Sin((y * p.WarpFreq) + p.WarpPhase);
            sy += p.Warp * MathF.Cos((x * p.WarpFreq * 1.13f) + (p.WarpPhase * 1.3f));
        }

        return (sx + p.CentreX + p.DriftX, sy + p.CentreY + p.DriftY);
    }
}

/// <summary>Colour helpers of the feedback.</summary>
public static class FeedbackColour
{
    /// <summary>A bright colour of the rainbow.</summary>
    /// <param name="hue">The hue in turns (it wraps).</param>
    /// <returns>The colour, 0xRRGGBB.</returns>
    public static uint Spectrum(double hue)
    {
        double h = (hue - Math.Floor(hue)) * 6;
        double x = 1 - Math.Abs((h % 2) - 1);
        (double r, double g, double b) = (int)h switch
        {
            0 => (1.0, x, 0.0),
            1 => (x, 1.0, 0.0),
            2 => (0.0, 1.0, x),
            3 => (0.0, x, 1.0),
            4 => (x, 0.0, 1.0),
            _ => (1.0, 0.0, x),
        };
        return (uint)(((int)Math.Round(r * 255) << 16) | ((int)Math.Round(g * 255) << 8) | (int)Math.Round(b * 255));
    }

    /// <summary>Turns the hue of a colour (the grey axis stays where it is).</summary>
    /// <param name="rgb">The colour, 0xRRGGBB.</param>
    /// <param name="radians">The turn.</param>
    /// <returns>The turned colour.</returns>
    public static uint Rotate(uint rgb, double radians)
    {
        Span<int> m = stackalloc int[9];
        Matrix(radians, 1.0, m);
        int r = (int)((rgb >> 16) & 0xFF), g = (int)((rgb >> 8) & 0xFF), b = (int)(rgb & 0xFF);
        int nr = Math.Clamp(((m[0] * r) + (m[1] * g) + (m[2] * b)) >> 8, 0, 255);
        int ng = Math.Clamp(((m[3] * r) + (m[4] * g) + (m[5] * b)) >> 8, 0, 255);
        int nb = Math.Clamp(((m[6] * r) + (m[7] * g) + (m[8] * b)) >> 8, 0, 255);
        return (uint)((nr << 16) | (ng << 8) | nb);
    }

    /// <summary>The 3x3 matrix (fixed point, 256 is 1) that turns the hue and scales the brightness.</summary>
    /// <param name="radians">The hue turn.</param>
    /// <param name="gain">The brightness factor.</param>
    /// <param name="m">Nine values, row by row (red, green, blue).</param>
    public static void Matrix(double radians, double gain, Span<int> m)
    {
        if (m.Length < 9) throw new ArgumentException("nine values are needed", nameof(m));
        double c = Math.Cos(radians), s = Math.Sin(radians);
        double third = (1 - c) / 3, k = Math.Sqrt(1.0 / 3) * s;
        double d = c + third, up = third + k, down = third - k;
        m[0] = (int)Math.Round(d * gain * 256);
        m[1] = (int)Math.Round(down * gain * 256);
        m[2] = (int)Math.Round(up * gain * 256);
        m[3] = m[2];
        m[4] = m[0];
        m[5] = m[1];
        m[6] = m[1];
        m[7] = m[2];
        m[8] = m[0];
    }
}

/// <summary>The maths of the display pass (the bloom and the echo).</summary>
public static class FeedbackComposite
{
    /// <summary>Where the echo takes its colour from.</summary>
    /// <param name="u">The across place of the pixel, 0..1.</param>
    /// <param name="v">The down place, 0..1.</param>
    /// <param name="zoom">The zoom of the echo (above 1 it shows a part of the picture, larger).</param>
    /// <param name="flip">The flip.</param>
    /// <returns>The place in the canvas, 0..1 (it can be outside).</returns>
    public static (float U, float V) EchoUv(float u, float v, float zoom, EchoFlip flip)
    {
        float z = zoom < 0.01f ? 1f : zoom;
        float eu = 0.5f + ((u - 0.5f) / z), ev = 0.5f + ((v - 0.5f) / z);
        if (flip is EchoFlip.X or EchoFlip.XY) eu = 1f - eu;
        if (flip is EchoFlip.Y or EchoFlip.XY) ev = 1f - ev;
        return (eu, ev);
    }

    /// <summary>The light that the blurred picture adds: only what is above the threshold glows.</summary>
    /// <param name="blur">The level of the blurred picture, 0..1.</param>
    /// <param name="threshold">The threshold, 0..1.</param>
    /// <param name="gain">The strength.</param>
    /// <returns>The light to add, 0 or more.</returns>
    public static float Bloom(float blur, float threshold, float gain) => Math.Max(0f, blur - threshold) * gain;
}
