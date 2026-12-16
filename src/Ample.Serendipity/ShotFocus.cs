using System.Windows;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The one rule for "this view shows the keyboard focus": the view has the keyboard focus, or, in a picture run only, the logical focus. A picture run never
/// activates its window (<see cref="ShotWindows"/>), so no view of it gets the keyboard focus; the logical focus stands in so that a picture of keyboard control
/// (the KEYS ring) still draws as a person sees it. Outside a picture run this is exactly <see cref="UIElement.IsKeyboardFocused"/>.
/// </summary>
internal static class ShotFocus
{
    /// <summary>Whether a view shows the keyboard focus (read where a view reads <see cref="UIElement.IsKeyboardFocused"/> to draw it).</summary>
    /// <param name="element">The view.</param>
    /// <returns>True when it has the keyboard focus, or the logical focus in a picture run.</returns>
    internal static bool Shows(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.IsKeyboardFocused || (ShotWindows.On && element.IsFocused);
    }

    /// <summary>Gives a view the focus, as a click or Tab would; in a picture run the logical focus too, as the keyboard focus cannot land there.</summary>
    /// <param name="element">The view.</param>
    internal static void Pretend(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.Focus();
        if (ShotWindows.On && !element.IsKeyboardFocused && FocusManager.GetFocusScope(element) is { } scope) FocusManager.SetFocusedElement(scope, element);
    }
}
