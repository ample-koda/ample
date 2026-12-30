using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Ample.Serendipity.Tests.DialogParts;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>A double click on a bar that goes at the first click: what moves under the pointer does not get the second one.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SecondClickWindowTests
{
    [Fact]
    public void The_second_click_on_Undo_goes_nowhere_when_its_bar_is_gone() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        Button undo = All<Button>(rig.Window.HistoryNotice).Single(b => b.Content as string == "Undo");
        Assert.False(Press(undo, 1));
        Assert.False(Press(undo, 2));   // the bar is still there: its own buttons get every click
        Assert.True(Press(rig.Window.Dock, 2));
        Assert.True(Press(rig.Window.Dock, 3));

        Assert.False(Press(rig.Window.Dock, 1));   // a new click is a click again, and so is a double click that began there
        Assert.False(Press(rig.Window.Dock, 2));
    });

    [Fact]
    public void Every_bar_above_the_documents_keeps_its_second_click() => Check(rig =>
    {
        FrameworkElement[] bars = [.. ((DockPanel)rig.Window.MidiNotice.Parent).Children.OfType<FrameworkElement>()
            .SkipWhile(c => !ReferenceEquals(c, rig.Window.LookBanner)).TakeWhile(c => DockPanel.GetDock(c) == Dock.Top)];
        Assert.Contains(rig.Window.MidiNotice, bars);
        foreach (FrameworkElement bar in bars.Append(rig.Window.HistoryNotice))   // that one lies over the documents
        {
            Assert.False(Press(bar, 1));
            Assert.True(Press(rig.Window.Dock, 2), $"{bar.Name} is not in the list of SecondClick in MainWindow");
        }
    });

    // a press the way the window gets it; WPF itself counts the clicks, and only a test has to say the number
    private static bool Press(UIElement on, int clicks)
    {
        MouseButtonEventArgs press = new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent };
        PropertyInfo count = typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!;
        count.GetSetMethod(nonPublic: true)!.Invoke(press, [clicks]);
        on.RaiseEvent(press);
        return press.Handled;
    }
}
