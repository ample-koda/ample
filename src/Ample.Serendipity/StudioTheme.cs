using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Ample.Serendipity;

/// <summary>
/// The colour themes of the Studio (plan/native-studio-neon-theme.md): AMPLE Neon (the default, an 80s synthwave night: indigo, violet, hot pink and cyan) and AMPLE Dark (the
/// Visual Studio dark colours the Studio had before). The Studio is drawn in the colours of AMPLE Dark; a theme is a translation of those colours, applied once at the start: the
/// brushes of the application, the colours of the docking panels, and every colour a view draws itself (<see cref="Rgb"/>). A colour that is not one of the palette (Koda, block
/// tints, meters, syntax colours) stays as it is; a grey that is not in the table takes the theme's tint of the same lightness.
/// </summary>
public static class StudioTheme
{
    /// <summary>The name of the neon theme (the default).</summary>
    public const string Neon = "neon";

    /// <summary>The name of the dark theme (the colours of before).</summary>
    public const string Dark = "dark";

    /// <summary>The colours of the dark palette and what AMPLE Neon makes of them.</summary>
    public static readonly IReadOnlyDictionary<uint, uint> NeonTable = new Dictionary<uint, uint>
    {
        [0x1E1E1E] = 0x140B26,   // back
        [0x252526] = 0x1A1030,   // panel
        [0x2D2D30] = 0x221338,   // chrome
        [0x3F3F46] = 0x3D2867,   // line, chips
        [0xF1F1F1] = 0xF4ECFF,   // text
        [0x9D9D9D] = 0xAB9DCF,   // muted text
        [0x007ACC] = 0xD6228C,   // accent: hot pink (white text on it stays readable)
        [0x094771] = 0x51207E,   // selection
        [0x3E3E40] = 0x33215A,   // hover
        [0xF48771] = 0xFF6B9A,   // error
        [0x333337] = 0x26173F,   // field
        [0x1B1B1C] = 0x160D2A,   // popup
        [0x656565] = 0x6F5F94,   // disabled text
        [0x2E2E2E] = 0x1D1233,   // scroll bar track
        [0x686868] = 0x5E3F96,   // scroll bar thumb
        [0x9E9E9E] = 0x9A6FE0,   // scroll bar thumb, hovered
        [0xDCDCDC] = 0xECE2FF,   // editor text
        [0x264F78] = 0x4A2A80,   // editor selection
        [0x1C97EA] = 0xFF4FB8,   // the active tab
        [0x0097FB] = 0x2DE2FF,   // the text of the active tool tab
        [0x52B0EF] = 0x4FE8FF,   // a hovered check box
        [0x555558] = 0x5A3F8A,   // a hovered field border
        [0xC8C8C8] = 0xD8C8F5,   // the slider knob
        [0x424245] = 0x2E1C4F,   // tool tip
        [0x4D4D50] = 0x5A3F8A,   // tool tip border
        [0x5FB3FF] = 0x2DE2FF,   // links and marks: cyan
        [0x75BEFF] = 0x6CEEFF,
        [0x3794FF] = 0x22C8F2,
        [0x858585] = 0x8E7CB8,
        [0x454545] = 0x3A2860,
        [0xCCCCCC] = 0xDCD0F5,
        [0xD4D4D4] = 0xE2D8FA,
        [0xE0E0E0] = 0xE8DEFC,
    };

    /// <summary>
    /// The colours of the transport bar and the menus in AMPLE Neon, by resource key: one ARGB value per gradient stop, in the order of App.xaml (which holds the
    /// AMPLE Dark colours and the shape of each brush). A bar or menu brush is never translated by the palette: it has its colour here or in App.xaml, nowhere else.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, uint[]> NeonBar = new Dictionary<string, uint[]>
    {
        ["BarWellBack"] = [0xFF0E0918, 0xFF181024],
        ["BarWellBorder"] = [0xFF0A0610],
        ["BarWellShade"] = [0xB3000000, 0x00000000],
        ["BarLcdBack"] = [0xFF06040B, 0xFF120B1D, 0xFF1A1128],
        ["BarLcdShade"] = [0xD9000000, 0x00000000],
        ["BarInnerLine"] = [0x0FFFFFFF],
        ["BarDigits"] = [0xFF3FD0FF],
        ["BarDigitsGlow"] = [0x8C3FD0FF],
        ["BarText"] = [0xFFE8E0F0],
        ["BarSongText"] = [0xFFFFFFFF],
        ["BarHintText"] = [0xFFB6A8C8],
        ["BarMuted"] = [0xFF9A8CB0],
        ["BarLedTrack"] = [0xFF0B0712],
        ["BarLed"] = [0xFF3FD0FF],
        ["BarBack"] = [0xFF3B2D54, 0xFF2A1E3E, 0xFF1D1429],
        ["BarTopEdge"] = [0xFF54416F],
        ["BarBottomEdge"] = [0xFF0A0610],
        ["BarZoneBack"] = [0xFF3A2B52, 0xFF251A37],
        ["BarZoneBorder"] = [0xFF0C0814],
        ["BarZoneLine"] = [0x17FFFFFF],
        ["BarButtonBack"] = [0xFF3F3058, 0xFF2A1F3E],
        ["BarButtonHover"] = [0xFF4C3A69, 0xFF33264B],
        ["BarButtonPressed"] = [0xFF1F1630, 0xFF2E2244],
        ["BarButtonBorder"] = [0xFF120C1C],
        ["BarButtonLine"] = [0x1FFFFFFF],
        ["BarButtonOnBack"] = [0xFF6A3580, 0xFF3E2459],
        ["BarButtonOnBorder"] = [0xFFE33D9A],
        ["BarButtonText"] = [0xFFE8E0F0],
        ["BarFocus"] = [0xFF3FD0FF],
        ["BarSegmentBack"] = [0xFF2E2242, 0xFF1F1630],
        ["BarFuseFace"] = [0x001F1630, 0xFF1F1630, 0xFF1F1630],
        ["BarSegmentText"] = [0xFFC9BCDB],
        ["BarSegmentSeam"] = [0x40000000],
        ["BarSwitchShadeBrush"] = [0x99000000, 0x00000000],
        ["BarSeekLabel"] = [0xFFFF4FB8],
        ["BarRecDot"] = [0xFFFF4D5E],
        ["BarInfoBuild"] = [0xFFFFD27A],
        ["BarInfoFuse"] = [0xFF7FD7FF],
        ["BarInfoPulse"] = [0xFF9FE7B4],
        ["BarLedGreen"] = [0xFF5FD08A],
        ["BarPosition"] = [0xFFFF6AB8, 0xFFC22A80],
        ["MenuBarBack"] = [0xFF34274B, 0xFF241A36, 0xFF1D1430],
        ["MenuItemHover"] = [0xFF4A3866, 0xFF33264A],
        ["MenuItemOpen"] = [0xFF5A2F6E, 0xFF3E2459],
        ["MenuDropBack"] = [0xFF2E2244, 0xFF211832],
        ["MenuDropBorder"] = [0xFF0A0610],
        ["MenuDropLine"] = [0x14FFFFFF],
        ["MenuSeparatorDark"] = [0xFF0A0610],
        ["MenuSeparatorLight"] = [0xFF3E3056],
        ["MenuGestureText"] = [0xFF9A8CB0],
        ["MenuMark"] = [0xFFE33D9A],
        ["MenuText"] = [0xFFE8E0F0],
        ["BarTransportGlyph"] = [0xFFE8E0F0],
        ["BarRecIdle"] = [0xFF6B5C80],
        ["BarRecLive"] = [0xFFFF5470],
    };

    /// <summary>Gets the theme in use (AMPLE Dark until <see cref="Apply"/> runs: tests and tools see the colours the views were written with).</summary>
    public static string Current { get; private set; } = Dark;

    /// <summary>The themes the person can pick, with their names.</summary>
    public static IReadOnlyList<(string Value, string Label)> Choices { get; } = [(Neon, "AMPLE Neon"), (Dark, "AMPLE Dark")];

    /// <summary>A theme name from the settings, held to a known one (AMPLE Neon for anything else).</summary>
    public static string Known(string? name) => name == Dark ? Dark : Neon;

    /// <summary>A colour of the dark palette in the theme in use (what a view that draws itself uses instead of <see cref="Color.FromRgb"/>).</summary>
    public static Color Rgb(byte r, byte g, byte b) => Map(Color.FromRgb(r, g, b));

    /// <summary>A colour of the dark palette in the theme in use; any other colour as it is.</summary>
    public static Color Map(Color c) => HighContrast ? ContrastPalette.OfWindows().Of(c) : Map(c, Current);

    /// <summary>A colour of the dark palette in a theme; the alpha stays.</summary>
    public static Color Map(Color c, string theme)
    {
        if (theme != Neon) return c;
        uint rgb = ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (NeonTable.TryGetValue(rgb, out uint to)) return Color.FromArgb(c.A, (byte)(to >> 16), (byte)(to >> 8), (byte)to);
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (!Grey(c) || max >= 0xF8 || max < 0x10) return c;   // a colour, white or black: it stays
        // a grey of the docking panels or a view: the same lightness, in the theme's tint (from the back colour to the text colour)
        double t = Math.Clamp((max - 0x1E) / (double)(0xF1 - 0x1E), 0, 1);
        Color dark = Color.FromRgb(0x14, 0x0B, 0x26), light = Color.FromRgb(0xF4, 0xEC, 0xFF);
        if (max < 0x1E)
        {
            double k = max / (double)0x1E;
            return Color.FromArgb(c.A, (byte)(dark.R * k), (byte)(dark.G * k), (byte)(dark.B * k));
        }

        return Color.FromArgb(c.A, Mix(dark.R, light.R, t), Mix(dark.G, light.G, t), Mix(dark.B, light.B, t));
    }

    /// <summary>
    /// Puts a theme in place, before the first window opens: every brush of the application takes the theme's colour, and the title bar gets its brushes
    /// (<c>TitleBack</c>, <c>TitleLine</c>). Child windows get the title bar of the main window (<see cref="ThemedChrome"/>).
    /// </summary>
    public static void Apply(ResourceDictionary resources, string? theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        HighContrast = ContrastPalette.IsOn;
        Current = HighContrast ? Dark : Known(theme);   // the contrast colours are worked out from the dark palette
        Retint(resources);
        BarColours(resources, Current);
        bool neon = Current == Neon;
        // the neon sunrise: the night sky from indigo through violet to magenta, a warm glow where the sun comes up, and a horizon line from cyan to orange
        resources["TitleBack"] = neon ? Across(0x1A0B33, 0, 0x2C0F4E, 0.45, 0x5A1468, 0.8, 0x8A1F5E, 1) : Solid(0x2D2D30);
        resources["TitleLine"] = neon ? Across(0x2DE2FF, 0, 0xB14CFF, 0.4, 0xFF4FD8, 0.75, 0xFF9A3D, 1) : Solid(0x2D2D30);
        resources["ToolbarBack"] = neon ? Down(0x26143F, 0, 0x1C1034, 1) : Solid(0x2D2D30);
        resources["StatusBack"] = neon ? Across(0x6A1FA0, 0, 0xC0218C, 0.5, 0xE84A5A, 0.85, 0xF5713C, 1) : Solid(0x007ACC);
        if (HighContrast) ContrastColours(resources, ContrastPalette.OfWindows());
        ThemedChrome.Register();
        NativeTitleBar.Register();
    }

    /// <summary>Gets a value indicating whether the Studio has the colours of the high contrast of Windows (read at the start).</summary>
    public static bool HighContrast { get; private set; }

    /// <summary>
    /// Gives a set of resources the colours of high contrast: greys become the back, a line or the text; a colour that cannot be read on the back becomes the text; the
    /// colours of Windows itself (SystemColors) are no longer replaced by those of the Studio.
    /// </summary>
    /// <param name="resources">The resources, and the sets merged into them.</param>
    /// <param name="palette">The colours of Windows.</param>
    public static void ContrastColours(ResourceDictionary resources, ContrastPalette palette)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(palette);
        foreach (ResourceDictionary merged in resources.MergedDictionaries) ContrastColours(merged, palette);
        foreach (object key in resources.Keys.Cast<object>().ToList())
        {
            if (key is ResourceKey system && system.GetType().Name == "SystemResourceKey")
            {
                resources.Remove(key);
                continue;
            }

            object value = resources[key];
            if (value is SolidColorBrush solid) resources[key] = Frozen(new SolidColorBrush(palette.Of(solid.Color)));
            else if (value is Color color) resources[key] = palette.Of(color);
            else if (value is GradientBrush gradient) resources[key] = Frozen(new SolidColorBrush(palette.Of(gradient.GradientStops[0].Color)));
        }

        foreach ((string key, Color color) in palette.Named())
        {
            if (resources.Contains(key)) resources[key] = Frozen(new SolidColorBrush(color));
        }
    }

    /// <summary>Gives the bar and menu brushes the colours of a theme: AMPLE Dark keeps App.xaml, AMPLE Neon takes <see cref="NeonBar"/> (stop by stop).</summary>
    /// <param name="resources">The resources that hold the brushes (App.xaml).</param>
    /// <param name="theme">The theme.</param>
    public static void BarColours(ResourceDictionary resources, string theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (Known(theme) != Neon) return;
        foreach ((string key, uint[] colours) in NeonBar)
        {
            switch (resources[key])
            {
                case SolidColorBrush when colours.Length == 1:
                    resources[key] = Frozen(new SolidColorBrush(Argb(colours[0])));
                    break;
                case GradientBrush gradient when gradient.GradientStops.Count == colours.Length:
                    GradientBrush copy = gradient.Clone();
                    for (int i = 0; i < colours.Length; i++) copy.GradientStops[i].Color = Argb(colours[i]);
                    resources[key] = Frozen(copy);
                    break;
                default:
                    throw new InvalidOperationException($"The bar colour {key} does not match its brush in App.xaml.");
            }
        }
    }

    /// <summary>The back of the block board: in AMPLE Neon a night sky with the glow of the sunrise at its horizon (the bottom).</summary>
    public static Brush BoardBack() => Current == Neon ? Down(0x140B26, 0, 0x170C2E, 0.55, 0x2A0E44, 0.9, 0x3A1250, 1) : Solid(0x1E1E1E);

    /// <summary>The glow under the neon line of a title bar (none in AMPLE Dark).</summary>
    public static Effect? TitleGlow() => Current == Neon ? new DropShadowEffect { Color = Color.FromRgb(0xFF, 0x4F, 0xD8), BlurRadius = 10, ShadowDepth = 0, Opacity = 0.85 } : null;

    /// <summary>The height of the neon line under a title bar (none in AMPLE Dark).</summary>
    public static double TitleLineHeight => Current == Neon ? 2 : 0;

    /// <summary>
    /// Gives the colours of a theme of a control library (the docking panels) the theme's colour: only the keys its class of keys names are looked up and set again on the
    /// element, so no other resource of that theme is made (asking a theme dictionary for all its values makes its windows and menus too).
    /// </summary>
    /// <param name="element">The element whose resources take the colours (the docking manager).</param>
    /// <param name="keys">The class whose public static fields are the resource keys of the colours.</param>
    public static void RetintKeys(FrameworkElement element, Type keys) => RetintKeys(element, keys, Current);

    /// <summary>The same as <see cref="RetintKeys(FrameworkElement, Type)"/> for a named theme (the tests pass it, so they never change <see cref="Current"/>).</summary>
    public static void RetintKeys(FrameworkElement element, Type keys, string theme)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(keys);
        if (!HighContrast && Known(theme) == Dark) return;
        foreach (System.Reflection.FieldInfo field in keys.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (field.GetValue(null) is not ResourceKey key) continue;
            object? value = element.TryFindResource(key);
            if (value is SolidColorBrush solid) element.Resources[key] = Frozen(new SolidColorBrush(HighContrast ? Map(solid.Color) : Map(solid.Color, theme)) { Opacity = solid.Opacity });
            else if (value is Color color) element.Resources[key] = HighContrast ? Map(color) : Map(color, theme);
        }
    }

    /// <summary>
    /// Re-colours a window of the docking panels that floats on its own (Z12): such a window loads the library's theme into its own resources and does not look
    /// in the docking manager's, so it gets the same re-colouring by the keys, once, when it has loaded (then the theme is in its resources).
    /// </summary>
    public static void RetintWhenLoaded(FrameworkElement element, Type keys, string theme)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.IsLoaded)
        {
            RetintKeys(element, keys, theme);
            return;
        }

        void Loaded(object sender, RoutedEventArgs e)
        {
            element.Loaded -= Loaded;
            RetintKeys(element, keys, theme);
        }

        element.Loaded += Loaded;
    }

    /// <summary>Gives every brush and colour of a set of resources (and of the sets merged into it) the theme's colour, in place.</summary>
    public static void Retint(ResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (Current == Dark) return;
        foreach (ResourceDictionary merged in resources.MergedDictionaries) Retint(merged);
        foreach (object key in resources.Keys.Cast<object>().ToList())
        {
            object value = resources[key];
            if (value is SolidColorBrush solid) resources[key] = Frozen(new SolidColorBrush(Map(solid.Color)) { Opacity = solid.Opacity });
            else if (value is Color color) resources[key] = Map(color);
            else if (value is GradientBrush gradient)
            {
                GradientBrush copy = gradient.Clone();
                foreach (GradientStop stop in copy.GradientStops) stop.Color = Map(stop.Color);
                resources[key] = Frozen(copy);
            }
        }
    }

    /// <summary>
    /// A grey of the dark palette: neutral, or a cool slate grey (blue a little above green, green not below red). The theme's own colours have less green than red, so a colour is
    /// never translated twice.
    /// </summary>
    private static bool Grey(Color c) => c.G >= c.R - 2 && c.B >= c.G - 2 && c.B - c.R <= 0x1C;

    /// <summary>A colour with alpha of the dark palette in the theme in use (what a view uses instead of <see cref="Color.FromArgb"/>).</summary>
    public static Color Argb(byte a, byte r, byte g, byte b) => Map(Color.FromArgb(a, r, g, b));

    private static Brush Solid(uint rgb) => Frozen(new SolidColorBrush(C(rgb)));

    // a gradient from left to right, or from top to bottom, of colour and offset pairs
    private static Brush Across(params double[] stops) => Gradient(stops, new Point(1, 0));

    private static Brush Down(params double[] stops) => Gradient(stops, new Point(0, 1));

    private static Brush Gradient(double[] stops, Point end)
    {
        GradientStopCollection list = [];
        for (int i = 0; i + 1 < stops.Length; i += 2) list.Add(new GradientStop(C((uint)stops[i]), stops[i + 1]));
        return Frozen(new LinearGradientBrush(list, new Point(0, 0), end));
    }

    private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + ((b - a) * t));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
