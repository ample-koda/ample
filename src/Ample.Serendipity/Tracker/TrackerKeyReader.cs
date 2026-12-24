using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Ample.Serendipity.Tracker;

/// <summary>Turns a key of Windows into the names that both Studios use: the place on the keyboard (<c>KeyQ</c>, <c>Digit1</c>) and the character that is printed there.</summary>
public static partial class TrackerKeyReader
{
    private const uint ToScan = 0;
    private const uint LeaveState = 4;   // ToUnicodeEx must not eat a dead key that is waiting

    // the places that a scan code has on every keyboard, 0x02 to 0x35
    private static readonly string[] Places =
    [
        "Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8", "Digit9", "Digit0", "Minus", "Equal", "Backspace", "Tab",
        "KeyQ", "KeyW", "KeyE", "KeyR", "KeyT", "KeyY", "KeyU", "KeyI", "KeyO", "KeyP", "BracketLeft", "BracketRight", "Enter", "ControlLeft",
        "KeyA", "KeyS", "KeyD", "KeyF", "KeyG", "KeyH", "KeyJ", "KeyK", "KeyL", "Semicolon", "Quote", "Backquote", "ShiftLeft", "Backslash",
        "KeyZ", "KeyX", "KeyC", "KeyV", "KeyB", "KeyN", "KeyM", "Comma", "Period", "Slash",
    ];

    /// <summary>The key of an event, also when Windows hides it behind Alt, a dead key or an input method.</summary>
    /// <param name="e">The event.</param>
    /// <returns>The key.</returns>
    public static Key KeyOf(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
    }

    /// <summary>The chord of an event.</summary>
    /// <param name="e">The event.</param>
    /// <returns>The chord.</returns>
    public static TrackerChord Of(KeyEventArgs e)
    {
        Key key = KeyOf(e);
        ModifierKeys mods = Keyboard.Modifiers;
        // AltGr comes in as Ctrl and Alt together: it only picks a character
        bool altGr = Keyboard.IsKeyDown(Key.RightAlt) && Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl) && key != Key.RightAlt;
        return Make(key, PlaceOf(key), altGr ? Printed(key, mods) : Printed(key, mods & ModifierKeys.Shift), altGr ? mods & ModifierKeys.Shift : mods);
    }

    /// <summary>Makes a chord of what is known about a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="place">Its place on the keyboard.</param>
    /// <param name="printed">The character it gives, or 0.</param>
    /// <param name="mods">The modifiers.</param>
    /// <returns>The chord: a modifier that is pressed alone does not count as its own modifier.</returns>
    public static TrackerChord Make(Key key, string place, char printed, ModifierKeys mods)
    {
        string name = NameOf(key) ?? (printed > ' ' ? printed.ToString() : key.ToString());
        return new TrackerChord(
            place, name, mods.HasFlag(ModifierKeys.Control) && name != "Control", mods.HasFlag(ModifierKeys.Shift) && name != "Shift", mods.HasFlag(ModifierKeys.Alt) && name != "Alt");
    }

    /// <summary>The place of a key from its scan code: 0x10 is <c>KeyQ</c> on every layout.</summary>
    /// <param name="scan">The scan code.</param>
    /// <returns>The place, or an empty text.</returns>
    public static string PlaceOf(uint scan) => scan is >= 2 and <= 0x35 ? Places[scan - 2] : string.Empty;

    private static string PlaceOf(Key key) => key switch
    {
        Key.Divide => "NumpadDivide",
        Key.Multiply => "NumpadMultiply",
        Key.Add => "NumpadAdd",
        Key.Subtract => "NumpadSubtract",
        >= Key.NumPad0 and <= Key.NumPad9 => "Numpad" + (key - Key.NumPad0),
        Key.LeftCtrl => "ControlLeft",
        Key.RightCtrl => "ControlRight",
        Key.LeftAlt => "AltLeft",
        Key.RightAlt => "AltRight",
        Key.CapsLock => "CapsLock",
        Key.Space => "Space",
        >= Key.F1 and <= Key.F12 => key.ToString(),
        Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Insert or Key.Delete => NameOf(key)!,
        _ => PlaceOf(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), ToScan)),
    };

    private static string? NameOf(Key key) => key switch
    {
        Key.Enter => "Enter",
        Key.Space => " ",
        Key.Tab => "Tab",
        Key.Back => "Backspace",
        Key.Delete => "Delete",
        Key.Insert => "Insert",
        Key.Escape => "Escape",
        Key.Up => "ArrowUp",
        Key.Down => "ArrowDown",
        Key.Left => "ArrowLeft",
        Key.Right => "ArrowRight",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Scroll => "ScrollLock",
        Key.CapsLock => "CapsLock",
        Key.LeftCtrl or Key.RightCtrl => "Control",
        Key.LeftShift or Key.RightShift => "Shift",
        Key.LeftAlt or Key.RightAlt => "Alt",
        >= Key.F1 and <= Key.F12 => key.ToString(),
        _ => null,
    };

    // the character of a key with these modifiers only: Ctrl would make a control sign of it. A dead key gives its sign.
    private static char Printed(Key key, ModifierKeys mods)
    {
        uint virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        byte[] state = new byte[256];
        if (mods.HasFlag(ModifierKeys.Shift)) state[0x10] = 0x80;
        if (mods.HasFlag(ModifierKeys.Control)) state[0x11] = 0x80;
        if (mods.HasFlag(ModifierKeys.Alt)) state[0x12] = 0x80;
        char[] text = new char[8];
        int count = ToUnicodeEx(virtualKey, MapVirtualKey(virtualKey, ToScan), state, text, text.Length, LeaveState, GetKeyboardLayout(0));
        return count == 0 ? '\0' : text[0];
    }

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint how);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] text, int size, uint flags, nint layout);

    [DllImport("user32.dll")]
    private static extern nint GetKeyboardLayout(uint thread);
}
