using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>Each kind of notice has its own colour and icon, and the notices sit in the document area above its view tabs (Z15).</summary>
public sealed class ToastLookTests
{
    [Fact]
    public void Success_warning_and_error_never_share_a_colour_or_an_icon()
    {
        ToastKind[] kinds = [ToastKind.Info, ToastKind.Warning, ToastKind.Error];
        Assert.Equal(3, kinds.Select(k => ToastLook.Of(k).Edge).Distinct().Count());
        Assert.Equal(3, kinds.Select(k => ToastLook.Of(k).Glyph).Distinct().Count());
        Assert.All(kinds, k => Assert.Single(ToastLook.Of(k).Glyph));
    }

    [Fact]
    public void The_kinds_stay_apart_in_both_themes()
    {
        // AMPLE Neon gives the error colour its own pink and leaves the warning amber and the success green: three colours in each theme
        ToastKind[] kinds = [ToastKind.Info, ToastKind.Warning, ToastKind.Error];
        foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon })
        {
            Assert.Equal(3, kinds.Select(k => StudioTheme.Map(ToastLook.Of(k).Edge, theme)).Distinct().Count());
        }
    }

    [Theory]
    [InlineData(ToastKind.Error, "Problem: ")]
    [InlineData(ToastKind.Warning, "Warning: ")]
    [InlineData(ToastKind.Info, "")]
    public void A_screen_reader_hears_the_kind_first(ToastKind kind, string spoken) => Assert.Equal(spoken, ToastLook.Of(kind).Spoken);

    [Fact]
    public void The_notices_go_to_the_bottom_right_of_the_document_area_above_its_view_tabs()
    {
        // the window's grid is 1280 x 740; the document area is 270..962 wide and ends at 600 (the Error List is below it, Properties to the right)
        Thickness margin = ToastLook.Margin(new Rect(270, 80, 692, 520), new Size(1280, 740))!.Value;
        Assert.Equal(1280 - 962 + 14, margin.Right);
        Assert.Equal(740 - 600 + ToastLook.BelowTabs, margin.Bottom);
        Assert.Equal(0, margin.Left);
        Assert.Equal(0, margin.Top);
    }

    [Fact]
    public void Without_a_usable_document_area_the_corner_of_the_window_is_kept()
    {
        Assert.Null(ToastLook.Margin(Rect.Empty, new Size(1280, 740)));
        Assert.Null(ToastLook.WideMargin(Rect.Empty, new Size(1280, 740)));
        Assert.Equal(new Thickness(284, 0, 332, 180), ToastLook.WideMargin(new Rect(270, 80, 692, 520), new Size(1280, 740)));
        Assert.Null(ToastLook.Margin(new Rect(0, 0, 150, 400), new Size(1280, 740)));   // too narrow for a notice
        Assert.Null(ToastLook.Margin(new Rect(0, 0, 600, 80), new Size(1280, 740)));    // too low
    }
}
