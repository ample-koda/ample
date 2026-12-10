using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// A range with two handles: over a mini keyboard (keys 0 to 127) or a plain bar (velocity 1 to 127). A drag moves the nearer handle; the arrow keys move the
/// last one touched. The range is committed when the mouse is released or a key is pressed.
/// </summary>
public sealed class RangeStrip : FrameworkElement
{
    private static readonly bool[] Black = [false, true, false, true, false, false, true, false, true, false, true, false];
    private readonly int min, max;
    private readonly bool keyboard;
    private int low, high;
    private bool dragging, movingHigh;

    /// <summary>Initializes a new instance of the <see cref="RangeStrip"/> class.</summary>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <param name="keyboard">True to draw a keyboard under the range.</param>
    /// <param name="low">The start of the range.</param>
    /// <param name="high">The end of the range.</param>
    public RangeStrip(int min, int max, bool keyboard, int low, int high)
    {
        this.min = min;
        this.max = max;
        this.keyboard = keyboard;
        this.low = Math.Clamp(Math.Min(low, high), min, max);
        this.high = Math.Clamp(Math.Max(low, high), min, max);
        Height = 28;
        MinWidth = 100;
        Focusable = true;
        Cursor = Cursors.SizeWE;
        SnapsToDevicePixels = true;
    }

    /// <summary>Raised while a handle moves (low, high).</summary>
    public event Action<int, int>? Moving;

    /// <summary>Raised when the range is final (low, high).</summary>
    public event Action<int, int>? Committed;

    /// <summary>Gets the start of the range.</summary>
    public int Low => low;

    /// <summary>Gets the end of the range.</summary>
    public int High => high;

    /// <summary>Moves a handle to a value (the nearer one) and clamps the range.</summary>
    /// <param name="value">The value.</param>
    /// <param name="highHandle">True for the end, false for the start.</param>
    public void Set(int value, bool highHandle)
    {
        value = Math.Clamp(value, min, max);
        if (highHandle) high = Math.Max(value, low);
        else low = Math.Min(value, high);
        InvalidateVisual();
    }

    /// <summary>Sets the whole range and commits it (what UI Automation and the keys do).</summary>
    /// <param name="newLow">The start.</param>
    /// <param name="newHigh">The end.</param>
    public void Assign(int newLow, int newHigh)
    {
        low = Math.Clamp(Math.Min(newLow, newHigh), min, max);
        high = Math.Clamp(Math.Max(newLow, newHigh), min, max);
        InvalidateVisual();
        Moving?.Invoke(low, high);
        Committed?.Invoke(low, high);
    }

    /// <summary>Gets the lowest value.</summary>
    public int Min => min;

    /// <summary>Gets the highest value.</summary>
    public int Max => max;

    /// <summary>Gives the value under an x position.</summary>
    /// <param name="x">The position.</param>
    /// <param name="width">The width of the strip.</param>
    /// <returns>The value.</returns>
    public int ValueAt(double x, double width) => width <= 0 ? min : (int)Math.Round(min + (Math.Clamp(x / width, 0, 1) * (max - min)));

    private double X(int value) => (value - min) / (double)(max - min) * ActualWidth;

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        Brush muted = TryFindResource("Muted") as Brush ?? Brushes.Gray;
        Color accent = TryFindResource("Accent") is SolidColorBrush a ? a.Color : Colors.DeepSkyBlue;
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 18, 40)), null, new Rect(0, 0, w, h));
        if (keyboard)
        {
            double step = w / (max - min + 1);
            for (int n = min; n <= max; n++)
            {
                bool black = Black[n % 12];
                Brush fill = black ? new SolidColorBrush(Color.FromRgb(58, 48, 84)) : new SolidColorBrush(Color.FromRgb(96, 86, 128));
                dc.DrawRectangle(fill, null, new Rect((n - min) * step, black ? 0 : h * 0.45, Math.Max(step - 0.4, 0.6), black ? h * 0.55 : h * 0.55));
            }
        }
        else
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(58, 48, 84)), null, new Rect(0, h * 0.4, w, h * 0.2));
        }

        double x1 = X(low), x2 = Math.Max(X(high), x1 + 1);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, accent.R, accent.G, accent.B)), null, new Rect(x1, 0, x2 - x1, h));
        Pen handle = new(new SolidColorBrush(accent), 3);
        dc.DrawLine(handle, new Point(Math.Max(x1, 1.5), 0), new Point(Math.Max(x1, 1.5), h));
        dc.DrawLine(handle, new Point(Math.Min(x2, w - 1.5), 0), new Point(Math.Min(x2, w - 1.5), h));
        dc.DrawRectangle(null, new Pen(muted, 1), new Rect(0.5, 0.5, Math.Max(w - 1, 0), Math.Max(h - 1, 0)));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        double x = e.GetPosition(this).X;
        movingHigh = Math.Abs(x - X(high)) < Math.Abs(x - X(low)) || (x > X(high));
        dragging = CaptureMouse();
        Apply(x);
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging) Apply(e.GetPosition(this).X);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        Committed?.Invoke(low, high);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int d = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
        if (d == 0) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) movingHigh = true;
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) movingHigh = false;
        Set((movingHigh ? high : low) + (d * (keyboard ? 1 : 1)), movingHigh);
        Moving?.Invoke(low, high);
        Committed?.Invoke(low, high);
        e.Handled = true;
    }

    private void Apply(double x)
    {
        Set(ValueAt(x, ActualWidth), movingHigh);
        Moving?.Invoke(low, high);
    }

    /// <inheritdoc />
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new RangePeer(this);

    /// <summary>UI Automation: a slider whose value is the written range (<c>36-59</c>); setting the value commits it.</summary>
    private sealed class RangePeer(RangeStrip strip) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(strip),
        System.Windows.Automation.Provider.IValueProvider
    {
        public bool IsReadOnly => false;

        public string Value => strip.low == strip.high ? strip.low.ToString(System.Globalization.CultureInfo.InvariantCulture) : strip.low + "-" + strip.high;

        public override object? GetPattern(System.Windows.Automation.Peers.PatternInterface pattern) =>
            pattern == System.Windows.Automation.Peers.PatternInterface.Value ? this : base.GetPattern(pattern);

        public void SetValue(string value)
        {
            if (!OptionCardLogic.TryRange(value, strip.min, strip.max, out int a, out int b)) throw new ArgumentException("not a range: " + value);
            strip.Assign(a, b);
        }

        protected override string GetClassNameCore() => "RangeStrip";

        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Slider;
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 140 : availableSize.Width, Height);

    /// <summary>Gives the automation name of the strip.</summary>
    /// <param name="name">The name.</param>
    public void SetAutomationName(string name) => AutomationProperties.SetName(this, name);
}
