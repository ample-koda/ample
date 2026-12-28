using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// A click on the button of an open menu closes the menu. Windows closes a menu when the mouse goes down outside it and gives that same click to the button, which opened the menu again.
/// One rule for every button: the click that closed its menu does nothing else.
/// </summary>
internal static class MenuToggle
{
    private const int SameClickMs = 1000;   // a menu tells that it is open a moment after the click; a press that is held longer than this is a new click
    private static readonly DependencyPropertyDescriptor ContextOpen = DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu));
    private static readonly DependencyPropertyDescriptor PopupOpen = DependencyPropertyDescriptor.FromProperty(Popup.IsOpenProperty, typeof(Popup));

    [ThreadStatic]
    private static (WeakReference<ButtonBase>? Button, long At) opener;   // the last button that was clicked

    [ThreadStatic]
    private static (WeakReference<ButtonBase>? Button, long At) closed;   // the button whose menu was closed by a press on it

    static MenuToggle()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler(Clicked));   // before the handlers of the button itself
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is ContextMenu { PlacementTarget: ButtonBase button } menu) Watch(menu, ContextOpen, button, () => menu.IsOpen);
        }));
    }

    /// <summary>Gets or sets how to know that the mouse is down on a button (a test gives its own).</summary>
    [field: ThreadStatic]
    internal static Func<ButtonBase, bool>? PressedOn { get; set; }

    /// <summary>Turns the rule on for the program; more than once is fine.</summary>
    internal static void Use()
    {
        // the static constructor does it
    }

    /// <summary>Holds a popup of a button to the rule too: a popup, unlike a menu, says nothing to its class.</summary>
    /// <param name="popup">The popup; its placement target is the button.</param>
    internal static void Of(Popup popup) => popup.Opened += (_, _) =>
    {
        if (popup.PlacementTarget is ButtonBase button) Watch(popup, PopupOpen, button, () => popup.IsOpen);
    };

    private static void Watch(DependencyObject menu, DependencyPropertyDescriptor open, ButtonBase button, Func<bool> isOpen)
    {
        if (!Is(opener, button) || !isOpen()) return;   // a menu of the right button leaves the click of the left one alone
        void Changed(object? sender, EventArgs e)
        {
            if (isOpen()) return;
            open.RemoveValueChanged(menu, Changed);
            if ((PressedOn ?? IsPressed)(button)) closed = (new WeakReference<ButtonBase>(button), Environment.TickCount64);
        }

        open.AddValueChanged(menu, Changed);
    }

    private static void Clicked(object sender, RoutedEventArgs e)
    {
        if (sender is not ButtonBase button || !ReferenceEquals(e.OriginalSource, button)) return;
        bool same = Is(closed, button);
        closed = default;
        if (!same)
        {
            opener = (new WeakReference<ButtonBase>(button), Environment.TickCount64);
            return;
        }

        e.Handled = true;
        if (button is ToggleButton toggle) toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.IsChecked != true);   // it turned itself over before it told of the click
    }

    private static bool Is((WeakReference<ButtonBase>? Button, long At) kept, ButtonBase button) =>
        kept.Button is { } weak && weak.TryGetTarget(out ButtonBase? was) && ReferenceEquals(was, button) && Environment.TickCount64 - kept.At < SameClickMs;

    private static bool IsPressed(ButtonBase button) =>
        Mouse.LeftButton == MouseButtonState.Pressed && button.IsVisible && new Rect(button.RenderSize).Contains(Mouse.GetPosition(button));
}
