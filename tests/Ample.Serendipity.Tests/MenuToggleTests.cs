using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Ample.Serendipity.Tests;

/// <summary>A click on the button of an open menu closes it, and the next one opens it. The menus stay beside the screens and no real click is sent.</summary>
public sealed class MenuToggleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_click_that_closes_the_menu_of_a_button_does_not_open_it_again(bool popup) => Check((button, other) =>
    {
        int opened = 0;
        Action<bool> show = Opener(button, popup);
        button.Click += (_, _) =>
        {
            opened++;
            show(true);
        };
        Click(button);
        Assert.Equal(1, opened);

        MenuToggle.PressedOn = b => ReferenceEquals(b, button);
        show(false);   // Windows closes it when the mouse goes down
        Click(button);   // and gives the click to the button
        Assert.Equal(1, opened);
        Click(button);
        Assert.Equal(2, opened);

        MenuToggle.PressedOn = _ => false;
        show(false);   // Esc, or a click beside it
        Click(button);
        Assert.Equal(3, opened);
        show(false);
    });

    [Fact]
    public void A_click_on_another_button_and_a_menu_of_the_right_button_change_nothing() => Check((button, other) =>
    {
        int clicks = 0;
        Action<bool> show = Opener(button, popup: false);
        button.Click += (_, _) => clicks++;
        other.Click += (_, _) => clicks++;
        MenuToggle.PressedOn = _ => true;
        Click(other);
        show(true);   // not by a click of its own button
        show(false);
        Click(button);
        Assert.Equal(2, clicks);
    });

    [Fact]
    public void A_toggle_button_keeps_its_state_when_its_click_is_not_heard() => WpfThread.Run(() =>
    {
        MenuToggle.Use();
        ToggleButton button = new() { Content = "more", IsChecked = false };
        Window window = Beside(button);
        Action<bool> show = Opener(button, popup: false);
        button.Click += (_, _) => show(true);
        try
        {
            button.IsChecked = true;   // a toggle button turns itself over and then tells of the click
            Click(button);
            MenuToggle.PressedOn = _ => true;
            show(false);
            button.IsChecked = false;
            Click(button);
            Assert.True(button.IsChecked);
        }
        finally
        {
            MenuToggle.PressedOn = null;
            window.Close();
        }
    });

    private static void Check(Action<Button, Button> body) => WpfThread.Run(() =>
    {
        MenuToggle.Use();
        Button button = new() { Content = "rest" }, other = new() { Content = "Live" };
        Window window = Beside(new StackPanel { Children = { button, other } });
        try
        {
            body(button, other);
        }
        finally
        {
            MenuToggle.PressedOn = null;
            window.Close();
        }
    });

    private static Window Beside(UIElement content)
    {
        Window window = new() { Left = -9000, Top = -9000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, Content = content };
        window.Show();
        return window;
    }

    // opens and closes a menu or a popup of a button, and waits until it said so
    private static Action<bool> Opener(ButtonBase button, bool popup)
    {
        if (popup)
        {
            Popup one = new() { PlacementTarget = button, Placement = PlacementMode.AbsolutePoint, Child = new TextBlock { Text = "Agjpqy ÉÅ" } };
            (one.HorizontalOffset, one.VerticalOffset) = (-9000, -9000);
            MenuToggle.Of(one);
            return on => Turn(() => one.IsOpen = on);
        }

        ContextMenu menu = new() { PlacementTarget = button, Placement = PlacementMode.AbsolutePoint, Items = { new MenuItem { Header = "New pattern" } } };
        (menu.HorizontalOffset, menu.VerticalOffset) = (-9000, -9000);
        return on => Turn(() => menu.IsOpen = on);

        static void Turn(Action set)
        {
            set();
            WpfThread.PumpUntil(() => true, 60);
        }
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
}
