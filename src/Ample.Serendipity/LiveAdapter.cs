namespace Ample.Serendipity;

/// <summary>
/// The one door from the Nectar side to what plays and records live: the keys, the take, the metronome, the count-in and MIDI Learn. Those parts belong to the MIDI
/// work (M25): there is no second take, metronome, device layer or learn store here. While a part is not in this version its call says so and does nothing else.
/// The window that owns a part hands it over; the transport bar and the typing keys ask here. The web Studio has the same door (web/app/live-adapter.js).
/// </summary>
public static class LiveAdapter
{
    /// <summary>Gets or sets what plays a key of the computer keyboard as a MIDI keyboard does: the pitch and the velocity, 0 to let go.</summary>
    public static Action<int, int>? Keys { get; set; }

    /// <summary>Gets or sets what starts or ends a take, in every mode of playing.</summary>
    public static Action? Record { get; set; }

    /// <summary>Gets or sets what tells how the take stands.</summary>
    public static Func<LiveRecord>? Recording { get; set; }

    /// <summary>Gets or sets what switches the metronome.</summary>
    public static Action? Metronome { get; set; }

    /// <summary>Gets or sets what tells whether the metronome is on.</summary>
    public static Func<bool>? MetronomeIsOn { get; set; }

    /// <summary>Gets or sets what switches the count-in.</summary>
    public static Action? CountIn { get; set; }

    /// <summary>Gets or sets what tells whether the count-in is on.</summary>
    public static Func<bool>? CountInIsOn { get; set; }

    /// <summary>Raised when a part has another state (a take began, the metronome went on).</summary>
    public static event Action? Changed;

    /// <summary>Raised with a line for the status bar.</summary>
    public static event Action<string>? Said;

    /// <summary>Gets a value indicating whether the metronome is on.</summary>
    public static bool HasMetronome => MetronomeIsOn?.Invoke() == true;

    /// <summary>Gets a value indicating whether the count-in is on.</summary>
    public static bool HasCountIn => CountInIsOn?.Invoke() == true;

    /// <summary>Gets how the take stands.</summary>
    public static LiveRecord RecordState => Recording?.Invoke() ?? LiveRecord.Off;

    /// <summary>Tells everybody who shows a state that it changed.</summary>
    public static void Tell() => Changed?.Invoke();

    /// <summary>Starts or ends a take.</summary>
    /// <returns>False when this version has none.</returns>
    public static bool ToggleRecord() => Do(Record, "Record");

    /// <summary>Switches the metronome.</summary>
    /// <returns>False when this version has none.</returns>
    public static bool ToggleMetronome() => Do(Metronome, "The metronome");

    /// <summary>Switches the count-in.</summary>
    /// <returns>False when this version has none.</returns>
    public static bool ToggleCountIn() => Do(CountIn, "The count-in");

    private static bool Do(Action? part, string name)
    {
        if (part is null)
        {
            Said?.Invoke(name + " is not in this version yet.");
            return false;
        }

        part();
        Tell();
        return true;
    }
}

/// <summary>How a take stands.</summary>
public enum LiveRecord
{
    /// <summary>Nothing is recorded.</summary>
    Off,

    /// <summary>It waits for Play, the count-in or the first note.</summary>
    Armed,

    /// <summary>A take is recorded.</summary>
    Recording,
}
