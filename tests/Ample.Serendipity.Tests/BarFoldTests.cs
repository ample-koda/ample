using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The row of the transport bar folds, never overflows (owner, 2026-12-08): zones go into the » menu by their order, then the names go.</summary>
public sealed partial class BarFoldTests
{
    private static readonly string[] Labels = ["PlayLabel", "StopLabel", "RecLabel"];
    private static readonly string[] NeverFold = ["TransportZone", "Lcd", "Tempo"];
    private static readonly string[] Segments = ["BuildModeButton", "FuseModeButton", "PulseModeButton"];

    [Fact]
    public void Zones_fold_in_their_order_until_the_rest_fits()
    {
        // hints 170 (4), transport 300 (never), display 168 (never), toggles 180 (2), views 220 (1), master 140 (never), audio meter 80 (3)
        double[] widths = [170, 300, 168, 180, 220, 140, 80];
        int[] orders = [4, 0, 0, 2, 1, 0, 3];
        const double more = 30, gap = 8;
        Assert.Empty(BarFold.Choose(widths, orders, more, gap, 2000));
        Assert.Equal([4], BarFold.Choose(widths, orders, more, gap, 1200));       // the views first
        Assert.Equal([4, 3], BarFold.Choose(widths, orders, more, gap, 1100));    // then the toggles
        Assert.Equal([4, 3, 6], BarFold.Choose(widths, orders, more, gap, 900));  // then the audio meter
        Assert.Equal([4, 3, 6, 0], BarFold.Choose(widths, orders, more, gap, 700));   // then the hints
        Assert.Equal([4, 3, 6, 0], BarFold.Choose(widths, orders, more, gap, 100));   // the transport, the display and the master never fold
        foreach (double room in new double[] { 2000, 1200, 1100, 900, 700 })
        {
            IReadOnlyList<int> fold = BarFold.Choose(widths, orders, more, gap, room);
            double used = BarFold.Used(widths, fold, gap) + (fold.Count > 0 ? more + gap : 0);
            Assert.True(used <= room, room + ": " + used);
        }
    }

    [Theory]
    [InlineData(900, 1.0, false)]
    [InlineData(900, 1.0, true)]
    [InlineData(1280, 1.0, false)]
    [InlineData(1280, 1.0, true)]
    [InlineData(1600, 1.0, false)]
    [InlineData(1600, 1.0, true)]
    [InlineData(1280, 1.25, false)]
    [InlineData(1280, 1.25, true)]
    [InlineData(900, 1.5, false)]
    [InlineData(900, 1.5, true)]
    [InlineData(1280, 1.5, false)]
    [InlineData(1280, 1.5, true)]
    [InlineData(1600, 1.5, false)]
    [InlineData(1600, 1.5, true)]
    public void The_real_bar_never_runs_past_its_right_edge(int pixels, double scale, bool labels)
    {
        Exception? failure = null;
        string bar = BarMarkup();
        WpfThread.Run(() =>
        {
            try
            {
                Grid root = (Grid)XamlReader.Parse(bar);
                BarFold row = (BarFold)root.FindName("BarRow");
                foreach (UIElement name in Labels.Select(n => (UIElement)root.FindName(n)).Concat(ViewLabels(root)))
                {
                    name.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
                }

                // a window of that many pixels at that scale is pixels / scale units wide; the bar has 10 units of room on each side (laid out
                // without a window: nothing shows on the screen)
                double width = pixels / scale;
                Border host = new() { Padding = new Thickness(10, 6, 10, 0), Child = root };
                host.Measure(new Size(width, 120));
                host.Arrange(new Rect(0, 0, width, 120));
                host.UpdateLayout();
                double edge = row.DrawnRight();
                string where = $"{pixels} px at {scale:P0}, labels {labels}";
                Assert.True(edge <= row.ActualWidth + 0.5, $"{where}: the last zone ends at {edge:0.0} of {row.ActualWidth:0.0} (compact {row.IsCompact}, folded {row.Folded.Count})");
                // the zones that are drawn do not lie over each other
                FrameworkElement[] drawn = [.. row.Children.Cast<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible && !row.Folded.Contains(c)
                    && (!BarFold.GetIsOverflow(c) || row.HasMenu))];
                (double Left, double Right, string Name)[] spans = [.. drawn.Select(c => (c.TranslatePoint(default, row).X, c.TranslatePoint(default, row).X + c.ActualWidth, c.Name))
                    .OrderBy(x => x.Item1)];
                for (int i = 1; i < spans.Length; i++)
                {
                    Assert.True(spans[i].Left >= spans[i - 1].Right - 0.5, $"{pixels} px at {scale:P0}, labels {labels}: {spans[i].Name} lies over {spans[i - 1].Name} "
                        + string.Join(' ', spans.Select(x => $"{x.Name}={x.Left:0}-{x.Right:0}")));
                }

                foreach (string never in NeverFold)
                {
                    Assert.DoesNotContain((UIElement)root.FindName(never), row.Folded);
                }

                UIElement views = (UIElement)root.FindName("ViewsZone"), hints = (UIElement)root.FindName("Hints");
                UIElement[] menu = [.. row.Folded.Where(z => !BarFold.GetNoMenu(z))];   // what is in »
                if (pixels == 1600 && scale == 1.0)
                {
                    // a wide window shows everything; with the names on, only the view buttons go into »
                    Assert.Equal(labels ? [views] : [], menu);
                    Assert.Equal(!labels, row.Folded.Count == 0);
                    Assert.False(row.IsCompact);
                }

                if (!labels && row.Folded.Count == 0)
                {
                    // the order of the mock (B4/F4): hint, master, transport, display, toggles, audio meter, then the views at the right
                    string[] order = [.. spans.Select(x => x.Name)];
                    Assert.Equal(["Hints", "MasterZone", "TransportZone", "Lcd", "Tempo", "TogglesZone", "LoadZone", "ViewsZone"], order);
                    Assert.True(row.ActualWidth - spans[^1].Right < 1, "the views end at the right edge");
                }

                // the mock at 1280: everything fits; with the names on, only the view buttons go into »
                if (pixels == 1280 && scale == 1.0) Assert.Equal(labels ? [views] : [], menu);
                // the mock at 900: the views and the toggles go into », the audio meter stays in the row
                if (pixels == 900 && scale == 1.0 && !labels) Assert.Equal([views, (UIElement)root.FindName("TogglesZone")], menu);

                if (menu.Length > 0) Assert.True(((UIElement)root.FindName("OverflowButton")).TranslatePoint(default, row).X >= 0, "the » button is in the row");
                if (menu.Length > 0) Assert.Equal("OverflowButton", spans[^1].Name);   // » at the right end, as in the mock
                // the master folds last
                if (row.Folded.Contains((UIElement)root.FindName("MasterZone"))) Assert.Equal((UIElement)root.FindName("MasterZone"), row.Folded[^1]);
                // the hint panel goes first (owner, 2026-12-24) and has no line in »; then the views: nothing else is in » while they are in the row
                if (row.Folded.Count > 0) Assert.Equal(hints, row.Folded[0]);
                if (menu.Length > 0) Assert.Equal(views, menu[0]);
            }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void The_hint_panel_folds_first_and_comes_back_last_at_the_same_widths()
    {
        string bar = BarMarkup();
        WpfThread.Run(() =>
        {
            Grid root = (Grid)XamlReader.Parse(bar);
            BarFold row = (BarFold)root.FindName("BarRow");
            foreach (UIElement name in Labels.Select(n => (UIElement)root.FindName(n)).Concat(ViewLabels(root))) name.Visibility = Visibility.Collapsed;
            string At(double width)
            {
                root.Measure(new Size(width, 120));
                root.Arrange(new Rect(0, 0, width, 120));
                root.UpdateLayout();
                Assert.Equal(row.Folded.Any(z => ((FrameworkElement)z).Name != "Hints"), row.HasMenu);   // no » that opens an empty menu
                return string.Join(' ', row.Folded.Select(z => ((FrameworkElement)z).Name));
            }

            double[] widths = [.. Enumerable.Range(0, 200).Select(i => 1500.0 - (i * 4))];
            string[] down = [.. widths.Select(At)], up = [.. widths.Reverse().Select(At).Reverse()];
            Assert.Equal(down, up);   // one limit in both directions
            Assert.Equal(["", "Hints", "Hints ViewsZone", "Hints ViewsZone TogglesZone", "Hints ViewsZone TogglesZone LoadZone"], down.Distinct().Take(5));
        });
    }

    [Theory]
    [InlineData("BuildModeButton")]
    [InlineData("FuseModeButton")]
    [InlineData("PulseModeButton")]
    public void A_chosen_mode_segment_lies_inside_the_well_and_the_well_clips_its_corners(string chosen)
    {
        Exception? failure = null;
        string bar = BarMarkup();
        WpfThread.Run(() =>
        {
            try
            {
                Grid root = (Grid)XamlReader.Parse(bar);
                foreach (string name in Segments)
                {
                    ((System.Windows.Controls.Primitives.ToggleButton)root.FindName(name)).IsChecked = name == chosen;
                }

                root.Measure(new Size(1600, 120));
                root.Arrange(new Rect(0, 0, 1600, 120));
                root.UpdateLayout();
                Border well = (Border)root.FindName("ModeWell");
                FrameworkElement segments = (FrameworkElement)root.FindName("ModeSegments");
                System.Windows.Controls.Primitives.ToggleButton button = (System.Windows.Controls.Primitives.ToggleButton)root.FindName(chosen);
                // the inside of the well: within its 1 px edge
                Rect inside = new(well.BorderThickness.Left, well.BorderThickness.Top, well.ActualWidth - well.BorderThickness.Left - well.BorderThickness.Right,
                    well.ActualHeight - well.BorderThickness.Top - well.BorderThickness.Bottom);
                Rect bounds = button.TransformToAncestor(well).TransformBounds(new Rect(button.RenderSize));
                Assert.True(inside.Contains(bounds), $"{chosen} {bounds} lies inside the well {inside}");
                Assert.Equal(34, button.ActualHeight, 3);
                Assert.True(button.ActualWidth >= 62);
                // no border to sit under the well's edge
                Border face = (Border)button.Template.FindName("Face", button);
                Assert.Equal(default, face.BorderThickness);
                // the segments are clipped by the rounded inside of the well (radius 4 less the 1 px edge)
                RectangleGeometry clip = Assert.IsType<RectangleGeometry>(segments.Clip);
                Assert.Equal(3, clip.RadiusX);
                Assert.Equal(new Rect(segments.RenderSize), clip.Rect);
                Assert.Equal(4, well.CornerRadius.TopLeft);
                // the segments touch, no gap between them
                FrameworkElement[] row = [.. Segments.Select(n => (FrameworkElement)root.FindName(n))];
                for (int i = 1; i < row.Length; i++)
                {
                    double end = row[i - 1].TranslatePoint(default, segments).X + row[i - 1].ActualWidth;
                    Assert.Equal(end, row[i].TranslatePoint(default, segments).X, 3);
                }
            }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void The_menu_of_a_folded_zone_has_its_buttons_and_a_click_does_what_the_button_does()
    {
        WpfThread.Run(() =>
        {
            int clicks = 0;
            System.Windows.Controls.Primitives.ToggleButton loop = new() { IsChecked = false };
            AutomationProperties.SetName(loop, "Loop");
            loop.Click += (_, _) => clicks++;
            Button wave = new() { IsEnabled = false };
            AutomationProperties.SetName(wave, "Wave");
            StackPanel zone = new() { Orientation = Orientation.Horizontal, Children = { loop, wave, new Button() } };   // a button without a name is left out
            Window win = new() { Content = zone, ShowActivated = false, Left = -4000, Top = -4000, Width = 300, Height = 80 };
            win.Show();
            try
            {
                MenuItem[] items = [.. BarOverflow.Items(zone)];
                Assert.Equal(["Loop", "Wave"], items.Select(i => (string)i.Header));
                Assert.True(items[0].IsCheckable);
                Assert.False(items[0].IsChecked);
                Assert.False(items[1].IsEnabled);
                items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.True(loop.IsChecked);
                Assert.Equal(1, clicks);
                BarOverflow.Press(wave);   // a button that is off does nothing
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void Only_the_view_that_shows_is_lit_and_a_hidden_view_button_is_not_in_the_menu()
    {
        WpfThread.Run(() =>
        {
            System.Windows.Controls.Primitives.ToggleButton[] views = [.. Enumerable.Range(0, 6).Select(i => new System.Windows.Controls.Primitives.ToggleButton())];
            string[] names = ["Blocks", "Source", "Arrangement", "Piano roll", "Mixer", "Playlist"];
            for (int i = 0; i < views.Length; i++) AutomationProperties.SetName(views[i], names[i]);
            views[1].IsChecked = true;   // a click on Source flipped it, then the song showed the Mixer
            MainWindow.LightView(views, 4);
            Assert.Equal([false, false, false, false, true, false], views.Select(v => v.IsChecked == true));
            MainWindow.LightView(views, -1);   // no song
            Assert.All(views, v => Assert.False(v.IsChecked));

            views[5].Visibility = Visibility.Collapsed;   // the Playlist tab is off in the settings
            MainWindow.LightView(views, 2);
            StackPanel zone = new();
            foreach (var view in views) zone.Children.Add(view);
            MenuItem[] items = [.. BarOverflow.Items(zone)];
            Assert.Equal(names[..5], items.Select(i => (string)i.Header));
            Assert.Equal([false, false, true, false, false], items.Select(i => i.IsChecked));
        });
    }

    [Fact]
    public void A_folded_volume_is_a_menu_item_with_steps()
    {
        WpfThread.Run(() =>
        {
            Slider volume = new() { Minimum = 0, Maximum = 1, Value = 0.5 };
            AutomationProperties.SetName(volume, "Listening volume");
            StackPanel zone = new() { Children = { volume } };
            MenuItem item = Assert.Single(BarOverflow.Items(zone));
            Assert.Equal("Listening volume: 50 %", (string)item.Header);
            MenuItem[] steps = [.. item.Items.Cast<MenuItem>()];
            Assert.Equal(["100 %", "75 %", "50 %", "25 %", "0 %"], steps.Select(i => (string)i.Header));
            Assert.Equal([false, false, true, false, false], steps.Select(i => i.IsChecked));
            steps[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(0.75, volume.Value, 6);
        });
    }

    [Fact]
    public void The_access_key_of_a_folded_menu_finds_its_copy_in_more()
    {
        WpfThread.Run(() =>
        {
            MenuItem build = new() { Header = "_Build", Items = { new MenuItem { Header = "Build" } } };
            MenuItem help = new() { Header = "_Help", Items = { new MenuItem { Header = "About" } } };
            MenuItem view = new() { Header = "_View", Items = { new MenuItem { Header = "Blocks" } } };
            MenuItem more = new();
            UIElement[] folded = [build, help];
            MenuMirror.Fill(more, folded);
            Assert.Equal("_Help", (string)MenuMirror.OpenedCopy(more, folded, help)!.Header);   // the copy keeps the access key
            Assert.Equal("_Build", (string)MenuMirror.OpenedCopy(more, folded, build)!.Header);
            Assert.Null(MenuMirror.OpenedCopy(more, folded, view));   // a menu in the row keeps its own key
        });
    }

    [Fact]
    public void A_folded_menu_shows_no_hidden_item_and_runs_none_that_the_Studio_switched_off() => WpfThread.Run(() =>
    {
        RoutedUICommand act = new();
        int ran = 0;
        MenuItem hidden = new() { Header = "Hidden", Visibility = Visibility.Collapsed };
        MenuItem off = new() { Header = "Off", Command = act, IsEnabled = false };   // as a look at an older state does
        MenuItem on = new() { Header = "On", Command = act };
        MenuItem menu = new() { Header = "Menu", Items = { hidden, off, on } };
        hidden.Click += (_, _) => ran += 100;
        Window win = new() { Content = new Menu { Items = { menu } }, ShowActivated = false, Left = -9000, Top = -9000, Width = 200, Height = 80 };
        win.CommandBindings.Add(new CommandBinding(act, (_, _) => ran++));
        win.Show();
        try
        {
            MenuItem[] copies = [.. MenuMirror.Mirror(menu).Items.OfType<MenuItem>()];
            Assert.Equal([Visibility.Collapsed, Visibility.Visible, Visibility.Visible], copies.Select(c => c.Visibility));
            Assert.Equal([false, true], copies.Skip(1).Select(c => c.IsEnabled));
            foreach (MenuItem item in new[] { hidden, off, on }) MenuMirror.Press(item);
            Assert.Equal(1, ran);
        }
        finally
        {
            win.Close();
        }
    });

    [Fact]
    public void Menus_fold_from_the_right_and_the_badge_never_folds()
    {
        double[] widths = [40, 40, 42, 45, 55, 40, 45, 50, 50, 45];   // the badge, File, Edit, View, Project, Play, Build, Tools, Debug, Help
        Assert.Equal(0, MenuFold.Count(widths, 30, 1000));
        Assert.Equal(0, MenuFold.Count(widths, 30, widths.Sum()));
        Assert.Equal(1, MenuFold.Count(widths, 30, widths.Sum() - 10));    // Help (45) goes, » (30) comes
        Assert.Equal(2, MenuFold.Count(widths, 30, widths.Sum() - 20));    // Help and Debug
        Assert.Equal(9, MenuFold.Count(widths, 30, 10));                   // everything but the badge
    }

    [Theory]
    [InlineData(600, 1.0)]
    [InlineData(900, 1.0)]
    [InlineData(1280, 1.0)]
    [InlineData(600, 1.5)]
    [InlineData(900, 1.5)]
    [InlineData(1280, 1.5)]
    public void The_main_menu_stays_on_one_line_and_folds_into_more(int pixels, double scale)
    {
        Exception? failure = null;
        string bar = TitleMarkup();
        WpfThread.Run(() =>
        {
            Window? win = null;
            try
            {
                DockPanel root = (DockPanel)XamlReader.Parse(bar);
                Menu menu = (Menu)root.FindName("MainMenu");
                MenuItem more = (MenuItem)root.FindName("MenuMore");
                win = new Window { Width = pixels / scale, Height = 120, Content = root, ShowActivated = false, Left = -4000, Top = -4000 };
                win.Show();
                WpfThread.PumpUntil(() => menu.ActualWidth > 0, leastMs: 50, limitMs: 10_000);
                root.UpdateLayout();
                string where = $"{pixels} px at {scale:P0}";
                MenuItem[] tops = [.. menu.Items.OfType<MenuItem>()];
                MenuFold row = (MenuFold)VisualTreeHelper.GetParent(tops[0]);
                double first = tops[0].TranslatePoint(default, menu).Y;
                foreach (MenuItem top in tops.Where(t => !row.Folded.Contains(t) && (!ReferenceEquals(t, more) || row.Folded.Count > 0)))
                {
                    Point at = top.TranslatePoint(default, menu);
                    Assert.True(Math.Abs(at.Y - first) < 0.5, $"{where}: {top.Header} is on another line ({at.Y} against {first})");
                    Assert.True(at.X + top.ActualWidth <= menu.ActualWidth + 0.5, $"{where}: {top.Header} runs past the menu row");
                }

                Assert.True(menu.ActualHeight < tops[1].ActualHeight * 1.5 + 6, $"{where}: the menu row is {menu.ActualHeight} high");
                bool shown = more.TranslatePoint(default, menu).X >= 0;
                Assert.Equal(row.Folded.Count > 0, shown);   // » only when something folded
                Assert.DoesNotContain(tops[0], row.Folded);   // the badge stays
                if (pixels == 1280 && scale == 1.0) Assert.Empty(row.Folded);
                if (pixels == 600) Assert.NotEmpty(row.Folded);
                if (row.Folded.Count > 0)
                {
                    Assert.Same(tops[^2], row.Folded[^1]);   // Assistance is the first to go
                    MenuMirror.Fill(more, row.Folded);
                    Assert.Equal(row.Folded.Count, more.Items.Count);
                    Assert.Equal("A_ssistance", ((MenuItem)more.Items[^1]!).Header);
                }
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                win?.Close();
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_folded_menu_item_runs_the_same_handler_and_command_as_the_item()
    {
        WpfThread.Run(() =>
        {
            List<object> senders = [];
            MenuItem guide = new() { Header = "_Guide" };
            guide.Click += (s, _) => senders.Add(s);
            MenuItem lights = new() { Header = "Play li_ghts", IsCheckable = true };
            int ran = 0;
            RoutedCommand save = new();
            MenuItem saveItem = new() { Header = "_Save", Command = save };
            MenuItem help = new() { Header = "_Help", Items = { guide, new Separator(), lights, saveItem } };
            Menu menu = new() { Items = { help } };
            Window win = new() { Content = menu, ShowActivated = false, Left = -4000, Top = -4000, Width = 300, Height = 100 };
            win.CommandBindings.Add(new CommandBinding(save, (_, _) => ran++));
            win.Show();
            try
            {
                MenuItem copy = MenuMirror.Mirror(help);
                Assert.Equal("_Help", copy.Header);
                MenuItem[] items = [.. copy.Items.OfType<MenuItem>()];
                Assert.Equal(["_Guide", "Play li_ghts", "_Save"], items.Select(i => (string)i.Header));
                Assert.IsType<Separator>(copy.Items[1]);
                items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal([guide], senders);   // the item's own handler, with the item as sender
                items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.True(lights.IsChecked);
                items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(1, ran);
            }
            finally
            {
                win.Close();
            }
        });
    }

    // the title bar of MainWindow.xaml (badge, menus, project, window buttons), without its event handlers
    private static string TitleMarkup()
    {
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml"));
        int start = xaml.IndexOf("<DockPanel MinHeight=\"34\">", StringComparison.Ordinal);
        int end = xaml.IndexOf("</DockPanel>", start, StringComparison.Ordinal) + "</DockPanel>".Length;
        Assert.True(start > 0 && end > start, "the title bar is found in MainWindow.xaml");
        string row = Handler().Replace(xaml[start..end], string.Empty).Replace("<DockPanel MinHeight=\"34\">", "<DockPanel MinHeight=\"34\" " + Namespaces + ">", StringComparison.Ordinal);
        return row;
    }

    private const string Namespaces = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
        + "xmlns:local=\"clr-namespace:Ample.Serendipity;assembly=Ample.Serendipity\"";

    // the row of the bar as MainWindow.xaml writes it, without its event handlers, as a tree of its own
    // the names on the view buttons (shown by Show labels), as MainWindow.ViewLabels finds them
    private static IEnumerable<UIElement> ViewLabels(Grid root) =>
        ((Panel)((Border)((Border)root.FindName("ViewsZone")).Child).Child).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>()
            .Select(b => ((Panel)b.Content).Children.OfType<TextBlock>().Last());

    private static string BarMarkup()
    {
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml"));
        int start = xaml.IndexOf("<local:BarFold x:Name=\"BarRow\"", StringComparison.Ordinal);
        int end = xaml.IndexOf("</local:BarFold>", StringComparison.Ordinal) + "</local:BarFold>".Length;
        Assert.True(start > 0 && end > start, "the bar row is found in MainWindow.xaml");
        string row = Handler().Replace(xaml[start..end], string.Empty);
        return "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
            + "xmlns:local=\"clr-namespace:Ample.Serendipity;assembly=Ample.Serendipity\">" + row + "</Grid>";
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [GeneratedRegex("\\s(Click|ContextMenuOpening|SubmenuOpened|PreviewMouseDown|PreviewMouseUp|MouseMove|ValueChanged|Checked|Unchecked)=\"[^\"]*\"")]
    private static partial Regex Handler();

    [Theory]
    [InlineData(-50, 220)]
    [InlineData(0, 220)]
    [InlineData(100, 270)]
    [InlineData(400, 420)]
    [InlineData(5000, 420)]
    [InlineData(double.PositiveInfinity, 220)]
    public void A_zone_grows_with_half_of_the_room_that_is_left_up_to_its_most(double left, double wide) => Assert.Equal(wide, BarFold.Grown(220, 420, left));

    [Fact]
    public void The_hint_of_the_display_stands_on_one_line_where_there_is_room_and_nothing_folds_for_it() => WpfThread.Run(() =>
    {
        const string text = "Build · 0:00.000 · drag to seek, click switches the view";
        HintPanel hints = new() { MinWidth = StudioSizes.HintDisplay, Height = StudioSizes.Display, RestText = text };
        hints.MakeLow();
        BarFold.SetMostWidth(hints, StudioSizes.HintMost);
        BarFold.SetDockRight(hints, true);
        BarFold.SetFoldOrder(hints, 1);
        Border keys = new() { Width = 500 };
        BarFold row = new() { Children = { keys, hints } };
        double[] Lay(double width)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                row.Measure(new Size(width, 40));
                row.Arrange(new Rect(0, 0, width, 40));
                row.UpdateLayout();
            }

            TextBlock low = Texts(hints).Single(t => t.Text == text && t.TextWrapping == TextWrapping.Wrap);
            return [hints.ActualWidth, Math.Round(low.ActualHeight / 14), hints.TranslatePoint(new Point(hints.ActualWidth, 0), row).X];
        }

        Assert.Equal([420, 1, 1400], Lay(1400));
        Assert.Equal([220, 2, 728], Lay(728));   // 500, a gap of 8 and 220: no room left
        Assert.Empty(row.Folded);
        Lay(700);
        Assert.Equal([hints], row.Folded);
        Assert.Equal([420, 1, 1400], Lay(1400));
    });

    private static IEnumerable<TextBlock> Texts(DependencyObject at)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
            if (child is TextBlock text) yield return text;
            foreach (TextBlock inside in Texts(child)) yield return inside;
        }
    }
}
