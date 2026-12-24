using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>What a device is doing (the design contract of M25, section 4).</summary>
public enum DeviceStatus
{
    /// <summary>It was used before and is not there now.</summary>
    NotConnected,

    /// <summary>It is there and not open: MIDI in is off.</summary>
    Ready,

    /// <summary>It is open.</summary>
    Connected,

    /// <summary>A message comes in or goes out.</summary>
    Active,

    /// <summary>The person switched it off.</summary>
    Off,

    /// <summary>Another program has it.</summary>
    Busy,

    /// <summary>A part of a known device does not work.</summary>
    Partial,

    /// <summary>The profile of the device gave up.</summary>
    Failed,
}

/// <summary>The word and the colour of each status, one place for every window.</summary>
public static class StatusWords
{
    /// <summary>The word of a status.</summary>
    /// <param name="status">The status.</param>
    /// <param name="sending">Whether an active device sends instead of receives.</param>
    /// <returns>The word.</returns>
    public static string Of(DeviceStatus status, bool sending = false) => status switch
    {
        DeviceStatus.NotConnected => "Not connected",
        DeviceStatus.Ready => "Ready",
        DeviceStatus.Connected => "Connected",
        DeviceStatus.Active => sending ? "Sending" : "Receiving",
        DeviceStatus.Off => "Off",
        DeviceStatus.Busy => "In use by another program",
        DeviceStatus.Partial => "Partly supported",
        _ => "Stopped",
    };

    /// <summary>The word of a status for a narrow list; the whole one is in the tooltip and the automation name.</summary>
    /// <param name="status">The status.</param>
    /// <param name="sending">Whether an active device sends instead of receives.</param>
    /// <returns>The word.</returns>
    public static string ShortOf(DeviceStatus status, bool sending = false) => status switch
    {
        DeviceStatus.Busy => "In use",
        DeviceStatus.Partial => "Partly",
        _ => Of(status, sending),
    };

    /// <summary>The resource key of the colour of a status.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The key.</returns>
    public static string BrushOf(DeviceStatus status) => status switch
    {
        DeviceStatus.Connected => "StatusGood",
        DeviceStatus.Active => "Accent",
        DeviceStatus.Busy or DeviceStatus.Partial => "Warning",
        DeviceStatus.Failed => "Error",
        DeviceStatus.Ready => "Text",
        _ => "Muted",
    };
}

/// <summary>The status of a device: a sign with a shape of its own and a word. The colour only supports, so it also reads without seeing colours.</summary>
public sealed class StatusMark : StackPanel
{
    private readonly string of;
    private readonly Sign sign = new();
    private readonly TextBlock word = NeonParts.Label(string.Empty, "Muted", 11);
    private DeviceStatus status;
    private bool sending;
    private bool isShort;

    /// <summary>Initializes a new instance of the <see cref="StatusMark"/> class.</summary>
    /// <param name="of">The device, for the automation name.</param>
    public StatusMark(string of)
    {
        this.of = of ?? throw new ArgumentNullException(nameof(of));
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        word.Margin = new Thickness(5, 0, 0, 0);
        Children.Add(sign);
        Children.Add(word);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        Paint();
    }

    /// <summary>Gets or sets the status.</summary>
    public DeviceStatus Status
    {
        get => status;
        set
        {
            if (status == value) return;
            status = value;
            Paint();
        }
    }

    /// <summary>Gets or sets a value indicating whether an active device sends instead of receives.</summary>
    public bool Sending
    {
        get => sending;
        set
        {
            if (sending == value) return;
            sending = value;
            Paint();
        }
    }

    /// <summary>Gets or sets a value indicating whether the word stands beside the sign; without it the word is in the tooltip.</summary>
    public bool ShowWord
    {
        get => word.Visibility == Visibility.Visible;
        set => word.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gets or sets a value indicating whether the short word is shown (a narrow list).</summary>
    public bool IsShort
    {
        get => isShort;
        set
        {
            isShort = value;
            Paint();
        }
    }

    /// <summary>Gets the word of the status.</summary>
    public string Word => StatusWords.Of(status, sending);

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Paint()
    {
        word.Text = isShort ? StatusWords.ShortOf(status, sending) : Word;
        ToolTip = Word;
        AutomationProperties.SetName(this, of + ", " + Word);
        sign.Show(status);
    }

    /// <summary>The sign: a ring, a dot, a half dot, a triangle, a cross. Drawn, so it is sharp at every scale.</summary>
    private sealed class Sign : FrameworkElement
    {
        private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
            "Ink", typeof(Brush), typeof(Sign), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        private DeviceStatus shown;

        public Sign()
        {
            Width = 12;
            Height = 12;
            VerticalAlignment = VerticalAlignment.Center;
        }

        public void Show(DeviceStatus status)
        {
            shown = status;
            SetResourceReference(InkProperty, StatusWords.BrushOf(status));
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            Brush ink = (Brush)GetValue(InkProperty);
            Point middle = new(6, 6);
            Pen line = new(ink, 1.4);
            switch (shown)
            {
                case DeviceStatus.NotConnected:
                    dc.DrawEllipse(null, new Pen(ink, 1.4) { DashStyle = new DashStyle([1.6, 1.6], 0) }, middle, 4.3, 4.3);
                    break;
                case DeviceStatus.Ready:
                    dc.DrawEllipse(null, line, middle, 4.3, 4.3);
                    break;
                case DeviceStatus.Connected:
                    dc.DrawEllipse(ink, null, middle, 4, 4);
                    break;
                case DeviceStatus.Active:
                    dc.DrawEllipse(ink, null, middle, 2.8, 2.8);
                    dc.DrawEllipse(null, line, middle, 5.2, 5.2);
                    break;
                case DeviceStatus.Off:
                    dc.DrawEllipse(null, line, middle, 4.3, 4.3);
                    dc.DrawLine(line, new Point(2.9, 9.1), new Point(9.1, 2.9));
                    break;
                case DeviceStatus.Partial:
                    dc.DrawEllipse(null, line, middle, 4.3, 4.3);
                    dc.DrawGeometry(ink, null, Geometry.Parse("M6,1.7 A4.3,4.3 0 0 0 6,10.3 Z"));
                    break;
                case DeviceStatus.Busy:
                    dc.DrawGeometry(null, line, Geometry.Parse("M6,1.2 L11.2,10.6 L0.8,10.6 Z"));
                    dc.DrawLine(line, new Point(6, 4.6), new Point(6, 7.4));
                    dc.DrawEllipse(ink, null, new Point(6, 9), 0.8, 0.8);
                    break;
                default:
                    dc.DrawLine(line, new Point(2.2, 2.2), new Point(9.8, 9.8));
                    dc.DrawLine(line, new Point(9.8, 2.2), new Point(2.2, 9.8));
                    break;
            }
        }
    }
}
