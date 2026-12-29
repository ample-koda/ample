using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Controls;
using AvalonDock.Layout;
using AvalonDock.Themes.VS2013.Themes;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The strip of tabs left of the open files, in the real main window: its panels and their order, whole names from top to bottom, the other panes as they were, a layout that was
/// saved before Source Control existed, a pane that moves, and the names and patterns that UI Automation and the keyboard use.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SideTabsTests
{
    private static readonly string[] Names = ["Project", "Source Control", "Sounds", "Toolbox", "Templates", "Outline"];

    [Fact]
    public void The_left_panels_stand_in_one_strip_with_whole_names_and_the_other_panes_keep_their_row() => Check(rig =>
    {
        LayoutAnchorablePaneControl left = Strip(rig.Window);
        TabItem[] tabs = Tabs(left);
        Assert.Equal(Names, tabs.Select(AutomationProperties.GetName));
        Assert.True(tabs[0].IsSelected);
        Rect[] places = [.. tabs.Select(t => new Rect(t.TranslatePoint(default, left), t.RenderSize))];
        Assert.All(places, p => Assert.True(p.Left < 1 && p.Height > p.Width && p.Bottom <= left.ActualHeight, $"{p}"));
        Assert.Equal(places.Select(p => p.Top).Order(), places.Select(p => p.Top));
        Assert.All(places.Zip(places.Skip(1)), pair => Assert.True(pair.First.Bottom <= pair.Second.Top + 0.5));
        foreach (TabItem tab in tabs)
        {
            TextBlock name = Drawn<TextBlock>(tab).Single();
            name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(tab.ActualHeight >= name.DesiredSize.Width, "cut off: " + name.Text);
        }

        LayoutAnchorablePaneControl[] rest = [.. DialogParts.All<LayoutAnchorablePaneControl>(rig.Window.Dock).Where(p => p != left)];
        Assert.NotEmpty(rest);
        Assert.All(rest, p => Assert.Equal(Dock.Bottom, p.TabStripPlacement));
        Assert.DoesNotContain(rest, p => Drawn<SideTabPanel>(p).Any());
    });

    [Fact]
    public void In_ample_metal_the_strips_with_names_are_metal_and_not_the_black_between_the_panels() => WpfThread.Run(() =>
    {
        using InTheme _ = new(StudioTheme.Metal);
        Check(rig =>
        {
            LayoutAnchorablePaneControl[] panes = [.. Drawn<LayoutAnchorablePaneControl>(rig.Window.Dock).Where(p => p.Items.Count > 1)];
            Assert.NotEmpty(panes);
            WpfThread.PumpUntil(() => panes.All(p => Drawn<AnchorablePaneTabPanel>(p).First().Background == StudioMaterials.TabStrip), 0);
            rig.Window.Dock.Layout.Descendents().OfType<LayoutAnchorable>().First(a => a.ContentId == "errors").ToggleAutoHide();
            WpfThread.PumpUntil(() => Drawn<StackPanel>(rig.Window.Dock.BottomSidePanel).FirstOrDefault()?.Background == StudioMaterials.TabStrip, 0);
        });
    });

    [Fact]
    public void A_strip_too_low_for_all_tabs_gets_a_second_column() => WpfThread.Run(() =>
    {
        SideTabPanel strip = new();
        for (int i = 0; i < 5; i++) strip.Children.Add(new Border { Width = 20, Height = 60 });
        strip.Measure(new Size(200, 150));
        Assert.Equal(60, strip.DesiredSize.Width);
        strip.Arrange(new Rect(0, 0, 60, 150));
        Assert.Equal([new Point(0, 0), new(0, 60), new(20, 0), new(20, 60), new(40, 0)], strip.Children.Cast<UIElement>().Select(c => c.TranslatePoint(default, strip)));
        strip.Measure(new Size(200, 600));
        Assert.Equal(new Size(20, 300), strip.DesiredSize);
    });

    [Fact]
    public void In_ample_metal_a_narrow_pane_keeps_every_name_whole_on_a_next_row() => WpfThread.Run(() =>
    {
        using InTheme _ = new(StudioTheme.Metal);
        Check(rig =>
        {
            ILayoutElement pane = (ILayoutElement)Item(rig.Window, "explorer").Parent;   // in front in every layout
            LayoutAnchorablePaneControl left = Settled(rig.Window, pane, Dock.Bottom);
            WpfThread.PumpUntil(() => Drawn<UnderTabPanel>(left).Any(), 0);
            ((LayoutAnchorablePane)pane).DockWidth = new GridLength(200);
            WpfThread.PumpUntil(() => Math.Abs(left.ActualWidth - 200) < 2, 0);
            rig.Window.UpdateLayout();
            UnderTabPanel strip = Drawn<UnderTabPanel>(left).Single();
            TabItem[] tabs = Tabs(left);
            Assert.Contains("Source Control", tabs.Select(AutomationProperties.GetName));
            foreach (TabItem tab in tabs)
            {
                TextBlock name = Drawn<TextBlock>(tab).Single();
                double shown = name.ActualWidth;
                name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(shown + 0.5 >= name.DesiredSize.Width, $"cut off: {name.Text}, {shown} of {name.DesiredSize.Width}");
                Rect place = new(tab.TranslatePoint(default, strip), tab.RenderSize);
                Assert.True(place.Left >= 0 && place.Right <= strip.ActualWidth + 0.5 && place.Bottom <= strip.ActualHeight + 0.5, $"{name.Text} {place}");
            }

            Assert.True(tabs.Select(t => t.TranslatePoint(default, strip).Y).Distinct().Count() > 1);
        });
    });

    [Fact]
    public void The_names_under_a_pane_go_to_a_next_row_when_the_width_is_used() => WpfThread.Run(() =>
    {
        UnderTabPanel strip = new();
        for (int i = 0; i < 5; i++) strip.Children.Add(new Border { Width = 60, Height = 25 });
        strip.Measure(new Size(150, 200));
        Assert.Equal(new Size(120, 75), strip.DesiredSize);
        strip.Arrange(new Rect(0, 0, 150, 75));
        Assert.Equal([new Point(0, 0), new(60, 0), new(0, 25), new(60, 25), new(0, 50)], strip.Children.Cast<UIElement>().Select(c => c.TranslatePoint(default, strip)));
        strip.Measure(new Size(600, 200));
        Assert.Equal(new Size(300, 25), strip.DesiredSize);
    });

    [Fact]
    public void A_layout_saved_before_source_control_gets_it_right_after_the_solution_explorer() => Check(rig =>
    {
        MainWindow window = rig.Window;
        Item(window, "source-control").Parent.RemoveChild(Item(window, "source-control"));
        Item(window, "toolbox").IsSelected = true;
        string old = window.SerializeDock()!;
        Assert.DoesNotContain("source-control", old);
        Assert.True(window.RestoreDock(old));
        LayoutAnchorablePaneControl left = Strip(window);
        Assert.Equal(Names, Tabs(left).Select(AutomationProperties.GetName));
        Assert.Equal("Toolbox", AutomationProperties.GetName(Tabs(left).Single(t => t.IsSelected)));   // what was in front stays

        // the person had closed the Project panel: the new tab goes beside what is still there, not to the bottom
        Item(window, "source-control").Parent.RemoveChild(Item(window, "source-control"));
        Item(window, "explorer").Hide();
        Assert.True(window.RestoreDock(window.SerializeDock()!));
        Assert.Equal(["Templates", "Source Control"], Tabs(Strip(window)).Select(AutomationProperties.GetName).SkipWhile(n => n != "Templates").Take(2));
    });

    [Fact]
    public void A_pane_on_the_right_has_its_row_and_gets_the_strip_when_it_moves_to_the_left() => Check(rig =>
    {
        MainWindow window = rig.Window;
        LayoutAnchorablePane pane = (LayoutAnchorablePane)Item(window, "explorer").Parent;
        Assert.True(SideTabs.IsLeft(pane));
        Assert.False(SideTabs.IsLeft((ILayoutElement)Item(window, "errors").Parent));
        Assert.False(SideTabs.IsLeft((ILayoutElement)Item(window, "properties").Parent));
        LayoutPanel around = (LayoutPanel)pane.Parent;
        PutAt(around, pane, around.Children.Count - 1);
        LayoutAnchorablePaneControl shown = Settled(window, pane, Dock.Bottom);
        Assert.Empty(Drawn<SideTabPanel>(shown));
        PutAt(around, pane, 0);
        shown = Settled(window, pane, Dock.Left);
        Assert.Single(Drawn<SideTabPanel>(shown));
    });

    // as a drag does it: out, and in at another place (a move inside the list tells nobody that the pane went)
    private static void PutAt(LayoutPanel around, LayoutAnchorablePane pane, int place)
    {
        around.Children.Remove(pane);
        around.Children.Insert(place, pane);
    }

    [Fact]
    public void Ui_automation_and_the_keyboard_choose_a_tab() => Check(rig =>
    {
        LayoutAnchorablePaneControl left = Strip(rig.Window);
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(left);
        AutomationPeer[] tabs = [.. peer.GetChildren().Where(p => p.GetAutomationControlType() == AutomationControlType.TabItem)];
        Assert.Equal(Names, tabs.Select(p => p.GetName()));
        ((ISelectionItemProvider)tabs[1].GetPattern(PatternInterface.SelectionItem)).Select();
        Assert.True(Item(rig.Window, "source-control").IsSelected);
        TabItem second = Tabs(left)[1];
        Assert.True(second.Focus());
        Assert.True(second.MoveFocus(new TraversalRequest(FocusNavigationDirection.Down)));
        Assert.True(Item(rig.Window, "sounds").IsSelected);
    });

    [Theory]
    [InlineData(StudioTheme.Dark)]
    [InlineData(StudioTheme.Neon)]
    public void Every_state_of_a_tab_can_be_read_in_both_themes(string theme) => WpfThread.Run(() =>
    {
        AvalonDock.DockingManager dock = new() { Theme = new AvalonDock.Themes.Vs2013DarkTheme() };
        StudioTheme.RetintKeys(dock, typeof(ResourceKeys), theme);
        ResourceDictionary look = new() { Source = new Uri("/Ample.Serendipity;component/SideTabs.xaml", UriKind.Relative) };
        Style tab = (Style)look["SideTab"];
        ControlTemplate drawn = (ControlTemplate)tab.Setters.OfType<Setter>().Single(s => s.Property == Control.TemplateProperty).Value;
        SetterBaseCollection[] states = [tab.Setters, .. drawn.Triggers.Select(t => (t as MultiDataTrigger)?.Setters ?? (t as MultiTrigger)?.Setters).OfType<SetterBaseCollection>()];
        Assert.Equal(4, states.Length);   // plain, chosen in use, chosen, under the mouse
        Color window = Colour(dock, ResourceKeys.Background, theme);
        foreach (SetterBaseCollection state in states)
        {
            Color text = Colour(dock, KeyOf(state, Control.ForegroundProperty), theme);
            Color back = Colour(dock, KeyOf(state, Control.BackgroundProperty), theme);
            double contrast = Contrast(text, back.A == 0 ? window : back);
            Assert.True(contrast >= 4.5, $"{theme}, {KeyOf(state, Control.ForegroundProperty)}: {contrast:0.0}");
        }
    });

    private static object KeyOf(SetterBaseCollection state, DependencyProperty property) =>
        ((DynamicResourceExtension)state.OfType<Setter>().Single(s => s.Property == property).Value).ResourceKey;

    // the keys of the docking theme are re-coloured on the dock; a brush of the Studio itself is still the dark one here
    private static Color Colour(FrameworkElement at, object key, string theme)
    {
        Color found = ((SolidColorBrush)at.FindResource(key)).Color;
        return key is string ? StudioTheme.Map(found, theme) : found;
    }

    // what is on the screen under an element (a tab's text is in no logical tree)
    private static IEnumerable<T> Drawn<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T deeper in Drawn<T>(child)) yield return deeper;
        }
    }

    private static double Contrast(Color one, Color two)
    {
        double a = Light(one), b = Light(two);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Light(Color c)
    {
        static double Part(byte v) => v <= 10 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
        return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
    }

    private static LayoutAnchorable Item(MainWindow window, string id) => window.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(p => p.ContentId == id);

    [Fact]
    public void The_assistant_stands_with_the_mixer_and_a_kept_layout_gets_it_there_once() => MainWindowRig.Check(rig =>
    {
        MainWindow window = rig.Window;
        System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(MainWindow).GetMethod("StudioPanels", own)!.Invoke(window, null);
        LayoutAnchorablePane low = (LayoutAnchorablePane)Item(window, "errors").Parent, right = (LayoutAnchorablePane)Item(window, "properties").Parent;
        Assert.Same(low, Item(window, "assistant").Parent);

        LayoutAnchorable assistant = Item(window, "assistant");
        PanelLayout kept = new();
        void Beside()
        {
            ((LayoutAnchorablePane)assistant.Parent).Children.Remove(assistant);
            right.Children.Add(assistant);
        }

        void Restored() => typeof(MainWindow).GetMethod("AssistantUnderTheSong", own)!.Invoke(window, [kept]);
        Beside();
        Restored();
        Assert.Same(low, assistant.Parent);
        Beside();   // the person puts it back: it stays
        Restored();
        Assert.Same(right, assistant.Parent);
    });

    private static LayoutAnchorablePaneControl Strip(MainWindow window) => Settled(window, (ILayoutElement)Item(window, "outline").Parent, Dock.Left);

    private static LayoutAnchorablePaneControl Settled(MainWindow window, ILayoutElement pane, Dock side)
    {
        LayoutAnchorablePaneControl? Find() => DialogParts.All<LayoutAnchorablePaneControl>(window.Dock).FirstOrDefault(p => ReferenceEquals(p.Model, pane));
        WpfThread.PumpUntil(() => Find() is { } found && found.TabStripPlacement == side, 0);
        window.UpdateLayout();
        return Find()!;
    }

    private static TabItem[] Tabs(LayoutAnchorablePaneControl pane) => [.. pane.Items.Cast<object>().Select(i => (TabItem)pane.ItemContainerGenerator.ContainerFromItem(i))];
}
