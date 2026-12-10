using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The faded state of a control whose option holds a value it cannot show (out of range, not a number, not a choice): the control is dimmed, keeps the
/// written text visible (in its box and as its tooltip) and stays usable. The first move of the control writes the nearest valid value, which ends the state.
/// Pure: the controls (Properties rows, option cards, effect knobs) read it.
/// </summary>
public sealed class OptionFade
{
    /// <summary>The opacity of a faded control.</summary>
    public const double FadedOpacity = 0.5;

    private OptionFade(bool faded, string raw, string? tip, double start)
    {
        Faded = faded;
        Raw = raw;
        Tip = tip;
        Start = start;
    }

    /// <summary>Gets a value indicating whether the control is faded: the song holds an invalid value and the control has not been moved yet.</summary>
    public bool Faded { get; private set; }

    /// <summary>Gets the value as the song writes it (trimmed, without quotes).</summary>
    public string Raw { get; }

    /// <summary>Gets the tooltip of a faded control (<c>30000 Hz: outside 20 to 20000 Hz</c>), or null.</summary>
    public string? Tip { get; }

    /// <summary>Gets the valid number the control starts from: the nearest valid value of the written number, else of the default, else the lowest value.</summary>
    public double Start { get; }

    /// <summary>Gets the opacity of the control.</summary>
    public double Opacity => Faded ? FadedOpacity : 1;

    /// <summary>Judges the value of an option for its control.</summary>
    /// <param name="limits">The limits of the option.</param>
    /// <param name="written">The value the song writes, or empty.</param>
    /// <param name="fallback">The default of the template, or null.</param>
    /// <param name="preferred">The decimals the control shows.</param>
    /// <returns>The state.</returns>
    public static OptionFade Of(OptionLimits limits, string? written, string? fallback, int preferred = 2)
    {
        ArgumentNullException.ThrowIfNull(limits);
        string raw = (written ?? string.Empty).Trim().Trim('"').Trim();
        OptionJudgement now = OptionValues.Judge(limits, raw);
        double? number = now.Number ?? OptionValues.Judge(limits, fallback).Number;
        double start = OptionValues.Nearest(limits, number ?? limits.Min ?? 0, preferred);
        bool faded = now.State == OptionValueState.Invalid;
        return new OptionFade(faded, raw, faded ? raw + ": " + now.Problem : null, start);
    }

    /// <summary>The state of a control that judges its value itself (a key range): faded when the value is invalid.</summary>
    /// <param name="written">The value the song writes.</param>
    /// <param name="invalid">True when it is invalid.</param>
    /// <param name="problem">The reason.</param>
    /// <returns>The state.</returns>
    public static OptionFade Invalid(string? written, bool invalid, string problem)
    {
        string raw = (written ?? string.Empty).Trim().Trim('"').Trim();
        return new OptionFade(invalid, raw, invalid ? raw + ": " + problem : null, 0);
    }

    /// <summary>
    /// Whether a commit of a control writes its text: always while faded (the written value is invalid even when the text equals what is shown), else when it changed.
    /// </summary>
    /// <param name="text">The text the control would write.</param>
    /// <param name="shown">The text the control showed when it was made.</param>
    /// <returns>True to write.</returns>
    public bool ShouldWrite(string text, string shown) => Faded || !string.Equals(text, shown, StringComparison.Ordinal);

    /// <summary>The user moved the control: it writes valid values from now on and is no longer faded.</summary>
    public void Moved() => Faded = false;
}

/// <summary>The look of <see cref="OptionFade"/> on a WPF control: dimmed, the written value and the reason as tooltip, and "invalid" for UI Automation.</summary>
internal static class OptionFadeLook
{
    /// <summary>Dims a control while its option holds an invalid value.</summary>
    /// <param name="control">The control (or the row that holds it).</param>
    /// <param name="fade">The state.</param>
    public static void Apply(System.Windows.FrameworkElement control, OptionFade fade)
    {
        if (!fade.Faded) return;
        control.Opacity = fade.Opacity;
        control.ToolTip = fade.Tip;
        System.Windows.Automation.AutomationProperties.SetHelpText(control, "invalid: " + fade.Tip);
    }

    /// <summary>Ends the dimmed look once the control was moved.</summary>
    /// <param name="control">The control.</param>
    /// <param name="fade">The state.</param>
    public static void Moved(System.Windows.FrameworkElement control, OptionFade fade)
    {
        if (!fade.Faded) return;
        fade.Moved();
        control.Opacity = 1;
        control.ClearValue(System.Windows.FrameworkElement.ToolTipProperty);
        control.ClearValue(System.Windows.Automation.AutomationProperties.HelpTextProperty);
    }
}
