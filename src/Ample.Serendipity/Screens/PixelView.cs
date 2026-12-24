using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ample.Serendipity.Screens;

/// <summary>
/// Shows frames as they are, one square per pixel. It is a screen like the display of a device: it gets the same frames through the same interface. A frame that comes
/// while the window is busy takes the place of the one before it, so nothing ever waits for the window.
/// </summary>
public sealed class PixelView : FrameworkElement, IScreenOutput
{
    // the light of the display: no colour of a theme, because the picture has to equal the device
    private static readonly Color Lit = Color.FromRgb(0xF2, 0xF7, 0xFF);
    private static readonly Color Dark = Color.FromRgb(0x05, 0x07, 0x0A);

    private readonly WriteableBitmap picture;
    private readonly PixelCanvas newest;
    private readonly byte[] cells;
    private readonly object gate = new();
    private readonly Action paint;
    private bool posted;
    private int step = SimulatorSize.Least;

    /// <summary>Initializes a new instance of the <see cref="PixelView"/> class.</summary>
    /// <param name="screen">The display.</param>
    public PixelView(ScreenProfile screen)
    {
        Screen = screen ?? throw new ArgumentNullException(nameof(screen));
        newest = new PixelCanvas(screen.Width, screen.Height);
        picture = new WriteableBitmap(screen.Width, screen.Height, 96, 96, PixelFormats.Indexed8, new BitmapPalette([Dark, Lit]));
        cells = new byte[screen.Width * screen.Height];
        paint = Paint;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        AutomationProperties.SetName(this, "Display");
    }

    /// <inheritdoc/>
    public event Action? Ready
    {
        add { }
        remove { }
    }

    /// <summary>Gets the display.</summary>
    public ScreenProfile Screen { get; }

    /// <summary>Gets how many times it was painted.</summary>
    public int Painted { get; private set; }

    /// <summary>Gets or sets how many pixels of the monitor one pixel takes.</summary>
    public int Step
    {
        get => step;
        set
        {
            step = Math.Clamp(value, SimulatorSize.Least, SimulatorSize.Most);
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    int IScreenOutput.Width => Screen.Width;

    /// <inheritdoc/>
    int IScreenOutput.Height => Screen.Height;

    /// <inheritdoc/>
    public bool OwnText => false;

    /// <inheritdoc/>
    public bool Answers => false;

    /// <summary>A canvas as a picture, enlarged.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="step">The enlargement.</param>
    /// <returns>The picture.</returns>
    public static BitmapSource Enlarge(PixelCanvas canvas, int step)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        int width = canvas.Width * step, height = canvas.Height * step;
        byte[] large = new byte[width * height];
        for (int i = 0; i < large.Length; i++) large[i] = canvas.At(i % width / step, i / width / step) ? (byte)1 : (byte)0;
        BitmapSource made = BitmapSource.Create(width, height, 96, 96, PixelFormats.Indexed8, new BitmapPalette([Dark, Lit]), large, width);
        made.Freeze();
        return made;
    }

    /// <summary>What is shown now.</summary>
    /// <returns>A copy.</returns>
    public PixelCanvas Copy()
    {
        PixelCanvas copy = new(Screen.Width, Screen.Height);
        lock (gate) copy.CopyFrom(newest);
        return copy;
    }

    /// <inheritdoc/>
    public bool Send(PixelCanvas frame)
    {
        lock (gate) newest.CopyFrom(frame);
        Post();
        return true;
    }

    /// <inheritdoc/>
    public void Clear()
    {
        lock (gate) newest.Clear();
        Post();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        return new(Screen.Width * step / dpi.DpiScaleX, Screen.Height * step / dpi.DpiScaleY);
    }

    /// <inheritdoc/>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        drawingContext.DrawImage(picture, new Rect(MeasureOverride(default)));
    }

    private void Post()
    {
        lock (gate)
        {
            if (posted) return;
            posted = true;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Render, paint);
    }

    private void Paint()
    {
        lock (gate)
        {
            posted = false;
            newest.Cells.CopyTo(cells);
        }

        picture.WritePixels(new Int32Rect(0, 0, Screen.Width, Screen.Height), cells, Screen.Width, 0);
        Painted++;
    }
}
