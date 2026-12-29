using System.Windows.Threading;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The Launchkey in the main window (M25, LK8): the profile with the clock and the thread of the window. It lives while the integration is on: made on the window's
/// thread, and disposed before the ports, so that the keyboard goes back to its own mode.
/// </summary>
public sealed class LaunchkeyHost : IDeviceProfile
{
    private readonly LaunchkeyProfile profile;
    private readonly LaunchkeyStudio studio;
    private readonly DispatcherTimer timer;

    /// <summary>Initializes a new instance of the <see cref="LaunchkeyHost"/> class; it looks for the device once the caller is done.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="transport">The transport.</param>
    /// <param name="play">The entry of the router, for the drum pads.</param>
    /// <param name="song">Gives the song that is shown.</param>
    /// <param name="perform">Gives the Perform window while it is open.</param>
    /// <param name="setLoop">Sets the loop of the song that is shown, and tells the player.</param>
    public LaunchkeyHost(
        IMidiPorts ports, IStudioTransport transport, Action<LiveMidiMessage> play, Func<SongDocument?> song, Func<ILaunchkeyClips?> perform, Action<LoopRange> setLoop)
    {
        Dispatcher window = Dispatcher.CurrentDispatcher;
        studio = new(song, perform, setLoop, () => transport.PositionBeats);
        profile = new LaunchkeyProfile(ports, studio, transport, play, act => window.BeginInvoke(act), () => Environment.TickCount64, threaded: true)
        {
            Version = Product.AmpleVersion,
        };
        timer = new DispatcherTimer(DispatcherPriority.Background, window) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => profile.Poll();
        timer.Start();
        window.BeginInvoke(profile.Look);
    }

    /// <summary>Gets or sets the screens of AMPLE, for the display of the device.</summary>
    public DisplayCenter? Center
    {
        get => profile.Center;
        set => profile.Center = value;
    }

    /// <summary>Gets or sets the drum of a pad, by the note it sends: its light and its cell on the display show that drum.</summary>
    public Func<int, int> DrumOf
    {
        get => studio.Drums;
        set => studio.Drums = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets the look of a pad that is not simply its drum (a sound of its own, a chosen colour), by the note it sends.</summary>
    public Func<int, DrumLook?> LookOf
    {
        get => studio.Looks;
        set => studio.Looks = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets which device a port belongs to; the roles of the ports have to be asked again after a change.</summary>
    public LaunchkeyProfiles Names
    {
        get => profile.Names;
        set => profile.Names = value;
    }

    /// <summary>Raised on the window's thread with a line for the log about the display of the device.</summary>
    public event Action<string>? DisplayNoted
    {
        add => profile.DisplayNoted += value;
        remove => profile.DisplayNoted -= value;
    }

    /// <summary>Gets or sets what gives the sound sets of the keys, or null.</summary>
    public Func<SoundSetState?> Sets
    {
        get => studio.Sets;
        set => studio.Sets = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what gives the name of the own sound while the keys play it, or null.</summary>
    public Func<string?> OwnSound
    {
        get => studio.OwnSound;
        set => studio.OwnSound = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what gives the General MIDI program of the own sound.</summary>
    public Func<int> OwnProgram
    {
        get => studio.OwnProgram;
        set => studio.OwnProgram = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what sets it: an encoder chose another sound.</summary>
    public Action<int> UseOwnProgram
    {
        get => studio.UseOwnProgram;
        set => studio.UseOwnProgram = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what gives the parameter that an encoder (0 to 7) has in MIDI Learn, or null.</summary>
    public Func<int, LaunchkeyKnob?> Mapped
    {
        get => studio.MappedKnob;
        set => studio.MappedKnob = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>An encoder turned the parameter that MIDI Learn gave it: the display shows it.</summary>
    /// <param name="encoder">The encoder, 0 to 7.</param>
    /// <param name="value">Where it is, 0 to 127.</param>
    public void ShowMapped(int encoder, int value) => profile.ShowMapped(encoder, value);

    /// <summary>Gets or sets what gives the volume of the keys (true) or that of the Studio, or null.</summary>
    public Func<bool, LaunchkeyVolume?> Volume
    {
        get => studio.VolumeOf;
        set => studio.VolumeOf = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what sets one of them, in dB; its lowest level is silent.</summary>
    public Action<bool, double> SetVolume
    {
        get => studio.UseVolume;
        set => studio.UseVolume = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what gives the take in the review, or null: Play of the device plays it.</summary>
    public Func<LaunchkeyTake?> Take
    {
        get => studio.TakeNow;
        set => studio.TakeNow = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets or sets what plays the take in the review, or stops it; false when there is nothing to hear.</summary>
    public Func<bool> PlayTake
    {
        get => studio.PlayTake;
        set => studio.PlayTake = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Raised on the window's thread when a control was touched for MIDI Learn that the profile uses itself, with the reason in one line.</summary>
    public event Action<string>? Taken
    {
        add => profile.Taken += value;
        remove => profile.Taken -= value;
    }

    /// <summary>Gets or sets whether something waits for a control now (MIDI Learn, or Map in Perform).</summary>
    public Func<bool> Learning
    {
        get => profile.Learning;
        set => profile.Learning = value;
    }

    /// <summary>Gets or sets whether an encoder (0 to 7) is given to MIDI Learn or a mapping now: it gets no position and no name of the block then.</summary>
    public Func<int, bool> Given
    {
        get => profile.Given;
        set => profile.Given = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Raised on the window's thread when <see cref="Status"/> changed.</summary>
    public event Action? StatusChanged
    {
        add => profile.StatusChanged += value;
        remove => profile.StatusChanged -= value;
    }

    /// <summary>Gets the last thing that went wrong, for the log.</summary>
    public Exception? Fault => profile.Fault;

    /// <summary>Writes a turn that was not written yet into the song: before the question to save, and before a song closes.</summary>
    public void Flush() => profile.Flush();

    /// <summary>Gets the control port that is held, or null.</summary>
    public string? Port => profile.Port;

    /// <summary>Gets what the settings say about the device ("Connected", "In use by another program").</summary>
    public string Status => profile.Status;

    /// <inheritdoc/>
    public string Name => profile.Name;

    /// <inheritdoc/>
    public MidiPortRole? RoleOf(string port) => profile.RoleOf(port);

    /// <inheritdoc/>
    public bool Handle(LiveMidiMessage message) => profile.Handle(message);

    /// <inheritdoc/>
    public void Dispose()
    {
        timer.Stop();
        profile.Dispose();
    }
}
