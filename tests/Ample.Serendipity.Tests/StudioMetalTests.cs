using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The theme AMPLE Metal: its colours can be read, its materials are made once, and the other themes stay as they were.</summary>
public sealed class StudioMetalTests
{
    private const int Hues = 17;

    // the brushes of a key and the flat ones they are in AMPLE Neon and AMPLE Dark
    private static readonly (string Key, string Same)[] Flat =
        [("KeyBack", "Field"), ("KeyDefaultBack", "Field"), ("KeyHover", "Hover"), ("KeyPressed", "Accent"), ("KeyOnBack", "Selection"), ("KeyLine", "Line"), ("HeadBack", "Chrome")];

    private static readonly string[] Dressed = ["KeyBack", "KeyHover", "KeyPressed", "KeyOnBack", "KeyDefaultBack", "HeadBack", "BarBack", "TitleBack", "StatusBack"];

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Of(uint dark) => StudioTheme.Map(C(dark), StudioTheme.Metal);

    private static void Readable(Color ink, Color back, string what)
    {
        double ratio = ContrastPalette.Ratio(ink, back);
        Assert.True(ratio >= ContrastPalette.Least, $"{what}: {ink} on {back} is {ratio:0.00}");
    }

    [Fact]
    public void The_theme_has_a_colour_for_every_colour_of_the_palette_and_translates_none_twice()
    {
        Assert.Equal(StudioTheme.NeonTable.Keys.Order(), StudioTheme.MetalTable.Keys.Order());
        foreach ((uint from, uint to) in StudioTheme.MetalTable)
        {
            Assert.Equal(C(to), Of(from));
            Assert.Equal(C(to), Of(to));
        }

        for (int v = 0x10; v < 0xF8; v++)
        {
            Color grey = Of((uint)((v << 16) | (v << 8) | v));
            Assert.Equal(grey, StudioTheme.Map(grey, StudioTheme.Metal));
        }
    }

    [Theory]
    [InlineData(0xF1F1F1u)]   // text
    [InlineData(0x9D9D9Du)]   // muted text
    [InlineData(0xCCCCCCu)]
    [InlineData(0xDCDCDCu)]
    [InlineData(0xF48771u)]   // an error
    [InlineData(0x5FB3FFu)]   // a link
    public void A_text_colour_can_be_read_on_every_flat_back(uint ink)
    {
        foreach (uint back in new uint[] { 0x1E1E1E, 0x252526, 0x2D2D30, 0x333337, 0x1B1B1C, 0x424245 }) Readable(Of(ink), Of(back), $"{ink:X6} on {back:X6}");
    }

    [Theory]
    [InlineData(0x007ACCu)]   // the accent
    [InlineData(0x094771u)]   // what is chosen
    [InlineData(0x3E3E40u)]   // under the pointer
    [InlineData(0x3F3F46u)]
    [InlineData(0x264F78u)]
    [InlineData(0x1C97EAu)]   // the active tab
    public void The_text_can_be_read_on_every_coloured_back(uint back) => Readable(Of(0xF1F1F1), Of(back), $"text on {back:X6}");

    [Fact]
    public void A_switch_that_is_on_looks_other_than_one_under_the_pointer()
    {
        Color edge = C(StudioTheme.MetalBar["BarButtonOnBorder"][0] & 0xFFFFFF);
        foreach (string back in new[] { "BarBack", "BarZoneBack" })
        {
            foreach (uint stop in StudioTheme.MetalBar[back]) Assert.True(ContrastPalette.Ratio(edge, C(stop & 0xFFFFFF)) >= 2, $"the edge on {stop:X8}");
        }

        foreach (uint stop in StudioTheme.MetalBar["BarButtonOnBack"])
        {
            Color on = C(stop & 0xFFFFFF);
            Assert.True(on.R - on.G >= 0x20, $"{on} has no colour");
        }
    }

    [Fact]
    public void The_texts_of_the_bar_and_the_menus_can_be_read_on_their_metal()
    {
        (string Ink, string Back)[] pairs =
        [
            ("BarButtonText", "BarButtonBack"), ("BarButtonText", "BarButtonHover"), ("BarButtonText", "BarButtonPressed"), ("BarButtonText", "BarButtonOnBack"),
            ("BarSegmentText", "BarSegmentBack"), ("BarText", "BarZoneBack"), ("BarMuted", "BarWellBack"), ("BarDigits", "BarLcdBack"),
            ("BarHintText", "BarLcdBack"), ("BarSongText", "BarLcdBack"), ("BarTransportGlyph", "BarButtonBack"),
            ("MenuText", "MenuBarBack"), ("MenuText", "MenuItemHover"), ("MenuText", "MenuItemOpen"), ("MenuText", "MenuDropBack"), ("MenuGestureText", "MenuDropBack"),
        ];
        foreach ((string ink, string back) in pairs)
        {
            foreach (uint stop in StudioTheme.MetalBar[back]) Readable(C(StudioTheme.MetalBar[ink][0] & 0xFFFFFF), C(stop & 0xFFFFFF), ink + " on " + back);
        }
    }

    [Fact]
    public void The_text_on_plates_keys_and_clips_can_be_read_in_every_group_colour()
    {
        Color dim = ((SolidColorBrush)StudioMaterials.DimInkBrush).Color;
        foreach ((Color stop, _) in StudioMaterials.KeyStops) Readable(StudioMaterials.LightInk, stop, "a key");
        foreach ((Color stop, _) in StudioMaterials.TabStops.Where(t => t.At > 0.2)) Readable(Colors.White, stop, "the tab of a file, where its name stands");
        Readable(((SolidColorBrush)StudioMaterials.QuietInk(false)).Color, ((SolidColorBrush)StudioMaterials.QuietBack).Color, "a quiet M or S");
        foreach ((Color stop, _) in StudioMaterials.WhiteKeyStops) Readable(StudioMaterials.DarkInk, stop, "a piano key");
        foreach ((Color stop, _) in StudioMaterials.StripStops(null)) Readable(dim, stop, "a strip");
        Color[] lights = [.. Enumerable.Range(0, Hues).Select(GroupColours.At), StudioMaterials.Pink, StudioMaterials.Amber, StudioMaterials.Green, StudioMaterials.Cyan];
        foreach (Color light in lights)
        {
            foreach ((Color stop, _) in StudioMaterials.StripStops(light)) Readable(dim, stop, $"a strip of {light}");
            foreach ((Color stop, _) in StudioMaterials.LitStops(light)) Readable(StudioMaterials.DarkInk, stop, $"a lit key of {light}");
            foreach ((Color stop, _) in StudioMaterials.HeadStops(light)) Readable(StudioMaterials.DarkInk, stop, $"the head of a clip or a strip of {light}");
            foreach ((Color stop, _) in StudioMaterials.BodyStops(light)) Readable(StudioMaterials.LightInk, stop, $"a clip of {light}");
        }
    }

    [Fact]
    public void A_group_has_the_same_colour_for_itself_and_its_blocks_and_neighbours_differ()
    {
        BoardGroup[] song = [.. Enumerable.Range(0, Hues + 1).Select(i => new BoardGroup("g" + i, "Group " + i, ["block" + i, "both"]))];
        GroupColours colours = GroupColours.Of(song);
        for (int i = 0; i <= Hues; i++)
        {
            Assert.Equal(GroupColours.At(i), colours.OfGroup("g" + i));
            Assert.Equal(GroupColours.At(i), colours.OfBlock("block" + i));
            Assert.NotEqual(GroupColours.At(i), GroupColours.At(i + 1));
        }

        Assert.Equal(GroupColours.At(0), colours.OfBlock("both"));   // a block of more groups: the first one
        Assert.Equal(GroupColours.At(0), GroupColours.At(Hues));
        Assert.Null(colours.OfBlock("alone"));
        Assert.Null(colours.OfBlock(null));
        Color purple = BlockTints.ColourOf("purple")!.Value;
        GroupColours tinted = GroupColours.Of(song, new Dictionary<string, Color> { ["block0"] = purple, ["alone"] = purple });
        Assert.Equal(purple, tinted.OfBlock("block0"));   // the tint of the person wins from the group
        Assert.Equal(purple, tinted.OfBlock("alone"));   // and needs no group
        Assert.Equal(GroupColours.At(0), tinted.OfGroup("g0"));
        Assert.Equal(GroupColours.At(0), tinted.OfGroupOf("block0"));
        Assert.Equal(purple, tinted.OfClip("block1", "alone"));   // the clip of an instrument with a tint
        Assert.Equal(GroupColours.At(1), tinted.OfClip("block1", null));
        Assert.Equal(GroupColours.At(1), tinted.OfBlock("block1"));
        Assert.Same(GroupColours.None, GroupColours.For(song));   // the tests draw in AMPLE Dark: no colours there
    }

    [Fact]
    public void The_metal_is_off_in_the_other_themes_and_their_keys_keep_the_flat_brushes() => OnSta(() =>
    {
        ResourceDictionary app = Application.Current.Resources;
        Assert.False(StudioMaterials.On);
        foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon })
        {
            using InTheme _ = new(theme);
            Assert.False(StudioMaterials.On);
            foreach ((string key, string same) in Flat)
                Assert.Equal(((SolidColorBrush)app[same]).Color, ((SolidColorBrush)app[key]).Color);
            Assert.Equal(new CornerRadius(0), app["KeyCorner"]);
        }
    });

    [Fact]
    public void In_ample_studio_the_keys_are_metal_and_every_brush_is_frozen() => OnSta(() =>
    {
        ResourceDictionary app = Application.Current.Resources;
        using (new InTheme(StudioTheme.Metal))
        {
            Assert.True(StudioMaterials.On);
            foreach (string key in Dressed)
            {
                Brush brush = Assert.IsAssignableFrom<Brush>(app[key]);
                Assert.True(brush.IsFrozen, key + " is frozen");
                Assert.IsNotType<SolidColorBrush>(brush);
            }

            Assert.Equal(new CornerRadius(4), app["KeyCorner"]);
        }

        Assert.False(StudioMaterials.On);
    });

    [Fact]
    public void A_material_is_made_once_and_frozen() => OnSta(() =>
    {
        Color colour = GroupColours.At(3);
        Assert.Same(StudioMaterials.LitKey(colour), StudioMaterials.LitKey(colour));
        Assert.Same(StudioMaterials.StripFace(colour), StudioMaterials.StripFace(colour));
        Assert.Same(StudioMaterials.ClipBody(colour), StudioMaterials.ClipBody(colour));
        Assert.Same(StudioMaterials.Cap(12), StudioMaterials.Cap(12));
        Assert.Same(StudioMaterials.Line(colour, 2), StudioMaterials.Line(colour, 2));
        Assert.True(StudioMaterials.LitKey(colour).IsFrozen && StudioMaterials.StripFace(colour).IsFrozen && StudioMaterials.ClipBody(colour).IsFrozen);
        Assert.True(StudioMaterials.Cap(12).IsFrozen && StudioMaterials.Line(colour, 2).IsFrozen);
    });

    [Fact]
    public void Every_material_draws_at_any_size_also_at_none() => OnSta(() =>
    {
        foreach (double size in new[] { 0.0, 0.5, 3, 9, 40, 300 })
        {
            DrawingVisual visual = new();
            using DrawingContext dc = visual.RenderOpen();
            Rect r = new(2, 2, size, size);
            StudioMaterials.Plate(dc, r, StudioMaterials.StripFace(null));
            StudioMaterials.Key(dc, r, null);
            StudioMaterials.Key(dc, r, StudioMaterials.Pink);
            StudioMaterials.Head(dc, r, GroupColours.At(1));
            StudioMaterials.Clip(dc, r, GroupColours.At(2), null, true);
            StudioMaterials.Step(dc, r, StudioMaterials.Cyan, true);
            StudioMaterials.Display(dc, r);
            StudioMaterials.Well(dc, r);
            StudioMaterials.Groove(dc, r);
            StudioMaterials.FaderCap(dc, r, true);
            StudioMaterials.Meter(dc, r, 0.6, true);
            StudioMaterials.Meter(dc, r, 2, false);
            StudioMaterials.PianoKey(dc, r, false, true);
            StudioMaterials.Led(dc, new Point(5, 5), size, StudioMaterials.Green);
            StudioMaterials.Knob(dc, new Point(5, 5), size, 0.7, 0.5, StudioMaterials.Cyan, focused: true);
        }
    });

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
