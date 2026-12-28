using System.Windows;
using System.Windows.Threading;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Screens;

/// <summary>What the displays need from the main window.</summary>
public sealed record DisplayParts
{
    /// <summary>Gets the choices; <see cref="Save"/> keeps them.</summary>
    public required DisplaySettings Settings { get; init; }

    /// <summary>Gets what saves the settings.</summary>
    public required Action Save { get; init; }

    /// <summary>Gets what the screens read.</summary>
    public required IScreenFeed Feed { get; init; }

    /// <summary>Gets what asks the ports for their roles again: another device was chosen for one of them.</summary>
    public required Action PortsChanged { get; init; }

    /// <summary>Gets the window the simulator belongs to.</summary>
    public Func<Window?> Owner { get; init; } = () => null;

    /// <summary>Gets the time in milliseconds.</summary>
    public Func<long> Now { get; init; } = () => Environment.TickCount64;

    /// <summary>Gets the date and the time on this computer.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;

    /// <summary>Gets what gives a number from 0 up to, and without, the number it gets.</summary>
    public Func<int, int> Random { get; init; } = System.Random.Shared.Next;

    /// <summary>Gets what runs a pump: a thread of its own.</summary>
    public Func<FramePump, IDisposable> Run { get; init; } = pump => new ScreenThread(pump);
}

/// <summary>
/// The displays of the main window (M25, LK8): the display of a device, the simulator and the choices for both. Its timer runs only while there is a screen. On the
/// window's thread.
/// </summary>
public sealed class DisplayHost : IDisposable
{
    private readonly DisplayParts parts;
    private readonly DispatcherTimer timer;
    private readonly SplashChooser chooser;
    private LaunchkeyHost? device;
    private DisplaySimulator? simulator;
    private bool leaving;

    /// <summary>Initializes a new instance of the <see cref="DisplayHost"/> class.</summary>
    /// <param name="parts">The main window.</param>
    public DisplayHost(DisplayParts parts)
    {
        this.parts = parts ?? throw new ArgumentNullException(nameof(parts));
        parts.Settings.Normalize();
        Center = new DisplayCenter(parts.Feed, parts.Now, parts.Run) { Mode = parts.Settings.ReadMode(), OnDevice = parts.Settings.OnDevice };
        Center.Director.Scrolls = parts.Settings.ScrollText;
        chooser = new SplashChooser(parts.Settings, parts.Clock, parts.Random);
        Center.Director.Eggs = parts.Settings.EasterEggs;
        Center.Director.Splashes = NextSplash;
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) => Center.Poll();
        Center.Changed += Follow;
    }

    /// <summary>Raised when a choice changed, or when the simulator was opened or closed.</summary>
    public event Action? Changed;

    /// <summary>Gets the source of all screens.</summary>
    public DisplayCenter Center { get; }

    /// <summary>Gets a value indicating whether the timer runs: only while there is a screen.</summary>
    public bool Runs => timer.IsEnabled;

    /// <summary>Gets a value indicating whether the simulator is open.</summary>
    public bool SimulatorOpen => simulator is not null;

    /// <summary>Gets the simulator while it is open.</summary>
    internal DisplaySimulator? Simulator => simulator;

    /// <summary>Gets or sets what the display shows.</summary>
    public DisplayMode Mode
    {
        get => Center.Mode;
        set
        {
            if (value == DisplayMode.Off) throw new ArgumentOutOfRangeException(nameof(value), value, "Not a choice of the person: OnDevice is.");
            if (Center.Mode == value)
            {
                Center.TryAgain();
                return;
            }

            parts.Settings.Mode = value.ToString().ToLowerInvariant();
            Center.Mode = value;
            parts.Save();
        }
    }

    /// <summary>Gets or sets a value indicating whether the device shows it too.</summary>
    public bool OnDevice
    {
        get => Center.OnDevice;
        set
        {
            parts.Settings.OnDevice = value;
            Center.OnDevice = value;
            parts.Save();
        }
    }

    /// <summary>Gets or sets a value indicating whether a text that is too wide for its place moves.</summary>
    public bool ScrollText
    {
        get => Center.Director.Scrolls;
        set
        {
            parts.Settings.ScrollText = Center.Director.Scrolls = value;
            parts.Save();
        }
    }

    /// <summary>Gets or sets which splash the display shows: a name of <see cref="SplashLooks"/>, or <see cref="SplashLooks.Random"/>.</summary>
    public string SplashChoice
    {
        get => parts.Settings.Splash;
        set
        {
            parts.Settings.Splash = SplashLooks.Known(value);
            parts.Save();
            Changed?.Invoke();
        }
    }

    /// <summary>Gets or sets a value indicating whether an easter egg can take the place of the splash.</summary>
    public bool EasterEggs
    {
        get => parts.Settings.EasterEggs;
        set
        {
            parts.Settings.EasterEggs = Center.Director.Eggs = value;
            parts.Save();
            Changed?.Invoke();
        }
    }

    /// <summary>AMPLE started. Call it once.</summary>
    public void CountStart()
    {
        chooser.CountStart();
        parts.Save();
    }

    /// <summary>Gives a device profile the screens and the choices; call it when the profile is made, with null when it ended.</summary>
    /// <param name="made">The profile.</param>
    public void Attach(LaunchkeyHost? made)
    {
        device = made;
        if (made is null) return;
        made.Center = Center;
        made.Names = Names();
    }

    /// <summary>What was chosen for a port: one of <see cref="LaunchkeyProfiles.Choices"/>.</summary>
    /// <param name="port">The name of the port.</param>
    /// <returns>The choice.</returns>
    public string ProfileOf(string port) => Names().ChoiceFor(port);

    /// <summary>Chooses which device a port belongs to; it counts for every port of that device.</summary>
    /// <param name="port">The name of the port.</param>
    /// <param name="id">The choice.</param>
    public void ChooseProfile(string port, string id)
    {
        string its = LaunchkeyProtocol.PartOf(port).Device;
        Dictionary<string, string> kept = parts.Settings.Profiles;
        foreach (string same in kept.Keys.Where(p => p == port || LaunchkeyProtocol.PartOf(p).Device == its).ToList()) kept.Remove(same);
        if (LaunchkeyProfiles.Known(id) != LaunchkeyProfiles.Automatic) kept[port] = id;
        if (device is not null) device.Names = Names();
        parts.Save();
        parts.PortsChanged();
        Changed?.Invoke();
    }

    /// <summary>Opens the simulator again when it was open at the last end.</summary>
    public void Restore()
    {
        if (parts.Settings.SimulatorOpen) ShowSimulator(true);
    }

    /// <summary>Opens or closes the simulator. It never takes the focus.</summary>
    /// <param name="on">Open.</param>
    public void ShowSimulator(bool on)
    {
        if (on == SimulatorOpen) return;
        if (!on)
        {
            parts.Settings.SimulatorOpen = false;
            simulator!.Close();
            parts.Save();
            return;
        }

        simulator = new DisplaySimulator(this, parts.Settings, parts.Save) { Owner = parts.Owner() };
        simulator.Closed += (_, _) =>
        {
            simulator = null;
            if (leaving) return;
            Changed?.Invoke();
            // the window of the Studio closes the windows it owns before it says that it closed: a moment later it is known who closed this one
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                if (leaving || simulator is not null || !parts.Settings.SimulatorOpen) return;   // the Studio closed: it is open again at the next start
                parts.Settings.SimulatorOpen = false;
                parts.Save();
            });
        };
        parts.Settings.SimulatorOpen = true;
        simulator.Show();
        Splash();
        parts.Save();
        Changed?.Invoke();
    }

    /// <summary>Shows a splash.</summary>
    /// <param name="look">Which one, also an easter egg, or null for the chosen one.</param>
    public void Splash(SplashLook? look = null)
    {
        ScreenProfile? shown = Center.Device ?? simulator?.Profile;
        SplashPick? asked = look is { } one ? new(one, one == SplashLook.Hundredth ? 100 : 0) : null;
        string line = Center.Device is null ? string.Empty : "Connected";
        Center.Director.Splash("Version " + Product.AmpleVersion, line, shown?.Name ?? string.Empty, asked: asked);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        leaving = true;
        timer.Stop();
        simulator?.Close();
        Center.Dispose();
    }

    private SplashPick NextSplash(bool arrives, bool busy)
    {
        (string last, string night) = (parts.Settings.LastSplash, parts.Settings.LastNight);
        SplashPick next = chooser.Next(arrives, busy);
        if (last != parts.Settings.LastSplash || night != parts.Settings.LastNight) parts.Save();
        return next;
    }

    private LaunchkeyProfiles Names() => new(new Dictionary<string, string>(parts.Settings.Profiles));   // a copy: it is read on the thread of the driver

    private void Follow()
    {
        if (Center.Active && !leaving) timer.Start();
        else timer.Stop();
        Changed?.Invoke();
    }
}
