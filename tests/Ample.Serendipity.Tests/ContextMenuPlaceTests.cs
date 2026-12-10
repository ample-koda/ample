using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The right-click menu of the code editor opens under the clicked line, else above it, never over it; a menu too tall for both sides is capped and scrolls.
/// The menu is opened the way a right click opens it: the routed ContextMenuOpening event on the text view, as WPF's context menu service raises it.
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class ContextMenuPlaceTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static readonly string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\n"
        + string.Concat(Enumerable.Range(1, 60).Select(i => $"midi-clip c{i} {{\n  notes 1:0:1:45:100 1:2:1:43:90\n}}\n"));

    private static bool Over(Rect a, Rect b) => a.Top < b.Bottom - 0.5 && b.Top < a.Bottom - 0.5;

    // raises ContextMenuOpening on the text view as WPF does for a right click at a point of the view (or for the menu key: -1, -1)
    private static void RightClick(UIElement view, double x, double y)
    {
        ConstructorInfo make = typeof(ContextMenuEventArgs).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single(c => c.GetParameters().Length == 4);
        ContextMenuEventArgs e = (ContextMenuEventArgs)make.Invoke([view, true, x, y]);
        e.RoutedEvent = FrameworkElement.ContextMenuOpeningEvent;
        view.RaiseEvent(e);
    }

    private static Rect OnScreen(FrameworkElement element)
    {
        Matrix toDip = PresentationSource.FromVisual(element)!.CompositionTarget.TransformFromDevice;
        return new Rect(toDip.Transform(element.PointToScreen(new Point(0, 0))), toDip.Transform(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight))));
    }

    // a window at the given top and height; right-clicks the line lineOf picks; gives the menu's rect on the screen, the line's rect and whether the menu scrolls
    private static (Rect Menu, Rect Line, int CaretLine, bool Scrolls) Open(double windowTop, double windowHeight, Func<CodeEditor, int> lineOf, double fontSize = 12)
    {
        Rect area = SystemParameters.WorkArea;
        CodeEditor editor = new() { Assist = new SongLanguage(Spec, t => Parser.Parse(t, Spec)) };
        Window win = new() { Width = 700, Height = windowHeight, Left = area.Left + 20, Top = windowTop, Content = editor, WindowStartupLocation = WindowStartupLocation.Manual };
        win.Show();
        editor.Text = Song;
        win.UpdateLayout();
        ContextMenu menu = editor.Editor.ContextMenu;
        try
        {
            var view = editor.Editor.TextArea.TextView;
            int line = lineOf(editor);
            var visual = view.GetVisualLine(line) ?? throw new InvalidOperationException("the line is not shown");
            menu.FontSize = fontSize;   // a big font makes a menu taller than either side of the line
            RightClick(view, 60, visual.VisualTop - view.ScrollOffset.Y + 4);
            WpfThread.PumpUntil(() => menu.IsOpen && menu.IsLoaded && menu.ActualHeight > 0, leastMs: 0, limitMs: 5000);
            ScrollViewer? scroll = Find<ScrollViewer>(menu);
            return (OnScreen(menu), editor.LineScreenRect(line)!.Value, editor.Editor.TextArea.Caret.Line, scroll is { ScrollableHeight: > 0 });
        }
        finally
        {
            menu.IsOpen = false;
            win.Close();
        }
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }

        return null;
    }

    [Fact]
    public void A_right_click_on_a_line_near_the_top_opens_the_menu_under_it_and_moves_the_caret_there() => WpfThread.Run(() =>
    {
        (Rect menu, Rect line, int caret, _) = Open(SystemParameters.WorkArea.Top + 10, 300, _ => 3);
        Assert.False(Over(menu, line), $"menu {menu} over line {line}");
        Assert.True(menu.Top >= line.Bottom, $"menu {menu} line {line}");
        Assert.Equal(3, caret);
    });

    [Fact]
    public void A_right_click_on_a_line_near_the_bottom_of_the_screen_opens_the_menu_above_it() => WpfThread.Run(() =>
    {
        Rect area = SystemParameters.WorkArea;
        (Rect menu, Rect line, _, _) = Open(area.Bottom - 300, 300, e => e.Editor.TextArea.TextView.VisualLines[^1].FirstDocumentLine.LineNumber - 1);
        Assert.False(Over(menu, line), $"menu {menu} over line {line}");
        Assert.True(menu.Bottom <= line.Top, $"menu {menu} line {line}");
    });

    [Fact]
    public void In_a_window_taller_than_the_screen_a_menu_too_tall_for_both_sides_is_capped_on_the_larger_side_and_scrolls() => WpfThread.Run(() =>
    {
        Rect area = SystemParameters.WorkArea;
        // the window reaches past the screen at both ends (the VM: a window of 820 on a screen of 800); the line sits at 35 % of the screen, as on the VM
        (Rect menu, Rect line, _, bool scrolls) = Open(area.Top - 60, area.Height + 120, e =>
        {
            var view = e.Editor.TextArea.TextView;
            double middle = view.PointFromScreen(PresentationSource.FromVisual(view)!.CompositionTarget.TransformToDevice.Transform(new Point(0, area.Top + (area.Height * 0.35)))).Y;
            return view.VisualLines.First(v => v.VisualTop - view.ScrollOffset.Y >= middle).FirstDocumentLine.LineNumber;
        }, fontSize: 72);
        Assert.False(Over(menu, line), $"menu {menu} over line {line}");
        // the larger side is below: under the line, capped 8 px from the bottom of the work area (WPF alone would push it up over the line)
        Assert.True(menu.Top >= line.Bottom && menu.Bottom <= area.Bottom - 7.5, $"menu {menu} not under line {line} inside the work area {area}");
        Assert.True(scrolls, "a capped menu scrolls");
    });

    [Fact]
    public void The_place_is_under_the_line_else_above_else_the_larger_side_capped()
    {
        Rect area = new(0, 0, 1000, 800);
        Assert.Equal((10, 122, 300), CodeEditor.MenuPlace(new Rect(0, 100, 600, 20), new Size(200, 300), area, 10));
        Assert.Equal((10, 398, 300), CodeEditor.MenuPlace(new Rect(0, 700, 600, 20), new Size(200, 300), area, 10));
        Assert.Equal((792, 122, 300), CodeEditor.MenuPlace(new Rect(0, 100, 600, 20), new Size(200, 300), area, 950));
        // the VM case of #2184: a 586 px menu, 507 px below the line and 278 above on a screen of 800: below, capped to the room less the edge
        Assert.Equal((569, 295, 497), CodeEditor.MenuPlace(new Rect(0, 278, 1280, 15), new Size(246, 586), area with { Width = 1280 }, 569));
        // more room above: above, capped, from the top edge
        Assert.Equal((10, 8, 690), CodeEditor.MenuPlace(new Rect(0, 700, 600, 20), new Size(200, 900), area, 10));
    }
}
