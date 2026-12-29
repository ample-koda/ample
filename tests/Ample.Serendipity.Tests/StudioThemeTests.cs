using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace Ample.Serendipity.Tests;

/// <summary>The themes of the Studio (plan/native-studio-neon-theme.md): AMPLE Dark is the colours of before, AMPLE Neon translates only the palette, and every window gets the title bar.</summary>
public sealed class StudioThemeTests
{
    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    [Fact]
    public void Dark_keeps_every_colour_and_neon_translates_the_palette()
    {
        foreach ((uint from, uint to) in StudioTheme.NeonTable)
        {
            Assert.Equal(C(from), StudioTheme.Map(C(from), StudioTheme.Dark));
            Assert.Equal(C(to), StudioTheme.Map(C(from), StudioTheme.Neon));
        }

        Assert.Equal(Color.FromArgb(0x80, 0x51, 0x20, 0x7E), StudioTheme.Map(Color.FromArgb(0x80, 0x09, 0x47, 0x71), StudioTheme.Neon));   // the alpha stays
        // nothing stays applied after a test: the views draw the colours they were written with. On the thread of the windows, where a check of a theme is over before the next begins
        WpfThread.Run(() => Assert.Equal(StudioTheme.Dark, StudioTheme.Current));
    }

    [Theory]
    [InlineData(0x19E3C8u)]   // Koda's teal
    [InlineData(0xFF4FD8u)]   // Koda's pink
    [InlineData(0x7ED56Fu)]   // the green of a built block
    [InlineData(0xF0C869u)]   // a group frame
    [InlineData(0xFFFFFFu)]
    [InlineData(0x000000u)]
    public void A_colour_that_is_not_a_grey_of_the_palette_stays(uint rgb) => Assert.Equal(C(rgb), StudioTheme.Map(C(rgb), StudioTheme.Neon));

    [Fact]
    public void A_grey_takes_the_tint_of_its_lightness_and_no_colour_is_translated_twice()
    {
        Color slate = StudioTheme.Map(C(0x262D35), StudioTheme.Neon);   // the back of a block card
        Assert.True(slate.R > slate.G && slate.B > slate.R, $"{slate} is not violet");
        Color previous = Colors.Black;
        for (int v = 0x10; v < 0xF8; v += 3)
        {
            if (StudioTheme.NeonTable.ContainsKey((uint)((v << 16) | (v << 8) | v))) continue;   // a grey of the table has its own colour
            Color grey = StudioTheme.Map(Color.FromRgb((byte)v, (byte)v, (byte)v), StudioTheme.Neon);
            Assert.Equal(grey, StudioTheme.Map(grey, StudioTheme.Neon));   // once translated, it stays
            Assert.True(grey.B >= previous.B, $"lighter greys stay lighter ({v:X2})");
            previous = grey;
        }

        foreach (uint to in StudioTheme.NeonTable.Values) Assert.Equal(C(to), StudioTheme.Map(C(to), StudioTheme.Neon));
    }

    [Theory]
    [InlineData(null, "metal")]
    [InlineData("", "metal")]
    [InlineData("dark", "dark")]
    [InlineData("neon", "neon")]
    [InlineData("metal", "metal")]
    [InlineData("DARK", "metal")]
    [InlineData("../../x", "metal")]
    public void A_theme_from_a_file_is_held_to_a_known_one(string? written, string expected)
    {
        Assert.Equal(expected, StudioTheme.Known(written));
        string file = Path.Combine(Path.GetTempPath(), "studio-theme-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        File.WriteAllText(file, written is null ? "{}" : "{\"Appearance\":{\"Look\":" + System.Text.Json.JsonSerializer.Serialize(written) + "}}");
        try
        {
            Assert.Equal(expected, StudioSettings.Load(file).Appearance.Theme);
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Equal(StudioTheme.Metal, new StudioSettings().Appearance.Theme);   // the default is AMPLE Metal
    }

    // a Studio from before AMPLE Metal wrote its default into every file: Neon there is no choice, Dark is one
    [Theory]
    [InlineData("neon", "metal")]
    [InlineData("dark", "dark")]
    [InlineData("studio", "metal")]
    public void A_settings_file_from_before_AMPLE_Metal_gets_the_new_default_once(string written, string expected)
    {
        string file = Path.Combine(Path.GetTempPath(), "studio-theme-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        File.WriteAllText(file, "{\"Appearance\":{\"Theme\":\"" + written + "\"}}");
        try
        {
            StudioSettings read = StudioSettings.Load(file);
            Assert.Equal(expected, read.Appearance.Theme);
            read.Appearance.Theme = StudioTheme.Neon;   // a choice of now
            Assert.True(read.Save(file));
            Assert.Equal(StudioTheme.Neon, StudioSettings.Load(file).Appearance.Theme);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_dialog_gets_the_title_bar_of_the_main_window_and_a_frameless_window_keeps_none() => OnSta(() =>
    {
        Window dialog = new() { Title = "A dialog", Content = new TextBlock { Text = "body" }, ResizeMode = ResizeMode.NoResize };
        ThemedChrome.Dress(dialog);
        Assert.NotNull(WindowChrome.GetWindowChrome(dialog));
        Border frame = Assert.IsType<Border>(dialog.Content);
        List<Button> buttons = [.. Descendants(frame).OfType<Button>()];
        Assert.Equal(["Close window"], buttons.Select(AutomationProperties.GetName));   // a window that cannot be resized has only Close
        Assert.Contains(Descendants(frame).OfType<TextBlock>(), t => t.Text == "body");
        dialog.Title = "Renamed";
        Assert.Contains(Descendants(frame).OfType<TextBlock>(), t => t.Text == "Renamed");   // the bar follows the title
        ThemedChrome.Dress(dialog);
        Assert.Same(frame, dialog.Content);   // given once

        Window sizable = new() { Content = new Grid(), ResizeMode = ResizeMode.CanResize };
        ThemedChrome.Dress(sizable);
        Assert.Equal(["Minimize", "Maximize", "Close window"], Descendants((Border)sizable.Content).OfType<Button>().Select(AutomationProperties.GetName));

        Window bare = new() { WindowStyle = WindowStyle.None, Content = new Grid() };
        ThemedChrome.Dress(bare);
        Assert.Null(WindowChrome.GetWindowChrome(bare));
        Assert.IsType<Grid>(bare.Content);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject d) continue;
            yield return d;
            foreach (DependencyObject below in Descendants(d)) yield return below;
        }
    }

    /// <summary>Stands in for the class of keys of a library theme (AvalonDock's ResourceKeys).</summary>
    private static class FloatKeys
    {
        public static readonly ComponentResourceKey Back = new(typeof(FloatKeys), "Back");
        public static readonly ComponentResourceKey Accent = new(typeof(FloatKeys), "Accent");
    }

    // a floating docking window loads the theme into its own resources (a merged dictionary) when it loads
    private static Border FloatingWindowStandIn()
    {
        Border floating = new();
        ResourceDictionary theme = new() { [FloatKeys.Back] = new SolidColorBrush(C(0x2D2D30)), [FloatKeys.Accent] = C(0x3F3F46) };
        floating.Resources.MergedDictionaries.Add(theme);
        return floating;
    }

    [Fact]
    public void A_floating_docking_window_takes_the_neon_colours_of_its_theme_keys_once_it_has_loaded() => OnSta(() =>
    {
        Assert.NotEqual(C(0x2D2D30), StudioTheme.Map(C(0x2D2D30), StudioTheme.Neon));   // the case means something: neon changes this grey
        Border floating = FloatingWindowStandIn();
        StudioTheme.RetintWhenLoaded(floating, typeof(FloatKeys), StudioTheme.Neon);
        Assert.Equal(C(0x2D2D30), ((SolidColorBrush)floating.Resources[FloatKeys.Back]).Color);   // not loaded yet: its theme may not be in its resources
        floating.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(StudioTheme.Map(C(0x2D2D30), StudioTheme.Neon), ((SolidColorBrush)floating.Resources[FloatKeys.Back]).Color);
        Assert.Equal(StudioTheme.Map(C(0x3F3F46), StudioTheme.Neon), (Color)floating.Resources[FloatKeys.Accent]);
        floating.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));   // loaded again (docked and floated): the colour is not translated twice
        Assert.Equal(StudioTheme.Map(C(0x2D2D30), StudioTheme.Neon), ((SolidColorBrush)floating.Resources[FloatKeys.Back]).Color);
    });

    [Fact]
    public void A_floating_docking_window_keeps_its_colours_in_ample_dark() => OnSta(() =>
    {
        Border floating = FloatingWindowStandIn();
        StudioTheme.RetintWhenLoaded(floating, typeof(FloatKeys), StudioTheme.Dark);
        floating.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(C(0x2D2D30), ((SolidColorBrush)floating.Resources[FloatKeys.Back]).Color);
        Assert.Equal(StudioTheme.Dark, StudioTheme.Current);   // the tests never change the theme of the process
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
