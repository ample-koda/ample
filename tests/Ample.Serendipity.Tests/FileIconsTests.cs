using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The kind of a file decides its icon: one rule for the Solution Explorer and the tabs, and a setting to show it in the tabs.</summary>
public sealed class FileIconsTests
{
    [Theory]
    [InlineData("song.amplet", FileKind.Song)]
    [InlineData("C:\\music\\SONG.AMPLET", FileKind.Song)]
    [InlineData("fx.amplec", FileKind.Component)]
    [InlineData("a.seq", FileKind.Sequence)]
    [InlineData("a.mid", FileKind.Midi)]
    [InlineData("a.MIDI", FileKind.Midi)]
    [InlineData("a.wav", FileKind.Audio)]
    [InlineData("a.flac", FileKind.Audio)]
    [InlineData("a.sf2", FileKind.Instrument)]
    [InlineData("notes.md", FileKind.Text)]
    [InlineData("a.json", FileKind.Text)]
    [InlineData("noextension", FileKind.Other)]
    [InlineData("a.xyz", FileKind.Other)]
    [InlineData("", FileKind.Other)]
    public void The_kind_comes_from_the_extension_in_any_letter_case(string name, FileKind kind) => Assert.Equal(kind, FileIcons.KindOf(name));

    [Fact]
    public void Every_kind_has_a_glyph_and_a_colour_and_the_kinds_are_told_apart()
    {
        FileKind[] kinds = Enum.GetValues<FileKind>();
        Assert.All(kinds, k => Assert.False(string.IsNullOrEmpty(FileIcons.GlyphOf(k))));
        Assert.Equal(kinds.Length - 1, kinds.Where(k => k != FileKind.Other).Select(FileIcons.ColorOf).Distinct().Count());   // Text and Other share a glyph, not a colour
        Assert.NotEqual(FileIcons.GlyphOf(FileKind.Song), FileIcons.GlyphOf(FileKind.Component));
    }

    // a space is a glyph without a shape in every font: the same as an icon font that lacks the glyph (seen under Wine, where opening a song failed)
    [Theory]
    [InlineData(" ")]
    [InlineData("A")]
    public void A_glyph_with_or_without_a_shape_gives_a_visible_frozen_icon_of_16_by_16(string glyph) => WpfThread.Run(() =>
    {
        DrawingImage image = Assert.IsType<DrawingImage>(FileIcons.Draw(glyph, Colors.Red));
        Assert.True(image.IsFrozen);
        Assert.Equal(16, image.Width);
        Assert.Equal(16, image.Height);
        GeometryDrawing shape = Assert.IsType<GeometryDrawing>(Assert.IsType<DrawingGroup>(image.Drawing).Children[1]);
        Assert.Equal(Colors.Red, Assert.IsType<SolidColorBrush>(shape.Brush).Color);
        Assert.False(shape.Bounds.IsEmpty);
        Assert.True(new Rect(0, 0, 16, 16).Contains(shape.Bounds));
    });

    [Fact]
    public void The_tab_icon_setting_is_on_by_default_and_can_be_turned_off_in_the_catalog()
    {
        StudioSettings s = new();
        SettingItem item = SettingsCatalog.Items.Single(i => i.Title == "Icons in tabs");
        Assert.True((bool)item.Get(s));
        item.Set(s, false);
        Assert.False(s.Appearance.TabIcons);
        Assert.Contains(SettingsCatalog.Search("icon"), i => i.Title == "Icons in tabs");
    }
}
