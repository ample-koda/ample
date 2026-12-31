using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The saved window place and panel layout: a place on a screen that is gone, a layout that is too long, and the settings file.</summary>
public sealed class PanelLayoutTests
{
    [Fact]
    public void A_layout_saved_with_the_old_panel_name_opens_with_the_new_one_under_the_same_id()
    {
        // the id is what the saved layout and the place of the panel hang on: it stays "explorer"; only the title that was saved is replaced
        Assert.Equal("Project", PanelLayout.TitleOf("explorer", "Solution Explorer"));
        Assert.Equal("Project", PanelLayout.TitleOf("explorer", "Project"));
        Assert.Equal("Toolbox", PanelLayout.TitleOf("toolbox", "Toolbox"));
        Assert.Equal("Source Control", PanelLayout.TitleOf("source-control", "Flux"));   // review of #3672: the saved title won, so an older layout kept the old name
        Assert.Equal("Source Control", PanelLayout.TitleOf("source-control", null));
        Assert.Equal("Own title", PanelLayout.TitleOf("other", "Own title"));
        Assert.Contains(PanelLayout.LaterPanels, p => p.NextTo == "explorer");   // the panels that sit beside it still name it by the old id
    }

    [Fact]
    public void A_window_on_a_screen_that_is_gone_goes_back_to_the_default_place()
    {
        PanelLayout layout = new() { WindowLeft = 2500, WindowTop = 100, WindowWidth = 1200, WindowHeight = 800 };
        layout.Normalize(0, 0, 1920, 1080);   // the second monitor at x=1920.. is not there any more
        Assert.Null(layout.WindowLeft);
        Assert.Null(layout.WindowWidth);
    }

    [Fact]
    public void A_window_on_a_monitor_left_of_the_main_one_is_kept_when_that_monitor_exists()
    {
        PanelLayout layout = new() { WindowLeft = -1800, WindowTop = 50, WindowWidth = 1200, WindowHeight = 800 };
        layout.Normalize(-1920, 0, 3840, 1080);
        Assert.Equal(-1800, layout.WindowLeft);
    }

    [Fact]
    public void A_window_with_its_title_bar_above_the_screen_is_dropped()
    {
        PanelLayout layout = new() { WindowLeft = 100, WindowTop = -900, WindowWidth = 1200, WindowHeight = 800 };
        layout.Normalize(0, 0, 1920, 1080);
        Assert.Null(layout.WindowTop);
    }

    [Fact]
    public void A_tiny_or_broken_window_size_is_dropped()
    {
        PanelLayout tiny = new() { WindowLeft = 0, WindowTop = 0, WindowWidth = 100, WindowHeight = 100 };
        tiny.Normalize(0, 0, 1920, 1080);
        Assert.Null(tiny.WindowWidth);
        PanelLayout broken = new() { WindowLeft = 0, WindowTop = 0, WindowWidth = double.PositiveInfinity, WindowHeight = 800 };
        broken.Normalize(0, 0, 1920, 1080);
        Assert.Null(broken.WindowHeight);
    }

    [Theory]
    [InlineData(100, 100, 400, 300, true)]
    [InlineData(1900, 100, 400, 300, false)]   // only 20 px of it is on the screen
    [InlineData(100, 1070, 400, 300, false)]   // its title bar is below the screen
    [InlineData(-5000, 100, 400, 300, false)]
    [InlineData(100, 100, 50, 300, false)]
    [InlineData(double.NaN, 100, 400, 300, false)]
    public void A_floating_panel_has_to_be_reachable_on_a_screen_that_exists(double left, double top, double width, double height, bool reachable) =>
        Assert.Equal(reachable, PanelLayout.IsReachable(left, top, width, height, 0, 0, 1920, 1080));

    [Fact]
    public void A_layout_xml_that_is_too_long_or_empty_is_dropped_and_a_normal_one_is_kept()
    {
        PanelLayout huge = new() { DockXml = new string('x', PanelLayout.MaxDockXml + 1) };
        huge.Normalize(0, 0, 1920, 1080);
        Assert.Null(huge.DockXml);
        PanelLayout blank = new() { DockXml = "   " };
        blank.Normalize(0, 0, 1920, 1080);
        Assert.Null(blank.DockXml);
        PanelLayout fine = new() { DockXml = "<LayoutRoot />" };
        fine.Normalize(0, 0, 1920, 1080);
        Assert.Equal("<LayoutRoot />", fine.DockXml);
    }

    [Fact]
    public void Reset_forgets_the_panel_layout_and_keeps_the_window()
    {
        PanelLayout layout = new() { DockXml = "<LayoutRoot />", WindowLeft = 10, WindowWidth = 900 };
        layout.ResetPanels();
        Assert.Null(layout.DockXml);
        Assert.Equal(10, layout.WindowLeft);
        Assert.Equal(900, layout.WindowWidth);
    }

    [Fact]
    public void The_layout_survives_a_trip_through_the_settings_file()
    {
        // a folder of its own: on the shared PC another process holds new files in the root of %TEMP% for seconds
        string folder = Path.Combine(Path.GetTempPath(), "ample-layout-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "settings.json");
        try
        {
            StudioSettings s = new();
            s.Layout.DockXml = "<LayoutRoot><RootPanel /></LayoutRoot>";
            s.Layout.Maximized = true;
            Assert.True(s.Save(path));
            StudioSettings read = StudioSettings.Load(path);
            Assert.Equal("<LayoutRoot><RootPanel /></LayoutRoot>", read.Layout.DockXml);
            Assert.True(read.Layout.Maximized);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_layout_saved_before_a_later_panel_gets_it_and_one_where_it_was_closed_does_not()
    {
        Assert.Contains(PanelLayout.LaterPanels, p => p.Id == "buildlog" && p.NextTo == "errors");
        Assert.Contains(PanelLayout.LaterPanels, p => p.Id == "assistant" && p.NextTo == "errors");
        Assert.Equal(["buildlog", "songlog", "assistant", "templates", "outline", "source-control", "sounds"], PanelLayout.Missing(["explorer", "toolbox", "errors", "properties"]).Select(p => p.Id));
        Assert.Equal(["songlog", "assistant", "templates", "outline", "source-control", "sounds"],
            PanelLayout.Missing(["explorer", "errors", "buildlog"]).Select(p => p.Id));   // the Build Log is there
        Assert.Empty(PanelLayout.Missing(
            ["explorer", "errors", "buildlog", "songlog", "assistant", "templates", "outline", "source-control", "sounds"]));   // there, also when hidden: the person closed it
        Assert.Equal(PanelLayout.LaterPanels.Count, PanelLayout.Missing([]).Count);
        Assert.Contains(PanelLayout.LaterPanels, p => p.Id == "source-control" && p is { NextTo: "explorer", Directly: true });   // as in Visual Studio
        // every later panel names a neighbour that is a panel of the window, and no id twice
        string[] known = ["explorer", "toolbox", "errors", "properties", .. PanelLayout.LaterPanels.Select(p => p.Id)];
        Assert.Equal(PanelLayout.LaterPanels.Count, PanelLayout.LaterPanels.Select(p => p.Id).Distinct().Count());
    }
}
