using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity;

/// <summary>
/// The materials of AMPLE Metal: brushed plates, keys with a bevel, turned metal knobs, fader caps, meters of separate lights and displays. A view asks <see cref="On"/>
/// and draws its part with one of these, so every view has the same look; in the other themes nothing here is drawn. Every brush, pen and picture is made once and frozen:
/// a redraw while the song plays makes no new one, and nothing here blurs.
/// </summary>
internal static class StudioMaterials
{
    // first: the brushes under it are made with these
    private static readonly ConcurrentDictionary<Color, Brush> Solids = new();
    private static readonly ConcurrentDictionary<(Color, double, bool), Pen> Pens = new();
    private static readonly ConcurrentDictionary<Color, Brush> LitKeys = new();
    private static readonly ConcurrentDictionary<Color, Brush> LitSteps = new();
    private static readonly ConcurrentDictionary<Color, Brush> StripFaces = new();
    private static readonly ConcurrentDictionary<Color, Brush> Leds = new();
    private static readonly ConcurrentDictionary<Color, Brush> Bodies = new();
    private static readonly ConcurrentDictionary<int, ImageSource> Caps = new();

    /// <summary>The height of a plate that a bar is drawn on; a higher bar goes on in the mirrored tone, without a seam.</summary>
    internal const int PlateHeight = 64;

    /// <summary>From this radius on a knob has room for its scale.</summary>
    internal const double MarksFrom = 13;

    /// <summary>The dark ink on a lit key and on the head of a group.</summary>
    internal static readonly Color DarkInk = Color.FromRgb(0x12, 0x0E, 0x16);

    /// <summary>The light ink on a plate and on a key.</summary>
    internal static readonly Color LightInk = Color.FromRgb(0xF4, 0xF1, 0xF8);

    /// <summary>The digits of a display.</summary>
    internal static readonly Color Cyan = Color.FromRgb(0x6F, 0xE3, 0xF7);

    /// <summary>The pink of what is chosen or lit without a colour of its own.</summary>
    internal static readonly Color Pink = Color.FromRgb(0xF0, 0x56, 0x8F);

    /// <summary>The light of Mute.</summary>
    internal static readonly Color Amber = Color.FromRgb(0xFF, 0xB3, 0x47);

    /// <summary>The light of Solo and of what is on.</summary>
    internal static readonly Color Green = Color.FromRgb(0x5E, 0xE0, 0x8A);

    /// <summary>The colours from the top to the bottom of a key at rest.</summary>
    internal static readonly (Color Color, double At)[] KeyStops = [(C(0x706A7B), 0), (C(0x514C5B), 0.48), (C(0x423E4B), 0.52), (C(0x332F3A), 1)];

    internal static readonly Brush DarkInkBrush = Solid(DarkInk);
    internal static readonly Brush LightInkBrush = Solid(LightInk);
    internal static readonly Brush DimInkBrush = Solid(C(0xD8D3E2));
    internal static readonly Brush CyanBrush = Solid(Cyan);
    private static readonly Brush QuietLetter = Solid(C(0xAAA4B6));
    internal static readonly Brush PinkBrush = Solid(Pink);
    internal static readonly Brush SoftPinkBrush = Solid(C(0xF78BB1));
    internal static readonly Pen Chosen = Line(Pink, 2);
    internal static readonly Pen ChosenClip = Line(LightInk, 2);   // a clip can be pink itself
    internal static readonly Pen Edge = Line(C(0x0A090C), 1);

    /// <summary>The line that goes with the sound over the steps of a pattern.</summary>
    internal static readonly Pen PlayLine = Line(C(0xF6F2FA), 1.5);

    private static readonly Brush KeyFace = Down(KeyStops);
    private static readonly Brush KeyDown = Down((C(0x24212A), 0), (C(0x3B3743), 1));
    private static readonly Pen KeyLight = Line(Color.FromArgb(0x59, 255, 255, 255), 1);
    private static readonly Pen KeyShade = Line(Color.FromArgb(0x80, 0, 0, 0), 1);
    private static readonly Brush GrainTile = Grain();
    private static readonly Brush DisplayFace = Down((C(0x04090B), 0), (C(0x0B171B), 1));
    private static readonly Pen DisplayRim = Line(C(0x0A090C), 1);
    private static readonly Pen DisplayLight = Line(Color.FromArgb(0x30, 255, 255, 255), 1);
    private static readonly Brush WellFace = Down((C(0x1D1A21), 0), (C(0x2A2630), 1));
    private static readonly Brush GrooveFace = Solid(C(0x050406));
    private static readonly Pen GrooveLight = Line(Color.FromArgb(0x38, 255, 255, 255), 1);
    private static readonly Brush CapFace = Down(
        (C(0xFBFAFD), 0), (C(0xC4C0CD), 0.14), (C(0x8C8797), 0.40), (C(0x17141B), 0.45), (C(0x17141B), 0.55), (C(0xA9A4B4), 0.58), (C(0x7B7686), 0.82), (C(0x4A4653), 1));
    internal static readonly Brush Shade = Solid(Color.FromArgb(0x38, 0, 0, 0));
    private static readonly Brush CapShadow = Solid(Color.FromArgb(0x70, 0, 0, 0));
    private static readonly Brush MeterUp = Up((C(0x3FD0C9), 0), (C(0x7BE06A), 0.55), (C(0xFFD65A), 0.80), (C(0xFF5A5F), 1));
    private static readonly Brush MeterAcross = Across((C(0x3FD0C9), 0), (C(0x7BE06A), 0.55), (C(0xFFD65A), 0.80), (C(0xFF5A5F), 1));
    private static readonly Brush GapsAcross = Gaps(true);
    private static readonly Brush GapsUp = Gaps(false);
    private static readonly Pen KnobTrack = Line(C(0x050406), 3, round: true);
    internal static readonly Pen Mark = Line(Color.FromArgb(0xB0, 0xC4, 0xBE, 0xD0), 1);
    private static readonly Pen KnobPointer = Line(C(0x15121A), 2.4, round: true);
    private static readonly Pen KnobPointerDim = Line(C(0x6A6475), 2, round: true);
    private static readonly Pen FocusRing = StaticFrozen.Of(new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot });
    private static readonly Brush StepFace = Down((C(0x5D5767), 0), (C(0x403B49), 0.5), (C(0x302C37), 1));
    private static readonly Brush StepBeatFace = Down((C(0x746D80), 0), (C(0x534D5E), 0.5), (C(0x403B49), 1));
    private static readonly Brush LedOff = Down((C(0x4A4651), 0), (C(0x1A181D), 1));
    private static readonly Brush ScrewFace = Down((C(0xB9B4C4), 0), (C(0x5B5666), 1));
    private static readonly Geometry ArrowDown = StaticFrozen.Of(Geometry.Parse("M-4,-2 L4,-2 L0,3 Z"));
    private static readonly Geometry ArrowRight = StaticFrozen.Of(Geometry.Parse("M-2,-4 L3,0 L-2,4 Z"));
    private static readonly Pen ScrewSlot = Line(C(0x17141B), 1.2);
    private static readonly Brush NameFace = Down((C(0x6A6475), 0), (C(0x4A4553), 0.5), (C(0x3B3744), 1));

    /// <summary>The ground of a row of the channel rack, and of the head of a group.</summary>
    internal static readonly Color GroupColor = C(0x2F2C36);

    /// <summary>The brush of <see cref="GroupColor"/>.</summary>
    internal static readonly Brush GroupBack = Solid(GroupColor);

    /// <summary>The dark glass of a display that is a control of its own.</summary>
    internal static readonly Brush DisplayBack = Solid(C(0x071013));

    /// <summary>The ground of a row of the channel rack.</summary>
    internal static readonly Brush RowBack = Solid(C(0x131116));

    /// <summary>A key of a switch that says its state with a lamp: darker metal, on or off.</summary>
    internal static readonly Brush QuietKey = Down((C(0x4A4553), 0), (C(0x3B3743), 0.5), (C(0x2B2832), 1));

    /// <summary>A small key that is on: dark, with a line of light under it.</summary>
    internal static readonly Brush UnderlinedKey = Down((C(0x3B3743), 0), (C(0x3B3743), 0.92), (Pink, 0.92), (Pink, 1));

    /// <summary>The tab of the file in front: light at its edge, deep enough under the text for white ink.</summary>
    internal static readonly (Color Color, double At)[] TabStops = [(C(0xF991BA), 0), (C(0xE4628F), 0.13), (C(0xD03C75), 0.24), (C(0xCB3870), 0.7), (C(0xC4336A), 1)];

    /// <summary>The brush of <see cref="TabStops"/>.</summary>
    internal static readonly Brush TabFace = Down(TabStops);

    /// <summary>The quiet face of Mute and Solo while they are off.</summary>
    internal static readonly Brush QuietBack = Solid(C(0x2A2731));

    private static readonly ConcurrentDictionary<Color, Brush> HeadFaces = new(), Glows = new();

    /// <summary>The face of a key that is lit in a colour of its own, from the top to the bottom.</summary>
    internal static Brush Lit(uint top, uint middle, uint bottom) => Down((C(top), 0), (C(middle), 0.45), (C(bottom), 1));

    /// <summary>The colours of the head of a clip, a strip or a plate: the colour of the group, whole and nearly flat.</summary>
    internal static (Color Color, double At)[] HeadStops(Color colour)
    {
        Color own = Readable(colour, DarkInk);
        return [(Mix(own, Colors.White, 0.10), 0), (own, 0.35), (own, 1)];
    }

    /// <summary>The brush of <see cref="HeadStops"/>.</summary>
    internal static Brush HeadFace(Color colour) => HeadFaces.GetOrAdd(colour, static c => Down(HeadStops(c)));

    /// <summary>Mute or Solo in a line or a strip: a flat box with a quiet letter, lit in its colour while it is on.</summary>
    internal static void Quiet(DrawingContext dc, Rect r, Color? lit)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRoundedRectangle(lit is { } c ? LitKey(c) : QuietBack, null, r, 3, 3);
    }

    /// <summary>The ink of the letter in <see cref="Quiet"/>.</summary>
    internal static Brush QuietInk(bool lit) => lit ? DarkInkBrush : QuietLetter;

    /// <summary>Gets a value indicating whether the views draw with these materials: AMPLE Metal, and not in the high contrast of Windows.</summary>
    internal static bool On => StudioTheme.Current == StudioTheme.Metal && !StudioTheme.HighContrast;

    /// <summary>A frozen brush of one colour, made once.</summary>
    internal static Brush Solid(Color color) => Solids.GetOrAdd(color, static c => StaticFrozen.Of(new SolidColorBrush(c)));

    /// <summary>A frozen pen of one colour, made once.</summary>
    internal static Pen Line(Color color, double width, bool round = false) =>
        Pens.GetOrAdd((color, width, round), static k => StaticFrozen.Of(new Pen(Solid(k.Item1), k.Item2)
        {
            StartLineCap = k.Item3 ? PenLineCap.Round : PenLineCap.Flat,
            EndLineCap = k.Item3 ? PenLineCap.Round : PenLineCap.Flat,
        }));

    /// <summary>A mix of two colours.</summary>
    /// <param name="a">The colour at 0.</param>
    /// <param name="b">The colour at 1.</param>
    /// <param name="part">How much of <paramref name="b"/>.</param>
    internal static Color Mix(Color a, Color b, double part) => Color.FromRgb(
        (byte)Math.Round(a.R + ((b.R - a.R) * part)), (byte)Math.Round(a.G + ((b.G - a.G) * part)), (byte)Math.Round(a.B + ((b.B - a.B) * part)));

    // ---------- the brushes of the application ----------

    /// <summary>Puts the plates and the keys in the resources of the application, over the colours of the theme.</summary>
    /// <param name="resources">The resources of App.xaml.</param>
    internal static void Dress(ResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        resources["KeyBack"] = KeyBrush(KeyStops);
        resources["KeyHover"] = KeyBrush([(C(0x706A7B), 0), (C(0x625C6D), 0.48), (C(0x544F5F), 0.52), (C(0x453F4D), 1)]);
        resources["KeyPressed"] = KeyDown;
        resources["KeyOnBack"] = UnderlinedKey;   // what is on is metal with a line of light, not a key in the colour of the theme
        resources["KeyDefaultBack"] = KeyBrush([(C(0xC23069), 0), (C(0xB12A5F), 0.48), (C(0x9C2453), 0.52), (C(0x7F1C43), 1)]);
        resources["KeyLine"] = Solid(C(0x0A090C));
        resources["SliderKnob"] = Down((C(0xFBFAFD), 0), (C(0xC4C0CD), 0.3), (C(0x8C8797), 1));
        resources["HeadBack"] = PanelHead();
        resources["KeyCorner"] = new CornerRadius(4);
        resources["BarButtonBack"] = Down(KeyStops);
        resources["BarBack"] = Plate(C(0x4C4755), C(0x2C2833), PlateHeight);
        resources["MenuBarBack"] = Plate(C(0x2E2A35), C(0x19171D), 30);
        resources["TitleBack"] = Plate(C(0x45414E), C(0x2D2934), 34);
        resources["TitleLine"] = Solid(C(0x0A090C));
        resources["ToolbarBack"] = Plate(C(0x3F3B47), C(0x2B2732), 34);
        resources["StatusBack"] = Plate(C(0x3F3B47), C(0x2B2732), 26);
        resources["PopupBack"] = Solid(C(0x2A2631));
    }

    /// <summary>The head of a panel: brushed metal.</summary>
    internal static Brush PanelHead() => Plate(C(0x3F3B47), C(0x2B2732), 26);

    /// <summary>The strip behind the names of the panels, under a pane or on the edge of the window.</summary>
    internal static readonly Brush TabStrip = StaticFrozen.Of(PanelHead());

    /// <summary>A plate of brushed metal as one brush: a picture of 5 pixels wide that repeats, light at the top.</summary>
    /// <param name="top">The colour at the top.</param>
    /// <param name="bottom">The colour at the bottom.</param>
    /// <param name="height">The height of the plate.</param>
    internal static Brush Plate(Color top, Color bottom, int height)
    {
        height = Math.Max(2, height);
        byte[] pixels = new byte[5 * 4 * height];
        for (int y = 0; y < height; y++)
        {
            Color row = Mix(top, bottom, y / (double)(height - 1));
            for (int x = 0; x < 5; x++) Put(pixels, ((y * 5) + x) * 4, Mix(row, x == 0 ? Colors.White : Colors.Black, x == 0 ? 0.04 : x == 2 ? 0.05 : 0), 255);
        }

        return Tile(pixels, 5, height, TileMode.FlipY);
    }

    // ---------- parts that views draw ----------

    /// <summary>A brushed plate with a fill of the caller, a light top edge and a dark outline.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="r">The place.</param>
    /// <param name="fill">The metal (<see cref="StripFace"/>).</param>
    /// <param name="grain">False for a plate that is drawn much smaller than it is (a board zoomed out): the brush lines would flicker.</param>
    internal static void Plate(DrawingContext dc, Rect r, Brush fill, bool grain = true)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRectangle(fill, null, r);
        dc.DrawRectangle(grain ? GrainTile : null, Edge, r);
        dc.DrawLine(GrooveLight, new Point(r.Left + 1, r.Top + 1), new Point(r.Right - 1, r.Top + 1));
    }

    /// <summary>The face of a mixer strip or a card, tinted by the colour of its group.</summary>
    /// <param name="tint">The colour of the group, or null.</param>
    internal static Brush StripFace(Color? tint) => StripFaces.GetOrAdd(tint ?? default, static c =>
        Down(StripStops(c.A == 0 ? null : c)));

    /// <summary>The colours from the top to the bottom of a strip.</summary>
    internal static (Color Color, double At)[] StripStops(Color? tint) => tint is { } c
        ? [(Mix(C(0x4E4957), c, 0.12), 0), (Mix(C(0x302C37), c, 0.10), 1)]
        : [(C(0x544F5E), 0), (C(0x302C37), 1)];

    /// <summary>A key: raised metal, or lit in a colour. Text on it is <see cref="KeyInk"/>.</summary>
    internal static void Key(DrawingContext dc, Rect r, Color? lit)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRoundedRectangle(lit is { } c ? LitKey(c) : KeyFace, Edge, r, 3, 3);
        dc.DrawLine(KeyLight, new Point(r.Left + 3, r.Top + 1), new Point(r.Right - 3, r.Top + 1));
        dc.DrawLine(KeyShade, new Point(r.Left + 3, r.Bottom - 1), new Point(r.Right - 3, r.Bottom - 1));
    }

    /// <summary>The ink of the text on a key.</summary>
    internal static Brush KeyInk(bool lit) => lit ? DarkInkBrush : LightInkBrush;

    /// <summary>The face of a key that is lit in a colour; dark ink reads on all of it.</summary>
    internal static Brush LitKey(Color c) => LitKeys.GetOrAdd(c, static k => Down(LitStops(k)));

    /// <summary>The colours from top to bottom of a lit key: the darkest one still carries dark ink.</summary>
    internal static (Color Color, double At)[] LitStops(Color c) => [(Mix(c, Colors.White, 0.45), 0), (Mix(c, Colors.White, 0.12), 0.5), (Readable(Mix(c, Colors.Black, 0.12), DarkInk), 1)];

    /// <summary>The head of a group or a strip: the colour of the group, light at the top.</summary>
    internal static void Head(DrawingContext dc, Rect r, Color? tint)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRectangle(tint is { } c ? HeadFace(c) : NameFace, null, r);
        if (tint is null) dc.DrawLine(KeyLight, new Point(r.Left, r.Top + 0.5), new Point(r.Right, r.Top + 0.5));
    }

    /// <summary>The height of the head of a clip; a lower clip is all head.</summary>
    internal const double ClipHead = StudioSizes.ClipHead;

    /// <summary>A clip: a head in the colour of its group and a dark body for the wave or the notes.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="r">The place.</param>
    /// <param name="colour">The colour.</param>
    /// <param name="edge">The outline of a chosen clip, or null.</param>
    /// <param name="whole">True for a block that plays the whole song without a place of its own: its head is dimmer.</param>
    internal static void Clip(DrawingContext dc, Rect r, Color colour, Pen? edge, bool whole)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        if (r.Width < 7)
        {
            // far zoomed out: an outline would be all there is, so the colour stands alone with a thin gap after it
            dc.DrawRectangle(edge is null ? HeadFace(colour) : edge.Brush, null, r.Width > 2.5 ? new Rect(r.X, r.Y, r.Width - 1, r.Height) : r);
            return;
        }

        dc.DrawRoundedRectangle(ClipBody(colour), null, r, 3, 3);
        Rect head = new(r.X, r.Y, r.Width, Math.Min(r.Height, ClipHead));
        dc.DrawRoundedRectangle(whole ? ClipBody(Mix(colour, Colors.White, 0.35)) : HeadFace(colour), null, head, 3, 3);
        dc.DrawRoundedRectangle(null, edge ?? Edge, r, 3, 3);
    }

    /// <summary>The dark body of a clip in a colour; light ink reads on it.</summary>
    internal static Brush ClipBody(Color colour) => Bodies.GetOrAdd(colour, static c => Down(BodyStops(c)));

    /// <summary>The colours from the top to the bottom of the body of a clip.</summary>
    internal static (Color Color, double At)[] BodyStops(Color colour) => [(Darker(Mix(colour, C(0x18141C), 0.58)), 0), (Darker(Mix(colour, C(0x18141C), 0.70)), 1)];

    /// <summary>A colour made darker until light ink reads on it.</summary>
    internal static Color Darker(Color back)
    {
        for (int i = 0; i < 20 && ContrastPalette.Ratio(back, LightInk) < 5; i++) back = Mix(back, Colors.Black, 0.08);
        return back;
    }

    /// <summary>A key of the piano beside a roll: light or dark, lit while it sounds.</summary>
    internal static void PianoKey(DrawingContext dc, Rect r, bool black, bool lit)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        dc.DrawRectangle(lit ? PinkBrush : black ? BlackKeyFace : WhiteKeyFace, null, r);
    }

    /// <summary>The colours of a white key, from left to right: the name of the note stands on it in dark ink.</summary>
    internal static readonly (Color Color, double At)[] WhiteKeyStops = [(C(0xC9C4D4), 0), (C(0xEDEAF3), 0.12), (C(0xD8D4E1), 1)];

    private static readonly Brush WhiteKeyFace = Across(WhiteKeyStops);
    private static readonly Brush BlackKeyFace = Across((C(0x0E0C11), 0), (C(0x2E2A35), 0.9), (C(0x5A5463), 1));

    /// <summary>The faces of the keys of the keyboard that is played with the mouse: from the back of the key to its front.</summary>
    internal static readonly Brush WhiteKeyDown = Down((C(0xA9A3B5), 0), (C(0xE6E2EE), 0.08), (C(0xF2EFF7), 0.9), (C(0xD8D4E1), 1)),
        BlackKeyDown = Down((C(0x0E0C11), 0), (C(0x2E2A35), 0.82), (C(0x5A5463), 0.88), (C(0x1A171F), 1));

    /// <summary>A step of a pattern: a small key that lights in the colour of its line.</summary>
    internal static void Step(DrawingContext dc, Rect r, Color? lit, bool beat)
    {
        if (r.Width < 3 || r.Height < 3) return;
        Brush face = lit is { } c ? LitSteps.GetOrAdd(c, static k => StaticFrozen.Of(new RadialGradientBrush(
            [new GradientStop(Mix(k, Colors.White, 0.85), 0), new GradientStop(Mix(k, Colors.White, 0.35), 0.35), new GradientStop(k, 0.7), new GradientStop(Mix(k, Colors.Black, 0.25), 1)]))) : beat ? StepBeatFace : StepFace;
        if (lit is { } glow)
        {
            // the light falls on what lies around the key: two flat rings, no blur
            Brush halo = Glows.GetOrAdd(glow, static k => Solid(Color.FromArgb(0x30, k.R, k.G, k.B)));
            dc.DrawRoundedRectangle(halo, null, new Rect(r.X - 2.5, r.Y - 2, r.Width + 5, r.Height + 4), 4.5, 4.5);
            dc.DrawRoundedRectangle(halo, null, new Rect(r.X - 1.2, r.Y - 1, r.Width + 2.4, r.Height + 2), 3.5, 3.5);
        }

        dc.DrawRoundedRectangle(face, Edge, r, 2.5, 2.5);
        dc.DrawLine(KeyLight, new Point(r.Left + 2, r.Top + 1), new Point(r.Right - 2, r.Top + 1));
    }

    /// <summary>The light of a step by its strength (0 to 9): a soft step is dimmer.</summary>
    internal static Color? StepLight(Color colour, int strength) => strength <= 0 ? null : Mix(C(0x403B49), colour, 0.35 + (0.65 * Math.Min(9, strength) / 9.0));

    /// <summary>A display: dark glass in a well.</summary>
    internal static void Display(DrawingContext dc, Rect r)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRoundedRectangle(DisplayFace, DisplayRim, r, 3, 3);
        dc.DrawLine(DisplayLight, new Point(r.Left + 3, r.Bottom - 0.5), new Point(r.Right - 3, r.Bottom - 0.5));
    }

    /// <summary>The small triangle of a group: down when it is open, to the right when it is closed.</summary>
    internal static void Arrow(DrawingContext dc, Point centre, bool open)
    {
        dc.PushTransform(new TranslateTransform(centre.X, centre.Y));
        dc.DrawGeometry(DimInkBrush, null, open ? ArrowDown : ArrowRight);
        dc.Pop();
    }

    /// <summary>A recessed well that parts lie in.</summary>
    internal static void Well(DrawingContext dc, Rect r)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRoundedRectangle(WellFace, DisplayRim, r, 3, 3);
        dc.DrawLine(DisplayLight, new Point(r.Left + 3, r.Bottom - 0.5), new Point(r.Right - 3, r.Bottom - 0.5));
    }

    /// <summary>The groove a fader moves in.</summary>
    internal static void Groove(DrawingContext dc, Rect r)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        dc.DrawRoundedRectangle(GrooveFace, null, r, 2, 2);
        if (r.Height >= r.Width) dc.DrawLine(GrooveLight, new Point(r.Right + 0.5, r.Top + 1), new Point(r.Right + 0.5, r.Bottom - 1));
        else dc.DrawLine(GrooveLight, new Point(r.Left + 1, r.Bottom + 0.5), new Point(r.Right - 1, r.Bottom + 0.5));
    }

    /// <summary>The metal cap of a fader that moves up and down, with its dark line at the level.</summary>
    internal static void FaderCap(DrawingContext dc, Rect r, bool active)
    {
        if (r.Width < 3 || r.Height < 3) return;
        dc.DrawRoundedRectangle(CapShadow, null, new Rect(r.X, r.Y + 2, r.Width, r.Height), 2, 2);
        dc.DrawRoundedRectangle(CapFace, active ? Line(Pink, 1.5) : Edge, r, 2, 2);
    }

    /// <summary>A meter of separate lights. The lights stand still: only how many are lit changes.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="r">The place of the whole meter.</param>
    /// <param name="fraction">How far it is lit, 0 to 1.</param>
    /// <param name="upright">True for a meter that fills from the bottom, false for one that fills from the left.</param>
    internal static void Meter(DrawingContext dc, Rect r, double fraction, bool upright)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        dc.DrawRectangle(GrooveFace, null, r);
        fraction = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0;
        Rect inside = r.Width > 4 && r.Height > 4 ? new Rect(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2) : r;
        // whole lights: a light of 3 with a gap of 1
        double length = upright ? inside.Height : inside.Width, lit = Math.Min(length, Math.Ceiling(length * fraction / 4) * 4);
        if (lit <= 0) return;
        Rect on = upright ? new Rect(inside.X, inside.Bottom - lit, inside.Width, lit) : new Rect(inside.X, inside.Y, lit, inside.Height);
        // the colours belong to the whole meter, so the lit part is cut out of it
        dc.PushClip(new RectangleGeometry(on));
        dc.DrawRectangle(upright ? MeterUp : MeterAcross, null, inside);
        dc.PushTransform(new TranslateTransform(inside.X, upright ? inside.Bottom : inside.Y));
        dc.DrawRectangle(upright ? GapsUp : GapsAcross, null, upright ? new Rect(0, -inside.Height, inside.Width, inside.Height) : new Rect(0, 0, inside.Width, inside.Height));
        dc.Pop();
        dc.Pop();
    }

    /// <summary>A small lamp as an element, for a key that switches something on and off.</summary>
    internal static FrameworkElement Lamp(bool lit)
    {
        DrawingGroup drawn = new();
        using (DrawingContext dc = drawn.Open()) Led(dc, new Point(6, 6), 4, lit ? Green : null);
        drawn.Freeze();
        return new System.Windows.Controls.Image { Source = StaticFrozen.Of(new DrawingImage(drawn)), Width = 10, Height = 10, Stretch = Stretch.Uniform };
    }

    /// <summary>A small light in a dark ring.</summary>
    internal static void Led(DrawingContext dc, Point centre, double radius, Color? lit)
    {
        Brush face = lit is { } c ? Leds.GetOrAdd(c, static k => StaticFrozen.Of(new RadialGradientBrush(
            [new GradientStop(Mix(k, Colors.White, 0.8), 0), new GradientStop(k, 0.5), new GradientStop(Mix(k, Colors.Black, 0.35), 1)]))) : LedOff;
        dc.DrawEllipse(face, Edge, centre, Math.Max(1, radius), Math.Max(1, radius));
    }

    /// <summary>A screw in the corner of a plate.</summary>
    internal static void Screw(DrawingContext dc, Point centre)
    {
        dc.DrawEllipse(ScrewFace, Edge, centre, 3, 3);
        dc.DrawLine(ScrewSlot, new Point(centre.X - 1.7, centre.Y + 1.7), new Point(centre.X + 1.7, centre.Y - 1.7));
    }

    /// <summary>A turned metal knob in a dark well: the lit arc, the scale when there is room, the cap and its dark pointer.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="centre">The centre.</param>
    /// <param name="r">The radius of the arc; the scale stands up to 6 outside it.</param>
    /// <param name="position">0 to 1.</param>
    /// <param name="from">Where the arc begins: 0 for a value, 0.5 for a pan.</param>
    /// <param name="accent">The colour of the arc.</param>
    /// <param name="focused">True to draw the focus ring.</param>
    /// <param name="dim">True for a knob that a curve or a control moves.</param>
    /// <param name="marks">False to leave out the scale (a small place).</param>
    internal static void Knob(DrawingContext dc, Point centre, double r, double position, double from, Color accent, bool focused = false, bool dim = false, bool marks = true)
    {
        r = Math.Max(5, r);
        if (marks && r >= MarksFrom)
        {
            for (int i = 0; i <= 10; i++) dc.DrawLine(Mark, PointAt(centre, r + 3, i / 10.0), PointAt(centre, r + (i % 5 == 0 ? 6 : 5), i / 10.0));
        }

        dc.DrawGeometry(null, KnobTrack, KnobControl.Arc(centre, r, 0, 1));
        double low = Math.Min(position, from), high = Math.Max(position, from);
        if (!dim && high - low > 0.001)
        {
            Geometry arc = KnobControl.Arc(centre, r, low, high);
            dc.DrawGeometry(null, Line(Color.FromArgb(0x48, accent.R, accent.G, accent.B), Math.Min(7, r * 0.45), round: true), arc);
            dc.DrawGeometry(null, Line(accent, Math.Min(3, Math.Max(1.8, r * 0.16)), round: true), arc);
        }

        double body = Math.Max(3, r - 2.5);
        dc.DrawImage(Cap(body), new Rect(centre.X - body, centre.Y - body, body * 2, body * 2));
        dc.DrawLine(dim ? KnobPointerDim : KnobPointer, PointAt(centre, body * 0.22, position), PointAt(centre, body * 0.78, position));
        if (focused) dc.DrawEllipse(null, FocusRing, centre, r + (marks && r >= MarksFrom ? 7 : 1.5), r + (marks && r >= MarksFrom ? 7 : 1.5));
    }

    /// <summary>The mark of a knob outside its ring, and the part of the ring past it in amber.</summary>
    internal static void KnobMark(DrawingContext dc, Point centre, double r, double mark, double position)
    {
        dc.DrawLine(Mark, PointAt(centre, r + 2, mark), PointAt(centre, r + 4, mark));
        if (position - mark > 0.001) dc.DrawGeometry(null, Line(Amber, Math.Min(3, Math.Max(1.8, r * 0.16)), round: true), KnobControl.Arc(centre, r, mark, position));
    }

    /// <summary>The metal cap of a round knob without a pointer (a switch that draws its own).</summary>
    internal static void RoundCap(DrawingContext dc, Point centre, double radius)
    {
        radius = Math.Max(3, radius);
        dc.DrawImage(Cap(radius), new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2));
    }

    /// <summary>The picture of a turned metal cap: light in rays around the centre, a ring, a dark rim. Made once per size, with two pixels per unit for a scaled screen.</summary>
    /// <param name="radius">The radius in units.</param>
    internal static ImageSource Cap(double radius) => Caps.GetOrAdd(Math.Clamp((int)Math.Ceiling(radius), 3, 64), static whole =>
    {
        int size = whole * 4;
        double middle = size / 2.0, soft = 2.0 / size;
        byte[] pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = (x + 0.5 - middle) / middle, dy = (y + 0.5 - middle) / middle, d = Math.Sqrt((dx * dx) + (dy * dy));
                double inside = Math.Clamp((1 - d) / soft, 0, 1);
                if (inside <= 0) continue;
                double turn = ((Math.Atan2(dx, -dy) / (2 * Math.PI)) + 1 - (20 / 360.0)) % 1;   // 0 at the top, clockwise
                Color c = Metal(turn);
                c = Mix(c, Colors.White, Math.Max(0, 0.16 * -dy));   // the light comes from above
                c = Mix(c, Colors.Black, Math.Max(0, 0.22 * dy));
                double ring = Math.Abs(d - 0.62);
                if (ring < 0.03) c = Mix(c, Colors.Black, 0.35 * (1 - (ring / 0.03)));
                if (d > 0.86) c = Mix(c, C(0x0A090C), Math.Clamp((d - 0.86) / 0.06, 0, 1));
                Put(pixels, ((y * size) + x) * 4, c, (byte)Math.Round(inside * 255));
            }
        }

        return StaticFrozen.Of(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4));
    });

    private static readonly (double At, Color Color)[] MetalStops =
    [
        (0, C(0xF4F2F8)), (0.11, C(0x837D8D)), (0.24, C(0xDCD9E3)), (0.37, C(0x66616F)), (0.50, C(0xCFCCD7)), (0.62, C(0x7B7685)), (0.75, C(0xF1EFF6)), (0.88, C(0x6D6876)), (1, C(0xF4F2F8)),
    ];

    private static Color Metal(double turn)
    {
        for (int i = 1; i < MetalStops.Length; i++)
        {
            if (turn > MetalStops[i].At) continue;
            (double from, Color a) = MetalStops[i - 1];
            return Mix(a, MetalStops[i].Color, (turn - from) / (MetalStops[i].At - from));
        }

        return MetalStops[0].Color;
    }

    /// <summary>A colour made lighter until an ink can be read on it (4.5 to 1).</summary>
    internal static Color Readable(Color back, Color ink)
    {
        for (int i = 0; i < 20 && ContrastPalette.Ratio(back, ink) < 4.5; i++) back = Mix(back, Colors.White, 0.08);
        return back;
    }

    /// <summary>A colour of ink that reads on a dark ground: the colour itself, or a lighter one.</summary>
    internal static Color ReadsOn(Color back, Color ink)
    {
        for (int i = 0; i < 20 && ContrastPalette.Ratio(back, ink) < 4.5; i++) ink = Mix(ink, Colors.White, 0.08);
        return ink;
    }

    private static Point PointAt(Point centre, double radius, double position)
    {
        double a = (KnobControl.StartAngle + (KnobControl.Sweep * position)) * Math.PI / 180;
        return new Point(centre.X + (Math.Cos(a) * radius), centre.Y + (Math.Sin(a) * radius));
    }

    // a key as one brush: a light line at the top and a dark one at the bottom are in the gradient
    private static Brush KeyBrush((Color Color, double At)[] stops) => Down(
        [(Mix(stops[0].Color, Colors.White, 0.35), 0), (Mix(stops[0].Color, Colors.White, 0.35), 0.045), .. stops.Select(s => (s.Color, 0.05 + (s.At * 0.90))), (Mix(stops[^1].Color, Colors.Black, 0.45), 0.96), (Mix(stops[^1].Color, Colors.Black, 0.45), 1)]);

    private static Brush Grain()
    {
        byte[] pixels = new byte[5 * 4];
        Put(pixels, 0, Colors.White, 10);
        Put(pixels, 8, Colors.Black, 13);
        return Tile(pixels, 5, 1, TileMode.Tile);
    }

    // a dark line after every light of 3
    private static Brush Gaps(bool across)
    {
        byte[] pixels = new byte[4 * 4];
        Put(pixels, across ? 12 : 0, C(0x050406), 255);
        return Tile(pixels, across ? 4 : 1, across ? 1 : 4, TileMode.Tile);
    }

    private static Brush Tile(byte[] pixels, int width, int height, TileMode mode)
    {
        BitmapSource picture = StaticFrozen.Of(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4));
        ImageBrush brush = new(picture) { TileMode = mode, Viewport = new Rect(0, 0, width, height), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        return StaticFrozen.Of(brush);
    }

    private static void Put(byte[] pixels, int at, Color c, byte alpha)
    {
        pixels[at] = c.B;
        pixels[at + 1] = c.G;
        pixels[at + 2] = c.R;
        pixels[at + 3] = alpha;
    }

    private static Brush Down(params (Color Color, double At)[] stops) => Gradient(stops, new Point(0, 0), new Point(0, 1));

    private static Brush Up(params (Color Color, double At)[] stops) => Gradient(stops, new Point(0, 1), new Point(0, 0));

    private static Brush Across(params (Color Color, double At)[] stops) => Gradient(stops, new Point(0, 0), new Point(1, 0));

    private static Brush Gradient((Color Color, double At)[] stops, Point from, Point to) =>
        StaticFrozen.Of(new LinearGradientBrush([.. stops.Select(s => new GradientStop(s.Color, s.At))], from, to));

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
