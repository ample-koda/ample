using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The position slider: a press anywhere on it takes the place under the pointer and holds the mouse, so the place follows until the button is let go, also outside
/// the line. A value set by UI Automation (RangeValue) raises <see cref="UiaSeek"/>; no other change of the value does.
/// </summary>
public sealed class PositionSlider : Slider
{
    /// <summary>Raised when UI Automation sets the value.</summary>
    public event Action<double>? UiaSeek;

    /// <summary>Raised when a drag (or a click) begins, before the value moves.</summary>
    public event Action? DragBegan;

    /// <summary>Raised when the button is let go, with the place in seconds.</summary>
    public event Action<double>? DragDone;

    /// <summary>Raised when a drag ends without a place: Esc, or another window takes the mouse.</summary>
    public event Action? DragCancelled;

    /// <summary>Gets a value indicating whether the pointer holds the line.</summary>
    public bool Dragging { get; private set; }

    internal void RaiseUiaSeek(double seconds) => UiaSeek?.Invoke(seconds);

    internal void Press(double x)
    {
        Dragging = true;
        DragBegan?.Invoke();
        MoveTo(x);
    }

    internal void MoveTo(double x)
    {
        if (Dragging && ActualWidth > 0) Value = Minimum + (Math.Clamp(x / ActualWidth, 0, 1) * (Maximum - Minimum));
    }

    internal void LetGo()
    {
        if (!Dragging) return;
        Dragging = false;
        DragDone?.Invoke(Value);
    }

    internal void Cancel()
    {
        if (!Dragging) return;
        Dragging = false;
        DragCancelled?.Invoke();
    }

    // not the slider's own press: that one moves the value and leaves the mouse free, so nothing follows the pointer after it
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsEnabled) return;
        e.Handled = true;
        Focus();
        CaptureMouse();
        Press(e.GetPosition(this).X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Dragging) MoveTo(e.GetPosition(this).X);
        base.OnMouseMove(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Dragging)
        {
            e.Handled = true;
            LetGo();
        }

        ReleaseMouseCapture();
        base.OnPreviewMouseLeftButtonUp(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        Cancel();
        base.OnLostMouseCapture(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Dragging && e.Key == Key.Escape)
        {
            e.Handled = true;
            Cancel();
            ReleaseMouseCapture();
        }

        base.OnPreviewKeyDown(e);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new PositionSliderPeer(this);

    private sealed class PositionSliderPeer(PositionSlider owner) : SliderAutomationPeer(owner), IRangeValueProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        bool IRangeValueProvider.IsReadOnly => !owner.IsEnabled;

        double IRangeValueProvider.LargeChange => owner.LargeChange;

        double IRangeValueProvider.Maximum => owner.Maximum;

        double IRangeValueProvider.Minimum => owner.Minimum;

        double IRangeValueProvider.SmallChange => owner.SmallChange;

        double IRangeValueProvider.Value => owner.Value;

        void IRangeValueProvider.SetValue(double value)
        {
            if (!owner.IsEnabled) throw new System.Windows.Automation.ElementNotEnabledException();
            if (value < owner.Minimum || value > owner.Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            owner.Value = value;
            owner.RaiseUiaSeek(value);
        }
    }
}
