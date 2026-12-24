namespace Ample.Serendipity.MidiLive;

/// <summary>The drums of General MIDI, by their note (35 to 81).</summary>
public static class GmDrums
{
    /// <summary>The note of the first name.</summary>
    public const int First = 35;

    /// <summary>Gets the names, from note 35.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "Acoustic Bass Drum", "Bass Drum 1", "Side Stick", "Acoustic Snare", "Hand Clap", "Electric Snare", "Low Floor Tom", "Closed Hi-Hat", "High Floor Tom",
        "Pedal Hi-Hat", "Low Tom", "Open Hi-Hat", "Low-Mid Tom", "Hi-Mid Tom", "Crash Cymbal 1", "High Tom", "Ride Cymbal 1", "Chinese Cymbal", "Ride Bell",
        "Tambourine", "Splash Cymbal", "Cowbell", "Crash Cymbal 2", "Vibraslap", "Ride Cymbal 2", "Hi Bongo", "Low Bongo", "Mute Hi Conga", "Open Hi Conga",
        "Low Conga", "High Timbale", "Low Timbale", "High Agogo", "Low Agogo", "Cabasa", "Maracas", "Short Whistle", "Long Whistle", "Short Guiro", "Long Guiro",
        "Claves", "Hi Wood Block", "Low Wood Block", "Mute Cuica", "Open Cuica", "Mute Triangle", "Open Triangle",
    ];

    /// <summary>The name of a note.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The name, or the pitch when General MIDI has no drum there.</returns>
    public static string NameOf(int note) => note >= First && note < First + Names.Count ? Names[note - First] : VirtualKeys.PitchName(note);
}
