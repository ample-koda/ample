namespace Ample.Serendipity.Screens;

/// <summary>What the display of a device shows.</summary>
public enum DisplayMode
{
    /// <summary>What the device shows without AMPLE.</summary>
    Off,

    /// <summary>Three lines, in the letters of the device.</summary>
    Text,

    /// <summary>The resting screen as text of the device, everything that comes up as a drawing.</summary>
    Mixed,

    /// <summary>AMPLE draws every pixel.</summary>
    Graphics,
}

/// <summary>A display that can be drawn for.</summary>
/// <param name="Id">The name in the settings.</param>
/// <param name="Name">The name that is shown.</param>
/// <param name="Width">The pixels of a row.</param>
/// <param name="Height">The rows.</param>
public sealed record ScreenProfile(string Id, string Name, int Width, int Height);

/// <summary>
/// One source with several screens (M25, LK8): what is shown is decided once (<see cref="Director"/>), and every screen draws it in its own size and at its own pace. The
/// display of a device is one of them, the simulator another. Without a screen nothing is read, drawn or timed. On the window's thread.
/// </summary>
public sealed class DisplayCenter : IDisposable
{
    private readonly Func<long> now;
    private readonly Func<FramePump, IDisposable> run;
    private readonly Dictionary<FramePump, IDisposable> pumps = [];
    private DisplayMode mode = DisplayMode.Graphics;
    private bool onDevice = true;
    private ScreenProfile? device;

    /// <summary>Initializes a new instance of the <see cref="DisplayCenter"/> class.</summary>
    /// <param name="feed">What the screens read.</param>
    /// <param name="now">The time in milliseconds.</param>
    /// <param name="run">Runs a pump: <see cref="ScreenThread"/> in the Studio, nothing in a test. What it gives is disposed with the screen, and disposes the pump.</param>
    public DisplayCenter(IScreenFeed feed, Func<long> now, Func<FramePump, IDisposable> run)
    {
        this.now = now ?? throw new ArgumentNullException(nameof(now));
        this.run = run ?? throw new ArgumentNullException(nameof(run));
        Director = new ScreenDirector(feed, now);
        Director.Changed += Publish;
    }

    /// <summary>Raised when a choice, the device or <see cref="Active"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Gets what decides what is shown.</summary>
    public ScreenDirector Director { get; }

    /// <summary>Gets a value indicating whether there is a screen.</summary>
    public bool Active => pumps.Count > 0;

    /// <summary>Gets or sets how the screens show it.</summary>
    public DisplayMode Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            mode = value;
            Attempt++;
            Publish();
            Changed?.Invoke();
        }
    }

    /// <summary>Gets or sets a value indicating whether the device shows it too. Off, it has its own display; its pads, knobs and lights go on.</summary>
    public bool OnDevice
    {
        get => onDevice;
        set
        {
            if (onDevice == value) return;
            onDevice = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Gets how often the person asked for the drawings: a display that did not answer is tried again when this changes.</summary>
    public int Attempt { get; private set; }

    /// <summary>The person chose the same mode once more: a display that did not answer is tried again.</summary>
    public void TryAgain()
    {
        Attempt++;
        Changed?.Invoke();
    }

    /// <summary>Gets what the display of the device does now.</summary>
    public DisplayMode DeviceMode => onDevice ? mode : DisplayMode.Off;

    /// <summary>Gets or sets the display of the device that is connected, or null.</summary>
    public ScreenProfile? Device
    {
        get => device;
        set
        {
            if (device == value) return;
            device = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Adds a screen; it shows what is there now.</summary>
    /// <param name="output">The screen.</param>
    /// <returns>Its pump, for <see cref="Remove"/>.</returns>
    public FramePump Add(IScreenOutput output)
    {
        FramePump pump = new(output, now);
        pumps[pump] = run(pump);
        Director.On = true;
        Director.Poll();
        if (pumps.Count == 1) Changed?.Invoke();
        return pump;
    }

    /// <summary>Takes a screen away. Nothing is sent to it after this.</summary>
    /// <param name="pump">Its pump.</param>
    public void Remove(FramePump pump)
    {
        ArgumentNullException.ThrowIfNull(pump);
        if (!pumps.Remove(pump, out IDisposable? running)) return;
        running.Dispose();
        pump.Dispose();
        if (Active) return;
        Director.On = false;
        Changed?.Invoke();
    }

    /// <summary>About twenty times a second while <see cref="Active"/>.</summary>
    public void Poll()
    {
        if (Director.SplashWaits && SplashAt() is >= 0 and var at) Director.Taken(at);
        Director.Poll();
    }

    // when the logo was taken: by a device that says so when there is one, else by the simulator
    private long SplashAt()
    {
        long seen = -1;
        foreach (FramePump pump in pumps.Keys)
        {
            if (pump.Silent) continue;
            if (pump.Answers) return pump.SplashAt;
            seen = Math.Max(seen, pump.SplashAt);
        }

        return seen;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (FramePump pump in pumps.Keys.ToList()) Remove(pump);
    }

    private void Publish()
    {
        if (pumps.Count == 0) return;
        ScreenModel model = Director.Model;
        bool picture = mode == DisplayMode.Graphics || (mode == DisplayMode.Mixed && ScreenDirector.Gains(model.Kind));
        foreach (FramePump pump in pumps.Keys)
        {
            pump.Show(model, picture ? ScreenContent.Picture : pump.OwnText || mode == DisplayMode.Off ? ScreenContent.None : ScreenContent.Text, Director.Text);
        }
    }
}
