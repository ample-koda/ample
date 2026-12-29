using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The transport bar and the menus in each theme (owner, 2026-12-08): App.xaml holds the AMPLE Dark colour of every bar and menu brush, StudioTheme.NeonBar
/// the AMPLE Neon one, and no template or bar element writes a colour of its own.
/// </summary>
public sealed partial class BarThemeTests
{
    [Fact]
    public void Every_bar_and_menu_brush_has_its_colours_in_both_themes()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                ResourceDictionary app = Application.Current.Resources;
                List<string> keys = [.. BarKeys(app)];
                Assert.True(keys.Count > 40, "the bar and menu brushes are found (" + keys.Count + ")");
                foreach (string key in keys) Assert.True(StudioTheme.NeonBar.ContainsKey(key), key + " has no AMPLE Neon colour in StudioTheme.NeonBar");
                foreach (string key in StudioTheme.NeonBar.Keys) Assert.True(keys.Contains(key), key + " of NeonBar is not a brush of App.xaml");

                Assert.Equal(StudioTheme.NeonBar.Keys.Order(StringComparer.Ordinal), StudioTheme.MetalBar.Keys.Order(StringComparer.Ordinal));
                ResourceDictionary studio = Copy(app, keys);
                StudioTheme.BarColours(studio, StudioTheme.Metal);
                foreach (string key in keys)
                    Assert.Equal([.. StudioTheme.MetalBar[key].Select(v => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v))], Colours((Brush)studio[key]));

                ResourceDictionary dark = Copy(app, keys), neon = Copy(app, keys);
                StudioTheme.BarColours(dark, StudioTheme.Dark);
                StudioTheme.BarColours(neon, StudioTheme.Neon);
                foreach (string key in keys)
                {
                    Assert.Equal(Colours((Brush)app[key]), Colours((Brush)dark[key]));   // AMPLE Dark is App.xaml
                    Color[] want = [.. StudioTheme.NeonBar[key].Select(v => Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v))];
                    Assert.Equal(want, Colours((Brush)neon[key]));
                }

                // the two themes differ where the owner asked: the accent and the back of the bar
                Assert.NotEqual(Colours((Brush)dark["BarButtonOnBorder"]), Colours((Brush)neon["BarButtonOnBorder"]));
                Assert.Equal(Color.FromRgb(0x00, 0x7A, 0xCC), Colours((Brush)dark["BarButtonOnBorder"])[0]);
                Assert.Equal(Color.FromRgb(0xE3, 0x3D, 0x9A), Colours((Brush)neon["BarButtonOnBorder"])[0]);
                Assert.Equal(Color.FromRgb(0x3F, 0xD0, 0xFF), Colours((Brush)dark["BarDigits"])[0]);   // the LCD stays cyan
            }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Theory]
    [InlineData("BarToggle", "Outer", true)]
    [InlineData("BarSegment", "Face", false)]   // a chosen segment has the fill only (the mock)
    public void A_selected_bar_button_draws_the_selection_of_the_theme_in_use(string style, string part, bool bordered)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            ResourceDictionary app = Application.Current.Resources;
            string[] keys = [.. StudioTheme.NeonBar.Keys];
            Dictionary<string, object> before = keys.ToDictionary(k => k, k => app[k]);
            Window? win = null;
            try
            {
                foreach (string theme in new[] { StudioTheme.Dark, StudioTheme.Neon, StudioTheme.Metal })
                {
                    foreach (string key in keys) app[key] = before[key];
                    StudioTheme.BarColours(app, theme);
                    System.Windows.Controls.Primitives.ToggleButton button = new() { Style = (Style)app[style], IsChecked = true, Content = "x" };
                    win = new Window { Content = button, ShowActivated = false, Left = -4000, Top = -4000, Width = 200, Height = 80 };
                    win.Show();
                    button.UpdateLayout();
                    System.Windows.Controls.Border face = (System.Windows.Controls.Border)button.Template.FindName(part, button);
                    Assert.Equal(Colours((Brush)app["BarButtonOnBack"]), Colours(face.Background));
                    if (!bordered)
                    {
                        Assert.Equal(default, face.BorderThickness);   // no border at all
                        win.Close();
                        win = null;
                        continue;
                    }

                    Assert.Equal(Colours((Brush)app["BarButtonOnBorder"]), Colours(face.BorderBrush));
                    if (theme != StudioTheme.Dark) Assert.NotEqual(Color.FromRgb(0x00, 0x7A, 0xCC), Colours(face.BorderBrush)[0]);   // never the Dark accent
                    win.Close();
                    win = null;
                }
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                win?.Close();
                foreach (string key in keys) app[key] = before[key];
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void No_bar_or_menu_template_or_bar_element_writes_a_colour_of_its_own()
    {
        string root = RepoRoot(), app = File.ReadAllText(Path.Combine(root, "src", "Ample.Serendipity", "App.xaml"));
        string window = File.ReadAllText(Path.Combine(root, "src", "Ample.Serendipity", "MainWindow.xaml"));
        List<string> found = [];
        foreach (Match style in BarStyle().Matches(app)) found.AddRange(RawColours(style.Value).Select(c => style.Groups[1].Value + ": " + c));
        int menus = app.IndexOf("<Style TargetType=\"Menu\">", StringComparison.Ordinal);
        int context = app.IndexOf("<Style TargetType=\"ContextMenu\">", StringComparison.Ordinal);
        Assert.True(menus > 0 && context > menus, "the menu styles are found");
        int end = app.IndexOf("</Style>", app.IndexOf("</ControlTemplate>", context, StringComparison.Ordinal), StringComparison.Ordinal);
        found.AddRange(RawColours(app[menus..end]).Select(c => "menu styles: " + c));
        // the title bar with the menus and the project, and the transport bar down to its position bar
        int title = window.IndexOf("x:Name=\"MainMenu\"", StringComparison.Ordinal), chip = window.IndexOf("x:Name=\"TitleNeon\"", StringComparison.Ordinal);
        int bar = window.IndexOf("x:Name=\"TopBar\"", StringComparison.Ordinal), position = window.IndexOf("x:Name=\"Position\"", StringComparison.Ordinal);
        Assert.True(title > 0 && chip > title && bar > chip && position > bar, "the bar elements are found");
        found.AddRange(RawColours(window[title..chip]).Select(c => "title bar: " + c));
        found.AddRange(RawColours(window[bar..position]).Select(c => "transport bar: " + c));
        Assert.True(found.Count == 0, "colours outside the theme: " + string.Join(", ", found));
    }

    // a raw colour in markup: "#..." as an attribute value (White and other names are no theme colours either, but they are not in these parts)
    private static IEnumerable<string> RawColours(string xaml) => RawColour().Matches(xaml).Select(m => m.Value);

    private static IEnumerable<string> BarKeys(ResourceDictionary app) =>
        app.Keys.OfType<string>()
            .Where(k => (k.StartsWith("Bar", StringComparison.Ordinal) || k.StartsWith("Menu", StringComparison.Ordinal))
                && !k.StartsWith("BarThumb", StringComparison.Ordinal) && k != "BarTrack"   // the scroll bars: the palette translates them
                && app[k] is Brush)
            .Order(StringComparer.Ordinal);

    private static ResourceDictionary Copy(ResourceDictionary app, IEnumerable<string> keys)
    {
        ResourceDictionary copy = [];
        foreach (string key in keys) copy[key] = app[key];
        return copy;
    }

    private static Color[] Colours(Brush brush) => brush switch
    {
        SolidColorBrush solid => [solid.Color],
        GradientBrush gradient => [.. gradient.GradientStops.Select(s => s.Color)],
        _ => throw new InvalidOperationException(brush.GetType().Name),
    };

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [GeneratedRegex("<Style x:Key=\"(Bar(?!Page|Thumb)[A-Za-z]*)\"[\\s\\S]*?</Style>")]
    private static partial Regex BarStyle();

    [GeneratedRegex("=\"#[0-9A-Fa-f]{3,8}\"")]
    private static partial Regex RawColour();
}
