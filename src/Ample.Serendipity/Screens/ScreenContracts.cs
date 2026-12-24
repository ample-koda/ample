namespace Ample.Serendipity.Screens;

/// <summary>
/// A screen that shows frames of one bit per pixel: the display of a device, the simulator, a test. It knows nothing of what is shown, and what is shown knows nothing of
/// it. <see cref="FramePump"/> stands between the two: every screen has its own pace and only the newest picture waits for it, so a slow or dead screen holds up nothing.
/// </summary>
public interface IScreenOutput
{
    /// <summary>Raised on any thread when the screen can take the next frame. Only read when <see cref="Answers"/> is true.</summary>
    event Action? Ready;

    /// <summary>Gets the pixels of a row.</summary>
    int Width { get; }

    /// <summary>Gets the rows.</summary>
    int Height { get; }

    /// <summary>Gets a value indicating whether the screen writes text itself: a text picture is then not sent to it, and <see cref="Clear"/> gives it its own text back.</summary>
    bool OwnText { get; }

    /// <summary>Gets a value indicating whether the screen can say when it is ready. The next frame waits for <see cref="Ready"/> once it did.</summary>
    bool Answers { get; }

    /// <summary>Gets after how many milliseconds the same picture is sent again, or 0 for never: a device can cover or drop it without a word.</summary>
    int RefreshMs => 0;

    /// <summary>Gets a value indicating whether the last frame did not leave yet: the next one waits.</summary>
    bool IsBusy => false;

    /// <summary>Shows a frame. Never on the thread of the window, the driver or the audio. The frame belongs to the caller again when this returns.</summary>
    /// <param name="frame">The frame, <see cref="Width"/> by <see cref="Height"/>.</param>
    /// <returns>False when the screen is gone.</returns>
    bool Send(PixelCanvas frame);

    /// <summary>Tries the frame that was just sent over what the device shows by itself. A screen that has no such place does nothing.</summary>
    /// <param name="frame">The frame.</param>
    void Over(PixelCanvas frame)
    {
    }

    /// <summary>Takes the picture away; what the screen shows without AMPLE comes back.</summary>
    void Clear();
}

/// <summary>A kind of thing on a device that has one owner at a time.</summary>
public enum SurfacePartKind
{
    /// <summary>The display.</summary>
    Display,

    /// <summary>A pad: its hits, its pressure and its light together.</summary>
    Pad,

    /// <summary>An encoder: its turns and its position.</summary>
    Knob,

    /// <summary>A button and its light: the index is a <see cref="SurfaceButton"/>.</summary>
    Button,
}

/// <summary>The buttons that can be lent. Play, Stop, Record and Shift are not in it: they always belong to AMPLE.</summary>
public enum SurfaceButton
{
    /// <summary>Beside the pads: up.</summary>
    Up,

    /// <summary>Beside the pads: down.</summary>
    Down,

    /// <summary>Starts a row of pads.</summary>
    Scene,

    /// <summary>The function button of the pads.</summary>
    Function,

    /// <summary>The encoders: the bank before.</summary>
    BankUp,

    /// <summary>The encoders: the next bank.</summary>
    BankDown,
}

/// <summary>What a control did.</summary>
public enum SurfaceEventKind
{
    /// <summary>A pad was hit or a button pressed.</summary>
    Down,

    /// <summary>It was let go.</summary>
    Up,

    /// <summary>A pad that is down is pressed harder or softer.</summary>
    Pressure,

    /// <summary>An encoder turned.</summary>
    Turn,
}

/// <summary>One thing on a device that has an owner.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Index">Which one, from 0; 0 for the display.</param>
public readonly record struct SurfacePart(SurfacePartKind Kind, int Index);

/// <summary>What a control did, for the one that has it.</summary>
/// <param name="Part">The control.</param>
/// <param name="Kind">What it did.</param>
/// <param name="Value">Down: the velocity of a pad, 127 for a button. Up: 0. Pressure: 0 to 127. Turn: the position of the encoder, 0 to 127.</param>
/// <param name="Ticks">When, on the clock of the machine (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>), as the driver gave it.</param>
public readonly record struct SurfaceEvent(SurfacePart Part, SurfaceEventKind Kind, int Value, long Ticks);

/// <summary>
/// Gives the parts of a device to a guest: a later applet in AMPLE or Pulse (M25 brief, part 9). The contract only: nothing implements it yet. AMPLE owns every part and
/// lends it. A guest asks, and gets all the parts it asked for or none. A part has one guest: the next one that asks gets none until the first gives it back.
/// </summary>
public interface ISurfaceDesk
{
    /// <summary>Lends parts to a guest.</summary>
    /// <param name="guest">The name that is shown to the person.</param>
    /// <param name="parts">The parts.</param>
    /// <returns>The loan, or null when a part is lent already or is never lent.</returns>
    ISurfaceLoan? Ask(string guest, IReadOnlyList<SurfacePart> parts);

    /// <summary>Who has a part.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The name of the guest, or null for AMPLE.</returns>
    string? GuestOf(SurfacePart part);

    /// <summary>Takes everything back at once: the person asked for it, the device is gone or AMPLE closes.</summary>
    void TakeBack();
}

/// <summary>
/// What a guest has while it has parts of a device. AMPLE never calls a guest: the guest gives a frame and reads what the controls did when it wants to, so a guest
/// that hangs holds up nothing. One that crashes in the same process still takes the Studio along: only a guest in a process of its own is safe from that. Every call
/// gives a sign of life; without one for <see cref="LongestSilenceMs"/>, or when the loan is disposed, the parts go back to AMPLE, which draws its own screen and lights
/// again. That is counted on a thread that is not the window's, so a busy window takes nothing back. Every call copies into memory made beforehand, takes no lock that
/// the audio or a driver takes, and must not be made on the audio thread. A guest cannot reach the ports, the bytes of a device or the audio engine through it.
/// </summary>
public interface ISurfaceLoan : IDisposable
{
    /// <summary>The longest a guest may be silent, in milliseconds.</summary>
    const int LongestSilenceMs = 2000;

    /// <summary>The most events that wait for a guest; the oldest goes first when it does not read them.</summary>
    const int MostEvents = 256;

    /// <summary>Gets a value indicating whether the guest still has the parts.</summary>
    bool Held { get; }

    /// <summary>Gets the pixels of a row of the display.</summary>
    int Width { get; }

    /// <summary>Gets the rows of the display.</summary>
    int Height { get; }

    /// <summary>Gives the next picture. Only the newest waits; a screen takes it at its own pace, at most <see cref="FramePump.MostPerSecond"/> a second.</summary>
    /// <param name="frame">The picture; it is copied.</param>
    /// <returns>False when the display is not lent (any more).</returns>
    bool Show(PixelCanvas frame);

    /// <summary>Colours the light of a pad or a button.</summary>
    /// <param name="part">The part.</param>
    /// <param name="rgb">The colour, 0xRRGGBB; the nearest one the device has is shown.</param>
    /// <returns>False when the part is not lent (any more).</returns>
    bool Light(SurfacePart part, uint rgb);

    /// <summary>Reads what a control did.</summary>
    /// <param name="happened">What happened.</param>
    /// <returns>False when nothing waits.</returns>
    bool TryRead(out SurfaceEvent happened);

    /// <summary>Says that the guest is alive while it has nothing to show or read.</summary>
    void Alive();
}
