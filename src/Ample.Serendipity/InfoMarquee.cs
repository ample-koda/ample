using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The phases of the info line scroll.</summary>
public enum MarqueePhase
{
    /// <summary>The text fits: it stands still.</summary>
    Still,

    /// <summary>At the start, before it scrolls.</summary>
    Wait,

    /// <summary>Scrolling toward the end.</summary>
    Out,

    /// <summary>At the end, before it scrolls back.</summary>
    Edge,

    /// <summary>Scrolling back to the start.</summary>
    Back,
}

/// <summary>
/// The timing of the info line: wait, scroll to the end, pause, scroll back, repeat; a text that fits stands still. Pure (no clock of its own):
/// the host feeds it the milliseconds since the last call.
/// </summary>
public sealed class MarqueeMachine
{
    private double spent;

    /// <summary>Gets or sets the pause at the start, in milliseconds.</summary>
    public double WaitMs { get; set; } = 2000;

    /// <summary>Gets or sets the pause at the end, in milliseconds.</summary>
    public double EdgeMs { get; set; } = 1500;

    /// <summary>Gets or sets the scroll speed, in pixels a second.</summary>
    public double Speed { get; set; } = 30;

    /// <summary>Gets the phase now.</summary>
    public MarqueePhase Phase { get; private set; } = MarqueePhase.Still;

    /// <summary>Gets how far the text is moved to the left, in pixels.</summary>
    public double Offset { get; private set; }

    /// <summary>Starts the cycle again (the text changed).</summary>
    public void Reset()
    {
        Phase = MarqueePhase.Still;
        Offset = 0;
        spent = 0;
    }

    /// <summary>Moves the clock on.</summary>
    /// <param name="ms">Milliseconds since the last call.</param>
    /// <param name="overflow">How many pixels the text is wider than its box (0 or less: it fits).</param>
    public void Advance(double ms, double overflow)
    {
        if (overflow <= 0.5 || Speed <= 0)
        {
            Reset();
            return;
        }

        if (Phase == MarqueePhase.Still)
        {
            Phase = MarqueePhase.Wait;
            spent = 0;
        }

        if (Offset > overflow) Offset = overflow;
        double left = Math.Max(0, ms);
        while (left > 0)
        {
            switch (Phase)
            {
                case MarqueePhase.Wait:
                case MarqueePhase.Edge:
                    double need = (Phase == MarqueePhase.Wait ? WaitMs : EdgeMs) - spent;
                    if (left < need)
                    {
                        spent += left;
                        left = 0;
                    }
                    else
                    {
                        left -= Math.Max(0, need);
                        Phase = Phase == MarqueePhase.Wait ? MarqueePhase.Out : MarqueePhase.Back;
                        spent = 0;
                    }

                    break;
                default:
                    double toGo = Phase == MarqueePhase.Out ? overflow - Offset : Offset;
                    double step = Speed * left / 1000;
                    if (step < toGo)
                    {
                        Offset += Phase == MarqueePhase.Out ? step : -step;
                        left = 0;
                    }
                    else
                    {
                        left -= toGo / Speed * 1000;
                        Offset = Phase == MarqueePhase.Out ? overflow : 0;
                        Phase = Phase == MarqueePhase.Out ? MarqueePhase.Edge : MarqueePhase.Wait;
                        spent = 0;
                    }

                    break;
            }
        }
    }
}

/// <summary>
/// One line of text in a clipping host: a line that is too wide scrolls to its end and back (<see cref="MarqueeMachine"/>), with a 12 px fade on the side
/// where text is hidden. The frame callback runs only while the text overflows in a window. With animations off in Windows the text stays put with an ellipsis.
/// </summary>
public sealed class InfoMarquee : Border
{
    private const double FadeWidth = 12;
    private readonly TextBlock text = new() { TextWrapping = TextWrapping.NoWrap, Padding = new Thickness(0, 1, 0, 2) };
    private readonly TranslateTransform move = new();
    private readonly MarqueeMachine machine = new();
    private bool running;
    private long lastTicks;
    private double overflow;
    private double room;   // the width of the last arrange: ActualWidth still has the one before it there
    private (bool Left, bool Right, double Width) fade = (false, false, -1);

    /// <summary>Initializes a new instance of the <see cref="InfoMarquee"/> class.</summary>
    public InfoMarquee()
    {
        text.RenderTransform = move;
        Child = text;
        ClipToBounds = true;   // the text box is as tall as its line plus padding, so no descender is cut; only the sides clip
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Gets the text block (for fonts and colours).</summary>
    public TextBlock Line => text;

    /// <summary>Gets the machine (the timing).</summary>
    public MarqueeMachine Machine => machine;

    /// <summary>Gets whether the scroll clock runs now.</summary>
    public bool Running => running;

    /// <summary>Gets or sets the text; a new text starts the cycle again.</summary>
    public string Text
    {
        get => text.Text;
        set
        {
            string v = value ?? string.Empty;
            if (string.Equals(text.Text, v, StringComparison.Ordinal)) return;
            text.Text = v;
            machine.Reset();
            move.X = 0;
            Update();
        }
    }

    /// <summary>Gets the natural width of the text.</summary>
    /// <returns>The width in device independent pixels.</returns>
    public double TextWidth()
    {
        if (text.Text.Length == 0) return 0;
        Typeface face = new(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText formatted = new(text.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, text.FontSize, Brushes.Black, dpi);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    /// <summary>Gets or sets whether the text scrolls; null follows the animations of Windows. A test sets it.</summary>
    internal bool? Moves { get; set; }

    private bool StandsStill => !(Moves ?? SystemParameters.ClientAreaAnimation);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        text.Measure(StandsStill ? constraint : new Size(double.PositiveInfinity, constraint.Height));
        return new Size(Math.Min(text.DesiredSize.Width, constraint.Width), text.DesiredSize.Height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        // the text gets its whole width: in a smaller place WPF cuts it there, and the cut moves along with the text, so its end never came into view
        text.Arrange(new Rect(0, 0, StandsStill ? finalSize.Width : Math.Max(finalSize.Width, text.DesiredSize.Width), finalSize.Height));
        room = finalSize.Width;
        Update();
        return finalSize;
    }

    private void Update()
    {
        bool still = StandsStill;
        text.TextTrimming = still ? TextTrimming.CharacterEllipsis : TextTrimming.None;
        overflow = still || room <= 0 ? 0 : Math.Max(0, Math.Ceiling(TextWidth()) - room);
        if (overflow > 0.5)
        {
            if (!running && IsLoaded)   // laid out without a window it would follow the frames for good: nothing unloads it
            {
                running = true;
                lastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += Frame;
            }
        }
        else
        {
            Stop();
            machine.Reset();
            move.X = 0;
            Fade(false, false);
        }
    }

    private void Stop()
    {
        if (!running) return;
        running = false;
        CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(lastTicks, now).TotalMilliseconds;
        lastTicks = now;
        Step(Math.Min(ms, 100));
    }

    /// <summary>Moves the text on.</summary>
    /// <param name="ms">The milliseconds.</param>
    internal void Step(double ms)
    {
        machine.Advance(ms, overflow);
        move.X = -machine.Offset;
        Fade(machine.Offset > 0.5, machine.Offset < overflow - 0.5);
    }

    private void Fade(bool left, bool right)
    {
        if (fade == (left, right, room)) return;
        fade = (left, right, room);
        if (!left && !right || room <= 2 * FadeWidth)
        {
            OpacityMask = null;
            return;
        }

        double edge = FadeWidth / room;
        GradientStopCollection stops = [];
        stops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        stops.Add(new GradientStop(Colors.Black, left ? edge : 0));
        stops.Add(new GradientStop(Colors.Black, right ? 1 - edge : 1));
        stops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        LinearGradientBrush mask = new(stops, new Point(0, 0), new Point(room, 0)) { MappingMode = BrushMappingMode.Absolute };   // over the box, not over the part of the text that is in it
        mask.Freeze();
        OpacityMask = mask;
    }
}
