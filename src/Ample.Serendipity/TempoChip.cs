using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>A chip of the tempo lane: a button that can be dragged along the bars when it stands for a later tempo or meter.</summary>
public sealed class TempoChip : Button
{
    private const double DragPixels = 4;   // before a press is a drag
    private double? pressed;
    private bool moved;

    /// <summary>Initializes a new instance of the <see cref="TempoChip"/> class.</summary>
    /// <param name="item">What it shows.</param>
    public TempoChip(TempoLaneItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        Content = item.Label;
        FontSize = 10.5;
        Height = 18;
        Padding = new Thickness(4, 0, 4, 0);
        MinWidth = 0;
        string help = item.Entry is null ? " Enter changes it." : " Drag it to another bar; Enter changes it, Delete takes it away, the arrow keys move it.";
        ToolTip = item.Tip + help;
        SetResourceReference(BackgroundProperty, item.IsMeter ? "Chrome" : "Field");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(BorderBrushProperty, item.IsMeter ? "Accent" : "Line");
        AutomationProperties.SetName(this, item.Tip);
        AutomationProperties.SetHelpText(this, help.Trim());
        AutomationProperties.SetAutomationId(this, $"{(item.IsMeter ? "meter" : "tempo")}-{(item.Entry is { } e ? e.Bar.ToString(System.Globalization.CultureInfo.InvariantCulture) : "start")}");
    }

    /// <summary>Raised while the chip is dragged: the pixels from where it was pressed.</summary>
    public event Action<double>? Dragged;

    /// <summary>Raised when a drag ends: the pixels, or null when it was broken off.</summary>
    public event Action<double?>? Dropped;

    /// <summary>Gets what it shows.</summary>
    public TempoLaneItem Item { get; }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);   // the button takes the capture
        pressed = Item.Entry is null ? null : Across(e);
        moved = false;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed is not { } from) return;
        double dx = Across(e) - from;
        if (!moved && Math.Abs(dx) < DragPixels) return;
        moved = true;
        Dragged?.Invoke(dx);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (pressed is not { } from || !moved)
        {
            pressed = null;
            base.OnMouseLeftButtonUp(e);
            return;
        }

        // the press that was a drag is no click: the capture goes without the button seeing the release
        double dx = Across(e) - from;
        (pressed, moved) = (null, false);
        e.Handled = true;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Dropped?.Invoke(dx);
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (pressed is null) return;
        bool broken = moved;
        (pressed, moved) = (null, false);
        if (broken) Dropped?.Invoke(null);
    }

    private double Across(MouseEventArgs e) => e.GetPosition((IInputElement?)Parent ?? this).X;   // of the lane: the chip itself moves
}
