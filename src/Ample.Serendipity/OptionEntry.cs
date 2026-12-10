using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a typed entry does.</summary>
public enum OptionEntryAction
{
    /// <summary>Nothing changed (the text is the previous one, or empty).</summary>
    Unchanged,

    /// <summary>The entry is valid: it is written.</summary>
    Write,

    /// <summary>The entry is invalid: nothing is written, the field keeps it and shows the error.</summary>
    Refused,

    /// <summary>The field goes back to the previous value; nothing is written.</summary>
    Reverted,
}

/// <summary>The result of a typed entry.</summary>
/// <param name="Action">What happens.</param>
/// <param name="Write">The text to write (with the unit), or null.</param>
/// <param name="Shown">The text the field shows afterwards.</param>
/// <param name="Error">The reason of a refused entry (<c>20 to 20000 Hz</c>), or null.</param>
public sealed record OptionEntryResult(OptionEntryAction Action, string? Write, string Shown, string? Error);

/// <summary>
/// The typed entry of a value field (a number box, the box of a knob), owner rule 2026-12-10: an invalid entry is never written. Enter on it keeps the field in
/// edit with an error and the reason; Esc and leaving the field put the previous value back (for a value that was already invalid in the song: that text, still
/// unwritten). A valid entry is written. Pure; <see cref="OptionEntryBox"/> puts it on a text box.
/// </summary>
public sealed class OptionEntry
{
    private readonly OptionLimits limits;
    private readonly bool tightPercent;

    /// <summary>Initializes a new instance of the <see cref="OptionEntry"/> class.</summary>
    /// <param name="limits">The limits of the option.</param>
    /// <param name="previous">The text the field shows: the valid value, or the invalid text the song holds.</param>
    /// <param name="tightPercent">True to write % right after the number (40%), as the Properties grid does; false for 40 %.</param>
    public OptionEntry(OptionLimits limits, string previous, bool tightPercent = true)
    {
        ArgumentNullException.ThrowIfNull(limits);
        this.limits = limits;
        this.tightPercent = tightPercent;
        Previous = previous ?? string.Empty;
    }

    /// <summary>Gets the text the field goes back to.</summary>
    public string Previous { get; private set; }

    /// <summary>Gets the error of the last refused entry, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Enter: a valid entry is written, an invalid one is refused and stays in the field with its error.</summary>
    /// <param name="text">The text in the field.</param>
    /// <returns>The result.</returns>
    public OptionEntryResult Enter(string? text)
    {
        string t = (text ?? string.Empty).Trim();
        if (t.Length == 0 || t == Previous.Trim()) return Unchanged(t.Length == 0 ? Previous : t);
        OptionJudgement j = OptionValues.Judge(limits, t);
        if (j.State == OptionValueState.Invalid)
        {
            Error = j.Problem;
            return new(OptionEntryAction.Refused, null, t, Error);
        }

        string write = WithUnit(t, j);
        Previous = write;
        Error = null;
        return new(OptionEntryAction.Write, write, write, null);
    }

    /// <summary>Leaving the field: a valid entry is written as with Enter, anything else puts the previous value back.</summary>
    /// <param name="text">The text in the field.</param>
    /// <returns>The result.</returns>
    public OptionEntryResult Leave(string? text)
    {
        OptionEntryResult r = Enter(text);
        return r.Action == OptionEntryAction.Refused ? Escape() : r;
    }

    /// <summary>The control (a knob, a slider) wrote a value: it is the value the field goes back to from now on.</summary>
    /// <param name="text">The text the field shows for it.</param>
    public void Wrote(string text)
    {
        Previous = text ?? string.Empty;
        Error = null;
    }

    /// <summary>Esc: the previous value comes back and nothing is written.</summary>
    /// <returns>The result.</returns>
    public OptionEntryResult Escape()
    {
        Error = null;
        return new(OptionEntryAction.Reverted, null, Previous, null);
    }

    private OptionEntryResult Unchanged(string shown)
    {
        Error = null;
        return new(OptionEntryAction.Unchanged, null, shown, null);
    }

    // a bare valid number gets the unit of the option (300 becomes 300 Hz); anything else is written as typed
    private string WithUnit(string t, OptionJudgement j)
    {
        if (j.State != OptionValueState.Valid || j.Number is null || limits.WrittenUnit is not { } unit) return t;
        if (UnitValues.Bare(t, unit) != t || !double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return t;
        return unit == "%" && tightPercent ? t + "%" : t + " " + unit;
    }
}

/// <summary>Puts an <see cref="OptionEntry"/> on a text box: Enter, Esc, leaving the box and a value set by UI Automation; a red border and the reason while refused.</summary>
internal static class OptionEntryBox
{
    private static readonly Brush ErrorBrush = MakeErrorBrush();

    private static Brush MakeErrorBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0xF4, 0x47, 0x47));
        brush.Freeze();
        return brush;
    }

    /// <summary>Attaches the entry rules to a box.</summary>
    /// <param name="box">The box.</param>
    /// <param name="entry">The entry state.</param>
    /// <param name="write">Writes a valid entry.</param>
    /// <param name="shown">Called with the text the box shows after a write or a revert (to move a knob or a slider), or null.</param>
    /// <param name="inlineError">Called with the reason of a refused entry, and with null when it is cleared (an error line next to the box), or null.</param>
    public static void Attach(TextBox box, OptionEntry entry, Action<string> write, Action<string>? shown = null, Action<string?>? inlineError = null)
    {
        object? tip = box.ToolTip;
        Brush? border = box.BorderBrush;
        Thickness thickness = box.BorderThickness;
        void Clear()
        {
            box.ToolTip = tip;
            box.BorderBrush = border;
            box.BorderThickness = thickness;
            System.Windows.Automation.AutomationProperties.SetItemStatus(box, string.Empty);
            inlineError?.Invoke(null);
        }

        void Apply(OptionEntryResult r)
        {
            if (r.Action == OptionEntryAction.Refused)
            {
                box.BorderBrush = ErrorBrush;
                box.BorderThickness = new Thickness(1);
                System.Windows.Automation.AutomationProperties.SetItemStatus(box, "error: " + r.Error);
                inlineError?.Invoke(r.Error);
                // below the box, never over the line (the tooltip rule); open at once after Enter
                ToolTip message = new() { Content = r.Error, PlacementTarget = box, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                box.ToolTip = message;
                message.IsOpen = box.IsKeyboardFocusWithin;
                box.SelectAll();
                return;
            }

            if (box.ToolTip is ToolTip open) open.IsOpen = false;
            Clear();
            if (box.Text != r.Shown) box.Text = r.Shown;
            if (r.Action != OptionEntryAction.Write || r.Write is not { } text) return;
            write(text);
            shown?.Invoke(text);
        }

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !(box.AcceptsReturn && Keyboard.Modifiers != ModifierKeys.Control))
            {
                Apply(entry.Enter(box.Text));
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Apply(entry.Escape());
                box.SelectAll();
                e.Handled = true;
            }
        };
        box.LostKeyboardFocus += (_, _) => Apply(entry.Leave(box.Text));
        if (box is AutomationValueBox automated) automated.ValueSetByAutomation += () => Apply(entry.Enter(box.Text));
    }
}
