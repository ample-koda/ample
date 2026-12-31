using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>What the menu of a control needs to know of it.</summary>
/// <param name="Label">Its name.</param>
/// <param name="Text">Gives its value with the unit.</param>
/// <param name="Value">Gives its value, or null when it is no number now (a curve).</param>
/// <param name="Set">Writes a value, as one step of Undo.</param>
public sealed record ControlFacts(string Label, Func<string> Text, Func<double?> Value, Action<double> Set)
{
    /// <summary>Gets the unit of the value.</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>Gets the lowest value.</summary>
    public double Min { get; init; } = double.NegativeInfinity;

    /// <summary>Gets the highest value.</summary>
    public double Max { get; init; } = double.PositiveInfinity;

    /// <summary>Gets the default, or null.</summary>
    public double? Default { get; init; }

    /// <summary>Gets the song it writes.</summary>
    public SongDocument? Song { get; init; }

    /// <summary>Gets the block whose line "Show in the song text" shows.</summary>
    public string? Block { get; init; }

    /// <summary>Gets the parameter it turns, or null for a control without one of its own.</summary>
    public string? Parameter { get; init; }

    /// <summary>Gets why a control without a parameter gets no curve.</summary>
    public string? NoCurve { get; init; }

    /// <summary>Gets the lines that only this control has, behind those of the value (an option of a block: remove it, its raw text).</summary>
    public IReadOnlyList<ControlMenuLine> More { get; init; } = [];

    /// <summary>Gets a value indicating whether it cannot be changed now.</summary>
    public bool Disabled { get; init; }
}

/// <summary>A line of the menu of a control; a line without a header is a separator, one without an action is a heading or cannot be used.</summary>
/// <param name="Header">The text.</param>
/// <param name="Run">What it does.</param>
/// <param name="Enabled">Whether it can be used.</param>
/// <param name="Keys">The gesture beside it.</param>
/// <param name="Tip">Why it cannot be used, or what it does.</param>
public sealed record ControlMenuLine(string? Header, Action? Run = null, bool Enabled = true, string Keys = "", string? Tip = null);

/// <summary>
/// The menu of a control (issues 1, 15, 77): one list for every knob and fader, so it is the same everywhere; the web has it in <c>web/app/control-menu.js</c>. The lines can stand in a menu that has
/// others: MIDI Learn puts its own behind them (<see cref="Into"/>).
/// </summary>
public static class ControlMenu
{
    private static readonly object Mine = new();   // the lines that were put in here
    private static (double Value, string Unit)? copied;

    /// <summary>The text of a copied value: "-6 dB", "0.7".</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>The text.</returns>
    public static string CopiedText(double value, string unit) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture) + (unit.Length > 0 ? " " + unit : string.Empty);

    /// <summary>Whether a copied value means the same on a control with this unit: 40 % is no 40 Hz.</summary>
    /// <param name="value">What was copied, or null.</param>
    /// <param name="unit">The unit of the control.</param>
    /// <returns>True when it can be put there.</returns>
    public static bool Pasteable((double Value, string Unit)? value, string unit) => value is { } v && double.IsFinite(v.Value) && v.Unit == unit;

    /// <summary>What somebody typed for a control: a number, a comma is a point, its unit may stand behind it.</summary>
    /// <param name="typed">The text.</param>
    /// <param name="control">The control.</param>
    /// <returns>The value, or why it is none.</returns>
    public static (double Value, string? Error) Read(string? typed, ControlFacts control)
    {
        ArgumentNullException.ThrowIfNull(control);
        string text = (typed ?? string.Empty).Trim().Replace(',', '.');
        if (control.Unit.Length > 0 && text.EndsWith(control.Unit, StringComparison.OrdinalIgnoreCase)) text = text[..^control.Unit.Length].TrimEnd();
        string range = $"a number from {CopiedText(control.Min, string.Empty)} to {CopiedText(control.Max, control.Unit)}";
        if (!double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value)) return (0, $"Type {range}.");
        return value < control.Min || value > control.Max ? (0, $"It must be {range}.") : (value, null);
    }

    /// <summary>The lines of the menu of a control, as they are now.</summary>
    /// <param name="control">The control.</param>
    /// <param name="at">The element it is or lies in, for the field to type in.</param>
    /// <param name="place">Where in that element, or null for all of it.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<ControlMenuLine> Lines(ControlFacts control, UIElement? at = null, Rect? place = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        double? now = control.Value();
        bool off = control.Disabled || control.Song?.IsReadOnly == true;
        List<ControlMenuLine> lines = [new($"{control.Label}: {control.Text()}", null, false), new(null)];
        if (control is { Song: { } song, Block: { } block, Parameter: { } name })
        {
            if (song.FollowsCurve(block, name))
            {
                lines.Add(new("Edit automation…", () => song.EditAutomation(block, name), !off));
                lines.Add(new("Remove automation", () => song.RemoveParameter(block, name), !off));
            }
            else
            {
                string? why = song.WhyNoCurve(block, name);
                lines.Add(new("Create automation clip", () => song.CreateCurve(block, name), !off && why is null, why is null ? string.Empty : "cannot be automated",
                    why ?? "Makes a flat curve at the value it has now"));
            }
        }
        else if (control.NoCurve is { } reason)
        {
            lines.Add(new("Create automation clip", null, false, "cannot be automated", reason));
        }

        if (at is not null) lines.Add(new("Type value…", () => Type(control, at, place), !off && now is not null, "Enter"));
        lines.Add(new(null));
        lines.Add(new("Copy value", () => Copy(now!.Value, control.Unit), now is not null));
        bool fits = Pasteable(copied, control.Unit);
        lines.Add(new("Paste value", () => control.Set(Math.Clamp(copied!.Value.Value, control.Min, control.Max)), !off && now is not null && fits, string.Empty,
            copied is not { } held ? "Copy a value first" : fits ? CopiedText(held.Value, held.Unit) : $"The copied value is in {(held.Unit.Length > 0 ? held.Unit : "no unit")}"));
        if (control.Default is { } standard)
        {
            string? kept = control is { Song: { } holder, Block: { } node, Parameter: { } moved } ? holder.WhyNoReset(node, moved, control.Label) : null;
            lines.Add(new("Reset to default", () => control.Set(standard), !off && kept is null && now is { } v && Math.Abs(v - standard) > 1e-9,
                kept is null ? "Double-click" : string.Empty, kept));
        }
        if (control.More.Count > 0)
        {
            lines.Add(new(null));
            lines.AddRange(control.More);
        }

        if (control is { Song: { } source, Block: { } own })
        {
            lines.Add(new(null));
            lines.Add(new("Show in the song text", () => source.ShowBlockSource(own)));
        }

        return lines;
    }

    /// <summary>Puts the lines of a control into a menu, before what the menu has; they are made again every time it opens.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="control">Gives the control, or null when there is none.</param>
    /// <param name="at">The element it is or lies in.</param>
    /// <param name="place">Gives where in that element, or null for all of it.</param>
    public static void Into(ContextMenu menu, Func<ControlFacts?> control, UIElement at, Func<Rect?>? place = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        void Fill()
        {
            foreach (FrameworkElement old in menu.Items.OfType<FrameworkElement>().Where(i => ReferenceEquals(i.Tag, Mine)).ToList()) menu.Items.Remove(old);
            if (control() is not { } facts) return;
            AutomationProperties.SetName(menu, facts.Label);
            int i = 0;
            foreach (Control made in Items(Lines(facts, at, place?.Invoke())))
            {
                made.Tag = Mine;
                menu.Items.Insert(i++, made);
            }
        }

        menu.Opened += (_, _) => Fill();
        Fill();
        ThingMenu.Keep(menu, "control");
    }

    /// <summary>Gives a control the menu; the menu key and Shift+F10 open it too.</summary>
    /// <param name="element">The control.</param>
    /// <param name="control">Gives what it is now.</param>
    public static void Attach(FrameworkElement element, Func<ControlFacts?> control)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.ContextMenu ??= new ContextMenu();
        Into(element.ContextMenu, control, element);
        element.KeyDown += (_, e) =>
        {
            if (e.Handled || e.Key != Key.Enter || e.OriginalSource is TextBox || !TypeOn(control(), element, null)) return;
            e.Handled = true;
        };
        CurveMark.Attach(
            element,
            () => control() is { Song: { } song, Block: { } block, Parameter: { } name } && song.FollowsCurve(block, name),
            () =>
            {
                if (control() is { Song: { } song, Block: { } block, Parameter: { } name }) song.EditAutomation(block, name);
            });
        if (element is not Knob knob) return;
        knob.PreviewMouseLeftButtonDown += (_, e) =>
        {
            Rect box = ValueBox(knob.ActualWidth);
            if (e.ClickCount != 1 || !box.Contains(e.GetPosition(knob)) || !TypeOn(control(), knob, box)) return;
            e.Handled = true;
        };
    }

    /// <summary>Where a <see cref="Knob"/> draws its value: a click there types it.</summary>
    /// <param name="width">The width of the knob.</param>
    /// <returns>The box.</returns>
    internal static Rect ValueBox(double width)
    {
        double box = Math.Max(0, Math.Min(width - 2, 62));
        return new Rect((width - box) / 2, Knob.DrawnHeight - 20, box, 17);
    }

    /// <summary>Opens the field for a value when the control has one that can be written.</summary>
    /// <param name="control">What it is now.</param>
    /// <param name="at">The element it is or lies in.</param>
    /// <param name="place">Where in that element, or null for all of it.</param>
    /// <returns>True when the field opened.</returns>
    internal static bool TypeOn(ControlFacts? control, UIElement at, Rect? place)
    {
        if (control is null || control.Disabled || control.Song?.IsReadOnly == true || control.Value() is null) return false;
        Type(control, at, place);
        return true;
    }

    /// <summary>The menu items of lines.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The items.</returns>
    internal static IEnumerable<Control> Items(IEnumerable<ControlMenuLine> lines)
    {
        foreach (ControlMenuLine line in lines)
        {
            if (line.Header is null)
            {
                yield return new Separator();
                continue;
            }

            // a name with _ in it is a name and no access key
            MenuItem item = new() { Header = line.Header.Replace("_", "__", StringComparison.Ordinal), IsEnabled = line.Enabled, InputGestureText = line.Keys, ToolTip = line.Tip };
            ToolTipService.SetShowOnDisabled(item, true);
            if (line.Run is { } run) item.Click += (_, _) => item.Dispatcher.BeginInvoke(run);
            yield return item;
        }
    }

    private static void Copy(double value, string unit)
    {
        copied = (value, unit);
        try
        {
            Clipboard.SetText(CopiedText(value, unit));
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // another program holds the clipboard: the value can still be pasted on a control
        }
    }

    /// <summary>Opens a field over a control to type its value; Enter writes it, Esc or a click elsewhere does nothing.</summary>
    /// <param name="control">The control.</param>
    /// <param name="at">The element it is or lies in.</param>
    /// <param name="place">Where in that element, or null for all of it.</param>
    internal static void Type(ControlFacts control, UIElement at, Rect? place)
    {
        TextBox box = new() { Text = control.Value() is { } v ? CopiedText(v, string.Empty) : string.Empty, MinWidth = 72, MaxLength = 24, Padding = new Thickness(4, 2, 4, 2) };
        AutomationProperties.SetName(box, "Value of " + control.Label);
        Ask(box, at, place, typed =>
        {
            (double value, string? error) = Read(typed, control);
            if (error is null) control.Set(value);
            return error;
        });
    }

    /// <summary>Shows a field in a popup over a place; <paramref name="take"/> gives the reason when the text cannot be used, and then the field stays open.</summary>
    /// <param name="box">The field.</param>
    /// <param name="at">The element.</param>
    /// <param name="place">Where in it, or null for under it.</param>
    /// <param name="take">Takes the text; null when it was used.</param>
    internal static void Ask(TextBox box, UIElement at, Rect? place, Func<string, string?> take)
    {
        TextBlock why = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 240, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        why.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Border frame = new() { Padding = new Thickness(6), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { box, why } } };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Popup popup = new() { Child = frame, PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        if (place is { } rect) popup.PlacementRectangle = rect;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (take(box.Text) is { } error)
                {
                    (why.Text, why.Visibility) = (error, Visibility.Visible);
                    box.SelectAll();
                    return;
                }

                popup.IsOpen = false;
            }
        };
        popup.Closed += (_, _) => (at as FrameworkElement)?.Focus();
        popup.IsOpen = true;
        box.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            box.Focus();
            box.SelectAll();
        }));
    }
}
