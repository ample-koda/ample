using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Serendipity.Controls;

namespace Ample.Serendipity.Tests;

/// <summary>A turn ends when something else takes the mouse, and the menu of a knob has the lines of its option (it had them behind a long press).</summary>
public sealed class SlowTurnTests
{
    private static readonly string[] OptionLines = ["Remove option", "Raw value"];

    [Fact]
    public void A_control_that_loses_the_mouse_is_not_turned_any_more() => WpfThread.Run(() =>
    {
        KnobControl knob = new() { Position = 0.5 };
        Lose(knob);
        knob.Position = 0.2;   // a control that is held keeps its own place
        Assert.Equal(0.2, knob.Position);

        FaderControl fader = new() { Position = 0.5 };
        List<double> written = [];
        fader.Committed += written.Add;
        Lose(fader);
        double pressed = fader.Position;
        Assert.Equal([pressed], written);   // the press moved it: that is kept
        fader.Position = 0.2;
        Assert.Equal(0.2, fader.Position);
    });

    [Fact]
    public void The_menu_of_a_knob_has_the_lines_of_its_option() => WpfThread.Run(() =>
    {
        List<string> acts = [];
        SectionRow row = new("cutoff", "filter1.cutoff", "800 Hz", true, null, string.Empty, "Hz", 20, 20000);
        FrameworkElement cell = OptionCard.Cell(row, (_, _) => { }, (id, path) => acts.Add(id + " " + path), false);
        KnobControl knob = Find(cell)!;
        List<MenuItem> items = [.. knob.ContextMenu!.Items.OfType<MenuItem>()];
        foreach (string line in OptionLines)
        {
            items.Single(i => (string)i.Header == line).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        WpfThread.PumpUntil(() => acts.Count == 2, 0);
        Assert.Equal(["remove filter1.cutoff", "raw filter1.cutoff"], acts);
    });

    private static KnobControl? Find(DependencyObject at) => at as KnobControl
        ?? LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>().Select(Find).FirstOrDefault(k => k is not null);

    private static void Lose(UIElement control)
    {
        control.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        control.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.LostMouseCaptureEvent });
    }
}
