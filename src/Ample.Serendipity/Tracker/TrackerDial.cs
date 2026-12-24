using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tracker;

/// <summary>A knob for one whole number of a module, with its value under it; a click on the value types it. It moves only when the module has another value, so a check that
/// lands while a person turns it, or just after, does not take it back.</summary>
public sealed class TrackerDial : StackPanel
{
    private readonly KnobControl knob = new();
    private readonly Button text = new() { Padding = new Thickness(1, 0, 1, 0), BorderThickness = new Thickness(0), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly string name;
    private readonly int low;
    private readonly int high;
    private readonly string unit;
    private readonly Func<int, Task<bool>> write;
    private int model = int.MinValue;
    private double? turned;   // the place a MIDI control turned it to and that is not written yet
    private double? landing;   // the place that is being written: the module has it a moment later

    /// <summary>Initializes a new instance of the <see cref="TrackerDial"/> class.</summary>
    /// <param name="name">What it sets.</param>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest value.</param>
    /// <param name="write">Writes a value; false when it was refused.</param>
    /// <param name="size">The size of the knob.</param>
    /// <param name="unit">The unit behind the number, or an empty text.</param>
    public TrackerDial(string name, int low, int high, Func<int, Task<bool>> write, double size = 26, string unit = "")
    {
        this.name = name;
        this.low = low;
        this.high = high;
        this.write = write ?? throw new ArgumentNullException(nameof(write));
        this.unit = unit;
        knob.Width = knob.Height = size;
        AutomationProperties.SetName(knob, name);
        AutomationProperties.SetName(text, name + " value");
        text.SetResourceReference(BackgroundProperty, "Back");
        text.SetResourceReference(Control.ForegroundProperty, "Text");
        ToolTip = $"{name}: {low} to {high}{(unit.Length > 0 ? " " + unit : string.Empty)}. Click the number to type it.";
        Children.Add(knob);
        Children.Add(text);
        knob.Moving += p => Label(ValueOf(p));
        knob.Committed += p => _ = WriteAsync(ValueOf(p));
        text.Click += (_, _) => Type();
        Loaded += (_, _) => knob.Accent = Skin.ThemeAccent(this);
    }

    /// <summary>Gets the value that the module has.</summary>
    public int Value => model;

    /// <summary>Gets or sets a value indicating whether the value follows a curve: a MIDI control does not write over that.</summary>
    public bool FollowsCurve { get; set; }

    /// <summary>
    /// Gives the dial MIDI Learn: it moves while a control turns it and is written once the control rests, by the same way as with the mouse, so it is one step of Undo.
    /// Called again when the dial shows another subject, before the value of that one is shown: what was turned goes to the subject of before.
    /// </summary>
    /// <param name="target">What it turns.</param>
    /// <param name="refused">Gives why it cannot be changed now, or null.</param>
    /// <param name="to">Writes a value of this subject; null for the way it was made with.</param>
    public void Learn(LearnTarget target, Func<string?>? refused = null, Func<int, Task<bool>>? to = null)
    {
        Func<int, Task<bool>> into = to ?? write;
        knob.ToolTip = ToolTip as string;   // the words of MIDI Learn stand behind it
        KnobLearn.Attach(knob, target, new LearnValue(() => turned ?? landing ?? PlaceOf(model), Turn, () => _ = LandAsync(into))
        {
            Refused = () => FollowsCurve ? name + " follows a curve." : refused?.Invoke(),
            Range = new ParameterRange(low, high, unit, 0, false),
        });
    }

    /// <summary>Shows the value of the module.</summary>
    /// <param name="value">The value.</param>
    public void Show(int value)
    {
        if (value == model) return;
        model = value;
        landing = null;
        if (turned is null) Paint();   // a control that turns it now is not taken back
    }

    private void Paint()
    {
        int value = model;
        knob.Position = PlaceOf(value);
        Label(value);
        // a value outside the range stays in the text and is shown faded until it is turned
        Opacity = value < low || value > high ? OptionFade.FadedOpacity : 1;
    }

    private double PlaceOf(int value) => (Math.Clamp(value, low, high) - low) / (double)(high - low);

    private void Turn(double place)
    {
        turned = place;
        knob.Position = place;
        Label(ValueOf(place));
        Opacity = 1;
    }

    private async Task LandAsync(Func<int, Task<bool>> into)
    {
        if (turned is not { } place) return;
        int value = ValueOf(place), before = model;
        turned = null;
        if (value == before)
        {
            Paint();
            return;
        }

        landing = place;
        if (await into(value)) return;
        landing = null;
        if (turned is null && model == before) Paint();
    }

    private int ValueOf(double position) => low + (int)Math.Round(position * (high - low), MidpointRounding.AwayFromZero);

    private void Label(int value)
    {
        string shown = value.ToString(CultureInfo.InvariantCulture);
        text.Content = shown;
        AutomationProperties.SetItemStatus(knob, unit.Length > 0 ? shown + " " + unit : shown);
    }

    private async Task WriteAsync(int value)
    {
        if (value == model || await write(value)) return;
        int back = model;
        model = int.MinValue;
        Show(back);
    }

    private void Type()
    {
        string? typed = PromptDialog.Ask(Window.GetWindow(this), name, $"{name}, a whole number from {low} to {high}.", model.ToString(CultureInfo.InvariantCulture),
            t => int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && n >= low && n <= high ? null : $"A whole number from {low} to {high}.");
        if (typed is null || !int.TryParse(typed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) || value == model) return;
        knob.Position = (value - low) / (double)(high - low);
        Label(value);
        // fire-and-forget-ok: the controller says in the status line what went wrong
        _ = WriteAsync(value);
    }
}
